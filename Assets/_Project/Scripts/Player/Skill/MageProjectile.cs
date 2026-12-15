using Scripts.Core;
using Scripts.Monster;
using UnityEngine;
using KingdomIdle.Combat;
using KingdomIdle.Balance;

/// <summary>
/// Mage 기본공격 투사체 (MagicMissile 프리팹에 부착).
/// 대상 또는 마지막 확인 위치로 이동 → 도착 시 소범위 AoE 피해 → 소멸 애니메이션 후 풀 반환.
/// 기존 MagicMissile 프리팹 구성: SpriteRenderer + CircleCollider2D(trigger) + Animator.
/// </summary>
public class MageProjectile : MonoBehaviour
{
    private float _speed;
    private AttackSnapshot _attack;
    private CombatSet _set;
    private float _aoeRadius;
    private float _expireTime;
    private bool _alive;
    private string _battle;
    private float _dissipateLength;

    private float _returnTime = -1f;

    private Animator _animator;
    private static readonly int _isHitHash = Animator.StringToHash("IsHit");

    private System.Action<MageProjectile> _onReturn;

    private readonly Monster[] _impactTargets = new Monster[3];
    private readonly int[] _impactGenerations = new int[3];

    private Monster _target;
    private Vector2 _lastKnownTargetPosition;
    private int _targetAllocGeneration;
    private const float ImpactDistance = 0.03f;

    /// <summary>풀 생성 시 1회 호출.</summary>
    public void Init(System.Action<MageProjectile> onReturn)
    {
        _onReturn = onReturn;
        _animator = GetComponent<Animator>();
        _dissipateLength = GetDissipateClipLength();

        var col = GetComponent<CircleCollider2D>();
        if (col != null) col.isTrigger = true;
    }

    internal void FireToTarget(
        Monster target,
        float speed,
        in AttackSnapshot attack, in CombatSet set,
        float aoeRadius,
        float lifetime)
    {
        _alive = true;
        _returnTime = -1f;

        _speed = speed;
        _attack = attack;
        _set = set;
        _aoeRadius = aoeRadius;
        _expireTime = Time.time + lifetime;

        _battle = LocalProgression.State.ActiveBattleId;
        _target = target;
        _targetAllocGeneration = target.AllocGen;
        _lastKnownTargetPosition = Aim(target);
        var direction = (_lastKnownTargetPosition - (Vector2)transform.position).normalized;

        // 애니메이터 리셋 → 비행 상태로
        if (_animator != null)
        {
            _animator.ResetTrigger(_isHitHash);
            _animator.Play("MagicMissile", 0, 0f);
        }
        
        // 이동 방향으로 스프라이트 회전 (기본 스프라이트가 오른쪽을 향한다고 가정)
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(0f, 0f, angle);
    }

    private void Update()
    {
        // 소멸 애니메이션 대기 후 풀 반환
        if (_returnTime > 0f)
        {
            if (Time.time >= _returnTime)
            {
                _returnTime = -1f;
                DoReturnToPool();
            }
            return;
        }
        if (!_alive) return;
        if (!_set.IsCurrent || LocalProgression.State.ActiveBattleId != _battle) { DoReturnToPool(); return; }
        if (CanTrackCurrentTarget())
        {
            _lastKnownTargetPosition =
                Aim(_target);
        }
        else
        {
            // 마지막 위치를 목적지로 확정하고 풀 재사용된 타겟을 다시 읽지 않는다.
            ClearTargetReference();
        }
        //이동
        Vector2 currentPosition = transform.position;
        
        Vector2 nextPosition = Vector2.MoveTowards(
            currentPosition,
            _lastKnownTargetPosition,
            _speed * Time.deltaTime);
        
        transform.position = nextPosition;

        Vector2 movement = nextPosition - currentPosition;
        UpdateRotation(movement);
        
        Vector2 remaining =
            _lastKnownTargetPosition - nextPosition;

        if (remaining.sqrMagnitude <=
            ImpactDistance * ImpactDistance)
        {
            // 폭발 중심을 목적지에 정확히 맞춘다.
            transform.position = _lastKnownTargetPosition;

            Explode();
            return;
        }

        // 수명 초과 → 소멸
        if (Time.time >= _expireTime)
            DoReturnToPool();
        
    }
    
    private bool CanTrackCurrentTarget() =>
        _target != null && _target.isActiveAndEnabled && _target.AllocGen == _targetAllocGeneration &&
        _target.MonAction != eMonsterAction.Dead;

    private void UpdateRotation(Vector2 movement)
    {
        if (movement.sqrMagnitude < 0.0001f)
            return;

        float angle =
            Mathf.Atan2(movement.y, movement.x)
            * Mathf.Rad2Deg;

        transform.rotation =
            Quaternion.Euler(0f, 0f, angle);
    }
    private void ClearTargetReference()
    {
        _target = null;
        _targetAllocGeneration = 0;
    }
    private void Explode()
    {
        _alive = false;

        // Use the same body anchor as flight. Tall sprite colliders can miss a feet-level
        // overlap query even when the projectile visibly reaches its selected victim.
        int hits = 0;
        Monster primary = CanTrackCurrentTarget() ? _target : null;
        if (primary != null && Vector2.Distance(transform.position, Aim(primary)) <= _aoeRadius)
        { _impactTargets[hits] = primary; _impactGenerations[hits++] = primary.AllocGen; }
        foreach (var monster in CombatMotion.Monsters)
        {
            if (hits >= 3) break;
            if (monster == null || monster == primary || monster.MonAction == eMonsterAction.Dead ||
                Vector2.Distance(transform.position, Aim(monster)) > _aoeRadius) continue;
            _impactTargets[hits] = monster; _impactGenerations[hits++] = monster.AllocGen;
        }
        // Damage can retire a monster or end a wave. Never mutate the live registry
        // while enumerating it, or hit a pooled instance reused by the next wave.
        for (int i = 0; i < hits; i++)
        {
            var monster = _impactTargets[i]; _impactTargets[i] = null;
            if (!_set.IsCurrent || LocalProgression.State.ActiveBattleId != _battle || monster == null ||
                !monster.isActiveAndEnabled || monster.MonAction == eMonsterAction.Dead ||
                monster.AllocGen != _impactGenerations[i]) continue;
            CombatDiagnostics.Record("player-projectile-hit", this, monster);
            monster.TakeHit(_attack, out _);
        }

        // 소멸 애니메이션 재생 → 끝나면 풀 반환
        if (_animator != null)
        {
            _animator.SetTrigger(_isHitHash);
            _returnTime = Time.time + _dissipateLength;
        }
        else
        {
            DoReturnToPool();
        }
    }

    private float GetDissipateClipLength()
    {
        if (_animator == null || _animator.runtimeAnimatorController == null)
            return 0.3f;

        foreach (var clip in _animator.runtimeAnimatorController.animationClips)
        {
            if (string.Equals(clip.name, "MagicMissile_Dissipate", System.StringComparison.OrdinalIgnoreCase))
                return clip.length;
        }
        return 0.3f;
    }

    private void DoReturnToPool()
    {
        _alive = false;
        _returnTime = -1f;
        ClearTargetReference();
        _set = default;
        _battle = null;
        _onReturn?.Invoke(this);
    }
    private static Vector2 Aim(Monster target) => target == null ? Vector2.zero : (Vector2)target.targetPos + Vector2.up * .35f;
}
