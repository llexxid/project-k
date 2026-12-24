#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KingdomIdle.Balance;
using Newtonsoft.Json;
using UnityEngine;

namespace KingdomIdle.Combat
{
    public static class CombatAcceptance
    {
        // Synchronous selection regression on isolated QA actors; no attack or damage is executed.
        public static object RunTargetSelection(Player player, Scripts.Monster.Monster target,
            Scripts.Monster.Monster blocker, IReadOnlyList<JobData> jobs)
        {
            if (!Application.isPlaying || !(LocalProgression.AccountKey?.StartsWith("balance-qa-", StringComparison.Ordinal) ?? false))
                throw new InvalidOperationException("Target selection acceptance requires an isolated QA account in PlayMode.");
            var checks = new List<string>(); var failed = new List<string>();
            void Check(bool ok, string name) { checks.Add(name); if (!ok) failed.Add(name); }
            var monsters = CombatMotion.Monsters.ToArray();
            var actors = new Component[] { player, target, blocker };
            var positions = actors.Select(x => x.transform.position).ToArray();
            var scale = player.transform.localScale;
            var system = player.skillSystem;
            var oldTarget = player.CurrentTarget;
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var attackLock = typeof(Player).GetField("_attackAnimEndTime", flags);
            var generation = typeof(Scripts.Monster.Monster).GetField("_allocGen", flags);
            float oldLock = (float)attackLock.GetValue(player);
            int oldGeneration = target.AllocGen;
            bool blockerEnabled = blocker.enabled;
            void Place(Component actor, Vector2 feet)
            { Vector2 delta = feet - CombatMotion.Ground(actor); actor.transform.position += new Vector3(delta.x, delta.y, 0); }
            PlayerDetection Arrange(float facing, Vector2 far, Vector2 near)
            {
                player.ResetTarget(player.CurrentTarget);
                attackLock.SetValue(player, 0f);
                var s = scale; s.x = Mathf.Abs(s.x) * facing; player.transform.localScale = s;
                Place(player, Vector2.zero); Place(target, far); Place(blocker, near);
                CombatMotion.Monsters.Clear(); CombatMotion.Monsters.Add(target);
                var detection = new PlayerDetection(player); detection.Detect();
                CombatMotion.Monsters.Add(blocker);
                return detection;
            }
            try
            {
                player.skillSystem = new SkillSystem(player);
                foreach (var job in jobs)
                {
                    player.skillSystem.Setup(job);
                    bool melee = !player.skillSystem.IsRanged;
                    foreach (float facing in new[] { -1f, 1f })
                    {
                        var detection = Arrange(facing, new Vector2(4 * facing, 0), new Vector2(.7f * facing, 0));
                        detection.Detect();
                        Check(ReferenceEquals(player.CurrentTarget, melee ? blocker : target), job.jobName + " forward blocker " + facing);
                        detection.Detect();
                        Check(ReferenceEquals(player.CurrentTarget, melee ? blocker : target), job.jobName + " target remains stable " + facing);
                        detection = Arrange(facing, new Vector2(4 * facing, 0), new Vector2(.3f * facing, 0));
                        detection.Detect();
                        Check(ReferenceEquals(player.CurrentTarget, melee ? blocker : target), job.jobName + " close blocker can be approached " + facing);
                        detection = Arrange(facing, new Vector2(.8f * facing, 0), new Vector2(.6f * facing, 0));
                        detection.Detect();
                        Check(ReferenceEquals(player.CurrentTarget, target), job.jobName + " attackable target retained " + facing);
                        foreach (var near in new[] { new Vector2(-.7f * facing, 0), new Vector2(.7f * facing, .3f), new Vector2(4.5f * facing, 0) })
                        {
                            detection = Arrange(facing, new Vector2(4 * facing, 0), near); detection.Detect();
                            Check(ReferenceEquals(player.CurrentTarget, target), job.jobName + " reject rear, other lane or distant enemy " + near);
                        }
                        detection = Arrange(facing, new Vector2(4 * facing, 0), new Vector2(.7f * facing, 0));
                        attackLock.SetValue(player, Time.time + 1); detection.Detect();
                        Check(ReferenceEquals(player.CurrentTarget, target), job.jobName + " committed attack retains target " + facing);
                    }
                }
                player.skillSystem.Setup(jobs.First(x => JobData.IsAvailable(x.jobName) && x.basicSkill != null &&
                    !x.basicSkill.actions.Any(a => a.delivery == Delivery.Projectile)));
                var cached = Arrange(1, new Vector2(4, 0), new Vector2(.7f, 0));
                blocker.enabled = false; CombatMotion.Monsters.Add(blocker); cached.Detect();
                Check(ReferenceEquals(player.CurrentTarget, target), "Disabled candidate is rejected");
                blocker.enabled = blockerEnabled;
                cached = Arrange(1, new Vector2(.8f, 0), new Vector2(.6f, 0));
                generation.SetValue(target, oldGeneration + 1); cached.Detect();
                Check(ReferenceEquals(player.CurrentTarget, blocker), "Reallocated target invalidates the cached acquisition");
                generation.SetValue(target, oldGeneration);
                cached = Arrange(1, new Vector2(4, 0), new Vector2(.7f, 0)); cached.Detect();
                player.ResetTarget(blocker); CombatMotion.Monsters.Remove(blocker); cached.Detect();
                Check(ReferenceEquals(player.CurrentTarget, target), "Removed selected enemy permits reacquisition");
                player.SetTarget(blocker);
                player.ResetTarget(target);
                Check(ReferenceEquals(player.CurrentTarget, blocker) && player.TargetGeneration == blocker.AllocGen,
                    "Late death of previous target preserves current acquisition");
            }
            finally
            {
                generation.SetValue(target, oldGeneration); blocker.enabled = blockerEnabled;
                player.ResetTarget(player.CurrentTarget); if (oldTarget != null) player.SetTarget(oldTarget);
                player.skillSystem = system; attackLock.SetValue(player, oldLock);
                for (int i = 0; i < actors.Length; i++) actors[i].transform.position = positions[i];
                player.transform.localScale = scale;
                CombatMotion.Monsters.Clear(); CombatMotion.Monsters.AddRange(monsters);
            }
            return new { passed = failed.Count == 0, count = checks.Count, checks, failed };
        }

