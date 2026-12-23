using System;
using System.Collections.Generic;

namespace KingdomIdle.Combat
{
    // 같은 스킬 번호라도 전직·마탑·편성·개인 출처를 구별한다.
    public enum EffectSource
    {
        JobSkill = 0,     // 왕국군 전직 스킬
        MageTower = 1,    // 마탑 스킬
        PartyAura = 2,    // 편성에 따른 직업 오라
        Passive = 3,      // 개인 패시브
        MonsterSkill = 4  // 몬스터 스킬
    }

    public enum EffectDisposition
    {
        Neutral, // 중립 효과
        Buff,    // 이로운 효과
        Debuff   // 해로운 효과
    }

    public enum StatusType
    {
        None = 0,   // 상태 분류 없음
        Stun = 1,   // 이동·공격·스킬 제한
        Slow = 2,   // 이동 속도 감소
        Taunt = 3,  // 도발자 우선 공격
        Shield = 4, // 피해 흡수
        Poison = 5  // 주기 피해
    }

    public enum EffectLifetime
    {
        Timed = 0,           // 기간 만료까지 유지
        WhileAssigned = 1,   // 편성 중에는 사망해도 유지
        WhileSourceAlive = 2 // 시전자가 생존한 동안 유지
    }

    public enum StackScope
    {
        None = 0,          // 개별 정의 또는 기본 범위 사용
        BySkillEffect = 1, // 출처 종류·스킬·효과 키로 구분
        PerSource = 2,     // 같은 스킬 효과도 시전자별로 구분
        ByStatusType = 3,  // 같은 상태 종류끼리 비교
        Group = 4          // 현재 독립 등록만 지원
    }

    public enum StackPolicy
    {
        None = 0,             // 개별 정의 또는 기본 정책 사용
        Ignore = 1,           // 새 효과 무시
        RefreshDuration = 2,  // 기존 효과의 만료 시각만 갱신
        Independent = 3,      // 매번 독립 등록
        Strongest = 4,        // 가장 강한 후보 하나만 활성화
        AddStack = 5,         // 미지원, 중첩 수 증가
        Replace = 6,          // 미지원, 최근 효과로 교체
        ReplaceIfStronger = 7, // 미지원, 더 강한 효과로만 교체
        Additive = 8          // 독립 후보별 단일 감소치를 합산
    }

    // StatusType의 순서와 각 비트 위치를 일치시킨다.
    [Flags]
    public enum CombatState
    {
        None = 0,   // 활성 상태 없음
        Stun = 1,   // 기절 중
        Slow = 2,   // 감속 중
        Taunt = 4,  // 도발 중
        Shield = 8, // 보호막 유지 중
        Poison = 16 // 중독 중
    }

    [Flags]
    public enum ControlRestriction
    {
        None = 0,   // 행동 제한 없음
        Move = 1,   // 이동 금지
        Attack = 2, // 기본 공격 금지
        Skill = 4   // 스킬 사용 금지
    }

    public readonly struct EffectContext
    {
        public readonly long SourceId;
        public readonly int SourceGeneration;
        public readonly decimal Strength;
        public readonly int Style;

        public EffectContext(long sourceId, int sourceGeneration = 0, decimal strength = 0, int style = 0)
        {
            SourceId = sourceId;
            SourceGeneration = sourceGeneration;
            Strength = strength;
            Style = style;
        }
    }

    [Serializable]
    public struct StatusEffectRule
    {
        public StackScope Scope;
        public StackPolicy Policy;
        internal readonly string StatusGuid;

        public StatusEffectRule(StackScope scope, StackPolicy policy, string statusGuid = null)
        {
            Scope = scope;
            Policy = policy;
            StatusGuid = statusGuid;
        }

