using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster;
using UnityEngine;
public class PlayerDetection
{
    public float detectionRadius = 8f;
    private readonly Player _player;
    public PlayerDetection(Player player) { _player = player; }
    public bool Detect()
    {
        var target = _player.CurrentTarget;
        if (target != null && target.isActiveAndEnabled && target.MonAction != eMonsterAction.Dead &&
            target.AllocGen == _player.TargetGeneration)
        {
            var reachable = FindCloserMeleeTarget(target);
            if (reachable != null) _player.SetTarget(reachable);
            return true;
        }
        _player.ResetTarget(target);
        var nearest = CombatMotion.NearestEnemy(_player.VfxFootPosition);
        if (nearest == null) return false;
        _player.SetTarget(nearest);
        return true;
    }

    private Monster FindCloserMeleeTarget(Monster target)
    {
        if (_player.IsInAttackAnimation || _player.skillSystem.IsRanged) return null;
        Vector2 origin = _player.VfxFootPosition, delta = (Vector2)target.FootPosition - origin;
        float facing = Mathf.Abs(delta.x) < .001f ? Mathf.Sign(_player.transform.localScale.x) : Mathf.Sign(delta.x);
        float range = _player.skillSystem.AttackRange;
        if (CombatMotion.InFront(origin, target.FootPosition, facing, range)) return null;

        // A reachable enemy in front must not be ignored while walking into its body.
        // Include enemies too close to hit: PlayerMove already restores melee spacing.
        Monster best = null;
        float distance = delta.sqrMagnitude;
        foreach (var candidate in CombatMotion.Monsters)
        {
            if (candidate == null || candidate == target || !candidate.isActiveAndEnabled ||
                candidate.MonAction == eMonsterAction.Dead) continue;
            Vector2 offset = (Vector2)candidate.FootPosition - origin;
            if (offset.x * facing <= 0 || Mathf.Abs(offset.x) > range ||
                Mathf.Abs(offset.y) > CombatMotion.MeleeLane || offset.sqrMagnitude >= distance) continue;
            best = candidate;
            distance = offset.sqrMagnitude;
        }
        return best;
    }
    public class DetectionNode : Node
    {
        private readonly PlayerDetection _detection;
        public DetectionNode(PlayerDetection detection) { _detection = detection; }
        public override NodeState Evaluate() => _detection.Detect() ? NodeState.Success : NodeState.Failure;
    }
}
