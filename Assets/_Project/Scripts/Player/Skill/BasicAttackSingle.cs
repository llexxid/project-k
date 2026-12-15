using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 단일 대상 기본공격.
/// Spearman · Knight · Archer · Elite_Archer
/// </summary>
public sealed class BasicAttackSingle : ActiveSkill
{
    private readonly float _range;
    private readonly float _damageMultiplier;
    private readonly List<Monster> _targets = new List<Monster>(1);

    public override string DisplayName => "기본공격";
    public override float Cooldown => _player.Combatant.Stats.Final.AttackInterval;
    public float Range => _range;

    public BasicAttackSingle(Player player, float range, float damageMultiplier = 1f) : base(player)
    {
        _range = range;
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
        Monster target = _player.CurrentTarget;
        _targets.Clear();
        _targets.Add(target);
        
        //아직 피해를 주지 않고 Animation Event까지 예약
        _player.SetPendingSkillDamage(_targets);

        Player.AttackAnimationTiming timing =
            _player.PlayBasicSkillAnimation(Cooldown, (decimal)_damageMultiplier);

        // 쿨타임은 스킬 발동 시작 시점부터 계산한다.
        _nextAvailableTime =
            Time.time + timing.EffectiveInterval;

        // SkillSystem의 busy는 실제 애니메이션 시간만 사용한다.
        return timing.AnimationDuration;

    }
}
