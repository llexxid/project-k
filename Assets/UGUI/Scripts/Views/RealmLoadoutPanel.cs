using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.Balance;
using KingdomIdle.KingdomArmy;
using KingdomIdle.MageTower;
using KingdomIdle.Raid;
using Protocol.Message.Dto;
using Scripts.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static KingdomIdle.UGUI.RealmPanel;
using static KingdomIdle.UGUI.UguiTheme;

namespace KingdomIdle.UGUI
{
    // Edits always stay on a copy. Raid parties never replace the main party.
    internal sealed class RealmLoadoutPanel
    {
        private readonly bool _raid;
        private readonly long _record;
        private readonly RealmPanel _panel;
        private readonly RealmPresetDTO[] _drafts = new RealmPresetDTO[3];
        private readonly bool[] _edited = new bool[3];
        private RectTransform _body;
        private int _slot;
        private bool _busy;
        private RealmPresetDTO Draft => _drafts[_slot];
        private RealmPresetDTO[] Saved => _raid ? RealmProgression.Current.RaidPresets : RealmProgression.Current.ReturnPresets;
        private static string Job(int code) => UserManager.JobName((ulong)code);
        private static EquipmentData Weapon(EquipmentSave item) => item == null ? null :
            KingdomArmyManager.Instance?.EquipDB?.GetEquipmentByCode(item.Code);
        private static JobData Role(int code) => KingdomArmyManager.Instance?.JobDB?.GetJob(Job(code));
        private static RealmPresetDTO FromField(bool raid)
        {
            var s = LocalProgression.State;
            var preset = new RealmPresetDTO
            {
                Jobs = new int[3], Equipment = new long[3],
                Relics = s.Realm.EquippedRelics.ToArray(), Skills = s.MageSlots.Take(raid ? RealmProgression.RaidSkillSlots : MageTowerManager.SlotCount).ToArray()
            };
            for (int i = 0; i < 3; i++)
            {
                preset.Jobs[i] = (int)UserManager.JobCode(s.Jobs.TryGetValue(i, out var role) ? role : "Spearman");
                preset.Equipment[i] = s.Equipment.Find(e => e.Player == i)?.ServerInstanceId ?? 0;
            }
            return preset;
        }

        internal static string CrownProgress()
        {
            var r = RealmProgression.Current;
            int level = r.Relics[RealmProgression.Crown];
            return level >= 3 ? "왕관의 파편 Lv. 3   ·   환생 시 2-5에서 출발" :
                $"왕관의 파편 Lv. {level}   ·   누적 피해 {r.RaidDamageTotal:N0} / {RealmProgression.CrownGoals[level]:N0}";
        }

        internal static void Show(bool raid, long record = 0)
        {
            if (!RealmProgression.Modern || !raid && LocalProgression.State.ReincarnationCount == 0) return;
            new RealmLoadoutPanel(raid, record).Render();
        }

        private RealmLoadoutPanel(bool raid, long record)
        {
            _raid = raid;
            _record = record;
            _slot = raid ? Math.Max(0, Array.FindIndex(Saved, p => p != null)) : Math.Max(0, RealmProgression.Current.ReturnPreset);
            _panel = Open(raid ? "잿빛 왕관  ·  레이드 편성" : "귀환 프리셋", .91f);
        }

        private static void IconAt(Transform parent, Sprite sprite, float x, float y, float w, float h, bool placeholder=false)
        {
            if (sprite == null) return;
            var icon = Box(parent, "Icon", x,y,w,h,Color.clear).gameObject.AddComponent<Image>();
            icon.preserveAspect = true;
            icon.sprite = sprite;
            if (placeholder) icon.color = new Color(1f,1f,1f,.42f);
            icon.raycastTarget = false;
        }

