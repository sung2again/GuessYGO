using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using YooAsset;

namespace GuessYGO
{
    internal sealed class GameResources : IDisposable
    {
        internal const string PackageName = "GuessYGO";
        private readonly List<AssetHandle> homeAssets = new List<AssetHandle>();
        private ResourceDownloaderOperation downloader;
        public ResourcePackage Package { get; private set; }
        public Font BodyFont { get; private set; }
        public Font DisplayFont { get; private set; }
        public Texture2D Illustration { get; private set; }
        public CardPool Snapshot { get; private set; }
        public bool BackgroundFinished { get; private set; }

        public IEnumerator Prepare(string remoteUrl, Action<string, float> report)
        {
            if (!YooAssets.IsInitialized)
                YooAssets.Initialize();
            if (!YooAssets.TryGetPackage(PackageName, out var package))
                package = YooAssets.CreatePackage(PackageName);
            Package = package;
            while (package.InitializeStatus == EOperationStatus.Processing)
                yield return null;
            if (package.InitializeStatus != EOperationStatus.Succeeded)
            {
                var init = package.InitializePackageAsync(CreateOptions(remoteUrl));
                yield return init;
                Check(init);
            }

            var version = package.RequestPackageVersionAsync(new RequestPackageVersionOptions(true, 8));
            yield return version;
            string versionKey = "GuessYGO.ReadyPackage." + remoteUrl;
            string selected = version.PackageVersion;
            if (version.Status != EOperationStatus.Succeeded)
            {
                selected = string.IsNullOrEmpty(remoteUrl) ? "" : PlayerPrefs.GetString(versionKey);
                if (string.IsNullOrEmpty(selected))
                    Check(version);
                Debug.LogWarning("资源服务器无法访问，使用已缓存版本 " + selected);
            }

            var manifest = package.LoadPackageManifestAsync(new LoadPackageManifestOptions(selected, 15));
            yield return manifest;
            Check(manifest);

            downloader = package.CreateResourceDownloader(new ResourceDownloaderOptions("Startup", 3, 2));
            downloader.StartDownload();
            while (!downloader.IsDone)
            {
                if (downloader.TotalDownloadBytes > 0)
                    report("下载中", downloader.Progress);
                yield return null;
            }
            Check(downloader);
            downloader = null;
            report("加载中", 1);
            yield return null;

            AssetHandle body = Load<Font>("NotoSansSC-Regular");
            AssetHandle display = Load<Font>("BarlowCondensed-SemiBold");
            AssetHandle snapshot = Load<TextAsset>("PopularCards");
            // Older remote manifests have no card illustration. Use the built-in card back there.
            AssetHandle illustration = package.IsLocationValid("HomeCards") ? Load<Texture2D>("HomeCards") : null;
            yield return body;
            yield return display;
            yield return snapshot;
            if (illustration != null)
                yield return illustration;
            BodyFont = Read<Font>(body);
            DisplayFont = Read<Font>(display);
            Illustration = illustration?.AssetObject as Texture2D;
            Snapshot = JsonUtility.FromJson<CardPool>(Read<TextAsset>(snapshot).text);
            if (Snapshot?.cards == null || Snapshot.cards.Length < RoomGame.RoomPoolSize)
                throw new InvalidOperationException("内置卡池不完整。");
            snapshot.Release();
            homeAssets.Remove(snapshot);
            if (!string.IsNullOrEmpty(remoteUrl))
            {
                PlayerPrefs.SetString(versionKey, selected);
                PlayerPrefs.Save();
            }
        }

        public IEnumerator DownloadRemaining()
        {
            downloader = Package.CreateResourceDownloader(new ResourceDownloaderOptions(2, 2));
            downloader.StartDownload();
            yield return downloader;
            BackgroundFinished = true;
            if (downloader.Status != EOperationStatus.Succeeded)
                Debug.LogWarning("后台资源下载未完成：" + downloader.Error);
            downloader = null;
        }

        private static InitializePackageOptions CreateOptions(string remoteUrl)
        {
            if (!string.IsNullOrEmpty(remoteUrl))
            {
                var remote = new RemoteService(remoteUrl);
                return new HostPlayModeOptions
                {
                    CacheFileSystemParameters = FileSystemParameters.CreateDefaultSandboxFileSystemParameters(remote),
                    AutoUnloadBundleWhenUnused = true
                };
            }
#if UNITY_EDITOR
            var simulation = EditorSimulateBuildInvoker.Build(PackageName, (int)EBundleType.VirtualAssetBundle);
            var files = FileSystemParameters.CreateDefaultEditorFileSystemParameters(simulation.PackageRootDirectory);
            files.AddParameter(EFileSystemParameter.VirtualDownloadMode, true);
            files.AddParameter(EFileSystemParameter.VirtualDownloadSpeed, 4 * 1024 * 1024);
            return new EditorSimulateModeOptions { EditorFileSystemParameters = files, AutoUnloadBundleWhenUnused = true };
#else
            return new OfflinePlayModeOptions
            {
                BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters(),
                AutoUnloadBundleWhenUnused = true
            };
#endif
        }

        private sealed class RemoteService : IRemoteService
        {
            private readonly string root;
            public RemoteService(string root) => this.root = root.TrimEnd('/');
            public IReadOnlyList<string> GetRemoteUrls(string fileName) => new[] { root + "/" + fileName };
        }

        private AssetHandle Load<T>(string address) where T : UnityEngine.Object
        {
            var handle = Package.LoadAssetAsync<T>(address);
            homeAssets.Add(handle);
            return handle;
        }

        private static T Read<T>(AssetHandle handle) where T : UnityEngine.Object
        {
            if (handle.Status != EOperationStatus.Succeeded || !(handle.AssetObject is T asset))
                throw new InvalidOperationException(handle.Error);
            return asset;
        }

        private static void Check(AsyncOperationBase operation)
        {
            if (operation.Status != EOperationStatus.Succeeded)
                throw new InvalidOperationException(operation.Error);
        }

        public void Dispose()
        {
            if (downloader != null && !downloader.IsDone)
                downloader.CancelDownload();
            downloader = null;
            foreach (AssetHandle handle in homeAssets)
                if (handle.IsValid)
                    handle.Release();
            homeAssets.Clear();
        }
    }
}
