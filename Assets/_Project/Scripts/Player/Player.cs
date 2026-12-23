using KingdomIdle.UGUI;
using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Core.inteface;
using Scripts.Core.Utils;
using Scripts.Monster;
using Scripts.Users;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public partial class Player : MonoBehaviour, IAttackable, IDamageable, IRewardable
{
    //Events
    public event Action<IDamageable> OnDeath;

    //Public Property
    public User User => _user;
    public Combatant Combatant { get; } = new();
    public ePlayerAction CurrentAction => _currentAction; 
    public ulong damage => (ulong)Combatant.Stats.Final.Attack;
    public Vector3 targetPos => VfxFootPosition;
    public Vector3 attackerPos => VfxFootPosition;
    public GameObject gameobj => transform.gameObject;
    public int PlayerIndex { get; private set; }
    /// <summary>현재 공격 애니메이션의 재생 여부를 반환</summary>
    public bool IsInAttackAnimation => Time.time < _attackAnimEndTime;
    public MageProjectile MageProjectilePrefab => _mageProjectilePrefab;
    public EnergyPulseVFX EnergyPulseVFXPrefab => _energyPulseVFXPrefab;
   
    //Public Variables
    public PlayerOrder playerOrder;
    public PlayerStatus playerStatus { get; private set; }
    public SkillSystem skillSystem;   
    public Animator _am;
    public Monster CurrentTarget { get; private set; }
    public int TargetGeneration { get; private set; }
    public PlayerEquipmentManager PlayerEquipmentManager;
    

    [SerializeField]
    private EquipmentDatabase _equipmentDatabase;
    [SerializeField]
    private EquipmentDropTableSO _equipmentDropTable;
    [SerializeField]
    private MageProjectile _mageProjectilePrefab;
    [SerializeField]
    private EnergyPulseVFX _energyPulseVFXPrefab; 
    
    //Data
    private User _user;
    private const float MAX_ATTACK_ANIMATION_SPEED = 3f; //스킬모션 최대 스피드(3배까지) 
    private const float MIN_SKILL_INTERVAL = 0.1f; //스킬모션 최소 작동시간(0.1초까지)

    //Animation
    private AnimatorComponent<ePlayerAction> _animatorComponent;
    private ePlayerAction _currentAction = ePlayerAction.Idle;
    private float _attackAnimEndTime;
    private bool _pendingAnimRecovery;
    private static readonly int AttackStateHash = Animator.StringToHash("Attack_Anim");
    private static readonly int AttackAnimationSpeedHash = Animator.StringToHash("AttackAnimSpeed");
    
    //Skill
    private readonly List<(Monster target, int generation)> _pendingSkillTargets = new(3);
    private AttackSnapshot _pendingAttack;
    private CombatSet _pendingSet;
    private int _pendingLife;
    private bool _pendingBasic;
    private PlayerSkillCast _pendingMotion;
    private bool RangedCue => _pendingMotion?.Ranged ?? skillSystem.IsRanged;
    private AnimationClip _pendingClip, _attackClip;
    private float _meleeCue, _projectileCue;
    private float AttackClipLength => _attackClip != null ? _attackClip.length : .4f;
    
    //SpawnPos
    private Vector3 _initialSpawnPos;
    private bool _initialSpawnPosCaptured;
    
    //VFX
    [NonSerialized] 
    private eVFXType _pendingVFXType;
    private readonly List<Vector3> _pendingVFXPositions = new List<Vector3>();
    private readonly List<Transform> _pendingVFXTargets = new List<Transform>();
    private float _pendingVFXFacing;
    private int _pendingVFXDuration;
    private bool _pendingVFXFlip;
    private bool _hasPendingVFX;    
    
    #region Unity Life Cycle
    private void Awake()
    {
        RebuildAnimatorComponent();
        StatusEffectRuleSO.Bind(Combatant);
        _bodyRenderer = GetComponent<SpriteRenderer>();
        CombatVfxOrder.ApplyBody(_bodyRenderer, VfxFootPosition.y, true);

        playerStatus = new PlayerStatus(Combatant);
        Combatant.Damaged += OnDamaged;
        Combatant.Effects.Changed += OnEffectsChanged;

        PlayerEquipmentManager = new PlayerEquipmentManager();

        skillSystem = new SkillSystem(this);

        playerOrder = new PlayerOrder();
        playerOrder.Init(this);

    }
    
    void Update()
    {
        if (Combatant.Health.IsDead) return;
        int life = LifeGeneration;
        Combatant.Tick(CombatMotion.NowUs);
        if (this == null || !isActiveAndEnabled || Combatant.Health.IsDead || life != LifeGeneration) return;

        // 스킬 애니메이션(IronWill, EnergyPulse, Tripple_Shot 등)이 끝난 뒤
        // outgoing transition이 없는 상태에서 빠져나오기 위해
        // Attack_Anim(정상 전이가 있는 상태) 끝 지점으로 강제 이동
        if (_pendingAnimRecovery && Time.time >= _attackAnimEndTime)
        {
            _pendingAnimRecovery = false;
            if (_am != null)
                _am.Play(Animator.StringToHash("Attack_Anim"), 0, 1f);
        }

        if (playerOrder.IsAbort) return;
        if (_pendingBasic && Time.time >= _pendingImpactAt) ResolveBasicAttack(false);
        skillSystem?.Tick();
        if (this != null && isActiveAndEnabled && !Combatant.Health.IsDead && life == LifeGeneration) playerOrder.ExecuteNode();
    }
    #endregion

    #region Animation
    public readonly struct AttackAnimationTiming
    {
        public readonly float AnimationDuration;
        public readonly float EffectiveInterval;
        public readonly float PlaybackSpeed;

        public AttackAnimationTiming(
            float animationDuration,
            float effectiveInterval,
            float playbackSpeed)
        {
            AnimationDuration = animationDuration;
            EffectiveInterval = effectiveInterval;
            PlaybackSpeed = playbackSpeed;
        }
    }
    
    internal AttackAnimationTiming PlaySkillMotion(PlayerSkillCast skill)
    {
        _pendingMotion = skill;
        return PlayBasicSkillAnimation(skill.Cooldown, 1m);
    }

    public AttackAnimationTiming PlayBasicSkillAnimation(
        float requestedInterval, decimal coefficient)
    {
        float clipLength = AttackClipLength;

        float safeInterval = Mathf.Max(
            requestedInterval,
            MIN_SKILL_INTERVAL);

        // 간격보다 클립이 길 때만 애니메이션을 빠르게 한다.
        float requestedMotion = Mathf.Clamp(safeInterval * .62f, .48f, 1.05f);
        float requiredSpeed = clipLength / requestedMotion;
        float playbackSpeed = Mathf.Clamp(
            requiredSpeed,
            .35f,
            MAX_ATTACK_ANIMATION_SPEED);

        float animationDuration = clipLength / playbackSpeed;

        // 3배속으로도 모션을 완료할 수 없는 간격이면 실제 스킬 발동 간격도 애니메이션 완료 시간으로 제한
        float effectiveInterval = Mathf.Max(
            safeInterval,
            animationDuration);

        _pendingAnimRecovery = false;
        _attackAnimEndTime = Time.time + animationDuration;
        _pendingLife = LifeGeneration;
        _pendingSet = CombatSet.Capture();
        _pendingAttack = Combatant.CaptureAttack(coefficient);
        _pendingBasic = true;
        _pendingClip = _attackClip;
        _pendingImpactAt = Time.time + animationDuration * (RangedCue ? _projectileCue : _meleeCue) + .04f;
        BasicAttackSerial++;
        KingdomIdle.Combat.CombatDiagnostics.Record("player-windup",this,CurrentTarget,effectiveInterval);

        if (_currentAction == ePlayerAction.Idle ||
            _currentAction == ePlayerAction.Walk)
        {
            _animatorComponent.TrySetBool(_currentAction, false);
        }

        _am.SetFloat(AttackAnimationSpeedHash, playbackSpeed);

        // 바로 전 공격 상태가 아직 남아 있어도 항상 처음부터 재생
        _am.Play(AttackStateHash, 0, 0f);

        _currentAction = ePlayerAction.Attack;

        return new AttackAnimationTiming(
            animationDuration,
            effectiveInterval,
            playbackSpeed);
    }
    
    private IEnumerator PauseAfterDeadAnimation()
    {
        int generation = LifeGeneration;
        float deadAnimLength = GetDeathClipLength();
        yield return new WaitForSeconds(deadAnimLength);

        // A wave transition may already have revived this actor (and it may have died again).
        if (!Combatant.Health.IsDead || LifeGeneration != generation) yield break;

        var listeners = OnDeath;
        OnDeath = null;
        listeners?.Invoke(this);
        // 사망 통지 중 부활하면 새 생명의 구독과 활성 상태를 유지한다.
        if (this == null || !Combatant.Health.IsDead || LifeGeneration != generation) yield break;
        gameObject.SetActive(false);
        playerOrder?.InterruptBT();

        GameManager.Instance?.ReportPlayerDead();
    }

    private float GetDeathClipLength()
    {
        if (_am == null || _am.runtimeAnimatorController == null)
            return 0.4f;

        // Current jobs use <job>_Dead; keep the legacy Dead_Anim controller compatible.
        foreach (var clip in _am.runtimeAnimatorController.animationClips)
        {
            if (clip.name.EndsWith("_Dead", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(clip.name, "Dead_Anim", StringComparison.OrdinalIgnoreCase))
                return clip.length;
        }

        return 0.4f;
    }

    public void RebuildAnimatorComponent()
    {
        Dictionary<ePlayerAction, int> dic = new Dictionary<ePlayerAction, int>();
        dic.Add(ePlayerAction.Idle, Animator.StringToHash("Idle"));
        dic.Add(ePlayerAction.Walk, Animator.StringToHash("Walk"));
        dic.Add(ePlayerAction.Attack, Animator.StringToHash("Attack"));
        dic.Add(ePlayerAction.Dead, Animator.StringToHash("Dead"));

        _animatorComponent = new AnimatorComponent<ePlayerAction>(_am, dic);

        _attackClip = null;
        _meleeCue = _projectileCue = .55f;
        if (_am == null || _am.runtimeAnimatorController == null) return;
        foreach (var clip in _am.runtimeAnimatorController.animationClips)
        {
            if (!string.Equals(clip.name, "Attack_Anim", StringComparison.OrdinalIgnoreCase)) continue;
            _attackClip = clip;
            foreach (var cue in clip.events)
            {
                float at = Mathf.Clamp01(cue.time / Mathf.Max(.01f, clip.length));
                if (cue.functionName == "OnAttackHit" || cue.functionName == "OnSkillHit") _meleeCue = at;
                else if (cue.functionName == "OnProjectileRelease") _projectileCue = at;
            }
            break;
        }
    }

    public void SetAnimation(ePlayerAction next)
    {
        if (next == ePlayerAction.Dead)
        {
            ApplyAnimation(next);
            return;
        }

        if (Time.time < _attackAnimEndTime && next != ePlayerAction.Attack)
            return;

        if (next == _currentAction && next != ePlayerAction.Attack)
            return;

        // 기본공격(BasicAttack → SetAnimation(Attack) 경유) 시
        // 애니메이션 보호 시간을 설정하여 IdleNode 등이 공격을 즉시 덮어쓰지 못하게 한다.
        // PlaySkillAnimation 이 이미 보호 시간을 잡은 경우에는 중복 설정하지 않는다.
        if (next == ePlayerAction.Attack && Time.time >= _attackAnimEndTime)
        {
            _attackAnimEndTime = Time.time + AttackClipLength;
        }

        ApplyAnimation(next);
    }

    public void PlaySkillAnimation(string stateName, float animProtectDuration = -1f)
    {
        float protect = animProtectDuration > 0f
            ? animProtectDuration
            : AttackClipLength;
        _attackAnimEndTime = Time.time + protect;

        if (!string.IsNullOrEmpty(stateName) && _am != null)
        {
            if (_currentAction == ePlayerAction.Idle || _currentAction == ePlayerAction.Walk)
                _animatorComponent.TrySetBool(_currentAction, false);

            _am.ResetTrigger(Animator.StringToHash("Attack"));
            _am.Play(Animator.StringToHash(stateName), 0);
            _currentAction = ePlayerAction.Attack;

            // IronWill, EnergyPulse, Tripple_Shot_Anim 등
            // outgoing transition이 없는 상태 → protect 시간 후 Attack_Anim 끝으로 복귀
            _pendingAnimRecovery = true;
        }
        else
        {
            _pendingAnimRecovery = false;
            SetAnimation(ePlayerAction.Attack);
        }
    }

    private void ApplyAnimation(ePlayerAction next)
    {
        if (_currentAction == ePlayerAction.Idle || _currentAction == ePlayerAction.Walk)
            _animatorComponent.TrySetBool(_currentAction, false);

        switch (next)
        {
            case ePlayerAction.Idle:
            case ePlayerAction.Walk:
            case ePlayerAction.Hurt:
                _animatorComponent.TrySetBool(next, true);
                break;
            case ePlayerAction.Attack:
            case ePlayerAction.Dead:
                _animatorComponent.TrySetTrigger(next);
                break;
        }

        _currentAction = next;
    }


    #endregion

    #region Battle

    /// <summary>
    /// 기본공격 사이클(애니메이션 + 쿨타임) 동안 이동 금지를 유지하기 위해
    /// _attackAnimEndTime 을 연장한다. 이미 더 먼 시점이면 유지.
    /// </summary>
    public void ExtendAttackLock(float duration)
    {
        if (duration <= 0f) return;
        float newEnd = Time.time + duration;
        if (newEnd > _attackAnimEndTime)
            _attackAnimEndTime = newEnd;
    }

    public bool TakeDamage(IAttackable attacker)
    {
        if (Combatant.Health.IsDead || attacker == null) return false;
        int life = LifeGeneration;
        Combatant.Tick(CombatMotion.NowUs);
        return this != null && !Combatant.Health.IsDead && life == LifeGeneration && Combatant.ApplyDamage(new DamageResult(attacker.damage, false));
    }

    internal bool TakeHit(in AttackSnapshot attack, out DamageResult result)
    {
        result = default;
        if (!isActiveAndEnabled || Combatant.Health.IsDead) return false;
        int life = LifeGeneration;
        var set = CombatSet.Capture();
        Combatant.Tick(CombatMotion.NowUs);
        return this != null && isActiveAndEnabled && !Combatant.Health.IsDead && life == LifeGeneration && set.IsCurrent &&
            Combatant.ApplyHit(attack, out result);
    }

    private void OnDamaged(DamageResult hit, bool died)
    {
        DamageTextBridge.ShowOnTransform(transform, hit.Damage, Color.white);
        if (died) OnDead();
    }

    public bool Attack(IDamageable target)
    {
        return true;
    }

    // 현재 탐색된 대상이 사망 / 감지불가 상태가 될 때 현재 타겟을 리셋
    public void ResetTarget(IDamageable target)
    {
        if (!ReferenceEquals(target, CurrentTarget)) return;
        if (CurrentTarget != null) CurrentTarget.OnDeath -= ResetTarget;
        CurrentTarget = null;
        TargetGeneration = 0;
    }

    public void SetTarget(Monster target)
    {
        if (target == null || (target == CurrentTarget && target.AllocGen == TargetGeneration)) return;
        ResetTarget(CurrentTarget);
        CurrentTarget = target;
        TargetGeneration = target.AllocGen;
        target.OnDeath += ResetTarget;
    }

    /// <summary>성역 등 회복 효과.</summary>
    public void Heal(long amount)
    {
        int life = LifeGeneration;
        Combatant.Tick(CombatMotion.NowUs);
        if (this != null && life == LifeGeneration && !Combatant.Health.IsDead) Combatant.Heal(amount);
    }

    public void RefillHP() => Heal(long.MaxValue);

    public void Revive()
    {
        CancelCombat();
        Combatant.Revive(CombatMotion.NowUs);

        if (_initialSpawnPosCaptured)
            transform.position = _initialSpawnPos;

        gameObject.SetActive(true);
        SetAnimation(ePlayerAction.Idle);
        playerOrder?.Init(this);
        playerOrder?.RecoveryBT();
        GameManager.Instance?.ReportPlayerRevived();
    }

    internal void SetPendingProjectile(Monster target)
    {
        _pendingSkillTargets.Clear();
        _pendingSkillTargets.Add((target, TargetGeneration));
    }

    public void SetPendingSkillDamage(List<Monster> targets)
    {
        _pendingSkillTargets.Clear();
        foreach (var target in targets)
            if (target != null && !_pendingSkillTargets.Contains((target, target.AllocGen)))
                _pendingSkillTargets.Add((target, target.AllocGen));
    }

    // 실제 재생 중인 공격 클립의 이벤트와 예비 타이머가 같은 예약을 한 번만 소비한다.
    public void OnProjectileRelease(AnimationEvent cue) => HandleBasicCue(cue, true);
    public void OnAttackHit(AnimationEvent cue) => HandleBasicCue(cue, false);
    public void OnSkillHit(AnimationEvent cue) => HandleBasicCue(cue, false);

    private void HandleBasicCue(AnimationEvent cue, bool ranged)
    {
        if (!_pendingBasic || cue == null || !cue.isFiredByAnimator || ranged != RangedCue ||
            cue.animatorClipInfo.clip != _pendingClip || Time.time + Time.deltaTime < _pendingImpactAt - .04f) return;
        ResolveBasicAttack(true);
    }

    private void ResolveBasicAttack(bool fromAnimation)
    {
        if (!_pendingBasic || Combatant.Health.IsDead || playerOrder.IsAbort) return;
        int serial = BasicAttackSerial;
        Combatant.Tick(CombatMotion.NowUs);
        if (this == null || !_pendingBasic || serial != BasicAttackSerial || Combatant.Health.IsDead || playerOrder.IsAbort) return;
        var set = _pendingSet;
        _pendingBasic = false;
        _pendingSet = default;
        _pendingClip = null;
        if (_pendingLife != LifeGeneration || !set.IsCurrent)
        {
            _pendingSkillTargets.Clear();
            return;
        }
        CombatDiagnostics.Record(fromAnimation ? "player-animation-cue" : "player-fallback", this, null);
        if (_pendingMotion != null)
        {
            var skill = _pendingMotion;
            _pendingMotion = null;
            skill.OnMotion();
            return;
        }
        if (skillSystem.IsRanged)
        {
            if (_pendingSkillTargets.Count == 0) return;
            var (target, generation) = _pendingSkillTargets[0];
            if (target != null && target.AllocGen == generation) target.Combatant.Tick(CombatMotion.NowUs);
            if (serial != BasicAttackSerial || _pendingSkillTargets.Count == 0) return;
            _pendingSkillTargets.Clear();
            if (this != null && !Combatant.Health.IsDead && _pendingLife == LifeGeneration && set.IsCurrent &&
                target != null && target.isActiveAndEnabled && !target.Combatant.Health.IsDead && target.AllocGen == generation)
                skillSystem.HandleProjectileRelease(target, _pendingAttack, set);
            return;
        }

        bool sounded = false;
        for (int i = 0; i < _pendingSkillTargets.Count; i++)
        {
            if (!set.IsCurrent || _pendingLife != LifeGeneration || serial != BasicAttackSerial) break;
            var (monster, generation) = _pendingSkillTargets[i];
            if (monster == null || !monster.isActiveAndEnabled || monster.Combatant.Health.IsDead ||
                monster.AllocGen != generation) continue;
            monster.Combatant.Tick(CombatMotion.NowUs);
            if (this == null || !set.IsCurrent || _pendingLife != LifeGeneration || serial != BasicAttackSerial ||
                i >= _pendingSkillTargets.Count) break;
            if (monster == null || !monster.isActiveAndEnabled || monster.Combatant.Health.IsDead ||
                monster.AllocGen != generation) continue;
            if (!IsInMeleeReach(monster.targetPos, skillSystem.AttackRange + .1f, CombatMotion.MeleeImpactLane))
            {
                CombatDiagnostics.Record("player-melee-miss",this,monster);
                continue;
            }
            CombatDiagnostics.Record("player-melee-hit",this,monster,skillSystem.GetSlotCooldown(0));
            if (!sounded) { CombatAudio.PlayerImpact(this); sounded = true; }
            if (!monster.TakeHit(_pendingAttack, out _) && serial == BasicAttackSerial && !Combatant.Health.IsDead)
                SetAnimation(ePlayerAction.Idle);
        }
        if (serial == BasicAttackSerial) _pendingSkillTargets.Clear();
    }

    #endregion

    /*
     * 실행 시점
     * SceneManager.sceneLoaded이벤트 발행
     * -> GameManager.HandleSceneReadyAsync()
     * -> GameManager.HandleMainSceneReady()
     * -> UserManager.CreateCharacter()
     * -> Player.Init()
     */
    public void Init(PlayerData data, User user)
    {
        PlayerIndex = data._index;
        _user = user;

        if (!_initialSpawnPosCaptured)
        {
            _initialSpawnPos = transform.position;
            _initialSpawnPosCaptured = true;
        }
        // Awake 이후 편성 인덱스가 정해지면 장비 관리자를 연결한다.
        PlayerEquipmentManager.Init(playerStatus, PlayerIndex);
    }

    private void OnDead()
    {
        CancelCombat();
        CustomLogger.Log("Player Is Dead!!");
        SetAnimation(ePlayerAction.Dead);

        StartCoroutine(PauseAfterDeadAnimation());
    }

    public void SetPendingSkillVFX(eVFXType vfxType, Vector3 vfxPos, float facing, int duration, bool flip, Transform followTarget = null)
    {
        _pendingVFXType = vfxType;
        _pendingVFXPositions.Clear();
        _pendingVFXPositions.Add(vfxPos);
        _pendingVFXTargets.Clear();
        _pendingVFXTargets.Add(followTarget);
        _pendingVFXFacing = facing;
        _pendingVFXDuration = duration;
        _pendingVFXFlip = flip;
        _hasPendingVFX = true;
    }

    public void AddPendingSkillVFXTarget(Vector3 vfxPos, Transform followTarget = null)
    {
        _pendingVFXPositions.Add(vfxPos);
        _pendingVFXTargets.Add(followTarget);
    }

    public void OnSkillVFXStart()
    {
        if (!_hasPendingVFX) return;
        _hasPendingVFX = false;

        eVFXType vfxType = _pendingVFXType;
        float facing = _pendingVFXFacing;
        int duration = _pendingVFXDuration;
        bool flipVFX = _pendingVFXFlip;

        for (int i = 0; i < _pendingVFXPositions.Count; i++)
        {
            Vector3 capturedPos = _pendingVFXPositions[i];
            Transform capturedTarget = i < _pendingVFXTargets.Count ? _pendingVFXTargets[i] : null;
            VFXManager.Instance?.GetVFX(vfxType, capturedPos, Quaternion.identity,
                (vfx) =>
                {
                    if (vfx == null) return;
                    Vector3 s = vfx.transform.localScale;
                    bool flip = facing >= 0f ? flipVFX : !flipVFX;
                    s.x = flip ? -Mathf.Abs(s.x) : Mathf.Abs(s.x);
                    vfx.transform.localScale = s;
                    vfx.ActiveEffect(duration, capturedTarget);
                });
        }
    }

    public void GiveReward(int gold, int ancientCoin)
    {
        // StageSession settles rewards once by killed monster, independent of attacker.
    }



    public ulong GetTypeId()
    {
        return 0;
    }
}
