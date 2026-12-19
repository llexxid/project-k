using System.Linq;
using KingdomIdle.Balance;
using UnityEngine.UI;
using UnityEngine;
namespace KingdomIdle.UGUI
{
    public sealed class RubyGrowthCards : MonoBehaviour
    {
        private readonly EnhanceCardView[] _cards = new EnhanceCardView[2];
        private readonly GachaPullButtonView[] _buy = new GachaPullButtonView[2];
        private int _family = -1;
        private RectTransform _choices;
        private readonly Button[] _filters = new Button[4];

        private void Choose(int family)
        {
            _family = family;
            Refresh();
        }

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
            _choices = RealmPanel.Box(parent,"RubyFamily",0,0,1,1,Color.clear);
            _choices.gameObject.AddComponent<LayoutElement>().preferredHeight = 86;
            string[] names = { "사냥", "창병", "기사", "마법사" };
            for (int i=0; i<4; i++)
            {
                int family = i-1;
                _filters[i] = RealmPanel.ButtonAt(_choices, names[i], i*.251f,0,.246f,1, () => Choose(family));
            }
            if (LocalProgression.State.PendingRealm is { Kind: RealmProgression.Train } p) _family = p.Target / 2;
            for (int i=0;i<2;i++)
            {
                int index=i;
                _cards[i] = Instantiate(catalog.itemEnhanceCard,parent,false).GetComponent<EnhanceCardView>();
                _buy[i] = Instantiate(catalog.itemGachaPullButton,_cards[i].ButtonRow,false).GetComponent<GachaPullButtonView>();
                _buy[i].Button.onClick.AddListener(()=> {
                    if (!RubyProgression.HasPendingRequest && DevelopmentPanelController.TryHandlePendingGrowth()) return;
                    if (_family >= 0 && RealmProgression.Current != null)
                    {
                        RelicCollection.Buy(RealmProgression.Train, 2*_family+index,1);
                        return;
                    }
                    // 과거 미확정 요청은 지우지 않는다. 초기화 요청은 상태 조회만 하며 새 초기화를 시작하지 않는다.
                    bool ok = RubyProgression.HasPendingRequest
                        ? LocalProgression.State.PendingRubyRequestIsReset ? RubyProgression.RefreshPending() : RubyProgression.RetryPending()
                        : RubyProgression.Enhance(index==1);
                    if (!ok) UIManager.Instance.ShowToast("루비 조건과 전투 보상 정산 상태를 확인해 주세요.");
                });
            }
            Refresh();
        }
        private static string Bonus(int level) => $"+{(BalanceMath.RubyMultiplier(level) - 1m) * 100m:0}%";

        private void Refresh()
        {
            var state=LocalProgression.State;
            if (_choices != null)
            {
                _choices.gameObject.SetActive(state.Realm != null);
                if (state.Realm == null) _family = -1;
                for (int i=0; i<_filters.Length; i++)
                    _filters[i].targetGraphic.color = i == _family+1 ? UguiTheme.RoyalBlue : UguiTheme.RusticSurface;
            }
            bool batch = EconomyBatchProgression.Available;
            var projection = batch ? EconomyBatchProgression.GetProjection() : default;
            bool recovering = batch && (!EconomyBatchProgression.RecoveryComplete ||
                EconomyBatchProgression.HasUnknownResult && !EconomyBatchProgression.IsStorageRetryWaiting);
            bool held = EconomyBatchProgression.HasHeldSpending;
            for(int i=0;i<2;i++)
            {
                if(_cards[i]==null) continue;
                if (_family >= 0 && state.Realm != null)
                {
                    int id = _family*2+i, rank = state.Realm.Jobs[id];
                    int price = RealmProgression.TrainingCost(rank);
                    int members = state.Jobs.Values.Count(job => RealmProgression.Family(job) == _family);
                    string effect = $"{RealmProgression.TrainingBonus(id,rank)}%";
                    if (rank < 5) effect += $" → {RealmProgression.TrainingBonus(id,rank+1)}%";
                    _cards[i].Set(RealmProgression.Training[id], $"Lv. {rank}/5",
                        $"{RealmProgression.TrainingEffects[id]}\n{effect}  ·  {members}명 적용",UguiTheme.RoyalBlue);
                    bool retry = state.PendingRealm?.Kind == RealmProgression.Train && state.PendingRealm.Target == id;
                    bool afford = (projection.Valid ? projection.Ruby : LocalProgression.Balance(eCurrency.Ruby)) >= price;
                    bool open = RubyProgression.Unlocked;
                    string button = retry ? "결과 확인" : state.PendingRealm != null ? "이전 요청 확인" : !open ? "잠김" :
                        rank == 5 ? "강화 완료" : !afford ? "루비 부족" : "1회 강화";
                    _buy[i].Set(button, !open ? "메인 2-5 완료" : rank == 5 ? "최대 Lv. 5" : $"{price} 루비",
                        retry || open && afford && rank < 5 && state.PendingRealm == null && !recovering && !held);
                    continue;
                }
                int confirmedLevel=i==1?state.RubyExpLevel:state.RubyGoldLevel;
                int level=projection.Valid ? i==1 ? projection.RubyExpLevel : projection.RubyGoldLevel : confirmedLevel;
                long? cost=BalanceMath.RubyCost(level);
                bool unlocked=RubyProgression.Unlocked;
                long ruby=projection.Valid ? projection.Ruby : LocalProgression.Balance(eCurrency.Ruby);
                bool capped=i==1 && state.AccountLevel>=BalanceMath.AccountCap;
                bool available = batch || RubyProgression.Available, busy = RubyProgression.IsBusy;
                bool pending = RubyProgression.HasPendingRequest, queued = RubyProgression.WaitingForWave;
                string multiplier = Bonus(level);
                string preview = level == confirmedLevel ? "" : "예상 ";
                string detail = !available ? "서버 연동 준비 중" : busy ? "서버 확인 중" :
                    pending ? "이전 요청 확인 필요" : recovering ? "저장된 결과 확인 필요" :
                    held ? "보류한 강화 확인 필요" : queued ? "이전 강화 처리 대기" :
                    !unlocked ? "메인 2-5 클리어 후 해금" :
                    !cost.HasValue || capped ? $"{preview}{multiplier}" :
                    $"{preview}{multiplier} → {Bonus(level+1)}";
                string levelText = $"Lv. {level}/{BalanceMath.RubyCap}";
                if (_cards[i].levelLabel?.text != levelText || _cards[i].bonusLabel?.text != detail)
                    _cards[i].Set(i==1?"경험치 획득":"골드 획득",levelText,detail,UguiTheme.RoyalBlue);
                if (pending && state.PendingRubyRequestExperience == (i==1))
                {
                    _buy[i].Set(state.PendingRubyRequestIsReset ? "요청 확인" : "요청 재시도",
                        state.PendingRubyRequestIsReset ? "서버 결과" : "기존 요청 ID",available && !busy);
                }
                else if (!pending && (recovering || held))
                {
                    _buy[i].Set(recovering ? "결과 확인" : "입력 확인",
                        recovering ? "확인 후 육성" : "수량·비용 확인", true);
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
