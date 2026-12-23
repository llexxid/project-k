using System;
using UnityEngine;
using UnityEngine.Serialization;

namespace KingdomIdle.Combat
{
    public enum SkillUse { Active, SelfPassive, PartyPassive }
    public enum CastCondition { Ready, EnemyInRange, InjuredAlly }
    public enum ActionTiming { Immediate, Delay, Motion, Impact, Periodic, End }
    public enum Delivery { Direct, Projectile, Fall, Area }
    public enum SkillTarget { Self, Ally, Enemy, Enemies, Allies, RandomPoint, Front }
    public enum Retarget { Fixed, OnDeath, EachTime }
    public enum InitialTargets { Any, Single, Multiple }
    public enum SkillEffectKind { Damage, Heal, Status, Push, Pull }

    [Serializable]
    public sealed class SkillAction
    {
        [HideInInspector] public int actionKey;
        public ActionTiming timing;
        public float delay;
        public int count = 1;
        public float interval;
        public bool addAwakeningHits;
        public SkillTarget target = SkillTarget.Enemy;
        public Retarget retarget;
        public InitialTargets initialTargets;
        public Delivery delivery;
        public float radius, duration, speed;
        public float halfWidth, halfHeight;
        public int maxTargets;
        [Min(1)] public int salvoSize = 1;
        public float flightTime, contactDelay, scatterRadius;
        public float groundAspect = 1;
        public bool continuous;
        public GameObject prefab;
        public GameObject castPrefab, impactPrefab;
        public float visualLifetime, visualOffsetY, shakePixels;
        public Effect[] effects = Array.Empty<Effect>();
    }

    [Serializable]
    public sealed class Effect
    {
        [HideInInspector] public int effectKey;
        public SkillEffectKind kind;
        public float value = 100;
        public StatusEffectSO status;
        public float duration, priority;
        public bool endWithArea;
        public SlowVisualKind slowVisual;
        public StatusAction[] actions = Array.Empty<StatusAction>();
    }

    [Serializable]
    public struct StatusAction
    {
        public EffectActionKind kind;
        public CombatStat stat;
        public StatOperation operation;
        public ControlRestriction restrictions;
        public float value, interval;
    }

    public abstract class SkillSO : ScriptableObject
    {
        [HideInInspector] public int id;
        public virtual int SkillId => id;
        public virtual SkillUse Use => SkillUse.Active;
        [FormerlySerializedAs("skillName")] public string nameKor;
        [TextArea(2, 5)] public string description;
        public Sprite icon;
        public CastCondition condition;
        public float range, baseCooldown;
        public SkillAction[] actions = Array.Empty<SkillAction>();

        // 삭제한 번호와 개화에서만 쓰는 번호도 다음 저장 때 다시 발급하지 않는다.
        [SerializeField, HideInInspector] private int lastActionKey, lastEffectKey;
#if UNITY_EDITOR
        public int NewActionKey() => checked(++lastActionKey);
        public int NewEffectKey() => checked(++lastEffectKey);
#endif
    }
}
