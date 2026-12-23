using System.Collections.Generic;
using KingdomIdle.Combat;
using UnityEngine;

/// <summary>
/// 플레이어 한 명의 스킬 목록을 관리한다.
/// Player.Awake()에서 생성, ChangeJob에서 Setup() 호출.
/// </summary>
public class SkillSystem
{
    private readonly Player _player;
    private PlayerSkillCast _basicAttack;
    private readonly List<PlayerSkillCast> _specials = new();
    private float _busyUntil;

    /// <summary>기본공격 사거리 (Move 정지 거리 · Detection 반경 결정).</summary>
    public float AttackRange { get; private set; }
    public bool IsRanged { get; private set; }

    // ── UI 표시 슬롯 (최대 3) ──
    public struct DisplaySlot
    {
        public string Name;
        public PlayerSkillSO Source;
        internal PlayerSkillCast Cast;
        public float ReservedCooldown => Cast?.ReservedCooldown ?? 0;
        public bool Active => Cast != null;
    }
    private readonly DisplaySlot[] _slots = new DisplaySlot[3];

    public int SlotCount
    {
        get
        {
            int c = 0;
            for (int i = 0; i < 3; i++) if (_slots[i].Active) c++;
            return c;
        }
    }

    public SkillSystem(Player player) { _player = player; }

    // ────────────────────────────────────────────
    //  Setup — JobData SO 기반 스킬 구성
    // ────────────────────────────────────────────
    public void Setup(JobData data)
    {
        ReleaseResources();
        _busyUntil = 0f;
        AttackRange = 2f;
        IsRanged = false;

        if (data == null || !JobData.IsAvailable(data.jobName) || data.basicSkill == null) return;
        _basicAttack = new PlayerSkillCast(_player, data.basicSkill, true);
        AttackRange = data.basicSkill.range;
        IsRanged = _basicAttack.Ranged;
        SetSlot(0, data.basicSkill, _basicAttack);
        foreach (var source in data.skills)
        {
            if (source == null || source.Use != SkillUse.Active) continue;
            var skill = new PlayerSkillCast(_player, source, false);
            _specials.Add(skill);
            if (_specials.Count <= 2) SetSlot(_specials.Count, source, skill);
        }
    }

    internal bool HasActiveSpecial
    {
        get
        {
            foreach (var skill in _specials)
                if (skill.IsActive) return true;
            return false;
        }
    }

    internal void CancelCast()
    {
        foreach (var skill in _specials) skill.CancelCast();
    }

    internal void CancelBasic() => _basicAttack?.CancelCast();

    public void ReleaseResources()
    {
        _basicAttack?.ReleaseResources();
        foreach (var skill in _specials) skill.ReleaseResources();
        _basicAttack = null;
        _specials.Clear();
        System.Array.Clear(_slots, 0, _slots.Length);
    }
    public bool TryExecuteSkills()
    {
        if (Time.time < _busyUntil || _player.Combatant.Health.IsDead || !_player.isActiveAndEnabled) return false;
        var set = CombatSet.Capture();
        if (!set.IsCurrent) return false;
        int life = _player.LifeGeneration;
        var target = _player.CurrentTarget;
        int generation = _player.TargetGeneration;
        int serial = _player.BasicAttackSerial;
        var basic = _basicAttack;
        long now = CombatMotion.NowUs;
        if (_player.Combatant.Effects.NowUs < now) _player.Combatant.Tick(now);
        if (target != null && target.AllocGen == generation) target.AdvanceCombat();
        if (_player == null || !_player.isActiveAndEnabled || _player.Combatant.Health.IsDead || life != _player.LifeGeneration ||
            !set.IsCurrent || basic != _basicAttack || serial != _player.BasicAttackSerial ||
            !ReferenceEquals(target, _player.CurrentTarget) || generation != _player.TargetGeneration) return false;
        var restricted = _player.Combatant.Effects.Restrictions;

        // 스페셜 스킬이 활성 상태(애니메이션 재생 중)이면 기본공격 차단
        if (HasActiveSpecial || _basicAttack?.IsActive == true) return false;

        // 기본공격
        if ((restricted & ControlRestriction.Attack) == 0 && _basicAttack != null && _basicAttack.IsReady && _basicAttack.CanExecute())
        {
            float busy = basic.Execute();
            if (busy <= 0f || basic != _basicAttack) return false;
            _busyUntil = Time.time + busy;
            return true;
        }

        return false;
    }

