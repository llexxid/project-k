using KingdomIdle.Balance;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
namespace KingdomIdle.UGUI
{
    public sealed class RubyGrowthCards : MonoBehaviour
    {
        private readonly EnhanceCardView[] _cards = new EnhanceCardView[2];
        private readonly GachaPullButtonView[] _buy = new GachaPullButtonView[2];
        private RectTransform _sources;
        private TMP_Text _armyLevel, _remaining;
        private int _lastLevel = -1;
        private long _lastExp = -1;

        private void OnEnable() { LocalProgression.Changed += Refresh; LocalProgression.AccountChanged += Refresh; NumberNotation.Changed += Refresh; RubyProgression.Changed += Refresh; RubyProgression.Completed += OnCompleted; EconomyBatchProgression.Changed += Refresh; Refresh(); }
        private void OnDisable() { LocalProgression.Changed -= Refresh; LocalProgression.AccountChanged -= Refresh; NumberNotation.Changed -= Refresh; RubyProgression.Changed -= Refresh; RubyProgression.Completed -= OnCompleted; EconomyBatchProgression.Changed -= Refresh; }
        private void OnCompleted(bool success, string message)
        {
            if (!EconomyBatchProgression.Available || !success && message != EconomyBatchProgression.FailureMessage) UIManager.Instance?.ShowToast(message);
        }
        public void Build(Transform parent)
        {
            if (_cards[0] != null) return;
            var catalog = UIManager.Instance != null ? UIManager.Instance.Catalog : null;
            if (catalog == null || catalog.itemEnhanceCard == null || catalog.itemGachaPullButton == null) return;
            for (int i=0;i<2;i++)
            {
                int index=i;
                _cards[i] = Instantiate(catalog.itemEnhanceCard,parent,false).GetComponent<EnhanceCardView>();
                _buy[i] = Instantiate(catalog.itemGachaPullButton,_cards[i].ButtonRow,false).GetComponent<GachaPullButtonView>();
                _buy[i].Button.onClick.AddListener(()=> {
                    if (!RubyProgression.HasPendingRequest && DevelopmentPanelController.TryHandlePendingGrowth()) return;
                    // 과거 미확정 요청은 지우지 않는다. 초기화 요청은 상태 조회만 하며 새 초기화를 시작하지 않는다.
                    bool ok = RubyProgression.HasPendingRequest
                        ? LocalProgression.State.PendingRubyRequestIsReset ? RubyProgression.RefreshPending() : RubyProgression.RetryPending()
                        : RubyProgression.Enhance(index==1);
                    if (!ok) UIManager.Instance.ShowToast("강화할 수 없습니다. 루비와 전투 보상을 확인해 주세요.");
                });
            }
            _sources = RealmPanel.Box(parent,"RubySources",0,0,1,1,UguiTheme.RusticPanel);
            var layout = _sources.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = 202;
            layout.minHeight = 184;
            var progress = RealmPanel.Box(_sources,"ArmyProgress",0,0,1,.27f,UguiTheme.RoyalBlue);
            _armyLevel = RealmPanel.Label(progress,"",.033f,0,.44f,1,30,UguiTheme.Parchment,TextAlignmentOptions.Left);
            _remaining = RealmPanel.Label(progress,"",.48f,0,.485f,1,28,UguiTheme.ActionGold,TextAlignmentOptions.Right);
            void Source(string title, string amount, float y)
            {
                RealmPanel.Label(_sources,title,.033f,y,.625f,.22f,28,UguiTheme.Parchment,TextAlignmentOptions.Left);
                RealmPanel.Label(_sources,amount,.665f,y,.3f,.22f,28,UguiTheme.ActionGold,TextAlignmentOptions.Right);
            }
            Source("메인 2-5 최초 클리어","20개",.30f);
            Source("해금 후 각 장 보스 · 회차 첫 처치","기본 10개",.52f);
            Source("루비 던전 1~5단계","기본 20~50개",.74f);
            Refresh();
        }
        private static string Bonus(int level) => $"+{(BalanceMath.RubyMultiplier(level) - 1m) * 100m:0}%";

