using UnityEngine;
using KingdomIdle.Combat;
using KingdomIdle.Balance;

namespace KingdomIdle.MageTower
{
    public enum MageSpellKind { Lightning = 0, IceSpike = 1, FireTornado = 2, ArcaneVolley = 3, VenomMist = 4, StoneSeal = 5, Sanctuary = 7, VoidRift = 9 }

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
        public bool SupportsBloom => spellKind is not (MageSpellKind.VoidRift or MageSpellKind.FireTornado);
        public Sprite DisplayIcon(bool bloom) => bloom && SupportsBloom && bloomIcon != null ? bloomIcon : icon;
        public string DisplayName(bool bloom) => bloom && SupportsBloom && bloomName != "미정" ? bloomName : nameKor;
        public SkillAction[] ActionsFor(bool bloom) => bloom && SupportsBloom && bloomActions.Length > 0 ? bloomActions : actions;
        public decimal Coefficient(bool bloom) => bloom && SupportsBloom && bloomActions.Length == 0 ? 1.15m : 1m;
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
        public float CriticalChanceFor(bool bloom) => IsHealing ? 0f : bloom && SupportsBloom ? bloomCriticalChance : criticalChance;

        // 레이드의 고정 시뮬레이션과 연출도 별도 직렬화 없이 같은 행동 데이터를 읽는다.
        public MageSpellKind spellKind => (MageSpellKind)id;
        public float BaseDamage => basePower;
        private SkillAction Primary => actions.Length > 0 ? actions[0] : null;
        private SkillAction Finisher => System.Array.Find(actions, a => a.timing == ActionTiming.End);
        private SkillAction Bloom => SupportsBloom && bloomActions.Length > 0 ? bloomActions[0] : null;
        private SkillAction BloomField => SupportsBloom ? System.Array.Find(bloomActions,
            a => a.timing == ActionTiming.Impact && a.delivery == Delivery.Area && a.prefab != null) : null;
        private static float Multiplier(SkillAction action, int index = 0) =>
            action != null && action.effects.Length > index ? action.effects[index].value / 100f : 0f;
        public GameObject prefab => Primary?.prefab;
        public GameObject castingPrefab => Primary?.castPrefab;
        public GameObject secondaryPrefab => Primary?.impactPrefab ?? Finisher?.prefab;
        public float radius => Primary?.radius ?? 0;
        public float tickInterval => Primary?.interval ?? 0;
        public float scatterRadius => Primary?.scatterRadius ?? 0;
        public float secondaryPowerRatio => Multiplier(Finisher);
        public GameObject bloomPrefab => Bloom?.prefab;
        public GameObject bloomCastingPrefab => Bloom?.castPrefab;
        public GameObject bloomSecondaryPrefab => Bloom?.impactPrefab ?? BloomField?.prefab;
        public float bloomRadius => Bloom?.radius ?? radius;
        public float bloomPowerMultiplier => Bloom != null ? Multiplier(Bloom) : (float)Coefficient(true);
        public float bloomAreaPowerMultiplier => IsHealing ? Multiplier(Bloom, 1) : Multiplier(BloomField);
        public float bloomDuration => BloomField?.duration ?? 0;
        public float bloomTickInterval => BloomField?.interval ?? tickInterval;

        [Header("SFX")]
        [Tooltip("스킬 발동 시 1회 재생되는 SFX 이름 (eSFXType 항목과 정확히 일치해야 함)")]
        public string sfxName;
        [Tooltip("스킬 지속 동안 루프 재생되는 SFX 이름 (지속형 스킬 전용)")]
        public string sfxLoopName;
    }
}
