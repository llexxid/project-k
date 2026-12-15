using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

/// <summary>
/// 전방 직사각형 범위 기본공격 (Elite_Knight).
/// </summary>
public sealed class BasicAttackRect : ActiveSkill
{
    private readonly float _range;
    private readonly float _halfWidth;
    private readonly float _halfHeight;
    private readonly float _damageMultiplier;

    private readonly List<Monster> _targets = new(3);
    private bool _released;
    public override void ReleaseResources() => _released = true;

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
        if (_released || target == null || !target.isActiveAndEnabled || target.AllocGen != _player.TargetGeneration ||
            target.Combatant.Health.IsDead || target.MonAction == eMonsterAction.Dead) return false;

        return _player.IsInMeleeReach(target.targetPos, _range);
    }

    public override float Execute()
    {
        if (!CanExecute()) return 0f;
        var primary = _player.CurrentTarget;
        int generation = _player.TargetGeneration;
        int life = _player.LifeGeneration;
        int serial = _player.BasicAttackSerial;
        var set = CombatSet.Capture();
        using var pool = ListPool<MonsterTarget>.Get(out var candidates);
        CombatMotion.CollectTargets(candidates, set);
        // 경과 피해의 사망 알림이 전직·대상 교체·다음 세트를 시작할 수 있다.
        if (_player == null || !_player.isActiveAndEnabled || _player.IsDead || life != _player.LifeGeneration ||
            !set.IsCurrent || serial != _player.BasicAttackSerial || _player.CurrentTarget != primary ||
            generation != _player.TargetGeneration || !CanExecute() ||
            (_player.Combatant.Effects.Restrictions & ControlRestriction.Attack) != 0) return 0f;

        _targets.Clear();
        _targets.Add(primary);
        foreach (var candidate in candidates)
        {
            if (_targets.Count == 3) break;
            var monster = candidate.Monster;
            if (!candidate.Alive || monster == primary || monster.MonAction == eMonsterAction.Dead) continue;
            if (_player.IsInMeleeReach(monster.FootPosition, _range, CombatMotion.MeleeLane)) _targets.Add(monster);
        }
        _player.SetPendingSkillDamage(_targets);
        _targets.Clear();

        Player.AttackAnimationTiming timing =
            _player.PlayBasicSkillAnimation(Cooldown, (decimal)_damageMultiplier);

        _nextAvailableTime =
            Time.time + timing.EffectiveInterval;

        return timing.AnimationDuration;
    }
}
