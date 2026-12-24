namespace KingdomIdle.Combat
{
    public sealed class PlayerSkillSO : SkillSO
    {
        public SkillUse use;
        public string animationState;
        public float animationDuration;
        public override SkillUse Use => use;

        public bool UsesMotion => System.Array.Exists(actions, a => a?.timing == ActionTiming.Motion);

        // 직업 기본값을 표시한다. 실제 기본 공격은 시전 시점의 Final.AttackInterval을 사용한다.
        public float EffectiveCooldown(JobData job)
        {
            if (Use != SkillUse.Active || !UsesMotion) return baseCooldown;
            var clip = Player.FindAttackClip(job != null ? job.animatorController : null);
            return Player.CalculateSkillTiming(baseCooldown, Player.ClipLength(clip)).EffectiveInterval;
        }
    }
}
