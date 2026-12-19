using Scripts.Core;
using KingdomIdle.Combat;
using System.Collections.Generic;
using UnityEngine;

public class PlayerIdle
{
    private readonly Player _player;
    private readonly Vector2 _spawnPos;
    private const float returnThreshold = 1f;
    private const float returnSpeed = 3f;

    public PlayerIdle(Player player) 
    { 
        _player = player; 
        _spawnPos = player.transform.position;
    }

    public NodeState Idle()
{
    if (_player == null) return NodeState.Success;

    // 전투 중(타겟이 있음)엔 복귀 이동 안 함
    if (_player.CurrentTarget != null)
    {
        _player.SetAnimation(ePlayerAction.Idle);
        return NodeState.Success;
    }

    Vector2 home = Scripts.Core.Manager.StageManager.Instance?.CurrentDefinition != null
        ? (Vector2)CombatViewport.Formation(_player.PlayerIndex) : _spawnPos;
    float dist = Vector2.Distance(_player.transform.position, home);

    if (dist > returnThreshold && (_player.Combatant.Effects.Restrictions & ControlRestriction.Move) == 0)
    {
        // 스폰 위치로 이동
        _player.SetAnimation(ePlayerAction.Walk);

        // 좌우 플립
        Vector3 scale = _player.transform.localScale;

        // 현재 플레이어의 x좌표와 스폰 위치의 x좌표 차이 계산
        float dirX = home.x - _player.transform.position.x;

        // x축 방향에 따라 scale.x를 조정하여 좌우 반전
        if (Mathf.Abs(dirX) > .001f) scale.x = Mathf.Abs(scale.x) * Mathf.Sign(dirX);

        // scale.x에 계산된 값을 적용하여 플레이어의 방향을 스폰 위치로 향하게 함
        _player.transform.localScale = scale;

        // 플레이어를 스폰 위치로 이동
        _player.transform.position = Vector2.MoveTowards(_player.transform.position, home, returnSpeed * Time.deltaTime);
    }
    else
    {
        _player.SetAnimation(ePlayerAction.Idle);
    }
    return NodeState.Success;
}

    public class IdleNode : Node
    {
        private PlayerIdle _idle;
        public IdleNode(PlayerIdle idle) { _idle = idle; }
        public override NodeState Evaluate() => _idle.Idle();
    }
}
