using KingdomIdle.Combat;
using KingdomIdle.UGUI; // UI 연동(피격 데미지 텍스트)
using Scripts.Core;
using Scripts.Core.inteface;
using Scripts.Core.Utils;
using Scripts.Monster.State;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Scripts.Monster
{
	using Scripts.Core.inteface;
	using Scripts.Core.SO;
	using Scripts.Core.StateMachine;
	using Scripts.Monster.MonsterNode;
	using Scripts.Monster.SO;

	public struct MonsterInfo
	{
		public MonsterInfo(string name, ulong exp, long baseHp, ulong baseAtk, double baseMoveSpeed, double baseAtkSpeed, long dropTable)
		{
			_name = name;
			_exp = exp;
			_baseHp = baseHp;
			_baseAtk = baseAtk;
			_baseMoveSpeed = baseMoveSpeed;
			_baseAtkSpeed = baseAtkSpeed;
			_dropTableNumber = dropTable;
		}

		public readonly string _name;
		public readonly ulong _exp;
		public readonly long _baseHp;
		public readonly ulong _baseAtk;

		public readonly double _baseMoveSpeed;
		public readonly double _baseAtkSpeed;

		public readonly long _dropTableNumber;
	}

	public partial class Monster : MonoBehaviour, IPoolable, IDamageable, IAttackable
	{
		[Serializable]
		public struct MonsterStat
		{
			public MonsterStat(long hp, int extraHp, ulong atk, double moveSpeed, double atkSpeed)
			{
				_hp = hp;
				_extraHp = extraHp;
				_maxHp = hp + extraHp;
				_atk = atk;
				_moveSpeed = moveSpeed;
				_atkSpeed = atkSpeed;
			}
			public long _hp;
			public int _extraHp;
			public long _maxHp;

			public ulong _atk;

			public double _moveSpeed;
			public double _atkSpeed;
		}
		public event Action<float> OnHpChanged;		
		public eMonsterType Type => _type;
	    public Animator Animator => _am;
	    public eMonsterAction MonAction => _monAction;
	    public bool IsActive { get; set; }
	    public Combatant Combatant { get; } = new(CombatMotion.RollCritical);
		public ulong damage => checked((ulong)Combatant.Stats.Final.Attack);
		public long Exp { get; set; }
		public double Ratio { get; set; }	    
		public IDamageable Target { get; private set; }
		public Vector3 attackerPos => FootPosition;
		public Vector3 targetPos => FootPosition;
		public float AttackRadius => _attackRadius;
		public float DectectRadius => _detectRadius;
		public int FacingDir => _facingDir;
		public AnimatorComponent<eMonsterAction> AnimationComponent => _animatorComponent;		
		public float LastAttackTime => _lastAttackTime;
		[SerializeField, Min(0)] private float _bodyHeight;
		[SerializeField] private float _bodyTopY;
		public Vector3 HeadPosition => transform.TransformPoint(Vector3.up * (_bodyHeight > 0 ? _bodyTopY : 1.2f));
		public Vector3 FootPosition => transform.TransformPoint(Vector3.up * (_bodyHeight > 0 ? _bodyTopY - _bodyHeight : 0));
		public GameObject gameobj => transform.gameObject;		
		
		[SerializeField] private MonsterStat _stat;
		[NonSerialized] eMonsterType _type;
		long _dropTableNumber;

		//AI
		private MonsterOrder _monAI;
		//Animation
		private int _facingDir;
		private eMonsterAction _monAction;
		private Animator _am;
		[SerializeField]
		private float _attackRadius;
		[SerializeField]
		private float _detectRadius;
		
		AnimatorComponent<eMonsterAction> _animatorComponent;
		StateMachine<Monster> _stateManchine;
		private MonsterHitFlash _hitFlash;

		// ── [WaveManager] Alloc 세대 카운터 ──
		// 풀에서 재할당될 때마다 증가. MonsterDeadState의 stale 비동기 태스크가
		// 새로 할당된 몬스터를 이전 사망 연출이 회수하지 않도록 한다.
		private int _allocGen;
		public int AllocGen => _allocGen;
		// ── [WaveManager 끝] ──
		[SerializeField]
		MonsterAnimationSO _AnimationClipSO;
		float _lastAttackTime;
		public event Action<IDamageable> OnDeath;

		//Todo : SkillComponent . 몬스터 스킬
		void Awake()
		{
			StatusEffectRuleSO.Bind(Combatant);
			Combatant.Effects.Changed += OnEffectsChanged;
			Combatant.HealthChanged += HandleHealthChanged;
			Combatant.Damaged += HandleDamage;
			_detectRadius = 8f;
			_attackRadius = Mathf.Max(.7f, _attackRadius);
			_facingDir = 1; // 1 : Right, -1 : Left
			_am = gameObject.GetComponentInChildren<Animator>();

			_bodyRenderer = GetComponentInChildren<SpriteRenderer>();
			CombatVfxOrder.ApplyBody(_bodyRenderer, FootPosition.y, false);
			TryGetComponent(out _hitFlash);
			
			_stateManchine = new StateMachine<Monster>();
			_monAI = new MonsterOrder();
			_monAI.Init(this);
			InitializeAnimator();
		}

		void Update()
		{
			if (!AdvanceCombat()) return;
			ApplyKnockbackMovement();
            TickCombat();

			if (_monAI != null)
			{
				_monAI.ExecuteNode();
			}
			_stateManchine.currentState?.OnUpdate();
		}

		internal bool AdvanceCombat()
		{
			if (!isActiveAndEnabled || Combatant.Health.IsDead) return false;
			int life = AllocGen;
			Combatant.Tick(CombatMotion.NowUs);
			if (!isActiveAndEnabled || life != AllocGen || Combatant.Health.IsDead) return false;
			ValidateTaunt();
			return isActiveAndEnabled && life == AllocGen && !Combatant.Health.IsDead;
		}

		/// <summary>
		/// 상대좌표 - 내 좌표한 값을 매개변수로 받습니다.
		/// </summary>
		/// <param name="GapBetweenX"></param>
		public void SetFlip(float GapBetweenX)
		{
			//나보다 오른쪽에 있는데 왼쪽을 보는경우
			if (GapBetweenX >= 0 && _facingDir == -1)
			{
				//CustomLogger.Log("Flip To Right");
				transform.Rotate(0, 180, 0);
				_facingDir *= -1;
				return;
			}
			//나보다 왼쪽에 있는데, 내가 오른쪽을 보고있다.
			if (GapBetweenX < 0 && _facingDir == 1)
			{
				//CustomLogger.Log("Flip To Left");
				transform.Rotate(0, 180, 0);
				_facingDir *= -1;
				return;
			}
		}

		public void Init(eMonsterType monsterType, MonsterStat stat, long droptable_number)
		{
			_type = monsterType;
			_dropTableNumber = droptable_number;
			InitializeCombatant(stat);
		}

		private void InitializeCombatant(MonsterStat stat, long defense = 0)
		{
			Combatant.Initialize(new CombatStatInput
			{
				IsMonster = true,
				MaxHP = stat._hp,
				Defense = defense,
				Attack = checked((long)stat._atk),
				MoveSpeed = (float)stat._moveSpeed,
				AttackInterval = (float)stat._atkSpeed
			}, stat._extraHp);
		}

		public void ResetTarget(IDamageable target)
		{
            if (Target != target) return;
            if (Target != null) Target.OnDeath -= ResetTarget;
            Target = null;
		}
		public void SetType(eMonsterType monsterType)
		{
			_type = monsterType;
		}
        public void SetTarget(IDamageable target)
        {
            if (HasTaunt && !ReferenceEquals(target, _tauntOwner)) return;
            if (Target == target) return;
            if (Target != null) Target.OnDeath -= ResetTarget;
            Target = target;
            if (Target != null) Target.OnDeath += ResetTarget;
        }
		public void SetAction(eMonsterAction action)
		{
			_monAction = action;
		}
		public void OnAlloc()
		{
			_hitFlash?.ResetFlash();
            ResetCombat();

			//생성자
			OnDeath = null;
			Ratio = 1.0;
			_monAction = eMonsterAction.Walk; // stale Dead 상태 방지: 재사용 시 Action 초기화
			_allocGen++; // stale 비동기 태스크 차단용 세대 갱신
			_stateManchine.BeginMachine(new MonsterMoveState(this));
			foreach (var col in GetComponentsInChildren<Collider2D>())
				col.enabled = true;
			foreach (var body in GetComponentsInChildren<Rigidbody2D>()) body.simulated = true;
			_monAI.RecoveryBT();
			InitializeCombatant(_stat);
			return;
		}

		public void OnRelease()
		{
			_hitFlash?.ResetFlash();
            ResetCombat();

			//만약에 리지드 바디가 있다면, 초기화.
            SetTarget(null);
			return;
		}
		internal bool TakeHit(in AttackSnapshot attack, out DamageResult result)
		{
			result = default;
			var set = CombatSet.Capture();
			if (!AdvanceCombat() || !set.IsCurrent) return false;
			decimal bonus = KingdomIdle.Balance.RealmProgression.Relic(IsBalanceBoss ? 2 : 3);
			if (bonus == 0 || attack.IsMonster) return Combatant.ApplyHit(attack, out result);
			var hit = new AttackSnapshot(attack.Power, attack.Coefficient * (1m + bonus),
				attack.CriticalChance, attack.CriticalDamage);
			return Combatant.ApplyHit(hit, out result);
		}

		public bool TakeDamage(IAttackable attacker)
		{
			if (attacker == null || !AdvanceCombat()) return false;
			ulong damage = attacker is global::ActiveSkill.DamageProxy hit ? hit.Against(IsBalanceBoss) : attacker.damage;
			return Combatant.ApplyDamage(new DamageResult(damage, false));
		}

		private void HandleHealthChanged() => OnHpChanged?.Invoke(Combatant.Health.Ratio);

		private void HandleDamage(DamageResult hit, bool died)
		{
			if (!isActiveAndEnabled) return;
			DamageTextBridge.ShowWorld(HeadPosition, hit.Damage, hit.IsCritical);
			_hitFlash?.Play();
			if (!died) return;

			_monAction = eMonsterAction.Dead;
			_knockbackVelocity = Vector2.zero;
			CancelAttack();
			DetachTaunt();
			SetTarget(null);
			foreach (var col in GetComponentsInChildren<Collider2D>()) col.enabled = false;
			foreach (var body in GetComponentsInChildren<Rigidbody2D>())
			{ body.linearVelocity = Vector2.zero; body.angularVelocity = 0; body.simulated = false; }
			_monAI.InterruptBT();
			_stateManchine.ChangeState(new MonsterDeadState(this));
			OnDead();
		}

        public bool Attack(IDamageable target)
        {
            SetTarget(target);
            return TryBeginAttack();
        }

		public void ChangeState(EntityState<Monster> state)
		{
			_stateManchine.ChangeState(state);
		}

		public void InterruptBehaviourTree()
		{
			_monAI.InterruptBT();
			StopAction();
		}

		internal void StopAction()
		{
			CancelAttack();
			SetIdle();
		}
		public void RestartBehaviourTree()
		{
			_monAI.RecoveryBT();
		}

		public float GetAnimationLength(eMonsterAction action)
		{
			return _AnimationClipSO != null ? _AnimationClipSO.GetAnimationLength(action) : .6f;
		}

#if UNITY_EDITOR || LOBBY_DEVICE_QA
		internal void OnDead() // StageProgressionAcceptance의 비활성 세션 검사
#else
		private void OnDead()
#endif
		{
			foreach (var col in GetComponentsInChildren<Collider2D>())
				col.enabled = false;
			// Notify only after collision is disabled; observers may advance or recycle a wave.
			var listeners = OnDeath; OnDeath = null; listeners?.Invoke(this);
		}

		private void InitializeAnimator()
		{
			Dictionary<eMonsterAction, int> dic = new Dictionary<eMonsterAction, int>();
			dic.Add(eMonsterAction.Idle, Animator.StringToHash("Idle"));
			dic.Add(eMonsterAction.Walk, Animator.StringToHash("Walk"));
			dic.Add(eMonsterAction.Attack, Animator.StringToHash("Attack"));
			dic.Add(eMonsterAction.Dead, Animator.StringToHash("Dead"));
			dic.Add(eMonsterAction.Hurt, Animator.StringToHash("Hurt"));

			_animatorComponent = new AnimatorComponent<eMonsterAction>(_am, dic);
		}

		private void GiveRewardToPlayer(IRewardable target)
		{
			DropInfo info = DropManager.Instance.GetDropInfo((eDropTable)_dropTableNumber);

			int totalGold = (int)(info._incomeGold * Ratio);
			int totalAncientCoin = (int)(info._incomeAncientCoin * Ratio);
			target.GiveReward(totalGold, totalAncientCoin);
		}

        public bool IsBalanceBoss { get; private set; }
        public KingdomIdle.Balance.BalanceMath.Enemy BalanceReward { get; private set; }
        public void ApplyBalance(KingdomIdle.Balance.BalanceMath.Enemy numbers, bool boss, bool ranged, bool mimic, float moveSpeed = 0, float attackIntervalSec = 0, long defense = 0)
        {
            BalanceReward = numbers; IsBalanceBoss = boss;
            Exp = numbers.Experience; Ratio = 1;
            // The prefab owns reach/projectile identity; stage data owns cadence and speed.
            _detectRadius = 8f;
            InitializeCombatant(new MonsterStat(numbers.HP, 0, checked((ulong)numbers.Attack),
                moveSpeed > 0 ? moveSpeed : mimic ? 1.2 : 1.5,
                attackIntervalSec > 0 ? attackIntervalSec : boss || mimic ? 1.5 : 1.0), defense);
        }

		// ── 넉백 ──
		private Vector2 _knockbackVelocity;

		/// <summary>지정 방향으로 넉백 적용.</summary>
		public void ApplyKnockback(Vector2 direction, float force)
		{
			if (IsBalanceBoss || Combatant.Health.IsDead || !isActiveAndEnabled) return;
            _knockbackVelocity = direction.normalized * force;
		}

		private void ApplyKnockbackMovement()
		{
			if (Combatant.Health.IsDead) { _knockbackVelocity = Vector2.zero; return; }
			if (_knockbackVelocity.sqrMagnitude < 0.01f) return;
			// Integrate exponential drag exactly so displacement is stable at 30/60 FPS.
			float decay = Mathf.Exp(-10f * Time.deltaTime);
			var next = KingdomIdle.Combat.CombatMotion.Clamp((Vector2)transform.position + _knockbackVelocity * ((1f - decay) / 10f));
			transform.position = new Vector3(next.x, next.y, transform.position.z);
			_knockbackVelocity *= decay;
		}

		private void OnDrawGizmos()
		{
			Gizmos.color = Color.green;
			Gizmos.DrawWireSphere(transform.position, _detectRadius);

			Gizmos.color = Color.red;

			// 적의 위치에 구체를 그립니다.
			Gizmos.DrawWireSphere(transform.position, _attackRadius);
		}

		public ulong GetTypeId()
		{
			return (ulong)_type;
		}
	}
}
