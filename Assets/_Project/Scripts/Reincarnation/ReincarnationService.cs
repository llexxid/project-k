using System;
using KingdomIdle.Balance;
using PlayFab;
using Protocol.Message.Dto;
using Scripts.Core;
using Scripts.Core.Manager;
using UnityEngine;
namespace Reincarnation
{
    /// <summary>
    /// 환생은 서버(OnReincarnation)가 즉시 판정·적용한다. 클라이언트는 요청을 보내고 응답의 환생 상태·현재 스테이지·골드 강화·재화를
    /// 플레이어 상태에 그대로 쓴 뒤 1-1로 전환한다. 로컬 조건 검사는 안내용이고 최종 판정은 서버다.
    /// </summary>
    public class ReincarnationService
    {
        public event Action<ReincarnationState> ReincarnationStateChanged;
        /// <summary>서버 응답 처리 결과. ok=true면 message는 성공 안내, false면 거절·실패 문구다.</summary>
        public event Action<bool, string> OnReincarnationCompleted;
        private bool _isBusy, _battlePaused;
        private string _requestId;
        private long _requestGeneration = -1;
        private StageManager _pausedStage;
        public bool IsBusy => _isBusy && _requestGeneration == LocalProgression.AccountGeneration;
        public PlayFabError LastFailure { get; private set; }
        public ReincarnationState CurrentState => new(LocalProgression.State.ReincarnationLevel, LocalProgression.State.ReincarnationCount);
        public ReincarnationService(ReincarnationPolicy policy, IReincarnationProgressStore store, IReincarnationStageGateway gateway)
        { LocalProgression.Changed += () => ReincarnationStateChanged?.Invoke(CurrentState); }

        public static bool HasAdvancedSinceLastReincarnation(ProgressionState state)
        {
            return state.ReincarnationCount == 0 ||
                (state.LastReincarnationHighestStage > 0 &&
                 Math.Max(state.MainStage, state.CycleFrontierStage) > state.LastReincarnationHighestStage);
        }

        /// <summary>서버 규칙과 같은 안내용 사전 검사. 이번 주기 최고 해금 위치와 서버가 준 LastUtc를 사용한다.</summary>
        public static eReincarnationFailureReason Eligibility(ProgressionState s)
        {
            if (s.Realm == null && s.ReincarnationLevel >= BalanceMath.ReincarnationCap) return eReincarnationFailureReason.MaximumLevel;
            if (s.ReincarnationDay == LocalProgression.KstDay && s.ReincarnationsToday >= 3) return eReincarnationFailureReason.DailyLimit;
            if (RealmProgression.Bosses(s) < 1) return eReincarnationFailureReason.StageRequirementNotMet;
            if (LocalProgression.UtcNow - s.LastReincarnationUtc < 600) return eReincarnationFailureReason.Cooldown;
            return eReincarnationFailureReason.None;
        }
        public ReincarnationPreview GetPreview()
        {
            if (IsBusy || RubyProgression.IsBusy || RubyProgression.HasPendingRequest || RealmProgression.IsBusy || LocalProgression.State.PendingRealm is { Kind: not RealmProgression.Rebirth }) return new(false, eReincarnationFailureReason.RequestDuplication);
            var manager = StageManager.Instance;
            if (manager?.CurrentDefinition?.Type != eStageType.Main || manager.IsBossWave) return new(false, eReincarnationFailureReason.NotMainStage);
            if (!manager.CanPauseForRealm) return new(false, eReincarnationFailureReason.StateIsNotRunning);
            var s = LocalProgression.State; var error = Eligibility(s);
            if (error != eReincarnationFailureReason.None) return new(false, error);
            if (s.Realm == null) return new ReincarnationPolicy().Evaluate(CurrentState, true, RealmProgression.Bosses(s));
            var offer = RealmProgression.Preview(s);
            return new ReincarnationPreview(true, currentState: CurrentState,
                nextState: new ReincarnationState(offer.Level, s.ReincarnationCount + 1L), levelGain: offer.Level - s.ReincarnationLevel);
        }

