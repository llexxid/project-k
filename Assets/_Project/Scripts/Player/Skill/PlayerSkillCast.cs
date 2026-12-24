using System.Collections.Generic;
using KingdomIdle.Combat;
using Scripts.Monster;
using UnityEngine;
using UnityEngine.Pool;

// SO에는 제작값만 보관하고 시전·행동별 예약과 투사체 풀은 시전자에게 둔다.
internal sealed class PlayerSkillCast : ActiveSkill
{
    private sealed class Step
    {
        internal SkillAction Action;
        internal int Next;
        internal MonsterTarget Target;
        internal BasicAttackProjectile Projectile;
        internal EnergyPulseVFX Visual;
        internal readonly List<MonsterTarget> Targets = new(3);
    }

    private readonly PlayerSkillSO _skill;
    private readonly Step[] _steps;
    private readonly bool _usesMotion;
    private AttackSnapshot _attack;
    private CombatSet _set;
    private int _life, _source;
    private long _maxHP;
    private float _start, _motion;
    private bool _active;
    internal readonly bool Basic, Ranged;
    public override string DisplayName => _skill.nameKor;
    public override float Cooldown => Basic ? _player.Combatant.Stats.Final.AttackInterval : _skill.baseCooldown;
    internal float ReservedCooldown => Mathf.Max(0, _nextAvailableTime - _start);
    public override bool IsActive => _active;
    public override bool IsSelfTriggered => !Basic;

    internal PlayerSkillCast(Player owner, PlayerSkillSO skill, bool basic) : base(owner)
    {
        _skill = skill;
        Basic = basic;
        _usesMotion = skill.UsesMotion;
        _steps = new Step[skill.actions.Length];
        for (int i = 0; i < _steps.Length; i++)
        {
            var action = skill.actions[i];
            var step = _steps[i] = new Step { Action = action };
            if (action.delivery == Delivery.Projectile)
            {
                Ranged = true;
                step.Projectile = new BasicAttackProjectile(owner, skill, action);
            }
        }
    }

    private MonsterTarget SelectTarget()
    {
        var current = _player.CurrentTarget;
        if (CombatMotion.IsValidMonster(current) && current.AllocGen == _player.TargetGeneration &&
            Vector2.Distance(current.FootPosition, _player.VfxFootPosition) <= _skill.range)
            return new MonsterTarget(current);
        return new MonsterTarget(CombatMotion.NearestEnemy(_player.VfxFootPosition, _skill.range));
    }

    private bool Within(Monster target, float radius) =>
        Vector2.Distance(target.transform.position, _player.transform.position) <= radius;

    public override bool CanExecute()
    {
        if (_active || _steps.Length == 0 || !_player.isActiveAndEnabled || _player.Combatant.Health.IsDead) return false;
        if (Basic)
        {
            var target = _player.CurrentTarget;
            return CombatMotion.IsValidMonster(target) && target.AllocGen == _player.TargetGeneration &&
                (Ranged ? Vector2.Distance(target.FootPosition, _player.VfxFootPosition) <= _skill.range :
                    _player.IsInMeleeReach(target.FootPosition, _skill.range));
        }
        if (_skill.condition == CastCondition.Ready) return true;
        if (_skill.condition == CastCondition.InjuredAlly) return Injured() != null;
        if (Ranged) return SelectTarget().Alive;
        using var pool = ListPool<MonsterTarget>.Get(out var candidates);
        CombatMotion.CollectTargets(candidates, CombatSet.Capture());
        foreach (var candidate in candidates)
            if (candidate.Alive && Within(candidate.Monster, _skill.range)) return true;
        return false;
    }

    private Player Injured()
    {
        foreach (var ally in CombatMotion.Players)
            if (ally != null && !ally.Combatant.Health.IsDead && ally.Combatant.Health.CurrentHP < ally.Combatant.Stats.Final.MaxHP &&
                (_skill.range <= 0 || Vector2.Distance(ally.VfxFootPosition, _player.VfxFootPosition) <= _skill.range))
                return ally;
        return null;
    }

