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
            input.HealthAura = .2m;
            actor.SetInput(input);
            actor.SetInput(input);
            Check(health.CurrentHP == 600 && actor.Stats.Final.MaxHP == 1200 && changes == 1, "H1 permanent");
            var invalid = new CombatStatInput { MaxHP = long.MaxValue, EquipmentHealth = 1 };
            bool rejected = false;
            try { actor.SetInput(invalid); }
            catch (OverflowException) { rejected = true; }
            Check(rejected && changes == 1 && health.CurrentHP == 600 && actor.Stats.Final.MaxHP == 1200, "H1 overflow");
            input.HealthAura = 0;
            actor.SetInput(input);
            var bonus = new[] { new StatModifier(1, CombatStat.MaxHP, StatOperation.PercentAdd, .2m) };
            actor.ReplaceModifiers(bonus, false);
            Check(health.CurrentHP == 720, "H1 temporary");
            actor.Heal(180);
            actor.ReplaceModifiers(Array.Empty<StatModifier>(), false);
            Check(health.CurrentHP == 750, "H1 temporary removal");
            actor.GrantShield(100);
            Check(Hit(40) && health.ShieldHP == 60 && health.CurrentHP == 750, "H1 full shield");
            actor.GrantShield(40);
            Check(health.ShieldHP == 60, "H1 shield retained");
            actor.GrantShield(100);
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
            actor.ReplaceModifiers(new[] { new StatModifier(1, CombatStat.MaxHP, StatOperation.Flat, -1) }, false);
            Check(health.CurrentHP == long.MaxValue - 2, "H1 large ratio");
            actor.Revive();
            Check(health.CurrentHP == long.MaxValue, "H1 revive clears temporary");
            actor.GrantShield(long.MaxValue);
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
            actor.GrantShield(20);
            Check(Hit(20) && notices == 1 && ratio == 1f && hits == 1, "H1 shield only");
            Check(Hit(40) && notices == 2 && ratio == .6f, "H1 damage notice");
            actor.Heal(20);
            Check(notices == 3 && ratio == .8f, "H1 heal notice");
            input.MaxHP = 160;
            actor.SetInput(input);
            actor.SetInput(input);
            Check(notices == 4 && ratio == .5f, "H1 maximum notice");
            var modifiers = new[] { new StatModifier(1, CombatStat.MaxHP, StatOperation.Flat, 40) };
            actor.ReplaceModifiers(modifiers, false);
            actor.ReplaceModifiers(modifiers, false);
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

        public static string Run()
        {
            var stats = new CombatStats();
            var input = new CombatStatInput
            {
                Attack = 30, EquipmentAttack = 40, MaxHP = 200, EquipmentHealth = 2000000,
                AttackLevel = 10, HealthLevel = 300, AttackAura = .1m, HealthAura = .2m,
                AccountLevel = 10, ReincarnationLevel = 5, CriticalChance = 10, CriticalDamage = 150
            };
            Check(stats.SetInput(input) && stats.Permanent.Attack == 105, "S2 existing attack");
            input.PassiveAttack = 5;
            input.PassiveHealth = 10;
            stats.SetInput(input);
            Check(stats.Final.Attack == 112 && stats.Final.MaxHP == 4181715333L && !stats.SetInput(input), "S2 HP and unchanged input");
            var candidate = input;
            candidate.EquipmentAttack = 50;
            Check(stats.Preview(candidate).Attack == 127 && stats.Final.Attack == 112, "S2 preview");
            candidate = new CombatStatInput { Attack = long.MaxValue, EquipmentAttack = 1, PassiveAttack = -1 };
            Check(stats.Preview(candidate).Attack == long.MaxValue, "S2 widen before addition");
            candidate.PassiveAttack = 0;
            bool rejected = false;
            try { stats.SetInput(candidate); }
            catch (OverflowException) { rejected = true; }
            Check(rejected && stats.Final.Attack == 112 && stats.Input.Attack == 30, "S2 overflow is atomic");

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
            CheckHits();
            CheckHealth();
            CheckHealthEvents();
            return "S1/S2 D1-D3 D5 arithmetic H1 health events passed";
        }
    }
}
#endif
