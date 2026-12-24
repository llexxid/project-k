#if LOBBY_DEVICE_QA && DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.IO;
using System.Linq;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using KingdomIdle.Gacha;
using KingdomIdle.MageTower;
using Newtonsoft.Json;
using Scripts.Core;
using Scripts.Core.Manager;
using UnityEngine;
namespace KingdomIdle.UGUI
{
    public sealed class BalanceDeviceProbe : MonoBehaviour
    {
        [Serializable] private class Command { public string id,action,preset; public int value, awaken, enhance, captureMs; public bool bloom; public long stage; public float x,y; }
        private string _directory;
        #if ENVIRONMENT_SIMULATION_QA
        private static string PlayAccount => EnvironmentSimulationBootstrap.AccountId;
#else
        private const string PlayAccount="device-play-20260914";
#endif
        private int _frames; private double _totalMs,_maxMs;private float _nextSample;
        private int _captureLease;
        private bool _capturePaused;
        private float _captureResumeAt;
        private float _peakShakeOffset;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
#if !NATURAL_PLAYER_QA
#if ENVIRONMENT_SIMULATION_QA
            EnvironmentSimulationBootstrap.EnsureIsolatedAccount();
#else
            LocalProgression.OpenTestAccount(PlayAccount);
#endif
            SeedNew();
#endif
            DontDestroyOnLoad(new GameObject("BalanceDeviceProbe",typeof(BalanceDeviceProbe)));
        }
        private static void SeedNew()
        {
            LocalProgression.Execute("qa-isolation",s=> {
                if(s.Modules.ContainsKey("imported"))return false;
                s.Modules["imported"]="QA isolated new profile";s.Modules["inventory-imported"]=s.Modules["mage-imported"]="1";
                for(int i=0;i<3;i++){s.Jobs[i]="Spearman";s.UnlockedJobs[i]=new System.Collections.Generic.HashSet<string>{"Spearman"};}
                return true;
            });
        }
        private IEnumerator Start()
        {
            using(var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using(var activity=player.GetStatic<AndroidJavaObject>("currentActivity"))
            using(var files=activity.Call<AndroidJavaObject>("getFilesDir"))_directory=files.Call<string>("getAbsolutePath");
            string path=Path.Combine(_directory,"balance-command.json");
            while(true)
            {
                if(File.Exists(path))
                {
                    Command c=null;
                    try
                    {
                        c=JsonConvert.DeserializeObject<Command>(File.ReadAllText(path));File.Delete(path);
#if NATURAL_PLAYER_QA
                        // Natural progression must never consume the fixture/cheat commands below.
                        if (c.action != "state" && c.action != "timescale")
                            throw new InvalidOperationException("Natural player QA allows observation and explicit time scaling only.");
#endif
#if ENVIRONMENT_SIMULATION_QA
                        EnvironmentSimulationBootstrap.RequireIsolation();
                        if (c.action != "state" && EnvironmentSimulationBootstrap.RequestInFlight)
                            throw new InvalidOperationException("Wait for the pending simulation preset request before another mutation.");
#endif
                        if (c.action != "state") ResumeCapture();
                        object output=null;
                        switch(c.action)
                        {
#if ENVIRONMENT_SIMULATION_QA
                            case "environment-preset":
                                EnvironmentSimulationBootstrap.SelectPreset(c.preset,
                                    result => Write(c.id, new { result, state = Snapshot() }),
                                    error => Write(c.id, new { error = error.ToString() }));
                                continue;
                            case "environment-pixels":output=EnvironmentSimulationBootstrap.InspectPixels();break;
                            case "environment-hit-flash":
                                output=EnvironmentSimulationBootstrap.HitFlash(c.preset);
                                _capturePaused=true;_captureResumeAt=Time.unscaledTime+15;break;
#endif
                            case "crowded-fixture":
                                LocalProgression.Execute("qa-crowded-inventory",s=>{
                                    s.Equipment.Clear(); s.PendingEquipment.Clear(); s.LegacyEquipment.Clear();
                                    s.AutoDismantleMask=0;s.EquipmentRarityFilter=-1;s.EquipmentUsableOnly=false;s.EquipmentSort=0;
                                    var pool=EquipmentManager.Instance.GetByRarity(eEquipmentRarity.Normal).Concat(EquipmentManager.Instance.GetByRarity(eEquipmentRarity.Rare)).Concat(EquipmentManager.Instance.GetByRarity(eEquipmentRarity.Epic)).ToList();
                                    for(int i=0;i<Math.Max(376,c.value);i++)
                                        if(!EquipmentManager.Grant(s,new EquipmentSave{Id="qa-crowded-"+i,Code=pool[i%pool.Count].itemCode},true))return false;
                                    s.Wallet[eCurrency.AncientCoin]=20000;
                                    s.Wallet[eCurrency.EquipmentStone]=100;
                                    s.MainClears.Add(0x20001000B);s.MainClears.Add(0x200020005);
                                    s.HealthLevel=136;s.AttackLevel=75;
                                    return true;
                                });
                                EquipmentManager.Instance.RestoreEquipment();StatEnhanceManager.Instance.ApplyToAllPlayers();
                                StageManager.Instance.BeginStage((eStage)0x20003000A);break;
                            case "mage-aim":
                                var before=LocalProgression.State.Revision;
                                bool aimed=MageTowerManager.Instance.CastSkillAt(c.value,new Vector3(c.x,c.y,0));
                                output=new{accepted=aimed,revisionBefore=before};break;
                            case "polish-acceptance":
                                StartCoroutine(KingdomIdle.Combat.CombatAcceptance.RunLayeredControl(result => Write(c.id, new { result, state = Snapshot() })));
                                continue;
                            case "presentation-acceptance":
                                StartCoroutine(KingdomIdle.Combat.CombatPresentationAcceptance.Run(result=>Write(c.id,new{result,state=Snapshot()})));
                                continue;
                            case "status-fixture":
                                var statusTarget=CombatMotion.Monsters.First(CombatMotion.IsValidMonster);
                                var set=CombatSet.Capture();
                                if(c.value==3)
                                {
                                    var knight=UserManager.Instance.GetPlayers()[0];
                                    int life=knight.LifeGeneration;
                                    statusTarget.TryTaunt(knight, CombatCoreAcceptance.Taunt);
                                    if(Scripts.Monster.Monster.AdvanceTarget(knight,life) && set.IsCurrent)
                                        knight.Combatant.Effects.Apply(CombatCoreAcceptance.Shield(1000000,4_000_000),new EffectContext(knight.PlayerIndex,life));
                                }
                                else if(c.value is 0 or 1 or 2)
                                {
                                    var target=new MonsterTarget(statusTarget);
                                    if(!statusTarget.AdvanceCombat() || !target.Alive || !set.IsCurrent) break;
                                    var effects=statusTarget.Combatant.Effects;
                                    if(c.value==0)
                                        effects.Apply(StatusEffectDefinition.Stun(EffectSource.MageTower,5,1,4_000_000),new EffectContext(0));
                                    else
                                    {
                                        var (skill,strength,style)=c.value==1 ? (4,.25m,SlowVisualKind.Venom) : (9,.20m,SlowVisualKind.Void);
                                        effects.Apply(StatusEffectDefinition.Slow(EffectSource.MageTower,skill,1,4_000_000,strength),
                                            new EffectContext(0,strength:strength,style:(int)style));
                                    }
                                }
                                if(c.captureMs>0)StartCoroutine(FreezeAfter(c.captureMs/1000f));
                                break;
                            case "combat-acceptance":
                                float combatPrevious=Time.timeScale;Time.timeScale=0;
                                try{output=KingdomIdle.Combat.CombatAcceptance.Run();}finally{LocalProgression.OpenTestAccount(PlayAccount);EquipmentManager.Instance?.RestoreEquipment();MageTowerManager.Instance?.NotifyCommitted();StatEnhanceManager.Instance?.ApplyToAllPlayers();Time.timeScale=combatPrevious;}
                                break;
                            case "combat-hp":
                                foreach(var p in UserManager.Instance.GetPlayers()) if(p.PlayerIndex==c.value)
                                    p.TakeDamage(new ActiveSkill.DamageProxy((ulong)Math.Max(0,BalanceMath.Floor(p.Combatant.Stats.Final.MaxHP*(decimal)(p.Combatant.Health.Ratio-.4f))),p));
                                break;
                            case "health-audit":
                                output=KingdomIdle.Combat.CombatAcceptance.RunHealth();break;
                            case "boss-solo":
                                foreach(var p in UserManager.Instance.GetPlayers())
                                    if(p.PlayerIndex!=c.value)p.gameObject.SetActive(false);
                                KingdomIdle.Combat.CombatDiagnostics.Events.Clear();break;
                            case "combat-control":
                                StartCoroutine(KingdomIdle.Combat.CombatAcceptance.RunLiveControl(result=>Write(c.id,new{result,state=Snapshot()})));
                                continue;
                            case "combat-fixture":
                                MageTowerManager.Instance.SetAutoEnabled(false);
                                LocalProgression.Execute("qa-combat-fixture",s=>{
                                    s.AttackLevel=c.enhance;s.HealthLevel=136;
                                    s.Jobs[0]=c.value==1?"Elite_Knight":"Knight";s.Jobs[1]="Spearman";s.Jobs[2]=c.value==1?"Elite_Mage":"Mage";
                                    foreach(var pair in s.Jobs)
                                    {
                                        if(!s.UnlockedJobs.ContainsKey(pair.Key))s.UnlockedJobs[pair.Key]=new System.Collections.Generic.HashSet<string>();
                                        s.UnlockedJobs[pair.Key].Add(pair.Value);
                                    }
                                    foreach(var item in s.Equipment)item.Player=null;
                                    return true;
                                });
                                EquipmentManager.Instance.RestoreEquipment();StatEnhanceManager.Instance.ApplyToAllPlayers();
                                StageManager.Instance.BeginStage((eStage)c.stage);
                                KingdomIdle.Combat.CombatDiagnostics.Events.Clear();Time.timeScale=1;
                                break;
                            case "combat-reset":KingdomIdle.Combat.CombatDiagnostics.Events.Clear();_frames=0;_totalMs=_maxMs=0;break;
                            case "mage-acceptance":
                                float magePrevious=Time.timeScale;Time.timeScale=0;
                                try{output=MageSkillAcceptance.Run();}finally{LocalProgression.OpenTestAccount(PlayAccount);EquipmentManager.Instance?.RestoreEquipment();MageTowerManager.Instance?.NotifyCommitted();StatEnhanceManager.Instance?.ApplyToAllPlayers();Time.timeScale=magePrevious;}
                                break;
                            case "mage-fixture":
                                MageTowerManager.Instance.SetAutoEnabled(false);
                                LocalProgression.Execute("qa-mage-fixture",s=>{
                                    s.AttackLevel=0;s.HealthLevel=136;
                                    s.Wallet[eCurrency.AncientCoin]=10000;s.Wallet[eCurrency.ArcaneKnowledge]=10000;
                                    s.MageSkills.Clear();
                                    for(int id=0;id<MageSkillRules.IdCapacity;id++)if(MageSkillRules.IsAvailable(id))s.MageSkills[id]=new MageSave{Enhance=c.enhance,Awaken=c.awaken,Fragments=55,BloomEnabled=c.bloom && c.awaken==10};
                                    for(int slot=0;slot<5;slot++)s.MageSlots[slot]=-1;
                                    return true;
                                });
                                MageTowerManager.Instance.NotifyCommitted();StatEnhanceManager.Instance.ApplyToAllPlayers();
                                break;
                            case "mage-list":MageTowerPopupController.Show();break;
                            case "mage-detail":MageTowerDetailPopupController.Show(c.value);break;
                            case "mage-configure":
                                LocalProgression.Execute("qa-mage-configure",s=>{s.MageSkills[c.value]=new MageSave{Enhance=c.enhance,Awaken=c.awaken,Fragments=55,BloomEnabled=c.bloom && c.awaken==10};return true;});
                                MageTowerManager.Instance.NotifyCommitted();break;
                            case "mage-cast":
                                MageSkillDiagnostics.Events.Clear();
                                _peakShakeOffset=0;
                                MageTowerManager.Instance.SetAutoEnabled(false);
                                for(int slot=0;slot<5;slot++)MageTowerManager.Instance.Unequip(slot);
                                MageTowerManager.Instance.Equip(0,c.value);
                                bool accepted=MageTowerManager.Instance.CastSkill(0);
                                if(accepted && c.captureMs>0)StartCoroutine(FreezeAfter(c.captureMs/1000f));
                                output=new{accepted};break;
                            case "mage-bloom":output=new{accepted=MageTowerManager.Instance.SetBloomEnabled(c.value,c.bloom),cooldown=MageTowerManager.Instance.GetCooldownRatio(0)};break;
                            case "mage-auto":MageTowerManager.Instance.SetAutoEnabled(c.value==1);break;
                            case "mage-equip":output=new{accepted=MageTowerManager.Instance.Equip(c.awaken,c.value)};break;
                            case "mage-slot-cast":
                                bool slotAccepted=MageTowerManager.Instance.CastSkill(c.value);
                                if(slotAccepted && c.captureMs>0)StartCoroutine(FreezeAfter(c.captureMs/1000f));
                                output=new{accepted=slotAccepted};break;
                            case "timescale":Time.timeScale=Mathf.Clamp(c.value/100f,0f,1f);_capturePaused=Time.timeScale<1;_captureResumeAt=Time.unscaledTime+15;break;
                            case "mage-close":MageTowerDetailPopupController.Hide();MageTowerPopupController.Hide();break;
                            case "equipment-acceptance":
                                float equipmentPrevious=Time.timeScale;Time.timeScale=0;
                                try{output=EquipmentEconomyAcceptance.Run();}finally{LocalProgression.OpenTestAccount(PlayAccount);EquipmentManager.Instance?.RestoreEquipment();StatEnhanceManager.Instance?.ApplyToAllPlayers();Time.timeScale=equipmentPrevious;}
                                break;
                            case "acceptance":
                                float previous=Time.timeScale;Time.timeScale=0;
                                try{output=BalanceAcceptance.Run();}finally{LocalProgression.OpenTestAccount(PlayAccount);EquipmentManager.Instance?.RestoreEquipment();MageTowerManager.Instance?.NotifyCommitted();StatEnhanceManager.Instance?.ApplyToAllPlayers();Time.timeScale=previous;}
                                break;
                            case "pause":Time.timeScale=c.value==1?0:1;_capturePaused=Time.timeScale<1;_captureResumeAt=Time.unscaledTime+15;break;
                            case "enhance":StatEnhanceManager.Instance.TryEnhance(c.value==1?StatEnhanceManager.EnhanceType.Attack:StatEnhanceManager.EnhanceType.MaxHP,1);break;
                            case "claim":QuestManager.Instance.ClaimQuestReward(c.value);break;
                            case "midgame":
                                LocalProgression.Execute("qa-midgame-fixture",s=>{
                                    s.AttackLevel=s.HealthLevel=30;s.AccountLevel=10;s.Experience=0;
                                    s.Wallet[eCurrency.Gold]=200000;s.Wallet[eCurrency.AncientCoin]=1000;s.Wallet[eCurrency.ArcaneKnowledge]=1000;s.Wallet[eCurrency.ClassFragment]=500;s.Wallet[eCurrency.Ruby]=500;
                                    for(int stage=1;stage<=2;stage++)for(int wave=1;wave<=11;wave++)s.MainClears.Add(0x200000000L|((long)stage<<16)| (uint)wave);
                                    s.HighestMainClear=0x20002000B;s.CycleBossStage=2;
                                    s.Jobs[0]="Knight";s.Jobs[1]="Spearman";s.Jobs[2]="Mage";
                                    foreach(var pair in s.Jobs)s.UnlockedJobs[pair.Key].Add(pair.Value);
                                    for(int id=0;id<3;id++){s.MageSkills[id]=new MageSave{Enhance=3,Fragments=3};s.MageSlots[id]=id;}
                                    return true;
                                });
                                StageManager.Instance.BeginStage((eStage)0x20002000A);break;
                            case "dungeon-fixture":
                                LocalProgression.Execute("qa-dungeon-access", s => {
                                    s.GoldTickets = s.RubyTickets = 2;
                                    s.GoldDungeonClear = s.RubyDungeonClear = 4;
                                    return true;
                                });
                                break;
                            case "dungeon":output=new {accepted=StageManager.Instance.TryEnterDungeon((eStage)c.stage)};break;
                            case "return":StageManager.Instance.ReturnToMainStage();break;
                            case "stage-acceptance":output=StageProgressionAcceptance.Run();break;
                            case "stage-clear":output=new{accepted=StageManager.Instance.TestClearStage()};break;
                            case "stage-defeat":StageManager.Instance.DefeatWave();break;
                            case "boss-auto":StageManager.Instance.SetBossAutoChallenge(c.value==1);break;
                            case "ruby":
                            {
                                bool requested = RubyProgression.Enhance(c.value==1);
                                output = new { requested, pending = RubyProgression.IsBusy || RubyProgression.HasPendingRequest, status = RubyProgression.Status };
                                break;
                            }
                            case "gacha":
                                var table=GachaManager.Instance.GetAllTables().First(t=>t.gachaType==(c.value==1?eGachaType.Skill:eGachaType.Equipment));
                                GachaManager.Instance.TryPull(table,10,r=>output=new{count=r.Count,items=r.Select(x=>new{x.nameKor,x.amount,x.rewardType}).ToArray()},e=>throw new Exception(e));break;
                            case "stage":StageManager.Instance.BeginStage((eStage)c.stage);break;
                            case "measure":_frames=0;_totalMs=_maxMs=0;break;
                        }
                        Write(c.id,new{result=output,state=Snapshot()});
                    }
                    catch(Exception ex){Write(c?.id??"error",new{error=ex.ToString()});}
                }
                yield return new WaitForSecondsRealtime(.25f);
            }
        }
        private IEnumerator FreezeAfter(float seconds)
        {
            int lease=++_captureLease;
            float end=Time.time+seconds;
            while(Time.time<end && lease==_captureLease)yield return null;
            if(lease!=_captureLease)yield break;
            Time.timeScale=0;_capturePaused=true;_captureResumeAt=Time.unscaledTime+8;
        }
        private void ResumeCapture() { _captureLease++;if(_capturePaused)Time.timeScale=1;_capturePaused=false; }
        private void OnApplicationPause(bool paused) { if(!paused)ResumeCapture(); }
        private void Update()
        {
            if(_capturePaused && Time.unscaledTime>=_captureResumeAt)ResumeCapture();
            double ms=Time.unscaledDeltaTime*1000d;_frames++;_totalMs+=ms;_maxMs=Math.Max(_maxMs,ms);
            var shaker=Camera.main?.GetComponent<CameraShaker>();
            if(shaker!=null)_peakShakeOffset=Mathf.Max(_peakShakeOffset,shaker.DiagnosticOffset.magnitude);
            if(_directory!=null && Time.unscaledTime>=_nextSample){_nextSample=Time.unscaledTime+10;Write("live",Snapshot());}
        }
        private object Snapshot()
        {
            var s=LocalProgression.State;var stage=StageManager.Instance;var players=UserManager.Instance?.GetPlayers();
            var background=FindFirstObjectByType<StageBackgroundController>();
            var aimGraphic=FindFirstObjectByType<MagicAimGraphic>();
            var aimSize=aimGraphic==null?Vector2.zero:((RectTransform)aimGraphic.transform).rect.size;
            return new {s.BalanceVersion,s.Revision,stage=stage==null?0:(long)stage.CurrentStage,runState=stage?.CurrentRunState.ToString(),s.MainStage,s.Kills,s.AccountLevel,s.Experience,s.Wallet,
                returnRemaining=stage?.ReturnCountdownRemaining,returnDuration=stage?.ReturnCountdownDuration,bossAuto=stage?.BossAutoChallenge,
                s.AttackLevel,s.HealthLevel,s.RubyGoldLevel,s.RubyExpLevel,s.ReincarnationLevel,s.GoldTickets,s.RubyTickets,s.GoldDungeonClear,s.RubyDungeonClear,
                s.OfflineKpm,s.OfflineStage,equipment=s.Equipment.Count,pending=s.PendingEquipment.Count,reserve=s.LegacyEquipment.Sum(x=>(long)x.Count),pity=s.EquipmentPity,claims=s.Claims.ToArray(),
                manualAuto=MageTowerManager.Instance?.IsAutoEnabled(),
                equipmentCards=FindObjectsByType<EquipCellView>(FindObjectsSortMode.None).Count(x=>x.isActiveAndEnabled),
                aim=aimGraphic==null?null:new{valid=aimGraphic.valid,size=new[]{aimSize.x,aimSize.y}},
                party=players?.Select(p=>new{p.PlayerIndex,id=p.GetInstanceID(),active=p.isActiveAndEnabled,dead=p.Combatant.Health.IsDead,job=p.playerStatus.JobName,atk=p.Combatant.Stats.Final.Attack,hp=p.Combatant.Health.CurrentHP,maxHP=p.Combatant.Stats.Final.MaxHP,ratio=p.Combatant.Health.Ratio,position=new[]{p.transform.position.x,p.transform.position.y,p.transform.position.z},feet=new[]{p.VfxFootPosition.x,p.VfxFootPosition.y},action=p.CurrentAction.ToString(),target=p.CurrentTarget?.gameobj?.name}).ToArray(),
                cp=CombatPowerCalculator.CalculatePartyPowerV1(players),mage=s.MageSkills,slot=s.MageSlots,
                mageEvents=MageSkillDiagnostics.Events.ToArray(),
                peakShakeOffset=_peakShakeOffset,screenShake=GamePresentationSettings.ScreenShake,
                combatEvents=KingdomIdle.Combat.CombatDiagnostics.Events.ToArray(),
                combatParty=players?.Select(p=>new{p.PlayerIndex,p.Combatant.Health.ShieldHP,p.BasicAttackSerial,p.LifeGeneration,facing=p.transform.localScale.x,sprite=p.GetComponent<SpriteRenderer>()?.sprite?.name,retreat=p.playerOrder?._move?.IsRetreating}).ToArray(),
                mageCooldown=Enumerable.Range(0,5).Select(i=>new{slot=i,casting=MageTowerManager.Instance?.IsCasting(i),ratio=MageTowerManager.Instance?.GetCooldownRatio(i)}).ToArray(),
                crowdControl=CombatMotion.Monsters.Where(CombatMotion.IsValidMonster).Select(x=>
                {
                    var effects=x.Combatant.Effects;
                    var current=effects.Find(StatusType.Stun) ?? effects.Find(StatusType.Slow);
                    return current==null ? null : new { target=x.name, active=true, kind=current.Status.ToString(),
                        remaining=Math.Max(0L,current.ExpiresUs-CombatMotion.NowUs)/1000000f };
                }).Where(x=>x!=null).ToArray(),
                mageVisuals=FindObjectsByType<KingdomIdle.Combat.PooledSpellVfx>(FindObjectsSortMode.None).Where(x=>x.isActiveAndEnabled).Select(x=>new{x.name,generation=x.SpawnGen,position=new[]{x.transform.position.x,x.transform.position.y},renderers=x.GetComponentsInChildren<SpriteRenderer>().Select(r=>new{r.name,sprite=r.sprite?.name,alpha=r.color.a,size=new[]{r.bounds.size.x,r.bounds.size.y},localPosition=new[]{r.transform.localPosition.x,r.transform.localPosition.y},layer=r.sortingLayerName,order=r.sortingOrder}).ToArray()}).ToArray(),
                statusVisuals=FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None).Where(r=>r.enabled&&r.name.StartsWith("Status_")).Select(r=>new{r.name,sprite=r.sprite?.name,position=new[]{r.transform.position.x,r.transform.position.y},layer=r.sortingLayerName,order=r.sortingOrder}).ToArray(),
                time=Time.time,timeScale=Time.timeScale,
                monsters=FindObjectsByType<Scripts.Monster.Monster>(FindObjectsSortMode.None).Where(m=>m.isActiveAndEnabled && !m.Combatant.Health.IsDead).Select(m=>new{type=m.Type.ToString(),m.BalanceReward,m.IsBalanceBoss,m.FacingDir,tauntOwner=m.TauntOwner?.PlayerIndex,position=new[]{m.transform.position.x,m.transform.position.y,m.transform.position.z},hp=m.Combatant.Health.Ratio,action=m.MonAction.ToString(),colliders=m.GetComponentsInChildren<Collider2D>().Select(c=>c.enabled).ToArray()}).ToArray(),
                visualBounds=FindObjectsByType<Scripts.Monster.Monster>(FindObjectsSortMode.None).Where(m=>m.isActiveAndEnabled && !m.Combatant.Health.IsDead).Select(m=>{
                    var renderer=m.GetComponentInChildren<SpriteRenderer>();var camera=Camera.main;
                    var min=renderer!=null && camera!=null?camera.WorldToViewportPoint(renderer.bounds.min):Vector3.zero;
                    var max=renderer!=null && camera!=null?camera.WorldToViewportPoint(renderer.bounds.max):Vector3.zero;
                    return new {type=m.Type.ToString(),min=new[]{min.x,min.y},max=new[]{max.x,max.y}};}).ToArray(),
                memory=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong(),meanFrameMs=_frames>0?_totalMs/_frames:0,maxFrameMs=_maxMs,frameCount=_frames,
                environment=StageEnvironmentDiagnostics.Capture(background),
#if ENVIRONMENT_SIMULATION_QA
                simulation=EnvironmentSimulationBootstrap.Evidence(),
#endif
                catalogHash=StageCatalogRules.Database.CatalogHash,
                lastError=LocalProgression.LastError};
        }
        private void Write(string id,object data)=>File.WriteAllText(Path.Combine(_directory,"balance-"+id+".json"),JsonConvert.SerializeObject(data,Formatting.Indented));
    }
}
#elif COMBAT_DEVICE_QA && UNITY_ANDROID && !UNITY_EDITOR && !DEVELOPMENT_BUILD && !LOBBY_DEVICE_QA && !ENVIRONMENT_SIMULATION_QA
using System;
using KingdomIdle.Combat;
using Scripts.Core.Manager;
using Scripts.Monster;
using Unity.Profiling;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    // 일반 로그인과 관측을 분리한다. 프레임의 합계만 logcat으로 남긴다.
    public sealed class BalanceDeviceProbe : MonoBehaviour
    {
        private readonly float[] _times = new float[480];
        private readonly (Monster monster, int life)[] _seen = new (Monster, int)[64];
        private int _next, _warmup = 3;
        private double _end;
        private bool _paused, _threadSupported, _frameSupported;
        private long _threadStart;
        private ProfilerRecorder _recorder;
        private Window _window;

        private struct Window
        {
            public int count, over33, over50, collections, battle, stopped;
            public int peak, peakPlayers, peakMonsters, peakFrame, full, effects, perActor;
            public int stun, slow, taunt, poison, shield, reused, reuseEffects, reuseState;
            public long bytes;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Observe()
        {
            var root = new GameObject(nameof(BalanceDeviceProbe));
            DontDestroyOnLoad(root);
            root.AddComponent<BalanceDeviceProbe>();
        }

        private void Awake()
        {
            _end = Time.realtimeSinceStartupAsDouble + 1800;
            try { _recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame"); }
            catch (Exception) { _recorder = default; }
            try
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                var control = new byte[16384];
                _threadSupported = GC.GetAllocatedBytesForCurrentThread() - before >= control.Length;
                GC.KeepAlive(control);
            }
            catch (Exception) { _threadSupported = false; }
        }

        private long FrameBytes()
        {
            try { return _recorder.Valid && _recorder.Count > 0 ? _recorder.LastValue : -1; }
            catch (Exception) { return -1; }
        }

        private void Begin()
        {
            _window = new Window { collections = GC.CollectionCount(0) };
            if (_threadSupported) _threadStart = GC.GetAllocatedBytesForCurrentThread();
        }

        private void LateUpdate()
        {
            if (_paused) return;
            if (Time.realtimeSinceStartupAsDouble >= _end)
            {
                Report("end");
                Destroy(gameObject);
                return;
            }
            if (_warmup > 0)
            {
                _frameSupported |= FrameBytes() >= 16384;
                if (--_warmup == 0) Begin();
                return;
            }

            ref var w = ref _window;
            float ms = Time.unscaledDeltaTime * 1000f;
            _times[w.count++] = ms;
            if (ms > 1000f / 30) w.over33++;
            if (ms > 50) w.over50++;
            if (_frameSupported)
            {
                long bytes = FrameBytes();
                if (bytes < 0) _frameSupported = false;
                else w.bytes += bytes;
            }

            if (Time.timeScale == 0) w.stopped++;
            else if (StageManager.Instance != null &&
                     StageManager.Instance.CurrentSession is { IsBattleRunning: true, HasPendingResult: false }) w.battle++;
            int players = 0, monsters = 0, effects = 0;
            foreach (var player in CombatMotion.Players)
            {
                if (player == null || !player.isActiveAndEnabled || player.Combatant.Health.IsDead) continue;
                players++;
                effects += Count(player.Combatant.Effects);
            }
            foreach (var enemy in CombatMotion.Monsters)
            {
                if (enemy == null || !enemy.isActiveAndEnabled || enemy.Combatant.Health.IsDead) continue;
                monsters++;
                effects += Count(enemy.Combatant.Effects);
                ObserveLife(enemy);
            }
            if (players + monsters > w.peak)
            {
                w.peak = players + monsters;
                w.peakPlayers = players;
                w.peakMonsters = monsters;
                w.peakFrame = Time.frameCount;
            }
            if (players == 3 && monsters == 6) w.full++;
            w.effects = Math.Max(w.effects, effects);
            if (w.count == _times.Length)
            {
                Report("sample");
                Begin();
            }
        }

        private int Count(StatusEffectController effects)
        {
            var state = effects.State;
            if ((state & CombatState.Stun) != 0) _window.stun++;
            if ((state & CombatState.Slow) != 0) _window.slow++;
            if ((state & CombatState.Taunt) != 0) _window.taunt++;
            if ((state & CombatState.Poison) != 0) _window.poison++;
            if ((state & CombatState.Shield) != 0) _window.shield++;
            int count = effects.ActiveEffects.Count;
            _window.perActor = Math.Max(_window.perActor, count);
            return count;
        }

        private void ObserveLife(Monster enemy)
        {
            // 재할당 뒤 처음 관측한 프레임이다. 그 사이 새로 걸린 효과도 포함된다.
            for (int i = 0; i < _seen.Length; i++)
            {
                ref var entry = ref _seen[i];
                if (!ReferenceEquals(entry.monster, enemy)) continue;
                if (entry.life == enemy.AllocGen) return;
                entry.life = enemy.AllocGen;
                _window.reused++;
                if (enemy.Combatant.Effects.ActiveEffects.Count != 0) _window.reuseEffects++;
                if (enemy.Combatant.Effects.State != CombatState.None) _window.reuseState++;
                return;
            }
            _seen[_next] = (enemy, enemy.AllocGen);
            _next = (_next + 1) % _seen.Length;
        }

        private void Report(string reason)
        {
            var w = _window;
            int n = w.count;
            if (n == 0)
            {
                Debug.Log($"[CombatQA] {reason} n=0");
                return;
            }
            long thread = _threadSupported ? GC.GetAllocatedBytesForCurrentThread() - _threadStart : -1;
            int collections = GC.CollectionCount(0) - w.collections;
            Array.Sort(_times, 0, n);
            float median = (_times[(n-1)/2] + _times[n/2]) * .5f;
            Debug.Log(FormattableString.Invariant($"[CombatQA] {reason} frame={Time.frameCount} n={n} battle={w.battle} stopped={w.stopped} median={median:F2} p95={_times[(95*n-1)/100]:F2} max={_times[n-1]:F2} over33={w.over33} over50={w.over50} players={w.peakPlayers} monsters={w.peakMonsters} peakFrame={w.peakFrame} full={w.full} fxMax={w.effects} actorMax={w.perActor} stun={w.stun} slow={w.slow} taunt={w.taunt} poison={w.poison} shield={w.shield} reused={w.reused} reuseFx={w.reuseEffects} reuseState={w.reuseState} gc={collections} frameBytes={(_frameSupported && w.bytes > 0 ? w.bytes : -1)} threadBytes={thread}"));
        }

        private void OnApplicationPause(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            if (paused) Report("pause");
            else
            {
                Debug.Log("[CombatQA] resume");
                if (_warmup == 0) Begin();
            }
        }

        private void OnDestroy()
        {
            if (_recorder.Valid) _recorder.Dispose();
        }
    }
}
#endif