        internal StatusEffectRule Resolve(StackScope scope, StackPolicy policy)
        {
            if (Scope != StackScope.None) scope = Scope;
            if (Policy != StackPolicy.None) policy = Policy;
            if (scope == StackScope.None) scope = StackScope.Group;
            if (policy == StackPolicy.None) policy = StackPolicy.Independent;
            if (scope < StackScope.BySkillEffect || scope > StackScope.Group ||
                policy < StackPolicy.Ignore || (policy > StackPolicy.Strongest && policy != StackPolicy.Additive) ||
                (scope == StackScope.Group && policy != StackPolicy.Independent))
                throw new ArgumentException($"지원하지 않는 효과 중복 규칙 {scope}/{policy}");
            return new StatusEffectRule(scope, policy);
        }
    }

    // 피해와 회복은 행동별 주기를 갖는다. 나머지는 활성 구간의 기여다.
    public enum EffectActionKind
    {
        Stat = 0,     // 스탯 변경
        Restrict = 1, // 행동 제한
        Damage = 2,   // 주기 피해
        Heal = 3,     // 주기 회복
        Shield = 4    // 보호막 부여
    }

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
            if (kind == EffectActionKind.Stat) StatModifier.Validate(target, operation);
            if ((restrictions & ~(ControlRestriction.Move | ControlRestriction.Attack | ControlRestriction.Skill)) != 0)
                throw new ArgumentOutOfRangeException(nameof(restrictions));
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
        public readonly EffectDisposition Disposition;
        public readonly EffectLifetime Lifetime;
        public string StatusGuid { get; }
        public long DurationUs { get; private set; }
        public readonly StackScope Scope;
        public readonly StackPolicy Policy;
        public readonly IReadOnlyList<StatusEffectAction> Actions;
        internal readonly bool HasStat;
        private readonly int _slowAction = -1;

        private const ControlRestriction StunMask = ControlRestriction.Move | ControlRestriction.Attack | ControlRestriction.Skill;
        internal const decimal MaxSlow = .8m;

        internal bool SingleReduction => Actions.Count == 1 && Actions[0].Kind == EffectActionKind.Stat &&
            Actions[0].Value < 0 &&
            (Actions[0].Target == CombatStat.Attack && Actions[0].Operation == StatOperation.PercentAdd ||
             Actions[0].Target == CombatStat.AttackInterval && Actions[0].Operation == StatOperation.AttackSpeedPercentAdd);

        internal bool MatchesSlowStrength(decimal strength) => Actions[_slowAction].Value == 1m - strength;

        internal StatusEffectDefinition LimitDuration(long remainingUs)
        {
            if (Lifetime != EffectLifetime.Timed) throw new InvalidOperationException("기간제 효과만 지속시간을 제한할 수 있습니다.");
            if (remainingUs <= 0) throw new ArgumentOutOfRangeException(nameof(remainingUs));
            if (remainingUs >= DurationUs) return this;
            // 기존 대상의 정의는 유지하고 시전 시 확정한 읽기 전용 행동 목록만 공유한다.
            var limited = (StatusEffectDefinition)MemberwiseClone();
            limited.DurationUs = remainingUs;
            return limited;
        }

        public static StatusEffectDefinition Stun(EffectSource sourceKind, int skillId, int effectKey, long durationUs) =>
            new(sourceKind, skillId, effectKey, StatusType.Stun, EffectDisposition.Debuff, EffectLifetime.Timed,
                durationUs, StackScope.ByStatusType, StackPolicy.RefreshDuration, StatusEffectAction.Restrict(StunMask));

        public static StatusEffectDefinition Slow(EffectSource sourceKind, int skillId, int effectKey, long durationUs, decimal strength) =>
            new(sourceKind, skillId, effectKey, StatusType.Slow, EffectDisposition.Debuff, EffectLifetime.Timed,
                durationUs, StackScope.ByStatusType, StackPolicy.Strongest,
                StatusEffectAction.Stat(CombatStat.MoveSpeed, StatOperation.PercentMultiply, 1m - Math.Min(MaxSlow, strength)));

