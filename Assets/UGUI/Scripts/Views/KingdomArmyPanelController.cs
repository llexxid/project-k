using KingdomIdle.Balance;
using KingdomIdle.Combat;
using Scripts.Core;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using KingdomIdle.KingdomArmy;

namespace KingdomIdle.UGUI
{
    /// <summary>
    /// 왕국군 패널 컨트롤러 (프리팹 기반).
    /// 각 서브 화면(종합/장비/스킬/전직)과 드릴다운(장비 상세/전직 상세)은
    /// 콘텐츠 프리팹(Panel_KA*) 을 스크롤 Content 에 Instantiate 하고 View 로 값을 채운다.
    /// 반복 셀/행은 기존 Item_* 프리팹(EquipCell/JobCard/SkillRow/NavTabButton/ActionButton/StatCompareRow)을 재사용한다.
    /// 코드로 UI 구조를 생성하지 않는다(UguiRuntimeFactory 참조 제거 완료).
    ///
    /// 플로우: 왕국군 메뉴 → (종합/장비/스킬/전직) 서브 메뉴
    /// 전직 메뉴 → 전직 선택지 → 전직 상세 팝업
    /// </summary>
    public static class KingdomArmyPanelController
    {
        private enum SubMenu { Character, Equipment, Skill, JobChange }

        private static readonly Color MemberTabActive = new Color(60f / 255f, 140f / 255f, 80f / 255f, 0.60f);
        private static readonly Color StatLineColor = new Color(1f, 1f, 1f, 0.70f);
        private static readonly Color PlaceholderColor = new Color(1f, 1f, 1f, 0.40f);
        private static readonly Color FragLockedColor = UguiTheme.WarnRed;

        private static int _activeMemberIndex;
        private static SubMenu _activeSubMenu;
        private static int _pendingMemberIndex = -1;   // 다음 Populate에서 선택할 멤버 (파티 HUD 초상화 탭 라우팅)
        private static SubMenu? _pendingSubMenu;
        public static void SetPendingEquipmentTab() => _pendingSubMenu = SubMenu.Equipment;
        public static void SetPendingJobChangeTab() => _pendingSubMenu = SubMenu.JobChange;

        /// <summary>패널을 열기 전에 호출하면 해당 멤버가 선택된 상태로 열린다 (1회성).</summary>
        public static void SetPendingMemberIndex(int index) => _pendingMemberIndex = index;

        private static KingdomArmyPanelView _view;
        private static System.Type _contentPage;
        private static readonly List<NavTabButtonView> _memberTabButtons = new();
        private static readonly List<NavTabButtonView> _navButtons = new();
        private static readonly List<SubMenu> _navMenus = new();

        // 캐시된 플레이어 목록
        private static List<Player> _players;
        private static KingdomArmyManager _mgr;
        private static Scripts.Core.Manager.StageManager _stageEvents;
        private static string[] _displayedJobs;
        private static (long Balance, long Books, int Tier, bool NeedsBook) _promotionState;

        private static (long, long, int, bool) PromotionState() =>
            RealmProgression.Modern ? (EconomyBatchProgression.GetDisplayBalance(eCurrency.AncientCoin),
                LocalProgression.Balance(eCurrency.ExperienceBook), RealmProgression.JobTier, KingdomArmyManager.NeedsTutorialBook)
                : (_mgr.GetFragments(), 0L, 2, false);
        private static string _detailEquipmentId;
        private static JobData _detailJob;
        private static bool _detailCanQueueJobChange;

        // 종합 탭 실시간 갱신용 캐시 (FrameTick 타이머)
        private static bool _charTickSubscribed;
        private static float _charTickTimer;
        private const float CharTickInterval = 0.2f;
        private static KACharacterSheetView _charSheet;   // 종합 시트(실시간 HP 갱신용)
        private static bool _statDetailOpen;
        private static Combatant _shownCombatant;
        private static bool _statsDirty, _detailDirty;
        private static Image _charPortraitInner;

        /// <summary>초기 idle 스프라이트 기준 1px당 표시 크기 (고정 스케일)</summary>
        private static float _portraitScale;
        private const float PORTRAIT_SIZE = 120f;

        private static UIViewCatalog Cat =>
            UIManager.Instance != null ? UIManager.Instance.Catalog : null;

        // ── 진입점 ──

        /// <summary>겹쳐 열린 왕국군 화면을 닫은 뒤 원래 인스턴스의 정적 바인딩을 복구한다.</summary>
        internal static void Restore(KingdomArmyPanelView view)
        {
            if (_view != view) Populate(view);
        }

        public static void Populate(KingdomArmyPanelView view)
        {
            // 예약 인덱스는 어떤 경로로 빠져나가든 여기서 소비한다 — 아래 early return 에 걸려
            // 살아남으면 나중에 엉뚱한 열기(탭 버튼 등)에서 뒤늦게 발화한다.
            int pendingMember = _pendingMemberIndex;
            _pendingMemberIndex = -1;
            var pendingMenu = _pendingSubMenu;
            _pendingSubMenu = null;

            if (view == null) return;

            UnsubscribeStageEvents();
            PartyPassiveEffectController.PermanentInputsChanged -= OnPermanentInputsChanged;
            _view = view;
            _contentPage = null;
            NumberNotationBinding.Bind(view, Refresh);
            if (_view.memberTabs == null || _view.content == null || _view.navBar == null) return;

            view.OnClosed = () =>
            {
                if (_view == view)
                {
                    UnsubscribeCharTick();
                    UnsubscribeStageEvents();
                    PartyPassiveEffectController.PermanentInputsChanged -= OnPermanentInputsChanged;
                    if (EquipmentManager.Instance != null) EquipmentManager.Instance.OnActionCompleted -= OnEquipmentActionCompleted;
                    if (_mgr != null) _mgr.OnJobChangeCompleted -= OnJobChangeCompleted;
                    EconomyBridge.OnAmountChanged -= OnPromotionWalletChanged;
                    EconomyBatchProgression.Changed -= OnPromotionStateChanged;
                    _view = null;
                    _memberTabButtons.Clear();
                    _navButtons.Clear();
                    _charSheet = null;
                    _charPortraitInner = null;
                }
            };

            _mgr = KingdomArmyManager.Instance;
            if (_mgr == null)
            {
                ShowMessageInContent("KingdomArmyManager를 씬에 배치해주세요.");
                return;
            }

            _players = _mgr.GetPlayers();
            _promotionState = PromotionState();
            PartyPassiveEffectController.PermanentInputsChanged += OnPermanentInputsChanged;
            _displayedJobs = _players.Select(p => p != null ? p.playerStatus?.JobName : null).ToArray();
            _stageEvents = Scripts.Core.Manager.StageManager.Instance;
            if (_stageEvents != null) _stageEvents.OnStageEnter += OnPartyApplied;
            var equipment = EquipmentManager.Instance;
            if (equipment != null) { equipment.OnActionCompleted -= OnEquipmentActionCompleted; equipment.OnActionCompleted += OnEquipmentActionCompleted; }
            _mgr.OnJobChangeCompleted -= OnJobChangeCompleted; _mgr.OnJobChangeCompleted += OnJobChangeCompleted;
            EconomyBridge.OnAmountChanged -= OnPromotionWalletChanged;
            EconomyBridge.OnAmountChanged += OnPromotionWalletChanged;
            EconomyBatchProgression.Changed -= OnPromotionStateChanged;
            EconomyBatchProgression.Changed += OnPromotionStateChanged;
            _activeMemberIndex = pendingMember >= 0 && _players != null && _players.Count > 0
                ? Mathf.Clamp(pendingMember, 0, _players.Count - 1)
                : 0;
            _activeSubMenu = pendingMenu ?? SubMenu.Character;

            BuildMemberTabs();
            BuildNavBar();
            Refresh();
        }

        /// <summary>전직 서버 요청(OnGetJob·OnChangeJob)의 완료. 성공이면 서버가 확정한 직업으로 멤버 탭·상세를 다시 그리고, 실패면 서버 문구를 띄운다.</summary>
        private static void OnJobChangeCompleted(KingdomArmyManager.JobChangeInfo info)
        {
            if (_view == null || info == null) return;
            if (!info.Ok)
            {
                if (_contentPage == typeof(KAJobDetailView) && _detailJob != null) ShowJobDetail(_detailJob);
                ShowToast(string.IsNullOrEmpty(info.Failure) ? "전직에 실패했습니다." : info.Failure);
                return;
            }
            string name = JobData.GetDisplayName(info.JobName);
            string spent = info.SpentExperienceBook > 0 ? "경험의 서 1권" :
                info.SpentAncientCoin > 0 ? $"고대주화 {info.SpentAncientCoin:N0}개" : $"파편 {info.SpentClassFragment:N0}개";
            ShowToast(info.IsNewUnlock ? $"{name} 전직 완료 · {spent} 사용" : $"{name} 전직 완료");
            _players = _mgr.GetPlayers();
            _displayedJobs = _players.Select(p => p != null ? p.playerStatus?.JobName : null).ToArray();
            BuildMemberTabs();
            if (_contentPage == typeof(KAJobDetailView) && _detailJob != null) ShowJobDetail(_detailJob);
            else Refresh();
        }