        public static IEnumerator RunLayeredControl(Action<object> completed)
        {
            var checks = new List<string>(); var failed = new List<string>();
            void Check(bool ok, string name) { checks.Add(name); if (!ok) failed.Add(name); }
            var monster = CombatMotion.Monsters.Where(m => m != null && !m.Combatant.Health.IsDead)
                .OrderByDescending(m => m.Combatant.Stats.Final.MaxHP).First();
            monster.gameObject.SetActive(false); monster.gameObject.SetActive(true);
            monster.AdvanceCombat();
            var effects = monster.Combatant.Effects;
            effects.Apply(StatusEffectDefinition.Slow(EffectSource.MageTower, 4, 1, 1200000, .25m), new EffectContext(0, strength: .25m));
            effects.Apply(StatusEffectDefinition.Stun(EffectSource.MageTower, 5, 1, 350000), new EffectContext(0));
            effects.Apply(StatusEffectDefinition.Slow(EffectSource.MageTower, 9, 1, 700000, .1m), new EffectContext(0, strength: .1m));
            Check((effects.State & CombatState.Stun) != 0 && effects.Find(StatusType.Slow)?.Strength == .25m &&
                  Mathf.Approximately(monster.Combatant.Stats.Final.MoveSpeed, monster.Combatant.Stats.Profile.MoveSpeed * .75f), "Stun and strongest slow coexist");
            Check(monster.MonAction == Scripts.Core.eMonsterAction.Idle, "Stun cancels the visible attack pose");
            yield return new WaitForSeconds(.45f);
            Check((effects.State & CombatState.Stun) == 0 && effects.Find(StatusType.Slow)?.Strength == .25m &&
                  Mathf.Approximately(monster.Combatant.Stats.Final.MoveSpeed, monster.Combatant.Stats.Profile.MoveSpeed * .75f), "Original poison survives stun expiry");
            yield return new WaitForSeconds(.85f);
            Check((effects.State & (CombatState.Slow | CombatState.Stun)) == 0 && monster.Combatant.Stats.Final.MoveSpeed == monster.Combatant.Stats.Profile.MoveSpeed, "Control expires without a permanent movement penalty");
            monster.AdvanceCombat();
            effects.Apply(StatusEffectDefinition.Slow(EffectSource.MageTower, 9, 1, 250000, .4m), new EffectContext(0, strength: .4m));
            effects.Apply(StatusEffectDefinition.Slow(EffectSource.MageTower, 4, 1, 800000, .2m), new EffectContext(0, strength: .2m));
            Check(Mathf.Approximately(monster.Combatant.Stats.Final.MoveSpeed, monster.Combatant.Stats.Profile.MoveSpeed * .6f), "Weaker slow cannot overwrite stronger slow");
            yield return new WaitForSeconds(.35f);
            Check(Mathf.Approximately(monster.Combatant.Stats.Final.MoveSpeed, monster.Combatant.Stats.Profile.MoveSpeed * .8f), "Longer weaker slow resumes after stronger expiry");
            monster.gameObject.SetActive(false); monster.gameObject.SetActive(true);
            Check(monster.Combatant.Stats.Final.MoveSpeed == monster.Combatant.Stats.Profile.MoveSpeed &&
                (effects.State & (CombatState.Slow | CombatState.Stun)) == 0, "Pool release clears every control clock");
            var lightning = KingdomIdle.MageTower.MageTowerManager.Instance.GetSkillById(0);
            var prefab = lightning.ActionsFor(false)[0].prefab;
            var first = PooledSpellVfx.Spawn(prefab, Vector3.zero, .5f); int generation = first.SpawnGen;
            first.Release(); var second = PooledSpellVfx.Spawn(prefab, Vector3.zero, .5f);
            first.Release(generation);
            Check(second.gameObject.activeSelf && second.SpawnGen != generation, "Old cast cannot release a reused visual");
            second.Release();
            Check(lightning.ActionsFor(true)[0].radius == 2.1f, "Thunder radius is a catalog value independent of display width");
            completed(new { passed = failed.Count == 0, count = checks.Count, checks, failed });
        }
        // Only called by the isolated QA player. Restart the stage after this destructive fixture.
        public static IEnumerator RunLiveControl(Action<object> completed)
        {
            var checks=new List<string>();
            void Check(bool ok,string name) { if(!ok)throw new InvalidOperationException(name);checks.Add(name); }
            var players=CombatMotion.Players.Where(p=>p!=null && !p.Combatant.Health.IsDead).OrderBy(p=>p.PlayerIndex).ToArray();
            var monster=CombatMotion.Monsters.First(m=>m!=null && !m.Combatant.Health.IsDead);
            var knight=players[0];var other=players[1];var mage=players[2];
            monster.gameObject.SetActive(false);monster.gameObject.SetActive(true);
            var effects = monster.Combatant.Effects;
            var damaged = typeof(Combatant).GetField(nameof(Combatant.Damaged), BindingFlags.Instance | BindingFlags.NonPublic);
            int Subscriptions(Player owner) => ((Delegate)damaged.GetValue(owner.Combatant))?.GetInvocationList()
                .Count(callback => ReferenceEquals(callback.Target, monster)) ?? 0;

            // 같은 슬롯·생명 세대로 교체해도 이전 기사의 도발은 새 객체에 귀속되지 않는다.
            Check(monster.TryTaunt(knight, CombatCoreAcceptance.Taunt), "Taunt before slot replacement");
            int index = CombatMotion.Players.IndexOf(knight);
            int originalSlot = other.PlayerIndex, originalLife = other.LifeGeneration;
            var slot = typeof(Player).GetProperty(nameof(Player.PlayerIndex));
            var generation = typeof(Player).GetProperty(nameof(Player.LifeGeneration));
            CombatMotion.Players.RemoveAt(index);
            try
            {
                slot.SetValue(other, knight.PlayerIndex);
                generation.SetValue(other, knight.LifeGeneration);
                Check(!monster.HasTaunt && monster.AdvanceCombat() && effects.Find(StatusType.Taunt) == null &&
                    Subscriptions(knight) == 0 && !monster.TryTaunt(knight, CombatCoreAcceptance.Taunt), "T9 same-slot replacement cannot inherit taunt");
            }
            finally
            {
                slot.SetValue(other, originalSlot);
                generation.SetValue(other, originalLife);
                CombatMotion.Players.Insert(index, knight);
            }
            monster.AcquireTarget(other);
            Check(monster.TryTaunt(knight, CombatCoreAcceptance.Taunt) && monster.TauntOwner==knight && ReferenceEquals(monster.Target,knight),
                "First living taunt owner replaces the previous target immediately");
            Check(effects.Remove(effects.Find(StatusType.Taunt).InstanceId) && Subscriptions(knight) == 0,
                "T9 removal unsubscribes the owner");
            long firstId = 0, nestedId = 0;
            void Reapply()
            {
                var active = effects.Find(StatusType.Taunt);
                if (firstId != 0 || active == null) return;
                firstId = active.InstanceId;
                if (effects.Remove(firstId) && monster.TryTaunt(knight, CombatCoreAcceptance.Taunt))
                    nestedId = effects.Find(StatusType.Taunt).InstanceId;
            }
            effects.Changed += Reapply;
            try
            {
                Check(!monster.TryTaunt(knight, CombatCoreAcceptance.Taunt) && nestedId > firstId && effects.Find(StatusType.Taunt)?.InstanceId == nestedId &&
                    Subscriptions(knight) == 1 && monster.TauntOwner == knight && ReferenceEquals(monster.Target, knight),
                    "T9 nested taunt keeps the new ID, target and one subscription");
            }
            finally { effects.Changed -= Reapply; }
            Check(!monster.TryTaunt(other, CombatCoreAcceptance.Taunt) && monster.TauntOwner==knight,"Second taunt cannot overwrite owner");
            monster.Attack(other);
            Check(ReferenceEquals(monster.Target,knight),"Ordinary retarget cannot override taunt");
            knight.TakeDamage(new ActiveSkill.DamageProxy(ulong.MaxValue,other));
            Check(knight.Combatant.Health.IsDead && !monster.HasTaunt && !ReferenceEquals(monster.Target,knight) &&
                effects.Find(StatusType.Taunt)==null && Subscriptions(knight)==0,"Owner death immediately releases taunt and target");
            monster.AcquireTarget();
            Check(monster.Target is Player next && !next.Combatant.Health.IsDead,"Normal targeting resumes after taunt");
            knight.Revive();
            Check(!monster.HasTaunt,"Revived instance cannot reclaim old taunt");
            Check(monster.TryTaunt(other, CombatCoreAcceptance.Taunt),"New taunt accepted after former owner died");
            monster.gameObject.SetActive(false);monster.gameObject.SetActive(true);
            Check(!monster.HasTaunt && monster.Target==null && effects.Find(StatusType.Taunt)==null && Subscriptions(other)==0,
                "Pool disable clears taunt and target");
            knight.Combatant.Tick(CombatMotion.NowUs);
            knight.Combatant.Effects.Apply(CombatCoreAcceptance.Shield(100, 5000000), new EffectContext(knight.PlayerIndex, knight.LifeGeneration));
            float hp=knight.Combatant.Health.Ratio;
            knight.TakeDamage(new ActiveSkill.DamageProxy(40,other));
            Check(knight.Combatant.Health.ShieldHP==60 && Mathf.Approximately(hp,knight.Combatant.Health.Ratio),"Shield absorbs damage before health");
            mage.transform.position=Vector3.zero;monster.transform.position=new Vector3(.6f,0,0);
            var job = KingdomIdle.KingdomArmy.KingdomArmyManager.Instance.JobDB.GetJob("Elite_Mage");
            var source = job.skills.Single(s => s != null && s.SkillId == 1021);
            var pulse = new PlayerSkillCast(mage, source, false);
            Check(pulse.CanExecute(), "EnergyPulse detects a living target in range before casting");
            try
            {
                pulse.Execute();
                yield return new WaitForSeconds(source.actions[0].delay + .01f);
                pulse.Tick();
            }
            finally { pulse.ReleaseResources(); }
            bool stunned = (monster.Combatant.Effects.State & CombatState.Stun) != 0;
            Check(monster.IsBalanceBoss ? !stunned : stunned,
                monster.IsBalanceBoss ? "Boss immune to EnergyPulse stun" : "Ordinary enemy stunned by EnergyPulse");
            var start = monster.transform.position;
            yield return new WaitForSeconds(.3f);
            Check(monster.IsBalanceBoss || monster.transform.position.x > start.x + .65f,"Pulse visibly displaces ordinary enemies");
            completed(new{passed=checks.Count,checks,boss=monster.IsBalanceBoss});
        }

