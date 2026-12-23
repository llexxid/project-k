using System.Collections.Generic;
using UnityEngine;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;

namespace KingdomIdle.UGUI
{
    /// <summary>
    /// 마탑 스킬 장착 팝업 컨트롤러 (프리팹 기반).
    /// 프리팹 Panel_MageTowerEquip(=MageTowerEquipPopupView)을 1회 인스턴스화해 캐시하고,
    /// 슬롯/보유스킬은 Item_MageEquipSlot / Item_MageSkillCell 프리팹으로 채운다.
    /// 코드로 UI 구조를 생성하지 않는다(런타임 코드빌드 제거 완료).
    /// 슬롯과 스킬을 선택한 뒤 명시적인 버튼으로 장착/교체/해제한다.
    /// </summary>
    public static class MageTowerPopupController
    {
        private static MageTowerEquipPopupView _view;
        private static readonly List<MageEquipSlotView> _slotViews = new();
        private static readonly List<CanvasGroup> _equippableItems = new();
        private static readonly Dictionary<int, MageSkillCellView> _cells = new();

        private static int _selectedSlot;
        private static bool _pickingMode;
        private static int _candidate = -1;
        private static MageTowerManager _subscribedManager;
        private static (long attack, decimal damage, decimal healing) _displayedInputs;

        public static bool IsOpen => _view != null && _view.gameObject.activeSelf;
        public static void RefreshIfOpen() { if (IsOpen) Refresh(); }

        public static void Show(int focusSlot = 0)
        {
            int slots = KingdomIdle.Balance.RealmProgression.SkillSlots;
            if (slots == 0) { UIManager.Instance.ShowToast("메인 1-5에서 마탑이 열립니다."); return; }
            _selectedSlot = Mathf.Clamp(focusSlot, 0, slots - 1);
            _pickingMode = true;
            _candidate = -1;
            if (!EnsureBuilt()) return;
            Subscribe();

            _view.gameObject.SetActive(true);
            _view.transform.SetAsLastSibling();   // BringToFront
            if (_view.panelBox != null) UITween.PopIn(_view.panelBox);
            Refresh();
        }

        public static void Hide()
        {
            Unsubscribe();
            if (_view == null) return;
            ExitPickingMode();
            _view.gameObject.SetActive(false);
            // (좌측 스킬 슬롯 HUD 제거됨 — 장착 변경은 AUTO 시전이 다음 틱에 그대로 반영한다)
        }

        /// <summary>최초 열기에서 실제 프리팹과 안내 대상을 연결하고 성공 여부를 반환한다. 대상 해제는 Anchor의 비활성화·파괴가 맡는다.</summary>
        private static bool EnsureBuilt()
        {
            if (_view != null) return true;

            var mgr = UIManager.Instance;
            if (mgr == null || mgr.LayerOverlays == null || mgr.Catalog == null || mgr.Catalog.popupMageTowerEquip == null)
            {
                Debug.LogWarning("[MageTowerPopup] 카탈로그의 popupMageTowerEquip 프리팹이 없습니다.");
                return false;
            }

            var go = Object.Instantiate(mgr.Catalog.popupMageTowerEquip, mgr.LayerOverlays, false);
            ModalBackHandler.Bind(go, Hide);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

            _view = go.GetComponent<MageTowerEquipPopupView>();
            if (_view == null)
            {
                Debug.LogError("[MageTowerPopup] MageTowerEquipPopupView 컴포넌트가 없습니다.");
                Object.Destroy(go);
                return false;
            }

            if (_view.backdropButton != null) _view.backdropButton.onClick.AddListener(Hide);
            if (_view.closeButton != null) _view.closeButton.onClick.AddListener(Hide);
            if (_view.equipButton != null) _view.equipButton.onClick.AddListener(ApplySelection);
            if (_view.unequipButton != null) _view.unequipButton.onClick.AddListener(RemoveSelection);
            if (_view.detailButton != null) _view.detailButton.onClick.AddListener(() => {
                int id = _candidate >= 0 ? _candidate : MageTowerManager.Instance.GetEquippedSkillId(_selectedSlot);
                if (id >= 0) MageTowerDetailPopupController.Show(id);
            });

            _cells.Clear();
            FeatureGuideAnchor.Bind(_view.invScroll.viewport, Direction.GameDirectTarget.MageSkillList);
            FeatureGuideAnchor.Bind(_view.slotsContainer, Direction.GameDirectTarget.MageEquippedSlots);
            FeatureGuideAnchor.Bind(_view.equipButton, Direction.GameDirectTarget.MageEquipAction);
            FeatureGuideAnchor.Bind(_view.unequipButton, Direction.GameDirectTarget.MageUnequipAction);
            BuildSlots(mgr);
            return true;
        }

