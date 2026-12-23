using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.MageTower;

namespace KingdomIdle.Combat
{
    public static class SkillPower
    {
        // 한 시전에서 적 한 명에게 도달할 수 있는 예정 피해만 센다. 100% = 1.
        public static decimal Units(SkillSO skill, int awakening = 0, bool bloom = false)
        {
            if (skill == null || skill.Use != SkillUse.Active) return 0;
            var mage = skill as MageTowerSkillSO;
            var actions = mage != null ? mage.ActionsFor(bloom) : skill.actions;
            var schedule = mage != null ? new SkillExecution.Schedule(mage, bloom, awakening, 1) : default;
            decimal total = 0;
            List<Periodic> periodic = null;
            foreach (var action in actions)
            {
                if (!SkillExecution.Matches(action, 1) ||
                    action.target is SkillTarget.Self or SkillTarget.Ally or SkillTarget.Allies) continue;
                int count = SkillExecution.Count(action, mage, awakening);
                int salvo = mage != null && action.target == SkillTarget.Enemy ? action.salvoSize : 1;
                for (int i = 0; i < count; i++)
                {
                    float time = SkillExecution.TimeAt(action, i);
                    if (mage != null && action.duration > 0 && time >= action.duration) break;
                    foreach (var effect in action.effects)
                    {
                        if (effect.kind == SkillEffectKind.Damage)
                            total += salvo * (decimal)effect.value / 100m;
                        if (effect.kind != SkillEffectKind.Status || effect.status == null) continue;
                        foreach (var tick in effect.actions)
                        {
                            if (tick.kind != EffectActionKind.Damage) continue;
                            long interval = CombatMotion.DurationUs(tick.interval);
                            long duration = CombatMotion.DurationUs(effect.duration);
                            if (mage != null && action.delivery == Delivery.Area && action.duration > 0 && effect.endWithArea)
                                duration = Math.Min(duration, CombatMotion.DurationUs(action.duration) - CombatMotion.DurationUs(time));
                            if (interval <= 0 || duration <= 0) continue;
                            if (effect.status.policy == StackPolicy.Independent)
                            {
                                total += salvo * (decimal)tick.value / 100m * (duration / interval);
                                continue;
                            }
                            long start = CombatMotion.DurationUs(schedule.Origin(action) + time + action.flightTime + action.contactDelay);
                            periodic ??= new List<Periodic>();
                            periodic.Add(new Periodic(effect, start, duration, interval, (decimal)tick.value / 100m));
                        }
                    }
                }
            }
            if (periodic != null) total += PeriodicUnits(periodic);
            return total * (mage != null ? mage.Coefficient(bloom) : 1m);
        }

        readonly struct Periodic
        {
            public readonly StatusEffectSO Status;
            public readonly int Key;
            public readonly long Start, End, Interval;
            public readonly decimal Units;

            public Periodic(Effect effect, long start, long duration, long interval, decimal units)
            {
                Status = effect.status;
                Key = Status.policy is StackPolicy.Strongest or StackPolicy.Additive ? effect.effectKey : 0;
                Start = start;
                End = start + duration;
                Interval = interval;
                Units = units;
            }
        }

        static decimal PeriodicUnits(List<Periodic> applications)
        {
            decimal total = 0;
            foreach (var group in applications.GroupBy(x => (x.Status, x.Key)))
            {
                // 갱신 때 첫 적용의 주기와 다음 틱을 유지하고 만료 시각의 마지막 틱도 포함한다.
                Periodic first = default;
                long end = 0;
                foreach (var item in group.OrderBy(x => x.Start))
                {
                    if (item.Start >= end)
                    {
                        if (first.Interval > 0) total += first.Units * ((end - first.Start) / first.Interval);
                        first = item;
                        end = item.End;
                    }
                    else if (item.Status.policy != StackPolicy.Ignore)
                        end = item.Status.policy is StackPolicy.Strongest or StackPolicy.Additive ||
                            item.Status.status is StatusType.Slow or StatusType.Stun ? Math.Max(end, item.End) : item.End;
                }
                total += first.Units * ((end - first.Start) / first.Interval);
            }
            return total;
        }
    }
}
