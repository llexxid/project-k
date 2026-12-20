using System.Collections.Generic;
using KingdomIdle.Balance;
using Scripts.Core;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    /// <summary>
    /// 뽑기 결과 팝업 (UITKUIManager.ShowGachaResultPopup 영역 이식).
    /// 아이콘+개수 카드 그리드와 완료 / 다시뽑기x1 / 다시뽑기xN 버튼을 표시한다.
    /// </summary>
    public static class GachaResultPopupController
    {
        private static GameObject _instanceGo;
        private static UIManager _host;
        private static bool _flaring;
        private static System.Action _refreshRePull;
        private static EquipmentManager _equipment;
        private static System.Action _onClosed;

        public static bool IsOpen => _instanceGo != null;

        /// <summary>저장된 뽑기 결과를 기존 팝업에 표시하고 실제 확인 버튼을 안내 대상으로 연결한다. 이전 결과 창은 먼저 정리한다.</summary>
        public static void Show(UIManager host, List<KingdomIdle.Gacha.GachaRewardEntry> results,
            KingdomIdle.Gacha.GachaTableSO table, int lastPullCount) => ShowOwned(host, results, table, lastPullCount, null);

        internal static GameObject ShowOwned(
            UIManager host,
            List<KingdomIdle.Gacha.GachaRewardEntry> results,
            KingdomIdle.Gacha.GachaTableSO table,
            int lastPullCount, System.Action onClosed)
        {
            Close();
            _host = host;

            if (results == null || results.Count == 0)
            {
                host.ShowToast("뽑기 결과가 없습니다.");
                return null;
            }

            if (host.Catalog == null || host.Catalog.popupGachaResult == null)
            {
                Debug.LogError("[GachaResultPopup] popupGachaResult 프리팹이 카탈로그에 없습니다.");
                return null;
            }

            _instanceGo = Object.Instantiate(host.Catalog.popupGachaResult, host.LayerOverlays, false);
            try
            {
            ModalBackHandler.Bind(_instanceGo, Close);
            var view = _instanceGo.GetComponent<GachaResultPopupView>();
            if (view == null)
            {
                Debug.LogError("[GachaResultPopup] GachaResultPopupView 컴포넌트가 없습니다.");
                Object.Destroy(_instanceGo);
                _instanceGo = null;
                return null;
            }
            _onClosed = onClosed;

            // 등급을 제목으로 먼저 공개하지 않고 해당 카드의 한 바퀴가 끝날 때 강조한다.
            var bestRarity = ComputeBestRarity(results);
            if (view.title != null)
            {
                view.title.text = BuildTitleText(null);
                view.title.color = TitleColor(null);
            }

            // 아이템별 합산 후 등급순 정렬 (Epic → Rare → Normal → Skill → Currency)
            var merged = MergeResults(results);
            merged.Sort(CompareResultEntries);
            view.SetResultCount(merged.Count);

            var popup = _instanceGo;
            bool isMagePull = table != null && table.gachaType == KingdomIdle.Gacha.eGachaType.Skill;
            bool titleRevealAssigned = false;
            foreach (var m in merged)
            {
                var card = AddResultCard(host, view, m.entry, m.count, m.mailed, bestRarity);
                if (card == null) continue;
                if (isMagePull && m.entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Skill)
                {
                    GachaCardReveal.Play(card, 2f, MageSkillPresentation.Accent);
                    continue;
                }
                if (isMagePull && m.entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Currency)
                {
                    GachaCardReveal.Play(card, .55f, UguiTheme.RarityNormal);
                    continue;
                }
                if (m.entry.rewardType != KingdomIdle.Gacha.eGachaRewardType.Equipment || m.entry.equipmentData == null) continue;

                var rarity = m.entry.equipmentData.rarity;
                System.Action onRevealed = null;
                if (!titleRevealAssigned && bestRarity.HasValue && rarity == bestRarity.Value)
                {
                    titleRevealAssigned = true;
                    onRevealed = () =>
                    {
                        if (_instanceGo != popup || view == null || !view.isActiveAndEnabled || view.title == null) return;
                        view.title.text = BuildTitleText(bestRarity);
                        view.title.color = TitleColor(bestRarity);
                    };
                }
                GachaCardReveal.Play(card, rarity, onRevealed);
            }

            BindButtons(view, table, lastPullCount);
            view.RefreshLayoutNow();
            FeatureGuideAnchor.Bind(view.btnDone, Direction.GameDirectTarget.GachaResultClose);

            _instanceGo.transform.SetAsLastSibling();
            if (view.box != null) UITween.PopIn(view.box);
            return _instanceGo;
            }
            catch { Close(); throw; }
        }

        /// <summary>확인 또는 화면 정리 시 결과 창을 즉시 비활성화한 뒤 파괴한다. 지연 Destroy 중에도 이전 입력·Anchor가 남지 않는다.</summary>
        public static void Close()
        {
            var closed = _onClosed;
            _onClosed = null;
            EconomyBridge.OnAmountChanged -= OnWalletChanged;
            EconomyBatchProgression.Changed -= RefreshRePull;
            if (_equipment != null) _equipment.OnEquipmentStateChanged -= RefreshRePull;
            _equipment = null;
            _refreshRePull = null;
            _flaring = false;
            if (_instanceGo != null)
            {
                _instanceGo.SetActive(false);
                Object.Destroy(_instanceGo);
                _instanceGo = null;
            }
            closed?.Invoke();
        }

        private static GachaCardItemView AddResultCard(
            UIManager host,
            GachaResultPopupView view,
            KingdomIdle.Gacha.GachaRewardEntry entry,
            int count,
            int mailed,
            eEquipmentRarity? bestRarity)
        {
            if (host.Catalog.itemGachaCard == null || view.grid == null) return null;

            var cardGo = Object.Instantiate(host.Catalog.itemGachaCard, view.grid, false);
            var card = cardGo.GetComponent<GachaCardItemView>();
            if (card == null) return null;

            // 등급 테두리
            Color frameColor = new Color(1f, 1f, 1f, 0.25f);
            Color fallbackColor = UguiTheme.TextPrimary;
            string fallbackText = null;

            if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Equipment && entry.equipmentData != null)
            {
                frameColor = UguiTheme.RarityColor(entry.equipmentData.rarity);

            }
            else if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Currency
                     && entry.currency is eCurrency.ClassFragment or eCurrency.AncientCoin)
            {
                frameColor = UguiTheme.CurrencyAccentColor(entry.currency);
                fallbackText = RewardPresentation.Name(entry.currency);
                fallbackColor = frameColor;
            }
            else if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Currency
                     && entry.currency == eCurrency.ArcaneKnowledge)
            {
                frameColor = UguiTheme.RarityArcane;
                fallbackText = "비전지식";
                fallbackColor = UguiTheme.RarityArcane;
            }
            else if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Skill)
            {
                frameColor = MageSkillPresentation.Accent;
            }

            card.SetRarityFrame(frameColor);

            // 아이콘
            Sprite icon = entry.icon;
            if (icon == null && entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Currency)
                icon = RewardPresentation.Icon(entry.currency, host.Catalog);
            if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Equipment
                && entry.equipmentData != null && entry.equipmentData.icon != null)
            {
                icon = entry.equipmentData.icon;
            }
            else if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Skill && icon == null)
            {
                var mtMgr = KingdomIdle.MageTower.MageTowerManager.Instance;
                var so = mtMgr != null ? mtMgr.GetSkillById(entry.skillId) : null;
                if (so != null && so.icon != null) icon = so.icon;
            }


            card.SetIcon(icon, fallbackText, fallbackColor);

            // 이름
            string displayName;
            if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Equipment && entry.equipmentData != null)
            {
                displayName = entry.equipmentData.DisplayName;
            }
            else if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Skill && string.IsNullOrEmpty(entry.nameKor))
            {
                var mtMgr = KingdomIdle.MageTower.MageTowerManager.Instance;
                var so = mtMgr != null ? mtMgr.GetSkillById(entry.skillId) : null;
                displayName = so != null && !string.IsNullOrEmpty(so.nameKor) ? so.nameKor : (so != null ? so.nameEng : "?");
            }
            else if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Currency)
            {
                displayName = entry.currency == eCurrency.ArcaneKnowledge ? "비전 지식" :
                    entry.currency == eCurrency.ClassFragment ? "전직 파편" : !string.IsNullOrEmpty(entry.nameKor)
                    ? entry.nameKor
                    : RewardPresentation.Name(entry.currency);
            }

            else
            {
                displayName = string.IsNullOrEmpty(entry.nameKor) ? "?" : entry.nameKor;
            }

            if (card.nameLabel != null) card.nameLabel.text = displayName;

            // 수량 — "×1,500" 형식 (천단위 콤마 + 정식 곱셈 기호)
            if (card.subLabel != null)
            {
                bool fragments = entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Skill && entry.amount > 1;
                card.subLabel.text = fragments
                    ? $"중복 {count / KingdomIdle.MageTower.MageSkillRules.DuplicateFragments}회\n파편 {NumberNotation.Format(count)}개"
                    : entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Skill ? "스킬 최초 획득" : FormatGachaCount(count);
                if (entry.rewardType == KingdomIdle.Gacha.eGachaRewardType.Equipment && entry.equipmentData != null)
                    card.subLabel.text = EquipmentRarityLabel(entry.equipmentData.rarity) + "\n" + card.subLabel.text;
                if (mailed > 0) card.subLabel.text += $"\n우편 {mailed}개";
            }
            card.SetResultPresentation(view.ResultCount);
            if (mailed > 0 && card.subLabel != null) card.subLabel.fontSize = 32;
            return card;
        }

        private static string EquipmentRarityLabel(eEquipmentRarity rarity) => rarity switch
        { eEquipmentRarity.Epic => "에픽 장비", eEquipmentRarity.Rare => "레어 장비", _ => "일반 장비" };

        private static void BindButtons(GachaResultPopupView view, KingdomIdle.Gacha.GachaTableSO table, int lastPullCount)
        {
            if (view.btnDone != null)
                view.btnDone.onClick.AddListener(Close);

            if (view.btnRePull1 != null)
            {
                view.btnRePull1.onClick.AddListener(() => HandleRePull(view, view.btnRePull1, table, 1));
            }

            if (view.btnRePullN != null)
            {
                bool showN = lastPullCount > 1;
                view.btnRePullN.gameObject.SetActive(showN);
                if (showN)
                {
                    view.btnRePullN.onClick.AddListener(() => HandleRePull(view, view.btnRePullN, table, lastPullCount));
                }
            }

            _refreshRePull = () =>
            {
                if (view == null) return;
                var manager = KingdomIdle.Gacha.GachaManager.Instance;
                string one = RePullLabel(table, 1), many = RePullLabel(table, lastPullCount);
                if (view.btnRePull1Label != null && view.btnRePull1Label.text != one) view.btnRePull1Label.text = one;
                if (view.btnRePullNLabel != null && view.btnRePullNLabel.text != many) view.btnRePullNLabel.text = many;
                if (view.btnRePull1 != null) view.btnRePull1.interactable = !_flaring && manager != null && manager.CanPullMulti(table, 1);
                if (view.btnRePullN != null) view.btnRePullN.interactable = !_flaring && manager != null && manager.CanPullMulti(table, lastPullCount);
            };
            EconomyBridge.OnAmountChanged += OnWalletChanged;
            EconomyBatchProgression.Changed += RefreshRePull;
            if (table != null && table.gachaType == KingdomIdle.Gacha.eGachaType.Equipment)
            {
                _equipment = EquipmentManager.Instance;
                if (_equipment != null) _equipment.OnEquipmentStateChanged += RefreshRePull;
            }
            NumberNotationBinding.Bind(view, _refreshRePull);
            _refreshRePull();
        }

        private static string RePullLabel(KingdomIdle.Gacha.GachaTableSO table, int count)
            => table == null ? "다시 뽑기" : $"{count}회 더 뽑기\n{RewardPresentation.GachaCost(KingdomIdle.Gacha.GachaManager.Instance, table, count)}";

        private static void OnWalletChanged(eCurrency currency, long amount)
        {
            if (currency == eCurrency.AncientCoin || currency == eCurrency.EquipmentTicket || currency == eCurrency.MageTicket)
                _refreshRePull?.Invoke();
        }

        private static void RefreshRePull() => _refreshRePull?.Invoke();

        private static void HandleRePull(GachaResultPopupView view, UnityEngine.UI.Button button, KingdomIdle.Gacha.GachaTableSO table, int count)
        {
            if (_flaring || _host == null || !_host.AllowsRewardInput(_instanceGo)) return;
            var mgr = KingdomIdle.Gacha.GachaManager.Instance;
            if (mgr != null && mgr.IsPulling)
            {
                if (_host != null) _host.ShowToast("이미 뽑기가 진행 중입니다.");
                return;
            }
            if (table == null) return;

            if (mgr == null || !mgr.CanPullMulti(table, count))
            {
                _host?.ShowToast(mgr != null ? mgr.PullFailure(table, count) : "뽑기 정보를 준비하고 있습니다.");
                return;
            }

            GachaPanelController.PullAgain(table, count);
            var flare = button.GetComponent<GachaButtonFlare>();
            if (table.gachaType == KingdomIdle.Gacha.eGachaType.Skill && flare != null)
            {
                _flaring = true;
                flare.Play(Close, Close);
            }
            else Close();
        }

        // ═══════════════════════════════════════════
        //  결과 합산/정렬 유틸 (원본 로직 그대로)
        // ═══════════════════════════════════════════

        private static List<(KingdomIdle.Gacha.GachaRewardEntry entry, int count, int mailed)> MergeResults(
            List<KingdomIdle.Gacha.GachaRewardEntry> results)
        {
            var merged = new List<(KingdomIdle.Gacha.GachaRewardEntry entry, int count, int mailed)>();
            if (results == null) return merged;

            // 서버가 동일 보상(장비/스킬/파편)을 하나의 엔트리에 Count 로 묶어 내려주므로
            // 모든 타입에 대해 entry.amount 를 누적한다. (amount 가 0 이하이면 1 로 보정)
            foreach (var r in results)
            {
                if (r == null) continue;
                string key = MakeMergeKey(r);
                int amt = Mathf.Max(1, r.amount);

                bool found = false;
                for (int i = 0; i < merged.Count; i++)
                {
                    if (MakeMergeKey(merged[i].entry) == key)
                    {
                        merged[i] = (merged[i].entry, merged[i].count + amt, merged[i].mailed + r.mailedAmount);
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    merged.Add((r, amt, r.mailedAmount));
                }
            }
            return merged;
        }

        /// <summary>가챠 결과 카드의 수량 라벨 포맷: "×1" / "×1,500".</summary>
        private static string FormatGachaCount(int count)
        {
            int safe = Mathf.Max(1, count);
            return $"x{NumberNotation.Format(safe)}";
        }

        private static string MakeMergeKey(KingdomIdle.Gacha.GachaRewardEntry r)
        {
            if (r.rewardType == KingdomIdle.Gacha.eGachaRewardType.Equipment && r.equipmentData != null)
                return $"equip_{r.equipmentData.GetInstanceID()}";
            if (r.rewardType == KingdomIdle.Gacha.eGachaRewardType.Skill)
                return $"skill_{r.skillId}_{r.nameKor}"; // First unlock and duplicate fragments are different rewards.
            if (r.rewardType == KingdomIdle.Gacha.eGachaRewardType.Currency)
            {
                if (r.currency == eCurrency.ArcaneKnowledge) return $"currency_{r.currency}";
                // 전직 파편은 직업별로 분리 표시해야 하므로 nameKor 까지 키에 포함.
                return string.IsNullOrEmpty(r.nameKor)
                    ? $"currency_{r.currency}"
                    : $"currency_{r.currency}_{r.nameKor}";
            }
            return $"other_{r.nameKor}";
        }

        private static int CompareResultEntries(
            (KingdomIdle.Gacha.GachaRewardEntry entry, int count, int mailed) a,
            (KingdomIdle.Gacha.GachaRewardEntry entry, int count, int mailed) b)
        {
            int ra = GetResultSortRank(a.entry);
            int rb = GetResultSortRank(b.entry);
            return ra != rb ? ra - rb : 0;
        }

        private static int GetResultSortRank(KingdomIdle.Gacha.GachaRewardEntry e)
        {
            if (e == null) return 999;
            if (e.rewardType == KingdomIdle.Gacha.eGachaRewardType.Equipment && e.equipmentData != null)
            {
                switch (e.equipmentData.rarity)
                {
                    case eEquipmentRarity.Epic: return 0;
                    case eEquipmentRarity.Rare: return 1;
                    case eEquipmentRarity.Normal: return 2;
                }
            }

            if (e.rewardType == KingdomIdle.Gacha.eGachaRewardType.Skill) return 3;
            if (e.rewardType == KingdomIdle.Gacha.eGachaRewardType.Currency) return 4;
            return 5;
        }

        private static eEquipmentRarity? ComputeBestRarity(List<KingdomIdle.Gacha.GachaRewardEntry> results)
        {
            eEquipmentRarity? best = null;
            foreach (var r in results)
            {
                if (r == null) continue;
                if (r.rewardType != KingdomIdle.Gacha.eGachaRewardType.Equipment) continue;
                if (r.equipmentData == null) continue;

                var rar = r.equipmentData.rarity;
                if (!best.HasValue || (int)rar > (int)best.Value)
                    best = rar;
            }
            return best;
        }

        private static string BuildTitleText(eEquipmentRarity? best)
        {
            if (!best.HasValue) return "뽑기 결과";
            switch (best.Value)
            {
                case eEquipmentRarity.Epic: return "뽑기 결과 - 에픽 획득!";
                case eEquipmentRarity.Rare: return "뽑기 결과 - 레어 획득!";
                default: return "뽑기 결과";
            }
        }

        private static Color TitleColor(eEquipmentRarity? best)
        {
            if (!best.HasValue) return UguiTheme.AccentGoldStrong;
            switch (best.Value)
            {
                case eEquipmentRarity.Epic: return UguiTheme.RarityEpic;
                case eEquipmentRarity.Rare: return UguiTheme.RarityRare;
                default: return UguiTheme.RarityNormal;
            }
        }
    }
}
