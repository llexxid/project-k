using Scripts.Core;
using Scripts.Monster;
using UnityEngine;
using UnityEngine.Pool;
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
    private static string CurrentBattleId
    {
        get
        {
#if UNITY_EDITOR
            if (SkillSandbox.Active) return null;
#endif
            return LocalProgression.State.ActiveBattleId;
        }
    }
    private float _dissipateLength;

    private float _returnTime = -1f;

    private Animator _animator;
    private static readonly int _isHitHash = Animator.StringToHash("IsHit");

    private System.Action<MageProjectile> _onReturn;

    private MonsterTarget[] _impactTargets = new MonsterTarget[3];
    private SkillAction _action;
    private Player _caster;
    private int _life, _skillId, _source;
    private long _maxHP;
    private Monster _original;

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
        float lifetime, SkillAction action = null, int skillId = 0, Player caster = null, long maxHP = 0)
    {
        _alive = true;
        _returnTime = -1f;

        _speed = speed;
        _action = action;
        _caster = caster;
        _life = caster != null ? caster.LifeGeneration : 0;
        _source = caster != null ? caster.PlayerIndex : 0;
        _maxHP = maxHP;
        _skillId = skillId;
        _original = target;
        _attack = attack;
        _set = set;
        _aoeRadius = aoeRadius;
        _expireTime = Time.time + lifetime;

        _battle = CurrentBattleId;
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
        if (!_set.IsCurrent || CurrentBattleId != _battle) { DoReturnToPool(); return; }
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
        !_target.Combatant.Health.IsDead;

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

        using var pool = ListPool<MonsterTarget>.Get(out var candidates);
        CombatMotion.CollectTargets(candidates, _set);
        if (!_set.IsCurrent || CurrentBattleId != _battle) { DoReturnToPool(); return; }

        int limit = _action == null ? 3 : _action.maxTargets > 0 ? Mathf.Min(_action.maxTargets, candidates.Count) : candidates.Count;
        if (_impactTargets.Length < limit) System.Array.Resize(ref _impactTargets, limit);
        int hits = 0;
        Monster primary = CanTrackCurrentTarget() ? _target : null;
        if (limit > 0 && primary != null && Vector2.Distance(transform.position, Aim(primary)) <= _aoeRadius)
            _impactTargets[hits++] = new MonsterTarget(primary);
        foreach (var candidate in candidates)
        {
            if (hits == limit || _aoeRadius <= 0) break;
            var monster = candidate.Monster;
            if (!candidate.Alive || monster == _original ||
                Vector2.Distance(transform.position, Aim(monster)) > _aoeRadius) continue;
            _impactTargets[hits++] = candidate;
        }
        for (int i = 0; i < hits; i++)
        {
            var candidate = _impactTargets[i];
            _impactTargets[i] = default;
            if (!_set.IsCurrent || CurrentBattleId != _battle || !candidate.Alive) continue;
            CombatDiagnostics.Record("player-projectile-hit", this, candidate.Monster);
            if (_action == null) candidate.Monster.TakeHit(_attack, out _);
            else PlayerSkillCast.ApplyEnemy(_action, candidate, _attack, _set, _caster, _source, _life, _skillId, _maxHP);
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
        _original = null;
        _caster = null;
        _action = null;
        _onReturn?.Invoke(this);
    }
    private static Vector2 Aim(Monster target) => target == null ? Vector2.zero : (Vector2)target.targetPos + Vector2.up * .35f;
}
