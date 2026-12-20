using KingdomIdle.Combat;
using Scripts.Core;
using UnityEngine;

public partial class Player
{
    public int LifeGeneration { get; private set; }
    public int BasicAttackSerial { get; private set; }
    private float _pendingImpactAt;
    private float _vfxFootY = -.5f, _vfxHeadY = .5f;
    private SpriteRenderer _bodyRenderer;
    public Vector3 VfxFootPosition => transform.TransformPoint(Vector3.up * _vfxFootY);
    public Vector3 VfxHeadPosition => transform.TransformPoint(Vector3.up * _vfxHeadY);
    public void SetVfxBodyAnchors(float foot, float head) { _vfxFootY = foot; _vfxHeadY = head; }
    private void OnEnable() { if (!CombatMotion.Players.Contains(this)) CombatMotion.Players.Add(this); }
    private void OnDisable() { CombatMotion.Players.Remove(this); CancelCombat(); Combatant.ClearTemporary(); }
    private void OnDestroy()
    {
        Combatant.Effects.Changed -= OnEffectsChanged;
        Combatant.Damaged -= OnDamaged;
        skillSystem?.ReleaseResources();
    }

    private void LateUpdate()
    {
        if (!Combatant.Health.IsDead && !IsInAttackAnimation && !playerOrder.IsAbort && (Combatant.Effects.Restrictions & ControlRestriction.Move) == 0)
        {
            Vector2 feet = VfxFootPosition;
            Vector2 delta = CombatMotion.Clamp(feet + CombatMotion.Separate(transform, CombatMotion.PlayerRadius, 1.2f)) - feet;
            transform.position += new Vector3(delta.x, delta.y, 0);
        }
        CombatVfxOrder.ApplyBody(_bodyRenderer, VfxFootPosition.y, true);
    }

    public bool IsInMeleeReach(Vector3 target, float range, float lane = CombatMotion.MeleeLane) =>
        CombatMotion.InFront(VfxFootPosition, target, Mathf.Sign(transform.localScale.x), range, lane);

    public void GrantShield(long amount, float duration)
    {
        int life = LifeGeneration;
        Combatant.Tick(CombatMotion.NowUs);
        if (this == null || !isActiveAndEnabled || Combatant.Health.IsDead || life != LifeGeneration) return;
        Combatant.Effects.GrantShield(amount, CombatMotion.DurationUs(duration), PlayerIndex);
    }

    private void OnEffectsChanged()
    {
        if (!isActiveAndEnabled || Combatant.Health.IsDead) return;
        var effects = Combatant.Effects;
        if ((effects.State & (CombatState.Stun | CombatState.Slow | CombatState.Shield)) != 0)
            CombatStatusVisuals.Ensure(this);

        bool attack = (effects.Restrictions & ControlRestriction.Attack) != 0;
        bool skill = (effects.Restrictions & ControlRestriction.Skill) != 0;
        if (attack && skill)
        {
            if (!_pendingBasic && !_pendingAnimRecovery && !IsInAttackAnimation && !skillSystem.HasActiveSpecial) return;
            CancelCast();
        }
        else if (attack && _pendingBasic)
        {
            CancelBasic();
            _attackAnimEndTime = 0;
        }
        else if (skill && (_pendingAnimRecovery || skillSystem.HasActiveSpecial))
        {
            skillSystem.CancelCast();
            _pendingAnimRecovery = false;
            if (_pendingBasic) return;
            _attackAnimEndTime = 0;
        }
        else return;

        // 일부 직업 모션은 종료 전이가 없어서, 기존 모션 복귀 경로와 동일하게 끝 지점으로 이동한다.
        if (_am != null) _am.Play(AttackStateHash, 0, 1f);
        SetAnimation(ePlayerAction.Idle);
    }

    private void CancelBasic()
    {
        _pendingBasic = false;
        _pendingSet = default;
        _pendingClip = null;
        _pendingImpactAt = 0;
        _pendingSkillTargets.Clear();
        _hasPendingVFX = false; _pendingVFXPositions.Clear(); _pendingVFXTargets.Clear();
    }

    internal void CancelCast()
    {
        CancelBasic();
        skillSystem?.CancelCast();
        _attackAnimEndTime = 0;
        _pendingAnimRecovery = false;
    }

    private void CancelCombat()
    {
        CancelCast();
        ResetTarget(CurrentTarget);
        LifeGeneration++;
    }
}