        /// <summary>서버에 환생을 요청한다. Pending이면 OnReincarnationCompleted로 결과가 온다.</summary>
        public ReincarnationExecutionResult TryReincarnate()
        {
            if (IsBusy || RubyProgression.IsBusy || RubyProgression.HasPendingRequest || RealmProgression.IsBusy || LocalProgression.State.PendingRealm is { Kind: not RealmProgression.Rebirth }) return ReincarnationExecutionResult.AlreadyProcessing;
            if (!GetPreview().CanReincarnate) return ReincarnationExecutionResult.StageResetRejected;
            LastFailure = null;
            _requestId = null;
            var network = NetworkManager.Instance;
            if (network == null || !network.IsGameDataReady) return ReincarnationExecutionResult.StorageUnavailable;
            _requestGeneration = LocalProgression.AccountGeneration;
            _isBusy = true;
            _battlePaused = false;
            long generation = _requestGeneration;
            bool flushFailed = false;
            var manager = StageManager.Instance;
            if (manager == null || !manager.FlushPendingHunts(ok =>
            {
                if (generation != LocalProgression.AccountGeneration) return;
                if (!ok)
                {
                    flushFailed = true;
                    LastFailure = NetworkManager.CreateError("HuntSettlement", "전투 보상을 정산하지 못해 환생을 요청하지 않았습니다. 연결 상태를 확인한 뒤 다시 시도해 주세요.");
                    FinishRequest();
                    OnReincarnationCompleted?.Invoke(false, LastFailure.ErrorMessage);
                    return;
                }
                // 정산 후에도 새 처치가 생기지 않게 환생 결과를 받을 때까지 전투를 멈춘다.
                _pausedStage = manager;
                _battlePaused = true;
                manager.PauseForRealm(true);
                var request = new OnReincarnationRequestDTO();
                if (LocalProgression.State.Realm != null)
                {
                    var intent = RealmProgression.Prepare(RealmProgression.Rebirth, 0, 0);
                    if (intent == null)
                    {
                        flushFailed = true;
                        LastFailure = NetworkManager.CreateError("Storage", "환생 요청을 저장하지 못했습니다. 저장 공간과 이전 요청을 확인해 주세요.");
                        FinishRequest();
                        OnReincarnationCompleted?.Invoke(false, LastFailure.ErrorMessage);
                        return;
                    }
                    request.RequestId = _requestId = intent.Id;
                    request.Sequence = intent.Sequence;
                    request.ExpectedCount = intent.Cycle;
                }
                network.Call<OnReincarnationRequestDTO, OnReincarnationResponseDTO>(request,
                    response => { if (generation == LocalProgression.AccountGeneration) ApplyServerResult(response); },
                    error => { if (generation == LocalProgression.AccountGeneration) RejectServerResult(error); });
            }))
            {
                LastFailure = NetworkManager.CreateError("HuntSettlement", "전투 보상을 정산 중이므로 환생을 요청하지 않았습니다. 잠시 후 다시 시도해 주세요.");
                FinishRequest();
                return ReincarnationExecutionResult.StorageUnavailable;
            }
            if (flushFailed) return ReincarnationExecutionResult.StorageUnavailable;
            return ReincarnationExecutionResult.Pending;
        }

        /// <summary>응답의 환생 상태·스테이지·골드 강화·재화를 한 트랜잭션으로 쓴다. 왕국군 초기화는 새 계약의 서버 확정값으로만 반영한다.</summary>
        private void ApplyServerResult(OnReincarnationResponseDTO r)
        {
            var loot = KingdomIdle.Rewards.LootNotifications.Capture(false, false);
            long stage = (long)r.StageState.CurrentStage;
            bool saved = LocalProgression.Execute("server-reincarnation", s => ApplyConfirmed(s, r));
            var state = LocalProgression.State;
            Debug.Log($"[Reincarnation] gained={r.GainedLevel} | server Level={r.Reincarnation?.Level} Count={r.Reincarnation?.Count} Today={r.Reincarnation?.TodayCount} Stage=0x{stage:X} ATK={r.EnchantATKCount} HP={r.EnchantHPCount} Gold={r.Currency?.Gold}" +
                $" | state Level={state.ReincarnationLevel} Count={state.ReincarnationCount} Today={state.ReincarnationsToday} Stage=0x{state.MainStage:X} ATK={state.AttackLevel} HP={state.HealthLevel} Gold={LocalProgression.Balance(eCurrency.Gold)} | saved={saved}");
            if (!saved)
            {
                Direction.GameDirectInteraction.ReportSaveFailure();
                LastFailure = NetworkManager.CreateError("ApplyFailed", "서버 환생 결과를 저장하지 못했습니다: " + LocalProgression.LastError);
                RefreshServerResult(LastFailure);
                return;
            }
            KingdomIdle.Rewards.LootNotifications.PublishCurrencyIncreases(loot, "reincarnation:" + r.Reincarnation.Count);
            if (RealmProgression.Modern)
            {
                UserManager.Instance?.RestorePartyInputs();
                KingdomIdle.MageTower.MageTowerManager.Instance?.NotifyCommitted();
            }
            else StatEnhanceManager.Instance?.ApplyToAllPlayers();
            FinishRequest();
            MoveToServerStage();
            OnReincarnationCompleted?.Invoke(true, $"환생 완료! 환생 레벨 +{r.GainedLevel}");
        }

