using System;
using KingdomIdle.Balance;
using KingdomIdle.Rewards;
using KingdomIdle.UGUI;
using PlayFab;
using Protocol.Message.Dto;
using Scripts.Core;
using Scripts.Core.Manager;
using Scripts.Core.Utils;
using UnityEngine;
namespace KingdomIdle.OfflineRewards
{
    /// <summary>
    /// 오프라인 보상은 서버(OnClaimOfflineReward)가 서버 시각과 저장값으로 정산한다. 클라이언트는 마지막 KPM 표본만 보내고
    /// 응답의 레벨·경험치·재화를 플레이어 상태에 그대로 쓴다. 정산 중에는 사냥 배치를 보류해 서버의 기준 시각이 먼저 밀리지 않게 한다.
    /// </summary>
    public sealed class OfflineRewardManager : MonoBehaviour
    {
        public bool IsBusy { get; private set; }
        public PlayFabError LastFailure { get; private set; }
        private bool _ready;
        private bool _holdsHunts;
        private StageManager _pausedStage;
        private OfflineRewardClaimResult _pendingAdBonus;
        private long _networkGeneration = -1;
        private GameplayLoading.Scope _claimLoading;
        private static GameplayLoading.Scope _adBonusLoading;

        private void EndClaimLoading() { _claimLoading?.Dispose(); _claimLoading = null; }
        private static void EndAdBonusLoading() { _adBonusLoading?.Dispose(); _adBonusLoading = null; }
        private static void CompleteAdBonus(OfflineRewardClaimResult result, RewardStatus status, string message)
        {
            EndAdBonusLoading();
            AdBonusCompleted?.Invoke(result, status, message);
        }

        private void OnEnable() => LocalProgression.AccountChanged += ResetClaims;
        private void OnDisable() => LocalProgression.AccountChanged -= ResetClaims;

        private void ResetClaims()
        {
            ReleaseHunts();
            EndClaimLoading();
            EndAdBonusLoading();
            IsBusy = false;
            LastFailure = null;
            InvalidateClaim();
            // 재로그인은 이전 네트워크 콜백을 폐기하므로 대기 플래그도 함께 해제한다.
            var pending = _pendingAdBonus;
            _pendingAdBonus = null;
            AdBonusBusy = false;
            if (pending != null) CompleteAdBonus(pending, RewardStatus.Stale, null);
        }

        /// <summary>메인 진입 때 호출한다. 정산이 끝나면(거절·실패 포함) onCompleted를 불러 스테이지를 시작한다.</summary>
        public void TryClaim(eStage stageId, Action onCompleted)
        {
            _ready = true;
            Claim(onCompleted);
        }

        private void OnApplicationPause(bool paused)
        {
            // 복귀 뒤 사냥을 다시 보고하기 전에 정산한다. 서버는 마지막 사냥 수락 시각을 기준으로 쓴다.
            if (_ready && !paused && !NetworkManager.ContentStopped) Claim(null);
        }

        private void Claim(Action onCompleted)
        {
            var network = NetworkManager.Instance;
            long generation = network?.AccountGeneration ?? -1;
            if (_networkGeneration != generation)
            {
                ResetClaims();
                _networkGeneration = generation;
            }
            if (IsBusy) { onCompleted?.Invoke(); return; }
            if (network == null || !network.IsGameDataReady)
            {
                Debug.LogWarning("[Offline] claim skipped: server login is not ready");
                onCompleted?.Invoke();
                return;
            }
            IsBusy = true;
            _claimLoading = GameplayLoading.Begin("offline-settlement");
            LastFailure = null;
            StageManager.Instance?.HoldHunts();
            _holdsHunts = StageManager.Instance != null;
            var stage = StageManager.Instance;
            if (stage?.IsMainWaveBatchActive == true)
            {
                _pausedStage = stage;
                _pausedStage.PauseMainBattleForOfflineClaim(true);
            }
            void SendClaim()
            {
                if (!IsBusy || !ReferenceEquals(network, NetworkManager.Instance) || generation != network.AccountGeneration) return;
                decimal kpm = Math.Max(0m, Math.Min(30m, LocalProgression.State.OfflineKpm));
                network.Call<OnClaimOfflineRewardRequestDTO, OnClaimOfflineRewardResponseDTO>(new OnClaimOfflineRewardRequestDTO { KillsPerMinute = kpm },
                    response => ApplyServerResult(kpm, response, onCompleted), error => RejectServerResult(kpm, error, onCompleted));
            }
            if (EconomyBatchProgression.SupportsMainWaveBatch && EconomyBatchProgression.HasPendingMainCombat(LocalProgression.State))
            {
                void OnMainSettled(bool ok)
                {
                    if (!IsBusy || !ReferenceEquals(network, NetworkManager.Instance) || generation != network.AccountGeneration) return;
                    if (ok) SendClaim();
                    else RejectServerResult(0, NetworkManager.CreateError("IntegrationPending", "온라인 사냥 정산을 먼저 확인해야 합니다."), onCompleted);
                }
                if (!EconomyBatchProgression.FlushBeforeWrite(OnMainSettled)) OnMainSettled(false);
            }
            else SendClaim();
        }