        /// <summary>장비 서버 요청(잠금·장착·해제·강화·분해·수령)의 완료. 실패는 서버 문구, 성공은 결과 문구를 띄우고 현재 화면을 다시 그린다.</summary>
        private static void OnEquipmentActionCompleted(EquipmentManager.ActionInfo info)
        {
            if (_view == null || info == null) return;
            ShowToast(EquipmentManager.Describe(info));
            if (_contentPage == typeof(KAEquipDetailView))
            {
                string id = info.Ok && !string.IsNullOrEmpty(info.ItemId) ? info.ItemId : _detailEquipmentId;
                var item = EquipmentManager.Instance?.Inventory.Items.FirstOrDefault(x => x.instanceId == id);
                var player = GetCurrentPlayer();
                if (item != null && player != null)
                {
                    ShowEquipmentActionPopup(item, item.equipmentPlayerIndex == player.PlayerIndex,
                        item.baseData.IsAllowedForJob(player.playerStatus.JobName), player.PlayerEquipmentManager);
                    return;
                }
            }
            // 전직 상세를 보는 중에 자동 해제(새 직업이 못 쓰는 무기)가 끝나면 목록으로 돌아가지 않고 상세를 유지한 채 다시 그린다.
            if (_contentPage == typeof(KAJobDetailView) && _detailJob != null) { ShowJobDetail(_detailJob); return; }
            Refresh();
        }

        private static void UnsubscribeStageEvents()
        {
            if (_stageEvents != null) _stageEvents.OnStageEnter -= OnPartyApplied;
            _stageEvents = null;
        }

        private static void OnPromotionWalletChanged(eCurrency currency, long amount)
        {
            if (currency is eCurrency.ClassFragment or eCurrency.AncientCoin or eCurrency.ExperienceBook)
                OnPromotionStateChanged();
        }

        private static void OnPromotionStateChanged()
        {
            if (_view == null || _mgr == null) return;
            var state = PromotionState();
            if (_promotionState == state) return;
            _promotionState = state;
            if (_contentPage == typeof(KAJobDetailView) && _detailJob != null) ShowJobDetail(_detailJob);
            else if (_contentPage == typeof(KAJobChangeView)) Refresh();
        }

        // Queued jobs and replacement character instances become authoritative at the next wave.
        // Refresh when the party or the open detail's combat restriction changes.
        private static void OnPartyApplied(StageDefinition definition)
        {
            if (_view == null || _mgr == null) return;
            if (_promotionState.Tier != RealmProgression.JobTier) OnPromotionStateChanged();
            var current = _mgr.GetPlayers();
            var jobs = current.Select(p => p != null ? p.playerStatus?.JobName : null).ToArray();
            if (_players != null && _players.SequenceEqual(current) && _displayedJobs != null && _displayedJobs.SequenceEqual(jobs))
            {
                if (_contentPage == typeof(KAJobDetailView) && _detailJob != null && _detailCanQueueJobChange != ChangeJob.CanQueueChange)
                    ShowJobDetail(_detailJob);
                return;
            }
            _players = current;
            _displayedJobs = jobs;
            _activeMemberIndex = Mathf.Clamp(_activeMemberIndex, 0, Mathf.Max(0, current.Count - 1));
            BuildMemberTabs();
            if (_contentPage == typeof(KAJobDetailView) && _detailJob != null) ShowJobDetail(_detailJob);
            else if (_contentPage == typeof(KAEquipDetailView))
            {
                var item = EquipmentManager.Instance?.Inventory.Items.FirstOrDefault(x => x.instanceId == _detailEquipmentId);
                var player = GetCurrentPlayer();
                if (item != null && player != null)
                    ShowEquipmentActionPopup(item, item.equipmentPlayerIndex == player.PlayerIndex,
                        item.baseData.IsAllowedForJob(player.playerStatus.JobName), player.PlayerEquipmentManager);
                else Refresh();
            }
            else Refresh();
        }

        // ── 상단 멤버 탭 (왕국군1 / 왕국군2 / 왕국군3) ──

        /// <summary>안내가 요구하는 탭을 중단 후 복원한다. 이미 같은 화면이면 재생성하지 않으며 전직을 실행하지 않는다.</summary>
        internal static void PrepareGuide(Direction.GuideContext context)
        {
            if (_view == null) return;
            if (_players == null || _players.All(x => x == null))
            {
                _players = _mgr?.GetPlayers();
                if (_players == null || _players.All(x => x == null)) return;
                BuildMemberTabs();
            }
            if (_activeMemberIndex >= _players.Count || _players[_activeMemberIndex] == null)
                _activeMemberIndex = _players.FindIndex(x => x != null);
            var menu = context == Direction.GuideContext.ArmyEquipment ? SubMenu.Equipment :
                context == Direction.GuideContext.ArmyJobs || context == Direction.GuideContext.ArmyJobDetail ? SubMenu.JobChange : SubMenu.Character;
            if (_activeSubMenu != menu || (context != Direction.GuideContext.ArmyJobDetail && !GuideReady(context)))
            { _activeSubMenu = menu; Refresh(); UpdateNavStyles(); }
            if (context == Direction.GuideContext.ArmyJobDetail && !GuideReady(context)) ShowJobDetail(_mgr?.JobDB?.GetJob("Knight"));
        }

        /// <summary>대상이 속한 실제 본문이 활성 상태인지 읽는다. 기존 탭 선택 값만으로 상세 화면을 오인하지 않는다.</summary>
        internal static bool GuideReady(Direction.GuideContext context)
        {
            if (_view == null || !_view.gameObject.activeInHierarchy) return false;
            return context switch {
                Direction.GuideContext.ArmyCharacter => _contentPage == typeof(KACharacterSheetView),
                Direction.GuideContext.ArmyEquipment => _contentPage == typeof(KAEquipmentView),
                Direction.GuideContext.ArmyJobs => _contentPage == typeof(KAJobChangeView),
                Direction.GuideContext.ArmyJobDetail => _contentPage == typeof(KAJobDetailView),
                _ => false };
        }

        /// <summary>실제 편성 캐릭터 버튼을 만들고 첫 유효 캐릭터를 안내 대상으로 등록한다. 버튼 파괴 시 Anchor가 해제한다.</summary>
        private static void BuildMemberTabs()
        {
            if (_view == null) return;
            ClearChildren(_view.memberTabs);
            _memberTabButtons.Clear();

            var prefab = GetNavPrefab();
            if (prefab == null) return;

            int count = Mathf.Max(_players.Count, 3);
            for (int i = 0; i < count; i++)
            {
                int idx = i;
                string label = $"왕국군{i + 1}";
                if (i < _players.Count && _players[i] != null)
                {
                    string job = _players[i].playerStatus?.JobName;
                    if (!string.IsNullOrEmpty(job))
                        label = $"왕국군{i + 1}\n{JobData.GetDisplayName(job)}";
                }

                var go = Object.Instantiate(prefab, _view.memberTabs, false);
                var tab = go.GetComponent<NavTabButtonView>();
                if (tab == null) continue;

                tab.SetLabel(label);
                // 멤버 탭은 해당 캐릭터의 직업 스프라이트를 아이콘으로 — 누가 누구인지 즉시 구분
                Sprite memberIcon = null;
                if (i < _players.Count && _players[i] != null && _mgr.JobDB != null && _players[i].playerStatus != null)
                {
                    var jobData = _mgr.JobDB.GetJob(_players[i].playerStatus.JobName);
                    if (jobData != null) memberIcon = jobData.Portrait;
                }
                tab.SetIcon(memberIcon);
                tab.Button.onClick.AddListener(() =>
                {
                    _activeMemberIndex = idx;
                    Refresh();
                    UpdateMemberTabStyles();
                });
                if (i < _players.Count && _players[i] != null && _players.FindIndex(x => x != null) == i)
                    FeatureGuideAnchor.Bind(tab.Button, Direction.GameDirectTarget.ArmyMember);
                _memberTabButtons.Add(tab);
            }
            UpdateMemberTabStyles();
        }

        private static void UpdateMemberTabStyles()
        {
            for (int i = 0; i < _memberTabButtons.Count; i++)
                _memberTabButtons[i].SetSelected(i == _activeMemberIndex, MemberTabActive);
        }

        // ── 하단 네비게이션 (종합 / 장비 / 스킬 / 전직) ──

        /// <summary>탭 구성 시 기존 탐색 버튼과 안내 ID를 연결한다. 입력은 원본 콜백이 처리하고 Anchor가 파괴 시 등록을 해제한다.</summary>
        private static void BuildNavBar()
        {
            if (_view == null) return;
            ClearChildren(_view.navBar);
            _navButtons.Clear();
            _navMenus.Clear();

            var prefab = GetNavPrefab();
            if (prefab == null) return;

            var cat = Cat;
            // 스킬 탭 제거 — 스킬은 종합(스탯) 탭 하단에 표시된다.
            var navItems = new (SubMenu menu, string label, Sprite icon)[]
            {
                (SubMenu.Character, "종합", cat != null ? cat.iconUser : null),
                (SubMenu.Equipment, "장비", cat != null ? cat.iconSword : null),
                (SubMenu.JobChange, "전직", cat != null ? cat.iconStar : null),
            };

            foreach (var (menu, label, icon) in navItems)
            {
                var m = menu;
                var go = Object.Instantiate(prefab, _view.navBar, false);
                var tab = go.GetComponent<NavTabButtonView>();
                if (tab == null) continue;

                tab.SetLabel(label);
                tab.SetIcon(icon);
                tab.Button.onClick.AddListener(() =>
                {
                    _activeSubMenu = m;
                    Refresh();
                    UpdateNavStyles();
                });
                if (m == SubMenu.Equipment) FeatureGuideAnchor.Bind(tab.Button, Direction.GameDirectTarget.ArmyEquipmentTab);
                if (m == SubMenu.JobChange) FeatureGuideAnchor.Bind(tab.Button, Direction.GameDirectTarget.ArmyJobsTab);
                _navButtons.Add(tab);
                _navMenus.Add(m);
            }
            UpdateNavStyles();
        }