        private void RaidHeader(RectTransform root, RealmStateDTO r)
        {
            RaidStage.Banner(Box(Box(root,"Dragon",0,0,.254f,.116f,Color.clear),"Art",0,0,1,1,Color.clear));
            int level = r.Relics[RealmProgression.Crown];
            bool complete = level>=RealmProgression.CrownGoals.Length;
            Label(root,$"60초  ·  이번 주 최고 피해  {_record:N0}",.275f,0,.72f,.044f,32,Parchment,TextAlignmentOptions.Left);
            Label(root,$"왕관의 파편 Lv. {level}",.275f,.043f,.305f,.047f,27,ActionGold,TextAlignmentOptions.Left);
            string target = complete ? "최고 단계  ·  환생 시 2-5에서 출발" :
                $"누적 피해  {r.RaidDamageTotal:N0} / {RealmProgression.CrownGoals[level]:N0}";
            Label(root,target,.58f,.043f,.415f,.047f,26,NavMuted,TextAlignmentOptions.Right);
            var track = Frame(root,"CrownProgress",.275f,.094f,.718f,.014f,Bronze,RusticSurfaceDark,2);
            float fill = complete ? 1f : Mathf.Clamp01((float)r.RaidDamageTotal/RealmProgression.CrownGoals[level]);
            if (fill>0) Box(track,"Fill",0,0,fill,1,ActionGold);
        }

        private void Render()
        {
            if (_panel == null || !_panel.isActiveAndEnabled) return;
            if (_body != null) { _body.gameObject.SetActive(false); UnityEngine.Object.Destroy(_body.gameObject); }
            _drafts[_slot] ??= Saved[_slot]?.Copy() ?? FromField(_raid);
            var root = _body = Box(_panel.Body,"Loadout",.03f,.095f,.94f,.889f,Color.clear);
            var r = RealmProgression.Current;
            if (_raid) RaidHeader(root,r);
            else
            {
                Label(root,r.ReturnPreset < 0 ? "자동 적용 꺼짐" : $"프리셋 {r.ReturnPreset+1} 자동 적용 중",.01f,0,.60f,.055f,34,ActionGold,TextAlignmentOptions.Left);
                ButtonAt(root,"자동 적용 끄기",.64f,0,.36f,.06f,()=>Select(-1),false,r.ReturnPreset>=0);
                Label(root,"장착 칸이 열릴 때마다 재화 소모 없이 자동으로 적용됩니다.",.01f,.063f,.98f,.052f,27,Parchment,TextAlignmentOptions.Left);
            }
            for (int i=0;i<3;i++)
            {
                int index = i;
                string tag = _edited[i] ? " · 수정 중" : Saved[i] == null ? " · 비어 있음" : !_raid && r.ReturnPreset==i ? " · 적용 중" : " · 저장됨";
                ButtonAt(root,$"{i+1}{tag}",i*.339f,.127f,.321f,.074f,()=>{if(!_busy && _slot!=index){_slot=index;Render();}},_slot==i);
            }

            Label(root,"왕국군",.012f,.213f,.43f,.055f,34,ActionGold,TextAlignmentOptions.Left);
            if (!_raid && RealmProgression.JobTier<2)
                Label(root,"전직  2-5  ·  4-5",.185f,.213f,.4f,.055f,26,NavMuted,TextAlignmentOptions.Right);
            ButtonAt(root,"메인 편성 복사",.615f,.209f,.385f,.064f,()=>{if(!_busy){_drafts[_slot]=FromField(_raid);Edit();}});
            for (int i=0;i<3;i++)
            {
                int index=i, code=Draft.Jobs[i];
                float y=.28f+i*.087f;
                var member = Frame(root,"Soldier",0,y,1,.081f,Bronze,InfoSurface,3);
                Label(Box(member,"Position",0,0,.061f,1,RoyalBlue),(i+1).ToString(),0,0,1,1,30,Parchment);
                IconAt(member,Role(code)?.Portrait,.067f,.045f,.116f,.91f);
                ButtonAt(member,JobData.GetDisplayName(Job(code)),.197f,.082f,.303f,.836f,()=>PickJob(index));
                long uid=Draft.Equipment[i];
                bool instances=EquipmentManager.IsInstanceInventory;
                var item=LocalProgression.State.Equipment.Find(e=>instances ? uid>0 && e.ServerInstanceId==uid : e.Player==index);
                var weapon=Weapon(item);
                if (weapon!=null && !weapon.IsAllowedForJob(Job(code))) weapon=null;
                if (uid>0 && item==null) { Draft.Equipment[i]=0; _edited[_slot]=true; }
                if (weapon!=null) IconAt(member,weapon.icon,.526f,.055f,.109f,.89f);
                else IconAt(member,UIManager.Instance.Catalog.iconSword,.543f,.166f,.076f,.668f,placeholder:true);
                string title=weapon!=null ? $"{weapon.DisplayName} +{item.Level}" :
                    uid>0 ? item==null ? "분해됨 · 다시 선택" : "직업 불일치" : instances ? "무기 선택" : "무기 없음";
                ButtonAt(member,title,.642f,.082f,.346f,.836f,()=>PickWeapon(index));
            }

            Label(root,"전투 유물",.01f,.541f,.42f,.055f,32,ActionGold,TextAlignmentOptions.Left);
            bool ineffective = _raid && Draft.Relics.Any(ForNormalEnemies);
            string relicHint = !_raid ? "3-5  ·  4-5  ·  5-5에 한 칸씩 개방" :
                ineffective ? "일반 적 전용 유물은 고룡에게 효과 없음" : "메인과 별도로 3개까지 장착";
            Label(root,relicHint,.325f,.541f,.665f,.055f,26,ineffective ? ActionGold : NavMuted,TextAlignmentOptions.Right);
            Slots(Draft.Relics,.60f,true);
            Label(root,"마탑 스킬",.01f,.714f,.42f,.05f,32,ActionGold,TextAlignmentOptions.Left);
            Label(root,_raid ? "자동 시전  ·  최대 3개" : "1-5에 2칸  ·  3-5부터 한 칸씩 추가",.36f,.714f,.63f,.05f,26,NavMuted,TextAlignmentOptions.Right);
            Slots(Draft.Skills,.769f,false);
            bool CanUseDraft()
            {
                if (RealmProgression.ValidPreset(Draft, _raid)) return true;
                UIManager.Instance.ShowToast("사용할 수 없는 마탑 스킬을 교체하거나 빼 주세요.");
                return false;
            }
            ButtonAt(root,"저장",0,.901f,.355f,.091f,()=>{ if (CanUseDraft()) Save(null); },false,_edited[_slot] || Saved[_slot]==null);
            ButtonAt(root,_raid ? "레이드 시작" : _edited[_slot] || Saved[_slot] == null ? "저장 후 적용" :
                r.ReturnPreset==_slot ? "다시 적용" : "자동 적용",.373f,.901f,.627f,.091f,()=>
            {
                if (_busy || !CanUseDraft()) return;
                if (_raid) CrownRaidPanel.Enter(_panel,Draft.Copy());
                else if (_edited[_slot] || Saved[_slot]==null) Save(()=>Select(_slot));
                else Select(_slot);
            }, true);
            if (_busy) Box(root,"Busy",0,0,1,1,DimMedium,true);
        }

