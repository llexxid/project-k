using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 투사체 기본공격 (Mage · Elite_Mage).
/// 공격 애니메이션 발사 시점에 투사체 발사 → 적 접촉 또는 수명 만료 시 소멸.
/// </summary>
public sealed class BasicAttackProjectile : ActiveSkill
{
    private readonly float _range;
    private readonly float _aoeRadius;
    private readonly float _projectileSpeed;
    private readonly float _damageMultiplier;
    private readonly Queue<MageProjectile> _pool = new Queue<MageProjectile>();
    private bool _released;
    private readonly SkillAction _action;
    private readonly int _skillId;

    private const float PROJECTILE_LIFETIME = 10f;

    public override string DisplayName => "기본공격";
    public override float Cooldown => _player.Combatant.Stats.Final.AttackInterval;
    public float Range => _range;

    public BasicAttackProjectile(Player player, float range, float aoeRadius, float projectileSpeed = 4f, float damageMultiplier = 1f)
        : base(player)
    {
        _range = range;
        _aoeRadius = aoeRadius;
        _projectileSpeed = projectileSpeed;
        _damageMultiplier = damageMultiplier;
    }

    internal BasicAttackProjectile(Player player, PlayerSkillSO skill, SkillAction action)
        : this(player, skill.range, action.radius, action.speed)
    {
        _action = action;
        _skillId = skill.SkillId;
    }

    public override bool CanExecute()
    {
        var target = _player.CurrentTarget;
        if (target == null || !target.isActiveAndEnabled || target.AllocGen != _player.TargetGeneration ||
            target.Combatant.Health.IsDead) return false;

        float dist = Vector2.Distance(_player.VfxFootPosition, target.targetPos);
        return dist <= _range;
    }

    public override float Execute()
    {
        _player.SetPendingProjectile(_player.CurrentTarget);
        var timing = _player.PlayBasicSkillAnimation(Cooldown, (decimal)_damageMultiplier);
        _nextAvailableTime = Time.time + timing.EffectiveInterval;
        return timing.AnimationDuration;
    }

    internal void OnProjectileRelease(Monster target, in AttackSnapshot attack, in CombatSet set, long maxHP = 0)
    {
        MageProjectile projectile = GetProjectile();

        if (projectile == null)
            return;

        projectile.transform.position =
            _player.transform.position + new Vector3(Mathf.Sign(_player.transform.localScale.x) * .24f, .35f, 0);
        
        projectile.FireToTarget(
            target,
            _projectileSpeed,
            attack, set,
            _aoeRadius,
            PROJECTILE_LIFETIME, _action, _skillId, _player, maxHP);

        KingdomIdle.Combat.CombatAudio.PlayerImpact(_player, true);

    }

    private MageProjectile GetProjectile()
    {
        if (_released) return null;
        while (_pool.Count > 0)
        {
            var p = _pool.Dequeue();
            if (p != null)
            {
                p.gameObject.SetActive(true);
                return p;
            }
        }

        var prefab = _action?.prefab != null ? _action.prefab.GetComponent<MageProjectile>() : _player.MageProjectilePrefab;
        if (prefab == null)
        {
            Debug.LogWarning("[BasicAttackProjectile] MageProjectile 프리팹이 Player에 할당되지 않았습니다.");
            return null;
        }

        var obj = Object.Instantiate(prefab.gameObject);
        var mp = obj.GetComponent<MageProjectile>();
        mp.Init(ReturnToPool);
        return mp;
    }

    private void ReturnToPool(MageProjectile p)
    {
        if (p == null) return;
        p.gameObject.SetActive(false);
        // Projectiles already in flight keep their hit, but a retired skill never keeps a pool.
        if (_released) { Object.Destroy(p.gameObject); return; }
        _pool.Enqueue(p);
    }

    public override void ReleaseResources()
    {
        _released = true;
        while (_pool.Count > 0)
        {
            var projectile = _pool.Dequeue();
            if (projectile != null) Object.Destroy(projectile.gameObject);
        }
    }
}