        /// <summary>응답의 레벨·경험치·재화 절대값을 한 트랜잭션으로 쓴다. 획득량은 팝업 표시에만 쓴다.</summary>
        private void ApplyServerResult(decimal kpm, OnClaimOfflineRewardResponseDTO r, Action onCompleted)
        {
            var loot = LootNotifications.Capture(false, false);
            bool saved = LocalProgression.Execute("server-offline-claim", s =>
            {
                s.AccountLevel = BalanceMath.Clamp(r.Level, 1, BalanceMath.AccountCap);
                s.Experience = Math.Max(0, r.Exp);
                BalanceMath.GainExperience(ref s.AccountLevel, ref s.Experience, 0);
                UserManager.ApplyCurrency(s, r.Currency);
                s.LastActiveUtc = LocalProgression.UtcNow;
                return true;
            });
            var state = LocalProgression.State;
            Debug.Log($"[Offline] claim kpm={kpm} elapsed={r.ElapsedSeconds} applied={r.AppliedSeconds} kills={r.KillCount} gold={r.GainedGold} exp={r.GainedExp}" +
                $" | server Level={r.Level} Exp={r.Exp} Gold={r.Currency?.Gold} | state Level={state.AccountLevel} Exp={state.Experience} Gold={LocalProgression.Balance(eCurrency.Gold)} | saved={saved}");
            if (!saved)
            {
                InvalidateClaim();
                Direction.GameDirectInteraction.ReportSaveFailure();
                LastFailure = NetworkManager.CreateError("ApplyFailed", "서버 오프라인 보상 결과를 저장하지 못했습니다: " + LocalProgression.LastError);
                UIManager.Instance?.ShowEntryToast("오프라인 보상 결과를 저장하지 못했습니다. 다시 로그인하면 서버 값으로 맞춰집니다.");
            }
            else if (r.GainedGold > 0 || r.GainedExp > 0 || r.Ruby > 0)
            {
                LootNotifications.PublishCurrency(loot, eCurrency.Gold, r.GainedGold);
                if (r.Ruby > 0) LootNotifications.PublishCurrency(loot, eCurrency.Ruby, r.Ruby);
                // 팝업은 서버가 돌려준 정산 값만 보여 준다.
                var plan = new OfflineRewardPlan
                {
                    actualOfflineSeconds = r.ElapsedSeconds,
                    appliedOfflineSeconds = r.AppliedSeconds,
                    estimatedKillCount = r.KillCount > int.MaxValue ? int.MaxValue : (int)r.KillCount
                };
                LastClaimResult = new OfflineRewardClaimResult("server-offline:" + LocalProgression.UtcNow, plan, r.GainedGold, r.GainedExp, 0,
                    state.AccountLevel, state.Experience, state.Kills, r.Ruby);
                OfflineRewardPopupController.Show(LastClaimResult);
            }
            FinishClaim(onCompleted);
        }

        private void RejectServerResult(decimal kpm, PlayFabError error, Action onCompleted)
        {
            LastFailure = error;
            string kind = NetworkManager.GetFailureKind(error);
            int code = NetworkManager.TryGetBusinessError(error, out var business) ? (int)business.ErrorCode : 0;
            Debug.LogWarning($"[Offline] claim rejected kpm={kpm} code={code} kind={kind} message={error?.ErrorMessage}");
            if (kind != "Business" && kind != "InvalidRequest" && kind != "NotAuthenticated" && kind != "IntegrationPending")
            {
                // 정산 성공 여부가 불명확하면 이전 광고로 새 보상을 청구하지 않는다.
                InvalidateClaim();
                var users = UserManager.Instance;
                if (users != null) users.RefreshFromServer(_ => FinishClaim(onCompleted));
                else FinishClaim(onCompleted);
                return;
            }
            if (kind == "Business") UIManager.Instance?.ShowEntryToast(NetworkManager.DescribeFailure(error, "오프라인 보상"));
            FinishClaim(onCompleted);
        }