        private static bool ForNormalEnemies(int id) => id is 3 or 11;
        // Match the matte already baked into the tower skill sprites.
        private static readonly Color SkillBackdrop = new Color32(21,27,33,255);

        private void Slots(int[] ids, float y, bool relic)
        {
            float width=1f/ids.Length;
            int open = _raid ? ids.Length : relic ? RealmProgression.RelicSlots : RealmProgression.SkillSlots;
            var tower=MageTowerManager.Instance;
            for(int i=0;i<ids.Length;i++)
            {
                int id=ids[i], index=i;
                bool warning = _raid && relic && ForNormalEnemies(id);
                var slot=Frame(_body,"Slot",i*width+.005f,y,width-.01f,.112f,
                    warning ? ActionGold : id<0 ? RusticSurface : Bronze,relic ? RusticPanel : SkillBackdrop,3);
                var button=slot.gameObject.AddComponent<Button>();
                button.targetGraphic=slot.GetComponent<Image>();
                button.targetGraphic.raycastTarget=true;
                button.onClick.AddListener(()=>PickSlot(ids,index,relic));
                string name;
                if (id<0) name="+";
                else if (relic)
                {
                    var icon=RelicCollection.Icon(Box(slot,"Relic",.08f,.01f,.84f,.65f,Color.clear),Resources.Load<Texture2D>("Realm/KingdomRelics"),0,0,1,1);
                    icon.uvRect=RelicCollection.Cell(id,0);
                    name=RealmProgression.RelicNames[id];
                }
                else
                {
                    var spell=tower?.GetSkillById(id);
                    bool bloom=tower!=null && tower.IsBloomEnabled(id);
                    if (i>=open) IconAt(slot,spell?.DisplayIcon(bloom),.345f,.04f,.625f,.59f);
                    else IconAt(slot,spell?.DisplayIcon(bloom),.05f,.04f,.9f,.60f);
                    name=spell?.DisplayName(bloom) ?? "사용 불가";
                }
                if (id<0) Label(slot,name,0,0,1,1,45,NavMuted);
                else Label(Box(slot,"Name",0,.656f,1,.344f,warning ? RusticSurface : RusticPanelDeep),
                    name,.018f,0,.964f,1,27,warning ? ActionGold : Parchment);
                if (i>=open || warning)
                {
                    int chapter = relic ? i+3 : i<2 ? 1 : i+1;
                    var tag = Box(slot,"Condition",0,0,warning ? .32f : relic ? .24f : .35f,.249f,
                        warning ? ActionGold : RoyalBlue);
                    Label(tag,warning ? "일반 적" : $"{chapter}-5",0,0,1,1,22,warning ? InfoInk : Parchment);
                }
            }
        }
        private readonly struct Choice
        {
            public readonly string Name, Detail, Badge;
            public readonly Action Pick;
            public readonly Sprite Icon;
            public readonly int Relic;
            public readonly bool Current;
            public Choice(string name,Action pick, Sprite icon=null, int relic=-1,
                string detail=null,string badge=null,bool current=false)
            { Name=name; Pick=pick; Icon=icon; Relic=relic; Detail=detail; Badge=badge; Current=current; }
        }

