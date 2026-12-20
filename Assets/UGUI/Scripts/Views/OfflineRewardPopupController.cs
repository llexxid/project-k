using System;
using KingdomIdle.Ads;
using KingdomIdle.OfflineRewards;
using KingdomIdle.Rewards;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    /// <summary>확정된 오프라인 사냥 결과를 LayerPopups의 전용 프리팹에 표시한다.</summary>
    public static class OfflineRewardPopupController
    {
        private static OfflineRewardPopupView _view;
        private static RewardChoice _choice;
        private static RewardPopupView _resultView;
        private sealed class RewardChoice
        {
            public readonly OfflineRewardClaimResult Result;
            public bool Busy, Earned;
            public RewardChoice(OfflineRewardClaimResult result) { Result = result; }
        }
        public static bool IsOpen =>
            _view != null && _view.gameObject.activeSelf;

        // 광고 2배는 서버가 지급한다(2026-11-01). 결과는 OfflineRewardManager.AdBonusCompleted로 온다.
        static OfflineRewardPopupController() => OfflineRewardManager.AdBonusCompleted += OnAdBonusCompleted;

        public static void Show(OfflineRewardClaimResult result)
        {
            if (result == null || result.Plan == null || !EnsureBuilt())
                return;

            // 기본 보상은 이미 지급됐으므로 새 정산의 광고 기회만 남긴다.
            Hide();
            _choice = new RewardChoice(result);
            OfflineRewardPlan plan = result.Plan;
            _view.durationLabel.text = FormatDuration(plan);
            _view.killCountLabel.text =
                $"예상 처치  {NumberNotation.Format(plan.estimatedKillCount)}마리";

            _view.goldRow.gameObject.SetActive(true);
            _view.goldValueLabel.text = $"+{NumberNotation.Format(result.GoldGained)}";

            bool hasAncientCoin = result.AncientCoinGained > 0L;
            _view.ancientCoinRow.gameObject.SetActive(hasAncientCoin);
            if (hasAncientCoin)
            {
                _view.ancientCoinValueLabel.text =
                    $"+{NumberNotation.Format(result.AncientCoinGained)}";
            }

            _view.progressLabel.text =
                $"왕국군 Lv.{result.CurrentLevel:N0}   ·   경험치 +{NumberNotation.Format(result.ExperienceGained)}" +
                (result.RubyGained > 0 ? $"\n흑요석 곡괭이   ·   루비 +{result.RubyGained:N0}" : "");
            _view.gameObject.SetActive(true);
            _view.transform.SetAsLastSibling();
            RefreshButtons();
            if (_view.panel != null)
                UITween.PopIn(_view.panel);
        }

        public static void Hide()
        {
            if (_view != null)
                _view.gameObject.SetActive(false);
            _choice = null;
            var resultView = _resultView;
            _resultView = null;
            if (resultView != null) resultView.Close();
        }

        private static void WatchAd()
        {
            // 광고를 다 보면 서버(OnClaimAdReward, AdType=OfflineBonus)가 2배분을 지급한다(OfflineRewardManager.AdBonusAvailable).
            if (!OfflineRewardManager.AdBonusAvailable) return;
            var choice = _choice;
            if (!IsOpen || choice == null || choice.Busy || choice.Earned) return;
            if (!CheckChoice(choice)) return;
            choice.Busy = true;
            RefreshButtons();
            RewardedAdService.Show(RewardedAdService.OfflineRewardAdUnitId, (result, error) =>
            {
                choice.Busy = false;
                if (!CheckChoice(choice)) return;
                if (result == RewardedAdResult.Completed)
                {
                    choice.Earned = true;
                    FinishChoice(choice);
                }
                else if (ReferenceEquals(_choice, choice) && IsOpen)
                {
                    RefreshButtons();
                    if (result != RewardedAdResult.Skipped)
                        UIManager.Instance?.ShowToast("광고를 표시하지 못했습니다. 잠시 후 다시 시도해 주세요.");
                }
            });
        }

        private static void Collect()
        {
            if (IsOpen && _choice != null && !_choice.Busy) FinishChoice(_choice);
        }

        private static void FinishChoice(RewardChoice choice)
        {
            if (!CheckChoice(choice)) return;
            choice.Busy = true;
            if (ReferenceEquals(_choice, choice)) RefreshButtons();
            if (!choice.Earned) { CompleteChoice(choice, RewardStatus.Success, null); return; }
            RewardStatus status = OfflineRewardManager.TryGrantAdBonus(choice.Result);
            // 서버에 요청을 보냈다. 버튼을 잠근 채 AdBonusCompleted를 기다린다.
            if (status == RewardStatus.Pending) return;
            CompleteChoice(choice, status, null);
        }

        private static void OnAdBonusCompleted(OfflineRewardClaimResult result, RewardStatus status, string message)
        {
            var choice = _choice;
            if (choice == null || !ReferenceEquals(choice.Result, result) || !choice.Busy) return;
            CompleteChoice(choice, status, message);
        }

        private static void CompleteChoice(RewardChoice choice, RewardStatus status, string message)
        {
            choice.Busy = false;
            // 받을 정산이 없다는 확정 거절(1051)만 2배 없이 기본 보상으로 마친다.
            if (status == RewardStatus.NothingAvailable && choice.Earned)
            {
                choice.Earned = false;
                if (message != null) UIManager.Instance?.ShowToast(message);
                status = RewardStatus.Success;
            }
            if (!ReferenceEquals(_choice, choice) || !IsOpen) return;
            if (status == RewardStatus.Stale)
            {
                Hide();
                UIManager.Instance?.ShowToast("계정 정보가 변경되었습니다.");
                return;
            }
            if (status != RewardStatus.Success)
            {
                RefreshButtons();
                if (choice.Earned)
                {
                    // 시청 완료 뒤 지급 오류는 일반 수령 성공과 구별하고 기존 접속의 재확인만 유지한다.
                    _resultView?.Close();
                    var errorHost = UIManager.Instance;
                    _resultView = errorHost != null ? RewardPopupView.ShowMessage(errorHost.LayerPopups, "보상 지급 오류",
                        "보상 지급 중 오류가 발생했습니다", () =>
                        {
                            if (ReferenceEquals(_choice, choice)) _resultView = null;
                        }) : null;
                    if (_resultView == null) errorHost?.ShowToast("보상 지급 중 오류가 발생했습니다");
                    return;
                }
                UIManager.Instance?.ShowToast((message != null ? message + " " : "") + "보상 수령을 눌러 다시 시도해 주세요.");
                return;
            }
            var host = UIManager.Instance;
            _resultView = host != null ? RewardPopupView.ShowOfflineRewards(host.LayerPopups, choice.Result, choice.Earned,
                    () => CloseResult(choice)) : null;
            if (_resultView != null)
            {
                _view.gameObject.SetActive(false);
            }
            else
            {
                RefreshButtons();
                UIManager.Instance?.ShowToast("보상 결과를 표시하지 못했습니다. 다시 눌러 주세요.");
            }
        }

        private static void CloseResult(RewardChoice choice)
        {
            if (!ReferenceEquals(_choice, choice)) return;
            _resultView = null;
            _choice = null;
        }

        private static bool CheckChoice(RewardChoice choice)
        {
            if (!ReferenceEquals(_choice, choice)) return false;
            if (OfflineRewardManager.IsLatestClaim(choice.Result)) return true;
            if (ReferenceEquals(_choice, choice) && IsOpen)
            {
                Hide();
                UIManager.Instance?.ShowToast("계정 정보가 변경되었습니다.");
            }
            return false;
        }

        private static void RefreshButtons()
        {
            if (_view == null || _choice == null) return;
            _view.adButton.gameObject.SetActive(OfflineRewardManager.AdBonusAvailable);
            _view.adButton.interactable = !_choice.Busy && !_choice.Earned;
            _view.confirmButton.interactable = !_choice.Busy;
            _view.adButtonLabel.text = _choice.Busy && !_choice.Earned ? "광고 불러오는 중…" : "광고보고 보상 2배";
        }

        private static bool EnsureBuilt()
        {
            if (_view != null)
                return true;

            UIManager host = UIManager.Instance;
            GameObject prefab =
                host != null && host.Catalog != null
                    ? host.Catalog.popupOfflineReward
                    : null;
            if (host == null || prefab == null)
            {
                Debug.LogWarning(
                    "[OfflineRewardPopup] 카탈로그의 팝업 프리팹이 없습니다.");
                return false;
            }

            GameObject instance = UnityEngine.Object.Instantiate(
                prefab,
                host.LayerPopups,
                false);
            Stretch(instance.transform as RectTransform);
            _view = instance.GetComponent<OfflineRewardPopupView>();
            if (_view == null)
            {
                Debug.LogError(
                    "[OfflineRewardPopup] OfflineRewardPopupView가 없습니다.");
                UnityEngine.Object.Destroy(instance);
                return false;
            }

            _view.confirmButton.onClick.AddListener(Collect);
            _view.adButton.onClick.AddListener(WatchAd);
            // Consume back without closing; Hide remains available for forced screen cleanup.
            ModalBackHandler.Bind(instance, () => { });
            _view.backdropButton.onClick.RemoveAllListeners();
            _view.gameObject.SetActive(false);
            return true;
        }

        private static string FormatDuration(OfflineRewardPlan plan)
        {
            string applied = FormatSeconds(plan.appliedOfflineSeconds);
            if (plan.actualOfflineSeconds <= plan.appliedOfflineSeconds)
                return $"방치 시간  {applied}";

            return $"방치 시간  {applied} 적용 · 최대 8시간";
        }

        private static string FormatSeconds(long seconds)
        {
            TimeSpan duration = TimeSpan.FromSeconds(Math.Max(0L, seconds));
            if (duration.TotalHours >= 1d)
                return $"{(int)duration.TotalHours}시간 {duration.Minutes}분";
            if (duration.TotalMinutes >= 1d)
                return $"{duration.Minutes}분 {duration.Seconds}초";
            return $"{duration.Seconds}초";
        }

        private static void Stretch(RectTransform rect)
        {
            if (rect == null)
                return;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
