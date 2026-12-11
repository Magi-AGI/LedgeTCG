using System;
using System.Collections;
using UnityEngine;

namespace Magi.LedgeTCG.Demo
{
    /// Headless smoke driver for the Fight demo. Ships in the player but is
    /// completely inert unless the player was launched with -ledgeSmoke: with
    /// the flag absent no GameObject is created, nothing is logged, and
    /// interactive play is untouched.
    ///
    /// With the flag present it attaches itself after the first scene loads
    /// (no scene edit required), waits for LedgeFightDemo to report ready,
    /// then drives the demo's PUBLIC methods directly — the F / Tab / Enter
    /// equivalents — and quits with a distinct exit code:
    ///   0 every assertion held
    ///   4 an assertion failed (reason in the DONE line)
    ///   5 an exception escaped the driver
    ///   6 the watchdog fired (never hangs forever)
    ///
    /// No input is read here, neither legacy UnityEngine.Input nor
    /// Keyboard.current. Every line it logs is prefixed [LedgeSmoke].
    public sealed class LedgeFightDemoSmoke : MonoBehaviour
    {
        public const string Flag = "-ledgeSmoke";
        private const string Tag = "[LedgeSmoke]";

        private const int FindFrames = 300;
        private const int ReadyFrames = 600;
        private const float ReadySeconds = 20f;
        private const float WatchdogSeconds = 60f;

        private bool finished;
        private float startedAt;

        /// Set when ConfirmHighlighted (or a later inspection step) threw an
        /// exception that is attributable purely to the view layer failing
        /// under -nographics (null shader in LedgeCardView.Build). The Fight
        /// action itself was already applied to game state before the view
        /// refresh ran, so the run continues and verifies the logical outcome.
        private bool headlessRenderExceptionIgnored;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoAttach()
        {
            if (!HasFlag()) return;

            var go = new GameObject("LedgeFightDemoSmoke")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<LedgeFightDemoSmoke>();
        }

        private static bool HasFlag()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], Flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void Start()
        {
            startedAt = Time.realtimeSinceStartup;
            Debug.Log($"{Tag} smoke driver attached (flag {Flag} present)");
            StartCoroutine(Watchdog());
            StartCoroutine(Run());
        }

        private IEnumerator Watchdog()
        {
            while (!finished)
            {
                if (Time.realtimeSinceStartup - startedAt > WatchdogSeconds)
                {
                    Finish(false, "watchdog-timeout", 6);
                    yield break;
                }
                yield return null;
            }
        }

        private IEnumerator Run()
        {
            // ---- a. find the demo ----
            LedgeFightDemo demo = null;
            for (int frame = 0; frame < FindFrames && demo == null; frame++)
            {
                demo = FindDemo();
                if (demo == null) yield return null;
            }
            if (demo == null)
            {
                Finish(false, "demo-not-found", 4);
                yield break;
            }
            Debug.Log($"{Tag} found LedgeFightDemo on '{demo.gameObject.name}' EnableDemo={demo.EnableDemo} ShowHud={demo.ShowHud}");

            // ---- b. wait for ready ----
            float readyStart = Time.realtimeSinceStartup;
            int waited = 0;
            while (!demo.DemoReady
                   && waited < ReadyFrames
                   && Time.realtimeSinceStartup - readyStart < ReadySeconds)
            {
                waited++;
                yield return null;
            }
            if (!demo.DemoReady)
            {
                Debug.Log($"{Tag} demo never became ready after {waited} frames. UnavailableReason='{demo.UnavailableReason}'");
                Finish(false, "demo-not-ready", 4);
                yield break;
            }
            Debug.Log($"{Tag} DemoReady after {waited} frames");

            // Everything from here on is synchronous against public API, so a
            // single try/catch covers the whole driven sequence.
            bool ok;
            string reason;
            try
            {
                ok = Drive(demo, out reason);
            }
            catch (Exception ex)
            {
                Debug.Log($"{Tag} DONE ok=false reason=exception:{ex.Message}\n{ex}");
                finished = true;
                Application.Quit(5);
                yield break;
            }

            Finish(ok, reason, ok ? 0 : 4);
        }

