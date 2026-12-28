using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Scripts.Core.Manager;
using Scripts.Core.SO;
using Scripts.Core.Utils;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using KingdomIdle.UGUI;
using KingdomIdle.UI;

namespace Scripts.Core
{
    public class LoadManager : MonoBehaviour
    {
        public static LoadManager Instance;
        public event Action<eSceneType> SceneLoadStarted;
        public event Action<eSceneType> SceneLoadFinished;
        public event Action<eSceneType, float> SceneLoadProgress;

        //씬 , 스테이지와 관련된 몬스터, SFX,VFX정보들
        [SerializeField] MonsterMetaSO _monsterMetaDataSO;
        [SerializeField] SceneSFXMetaSO _sceneSFXMetaSO;
        [SerializeField] SceneVFXMetaSO _sceneVFXMetaSO;

        [Header("Scene Name Mapping")] 
        [SerializeField] private string bootstrapSceneName = "bootstrap";
        [SerializeField] private string titleSceneName = "title";
        [SerializeField] private string mainSceneName = "main";
        [SerializeField] private string dungeonSceneName = "dungeon";
        
        private readonly List<AsyncOperationHandle> _effectHandles = new();
        private readonly Dictionary<ulong, UniTask> _stageResourceCaches = new();
        private CancellationTokenSource _loadStageToken;
        private bool _isSceneLoading; //중복로딩 방지 플래그
        private LoadingController.Transition _sceneOwner;
        internal bool IsSceneLoading => _isSceneLoading;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
                Init();
                DontDestroyOnLoad(gameObject);
                return;
            }

