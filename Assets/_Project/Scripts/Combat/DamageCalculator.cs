using System;
using KingdomIdle.Balance;

namespace KingdomIdle.Combat
{
    public readonly struct AttackSnapshot
    {
        public readonly long Power;
        public readonly decimal Coefficient, CriticalChance, CriticalDamage;
        public readonly bool IsMonster;

        public AttackSnapshot(long power, decimal coefficient, decimal criticalChance, decimal criticalDamage, bool isMonster = false)
        {
            Power = power;
            Coefficient = coefficient;
            CriticalChance = criticalChance;
            CriticalDamage = criticalDamage;
            IsMonster = isMonster;
        }
    }

    public readonly struct DamageResult
    {
        public readonly ulong Damage;
        public readonly bool IsCritical;

        public DamageResult(ulong damage, bool isCritical)
        {
            Damage = damage;
            IsCritical = isCritical;
        }
    }

    public static class DamageCalculator
    {
        private const decimal DefenseScale = 1000m;

        public static DamageResult Calculate(in AttackSnapshot attack, long defense, decimal roll)
        {
            if (roll < 0 || roll >= 100) throw new ArgumentOutOfRangeException(nameof(roll));
            // 난수가 [0, 100) 범위이므로 원래 확률과 비교해도 판정 시 0~100으로 제한한 결과와 같다.
            bool critical = !attack.IsMonster && roll < attack.CriticalChance;
            decimal multiplier = critical ? attack.CriticalDamage / 100m : 1m;
            // 원피해 3, 방어력 200에서 정확히 2.5를 얻도록 마지막에 나눈다.
            decimal numerator = attack.Power * attack.Coefficient * DefenseScale * multiplier;
            long damage = BalanceMath.Round(numerator / (DefenseScale + Math.Max(0L, defense)));
            return new DamageResult((ulong)Math.Max(1L, damage), critical);
        }
    }
}