        private static void InvalidateClaim()
        {
            LastClaimResult = null;
            OfflineRewardPopupController.Hide();
        }

        private void FinishClaim(Action onCompleted)
        {
            IsBusy = false;
            EndClaimLoading();
            ReleaseHunts();
            var pending = _pendingAdBonus;
            _pendingAdBonus = null;
            if (pending != null)
            {
                AdBonusBusy = false;
                var status = TryGrantAdBonus(pending);
                if (status != RewardStatus.Pending) CompleteAdBonus(pending, status, null);
            }
            onCompleted?.Invoke();
        }

        private void OnDestroy()
        {
            ReleaseHunts();
            EndClaimLoading();
            EndAdBonusLoading();
            AdBonusBusy = false;
            if (_pendingAdBonus == null) return;
            var pending = _pendingAdBonus;
            _pendingAdBonus = null;
            CompleteAdBonus(pending, RewardStatus.Stale, null);
        }

        private void ReleaseHunts()
        {
            if (_pausedStage != null) _pausedStage.PauseMainBattleForOfflineClaim(false);
            _pausedStage = null;
            if (!_holdsHunts) return;
            _holdsHunts = false;
            StageManager.Instance?.ReleaseHunts();
        }

        public static bool IsCurrentAccount(OfflineRewardClaimResult result)
        {
            if (result == null || !LocalProgression.IsReady) return false;
            try { LocalProgression.Ensure(); }
            catch { return false; }
            if (result.AccountGeneration != LocalProgression.AccountGeneration ||
                result.AccountKey != LocalProgression.AccountKey ||
                result.NetworkGeneration != (NetworkManager.Instance?.AccountGeneration ?? -1)) return false;
#if UNITY_EDITOR || LOBBY_DEVICE_QA
            if (result.AccountKey.StartsWith("balance-qa-", StringComparison.Ordinal)) return true;
#endif
            return NetworkManager.Instance != null && NetworkManager.Instance.IsGameDataReady;
        }

        /// <summary>
        /// 오프라인 광고 2배(2026-11-01 서버 연결). 광고를 다 보면 OnClaimAdReward(AdType=OfflineBonus)가 마지막 정산의 골드·경험치를 한 번 더 지급한다.
        /// 광고 시청 여부는 서버가 클라이언트 보고를 믿고, 정산 1회당 한 번만 지급한다. 팝업은 이 값이 false면 광고 버튼을 숨긴다.
        /// </summary>
        public static bool AdBonusAvailable => true;

        /// <summary>팝업에 넘긴 가장 최근 정산(E2E 하네스가 광고 2배 요청에 쓴다).</summary>
        public static OfflineRewardClaimResult LastClaimResult { get; private set; }
        public static bool IsLatestClaim(OfflineRewardClaimResult result) =>
            ReferenceEquals(LastClaimResult, result) && IsCurrentAccount(result);
        private static bool _adBonusBusy;
        public static bool AdBonusBusy
        {
            get => _adBonusBusy && _adBonusLoading != null && _adBonusLoading.IsCurrent;
            private set
            {
                _adBonusBusy = value;
                if (value && (_adBonusLoading == null || !_adBonusLoading.IsCurrent))
                {
                    EndAdBonusLoading();
                    _adBonusLoading = GameplayLoading.Begin("offline-ad-reward");
                }
                UIManager.Instance?.SetOfflineRewardLoading(value);
            }
        }
        /// <summary>광고 2배 요청 결과. Success는 지급(또는 이미 지급됨), NothingAvailable은 받을 정산 없음, SaveFailed는 다시 시도 가능. 메시지가 있으면 그 문구를 보여 준다.</summary>
        public static event Action<OfflineRewardClaimResult, RewardStatus, string> AdBonusCompleted;

