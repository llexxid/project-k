using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.Networking;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace Scripts.Core
{
    internal static class RemoteContentStartup
    {
        private const string Bucket =
            "https://6b4fd624-cf3e-4e97-981a-c0f38d984bf4.client-api.unity3dusercontent.com/client_api/v1/environments/production/buckets/eb191b71-d80d-4333-8d3e-b3ffc04f28be";
        private const string EntryPath = "/entry_by_path/content/?path=";
        private const string ProductionBadge = "Remote";
        private const string TestBadge = "latest";
        private const string TestDeviceFile = "ccd-test-device";
        private const string RemoteLabel = "Remote";

        private static readonly SemaphoreSlim Preparation = new(1);
        private static IResourceLocator _catalog;
        private static IResourceLocator _preparedCatalog;
        private static string _preparedHash;
        private static IResourceLocation _hashLocation;
        private static string _badge;
        private static string _release;

        // Used by the Addressables profile. Catalog and bundle URLs stay identical across content updates.
        public static string RemoteLoadPath => Bucket + "/release_by_badge/" + ProductionBadge + EntryPath;

        private static string ReleasePath(string release) => Bucket + "/releases/" + release + EntryPath;

        [Serializable]
        private sealed class ReleaseResponse
        {
            public string releaseid;
        }

        internal static async UniTask PrepareAsync(
            Func<long, UniTask> confirm, Action<long, long> progress, CancellationToken cancellationToken)
        {
#if UNITY_EDITOR
            if (Application.isEditor) return;
#endif
            await Preparation.WaitAsync(cancellationToken);
            try
            {
                if (_catalog != null) return;
                _badge ??= File.Exists(Path.Combine(Application.persistentDataPath, TestDeviceFile))
                    ? TestBadge : ProductionBadge;
                if (_hashLocation == null)
                {
                    _preparedCatalog = await Complete(Addressables.InitializeAsync(false), cancellationToken);
                    var initial = Addressables.GetLocatorInfo(_preparedCatalog);
                    if (initial == null || !initial.CanUpdateContent)
                        throw new InvalidOperationException("The player has no updatable Addressables catalog.");
                    _hashLocation = initial.HashLocation;
                }

                string release = await ReadBadge(cancellationToken);
                Addressables.InternalIdTransformFunc = PinToRelease;
                while (true)
                {
                    _release = release;
                    string hash = await SelectCatalog(cancellationToken);
                    if (!_preparedCatalog.Locate(RemoteLabel, typeof(object), out var locations) || locations.Count == 0)
                        throw new InvalidOperationException("The selected catalog has no Remote entries.");

                    long bytes = await Complete(Addressables.GetDownloadSizeAsync(locations), cancellationToken);
                    Debug.Log($"[RemoteContent] badge={_badge} release={_release} hash={hash} downloadBytes={bytes}");
                    if (bytes > 0)
                    {
                        await confirm(bytes);
                        cancellationToken.ThrowIfCancellationRequested();
                        await Download(locations, bytes, progress, cancellationToken);
                    }
                    if (await Complete(Addressables.GetDownloadSizeAsync(locations), cancellationToken) != 0)
                        throw new RemoteContentStartupException(false);

                    release = await ReadBadge(cancellationToken);
                    if (release != _release) continue;

                    await Complete(Addressables.CleanBundleCache(new[] { _preparedCatalog.LocatorId }), cancellationToken);
                    ClearSupersededVersions(_preparedCatalog);
                    _catalog = _preparedCatalog;
                    Debug.Log($"[RemoteContent] ready badge={_badge} release={_release}");
                    return;
                }
            }
            finally
            {
                Preparation.Release();
            }
        }

        private static async UniTask<string> ReadBadge(CancellationToken cancellationToken)
        {
            byte[] payload = await Read(Bucket + "/release_by_badge/" + _badge + "/", cancellationToken);
            string json = Encoding.UTF8.GetString(payload);
            var response = JsonUtility.FromJson<ReleaseResponse>(json);
            if (!Guid.TryParseExact(response?.releaseid, "D", out var release) || release == Guid.Empty)
                throw new RemoteContentStartupException(true);
            return release.ToString("D");
        }

        private static async UniTask<string> SelectCatalog(CancellationToken cancellationToken)
        {
            string hashUrl = Addressables.ResourceManager.TransformInternalId(_hashLocation);
            if (!hashUrl.StartsWith(ReleasePath(_release), StringComparison.Ordinal) ||
                !hashUrl.EndsWith(".hash", StringComparison.Ordinal))
                throw new InvalidOperationException("The player catalog uses an unexpected CCD endpoint.");
            string expected = Encoding.UTF8.GetString(await Read(hashUrl, cancellationToken)).Trim();
            if (!Guid.TryParseExact(expected, "N", out var hash) || hash == Guid.Empty)
                throw new RemoteContentStartupException(true);

            if (_preparedHash == expected) return expected;

            var catalogDirectory = Path.Combine(Application.persistentDataPath, "ccd-catalogs");
            var catalogFile = Path.Combine(catalogDirectory, expected + ".bin");
            if (!File.Exists(catalogFile) || Hash128.Compute(File.ReadAllBytes(catalogFile)).ToString() != expected)
            {
                string catalogUrl = hashUrl.Substring(0, hashUrl.Length - ".hash".Length) + ".bin";
                byte[] catalog = await Read(catalogUrl, cancellationToken);
                if (Hash128.Compute(catalog).ToString() != expected)
                    throw new RemoteContentStartupException(true);
                Directory.CreateDirectory(catalogDirectory);
                File.WriteAllBytes(catalogFile, catalog);
            }

            // The verified local file cannot silently fall back to a prior remote catalog.
            var existing = Addressables.ResourceLocators.ToArray();
            var candidate = await Complete(Addressables.LoadContentCatalogAsync(catalogFile, false), CancellationToken.None);
            foreach (var locator in Addressables.ResourceLocators.Except(existing).ToArray())
                if (locator != candidate) Addressables.RemoveResourceLocator(locator);
            Addressables.RemoveResourceLocator(_preparedCatalog);
            _preparedCatalog = candidate;
            _preparedHash = expected;
            cancellationToken.ThrowIfCancellationRequested();
            return expected;
        }

        private static string PinToRelease(IResourceLocation location)
        {
            string id = location.InternalId;
            string remotePath = RemoteLoadPath;
            if (!id.StartsWith(remotePath, StringComparison.Ordinal)) return id;
            string file = id.Substring(remotePath.Length).TrimStart('/');
            return ReleasePath(_release) + Uri.EscapeDataString(file);
        }

        private static async UniTask<byte[]> Read(string url, CancellationToken cancellationToken)
        {
            using var request = UnityWebRequest.Get(url);
            request.timeout = 20;
            request.SetRequestHeader("Cache-Control", "no-cache");
            try
            {
                await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);
                return request.downloadHandler.data;
            }
            catch (UnityWebRequestException ex)
            {
                Debug.LogWarning($"[RemoteContent] CCD request failed (HTTP {request.responseCode}) {url}");
                throw new RemoteContentStartupException(true, ex);
            }
        }

        private static async UniTask<T> Complete<T>(AsyncOperationHandle<T> handle, CancellationToken cancellationToken)
        {
            try
            {
                await handle.Task;
                cancellationToken.ThrowIfCancellationRequested();
                if (handle.Status != AsyncOperationStatus.Succeeded)
                    throw new RemoteContentStartupException(true, handle.OperationException);
                return handle.Result;
            }
            finally
            {
                if (handle.IsValid()) Addressables.Release(handle);
            }
        }

        private static async UniTask Download(IList<IResourceLocation> locations, long bytes,
            Action<long, long> progress, CancellationToken cancellationToken)
        {
            var download = Addressables.DownloadDependenciesAsync(locations);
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

        private static void ClearSupersededVersions(IResourceLocator locator)
        {
            var keep = new Dictionary<string, HashSet<Hash128>>(StringComparer.Ordinal);
            foreach (var location in locator.AllLocations)
            {
                if (location.Data is not AssetBundleRequestOptions options ||
                    !location.InternalId.StartsWith(RemoteLoadPath, StringComparison.Ordinal) ||
                    string.IsNullOrEmpty(options.Hash)) continue;

                if (!keep.TryGetValue(options.BundleName, out var hashes))
                    keep[options.BundleName] = hashes = new HashSet<Hash128>();
                hashes.Add(Hash128.Parse(options.Hash));
            }
            var cached = new List<Hash128>();
            foreach (var entry in keep)
            {
                cached.Clear();
                Caching.GetCachedVersions(entry.Key, cached);
                foreach (var hash in cached)
                    if (!entry.Value.Contains(hash)) Caching.ClearCachedVersion(entry.Key, hash);
            }
        }

        internal static AsyncOperationHandle<GameObject> LoadStagePrefab(string key)
        {
            if (_catalog == null) return Addressables.LoadAssetAsync<GameObject>(key);
            if (!_catalog.Locate(key, typeof(GameObject), out var matches) || matches.Count != 1)
                throw new InvalidOperationException($"Expected one prefab at Addressables key {key}.");
            var location = matches[0];
            if (_badge == TestBadge && location.HasDependencies)
            {
                var dependencies = new List<string>();
                foreach (var dependency in location.Dependencies)
                    if (dependency.Data is AssetBundleRequestOptions)
                        dependencies.Add(Addressables.ResourceManager.TransformInternalId(dependency));
                Debug.Log($"[RemoteContent] release={_release} request={key} loaded={location.PrimaryKey} bundles={string.Join(", ", dependencies)}");
            }
            return Addressables.LoadAssetAsync<GameObject>(location);
        }
    }

    internal sealed class RemoteContentStartupException : Exception
    {
        internal bool CheckingRelease { get; }

        internal RemoteContentStartupException(bool checkingRelease, Exception inner = null)
            : base(checkingRelease ? "Could not verify the remote release." : "Could not download resource bundles.", inner)
        {
            CheckingRelease = checkingRelease;
        }
    }
}
