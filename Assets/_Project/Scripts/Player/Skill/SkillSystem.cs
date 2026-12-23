using System.Collections.Generic;
using KingdomIdle.Combat;
using Scripts.Monster;
using UnityEngine;

/// <summary>
/// 플레이어 한 명의 스킬 목록을 관리한다.
/// Player.Awake()에서 생성, ChangeJob에서 Setup() 호출.
/// </summary>
public class SkillSystem
{
    private readonly Player _player;
    private ActiveSkill _basicAttack;
    private readonly List<ActiveSkill> _specials = new();
    private float _busyUntil;

    /// <summary>기본공격 사거리 (Move 정지 거리 · Detection 반경 결정).</summary>
    public float AttackRange { get; private set; }
    public bool IsRanged { get; private set; }

    // ── UI 표시 슬롯 (최대 3) ──
    public struct DisplaySlot
    {
        public string Name;
        public PlayerSkillSO Source;
        internal ActiveSkill Cast;
        public float ReservedCooldown => Cast is PlayerSkillCast cast ? cast.ReservedCooldown : 0;
        public bool IsPassive;
        public bool Active;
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

        if (data == null || !JobData.IsAvailable(data.jobName)) return;

        if (data.basicSkill != null)
        {
            var basic = new PlayerSkillCast(_player, data.basicSkill, true);
            _basicAttack = basic;
            AttackRange = data.basicSkill.range;
            IsRanged = basic.Ranged;
            SetSlot(0, basic.DisplayName, false, data.basicSkill, basic);
            foreach (var source in data.skills)
            {
                if (source == null || source.Use != SkillUse.Active) continue;
                var skill = new PlayerSkillCast(_player, source, false);
                _specials.Add(skill);
                if (_specials.Count <= 2) SetSlot(_specials.Count, skill.DisplayName, false, source, skill);
            }
            return;
        }

        // 이관 전 직업만 기존 설정을 읽는다.
        // ── 기본공격 ──
        if (data.basicAttack != null)
        {
            _basicAttack = CreateBasicAttack(data.basicAttack);
            AttackRange = data.basicAttack.range;
            IsRanged = data.basicAttack.type == BasicAttackType.Projectile;
            SetSlot(0, "기본 공격", false);
        }

        // ── 직업별 패시브 오라 (UI 표시만, 실제 적용은 ChangeJob) ──
        string auraName = GetAuraName(data.jobName);
        if (!string.IsNullOrEmpty(auraName))
            SetSlot(1, auraName, true);

        // ── 스페셜 스킬 ──
        if (data.specialSkills != null)
        {
            foreach (var cfg in data.specialSkills)
            {
                if (cfg == null || cfg.kind == SpecialSkillKind.None) continue;
                var skill = CreateSpecialSkill(cfg);
                if (skill == null) continue;
                _specials.Add(skill);
                // 첫 번째 스페셜 스킬을 슬롯 2 에 표시
                if (_specials.Count == 1)
                    SetSlot(2, skill.DisplayName, false);
            }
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

    internal void HandleProjectileRelease(Monster target, in AttackSnapshot attack, in CombatSet set)
    {
        if (_basicAttack is BasicAttackProjectile projectileSkill)
        {
            projectileSkill.OnProjectileRelease(target, attack, set);
        }
    }
    public void ReleaseResources()
    {
        _basicAttack?.ReleaseResources();
        foreach (var skill in _specials) skill.ReleaseResources();
        _basicAttack = null;
        _specials.Clear();
        System.Array.Clear(_slots, 0, _slots.Length);
    }
    private ActiveSkill CreateBasicAttack(BasicAttackConfig cfg)
    {
        switch (cfg.type)
        {
            case BasicAttackType.Single:
                return new BasicAttackSingle(_player, cfg.range, cfg.damageMultiplier);
            case BasicAttackType.Rect:
                return new BasicAttackRect(_player, cfg.range, cfg.halfWidth, cfg.halfHeight, cfg.damageMultiplier);
            case BasicAttackType.Projectile:
                return new BasicAttackProjectile(_player, cfg.range, cfg.aoeRadius, cfg.projectileSpeed, cfg.damageMultiplier);
        }
        return null;
    }

    private ActiveSkill CreateSpecialSkill(SpecialSkillConfig cfg)
    {
        switch (cfg.kind)
        {
            case SpecialSkillKind.IronWill:
                return new IronWill(_player, cfg.cooldown, cfg.healPercent, cfg.duration);
            case SpecialSkillKind.ChargeShot:
                return new ChargeShot(_player, cfg.range, cfg.cooldown, cfg.hitCount, cfg.damageMultiplier);
            case SpecialSkillKind.EnergyPulse:
                return new EnergyPulse(_player, cfg.triggerRange, cfg.cooldown, cfg.knockbackForce, cfg.damageMultiplier);
        }
        return null;
    }

    private static string GetAuraName(string jobName)
    {
        switch (jobName)
        {
            case "Knight":
            case "Elite_Knight":
                return "수호의 오라";
            case "Archer":
            case "Elite_Archer":
                return "명중의 오라";
            case "Mage":
            case "Elite_Mage":
                return "마력의 오라";
        }
        return null;
    }

    // ────────────────────────────────────────────
    //  Execution (BT 리프에서 호출)
    // ────────────────────────────────────────────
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

        // 스페셜 스킬 우선 (IsSelfTriggered가 아닌 것만)
        for (int i = 0; i < _specials.Count; i++)
        {
            var skill = _specials[i];
            if (skill.IsSelfTriggered || (restricted & ControlRestriction.Skill) != 0) continue;
            if (skill.IsReady && skill.CanExecute())
            {
                float busy = skill.Execute();
                if (i < _specials.Count && _specials[i] == skill) _busyUntil = Time.time + busy;
                return true;
            }
        }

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

            if (!skill.IsSelfTriggered || !skill.IsReady || Time.time < _busyUntil || _basicAttack?.IsActive == true || HasActiveSpecial ||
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
        if (!_slots[index].Active || _slots[index].IsPassive) return 0f;

        // slot 0 = 기본공격
        if (index == 0 && _basicAttack != null) return _basicAttack.CooldownRemaining;

        if (_slots[index].Cast != null) return _slots[index].Cast.CooldownRemaining;
        if (index == 2 && _specials.Count > 0) return _specials[0].CooldownRemaining;

        return 0f;
    }

    private void SetSlot(int index, string name, bool isPassive, PlayerSkillSO source = null, ActiveSkill cast = null)
    {
        _slots[index] = new DisplaySlot { Name = name, Source = source, Cast = cast, IsPassive = isPassive, Active = true };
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
            float cooldown = Source != null ? Source.baseCooldown : Name == "기본 공격" ? job.basicAttack?.cooldown ?? 0f
                : job.specialSkills != null && job.specialSkills.Count > 0 ? job.specialSkills[0]?.cooldown ?? 0f : 0f;
            return cooldown > 0f ? $"{Name}  ·  재사용 {ActiveSkill.ScaledCooldown(cooldown):0.##}초" : Name;
        }
    }

