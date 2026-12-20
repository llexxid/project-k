using System;
using System.Numerics;

namespace KingdomIdle.Combat
{
    public sealed class Health
    {
        private readonly CombatStats _stats;
        private int _initialExtraHP;

        internal Health(CombatStats stats) => _stats = stats;

        public long CurrentHP { get; private set; }
        public long ShieldHP { get; private set; }
        public int ExtraHP { get; private set; }
        public bool IsDead => _stats.Final.MaxHP > 0 && CurrentHP == 0;
        public float Ratio => _stats.Final.MaxHP == 0 ? 0f :
            (float)(((double)CurrentHP + ExtraHP) / ((double)_stats.Final.MaxHP + _initialExtraHP));

        // 추가 체력 초기량도 체력 바의 분모를 바꾼다.
        internal (long current, long maximum, int extra, int initialExtra) Values =>
            (CurrentHP, _stats.Final.MaxHP, ExtraHP, _initialExtraHP);

        internal void Reset(int extraHP)
        {
            _initialExtraHP = extraHP;
            Restore();
        }

        internal void Restore()
        {
            CurrentHP = _stats.Final.MaxHP;
            ExtraHP = _initialExtraHP;
            ShieldHP = 0;
        }

        internal void AdjustMaximum(long previous, bool proportional)
        {
            long next = _stats.Final.MaxHP;
            if (CurrentHP == 0 || previous == next) return;
            if (!proportional)
            {
                CurrentHP = Math.Min(CurrentHP, next);
                return;
            }

            // 보통은 decimal로 정확히 계산한다. 큰 체력끼리 곱할 때만 정수 연산으로 범위와 반올림을 보장한다.
            if (previous <= 100_000_000_000_000L && next <= 100_000_000_000_000L)
            {
                decimal numerator = (decimal)CurrentHP * next + previous / 2;
                CurrentHP = (long)((numerator - numerator % previous) / previous);
            }
            else
            {
                CurrentHP = (long)(((BigInteger)CurrentHP * next + previous / 2) / previous);
            }
            CurrentHP = Math.Max(1L, CurrentHP);
        }

        internal void Heal(long amount)
        {
            if (CurrentHP > 0 && amount > 0)
            {
                decimal received = amount * (1m + _stats.Input.Relics.Healing);
                CurrentHP += (long)Math.Min(decimal.Round(received, 0, MidpointRounding.AwayFromZero), _stats.Final.MaxHP - CurrentHP);
            }
        }

        internal void GrantShield(long amount)
        {
            if (CurrentHP > 0) ShieldHP = Math.Max(ShieldHP, amount);
        }

        internal void ClearShield() => ShieldHP = 0;

        internal void Absorb(ulong damage)
        {
            ulong shield = Math.Min(damage, (ulong)ShieldHP);
            ShieldHP -= (long)shield;
            damage -= shield;

            ulong extra = Math.Min(damage, (ulong)ExtraHP);
            ExtraHP -= (int)extra;
            damage -= extra;

            CurrentHP = damage >= (ulong)CurrentHP ? 0 : CurrentHP - (long)damage;
        }
    }
}
