#if UNITY_EDITOR || (REALM_DEVICE_QA && DEVELOPMENT_BUILD)
using System;
using KingdomIdle.Balance;
using KingdomIdle.MageTower;
using KingdomIdle.Raid;
using KingdomIdle.KingdomArmy;
using Protocol.Message.Dto;
using UnityEngine;
using UnityEngine.UI;
using static KingdomIdle.UGUI.RealmPanel;
using static KingdomIdle.UGUI.UguiTheme;

namespace KingdomIdle.UGUI
{
    // This scene is never included in the game. No login, fake response or currency grant.
    public sealed class RealmDeviceReview : MonoBehaviour
    {
        public JobData[] jobs;
        public JobDatabase jobDatabase;
        public MageTowerSkillRegistrySO registry;
        public MageTowerSkillSO[] spells, blooms;
        private bool _bloom;
        public GameObject missile, pulse;
        private CrownRaidBattle _battle;
        private DungeonDifficultyPopupView _rubyDetail;
        private int _frames, _slow;
        private float _start;
        private long? _previous;

        private void Start()
        {
            if (!Debug.isDebugBuild || Application.identifier != "com.isolatedyouth.idlekingdomrpg.realmqa") return;
            LocalProgression.Open("local-guest");
            if (!LocalProgression.Execute("realm-review",s=>
            {
                s.MainStage=0x200020006; s.CycleFrontierStage=s.MainStage; s.HighestMainClear=0x20003000B;
                s.Wallet[eCurrency.Ruby]=60; s.RubyTickets=2; s.DungeonTicketResetUtc=LocalProgression.UtcNow+3600;
                s.ReincarnationCount=3; s.ReincarnationLevel=16; s.AccountLevel=41;
                s.Jobs[0]="Spearman"; s.Jobs[1]="Elite_Knight"; s.Jobs[2]="Elite_Mage";
                s.Realm=new RealmStateDTO
                {
                    Version=2, Essence=124, BestArmyLevel=41, RebirthExp=32, NextSequence=9, Relics=new[]{2,2,2,1,1,1,1,1,1,1,1,1},
                    Jobs=new int[6], DrawnMask=7, LastDraw=new[]{5,6,7,8,9,10,11,1,2,0}
                };
                return true;
            })) throw new InvalidOperationException("Local review state unavailable");
            if (KingdomArmyManager.Instance == null)
            {
                var army = new GameObject("Review army").AddComponent<KingdomArmyManager>();
                army.SetReviewDatabase(jobDatabase);
            }
            if (MageTowerManager.Instance == null)
            {
                var tower = new GameObject("Review tower").AddComponent<MageTowerManager>();
                tower.SetReviewRegistry(registry);
                tower.SetAutoEnabled(false);
            }
            if (!LocalProgression.Execute("review-loadouts",s=>
            {
                s.EquipmentSchemaVersion=EquipmentManager.InstanceSchemaVersion;
                s.Realm.Version=3;
                s.Realm.Relics=new[]{2,2,2,1,1,1,1,1,1,1,1,1,1,1,1};
                s.Realm.EquippedRelics=new[]{0,5,10};
                s.Realm.CycleStartStage=0x200010005;
                s.MainStage=s.CycleFrontierStage=0x200050005;
                s.HighestMainClear=0x20005000b;
                s.Realm.RaidDamageTotal=210884;
                s.Realm.RaidPresets=new RealmPresetDTO[3];
                s.Realm.ReturnPresets=new RealmPresetDTO[3];
                s.Realm.ReturnPreset=0;
                s.Realm.BookGranted=true;
                var loadout=new RealmPresetDTO{ Jobs=new[]{8,32,16},Equipment=new long[3],Skills=new[]{0,3,7},Relics=new[]{0,5,10} };
                s.Realm.RaidPresets[0]=loadout;
                var auto=loadout.Copy();
                auto.Skills=s.MageSlots=new[]{0,3,7,1,9};
                s.Realm.ReturnPresets[0]=auto;
                foreach (int i in auto.Skills) s.MageSkills[i]=new MageSave();
                for(int i=0;i<3;i++) s.UnlockedJobs[i]=new System.Collections.Generic.HashSet<string>{"Spearman","Knight","Mage","Elite_Knight","Elite_Mage"};
                return true;
            })) throw new InvalidOperationException("Review loadout missing");
            var panel=Open("왕국군 키우기  ·  기기 검수",.84f,false);
            panel.Back = ()=>Application.Quit();
            Label(panel.Body,"로컬 검수용 편성  ·  서버 연결 없음",.04f,.11f,.92f,.07f,32,NavMuted);
            ButtonAt(panel.Body,"잿빛 왕관",.06f,.21f,.42f,.126f,()=>{ _bloom=false; Fight(); },true);
            ButtonAt(panel.Body,"새벽의 성역",.52f,.21f,.36f,.126f,()=>{ _bloom=true; Fight(); },true);
            ButtonAt(panel.Body,"유물 도감",.06f,.36f,.42f,.118f,RelicCollection.Show);
            ButtonAt(panel.Body,"유물 결과 예시",.52f,.36f,.42f,.118f,()=>RelicCollection.Result(RealmProgression.Current,null));
            ButtonAt(panel.Body,"루비 강화",.06f,.50f,.42f,.118f,Training);
            ButtonAt(panel.Body,"레이드 편성",.52f,.50f,.42f,.118f,()=>RealmLoadoutPanel.Show(true,210884));
            ButtonAt(panel.Body,"환생 미리보기",.06f,.64f,.42f,.118f,Offer);
            ButtonAt(panel.Body,"귀환 프리셋",.52f,.64f,.42f,.118f,()=>RealmLoadoutPanel.Show(false));
            ButtonAt(panel.Body,"루비 던전",.06f,.82f,.42f,.10f,()=>
            {
                if (_rubyDetail != null)
                {
                    _rubyDetail.gameObject.SetActive(true);
                    _rubyDetail.transform.SetAsLastSibling();
                    return;
                }
                var ui = UIManager.Instance;
                var instance = Instantiate(ui.Catalog.panelDungeon,ui.LayerOverlays,false);
                instance.SetActive(true);
                var root = instance.GetComponent<DungeonPanelView>();
                root.SetTitle("던전");
                var detail=instance.GetComponentInChildren<DungeonDifficultyPopupView>(true);
                var ruby = Array.Find(instance.GetComponentsInChildren<DungeonCardView>(), c=>c.DungeonType==Scripts.Core.eStageType.RubyDungeon);
                detail.transform.SetParent(ui.LayerOverlays,false);
                ruby.GetComponentInChildren<Button>().onClick.Invoke();
                _rubyDetail = detail;
                foreach (var button in detail.GetComponentsInChildren<Button>(true))
                    if (button.name == "EnterButton")
                    {
                        button.interactable = false;
                        button.onClick.RemoveAllListeners();
                    }
                Destroy(instance);
                ModalBackHandler.Bind(detail.gameObject,detail.Hide);
            });
            ButtonAt(panel.Body,"검수 종료",.52f,.82f,.36f,.10f,()=>Application.Quit());
            Debug.Log($"[RealmReview] ready {Screen.width}x{Screen.height}");
        }

