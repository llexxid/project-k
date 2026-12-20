using System;
using System.Collections.Generic;
using KingdomIdle.Balance;

namespace KingdomIdle.Combat
{
    public struct CombatStatInput
    {
        public long Attack, MaxHP, Defense;
        public int EquipmentAttack, EquipmentHealth;
        public (decimal Attack, decimal Health, decimal Healing) Relics;
        public int AttackLevel, HealthLevel, AccountLevel, ReincarnationLevel;
        public decimal CriticalChance, CriticalDamage;
        public float MoveSpeed, AttackInterval;
        public bool IsMonster;

        internal bool SameInput(in CombatStatInput other) =>
            Attack == other.Attack && MaxHP == other.MaxHP && Defense == other.Defense &&
            Relics == other.Relics &&
            EquipmentAttack == other.EquipmentAttack && EquipmentHealth == other.EquipmentHealth &&
            AttackLevel == other.AttackLevel && HealthLevel == other.HealthLevel &&
            AccountLevel == other.AccountLevel && ReincarnationLevel == other.ReincarnationLevel &&
            CriticalChance == other.CriticalChance && CriticalDamage == other.CriticalDamage &&
            MoveSpeed == other.MoveSpeed && AttackInterval == other.AttackInterval && IsMonster == other.IsMonster;
    }

    public readonly struct CombatStatValues
    {
        public readonly long Attack, MaxHP, Defense;
        public readonly decimal CriticalChance, CriticalDamage;
        public readonly float MoveSpeed, AttackInterval;

        internal CombatStatValues(long attack, long maxHP, long defense, decimal criticalChance,
            decimal criticalDamage, float moveSpeed, float attackInterval)
        {
            Attack = attack;
            MaxHP = maxHP;
            Defense = defense;
            CriticalChance = criticalChance;
            CriticalDamage = criticalDamage;
            MoveSpeed = moveSpeed;
            AttackInterval = attackInterval;
        }

        internal bool SameValues(in CombatStatValues other) =>
            Attack == other.Attack && MaxHP == other.MaxHP && Defense == other.Defense &&
            CriticalChance == other.CriticalChance && CriticalDamage == other.CriticalDamage &&
            MoveSpeed == other.MoveSpeed && AttackInterval == other.AttackInterval;
    }

    public enum CombatStat
    {
        Attack,         // 타격 계수 적용 전의 공격력
        MaxHP,          // 추가 체력과 보호막을 제외한 최대 체력
        Defense,        // 피격 시에만 하한 적용
        CriticalChance, // 표시용 원래 확률(%p)
        CriticalDamage, // 150이면 치명타 피해 1.5배
        MoveSpeed,      // 현재 감속을 적용한 이동속도
        AttackInterval  // 기본 공격 간격(초)
    }

    public enum StatOperation
    {
        Flat,            // 성장 배율을 곱하기 전 고정값 가산
        PercentAdd,      // 같은 단계의 비율 합산
        PercentMultiply  // 독립 배율 곱산
    }

    public readonly struct StatModifier
    {
        public readonly long InstanceId;
        public readonly CombatStat Stat;
        public readonly StatOperation Operation;
        public readonly decimal Value;
        public readonly bool Permanent;

        public StatModifier(long instanceId, CombatStat stat, StatOperation operation, decimal value, bool permanent = false)
        {
            InstanceId = instanceId;
            Stat = stat;
            Operation = operation;
            Value = value;
            Permanent = permanent;
        }
    }

    public sealed class CombatStats
    {
        private CombatStatInput _input;
        public ref readonly CombatStatInput Input => ref _input;
        public CombatStatValues Permanent { get; private set; }
        public CombatStatValues Final { get; private set; }

        private struct Terms
        {
            public decimal Flat, Aura, Rate;
            public decimal? Product;

            public void Add(in StatModifier modifier)
            {
                switch (modifier.Operation)
                {
                    case StatOperation.Flat: Flat += modifier.Value; break;
                    case StatOperation.PercentAdd:
                        if (modifier.Permanent) Aura += modifier.Value;
                        else Rate += modifier.Value;
                        break;
                    case StatOperation.PercentMultiply: Product = (Product ?? 1m) * modifier.Value; break;
                    default: throw new ArgumentOutOfRangeException(nameof(modifier));
                }
            }

            public decimal Apply(decimal basis) => (basis + Flat) * (1m + Aura + Rate) * (Product ?? 1m);

            public float Apply(float basis) => Flat == 0 && Aura == 0 && Rate == 0 && !Product.HasValue
                ? basis : (float)Apply((decimal)basis);

            public long Grow(decimal basis, int level, decimal relic, in CombatStatInput input) =>
                BalanceMath.ScaledStat(basis + Flat, level, Aura + relic, input.AccountLevel,
                    input.ReincarnationLevel, 1m + Rate, Product ?? 1m);
        }