        public StatusEffectDefinition(EffectSource sourceKind, int skillId, int effectKey, StatusType status,
            EffectDisposition disposition, EffectLifetime lifetime, long durationUs, StackScope scope, StackPolicy policy,
            params StatusEffectAction[] actions)
            : this(sourceKind, skillId, effectKey, status, disposition, lifetime, durationUs, scope, policy, null, actions) { }

        public StatusEffectDefinition(EffectSource sourceKind, int skillId, int effectKey, StatusType status,
            EffectDisposition disposition, EffectLifetime lifetime, long durationUs, StackScope scope, StackPolicy policy,
            string statusGuid, params StatusEffectAction[] actions)
        {
            StatusGuid = statusGuid;
            if (sourceKind < EffectSource.JobSkill || sourceKind > EffectSource.MonsterSkill)
                throw new ArgumentOutOfRangeException(nameof(sourceKind));
            if (status < StatusType.None || status > StatusType.Poison)
                throw new ArgumentOutOfRangeException(nameof(status));
            if (disposition < EffectDisposition.Neutral || disposition > EffectDisposition.Debuff)
                throw new ArgumentOutOfRangeException(nameof(disposition));
            if (lifetime < EffectLifetime.Timed || lifetime > EffectLifetime.WhileSourceAlive)
                throw new ArgumentOutOfRangeException(nameof(lifetime));
            if (lifetime == EffectLifetime.Timed && durationUs <= 0)
                throw new ArgumentOutOfRangeException(nameof(durationUs));
            if ((status == StatusType.Taunt) != (lifetime == EffectLifetime.WhileSourceAlive))
                throw new ArgumentException("지원하지 않는 도발 수명입니다.", nameof(lifetime));

            var snapshot = (StatusEffectAction[])actions.Clone();
            if (status == StatusType.Shield && (lifetime != EffectLifetime.Timed || snapshot.Length != 1 ||
                snapshot[0].Kind != EffectActionKind.Shield || snapshot[0].Value <= 0))
                throw new ArgumentException("지원하지 않는 보호막 설정입니다.", nameof(actions));

            ControlRestriction restrictions = 0;
            for (int i = 0; i < snapshot.Length; i++)
            {
                ref readonly var action = ref snapshot[i];
                if (action.Kind == EffectActionKind.Shield && status != StatusType.Shield)
                    throw new ArgumentException("보호막 행동은 보호막 효과에만 사용할 수 있습니다.", nameof(actions));
                if (action.Kind == EffectActionKind.Restrict) restrictions |= action.Restrictions;
                if (action.Kind != EffectActionKind.Stat) continue;
                HasStat = true;
                if (status != StatusType.Slow || action.Target != CombatStat.MoveSpeed) continue;
                if (_slowAction >= 0 || action.Operation != StatOperation.PercentMultiply)
                    throw new ArgumentException("감속에는 이동 속도 배율이 하나만 필요합니다.", nameof(actions));
                _slowAction = i;
            }
            if (status == StatusType.Slow && _slowAction < 0 || status == StatusType.Stun && restrictions != StunMask)
                throw new ArgumentException("제어 효과에 필요한 행동이 없습니다.", nameof(actions));

            SourceKind = sourceKind;
            SkillId = skillId;
            EffectKey = effectKey;
            Status = status;
            Disposition = disposition;
            Lifetime = lifetime;
            DurationUs = durationUs;
            Scope = scope;
            Policy = policy;
            Actions = Array.AsReadOnly(snapshot);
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
        public bool ProfileActive { get; internal set; }

        internal readonly long[] Next;
        internal bool Removed, Selected, ProfileSelected;
        internal int PendingDueIndex = -1, ReplacedIndex = -1;
        internal int Life;

        internal StatusEffectInstance(StatusEffectDefinition definition, long id, in EffectContext context,
            int life, StatusEffectRule rule, long now)
        {
            Definition = definition;
            InstanceId = id;
            SourceId = context.SourceId;
            SourceGeneration = context.SourceGeneration;
            Life = life;
            Scope = rule.Scope;
            Policy = rule.Policy;
            Strength = context.Strength;
            Style = context.Style;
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