        public static object RunHealth()
        {
            if (CombatMotion.Players.Count == 0)
                throw new InvalidOperationException("RunHealth requires at least one active player.");
            var rows = new List<object>();
            foreach (var player in CombatMotion.Players.ToArray())
            {
                player.Revive();
                var unit = player.Combatant;
                long maximum = unit.Stats.Final.MaxHP;
                long half = maximum / 2;
                player.TakeDamage(new ActiveSkill.DamageProxy((ulong)(maximum - half), null));
                if (unit.Health.CurrentHP != half)
                    throw new InvalidOperationException("Initial HP loss diverged for " + player.playerStatus.JobName);
                player.TakeDamage(new ActiveSkill.DamageProxy(1, null));
                if (unit.Health.CurrentHP != half - 1 || player.Combatant.Stats.Final.MaxHP != maximum ||
                    Mathf.Abs(unit.Health.Ratio - (float)unit.Health.CurrentHP / maximum) > .0001f)
                    throw new InvalidOperationException("Live HP and displayed HP diverged for " + player.playerStatus.JobName);
                player.Heal(long.MaxValue);
                if (unit.Health.CurrentHP != maximum) throw new InvalidOperationException("Healing exceeded maximum HP");
                rows.Add(new { job = player.playerStatus.JobName, maximum, passed = true });
                player.Revive();
            }
            return new { passed = true, rows };
        }

