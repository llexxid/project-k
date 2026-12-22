using System;

namespace KingdomIdle.Combat
{
    public sealed class Combatant
    {
        public CombatStats Stats { get; } = new();
        public Health Health { get; }
        public StatusEffectController Effects { get; }
        public event Action StatsChanged;
        public event Action HealthChanged;
        public event Action<DamageResult, bool> Damaged;

        private static readonly Random CriticalRandom = new();
        private readonly Func<decimal> _rollCritical;
        internal int Life { get; private set; }
        private int _changeDepth, _changeId;
        private CombatStatInput _original;
        internal bool Changing => _changeDepth > 0;

        // 치명타 판정 검증 시에만 원하는 난수 값을 지정하기 위해 rollCritical을 주입한다.
        public Combatant(Func<decimal> rollCritical = null)
        {
            _rollCritical = rollCritical;
            Health = new Health(Stats);
            Effects = new StatusEffectController(this);
        }

        public void Tick(long nowUs) => Effects.Tick(nowUs);

        public AttackSnapshot CaptureAttack(decimal coefficient)
        {
            var stats = Stats.Final;
            return new AttackSnapshot(stats.Attack, coefficient, stats.CriticalChance, stats.CriticalDamage, Stats.Input.IsMonster);
        }

        public bool ApplyHit(in AttackSnapshot attack, out DamageResult result)
        {
            result = default;
            if (Health.CurrentHP == 0) return false;
            decimal roll = 0;
            if (!attack.IsMonster && attack.CriticalChance > 0 && attack.CriticalChance < 100)
                roll = _rollCritical?.Invoke() ?? CriticalRandom.Next(1_000_000) / 10_000m;
            result = DamageCalculator.Calculate(attack, Stats.Final.Defense, roll);
            return ApplyDamage(result);
        }

        public void Initialize(in CombatStatInput input, int extraHP = 0)
        {
            if (extraHP < 0) throw new ArgumentOutOfRangeException(nameof(extraHP));
            var previous = Health.Values;
            bool changed = Stats.Reset(input);
            Life++;
            _changeDepth = 0;
            _changeId++;
            bool effects = Effects.Reset();
            Health.Reset(extraHP);
            Publish(previous, changed, effects);
        }

        public void SetInput(in CombatStatInput input)
        {
            if (Changing) { Stats.Stage(input); return; }
            if (Stats.Final.MaxHP == 0) { Initialize(input); return; }
            if (Stats.Input.SameInput(input)) return;
            using (BeginPermanentChange()) Stats.Stage(input);
        }

        public readonly struct PermanentChange : IDisposable
        {
            private readonly Combatant _owner;
            private readonly int _changeId;
            internal PermanentChange(Combatant owner) { _owner = owner; _changeId = owner._changeId; }
            public void Dispose()
            {
                if (_owner != null && _owner._changeId == _changeId && _owner.Changing) _owner.EndPermanentChange();
            }
        }

        public PermanentChange BeginPermanentChange()
        {
            if (_changeDepth++ == 0)
            {
                _changeId++;
                _original = Stats.Input;
                Effects.BeginChange();
            }
            return new PermanentChange(this);
        }

        private void EndPermanentChange()
        {
            if (_changeDepth > 1) { _changeDepth--; return; }
            var previous = Health.Values;
            CommitPending(out bool changed, out bool effects);
            Publish(previous, changed, effects);
        }

        // 사망·부활 중에도 저장이 확정된 상시 변경을 잃지 않도록 기존 범위를 먼저 닫는다.
        private void CommitPending(out bool changed, out bool effects)
        {
            changed = effects = false;
            if (!Changing) return;
            _changeDepth = 0;
            long maximum = Stats.Final.MaxHP;
            effects = Effects.HasChanges;
            try
            {
                bool recheck = Effects.ActiveEffects.Count != 0 && !_original.SameInput(Stats.Input);
                if (effects || recheck) changed = Effects.Commit(true, recheck);
                else
                {
                    var input = Stats.Input;
                    Stats.Stage(_original);
                    changed = Stats.SetInput(input);
                }
            }
            catch
            {
                Stats.Stage(_original);
                Effects.Rollback();
                throw;
            }
            if (maximum == 0) Health.Restore();
            else if (changed) Health.AdjustMaximum(maximum, false);
            effects &= Effects.VisibleChanges;
        }

        public void Revive(long nowUs = 0)
        {
            var previous = Health.Values;
            CommitPending(out bool stats, out bool sources);
            Life++;
            bool effects = Effects.ClearTemporary(out bool changed, nowUs);
            Health.Restore();
            Publish(previous, changed || stats, effects || sources);
        }

        public void ClearTemporary()
        {
            var previous = Health.Values;
            CommitPending(out bool stats, out bool sources);
            long maximum = Stats.Final.MaxHP;
            bool effects = Effects.ClearTemporary(out bool changed);
            if (changed) Health.AdjustMaximum(maximum, true);
            Publish(previous, changed || stats, effects || sources);
        }

        public void Heal(long amount)
        {
            var previous = Health.Values;
            Health.Heal(amount);
            Publish(previous, false, false);
        }

        public bool ApplyDamage(DamageResult hit)
        {
            if (Health.CurrentHP == 0) return false;
            var previous = Health.Values;
            bool shield = Health.ShieldHP > 0;
            Health.Absorb(hit.Damage);
            bool died = Health.IsDead;
            bool stats = false, sources = false, changed = false;
            if (died) CommitPending(out stats, out sources);
            bool effects = died ? Effects.ClearTemporary(out changed) : shield && Effects.ConsumeShield();
            if (Publish(previous, changed || stats, effects || sources)) Damaged?.Invoke(hit, died);
            return !died;
        }

        internal void EffectsCommitted(long oldMaximum, bool changed, bool permanent)
        {
            var previous = Health.Values;
            previous.maximum = oldMaximum;
            if (changed) Health.AdjustMaximum(oldMaximum, !permanent);
            Publish(previous, changed, true);
        }

        // 알림 중 다른 생명으로 바뀌면 남은 이벤트를 전달하지 않는다.
        private bool Publish((long current, long maximum, int extra, int initialExtra) previous, bool stats, bool effects)
        {
            int version = Life;
            if (previous != Health.Values) HealthChanged?.Invoke();
            if (version == Life && stats) StatsChanged?.Invoke();
            if (version == Life && effects) Effects.Notify();
            return version == Life;
        }
    }
}
