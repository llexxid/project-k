using KingdomIdle.Combat;
using Scripts.Monster;
using System.Collections.Generic;
using UnityEngine;

internal sealed class BasicAttackProjectile
{
    private readonly Player _player;
    private readonly Queue<MageProjectile> _pool = new Queue<MageProjectile>();
    private bool _released;
    private readonly SkillAction _action;
    private readonly int _skillId;

    private const float PROJECTILE_LIFETIME = 10f;

    internal BasicAttackProjectile(Player player, PlayerSkillSO skill, SkillAction action)
    {
        _player = player;
        _action = action;
        _skillId = skill.SkillId;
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
            _action.speed,
            attack, set,
            _action.radius,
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

        var prefab = _action.prefab != null ? _action.prefab.GetComponent<MageProjectile>() : null;
        if (prefab == null)
        {
            Debug.LogWarning("[BasicAttackProjectile] MageProjectile 프리팹이 스킬 행동에 할당되지 않았습니다.");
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

    internal void ReleaseResources()
    {
        _released = true;
        while (_pool.Count > 0)
        {
            var projectile = _pool.Dequeue();
            if (projectile != null) Object.Destroy(projectile.gameObject);
        }
    }
}
