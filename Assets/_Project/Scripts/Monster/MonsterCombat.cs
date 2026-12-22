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
        private Player _attackTarget;
        private Player _tauntSubscription; // 효과가 제거된 뒤에도 사망 알림을 해제할 때 필요하다.
        private int _attackTargetGeneration;
        private AttackSnapshot _attack;
        private CombatSet _attackSet;
        private float _impactAt, _attackEnds;
        private long _firstAttackUs, _lastAttackUs;
        private bool _pendingImpact;
        private MonsterMoveState _moveState;
        private MonsterAttackState _attackState;
        private MonsterIdleState _idleState;
        private SpriteRenderer _bodyRenderer;
        public bool IsRangedAttack => _usesTongueAttack || _projectilePrefab != null || _totemPrefab != null;
        public bool IsRetreating => _retreatAfterAttack && Time.time < _retreatUntil;
        private float TongueLane => Mathf.Max(CombatMotion.MeleeImpactLane, _bodyHeight * .45f);
        public float BodyRadius => Mathf.Clamp(_bodyHeight * .34f, .19f, .5f);
        public bool IsAttackLocked => Time.time < _attackEnds;
        private StatusEffectInstance ActiveTaunt => (Combatant.Effects.State & CombatState.Taunt) != 0
            ? Combatant.Effects.Find(StatusType.Taunt) : null;
        public bool HasTaunt => TauntOwner != null;
        public Player TauntOwner => ActiveTaunt is { } taunt &&
            IsTauntSource(_tauntSubscription, taunt.SourceId, taunt.SourceGeneration) ? _tauntSubscription : null;

        private static bool IsValidTarget(Player player) =>
            player != null && player.isActiveAndEnabled && !player.Combatant.Health.IsDead;

        // 같은 슬롯과 생명 세대를 가진 다른 객체에 도발을 넘기지 않는다.
        private static bool IsTauntSource(Player player, long slot, int life) =>
            IsValidTarget(player) && player.PlayerIndex == slot && player.LifeGeneration == life &&
            CombatMotion.Players.Contains(player);

        private void OnEnable()
        {
            // 풀은 OnAlloc보다 먼저 오브젝트를 활성화한다.
            if (CombatReady) EnterCombat();
        }

        private void EnterCombat()
        {
            // 같은 할당을 일시적으로 비활성화해도 첫 공격 대기를 다시 시작하지 않는다.
            if (_firstAttackUs == 0 && _lastAttackUs == 0)
            {
                _firstAttackUs = CombatMotion.NowUs + 250000;
                _stateManchine.BeginMachine(_moveState ??= new MonsterMoveState(this));
                _monAI.RecoveryBT();
            }
            if (!CombatMotion.Monsters.Contains(this)) CombatMotion.Monsters.Add(this);
        }

        private void OnDisable()
        {
            CombatMotion.Monsters.Remove(this);
            Combatant.ClearTemporary();
            ResetCombat();
        }

        private void ResetCombat()
        {
            DetachTaunt();
            SetTarget(null);
            CancelAttack();
            _knockbackVelocity = Vector2.zero;
            transform.rotation = Quaternion.identity; _facingDir = 1;
        }

        // 대상의 마지막 주기 피해가 같은 프레임의 공격보다 먼저 끝날 수 있다.
        internal static bool AdvanceTarget(Player target, int generation)
        {
            if (!IsValidTarget(target) || target.LifeGeneration != generation) return false;
            target.Combatant.Tick(CombatMotion.NowUs);
            return IsValidTarget(target) && target.LifeGeneration == generation;
        }

        public bool TryTaunt(Player knight)
        {
            if (!IsValidTarget(knight) || !CombatMotion.IsValidMonster(this)) return false;
            var set = CombatSet.Capture();
            int life = AllocGen, ownerLife = knight.LifeGeneration, sourceId = knight.PlayerIndex;
            bool Valid() => CombatMotion.IsValidMonster(this) && life == AllocGen &&
                set.IsCurrent && IsTauntSource(knight, sourceId, ownerLife);
            if (!Valid() || !AdvanceTarget(knight, ownerLife) || !Valid() || !AdvanceCombat() || !Valid()) return false;
            var effects = Combatant.Effects;
            // Apply의 Changed 콜백 안에서도 실제 시전자와 사망 전환을 확인할 수 있어야 한다.
            if (ActiveTaunt == null)
            {
                _tauntSubscription = knight;
                knight.Combatant.Damaged += OnTauntOwnerDamaged;
            }
            long id;
            try
            {
                id = effects.Apply(IronWill.Taunt, new EffectContext(sourceId, ownerLife));
            }
            finally
            {
                if (life == AllocGen && ActiveTaunt == null) DetachTaunt();
            }
            if (id == 0 || life != AllocGen || ActiveTaunt?.InstanceId != id) return false;
            if (!Valid() || !ReferenceEquals(TauntOwner, knight))
            {
                effects.Remove(id);
                return false;
            }
            CombatStatusVisuals.Ensure(this);
            CancelAttack();
            AcquireTarget();
            CombatDiagnostics.Record("taunt",this,knight);
            return true;
        }

        private void OnTauntOwnerDamaged(DamageResult hit, bool died)
        {
            // Player.OnDeath는 사망 모션이 끝나야 오므로 실제 사망 전환에서 해제한다.
            if (died) RemoveInvalidTaunt();
        }

        private void RemoveInvalidTaunt()
        {
            var taunt = ActiveTaunt;
            if (taunt != null && !IsTauntSource(_tauntSubscription, taunt.SourceId, taunt.SourceGeneration))
                Combatant.Effects.Remove(taunt.InstanceId);
        }

        private void OnEffectsChanged()
        {
            var effects = Combatant.Effects;
            if ((effects.State & CombatState.Taunt) == 0) DetachTaunt();
            if (!isActiveAndEnabled || Combatant.Health.IsDead) return;

            // StopAction이 예약과 모션을 모두 비우므로 같은 기절을 갱신해도 다시 중단하지 않는다.
            var restrictions = effects.Restrictions;
            if ((restrictions & ControlRestriction.Attack) != 0 &&
                (_pendingImpact || IsAttackLocked || IsRetreating || _monAction == eMonsterAction.Attack ||
                 (_monAction == eMonsterAction.Walk && (restrictions & ControlRestriction.Move) != 0)))
                StopAction();
            if ((effects.State & (CombatState.Stun | CombatState.Slow)) != 0)
                CombatStatusVisuals.Ensure(this);
        }

        private void DetachTaunt()
        {
            var owner = _tauntSubscription;
            if (ReferenceEquals(owner, null)) return;
            _tauntSubscription = null;
            owner.Combatant.Damaged -= OnTauntOwnerDamaged;
            ResetTarget(owner);
        }

        public void AcquireTarget(Player requested = null) => SetTarget(SelectTarget(requested));

        private Player SelectTarget(Player requested)
        {
            var forced = TauntOwner;
            if (forced != null) return forced;
            if (IsValidTarget(requested)) return requested;
            if (Target is Player current && IsValidTarget(current)) return current;

            Player best = null; float nearest = float.MaxValue;
            foreach (var candidate in CombatMotion.Players)
            {
                if (!IsValidTarget(candidate)) continue;
                float distance = (candidate.VfxFootPosition - FootPosition).sqrMagnitude;
                if (distance < nearest) { nearest = distance; best = candidate; }
            }
            return best;
        }

        public bool CanReachTarget()
        {
            AcquireTarget();
            if (Target is not Player player || player.Combatant.Health.IsDead) return false;
            Vector2 delta = player.VfxFootPosition - FootPosition;
            // The tongue can strike an adjacent body; melee's .52 minimum and narrow lane do not apply.
            if (_usesTongueAttack) return Mathf.Abs(delta.x) <= AttackRadius && Mathf.Abs(delta.y) <= TongueLane;
            if (IsRangedAttack) return delta.sqrMagnitude <= AttackRadius * AttackRadius;
            return CombatMotion.InFront(FootPosition, player.VfxFootPosition, delta.x < 0 ? -1 : 1,
                AttackRadius, CombatMotion.MeleeLane + (IsBalanceBoss ? .12f : 0));
        }

        public void ApproachTarget()
        {
            if (IsAttackLocked || _monAI.IsAbort || (Combatant.Effects.Restrictions & ControlRestriction.Move) != 0) return;
            if (Target is not Player player || player.Combatant.Health.IsDead) { SetIdle(); return; }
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
            CombatMotion.MoveTowards(this, destination, Combatant.Stats.Final.MoveSpeed * Time.deltaTime, BodyRadius);
        }

        private bool AttackReady(long nowUs)
        {
            if (!CombatReady || !isActiveAndEnabled) return false;
            return _firstAttackUs != 0 ? nowUs >= _firstAttackUs :
                nowUs - _lastAttackUs >= CombatMotion.DurationUs(Combatant.Stats.Final.AttackInterval);
        }

        public bool TryBeginAttack()
        {
            var set = CombatSet.Capture();
            if (!AdvanceCombat() || !set.IsCurrent || _monAI.IsAbort || IsAttackLocked || IsRetreating ||
                (Combatant.Effects.Restrictions & ControlRestriction.Attack) != 0 || !CanReachTarget()) return false;
            long nowUs = CombatMotion.NowUs;
            if (!AttackReady(nowUs)) { SetIdle(); return false; }
            int life = AllocGen;
            var target = (Player)Target;
            int targetLife = target.LifeGeneration;
            if (!AdvanceTarget(target, targetLife) || !ReferenceEquals(Target, target) || life != AllocGen ||
                !CombatMotion.IsValidMonster(this) || _monAI.IsAbort || !set.IsCurrent) return false;
            float interval = Combatant.Stats.Final.AttackInterval;
            _attackSet = set;
            _attack = Combatant.CaptureAttack(1m);
            _attackTarget = target;
            _attackTargetGeneration = targetLife;
            SetFlip(_attackTarget.transform.position.x - transform.position.x);
            CombatDiagnostics.Record("monster-windup",this,_attackTarget,interval);
            float clipLength = GetAnimationLength(eMonsterAction.Attack);
            float duration = AttackMotionDuration(interval, clipLength);
            _attackEnds = Time.time + duration;
            _impactAt = Time.time + duration * _impactNormalized;
            _pendingImpact = true;
            ChangeState(_attackState ??= new MonsterAttackState(this));
            _am.speed = Mathf.Max(.05f, clipLength / duration);
            _am.Play("Attack", 0, 0);
            _firstAttackUs = 0;
            _lastAttackUs = nowUs;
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
            if (!_pendingImpact || !AdvanceCombat()) return;
            // 시각 처리 중 기절하거나 재할당된 생명은 예약을 잃는다.
            if (!_pendingImpact || _monAI.IsAbort || (Combatant.Effects.Restrictions & ControlRestriction.Attack) != 0) return;
            _pendingImpact = false;
            var set = _attackSet;
            _attackSet = default;
            int life = AllocGen;
            var target = _attackTarget;
            if (!set.IsCurrent || !AdvanceTarget(target, _attackTargetGeneration) || !set.IsCurrent ||
                life != AllocGen || !isActiveAndEnabled || Combatant.Health.IsDead || _monAI.IsAbort ||
                !ReferenceEquals(_attackTarget, target)) return;
            float interval = Combatant.Stats.Final.AttackInterval;
            if (_totemPrefab != null)
            {
                ShamanTotemStrike.Launch(_totemPrefab, this, _attackTarget, _attack, set);
                CombatDiagnostics.Record("monster-summon", this, _attackTarget, interval);
                CombatAudio.Play(_attackSound, KingdomIdle.UGUI.SoundChannel.Monsters, transform.position);
            }
            else if (_usesTongueAttack)
            {
                Vector2 delta = _attackTarget.VfxFootPosition - FootPosition;
                bool hit = delta.x * FacingDir >= -.1f && Mathf.Abs(delta.x) <= AttackRadius + .1f && Mathf.Abs(delta.y) <= TongueLane + .08f;
                CombatDiagnostics.Record(hit ? "monster-tongue-hit" : "monster-tongue-miss", this, _attackTarget, interval);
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
                CombatDiagnostics.Record("monster-release",this,_attackTarget,interval);
                CombatAudio.Play(_attackSound,KingdomIdle.UGUI.SoundChannel.Monsters,transform.position);
            }
            else if (CombatMotion.InFront(FootPosition, _attackTarget.VfxFootPosition, FacingDir, AttackRadius + .1f,
                CombatMotion.MeleeImpactLane + (IsBalanceBoss ? .12f : 0)))
            {
                CombatDiagnostics.Record("monster-melee-hit",this,_attackTarget,interval);
                CombatAudio.Play(_attackSound,KingdomIdle.UGUI.SoundChannel.Monsters,transform.position);
                _attackTarget.TakeHit(_attack, out _);
            }
            else CombatDiagnostics.Record("monster-melee-miss",this,_attackTarget,interval);
        }

        private Player NearestRetreatThreat()
        {
            Player nearest = null;
            float distance = AttackRadius * AttackRadius * .75f * .75f;
            foreach (var player in CombatMotion.Players)
            {
                if (player == null || !player.isActiveAndEnabled || player.Combatant.Health.IsDead) continue;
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
            if (!CombatReady) return;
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