    /// <summary>해당 직업이 보유한 스킬 목록을 반환 (UI 패널용).</summary>
    public static SkillInfo[] GetJobSkillInfo(string jobName, JobData job = null)
    {
        if (job != null && job.basicSkill != null)
        {
            var rows = new List<SkillInfo>(1 + job.skills.Length);
            void Append(PlayerSkillSO skill)
            {
                if (skill == null) return;
                rows.Add(new SkillInfo { Source = skill, Name = skill.nameKor, IsPassive = skill.Use != SkillUse.Active,
                    Description = SkillDescription.Format(skill) });
            }
            Append(job.basicSkill);
            foreach (var skill in job.skills) Append(skill);
            return rows.ToArray();
        }
        // 아직 SO를 배정하지 않은 전직과 기존 에디터 미리보기.
        switch (jobName)
        {
            case "Spearman":
                return new[]
                {
                    new SkillInfo { Name = "기본 공격", IsPassive = false, Description = "단일 대상 근접 공격" }
                };
            case "Knight":
                return new[]
                {
                    new SkillInfo { Name = "기본 공격", IsPassive = false, Description = "단일 대상 근접 공격" },
                    new SkillInfo { Name = "수호의 오라", IsPassive = true, Description = "왕국군 전체 체력 +10%" }
                };
            case "Elite_Knight":
                return new[]
                {
                    new SkillInfo { Name = "기본 공격", IsPassive = false, Description = "전방 직사각형 범위 공격" },
                    new SkillInfo { Name = "수호의 오라", IsPassive = true, Description = "왕국군 전체 체력 +10%" },
                    new SkillInfo { Name = "강철의 의지", IsPassive = false, Description = "5초간 최대 체력의 20%에 해당하는 보호막을 얻습니다. 기사가 쓰러질 때까지 주변 적을 도발합니다." }
                };
            case "Archer":
                return new[]
                {
                    new SkillInfo { Name = "기본 공격", IsPassive = false, Description = "원거리 즉발 공격" },
                    new SkillInfo { Name = "명중의 오라", IsPassive = true, Description = "왕국군 전체 공격력 +10%" }
                };
            case "Elite_Archer":
                return new[]
                {
                    new SkillInfo { Name = "기본 공격", IsPassive = false, Description = "원거리 즉발 공격" },
                    new SkillInfo { Name = "명중의 오라", IsPassive = true, Description = "왕국군 전체 공격력 +10%" },
                    new SkillInfo { Name = "집중 사격", IsPassive = false, Description = "3연속 타격" }
                };
            case "Mage":
                return new[]
                {
                    new SkillInfo { Name = "기본 공격", IsPassive = false, Description = "직선으로 날아가 명중 지점 주변의 적에게 피해를 줍니다." },
                    new SkillInfo { Name = "마력의 오라", IsPassive = true, Description = "왕국군 전체 공격력 +5% · 체력 +5%" }
                };
            case "Elite_Mage":
                return new[]
                {
                    new SkillInfo { Name = "기본 공격", IsPassive = false, Description = "직선으로 날아가 명중 지점 주변의 적에게 피해를 줍니다." },
                    new SkillInfo { Name = "마력의 오라", IsPassive = true, Description = "왕국군 전체 공격력 +5% · 체력 +5%" },
                    new SkillInfo { Name = "힘의 파동", IsPassive = false, Description = "가까운 적에게 공격력의 35% 피해를 주고 밀어내며 1초 기절시킵니다. 보스는 밀려나거나 기절하지 않습니다." }
                };
            default:
                return System.Array.Empty<SkillInfo>();
        }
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
