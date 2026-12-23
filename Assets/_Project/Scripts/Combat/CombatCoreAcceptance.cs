#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;


namespace KingdomIdle.Combat
{
    public static class CombatCoreAcceptance
    {
        // 경계값 검사용 정의다. 실제 전투는 배정된 상태 SO를 사용한다.
        public static StatusEffectDefinition Shield(long amount, long durationUs) =>
            new(EffectSource.JobSkill, 1020, 1, StatusType.Shield, EffectDisposition.Buff,
                EffectLifetime.Timed, durationUs, StackScope.ByStatusType, StackPolicy.Ignore, StatusEffectAction.Shield(amount));

        public static readonly StatusEffectDefinition Taunt = new(EffectSource.JobSkill, 1020, 2,
            StatusType.Taunt, EffectDisposition.Debuff, EffectLifetime.WhileSourceAlive, 0, StackScope.ByStatusType, StackPolicy.Ignore);

        internal static StatusEffectDefinition Passive(EffectSource sourceKind, int skillId, decimal attack, decimal health)
        {
            var operation = sourceKind switch
            {
                EffectSource.PartyAura => StatOperation.PercentAdd,
                EffectSource.Passive => StatOperation.Flat,
                _ => throw new ArgumentOutOfRangeException(nameof(sourceKind))
            };
            return new StatusEffectDefinition(sourceKind, skillId, 0, StatusType.None, EffectDisposition.Buff,
                EffectLifetime.WhileAssigned, 0, StackScope.PerSource, StackPolicy.Ignore,
                StatusEffectAction.Stat(CombatStat.Attack, operation, attack),
                StatusEffectAction.Stat(CombatStat.MaxHP, operation, health));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("Combat core: " + label);
        }

        private static void CheckHits()
        {
            var caster = new Combatant();
            caster.Initialize(new CombatStatInput { Attack = 150, MaxHP = 100, CriticalChance = 10, CriticalDamage = 150 });
            var rolls = new[] { 2m, 70m, 9m };
            int index = 0, hits = 0;
            var target = new Combatant(() => rolls[index++]);
            target.Initialize(new CombatStatInput { MaxHP = 1000 });
            target.Damaged += (result, died) => hits++;
            var attack = caster.CaptureAttack(1);
            caster.SetInput(new CombatStatInput { Attack = 100, MaxHP = 100 });
            target.SetInput(new CombatStatInput { MaxHP = 1000, Defense = 1000 });
            Check(target.ApplyHit(attack, out var first) && first.IsCritical && first.Damage == 113 &&
                target.ApplyHit(attack, out var second) && !second.IsCritical && second.Damage == 75 &&
                target.ApplyHit(attack, out var third) && third.IsCritical && third.Damage == 113 &&
                hits == 3 && index == 3 && target.Health.CurrentHP == 699, "D3 cast, defense and independent rolls");
            target.Initialize(new CombatStatInput { MaxHP = 100 });
            Check(target.ApplyHit(new AttackSnapshot(105, .5m, 100, 150), out var crit) &&
                crit.IsCritical && target.Health.CurrentHP == 21 && hits == 4, "D5 single hit");
            Check(!target.ApplyHit(new AttackSnapshot(30, 1, 10, 150, true), out var monster) &&
                !monster.IsCritical && !target.ApplyHit(attack, out var stale) && stale.Damage == 0 &&
                index == 3 && hits == 5, "D3 no roll for monster or dead target");
            Check(!caster.ApplyHit(attack, out var rolled) && caster.Health.IsDead &&
                rolled.Damage == (rolled.IsCritical ? 225UL : 150UL), "D3 default random provider");
        }