        public static object Run()
        {
#if UNITY_EDITOR
            using var registry = new MageTower.MageSkillAcceptance.RegistryScope();
#endif
            using var session = LocalProgression.BeginTestSession();
            var checks = new List<string>();
            void Check(bool ok,string name) { if(!ok)throw new InvalidOperationException(name);checks.Add(name); }
            Check(!CombatMotion.InFront(Vector2.zero,new Vector2(.2f,1.2f),1,1),"Vertical enemy is outside melee lane");
            Check(!CombatMotion.InFront(Vector2.zero,new Vector2(-.5f,0),1,1),"Back-facing melee rejected");
            Check(!CombatMotion.InFront(Vector2.zero,new Vector2(.3f,0),1,1),"Overlapping bodies must reposition before attacking");
            Check(CombatMotion.InFront(Vector2.zero,new Vector2(.8f,.1f),1,1),"Aligned forward melee accepted");
            Check(CombatMotion.InFront(Vector2.zero,new Vector2(.8f,.19f),1,1,CombatMotion.MeleeImpactLane),"Committed swing tolerates tiny separation drift");
            Check(!CombatMotion.InFront(Vector2.zero,new Vector2(.8f,.5f),1,1,CombatMotion.MeleeImpactLane),"Impact tolerance still rejects a different combat lane");
            var flank=CombatMotion.Approach(new Vector2(2.4f,2),new Vector2(2.48f,0),1,0);
            Check(flank.x<2.48f && Mathf.Abs(flank.y)<CombatMotion.MeleeLane,"Border target has accessible flank");

