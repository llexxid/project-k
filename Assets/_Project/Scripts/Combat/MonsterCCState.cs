using Scripts.Monster;
using UnityEngine;

namespace KingdomIdle.Combat
{
    public enum CrowdControlKind { None = 0, Stun = 1, Slow = 2 }
    public enum SlowVisualKind { Generic, Venom, Void, Molten }

    /// <summary>효과 적용과 연출 연결만 담당한다. 강도와 잔여 시간은 전투원의 효과 목록에서 읽는다.</summary>
    [DisallowMultipleComponent]
    public sealed class MonsterCCState : MonoBehaviour
    {
        private Monster _monster;
        private PooledSpellVfx _statusVfx;
        private int _statusVfxGen;

        public bool IsStunned => (_monster.Combatant.Effects.State & CombatState.Stun) != 0;
        public float SlowFraction => (float)(_monster.Combatant.Effects.Find(StatusType.Slow)?.Strength ?? 0);
        public SlowVisualKind SlowStyle => (SlowVisualKind)(_monster.Combatant.Effects.Find(StatusType.Slow)?.Style ?? 0);

#if UNITY_EDITOR || LOBBY_DEVICE_QA
        public string DiagnosticKind => IsStunned ? "Stun" : SlowFraction > 0 ? "Slow" : "None";
        public float DiagnosticRemaining
        {
            get
            {
                long end = 0;
                foreach (var effect in _monster.Combatant.Effects.ActiveEffects)
                    if (effect.Status == StatusType.Stun || effect.Status == StatusType.Slow)
                        end = System.Math.Max(end, effect.ExpiresUs);
                return System.Math.Max(0L, end - CombatMotion.NowUs) / 1000000f;
            }
        }
#endif

        private void Awake()
        {
            _monster = GetComponent<Monster>();
            _monster.Combatant.Effects.Changed += Refresh;
        }

        private void OnDestroy()
        {
            if (_monster != null) _monster.Combatant.Effects.Changed -= Refresh;
        }

        public static void Apply(Monster monster, CrowdControlKind kind, float duration, float slowPercent,
            GameObject statusVfxPrefab = null, Vector3 statusVfxOffset = default, SlowVisualKind slowStyle = SlowVisualKind.Generic,
            EffectSource sourceKind = EffectSource.MageTower, int skillId = 0, long sourceId = 0)
        {
            if (monster == null || kind == CrowdControlKind.None || duration <= 0 ||
                (kind == CrowdControlKind.Slow && slowPercent <= 0)) return;
            var set = CombatSet.Capture();
            if (!monster.AdvanceCombat() || !set.IsCurrent) return;
            int life = monster.AllocGen;
            var view = monster.GetComponent<MonsterCCState>() ?? monster.gameObject.AddComponent<MonsterCCState>();
            bool stun = kind == CrowdControlKind.Stun;
            monster.Combatant.Effects.ApplyControl(stun ? StatusType.Stun : StatusType.Slow,
                CombatMotion.DurationUs(duration), stun ? 0 : (decimal)slowPercent, (int)slowStyle, sourceKind, skillId, sourceId);
            if (!monster.isActiveAndEnabled || life != monster.AllocGen || monster.Combatant.Health.IsDead || !set.IsCurrent) return;
            if (statusVfxPrefab != null)
            {
                if (view._statusVfx != null) view._statusVfx.Release(view._statusVfxGen);
                view._statusVfx = PooledSpellVfx.Spawn(statusVfxPrefab, monster.transform.position + statusVfxOffset,
                    duration, monster.transform, statusVfxOffset);
                view._statusVfxGen = view._statusVfx != null ? view._statusVfx.SpawnGen : 0;
            }
        }

        private void Refresh()
        {
            enabled = (_monster.Combatant.Effects.State & (CombatState.Stun | CombatState.Slow)) != 0;
        }

        private void OnDisable()
        {
            if (_statusVfx == null) return;
            _statusVfx.Release(_statusVfxGen);
            _statusVfx = null;
        }
    }
}
