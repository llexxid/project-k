using Scripts.Core;
using Scripts.Core.Manager;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    public sealed class DungeonPanelController : MonoBehaviour
    {
        private static readonly eStage[] GoldDungeonStages =
        {
            eStage.GoldDungeon1_1,
            eStage.GoldDungeon2_1,
            eStage.GoldDungeon3_1,
            eStage.GoldDungeon4_1,
            eStage.GoldDungeon5_1,
        };

        private static readonly eStage[] RubyDungeonStages =
        {
            eStage.RubyDungeon1_1, eStage.RubyDungeon2_1, eStage.RubyDungeon3_1,
            eStage.RubyDungeon4_1, eStage.RubyDungeon5_1
        };

        [SerializeField] private DungeonCardView[] cards;
        [SerializeField] private DungeonDifficultyPopupView difficultyPopup;

        /// <summary>안내가 중단된 상세 화면을 복원한다. 입장 로직은 호출하지 않고 기존 카드의 정보만 표시한다.</summary>
        internal void PrepareGuide(Direction.GuideContext context)
        {
            if (context == Direction.GuideContext.Dungeon) { if (difficultyPopup != null && difficultyPopup.gameObject.activeSelf) difficultyPopup.Hide(); return; }
            var type = context == Direction.GuideContext.GoldDungeonDetail ? eStageType.GoldDungeon : eStageType.RubyDungeon;
            if (difficultyPopup != null && difficultyPopup.gameObject.activeInHierarchy && difficultyPopup.GuideType == type) return;
            foreach (var card in cards) if (card != null && card.DungeonType == type) { OpenDifficultyPopup(card); return; }
        }

        private RectTransform _raid;
        private bool _unlocked, _rubyReady;
        private void RefreshRaid()
        {
            if (cards == null || cards.Length == 0 || cards[0] == null) return;
            bool rubyReady = StageManager.DungeonUnlocked(eStage.RubyDungeon1_1);
            if (rubyReady != _rubyReady)
            {
                _rubyReady = rubyReady;
                if (difficultyPopup != null && difficultyPopup.isActiveAndEnabled && difficultyPopup.GuideType == eStageType.RubyDungeon)
                    foreach (var card in cards)
                        if (card != null && card.DungeonType == eStageType.RubyDungeon) { OpenDifficultyPopup(card); break; }
            }
            bool unlocked = CrownRaidPanel.Unlocked;
            if (_raid != null && unlocked == _unlocked) return;
            if (_raid != null) { _raid.gameObject.SetActive(false); Destroy(_raid.gameObject); }
            _unlocked = unlocked;
            _raid = CrownRaidPanel.Entry(cards[0].transform.parent);
        }

        private void OnEnable()
        {
            if (cards == null)
                return;

            KingdomIdle.Balance.LocalProgression.Changed += RefreshRaid;
            RefreshRaid();
            foreach (DungeonCardView card in cards)
            {
                if (card != null)
                    card.Clicked += OpenDifficultyPopup;
            }
        }

        private void OnDisable()
        {
            KingdomIdle.Balance.LocalProgression.Changed -= RefreshRaid;
            if (cards == null)
                return;

            foreach (DungeonCardView card in cards)
            {
                if (card != null)
                    card.Clicked -= OpenDifficultyPopup;
            }
        }

        private void OpenDifficultyPopup(DungeonCardView card)
        {
            if (difficultyPopup == null || card == null) return;
            var stages = card.DungeonType switch
            {
                eStageType.GoldDungeon => GoldDungeonStages,
                eStageType.RubyDungeon => RubyDungeonStages,
                _ => null
            };
            if (stages == null) return;
            var difficulties = new DungeonDifficultyDisplayData[stages.Length];
            for (int i = 0; i < stages.Length; i++)
            {
                eStage stage = stages[i];
                bool isUnlocked = StageManager.DungeonUnlocked(stage);
                difficulties[i] = new DungeonDifficultyDisplayData(
                    stage,
                    isUnlocked,
                    0); // No authored recommendation exists; do not fabricate a power gate.
            }

            difficultyPopup.SetDifficultyData(
                difficulties,
                CombatPowerCalculator.CalculatePartyPowerV1(UserManager.Instance != null ? UserManager.Instance.GetPlayers() : null));
            difficultyPopup.Show(card);
        }

    }
}