    public override float Execute()
    {
        _life = _player.LifeGeneration;
        _source = _player.PlayerIndex;
        _set = CombatSet.Capture();
        _attack = _player.Combatant.CaptureAttack(1m);
        _maxHP = _player.Combatant.Stats.Final.MaxHP;
        _start = Time.time;
        _motion = float.PositiveInfinity;
        _active = true;
        foreach (var step in _steps)
        {
            step.Next = 0;
            step.Target = Basic ? new MonsterTarget(_player.CurrentTarget) : SelectTarget();
            if (step.Action.target == SkillTarget.Front || step.Action.target == SkillTarget.Enemies && step.Action.retarget != Retarget.EachTime)
                Collect(step);
            if (!Valid() || Basic && (!step.Target.Alive || step.Target.Monster != _player.CurrentTarget))
            {
                CancelCast();
                return 0;
            }
        }
        float duration = _skill.animationDuration;
        float interval = Cooldown;
        if (_usesMotion)
        {
            var timing = _player.PlaySkillMotion(this);
            interval = timing.EffectiveInterval;
            duration = timing.AnimationDuration;
        }
        else if (!string.IsNullOrEmpty(_skill.animationState))
            _player.PlaySkillAnimation(_skill.animationState, duration);
        _nextAvailableTime = _start + interval;
        Tick();
        return duration;
    }

    private bool Valid() => _active && _player != null && _player.isActiveAndEnabled && !_player.Combatant.Health.IsDead &&
        _life == _player.LifeGeneration && _set.IsCurrent &&
        (_player.Combatant.Effects.Restrictions & (Basic ? ControlRestriction.Attack : ControlRestriction.Skill)) == 0;

    internal void OnMotion()
    {
        if (!_active || !float.IsPositiveInfinity(_motion)) return;
        _motion = Time.time;
        Tick();
    }

    public override void Tick()
    {
        if (!_active) return;
        if (!Valid()) { CancelCast(); return; }
        bool pending = false;
        foreach (var step in _steps)
        {
            var action = step.Action;
            float origin = action.timing == ActionTiming.Motion ? _motion : _start;
            int count = SkillExecution.Count(action);
            while (step.Next < count && Time.time >= origin + SkillExecution.TimeAt(action, step.Next))
            {
                step.Next++;
                Resolve(step);
                if (!Valid()) { CancelCast(); return; }
            }
            pending |= step.Next < count;
        }
        _active = pending;
    }

    private void Collect(Step step)
    {
        step.Targets.Clear();
        using var pool = ListPool<MonsterTarget>.Get(out var candidates);
        CombatMotion.CollectTargets(candidates, _set);
        if (!Valid()) return;
        var action = step.Action;
        bool front = action.target == SkillTarget.Front;
        if (front && step.Target.Alive) step.Targets.Add(step.Target);
        foreach (var candidate in candidates)
        {
            if (action.maxTargets > 0 && step.Targets.Count >= action.maxTargets) break;
            if (!candidate.Alive) continue;
            var monster = candidate.Monster;
            if (front ? monster != step.Target.Monster && _player.IsInMeleeReach(monster.FootPosition,
                    action.halfWidth * 2, action.halfHeight) : Within(monster, action.radius))
                step.Targets.Add(candidate);
        }
    }

    private void Resolve(Step step)
    {
        var a = step.Action;
        if (a.target is SkillTarget.Self or SkillTarget.Ally or SkillTarget.Allies)
        {
            if (a.target == SkillTarget.Allies)
            {
                using var pool = ListPool<Player>.Get(out var allies);
                allies.AddRange(CombatMotion.Players);
                int applied = 0;
                foreach (var ally in allies)
                {
                    if (!ally || !ally.isActiveAndEnabled || ally.Combatant.Health.IsDead) continue;
                    if (a.radius > 0 && Vector2.Distance(ally.VfxFootPosition, _player.VfxFootPosition) > a.radius) continue;
                    ApplyAlly(ally, a);
                    if (++applied == a.maxTargets || !Valid()) break;
                }
            }
            else ApplyAlly(a.target == SkillTarget.Self ? _player : Injured(), a);
            return;
        }
        if (step.Projectile != null && step.Target.Alive) step.Target.Monster.AdvanceCombat();
        if (!Valid()) return;
        if (a.retarget == Retarget.EachTime || a.retarget == Retarget.OnDeath && !step.Target.Alive)
            step.Target = SelectTarget();
        if (step.Projectile != null)
        {
            if (!Valid() || !step.Target.Alive) return;
            CombatDiagnostics.Record("player-projectile-release", _player, step.Target.Monster);
            step.Projectile.OnProjectileRelease(step.Target.Monster, _attack, _set, _maxHP);
            return;
        }
        if (a.target == SkillTarget.Enemy)
        {
            step.Targets.Clear();
            if (step.Target.Alive) step.Targets.Add(step.Target);
        }
        else if (a.retarget == Retarget.EachTime) Collect(step);
        if (!Valid()) return;
        if (a.prefab != null && a.prefab.TryGetComponent<EnergyPulseVFX>(out var prefab))
        {
            if (step.Visual == null)
            {
                step.Visual = Object.Instantiate(prefab);
                step.Visual.Init();
            }
            step.Visual.Play(_player.transform.position);
        }
        bool sounded = false;
        for (int i = 0; Valid() && i < step.Targets.Count; i++)
        {
            var target = step.Targets[i];
            if (!target.Alive || !target.Monster.AdvanceCombat() || !target.Alive || !Valid()) continue;
            if (Basic)
            {
                if (!_player.IsInMeleeReach(target.Monster.targetPos, _skill.range + .1f, CombatMotion.MeleeImpactLane))
                {
                    CombatDiagnostics.Record("player-melee-miss", _player, target.Monster);
                    continue;
                }
                CombatDiagnostics.Record("player-melee-hit", _player, target.Monster, CooldownRemaining);
                if (!sounded) { CombatAudio.PlayerImpact(_player); sounded = true; }
            }
            ApplyEnemy(a, target, _attack, _set, _player, _source, _life, _skill.SkillId, _maxHP);
        }
    }