            Destroy(gameObject);
        }
        void Init()
        {
            _loadStageToken = new CancellationTokenSource();

            _monsterMetaDataSO.Init();
            _sceneSFXMetaSO.Init();
            _sceneVFXMetaSO.Init();
        }
        private void OnDestroy()
        {
            _sceneOwner?.Cancel();
            _loadStageToken?.Cancel();
            _loadStageToken?.Dispose();
            _loadStageToken = null;
            ReleaseEffects();
        }

        #region 1. 공용 API
        public void LoadScene(eSceneType type) => LoadAsyncScene(type);

        public void LoadAsyncScene(eSceneType type) => LoadingScene(RequireReadyScene(type)).Forget();

        internal void RouteActiveScene(eSceneType type) => LoadingScene(RequireReadyScene(type), alreadyActive: true).Forget();

        public void ReloadCurrentScene()
        {
            var current = SceneManager.GetActiveScene().name;
            if (current == mainSceneName) LoadAsyncScene(eSceneType.main);
            else if (current == titleSceneName) LoadAsyncScene(eSceneType.title);
            else if (current == dungeonSceneName) LoadAsyncScene(eSceneType.dungeon);
            else SceneManager.LoadScene(current);
        }

        private static eSceneType RequireReadyScene(eSceneType type)
        {
            if ((type == eSceneType.main || type == eSceneType.dungeon) &&
                (Scripts.Core.Manager.NetworkManager.Instance == null || !Scripts.Core.Manager.NetworkManager.Instance.IsGameDataReady))
                return eSceneType.title;
            return type;
        }
        /// <summary>
        /// 스테이지 전환 시 다음 스테이지 그룹에 필요한 리소스를 준비한 뒤 콜백을 호출한다.
        /// 씬은 바꾸지 않고 스테이지 그룹의 몬스터/SFX/VFX 리소스만 갱신한다.
        /// </summary>
        internal UniTask LoadStage(eStage nextStage) =>
            GetOrPreloadStageResources(StageParser.GetResourceGroupId(nextStage)).AttachExternalCancellation(_loadStageToken.Token);
        #endregion

        #region 2. 최상위 로딩 진입점
        private async UniTask LoadingScene(eSceneType type, bool alreadyActive = false)
        {
            if (_isSceneLoading) return;
            bool main = type == eSceneType.main;
            bool first = alreadyActive || SceneManager.GetActiveScene().name == bootstrapSceneName;
            var owner = _sceneOwner = UIManager.Instance.Loading.BeginTransition(immediate: first, trackAccount: main);
            _isSceneLoading = true;
            try
            {
                await owner.CoverAsync();
                StageManager.Instance?.LeaveStageScene();
                ReleaseHandle();
                SceneLoadStarted?.Invoke(type);
                await LoadSceneResources(type, owner.Token);
                if (main) await KingdomIdle.Combat.CombatAudio.PrepareAsync(owner.Token);
                if (!owner.IsCurrent) throw new OperationCanceledException();
                if (!alreadyActive)
                {
                    // 이미 시작한 Unity 씬 활성화는 취소할 수 없으므로 끝날 때까지 중복 요청을 막는다.
                    await SceneManager.LoadSceneAsync(GetSceneName(type)).ToUniTask();
                }

                if (!owner.IsCurrent) throw new OperationCanceledException();
                SceneLoadProgress?.Invoke(type, 1f);
                SceneLoadFinished?.Invoke(type);
                var ui = UIManager.Instance;
                if (main)
                {
                    if (ui.ActiveScreenId != UIScreenId.Main || ui.ActiveMain == null || ui.HudTop == null || GameManager.Instance == null)
                        throw new InvalidOperationException("Main HUD or GameManager is missing.");
                    await UniTask.NextFrame(cancellationToken: owner.Token);
                    if (!owner.IsCurrent) throw new OperationCanceledException();
                    GameManager.Instance.HandleMainSceneReady(owner);
                }
                else
                {
                    if (type == eSceneType.title && (ui.ActiveScreenId != UIScreenId.Title ||
                        ui.LayerScreens.GetComponentInChildren<TitleScreenView>() == null))
                        throw new InvalidOperationException("Title screen is missing.");
                    _isSceneLoading = false;
                    await owner.RevealAsync();
                }
            }
            catch (OperationCanceledException) when (!owner.IsCurrent) { owner.Cancel(); }
            catch (Exception ex)
            {
                if (!owner.IsCurrent) return;
                Debug.LogError($"[LoadManager] Scene loading failed: {type}\n{ex}");
                owner.ShowError("화면을 준비하지 못했습니다.");
            }
            finally
            {
                if (_sceneOwner == owner) _isSceneLoading = false;
            }
        }
        #endregion

        #region 3. 리소스 준비
        private async UniTask LoadSceneResources(eSceneType type, CancellationToken token)
        {
            _sceneVFXMetaSO.TryGetVFXTypeList(type, out var effects);
            _sceneSFXMetaSO.TryGetSFXTypeList(type, out var sounds);
            var clips = sounds?.AsEnumerable() ?? Enumerable.Empty<eSFXType>();
            // 실제 재생하는 곡도 확인한다. 타이틀에는 별도의 효과음 목록이 없다.
            if (type == eSceneType.title) clips = clips.Append(eSFXType.TITLE);
            if (type == eSceneType.main) clips = clips.Append(eSFXType.BGM);

            var stage = type == eSceneType.main
                ? GetOrPreloadStageResources(StageParser.GetResourceGroupId(UserManager.Instance.GetUserCurrentStage()))
                : UniTask.CompletedTask;
            await UniTask.WhenAll(stage.AttachExternalCancellation(token), LoadEffects(effects, clips, token));
        }

        private UniTask GetOrPreloadStageResources(ulong resourceId)
        {
            if (_stageResourceCaches.TryGetValue(resourceId, out var ready)) return ready;
            var monsters = StageManager.Instance.GetStageMonsterTypes((eStage)resourceId);
            if (monsters == null || monsters.Count == 0)
                throw new InvalidOperationException($"No monster types for resourceId: {resourceId}");

            var effects = new List<eVFXType>();
            var sounds = new List<eSFXType>();
            foreach (var monster in monsters)
            {
                if (_monsterMetaDataSO.TryGetVFXList(monster, out var vfx)) effects.AddRange(vfx);
                if (_monsterMetaDataSO.TryGetSFXList(monster, out var sfx)) sounds.AddRange(sfx);
            }
            // 같은 그룹을 준비 중인 다른 전환도 완료와 실패를 함께 기다린다.
            ready = UniTask.WhenAll(StageManager.Instance.PreLoadAssets((eStage)resourceId),
                LoadEffects(effects, sounds, _loadStageToken.Token)).ToAsyncLazy().Task;
            _stageResourceCaches.Add(resourceId, ready);
            return ready;
        }

        private UniTask LoadEffects(IEnumerable<eVFXType> effects, IEnumerable<eSFXType> sounds, CancellationToken token) =>
            UniTask.WhenAll(
                LoadBatch<eVFXType, GameObject>(effects, VFXManager.Instance.CacheEffect, token),
                LoadBatch<eSFXType, AudioClip>(sounds.Where(id => !SFXManager.Instance.HasConfiguredMusic(id)),
                    SFXManager.Instance.CacheClip, token));

        private async UniTask LoadBatch<TId, TAsset>(IEnumerable<TId> ids, Action<TId, TAsset> cache, CancellationToken token)
            where TId : struct, Enum where TAsset : UnityEngine.Object
        {
            if (ids == null) return;
            var requested = ids.Distinct().ToDictionary(id => id.ToString());
            if (requested.Count == 0) return;
            var handle = Addressables.LoadAssetsAsync<TAsset>(requested.Keys, null, Addressables.MergeMode.Union);
            try
            {
                var assets = await handle.WithCancellation(token);
                token.ThrowIfCancellationRequested();
                CacheBatch(requested, assets, cache);
                _effectHandles.Add(handle);
            }
            catch
            {
                if (handle.IsValid()) Addressables.Release(handle);
                throw;
            }
        }

        // Union은 등록되지 않은 키를 건너뛰고 요청 순서와 다르게 반환할 수 있다.
        internal static void CacheBatch<TId, TAsset>(Dictionary<string, TId> requested, IList<TAsset> assets,
            Action<TId, TAsset> cache) where TAsset : UnityEngine.Object
        {
            if (assets == null || assets.Count != requested.Count)
                throw new InvalidOperationException($"Incomplete {typeof(TAsset).Name} batch: {assets?.Count ?? 0}/{requested.Count}");
            // 묶음 전체가 유효할 때만 공유 캐시를 갱신한다.
            var ids = new TId[assets.Count];
            for (int i = 0; i < assets.Count; i++)
            {
                var asset = assets[i];
                if (asset == null || !requested.Remove(asset.name, out ids[i]))
                    throw new InvalidOperationException($"Missing or unexpected {typeof(TAsset).Name}: {asset}");
                if (asset is GameObject prefab && !prefab.TryGetComponent<VFXEntity>(out _))
                    throw new InvalidOperationException($"Missing VFXEntity: {asset.name}");
                if (asset is AudioClip clip) SFXManager.RequireClip(clip, asset.name);
            }
            for (int i = 0; i < assets.Count; i++) cache(ids[i], assets[i]);
        }
        #endregion

        #region 4. 리소스 해제
        private void ReleaseHandle()
        {
            _loadStageToken.Cancel();
            _loadStageToken.Dispose();
            _loadStageToken = new CancellationTokenSource();
            _stageResourceCaches.Clear();
            SFXManager.Instance.ClearBatchCache();
            VFXManager.Instance.ClearBatchCache();
            ReleaseEffects();
            MonsterSpawner.Instance.Clear();
        }

        private void ReleaseEffects()
        {
            foreach (var handle in _effectHandles)
                if (handle.IsValid()) Addressables.Release(handle);
            _effectHandles.Clear();
        }
        #endregion

        #region 5. 유틸리티
        public string GetSceneName(eSceneType type)
                {
                    switch (type)
                    {
                        case eSceneType.bootstrap: return bootstrapSceneName;
                        case eSceneType.title: return titleSceneName;
                        case eSceneType.main: return mainSceneName;
                        case eSceneType.dungeon: return dungeonSceneName;
                        default:
                            return type.ToString();
                    }
                }
        #endregion
        
    }
}
