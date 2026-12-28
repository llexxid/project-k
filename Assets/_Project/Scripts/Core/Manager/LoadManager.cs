using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Scripts.Core.Manager;
using Scripts.Core.SO;
using Scripts.Core.Utils;
using UnityEngine;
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
        
        private AsyncOperationHandle<IList<GameObject>> _vfxSceneHandle;
        private AsyncOperationHandle<IList<AudioClip>> _sfxSceneHandle;
        
        private CancellationTokenSource _loadStageToken;
        private bool _isSceneLoading; //중복로딩 방지 플래그
        private Dictionary<ulong, StageResourceCache> _stageResourceCaches = new();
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
        public async UniTask LoadStage(eStage curStage, eStage nextStage, Action<eStage> onStageLoaded_callback)
        {
            ulong resourceId = StageParser.GetResourceGroupId(nextStage);

            await GetOrPreloadStageResources(resourceId).WaitUntilDone(_loadStageToken.Token);
            onStageLoaded_callback?.Invoke(nextStage);
        }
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
                var cache = LoadStageResources(type);
                LoadSceneResources(type);
                await WaitForLoadingResources(cache, owner.Token);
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

        #region 3. 리소스 요청 절차
        /// <summary> 씬에서 사용할 리소스 프리로딩 </summary>
        private void LoadSceneResources(eSceneType type)
        {
            //씬에 필요한 VFX,SFX 로딩
            List<eVFXType> sceneVfxList;
            List<eSFXType> sceneSfxList;
            //불러와야 할 리소스가 있으면 프리로드
            bool IsVFXLoadNeed = _sceneVFXMetaSO.TryGetVFXTypeList(type, out sceneVfxList);
            bool IsSFXLoadNeed = _sceneSFXMetaSO.TryGetSFXTypeList(type, out sceneSfxList);
            if (IsVFXLoadNeed)
                _vfxSceneHandle = VFXManager.Instance.PreLoadVFX((ulong)type, sceneVfxList.ToArray());
            if (IsSFXLoadNeed)
                _sfxSceneHandle = SFXManager.Instance.PreLoadSFX((ulong)type, sceneSfxList.ToArray());
        }
        /// <summary> 스테이지에서 사용할 리소스를 프리로드 </summary>
        private StageResourceCache LoadStageResources(eSceneType type)
        {
            if (type != eSceneType.main)
            {
                return null;
            }

            // 사용자의 현재 스테이지 정보를 가져와서 로딩 준비.
            eStage currentStage = UserManager.Instance.GetUserCurrentStage();
            ulong resourceId = StageParser.GetResourceGroupId(currentStage);

            return GetOrPreloadStageResources(resourceId);
        }
        /// <summary>
        /// 특정 스테이지에 필요한 몬스터, 몬스터 VFX, 몬스터 SFX리소스 로딩.
        /// 캐싱되어있으면 그대로 가지고 오고, 없으면 프리로딩
        /// </summary>
        /// <param name="resourceId">스테이지 그룹 ID</param>
        /// <returns> 해당 스테이지 그룹에 사용되는 리소스 묶음</returns>
        private StageResourceCache GetOrPreloadStageResources(ulong resourceId)
        {
            //해당 스테이지의 리소스가 캐싱되어 있었다면 그대로 반환
            if (_stageResourceCaches.TryGetValue(resourceId, out StageResourceCache oldCache))
                return oldCache;

            List<eMonsterType> monList = StageManager.Instance.GetStageMonsterTypes((eStage)resourceId);
            if (monList == null || monList.Count == 0)
                throw new InvalidOperationException($"No monster types for resourceId: {resourceId}");

            StageResourceCache cache = new StageResourceCache
            {
                MonsterLoadTask = StageManager.Instance.PreLoadAssets((eStage)resourceId).Preserve()
            };
            //몬스터들의 SFX 프리로딩
            if (TryGetSFXListIds(monList, out eSFXType[] sfxList))
            {
                Debug.Log("[MONSTER_SFX_Request]");
                cache.MonsterSfxHandle = SFXManager.Instance.PreLoadSFX(resourceId, sfxList);
            }
            //몬스터들의 VFX 프리로딩
            if (TryGetVFXListIds(monList, out eVFXType[] vfxList))
            {
                Debug.Log("[MONSTER_VFX_Request]");
                cache.MonsterVfxHandle = VFXManager.Instance.PreLoadVFX(resourceId, vfxList);
            }
            
            _stageResourceCaches.Add(resourceId, cache);
            return cache;
        }
        #endregion

        #region 4. 리소스 대기 절차
        /// <summary> 모든 리소스 로딩을 대기하는 메서드</summary>
        private async UniTask WaitForLoadingResources(StageResourceCache cache, CancellationToken token)
        {
            if (cache != null)
            {
                await cache.WaitUntilDone(token);
            }

            await WaitForEffects(_sfxSceneHandle, _vfxSceneHandle, token);
        }

        private static async UniTask WaitForEffects(AsyncOperationHandle<IList<AudioClip>> sound,
            AsyncOperationHandle<IList<GameObject>> effect, CancellationToken token)
        {
            while (sound.IsLoading() || effect.IsLoading()) await UniTask.Yield(token);
            token.ThrowIfCancellationRequested();
            RequireLoaded(sound);
            RequireLoaded(effect);

            static void RequireLoaded<T>(AsyncOperationHandle<IList<T>> handle)
            {
                // 설정된 음악처럼 Addressables 요청 자체가 없는 경우에는 기본 핸들이 온다.
                if (handle.Equals(default(AsyncOperationHandle<IList<T>>))) return;
                if (!handle.IsValid() || handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null ||
                    handle.Result.Count == 0 || handle.Result.Contains(default))
                    throw new InvalidOperationException($"Failed to load {typeof(T).Name} batch.", handle.IsValid() ? handle.OperationException : null);
            }
        }
        #endregion

        #region 6. 리소스 해제 절차
        /// <summary> 씬 변경등의 이유로 모든 리소스를 해제하는 메서드</summary>
        private void ReleaseHandle()
        {
            _loadStageToken.Cancel();
            _loadStageToken.Dispose();
            _loadStageToken = new CancellationTokenSource();
            /*
             * LoadManager가 추적 중인 씬 리소스 캐시를 모두 해제
             * Log : 기존 SFXManager.Instance.unloadSFXBatch((ulong)_curType) 처럼 특정 씬의 리소스만 제거하는 형식이나
             * 이 과정에서 핸들은 제거되었지만 실제 캐시들은 제거되지 않는 형식이어서 일단 전부 제거로 수정함
             * 해당 ReleaseHandle()은 씬 변경등 전체 리소스를 제거할 소요가 있을 부분이기 때문으로 판단
             */
            //LoadManager가 추적 중인 스테이지 리소스 캐시를 모두 해제
            foreach ((ulong resourceId, StageResourceCache cache) in _stageResourceCaches)
            {
                cache.Release(resourceId);   
            }
            _stageResourceCaches.Clear();
            _sfxSceneHandle = default;
            _vfxSceneHandle = default;
            SFXManager.Instance.unloadSFXBatch();
            VFXManager.Instance.unloadVFXBatch();
            MonsterSpawner.Instance.Clear();
        }
        #endregion

        #region 7. 유틸리티
        /// <summary> 스테이지에 등장할 몬스터 타입들을 기준으로 미리 로드할 SFX 목록을 수집한다. </summary>
        /// <param name="monList">스테이지에 등장할 몬스터 타입 목록</param>
        /// <param name="Ids">미리 로드할 SFX 타입 배열. 대상이 없으면 빈 배열</param>
        /// <returns>미리 로드할 SFX가 하나라도 있으면 true</returns>
        private bool TryGetSFXListIds(List<eMonsterType> monList, out eSFXType[] Ids)
        {
            //중복된 SFX프리로드를 피하기 위해 해시셋 사용
            HashSet<eSFXType> result = new HashSet<eSFXType>();

            //몬스터 타입별로 등록된 SFX 메타를 모아 미리 로딩할 목록을 만든다.
            foreach (eMonsterType monster in monList)
            {
                bool hasMonsterSfx = _monsterMetaDataSO.TryGetSFXList(monster, out List<eSFXType> sfxList);
                if (!hasMonsterSfx || sfxList.Count == 0)
                    continue;
                foreach (eSFXType sfx in sfxList)
                {
                    result.Add(sfx);
                }
            }

            Ids = result.ToArray();
            return Ids.Length > 0;
        }
        /// <summary> 스테이지에 등장할 몬스터 타입들을 기준으로 미리 로드할 VFX 목록을 수집한다. </summary>
        /// <param name="monList">스테이지에 등장할 몬스터 타입 목록</param>
        /// <param name="Ids">미리 로드할 VFX 타입 배열. 대상이 없으면 빈 배열</param>
        /// <returns>미리 로드할 VFX가 하나라도 있으면 true</returns>
        private bool TryGetVFXListIds(List<eMonsterType> monList, out eVFXType[] Ids)
        {
            //중복된 VFX프리로드를 피하기 위해 해시셋 사용
            HashSet<eVFXType> result = new HashSet<eVFXType>();

            //몬스터 타입별로 등록된 VFX 메타를 모아 미리 로딩할 목록을 만든다.
            foreach (eMonsterType monster in monList)
            {
                bool hasMonsterVfx = _monsterMetaDataSO.TryGetVFXList(monster, out List<eVFXType> vfxList);
                if (!hasMonsterVfx || vfxList.Count == 0)
                    continue;
                foreach (eVFXType vfx in vfxList)
                {
                    result.Add(vfx);
                }
            }

            Ids = result.ToArray();
            return Ids.Length > 0;
        }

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
        private class StageResourceCache
        {
            public UniTask MonsterLoadTask;
            public AsyncOperationHandle<IList<AudioClip>> MonsterSfxHandle;
            public AsyncOperationHandle<IList<GameObject>> MonsterVfxHandle;
            
            /// <summary>
            /// 몬스터 프리팹 Task와 몬스터 SFX/VFX handle이 모두 끝날 때까지 기다린다.
            /// </summary>
            public async UniTask WaitUntilDone(CancellationToken token)
            {
                await MonsterLoadTask.AttachExternalCancellation(token);
                await WaitForEffects(MonsterSfxHandle, MonsterVfxHandle, token);
            }

            public void Release(ulong resourceId)
            {
                if (MonsterSfxHandle.IsValid())
                    SFXManager.Instance.unloadSFXBatch(resourceId);

                if (MonsterVfxHandle.IsValid())
                    VFXManager.Instance.unloadVFXBatch(resourceId);

                MonsterSfxHandle = default;
                MonsterVfxHandle = default;
                MonsterLoadTask = default;
            }
            
        }
        #endregion
        
    }
}
