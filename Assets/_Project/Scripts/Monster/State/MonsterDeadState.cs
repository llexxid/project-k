using Cysharp.Threading.Tasks;
using Scripts.Core;
using Scripts.Core.StateMachine;
using Scripts.Core.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Scripts.Monster.State
{
	public class MonsterDeadState : EntityState<Monster>
	{
		private int _allocGenAtEnter;

		public MonsterDeadState(Monster owner)
			: base(owner)
		{

		}

		public override void OnEnter()
		{
			base.OnEnter();
			// 사망 애니메이션 진입
			_owner.AnimationComponent.TrySetTrigger(eMonsterAction.Dead);
			float time = _owner.GetAnimationLength(eMonsterAction.Dead);

			_allocGenAtEnter = _owner.AllocGen;
			AfterAnimationEnd(time).Forget();
		}

		private async UniTaskVoid AfterAnimationEnd(float time)
		{
			await UniTask.Delay(TimeSpan.FromSeconds(time));
			// 사망 통지는 피격 시 끝났다. 아직 같은 생명일 때만 회수한다.
			if (_owner == null || !_owner.IsActive || _owner.AllocGen != _allocGenAtEnter) return;
			MonsterSpawner.Instance.ReleaseMonster(_owner.Type, _owner);
		}
		public override void OnUpdate()
		{
			base.OnUpdate();
		}
		public override void OnExit()
		{
			base.OnExit();
		}

	}
}

