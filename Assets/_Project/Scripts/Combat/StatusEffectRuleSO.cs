using System;
using UnityEngine;

namespace KingdomIdle.Combat
{
    // 상태끼리 비교하는 기본 규칙만 보관한다. 시간, 수치, 행동은 시전 정보에서 가져온다.
    public sealed class StatusEffectRuleSO : ScriptableObject
    {
        [SerializeField] private StatusEffectSO stunStatus, slowStatus, tauntStatus, poisonStatus;
        private static StatusEffectRuleSO _rules;

        internal static void Bind(Combatant actor)
        {
            if (_rules == null) _rules = Resources.Load<StatusEffectRuleSO>("StatusEffectRules");
            if (_rules == null) throw new InvalidOperationException("StatusEffectRules 에셋이 없습니다.");
            static StatusEffectRule Rule(StatusEffectSO asset) => new(StackScope.ByStatusType, asset.policy, asset.Guid);
            actor.Effects.SetRules(Rule(_rules.stunStatus), Rule(_rules.slowStatus),
                Rule(_rules.tauntStatus), Rule(_rules.poisonStatus));
        }
    }
}
