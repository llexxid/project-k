using System;
using System.Collections.Generic;
using KingdomIdle.Balance;
using KingdomIdle.MageTower;
using KingdomIdle.Raid;
using KingdomIdle.UI;
using Protocol.Message.Dto;
using Scripts.Core;
using Scripts.Core.Manager;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static KingdomIdle.UGUI.RealmPanel;
using static KingdomIdle.UGUI.UguiTheme;

namespace KingdomIdle.Raid
{
    internal sealed partial class RaidStage
    {
        internal static void Banner(RectTransform parent)
        {
            var atlas = JsonUtility.FromJson<Atlas>(Resources.Load<TextAsset>("Realm/AshenDragon").text);
            var frame = atlas.At("idle",2);
            var art = parent.gameObject.AddComponent<RawImage>();
            art.raycastTarget = false;
            var page = Resources.Load<Texture2D>($"Realm/AshenDragon{frame.sheet}");
            art.texture = page;
            art.uvRect = new Rect((float)frame.x/page.width,1f-(frame.y+frame.h)/(float)page.height,
                (float)frame.w/page.width,(float)frame.h/page.height);
            var fit = art.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = (float)frame.w/frame.h;
        }
    }
}

namespace KingdomIdle.UGUI
{
    internal static class CrownRaidPanel
    {
        [Serializable] private sealed class Record
        {
            public string week;
            public long last, best;
            public int runs;
        }
        private const string Key = "ashen-crown-v1";
        internal static bool Unlocked => LocalProgression.TryGetCommittedState(out var s) && s.HighestMainClear >= 0x20002000B;
        private static string Week => QuestPeriod.At(LocalProgression.UtcNow).Week;
        private static Record History()
        {
            string json = LocalProgression.GetModule(Key);
            if (string.IsNullOrEmpty(json)) return new Record();
            try { return JsonUtility.FromJson<Record>(json) ?? new Record(); }
            catch (ArgumentException) { return new Record(); }
        }

        internal static RectTransform Entry(Transform parent)
        {
            var row = Box(parent,"CrownRaid",0,0,1,1,RusticSurface,true);
            row.SetSiblingIndex(Math.Min(1,parent.childCount-1));
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 215;
            var face = Frame(row,"Court",.005f,.025f,.99f,.95f,Bronze,RusticBar);
            var dragon = Box(face,"Dragon",0,0,.31f,1,Color.clear);
            RaidStage.Banner(Box(dragon,"Art",0,0,1,1,Color.clear));
            Label(face,"잿빛 왕관",.32f,.09f,.41f,.43f,40,ActionGold,TextAlignmentOptions.Left);
            Label(face,"고룡 레이드  ·  60초",.32f,.49f,.41f,.36f,29,Parchment,TextAlignmentOptions.Left);
            ButtonAt(face,Unlocked ? "도전" : "2-11 완료",.735f,.23f,.24f,.54f,Show,Unlocked);
            var hit = row.gameObject.AddComponent<Button>();
            hit.targetGraphic = row.GetComponent<Image>();
            hit.onClick.AddListener(Show);
            return row;
        }

        private static string[] Party()
        {
            var names = new string[3];
            for (int i=0;i<3;i++)
                names[i] = LocalProgression.State.Jobs.TryGetValue(i,out var id) ? JobData.GetDisplayName(id) : "미편성";
            return names;
        }