        private struct Totals
        {
            public Terms Attack, MaxHP, Defense, Speed, Interval;
            public decimal Chance, Damage;

            public void Add(in StatModifier modifier)
            {
                if ((modifier.Stat == CombatStat.CriticalChance || modifier.Stat == CombatStat.CriticalDamage) &&
                    modifier.Operation != StatOperation.Flat)
                    throw new ArgumentException("치명타 수치는 %p 단위로만 변경합니다.", nameof(modifier));
                switch (modifier.Stat)
                {
                    case CombatStat.Attack: Attack.Add(modifier); break;
                    case CombatStat.MaxHP: MaxHP.Add(modifier); break;
                    case CombatStat.Defense: Defense.Add(modifier); break;
                    case CombatStat.CriticalChance: Chance += modifier.Value; break;
                    case CombatStat.CriticalDamage: Damage += modifier.Value; break;
                    case CombatStat.MoveSpeed: Speed.Add(modifier); break;
                    case CombatStat.AttackInterval: Interval.Add(modifier); break;
                    default: throw new ArgumentOutOfRangeException(nameof(modifier));
                }
            }

            public CombatStatValues Evaluate(in CombatStatInput input)
            {
                long attack = Attack.Grow((decimal)input.Attack + input.EquipmentAttack,
                    input.AttackLevel, input.Relics.Attack, input);
                long hp = MaxHP.Grow((decimal)input.MaxHP + input.EquipmentHealth,
                    input.HealthLevel, input.Relics.Health, input);
                float interval = Interval.Apply(input.AttackInterval);
                return new CombatStatValues(attack, hp, BalanceMath.Round(Defense.Apply((decimal)input.Defense)),
                    input.IsMonster ? 0m : input.CriticalChance + Chance, input.CriticalDamage + Damage,
                    Speed.Apply(input.MoveSpeed), input.IsMonster ? Math.Max(.7f, interval) : interval);
            }
        }

        private Totals _permanent, _all;
        private bool _hasTemporary;

        public CombatStatValues Preview(in CombatStatInput candidate) => _permanent.Evaluate(candidate);

        public CombatStatValues Preview(in CombatStatInput candidate, decimal attackAura, decimal healthAura)
        {
            var preview = _permanent;
            preview.Attack.Aura = attackAura;
            preview.MaxHP.Aura = healthAura;
            return preview.Evaluate(candidate);
        }

        public decimal PermanentFlat(CombatStat stat) => stat switch
        {
            CombatStat.Attack => _permanent.Attack.Flat,
            CombatStat.MaxHP => _permanent.MaxHP.Flat,
            _ => throw new ArgumentOutOfRangeException(nameof(stat))
        };

        public decimal PermanentRate(CombatStat stat) => stat switch
        {
            CombatStat.Attack => _permanent.Attack.Aura + Input.Relics.Attack,
            CombatStat.MaxHP => _permanent.MaxHP.Aura + Input.Relics.Health,
            _ => throw new ArgumentOutOfRangeException(nameof(stat))
        };

        // 같은 영구 변경 묶음에서 뒤의 입력은 앞에서 수정한 값을 이어받는다.
        internal void Stage(in CombatStatInput input) => _input = input;

        internal bool Reset(in CombatStatInput input) => Commit(input, default, default, false, true);

        internal bool SetInput(in CombatStatInput input) =>
            (Permanent.MaxHP == 0 || !input.SameInput(Input)) && Commit(input, _permanent, _all, _hasTemporary, true);

        // 출처는 효과에만 보관한다. 한 묶음의 변경을 모두 계산한 뒤에만 캐시를 교체한다.
        internal bool ReplaceModifiers(IReadOnlyList<StatModifier> active, bool permanentChanged)
        {
            Totals permanent = permanentChanged ? default : _permanent;
            Totals all = default;
            bool temporary = false;
            for (int i = 0; i < active.Count; i++)
            {
                var modifier = active[i];
                if (!modifier.Permanent) temporary = true;
                else if (permanentChanged) permanent.Add(modifier);
                all.Add(modifier);
            }
            return Commit(Input, permanent, all, temporary, permanentChanged);
        }

        private bool Commit(in CombatStatInput input, in Totals permanent, in Totals all, bool temporary, bool permanentChanged)
        {
            var next = permanentChanged ? permanent.Evaluate(input) : Permanent;
            var final = temporary ? all.Evaluate(input) : next;
            bool changed = !next.SameValues(Permanent) || !final.SameValues(Final);
            _input = input;
            _permanent = permanent;
            _all = all;
            _hasTemporary = temporary;
            Permanent = next;
            Final = final;
            return changed;
        }
    }
}
