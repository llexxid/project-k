using System;
using System.Collections.Generic;
using KingdomIdle.Balance;
using KingdomIdle.Combat;

namespace KingdomIdle.MageTower
{
    /// <summary>Stable catalog IDs and pure rules shared by gameplay, UI and future server adapters.</summary>
    public static class MageSkillRules
    {
        public const int SkillCount = 8;
        // IDs are save keys, not roster indices. Retired IDs 6 and 8 must never be reused.
        public const int IdCapacity = 10;
        public static bool IsAvailable(int id) => id >= 0 && id < IdCapacity && id != 6 && id != 8;
        public const int BloomAwakening = 10;
        public const string CatalogVersion = "mage-5";
        public const int DuplicateFragments = 30;
        public const float LightningScatterRadius = 1.15f;

        public static bool ValidateRoster(IReadOnlyList<MageTowerSkillSO> skills)
        {
            if (skills == null || skills.Count != SkillCount) return false;
            int seen = 0;
            foreach (var skill in skills)
            {
                if (skill == null || !IsAvailable(skill.id) || (seen & (1 << skill.id)) != 0) return false;
                seen |= 1 << skill.id;
            }
            return seen == ((1 << IdCapacity) - 1 & ~(1 << 6) & ~(1 << 8));
        }

        public static MageTowerSkillSO SelectSkill(IReadOnlyList<MageTowerSkillSO> skills, int ticket)
        {
            if (skills == null || ticket < 0 || ticket >= skills.Count) throw new ArgumentOutOfRangeException(nameof(ticket));
            return skills[ticket];
        }

        public static long Power(MageTowerSkillSO skill, int enhance, int awakening, long partyAttack) =>
            BalanceMath.MageDamage((long)skill.BaseDamage, enhance, awakening, partyAttack, skill.GrowthRates);

        public static decimal AttackCoefficient(MageTowerSkillSO skill, int enhance, int awakening) =>
            BalanceMath.MageAttackCoefficient((long)skill.BaseDamage, enhance, awakening, skill.GrowthRates);

        public static float Cooldown(MageTowerSkillSO skill, int awakening, bool bloom) =>
            (float)BalanceMath.MageInterval((decimal)skill.baseCooldown, awakening, skill.GrowthRates)
            * (bloom ? skill.bloomCooldownMultiplier : 1f);

        public static int HitCount(MageTowerSkillSO skill, SkillAction action, int awakening) =>
            action.addAwakeningHits ? BalanceMath.MageHits(action.count, awakening, skill.awakeningHitPeriod, skill.awakeningHitIncrease) : action.count;

        // 6단계 이관 전에는 기존 화염 회오리의 4각성당 2회를 유지한다.
        public static int HitCount(MageTowerSkillSO skill, int awakening) =>
            BalanceMath.MageHits(skill.baseHits, awakening, skill.awakeningHitPeriod,
                skill.growth == null && skill.spellKind == MageSpellKind.FireTornado ? 2 : skill.awakeningHitIncrease);

        // Combat power remains a single-target damage estimate; healing/control utility is separate.
        public static decimal SingleTargetPowerUnits(MageTowerSkillSO skill, int awakening, bool bloom)
        {
            if (skill.IsHealing) return 0;
            if (bloom && skill.spellKind == MageSpellKind.ArcaneVolley)
                return (decimal)skill.bloomPowerMultiplier +
                    (decimal)Math.Ceiling(skill.bloomDuration / skill.bloomTickInterval) * (decimal)skill.bloomAreaPowerMultiplier;
            if (bloom && (skill.spellKind == MageSpellKind.Lightning || skill.spellKind == MageSpellKind.IceSpike)) return (decimal)skill.bloomPowerMultiplier;
            decimal units;
            switch (skill.spellKind)
            {
                case MageSpellKind.Meteor: units = 1m + 2m * (decimal)skill.secondaryPowerRatio; break;
                case MageSpellKind.VoidRift: units = HitCount(skill, awakening) + (decimal)skill.secondaryPowerRatio; break;
                default: units = HitCount(skill, awakening); break;
            }
            return units * (bloom ? (decimal)skill.bloomPowerMultiplier : 1m);
        }
    }
}
