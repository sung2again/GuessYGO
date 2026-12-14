using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using YooAsset;
using YooAsset.Editor;

namespace GuessYGO.Editor
{
    public static class AndroidBuilder
    {
        private const string Menu = "GuessYGO/构建工具/";
        private const string Package = "GuessYGO";
        private const string Scene = "Assets/Scenes/MainScene.unity";
        private const string Output = "Builds/Android";
        private const string Pending = "GuessYGO.AndroidBuilder.Pending";
        private enum Job { None, All, Bundles, Apk }

        [MenuItem(Menu + "一键构建 Android APK", false, 1)]
        public static void Build() => Start(Job.All);

        [MenuItem(Menu + "构建 Android 资源包", false, 2)]
        public static void BuildBundles() => Start(Job.Bundles);

        [MenuItem(Menu + "仅构建 Android APK", false, 3)]
        public static void BuildApk() => Start(Job.Apk);

        [MenuItem(Menu + "打开构建输出目录", false, 4)]
        private static void OpenOutput()
        {
            Directory.CreateDirectory(Output);
            Application.OpenURL(new Uri(Path.GetFullPath(Output)).AbsoluteUri);
        }

        private static void Start(Job job)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || BuildPipeline.isBuildingPlayer)
                throw new BuildFailedException("请退出播放模式并等待编译或构建结束。");
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                throw new BuildFailedException("请先安装 Android Build Support、SDK、NDK 和 OpenJDK。");
            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
            {
                Run(job);
                return;
            }

