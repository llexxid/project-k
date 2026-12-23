using System;
using KingdomIdle.Balance;
using KingdomIdle.MageTower;

namespace KingdomIdle.Combat
{
    public static class SkillExecution
    {
        public static int Count(SkillAction action, MageTowerSkillSO mage = null, int awakening = 0) =>
            mage == null ? action.count : MageSkillRules.HitCount(mage, action, awakening);

        public static float TimeAt(SkillAction action, int index) => action.delay + action.interval * index;

        public static AttackSnapshot Scale(in AttackSnapshot attack, float percent) =>
            new(attack.Power, attack.Coefficient * (decimal)percent / 100m, attack.CriticalChance,
                attack.CriticalDamage, attack.IsMonster);

        // 대상을 소유한 실행기가 세대와 전투 회차를 확인한 뒤 호출한다.
        public static void Apply(Effect effect, Combatant target, in AttackSnapshot attack, EffectSource source,
            long caster, int generation, int skillId, long maxHP)
        {
            switch (effect.kind)
            {
                case SkillEffectKind.Damage:
                    target.ApplyHit(Scale(attack, effect.value), out _);
                    break;
                case SkillEffectKind.Heal:
                    target.Heal(BalanceMath.Round(attack.Power * attack.Coefficient * (decimal)effect.value / 100m));
                    break;
                case SkillEffectKind.Status:
                    var definition = effect.status.Capture(source, skillId, effect, attack, maxHP, out decimal strength);
                    if (definition != null)
                        target.Effects.Apply(definition, new EffectContext(caster, generation, strength, (int)effect.slowVisual));
                    break;
                default:
                    throw new ArgumentException("밀침과 흡입은 전장의 위치 정보가 필요합니다.", nameof(effect));
            }
        }
    }
}
