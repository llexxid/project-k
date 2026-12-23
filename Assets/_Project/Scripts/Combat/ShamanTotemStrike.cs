using System.Collections.Generic;
using Scripts.Monster;
using UnityEngine;

namespace KingdomIdle.Combat
{
    /// <summary>The shaman's authored summon: emerge, one hit, settle, then crumble.</summary>
    public sealed class ShamanTotemStrike : MonoBehaviour
    {
        [SerializeField] private Sprite[] emerge, idle, crumble;
        [SerializeField] private float framesPerSecond = 12;
        [SerializeField] private int impactFrame = 3;
        private static readonly Dictionary<ShamanTotemStrike, Stack<ShamanTotemStrike>> Pools = new();
        private ShamanTotemStrike _prefab;
        private SpriteRenderer _renderer;
        private Monster _owner;
        private Player _target;
        private int _ownerGeneration, _targetGeneration, _shownFrame = -1;
        private MonsterAttackCast _attack;
        private CombatSet _set;
        private Vector2 _point;
        private float _elapsed;
        private bool _hit;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPools() => Pools.Clear();

        internal static void Launch(ShamanTotemStrike prefab, Monster owner, Player target,
            in MonsterAttackCast attack, CombatSet set)
        {
            if (prefab == null || owner == null || target == null || target.Combatant.Health.IsDead) return;
            if (!Pools.TryGetValue(prefab, out var pool)) Pools[prefab] = pool = new();
            ShamanTotemStrike effect = null;
            while (pool.Count > 0 && effect == null) effect = pool.Pop();
            if (effect == null) { effect = Instantiate(prefab); effect._prefab = prefab; }
            effect._renderer ??= effect.GetComponent<SpriteRenderer>();
            effect._owner = owner; effect._target = target;
            effect._ownerGeneration = owner.AllocGen; effect._targetGeneration = target.LifeGeneration;
            effect._attack = attack; effect._set = set;
            effect._point = target.VfxFootPosition;
            Vector2 visual = VisualPosition(effect._point);
            effect.transform.position = new Vector3(visual.x, visual.y, owner.transform.position.z);
            effect._renderer.sortingLayerName = "Default";
            effect._renderer.sortingOrder = CombatVfxOrder.Summon;
            effect._elapsed = 0; effect._hit = false; effect._shownFrame = -1;
            effect.gameObject.SetActive(true); effect.Show(0);
        }

        private static Vector2 VisualPosition(Vector2 point)
        {
            Vector2 Candidate(float side) => CombatMotion.ClampActor(point + new Vector2(side * .65f, .12f), .3f, 1f);
            float Clearance(Vector2 candidate)
            {
                float nearest = float.MaxValue;
                foreach (var player in CombatMotion.Players)
                    if (player != null && player.isActiveAndEnabled && !player.Combatant.Health.IsDead)
                        nearest = Mathf.Min(nearest, ((Vector2)player.VfxFootPosition - candidate).sqrMagnitude);
                return nearest;
            }
            Vector2 left = Candidate(-1), right = Candidate(1);
            // Move only the summon drawing; the captured strike point and dodge window remain unchanged.
            return Clearance(left) >= Clearance(right) ? left : right;
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            int frame = Mathf.FloorToInt(_elapsed * framesPerSecond);
            if (!_hit && frame >= impactFrame)
            {
                _hit = true;
                // 소환 후에는 시전자의 회수만으로 취소하지 않고 재할당 여부를 본다.
                bool valid = _set.IsCurrent && _owner != null && _owner.AllocGen == _ownerGeneration &&
                    Monster.AdvanceTarget(_target, _targetGeneration) &&
                    _set.IsCurrent && _owner != null && _owner.AllocGen == _ownerGeneration;
                if (valid && Vector2.Distance(_target.VfxFootPosition, _point) <= .55f)
                {
                    _attack.Apply(_owner, _target, _targetGeneration, _set);
                    CombatDiagnostics.Record("totem-hit", _owner, _target);
                }
                else if (_owner != null) CombatDiagnostics.Record("totem-miss", _owner, _target);
            }
            if (frame >= emerge.Length + idle.Length + crumble.Length)
            {
                gameObject.SetActive(false); _owner = null; _target = null; _attack = default; _set = default;
                if (_prefab != null && Pools.TryGetValue(_prefab, out var pool)) pool.Push(this);
                return;
            }
            Show(frame);
        }

        private void Show(int frame)
        {
            if (_shownFrame == frame) return;
            _shownFrame = frame;
            _renderer.sprite = frame < emerge.Length ? emerge[frame] :
                frame < emerge.Length + idle.Length ? idle[frame - emerge.Length] : crumble[frame - emerge.Length - idle.Length];
        }
    }
}