        private void Choose(string title, List<Choice> options, Action remove=null)
        {
            if (_busy) return;
            if (options.Count==1 && options[0].Pick==null && remove==null)
            {
                UIManager.Instance.ShowToast(options[0].Name);
                return;
            }
            var dialog=Open(title,Mathf.Clamp(.23f+.064f*options.Count,.68f,.75f));
            RectTransform page=null;
            void Commit(Action change)
            {
                dialog.Close();
                if (change==null) return;
                change();
                Edit();
            }
            void Present(int offset)
            {
                if (page!=null) { page.gameObject.SetActive(false); UnityEngine.Object.Destroy(page.gameObject); }
                page=Box(dialog.Body,"Choices",.04f,.11f,.92f,.86f,Color.clear);
                const int capacity=8;
                int pages=(options.Count+capacity-1)/capacity;
                float step=Mathf.Min(.25f,.865f/Math.Min(capacity,options.Count));
                for (int i=0;i<capacity && i+offset<options.Count;i++)
                {
                    var c=options[i+offset];
                    var line=Frame(page,"Choice",0,i*step,1,step*.91f,c.Current ? BronzeLight : Bronze,
                        c.Current ? RoyalBlue : InfoSurface,3);
                    if(c.Relic>=0)
                    {
                        var img=RelicCollection.Icon(Box(line,"Relic",.02f,.04f,.16f,.92f,Color.clear),Resources.Load<Texture2D>("Realm/KingdomRelics"),0,0,1,1);
                        img.uvRect=RelicCollection.Cell(c.Relic,0);
                    }
                    else IconAt(line,c.Icon,.02f,.04f,.16f,.92f);
                    var ink=c.Current ? Parchment : c.Pick!=null ? InfoInk : InfoMuted;
                    float left=c.Relic<0 && c.Icon==null ? .04f : .20f;
                    float width=(c.Current || c.Badge!=null ? .72f : .97f)-left;
                    Label(line,c.Name,left,.025f,width,c.Detail==null ? .95f : .51f,32,ink,TextAlignmentOptions.Left);
                    if(c.Detail!=null)
                        Label(line,c.Detail,left,.525f,width,.45f,26,c.Current ? Parchment : RoyalBlue,TextAlignmentOptions.Left);
                    if (c.Current || c.Badge!=null)
                    {
                        var badge=Box(line,"State",.731f,.196f,.246f,.608f,c.Current ? ActionGold : RusticSurface);
                        Label(badge,c.Current ? "선택 중" : c.Badge,.03f,0,.94f,1,26,c.Current ? InfoInk : Parchment);
                    }
                    if (c.Pick==null) continue;
                    var button=line.gameObject.AddComponent<Button>();
                    button.targetGraphic=line.GetComponent<Image>();
                    button.targetGraphic.raycastTarget=true;
                    button.onClick.AddListener(()=>Commit(c.Current ? null : c.Pick));
                }
                if (remove!=null)
                    ButtonAt(page,"장착 해제",pages==1 ? .25f : 0,.878f,pages==1 ? .50f : .31f,.116f,()=>Commit(remove));
                if (pages==1) return;
                ButtonAt(page,"이전",.353f,.878f,.208f,.116f,()=>Present(offset-capacity),false,offset>0);
                Label(page,$"{offset/capacity+1} / {pages}",.568f,.878f,.215f,.116f,30,Parchment);
                ButtonAt(page,"다음",.79f,.878f,.21f,.116f,()=>Present(offset+capacity),false,offset+capacity<options.Count);
            }
            Present(0);
        }