            string account="combat-acceptance-"+Guid.NewGuid().ToString("N");
            LocalProgression.OpenTestAccount(account);
            var daily = QuestCatalog.Instance.Get(20003);
            Check(daily != null && daily.Category == eQuestCategory.Daily &&
                daily.ObjectiveType == eQuestObjectiveType.BattleTime && daily.TargetId == 0,
                "Daily battle-time fixture uses the live catalog");
            long now = LocalProgression.UtcNow;
            Check(LocalProgression.Execute("seed",s=>{
                s.Wallet[eCurrency.Gold]=100;s.Equipment.Add(new EquipmentSave{Id="copy-test"});
                s.MainClears.Add(0x20001000B);
                s.MageSkills[0]=new MageSave();s.UnlockedJobs[0]=new HashSet<string>{"Spearman"};
                s.CompletedQuests.Add(QuestCatalog.Instance.Definitions.First().QuestId);
                // 서버 집계로 이관된 이전 로컬 저장 형태를 격리 계정에서만 재현한다.
                QuestEconomy.Before(s, now);
                QuestEconomy.Count(s, daily.ObjectiveType, daily.TargetId, daily.RequiredCount);
                QuestEconomy.After(s, now);
                return true;
            }),"Durable isolated fixture");
            var saved = LocalProgression.State;
            var state = saved.DeepClone();
            Check(saved.MainBattle == null && saved.PendingMainCompletion == null &&
                state.MainBattle == null && state.PendingMainCompletion == null,
                "Absent main battle and completion stay null");
            Check(JsonConvert.SerializeObject(saved) == JsonConvert.SerializeObject(state),
                "Empty battle snapshot preserves every serialized field");