    // ────────────────────────────────────────────
    //  Tick (매 프레임)
    // ────────────────────────────────────────────
    public void Tick()
    {
        _basicAttack?.Tick();

        for (int i = 0; i < _specials.Count; i++)
        {
            var skill = _specials[i];
            int life = _player.LifeGeneration;
            skill.Tick();
            if (_player == null || _player.Combatant.Health.IsDead || !_player.isActiveAndEnabled || life != _player.LifeGeneration ||
                i >= _specials.Count || _specials[i] != skill) return;

            if (!skill.IsReady || Time.time < _busyUntil || _basicAttack?.IsActive == true || HasActiveSpecial ||
                (_player.Combatant.Effects.Restrictions & ControlRestriction.Skill) != 0) continue;
            var set = CombatSet.Capture();
            if (set.IsCurrent && skill.CanExecute() && set.IsCurrent &&
                _player != null && _player.isActiveAndEnabled && !_player.Combatant.Health.IsDead && life == _player.LifeGeneration &&
                i < _specials.Count && _specials[i] == skill)
            {
                float busy = skill.Execute();
                if (i < _specials.Count && _specials[i] == skill) _busyUntil = Time.time + busy;
            }
        }
    }

    // ────────────────────────────────────────────
    //  UI
    // ────────────────────────────────────────────
    public DisplaySlot GetSlot(int index)
    {
        if (index < 0 || index >= 3) return default;
        return _slots[index];
    }

    public float GetSlotCooldown(int index)
    {
        if (index < 0 || index >= 3) return 0f;
        return _slots[index].Cast?.CooldownRemaining ?? 0f;
    }

    private void SetSlot(int index, PlayerSkillSO source, PlayerSkillCast cast)
    {
        _slots[index] = new DisplaySlot { Name = source.nameKor, Source = source, Cast = cast };
    }

    // ── 직업별 스킬 정보 (UI 표시용) ──
    public struct SkillInfo
    {
        public string Name;
        public bool IsPassive;
        public string Description;
        public PlayerSkillSO Source;

        public string DisplayName(JobData job)
        {
            if (IsPassive || job == null) return Name;
            float cooldown = Source.EffectiveCooldown(job);
            return cooldown > 0f ? $"{Name}  ·  재사용 {ActiveSkill.ScaledCooldown(cooldown):0.##}초" : Name;
        }
    }

    /// <summary>해당 직업이 보유한 스킬 목록을 반환 (UI 패널용).</summary>
    public static SkillInfo[] GetJobSkillInfo(JobData job)
    {
        if (job == null || !JobData.IsAvailable(job.jobName) || job.basicSkill == null)
            return System.Array.Empty<SkillInfo>();
        var rows = new List<SkillInfo>(1 + job.skills.Length);
        void Append(PlayerSkillSO skill)
        {
            if (skill == null) return;
            rows.Add(new SkillInfo { Source = skill, Name = skill.nameKor, IsPassive = skill.Use != SkillUse.Active,
                Description = SkillDescription.Format(skill, job: job) });
        }
        Append(job.basicSkill);
        foreach (var skill in job.skills) Append(skill);
        return rows.ToArray();
    }

    // ── BT 노드 ──
    public class SkillSystemNode : Node
    {
        private readonly SkillSystem _system;
        public SkillSystemNode(SkillSystem system) { _system = system; }

        public override NodeState Evaluate()
        {
            if (_system == null) return NodeState.Failure;
            return _system.TryExecuteSkills() ? NodeState.Success : NodeState.Failure;
        }
    }
}
