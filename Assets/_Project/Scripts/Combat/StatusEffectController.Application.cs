using System;

namespace KingdomIdle.Combat
{
    public sealed partial class StatusEffectController
    {
        internal void SetRules(StatusEffectRule stun, StatusEffectRule slow, StatusEffectRule taunt, StatusEffectRule poison)
        {
            Validate(stun, slow, taunt, poison);
            _stun = stun;
            _slow = slow;
            _taunt = taunt;
            _poison = poison;
        }

        internal static void Validate(StatusEffectRule stun, StatusEffectRule slow, StatusEffectRule taunt, StatusEffectRule poison)
        {
            stun.Resolve(StackScope.ByStatusType, StackPolicy.RefreshDuration);
            slow.Resolve(StackScope.ByStatusType, StackPolicy.Strongest);
            taunt.Resolve(StackScope.ByStatusType, StackPolicy.Ignore);
            // 중독은 현행 개별 정의가 없어 누락된 축은 실제 적용 때 검증한다.
            poison.Resolve(StackScope.ByStatusType, StackPolicy.Independent);
        }

        // 0은 신규 등록이 없다는 뜻이다. 갱신 시 원래 시전자, 수치, 독립 주기를 보존한다.
        public long Apply(StatusEffectDefinition definition, in EffectContext context)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (definition.Lifetime != EffectLifetime.WhileAssigned && _owner.Health.CurrentHP <= 0) return 0;
            CheckLifetime(definition.Lifetime == EffectLifetime.WhileAssigned);
            StatusEffectRule common = definition.Status switch
            {
                StatusType.Stun => _stun,
                StatusType.Slow => _slow,
                StatusType.Taunt => _taunt,
                StatusType.Poison => _poison,
                StatusType.None or StatusType.Shield => default,
                _ => throw new ArgumentOutOfRangeException(nameof(definition))
            };
            var rule = common.Resolve(definition.Scope, definition.Policy);
            var applied = context;
            if (definition.Status == StatusType.Slow)
            {
                if (context.Strength <= 0) return 0;
                applied = new EffectContext(context.SourceId, context.SourceGeneration,
                    Math.Min(StatusEffectDefinition.MaxSlow, context.Strength), context.Style);
            }
            Validate(definition, rule, applied.Strength);
            if (definition.Status == StatusType.Shield)
            {
                var shield = Find(StatusType.Shield);
                if (shield != null)
                {
                    Refresh(shield, definition.DurationUs, false);
                    long before = _owner.Health.ShieldHP;
                    _owner.Health.GrantShield((long)definition.Actions[0].Value);
                    if (before != _owner.Health.ShieldHP) Notify();
                    return 0;
                }
            }
            else if (rule.Policy != StackPolicy.Independent)
            {
                var match = Match(definition, rule, applied.SourceId);
                if (match != null)
                {
                    if (rule.Policy == StackPolicy.Ignore) return 0;
                    CheckLifetime(match.Permanent);
                    bool strongest = rule.Policy == StackPolicy.Strongest;
                    if (strongest && !SameStrength(match, applied.Strength))
                        return Register(definition, applied, rule, match);
                    if (definition.Lifetime == EffectLifetime.Timed && match.Definition.Lifetime == EffectLifetime.Timed)
                        Refresh(match, definition.DurationUs, strongest || definition.Status == StatusType.Stun || definition.Status == StatusType.Slow);
                    return 0;
                }
            }
            return Register(definition, applied, rule);
        }

        private static void Validate(StatusEffectDefinition definition, StatusEffectRule rule, decimal strength)
        {
            if (definition.Lifetime < EffectLifetime.Timed || definition.Lifetime > EffectLifetime.WhileSourceAlive ||
                definition.SourceKind < EffectSource.JobSkill || definition.SourceKind > EffectSource.MonsterSkill ||
                definition.Disposition < EffectDisposition.Neutral || definition.Disposition > EffectDisposition.Debuff)
                throw new ArgumentOutOfRangeException(nameof(definition));

            bool shield = definition.Status == StatusType.Shield;
            bool taunt = definition.Status == StatusType.Taunt;
            var actions = definition.Actions;
            if ((shield || taunt) && (rule.Scope != StackScope.ByStatusType || rule.Policy != StackPolicy.Ignore) ||
                taunt != (definition.Lifetime == EffectLifetime.WhileSourceAlive) ||
                shield && (definition.Lifetime != EffectLifetime.Timed || actions.Count != 1 ||
                    actions[0].Kind != EffectActionKind.Shield || actions[0].Value <= 0))
                throw new ArgumentException("지원하지 않는 보호막 또는 도발 설정입니다.", nameof(definition));

            bool slow = false;
            ControlRestriction restrictions = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action.Kind == EffectActionKind.Shield && !shield)
                    throw new ArgumentException("보호막 행동은 보호막 효과에만 사용할 수 있습니다.", nameof(definition));
                if (action.Kind == EffectActionKind.Restrict) restrictions |= action.Restrictions;
                if (definition.Status != StatusType.Slow || action.Kind != EffectActionKind.Stat ||
                    action.Target != CombatStat.MoveSpeed) continue;
                if (slow || action.Operation != StatOperation.PercentMultiply || action.Value != 1m - strength)
                    throw new ArgumentException("감속 강도와 이동 속도 배율이 일치하지 않습니다.", nameof(definition));
                slow = true;
            }
            if (definition.Status == StatusType.Slow && !slow ||
                definition.Status == StatusType.Stun && restrictions != StatusEffectDefinition.StunMask)
                throw new ArgumentException("제어 효과에 필요한 행동이 없습니다.", nameof(definition));
        }
    }
}
