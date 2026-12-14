using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ISA.World.Editor
{
    /// <summary>
    /// 配布用の Windows 版を作る(Builds/Release/game)。同じ exe が -server で専用サーバーにもなる。
    /// バッチ: -executeMethod ISA.World.Editor.ReleaseBuilder.Build -releaseVersion v0.2.0
    /// </summary>
    public static class ReleaseBuilder
    {
        public const string Exe = "ISA JTS.exe";

        [MenuItem("ISA/Build/Release (Windows)")]
        public static void Menu() => Make(PlayerSettings.bundleVersion);

        public static void Build()
        {
            string version = PlayerSettings.bundleVersion;
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == "-releaseVersion") version = a[i + 1];
            bool ok = Make(version);
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Make(string version)
        {
            version = version.TrimStart('v', 'V');
            PlayerSettings.bundleVersion = version;
            PlayerSettings.productName = "ISA JTS";
            PlayerSettings.companyName = "ISA";
            PlayerSettings.runInBackground = true;   // ホスト・サーバーは裏でも止めない
            string dir = Path.GetFullPath("Builds/Release/game");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);

            var scenes = new System.Collections.Generic.List<string>();
            foreach (var s in EditorBuildSettings.scenes) if (s.enabled) scenes.Add(s.path);
            scenes.RemoveAll(p => p != NetSceneBuilder.ScenePath);
            scenes.Insert(0, NetSceneBuilder.ScenePath);

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = Path.Combine(dir, Exe),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            bool ok = report.summary.result == BuildResult.Succeeded;
            if (ok)
            {
                File.WriteAllText(Path.Combine(dir, "version.txt"), "v" + version);
                foreach (string d in Directory.GetDirectories(dir, "*_BurstDebugInformation_DoNotShip")) Directory.Delete(d, true);
            }
            Debug.Log($"[RELEASE] v{version} {report.summary.result}, {report.summary.totalSize / 1048576} MB, {report.summary.totalErrors} errors -> {dir}");
            return ok;
        }
    }
}
