using System;
using System.Collections.Generic;

namespace KingdomIdle.Combat
{
    public sealed class Combatant
    {
        public CombatStats Stats { get; } = new();
        public Health Health { get; }
        public event Action StatsChanged;
        public event Action HealthChanged;
        public event Action<DamageResult, bool> Damaged;

        private int _lifeVersion;

        public Combatant() => Health = new Health(Stats);

        public void Initialize(in CombatStatInput input, int extraHP = 0)
        {
            if (extraHP < 0) throw new ArgumentOutOfRangeException(nameof(extraHP));
            var previous = Health.Values;
            bool changed = Stats.Reset(input);
            _lifeVersion++;
            Health.Reset(extraHP);
            if (NotifyHealth(previous) && changed) StatsChanged?.Invoke();
        }

        public void SetInput(in CombatStatInput input)
        {
            var previous = Health.Values;
            if (previous.maximum == 0)
            {
                Initialize(input);
                return;
            }
            if (!Stats.SetInput(input)) return;
            Health.AdjustMaximum(previous.maximum, false);
            if (NotifyHealth(previous)) StatsChanged?.Invoke();
        }

        internal void ReplaceModifiers(IReadOnlyList<StatModifier> active, bool permanentChanged)
        {
            var previous = Health.Values;
            if (!Stats.ReplaceModifiers(active, permanentChanged)) return;
            Health.AdjustMaximum(previous.maximum, !permanentChanged);
            if (NotifyHealth(previous)) StatsChanged?.Invoke();
        }

        public void Revive()
        {
            var previous = Health.Values;
            bool changed = Stats.ClearTemporary();
            _lifeVersion++;
            Health.Restore();
            if (NotifyHealth(previous) && changed) StatsChanged?.Invoke();
        }

        public void Heal(long amount)
        {
            var previous = Health.Values;
            Health.Heal(amount);
            NotifyHealth(previous);
        }

        public void GrantShield(long amount) => Health.GrantShield(amount);
        public void ClearShield() => Health.ClearShield();

        public bool ApplyDamage(DamageResult hit)
        {
            if (Health.CurrentHP == 0) return false;
            var previous = Health.Values;
            Health.Absorb(hit.Damage);
            bool died = Health.IsDead;
            if (NotifyHealth(previous)) Damaged?.Invoke(hit, died);
            return !died;
        }

        // 체력 알림 도중 재할당·부활했다면 새 생명에 이전 이벤트를 전달하지 않는다.
        private bool NotifyHealth((long current, long maximum, int extra, int initialExtra) previous)
        {
            int version = _lifeVersion;
            if (previous != Health.Values) HealthChanged?.Invoke();
            return version == _lifeVersion;
        }
    }
}
