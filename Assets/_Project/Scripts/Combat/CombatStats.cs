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
        Attack,         // 공격력
        MaxHP,          // 최대 체력
        Defense,        // 피해를 줄이는 방어력
        CriticalChance, // 치명타 확률
        CriticalDamage, // 치명타 피해량
        MoveSpeed,      // 이동 속도
        AttackInterval  // 기본 공격 간격
    }

    public enum StatOperation
    {
        Flat,            // 배율을 곱하기 전 고정값 가산
        PercentAdd,      // 현재 배율에 합산
        PercentMultiply, // 독립 배율 곱 적용
        AttackSpeedPercentAdd // 공속 증감률. 공격 간격을 속도 배율로 나눈다.
        //계산식 = (플레이어 고정 스탯 + Flat ) * (피해량 증가 등 곱 배수 + PercentAdd) * 치명타피해 * PercentMultiply_1 * PercentMultiply_2.....
    }

    public readonly struct StatModifier
    {
        public readonly long InstanceId;
        public readonly CombatStat Stat;
        public readonly StatOperation Operation;
        public readonly decimal Value;
        public readonly bool Permanent;
        internal readonly bool Profile, Final, SingleAction;

        internal static void Validate(CombatStat stat, StatOperation operation)
        {
            if (stat < CombatStat.Attack || stat > CombatStat.AttackInterval)
                throw new ArgumentOutOfRangeException(nameof(stat));
            if (operation < StatOperation.Flat || operation > StatOperation.AttackSpeedPercentAdd)
                throw new ArgumentOutOfRangeException(nameof(operation));
            if (operation == StatOperation.AttackSpeedPercentAdd && stat != CombatStat.AttackInterval)
                throw new ArgumentException("공속 배율은 공격 간격에만 적용합니다.", nameof(operation));
            if ((stat == CombatStat.CriticalChance || stat == CombatStat.CriticalDamage) && operation != StatOperation.Flat)
                throw new ArgumentException("치명타 수치는 %p 단위로만 변경합니다.", nameof(operation));
        }

        public StatModifier(long instanceId, CombatStat stat, StatOperation operation, decimal value, bool permanent = false)
            : this(instanceId, stat, operation, value, permanent, permanent, true)
        {
            Validate(stat, operation);
        }

        internal StatModifier(StatusEffectInstance item, in StatusEffectAction action)
            : this(item.InstanceId, action.Target, action.Operation, action.Value,
                item.Permanent, item.ProfileSelected, item.Selected, item.Definition.Actions.Count == 1)
        {
        }

        private StatModifier(long instanceId, CombatStat stat, StatOperation operation, decimal value,
            bool permanent, bool profile, bool final, bool singleAction = true)
        {
            InstanceId = instanceId;
            Stat = stat;
            Operation = operation;
            Value = value;
            Permanent = permanent;
            Profile = profile;
            Final = final;
            SingleAction = singleAction;
        }
    }

    public sealed class CombatStats
    {
        private CombatStatInput _input;
        public ref readonly CombatStatInput Input => ref _input;
        public CombatStatValues Profile { get; private set; } //전투력에 표기되는 스탯(기본스탯 + 강화 + 장비 + 패시브 + 오라 등 상시 적용되는 효과)
        public CombatStatValues Final { get; private set; } //실제 전투 로직에 사용되는 스탯, 상시 / 일시 스탯변동 전부 적용

        internal struct Terms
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

        internal struct Totals
        {
            public Terms Attack, MaxHP, Defense, Speed, Interval;
            public decimal Chance, Damage;
            private decimal _attackReduction, _speedReduction, _speedBonus;

            public void Add(in StatModifier modifier)
            {
                switch (modifier.Stat)
                {
                    case CombatStat.Attack:
                        // 복합 효과의 비용은 일반 감소 상한에 포함하지 않는다.
                        if (modifier.SingleAction && modifier.Operation == StatOperation.PercentAdd && modifier.Value < 0)
                            _attackReduction = Math.Max(-.5m, _attackReduction + modifier.Value);
                        else Attack.Add(modifier);
                        break;
                    case CombatStat.MaxHP: MaxHP.Add(modifier); break;
                    case CombatStat.Defense: Defense.Add(modifier); break;
                    case CombatStat.CriticalChance: Chance += modifier.Value; break;
                    case CombatStat.CriticalDamage: Damage += modifier.Value; break;
                    case CombatStat.MoveSpeed: Speed.Add(modifier); break;
                    case CombatStat.AttackInterval:
                        if (modifier.Operation != StatOperation.AttackSpeedPercentAdd) Interval.Add(modifier);
                        else if (modifier.Value < 0) _speedReduction = Math.Max(-.2m, _speedReduction + modifier.Value);
                        else _speedBonus += modifier.Value;
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(modifier));
                }
            }

            public CombatStatValues Evaluate(in CombatStatInput input)
            {
                var attackTerms = Attack;
                attackTerms.Rate += _attackReduction;
                long attack = attackTerms.Grow((decimal)input.Attack + input.EquipmentAttack,
                    input.AttackLevel, input.Relics.Attack, input);
                long hp = MaxHP.Grow((decimal)input.MaxHP + input.EquipmentHealth,
                    input.HealthLevel, input.Relics.Health, input);
                float interval = Interval.Apply(input.AttackInterval);
                interval /= (float)(1m + _speedReduction + _speedBonus);
                long defense = BalanceMath.Round(Math.Max(0m, Defense.Apply((decimal)input.Defense)));
                return new CombatStatValues(attack, hp, defense,
                    input.IsMonster ? 0m : input.CriticalChance + Chance, input.CriticalDamage + Damage,
                    Speed.Apply(input.MoveSpeed), input.IsMonster ? Math.Max(.7f, interval) : interval);
            }
        }

        private Totals _permanent;

        public CombatStatValues Preview(in CombatStatInput candidate) => _permanent.Evaluate(candidate);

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

        internal void ValidateActivation(IReadOnlyList<StatModifier> modifiers, long candidate, long winner, bool profile)
        {
            Totals totals = default;
            for (int i = 0; i < modifiers.Count; i++)
            {
                var modifier = modifiers[i];
                if (modifier.InstanceId == winner) continue;
                if (modifier.InstanceId == candidate || (profile ? modifier.Profile : modifier.Final))
                    totals.Add(modifier);
            }
            totals.Evaluate(Input);
        }

        // 출처는 효과에만 보관한다. 한 묶음의 변경을 모두 계산한 뒤에만 캐시를 교체한다.
        internal bool ReplaceModifiers(IReadOnlyList<StatModifier> active, bool permanentChanged)
        {
            Totals permanent = permanentChanged ? default : _permanent;
            Totals all = default;
            bool differentSources = false;
            for (int i = 0; i < active.Count; i++)
            {
                var modifier = active[i];
                if (modifier.Profile != modifier.Final) differentSources = true;
                if (permanentChanged && modifier.Profile) permanent.Add(modifier);
                if (modifier.Final) all.Add(modifier);
            }
            return Commit(Input, permanent, all, differentSources, permanentChanged);
        }

        private bool Commit(in CombatStatInput input, in Totals permanent, in Totals all, bool differentSources, bool permanentChanged)
        {
            var next = permanentChanged ? permanent.Evaluate(input) : Profile;
            var final = differentSources ? all.Evaluate(input) : next;
            bool changed = !next.SameValues(Profile) || !final.SameValues(Final);
            _input = input;
            _permanent = permanent;
            Profile = next;
            Final = final;
            return changed;
        }
    }
}