        private static void UpdateNavStyles()
        {
            for (int i = 0; i < _navButtons.Count; i++)
                _navButtons[i].SetSelected(_navMenus[i] == _activeSubMenu, UguiTheme.AccentBlue);
        }

        // ── 콘텐츠 라우터 ──

        private static void Refresh()
        {
            if (_view == null || _view.content == null) return;

            // 이전 실시간 갱신 해제 (콘텐츠는 각 Build 가 InstantiateContent 에서 교체)
            UnsubscribeCharTick();
            _charSheet = null;
            _charPortraitInner = null;

            switch (_activeSubMenu)
            {
                case SubMenu.Character: BuildCharacterView(); break;
                case SubMenu.Equipment: BuildEquipmentView(); break;
                case SubMenu.Skill: BuildSkillView(); break;
                case SubMenu.JobChange: BuildJobChangeView(); break;
            }
        }

        // ══════════════════════════════════════
        //  캐릭터 정보 (왕국군 캐릭터창) + 200ms 실시간 갱신
        // ══════════════════════════════════════

        /// <summary>종합 진입 시 실제 캐릭터의 능력치·스킬 본문을 구성하고 안내 대상을 등록한다. 이전 본문·실시간 구독은 기존 교체 경로에서 정리한다.</summary>
        private static void BuildCharacterView()
        {
            var player = GetCurrentPlayer();
            if (player == null)
            {
                ShowMessageInContent("플레이어 정보를 불러올 수 없습니다.");
                return;
            }

            var sheet = InstantiateContent<KACharacterSheetView>(Cat != null ? Cat.panelKACharacterSheet : null);
            if (sheet == null) return;
            _charSheet = sheet;
            FeatureGuideAnchor.Bind(sheet.statsButton, Direction.GameDirectTarget.ArmyStats);
            FeatureGuideAnchor.Bind(sheet.skillsRoot, Direction.GameDirectTarget.ArmySkills);

            var ps = player.playerStatus;
            _shownCombatant = player.Combatant;
            _shownCombatant.StatsChanged += MarkStatsDirty;
            _shownCombatant.Effects.Changed += MarkDetailDirty;
            _statsDirty = false;

            // 직업명 + 칩 값
            if (sheet.jobLabel != null) sheet.jobLabel.text = JobData.GetDisplayName(ps.JobName);
            if (sheet.atkValueLabel != null) sheet.atkValueLabel.text = NumberNotation.Format(player.Combatant.Stats.Final.Attack);
            if (sheet.moveValueLabel != null) sheet.moveValueLabel.text = player.Combatant.Stats.Final.MoveSpeed.ToString();
            UpdateHpBar(player, sheet);

            // 스탯 블록 = 버튼 → 상세 롤다운 토글
            _statDetailOpen = false;
            if (sheet.detailRoot != null) sheet.detailRoot.SetActive(false);
            if (sheet.expandArrow != null) sheet.expandArrow.localRotation = Quaternion.identity;
            if (sheet.statsButton != null)
            {
                sheet.statsButton.onClick.RemoveAllListeners();
                sheet.statsButton.onClick.AddListener(ToggleStatDetail);
            }

            // 스킬 (스탯 탭 하단)
            if (sheet.skillsRoot != null)
            {
                ClearChildren(sheet.skillsRoot);
                var skillJob = ps.AppliedJob ?? _mgr.JobDB?.GetJob(ps.JobName);
                var infos = SkillSystem.GetJobSkillInfo(skillJob);
                if (infos != null)
                    foreach (var si in infos)
                        InstantiateSkillRow(sheet.skillsRoot, si.DisplayName(skillJob), si.Description, si.IsPassive);
            }

            // 장착 장비 라벨
            var equipped = player.PlayerEquipmentManager?.GetSlotEquipment(eEquipmentSlot.Weapon);
            if (sheet.equippedLabel != null)
            {
                if (equipped != null)
                {
                    sheet.equippedLabel.text = $"{equipped.baseData.DisplayName} +{equipped.enhancementLevel} (ATK +{NumberNotation.Format(equipped.GetFinalAtk())})";
                    sheet.equippedLabel.color = StatLineColor;
                }
                else
                {
                    sheet.equippedLabel.text = "없음";
                    sheet.equippedLabel.color = PlaceholderColor;
                }
            }

            // 초상화 (idle 스프라이트 기준 고정 스케일)
            _charPortraitInner = sheet.portraitInner;
            var portrait = _mgr.JobDB != null ? _mgr.JobDB.GetJob(ps.JobName)?.Portrait : null;
            if (portrait != null)
            {
                float idleH = portrait.rect.height;
                _portraitScale = (idleH > 0f) ? PORTRAIT_SIZE / idleH : 1f;
                ApplyPortraitSprite(portrait);
            }

            // 실시간 갱신 (200ms 간격으로 HP 바, 초상화 스프라이트 업데이트)
            SubscribeCharTick();
        }

        /// <summary>HP 바 채움 + 값 + 색(비율). 피격 시 낮아지고 붉어진다.</summary>
        private static void UpdateHpBar(Player player, KACharacterSheetView sheet)
        {
            if (player == null || sheet == null || player.playerStatus == null) return;
            long maxHp = player.Combatant.Stats.Final.MaxHP;
            float ratio = Mathf.Clamp01(player.Combatant.Health.Ratio);
            long curHp = player.Combatant.Health.CurrentHP;
            if (sheet.hpFill != null)
            {
                ShieldHealthBar.Set(sheet.hpFill, ratio, player.Combatant.Health.IsDead ? 0 : player.Combatant.Health.ShieldHP, maxHp);
                // 초록(가득) → 노랑 → 빨강(위험)
                Color full = new Color(0.42f, 0.85f, 0.35f, 1f);
                Color low = new Color(0.88f, 0.25f, 0.2f, 1f);
                sheet.hpFill.color = Color.Lerp(low, full, Mathf.SmoothStep(0f, 1f, ratio));
            }
            if (sheet.hpValueLabel != null)
                sheet.hpValueLabel.text = $"{NumberNotation.Format(curHp)} / {NumberNotation.Format(maxHp)}" +
                    (player.Combatant.Health.ShieldHP > 0 ? $"  <color=#F5FAFF>+{NumberNotation.Format(player.Combatant.Health.ShieldHP)}</color>" : "");
        }

        /// <summary>스탯 블록 롤다운 토글.</summary>
        private static void ToggleStatDetail()
        {
            if (_charSheet == null || _charSheet.detailRoot == null) return;
            _statDetailOpen = !_statDetailOpen;
            _charSheet.detailRoot.SetActive(_statDetailOpen);
            if (_statDetailOpen) RefreshDetail();
            else _charSheet.CloseDetail();
            if (_charSheet.expandArrow != null)
                _charSheet.expandArrow.localRotation = Quaternion.Euler(0f, 0f, _statDetailOpen ? 180f : 0f);
            // 스크롤 콘텐츠 재배치 (롤다운 펼침/접힘 반영)
            var contentRt = _view != null ? _view.content : null;
            if (contentRt != null) UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
        }

        private static void OnPermanentInputsChanged()
        {
            if (_view == null) return;
            MarkDetailDirty();
            if (_contentPage != typeof(KAJobDetailView) || UIManager.Instance == null) return;
            // 같은 응답에서 상세 화면 자체가 교체되면 예약도 함께 취소한다.
            UIManager.Instance.FrameTick -= RefreshJobComparison;
            UIManager.Instance.FrameTick += RefreshJobComparison;
        }

        private static void RefreshJobComparison()
        {
            if (UIManager.Instance != null) UIManager.Instance.FrameTick -= RefreshJobComparison;
            if (_view == null || _contentPage != typeof(KAJobDetailView) || _detailJob == null) return;
            var detail = _view.content.GetComponentInChildren<KAJobDetailView>();
            if (detail != null) BuildStatCompareTable(detail.compareTable, GetCurrentPlayer(), _detailJob);
        }

        private static void MarkDetailDirty() => _detailDirty = _statDetailOpen;

        private static void RefreshDetail()
        {
            _detailDirty = false;
            if (!_statDetailOpen || _charSheet == null || !_charSheet.detailRoot.activeInHierarchy) return;
            var player = GetCurrentPlayer();
            if (player != null && player.Combatant == _shownCombatant)
                _charSheet.RefreshDetail(player, Cat.itemStatTerm);
        }

        private static void SubscribeCharTick()
        {
            if (_charTickSubscribed || UIManager.Instance == null) return;
            UIManager.Instance.FrameTick += OnCharTick;
            _charTickSubscribed = true;
            _charTickTimer = 0f;
        }