        private static void Offer()
        {
            var ui=UIManager.Instance;
            var view=Instantiate(ui.Catalog.popupReincarnation,ui.LayerOverlays,false).GetComponent<ReincarnationPopupView>();
            view.gameObject.SetActive(true);
            var gain=RealmProgression.Preview(LocalProgression.State);
            ReincarnationPopupController.ShowOffer(view,new Reincarnation.ReincarnationPreview(true,
                currentState:new Reincarnation.ReincarnationState(16,3),nextState:new Reincarnation.ReincarnationState(gain.Level,4),levelGain:gain.Level-16));
            view.confirmButton.interactable=false;
            view.cancelButton.onClick.AddListener(()=>Destroy(view.gameObject));
            ModalBackHandler.Bind(view.gameObject,()=>Destroy(view.gameObject));
        }

        private static void Training()
        {
            var panel=Open("루비 강화",.63f);
            var root=Box(panel.Body,"Cards",.025f,.13f,.95f,.82f,Color.clear);
            var layout=root.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing=14;
            layout.childForceExpandHeight=false;
            root.gameObject.AddComponent<RubyGrowthCards>().Build(root);
        }

        private void Update()
        {
            if (_battle==null || !_battle.isActiveAndEnabled || !Application.isFocused) return;
            _frames++;
            if (Time.unscaledDeltaTime>.05f) _slow++;
        }

        private void Fight()
        {
            var lineup=new RaidLineup { Missile=missile, Pulse=pulse };
            int[] hp={780,1450,830}, atk={88,152,114};
            for (int i=0;i<3;i++)
                lineup.Party[i]=new RaidLineup.Member(jobs[i],hp[i],atk[i],0,0,0);
            foreach (var skill in _bloom ? blooms : spells)
            {
                int awaken = _bloom ? MageSkillRules.BloomAwakening : 0;
                float period = (float)BalanceMath.MageInterval((decimal)skill.baseCooldown, awaken);
                long power = _bloom ? BalanceMath.MageDamage((long)skill.BaseDamage, 0, awaken, atk[0]+atk[1]+atk[2]) : (long)skill.BaseDamage;
                lineup.Spells.Add(new RaidLineup.Spell(skill, period * (_bloom && skill.SupportsBloom ? skill.bloomCooldownMultiplier : 1), awaken, power, _bloom));
            }
            _frames=_slow=0;
            _start=Time.realtimeSinceStartup;
            _battle=CrownRaidBattle.Create(UIManager.Instance.LayerOverlays,lineup,UIManager.Instance.Catalog,result=>
            {
                float duration=Time.realtimeSinceStartup-_start;
                Debug.Log($"[RealmReview] complete damage={result.Damage} elapsed={result.Elapsed} frames={_frames} slow={_slow} seconds={duration:F2}");
                var panel = CrownRaidPanel.Summary(result,Array.ConvertAll(jobs,job=>job.DisplayName),_previous,true);
                _previous=result.Damage;
                foreach (var button in panel.GetComponentsInChildren<Button>())
                {
                    string action = button.transform.parent.name;
                    if (action=="편성 변경") button.interactable=false;
                    if (action!="다시 측정") continue;
                    button.onClick.RemoveAllListeners();
                    button.onClick.AddListener(()=>{ panel.Close(); Fight(); });
                }
            },()=>Debug.Log("[RealmReview] interrupted"),false);
            ModalBackHandler.Bind(_battle.gameObject,_battle.RequestExit);
        }
    }
}
#endif
