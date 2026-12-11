using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// Headless Windows x64 player build of the Fight demo.
    ///
    /// Invoke from a batchmode editor:
    ///   Unity.exe -batchmode -nographics -projectPath &lt;proj&gt; \
    ///     -executeMethod Magi.LedgeTCG.EditorTools.Demo.LedgeFightDemoBuild.BuildWindows64 \
    ///     [-ledgeBuildOut &lt;dir&gt;]
    ///
    /// The scene list is passed explicitly (EditorBuildSettings is never read
    /// or written), BuildOptions.None is the only option used (the player is
    /// never auto-run), and the method always terminates the editor itself
    /// with a distinct exit code:
    ///   0 build succeeded and the exe exists on disk
    ///   2 build reported failure, or the exe is missing
    ///   3 unexpected exception
    public static class LedgeFightDemoBuild
    {
        private const string Tag = "[LedgeBuild]";
        public const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";
        public const string ExeName = "LedgeFightDemo.exe";
        public const string OutArg = "-ledgeBuildOut";
        public const string OutEnvVar = "LEDGE_BUILD_OUT";
        public const string DefaultOutDir = "E:/GitHub/Magi-AGI/LedgeTCG/Builds/LedgeFightDemo-win64";

        public static void BuildWindows64()
        {
            try
            {
                var scenes = new[] { MatchScenePath };
                // Batchmode does not guarantee the working directory is the project
                // root, so probe each scene against the real root (parent of Assets).
                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                foreach (var scene in scenes)
                {
                    string absoluteScene = Path.Combine(projectRoot, scene).Replace('\\', '/');
                    Debug.Log($"{Tag} probing scene at {absoluteScene}");
                    if (!File.Exists(absoluteScene))
                    {
                        Debug.LogError($"{Tag} FAILED scene missing on disk: {absoluteScene}");
                        EditorApplication.Exit(2);
                        return;
                    }
                }

                string outDir = ResolveOutputDir();
                Directory.CreateDirectory(outDir);
                string location = Path.Combine(outDir, ExeName).Replace('\\', '/');

                Debug.Log($"{Tag} scenes={string.Join(";", scenes)}");
                Debug.Log($"{Tag} outputDir={outDir}");
                Debug.Log($"{Tag} locationPathName={location}");

                var options = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = location,
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = BuildOptions.None,
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report == null)
                {
                    Debug.LogError($"{Tag} FAILED BuildPipeline.BuildPlayer returned no report");
                    EditorApplication.Exit(2);
                    return;
                }

                BuildSummary summary = report.summary;
                string time = FormatTime(summary.totalTime);
                Debug.Log($"{Tag} RESULT={summary.result} totalSize={summary.totalSize} "
                          + $"errors={summary.totalErrors} warnings={summary.totalWarnings} time={time}");

                string fullPath = Path.GetFullPath(location);
                bool exeExists = File.Exists(fullPath);

                if (summary.result == BuildResult.Succeeded && exeExists)
                {
                    long bytes = new FileInfo(fullPath).Length;
                    Debug.Log($"{Tag} EXE_OK {fullPath} {bytes}");
                    EditorApplication.Exit(0);
                    return;
                }

                Debug.LogError($"{Tag} FAILED result={summary.result} exeExists={exeExists} path={fullPath}");
                LogStepErrors(report);
                EditorApplication.Exit(2);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{Tag} EXCEPTION {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                EditorApplication.Exit(3);
            }
        }

        /// -ledgeBuildOut &lt;path&gt;, then LEDGE_BUILD_OUT, then the default.
        private static string ResolveOutputDir()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], OutArg, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    Debug.Log($"{Tag} output dir from {OutArg}");
                    return Normalize(args[i + 1]);
                }
            }

            string env = Environment.GetEnvironmentVariable(OutEnvVar);
            if (!string.IsNullOrWhiteSpace(env))
            {
                Debug.Log($"{Tag} output dir from {OutEnvVar}");
                return Normalize(env);
            }

            Debug.Log($"{Tag} output dir from default");
            return DefaultOutDir;
        }

        private static string Normalize(string path) =>
            Path.GetFullPath(path.Trim().Trim('"')).Replace('\\', '/');

        private static string FormatTime(TimeSpan t)
        {
            int hours = (int)Math.Floor(t.TotalHours);
            return $"{hours:00}:{t.Minutes:00}:{t.Seconds:00}";
        }

        private static void LogStepErrors(BuildReport report)
        {
            var steps = report.steps;
            if (steps == null) return;

            var sb = new StringBuilder();
            int count = 0;
            foreach (var step in steps)
            {
                var messages = step.messages;
                if (messages == null) continue;
                foreach (var m in messages)
                {
                    if (m.type != LogType.Error && m.type != LogType.Exception) continue;
                    count++;
                    sb.Append(Tag).Append(" step[").Append(step.name).Append("] ")
                      .Append(m.type).Append(": ").Append(m.content).Append('\n');
                }
            }

            if (count == 0)
            {
                Debug.LogError($"{Tag} no Error/Exception step messages recorded in the report");
                return;
            }
            Debug.LogError(sb.ToString().TrimEnd());
        }
    }
}
