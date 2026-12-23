using System;
using System.Collections.Generic;
using KingdomIdle.Balance;
using KingdomIdle.Combat;

namespace KingdomIdle.MageTower
{
    /// <summary>Stable catalog IDs and pure rules shared by gameplay, UI and future server adapters.</summary>
    public static class MageSkillRules
    {
        // 저장 범위와 현재 지급·사용 가능한 로스터를 구분한다.
        public const int IdCapacity = 1000;
        public static bool IsStoredId(int id) => id >= 0 && id < IdCapacity;
        private static Dictionary<int, MageTowerSkillSO> _byId = new();
        public static IReadOnlyList<int> RegisteredIds { get; private set; } = Array.Empty<int>();
        public static IReadOnlyList<MageTowerSkillSO> RegisteredSkills { get; private set; } = Array.Empty<MageTowerSkillSO>();
        public static int SkillCount => RegisteredIds.Count;
        public static bool IsAvailable(int id) => Find(id) != null;
        internal static MageTowerSkillSO Find(int id) =>
            _byId.TryGetValue(id, out var skill) && skill != null && skill.id == id ? skill : null;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Clear()
        {
            _byId.Clear();
            RegisteredIds = Array.Empty<int>();
            RegisteredSkills = Array.Empty<MageTowerSkillSO>();
        }

        public static void Bind(IReadOnlyList<MageTowerSkillSO> skills)
        {
            if (!ValidateRoster(skills)) throw new ArgumentException("마탑 등록 목록을 확인하세요.", nameof(skills));
            var index = new Dictionary<int, MageTowerSkillSO>(skills.Count);
            var ids = new int[skills.Count];
            var snapshot = new MageTowerSkillSO[skills.Count];
            for (int i = 0; i < skills.Count; i++)
            {
                var skill = skills[i];
                index.Add(skill.id, skill);
                ids[i] = skill.id;
                snapshot[i] = skill;
            }
            _byId = index;
            RegisteredIds = Array.AsReadOnly(ids);
            RegisteredSkills = Array.AsReadOnly(snapshot);
        }

        public const int BloomAwakening = 10;
        public const string CatalogVersion = "mage-5";
        public const int DuplicateFragments = 30;
        public const float LightningScatterRadius = 1.15f;

        public static bool ValidateRoster(IReadOnlyList<MageTowerSkillSO> skills)
        {
            if (skills == null || skills.Count == 0 || skills.Count > IdCapacity - 2) return false;
            var ids = new HashSet<int>();
            foreach (var skill in skills)
                if (skill == null || !IsStoredId(skill.id) || skill.id is 6 or 8 || !ids.Add(skill.id)) return false;
            // 최초 클리어 보상이 직접 참조하는 세 스킬은 반드시 포함한다.
            return ids.Contains(0) && ids.Contains(1) && ids.Contains(2);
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

        public static int HitCount(MageTowerSkillSO skill, int awakening) =>
            HitCount(skill, skill.actions[0], awakening);

        public static decimal SingleTargetPowerUnits(MageTowerSkillSO skill, int awakening, bool bloom) =>
            SkillPower.Units(skill, awakening, bloom);
    }
}