            // 저장된 계정과 분리한 대조군에서 선택 필드까지 모두 채워 참조 공유를 검사한다.
            string run = Guid.NewGuid().ToString("N");
            state.MainBattle = new MainBattleSave { RunId = run, Stage = state.MainStage, AcceptedKills = { [1] = 1 } };
            state.PendingMainCompletion = new MainWaveCompletionSave
            {
                RunId = run, RequestId = Guid.NewGuid().ToString("N"), Stage = state.MainStage, TotalKills = { [1] = 2 }
            };
            var copy = state.DeepClone();
            string pendingKey=QuestEconomy.Key(daily,state);
            Check(JsonConvert.SerializeObject(state)==JsonConvert.SerializeObject(copy),"Deep clone preserves every serialized field");
            Check(typeof(ProgressionState).GetFields()
                .Where(f=>!f.FieldType.IsValueType && f.FieldType!=typeof(string))
                .All(f=>f.GetValue(state) is { } value
                    ? f.GetValue(copy) is { } clone && !ReferenceEquals(value,clone)
                    : f.GetValue(copy)==null), "Deep clone preserves absent fields and copies mutable values");
            copy.MainBattle.AcceptedKills.Clear();
            copy.PendingMainCompletion.TotalKills.Clear();
            Check(state.MainBattle.AcceptedKills[1] == 1 && state.PendingMainCompletion.TotalKills[1] == 2,
                "Battle and completion kill maps are independent copies");
            Check(QuestProgressEvaluator.Read(state, "D" + state.QuestDay, daily.ObjectiveType, daily.TargetId) == daily.RequiredCount &&
                state.PendingQuests.TryGetValue(pendingKey, out var pending) && pending.Rewards.Count > 0,
                "Daily battle-time counter produced a pending reward");
            long rewardAmount=state.PendingQuests[pendingKey].Rewards[0].Amount;
            copy.Equipment[0].Level=10;copy.MageSkills[0].Enhance=10;copy.UnlockedJobs[0].Add("Knight");copy.PendingQuests[pendingKey].Gold=5;
            copy.CompletedQuests.Clear();copy.PendingQuests[pendingKey].Rewards[0].Amount++;copy.PendingQuests[pendingKey].Rewards.Clear();
            Check(state.Equipment[0].Level==0 && state.MageSkills[0].Enhance==0 && !state.UnlockedJobs[0].Contains("Knight") && state.PendingQuests[pendingKey].Gold==0,"Nested draft mutations cannot leak");
            Check(state.CompletedQuests.Count>0 && state.PendingQuests[pendingKey].Rewards[0].Amount==rewardAmount,
                "Completed quests, pending reward lists and reward items are independent copies");
            // 실제 시전은 승인만 한다. 이전 버전의 미저장 집계만 격리 계정에 주입해 저장 순서를 검사한다.
            const BindingFlags fields = BindingFlags.Static | BindingFlags.NonPublic;
            var dirty = typeof(LocalProgression).GetField("_countersDirty", fields);
            var sequence = typeof(LocalProgression).GetField("_counterSequence", fields);
            var deadline = typeof(LocalProgression).GetField("_nextCounterSave", fields);
            var worker = typeof(LocalProgression).GetField("_counterSave", fields);
            string total = QuestProgressEvaluator.CounterKey("L", eQuestObjectiveType.SkillCast, 0);
            void LegacyCast(int id)
            {
                if (!LocalProgression.IsTestAccount) throw new InvalidOperationException("Requires an isolated QA account");
                var current = LocalProgression.State;
                long previous = (long)sequence.GetValue(null);
                bool wasDirty = (bool)dirty.GetValue(null);
                string counters = JsonConvert.SerializeObject(current.Counters);
                Check(LocalProgression.RecordSkillCast(id) && counters == JsonConvert.SerializeObject(current.Counters) &&
                    (long)sequence.GetValue(null) == previous && (bool)dirty.GetValue(null) == wasDirty,
                    $"Cast {id} is accepted without local aggregation");
                QuestEconomy.Count(current, eQuestObjectiveType.SkillCast, id, 1);
                sequence.SetValue(null, checked(previous + 1));
                dirty.SetValue(null, true);
            }
            void StartSave()
            {
                deadline.SetValue(null, 0f);
                LocalProgression.TickSkillCounters();
                Check(worker.GetValue(null) != null, "A real asynchronous counter save started");
            }

