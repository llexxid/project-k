using System;
using UnityEngine;

namespace KingdomIdle.Combat
{
    // 상태끼리 비교하는 기본 규칙만 보관한다. 시간, 수치, 행동은 시전 정보에서 가져온다.
    public sealed class StatusEffectRuleSO : ScriptableObject
    {
        [SerializeField] private StatusEffectRule stun, slow, taunt, poison;
        private static StatusEffectRuleSO _rules;

#if UNITY_EDITOR
        private void OnValidate()
        {
            try { StatusEffectController.Validate(stun, slow, taunt, poison); }
            catch (ArgumentException error) { Debug.LogError(error.Message, this); }
        }
#endif

        internal static void Bind(Combatant actor)
        {
            if (_rules == null) _rules = Resources.Load<StatusEffectRuleSO>("StatusEffectRules");
            if (_rules == null) throw new InvalidOperationException("StatusEffectRules 에셋이 없습니다.");
            actor.Effects.SetRules(_rules.stun, _rules.slow, _rules.taunt, _rules.poison);
        }
    }
}
