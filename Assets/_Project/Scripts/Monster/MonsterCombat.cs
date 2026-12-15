using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster.State;
using UnityEngine;

namespace Scripts.Monster
{
    public partial class Monster
    {
        [Header("Combat motion")]
        [SerializeField, Range(.05f, .95f)] private float _impactNormalized = .5f;
        [SerializeField] private GameObject _projectilePrefab;
        [SerializeField] private ShamanTotemStrike _totemPrefab;
        [SerializeField, Min(1)] private float _projectileSpeed = 4.5f;
        [SerializeField, Min(0)] private float _projectileArc = .12f;
        [SerializeField] private float _projectileAngle;
        [SerializeField] private CombatSoundCue _attackSound=CombatSoundCue.Heavy;
        [SerializeField] private bool _usesTongueAttack;
        [SerializeField] private bool _retreatAfterAttack;
        private float _retreatUntil, _retreatStarted;
        private Player _attackTarget, _tauntOwner;
        private int _attackTargetGeneration, _tauntGeneration;
        private AttackSnapshot _attack;
        private CombatSet _attackSet;
        private float _impactAt, _attackEnds;
        private bool _pendingImpact;
        private MonsterMoveState _moveState;
        private MonsterAttackState _attackState;
        private MonsterIdleState _idleState;
        private SpriteRenderer _bodyRenderer;
        public bool IsRangedAttack => _usesTongueAttack || _projectilePrefab != null || _totemPrefab != null;
        public bool IsRetreating => _retreatAfterAttack && Time.time < _retreatUntil;
        private float TongueLane => Mathf.Max(CombatMotion.MeleeImpactLane, _bodyHeight * .45f);
        public float BodyRadius => Mathf.Clamp(_bodyHeight * .34f, .19f, .5f);
        public float AttackInterval => Combatant.Stats.Final.AttackInterval;
        public bool IsAttackLocked => Time.time < _attackEnds;
        public bool HasTaunt => _tauntOwner != null && _tauntOwner.isActiveAndEnabled && !_tauntOwner.IsDead && _tauntOwner.LifeGeneration == _tauntGeneration;
        public Player TauntOwner => HasTaunt ? _tauntOwner : null;

        private void OnEnable() { if (!CombatMotion.Monsters.Contains(this)) CombatMotion.Monsters.Add(this); }
        private void OnDisable() { CombatMotion.Monsters.Remove(this); ResetCombat(); }

        private void ResetCombat()
        {
            _tauntOwner = null;
            SetTarget(null);
            CancelAttack();
            _knockbackVelocity = Vector2.zero;
            // 풀 할당은 스폰 수치 적용보다 먼저다. 첫 할당은 프리팹, 재할당은 직전 기준 간격을 쓴다.
            float interval = Combatant.Stats.Permanent.AttackInterval;
            if (interval == 0) interval = Mathf.Max(.7f, (float)_stat._atkSpeed);
            _lastAttackTime = Time.time - interval + .25f;
            transform.rotation = Quaternion.identity; _facingDir = 1;
        }

        public bool TryTaunt(Player knight)
        {
            if (HasTaunt || knight == null || knight.IsDead || Combatant.Health.IsDead) return false;
            _tauntOwner = knight; _tauntGeneration = knight.LifeGeneration;
            CombatStatusVisuals.Ensure(this);
            CancelAttack(); SetTarget(knight);
            CombatDiagnostics.Record("taunt",this,knight);
            return true;
        }

        public void AcquireTarget()
        {
            if (HasTaunt) { SetTarget(_tauntOwner); return; }
            _tauntOwner = null;
            if (Target is Player current && current.isActiveAndEnabled && !current.IsDead) return;
            SetTarget(null);
            Player best = null; float nearest = float.MaxValue;
            foreach (var candidate in CombatMotion.Players)
            {
                if (candidate == null || candidate.IsDead) continue;
                float distance = (candidate.VfxFootPosition - FootPosition).sqrMagnitude;
                if (distance < nearest) { nearest = distance; best = candidate; }
            }
            SetTarget(best);
        }

        public bool CanReachTarget()
        {
            AcquireTarget();
            if (Target is not Player player || player.IsDead) return false;
            Vector2 delta = player.VfxFootPosition - FootPosition;
            // The tongue can strike an adjacent body; melee's .52 minimum and narrow lane do not apply.
            if (_usesTongueAttack) return Mathf.Abs(delta.x) <= AttackRadius && Mathf.Abs(delta.y) <= TongueLane;
            if (IsRangedAttack) return delta.sqrMagnitude <= AttackRadius * AttackRadius;
            return CombatMotion.InFront(FootPosition, player.VfxFootPosition, delta.x < 0 ? -1 : 1,
                AttackRadius, CombatMotion.MeleeLane + (IsBalanceBoss ? .12f : 0));
        }