        private void Refresh()
        {
            var state=LocalProgression.State;
            if (_sources != null)
            {
                bool visible = state.Realm?.Version >= 2;
                if (_sources.gameObject.activeSelf != visible) _sources.gameObject.SetActive(visible);
                if (visible && (_lastLevel != state.AccountLevel || _lastExp != state.Experience))
                {
                    _lastLevel = state.AccountLevel;
                    _lastExp = state.Experience;
                    _armyLevel.text = $"왕국군 Lv. {_lastLevel} / {BalanceMath.AccountCap}";
                    long? target = BalanceMath.NextExp(_lastLevel);
                    _remaining.text = target.HasValue ? $"다음 레벨까지 경험치 {target.Value-_lastExp:N0}" : "최대 레벨";
                }
            }
            bool batch = EconomyBatchProgression.Available;
            var projection = batch ? EconomyBatchProgression.GetProjection() : default;
            bool recovering = batch && (!EconomyBatchProgression.RecoveryComplete ||
                EconomyBatchProgression.HasUnknownResult && !EconomyBatchProgression.IsStorageRetryWaiting);
            bool held = EconomyBatchProgression.HasHeldSpending;
            for(int i=0;i<2;i++)
            {
                if(_cards[i]==null) continue;
                int confirmedLevel=i==1?state.RubyExpLevel:state.RubyGoldLevel;
                int level=projection.Valid ? i==1 ? projection.RubyExpLevel : projection.RubyGoldLevel : confirmedLevel;
                long? cost=BalanceMath.RubyCost(level, state.Realm?.Version >= 2);
                bool unlocked=RubyProgression.Unlocked;
                long ruby=projection.Valid ? projection.Ruby : LocalProgression.Balance(eCurrency.Ruby);
                bool capped=i==1 && state.AccountLevel>=BalanceMath.AccountCap;
                bool available = batch || RubyProgression.Available, busy = RubyProgression.IsBusy;
                bool pending = RubyProgression.HasPendingRequest, queued = RubyProgression.WaitingForWave;
                string multiplier = Bonus(level);
                string preview = level == confirmedLevel ? "" : "예상 ";
                string detail = busy ? "서버 확인 중" :
                    pending ? "이전 강화 확인 필요" : recovering ? "저장된 결과 확인 필요" :
                    held ? "보류한 강화 확인 필요" : queued ? "강화 대기 중" :
                    !unlocked ? "메인 2-5 클리어 후 해금" :
                    !cost.HasValue || capped ? $"{preview}{multiplier}" :
                    $"{preview}{multiplier} → {Bonus(level+1)}";
                string levelText = $"Lv. {level}/{BalanceMath.RubyCap}";
                if (_cards[i].levelLabel?.text != levelText || _cards[i].bonusLabel?.text != detail)
                    _cards[i].Set(i==1?"사냥 경험치":"사냥 골드",levelText,detail,UguiTheme.RoyalBlue);
                if (pending && state.PendingRubyRequestExperience == (i==1))
                {
                    _buy[i].Set(state.PendingRubyRequestIsReset ? "요청 확인" : "요청 재시도",
                        state.PendingRubyRequestIsReset ? "초기화 결과" : "강화 결과",available && !busy);
                }
                else if (!pending && (recovering || held))
                {
                    _buy[i].Set(recovering ? "결과 확인" : "내역 확인",
                        recovering ? "이전 강화" : "수량과 비용", true);
                }
                else
                {
                    bool ready = batch ? EconomyBatchProgression.CanAcceptGrowth : available && !busy && !pending && !queued;
                    string title = busy ? "확인 중…" : !unlocked ? "잠김" :
                        !cost.HasValue ? (level == confirmedLevel ? "강화 완료" : "강화 대기") : capped ? "경험치 상한" :
                        ruby < cost.Value ? "루비 부족" : "1회 강화";
                    string upgradeCost = !cost.HasValue ? $"최대 Lv. {BalanceMath.RubyCap}" :
                        capped && unlocked ? $"왕국군 Lv. {BalanceMath.AccountCap}" : $"{NumberNotation.Format(cost.Value)} 루비";
                    _buy[i].Set(title, upgradeCost,
                        ready && unlocked && cost.HasValue && ruby>=cost.Value && !capped);
                }
            }
        }
    }
}
