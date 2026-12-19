#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;


namespace KingdomIdle.Combat
{
    public static class CombatCoreAcceptance
    {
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
            bool rejected = false;
            try { caster.ApplyHit(attack, out _); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && caster.Health.CurrentHP == 100, "D3 missing random provider");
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
            actor.Effects.ApplyPassive(EffectSource.PartyAura, 0, 1, 0, .2m);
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
            long id = actor.Effects.Apply(bonus, 0);
            Check(health.CurrentHP == 720, "H1 temporary");
            actor.Heal(180);
            actor.Effects.Remove(id);
            Check(health.CurrentHP == 750, "H1 temporary removal");
            actor.Effects.GrantShield(100, 1000000, 1);
            Check(Hit(40) && health.ShieldHP == 60 && health.CurrentHP == 750, "H1 full shield");
            actor.Effects.GrantShield(40, 1000000, 1);
            Check(health.ShieldHP == 60, "H1 shield retained");
            actor.Effects.GrantShield(100, 1000000, 1);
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
            actor.Effects.Apply(Temporary(1000, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, -1)), 0);
            Check(health.CurrentHP == long.MaxValue - 2, "H1 large ratio");
            actor.Revive();
            Check(health.CurrentHP == long.MaxValue, "H1 revive clears temporary");
            actor.Effects.GrantShield(long.MaxValue, 1000000, 1);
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
            actor.Effects.GrantShield(20, 1000000, 1);
            Check(Hit(20) && notices == 1 && ratio == 1f && hits == 1, "H1 shield only");
            Check(Hit(40) && notices == 2 && ratio == .6f, "H1 damage notice");
            actor.Heal(20);
            Check(notices == 3 && ratio == .8f, "H1 heal notice");
            input.MaxHP = 160;
            actor.SetInput(input);
            actor.SetInput(input);
            Check(notices == 4 && ratio == .5f, "H1 maximum notice");
            var modifiers = Temporary(1000, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, 40));
            actor.Effects.Apply(modifiers, 0);
            actor.Effects.Apply(modifiers, 0);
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
            new(EffectSource.JobSkill, 9, 1, StatusType.None, EffectLifetime.Timed, duration,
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
            new(EffectSource.JobSkill, 2, 4, StatusType.Poison, EffectLifetime.Timed, duration,
                StackScope.BySkillEffect, StackPolicy.Independent, actions);

        private static void CheckTime()
        {
            var dot = Temporary(5 * Second, Damage(1));
            var actor = Actor();
            actor.Effects.Apply(dot, 0);
            actor.Tick(5 * Second);
            Check(actor.Health.CurrentHP == 95 && actor.Effects.ActiveEffects.Count == 0, "E4 last tick");

            actor = Actor();
            actor.Effects.Apply(dot, 0);
            actor.Tick(800000);
            actor.Effects.Apply(Temporary(5 * Second, Damage(25)), 1);
            var first = actor.Effects.ActiveEffects[0];
            Check(first.ExpiresUs == 5800000 && first.SourceId == 0, "E4 refresh duration only");
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 99, "E4 original attack and time");
            actor.Tick(5800000);
            Check(actor.Health.CurrentHP == 95 && !first.Active, "E4 5.8s");

            foreach (long step in new[] { 300000L, 100000L, 17000L })
            {
                actor = Actor();
                actor.Effects.Apply(Periodic(300000, Damage(1, 100000)), 1);
                for (long t = 0; t < 300000; t += step) actor.Tick(t);
                actor.Tick(300000);
                actor.Tick(300000);
                actor.Tick(0);
                Check(actor.Health.CurrentHP == 97 && actor.Effects.ActiveEffects.Count == 0, "E4 split and pause");
            }
            actor = Actor();
            actor.Effects.Apply(Periodic(5 * Second, Damage(1, 100000)), 1);
            actor.Tick(350000);
            Check(actor.Health.CurrentHP == 97, "E4 partial");
            actor.Tick(400000);
            Check(actor.Health.CurrentHP == 96, "E4 retained remainder");
            actor.Tick(5 * Second);
            Check(actor.Health.CurrentHP == 50, "E4 no catch-up cap");

            actor = Actor();
            actor.ApplyDamage(new DamageResult(50, false));
            actor.Effects.Apply(Periodic(2 * Second, Damage(10), StatusEffectAction.Heal(2 * Second, 5)), 0);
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
                actor.Effects.Apply(reverse ? hit : heal, 0);
                actor.Effects.Apply(reverse ? heal : hit, 0);
                actor.Tick(Second);
                Check(actor.Health.CurrentHP == (reverse ? 0 : 10), "E4 same time registration order");
                foreach (long time in new[] { 990000L, Second })
                {
                    actor = Actor(75);
                    var defense = Temporary(Second, StatusEffectAction.Stat(CombatStat.Defense, StatOperation.Flat, 1000));
                    var damage = Periodic(Second, Damage(100, time));
                    actor.Effects.Apply(reverse ? defense : damage, 0);
                    actor.Effects.Apply(reverse ? damage : defense, 0);
                    actor.Tick(1100000);
                    Check(actor.Health.CurrentHP == (time == Second ? 0 : 25), "E5 defense expires first");
                }
            }

            actor = Actor();
            actor.Effects.GrantShield(100, 750000, 0);
            actor.Effects.Apply(Periodic(Second, Damage(10, 500000)), 1);
            actor.Tick(1100000);
            Check(actor.Health.CurrentHP == 90 && actor.Health.ShieldHP == 0, "E4 shield timeline");
            actor = Actor();
            actor.Effects.GrantShield(100, 2 * Second, 0);
            actor.Effects.GrantShield(20, Second, 0);
            actor.Effects.Apply(Periodic(Second, Damage(10)), 1);
            actor.Tick(Second);
            Check(actor.Health.CurrentHP == 90 && actor.Health.ShieldHP == 0, "E4 shield exclusive expiry");

            actor = Actor(1000);
            actor.ApplyDamage(new DamageResult(400, false));
            actor.Effects.Apply(Periodic(Second, Damage(100, 900000)), 0);
            actor.Tick(1100000);
            actor.SetInput(new CombatStatInput { MaxHP = 500 });
            Check(actor.Health.CurrentHP == 500, "H2 progress before equipment removal");
        }

        private static void CheckSuppression()
        {
            var weak = new StatusEffectDefinition(EffectSource.MageTower, 1, 2, StatusType.Poison,
                EffectLifetime.Timed, 5 * Second, StackScope.ByStatusType, StackPolicy.Strongest,
                Damage(1), StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, 10));
            foreach (bool boundary in new[] { true, false })
            {
                var actor = Actor();
                actor.Effects.Apply(weak, 0, strength: 1);
                actor.Tick(1500000);
                var strong = new StatusEffectDefinition(EffectSource.JobSkill, 2, 3, StatusType.Poison,
                    EffectLifetime.Timed, boundary ? 1500000 : 2000000, StackScope.ByStatusType, StackPolicy.Strongest,
                    Damage(10, 1500000));
                actor.Effects.Apply(strong, 0, strength: 2);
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
            void Apply(StatusType status, decimal strength, long duration, int style) =>
                effects.ApplyControl(status, duration, strength, style, EffectSource.MageTower, 1, 0);
            Apply(StatusType.Slow, .25m, Second, 1);
            Apply(StatusType.Slow, .25m, 3 * Second, 1);
            Check(changes == 1 && effects.ActiveEffects.Count == 1, "E2 renewal");
            Apply(StatusType.Slow, .4m, Second, 2);
            Apply(StatusType.Slow, .4m, Second, 3);
            Apply(StatusType.Stun, 0, 2 * Second, 0);
            Apply(StatusType.Stun, 0, Second, 0);
            Check(effects.Find(StatusType.Slow).Style == 3 && unit.Stats.Final.MoveSpeed == 1.2f, "E2 latest style");
            unit.Tick(Second);
            Check(unit.Stats.Final.MoveSpeed == 1.5f && effects.Find(StatusType.Slow).Style == 1 &&
                effects.Restrictions == (ControlRestriction.Move | ControlRestriction.Attack | ControlRestriction.Skill), "E2 fallback");
            unit.Tick(3 * Second);
            Check(effects.Restrictions == 0 && effects.State == 0 && unit.Stats.Final.MoveSpeed == 2f, "E2 clear");
            Check(effects.ApplyTaunt(1, 8) && !effects.ApplyTaunt(2, 4) && effects.Find(StatusType.Taunt).SourceGeneration == 8,
                "E3 taunt owner");
            unit.ClearTemporary();
            Check(effects.State == 0 && effects.ApplyTaunt(2, 4), "E3 clear taunt");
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
                    effects.ApplyPassive(EffectSource.PartyAura, 1, 0, 0, .1m);
                    effects.ApplyPassive(EffectSource.PartyAura, 1, 1, 0, .1m);
                    effects.ApplyPassive(EffectSource.PartyAura, 1, 1, 0, .1m);
                }
                Check(stats == 0 && hp == 0 && sources == 0, "S2 nested batch");
            }
            Check(stats == 1 && hp == 1 && sources == 1 && actor.Stats.Final.MaxHP == 1200 &&
                actor.Health.CurrentHP == 1000 && effects.ActiveEffects.Count == 2, "E1 grouped aura");
            actor.ApplyDamage(new DamageResult(1000, false));
            actor.Revive();
            Check(actor.Health.CurrentHP == 1200 && effects.ActiveEffects.Count == 2, "E1 assigned across death");
            effects.Apply(Temporary(Second, Damage(10), StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, 10)), 2);
            actor.Tick(500000);
            using (actor.BeginPermanentChange())
            {
                effects.Remove(effects.ActiveEffects[0].InstanceId);
                effects.ApplyPassive(EffectSource.PartyAura, 2, 0, .05m, .05m);
            }
            Check(actor.Stats.Permanent.Attack == 105 && actor.Stats.Permanent.MaxHP == 1150 &&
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
                    effects.ApplyPassive(EffectSource.Passive, 1, 0, 1, 0);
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
                effects.ApplyPassive(EffectSource.PartyAura, 1, 2, 0, .1m);
            }
            Check(stats == 0 && hp == 0 && sources == 1, "S2 source-only change");
        }

        private static StatusEffectDefinition Assigned(params StatusEffectAction[] actions) =>
            new(EffectSource.Passive, 1, 1, StatusType.Poison, EffectLifetime.WhileAssigned, 0,
                StackScope.None, StackPolicy.None, actions);

        private static void CheckAssignedPeriods()
        {
            var actor = Actor(10);
            var effects = actor.Effects;
            var lethal = Assigned(Damage(10));
            long id = effects.Apply(lethal, 1);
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
            Check(hits == 2 && actor.Health.IsDead && effects.Remove(id), "E4 original cadence after revival");
            actor.Revive();
            actor.Tick(7 * Second);
            Check(hits == 2 && effects.ActiveEffects.Count == 0, "E4 removed assigned period");

            var revived = Actor(10);
            revived.Effects.Apply(Assigned(Damage(10), Damage(1), StatusEffectAction.Heal(Second, 1)), 1);
            revived.Effects.Apply(Assigned(Damage(2), Damage(2, 1500000)), 2);
            revived.Effects.Apply(Periodic(Second, Damage(3)), 3);
            int deaths = 0;
            revived.Damaged += (_, died) =>
            {
                if (died && ++deaths == 1) revived.Revive();
            };
            revived.Tick(2500000);
            revived.Tick(2999999);
            Check(revived.Health.CurrentHP == 10 && deaths == 1 && revived.Effects.ActiveEffects.Count == 2 &&
                revived.Effects.ActiveEffects[0].Active && revived.Effects.ActiveEffects[1].Active, "E4 immediate revival");
            revived.Tick(3 * Second);
            Check(deaths == 2 && revived.Health.IsDead, "E4 simultaneous assigned actions");

            var replacement = Actor(10);
            replacement.Effects.Apply(Assigned(Damage(10), Damage(2)), 1);
            replacement.Effects.Apply(lethal, 2);
            replacement.HealthChanged += () =>
            {
                if (!replacement.Health.IsDead) return;
                replacement.Initialize(new CombatStatInput { MaxHP = 20 });
                replacement.Effects.Apply(Assigned(Damage(3)), 3);
            };
            replacement.Tick(3 * Second);
            replacement.Tick(3999999);
            Check(replacement.Health.CurrentHP == 20 && replacement.Effects.ActiveEffects.Count == 1, "E4 replacement");
            replacement.Tick(4 * Second);
            Check(replacement.Health.CurrentHP == 17, "E4 new life cadence");

            var ordered = Actor(100);
            ordered.Effects.Apply(Assigned(Damage(10), StatusEffectAction.Heal(Second, 15)), 0);
            long remove = ordered.Effects.Apply(Assigned(Damage(50)), 1);
            ordered.Effects.Apply(Assigned(Damage(4)), 2);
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
            long id = effects.Apply(hit, 0);
            effects.Apply(Periodic(Second, Damage(20)), 1);
            int count = 0;
            actor.Damaged += (_, _) =>
            {
                actor.Tick(10 * Second);
                if (++count != 1) return;
                Check(effects.NowUs == Second && effects.Remove(id), "E4 reentrant time");
                effects.Apply(Periodic(Second, Damage(5)), 3);
            };
            actor.Tick(2 * Second);
            Check(actor.Health.CurrentHP == 65 && count == 3, "E4 remove, append, order");
            var other = Actor();
            other.Effects.Apply(hit, 0);
            other.Effects.Apply(hit, 1);
            other.Damaged += (_, _) => other.Initialize(new CombatStatInput { MaxHP = 200 });
            other.Tick(3 * Second);
            Check(other.Health.CurrentHP == 200 && other.Effects.ActiveEffects.Count == 0, "E4 pooled replacement");
        }

        private static void CheckRulesAndLifecycle()
        {
            var actor = Actor();
            var effects = actor.Effects;
            effects.SetRules(new(StackScope.None, StackPolicy.Ignore), new(StackScope.ByStatusType, StackPolicy.None), default, default);
            var stun = new StatusEffectDefinition(EffectSource.JobSkill, 7, 12, StatusType.Stun,
                EffectLifetime.Timed, Second, StackScope.PerSource, StackPolicy.Independent);
            effects.Apply(stun, 1);
            Check(effects.Apply(stun, 1) == 0 && effects.Apply(stun, 2) != 0 &&
                effects.ActiveEffects.Count == 2, "E2 local scope and common policy");
            var slow = new StatusEffectDefinition(EffectSource.MageTower, 8, 23, StatusType.Slow,
                EffectLifetime.Timed, Second, StackScope.PerSource, StackPolicy.Ignore);
            effects.Apply(slow, 1);
            Check(effects.Apply(slow, 2) == 0, "E2 common scope and local policy");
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
            effects.ApplyControl(StatusType.Slow, 2 * Second, .5m, 1, EffectSource.JobSkill, 7, 0);
            effects.ApplyControl(StatusType.Slow, Second, .1m, 2, EffectSource.JobSkill, 9, 1);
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
                effects.ApplyPassive(EffectSource.PartyAura, 3, 1, 0, .2m);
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
            a.Effects.Apply(Periodic(Second, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, 20)), 0);
            a.Effects.Apply(Periodic(Second, StatusEffectAction.Stat(CombatStat.MaxHP, StatOperation.Flat, 40)), 1);
            a.Tick(Second);
            Check(notifications == 3 && a.Health.CurrentHP == 100, "H1 simultaneous expiry once");
            bool rejected = false;
            try
            {
                a.Effects.Apply(Temporary(Second, StatusEffectAction.Stat(CombatStat.Attack, StatOperation.Flat, long.MaxValue)), 0);
            }
            catch (OverflowException) { rejected = true; }
            Check(rejected && a.Effects.ActiveEffects.Count == 0 && a.Stats.Final.Attack == 100 &&
                a.Health.CurrentHP == 100 && notifications == 3, "S2 temporary overflow rollback");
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
            unit.Effects.ApplyPassive(EffectSource.PartyAura, 1, 0, .1m, .2m);
            Check(stats.Permanent.Attack == 105, "S2 existing attack");
            unit.Effects.ApplyPassive(EffectSource.Passive, 1, 0, 5, 10);
            Check(stats.Final.Attack == 112 && stats.Final.MaxHP == 4181715333L && !stats.SetInput(input), "S2 HP and unchanged input");
            var candidate = input;
            candidate.EquipmentAttack = 50;
            Check(stats.Preview(candidate).Attack == 127 && stats.Final.Attack == 112, "S2 preview");
            var wide = new Combatant();
            wide.Initialize(input);
            wide.Effects.ApplyPassive(EffectSource.Passive, 1, 0, -1, 0);
            candidate = new CombatStatInput { Attack = long.MaxValue, EquipmentAttack = 1 };
            Check(wide.Stats.Preview(candidate).Attack == long.MaxValue, "S2 widen before addition");

            bool rejected = false;
            try { stats.SetInput(candidate); }
            catch (OverflowException) { rejected = true; }
            Check(rejected && stats.Final.Attack == 112 && stats.Input.Attack == 30, "S2 overflow is atomic");

            stats = new CombatStats();
            input = new CombatStatInput { MaxHP = 100, HealthLevel = 1, CriticalChance = -5, CriticalDamage = 150 };
            stats.SetInput(input);
            var modifiers = new[]
            {
                new StatModifier(1, CombatStat.MaxHP, StatOperation.PercentAdd, .20m, true),
                new StatModifier(2, CombatStat.MaxHP, StatOperation.Flat, 20),
                new StatModifier(2, CombatStat.MaxHP, StatOperation.PercentAdd, .20m),
                new StatModifier(3, CombatStat.MaxHP, StatOperation.PercentAdd, -.10m),
                new StatModifier(3, CombatStat.CriticalDamage, StatOperation.Flat, 20)
            };
            stats.ReplaceModifiers(modifiers, true);
            Check(stats.Permanent.MaxHP == 123 && stats.Final.MaxHP == 162 && stats.Final.CriticalDamage == 170, "S1 order, D2 points");
            modifiers[0] = new StatModifier(1, CombatStat.MaxHP, StatOperation.PercentAdd, .10m, true);
            stats.ReplaceModifiers(modifiers, true);
            Check(stats.Permanent.MaxHP == 113 && stats.Final.MaxHP == 149, "S1 aura change");
            modifiers[0] = new StatModifier(1, CombatStat.MaxHP, StatOperation.PercentAdd, .20m, true);
            stats.ReplaceModifiers(modifiers, true);
            stats.ReplaceModifiers(new[] { modifiers[0] }, false);
            Check(stats.Final.MaxHP == 123 && stats.Final.CriticalChance == -5, "S1 removal and raw chance");

            var hit = new AttackSnapshot(100, 1, 10, 150);
            Check(DamageCalculator.Calculate(hit, 0, 10).Damage == 100 && DamageCalculator.Calculate(hit, 1000, 10).Damage == 50 &&
                DamageCalculator.Calculate(hit, 0, 9).Damage == 150 && DamageCalculator.Calculate(hit, 1000, 9).Damage == 75, "D1");
            Check(DamageCalculator.Calculate(new AttackSnapshot(3, 1, 0, 150), 200, 0).Damage == 3 &&
                DamageCalculator.Calculate(new AttackSnapshot(1, .1m, 0, 150), long.MaxValue, 0).Damage == 1, "D1 rounding");
            foreach (int chance in new[] { -5, 0, 100, 120 })
            {
                input.CriticalChance = chance;
                stats.SetInput(input);
                var result = DamageCalculator.Calculate(new AttackSnapshot(100, 1, stats.Final.CriticalChance, 170), -5, chance <= 0 ? 0 : 99.99m);
                Check(stats.Final.CriticalChance == chance && result.IsCritical == (chance > 0) &&
                    result.Damage == (chance > 0 ? 170UL : 100UL), "D2");
            }
            rejected = false;
            try { stats.ReplaceModifiers(new[] { new StatModifier(4, CombatStat.CriticalChance, StatOperation.PercentAdd, .1m) }, false); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "D2 only percentage points");
            Check(!DamageCalculator.Calculate(new AttackSnapshot(100, 1, 120, 150, true), 0, 0).IsCritical, "D2 monster");
            input.Attack = 150;
            stats.SetInput(input);
            hit = new AttackSnapshot(stats.Final.Attack, 1, 10, 150);
            input.Attack = 100;
            stats.SetInput(input);
            Check(DamageCalculator.Calculate(hit, 1000, 70).Damage == 75 &&
                DamageCalculator.Calculate(hit, 0, 2).IsCritical && !DamageCalculator.Calculate(hit, 0, 70).IsCritical &&
                DamageCalculator.Calculate(hit, 0, 9).IsCritical, "D3 snapshot and rolls");
            Check(DamageCalculator.Calculate(new AttackSnapshot(105, .5m, 100, 150), 0, 0).Damage == 79, "D5 calculation only");
            Check(DamageCalculator.Calculate(new AttackSnapshot(long.MaxValue, 1, 100, 150), 1000, 0).Damage == 6917529027641081855UL &&
                new DamageResult(ulong.MaxValue, false).Damage == ulong.MaxValue, "D1 large inputs");
            CheckRulesAndLifecycle();
            CheckTime();
            CheckAssignedPeriods();
            CheckSuppression();
            CheckBatch();
            CheckReentry();
            CheckHits();
            CheckHealth();
            CheckHealthEvents();
            return "S1/S2 D1-D3 D5 arithmetic H1-H2 E1-E6 core passed";
        }
    }
}
#endif