            LegacyCast(0); LegacyCast(1); LegacyCast(1);
            StartSave();
            LegacyCast(2);
            Check(LocalProgression.Execute("credit-during-autosave",s=>{LocalProgression.Credit(s,eCurrency.Gold,7);return true;}),"Economic transaction orders behind pending autosave");
            Check(LocalProgression.State.Counters[total]==4 && LocalProgression.Balance(eCurrency.Gold)==107,"In-flight save neither loses events nor overwrites currency");
            LocalProgression.FlushSkillCounters();LocalProgression.OpenTestAccount(account);
            Check(LocalProgression.State.Counters[total]==4 && LocalProgression.Balance(eCurrency.Gold)==107,"Counters and economic transaction survive reopen");
            Check(!LocalProgression.TestFailedWrite(s=>{LocalProgression.Credit(s,eCurrency.Gold,50);return true;}) && LocalProgression.Balance(eCurrency.Gold)==107,"Failed write never credits an economic draft");
            int notifications=0;
            Action onChanged=()=>notifications++;
            LocalProgression.Changed+=onChanged;
            try
            {
                LegacyCast(0);
                Check(notifications==0,"Skill collection does not publish before saving");
                StartSave();
                Check(!LocalProgression.Execute("rejected-after-autosave",_=>false) && notifications==1,
                    "Successful autosave still notifies when the following transaction is rejected");
                LegacyCast(0);
                Check(LocalProgression.FlushSkillCounters() && notifications==2,
                    "Explicit counter flush publishes its saved revision exactly once");
            }
            finally { LocalProgression.Changed-=onChanged; }
            LocalProgression.OpenTestAccount(account);
            Check(LocalProgression.State.Counters[total] == 6 && LocalProgression.Balance(eCurrency.Gold) == 107,
                "Rejected transaction and explicit flush preserve the six legacy casts and gold");
            return new {passed=checks.Count,checks};
        }
    }
}
#endif