        private static void CheckHealth()
        {
            var actor = new Combatant();
            var health = actor.Health;
            int deaths = 0, hits = 0, changes = 0;
            actor.Damaged += (hit, died) =>
            {
                hits++;
                if (!died) return;
                Check(health.IsDead && health.CurrentHP == 0 && health.ShieldHP == 0 && health.ExtraHP == 0, "H1 death before notification");
                deaths++;
            };
            actor.StatsChanged += () => changes++;
            bool Hit(ulong amount) => actor.ApplyDamage(new DamageResult(amount, false));
            Check(!Hit(5) && hits == 0 && !health.IsDead, "H1 uninitialized");
            var input = new CombatStatInput { Attack = 30, MaxHP = 1000 };
            actor.Initialize(input);
            Check(Hit(400) && health.CurrentHP == 600 && health.Ratio == .6f, "H1 damage");
            changes = 0;
            actor.Effects.Apply(Passive(EffectSource.PartyAura, 0, 0, .2m), new EffectContext(1));
            actor.SetInput(input);
            actor.SetInput(input);
            Check(health.CurrentHP == 600 && actor.Stats.Final.MaxHP == 1200 && changes == 1, "H1 permanent");
            var invalid = new CombatStatInput { MaxHP = long.MaxValue, EquipmentHealth = 1 };
            bool rejected = false;
            try { actor.SetInput(invalid); }
            catch (OverflowException) { rejected = true; }
            Check(rejected && changes == 1 && health.CurrentHP == 600 && actor.Stats.Final.MaxHP == 1200, "H1 overflow");
            actor.Effects.Remove(actor.Effects.ActiveEffects[0].InstanceId);
            actor.SetInput(input);
            var bonus = Temporary(1000, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.PercentAdd, .2m));
            long id = actor.Effects.Apply(bonus, new EffectContext(0));
            Check(health.CurrentHP == 720, "H1 temporary");
            actor.Heal(180);
            actor.Effects.Remove(id);
            Check(health.CurrentHP == 750, "H1 temporary removal");
            actor.Effects.Apply(Shield(100, 1000000), new EffectContext(1));
            Check(Hit(40) && health.ShieldHP == 60 && health.CurrentHP == 750, "H1 full shield");
            actor.Effects.Apply(Shield(40, 1000000), new EffectContext(1));
            Check(health.ShieldHP == 60, "H1 shield retained");
            actor.Effects.Apply(Shield(100, 1000000), new EffectContext(1));
            Check(Hit(150) && health.ShieldHP == 0 && health.CurrentHP == 700, "H1 partial shield");
            Check(!Hit(ulong.MaxValue) && !Hit(1) && deaths == 1 && hits == 4, "H1 single death");
            actor.Heal(long.MaxValue);
            actor.SetInput(new CombatStatInput { MaxHP = 500 });
            Check(health.IsDead && health.CurrentHP == 0, "H1 dead stays dead");
            actor.Revive();
            Check(!health.IsDead && health.CurrentHP == 500, "H1 revive");
            actor.Initialize(new CombatStatInput { MaxHP = 100 }, 30);
            Check(Hit(20) && health.ExtraHP == 10 && health.CurrentHP == 100 && health.Ratio == 110f / 130f, "H1 extra");
            Check(Hit(25) && health.ExtraHP == 0 && health.CurrentHP == 85 && health.Ratio == 85f / 130f, "H1 extra consumed");
            actor.Damaged += (hit, died) => { if (died) actor.Initialize(input); };
            Check(!Hit(85) && !health.IsDead && health.CurrentHP == 1000 && deaths == 2, "H1 immediate reuse");
            actor.Initialize(new CombatStatInput { MaxHP = long.MaxValue });
            Check(Hit(1), "H1 large start");
            actor.Effects.Apply(Temporary(1000, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, -1)), new EffectContext(0));
            Check(health.CurrentHP == long.MaxValue - 2, "H1 large ratio");
            actor.Revive();
            Check(health.CurrentHP == long.MaxValue, "H1 revive clears temporary");
            actor.Effects.Apply(Shield(long.MaxValue, 1000000), new EffectContext(1));
            Check(!Hit(ulong.MaxValue) && deaths == 3, "H1 unsigned damage");
        }

        private static void CheckHealthEvents()
        {
            var actor = new Combatant();
            var input = new CombatStatInput { MaxHP = 100, IsMonster = true };
            int notices = 0, hits = 0;
            float ratio = 0;
            actor.HealthChanged += () => { notices++; ratio = actor.Health.Ratio; };
            actor.Damaged += (hit, died) => hits++;
            bool Hit(ulong amount) => actor.ApplyDamage(new DamageResult(amount, false));

            actor.Initialize(input);
            actor.Initialize(input);
            actor.Heal(50);
            actor.Effects.Apply(Shield(20, 1000000), new EffectContext(1));
            Check(Hit(20) && notices == 1 && ratio == 1f && hits == 1, "H1 shield only");
            Check(Hit(40) && notices == 2 && ratio == .6f, "H1 damage notice");
            actor.Heal(20);
            Check(notices == 3 && ratio == .8f, "H1 heal notice");
            input.MaxHP = 160;
            actor.SetInput(input);
            actor.SetInput(input);
            Check(notices == 4 && ratio == .5f, "H1 maximum notice");
            var modifiers = Temporary(1000, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, 40));
            actor.Effects.Apply(modifiers, new EffectContext(0));
            actor.Effects.Apply(modifiers, new EffectContext(0));
            Check(notices == 5 && actor.Health.CurrentHP == 100 && ratio == .5f, "H1 same ratio new health");
            actor.Revive();
            actor.Revive();
            Check(notices == 6 && ratio == 1f, "H1 revive notice");
            actor.Initialize(input, 30);
            Check(Hit(20) && notices == 8 && ratio == 170f / 190f, "H1 extra notice");
            actor.Initialize(input, 10);
            Check(notices == 9 && ratio == 1f, "H1 initial extra notice");
            Check(!Hit(170) && !Hit(1) && notices == 10 && hits == 4 && ratio == 0f, "H1 death notice");

            actor.Revive();
            bool reuse = true;
            actor.HealthChanged += () =>
            {
                if (!actor.Health.IsDead) return;
                if (reuse) actor.Initialize(input);
                else actor.Revive();
            };
            Check(!Hit(170) && notices == 13 && hits == 4 && ratio == 1f, "H1 reuse in health callback");
            reuse = false;
            Check(!Hit(160) && notices == 15 && hits == 4 && ratio == 1f, "H1 revive in health callback");
        }

        private static StatusEffectDefinition Temporary(long duration, params StatusEffectAction[] actions) =>
            new(EffectSource.JobSkill, 9, 1, StatusType.None, EffectDisposition.Neutral, EffectLifetime.Timed, duration,
                StackScope.BySkillEffect, StackPolicy.RefreshDuration, actions);

        private const long Second = 1_000_000;

        private static Combatant Actor(long hp = 100)
        {
            var actor = new Combatant();
            actor.Initialize(new CombatStatInput { Attack = 100, MaxHP = hp, MoveSpeed = 2 });
            return actor;
        }

        private static StatusEffectAction Damage(long amount, long interval = Second) =>
            StatusEffectAction.Damage(interval, new AttackSnapshot(amount, 1, 0, 150));

        private static StatusEffectDefinition Periodic(long duration, params StatusEffectAction[] actions) =>
            new(EffectSource.JobSkill, 2, 4, StatusType.Poison, EffectDisposition.Debuff, EffectLifetime.Timed, duration,
                StackScope.BySkillEffect, StackPolicy.Independent, actions);

        private static void CheckTime()
        {
            var dot = Temporary(5 * Second, Damage(1));
            var actor = Actor();
            actor.Effects.Apply(dot, new EffectContext(0));
            actor.Tick(5 * Second);
            Check(actor.Health.CurrentHP == 95 && actor.Effects.ActiveEffects.Count == 0, "E4 last tick");

            actor = Actor();
            actor.Effects.Apply(dot, new EffectContext(0));
            actor.Tick(800000);
            actor.Effects.Apply(Temporary(5 * Second, Damage(25)), new EffectContext(1));
            var first = actor.Effects.ActiveEffects[0];
            Check(first.ExpiresUs == 5800000 && first.SourceId == 0, "E4 refresh duration only");
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 99, "E4 original attack and time");
            actor.Tick(5800000);
            Check(actor.Health.CurrentHP == 95 && !first.Active, "E4 5.8s");

            foreach (long step in new[] { 300000L, 100000L, 17000L })
            {
                actor = Actor();
                actor.Effects.Apply(Periodic(300000, Damage(1, 100000)), new EffectContext(1));
                for (long t = 0; t < 300000; t += step) actor.Tick(t);
                actor.Tick(300000);
                actor.Tick(300000);
                actor.Tick(0);
                Check(actor.Health.CurrentHP == 97 && actor.Effects.ActiveEffects.Count == 0, "E4 split and pause");
            }
            actor = Actor();
            actor.Effects.Apply(Periodic(5 * Second, Damage(1, 100000)), new EffectContext(1));
            actor.Tick(350000);
            Check(actor.Health.CurrentHP == 97, "E4 partial");
            actor.Tick(400000);
            Check(actor.Health.CurrentHP == 96, "E4 retained remainder");
            actor.Tick(5 * Second);
            Check(actor.Health.CurrentHP == 50, "E4 no catch-up cap");

            actor = Actor();
            actor.ApplyDamage(new DamageResult(50, false));
            actor.Effects.Apply(Periodic(2 * Second, Damage(10), StatusEffectAction.Heal(2 * Second, 5)), new EffectContext(0));
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 40, "E4 separate periods");
            actor.Tick(2 * Second);
            Check(actor.Health.CurrentHP == 35 && actor.Effects.ActiveEffects.Count == 0, "E4 both final actions");

            foreach (bool reverse in new[] { false, true })
            {
                actor = Actor();
                actor.ApplyDamage(new DamageResult(70, false));
                var heal = Periodic(Second, StatusEffectAction.Heal(Second, 20));
                var hit = Periodic(Second, Damage(40));
                actor.Effects.Apply(reverse ? hit : heal, new EffectContext(0));
                actor.Effects.Apply(reverse ? heal : hit, new EffectContext(0));
                actor.Tick(Second);
                Check(actor.Health.CurrentHP == (reverse ? 0 : 10), "E4 same time registration order");
                foreach (long time in new[] { 990000L, Second })
                {
                    actor = Actor(75);
                    var defense = Temporary(Second, StatusEffectAction.Stat(CombatStat.Defense, StatOperation.Flat, 1000));
                    var damage = Periodic(Second, Damage(100, time));
                    actor.Effects.Apply(reverse ? defense : damage, new EffectContext(0));
                    actor.Effects.Apply(reverse ? damage : defense, new EffectContext(0));
                    actor.Tick(1100000);
                    Check(actor.Health.CurrentHP == (time == Second ? 0 : 25), "E5 defense expires first");
                }
            }

            actor = Actor();
            actor.Effects.Apply(Shield(100, 750000), new EffectContext(0));
            actor.Effects.Apply(Periodic(Second, Damage(10, 500000)), new EffectContext(1));
            actor.Tick(1100000);
            Check(actor.Health.CurrentHP == 90 && actor.Health.ShieldHP == 0, "E4 shield timeline");
            actor = Actor();
            actor.Effects.Apply(Shield(100, 2 * Second), new EffectContext(0));
            actor.Effects.Apply(Shield(20, Second), new EffectContext(0));
            actor.Effects.Apply(Periodic(Second, Damage(10)), new EffectContext(1));
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 90 && actor.Health.ShieldHP == 0, "E4 shield exclusive expiry");

            actor = Actor(1000);
            actor.ApplyDamage(new DamageResult(400, false));
            actor.Effects.Apply(Periodic(Second, Damage(100, 900000)), new EffectContext(0));
            actor.Tick(1100000);
            actor.SetInput(new CombatStatInput { MaxHP = 500 });
            Check(actor.Health.CurrentHP == 500, "H2 progress before equipment removal");
        }

        private static void CheckSuppression()
        {
            var weak = new StatusEffectDefinition(EffectSource.MageTower, 1, 2, StatusType.Poison,
                EffectDisposition.Debuff, EffectLifetime.Timed, 5 * Second, StackScope.ByStatusType, StackPolicy.Strongest,
                Damage(1), StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, 10));
            foreach (bool boundary in new[] { true, false })
            {
                var actor = Actor();
                actor.Effects.Apply(weak, new EffectContext(0, strength: 1));
                actor.Tick(1500000);
                var strong = new StatusEffectDefinition(EffectSource.JobSkill, 2, 3, StatusType.Poison,
                    EffectDisposition.Debuff, EffectLifetime.Timed, boundary ? 1500000 : 2000000, StackScope.ByStatusType, StackPolicy.Strongest,
                    Damage(10, 1500000));
                actor.Effects.Apply(strong, new EffectContext(0, strength: 2));
                Check(actor.Stats.Final.Attack == 100 && !actor.Effects.ActiveEffects[0].Active, "E6 entire suppression");
                if (boundary)
                {
                    actor.Tick(3000000);
                    Check(actor.Health.CurrentHP == 89 && actor.Stats.Final.Attack == 110, "E6 exclusive resume");
                }
                actor.Tick(5000000);
                Check(actor.Health.CurrentHP == 87 && actor.Effects.State == 0, "E6 original schedule");
            }
            var unit = Actor();
            int changes = 0;
            var effects = unit.Effects;
            effects.Changed += () => changes++;
            long Slow(int skill, decimal strength, long duration, int style) =>
                effects.Apply(SlowEffect(skill, duration, strength), new EffectContext(0, strength: strength, style: style));
            Slow(1, .25m, Second, 1);
            Slow(1, .25m, 3 * Second, 1);
            Check(changes == 1 && effects.ActiveEffects.Count == 1, "E2 renewal");
            long strongId = Slow(2, .4m, Second, 2);
            Check(strongId > 0 && Slow(2, .4m, Second, 3) == 0 && effects.ActiveEffects.Count == 2 &&
                effects.Find(StatusType.Slow).InstanceId == strongId && changes == 2, "E2 same skill retains style");
            effects.Apply(StatusEffectDefinition.Stun(EffectSource.MageTower, 1, 24, 2 * Second), new EffectContext(0));
            effects.Apply(StatusEffectDefinition.Stun(EffectSource.MageTower, 1, 24, Second), new EffectContext(0));
            Check(effects.Find(StatusType.Slow).Style == 2 && unit.Stats.Final.MoveSpeed == 1.2f, "E2 original style");
            unit.Tick(Second);
            Check(unit.Stats.Final.MoveSpeed == 1.5f && effects.Find(StatusType.Slow).Style == 1 &&
                effects.Restrictions == (ControlRestriction.Move | ControlRestriction.Attack | ControlRestriction.Skill), "E2 fallback");
            unit.Tick(3 * Second);
            Check(effects.Restrictions == 0 && effects.State == 0 && unit.Stats.Final.MoveSpeed == 2f, "E2 clear");
            Check(effects.Apply(Taunt, new EffectContext(1, 8)) > 0 &&
                effects.Apply(Taunt, new EffectContext(2, 4)) == 0 && effects.Find(StatusType.Taunt).SourceGeneration == 8,
                "E3 taunt owner");
            unit.ClearTemporary();
            Check(effects.State == 0 && effects.Apply(Taunt, new EffectContext(2, 4)) > 0, "E3 clear taunt");
        }

        private static void CheckBatch()
        {
            var actor = Actor(1000);
            var effects = actor.Effects;
            int stats = 0, hp = 0, sources = 0;
            actor.StatsChanged += () => stats++;
            actor.HealthChanged += () => hp++;
            effects.Changed += () => sources++;
            using (actor.BeginPermanentChange())
            {
                var input = actor.Stats.Input;
                input.MaxHP = 100;
                actor.SetInput(input);
                Check(actor.Stats.Input.MaxHP == 100 && actor.Stats.Final.MaxHP == 1000, "S2 staged input");
                using (actor.BeginPermanentChange())
                {
                    input.MaxHP = 1000;
                    actor.SetInput(input);
                    effects.Apply(Passive(EffectSource.PartyAura, 1, 0, .1m), new EffectContext(0));
                    effects.Apply(Passive(EffectSource.PartyAura, 1, 0, .1m), new EffectContext(1));
                    effects.Apply(Passive(EffectSource.PartyAura, 1, 0, .1m), new EffectContext(1));
                }
                Check(stats == 0 && hp == 0 && sources == 0, "S2 nested batch");
            }
            Check(stats == 1 && hp == 1 && sources == 1 && actor.Stats.Final.MaxHP == 1200 &&
                actor.Health.CurrentHP == 1000 && effects.ActiveEffects.Count == 2, "E1 grouped aura");
            actor.ApplyDamage(new DamageResult(1000, false));
            actor.Revive();
            Check(actor.Health.CurrentHP == 1200 && effects.ActiveEffects.Count == 2, "E1 assigned across death");
            effects.Apply(Temporary(Second, Damage(10), StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, 10)), new EffectContext(2));
            actor.Tick(500000);
            using (actor.BeginPermanentChange())
            {
                effects.Remove(effects.ActiveEffects[0].InstanceId);
                effects.Apply(Passive(EffectSource.PartyAura, 2, .05m, .05m), new EffectContext(0));
            }
            Check(actor.Stats.Profile.Attack == 105 && actor.Stats.Profile.MaxHP == 1150 &&
                actor.Stats.Final.Attack == 116 && actor.Health.CurrentHP == 1150, "E1 changed supplier");
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 1140 && actor.Stats.Final.Attack == 105, "E1 preserved temporary");
            stats = hp = sources = 0;
            bool invalid = false;
            try
            {
                using (actor.BeginPermanentChange())
                {
                    effects.Remove(effects.ActiveEffects[0].InstanceId);
                    effects.Apply(Passive(EffectSource.Passive, 1, 1, 0), new EffectContext(0));
                    actor.SetInput(new CombatStatInput { Attack = long.MaxValue, MaxHP = 50 });
                }
            }
            catch (OverflowException) { invalid = true; }
            Check(invalid && stats == 0 && hp == 0 && sources == 0 && effects.ActiveEffects.Count == 2 &&
                actor.Stats.Input.Attack == 100 && actor.Stats.Final.MaxHP == 1150 && actor.Health.CurrentHP == 1140, "S2 rollback");
            var a = effects.ActiveEffects[0];
            using (actor.BeginPermanentChange())
            {
                effects.Remove(a.InstanceId);
                effects.Apply(Passive(EffectSource.PartyAura, 1, 0, .1m), new EffectContext(2));
            }
            Check(stats == 0 && hp == 0 && sources == 1, "S2 source-only change");
        }

        private static StatusEffectDefinition Assigned(params StatusEffectAction[] actions) =>
            new(EffectSource.Passive, 1, 1, StatusType.Poison, EffectDisposition.Debuff, EffectLifetime.WhileAssigned, 0,
                StackScope.None, StackPolicy.None, actions);

        private static void CheckAssignedPeriods()
        {
            var actor = Actor(10);
            var effects = actor.Effects;
            var lethal = Assigned(Damage(10));
            long id = effects.Apply(lethal, new EffectContext(1));
            int hits = 0;
            actor.Damaged += (_, _) => hits++;
            actor.Tick(2 * Second);
            Check(actor.Health.IsDead && hits == 1 && effects.NowUs == 2 * Second &&
                effects.ActiveEffects.Count == 1 && effects.ActiveEffects[0].Active, "E4 assigned death");
            actor.Tick(5500000);
            actor.Revive();
            actor.Tick(5999999);
            Check(hits == 1 && actor.Health.CurrentHP == 10, "E4 dead periods consumed");
            actor.Tick(6 * Second);
            Check(hits == 1 && actor.Health.CurrentHP == 10, "T6 original cadence cancelled");
            actor.Tick(6500000);
            Check(hits == 2 && actor.Health.IsDead && effects.Remove(id), "T6 first tick after revival");
            actor.Revive();
            actor.Tick(8 * Second);
            Check(hits == 2 && effects.ActiveEffects.Count == 0, "E4 removed assigned period");

            var living = Actor();
            living.Effects.Apply(Assigned(Damage(1)), new EffectContext(1));
            living.Tick(5500000);
            Check(living.Health.CurrentHP == 95, "T6 living before redeployment");
            living.Revive();
            living.Tick(6 * Second);
            Check(living.Health.CurrentHP == 100, "T6 living redeployment");
            living.Tick(6500000);
            Check(living.Health.CurrentHP == 99, "T6 living first tick");

            var revived = Actor(10);
            revived.Effects.Apply(Assigned(Damage(10), Damage(1), StatusEffectAction.Heal(Second, 1)), new EffectContext(1));
            revived.Effects.Apply(Assigned(Damage(2), Damage(2, 1500000)), new EffectContext(2));
            revived.Effects.Apply(Periodic(Second, Damage(3)), new EffectContext(3));
            int deaths = 0;
            revived.Damaged += (_, died) =>
            {
                if (died && ++deaths == 1) revived.Revive();
            };
            revived.Tick(2500000);
            revived.Tick(3 * Second);
            Check(revived.Health.CurrentHP == 10 && deaths == 1 && revived.Effects.ActiveEffects.Count == 2 &&
                revived.Effects.ActiveEffects[0].Active && revived.Effects.ActiveEffects[1].Active, "E4 immediate revival");
            revived.Tick(3500000);
            Check(deaths == 2 && revived.Health.IsDead, "T6 immediate revival from processing end");

            var replacement = Actor(10);
            replacement.Effects.Apply(Assigned(Damage(10), Damage(2)), new EffectContext(1));
            replacement.Effects.Apply(lethal, new EffectContext(2));
            replacement.HealthChanged += () =>
            {
                if (!replacement.Health.IsDead) return;
                replacement.Initialize(new CombatStatInput { MaxHP = 20 });
                replacement.Effects.Apply(Assigned(Damage(3)), new EffectContext(3));
            };
            replacement.Tick(3 * Second);
            replacement.Tick(3999999);
            Check(replacement.Health.CurrentHP == 20 && replacement.Effects.ActiveEffects.Count == 1, "E4 replacement");
            replacement.Tick(4 * Second);
            Check(replacement.Health.CurrentHP == 17, "E4 new life cadence");

            var ordered = Actor(100);
            ordered.Effects.Apply(Assigned(Damage(10), StatusEffectAction.Heal(Second, 15)), new EffectContext(0));
            long remove = ordered.Effects.Apply(Assigned(Damage(50)), new EffectContext(1));
            ordered.Effects.Apply(Assigned(Damage(4)), new EffectContext(2));
            ordered.Damaged += (_, _) =>
            {
                if (ordered.Health.CurrentHP != 90) return;
                ordered.ClearTemporary();
                Check(ordered.Effects.Remove(remove), "E4 remove pending assigned action");
            };
            ordered.Tick(Second);
            Check(ordered.Health.CurrentHP == 96 && ordered.Effects.ActiveEffects.Count == 2,
                "E4 clear retains assigned ordering");
        }


        private static void CheckReentry()
        {
            var actor = Actor();
            var hit = Periodic(Second, Damage(10), Damage(10));
            var effects = actor.Effects;
            long id = effects.Apply(hit, new EffectContext(0));
            effects.Apply(Periodic(Second, Damage(20)), new EffectContext(1));
            int count = 0;
            actor.Damaged += (_, _) =>
            {
                actor.Tick(10 * Second);
                if (++count != 1) return;
                Check(effects.NowUs == Second && effects.Remove(id), "E4 reentrant time");
                effects.Apply(Periodic(Second, Damage(5)), new EffectContext(3));
            };
            actor.Tick(2 * Second);
            Check(actor.Health.CurrentHP == 65 && count == 3, "E4 remove, append, order");
            var other = Actor();
            other.Effects.Apply(hit, new EffectContext(0));
            other.Effects.Apply(hit, new EffectContext(1));
            other.Damaged += (_, _) => other.Initialize(new CombatStatInput { MaxHP = 200 });
            other.Tick(3 * Second);
            Check(other.Health.CurrentHP == 200 && other.Effects.ActiveEffects.Count == 0, "E4 pooled replacement");
        }

        private static void CheckRulesAndLifecycle()
        {
            var actor = Actor();
            var effects = actor.Effects;
            effects.SetRules(new(StackScope.None, StackPolicy.Ignore), default, default, default);
            var stun = new StatusEffectDefinition(EffectSource.JobSkill, 7, 12, StatusType.Stun,
                EffectDisposition.Debuff, EffectLifetime.Timed, Second, StackScope.PerSource, StackPolicy.Independent,
                StatusEffectAction.Restrict(ControlRestriction.Move | ControlRestriction.Attack | ControlRestriction.Skill));
            Check(effects.Apply(stun, new EffectContext(1)) > 0 &&
                effects.Restrictions == (ControlRestriction.Move | ControlRestriction.Attack | ControlRestriction.Skill),
                "T1 first stun");
            Check(effects.Apply(stun, new EffectContext(1)) == 0 && effects.Apply(stun, new EffectContext(2)) > 0 &&
                effects.ActiveEffects.Count == 2, "E2 local scope and common policy");
            actor = Actor();
            effects = actor.Effects;
            effects.SetRules(default, new(StackScope.ByStatusType, StackPolicy.None), default, default);
            var slow = new StatusEffectDefinition(EffectSource.MageTower, 8, 23, StatusType.Slow,
                EffectDisposition.Debuff, EffectLifetime.Timed, Second, StackScope.PerSource, StackPolicy.Ignore,
                StatusEffectAction.Stat(CombatStat.MoveSpeed, StatOperation.PercentMultiply, .6m));
            Check(effects.Apply(slow, new EffectContext(1, strength: .4m)) > 0 && actor.Stats.Final.MoveSpeed == 1.2f,
                "T1 first slow");
            Check(effects.Apply(slow, new EffectContext(2, strength: .4m)) == 0 && effects.ActiveEffects.Count == 1,
                "E2 common scope and local policy");
            bool invalid = false;
            try { effects.SetRules(new(StackScope.Group, StackPolicy.Ignore), default, default, default); }
            catch (ArgumentException) { invalid = true; }
            Check(invalid, "E2 invalid group");
            invalid = false;
            try { Damage(1, 0); }
            catch (ArgumentOutOfRangeException) { invalid = true; }
            Check(invalid, "E4 invalid interval");
            actor = Actor();
            effects = actor.Effects;
            int changes = 0;
            effects.Changed += () => changes++;
            effects.Apply(StatusEffectDefinition.Slow(EffectSource.JobSkill, 7, 1, 2 * Second, .5m), new EffectContext(0, strength: .5m, style: 1));
            effects.Apply(StatusEffectDefinition.Slow(EffectSource.JobSkill, 9, 1, Second, .1m), new EffectContext(1, strength: .1m, style: 2));
            actor.Tick(Second);
            Check(changes == 1 && effects.ActiveEffects.Count == 1, "E2 suppressed source silent");
            using (actor.BeginPermanentChange())
            {
                actor.Tick(3 * Second);
                Check(effects.NowUs == Second, "E4 tick waits for commit");
                actor.SetInput(new CombatStatInput { MaxHP = 150 });
                actor.Revive();
                Check(actor.Health.CurrentHP == 150, "H2 revived after permanent commit");
                using (actor.BeginPermanentChange())
                    actor.SetInput(new CombatStatInput { MaxHP = 140 });
            }
            Check(!actor.Changing && actor.Health.CurrentHP == 140, "H2 no stale dispose");
            using (actor.BeginPermanentChange())
            {
                actor.SetInput(new CombatStatInput { MaxHP = 200 });
                effects.Apply(Passive(EffectSource.PartyAura, 3, 0, .2m), new EffectContext(1));
                actor.ApplyDamage(new DamageResult(140, false));
                Check(actor.Health.IsDead && actor.Stats.Final.MaxHP == 240, "H2 death accepts confirmed changes");
                actor.Revive();
            }
            Check(!actor.Changing && actor.Health.CurrentHP == 240, "H2 revived new ceiling");
            using (actor.BeginPermanentChange())
            {
                actor.SetInput(new CombatStatInput { MaxHP = 500 });
                actor.Initialize(new CombatStatInput { MaxHP = 20 });
            }
            Check(!actor.Changing && actor.Health.CurrentHP == 20 && effects.ActiveEffects.Count == 0, "H2 initialization isolates new life");
            var a = Actor();
            int notifications = 0;
            a.StatsChanged += () => notifications++;
            a.Effects.Apply(Periodic(Second, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, 20)), new EffectContext(0));
            a.Effects.Apply(Periodic(Second, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, 40)), new EffectContext(1));
            a.Tick(Second);
            Check(notifications == 3 && a.Health.CurrentHP == 100, "H1 simultaneous expiry once");
            bool rejected = false;
            try
            {
                a.Effects.Apply(Temporary(Second, StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, long.MaxValue)), new EffectContext(0));
            }
            catch (OverflowException) { rejected = true; }
            Check(rejected && a.Effects.ActiveEffects.Count == 0 && a.Stats.Final.Attack == 100 &&
                a.Health.CurrentHP == 100 && notifications == 3, "S2 temporary overflow rollback");
        }

        private static StatusEffectDefinition SlowEffect(int skill, long duration, decimal strength) =>
            StatusEffectDefinition.Slow(EffectSource.MageTower, skill, 23, duration, strength);

        private static StatusEffectDefinition Candidate(int skill, long duration, params StatusEffectAction[] actions) =>
            new(EffectSource.JobSkill, skill, 4, StatusType.Poison, EffectDisposition.Debuff,
                duration == 0 ? EffectLifetime.WhileAssigned : EffectLifetime.Timed, duration,
                StackScope.ByStatusType, StackPolicy.Strongest, actions);

        private static void CheckScopes()
        {
            StatusEffectDefinition Rule(StackScope scope, StackPolicy policy = StackPolicy.Strongest,
                EffectSource source = EffectSource.JobSkill, int key = 4) =>
                new(source, 1, key, StatusType.Poison, EffectDisposition.Debuff, EffectLifetime.Timed,
                    Second, scope, policy, Damage(1));
            var actor = Actor();
            var effects = actor.Effects;
            var context = new EffectContext(1, strength: 1);
            var fallback = Rule(StackScope.None, StackPolicy.None);
            long id = effects.Apply(fallback, context);
            Check(id > 0 && effects.Apply(fallback, context) > id && effects.ActiveEffects.Count == 2 &&
                effects.ActiveEffects[0].Scope == StackScope.Group && effects.ActiveEffects[0].Policy == StackPolicy.Independent,
                "T1 default independent");
            foreach (var policy in new[] { StackPolicy.AddStack, StackPolicy.Replace, StackPolicy.ReplaceIfStronger, StackPolicy.Ignore })
            {
                bool invalid = false;
                try { effects.Apply(Rule(policy == StackPolicy.Ignore ? StackScope.Group : StackScope.ByStatusType, policy), context); }
                catch (ArgumentException) { invalid = true; }
                Check(invalid && effects.ActiveEffects.Count == 2, "T1 unsupported policy");
            }
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 98 && effects.ActiveEffects.Count == 0, "T1 independent schedules");

            foreach (var scope in new[] { StackScope.ByStatusType, StackScope.BySkillEffect, StackScope.PerSource })
            {
                effects = Actor().Effects;
                var first = Rule(scope);
                effects.Apply(first, context);
                Check(effects.Apply(first, new EffectContext(2, strength: 1)) > 0 &&
                    effects.ActiveEffects.Count == 2, "T1 distinct casters even within a shared competition scope");
                Check(effects.Apply(Rule(scope, source: EffectSource.MonsterSkill), context) > 0 &&
                    effects.Apply(Rule(scope, key: 5), context) > 0, "T1 skill origin and key");
                foreach (var item in effects.ActiveEffects)
                {
                    bool wins = item == effects.ActiveEffects[0] || scope == StackScope.PerSource ||
                        scope == StackScope.BySkillEffect && (item.SourceKind != EffectSource.JobSkill || item.EffectKey != 4);
                    Check(item.Active == wins, "T1 competition scope");
                }
            }
            foreach (bool reverse in new[] { false, true })
            {
                effects = Actor().Effects;
                var status = Rule(StackScope.ByStatusType);
                var skill = Rule(StackScope.BySkillEffect);
                effects.Apply(reverse ? status : skill, context);
                Check(effects.Apply(reverse ? skill : status, new EffectContext(1, strength: 2)) > 0 &&
                    effects.ActiveEffects.Count == 2 && effects.ActiveEffects[0].Active && effects.ActiveEffects[1].Active,
                    "T1 distinct scopes both orders");
            }
        }

        private static void CheckEqualStrength()
        {
            foreach (int seconds in new[] { 5, 2, 1 })
            {
                var actor = Actor(200);
                var effects = actor.Effects;
                long id = effects.Apply(Candidate(1, 3 * Second, Damage(10)), new EffectContext(1, 7, 1, 2));
                actor.Tick(Second);
                int notices = 0;
                effects.Changed += () => notices++;
                actor.StatsChanged += () => notices++;
                long result = effects.Apply(Candidate(1, seconds * Second, Damage(20)), new EffectContext(1, 7, 1, 2));
                var item = effects.Find(StatusType.Poison);
                long end = seconds == 5 ? 6 * Second : 3 * Second;
                Check(id > 0 && result == 0 && effects.ActiveEffects.Count == 1 && item.InstanceId == id &&
                    item.SourceId == 1 && item.SourceGeneration == 7 && item.Style == 2 && item.ExpiresUs == end &&
                    notices == 1, "T2a same strength updates actions without changing identity");
                actor.Tick(3 * Second);
                Check(actor.Health.CurrentHP == 150 && item.Active == (seconds == 5), "T2a latest damage");
                actor.Tick(end);
                Check(actor.Health.CurrentHP == 190 - 20 * (end / Second - 1) && !item.Active, "T2a final tick");
            }

            foreach (var (duration, remove, reapply) in new[] {
                (5, false, 0), (5, true, 0), (1, false, 0), (2, false, 0),
                (5, false, 5), (5, false, 4), (5, false, 3) })
            {
                var actor = Actor();
                var effects = actor.Effects;
                long Slow(int skill, int seconds) => effects.Apply(SlowEffect(skill, seconds * Second, .3m),
                    new EffectContext(skill, strength: .3m, style: 1));
                long a = Slow(1, 3);
                actor.Tick(Second);
                long b = Slow(2, duration);
                Check(a > 0 && b > a && effects.ActiveEffects.Count == 2, "T2b distinct tied skills");
                var first = effects.ActiveEffects[0];
                var other = effects.ActiveEffects[1];
                Check(first.InstanceId == a && first.Active &&
                    other.InstanceId == b && !other.Active && first.SourceId == 1 && other.SourceId == 2 &&
                    first.Style == 1 && other.Style == 1 && first.ExpiresUs == 3 * Second, "T2b original winner");
                bool displayed = false;
                effects.Changed += () => displayed |= other.Active;
                actor.Tick(2 * Second);
                if (remove) Check(effects.Remove(a) && other.Active, "T2b explicit removal");
                if (reapply > 0) Check(Slow(2, reapply) == 0 && !other.Active, "T2b suppressed renewal");
                long end = (reapply == 5 ? 7 : duration + 1) * Second;
                Check(first.ExpiresUs == 3 * Second && first.Active == !remove && other.ExpiresUs == end &&
                    effects.ActiveEffects.Count == (duration == 1 || remove ? 1 : 2), "T2b independent duration");
                actor.Tick(3 * Second);
                Check(!first.Active && other.Active == (end > 3 * Second) && displayed == other.Active &&
                    actor.Stats.Final.MoveSpeed == (other.Active ? 1.4f : 2f), "T2b expiry without transient display");
                if (end > 3 * Second) actor.Tick(end);
                Check(effects.ActiveEffects.Count == 0 && actor.Stats.Final.MoveSpeed == 2f, "T2b clear");
            }

            var unit = Actor();
            unit.Effects.Apply(SlowEffect(1, Second, .4m), new EffectContext(1, strength: .4m, style: 2));
            unit.Effects.Apply(SlowEffect(2, 2 * Second, .4m), new EffectContext(2, strength: .4m, style: 3));
            Check(unit.Effects.Find(StatusType.Slow).Style == 2, "T2b tied display");
            unit.Tick(Second);
            Check(unit.Effects.Find(StatusType.Slow).Style == 3, "T2b surviving display");

            unit = Actor();
            unit.Effects.Apply(Candidate(1, 3 * Second, Damage(10)), new EffectContext(1, strength: 1));
            unit.Tick(Second);
            unit.Effects.Apply(Candidate(2, 5 * Second, Damage(1)), new EffectContext(2, strength: 1));
            for (int t = 2; t <= 6; t++)
            {
                unit.Tick(t * Second);
                Check(unit.Health.CurrentHP == (t <= 3 ? 100 - t * 10 : 73 - t), "T2b suppressed tick boundary");
            }
        }

        private static void CheckReplacement()
        {
            foreach (int skill in new[] { 1, 2 })
            {
                var actor = Actor();
                var effects = actor.Effects;
                long first = effects.Apply(SlowEffect(1, 5 * Second, .3m), new EffectContext(1, strength: .3m));
                actor.Tick(Second);
                var slow = SlowEffect(skill, 2 * Second, .5m);
                var context = new EffectContext(1, strength: .5m);
                long next = effects.Apply(slow, context);
                Check(first > 0 && (skill == 1 ? next == 0 : next > first) && effects.Apply(slow, context) == 0 &&
                    effects.ActiveEffects.Count == skill && effects.Find(StatusType.Slow).InstanceId == (skill == 1 ? first : next) &&
                    actor.Stats.Final.MoveSpeed == 1f, "T3 replacement identity");
                actor.Tick(3 * Second);
                Check(actor.Stats.Final.MoveSpeed == (skill == 1 ? 1f : 1.4f), "T3 latest value keeps later expiry and only other skills resume");
                actor.Tick(5 * Second);
                Check(effects.ActiveEffects.Count == 0, "T3 final expiry");
            }

            var unit = Actor();
            unit.Effects.Apply(Candidate(1, 5 * Second, Damage(5), StatusEffectAction.Heal(Second, 5)),
                new EffectContext(1, strength: 1));
            unit.Tick(800000);
            unit.Effects.Apply(Candidate(1, 5 * Second, Damage(10, 500000), Damage(2), Damage(1)),
                new EffectContext(1, strength: 2));
            foreach (var (time, hp) in new[] { (1000000, 90), (1500000, 80), (1799999, 80), (1800000, 77),
                (2000000, 67), (2799999, 57), (2800000, 54) })
            {
                unit.Tick(time);
                Check(unit.Health.CurrentHP == hp, "T4 matching, changed and new slots");
            }
        }

        private static void CheckCandidateRollback()
        {
            var actor = Actor();
            var effects = actor.Effects;
            var original = Candidate(1, 2 * Second, Damage(10),
                StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, 100));
            long id = effects.Apply(original, new EffectContext(1, strength: 1));
            actor.Tick(800000);
            actor.ApplyDamage(new DamageResult(50, false));
            int changes = 0;
            effects.Changed += () => changes++;
            actor.HealthChanged += () => changes++;
            actor.StatsChanged += () => changes++;
            bool failed = false;
            try
            {
                effects.Apply(Candidate(1, 3 * Second, Damage(20),
                    StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, long.MaxValue)),
                    new EffectContext(1, strength: 2));
            }
            catch (OverflowException) { failed = true; }
            var current = effects.Find(StatusType.Poison);
            Check(failed && changes == 0 && effects.ActiveEffects.Count == 1 && current.InstanceId == id &&
                current.ExpiresUs == 2 * Second && actor.Health.CurrentHP == 150 && actor.Stats.Final.MaxHP == 200,
                "T3 failed replacement leaves original intact");
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 140, "T3 failed replacement retains pending tick");
            actor.Tick(2 * Second);
            Check(actor.Health.CurrentHP == 60 && effects.ActiveEffects.Count == 0, "T3 failed replacement original expiry");
        }

        private static void CheckSuppressedOverflow()
        {
            foreach (bool replace in new[] { false, true })
            {
                var actor = Actor();
                var effects = actor.Effects;
                long winner = effects.Apply(Candidate(1, Second, Damage(10)), new EffectContext(1, strength: 3));
                long prior = replace ? effects.Apply(Candidate(2, 2 * Second, Damage(5)), new EffectContext(2, strength: 1)) : 0;
                actor.Tick(800000);
                bool rejected = false;
                try
                {
                    effects.Apply(Candidate(2, 3 * Second,
                        StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, long.MaxValue)),
                        new EffectContext(2, strength: 2));
                }
                catch (OverflowException) { rejected = true; }
                Check(rejected && effects.ActiveEffects.Count == (replace ? 2 : 1) &&
                    effects.Find(StatusType.Poison).InstanceId == winner && actor.Health.CurrentHP == 100,
                    "T3 reject invalid suppressed candidate");
                actor.Tick(Second);
                Check(actor.Health.CurrentHP == 90 && (effects.Find(StatusType.Poison)?.InstanceId ?? 0) == prior,
                    "T3 rejected candidate retains winner tick and previous ID");
                actor.Tick(2 * Second);
                Check(actor.Health.CurrentHP == (replace ? 85 : 90) && effects.ActiveEffects.Count == 0,
                    "T3 rejected candidate retains previous schedule");
            }

            var unit = Actor();
            StatusEffectAction Attack(long value) => StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, value);
            unit.Effects.Apply(Temporary(3 * Second, Attack(10)), new EffectContext(0));
            unit.Effects.Apply(Candidate(1, Second, Attack(20)), new EffectContext(1, strength: 3));
            bool overflow = false;
            try
            {
                unit.Effects.Apply(Candidate(2, 2 * Second, Attack(long.MaxValue - 100)), new EffectContext(2, strength: 1));
            }
            catch (OverflowException) { overflow = true; }
            Check(overflow, "T3 suppressed candidate includes unrelated active contributions");
            unit.Effects.Apply(Candidate(2, 2 * Second, Attack(long.MaxValue - 110)), new EffectContext(2, strength: 1));
            unit.Tick(Second);
            Check(unit.Stats.Final.Attack == long.MaxValue, "T3 suppressed candidate excludes its own winner");

            {
                var actor = Actor(100);
                var effects = actor.Effects;
                long winner = effects.Apply(Candidate(1, Second, Attack(20), Damage(10)), new EffectContext(1, strength: 3));
                long prior = effects.Apply(Candidate(2, 2 * Second, Attack(long.MaxValue - 100), Damage(5)),
                    new EffectContext(2, strength: 1));
                actor.Tick(800000);
                var input = actor.Stats.Input;
                int changes = 0;
                actor.StatsChanged += () => changes++;
                actor.HealthChanged += () => changes++;
                effects.Changed += () => changes++;
                bool rejected = false;
                try { effects.Apply(Temporary(3 * Second, Attack(1)), new EffectContext(0)); }
                catch (OverflowException) { rejected = true; }
                Check(rejected && changes == 0 && effects.NowUs == 800000 && effects.ActiveEffects.Count == 2 &&
                    effects.Find(StatusType.Poison)?.InstanceId == winner && effects.ActiveEffects[1].InstanceId == prior &&
                    actor.Stats.Input.SameInput(input) && actor.Stats.Final.Attack == 120 && actor.Health.CurrentHP == 100,
                    "T3 late temporary overflow rejected without changing the winner or candidate");
                actor.Tick(Second);
                Check(actor.Health.CurrentHP == 90 && effects.Find(StatusType.Poison)?.InstanceId == prior &&
                    actor.Stats.Final.Attack == long.MaxValue, "T3 winner ticks before exact-bound candidate takes over");
                actor.Tick(2 * Second);
                Check(actor.Health.CurrentHP == 85 && actor.Stats.Final.Attack == 100 && effects.ActiveEffects.Count == 0,
                    "T3 late rejection preserves final tick and expiry");
                actor.Tick(3 * Second);
                Check(effects.NowUs == 3 * Second, "T3 clock advances after suppressed candidate expires");
            }

            foreach (long end in new[] { Second, 2 * Second, 2500000, 3 * Second })
            {
                var actor = Actor();
                var effects = actor.Effects;
                long winner = effects.Apply(Candidate(1, 2 * Second, Attack(20)), new EffectContext(1, strength: 3));
                effects.Apply(Temporary(end, Attack(-1)), new EffectContext(0));
                var candidate = Candidate(2, 3 * Second, Attack(long.MaxValue - 99), Damage(5));
                long Apply()
                {
                    try { return effects.Apply(candidate, new EffectContext(2, strength: 1)); }
                    catch (OverflowException) { return -1; }
                }
                bool valid = end == 3 * Second;
                long id = Apply();
                Check((valid ? id > 0 : id == -1) && effects.ActiveEffects.Count == (valid ? 3 : 2) &&
                    actor.Stats.Final.Attack == 119, "T3 suppressed candidate accounts for modifier expiry " + end);
                actor.Tick(Second);
                Check(effects.Find(StatusType.Poison)?.InstanceId == winner && actor.Stats.Final.Attack == (end == Second ? 120 : 119),
                    "T3 modifier expiry preserves winner");
                if (valid) Check(Apply() == -1, "T3 reject extension past modifier expiry");
                actor.Tick(2 * Second);
                Check(actor.Stats.Final.Attack == (valid ? long.MaxValue : end > 2 * Second ? 99 : 100) &&
                    (!valid || effects.Find(StatusType.Poison) is { } active && active.InstanceId == id && active.ExpiresUs == 3 * Second),
                    "T3 rejected refresh preserves exact bound and original expiry");
                actor.Tick(3 * Second);
                Check(effects.NowUs == 3 * Second && effects.ActiveEffects.Count == 0 && actor.Stats.Final.Attack == 100 &&
                    actor.Health.CurrentHP == (valid ? 95 : 100),
                    "T3 modifier and candidate expire cleanly");
            }

            foreach (bool batch in new[] { false, true })
            {
                var actor = Actor();
                var effects = actor.Effects;
                effects.Apply(Candidate(1, Second, Damage(10)), new EffectContext(1, strength: 2));
                long prior = effects.Apply(Candidate(2, 2 * Second, Attack(long.MaxValue - 100), Damage(5)),
                    new EffectContext(2, strength: 1));
                actor.Tick(800000);
                var input = actor.Stats.Input;
                input.EquipmentAttack = 1;
                bool rejected = false;
                try
                {
                    if (batch)
                    {
                        using (actor.BeginPermanentChange()) actor.SetInput(input);
                    }
                    else actor.SetInput(input);
                }
                catch (OverflowException) { rejected = true; }
                Check(rejected && actor.Stats.Input.EquipmentAttack == 0 && actor.Stats.Profile.Attack == 100 &&
                    actor.Stats.Final.Attack == 100 && actor.Health.CurrentHP == 100 && !actor.Changing,
                    "T7 rejected equipment leaves suppressed candidate and input intact");
                actor.Tick(Second);
                Check(actor.Health.CurrentHP == 90 && effects.Find(StatusType.Poison).InstanceId == prior &&
                    actor.Stats.Final.Attack == long.MaxValue, "T7 rejected equipment retains winner tick and exact bound");
                actor.Tick(2 * Second);
                Check(actor.Health.CurrentHP == 85 && actor.Stats.Final.Attack == 100 && effects.ActiveEffects.Count == 0,
                    "T7 resumed candidate retains schedule");
            }
        }

        private static void CheckSuppressedReplacement()
        {
            var actor = Actor();
            var effects = actor.Effects;
            long a = effects.Apply(Candidate(1, 5 * Second, Damage(1)), new EffectContext(1, strength: 1));
            long b = effects.Apply(Candidate(2, 5 * Second, Damage(10)), new EffectContext(2, strength: 3));
            actor.Tick(800000);
            long replacement = effects.Apply(Candidate(1, 2 * Second, Damage(2)), new EffectContext(1, strength: 3));
            Check(replacement == 0 && effects.ActiveEffects[0].InstanceId == a && effects.ActiveEffects.Count == 2 &&
                effects.Find(StatusType.Poison).InstanceId == b, "T3 replaced tie retains active winner");
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 90 && effects.Remove(b) &&
                effects.Find(StatusType.Poison).InstanceId == a, "T3 resume replacement after removal");
            actor.Tick(2 * Second);
            Check(actor.Health.CurrentHP == 88, "T3 suppressed replacement original cadence");
            actor.Tick(5 * Second);
            Check(actor.Health.CurrentHP == 82 && effects.ActiveEffects.Count == 0, "T3 latest value until original expiry");
        }

        private static void CheckDueReplacement()
        {
            foreach (int trigger in new[] { 1, 2 })
            {
                var actor = Actor();
                var effects = actor.Effects;
                effects.Apply(Periodic(Second, Damage(1)), new EffectContext(1));
                effects.Apply(Candidate(1, 3 * Second, Damage(10)), new EffectContext(1, strength: 1));
                effects.Apply(Periodic(Second, Damage(2)), new EffectContext(1));
                var hits = new System.Collections.Generic.List<ulong>();
                actor.Damaged += (hit, _) =>
                {
                    hits.Add(hit.Damage);
                    if (hit.Damage == (ulong)trigger)
                        effects.Apply(Candidate(1, 3 * Second, Damage(20)), new EffectContext(1, strength: 2));
                };
                actor.Tick(Second);
                Check(hits.Count == 3 && hits[0] == 1 && hits[1] == (trigger == 1 ? 20UL : 10UL) &&
                    hits[2] == 2, "T5a pending and consumed order");
                actor.Tick(2 * Second);
                Check(hits.Count == 4 && hits[3] == 20, "T5a next tick");
            }

            var unit = Actor();
            unit.Effects.Apply(Candidate(1, 3 * Second, Damage(1), Damage(10)), new EffectContext(1, strength: 1));
            unit.Damaged += (hit, _) =>
            {
                if (hit.Damage == 1)
                    unit.Effects.Apply(Candidate(1, 3 * Second, Damage(2), Damage(20)), new EffectContext(1, strength: 2));
            };
            unit.Tick(Second);
            Check(unit.Health.CurrentHP == 79, "T5a only pending action replaced");
            unit.Tick(2 * Second);
            Check(unit.Health.CurrentHP == 57, "T5a both new actions");
        }

        private static void CheckCandidateUpdates()
        {
            var pooled = Actor();
            var first = StatusEffectDefinition.Slow(EffectSource.MonsterSkill, 2001, 1, 3 * Second, .3m);
            var next = StatusEffectDefinition.Slow(EffectSource.MonsterSkill, 2001, 1, Second, .6m);
            pooled.Effects.Apply(first, new EffectContext(12, 1, .3m));
            pooled.Effects.Apply(next, new EffectContext(12, 2, .6m));
            pooled.Tick(Second);
            Check(pooled.Effects.Find(StatusType.Slow)?.SourceGeneration == 1, "T9 pool reuse starts a different caster");

            foreach (bool same in new[] { true, false })
            {
                var actor = Actor();
                var effects = actor.Effects;
                long id = effects.Apply(SlowEffect(1, 10 * Second, .3m), new EffectContext(1, strength: .3m));
                actor.Tick(2 * Second);
                long result = effects.Apply(SlowEffect(1, Second, .8m), new EffectContext(same ? 1 : 2, strength: .8m));
                Check((same ? result == 0 : result > id) && actor.Stats.Final.MoveSpeed == .4f, "T9 caster candidate");
                actor.Tick(3 * Second);
                Check(actor.Stats.Final.MoveSpeed == (same ? .4f : 1.4f) && effects.Find(StatusType.Slow).InstanceId == id,
                    "T9 latest value or resumed candidate");
                actor.Tick(10 * Second);
                Check(actor.Stats.Final.MoveSpeed == 2 && effects.ActiveEffects.Count == 0, "T9 original expiry");
            }

            var unit = Actor();
            StatusEffectDefinition Reduction(string guid, int key, long duration, params StatusEffectAction[] actions) =>
                new(EffectSource.JobSkill, 1, key, StatusType.None, EffectDisposition.Debuff, EffectLifetime.Timed,
                    duration, StackScope.ByStatusType, StackPolicy.Additive, guid, actions);
            StatusEffectAction Attack(decimal rate) =>
                StatusEffectAction.Stat(CombatStat.Attack, StatOperation.PercentAdd, rate);
            var source = new EffectContext(1);
            long original = unit.Effects.Apply(Reduction("a", 1, 3 * Second, Attack(-.1m)), source);
            unit.Tick(Second);
            Check(unit.Effects.Apply(Reduction("a", 1, Second, Attack(-.2m)), source) == 0 &&
                unit.Effects.Apply(Reduction("a", 1, Second, Attack(-.1m)), new EffectContext(2)) > original &&
                unit.Effects.Apply(Reduction("a", 2, Second, Attack(-.1m)), source) > original &&
                unit.Effects.Apply(Reduction("b", 1, Second, Attack(-.1m)), source) > original &&
                unit.Stats.Final.Attack == 50 && unit.Stats.Profile.Attack == 100, "T9 additive keys and GUID");
            unit.Tick(2 * Second);
            Check(unit.Stats.Final.Attack == 80 && unit.Effects.Remove(original) && unit.Stats.Final.Attack == 100,
                "T9 additive latest value and stable removal");
            foreach (var invalid in new[] { new[] { Attack(.1m) }, new[] { Damage(1) }, new[] { Attack(-.1m), Damage(1) } })
            {
                bool rejected = false;
                try { unit.Effects.Apply(Reduction("a", 1, Second, invalid), source); }
                catch (ArgumentException) { rejected = true; }
                Check(rejected && unit.Effects.ActiveEffects.Count == 0, "T9 additive single reduction only");
            }

            StatusEffectDefinition Compound(string guid, int key, decimal factor) =>
                new(EffectSource.JobSkill, 2, key, StatusType.Slow, EffectDisposition.Debuff, EffectLifetime.Timed,
                    2 * Second, StackScope.ByStatusType, StackPolicy.Strongest, guid,
                    StatusEffectAction.Stat(CombatStat.MoveSpeed, StatOperation.PercentMultiply, factor),
                    StatusEffectAction.Restrict(ControlRestriction.Attack));
            unit.Effects.Apply(Compound("s", 1, .5m), new EffectContext(1, strength: 1));
            unit.Effects.Apply(Compound("s", 2, .9m), new EffectContext(1, strength: 2));
            unit.Effects.Apply(Compound("t", 2, .5m), new EffectContext(1, strength: 1));
            Check(unit.Stats.Final.MoveSpeed == .9f && unit.Effects.Restrictions == ControlRestriction.Attack &&
                !unit.Effects.ActiveEffects[0].Active && unit.Effects.ActiveEffects[1].Active &&
                unit.Effects.ActiveEffects[2].Active, "T9 priority within GUID and separate groups");
            unit.Effects.Apply(Compound("s", 2, .8m), new EffectContext(1, strength: 1));
            Check(unit.Effects.ActiveEffects[1].Active && unit.Stats.Final.MoveSpeed == .8f,
                "T9 incumbent wins after dropping to a tie");

            var target = Actor();
            var effectsOnTarget = target.Effects;
            effectsOnTarget.Apply(Candidate(1, 2 * Second, Damage(10), StatusEffectAction.Heal(Second, 1)), source);
            target.Tick(800000);
            effectsOnTarget.Apply(Candidate(1, Second, StatusEffectAction.Heal(Second, 2), Damage(20)), source);
            target.Tick(Second);
            Check(target.Health.CurrentHP == 80, "T9 reordered periods still due at one second");
            target.Tick(2 * Second);
            Check(target.Health.CurrentHP == 62 && effectsOnTarget.ActiveEffects.Count == 0, "T9 one final tick per action");

            var nested = Actor();
            nested.Effects.Apply(Candidate(1, 2 * Second, Damage(10), StatusEffectAction.Heal(Second, 1)), source);
            nested.Damaged += (hit, _) =>
            {
                if (hit.Damage == 10)
                    nested.Effects.Apply(Candidate(1, Second, StatusEffectAction.Heal(Second, 5), Damage(20)), source);
            };
            nested.Tick(Second);
            Check(nested.Health.CurrentHP == 95, "T9 moved pending heal consumed once");
            nested.Tick(2 * Second);
            Check(nested.Health.CurrentHP == 80, "T9 consumed damage not replayed");
        }

        private static void CheckProfileCompetition()
        {
            foreach (bool reverse in new[] { false, true })
            foreach (bool stat in new[] { false, true })
            {
                var actor = Actor();
                var effects = actor.Effects;
                var aura = Candidate(1, 0, StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, 10));
                var winner = Candidate(2, Second, stat ? StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, 30)
                    : StatusEffectAction.Restrict(ControlRestriction.Attack));
                var permanent = new EffectContext(1, strength: 1);
                var temporary = new EffectContext(2, strength: 2);
                if (reverse) effects.Apply(winner, temporary);
                long id = effects.Apply(aura, permanent);
                if (!reverse) effects.Apply(winner, temporary);
                int actual = stat ? 130 : 100;
                var passive = effects.ActiveEffects[reverse ? 1 : 0];
                Check(passive.ProfileActive && !passive.Active && actor.Stats.Profile.Attack == 110 &&
                    actor.Stats.Final.Attack == actual &&
                    effects.Find(StatusType.Poison).SkillId == 2, "T7 suppressed profile");
                int notices = 0;
                actor.StatsChanged += () => notices++;
                Check(effects.Remove(id) && actor.Stats.Profile.Attack == 100 &&
                    actor.Stats.Final.Attack == actual && notices == 1, "T7 remove suppressed aura");
                id = effects.Apply(aura, permanent);
                Check(id > 0 && actor.Stats.Profile.Attack == 110 && actor.Stats.Final.Attack == actual &&
                    notices == 2, "T7 reapply suppressed aura");
                var input = actor.Stats.Input;
                input.EquipmentAttack = 5;
                actor.SetInput(input);
                Check(actor.Stats.Profile.Attack == 115 && actor.Stats.Final.Attack == actual + 5, "T7 equipment");
                actor.Tick(Second);
                Check(actor.Stats.Profile.Attack == 115 && actor.Stats.Final.Attack == 115 &&
                    effects.Find(StatusType.Poison).InstanceId == id, "T7 resume aura");
            }
        }

        private static void CheckMaximumChanges()
        {
            var actor = Actor(1000);
            var effects = actor.Effects;
            var health = actor.Health;
            actor.ApplyDamage(new DamageResult(400, false));
            var bonus = StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.PercentAdd, .2m);
            var permanent = Candidate(1, 0, bonus);
            var context = new EffectContext(1, strength: 1);
            long aura = effects.Apply(permanent, context);
            Check(health.CurrentHP == 600 && actor.Stats.Final.MaxHP == 1200, "T8 absolute permanent");
            long factor = effects.Apply(Temporary(Second, StatusEffectAction.Stat(CombatStat.MaxHP,
                StatOperation.PercentMultiply, 1.2m)), new EffectContext(2));
            Check(health.CurrentHP == 720 && actor.Stats.Final.MaxHP == 1440, "T8 sequential changes");
            Check(effects.Remove(factor) && health.CurrentHP == 600 && effects.Remove(aura) &&
                actor.Stats.Final.MaxHP == 1000 && health.CurrentHP == 600, "T8 restore base");

            var temporary = Candidate(2, Second, bonus);
            long first = effects.Apply(temporary, context);
            Check(health.CurrentHP == 720 && effects.Remove(first) && health.CurrentHP == 600, "T8 ratio");
            effects.Apply(temporary, context);
            actor.Heal(4);
            effects.Apply(Shield(100, Second), context);
            actor.ApplyDamage(new DamageResult(40, false));
            int changes = 0;
            actor.HealthChanged += () => changes++;
            effects.Apply(Candidate(2, Second, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.PercentAdd, .4m)),
                new EffectContext(1, strength: 2));
            Check(health.CurrentHP == 845 && actor.Stats.Final.MaxHP == 1400 && changes == 1 &&
                health.ShieldHP == 60 && effects.ActiveEffects.Count == 2, "T8 single rounding, no shield refill");
            actor.ApplyDamage(new DamageResult(1000, false));
            Check(health.IsDead && effects.Apply(permanent, context) > 0 && effects.Apply(temporary, context) == 0 &&
                health.CurrentHP == 0 && health.ShieldHP == 0 && actor.Stats.Final.MaxHP == 1200, "T8 dead assignment");
        }

        public static string Run()
        {
            var unit = new Combatant();
            var stats = unit.Stats;
            var input = new CombatStatInput
            {
                Attack = 30, EquipmentAttack = 40, MaxHP = 200, EquipmentHealth = 2000000,
                AttackLevel = 10, HealthLevel = 300,
                AccountLevel = 10, ReincarnationLevel = 5, CriticalChance = 10, CriticalDamage = 150
            };
            unit.Initialize(input);
            unit.Effects.Apply(Passive(EffectSource.PartyAura, 1, .1m, .2m), new EffectContext(0));
            Check(stats.Profile.Attack == 105, "S2 existing attack");
            unit.Effects.Apply(Passive(EffectSource.Passive, 1, 5, 10), new EffectContext(0));
            var original = stats.Final;
            var health = unit.Health.Values;
            int notices = 0;
            unit.StatsChanged += () => notices++;
            unit.HealthChanged += () => notices++;
            unit.Effects.Changed += () => notices++;
            bool Unchanged() => notices == 0 && !unit.Changing && stats.Input.SameInput(input) &&
                stats.Profile.SameValues(original) && stats.Final.SameValues(original) && unit.Health.Values == health;
            unit.SetInput(input);
            Check(original.Attack == 112 && original.MaxHP == 4181715333L && Unchanged(), "S2 HP and unchanged input");
            var candidate = input;
            candidate.EquipmentAttack = 50;
            Check(stats.Preview(candidate).Attack == 127 && stats.Final.Attack == 112, "S2 preview");
            var wide = new Combatant();
            wide.Initialize(input);
            wide.Effects.Apply(Passive(EffectSource.Passive, 1, -1, 0), new EffectContext(0));
            candidate = new CombatStatInput { Attack = long.MaxValue, EquipmentAttack = 1 };
            Check(wide.Stats.Preview(candidate).Attack == long.MaxValue, "S2 widen before addition");

            bool rejected = false;
            try { unit.SetInput(candidate); }
            catch (OverflowException) { rejected = true; }
            Check(rejected && Unchanged(), "S2 overflow is atomic");

            stats = new CombatStats();
            input = new CombatStatInput { MaxHP = 100, HealthLevel = 1, CriticalChance = -5, CriticalDamage = 150 };
            stats.Reset(input);
            var modifiers = new[]
            {
                new StatModifier(1, CombatStat.MaxHP, StatOperation.PercentAdd, .20m, true),
                new StatModifier(2, CombatStat.MaxHP, StatOperation.Flat, 20),
                new StatModifier(2, CombatStat.MaxHP, StatOperation.PercentAdd, .20m),
                new StatModifier(3, CombatStat.MaxHP, StatOperation.PercentAdd, -.10m),
                new StatModifier(3, CombatStat.CriticalDamage, StatOperation.Flat, 20)
            };
            stats.ReplaceModifiers(modifiers, true);
            Check(stats.Profile.MaxHP == 123 && stats.Final.MaxHP == 162 && stats.Final.CriticalDamage == 170, "S1 order, D2 points");
            modifiers[0] = new StatModifier(1, CombatStat.MaxHP, StatOperation.PercentAdd, .10m, true);
            stats.ReplaceModifiers(modifiers, true);
            Check(stats.Profile.MaxHP == 113 && stats.Final.MaxHP == 149, "S1 aura change");
            modifiers[0] = new StatModifier(1, CombatStat.MaxHP, StatOperation.PercentAdd, .20m, true);
            stats.ReplaceModifiers(modifiers, true);
            stats.ReplaceModifiers(new[] { modifiers[0] }, false);
            Check(stats.Final.MaxHP == 123 && stats.Final.CriticalChance == -5, "S1 removal and raw chance");

            var hit = new AttackSnapshot(100, 1, 10, 150);
            Check(DamageCalculator.Calculate(hit, 0, 10).Damage == 100 && DamageCalculator.Calculate(hit, 1000, 10).Damage == 50 &&
                DamageCalculator.Calculate(hit, 0, 9).Damage == 150 && DamageCalculator.Calculate(hit, 1000, 9).Damage == 75, "D1");
            Check(DamageCalculator.Calculate(new AttackSnapshot(3, 1, 0, 150), 200, 0).Damage == 3 &&
                DamageCalculator.Calculate(new AttackSnapshot(1, .1m, 0, 150), long.MaxValue, 0).Damage == 1, "D1 rounding");
            var caster = new Combatant();
            input.Attack = 100;
            input.CriticalDamage = 170;
            caster.Initialize(input);
            caster.Effects.Apply(Passive(EffectSource.PartyAura, 1, 0, .2m), new EffectContext(0));
            foreach (int chance in new[] { -5, 0, 100, 120 })
            {
                input.CriticalChance = chance;
                caster.SetInput(input);
                var result = DamageCalculator.Calculate(caster.CaptureAttack(1), -5, chance <= 0 ? 0 : 99.99m);
                Check(caster.Stats.Final.MaxHP == 123 && caster.Stats.Final.CriticalChance == chance && result.IsCritical == (chance > 0) &&
                    result.Damage == (chance > 0 ? 170UL : 100UL), "D2");
            }
            rejected = false;
            try { stats.ReplaceModifiers(new[] { new StatModifier(4, CombatStat.CriticalChance, StatOperation.PercentAdd, .1m) }, false); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "D2 only percentage points");
            Check(!DamageCalculator.Calculate(new AttackSnapshot(100, 1, 120, 150, true), 0, 0).IsCritical, "D2 monster");
            input.Attack = 150;
            input.CriticalChance = 10;
            input.CriticalDamage = 150;
            caster.SetInput(input);
            hit = caster.CaptureAttack(1);
            input.Attack = 100;
            caster.SetInput(input);
            Check(caster.Stats.Final.Attack == 100 && DamageCalculator.Calculate(hit, 1000, 70).Damage == 75 &&
                DamageCalculator.Calculate(hit, 0, 2).IsCritical && !DamageCalculator.Calculate(hit, 0, 70).IsCritical &&
                DamageCalculator.Calculate(hit, 0, 9).IsCritical, "D3 snapshot and rolls");
            Check(DamageCalculator.Calculate(new AttackSnapshot(105, .5m, 100, 150), 0, 0).Damage == 79, "D5 calculation only");
            Check(DamageCalculator.Calculate(new AttackSnapshot(long.MaxValue, 1, 100, 150), 1000, 0).Damage == 6917529027641081855UL &&
                new DamageResult(ulong.MaxValue, false).Damage == ulong.MaxValue, "D1 large inputs");
            CheckRulesAndLifecycle();
            CheckScopes();
            CheckEqualStrength();
            CheckReplacement();
            CheckSuppressedReplacement();
            CheckCandidateRollback();
            CheckSuppressedOverflow();
            CheckDueReplacement();
            CheckCandidateUpdates();
            CombatStatAcceptance.Run();
            CheckProfileCompetition();
            CheckMaximumChanges();
            CheckTime();
            CheckAssignedPeriods();
            CheckSuppression();
            CheckBatch();
            CheckReentry();
            CheckHits();
            CheckHealth();
            CheckHealthEvents();
            return "S1/S2 D1-D3 D5 arithmetic H1-H2 E1-E6 T1-T9 core passed";
        }
    }
}
#endif