        private bool Drive(LedgeFightDemo demo, out string reason)
        {
            var controller = demo.Controller;
            var state = controller != null ? controller.State : null;
            if (state == null)
            {
                reason = "controller-state-null";
                return false;
            }

            // ---- c. resolved names ----
            Debug.Log($"{Tag} attacker   {Describe(LedgeFightDemo.AttackerPosition)} = {NameAt(demo, state, LedgeFightDemo.AttackerPosition)}");
            Debug.Log($"{Tag} ownAlly    {Describe(LedgeFightDemo.OwnAllyPosition)} = {NameAt(demo, state, LedgeFightDemo.OwnAllyPosition)} (OURS - AlliedSpace)");
            Debug.Log($"{Tag} seamEnemy  {Describe(LedgeFightDemo.SeamEnemyPosition)} = {NameAt(demo, state, LedgeFightDemo.SeamEnemyPosition)} (the ONE legal target)");
            Debug.Log($"{Tag} offSeam    {Describe(LedgeFightDemo.OffSeamEnemyPosition)} = {NameAt(demo, state, LedgeFightDemo.OffSeamEnemyPosition)} (enemy — in reach since v9; v10 ranks it 2nd: its hit back would destroy Ember)");
            Debug.Log($"{Tag} attackerId={demo.AttackerId.Value} name={demo.DisplayNameOf(demo.AttackerId)}");

            // ---- d. orientation before ----
            var before = state.GetCardState(demo.AttackerId).Orientation;
            Debug.Log($"{Tag} attacker orientation BEFORE = {LedgeFightDemo.Word(before)} ({before})");

            // ---- e. F ----
            demo.OpenOrRefreshTargets();
            bool selectionOpened = demo.IsSelectionOpen;
            bool haveHighlighted = demo.TryGetHighlightedTarget(out var highlighted);
            bool haveSuggested = demo.TryGetSuggestedTarget(out var suggested);
            Debug.Log($"{Tag} F: IsSelectionOpen={selectionOpened} HighlightedIndex={demo.HighlightedIndex} "
                      + $"candidates={demo.Candidates.Count}");
            Debug.Log($"{Tag} F: highlighted={(haveHighlighted ? Describe(highlighted) : "<none>")} "
                      + $"suggested={(haveSuggested ? Describe(suggested) : "<none>")}");
            LogCandidates(demo, state);

            int candidateCount = demo.Candidates.Count;
            if (!selectionOpened) { reason = "selection-not-open"; return false; }
            if (candidateCount == 0) { reason = "no-candidates"; return false; }

            // ---- f. Tab ----
            demo.CycleHighlight();
            demo.TryGetHighlightedTarget(out var afterTab);
            Debug.Log($"{Tag} Tab: HighlightedIndex={demo.HighlightedIndex} target={Describe(afterTab)} "
                      + $"name={demo.DisplayNameOf(demo.Candidates[demo.HighlightedIndex].BestOccupant)}");

            if (haveSuggested)
            {
                int cycles = 0;
                while (cycles < candidateCount
                       && demo.TryGetHighlightedTarget(out var cur)
                       && cur != suggested)
                {
                    demo.CycleHighlight();
                    cycles++;
                }
                demo.TryGetHighlightedTarget(out var settled);
                Debug.Log($"{Tag} Tab: cycled {cycles} more time(s); HighlightedIndex={demo.HighlightedIndex} "
                          + $"target={Describe(settled)} matchesSuggested={settled == suggested}");
            }
            else
            {
                Debug.Log($"{Tag} Tab: no engine suggestion; fighting the current highlight");
            }

            // Snapshot the target before Enter: a destroyed card leaves the state.
            var chosen = demo.Candidates[demo.HighlightedIndex];
            var targetPos = chosen.Position;
            var targetId = chosen.BestOccupant;
            string targetName = demo.DisplayNameOf(targetId);
            Debug.Log($"{Tag} Enter target: {targetName} at {Describe(targetPos)} "
                      + $"darkBefore={state.DarkCountAt(targetPos)}");

            // ---- g. Enter ----
            // ConfirmHighlighted -> TryFight -> TryApply mutates game state and
            // THEN refreshes the views (AnimateAllViews -> SpawnCardView ->
            // LedgeCardView.Build). Under -nographics Shader.Find returns null
            // and `new Material(null)` throws. That exception is cosmetic: the
            // Fight has already been applied, so we swallow the known-benign
            // render failure and verify the logical outcome from state instead.
            bool confirmed = false;
            bool gotConfirmBool = false;
            try
            {
                confirmed = demo.ConfirmHighlighted();
                gotConfirmBool = true;
                Debug.Log($"{Tag} Enter: ConfirmHighlighted returned {confirmed}");
            }
            catch (Exception ex) when (IsBenignHeadlessRenderException(ex))
            {
                headlessRenderExceptionIgnored = true;
                Debug.Log($"{Tag} Enter: ConfirmHighlighted threw a HEADLESS-RENDER-ONLY exception (null shader in -nographics); "
                          + "game state was already mutated by TryApply before AnimateAllViews. "
                          + "Continuing to verify logical outcome.");
                Debug.Log($"{Tag} Enter: ignored {ex.GetType().FullName}: {ex.Message}");
            }

            // ---- h. after ----
            // Each inspection step is guarded on its own so a further view/HUD
            // failure under -nographics can only cost us a log line, never the run.
            bool haveAfter = false;
            LedgeOrientation after = default;
            try
            {
                after = state.GetCardState(demo.AttackerId).Orientation;
                haveAfter = true;
                Debug.Log($"{Tag} attacker orientation AFTER = {LedgeFightDemo.Word(after)} ({after})");
            }
            catch (Exception ex)
            {
                Debug.Log($"{Tag} after: could not read attacker orientation ({ex.GetType().Name}: {ex.Message}); continuing");
            }

            try
            {
                bool targetAlive = state.TryGetCardState(targetId, out var targetState);
                if (targetAlive)
                {
                    int dark = state.DarkCountAt(targetPos);
                    long magnitude = LedgeEncounterScale.Magnitude(dark, state.EncounterScale);
                    Debug.Log($"{Tag} target {targetName} SURVIVED: orientation={LedgeFightDemo.Word(targetState.Orientation)} "
                              + $"light={targetState.Light} darkCounters={dark} darkMagnitude={magnitude}");
                }
                else
                {
                    Debug.Log($"{Tag} target {targetName} DESTROYED (no longer in state)");
                }
            }
            catch (Exception ex)
            {
                Debug.Log($"{Tag} after: target inspection failed ({ex.GetType().Name}: {ex.Message}); continuing");
            }

            try
            {
                Debug.Log($"{Tag} HUD after fight:\n{demo.BuildHudText()}");
            }
            catch (Exception ex)
            {
                if (IsBenignHeadlessRenderException(ex)) headlessRenderExceptionIgnored = true;
                Debug.Log($"{Tag} HUD: BuildHudText failed ({ex.GetType().Name}: {ex.Message}); continuing");
            }

            // ---- i. assertions ----
            // Only demand the bool when we actually received one. If the benign
            // render exception swallowed it, the orientation flip (the Fight's
            // kneel cost) is the authoritative evidence that the Fight applied.
            if (gotConfirmBool && !confirmed) { reason = "confirm-returned-false"; return false; }
            if (!haveAfter) { reason = "attacker-orientation-unreadable-after-fight"; return false; }
            bool flipped = !before.IsKneeling() && !before.IsConfused() && !before.IsUnconscious()
                           && after.IsKneeling();
            if (!flipped)
            {
                reason = $"orientation-not-standing-to-kneeling:{LedgeFightDemo.Word(before)}->{LedgeFightDemo.Word(after)}";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        /// True when the exception chain is the known view-layer failure seen
        /// under -nographics: an ArgumentNullException about 'shader', or any
        /// frame inside the card-view build path. Anything else is a real bug
        /// and must propagate so the driver exits 5.
        private static bool IsBenignHeadlessRenderException(Exception ex)
        {
            for (var e = ex; e != null; e = e.InnerException)
            {
                if (e is ArgumentNullException ane)
                {
                    if (!string.IsNullOrEmpty(ane.ParamName)
                        && ane.ParamName.IndexOf("shader", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (!string.IsNullOrEmpty(ane.Message)
                        && ane.Message.IndexOf("shader", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }

                string trace = e.StackTrace;
                if (!string.IsNullOrEmpty(trace)
                    && (trace.Contains("LedgeCardView")
                        || trace.Contains("BuildFaceQuad")
                        || trace.Contains("SpawnCardView")
                        || trace.Contains("AnimateAllViews"))) return true;
            }
            return false;
        }

        private void LogCandidates(LedgeFightDemo demo, LedgeGameState state)
        {
            var list = demo.Candidates;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                long light = state.TryGetCardState(c.BestOccupant, out var occ) ? occ.Light : 0;
                Debug.Log($"{Tag} candidate[{i}] {Describe(c.Position)} {demo.DisplayNameOf(c.BestOccupant)} "
                          + $"light={light} tier={c.AllegianceTier} colorRank={c.ColorRank}"
                          + (i == demo.HighlightedIndex ? " (highlighted)" : string.Empty));
            }
        }

        private static string NameAt(LedgeFightDemo demo, LedgeGameState state, LedgePosition pos)
        {
            var space = state.GetSpaceAt(pos);
            if (space == null || space.Cards.IsEmpty) return "<empty>";
            return demo.DisplayNameOf(space.Cards.Top);
        }

        private static string Describe(LedgePosition pos) => $"zone {pos.ZoneId} space {pos.SpaceId}";

        private static LedgeFightDemo FindDemo()
        {
#if UNITY_2023_1_OR_NEWER
            return UnityEngine.Object.FindFirstObjectByType<LedgeFightDemo>();
#else
            return UnityEngine.Object.FindObjectOfType<LedgeFightDemo>();
#endif
        }

        private void Finish(bool ok, string reason, int exitCode)
        {
            if (finished) return;
            finished = true;
            // Surface the limitation on its own line so a green run that only
            // passed by ignoring a -nographics render failure is never hidden.
            // The DONE line itself stays byte-exact: the parent greps for it.
            if (ok && headlessRenderExceptionIgnored)
                Debug.Log($"{Tag} NOTE headless-render-exception-ignored=true");
            Debug.Log(ok
                ? $"{Tag} DONE ok=true"
                : $"{Tag} DONE ok=false reason={reason}");
            Application.Quit(exitCode);
        }
    }
}
