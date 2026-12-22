using System;
using System.Collections.Generic;

namespace KingdomIdle.Combat
{
    // 같은 스킬 번호라도 전직·마탑·편성·개인 출처를 구별한다.
    public enum EffectSource
    {
        JobSkill, //플레이어 스킬
        MageTower, //마탑 스킬
        PartyAura, //직업 오라
        Passive //패시브 스킬
    }
    // 상태이상의 종류
    public enum StatusType
    {
        None,
        Stun,
        Slow,
        Taunt,
        Shield,
        Poison
    }
    public enum EffectLifetime
    {
        Timed, //시간제
        WhileAssigned, //상시 효과(시전자가 죽어도 유지) ex. 오라...
        WhileSourceAlive //시전자가 생존시 지속
    }
    /// <summary>
    /// 스킬 시전 시 중복으로 처리하는 범위
    /// </summary>
    public enum StackScope
    {
        None,
        BySkillEffect, // 스킬 ID가 같으면 중복으로 처리
        PerSource, // 스킬 ID 동일 + 시전자ID가 같으면 중복으로 처리
        ByStatusType, //StatusType이 같으면 중복으로 처리
        Group //따로 중복처리를 해야할 스킬에서만 사용
    }
    /// <summary>
    /// 중복 스킬 시전 시 처리방식
    /// </summary>
    public enum StackPolicy
    {
        None,            // 개별 정의의 정책 사용
        Ignore,          // 새로 들어온 스킬을 무시함
        RefreshDuration, // 기존 스킬을 유지하고 지속시간만 갱신
        Independent,     // 별개의 스킬로 처리
        Strongest,       // 가장 큰 수치만 활성화
        AddStack,          // 후속 : 중첩 수 증가
        Replace,           // 후속 : 최근 시전된 스킬로 갱신
        ReplaceIfStronger  // 후속 : 더 강한 수치의 효과가 들어올 때만 갱신
    }

    //비트플래그 연산
    [Flags]
    public enum CombatState { None = 0, Stun = 1, Slow = 2, Taunt = 4, Shield = 8, Poison = 16 }
    [Flags]
    public enum ControlRestriction { None = 0, Move = 1, Attack = 2, Skill = 4 }

    [Serializable]
    public struct StatusEffectRule
    {
        public StackScope Scope;
        public StackPolicy Policy;

        public StatusEffectRule(StackScope scope, StackPolicy policy)
        {
            Scope = scope;
            Policy = policy;
        }

        internal StatusEffectRule Resolve(StackScope scope, StackPolicy policy)
        {
            if (Scope != StackScope.None) scope = Scope;
            if (Policy != StackPolicy.None) policy = Policy;
            if (scope == StackScope.None) scope = StackScope.Group;
            if (policy == StackPolicy.None) policy = StackPolicy.Independent;
            if (scope < StackScope.BySkillEffect || scope > StackScope.Group ||
                policy < StackPolicy.Ignore || policy > StackPolicy.Strongest ||
                (scope == StackScope.Group && policy != StackPolicy.Independent))
                throw new ArgumentException($"지원하지 않는 효과 중복 규칙 {scope}/{policy}");
            return new StatusEffectRule(scope, policy);
        }
    }

    // 피해와 회복은 행동별 주기를 갖는다. 나머지는 활성 구간의 기여다.
    public enum EffectActionKind { Stat, Restrict, Damage, Heal, Shield }

    public readonly struct StatusEffectAction
    {
        public readonly EffectActionKind Kind;
        public readonly CombatStat Target;
        public readonly StatOperation Operation;
        public readonly decimal Value;
        public readonly ControlRestriction Restrictions;
        public readonly long IntervalUs;
        public readonly AttackSnapshot Attack;

        private StatusEffectAction(EffectActionKind kind, long interval = 0, decimal value = 0,
            CombatStat target = default, StatOperation operation = default, ControlRestriction restrictions = default,
            AttackSnapshot attack = default)
        {
            if ((kind == EffectActionKind.Damage || kind == EffectActionKind.Heal) && interval <= 0)
                throw new ArgumentOutOfRangeException(nameof(interval));
            Kind = kind;
            IntervalUs = interval;
            Value = value;
            Target = target;
            Operation = operation;
            Restrictions = restrictions;
            Attack = attack;
        }

        public static StatusEffectAction Stat(CombatStat target, StatOperation operation, decimal value) =>
            new(EffectActionKind.Stat, value: value, target: target, operation: operation);
        public static StatusEffectAction Restrict(ControlRestriction mask) => new(EffectActionKind.Restrict, restrictions: mask);
        public static StatusEffectAction Damage(long intervalUs, in AttackSnapshot attack) =>
            new(EffectActionKind.Damage, intervalUs, attack: attack);
        public static StatusEffectAction Heal(long intervalUs, long amount) => new(EffectActionKind.Heal, intervalUs, amount);
        internal static StatusEffectAction Shield(long amount) => new(EffectActionKind.Shield, value: amount);
    }

    public sealed class StatusEffectDefinition
    {
        public readonly EffectSource SourceKind;
        public readonly int SkillId, EffectKey;
        public readonly StatusType Status;
        public readonly EffectLifetime Lifetime;
        public readonly long DurationUs;
        public readonly StackScope Scope;
        public readonly StackPolicy Policy;
        public readonly IReadOnlyList<StatusEffectAction> Actions;

        public StatusEffectDefinition(EffectSource sourceKind, int skillId, int effectKey, StatusType status,
            EffectLifetime lifetime, long durationUs, StackScope scope, StackPolicy policy, params StatusEffectAction[] actions)
        {
            if (lifetime == EffectLifetime.Timed && durationUs <= 0)
                throw new ArgumentOutOfRangeException(nameof(durationUs));
            SourceKind = sourceKind;
            SkillId = skillId;
            EffectKey = effectKey;
            Status = status;
            Lifetime = lifetime;
            DurationUs = durationUs;
            Scope = scope;
            Policy = policy;
            Actions = Array.AsReadOnly((StatusEffectAction[])actions.Clone());
        }
    }

    public sealed class StatusEffectInstance
    {
        public readonly StatusEffectDefinition Definition;
        public readonly long InstanceId, SourceId;
        public readonly int SourceGeneration;
        public readonly decimal Strength;
        public readonly int Style;
        public readonly StackScope Scope;
        public readonly StackPolicy Policy;
        public int SkillId => Definition.SkillId;
        public EffectSource SourceKind => Definition.SourceKind;
        public int EffectKey => Definition.EffectKey;
        public StatusType Status => Definition.Status;
        public bool Permanent => Definition.Lifetime == EffectLifetime.WhileAssigned;
        public long ExpiresUs { get; internal set; }
        public bool Active { get; internal set; }

        internal readonly long[] Next;
        internal bool Removed, Selected;
        internal int Life;

        internal StatusEffectInstance(StatusEffectDefinition definition, long id, long sourceId, int generation,
            int life, StatusEffectRule rule, decimal strength, int style, long now)
        {
            Definition = definition;
            InstanceId = id;
            SourceId = sourceId;
            SourceGeneration = generation;
            Life = life;
            Scope = rule.Scope;
            Policy = rule.Policy;
            Strength = strength;
            Style = style;
            ExpiresUs = definition.Lifetime == EffectLifetime.Timed ? checked(now + definition.DurationUs) : long.MaxValue;
            for (int i = 0; i < definition.Actions.Count; i++)
            {
                var interval = definition.Actions[i].IntervalUs;
                if (interval == 0) continue;
                Next ??= new long[definition.Actions.Count];
                Next[i] = checked(now + interval);
            }
        }
    }
}
