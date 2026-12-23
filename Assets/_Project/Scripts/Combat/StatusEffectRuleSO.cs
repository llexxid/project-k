using System;
using Scripts.Core;
using UnityEngine;

namespace KingdomIdle.Combat
{
    // 상태끼리 비교하는 기본 규칙만 보관한다. 시간, 수치, 행동은 시전 정보에서 가져온다.
    public sealed class StatusEffectRuleSO : ScriptableObject
    {
        [SerializeField] private StatusEffectSO stunStatus, slowStatus, tauntStatus, poisonStatus;

        private static StatusEffectRule Rule(StatusEffectSO asset) => new(StackScope.ByStatusType, asset.policy, asset.Guid);

        public void Validate()
        {
            if (!Matches(stunStatus, StatusType.Stun) || !Matches(slowStatus, StatusType.Slow) ||
                !Matches(tauntStatus, StatusType.Taunt) || !Matches(poisonStatus, StatusType.Poison))
                throw new InvalidOperationException("공통 상태 규칙의 종류와 GUID를 확인하세요.");
            StatusEffectController.Validate(Rule(stunStatus), Rule(slowStatus), Rule(tauntStatus), Rule(poisonStatus));
        }

        private static bool Matches(StatusEffectSO asset, StatusType type) =>
            asset != null && asset.status == type && !string.IsNullOrWhiteSpace(asset.Guid);

        internal static void Bind(Combatant actor)
        {
            var rules = RemoteSkillContent.StatusRules;
            if (rules == null) throw new InvalidOperationException("StatusEffectRules 에셋이 없습니다.");
            actor.Effects.SetRules(Rule(rules.stunStatus), Rule(rules.slowStatus),
                Rule(rules.tauntStatus), Rule(rules.poisonStatus));
        }
    }
}
