using Cysharp.Threading.Tasks;
using KingdomIdle.OfflineRewards;
using KingdomIdle.Balance;
using KingdomIdle.CheckIn;
using KingdomIdle.UGUI;
using Scripts.Core.Manager;
using Scripts.Core.SO;
using Scripts.Core.Utils;
using System;
using Reincarnation;
using UnityEngine;

namespace Scripts.Core
{
    
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance;
        
        public ReincarnationService Reincarnation { get; private set; }
        public OfflineRewardManager OfflineReward { get; private set; }
        public KingdomIdle.CheckIn.CheckInService CheckIn { get; private set; }
        public KingdomIdle.Mailbox.MailboxService Mailbox { get; private set; }
        private float _nextRewardSync;
        private bool _rewardsPaused;
        private long _dailyCheckInLogin = -1;
        private bool _dailyCheckInPending;
        private bool _economyEntryBusy;
        private LoadingController.Transition _entryOwner;

        public bool RetryEconomyEntry()
        {
            if (_economyEntryBusy || _entryOwner?.IsCurrent != true) return false;
            EnterMainAsync(_entryOwner).Forget();
            return true;
        }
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

        private void Init()
        {
            var policy = new ReincarnationPolicy();
            var store = new ReincarnationStore();
            var gateway = new ReincarnationGateway();

            Reincarnation = new ReincarnationService(policy, store, gateway);
            Mailbox = new KingdomIdle.Mailbox.MailboxService(() => KingdomIdle.UGUI.TitleLobbyPresentation.SavedEnglish ? "en" : "ko");

            OfflineReward = GetComponent<OfflineRewardManager>();
            if (OfflineReward == null)
                OfflineReward = gameObject.AddComponent<OfflineRewardManager>();
        }
        private void OnEnable()
        {
            KingdomIdle.Balance.LocalProgression.AccountChanged += ScheduleRewardSync;
            EconomyBatchProgression.SpendingFailed += ShowGrowthFailure;
        }
        private void OnDisable()
        {
            _entryOwner?.Cancel();
            KingdomIdle.Balance.LocalProgression.AccountChanged -= ScheduleRewardSync;
            EconomyBatchProgression.SpendingFailed -= ShowGrowthFailure;
        }
        private void ScheduleRewardSync() { if (NetworkManager.ContentStopped) return; _nextRewardSync = 0; Mailbox?.CheckAccount(); CheckIn?.CheckAccount(); }
        private void ShowGrowthFailure() => KingdomIdle.UGUI.UIManager.Instance?.ShowToast(EconomyBatchProgression.FailureMessage);
        private void OnApplicationPause(bool paused) { _rewardsPaused = paused; ScheduleRewardSync(); }
        // 출석은 포커스와 무관하게 확인하고 일시정지 중에만 쉰다. 우편 목록은 열린 패널에서만 갱신한다.
        private void OnApplicationFocus(bool focused) { ScheduleRewardSync(); }
        private void Update()
        {
            if (NetworkManager.ContentStopped || _rewardsPaused || Time.unscaledTime < _nextRewardSync) return;
            _nextRewardSync = Time.unscaledTime + 1f;
            var ui = KingdomIdle.UGUI.UIManager.Instance;
            var network = NetworkManager.Instance;
            // 초기 Guest 상태에 출석을 만들지 않는다. 실제 로그인 계정의 저장이 준비된 뒤 시작한다.
            if (network == null || string.IsNullOrEmpty(network.GetSessionID()) ||
                !KingdomIdle.Balance.LocalProgression.IsReady ||
                KingdomIdle.Balance.LocalProgression.AccountKey != network.GetSessionID() || ui == null || ui.Catalog == null) return;
            CheckIn ??= new KingdomIdle.CheckIn.CheckInService(ui.Catalog.checkInRewards);
            CheckIn.RecordVisit();
            Mailbox?.ResumeSummaryAfterSettlement();
            if (_dailyCheckInPending && _dailyCheckInLogin == network.AccountGeneration &&
                network.IsGameDataReady && ui.CanShowDailyCheckIn)
                ShowDailyCheckIn(ui);
        }

        private void ShowDailyCheckIn(UIManager ui)
        {
            _dailyCheckInPending = false;
            string key = $"AttendancePopup.LastShown.{LocalProgression.AccountKey}";
            string day = QuestPeriod.At(CheckInService.ServerNow).Day;
            if (PlayerPrefs.GetString(key) == day || !ui.TryOpenCheckInPanel()) return;
            PlayerPrefs.SetString(key, day);
            PlayerPrefs.Save();
        }

        
        #region 플레이어 생존 관리
        // ── 플레이어 생존 관리 ──────────────────────────────────────
        // "사망 애니메이션 완료" 횟수를 셈. IsDead는 데미지 즉시 true가 되므로 사용 불가.
        private int _deathAnimationDoneCount = 0;

        /// <summary>
        /// 플레이어의 사망 애니메이션이 끝난 뒤 호출.
        /// 모든 플레이어의 애니메이션이 끝나야 게임을 정지한다.
        /// </summary>
        public void ReportPlayerDead()
        {
            _deathAnimationDoneCount++;

            //int totalPlayers = FindObjectsByType<Player>(FindObjectsSortMode.None).Length;
            if (_deathAnimationDoneCount >= 3)
                OnAllPlayersDead();
        }
        public void ReportPlayerRevived()
        {
            _deathAnimationDoneCount = Mathf.Max(0, _deathAnimationDoneCount - 1);
        }
        private void OnAllPlayersDead()
        {
            Debug.Log("[GameManager] 전원 사망 애니메이션 완료");
            _deathAnimationDoneCount = 0;

            if (StageManager.Instance != null)
            {
                StageManager.Instance.DefeatWave();
                return;
            }

            Time.timeScale = 0f;
        }
        #endregion

