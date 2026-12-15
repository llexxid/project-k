using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 전방 직사각형 범위 기본공격 (Elite_Knight).
/// </summary>
public sealed class BasicAttackRect : ActiveSkill
{
    private readonly float _range;
    private readonly float _halfWidth;
    private readonly float _halfHeight;
    private readonly float _damageMultiplier;

    private readonly List<Monster> _targets = new List<Monster>();

    public override string DisplayName => "기본공격";
    public override float Cooldown => _player.Combatant.Stats.Final.AttackInterval;
    public float Range => _range;

    public BasicAttackRect(Player player, float range, float halfWidth, float halfHeight, float damageMultiplier = 1f)
        : base(player)
    {
        _range = range;
        _halfWidth = halfWidth;
        _halfHeight = halfHeight;
        _damageMultiplier = damageMultiplier;
    }

    public override bool CanExecute()
    {
        var target = _player.CurrentTarget;
        if (target == null || !target.isActiveAndEnabled || target.AllocGen != _player.TargetGeneration ||
            target.MonAction == eMonsterAction.Dead) return false;

        return _player.IsInMeleeReach(target.targetPos, _range);
    }

    public override float Execute()
    {
        _targets.Clear();
        // Combat uses feet, while tall monsters' colliders sit above their feet.
        // Prioritize the selected victim, then up to two neighbours in the same lane.
        if (_player.CurrentTarget is Monster primary && primary.MonAction != eMonsterAction.Dead &&
            _player.IsInMeleeReach(primary.FootPosition, _range)) _targets.Add(primary);
        foreach (var mon in CombatMotion.Monsters)
        {
            if (_targets.Count >= 3) break;
            if (mon == null || mon.MonAction == eMonsterAction.Dead || _targets.Contains(mon)) continue;
            if (_player.IsInMeleeReach(mon.FootPosition, _range, CombatMotion.MeleeLane)) _targets.Add(mon);
        }

        _player.SetPendingSkillDamage(_targets);
        
        Player.AttackAnimationTiming timing =
            _player.PlayBasicSkillAnimation(Cooldown, (decimal)_damageMultiplier);

        _nextAvailableTime =
            Time.time + timing.EffectiveInterval;

        return timing.AnimationDuration;
    }
}