        private void PickJob(int slot)
        {
            var list=new List<Choice>();
            LocalProgression.State.UnlockedJobs.TryGetValue(slot,out var unlocked);
            foreach (int job in new[] {8,4,1,32,16})
            {
                string name=Job(job);
                bool owned=job==8 || unlocked?.Contains(name)==true;
                list.Add(new Choice(JobData.GetDisplayName(name),!owned ? null : ()=>
                {
                    Draft.Jobs[slot]=job;
                    var weapon=Weapon(LocalProgression.State.Equipment.Find(e=>e.ServerInstanceId==Draft.Equipment[slot]));
                    if (weapon==null || !weapon.IsAllowedForJob(name)) Draft.Equipment[slot]=0;
                },Role(job)?.Portrait,detail:owned ? null : "왕국군에서 먼저 해금",current:Draft.Jobs[slot]==job));
            }
            Choose($"왕국군 {slot+1}  ·  전직 선택",list);
        }

        private void PickWeapon(int slot)
        {
            if (!EquipmentManager.IsInstanceInventory)
            {
                UIManager.Instance.ShowToast("이 보관함에서는 왕국군이 장착한 무기 중 직업에 맞는 무기를 사용합니다.");
                return;
            }
            var list=new List<Choice>();
            foreach (var item in LocalProgression.State.Equipment.Where(e=>e.ServerInstanceId>0)
                .OrderByDescending(e=>e.Level).ThenByDescending(e=>e.Code))
            {
                var data=Weapon(item);
                if (data==null || !data.IsAllowedForJob(Job(Draft.Jobs[slot]))) continue;
                long id=item.ServerInstanceId.Value;
                int other=Array.IndexOf(Draft.Equipment,id);
                var attack=new EquipmentInstance(data, item.Id){enhancementLevel=item.Level}.GetFinalAtk();
                list.Add(new Choice($"{data.DisplayName} +{item.Level}",()=>
                {
                    if (other>=0) Draft.Equipment[other]=0;
                    Draft.Equipment[slot]=id;
                },data.icon,detail:$"공격력 {attack:N0}",badge:other>=0 ? $"{other+1}번에서 이동" : null,current:other==slot));
            }
            if (list.Count==0) list.Add(new Choice("이 직업에 맞는 무기가 없습니다.",null));
            Choose($"왕국군 {slot+1}  ·  무기 선택",list,Draft.Equipment[slot]>0 ? ()=>Draft.Equipment[slot]=0 : null);
        }

