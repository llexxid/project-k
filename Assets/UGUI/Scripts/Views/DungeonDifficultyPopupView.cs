using System.Collections;
using System.Collections.Generic;
using KingdomIdle.Balance;
using Scripts.Core;
using Scripts.Core.Manager;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.UGUI
{
    public sealed class DungeonDifficultyPopupView : MonoBehaviour
    {
        [SerializeField] private Button backdropButton;
        [SerializeField] private Button enterButton;
        [SerializeField] private Image mainImage;
        [SerializeField] private TMP_Text dungeonName;
        [SerializeField] private TMP_Text description;
        [SerializeField] private TMP_Text selectedDifficultyLabel;
        [SerializeField] private ScrollRect difficultyScroll;
        [SerializeField] private DungeonDifficultyRowView[] difficultyRows;
        [SerializeField] private DungeonInfoCarouselView clearRewardCarousel;
        [SerializeField] private DungeonInfoCarouselView monsterCarousel;
        [SerializeField] private DungeonDifficultyDisplayData[] placeholderDifficulties;
        [SerializeField] private long placeholderCurrentPower = 4000;
        [SerializeField] private Sprite[] placeholderClearRewards;
        [SerializeField] private Sprite[] placeholderMonsters;

        internal eStageType GuideType { get; private set; }
        private int selectedDifficulty = 1;
        [System.NonSerialized] private eStage selectedStageId;
        private bool hasDifficultyData;
        private readonly Dictionary<int, eStage> stageIdsByNumber = new();
        private readonly HashSet<int> unlockedNumbers = new();
        private static readonly Dictionary<eStage, int> LastSelection = new();
        [System.NonSerialized] private eStage dungeonKey;
        private bool entryPending;
        private int displayedTickets = -1, displayedGoldLevel = -1;
        private long displayedRemainder = -1;
        private TMP_Text enterButtonLabel;

        private void OnEnable() => LocalProgression.Changed += RefreshSelection;
        private void RefreshSelection()
        {
            if (selectedStageId == default || entryPending) return;
            var state = LocalProgression.State;
            int tickets = BattleEconomy.Tickets(StageParser.GetStageType(selectedStageId));
            if (tickets != displayedTickets || state.RubyGoldLevel != displayedGoldLevel ||
                (state.Economy?.Server?.GoldRemainderMicros ?? state.GoldRemainder) != displayedRemainder) SelectDifficulty(selectedDifficulty);
        }

        private void OnDisable()
        {
            LocalProgression.Changed -= RefreshSelection;
            StopAllCoroutines();
            entryPending = false;
        }

        private void Awake()
        {
            NumberNotationBinding.Bind(this, () => { if (selectedDifficulty > 0) SelectDifficulty(selectedDifficulty); });
            ModalBackHandler.Bind(gameObject, Hide);
            if (backdropButton != null)
                backdropButton.onClick.AddListener(Hide);
            if (enterButton != null)
                enterButton.onClick.AddListener(HandleEnterClicked);

            SetInfoItems(placeholderClearRewards, placeholderMonsters);
        }

        private void OnDestroy()
        {
            if (backdropButton != null)
                backdropButton.onClick.RemoveListener(Hide);
            if (enterButton != null)
                enterButton.onClick.RemoveListener(HandleEnterClicked);
        }

        /// <summary>원본 카드의 던전 종류·해금 상태로 상세를 표시하고 설명 영역을 안내에 등록한다. 입장은 실행하지 않으며 숨김 시 Anchor가 등록을 해제한다.</summary>
        public void Show(DungeonCardView card)
        {
            if (card == null)
                return;

            if (!hasDifficultyData)
                SetDifficultyData(placeholderDifficulties, placeholderCurrentPower);

            if (dungeonName != null)
                dungeonName.text = card.DungeonName;
            if (description != null && selectedDifficulty == 0)
                description.text = card.DungeonType == eStageType.RubyDungeon
                    ? LocalProgression.State.Realm == null ? "서버 업데이트 후 이용할 수 있습니다." : "메인 2-5를 클리어하면 입장할 수 있습니다."
                    : "메인 1-11을 클리어하면 입장할 수 있습니다.";

            GuideType = card.DungeonType;
            gameObject.SetActive(true);
            FeatureGuideAnchor.Bind(description, Direction.GameDirectTarget.DungeonDetail);
            FeatureGuideAnchor.Bind(backdropButton, Direction.GameDirectTarget.DungeonDetailClose);
            transform.SetAsLastSibling();
            Canvas.ForceUpdateCanvases();
            if (difficultyScroll != null)
                difficultyScroll.verticalNormalizedPosition = 1f;
            if (selectedDifficulty > 0)
                SelectDifficulty(selectedDifficulty);
        }

        public void Hide()
        {
            gameObject.SetActive(false);
        }

        public void SetDifficultyData(
            IReadOnlyList<DungeonDifficultyDisplayData> difficulties,
            long currentPower)
        {
            if (difficultyRows == null)
                return;

            hasDifficultyData = true;
            selectedStageId = default;
            stageIdsByNumber.Clear();
            unlockedNumbers.Clear();
            dungeonKey = difficulties != null && difficulties.Count > 0 ? difficulties[0].stageId : default;
            int firstUnlockedStage = 0;
            for (int i = 0; i < difficultyRows.Length; i++)
            {
                DungeonDifficultyRowView row = difficultyRows[i];
                bool hasData = difficulties != null && i < difficulties.Count;
                if (row == null)
                    continue;

                row.gameObject.SetActive(true);
                if (!hasData)
                {
                    row.ConfigureUnavailable(i + 1);
                    continue;
                }

                DungeonDifficultyDisplayData data = difficulties[i];
                int stageNumber = data.StageNumber > 0
                    ? data.StageNumber
                    : i + 1;
                if (data.HasStage)
                    stageIdsByNumber[stageNumber] = data.stageId;
                row.Configure(
                    stageNumber,
                    data.isUnlocked,
                    data.recommendedPower,
                    currentPower,
                    SelectDifficulty);
                if (firstUnlockedStage == 0 && data.isUnlocked)
                    firstUnlockedStage = stageNumber;
                if (data.isUnlocked) unlockedNumbers.Add(stageNumber);
            }

            selectedDifficulty = firstUnlockedStage;
            if (LastSelection.TryGetValue(dungeonKey, out int previous) && unlockedNumbers.Contains(previous)) selectedDifficulty = previous;
            if (selectedDifficulty > 0)
                SelectDifficulty(selectedDifficulty);
            else if (selectedDifficultyLabel != null)
                selectedDifficultyLabel.text = "선택 가능한 난이도 없음";

            RefreshEnterButton();
        }

        public void SetInfoItems(
            IReadOnlyList<Sprite> clearRewards,
            IReadOnlyList<Sprite> monsters)
        {
            if (clearRewardCarousel != null)
                clearRewardCarousel.SetItems(clearRewards);
            if (monsterCarousel != null)
                monsterCarousel.SetItems(monsters);
            bool hasRewards = clearRewards != null && clearRewards.Count > 0;
            bool hasMonsters = monsters != null && monsters.Count > 0;
            var infoRow = transform.Find("Window/InfoRow");
            if (infoRow != null) infoRow.gameObject.SetActive(hasRewards || hasMonsters);
        }

        private void SelectDifficulty(int stage)
        {
            if (entryPending) return;
            if (!unlockedNumbers.Contains(stage)) return;
            selectedDifficulty = stage;
            LastSelection[dungeonKey] = stage;
            selectedStageId = stageIdsByNumber.TryGetValue(stage, out eStage stageId)
                ? stageId
                : default;
            displayedTickets = BattleEconomy.Tickets(StageParser.GetStageType(selectedStageId));
            var state = LocalProgression.State;
            displayedGoldLevel = state.RubyGoldLevel;
            displayedRemainder = state.Economy?.Server?.GoldRemainderMicros ?? state.GoldRemainder;
            RefreshEnterButton();
            if (selectedDifficultyLabel != null)
                selectedDifficultyLabel.text = $"{selectedDifficulty}단계 · 입장권 {displayedTickets}/2";
            if (description != null)
            {
                var type = StageParser.GetStageType(selectedStageId);
                var record = StageCatalogRules.Get(type, selectedDifficulty);
                int enemies = 0;
                foreach (var entry in record.MonsterEntries) enemies += entry.Count;
                if (type == eStageType.RubyDungeon)
                {
                    var bonus = state.RubyDungeonClear < selectedDifficulty ? record.Encounter.FirstClearRuby : 0;
                    decimal baseRuby = record.Encounter.ClearRuby + bonus;
                    long total = BalanceMath.Round(baseRuby * (1m + RealmProgression.Relic(RealmProgression.Pick)));
                    string detail = bonus > 0 ? $"기본 {record.Encounter.ClearRuby}개  ·  최초 +{bonus}개" : $"기본 {record.Encounter.ClearRuby}개  ·  최초 보상 수령 완료";
                    description.text = $"보스 {enemies}명 연속 처치  ·  각 {record.TimeLimitSec:0}초\n{detail}\n" +
                        (total > baseRuby ? $"총 {total} 루비  ·  곡괭이 +{total-baseRuby}개 포함" : $"총 {total} 루비");
                }
                else
                {
                    long remainder = displayedRemainder;
                    long reward = BalanceMath.WithRemainder(StageCatalogRules.DungeonReward(true, selectedDifficulty), displayedGoldLevel, ref remainder);
                    description.text = $"제한시간: {record.TimeLimitSec:0}초\n등장 미믹: {enemies}\n최대 획득 골드: {NumberNotation.Format(reward)}";
                }
            }

            if (difficultyRows == null)
                return;

            foreach (DungeonDifficultyRowView row in difficultyRows)
            {
                if (row != null)
                    row.SetSelected(row.Stage == selectedDifficulty);
            }
        }

        private void HandleEnterClicked()
        {
            if (selectedStageId == default || entryPending)
                return;
            entryPending = true;
            RefreshEnterButton();
            StartCoroutine(EnterWhenReady(selectedStageId));
        }

        private void RefreshEnterButton()
        {
            if (enterButton == null) return;
            bool supported = selectedStageId != default && StageParser.GetStageType(selectedStageId) is eStageType.GoldDungeon or eStageType.RubyDungeon;
            enterButton.interactable = !entryPending && supported && displayedTickets > 0;
            if (enterButtonLabel == null) enterButtonLabel = enterButton.GetComponentInChildren<TMP_Text>(true);
            if (enterButtonLabel == null) return;
            string text = entryPending ? "입장 대기 중" : selectedStageId == default ? "입장 잠김" :
                !supported ? "준비 중" :
                displayedTickets <= 0 ? "입장권 없음" : "입장하기";
            if (enterButtonLabel.text != text) enterButtonLabel.text = text;
        }

        private IEnumerator EnterWhenReady(eStage stage)
        {
            StageManager stageManager = StageManager.Instance;
            // A normal wave can finish between the touch and this callback. Keep
            // that one request through its short transition, but recheck all
            // entry rules before spending a ticket. Closing the popup cancels it.
            float deadline = Time.unscaledTime + 5;
            while (stageManager != null && StageParser.GetStageType(stageManager.CurrentStage) == eStageType.Main &&
                (stageManager.CurrentRunState == eStageRunState.Entering ||
                 stageManager.CurrentRunState == eStageRunState.Transitioning ||
                 stageManager.CurrentRunState == eStageRunState.Resolving) && Time.unscaledTime < deadline)
                yield return null;
            entryPending = false;
            if (stageManager == null ||
                !stageManager.TryEnterDungeon(stage))
            {
                SelectDifficulty(selectedDifficulty);
                UIManager.Instance?.ShowToast("현재는 입장할 수 없습니다. 해금 조건과 진행 중인 전투를 확인해 주세요.");
                yield break;
            }

            GameObject panel = transform.parent != null
                ? transform.parent.gameObject
                : null;
            Hide();

            if (UIManager.Instance != null)
                UIManager.Instance.PopPanel();
            else if (panel != null)
                panel.SetActive(false);
        }
    }
}
