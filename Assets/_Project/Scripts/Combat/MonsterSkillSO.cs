namespace KingdomIdle.Combat
{
    public sealed class MonsterSkillSO : SkillSO
    {
        public SkillUse use;
        public override SkillUse Use => use;
        public bool tongue;
        public float projectileArc, projectileAngle;

        // 기존 몬스터 기본 공격은 모션에서 고정한 적 한 명에게 한 번 전달한다.
        public bool SupportsBasicAttack()
        {
            if (Use != SkillUse.Active || condition != CastCondition.EnemyInRange || range <= 0 || baseCooldown <= 0 ||
                actions == null || actions.Length != 1) return false;
            var action = actions[0];
            if (action == null || action.timing != ActionTiming.Motion || action.target != SkillTarget.Enemy ||
                action.retarget != Retarget.Fixed || action.count != 1 || action.delay != 0 ||
                action.effects == null || action.effects.Length == 0) return false;
            foreach (var effect in action.effects)
                if (effect == null || effect.kind is SkillEffectKind.Push or SkillEffectKind.Pull ||
                    effect.kind == SkillEffectKind.Status && (!effect.status || effect.status.status == StatusType.Taunt)) return false;
            return action.delivery switch
            {
                Delivery.Direct => true,
                Delivery.Projectile => !tongue && action.prefab && action.speed > 0,
                Delivery.Area => !tongue && action.prefab && action.prefab.GetComponent<ShamanTotemStrike>(),
                _ => false
            };
        }
    }
}