        internal static bool ApplyConfirmed(ProgressionState s, OnReincarnationResponseDTO r)
        {
            long stage = (long)r.StageState.CurrentStage;
            if (s.Realm != null || r.Reincarnation?.Realm != null)
            {
                if (s.PendingRealm?.Kind != RealmProgression.Rebirth || !RealmProgression.Matches(s, r.RequestId, r.Reincarnation) ||
                    r.Level != 1 || r.Exp != 0 || !r.EconomyRevision.HasValue || !RealmProgression.ValidCurrency(r.Currency) ||
                    s.Realm?.Version >= 2 && (r.Currency is not { Gold: 0, Ruby: 0, KingdomSupply: 0, TrainingTome: 0, ClassFragment: 0 } ||
                        r.RubyGrowthState is not
                        { GoldLevel: 0, ExpLevel: 0, GoldSpent: 0, ExpSpent: 0 } ||
                        !RubyProgression.ApplyServerState(s, r.RubyGrowthState)) ||
                    s.Economy?.Server != null && r.EconomyBatchState == null ||
                    !EconomyBatchProgression.ApplyBatchMetadata(s, r.EconomyBatchState, r.EconomyRevision.Value)) return false;
                s.AccountLevel = r.Level;
                s.Experience = r.Exp;
                s.ExpRemainder = 0;
            }
            if (!MainWaveProgression.ApplyServerState(s, r.MainBattle)) return false;
            if (s.Realm?.Version >= 3 && (r.Reincarnation.Realm.CycleStartStage != stage ||
                stage != RealmProgression.Starts[s.Realm.Relics[RealmProgression.Crown]] ||
                !RealmProgression.ApplyParty(s, r.Characters, r.Equipment, r.MageTowerState))) return false;
            UserManager.ApplyReincarnation(s, r.Reincarnation);
            UserManager.ApplyCurrency(s, r.Currency);
            s.AttackLevel = (int)Math.Min(BalanceMath.GoldCap, Math.Max(0, r.EnchantATKCount));
            s.HealthLevel = (int)Math.Min(BalanceMath.GoldCap, Math.Max(0, r.EnchantHPCount));
            if (StageParser.GetStageType((eStage)stage) == eStageType.Main)
            {
                s.MainStage = stage;
                s.CycleFrontierStage = Math.Max(stage, (long)r.StageState.HighestStage);
                s.CycleBossStage = UserManager.CycleBossClears(s.CycleFrontierStage);
            }
            s.HighestMainClear = Math.Max(0, (long)r.StageState.MainClear);
            s.GoldRemainder = 0;
            s.ReincarnatedBattle = null;
            return true;
        }

        private void RejectServerResult(PlayFabError error)
        {
            LastFailure = error;
            string kind = NetworkManager.GetFailureKind(error);
            int code = NetworkManager.TryGetBusinessError(error, out var business) ? (int)business.ErrorCode : 0;
            Debug.LogWarning($"[Reincarnation] rejected code={code} kind={kind} message={error?.ErrorMessage}");
            if (kind == "Timeout" || kind == "Transport" || _requestId != null && (code == 0 || code == 1082 || NetworkManager.IsUncertainEconomicFailure(error)))
            {
                // 응답 유실: 서버가 이미 환생했을 수 있다. 재전송 대신 상태를 다시 받아 적용하고 서버 스테이지로 맞춘다.
                RefreshServerResult(error);
                return;
            }
            RealmProgression.Reject(_requestId);
            FinishRequest();
            OnReincarnationCompleted?.Invoke(false, NetworkManager.DescribeFailure(error, "환생"));
        }

        private void RefreshServerResult(PlayFabError error)
        {
            long generation = _requestGeneration;
            void Complete(bool ok)
            {
                if (generation != LocalProgression.AccountGeneration) return;
                FinishRequest();
                if (ok) MoveToServerStage();
                bool found = ok && _requestId != null && RealmProgression.Current?.LastRequestId == _requestId;
                OnReincarnationCompleted?.Invoke(found, found ? "환생 결과를 복구했습니다." :
                    ok ? "환생 결과를 다시 확인했습니다." : NetworkManager.DescribeFailure(error, "환생"));
            }
            var user = UserManager.Instance;
            if (user != null) user.RefreshFromServer(Complete);
            else Complete(false);
        }

        private void FinishRequest()
        {
            _isBusy = false;
            if (_battlePaused && _pausedStage != null && _requestGeneration == LocalProgression.AccountGeneration) _pausedStage.PauseForRealm(false);
            _pausedStage = null;
            _battlePaused = false;
        }

        /// <summary>플레이어 상태의 메인 스테이지가 현재 전투와 다르면 그 스테이지로 전환한다(환생 뒤 1-1).</summary>
        private static void MoveToServerStage()
        {
            var manager = StageManager.Instance;
            if (manager == null) return;
            var target = (eStage)LocalProgression.State.MainStage;
            if (StageParser.GetStageType(target) != eStageType.Main) return;
            if (target == eStage.Stage1_1 && manager.TryResetMainProgress()) return;
            if (manager.CurrentStage == target && !MainWaveProgression.Available) return;
            manager.BeginStage(target);
        }

        // 서버 연결로 무효화된 로컬 웨이브 경계 처리. 에디터 QA 스크립트 호환용으로 시그니처만 남긴다.
        public static void CommitAtBoundary(ProgressionState s, string battleId) { }
    }
}
