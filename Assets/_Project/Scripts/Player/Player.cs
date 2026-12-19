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
    public bool IsDead => _isDead;
    public ePlayerAction CurrentAction => _currentAction; 
    public ulong damage => (ulong)(playerStatus?.Atk ?? 0);
    public Vector3 targetPos => VfxFootPosition;
    public Vector3 attackerPos => VfxFootPosition;
    public GameObject gameobj => transform.gameObject;
    public int PlayerIndex => _data._index;    
    /// <summary>현재 공격 애니메이션의 재생 여부를 반환</summary>
    public bool IsInAttackAnimation => Time.time < _attackAnimEndTime;
    public MageProjectile MageProjectilePrefab => _mageProjectilePrefab;
    public EnergyPulseVFX EnergyPulseVFXPrefab => _energyPulseVFXPrefab;
   
    //Public Variables
    public PlayerOrder playerOrder;
    public PlayerStatus playerStatus;
    public SkillSystem skillSystem;   
    public Animator _am;
    public IDamageable currentTarget;
    public PlayerEquipmentManager PlayerEquipmentManager;
    
    /// <summary>현재 HP 비율 (0~1).</summary>
    public float HPRatio
    {
        get
        {
            long maxHP = playerStatus?.MaxHP ?? 1;
            return maxHP > 0 ? Mathf.Clamp01((float)(playerStatus?.HP ?? 0) / maxHP) : 0f;
        }
    }
    
    [SerializeField]
    private EquipmentDatabase _equipmentDatabase;
    [SerializeField]
    private EquipmentDropTableSO _equipmentDropTable;
    [SerializeField]
    private MageProjectile _mageProjectilePrefab;
    [SerializeField]
    private EnergyPulseVFX _energyPulseVFXPrefab; 
    [SerializeField]
    private IDamageable _currentTarget;    
    
    //Data
    private PlayerData _data;
    private User _user;
    private bool _isDead;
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
    private readonly Dictionary<IDamageable, int> _pendingGenerations = new();
    private readonly List<IDamageable> _pendingSkillTargets = new List<IDamageable>();
    private ulong _pendingSkillDamage;
    private bool _hasPendingSkillDamage;
    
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
        InitializeAnimator();
        _bodyRenderer = GetComponent<SpriteRenderer>();
        CombatVfxOrder.ApplyBody(_bodyRenderer, VfxFootPosition.y, true);

        playerStatus = new PlayerStatus();

        PlayerEquipmentManager = new PlayerEquipmentManager();

        skillSystem = new SkillSystem(this);

        playerOrder = new PlayerOrder();
        playerOrder.Init(this);

    }
    
    void Update()
    {
        if (_isDead) return;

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
        if (_hasPendingSkillDamage && Time.time >= _pendingImpactAt) OnSkillHit();
        skillSystem?.Tick();
        playerOrder.ExecuteNode();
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
    
    public AttackAnimationTiming PlayBasicSkillAnimation(
        float requestedInterval)
    {
        float clipLength = GetClipLength("Attack_Anim", 0.4f);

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
        _pendingImpactAt = Time.time + animationDuration * BasicImpactNormalized("OnSkillHit") + .04f;
        BasicAttackSerial++;
        KingdomIdle.Combat.CombatDiagnostics.Record("player-windup",this,_currentTarget as MonoBehaviour,effectiveInterval);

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
        if (!_isDead || LifeGeneration != generation) yield break;

        OnDeath?.Invoke(this);
        OnDeath = null;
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

        private void InitializeAnimator()
    {
        Dictionary<ePlayerAction, int> dic = new Dictionary<ePlayerAction, int>();
        dic.Add(ePlayerAction.Idle, Animator.StringToHash("Idle"));
        dic.Add(ePlayerAction.Walk, Animator.StringToHash("Walk"));
        dic.Add(ePlayerAction.Attack, Animator.StringToHash("Attack"));
        dic.Add(ePlayerAction.Dead, Animator.StringToHash("Dead"));

        _animatorComponent = new AnimatorComponent<ePlayerAction>(_am, dic);
    }

    public void RebuildAnimatorComponent()
    {
        Dictionary<ePlayerAction, int> dic = new Dictionary<ePlayerAction, int>();
        dic.Add(ePlayerAction.Idle, Animator.StringToHash("Idle"));
        dic.Add(ePlayerAction.Walk, Animator.StringToHash("Walk"));
        dic.Add(ePlayerAction.Attack, Animator.StringToHash("Attack"));
        dic.Add(ePlayerAction.Dead, Animator.StringToHash("Dead"));

        _animatorComponent = new AnimatorComponent<ePlayerAction>(_am, dic);
    }

    public float GetClipLength(string clipName, float fallback = 0.4f)
    {
        if (_am == null || _am.runtimeAnimatorController == null)
            return fallback;

        foreach (var clip in _am.runtimeAnimatorController.animationClips)
        {
            if (string.Equals(clip.name, clipName, System.StringComparison.OrdinalIgnoreCase))
                return clip.length;
        }

        return fallback;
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
            _attackAnimEndTime = Time.time + GetClipLength("Attack_Anim", 0.4f);
        }

        ApplyAnimation(next);
    }

    public void PlaySkillAnimation(string stateName, float animProtectDuration = -1f)
    {
        float protect = animProtectDuration > 0f
            ? animProtectDuration
            : GetClipLength("Attack_Anim", 0.4f);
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
        if (_isDead || attacker == null) return false;
        if (attacker is Monster monster) return TakeMonsterDamage(attacker.damage, monster.IsBalanceBoss);
        if (attacker is MonsterProjectile projectile) return TakeMonsterDamage(attacker.damage, projectile.FromBoss);
        return ApplyHit(attacker.damage);
    }

    internal bool TakeMonsterDamage(ulong damage, bool boss)
    {
        if (_isDead) return false;
        return ApplyHit(KingdomIdle.Balance.RealmProgression.Defend(damage, playerStatus.JobName, boss));
    }

    private bool ApplyHit(ulong dmg)
    {
        DamageTextBridge.ShowOnTransform(transform, dmg, Color.white);
        return setHp(dmg);
    }
    
    private bool setHp(ulong damage)
    {
        long shield = ShieldHP;
        if (shield > 0)
        {
            ulong absorbed = System.Math.Min(damage, (ulong)shield);
            _shieldHP -= (long)absorbed; damage -= absorbed;
            if (damage == 0) return true;
        }
        // PlayerStatus owns live health. Legacy PlayerData can retain an old job's
        // HP after equipment/progression changes; it must not create hidden health.
        long currentHp = System.Math.Clamp(playerStatus.HP, 0, playerStatus.MaxHP);
        if (damage >= (ulong)currentHp)
        {
            _data._Hp = 0; _data._extraHp = 0; playerStatus.HP = 0;
            OnDead();
            return false;
        }

        playerStatus.HP = currentHp - (long)damage;
        _data._Hp = playerStatus.HP;
        _data._extraHp = 0;

        return true;
    }
    
    public bool Attack(IDamageable target)
    {
        return true;
    }

    // 현재 탐색된 대상이 사망 / 감지불가 상태가 될 때 현재 타겟을 리셋
    public void ResetTarget(IDamageable target)
    {
        if (target != _currentTarget) return;
        if (_currentTarget != null) _currentTarget.OnDeath -= ResetTarget;
        _currentTarget = null;
        currentTarget = null;
    }

    public void SetTarget(IDamageable target)
    {
        if (target == null) return;
        if (_currentTarget != null)
        {
            _currentTarget.OnDeath -= ResetTarget;
        }

        target.OnDeath += ResetTarget;
        _currentTarget = target;
        currentTarget = target;
    }




    /// <summary>성역 등 회복 효과.</summary>
    public void Heal(long amount)
    {
        if (_isDead || amount <= 0) return;
        long maxHP = playerStatus?.MaxHP ?? _data._MaxHp;
        _data._Hp = playerStatus.HP + System.Math.Min(amount, System.Math.Max(0, maxHP - playerStatus.HP));
        playerStatus.HP = _data._Hp;
    }

    /// <summary>현재 HP 를 MaxHP 로 채운다 (직업 변경 등 전체 스탯 리셋 시).</summary>
    public void RefillHP()
    {
        if (playerStatus == null) return;
        _data._Hp = playerStatus.MaxHP;
        playerStatus.HP = _data._Hp;
        _data._extraHp = 0;
        playerStatus.HP = playerStatus.MaxHP;
    }

    public void Revive()
    {
        CancelCombat();
        _isDead = false;
        _data._Hp = playerStatus.MaxHP;
        playerStatus.HP = _data._Hp;
        _data._extraHp = 0;
        playerStatus.HP = playerStatus.MaxHP;

        if (_initialSpawnPosCaptured)
            transform.position = _initialSpawnPos;

        gameObject.SetActive(true);
        SetAnimation(ePlayerAction.Idle);
        playerOrder?.Init(this);
        playerOrder?.RecoveryBT();
        GameManager.Instance?.ReportPlayerRevived();
        ResetTarget(_currentTarget);
    }

    public void SetPendingSkillDamage(List<IDamageable> targets, long damage)
    {
        _pendingSkillTargets.Clear();
        _pendingGenerations.Clear();
        foreach (var target in targets)
        {
            if (target == null || _pendingGenerations.ContainsKey(target)) continue;
            _pendingSkillTargets.Add(target);
            _pendingGenerations[target] = (target as MonoBehaviour)?.GetComponentInParent<Monster>()?.AllocGen ?? -1;
        }
        _pendingSkillDamage = (ulong)damage;
        _hasPendingSkillDamage = _pendingSkillTargets.Count > 0;
    }

    public void OnProjectileRelease()
    {
        skillSystem?.HandleProjectileRelease();
    }
    
    // 기본공격 Animation Event → OnSkillHit 위임
    public void OnAttackHit() => OnSkillHit();
    
    // 스킬 데미지 적용 (Animation Event)
    public void OnSkillHit()
    {
        if (!_hasPendingSkillDamage || _isDead || playerOrder.IsAbort) return;
        _hasPendingSkillDamage = false;
        bool sounded = false;

        for (int i = 0; i < _pendingSkillTargets.Count; i++)
        {
            IDamageable target = _pendingSkillTargets[i];

            var mono = target as MonoBehaviour;
            if (mono == null || !mono.gameObject.activeInHierarchy) continue;

            var monster = mono.GetComponentInParent<Monster>();
            if (monster != null && (monster.MonAction == eMonsterAction.Dead || monster.AllocGen != _pendingGenerations[target])) continue;
            if (skillSystem != null && !skillSystem.IsRanged && !IsInMeleeReach(target.targetPos, skillSystem.AttackRange + .1f, KingdomIdle.Combat.CombatMotion.MeleeImpactLane))
            {
                KingdomIdle.Combat.CombatDiagnostics.Record("player-melee-miss",this,mono);
                continue;
            }
            KingdomIdle.Combat.CombatDiagnostics.Record("player-melee-hit",this,mono,skillSystem?.GetSlotCooldown(0) ?? 0);
            if (!sounded) { KingdomIdle.Combat.CombatAudio.PlayerImpact(this); sounded = true; }
            bool isAlive = target.TakeDamage(new ActiveSkill.DamageProxy(_pendingSkillDamage, this, basic: true));
            if (!isAlive)
            {
                SetAnimation(ePlayerAction.Idle);
            }
        }
        _pendingSkillTargets.Clear();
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
        _data = data;
        _user = user;

        if (!_initialSpawnPosCaptured)
        {
            _initialSpawnPos = transform.position;
            _initialSpawnPosCaptured = true;
        }
        //각 플레이어별 장비 매니저 초기화용 호출. Awake에서는 _data가 초기화되어있지 않아 init에서 실행
        PlayerEquipmentManager.Init(playerStatus, _data._index);
    }

    private void OnDead()
    {
        if (_isDead) return;
        _isDead = true;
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