        /// <summary>서버에 광고 2배를 요청한다. 결과는 AdBonusCompleted로 온다(Pending). 서버가 정산 1회만 지급하므로 실패 뒤 다시 불러도 두 번 받지 않는다.</summary>
        public static RewardStatus TryGrantAdBonus(OfflineRewardClaimResult result)
        {
            if (!IsLatestClaim(result)) return RewardStatus.Stale;
            var network = NetworkManager.Instance;
            if (AdBonusBusy || network == null || !network.IsGameDataReady) return RewardStatus.NotReady;
            AdBonusBusy = true;
            var manager = GameManager.Instance?.OfflineReward;
            if (manager != null && manager.IsBusy)
            {
                // 복귀 정산이 끝나야 이 광고가 여전히 최신 보상의 광고인지 알 수 있다.
                manager._pendingAdBonus = result;
                return RewardStatus.Pending;
            }
            network.Call<OnClaimAdRewardRequestDTO, OnClaimAdRewardResponseDTO>(new OnClaimAdRewardRequestDTO { AdType = Protocol.Message.Data.eAdType.OfflineBonus },
                response => ApplyAdBonus(result, response), error => RejectAdBonus(result, error));
            return RewardStatus.Pending;
        }

        /// <summary>응답의 레벨·경험치·재화 절대값을 한 트랜잭션으로 쓴다. 처치 수는 바꾸지 않는다(서버도 세지 않는다).</summary>
        private static void ApplyAdBonus(OfflineRewardClaimResult result, OnClaimAdRewardResponseDTO r)
        {
            if (DiscardStaleAdBonus(result)) return;
            AdBonusBusy = false;
            var loot = LootNotifications.Capture(false, false);
            bool saved = LocalProgression.Execute("server-offline-ad-bonus", s => { UserManager.ApplyAdReward(s, r); return true; });
            // 광고 응답은 종류와 관계없이 오늘의 상점 광고 기록을 담아 온다.
            ShopAdRewardService.ReceiveClaimRecord(r.AdRewards);
            var state = LocalProgression.State;
            Debug.Log($"[Offline] adbonus already={r.AlreadyClaimed} gold={ShopAdRewardService.Granted(r, eCurrency.Gold)} exp={r.GrantedExp}" +
                $" | server Level={r.Level} Exp={r.Exp} Gold={r.Currency?.Gold} | state Level={state.AccountLevel} Exp={state.Experience} Gold={LocalProgression.Balance(eCurrency.Gold)} | saved={saved}");
            if (!saved)
            {
                Direction.GameDirectInteraction.ReportSaveFailure();
                CompleteAdBonus(result, RewardStatus.SaveFailed, null);
                return;
            }
            if (!r.AlreadyClaimed) LootNotifications.PublishCurrencies(loot, r.GrantedCurrencies, "offline-ad:" + result.ClaimId);
            CompleteAdBonus(result, RewardStatus.Success, null);
        }

        private static void RejectAdBonus(OfflineRewardClaimResult result, PlayFabError error)
        {
            if (DiscardStaleAdBonus(result)) return;
            string kind = NetworkManager.GetFailureKind(error);
            int code = NetworkManager.TryGetBusinessError(error, out var business) ? (int)business.ErrorCode : 0;
            Debug.LogWarning($"[Offline] adbonus rejected code={code} kind={kind} message={error?.ErrorMessage}");
            string message = NetworkManager.DescribeFailure(error, "오프라인 2배 보상");
            if (code == 1051)
            {
                // 받을 정산이 없다는 서버의 확정 거절만 일반 수령으로 마친다.
                AdBonusBusy = false;
                CompleteAdBonus(result, RewardStatus.NothingAvailable, message);
                return;
            }
            // 저장 오류·SDK 함수 시간초과도 지급 성공 여부를 알 수 없다. 재청구하지 않고 기존 조회로 확인한다.
            // 조회 결과와 관계없이 시청 완료 선택지는 이 접속 안에서 보존하며 지급 성공으로 표시하지 않는다.
            long generation = LocalProgression.AccountGeneration;
            var network = NetworkManager.Instance;
            long networkGeneration = network != null ? network.AccountGeneration : -1;
            void FinishFailure()
            {
                if (generation != LocalProgression.AccountGeneration || NetworkManager.Instance != network ||
                    (network != null && network.AccountGeneration != networkGeneration)) return;
                AdBonusBusy = false;
                CompleteAdBonus(result, RewardStatus.SaveFailed, message);
            }
            var users = UserManager.Instance;
            if (users == null) { FinishFailure(); return; }
            users.RefreshFromServer(_ => FinishFailure());
        }

        private static bool DiscardStaleAdBonus(OfflineRewardClaimResult result)
        {
            if (IsCurrentAccount(result)) return false;
            if (_adBonusLoading != null && !_adBonusLoading.IsCurrent) EndAdBonusLoading();
            AdBonusCompleted?.Invoke(result, RewardStatus.Stale, null);
            return true;
        }
    }
}
