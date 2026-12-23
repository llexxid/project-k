namespace KingdomIdle.Combat
{
    public sealed class PlayerSkillSO : SkillSO
    {
        public SkillUse use;
        public string animationState;
        public float animationDuration;
        public override SkillUse Use => use;
    }
}