        private static void UnsubscribeCharTick()
        {
            if (_shownCombatant != null)
            {
                _shownCombatant.StatsChanged -= MarkStatsDirty;
                _shownCombatant.Effects.Changed -= MarkDetailDirty;
            }
            _statDetailOpen = _detailDirty = false;
            _shownCombatant = null;
            if (UIManager.Instance != null) UIManager.Instance.FrameTick -= RefreshJobComparison;
            if (!_charTickSubscribed) return;
            if (UIManager.Instance != null)
                UIManager.Instance.FrameTick -= OnCharTick;
            _charTickSubscribed = false;
        }

        private static void OnCharTick()
        {
            // 스탯과 출처가 함께 바뀌어도 다음 화면 갱신에 한 번만 반영한다.
            if (_detailDirty) RefreshDetail();
            _charTickTimer += Time.unscaledDeltaTime;
            if (_charTickTimer < CharTickInterval) return;
            _charTickTimer = 0f;

            var p = GetCurrentPlayer();
            if (p == null) return;

            // HP 바 실시간 갱신 (피격 시 채움/색 반영)
            if (_charSheet != null)
            {
                UpdateHpBar(p, _charSheet);
                if (_statsDirty)
                {
                    _statsDirty = false;
                    var ps = p.playerStatus;
                    _charSheet.atkValueLabel.text = NumberNotation.Format(p.Combatant.Stats.Final.Attack);
                    _charSheet.moveValueLabel.text = p.Combatant.Stats.Final.MoveSpeed.ToString();
                    _charSheet.jobLabel.text = JobData.GetDisplayName(ps.JobName);
                }
            }

            // Job portraits are stable; promotion rebuilds this view through the army event.
        }

        private static void MarkStatsDirty()
        {
            _statsDirty = true;
            MarkDetailDirty();
        }

        // ══════════════════════════════════════
        //  장비 (인벤토리 내 장비만 표시)
        // ══════════════════════════════════════

        /// <summary>장비 탭 진입 시 보유 상태를 표시하고 안내 대상을 등록한다. 빈 보관함도 열람 가능하며 안내는 장착을 실행하지 않는다.</summary>
        private static void BuildEquipmentView()
        {
            var equip = InstantiateContent<KAEquipmentView>(Cat != null ? Cat.panelKAEquipment : null);
            if (equip == null) return;
            // 목록은 장비 수만큼 길어진다. 실제 보이는 창만 강조하고 사용자의 스크롤 위치를 보존한다.
            FeatureGuideAnchor.Bind(_view.scroll.viewport, Direction.GameDirectTarget.ArmyEquipment);

            var player = GetCurrentPlayer();
            string jobName = player?.playerStatus?.JobName ?? "";
            var equipMgr = player?.PlayerEquipmentManager;
            EquipmentManager equipmentManager = EquipmentManager.Instance;
            var toolbar = equip.GetComponentInChildren<EquipmentToolbarView>(true);
            toolbar?.Bind(Refresh);
            if (equip.ownedListButton != null)
                equip.ownedListButton.onClick.AddListener(() => ScrollToOwnedEquipment(equip));

            if (equip.recommendButton != null)
            {
                equip.recommendButton.interactable = player != null && equipmentManager != null;
                equip.recommendButton.onClick.AddListener(() =>
                {
                    var result = equipmentManager.TryEquipRecommended(player.PlayerIndex, LocalProgression.State.EquipmentRecommendation);
                    ShowToast(result == EquipmentManager.EnhancementResult.Pending ? "추천 장비 장착 요청 중" : EquipmentManager.Describe(result));
                });
            }

            var equipped = equipMgr?.GetSlotEquipment(eEquipmentSlot.Weapon);

            var job = _mgr.JobDB?.GetJob(jobName);
            equip.silhouette.sprite = job?.jobSprite;
            equip.silhouette.enabled = equip.silhouette.sprite != null;
            equip.equippedFrame.gameObject.SetActive(equipped != null);
            equip.equippedIcon.enabled = equipped != null;
            if (equipped != null) SetIconSprite(equip.equippedIcon, equipped.baseData.icon);
            equip.equippedNameLabel.text = equipped == null ? "장착한 무기 없음" : $"{equipped.baseData.DisplayName}  +{equipped.enhancementLevel}";
            void OpenWeapon()
            {
                if (equipped == null) { ShowToast("장착한 무기가 없습니다."); return; }
                ShowEquipmentActionPopup(equipped, true, true, equipMgr);
            }
            equip.weaponButton.onClick.AddListener(OpenWeapon);
            equip.settingsButton.onClick.AddListener(() =>
            {
                if (equipped != null) { OpenWeapon(); return; }
                if (equipmentManager == null || equipMgr == null) { ShowToast("왕국군 장비 정보를 불러오는 중입니다."); return; }
                var available = toolbar.Sort(equipmentManager.Inventory.Items);
                var item = available.FirstOrDefault(candidate => candidate.baseData.IsAllowedForJob(jobName)) ?? available.FirstOrDefault();
                if (item == null) { ShowToast("보유한 장비가 없습니다."); return; }
                ShowEquipmentActionPopup(item, false, item.baseData.IsAllowedForJob(jobName), equipMgr);
            });
            foreach (var slot in equip.lockedSlots)
                slot.onClick.AddListener(() => ShowToast("개발중인 컨텐츠 입니다"));

            // ── 보유 장비 목록 ──
            ClearChildren(equip.inventoryGrid);

            if (equipmentManager?.Inventory == null || (equipmentManager.Inventory.Items.Count == 0 && KingdomIdle.Balance.LocalProgression.State.PendingEquipment.Count == 0 && KingdomIdle.Balance.LocalProgression.State.LegacyEquipment.Count == 0))
            {
                if (equip.emptyLabel != null) equip.emptyLabel.gameObject.SetActive(true);
                return;
            }
            if (equip.emptyLabel != null)
            {
                equip.emptyLabel.text = "필터에 맞는 장비가 없습니다.";
                equip.emptyLabel.gameObject.SetActive(toolbar != null && !toolbar.HasMatches);
            }

            BuildStoredEquipmentCells(equip.inventoryGrid, Refresh, toolbar != null ? toolbar.Accepts : null);
            // 1차: 장착가능(해당 전직) > 장착불가  2차: 등급 내림차순  3차: 강화레벨 내림차순
            var sortedItems = toolbar != null ? toolbar.Sort(equipmentManager.Inventory.Items) : equipmentManager.Inventory.Items;

            foreach (var item in sortedItems)
                BuildInventoryEquipCard(equip.inventoryGrid, item, jobName, equipped, equipMgr);
        }

        private static void ScrollToOwnedEquipment(KAEquipmentView equip)
        {
            var scroll = _view?.scroll;
            if (scroll == null || scroll.content == null || scroll.viewport == null) return;
            scroll.StopMovement();
            LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            equip.inventoryGrid.GetComponent<VirtualEquipmentGrid>()?.Refresh();
            LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);

            var content = scroll.content;
            var target = equip.emptyLabel != null && equip.emptyLabel.gameObject.activeSelf
                ? equip.emptyLabel.rectTransform : equip.inventoryGrid;
            float scrollableHeight = content.rect.height - scroll.viewport.rect.height;
            if (scrollableHeight <= 0) return;
            float targetTop = content.InverseTransformPoint(target.TransformPoint(0, target.rect.yMax, 0)).y;
            scroll.verticalNormalizedPosition = Mathf.Clamp01(1f - (content.rect.yMax - targetTop) / scrollableHeight);
        }

        internal static void BuildStoredEquipmentCells(RectTransform grid, System.Action refresh, System.Func<int, bool> accepts = null)
        {
            var equipmentManager = EquipmentManager.Instance;
            if (equipmentManager == null) return;
            foreach (var stored in LocalProgression.State.LegacyEquipment)
            {
                if (accepts != null && !accepts(stored.Code)) continue;
                var data = equipmentManager.GetData(stored.Code); if (data == null) continue;
                int code = stored.Code, level = stored.Level;
                string enhancement = level > 0 ? $" +{level}" : "";
                InstantiateEquipCell(grid, data.icon, $"{data.DisplayName}{enhancement} ×{stored.Count}", UguiTheme.AccentGold,
                    "1개 받기", UguiTheme.RarityColor(data.rarity), false, false, $"추가 보관 ×{NumberNotation.Format(stored.Count)}", () => {
                        var result = equipmentManager.ClaimLegacyEx(code, level);
                        UIManager.Instance?.ShowToast(result == EquipmentManager.EnhancementResult.Pending ? "추가 보관 장비 수령 요청 중" : EquipmentManager.Describe(result));
                    });
            }
            foreach (var group in LocalProgression.State.PendingEquipment.GroupBy(x => (x.Code, x.Level)))
            {
                var item = group.First(); var data = equipmentManager.GetData(item.Code); if (data == null) continue;
                if (accepts != null && !accepts(item.Code)) continue;
                string id = item.Id;
                string level = item.Level > 0 ? $" +{item.Level}" : "";
                InstantiateEquipCell(grid, data.icon, $"{data.DisplayName}{level} ×{group.Count()}", UguiTheme.AccentGold,
                    "1개 받기", UguiTheme.RarityColor(data.rarity), false, false, $"추가 보관 ×{NumberNotation.Format(group.Count())}", () => {
                        var result = equipmentManager.ClaimPendingEx(id);
                        UIManager.Instance?.ShowToast(result == EquipmentManager.EnhancementResult.Pending ? "대기함 장비 수령 요청 중" : EquipmentManager.Describe(result));
                    });
            }
        }

