using UnityEngine;
using KingdomIdle.Combat;
using KingdomIdle.Balance;

namespace KingdomIdle.MageTower
{
    public class MageTowerSkillSO : SkillSO
    {
        public const int IdOffset = 3000;
        public override int SkillId => IdOffset + id;
        public SkillAction[] bloomActions = System.Array.Empty<SkillAction>();
        public MageTowerGrowthSO growth;
        public MageGrowthRates GrowthRates => growth != null ? growth.rates : MageGrowthRates.Default;
        [Min(1)] public int awakeningHitPeriod = 4;
        [Min(0)] public int awakeningHitIncrease = 1;
        public string nameEng;
        public Sprite bloomIcon;
        public Sprite DisplayIcon(bool bloom) => bloom && bloomIcon != null ? bloomIcon : icon;
        public string DisplayName(bool bloom) => bloom && bloomName != "미정" ? bloomName : nameKor;
        public SkillAction[] ActionsFor(bool bloom) => bloom && bloomActions.Length > 0 ? bloomActions : actions;
        public decimal Coefficient(bool bloom) => bloom && bloomActions.Length == 0 ? 1.15m : 1m;
        public bool CanAim => CanAimWithBloom(false);
        public bool CanAimWithBloom(bool bloom) => ActionsFor(bloom).Length > 0 &&
            ActionsFor(bloom)[0].target is not (SkillTarget.Enemy or SkillTarget.RandomPoint);
        public float TargetRadius(bool bloom)
        {
            float reach = 0;
            foreach (var action in ActionsFor(bloom))
                reach = Mathf.Max(reach, action.radius + action.scatterRadius);
            return reach;
        }
        public int maxEnhanceLevel = 100;
        public int maxAwakeningLevel = 10;

        [Header("Catalog")]
        [Min(0)] public float basePower;
        [Tooltip("일반 공격 스킬 치명타 확률 (%)")] public float criticalChance = 10f;
        [Tooltip("개화 시 전체 치명타 확률 (%)")] public float bloomCriticalChance = 20f;
        [Tooltip("치명타 피해 (%)")] public float criticalDamage = 150f;

        [Header("Bloom · Awakening 10")]
        public string bloomName = "미정";
        [TextArea(2, 5)] public string bloomDescription;
        [Min(1)] public float bloomCooldownMultiplier = 1f;
        public bool IsHealing => condition == CastCondition.InjuredAlly;
        public float CriticalChanceFor(bool bloom) => IsHealing ? 0f : bloom ? bloomCriticalChance : criticalChance;

        [Header("SFX")]
        [Tooltip("스킬 발동 시 1회 재생되는 SFX 이름 (eSFXType 항목과 정확히 일치해야 함)")]
        public string sfxName;
        [Tooltip("스킬 지속 동안 루프 재생되는 SFX 이름 (지속형 스킬 전용)")]
        public string sfxLoopName;
    }
}