        internal static void Show()
        {
            if (!Unlocked) { UIManager.Instance.ShowToast("메인 2-11 보스를 쓰러뜨리면 열립니다."); return; }
            if (RealmProgression.Modern)
            {
                var best = History();
                RealmLoadoutPanel.Show(true, record: best.week == Week ? best.best : 0);
                return;
            }
            var panel = Open("고룡 레이드",.75f);
            var root = panel.Body;
            var record = History();
            var names = Party();
            var skills = new List<string>();
            var tower = MageTowerManager.Instance;
            if (tower != null)
                for (int i=0; i<RealmProgression.RaidSkillSlots; i++)
                {
                    int id = tower.GetEquippedSkillId(i);
                    if (id >= 0 && tower.IsOwned(id) && tower.GetSkillById(id) is { } skill)
                        skills.Add(skill.DisplayName(tower.IsBloomEnabled(id)));
                }
            RaidStage.Banner(Box(Box(root,"Dragon",.5f,.102f,.48f,.22f,Color.clear),"Art",0,0,1,1,Color.clear));
            Label(root,"잿빛 왕관",.05f,.118f,.45f,.084f,51,ActionGold,TextAlignmentOptions.Left);
            Label(root,"왕성 폐허  ·  60초\n입장권 없이 도전 가능",.05f,.202f,.45f,.099f,30,Parchment,TextAlignmentOptions.Left);
            var paper = Frame(root,"Records",.036f,.34f,.928f,.235f,Bronze,InfoSurface);
            Box(paper,"Divider",.499f,.14f,.002f,.4f,Bronze);
            Label(paper,"이번 주 최고",0,.065f,.5f,.23f,29,InfoMuted);
            Label(paper,"직전 피해",.5f,.065f,.5f,.23f,29,InfoMuted);
            Label(paper,record.week == Week ? $"{record.best:N0}" : "—",0,.29f,.5f,.34f,47,RoyalBlue);
            Label(paper,record.runs > 0 ? $"{record.last:N0}" : "—",.5f,.29f,.5f,.34f,47,InfoInk);
            Label(paper,"이 기기의 기록 · 월요일 0시 갱신 (한국 시간)",.02f,.69f,.96f,.22f,26,InfoMuted);
            long power = CombatPowerCalculator.CalculatePartyPowerV1(UserManager.Instance?.GetPlayers(), RealmProgression.RaidSkillSlots);
            Label(root,$"전투력    {NumberNotation.Format(power)}",.05f,.594f,.9f,.064f,35,ActionGold,TextAlignmentOptions.Left);
            Label(root,$"왕국군    {string.Join("  /  ",names)}",.05f,.661f,.90f,.052f,29,Parchment,TextAlignmentOptions.Left);
            Label(root,$"마탑 1~{RealmProgression.RaidSkillSlots}칸    " + (skills.Count == 0 ? "장착 스킬 없음" : string.Join("  /  ",skills)),.05f,.718f,.90f,.052f,29,Parchment,TextAlignmentOptions.Left);
            Label(root,"제한 시간 60초 · 왕국군이 전멸하면 전투가 끝납니다.",.05f,.787f,.90f,.052f,26,NavMuted,TextAlignmentOptions.Left);
            ButtonAt(root,"편성 변경",.04f,.866f,.34f,.098f,()=>Change(panel));
            ButtonAt(root,"측정 시작",.4f,.866f,.56f,.098f,()=>Enter(panel),true);
        }

        private static void Change(RealmPanel panel)
        {
            panel.Close();
            if (RealmProgression.Modern) Show();
            else UIManager.Instance.PushPanel(UIPanelId.KingdomArmy, clearBefore:true, isTabPanel:true);
        }

        internal static void Enter(RealmPanel panel, RealmPresetDTO preset = null)
        {
            var stage = StageManager.Instance;
            var ui = UIManager.Instance;
            bool Ready() => stage != null && stage.CanPauseForRealm && !RealmProgression.IsBusy &&
                GameManager.Instance?.Reincarnation?.IsBusy != true;
            if (!Unlocked || !Ready()) { ui.ShowToast("메인 전투 중에 도전해 주세요."); return; }
            long account = LocalProgression.AccountGeneration;
            var gate = Box(ui.LayerOverlays,"RaidPending",0,0,1,1,DimHeavy,true).gameObject.AddComponent<RealmPanel>();
            LocalProgression.AccountChanged += gate.Close;
            Label((RectTransform)gate.transform,"전장 준비 중",0,.4f,1,.2f,36,Parchment);
            ModalBackHandler.Bind(gate.gameObject,gate.Close);
            void Settled(bool ok)
            {
                if (gate == null || !gate.isActiveAndEnabled) return;
                gate.Close();
                if (account != LocalProgression.AccountGeneration || panel == null || !panel.isActiveAndEnabled) return;
                if (!ok || !Ready()) { ui.ShowToast("편성과 전투 정산을 확인한 뒤 다시 도전해 주세요."); return; }
                string week = Week;
                var names = preset == null ? Party() :
                    Array.ConvertAll(preset.Jobs, n => JobData.GetDisplayName(UserManager.JobName((ulong)n)));
                var host = Box(ui.LayerOverlays,"Raid",0,0,1,1,Color.clear,true).gameObject.AddComponent<RealmPanel>();
                LocalProgression.AccountChanged += host.Close;
                stage.PauseForRaid(true);
                host.Closed = () => { if (stage != null) stage.PauseForRaid(false); };
                try
                {
                    CrownRaidBattle battle = null;
                    battle = CrownRaidBattle.Create((RectTransform)host.transform,RaidLineup.Capture(preset),ui.Catalog,result =>
                    {
                        bool verified = preset == null || battle.Verified;
                        host.Close();
                        if (account != LocalProgression.AccountGeneration) return;
                        var record = History();
                        long? last = record.runs > 0 ? record.last : null;
                        long? previousBest = record.week == week && record.runs > 0 ? record.best : null;
                        record.best = Math.Max(previousBest ?? 0,result.Damage);
                        record.last = result.Damage;
                        record.week = week;
                        record.runs++;
                        bool saved = verified && LocalProgression.SetModule(Key,JsonUtility.ToJson(record));
                        Summary(result,names,last,saved,preset,verified,previousBest);
                    },host.Close,false);
                    battle.BindRun(preset == null ? null : RealmProgression.Current.RaidRunId, panel.Close);
                    ModalBackHandler.Bind(host.gameObject,battle.RequestExit);
                }
                catch (Exception e)
                {
                    host.Close();
                    Debug.LogException(e);
                    ui.ShowToast("왕국군이나 전장을 불러오지 못했습니다. 잠시 후 다시 시도해 주세요.");
                }
            }
            if (preset != null)
            {
                if (!RealmProgression.Begin(RealmProgression.StartRaid,-1,0,(r,_)=>Settled(r != null),
                    new RealmIntent { Preset = preset })) Settled(false);
            }
            else if (!stage.FlushPendingHunts(Settled)) Settled(false);
        }

