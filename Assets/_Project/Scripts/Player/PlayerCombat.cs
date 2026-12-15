using KingdomIdle.Combat;
using Scripts.Core;
using UnityEngine;

public partial class Player
{
    public int LifeGeneration { get; private set; }
    public int BasicAttackSerial { get; private set; }
    public long ShieldHP => Time.time < _shieldExpires ? Combatant.Health.ShieldHP : 0;
    private float _shieldExpires, _pendingImpactAt;
    private float _vfxFootY = -.5f, _vfxHeadY = .5f;
    private SpriteRenderer _bodyRenderer;
    public Vector3 VfxFootPosition => transform.TransformPoint(Vector3.up * _vfxFootY);
    public Vector3 VfxHeadPosition => transform.TransformPoint(Vector3.up * _vfxHeadY);
    public void SetVfxBodyAnchors(float foot, float head) { _vfxFootY = foot; _vfxHeadY = head; }
    private void OnEnable() { if (!CombatMotion.Players.Contains(this)) CombatMotion.Players.Add(this); }
    private void OnDisable() { CombatMotion.Players.Remove(this); CancelCombat(); }
    private void OnDestroy() { skillSystem?.ReleaseResources(); }

    private void LateUpdate()
    {
        if (!IsDead && !IsInAttackAnimation && !playerOrder.IsAbort)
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
        ExpireShield();
        Combatant.GrantShield(amount);
        _shieldExpires = Time.time + duration;
        CombatStatusVisuals.Ensure(this);
    }

    private void ExpireShield()
    {
        if (Combatant.Health.ShieldHP > 0 && Time.time >= _shieldExpires)
            Combatant.ClearShield();
    }

    private float BasicImpactNormalized(string eventName)
    {
        _pendingClip = null;
        if (_am != null && _am.runtimeAnimatorController != null)
            foreach (var clip in _am.runtimeAnimatorController.animationClips)
                if (clip.name == "Attack_Anim")
                    foreach (var cue in clip.events)
                        if (cue.functionName == eventName || (eventName == "OnSkillHit" && cue.functionName == "OnAttackHit"))
                        {
                            _pendingClip = clip;
                            return Mathf.Clamp01(cue.time / Mathf.Max(.01f, clip.length));
                        }
        return .55f;
    }

    internal void CancelCast()
    {
        _pendingBasic = false;
        _pendingSet = default;
        skillSystem?.CancelCast();
        _pendingClip = null;
        _pendingImpactAt = 0;
        _pendingSkillTargets.Clear();
        _hasPendingVFX = false; _pendingVFXPositions.Clear(); _pendingVFXTargets.Clear();
        _attackAnimEndTime = 0; _pendingAnimRecovery = false;
    }

    private void CancelCombat()
    {
        CancelCast();
        Combatant.ClearShield();
        ResetTarget(CurrentTarget);
        LifeGeneration++;
    }
}