        private static void BuildInventoryEquipCard(
            RectTransform grid, EquipmentInstance item, string jobName,
            EquipmentInstance equipped, PlayerEquipmentManager equipMgr)
        {
            bool isAllowed = item.baseData.IsAllowedForJob(jobName);
            bool isEquipped = equipped != null && equipped == item;

            var capturedItem = item;
            var capturedMgr = equipMgr;
            bool capturedEquipped = isEquipped;
            bool capturedAllowed = isAllowed;
            System.Action onClick = () => ShowEquipmentActionPopup(capturedItem, capturedEquipped, capturedAllowed, capturedMgr);

            string enhStr = item.enhancementLevel > 0 ? $" +{item.enhancementLevel}" : "";
            string name = $"{item.baseData.DisplayName}{enhStr}";
            int attack = item.GetFinalAtk(), health = item.GetFinalMaxHP();
            string sub = attack != 0 ? $"ATK +{NumberNotation.Format(attack)}" : string.Empty;
            if (health != 0) sub += (sub.Length > 0 ? "  " : string.Empty) + $"HP +{NumberNotation.Format(health)}";
            var rarityColor = UguiTheme.RarityColor(item.baseData.rarity);

            InstantiateEquipCell(grid, item.baseData.icon, name, rarityColor, sub, rarityColor,
                isEquipped, !isAllowed, isEquipped ? (item.IsLocked ? "장착 · 잠금" : "장착 중") : item.IsLocked ? "잠금" : null, onClick);
        }

        /// <summary>공용 장비 셀 생성 (왕국군/인벤토리). Item_EquipCell 프리팹 인스턴스화.</summary>
        internal static void InstantiateEquipCell(
            RectTransform grid, Sprite icon, string name, Color nameColor, string sub, Color rarityColor,
            bool equipped, bool dimmed, string state, System.Action onClick)
        {
            var cat = Cat;
            if (cat == null || cat.itemEquipCell == null) return;

            VirtualEquipmentGrid.Add(grid, cat.itemEquipCell, cell => {
                cell.Set(icon, name, nameColor, sub, rarityColor, equipped, dimmed, state);
                cell.OnClick(onClick);
            });
        }

        // ── 장비 액션 팝업 (장착/강화 선택) ──

        private static void ShowEquipmentActionPopup(
            EquipmentInstance item, bool isEquipped, bool isAllowed, PlayerEquipmentManager equipMgr)
        {
            if (_view == null) return;
            UnsubscribeCharTick();
            _charSheet = null;
            _charPortraitInner = null;

            var detail = InstantiateContent<KAEquipDetailView>(Cat != null ? Cat.panelKAEquipDetail : null);
            if (detail == null) return;
            _detailEquipmentId = item.instanceId;

            // 뒤로가기
            if (detail.backButton != null)
            {
                detail.backButton.onClick.RemoveAllListeners();
                detail.backButton.onClick.AddListener(() => { _activeSubMenu = SubMenu.Equipment; Refresh(); });
            }

            // 장비 정보
            SetIconSprite(detail.icon, item.baseData.icon);

            string rarityStr = item.baseData.rarity switch
            {
                eEquipmentRarity.Normal => "일반",
                eEquipmentRarity.Rare => "레어",
                eEquipmentRarity.Epic => "에픽",
                _ => ""
            };
            string enhStr = item.enhancementLevel > 0 ? $" +{item.enhancementLevel}" : "";

            if (detail.nameLabel != null) detail.nameLabel.text = $"{item.baseData.DisplayName}{enhStr}";
            if (detail.rarityLabel != null) detail.rarityLabel.text = $"등급: {rarityStr}";
            if (detail.atkLabel != null) detail.atkLabel.text = $"공격력 보너스: +{NumberNotation.Format(item.GetFinalAtk())}";
            if (detail.hpLabel != null) detail.hpLabel.text = $"HP 보너스: +{NumberNotation.Format(item.GetFinalMaxHP())}";
            int preview = EquipmentManager.PreviewLevel(item);
            if (detail.enhanceLabel != null) detail.enhanceLabel.text = preview == item.enhancementLevel
                ? $"강화 단계  {item.enhancementLevel} / {item.baseData.maxEnhancementLevel}"
                : $"강화 단계  +{item.enhancementLevel} → +{preview} (처리 중)";
            if (detail.equippedNowLabel != null) detail.equippedNowLabel.gameObject.SetActive(isEquipped);

            // ── 액션 버튼들 (Item_ActionButton) ──
            ClearChildren(detail.actionRow);
            ClearChildren(detail.secondaryActions);

            // 장착 / 해제 버튼
            if (isEquipped)
            {
                var capturedItem = item;
                var capturedMgr = equipMgr;
                AddActionButton(detail.actionRow, "해제", UguiTheme.BtnCancel, true, () =>
                {
                    var result = capturedMgr.Unequip(capturedItem.baseData.slot);
                    ShowToast(result == EquipmentManager.EnhancementResult.Pending ? $"{capturedItem.baseData.DisplayName} 해제 요청 중" : EquipmentManager.Describe(result));
                });
            }
            else if (isAllowed)
            {
                var capturedItem = item;
                var capturedMgr = equipMgr;
                AddActionButton(detail.actionRow, "장착", UguiTheme.BtnConfirm, true, () =>
                {
                    var result = EquipmentManager.Instance.TryEquipEx(capturedMgr.PlayerIndex, capturedItem);
                    ShowToast(result == EquipmentManager.EnhancementResult.Pending ? $"{capturedItem.baseData.DisplayName} 장착 요청 중" : EquipmentManager.Describe(result));
                });
            }
            else
            {
                AddActionButton(detail.actionRow, "장착 불가 (직업 제한)", UguiTheme.DisabledGrey, false, null);
            }

            // 강화 버튼
            if (EquipmentManager.PreviewLevel(item) >= item.baseData.maxEnhancementLevel)
            {
                AddActionButton(detail.actionRow, "강화 MAX", UguiTheme.DisabledGrey, false, null);
            }
            else
            {
                var capturedItem = item;
                var capturedMgr = equipMgr;
                long available = EquipmentManager.PreviewStones();
                long needed = EquipmentEconomy.EnhanceCost(item.baseData.rarity, EquipmentManager.PreviewLevel(item));
                string label = $"강화 · 강화석 보유 {NumberNotation.Format(available)} / 필요 {NumberNotation.Format(needed)}";
                AddActionButton(detail.actionRow, label, UguiTheme.BtnSpend, true,
                    () => TryEnhanceEquipment(capturedItem, capturedMgr));
            }

            // 강화 정보 표시
            BuildEnhanceInfo(detail, item);
            AddActionButton(detail.actionRow,item.IsLocked?"잠금 해제":"분해 방지 잠금",UguiTheme.BtnCancel,true,()=> {
                var result = EquipmentManager.Instance.SetLockedEx(item,!item.IsLocked);
                if (result != EquipmentManager.EnhancementResult.Pending) ShowToast(EquipmentManager.Describe(result));
            });
            AddActionButton(detail.secondaryActions,"분해",UguiTheme.RusticSurface,!item.IsLocked&&!item.IsEquipped,
                () => EquipmentActionDialog.Dismantle(EquipmentEconomy.Preview(_ => true, item.instanceId), Refresh));
            var dismantle = detail.secondaryActions.GetComponentInChildren<ActionButtonView>();
            if (dismantle != null)
            {
                var size = dismantle.GetComponent<LayoutElement>();
                size.flexibleWidth = 0; size.minWidth = 164; size.preferredWidth = 180;
                size.minHeight = 96; size.preferredHeight = 96;
            }
            // Keep the prefab's existing layout component; a separate child owns the vertical actions.
            var buttons = new System.Collections.Generic.List<Transform>();
            foreach (Transform child in detail.actionRow) if(child.gameObject.activeSelf) buttons.Add(child);
            var stack = new GameObject("EquipmentActions",typeof(RectTransform),typeof(UnityEngine.UI.VerticalLayoutGroup),typeof(UnityEngine.UI.LayoutElement));
            stack.transform.SetParent(detail.actionRow,false);
            var vertical=stack.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            vertical.spacing=8;vertical.childControlWidth=true;vertical.childControlHeight=true;vertical.childForceExpandWidth=true;vertical.childForceExpandHeight=false;
            foreach(var button in buttons)
            {
                button.SetParent(stack.transform,false);
                var touch=button.GetComponent<LayoutElement>() ?? button.gameObject.AddComponent<LayoutElement>();touch.minHeight=128;touch.preferredHeight=128;
                var label=button.GetComponentInChildren<TMP_Text>();if(label!=null)label.fontSize=30;
            }
            var stackLayout=stack.GetComponent<UnityEngine.UI.LayoutElement>();float actionHeight = buttons.Count * 128 + Mathf.Max(0, buttons.Count - 1) * 8;
            stackLayout.minHeight=actionHeight;stackLayout.preferredHeight=actionHeight;stackLayout.flexibleWidth=1;
            var rowLayout=detail.actionRow.GetComponent<UnityEngine.UI.LayoutElement>() ?? detail.actionRow.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();rowLayout.minHeight=actionHeight;rowLayout.preferredHeight=actionHeight;

        }