        internal static RealmPanel Summary(CrownRaidResult result,string[] names,long? last,bool saved, RealmPresetDTO preset = null, bool verified = true, long? previousBest = null)
        {
            var panel = Open("잿빛 왕관  ·  전투 기록",.815f);
            var root = panel.Body;
            bool newBest = verified && saved && previousBest.HasValue && result.Damage > previousBest.Value;
            string headline = !verified ? "피해 기록 미확인" : !saved ? "기기 저장 실패" :
                newBest ? "이번 주 최고 기록!" : "총 피해";
            Label(root,headline,.04f,.094f,.92f,.045f,28,newBest ? ActionGold : Parchment);
            Label(root,$"{result.Damage:N0}",.04f,.137f,.92f,.083f,62,ActionGold);
            string change = "첫 기록";
            if (last.HasValue)
            {
                long diff = result.Damage-last.Value;
                change = diff == 0 ? "직전과 같은 기록" : $"직전보다 {Math.Abs(diff):N0} {(diff>0 ? "증가" : "감소")}";
                if (previousBest.HasValue)
                    change += newBest ? $"   ·   종전 최고 {previousBest.Value:N0}" : $"   ·   이번 주 최고 {previousBest.Value:N0}";
                else if (diff != 0 && last.Value > 0)
                    change += $"  ({100m*diff/last.Value:+0.0;-0.0;0}%)";
            }
            Label(root,!verified ? "서버에서 확인한 피해만 왕관의 파편에 반영됩니다." :
                saved ? change : "이 기기에 전투 기록을 저장하지 못했습니다.",.035f,.225f,.93f,.05f,30,Parchment);
            Label(root,$"{(result.Wiped ? "전멸" : "시간 종료")}   ·   {result.Elapsed:0.0}초   ·   DPS {result.Dps:N0}",.025f,.278f,.95f,.053f,29,NavMuted);
            var paper = Frame(root,"Breakdown",.037f,.35f,.926f,.405f,Bronze,InfoSurface);
            for (int i=0;i<4;i++)
            {
                long damage = i==3 ? result.TowerDamage : result.MemberDamage[i];
                string title = i==3 ? "마탑" : $"{i+1}  {names[i]}";
                string share = result.Damage > 0 ? $"{100m*damage/result.Damage:0.#}%" : "0%";
                string state = i == 3 ? $"피해 {share}" : result.DownAt[i]>=0 ? $"{result.DownAt[i]:0.0}초 전사" : $"생존  ·  피해 {share}";
                float y = .025f+i*.244f;
                Label(paper,title,.04f,y,.296f,.15f,30,InfoInk,TextAlignmentOptions.Left);
                Label(paper,state,.34f,y,.327f,.15f,26,InfoMuted);
                Label(paper,$"{damage:N0}",.675f,y,.285f,.15f,32,RoyalBlue,TextAlignmentOptions.Right);
                var bar = Box(paper,"Track",.04f,y+.15f,.92f,.033f,new Color32(203,185,154,255));
                Box(bar,"Share",0,0,Mathf.Clamp01((float)damage/Math.Max(1,result.Damage)),1,i==3?Bronze:RoyalBlue);
            }
            Label(root,$"회복 {result.Healing:N0}   ·   보호막 흡수 {result.Shielding:N0}",.03f,.762f,.94f,result.Wiped || preset != null ? .043f : .067f,30,Parchment);
            if (preset != null && verified)
                Label(root,RealmLoadoutPanel.CrownProgress(),.03f,.805f,.94f,.047f,26,ActionGold);
            else if (result.Wiped)
                Label(root,"체력을 강화하거나 회복의 성역을 장착해 보세요.",.03f,.805f,.94f,.047f,26,ActionGold);
            ButtonAt(root,"메인 복귀",.035f,.862f,.273f,.104f,()=>{
                panel.Close();
                var ui=UIManager.Instance;
                if (ui.HasActiveTabPanel && ui.ActiveTabPanelId==UIPanelId.Dungeon) ui.PopPanel();
            });
            ButtonAt(root,"편성 변경",.325f,.862f,.273f,.104f,()=>Change(panel));
            ButtonAt(root,"다시 측정",.615f,.862f,.35f,.104f,()=>Enter(panel,preset),true);
            return panel;
        }
    }
}
