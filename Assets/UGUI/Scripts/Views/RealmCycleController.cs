using System;
using KingdomIdle.Balance;
using KingdomIdle.KingdomArmy;
using Scripts.Core.Manager;
using TMPro;
using UnityEngine;
using static KingdomIdle.UGUI.RealmPanel;
using static KingdomIdle.UGUI.UguiTheme;

namespace KingdomIdle.UGUI
{
    // The server owns the cycle frontier. Never unlock from a speculative client wave.
    internal sealed class RealmCycleController : MonoBehaviour
    {
        private KingdomArmyManager _army;
        private long _account=-1;
        private int _cycle=-1, _milestone=-1;
        private bool _apply, _guideShown;
        private float _next;

        private void Update()
        {
            if (Time.unscaledTime<_next || !RealmProgression.Modern) return;
            _next=Time.unscaledTime+.4f;
            var stage=StageManager.Instance;
            var ui=UIManager.Instance;
            var state=LocalProgression.State;
            if (stage==null || ui==null || !stage.CanPauseForRealm || RealmProgression.IsBusy ||
                NetworkManager.Instance==null || !NetworkManager.Instance.IsGameDataReady) return;
            _army=KingdomArmyManager.Instance;
            if (_army==null || _army.IsChangingJob) return;
            bool login=_account!=LocalProgression.AccountGeneration;
            int reached=RealmProgression.Milestone(state);
            if (login || _cycle!=state.ReincarnationCount)
            {
                _account=LocalProgression.AccountGeneration;
                _cycle=state.ReincarnationCount;
                _milestone=reached;
                _guideShown=false;
                // Reconcile a milestone reached immediately before process termination.
                _apply=login && state.Realm.ReturnPreset>=0 && state.Realm.ReturnAppliedMilestone<reached;
            }
            if (_milestone<reached)
            {
                _milestone=reached;
                _apply=state.Realm.ReturnPreset>=0;
                MageTowerPopupController.RefreshIfOpen();
                ui.ShowToast(reached switch
                {
                    1=>"마탑 개방 · 스킬 2개를 장착할 수 있습니다.",
                    2=>"1차 전직 개방 · 왕국군에서 직업을 선택하세요.",
                    3=>"마탑 3칸 · 전투 유물 1칸 개방",
                    4=>"2차 전직 · 마탑 4칸 · 전투 유물 2칸 개방",
                    _=>"마탑 5칸 · 전투 유물 3칸 개방"
                });
            }
            if (state.PendingRealm!=null)
            {
                // Uncertain writes keep their original ID and exact payload across login.
                var pending=state.PendingRealm;
                if (pending.Kind>=RealmProgression.EquipRelics)
                {
                    _next=Time.unscaledTime+4f;
                    RealmProgression.Begin(pending.Kind,pending.Target,pending.Count,(r,_)=>{},pending);
                }
                return;
            }
            if (state.Realm.ReturnPreset<0 || state.Realm.ReturnAppliedMilestone>=reached) _apply=false;
            if (_apply)
            {
                _next=Time.unscaledTime+2f;
                int expected=reached;
                int preset=state.Realm.ReturnPreset;
                if (!RealmProgression.ValidPreset(state.Realm.ReturnPresets[preset],false))
                {
                    _apply=false;
                    ui.ShowToast($"귀환 프리셋 {preset+1}번에 사용할 수 없는 마탑 스킬이 있습니다.");
                    return;
                }
                if (!RealmProgression.Begin(RealmProgression.SelectReturn,preset,0,(r,error)=>
                {
                    if (this==null) return;
                    if (r==null) { _next=Time.unscaledTime+6f; return; }
                    _apply=expected<RealmProgression.Milestone(LocalProgression.State);
                    MageTowerPopupController.RefreshIfOpen();
                })) _next=Time.unscaledTime+.75f;
                return;
            }
            if (_cycle==0 || _guideShown || state.Realm.PresetGuideSeen || ui.BlocksQuestBattleTime ||
                ReincarnationPopupController.IsOpen) return;
            _guideShown=true;
            Guide();
        }

        internal static void Guide()
        {
            var guide=Open("귀환 프리셋",.71f,false);
            var root=guide.Body;
            Label(root,"다음 환생을 위해 편성을 저장하세요",.04f,.1f,.92f,.075f,39,ActionGold);
            Label(root,"자동 적용을 켜면 아래 스테이지에 도착할 때마다\n저장한 전직과 무기, 유물, 마탑 스킬을 적용합니다.",.04f,.18f,.92f,.113f,31,Parchment);
            Label(root,"이미 해금한 직업만 쓰며 고대주화와 경험의 서는 쓰지 않습니다.",.035f,.294f,.93f,.053f,26,NavMuted);
            var chart=Frame(root,"Steps",.054f,.37f,.892f,.376f,Bronze,InfoSurface);
            string[] rows={"마탑 스킬 2칸","1차 전직","마탑 3칸  ·  전투 유물 1칸","2차 전직  ·  마탑 4칸  ·  전투 유물 2칸","마탑 5칸  ·  전투 유물 3칸"};
            int reached=RealmProgression.Milestone(LocalProgression.State);
            for(int i=0;i<rows.Length;i++)
            {
                float y=.2f*i;
                if(i>0) Box(chart,"Rule",.2f,y,.78f,.004f,new Color32(192,166,124,255));
                var stage=Box(chart,"Stage",0,y,.185f,.2f,i<reached ? RoyalBlue : RusticSurface);
                Label(stage,$"{i+1}-5",0,0,1,1,34,i<reached ? Parchment : ActionGold);
                Label(chart,rows[i],.215f,y,.77f,.2f,31,InfoInk,TextAlignmentOptions.Left);
            }
            Label(root,"뽑기 > 유물 > 귀환 프리셋에서 변경할 수 있습니다.",.04f,.763f,.92f,.075f,28,NavMuted);
            bool confirming=false;
            void Confirm(bool open)
            {
                if(confirming) return;
                confirming=true;
                if (!RealmProgression.Begin(RealmProgression.Guide,0,0,(r,e)=>
                {
                    confirming=false;
                    if(guide==null) return;
                    guide.Close();
                    if(r==null) UIManager.Instance.ShowToast(e);
                    else if(open) RealmLoadoutPanel.Show(false);
                }))
                {
                    confirming=false;
                    guide.Close();
                    if(open) RealmLoadoutPanel.Show(false);
                }
            }
            guide.Back=()=>Confirm(false);
            ButtonAt(root,"나중에",.054f,.854f,.329f,.116f,guide.Back);
            ButtonAt(root,"프리셋 설정",.4f,.854f,.546f,.116f,()=>Confirm(true),true);
        }
    }
}
