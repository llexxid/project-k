using System;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using KingdomIdle.MageTower;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace Scripts.Core
{
    internal static class RemoteContentStartup
    {
        private const string BadgeRoute = "/release_by_badge/";
        private const string EntryPath = "/entry_by_path/content/?path=";
        private const string RemoteLabel = "Remote";

        private static readonly SemaphoreSlim Preparation = new(1);
        private static ResourceLocatorInfo _catalogInfo;
        private static string _manifestUrl;
        internal static string LoadedChannel { get; private set; }

        internal static async UniTask<string> PrepareAsync(string channel,
            Func<long, UniTask> confirm, Action<long, long> progress, CancellationToken cancellationToken)
        {
            await Preparation.WaitAsync(cancellationToken);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                CheckChannel(LoadedChannel, channel);
                if (_catalogInfo == null)
                {
                    // 로그아웃해도 Addressables의 초기화와 카탈로그는 프로세스에 남는다.
                    LoadedChannel = channel;
                    Addressables.InternalIdTransformFunc = location => BadgeUrl(location.InternalId, channel);
                    var locator = await Complete(Addressables.InitializeAsync(false), cancellationToken);
                    var info = Addressables.GetLocatorInfo(locator);
                    if (info == null || !info.CanUpdateContent)
                        throw new RemoteContentStartupException(true);

                    _manifestUrl = ManifestUrl(info.HashLocation.InternalId, channel);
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
                    // 새 카탈로그와 같은 내부 이름을 쓰는 이전 스킬 번들을 먼저 해제한다.
                    if (updatingMain) RemoteSkillContent.Reset();
                    await Complete(Addressables.UpdateCatalogs(updates, false), cancellationToken);
                    // 갱신 도중 원격 해시가 사라지면 어드레서블이 로컬 카탈로그를 다시 사용할 수 있어 해시가 바뀌었는지 확인한다.
                    if (updatingMain && _catalogInfo.LocalHash == previousHash)
                        throw new RemoteContentStartupException(true);
                }

                long bytes = await Complete(Addressables.GetDownloadSizeAsync(RemoteLabel), cancellationToken, false);
                Debug.Log($"[RemoteContent] badge={channel} hash={_catalogInfo.LocalHash} downloadBytes={bytes}");
                if (bytes > 0)
                {
                    await confirm(bytes);
                    cancellationToken.ThrowIfCancellationRequested();
                    await Download(bytes, progress, cancellationToken);
                    if (await Complete(Addressables.GetDownloadSizeAsync(RemoteLabel), cancellationToken, false) != 0)
                        throw new RemoteContentStartupException(false);
                }

                string hash = _catalogInfo.LocalHash;
                await RemoteSkillContent.PrepareAsync(hash, cancellationToken);
                if (!RemoteSkillContent.Ready) throw new RemoteContentStartupException(true);
                using var request = UnityWebRequest.Get(_manifestUrl);
                request.timeout = 20;
                request.SetRequestHeader("Cache-Control", "no-cache");
                await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);
                string version = ContentVersion.Read(request.downloadHandler.text, hash, MageSkillRules.RegisteredIds);
                Debug.Log($"[RemoteContent] ready badge={channel} hash={hash} version={version}");
                return version;
            }
            finally
            {
                Preparation.Release();
            }
        }

        internal static void CheckChannel(string loaded, string channel)
        {
            if (channel is not ("Remote" or "Test")) throw new RemoteContentStartupException(true);
            if (loaded != null && loaded != channel) throw new ChannelChangedException();
        }

        internal static string BadgeUrl(string id, string channel)
        {
            int route = id.IndexOf(BadgeRoute, StringComparison.Ordinal);
            if (route < 0) return id;
            int start = route + BadgeRoute.Length;
            int entry = id.IndexOf(EntryPath, start, StringComparison.Ordinal);
            if (entry <= start || !id.StartsWith("https://", StringComparison.Ordinal))
                throw new RemoteContentStartupException(true);
            return id.Substring(0, start) + channel + id.Substring(entry);
        }

        internal static string ManifestUrl(string hashUrl, string channel)
        {
            string url = BadgeUrl(hashUrl, channel);
            var endpoint = Regex.Match(url, @"\Ahttps://[^/?#]+/[^?#]+" + BadgeRoute + channel + Regex.Escape(EntryPath));
            if (!endpoint.Success || !url.EndsWith(".hash", StringComparison.Ordinal))
                throw new RemoteContentStartupException(true);
            return endpoint.Value + ContentVersion.FileName;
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

    internal sealed class ChannelChangedException : Exception { }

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
