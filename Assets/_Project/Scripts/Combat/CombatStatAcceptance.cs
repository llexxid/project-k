#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;

namespace KingdomIdle.Combat
{
    internal static class CombatStatAcceptance
    {
        private const long Second = 1_000_000;

        private static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Combat stats: " + label);
        }

        internal static void Run()
        {
            var actor = new Combatant();
            var input = new CombatStatInput { Attack = 100, MaxHP = 100, Defense = 100, AttackInterval = 1 };
            actor.Initialize(input);
            var stats = actor.Stats;
            void Apply(int id, long duration, params StatusEffectAction[] actions) =>
                actor.Effects.Apply(new StatusEffectDefinition(EffectSource.JobSkill, id, 1, StatusType.None,
                    EffectDisposition.Neutral, EffectLifetime.Timed, duration, StackScope.BySkillEffect,
                    StackPolicy.Independent, actions), new EffectContext(id));
            StatusEffectAction Attack(decimal rate) =>
                StatusEffectAction.Stat(CombatStat.Attack, StatOperation.PercentAdd, rate);
            StatusEffectAction Speed(decimal rate) =>
                StatusEffectAction.Stat(CombatStat.AttackInterval, StatOperation.AttackSpeedPercentAdd, rate);

            Apply(1, Second, Attack(-.3m));
            Apply(2, 2 * Second, Attack(-.4m));
            Apply(3, 2 * Second, Attack(.3m));
            Check(stats.Final.Attack == 80 && stats.Profile.Attack == 100, "cap reductions before adding buffs");
            input.Relics = (.10m, .20m, 0m);
            actor.SetInput(input);
            Check(stats.Profile.Attack == 110 && stats.Final.Attack == 88 &&
                stats.Profile.MaxHP == 120 && stats.Final.MaxHP == 120,
                "relic growth precedes capped reductions and temporary buffs");
            input.Relics = default;
            actor.SetInput(input);
            Apply(4, Second, Attack(-.1m), StatusEffectAction.Stat(CombatStat.Defense, StatOperation.PercentAdd, .2m));
            Check(stats.Final.Attack == 70 && stats.Final.Defense == 120, "compound cost outside reduction cap");
            actor.Tick(Second);
            Check(stats.Final.Attack == 90 && stats.Final.Defense == 100, "remaining reduction after expiry");
            actor.Tick(2 * Second);
            Check(stats.Final.SameValues(stats.Profile), "temporary modifiers expired");

            Apply(5, Second, Speed(-.2m));
            Check(stats.Final.AttackInterval == 1.25f && stats.Profile.AttackInterval == 1, "speed divides interval");
            Apply(6, Second, Speed(-.1m));
            Apply(7, Second, Speed(.2m));
            Check(stats.Final.AttackInterval == 1, "speed cap before offset");
            Apply(8, Second, StatusEffectAction.Stat(CombatStat.AttackInterval, StatOperation.PercentAdd, .5m));
            Check(stats.Final.AttackInterval == 1.5f, "interval percentages keep their sign");
            actor.Tick(3 * Second);
            void DefenseDown(int id, decimal rate) =>
                actor.Effects.Apply(new StatusEffectDefinition(EffectSource.JobSkill, id, 1, StatusType.None,
                    EffectDisposition.Debuff, EffectLifetime.Timed, Second, StackScope.ByStatusType,
                    StackPolicy.Strongest, "defense", StatusEffectAction.Stat(CombatStat.Defense, StatOperation.PercentAdd, -rate)),
                    new EffectContext(id, strength: rate));
            DefenseDown(9, .3m);
            DefenseDown(13, .2m);
            Apply(10, Second, Attack(.1m), StatusEffectAction.Stat(CombatStat.Defense, StatOperation.PercentAdd, -.1m));
            Check(stats.Final.Defense == 60 && stats.Final.Attack == 110, "selected defense reduction and separate cost");
            Apply(11, Second, StatusEffectAction.Stat(CombatStat.Defense, StatOperation.Flat, -200));
            Check(stats.Final.Defense == 0 && stats.Profile.Defense == 100, "defense floor");

            input.IsMonster = true;
            actor.Initialize(input);
            Apply(12, Second, Speed(1m));
            Check(stats.Final.AttackInterval == .7f, "monster minimum interval");
            bool rejected = false;
            try { StatusEffectAction.Stat(CombatStat.Attack, StatOperation.AttackSpeedPercentAdd, .1m); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "speed operation requires attack interval");

            input.MoveSpeed = 2f;
            actor.Initialize(input);
            var effects = actor.Effects;
            effects.SetRules(default, new StatusEffectRule(StackScope.ByStatusType, StackPolicy.Strongest, "slow"), default, default);
            effects.Apply(StatusEffectDefinition.Slow(EffectSource.MageTower, 1, 1, 3 * Second, .3m),
                new EffectContext(0, strength: .3m));
            StatusEffectDefinition MonsterSlow() => new(EffectSource.MonsterSkill, 2000, 1, StatusType.Slow,
                EffectDisposition.Debuff, EffectLifetime.Timed, Second, StackScope.ByStatusType, StackPolicy.Strongest,
                "slow", StatusEffectAction.Stat(CombatStat.MoveSpeed, StatOperation.PercentMultiply, .2m));
            effects.Apply(MonsterSlow(), new EffectContext(1, 1, .8m));
            effects.Apply(MonsterSlow(), new EffectContext(1, 2, .8m));
            Check(stats.Final.MoveSpeed == .4f && effects.ActiveEffects.Count == 3,
                "shared slow rule competes with old casts and distinguishes reused monsters");
            actor.Tick(Second);
            Check(stats.Final.MoveSpeed == 1.4f, "old cast resumes after both monster slows expire");
        }
    }
}
#endif