    private void ApplyAlly(Player ally, SkillAction action)
    {
        if (ally == null || !ally.isActiveAndEnabled || ally.Combatant.Health.IsDead) return;
        int life = ally.LifeGeneration;
        foreach (var effect in action.effects)
        {
            if (!Valid() || ally == null || life != ally.LifeGeneration || ally.Combatant.Health.IsDead) return;
            SkillExecution.Apply(effect, ally.Combatant, _attack, EffectSource.JobSkill, _source, _life, _skill.SkillId, _maxHP);
        }
    }

    internal static void ApplyEnemy(SkillAction action, MonsterTarget target, in AttackSnapshot attack, in CombatSet set,
        Player caster, int source, int life, int skillId, long maxHP)
    {
        var monster = target.Monster;
        foreach (var effect in action.effects)
        {
            if (!target.Alive || !set.IsCurrent) return;
            if (action.delivery == Delivery.Direct && (caster == null || caster.Combatant.Health.IsDead ||
                !caster.isActiveAndEnabled || caster.LifeGeneration != life)) return;
            if (effect.kind is SkillEffectKind.Push or SkillEffectKind.Pull)
            {
                if (caster == null || caster.LifeGeneration != life) continue;
                CombatDiagnostics.Record(monster.IsBalanceBoss ? "pulse-boss-immune" : "pulse-control", caster, monster);
                if (monster.IsBalanceBoss) continue;
                Vector2 delta = monster.transform.position - caster.transform.position;
                Vector2 dir = delta.sqrMagnitude < .001f ? Vector2.right * Mathf.Sign(caster.transform.localScale.x) : delta.normalized;
                monster.ApplyKnockback(effect.kind == SkillEffectKind.Push ? dir : -dir, effect.value);
            }
            else if (effect.kind == SkillEffectKind.Status && effect.status.status == StatusType.Taunt)
            {
                if (caster != null && caster.LifeGeneration == life)
                    monster.TryTaunt(caster, effect.status.Capture(EffectSource.JobSkill, skillId, effect, attack, maxHP, out _));
            }
            else if (!(monster.IsBalanceBoss && effect.kind == SkillEffectKind.Status && effect.status.status == StatusType.Stun))
            {
                bool dealsDamage = effect.kind == SkillEffectKind.Damage || effect.kind == SkillEffectKind.Status &&
                    System.Array.Exists(effect.actions, part => part.kind == EffectActionKind.Damage);
                var hit = dealsDamage ? monster.Against(attack) : attack;
                SkillExecution.Apply(effect, monster.Combatant, hit, EffectSource.JobSkill, source, life, skillId, maxHP);
            }
        }
    }

    internal override void CancelCast()
    {
        _active = false;
        foreach (var step in _steps)
        {
            step.Target = default;
            step.Targets.Clear();
        }
    }

    public override void ReleaseResources()
    {
        CancelCast();
        foreach (var step in _steps)
        {
            step.Projectile?.ReleaseResources();
            if (step.Visual != null) step.Visual.ReleaseWhenFinished();
        }
    }
}
