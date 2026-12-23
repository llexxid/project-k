using System.Collections.Generic;
using UnityEngine;
using KingdomIdle.Combat;
using KingdomIdle.Balance;

namespace KingdomIdle.MageTower
{
    public enum MageSpellKind { Lightning = 0, IceSpike = 1, FireTornado = 2, ArcaneVolley = 3, VenomMist = 4, StoneSeal = 5, Sanctuary = 7, Meteor = 8, VoidRift = 9 }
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
        public const float VoidPullRadiusMultiplier = 1.5f;
        public float PullRadius => radius * VoidPullRadiusMultiplier;
        public float TargetRadius(bool bloom)
        {
            float reach = 0;
            foreach (var action in ActionsFor(bloom))
                reach = Mathf.Max(reach, action.radius + action.scatterRadius);
            return reach;
        }
        public int maxEnhanceLevel = 100;
        public int maxAwakeningLevel = 10;
        public GameObject prefab;

        [Header("Catalog")]
        public MageSpellKind spellKind;
        [Min(0)] public float basePower;
        [Tooltip("일반 공격 스킬 치명타 확률 (%)")] public float criticalChance = 10f;
        [Tooltip("개화 시 전체 치명타 확률 (%)")] public float bloomCriticalChance = 20f;
        [Tooltip("치명타 피해 (%)")] public float criticalDamage = 150f;
        [Min(1)] public int baseHits = 3;
        [Min(.05f)] public float radius = .5f;
        [Min(.05f)] public float duration = 1f;
        [Min(.05f)] public float tickInterval = .5f;
        [Min(0)] public float controlDuration;
        [Range(0, .8f)] public float slowFraction;
        [Min(0)] public float secondaryPowerRatio;
        [Min(1)] public int maxTargets = 6;
        public GameObject castingPrefab;
        public GameObject secondaryPrefab;

        [Header("Bloom · Awakening 10")]
        public string bloomName = "미정";
        [TextArea(2, 5)] public string bloomDescription;
        [Min(1)] public float bloomCooldownMultiplier = 1f;
        [Min(1)] public float bloomPowerMultiplier = 1.15f;
        [Min(0)] public float bloomAreaPowerMultiplier = .5f;
        [Min(0)] public float bloomControlDuration = 2f;
        [Min(1)] public int bloomMaxTargets = 10;
        [Min(.05f)] public float bloomRadius = 2.1f;
        [Min(.05f)] public float scatterRadius = 3f;
        [Min(.05f)] public float bloomDuration = 3.5f;
        [Min(.05f)] public float bloomGroundRadius = 1.25f;
        [Min(.05f)] public float bloomTickInterval = .5f;
        [Range(0, .8f)] public float bloomSlowFraction = .6f;
        public GameObject bloomPrefab;
        public GameObject bloomCastingPrefab;
        public GameObject bloomSecondaryPrefab;
        public bool IsHealing => condition == CastCondition.InjuredAlly;
        public float CriticalChanceFor(bool bloom) => IsHealing ? 0f : bloom ? bloomCriticalChance : criticalChance;

        [Header("SFX")]
        [Tooltip("스킬 발동 시 1회 재생되는 SFX 이름 (eSFXType 항목과 정확히 일치해야 함)")]
        public string sfxName;
        [Tooltip("스킬 지속 동안 루프 재생되는 SFX 이름 (지속형 스킬 전용)")]
        public string sfxLoopName;

        [SerializeField]
        private List<SkillEffect> effects = new List<SkillEffect>();

        /// <summary>
        /// 첫 번째로 매칭되는 T 타입 이펙트를 반환한다. 없으면 null.
        /// 리스트가 1~3개로 작으므로 선형 순회로 충분.
        /// </summary>
        public T GetEffect<T>() where T : SkillEffect
        {
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i] is T typed)
                    return typed;
            }
            return null;
        }

        /// <summary>
        /// DamageEffect의 baseDamage를 반환. 하위 호환용 프로퍼티.
        /// </summary>
        public float BaseDamage
        {
            get
            {
                if (basePower > 0) return basePower;
                var dmg = GetEffect<DamageEffect>();
                return dmg != null ? dmg.baseDamage : 0f;
            }
        }
    }
}