        public void ApproachTarget()
        {
            if (IsAttackLocked) return;
            if (Target is not Player player || player.IsDead) { SetIdle(); return; }
            Vector2 current = FootPosition, target = player.VfxFootPosition;
            Vector2 destination = IsRangedAttack ? target : CombatMotion.Approach(current, target, AttackRadius, Mathf.Abs(GetInstanceID()));
            if (_retreatAfterAttack)
            {
                if (IsRetreating)
                {
                    var threat = NearestRetreatThreat();
                    Vector2 away = threat != null ? current - (Vector2)threat.VfxFootPosition : Vector2.zero;
                    if (threat != null && away.sqrMagnitude < .001f) away = FacingDir > 0 ? Vector2.left : Vector2.right;
                    destination = ClampCombatPosition(current + away.normalized * .85f);
                    if (threat == null || (destination - current).sqrMagnitude <= .005f) EndRetreat();
                }
                if (!IsRetreating)
                {
                    Vector2 away = current - target;
                    if (away.sqrMagnitude < .001f) away = FacingDir > 0 ? Vector2.left : Vector2.right;
                    // Align the tongue horizontally; thrown bombs approach only to a comfortable casting distance.
                    float side = Mathf.Abs(away.x) < .06f ? -FacingDir : Mathf.Sign(away.x);
                    if (_usesTongueAttack)
                    {
                        destination = target + new Vector2(side * AttackRadius * .7f, 0);
                        // A wall can remove the chosen attack lane; approach from the other side instead of crowding it.
                        if (Mathf.Abs(ClampCombatPosition(destination).x - destination.x) > .01f)
                            destination = target - new Vector2(side * AttackRadius * .7f, 0);
                    }
                    else destination = target + away.normalized * AttackRadius * .8f;
                    destination = ClampCombatPosition(destination);
                }
            }
            if (_monAction != eMonsterAction.Walk) ChangeState(_moveState ??= new MonsterMoveState(this));
            _am.speed = 1;
            SetFlip(target.x - current.x);
            CombatMotion.MoveTowards(this, destination, (float)GetSpeed() * Time.deltaTime, BodyRadius);
        }

        public bool TryBeginAttack()
        {
            if (!isActiveAndEnabled || Combatant.Health.IsDead || _monAI.IsAbort || IsAttackLocked || IsRetreating || !CanReachTarget()) return false;
            if (Time.time < _lastAttackTime + AttackInterval) { SetIdle(); return false; }
            var set = CombatSet.Capture();
            if (!set.IsCurrent) return false;
            _attackSet = set;
            _attack = Combatant.CaptureAttack(1m);
            _attackTarget = Target as Player;
            _attackTargetGeneration = _attackTarget.LifeGeneration;
            SetFlip(_attackTarget.transform.position.x - transform.position.x);
            _lastAttackTime = Time.time;
            CombatDiagnostics.Record("monster-windup",this,_attackTarget,AttackInterval);
            float clipLength = GetAnimationLength(eMonsterAction.Attack);
            float duration = AttackMotionDuration(AttackInterval, clipLength);
            _attackEnds = Time.time + duration;
            _impactAt = Time.time + duration * _impactNormalized;
            _pendingImpact = true;
            ChangeState(_attackState ??= new MonsterAttackState(this));
            _am.speed = Mathf.Max(.05f, clipLength / duration);
            _am.Play("Attack", 0, 0);
            return true;
        }

        private static float AttackMotionDuration(float interval, float clipLength)
        {
            float target = Mathf.Clamp(interval * .6f, .55f, 1.05f);
            // Keep the existing cadence, but never stretch a short authored swing.
            return clipLength > 0 ? Mathf.Min(target, clipLength) : target;
        }

        private void TickCombat()
        {
            if (Combatant.Health.IsDead) { CancelAttack(); return; }
            if (_monAI == null || _monAI.IsAbort) return;
            // Event timing is authoritative; this covers culled animators/missing events.
            if (_pendingImpact && Time.time >= _impactAt + .04f) ResolveAttackImpact();
            if (_retreatUntil > 0 && !IsRetreating) EndRetreat();
            if (_attackEnds > 0 && Time.time >= _attackEnds)
            {
                _attackEnds = 0; SetIdle();
                var threat = _retreatAfterAttack ? NearestRetreatThreat() : null;
                if (threat != null)
                {
                    _retreatStarted = Time.time; _retreatUntil = Time.time + .7f;
                    CombatDiagnostics.Record("monster-retreat-start", this, threat);
                }
            }
        }

