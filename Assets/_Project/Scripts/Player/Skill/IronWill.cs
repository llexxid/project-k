using System.Collections.Generic;
using Scripts.Monster;
using UnityEngine;
using KingdomIdle.Balance;
using KingdomIdle.Combat;

public sealed class IronWill : ActiveSkill
{
    private readonly float _cooldown, _duration;
    private readonly decimal _shieldFraction;
    private readonly List<(Monster target, int generation)> _targets = new(8);
    public override string DisplayName => "강철의 의지";
    public override float Cooldown => _cooldown;
    public override bool IsSelfTriggered => true;
    public IronWill(Player player, float cooldown, float healPercent, float duration) : base(player)
    {
        _cooldown = cooldown; _duration = duration;
        // Preserve the previous total defensive budget: 4% x 5s becomes a 20% shield.
        _shieldFraction = (decimal)(healPercent * duration);
    }
    public override bool CanExecute() => _player.isActiveAndEnabled && !_player.Combatant.Health.IsDead;
    internal override void CancelCast() => _targets.Clear();
    public override float Execute()
    {
        int life = _player.LifeGeneration;
        var set = CombatSet.Capture();
        var job = _player.playerStatus.JobName;
        _player.PlaySkillAnimation("IronWill", .65f);
        _player.GrantShield(BalanceMath.Floor(_player.Combatant.Stats.Final.MaxHP * _shieldFraction), _duration);
        _targets.Clear();
        if (_player == null || _player.Combatant.Health.IsDead || life != _player.LifeGeneration || !set.IsCurrent || job != _player.playerStatus.JobName) return 0f;
        foreach (var monster in CombatMotion.Monsters)
            if (monster != null && Vector2.Distance(monster.transform.position, _player.transform.position) <= 2.2f)
                _targets.Add((monster, monster.AllocGen));
        for (int i = 0; i < _targets.Count; i++)
        {
            var (monster, generation) = _targets[i];
            if (_player == null || _player.Combatant.Health.IsDead || life != _player.LifeGeneration || !set.IsCurrent) break;
            if (monster != null && monster.AllocGen == generation) monster.TryTaunt(_player);
        }
        _targets.Clear();
        _nextAvailableTime = Time.time + _cooldown;
        return .65f;
    }
}
