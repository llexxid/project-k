using UnityEngine;
using Scripts.Core;
using System.Collections.Generic;

namespace KingdomIdle.UGUI
{
    // Panel_Guide 셸에 퀘스트 목록을 바인딩한다.
    // 단계 카드는 Item_GuideStepRow, 빈 상태 힌트는 Item_GuideEmptyHint 프리팹을 Instantiate 한다.
    // (런타임 코드빌드 제거 — 팩토리 코드생성을 참조하지 않는다)
    public static class GuidePanelController
    {
        public static void Populate(GuidePanelView view, System.Action onProgressChanged = null)
        {
if (view == null || view.listContent == null) return;
            var balance = view.GetComponent<BalanceQuestPanel>() ?? view.gameObject.AddComponent<BalanceQuestPanel>();
            balance.Bind(view);
    }

        private static void ShowUpcoming(GuidePanelView view)
        {
            if (view == null) return;
            ClearList(view.listContent);
            if (view.progressFill != null) view.progressFill.transform.parent.gameObject.SetActive(false);
            var quests = QuestManager.Instance;
            var current = quests != null ? quests.GetActiveGuideState() : null;
            var definition = current != null ? quests.GetQuestDefinition(current.QuestId) : null;
            var visited = new HashSet<long>();
            var catalog = UIManager.Instance != null ? UIManager.Instance.Catalog : null;
            int count = 0;
            while (definition != null && definition.NextQuestId != 0 && visited.Add(definition.NextQuestId))
            {
                definition = quests.GetQuestDefinition(definition.NextQuestId);
                if (definition == null || definition.Category != eQuestCategory.Guide || catalog == null || catalog.itemGuideStepRow == null) break;
                var go = Object.Instantiate(catalog.itemGuideStepRow, view.listContent, false);
                var row = go.GetComponent<GuideStepRowView>();
                row.Set($"가이드 {definition.QuestId:N0}  ·  예정", definition.Description, "", false);
                if (row.checkButton != null) row.checkButton.gameObject.SetActive(false);
                row.titleLabel.fontSize = 26;
                row.titleLabel.color = UguiTheme.AccentGold;
                row.descLabel.fontSize = 30;
                var layout = row.descLabel.GetComponent<UnityEngine.UI.LayoutElement>();
                if (layout != null) layout.preferredHeight = 76;
                count++;
            }
            if (view.progressLabel != null) view.progressLabel.text = count > 0 ? "다음 가이드" : "가이드 안내";
            if (count == 0) AddEmptyHint(view, current != null ? "마지막 가이드를 진행하고 있습니다." : "현재 등록된 가이드를 모두 확인했습니다.");
        }

        private static void AddEmptyHint(GuidePanelView view, string text)
        {
            var catalog = UIManager.Instance != null ? UIManager.Instance.Catalog : null;
            if (catalog == null || catalog.itemGuideEmptyHint == null) return;

            var go = Object.Instantiate(catalog.itemGuideEmptyHint, view.listContent, false);
            var hint = go.GetComponent<GuideEmptyHintView>();
            if (hint != null) hint.SetText(text);
        }

        // 자식 셀 비활성화 후 파괴 (Destroy 지연이 레이아웃에 끼지 않게 — 마탑 팝업과 동일 관례)
        private static void ClearList(RectTransform content)
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                child.SetActive(false);
                Object.Destroy(child);
            }
        }
    }
}
