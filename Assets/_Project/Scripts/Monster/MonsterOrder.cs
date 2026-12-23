using KingdomIdle.Combat;
using Scripts.Core.inteface;
using Scripts.Monster.MonsterNode;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Scripts.Monster
{
    public class MonsterOrder
    {
        private Node _rootNode;
        private Monster monster;
		bool _isAbort;
		// 기절 해제는 외부에서 건 행동 중단을 해제하지 않는다.
		public bool IsAbort => _isAbort || (monster.Combatant.Effects.Restrictions &
			(ControlRestriction.Move | ControlRestriction.Attack)) == (ControlRestriction.Move | ControlRestriction.Attack);
	    public void InterruptBT()
		{
			_isAbort = true;
		}
		public void RecoveryBT()
		{
			_isAbort = false;
		}
		public MonsterOrder()
        {
            return;
        }

        public void Init(Monster mon)
        {
            monster = mon;
            List<Node> nodes = new List<Node>();

            nodes.Add(new MonsterAttack(mon));
            nodes.Add(new MonsterDetect(mon));
            nodes.Add(new MonsterMove(mon));

            //_rootNode = new Sequence()
            _rootNode = new Selector(
                    nodes
                );

        }

        public void ExecuteNode()
        {
#if UNITY_EDITOR
            if (SkillSandbox.Active) return;
#endif
            if (IsAbort)
            {
                return;
            }
            NodeState state = _rootNode.Evaluate();
        }
    }
}