        /// <summary>강화 시도. 재료 부족 시 부족 수량을 토스트로 안내.</summary>
        private static void TryEnhanceEquipment(EquipmentInstance item, PlayerEquipmentManager equipMgr)
        {
            if (EquipmentManager.PreviewLevel(item) >= item.baseData.maxEnhancementLevel)
            {
                ShowToast("이미 최대 강화 레벨입니다.");
                return;
            }

            long needed = EquipmentEconomy.EnhanceCost(item.baseData.rarity, EquipmentManager.PreviewLevel(item));
            long available = EquipmentManager.PreviewStones();

            if (available < needed)
            {
                long shortage = needed - available;
                ShowToast($"강화석 부족 (보유 {available} / 필요 {needed}, {shortage}개 부족)");
                return;
            }

            // 서버(OnEnchantEquipment)가 비용·상한·결과를 확정한다. 요청이 나가면 완료 이벤트에서 팝업을 다시 그린다.
            var result = EquipmentManager.Instance.TryEnhanceDetailed(item);
            if (result == EquipmentManager.EnhancementResult.Pending)
            {
                if (EconomyBatchProgression.SupportsEquipmentEnhance)
                    ShowEquipmentActionPopup(item, equipMgr.GetSlotEquipment(item.baseData.slot) == item,
                        item.baseData.IsAllowedForJob(GetCurrentPlayer()?.playerStatus?.JobName ?? ""), equipMgr);
                else ShowToast($"{item.baseData.DisplayName} 강화 요청 중");
                return;
            }
            ShowToast(EquipmentManager.Describe(result));

            // 현재 화면이 액션 팝업이면 다시 표시
            ShowEquipmentActionPopup(item,
                equipMgr.GetSlotEquipment(item.baseData.slot) == item,
                item.baseData.IsAllowedForJob(GetCurrentPlayer()?.playerStatus?.JobName ?? ""),
                equipMgr);
        }

        /// <summary>강화 관련 정보 (필요 재료, 성공 확률 등)를 상세 뷰에 채운다.</summary>
        private static void BuildEnhanceInfo(KAEquipDetailView detail, EquipmentInstance item)
        {
            if (detail.enhanceInfoGroup == null) return;

            if (EquipmentManager.PreviewLevel(item) >= item.baseData.maxEnhancementLevel)
            {
                detail.enhanceInfoGroup.gameObject.SetActive(false);
                return;
            }
            detail.enhanceInfoGroup.gameObject.SetActive(true);

            long needed = EquipmentEconomy.EnhanceCost(item.baseData.rarity, EquipmentManager.PreviewLevel(item));
            long available = EquipmentManager.PreviewStones();

            float successRate = item.GetEnhanceSuccessRate() * 100f;

            if (detail.materialLabel != null)
            {
                detail.materialLabel.text = $"필요 강화석: {needed}개 (보유: {NumberNotation.Format(available)}개)";
                detail.materialLabel.color = available < needed ? FragLockedColor : StatLineColor;
            }
            if (detail.successRateLabel != null)
                detail.successRateLabel.text = $"성공 확률: {successRate:F0}%";

            // 강화 후 예상 스탯
            int nextAtk = item.GetAttackAtLevel(item.enhancementLevel + 1);
            int nextHP = item.GetFinalMaxHP();
            if (detail.expectedLabel != null)
                detail.expectedLabel.text = $"강화 시 예상: ATK +{NumberNotation.Format(item.GetFinalAtk())} → +{NumberNotation.Format(nextAtk)}  HP +{NumberNotation.Format(item.GetFinalMaxHP())} → +{NumberNotation.Format(nextHP)}";
        }

        // ══════════════════════════════════════
        //  왕국군 스킬
        // ══════════════════════════════════════

        private static void BuildSkillView()
        {
            var skill = InstantiateContent<KASkillView>(Cat != null ? Cat.panelKASkill : null);
            if (skill == null) return;

            var player = GetCurrentPlayer();
            if (player == null || player.playerStatus == null)
            {
                ShowSkillPlaceholder(skill, "플레이어 정보 없음");
                return;
            }

            var changeJob = player.GetComponent<ChangeJob>();
            if (changeJob == null)
            {
                ShowSkillPlaceholder(skill, "스킬 정보 없음");
                return;
            }

            string jobName = player.playerStatus?.JobName ?? "";
            var skillJob = player.playerStatus?.AppliedJob ?? _mgr.JobDB?.GetJob(jobName);
            var skillInfos = SkillSystem.GetJobSkillInfo(skillJob);

            if (skillInfos == null || skillInfos.Length == 0)
            {
                ShowSkillPlaceholder(skill, "직업 스킬이 없습니다.");
                return;
            }

            if (skill.placeholder != null) skill.placeholder.gameObject.SetActive(false);
            ClearChildren(skill.skillList);
            foreach (var si in skillInfos)
                InstantiateSkillRow(skill.skillList, si.DisplayName(skillJob), si.Description, si.IsPassive);
        }

        private static void ShowSkillPlaceholder(KASkillView skill, string msg)
        {
            ClearChildren(skill.skillList);
            if (skill.placeholder == null) return;
            skill.placeholder.gameObject.SetActive(true);
            skill.placeholder.text = msg;
        }

        /// <summary>공용 스킬 행 생성. 왕국군 스킬/전직 상세 공용. Item_SkillRow 프리팹 인스턴스화.</summary>
        internal static void InstantiateSkillRow(RectTransform parent, string name, string detail, bool isPassive)
        {
            var cat = Cat;
            if (cat == null || cat.itemSkillRow == null) return;

            var go = Object.Instantiate(cat.itemSkillRow, parent, false);
            var view = go.GetComponent<SkillRowView>();
            if (view == null) { Object.Destroy(go); return; }
            view.Set(name, detail, isPassive);
        }

        // ══════════════════════════════════════
        //  전직 메뉴 (왕국군전직메뉴)
        // ══════════════════════════════════════

        private static void ReceiveTutorialBook(bool manual)
        {
            long account = LocalProgression.AccountGeneration;
            if (!RealmProgression.ClaimBook(ok =>
            {
                if (account != LocalProgression.AccountGeneration) return;
                if (ok)
                {
                    ShowToast("경험의 서 1권을 받았습니다.");
                    OnPromotionStateChanged();
                }
                else if (manual) ShowToast("경험의 서를 받지 못했습니다. 다시 시도해 주세요.");
            }) && manual) ShowToast("메인 전투 중에 다시 시도해 주세요.");
        }

        private static string OpenAt(bool elite) => elite ? "4-5" : "2-5";

        private static void BuildJobChangeView()
        {
            var jc = InstantiateContent<KAJobChangeView>(Cat != null ? Cat.panelKAJobChange : null);
            if (jc == null) return;

            var jobDB = _mgr.JobDB;
            if (jobDB == null || jobDB.Count == 0)
            {
                if (jc.placeholder != null) jc.placeholder.gameObject.SetActive(true);
                if (jc.contentGroup != null) jc.contentGroup.gameObject.SetActive(false);
                return;
            }
            if (jc.placeholder != null) jc.placeholder.gameObject.SetActive(false);
            if (jc.contentGroup != null) jc.contentGroup.gameObject.SetActive(true);

            var player = GetCurrentPlayer();
            string currentJob = player?.playerStatus?.JobName ?? "";

            ClearChildren(jc.basicGrid);
            ClearChildren(jc.eliteGrid);

            if (KingdomArmyManager.NeedsTutorialBook) ReceiveTutorialBook(false);

            // A column is one branch. Keep the unavailable branch visible without exposing retired jobs.
            foreach (string name in new[] { "Knight", "Mage", "Archer" })
            {
                var basic = jobDB.GetJob(name); var elite = jobDB.GetJob("Elite_" + name);
                if (basic != null) BuildJobCard(jc.basicGrid, basic, player, currentJob, false);
                if (elite != null) BuildJobCard(jc.eliteGrid, elite, player, currentJob, true);
            }
        }

