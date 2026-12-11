using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Guardian.XR.Editor
{
    /// <summary>
    /// Batch entry points. -executeMethod Guardian.XR.Editor.GuardianBuild.SetupAll and the two Build* methods.
    /// Exits the editor only in batch mode.
    /// </summary>
    public static class GuardianBuild
    {
        public static void SetupAll()
        {
            GuardianProjectSetup.Configure();
            GuardianSceneBuilder.BuildScene();
            Debug.Log("Guardian: SetupAll finished.");
        }

        public static void BuildGuardianAPK()
        {
            SetupAll();
            WriteBridgeUrlFromArgs();
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(NamedBuildTarget.Android, BuildTarget.Android))
            {
                Debug.LogError("Guardian: failed to switch the active build target to Android.");
                ExitBatch(1);
                return;
            }
            // OpenXR's Quest validation rules read selectedBuildTargetGroup; keep it on Android.
            EditorUserBuildSettings.selectedBuildTargetGroup = BuildTargetGroup.Android;
            Directory.CreateDirectory("Builds/Android");
            BuildReport report = Build(new[] { GuardianSceneBuilder.ScenePath }, "Builds/Android/GuardianXR.apk", BuildTarget.Android);
            ExitBatch(Succeeded(report) ? 0 : 1);
        }

        public static void BuildDesktopWindows()
        {
            SetupAll();
            WriteBridgeUrlFromArgs();
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(NamedBuildTarget.Standalone, BuildTarget.StandaloneWindows64))
            {
                Debug.LogError("Guardian: failed to switch the active build target to Windows.");
                ExitBatch(1);
                return;
            }
            EditorUserBuildSettings.selectedBuildTargetGroup = BuildTargetGroup.Standalone;
            Directory.CreateDirectory("Builds/Windows");
            BuildReport report = Build(new[] { GuardianSceneBuilder.ScenePath }, "Builds/Windows/GuardianXR.exe", BuildTarget.StandaloneWindows64);
            ExitBatch(Succeeded(report) ? 0 : 1);
        }

        private static void WriteBridgeUrlFromArgs()
        {
            string[] args = Environment.GetCommandLineArgs();
            string url = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-bridgeUrl") url = args[i + 1];
            }
            string path = "Assets/Resources/GuardianBridgeUrl.txt";
            // Each build gets only the URL it was given: never one left over from an earlier build.
            if (AssetDatabase.LoadAssetAtPath<TextAsset>(path) != null)
            {
                AssetDatabase.DeleteAsset(path);
                Debug.Log("Guardian: removed the previous build's " + path);
            }
            if (url == null)
            {
                Debug.Log("Guardian: no -bridgeUrl given; the player defaults to " + GuardianConfig.DefaultUrl);
                return;
            }
            url = url.Trim();
            if (!GuardianConfig.IsWsUrl(url))
            {
                Debug.LogError("Guardian: -bridgeUrl is not a ws:// URL: " + url);
                ExitBatch(1);
                return;
            }
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");
            File.WriteAllText(path, url + "\n", new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            AssetDatabase.Refresh();
            Debug.Log("Guardian: wrote " + path);
        }

        private static BuildReport Build(string[] scenes, string location, BuildTarget target)
        {
            BuildReport report = null;
            try
            {
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = location,
                    target = target,
                    options = BuildOptions.None
                });
            }
            catch (Exception ex)
            {
                Debug.LogError("Guardian: BuildPlayer threw: " + ex.Message);
                return null;
            }
            LogReport(report);
            return report;
        }

        private static void LogReport(BuildReport report)
        {
            if (report == null)
            {
                Debug.LogError("Guardian: build produced no report.");
                return;
            }
            BuildSummary summary = report.summary;
            Debug.Log("Guardian build result=" + summary.result
                + " size=" + summary.totalSize
                + " errors=" + summary.totalErrors
                + " warnings=" + summary.totalWarnings
                + " path=" + summary.outputPath);
            BuildStep[] steps = report.steps;
            for (int i = 0; i < steps.Length; i++)
            {
                BuildStepMessage[] messages = steps[i].messages;
                for (int m = 0; m < messages.Length; m++)
                {
                    if (messages[m].type == LogType.Error || messages[m].type == LogType.Exception)
                        Debug.LogError(steps[i].name + ": " + messages[m].content);
                }
            }
        }

        private static bool Succeeded(BuildReport report)
        {
            return report != null && report.summary.result == BuildResult.Succeeded;
        }

        private static void ExitBatch(int code)
        {
            if (Application.isBatchMode)
                EditorApplication.Exit(code);
        }
    }
}
