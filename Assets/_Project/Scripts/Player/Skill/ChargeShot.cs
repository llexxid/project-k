using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster;
using UnityEngine;

/// <summary>
/// 집중 사격 (Elite_Archer).
/// 기본공격과 동일 조건 → 애니메이션 후 3연속 타격.
/// 쿨다운은 모든 타격 완료 후 시작.
/// </summary>
public sealed class ChargeShot : ActiveSkill
{
    private readonly float _range;
    private readonly float _cooldown;
    private readonly int _hitCount;
    private readonly float _damageMultiplier;

    private enum Phase { Idle, Animating, Hitting }
    private Phase _phase = Phase.Idle;
    private float _animEndTime;
    private int _hitsRemaining;
    private float _nextHitTime;
    private Monster _target;
    private CombatSet _set;
    private int _ownerLife;
    private int _generation;
    public override bool IsActive => _phase != Phase.Idle;
    private AttackSnapshot _attack;

    private const float HIT_INTERVAL = 0.15f;

    public override string DisplayName => "집중 사격";
    public override float Cooldown => _cooldown;

    public ChargeShot(Player player, float range, float cooldown, int hitCount, float damageMultiplier = 1f) : base(player)
    {
        _range = range;
        _cooldown = cooldown;
        _hitCount = hitCount;
        _damageMultiplier = damageMultiplier;
    }

    public override bool CanExecute()
    {
        var target = _player.CurrentTarget;
        if (target == null) return false;

        var mono = target as MonoBehaviour;
        if (mono == null || !mono.gameObject.activeInHierarchy) return false;

        var mon = mono.GetComponentInParent<Monster>();
        if (mon != null && mon.MonAction == eMonsterAction.Dead) return false;

        float dist = Vector2.Distance(_player.transform.position, target.targetPos);
        return dist <= _range;
    }

    public override float Execute()
    {
        _target = _player.CurrentTarget;
        _generation = _player.TargetGeneration;
        _ownerLife = _player.LifeGeneration;
        _set = CombatSet.Capture();
        _attack = _player.Combatant.CaptureAttack((decimal)_damageMultiplier);
        _hitsRemaining = _hitCount;

        string animName = "Tripple_Shot_Anim";
        float animLen = 0.5f;
        _player.PlaySkillAnimation(animName, animLen);

        _phase = Phase.Animating;
        _animEndTime = Time.time + animLen;

        // 모든 타격 완료 전까지 쿨다운 시작하지 않음
        _nextAvailableTime = Time.time + _cooldown;

        return 0.8f;
    }

    public override void Tick()
    {
        if (_phase == Phase.Idle) return;
        if (!_set.IsCurrent || !_player.isActiveAndEnabled || _player.IsDead || _player.LifeGeneration != _ownerLife)
        {
            CancelCast();
            return;
        }

        if (_phase == Phase.Animating && Time.time >= _animEndTime)
        {
            _phase = Phase.Hitting;
            _nextHitTime = _animEndTime;
        }

        while (_phase == Phase.Hitting && Time.time >= _nextHitTime && _hitsRemaining > 0)
        {
            ApplyOneHit();
            _hitsRemaining--;
            _nextHitTime += HIT_INTERVAL;

            if (_hitsRemaining <= 0)
            {
                CancelCast();
            }
        }
    }

    internal override void CancelCast()
    {
        _phase = Phase.Idle;
        _target = null;
        _set = default;
    }

    private void ApplyOneHit()
    {
        if (_set.IsCurrent && _player.LifeGeneration == _ownerLife && _target != null && _target.isActiveAndEnabled &&
            _target.MonAction != eMonsterAction.Dead && _target.AllocGen == _generation)
            _target.TakeHit(_attack, out _);
    }
}