        private static void BuildSlots(UIManager mgr)
        {
            _slotViews.Clear();
            if (_view.slotsContainer == null || mgr.Catalog.itemMageEquipSlot == null) return;

            for (int i = 0; i < MageTowerManager.SlotCount; i++)
            {
                int idx = i;
                var slotGo = Object.Instantiate(mgr.Catalog.itemMageEquipSlot, _view.slotsContainer, false);
                var slotView = slotGo.GetComponent<MageEquipSlotView>();
                if (slotView == null) continue;
                if (slotView.button != null)
                    slotView.button.onClick.AddListener(() => OnEquipSlotClicked(idx));
                _slotViews.Add(slotView);
            }
        }

        private static void Refresh()
        {
            var mgr = MageTowerManager.Instance;
            if (mgr == null || _view == null) return;

            for (int i = 0; i < _slotViews.Count && i < MageTowerManager.SlotCount; i++)
            {
                bool available = i < KingdomIdle.Balance.RealmProgression.SkillSlots;
                _slotViews[i].button.interactable = available;
                if (!available)
                {
                    _slotViews[i].Set(null, $"{Mathf.Max(1, i + 1)}-5", false, false);
                    continue;
                }
                int skillId = mgr.GetEquippedSkillId(i);
                var so = skillId >= 0 ? mgr.GetSkillById(skillId) : null;
                bool active = _pickingMode && i == _selectedSlot;
                _slotViews[i].Set(so != null ? so.DisplayIcon(mgr.IsBloomEnabled(skillId)) : null, so != null ? so.DisplayName(mgr.IsBloomEnabled(skillId)) : null, so == null, active);
            }

            RebuildInventory(mgr);
            RefreshActions(mgr);
        }

        private static void OnPermanentInputsChanged()
        {
            var mgr = MageTowerManager.Instance;
            if (!IsOpen || mgr == null) return;
            var inputs = MageSkillPresentation.PowerInputs(mgr);
            if (_displayedInputs == inputs) return;
            _displayedInputs = inputs;
            // 숫자 표기 전환 때도 새 위력을 쓰도록 피해 문구와 바인딩만 함께 바꾼다.
            foreach (var entry in _cells)
            {
                int id = entry.Key;
                if (entry.Value == null || !mgr.IsOwned(id)) continue;
                var skill = mgr.GetSkillById(id);
                if (skill != null) entry.Value.SetPower(skill, true, mgr.CastPower(skill, inputs.attack), mgr.IsBloomEnabled(id));
            }
        }

        private static void RebuildInventory(MageTowerManager mgr)
        {
            if (_view == null || _view.invGrid == null) return;
            _displayedInputs = MageSkillPresentation.PowerInputs(mgr);
            _equippableItems.Clear();

            var catalog = UIManager.Instance != null ? UIManager.Instance.Catalog : null;
            if (catalog == null || catalog.itemMageSkillCell == null) return;

            var skills = mgr.GetAllSkills();
            for (int i = 0; i < skills.Count; i++)
            {
                var skill = skills[i];
                if (skill == null) continue;

                int id = skill.id;
                bool owned = mgr.IsOwned(id);
                bool equipped = owned && mgr.IsEquipped(id);
                bool equippable = owned && !equipped;

                if (!_cells.TryGetValue(id, out var cell) || cell == null)
                {
                    var cellGo = Object.Instantiate(catalog.itemMageSkillCell, _view.invGrid, false);
                    cell = cellGo.GetComponent<MageSkillCellView>();
                    if (cell == null) continue;
                    _cells[id] = cell;
                }

                long dmg = owned ? mgr.CastPower(skill, _displayedInputs.attack) : 0;
                cell.Set(skill, owned, equipped, dmg, mgr.IsBloomEnabled(id), () => OnInvItemTapped(id, equippable));
                if (id == _candidate && cell.frameImage != null) cell.frameImage.color = MageSkillPresentation.Accent;

                if (equippable && cell.canvasGroup != null)
                    _equippableItems.Add(cell.canvasGroup);
            }
        }

        private static void OnInvItemTapped(int skillId, bool equippable)
        {
            var mgr = MageTowerManager.Instance;
            if (mgr == null) return;

            _candidate = skillId;
            Refresh();
        }

        private static void OnEquipSlotClicked(int slotIndex)
        {
            var mgr = MageTowerManager.Instance;
            if (mgr == null) return;

            if (slotIndex >= KingdomIdle.Balance.RealmProgression.SkillSlots) return;
            _selectedSlot = slotIndex;
            _pickingMode = true;
            Refresh();
        }