            // Switching platforms reloads the editor assemblies before a Player can be built.
            if (Application.isBatchMode)
                throw new BuildFailedException("命令行构建请指定 -buildTarget Android。");
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
                throw new BuildFailedException("无法切换到 Android 平台。");
            SessionState.SetInt(Pending, (int)job);
        }

        [InitializeOnLoadMethod]
        private static void ResumeAfterSwitch()
        {
            var job = (Job)SessionState.GetInt(Pending, 0);
            if (job == Job.None)
                return;
            SessionState.EraseInt(Pending);
            EditorApplication.delayCall += () =>
            {
                if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
                    Start(job);
                else
                    Debug.LogError("Android 平台切换未完成，已停止构建。");
            };
        }

        private static void Run(Job job)
        {
            if (job != Job.Bundles && AssetDatabase.LoadAssetAtPath<SceneAsset>(Scene) == null)
                throw new BuildFailedException($"找不到入口场景 {Scene}");

            string stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
            var parameters = new LegacyBuildParameters
            {
                BuildOutputRoot = BundleBuilderHelper.GetDefaultBuildOutputRoot(),
                BundledFileRoot = BundleBuilderHelper.GetStreamingAssetsRoot(),
                BuildPipeline = nameof(LegacyBuildPipeline),
                BuildBundleType = (int)EBundleType.AssetBundle,
                BuildTarget = BuildTarget.Android,
                PackageName = Package,
                PackageVersion = stamp,
                EnableSharePackRule = true,
                VerifyBuildingResult = true,
                BundledCopyOption = EBundledCopyOption.ClearAndCopyAll,
                CompressOption = ECompressOption.LZ4
            };

            if (job != Job.Apk)
            {
                var result = new LegacyBuildPipeline().Run(parameters, true);
                if (!result.Success)
                    throw new BuildFailedException($"YooAsset 构建失败 {result.FailedTask}  {result.ErrorInfo}");
            }

            var hashes = CheckBundles(parameters, job == Job.Apk);
            if (job == Job.Bundles)
                return;

            string directory = $"{Output}/{stamp}";
            if (Directory.Exists(directory))
                throw new BuildFailedException($"构建输出目录已存在 {directory}");
            Directory.CreateDirectory(directory);
            string apk = $"{directory}/{Package}.apk";
            try
            {
                BuildPlayer(apk, job == Job.All ? BuildOptions.CleanBuildCache : BuildOptions.None);
                CheckApk(apk, hashes);
            }
            catch
            {
                // Keep failed builds out of the list of installable APKs.
                if (File.Exists(apk))
                    File.Move(apk, apk + ".failed");
                throw;
            }
            Debug.Log($"[GuessYGO] APK 构建成功，资源版本 {parameters.PackageVersion}，文件 {Path.GetFullPath(apk)}");
            if (!Application.isBatchMode)
                EditorUtility.RevealInFinder(apk);
        }

        private static Dictionary<string, string> CheckBundles(LegacyBuildParameters parameters, bool reuse)
        {
            string root = parameters.GetBundledRootDirectory();
            string versionName = YooAssetConfiguration.GetPackageVersionFileName(Package);
            string versionPath = Path.Combine(root, versionName);
            if (!File.Exists(versionPath))
                throw new BuildFailedException("缺少内置资源，请先使用“一键构建 Android APK”。");
            string version = File.ReadAllText(versionPath).Trim();
            if (!reuse && version != parameters.PackageVersion)
                throw new BuildFailedException("内置资源版本未更新。");
            parameters.PackageVersion = version;
            string reportPath = Path.Combine(parameters.GetPackageOutputDirectory(),
                YooAssetConfiguration.GetBuildReportFileName(Package, version));
            if (!File.Exists(reportPath))
                throw new BuildFailedException("缺少对应的 Android 资源构建报告，请重新构建资源包。");
            var report = BuildReport.Deserialize(File.ReadAllText(reportPath));
            if (report.Summary.BuildTarget != BuildTarget.Android || report.Summary.BuildPackageName != Package ||
                report.Summary.BuildPackageVersion != version || report.BundleInfos.Count == 0)
                throw new BuildFailedException("资源报告与 Android 内置包不匹配。");

            string manifest = YooAssetConfiguration.GetManifestBinaryFileName(Package, version);
            string hash = YooAssetConfiguration.GetPackageHashFileName(Package, version);
            var hashes = new Dictionary<string, string>();
            foreach (string name in new[] { versionName, manifest, hash, "BuiltinCatalog.bytes", "BuiltinCatalog.json" })
            {
                string path = Path.Combine(root, name);
                if (!File.Exists(path) || new FileInfo(path).Length == 0)
                    throw new BuildFailedException($"内置资源文件缺失或为空 {path}");
                hashes.Add(name, HashUtility.ComputeFileMD5(path));
            }
            if (HashUtility.ComputeFileCrc32(Path.Combine(root, manifest)) != File.ReadAllText(Path.Combine(root, hash)).Trim())
                throw new BuildFailedException("YooAsset 资源清单 CRC 校验失败。");
            foreach (var bundle in report.BundleInfos)
            {
                string path = Path.Combine(root, bundle.FileName);
                if (!File.Exists(path) || HashUtility.ComputeFileMD5(path) != bundle.FileHash)
                    throw new BuildFailedException($"内置资源缺失或损坏 {path}");
                hashes.Add(bundle.FileName, bundle.FileHash);
            }
            Debug.Log($"[GuessYGO] Android 资源校验通过，版本 {version}，共 {hashes.Count} 个文件。");
            return hashes;
        }

        private static void BuildPlayer(string apk, BuildOptions options)
        {
            bool appBundle = EditorUserBuildSettings.buildAppBundle;
            bool export = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            bool internet = PlayerSettings.Android.forceInternetPermission;
            try
            {
                EditorUserBuildSettings.buildAppBundle = false;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                PlayerSettings.Android.forceInternetPermission = true;
                var report = BuildPipeline.BuildPlayer(new[] { Scene }, apk, BuildTarget.Android, options);
                if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                    throw new BuildFailedException($"Android 构建未成功 {report.summary.result}，错误数 {report.summary.totalErrors}");
            }
            finally
            {
                EditorUserBuildSettings.buildAppBundle = appBundle;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = export;
                PlayerSettings.Android.forceInternetPermission = internet;
            }
        }

        private static void CheckApk(string apk, Dictionary<string, string> hashes)
        {
            // Incremental Gradle builds can retain obsolete files even after ClearAndCopyAll.
            string prefix = $"assets/{YooAssetConfiguration.GetYooFolderName()}/{Package}/";
            using var zip = ZipFile.OpenRead(apk);
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal) || entry.Name.Length == 0)
                    continue;
                string name = entry.FullName.Substring(prefix.Length);
                using var stream = entry.Open();
                if (!hashes.TryGetValue(name, out string expected) || HashUtility.ComputeMD5(stream) != expected)
                    throw new BuildFailedException($"APK 中有过期或异常资源 {name}，请使用一键构建。");
                hashes.Remove(name);
            }
            if (hashes.Count != 0)
                throw new BuildFailedException($"APK 缺少资源 {string.Join(", ", hashes.Keys)}");
        }
    }
}
