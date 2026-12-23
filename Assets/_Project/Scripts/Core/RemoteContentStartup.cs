using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using KingdomIdle.MageTower;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace Scripts.Core
{
    internal static class RemoteContentStartup
    {
        private const string BadgeRoute = "/release_by_badge/";
        private const string EntryPath = "/entry_by_path/content/?path=";
        private const string TestBadge = "latest";
        private const string TestDeviceFile = "ccd-test-device";
        private const string RemoteLabel = "Remote";

        private static readonly SemaphoreSlim Preparation = new(1);
        private static ResourceLocatorInfo _catalogInfo;
        private static string _badgeRoot;
        private static string _badge;

        internal static async UniTask<string> PrepareAsync(
            Func<long, UniTask> confirm, Action<long, long> progress, CancellationToken cancellationToken)
        {
            await Preparation.WaitAsync(cancellationToken);
            try
            {
                if (_catalogInfo == null)
                {
                    var locator = await Complete(Addressables.InitializeAsync(false), cancellationToken);
                    var info = Addressables.GetLocatorInfo(locator);
#if UNITY_EDITOR
                    if (info == null || !info.CanUpdateContent)
                        Debug.LogWarning("실제 CCD 검증에는 Addressables의 Use Existing Build와 호환 빌드가 필요합니다.");
#endif
                    if (info == null || !info.CanUpdateContent)
                        throw new RemoteContentStartupException(true);

                    ConfigureBadge(info.HashLocation.InternalId);
                    // 원격 카탈로그 해시가 없거나 비어 있으면 타이틀 화면에서 다시 시도할 수 있도록 오류를 전달한다.
                    if (info.HashLocation.Data is ProviderLoadRequestOptions options)
                        options.IgnoreFailures = false;
                    _catalogInfo = info;
                }

                var updates = await Complete(Addressables.CheckForCatalogUpdates(false), cancellationToken);
                if (updates.Count > 0)
                {
                    bool updatingMain = updates.Contains(_catalogInfo.Locator.LocatorId);
                    string previousHash = _catalogInfo.LocalHash;
                    await Complete(Addressables.UpdateCatalogs(updates, false), cancellationToken);
                    // 갱신 도중 원격 해시가 사라지면 어드레서블이 로컬 카탈로그를 다시 사용할 수 있어 해시가 바뀌었는지 확인한다.
                    if (updatingMain && _catalogInfo.LocalHash == previousHash)
                        throw new RemoteContentStartupException(true);
                }

                long bytes = await Complete(Addressables.GetDownloadSizeAsync(RemoteLabel), cancellationToken, false);
                Debug.Log($"[RemoteContent] badge={_badge} hash={_catalogInfo.LocalHash} downloadBytes={bytes}");
                if (bytes > 0)
                {
                    await confirm(bytes);
                    cancellationToken.ThrowIfCancellationRequested();
                    await Download(bytes, progress, cancellationToken);
                    if (await Complete(Addressables.GetDownloadSizeAsync(RemoteLabel), cancellationToken, false) != 0)
                        throw new RemoteContentStartupException(false);
                }

                await Complete(Addressables.CleanBundleCache(), cancellationToken, false);
                string hash = _catalogInfo.LocalHash;
                await RemoteSkillContent.PrepareAsync(hash, cancellationToken);
                string url = _badgeRoot + _badge + EntryPath + ContentVersion.FileName;
                using var request = UnityWebRequest.Get(url);
                request.timeout = 20;
                request.SetRequestHeader("Cache-Control", "no-cache");
                await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);
                string version = ContentVersion.Read(request.downloadHandler.text, hash, MageSkillRules.RegisteredIds);
                Debug.Log($"[RemoteContent] ready badge={_badge} hash={hash} version={version}");
                return version;
            }
            finally
            {
                Preparation.Release();
            }
        }
        
        private static void ConfigureBadge(string hashUrl)
        {
            var endpoint = Regex.Match(hashUrl ?? string.Empty, @"\A(?<bucket>https://[^/?#]+/[^?#]+)" + BadgeRoute
                + @"(?<badge>[^/?#]+)" + Regex.Escape(EntryPath));
            if (!endpoint.Success || !hashUrl.EndsWith(".hash", StringComparison.Ordinal))
                throw new RemoteContentStartupException(true);

            _badge = endpoint.Groups["badge"].Value;
            _badgeRoot = endpoint.Groups["bucket"].Value + BadgeRoute;
            if (!File.Exists(Path.Combine(Application.persistentDataPath, TestDeviceFile))) return;

            _badge = TestBadge;
            Addressables.InternalIdTransformFunc = UseTestBadge;
        }

        private static string UseTestBadge(IResourceLocation location)
        {
            string id = location.InternalId;
            if (!id.StartsWith(_badgeRoot, StringComparison.Ordinal)) return id;
            int entry = id.IndexOf(EntryPath, _badgeRoot.Length, StringComparison.Ordinal);
            if (entry < 0) return id;

            // 이전 카탈로그의 번들 주소에는 운영 배지가 남아 있을 수 있어 시험 배지로 바꾼다.
            return _badgeRoot + TestBadge + id.Substring(entry);
        }

        private static async UniTask<T> Complete<T>(AsyncOperationHandle<T> handle, CancellationToken cancellationToken,
            bool checkingCatalog = true)
        {
            try
            {
                await handle.Task;
                cancellationToken.ThrowIfCancellationRequested();
                if (handle.Status != AsyncOperationStatus.Succeeded)
                    throw new RemoteContentStartupException(checkingCatalog, handle.OperationException);
                return handle.Result;
            }
            finally
            {
                if (handle.IsValid()) Addressables.Release(handle);
            }
        }

        private static async UniTask Download(long bytes, Action<long, long> progress, CancellationToken cancellationToken)
        {
            var download = Addressables.DownloadDependenciesAsync(RemoteLabel, false);
            try
            {
                while (!download.IsDone)
                {
                    if (!cancellationToken.IsCancellationRequested)
                        progress(download.GetDownloadStatus().DownloadedBytes, bytes);
                    await UniTask.Yield();
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (download.Status != AsyncOperationStatus.Succeeded)
                    throw new RemoteContentStartupException(false, download.OperationException);
                progress(bytes, bytes);
            }
            finally
            {
                if (download.IsValid()) Addressables.Release(download);
            }
        }
    }

    internal sealed class RemoteContentStartupException : Exception
    {
        internal bool CheckingCatalog { get; }

        internal RemoteContentStartupException(bool checkingCatalog, Exception inner = null)
            : base(checkingCatalog ? "Could not verify the remote catalog." : "Could not prepare resource bundles.", inner)
        {
            CheckingCatalog = checkingCatalog;
        }
    }
}