        /// <summary>
        /// 전직 카드를 생성한다 (Item_JobCard). 상태에 따라 시각적으로 구분:
        /// - 현재 직업: "현재" 배지 + 강조 테두리
        /// - 보유 직업: "보유" 배지 + 무료 재전직 안내
        /// - 잠김 직업: 어두운 색 + 잠금 표시
        /// </summary>
        private static void BuildJobCard(RectTransform grid, JobData job, Player player, string currentJob, bool isElite)
        {
            if (!JobData.IsAvailable(job.jobName))
            {
                if (Cat == null || Cat.itemJobCard == null) return;
                var placeholder = Object.Instantiate(Cat.itemJobCard, grid, false).GetComponent<JobCardView>();
                placeholder?.SetComingSoon(_mgr.JobDB.GetJob("Spearman"), isElite);
                return;
            }
            // 상태 판정
            bool isCurrent = currentJob == job.jobName;
            bool isUnlocked = player != null && _mgr.IsAlreadyUnlocked(player, job.jobName);
            string prereq = KingdomArmyManager.GetPrerequisiteJob(job.jobName);
            bool prereqMet = prereq == null || (player != null && _mgr.HasCompletedPromotion(player, prereq));

            bool gated = !KingdomArmyManager.TierAvailable(job.jobName);
            var (currency, cost, owned) = KingdomArmyManager.Payment(job.jobName);
            bool fragReady = owned >= cost && !KingdomArmyManager.NeedsTutorialBook;

            // 카드 배경 색 (상태 변형)
            Color bg = isCurrent ? UguiTheme.RusticSurface : UguiTheme.RusticSurfaceDark;

            // 상태 테두리 색
            Color? frameColor = null;
            if (isCurrent) frameColor = UguiTheme.BronzeLight;
            else if (isUnlocked) frameColor = UguiTheme.Bronze;
            else if (isElite) frameColor = new Color(.42f,.37f,.48f,.7f);

            // 배지
            string badgeText; Color badgeColor;
            if (gated) { badgeText = $"{OpenAt(isElite)} 해금"; badgeColor = UguiTheme.AccentGoldStrong; }
            else if (isCurrent) { badgeText = "현재 전직"; badgeColor = UguiTheme.AccentGoldStrong; }
            else if (isUnlocked) { badgeText = "보유"; badgeColor = new Color(120f / 255f, 180f / 255f, 1f, 1f); }
            else if (!prereqMet) { badgeText = "잠김"; badgeColor = UguiTheme.WarnRed; }
            else if (fragReady) { badgeText = "전직 가능"; badgeColor = UguiTheme.SuccessGreenBright; }
            else { badgeText = isElite ? "2차" : "1차"; badgeColor = new Color(1f, 1f, 1f, 0.55f); }

            string statText = job.jobName switch { "Knight" => "묵직한 근접 공격", "Elite_Knight" => "광역 베기 · 보호막", "Mage" => "원거리 마법", "Elite_Mage" => "파동 · 밀쳐내기", _ => "" };
            string fragText; Color fragColor;
            if (isUnlocked) { fragText = "무료 재전직"; fragColor = UguiTheme.SuccessGreenBright; }
            else if (RealmProgression.Modern)
            {
                fragText = currency == eCurrency.ExperienceBook ? "경험의 서 1권" : $"고대주화 {cost}개";
                fragColor = fragReady && !gated ? UguiTheme.SuccessGreenBright : UguiTheme.AccentGoldStrong;
            }
            else { fragText = $"보유 {NumberNotation.Format(owned)} · 필요 {NumberNotation.Format(cost)}"; fragColor = fragReady ? UguiTheme.SuccessGreenBright : UguiTheme.AccentGoldStrong; }
            string prereqText = !prereqMet ? $"{JobData.GetDisplayName(prereq)} 전직 필요" : null;

            var capturedJob = job;
            var cat = Cat;
            if (cat == null || cat.itemJobCard == null) return;

            var go = Object.Instantiate(cat.itemJobCard, grid, false);
            var view = go.GetComponent<JobCardView>();
            if (view == null) { Object.Destroy(go); return; }

            view.Set(job, bg, frameColor, badgeText, badgeColor, statText, fragText, fragColor, prereqText);
            view.OnClick(() => ShowJobDetail(capturedJob));
            if (job.jobName == "Knight") FeatureGuideAnchor.Bind(view.Button, Direction.GameDirectTarget.ArmyJobCard);
        }

        // ══════════════════════════════════════
        //  전직 상세 팝업 (왕국군전직상세메뉴)
        // ══════════════════════════════════════

        /// <summary>직업 카드 클릭 또는 안내 재개 시 전달된 직업의 비교 능력치·스킬을 표시한다. 전직 실행 없이 본문만 교체하고 이전 Anchor는 자동 해제한다.</summary>
        private static void ShowJobDetail(JobData job)
        {
            if (_view == null || job == null || !JobData.IsAvailable(job.jobName)) return;
            UnsubscribeCharTick();
            _charSheet = null;
            _charPortraitInner = null;

            var detail = InstantiateContent<KAJobDetailView>(Cat != null ? Cat.panelKAJobDetail : null);
            if (detail == null) return;
            _detailJob = job;

            FeatureGuideAnchor.Bind(detail.compareTable, Direction.GameDirectTarget.ArmyJobStats);
            FeatureGuideAnchor.Bind(detail.skillList, Direction.GameDirectTarget.ArmyJobSkills);
            var player = GetCurrentPlayer();
            var ps = player?.playerStatus;
            bool isCurrent = ps != null && ps.JobName == job.jobName;
            bool isUnlocked = player != null && _mgr.IsAlreadyUnlocked(player, job.jobName);
            string prereq = KingdomArmyManager.GetPrerequisiteJob(job.jobName);
            bool prereqMet = prereq == null || _mgr.HasCompletedPromotion(player, prereq);

            // 뒤로가기 버튼
            if (detail.backButton != null)
            {
                detail.backButton.onClick.RemoveAllListeners();
                detail.backButton.onClick.AddListener(() => { _activeSubMenu = SubMenu.JobChange; Refresh(); });
            }

            // ── 직업 헤더 (이미지 + 이름 + 상태 배지) ──
            SetIconSprite(detail.image, job.Portrait);
            if (detail.jobNameLabel != null) detail.jobNameLabel.text = job.DisplayName;

            // 상태 배지
            string stateText;
            Color stateColor;
            if (isCurrent) { stateText = "현재"; stateColor = UguiTheme.AccentGoldStrong; }
            else if (isUnlocked) { stateText = "보유"; stateColor = new Color(120f / 255f, 180f / 255f, 1f, 1f); }
            else { stateText = prereq != null ? "2차" : "1차"; stateColor = new Color(1f, 1f, 1f, 0.55f); }
            if (detail.stateBadge != null) { detail.stateBadge.text = stateText; detail.stateBadge.color = stateColor; }

            // 직업 설명 — JobData에 description 필드가 없으므로 간단한 분류 텍스트로 대체
            string roleText = job.jobName.Contains("Knight") ? "근접 탱커 / 근거리 딜러"
                              : job.jobName.Contains("Archer") ? "원거리 물리 딜러"
                              : job.jobName.Contains("Mage") ? "원거리 마법 딜러"
                              : "근접 전사";
            if (detail.roleLabel != null) detail.roleLabel.text = roleText;

            // ── 스탯 비교 (현재 직업 vs 신규 직업) ──
            BuildStatCompareTable(detail.compareTable, player, job);

            // ── 직업 스킬 ──
            var jobSkills = SkillSystem.GetJobSkillInfo(job);
            if (jobSkills != null && jobSkills.Length > 0)
            {
                if (detail.skillGroup != null) detail.skillGroup.gameObject.SetActive(true);
                ClearChildren(detail.skillList);
                foreach (var si in jobSkills)
                    InstantiateSkillRow(detail.skillList, si.DisplayName(job), si.Description, si.IsPassive);
            }
            else
            {
                if (detail.skillGroup != null) detail.skillGroup.gameObject.SetActive(false);
            }

            // ── 전직 비용 / 조건 ──
            var (currency, cost, owned) = KingdomArmyManager.Payment(job.jobName);
            bool book = currency == eCurrency.ExperienceBook;
            bool gated = !KingdomArmyManager.TierAvailable(job.jobName);
            bool claim = !isUnlocked && KingdomArmyManager.NeedsTutorialBook;

            if (isUnlocked)
            {
                if (detail.freeLabel != null) detail.freeLabel.gameObject.SetActive(true);
                if (detail.fragCondRow != null) detail.fragCondRow.gameObject.SetActive(false);
                if (detail.prereqCondRow != null) detail.prereqCondRow.gameObject.SetActive(false);
            }
            else
            {
                if (detail.freeLabel != null) detail.freeLabel.gameObject.SetActive(false);

                if (detail.fragCondRow != null) detail.fragCondRow.gameObject.SetActive(true);
                var condition = detail.fragCondRow?.Find("Name")?.GetComponent<TMP_Text>();
                if (condition != null) condition.text = RewardPresentation.Name(currency);
                if (detail.fragCondValue != null)
                {
                    detail.fragCondValue.text = book ? $"보유 {NumberNotation.Format(owned)}권 · 1권 우선 사용" :
                        $"보유 {NumberNotation.Format(owned)} · 필요 {NumberNotation.Format(cost)}";
                    detail.fragCondValue.color = owned >= cost ? UguiTheme.SuccessGreenBright : UguiTheme.TextPrimary;
                }

                // 선행 조건 — 2차 전직의 순서 보장.
                if (prereq != null)
                {
                    if (detail.prereqCondRow != null) detail.prereqCondRow.gameObject.SetActive(true);
                    if (detail.prereqCondValue != null)
                    {
                        detail.prereqCondValue.text = prereqMet ? $"{JobData.GetDisplayName(prereq)} 전직 완료" : $"{JobData.GetDisplayName(prereq)} 전직 필요";
                        detail.prereqCondValue.color = prereqMet ? UguiTheme.SuccessGreenBright : FragLockedColor;
                    }
                }
                else
                {
                    if (detail.prereqCondRow != null) detail.prereqCondRow.gameObject.SetActive(false);
                }
            }

            // ── 전직하기 버튼 (Item_ActionButton) ──
            _detailCanQueueJobChange = ChangeJob.CanQueueChange;
            bool canChange = player != null && _mgr.CanChangeJob(job.jobName, player);

            string btnText;
            Color btnColor;
            bool btnEnabled;
            if (_mgr.IsChangingJob)
            {
                btnText = "전직 요청 중";
                btnColor = UguiTheme.DisabledGrey;
                btnEnabled = false;
            }
            else if (isCurrent)
            {
                btnText = "현재 직업";
                btnColor = UguiTheme.DisabledGrey;
                btnEnabled = false;
            }
            else if (gated)
            {
                btnText = $"이번 회차 {OpenAt(prereq != null)} 도달 시 해금";
                btnColor = UguiTheme.DisabledGrey;
                btnEnabled = false;
            }
            else if (claim)
            {
                btnText = "경험의 서 1권 받기";
                btnColor = UguiTheme.BtnConfirm;
                btnEnabled = true;
            }
            else if (!_detailCanQueueJobChange)
            {
                btnText = "보스·던전 진행 중 전직 불가";
                btnColor = UguiTheme.DisabledGrey;
                btnEnabled = false;
            }
            else if (!isUnlocked && !prereqMet)
            {
                btnText = $"{JobData.GetDisplayName(prereq)} 전직 필요";
                btnColor = UguiTheme.DisabledGrey;
                btnEnabled = false;
            }
            else if (canChange)
            {
                btnText = isUnlocked ? "무료 전직" : book ? "경험의 서 1권으로 전직" :
                    RealmProgression.Modern ? $"고대주화 {cost}개로 전직" : $"전직하기 (파편 {NumberNotation.Format(cost)}개)";
                btnColor = isUnlocked ? UguiTheme.BtnConfirm : UguiTheme.BtnSpend;
                btnEnabled = true;
            }
            else
            {
                btnText = !isUnlocked && owned < cost ? RewardPresentation.Name(currency) + " 부족" : "현재 전직할 수 없습니다";
                btnColor = UguiTheme.DisabledGrey;
                btnEnabled = false;
            }

            var capturedPlayer = player;
            var capturedJob = job;
            ClearChildren(detail.changeRow);
            AddActionButton(detail.changeRow, btnText, btnColor, btnEnabled,
                () =>
                {
                    if (claim) { ReceiveTutorialBook(true); return; }
                    if (!isUnlocked && currency != KingdomArmyManager.Payment(capturedJob.jobName).Currency)
                    {
                        ShowJobDetail(capturedJob);
                        ShowToast("전직 비용이 바뀌었습니다. 다시 확인해 주세요.");
                        return;
                    }
                    OnJobChangeClicked(capturedPlayer, capturedJob);
                });
        }

