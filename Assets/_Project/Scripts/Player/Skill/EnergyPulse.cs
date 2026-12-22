using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 에너지 파동 (Elite_Mage).
/// 가까운 적을 밀쳐내는 방어용 파동. 보스에는 피해만 적용한다.
/// CastEnergyPulse 애니메이션 + VFX 동시 재생.
/// 재생 중에는 기본공격 차단 (IsActive).
/// </summary>
public sealed class EnergyPulse : ActiveSkill
{
    private static readonly StatusEffectDefinition Stun = StatusEffectDefinition.Stun(
        EffectSource.JobSkill, (int)SpecialSkillKind.EnergyPulse, effectKey: 1, durationUs: 1_000_000);
    private readonly float _triggerRange;
    private readonly float _cooldown;
    private readonly float _knockbackForce;
    private readonly float _damageMultiplier;
    private readonly List<(Monster monster, int generation)> _targets = new(6);
    private CombatSet _set;
    private AttackSnapshot _attack;

    private EnergyPulseVFX _vfxInstance;
    private bool _isPlaying;
    private float _playEndTime, _impactTime;
    private int _lifeGeneration;
    private bool _impactPending;

    public override string DisplayName => "힘의 파동";
    public override float Cooldown => _cooldown;
    public override bool IsActive => _isPlaying;
    public override bool IsSelfTriggered => true;

    public EnergyPulse(Player player, ActiveSkill basicAttack,
                       float triggerRange, float cooldown, float knockbackForce, float damageMultiplier = .35f)
        : base(player)
    {
        _triggerRange = triggerRange;
        _cooldown = cooldown;
        _knockbackForce = knockbackForce;
        _damageMultiplier = damageMultiplier;
    }

    public override bool CanExecute()
    {
        if (!_player.isActiveAndEnabled || _player.Combatant.Health.IsDead || _isPlaying) return false;
        _targets.Clear();
        foreach (var mon in CombatMotion.Monsters)
            if (InRange(mon)) _targets.Add((mon, mon.AllocGen));
        for (int i = 0; i < _targets.Count; i++)
        {
            var (mon, generation) = _targets[i];
            if (mon == null || mon.AllocGen != generation) continue;
            mon.Combatant.Tick(CombatMotion.NowUs);
            if (mon != null && generation == mon.AllocGen && InRange(mon)) return true;
        }
        return false;
    }

    private bool InRange(Monster mon) => mon != null && mon.isActiveAndEnabled && !mon.Combatant.Health.IsDead &&
        ((Vector2)(mon.transform.position-_player.transform.position)).sqrMagnitude <= _triggerRange*_triggerRange;

    public override float Execute()
    {
        _attack = _player.Combatant.CaptureAttack((decimal)_damageMultiplier);
        _set = CombatSet.Capture();
        _player.PlaySkillAnimation("CastEnergyPulse", .7f);
        _lifeGeneration = _player.LifeGeneration;
        _isPlaying = _impactPending = true;
        _impactTime = Time.time + .2f;
        _playEndTime = Time.time + .7f;
        _nextAvailableTime = Time.time + _cooldown;
        return .7f;
    }

    private void Impact()
    {
        // Resolve where the wave expands, after the casting pose, using living targets.
        _targets.Clear();
        foreach (var mon in CombatMotion.Monsters)
            if (InRange(mon)) _targets.Add((mon, mon.AllocGen));

        // 마지막 적 처치로 세트가 끝나기 전에 이번 파동의 연출을 시작한다.
        SpawnVFX();
        for (int i = 0; i < _targets.Count; i++)
        {
            var (mon, generation) = _targets[i];
            if (!_set.IsCurrent || _player.LifeGeneration != _lifeGeneration) return;
            if (mon == null || !mon.isActiveAndEnabled || mon.AllocGen != generation || mon.Combatant.Health.IsDead) continue;
            CombatDiagnostics.Record(mon.IsBalanceBoss ? "pulse-boss-immune" : "pulse-control",_player,mon);
            if (!mon.TakeHit(_attack, out _) || mon == null || mon.AllocGen != generation ||
                !mon.isActiveAndEnabled || mon.Combatant.Health.IsDead || !_set.IsCurrent || mon.IsBalanceBoss ||
                _player == null || _player.Combatant.Health.IsDead || _player.LifeGeneration != _lifeGeneration) continue;

            Vector2 dir = ((Vector2)mon.transform.position - (Vector2)_player.transform.position).normalized;
            if (dir.sqrMagnitude < .001f) dir = _player.transform.localScale.x < 0 ? Vector2.left : Vector2.right;
            mon.ApplyKnockback(dir, _knockbackForce);
            mon.Combatant.Effects.Apply(Stun, new EffectContext(_player.PlayerIndex, _lifeGeneration));
        }
    }

    public override void Tick()
    {
        if (!_isPlaying) return;
        if (!_set.IsCurrent || _player.Combatant.Health.IsDead || !_player.isActiveAndEnabled || _player.LifeGeneration != _lifeGeneration)
        { CancelCast(); return; }
        if (_impactPending && Time.time >= _impactTime) { _impactPending = false; Impact(); }
        if (_isPlaying && Time.time >= _playEndTime)
            CancelCast();
    }

    private void SpawnVFX()
    {
        var prefab = _player.EnergyPulseVFXPrefab;
        if (prefab == null) return;

        if (_vfxInstance == null)
        {
            var obj = Object.Instantiate(prefab.gameObject);
            _vfxInstance = obj.GetComponent<EnergyPulseVFX>();
            _vfxInstance.Init();
        }

        _vfxInstance.Play(_player.transform.position);
    }

    internal override void CancelCast()
    {
        _isPlaying = _impactPending = false;
        _targets.Clear();
        _set = default;
    }

    public override void ReleaseResources()
    {
        CancelCast();
        if (_vfxInstance != null) _vfxInstance.ReleaseWhenFinished();
        _vfxInstance = null;
    }
}