        private static void RefreshActions(MageTowerManager mgr)
        {
            int current = mgr.GetEquippedSkillId(_selectedSlot);
            var chosen = mgr.GetSkillById(_candidate);
            string currentName = mgr.GetSkillById(current)?.DisplayName(mgr.IsBloomEnabled(current)) ?? "빈 슬롯";
            bool canEquip = chosen != null && mgr.IsOwned(_candidate) && current != _candidate;
            if (_view.selectionLabel != null)
                _view.selectionLabel.text = chosen == null ? $"슬롯 {_selectedSlot + 1} · {currentName}\n목록에서 사용할 스킬을 선택하세요." :
                    $"슬롯 {_selectedSlot + 1} · {currentName} → {chosen.DisplayName(mgr.IsBloomEnabled(_candidate))}\n{(mgr.IsOwned(_candidate) ? "마탑을 길게 누르면 자동 시전합니다." : "뽑기에서 획득하면 장착할 수 있습니다.")}";
            if (_view.equipButton != null) _view.equipButton.interactable = canEquip;
            if (_view.equipLabel != null) _view.equipLabel.text = chosen != null && mgr.IsEquipped(_candidate) && current != _candidate ? "자리 바꾸기" : current >= 0 ? "교체" : "장착";
            if (_view.unequipButton != null) _view.unequipButton.interactable = current >= 0;
            if (_view.detailButton != null) _view.detailButton.interactable = chosen != null || current >= 0;
            if (mgr.IsBusy)
            {
                if (_view.equipButton != null) _view.equipButton.interactable = false;
                if (_view.unequipButton != null) _view.unequipButton.interactable = false;
            }
        }

        // 장착·해제는 서버(OnSetSkillLoadout)가 확정한다. Pending이면 응답까지 버튼을 잠그고 완료 이벤트가 다시 그린다.
        private static void ApplySelection()
        {
            var mgr = MageTowerManager.Instance;
            if (mgr == null || _candidate < 0) return;
            var result = mgr.TryEquipEx(_selectedSlot, _candidate);
            if (result == MageTowerManager.MageActionResult.Pending) { SetPending("장착 요청 중…"); return; }
            if (result == MageTowerManager.MageActionResult.Busy) return;
            Refresh();
            if (_view.selectionLabel != null) _view.selectionLabel.text = MageTowerDetailPopupController.DescribeGate(result);
        }
        private static void RemoveSelection()
        {
            var mgr = MageTowerManager.Instance;
            if (mgr == null) return;
            var result = mgr.TryUnequipEx(_selectedSlot);
            if (result == MageTowerManager.MageActionResult.Pending) { SetPending("해제 요청 중…"); return; }
            if (result == MageTowerManager.MageActionResult.Busy) return;
            Refresh();
            if (_view.selectionLabel != null) _view.selectionLabel.text = MageTowerDetailPopupController.DescribeGate(result);
        }

        private static void SetPending(string text)
        {
            if (_view == null) return;
            if (_view.equipButton != null) _view.equipButton.interactable = false;
            if (_view.unequipButton != null) _view.unequipButton.interactable = false;
            if (_view.selectionLabel != null) _view.selectionLabel.text = text;
        }

        private static void Subscribe()
        {
            var mgr = MageTowerManager.Instance;
            Unsubscribe();
            if (mgr == null) return;
            _subscribedManager = mgr;
            PartyPassiveEffectController.PermanentInputsChanged += OnPermanentInputsChanged;
            LocalProgression.Changed += OnPermanentInputsChanged;
            mgr.OnActionCompleted += OnActionCompleted;
            mgr.OnStateChanged += RefreshIfOpen;
        }

        private static void Unsubscribe()
        {
            PartyPassiveEffectController.PermanentInputsChanged -= OnPermanentInputsChanged;
            LocalProgression.Changed -= OnPermanentInputsChanged;
            if (_subscribedManager != null)
            {
                _subscribedManager.OnActionCompleted -= OnActionCompleted;
                _subscribedManager.OnStateChanged -= RefreshIfOpen;
            }
            _subscribedManager = null;
        }

        /// <summary>서버 응답 적용 뒤 슬롯·목록을 다시 그린다. 편성 거절은 선택 안내 줄에 문구를 남긴다.</summary>
        private static void OnActionCompleted(MageTowerManager.MageActionInfo info)
        {
            if (_view == null || !_view.gameObject.activeSelf) return;
            bool loadout = info != null && info.Kind == MageTowerManager.MageActionKind.Loadout;
            if (loadout && info.Ok) _candidate = -1;
            if (loadout || info?.Ok != true) Refresh();
            if (loadout && !info.Ok && _view.selectionLabel != null) _view.selectionLabel.text = info.Failure;
        }

        private static void ExitPickingMode()
        {
            _pickingMode = false;
            if (_view != null && _view.pulse != null) _view.pulse.Stop();
        }

        private static void UpdatePulseState()
        {
            if (_view == null || _view.pulse == null) return;
            if (_pickingMode && _equippableItems.Count > 0)
                _view.pulse.Begin(_equippableItems);
            else
                _view.pulse.Stop();
        }
    }
}