        /// <summary>
        /// 현재 직업의 스탯 vs 신규 직업의 스탯을 비교하는 표를 만든다 (Item_StatCompareRow).
        /// 변화량을 색으로 강조 (▲상승=초록, ▼하락=빨강).
        /// </summary>
        private static void BuildStatCompareTable(RectTransform table, Player player, JobData job)
        {
            if(table==null || player==null) return;
            int row = 0;
            var current = player.Combatant.Stats.Profile;
            var preview = PartyPassiveEffectController.Preview(player, job);
            SetCompareRow(table,row++,"스탯","현재","적용 후","변화",UguiTheme.TextSecondary,UguiTheme.TextSecondary,isHead:true);
            SetStatCompareRow(table,row++,"HP",current.MaxHP,preview.MaxHP,true);
            SetStatCompareRow(table,row++,"공격력",current.Attack,preview.Attack,true);
            SetStatCompareRow(table,row++,"방어력",current.Defense,preview.Defense,true);
            SetStatCompareRow(table,row++,"치명타 확률",current.CriticalChance,preview.CriticalChance,true,"%");
            SetStatCompareRow(table,row++,"치명타 피해",current.CriticalDamage,preview.CriticalDamage,true,"%");
            SetStatCompareRow(table,row++,"이동 속도",(decimal)current.MoveSpeed,(decimal)preview.MoveSpeed,true);
        }

        private static void SetStatCompareRow(RectTransform table, int row, string name, decimal curVal, decimal newVal, bool higherIsBetter, string suffix = "")
        {
            decimal diff = newVal - curVal;
            string diffText;
            Color diffColor;
            if (System.Math.Abs(diff) < 0.001m)
            {
                diffText = "-";
                diffColor = new Color(1f, 1f, 1f, 0.60f);
            }
            else
            {
                bool isUp = diff > 0m;
                bool isGood = isUp == higherIsBetter;
                string arrow = isUp ? "+" : "-";
                diffText = $"{arrow}{NumberNotation.Format(System.Math.Abs(diff))}{(suffix == "%" ? "%p" : suffix)}";
                diffColor = isGood ? UguiTheme.SuccessGreenBright : UguiTheme.WarnRed;
            }

            SetCompareRow(table, row, name, $"{NumberNotation.Format(curVal)}{suffix}", $"{NumberNotation.Format(newVal)}{suffix}", diffText,
                new Color(1f, 1f, 1f, 0.85f), diffColor, isHead: false);
        }

        private static void SetCompareRow(RectTransform table, int row, string c0, string c1, string c2, string c3,
            Color normalColor, Color diffColor, bool isHead)
        {
            var cat = Cat;
            if (cat == null || cat.itemStatCompareRow == null) return;

            var go = row < table.childCount ? table.GetChild(row).gameObject :
                Object.Instantiate(cat.itemStatCompareRow, table, false);
            var view = go.GetComponent<StatCompareRowView>();
            if (view == null) { Object.Destroy(go); return; }
            view.Set(c0, c1, c2, c3, normalColor, diffColor, isHead);
        }

        private static void OnJobChangeClicked(Player player, JobData job)
        {
            if (player == null || _mgr == null) return;

            // 전직은 서버가 확정한다. 접수 토스트만 띄우고 결과는 OnJobChangeCompleted에서 그린다.
            _mgr.TryChangeJob(player, job.jobName,
                onSuccess: () =>
                {
                    ShowToast($"{job.DisplayName} 전직을 요청했습니다.");
                    ShowJobDetail(job);
                },
                onError: msg => ShowToast(string.IsNullOrEmpty(msg) ? "전직에 실패했습니다." : msg));
        }

        // ── 유틸 ──

        /// <summary>
        /// 초상화 내부 요소에 스프라이트를 적용한다.
        /// idle 때 산출한 _portraitScale을 그대로 사용하므로
        /// 공격 모션처럼 폭이 넓은 프레임이 와도 캐릭터 크기가 일정하다.
        /// 컨테이너의 RectMask2D가 넘치는 부분을 클리핑한다.
        /// </summary>
        private static void ApplyPortraitSprite(Sprite sprite)
        {
            if (_charPortraitInner == null || sprite == null) return;

            float w = sprite.rect.width * _portraitScale;
            float h = sprite.rect.height * _portraitScale;

            _charPortraitInner.rectTransform.sizeDelta = new Vector2(w, h);
            _charPortraitInner.rectTransform.anchoredPosition = Vector2.zero;   // 중앙 정렬
            _charPortraitInner.sprite = sprite;
            _charPortraitInner.enabled = true;
        }

        private static Player GetCurrentPlayer()
        {
            if (_players == null || _activeMemberIndex >= _players.Count) return null;
            return _players[_activeMemberIndex];
        }

        private static GameObject GetNavPrefab()
        {
            return Cat != null ? Cat.itemNavTabButton : null;
        }

        /// <summary>콘텐츠를 비우고 지정 프리팹을 스크롤 Content 에 인스턴스화한 뒤 View 를 반환.</summary>
        private static T InstantiateContent<T>(GameObject prefab) where T : Component
        {
            if (_view == null || _view.content == null) return null;

            ClearChildren(_view.content);

            if (prefab == null)
            {
                Debug.LogWarning($"[KingdomArmyPanel] 카탈로그의 {typeof(T).Name} 프리팹이 없습니다.");
                return null;
            }

            var go = Object.Instantiate(prefab, _view.content, false);
            if (_contentPage != typeof(T))
            {
                _view.scroll?.StopMovement();
                var position = _view.content.anchoredPosition;
                _view.content.anchoredPosition = new Vector2(position.x, 0);
                _contentPage = typeof(T);
            }
            var comp = go.GetComponent<T>();
            if (comp == null)
            {
                Debug.LogError($"[KingdomArmyPanel] {typeof(T).Name} 컴포넌트가 없습니다.");
                Object.Destroy(go);
                return null;
            }
            return comp;
        }

        /// <summary>단독 안내 메시지 화면(Panel_KAMessage)을 콘텐츠에 표시.</summary>
        private static void ShowMessageInContent(string message)
        {
            var msg = InstantiateContent<KAMessageView>(Cat != null ? Cat.panelKAMessage : null);
            if (msg != null) msg.Set(message);
        }

        /// <summary>액션 버튼(Item_ActionButton) 하나를 부모 행에 추가.</summary>
        private static void AddActionButton(RectTransform parent, string text, Color bg, bool interactable, System.Action onClick)
        {
            var cat = Cat;
            if (cat == null || cat.itemActionButton == null || parent == null) return;

            var go = Object.Instantiate(cat.itemActionButton, parent, false);
            var view = go.GetComponent<ActionButtonView>();
            if (view == null) { Object.Destroy(go); return; }

            view.Set(text, bg, interactable);
            if (onClick != null) view.OnClick(onClick);
        }

        /// <summary>아이콘 Image 에 스프라이트 적용 (스프라이트 없으면 원본 배경 유지).</summary>
        private static void SetIconSprite(Image img, Sprite sprite)
        {
            if (img == null || sprite == null) return;
            img.sprite = sprite;
            img.color = Color.white;
            img.type = Image.Type.Simple;
            img.preserveAspect = true;
            img.enabled = true;
        }

        /// <summary>자식 전부 비활성화 후 파괴 (동적 리스트 재구성용).</summary>
        private static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                Object.Destroy(child);
            }
        }

        private static void ShowToast(string msg)
        {
            var uiMgr = UIManager.Instance;
            if (uiMgr != null) uiMgr.ShowToast(msg);
        }
    }
}