        #region 씬 변경 관리
        
        internal void HandleMainSceneReady(LoadingController.Transition owner)
        {
            Debug.Log("메인 씬 진입");

            MonsterSpawner.Instance.OnEnterScene();
            VFXManager.Instance.OnEnterScene();
            SFXManager.Instance.PlayBGM(eSFXType.BGM);

            if (Camera.main != null && Camera.main.GetComponent<CameraFade>() == null)
                Camera.main.gameObject.AddComponent<CameraFade>();

            UserManager.Instance.CreateCharacter();
            var players = UserManager.Instance.GetPlayers();
            if (players == null || players.Count != 3 || players[0] == null || players[1] == null || players[2] == null)
                throw new InvalidOperationException("The starting party is incomplete.");
            _entryOwner = owner;
            _economyEntryBusy = false;
            RetryEconomyEntry();
        }

        private async UniTask EnterMainAsync(LoadingController.Transition owner)
        {
            _economyEntryBusy = true;
            try
            {
                using (GameplayLoading.Begin("economy-login-recovery", blockInput: true))
                {
                    if (!await RecoverEntryAsync(owner) || EconomyBatchProgression.HasUnknownResult)
                    {
                        owner.ShowError("이전 저장 결과를 확인하지 못했습니다. 입력 기록은 보존되어 있습니다.",
                            () => RetryEconomyEntry(), "다시 확인");
                        return;
                    }
                }
                if (!owner.IsCurrent || !NetworkManager.Instance.IsGameDataReady) { owner.Cancel(); return; }
                _entryOwner = null;
                _economyEntryBusy = false;
                var state = LocalProgression.State;
                if (state.Economy.Server?.OwnershipChanged == true || EconomyBatchProgression.HasHeldSpending)
                    UIManager.Instance.ShowToast(state.Economy.Server?.OwnershipChanged == true
                        ? "다른 기기의 미처리 입력은 취소되었습니다. 확정된 보상과 성장은 유지됩니다."
                        : "처리되지 않은 입력이 있습니다. 육성 화면에서 확인 후 재개해 주세요.");
                long generation = NetworkManager.Instance.AccountGeneration;
                StageManager.Instance.BeginStage(UserManager.Instance.GetUserCurrentStage(), owner);
                Direction.TutorialManager.Instance?.RequestIncompleteGuides();
                if (owner.IsCurrent) NoticePopupController.BeginMainEntry();
                Mailbox?.CheckAfterLogin();
                if (_dailyCheckInLogin != generation)
                {
                    _dailyCheckInLogin = generation;
                    _dailyCheckInPending = true;
                }
            }
            catch (OperationCanceledException) { owner.Cancel(); }
            catch (Exception ex)
            {
                if (!owner.IsCurrent) return;
                Debug.LogException(ex);
                owner.ShowError("게임 진입에 실패했습니다.");
            }
            finally
            {
                if (_entryOwner == owner) _economyEntryBusy = false;
            }
        }

        private async UniTask<bool> RecoverEntryAsync(LoadingController.Transition owner)
        {
            async UniTask<bool> WaitFor(Func<Action<bool>, bool> start)
            {
                if (!owner.IsCurrent || !NetworkManager.Instance.IsGameDataReady) throw new OperationCanceledException();
                var result = new UniTaskCompletionSource<bool>();
                if (!start(ok => result.TrySetResult(ok))) return false;
                return await result.Task.AttachExternalCancellation(owner.Token);
            }

            bool RecoverBatch(Action<bool> done) => EconomyBatchProgression.RecoverPending(done, previousSessionReplaced: true);
            if (EconomyBatchProgression.Available && EconomyBatchProgression.HasUnresolvedBatch)
            {
                if (!await WaitFor(RecoverBatch)) return false;
            }
            else if (EconomyBatchProgression.HasUnknownResult)
            {
                if (!await WaitFor(done => { UserManager.Instance.RefreshFromServer(done); return true; }) ||
                    EconomyBatchProgression.HasUnknownResult) return false;
            }

            if (!await WaitFor(StageManager.Instance.RecoverPendingMainCompletion)) return false;
            if (EconomyBatchProgression.Available && !EconomyBatchProgression.RecoveryComplete &&
                !await WaitFor(RecoverBatch)) return false;

            var state = LocalProgression.State;
            if (EconomyBatchProgression.SupportsMainWaveBatch &&
                (EconomyBatchProgression.HasPendingMainCombat(state) || state.Economy.Hunts.Count != 0 ||
                 EconomyBatchProgression.HasPendingWork) && !await WaitFor(EconomyBatchProgression.FlushBeforeWrite)) return false;

            if (EconomyBatchProgression.HasUnknownResult) return false;
            // 앱 복귀로 정산 중이면 TryClaim은 즉시 콜백을 보내므로 진행 중인 정산 자체를 기다린다.
            if (OfflineReward != null && OfflineReward.IsBusy)
            {
                await UniTask.WaitUntil(() => !OfflineReward.IsBusy, cancellationToken: owner.Token);
                return true;
            }
            // 기존 접속 정산은 거절 시에도 완료 콜백을 보내며, 보상창 닫기를 기다리지 않는다.
            return OfflineReward == null || await WaitFor(done =>
            {
                OfflineReward.TryClaim(UserManager.Instance.GetUserCurrentStage(), () => done(true));
                return true;
            });
        }

        #endregion

    }
}
