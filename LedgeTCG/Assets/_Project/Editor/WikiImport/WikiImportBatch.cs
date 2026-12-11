using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    /// Batchmode entry point for the REAL wiki importer. Test harness only.
    ///
    /// WHY THIS FILE EXISTS
    /// The only shipped entry point is the menu item WikiImporter.ImportMenu(),
    /// whose body is `_ = RunAsync();` — it deliberately does not await. Under
    /// `-batchmode -executeMethod` that returns immediately and Unity exits
    /// before a single HTTP response lands, so the menu item cannot be used
    /// headlessly. This wrapper calls the SAME RunAsync() and waits for it.
    ///
    /// IT CONTAINS NO IMPORT LOGIC. It does not parse, bake, fabricate or write
    /// any card data: every asset written during a run of this method is written
    /// by WikiImporter itself. This file only (a) invokes RunAsync, (b) pumps the
    /// editor synchronization context so the awaits can complete, (c) watches the
    /// log for failures, and (d) sets a process exit code.
    ///
    /// WHY REFLECTION
    /// RunAsync is `private static async Task`. Reaching it without editing
    /// WikiImporter.cs (which carries uncommitted in-progress work that must be
    /// preserved byte-for-byte) means reflection. The alternative — duplicating
    /// the import loop here — is exactly the fabrication this harness must avoid.
    ///
    /// WHY A PUMP
    /// RunAsync's awaits capture the editor's SynchronizationContext and post
    /// their continuations back to the main thread, which batchmode only services
    /// between editor ticks. Blocking the main thread on Task.Wait() therefore
    /// deadlocks forever. So we install a pumpable context for the duration of
    /// the call and drain it on this (main) thread until the task completes.
    /// Continuations consequently still run on the main thread, which is required
    /// for the AssetDatabase calls inside the importer.
    ///
    /// WHY THE EXIT CODE IS NOT ENOUGH ON ITS OWN
    /// RunAsync catches its own exceptions and reports them with
    /// Debug.LogException, so the Task completes successfully even on failure.
    /// We therefore also fail the run on any logged Exception/Error and on a
    /// missing completion line. Read the log regardless.
    internal static class WikiImportBatch
    {
        private const string CompletionMarker = "[LedgeTCG] Wiki import complete";

        /// Minimal pumpable SynchronizationContext: queued continuations are run
        /// by whoever calls Drain(), on that caller's thread.
        private sealed class PumpContext : SynchronizationContext
        {
            private readonly ConcurrentQueue<KeyValuePair<SendOrPostCallback, object>> queue =
                new ConcurrentQueue<KeyValuePair<SendOrPostCallback, object>>();

            private readonly int pumpThreadId;

            public PumpContext(int pumpThreadId)
            {
                this.pumpThreadId = pumpThreadId;
            }

            public override SynchronizationContext CreateCopy() => this;

            public override void Post(SendOrPostCallback d, object state)
            {
                if (d == null) return;
                queue.Enqueue(new KeyValuePair<SendOrPostCallback, object>(d, state));
            }

            public override void Send(SendOrPostCallback d, object state)
            {
                if (d == null) return;

                // Already on the pump thread: running inline is the correct and
                // deadlock-free behaviour.
                if (Thread.CurrentThread.ManagedThreadId == pumpThreadId)
                {
                    d(state);
                    return;
                }

                // Off-thread synchronous send: hand it to the pump and block the
                // caller (never the pump) until it has run.
                using (var done = new ManualResetEventSlim(false))
                {
                    Exception captured = null;
                    Post(_ =>
                    {
                        try { d(state); }
                        catch (Exception ex) { captured = ex; }
                        finally { done.Set(); }
                    }, null);
                    done.Wait();
                    if (captured != null) throw captured;
                }
            }

            /// Runs every callback queued so far. Returns true if any ran.
            public bool Drain()
            {
                bool ranAny = false;
                while (queue.TryDequeue(out var item))
                {
                    ranAny = true;
                    try
                    {
                        item.Key(item.Value);
                    }
                    catch (Exception ex)
                    {
                        // A continuation that throws must not kill the pump, or
                        // the awaited task can never complete and we hang.
                        UnityEngine.Debug.LogException(ex);
                    }
                }
                return ranAny;
            }
        }

        public static void RunImport()
        {
            // 20 minutes: ~129 cards x 2 HTTP GETs each, plus asset writes.
            RunImportCore(TimeSpan.FromMinutes(20));
        }

        private static void RunImportCore(TimeSpan timeout)
        {
            int loggedExceptions = 0;
            int loggedErrors = 0;
            bool sawCompletion = false;
            var firstBadLine = string.Empty;

            Application.LogCallback onLog = (condition, stackTrace, type) =>
            {
                if (condition != null && condition.Contains(CompletionMarker)) sawCompletion = true;

                if (type == LogType.Exception)
                {
                    loggedExceptions++;
                    if (firstBadLine.Length == 0) firstBadLine = condition ?? "<null>";
                }
                else if (type == LogType.Error || type == LogType.Assert)
                {
                    loggedErrors++;
                    if (firstBadLine.Length == 0) firstBadLine = condition ?? "<null>";
                }
            };

            Application.logMessageReceived += onLog;

            var previousContext = SynchronizationContext.Current;
            var pump = new PumpContext(Thread.CurrentThread.ManagedThreadId);
            int exitCode;

            try
            {
                UnityEngine.Debug.Log("[WikiImportBatch] invoking the real WikiImporter.RunAsync()");

                var method = typeof(WikiImporter).GetMethod(
                    "RunAsync",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

                if (method == null)
                    throw new MissingMethodException(
                        "WikiImporter.RunAsync not found — the importer's entry point was renamed. " +
                        "This harness must invoke the real importer, so it fails rather than guessing.");

                SynchronizationContext.SetSynchronizationContext(pump);

                var task = (Task)method.Invoke(null, Array.Empty<object>());
                if (task == null)
                    throw new InvalidOperationException("WikiImporter.RunAsync returned a null Task.");

                var clock = Stopwatch.StartNew();
                while (!task.IsCompleted)
                {
                    if (!pump.Drain()) Thread.Sleep(5);

                    if (clock.Elapsed > timeout)
                        throw new TimeoutException(
                            $"Import did not finish within {timeout.TotalMinutes:0} minutes.");
                }

                pump.Drain();

                // Surfaces a faulted/cancelled importer task as a real exception.
                task.GetAwaiter().GetResult();

                if (!sawCompletion)
                    throw new InvalidOperationException(
                        "Importer task finished but never logged its completion summary — " +
                        "RunAsync swallowed a failure. See the log above.");

                if (loggedExceptions > 0 || loggedErrors > 0)
                    throw new InvalidOperationException(
                        $"Import logged {loggedExceptions} exception(s) and {loggedErrors} error(s). " +
                        $"First: {firstBadLine}");

                UnityEngine.Debug.Log("[WikiImportBatch] RESULT=SUCCESS (real importer ran to completion)");
                exitCode = 0;
            }
            catch (TargetInvocationException tie)
            {
                UnityEngine.Debug.LogError(
                    "[WikiImportBatch] RESULT=FAILED (importer threw): " +
                    (tie.InnerException != null ? tie.InnerException.ToString() : tie.ToString()));
                exitCode = 2;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError("[WikiImportBatch] RESULT=FAILED: " + ex);
                exitCode = 3;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
                Application.logMessageReceived -= onLog;
            }

            UnityEngine.Debug.Log("[WikiImportBatch] exiting with code " + exitCode);
            EditorApplication.Exit(exitCode);
        }
    }
}
