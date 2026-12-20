using System.Collections.Generic;
using Scripts.Core;
using Scripts.Monster;
using UnityEngine;

namespace KingdomIdle.Combat
{
    internal readonly struct MonsterTarget
    {
        public readonly Monster Monster;
        private readonly int _generation;
        public MonsterTarget(Monster monster) { Monster = monster; _generation = monster != null ? monster.AllocGen : -1; }
        public bool Alive => CombatMotion.IsValidMonster(Monster) && Monster.AllocGen == _generation;
    }

    /// <summary>Foot-space positioning; weapons and sprite margins never affect spacing.</summary>
    public static class CombatMotion
    {
        public static long NowUs => checked((long)System.Math.Round(Time.timeAsDouble * 1_000_000d, System.MidpointRounding.AwayFromZero));

        public static long DurationUs(float seconds) =>
            checked((long)System.Math.Round(seconds * 1_000_000d, System.MidpointRounding.AwayFromZero));

        public static decimal RollCritical() => Random.Range(0, 1_000_000) / 10_000m;

        public static readonly List<Player> Players = new(3);
        public static readonly List<Monster> Monsters = new(24);
        public const float PlayerRadius = .27f;
        public const float MeleeLane = .16f;
        // Acquire a narrow lane, then tolerate a small body-separation drift during
        // the committed swing. The hit still requires forward reach and body spacing.
        public const float MeleeImpactLane = .24f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { Players.Clear(); Monsters.Clear(); }

        internal static bool IsValidMonster(Monster monster) =>
            monster != null && monster.isActiveAndEnabled && monster.Combatant.Stats.Final.MaxHP > 0 &&
            !monster.Combatant.Health.IsDead;

        internal static void CollectTargets(List<MonsterTarget> targets, CombatSet set)
        {
            targets.Clear();
            if (!set.IsCurrent) return;
            // 피해 처리 중 회수·재사용된 몬스터는 이번 탐색의 새 후보가 될 수 없다.
            foreach (var monster in Monsters)
            {
                var target = new MonsterTarget(monster);
                if (target.Alive) targets.Add(target);
            }
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (target.Alive) target.Monster.AdvanceCombat();
                if (!set.IsCurrent) { targets.Clear(); return; }
            }
        }

        public static bool InFront(Vector2 origin, Vector2 target, float facing, float reach, float lane = MeleeLane)
        {
            Vector2 delta = target - origin;
            return delta.x * facing >= .52f && Mathf.Abs(delta.x) <= reach && Mathf.Abs(delta.y) <= lane;
        }

        public static Vector2 Approach(Vector2 origin, Vector2 target, float reach, int laneId)
        {
            float side = origin.x < target.x ? -1 : 1;
            if (Mathf.Abs(origin.x - target.x) < .06f) side = (laneId & 1) == 0 ? -1 : 1;
            float gap = Mathf.Max(.62f, reach * .86f);
            Vector2 point = target + new Vector2(side * gap, ((laneId % 3) - 1) * .07f);
            if (point.x < -2.45f || point.x > 2.45f) point.x = target.x - side * gap;
            return Clamp(point);
        }

        public static Vector2 Clamp(Vector2 point) => new(Mathf.Clamp(point.x, -2.48f, 2.48f), Mathf.Clamp(point.y, -2.45f, 2.45f));

        // Keep the shared foot-space bounds: height-dependent HUD caps can strand melee attackers below a shorter enemy.
        // Opt-in retreating actors also keep their body inside the actual camera view on narrow screens.
        public static Vector2 ClampActor(Vector2 point, float radius, float bodyHeight)
        {
            Vector2 legacy = Clamp(point);
            var camera = Camera.main;
            if (camera == null) return legacy;
            float depth = Mathf.Abs(camera.transform.position.z);
            Vector3 lower = camera.ViewportToWorldPoint(new Vector3(.05f, .05f, depth));
            Vector3 upper = camera.ViewportToWorldPoint(new Vector3(.95f, .95f, depth));
            float minX = Mathf.Max(-2.48f, lower.x + radius), minY = Mathf.Max(-2.45f, lower.y + radius * .3f);
            float maxX = Mathf.Max(minX, Mathf.Min(2.48f, upper.x - radius));
            float maxY = Mathf.Max(minY, Mathf.Min(2.45f, upper.y - bodyHeight));
            return new Vector2(Mathf.Clamp(point.x, minX, maxX), Mathf.Clamp(point.y, minY, maxY));
        }

        public static Vector2 Ground(Component actor) => actor is Player player ? player.VfxFootPosition :
            actor is Monster monster ? monster.FootPosition : actor.transform.position;

        // The mover yields at an opponent's footprint. Walking is not a knockback.
        // Projection adjusts only the moving actor, never the actor being approached.
        public static void MoveTowards(Component actor, Vector2 destination, float distance, float radius)
        {
            Vector2 current = Ground(actor), next = Vector2.MoveTowards(current, destination, distance);
            if (actor is Player)
            {
                foreach (var monster in Monsters)
                    if (IsValidMonster(monster))
                        Avoid(monster.FootPosition, monster.BodyRadius);
            }
            else
            {
                foreach (var player in Players)
                    if (player != null && !player.Combatant.Health.IsDead) Avoid(player.VfxFootPosition, PlayerRadius);
            }
            Vector2 delta = Vector2.ClampMagnitude(Clamp(next) - current, distance);
            actor.transform.position += new Vector3(delta.x, delta.y, 0);

            void Avoid(Vector2 other, float otherRadius)
            {
                Vector2 offset = next - other; offset.y *= 1.35f;
                float spacing = radius + otherRadius;
                if (offset.sqrMagnitude >= spacing * spacing) return;
                if (offset.sqrMagnitude < .00001f) offset = current.x <= other.x ? Vector2.left : Vector2.right;
                offset = offset.normalized * spacing; offset.y /= 1.35f;
                next = other + offset;
            }
        }

        public static Vector2 Separate(Transform actor, float radius, float speed)
        {
            var owner = actor.GetComponent<Player>();
            Vector2 origin = owner != null ? owner.VfxFootPosition : actor.GetComponent<Monster>().FootPosition, push = Vector2.zero;
            if (owner != null)
            {
                foreach (var player in Players)
                    if (player != null && !player.Combatant.Health.IsDead && player.transform != actor) Add(player.VfxFootPosition, PlayerRadius, player.transform.GetInstanceID());
            }
            else
            {
                foreach (var monster in Monsters)
                    if (IsValidMonster(monster) && monster.transform != actor) Add(monster.FootPosition, monster.BodyRadius, monster.transform.GetInstanceID());
            }
            return Vector2.ClampMagnitude(push, speed * Time.deltaTime);

            void Add(Vector2 other, float otherRadius, int otherId)
            {
                Vector2 delta = origin - other; delta.y *= 1.35f;
                float distance = delta.magnitude, spacing = radius + otherRadius;
                if (distance >= spacing) return;
                if (distance < .001f) delta = actor.GetInstanceID() < otherId ? Vector2.left : Vector2.right;
                else delta /= distance;
                delta.y /= 1.35f;
                push += delta * (spacing - distance) * .5f;
            }
        }

        public static Monster NearestEnemy(Vector2 point, float radius = float.MaxValue)
        {
            Monster best = null; float distance = radius * radius;
            foreach (var monster in Monsters)
            {
                if (!IsValidMonster(monster)) continue;
                float d = ((Vector2)monster.FootPosition - point).sqrMagnitude;
                if (d < distance) { best = monster; distance = d; }
            }
            return best;
        }
    }
}