        private void PickSlot(int[] ids, int slot, bool relic)
        {
            var list=new List<Choice>();
            var state=LocalProgression.State;
            string Badge(int id)
            {
                int other=Array.IndexOf(ids,id);
                return other<0 ? null : !CanSwap() ? $"{other+1}번에서 이동" : $"{other+1}번과 교환";
            }
            bool CanSwap() => ids[slot] >= 0 && (relic || MageSkillRules.IsAvailable(ids[slot]));
            void Pick(int id)
            {
                int other=Array.IndexOf(ids,id);
                if(other>=0) ids[other]=CanSwap() ? ids[slot] : -1;
                ids[slot]=id;
            }
            if (relic)
            {
                for (int i=0;i<RealmProgression.Pick;i++)
                {
                    int id=i, n=state.Realm.Relics[i];
                    if (!RealmProgression.Active(id) || n==0) continue;
                    string detail=_raid && ForNormalEnemies(id) ? "일반 적 전용  ·  고룡에게 효과 없음" :
                        $"{RealmProgression.Effects[id]} {RealmProgression.Bonus(id,n):0.##%}";
                    list.Add(new Choice($"{RealmProgression.RelicNames[id]}  Lv. {n}",()=>Pick(id),
                        relic:id,detail:detail,badge:Badge(id),current:ids[slot]==id));
                }
            }
            else
            {
                var tower=MageTowerManager.Instance;
                foreach (int id in state.MageSkills.Keys.OrderBy(x=>x))
                {
                    var skill=tower?.GetSkillById(id);
                    if(skill==null || !tower.IsOwned(id)) continue;
                    bool bloom=tower.IsBloomEnabled(id);
                    list.Add(new Choice(skill.DisplayName(bloom),()=>Pick(id),skill.DisplayIcon(bloom),
                        detail:$"강화 {tower.GetEnhanceLevel(id)}  ·  각성 {tower.GetAwakeningLevel(id)}",
                        badge:Badge(id),current:ids[slot]==id));
                }
            }
            if(list.Count==0) list.Add(new Choice(relic ? "유물 뽑기에서 전투 유물을 획득하세요." : "마탑 뽑기에서 스킬을 획득하세요.",null));
            Choose($"{(relic ? "전투 유물" : "마탑 스킬")}  ·  {slot+1}번 칸",list,ids[slot]>=0 ? ()=>ids[slot]=-1 : null);
        }

        private void Edit() { _edited[_slot]=true; Render(); }
        private void Save(Action after)
        {
            if (_busy) return;
            Send(_raid ? RealmProgression.SaveRaid : RealmProgression.SaveReturn,_slot,new RealmIntent{Preset=Draft.Copy()},()=>
            {
                _edited[_slot]=false;
                if (after==null) UIManager.Instance.ShowToast($"프리셋 {_slot+1} 저장 완료");
                else after();
            },applyAfterSave:after!=null);
        }

        private void Select(int slot)
        {
            bool reapply=slot>=0 && slot==RealmProgression.Current.ReturnPreset;
            Send(RealmProgression.SelectReturn,slot,null,()=>UIManager.Instance.ShowToast(
                slot<0 ? "자동 적용을 껐습니다." : reapply ? $"{slot+1}번 프리셋을 다시 적용했습니다." : $"{slot+1}번 프리셋 자동 적용을 켰습니다."));
        }

        // Saving and applying are separate writes. Closing the editor before the
        // save returns cancels only the second one. Report the confirmed selector.
        internal static string InterruptedSaveNotice(long account,int slot,RealmStateDTO state,string error)
        {
            if (account!=LocalProgression.AccountGeneration) return null;
            if (state==null) return error;
            string status=state.ReturnPreset<0 ? "자동 적용 꺼짐" :
                state.ReturnPreset==slot ? "현재 편성은 그대로입니다." : $"{state.ReturnPreset+1}번 자동 적용 유지";
            return $"{slot+1}번 저장 완료  ·  {status}";
        }

        private void Send(int kind,int target,RealmIntent intent,Action accepted,bool applyAfterSave=false)
        {
            if (_busy) return;
            long account=LocalProgression.AccountGeneration;
            _busy=true;
            Render();
            void Finish(RealmStateDTO r,string error)
            {
                _busy=false;
                if (_panel==null || !_panel.isActiveAndEnabled)
                {
                    if (applyAfterSave || kind==RealmProgression.SelectReturn && r==null)
                    {
                        var notice=InterruptedSaveNotice(account,target,r,error);
                        if (!string.IsNullOrEmpty(notice) && UIManager.Instance!=null)
                            UIManager.Instance.ShowToast(notice);
                    }
                    return;
                }
                if (r==null) UIManager.Instance.ShowToast(error);
                else accepted();
                if (!_busy) Render();
            }
            if(!RealmProgression.Begin(kind,target,0,Finish,intent))
                Finish(null,"메인 전투 중에 다시 시도해 주세요.");
        }
    }
}