        public void ResolveAttackImpact()
        {
            if (!_pendingImpact || Combatant.Health.IsDead || _monAI.IsAbort) return;
            _pendingImpact = false;
            var set = _attackSet;
            _attackSet = default;
            if (!set.IsCurrent || _attackTarget == null || !_attackTarget.isActiveAndEnabled || _attackTarget.IsDead || _attackTarget.LifeGeneration != _attackTargetGeneration) return;
            if (_totemPrefab != null)
            {
                ShamanTotemStrike.Launch(_totemPrefab, this, _attackTarget, _attack, set);
                CombatDiagnostics.Record("monster-summon", this, _attackTarget, AttackInterval);
                CombatAudio.Play(_attackSound, KingdomIdle.UGUI.SoundChannel.Monsters, transform.position);
            }
            else if (_usesTongueAttack)
            {
                Vector2 delta = _attackTarget.VfxFootPosition - FootPosition;
                bool hit = delta.x * FacingDir >= -.1f && Mathf.Abs(delta.x) <= AttackRadius + .1f && Mathf.Abs(delta.y) <= TongueLane + .08f;
                CombatDiagnostics.Record(hit ? "monster-tongue-hit" : "monster-tongue-miss", this, _attackTarget, AttackInterval);
                if (hit)
                {
                    CombatAudio.Play(_attackSound, KingdomIdle.UGUI.SoundChannel.Monsters, transform.position);
                    _attackTarget.TakeHit(_attack, out _);
                }
            }
            else if (_projectilePrefab != null)
            {
                Vector3 muzzle = transform.position + new Vector3(FacingDir * .25f, Mathf.Max(.3f, _bodyHeight * .6f), 0);
                MonsterProjectile.Launch(_projectilePrefab, this, _attackTarget, muzzle, _projectileSpeed, _projectileArc, _projectileAngle, _attack, set);
                CombatDiagnostics.Record("monster-release",this,_attackTarget,AttackInterval);
                CombatAudio.Play(_attackSound,KingdomIdle.UGUI.SoundChannel.Monsters,transform.position);
            }
            else if (CombatMotion.InFront(FootPosition, _attackTarget.VfxFootPosition, FacingDir, AttackRadius + .1f,
                CombatMotion.MeleeImpactLane + (IsBalanceBoss ? .12f : 0)))
            {
                CombatDiagnostics.Record("monster-melee-hit",this,_attackTarget,AttackInterval);
                CombatAudio.Play(_attackSound,KingdomIdle.UGUI.SoundChannel.Monsters,transform.position);
                _attackTarget.TakeHit(_attack, out _);
            }
            else CombatDiagnostics.Record("monster-melee-miss",this,_attackTarget,AttackInterval);
        }

        private Player NearestRetreatThreat()
        {
            Player nearest = null;
            float distance = AttackRadius * AttackRadius * .75f * .75f;
            foreach (var player in CombatMotion.Players)
            {
                if (player == null || !player.isActiveAndEnabled || player.IsDead) continue;
                float candidate = (player.VfxFootPosition - FootPosition).sqrMagnitude;
                if (candidate < distance) { distance = candidate; nearest = player; }
            }
            return nearest;
        }

        private void EndRetreat()
        {
            if (_retreatUntil > 0) CombatDiagnostics.Record("monster-retreat-end", this, null, Time.time - _retreatStarted);
            _retreatUntil = 0;
        }

        private Vector2 ClampCombatPosition(Vector2 point) => _retreatAfterAttack || _usesTongueAttack ?
            CombatMotion.ClampActor(point, BodyRadius, Mathf.Abs(HeadPosition.y - FootPosition.y)) : CombatMotion.Clamp(point);

        private void CancelAttack()
        {
            EndRetreat();
            _pendingImpact = false; _attackTarget = null; _attackSet = default; _attackEnds = 0;
            if (_am != null) _am.speed = 1;
        }

        private void SetIdle()
        {
            if (Combatant.Health.IsDead || _am == null) return;
            _am.speed = 1;
            if (_monAction != eMonsterAction.Idle) ChangeState(_idleState ??= new MonsterIdleState(this));
        }

        private void LateUpdate()
        {
            if (!Combatant.Health.IsDead)
            {
                Vector2 feet = FootPosition;
                Vector2 separation = IsAttackLocked ? Vector2.zero : CombatMotion.Separate(transform, BodyRadius, .8f);
                // Opt-in ranged actors keep their entire body on screen, including during an attack.
                if (!IsAttackLocked || _retreatAfterAttack || _usesTongueAttack)
                {
                    Vector2 delta = ClampCombatPosition(feet + separation) - feet;
                    transform.position += new Vector3(delta.x, delta.y, 0);
                }
            }
            CombatVfxOrder.ApplyBody(_bodyRenderer, FootPosition.y, false);
        }
    }
}
