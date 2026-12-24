using System;
using KingdomIdle.Balance;
using UnityEngine;

namespace KingdomIdle.Combat
{
    public sealed class StatusEffectSO : ScriptableObject
    {
        [SerializeField, HideInInspector] private string guid;
        public string Guid => guid;
        public StatusType status;
        public EffectDisposition disposition;
        public StackPolicy policy = StackPolicy.Independent;

        // 시전 시점에만 제작 데이터를 읽는다. 대상별 남은 시간·주기는 컨트롤러가 소유한다.
        public StatusEffectDefinition Capture(EffectSource source, int skillId, Effect effect,
            in AttackSnapshot attack, long maxHP, out decimal strength)
        {
            var lifetime = status == StatusType.Taunt ? EffectLifetime.WhileSourceAlive :
                source is EffectSource.PartyAura or EffectSource.Passive ? EffectLifetime.WhileAssigned : EffectLifetime.Timed;
            strength = (decimal)effect.priority;
            var actions = new StatusEffectAction[effect.actions.Length];
            for (int i = 0; i < actions.Length; i++)
            {
                var action = effect.actions[i];
                decimal value = (decimal)action.value;
                decimal rate = value / 100m;
                switch (action.kind)
                {
                    case EffectActionKind.Stat:
                        if (status == StatusType.Slow && action.stat == CombatStat.MoveSpeed)
                        {
                            decimal slow = Math.Min(StatusEffectDefinition.MaxSlow, Math.Abs(rate));
                            if (actions.Length == 1) strength = slow;
                            actions[i] = StatusEffectAction.Stat(action.stat, StatOperation.PercentMultiply, 1m - slow);
                        }
                        else
                        {
                            if (actions.Length == 1 && policy == StackPolicy.Strongest && action.stat == CombatStat.Defense && rate < 0)
                                strength = -rate;
                            actions[i] = StatusEffectAction.Stat(action.stat, action.operation,
                                action.operation == StatOperation.Flat ? value : rate);
                        }
                        break;
                    case EffectActionKind.Restrict:
                        actions[i] = StatusEffectAction.Restrict(action.restrictions);
                        break;
                    case EffectActionKind.Shield:
                        long amount = BalanceMath.Floor(maxHP * rate);
                        if (amount <= 0) return null;
                        actions[i] = StatusEffectAction.Shield(amount);
                        break;
                    case EffectActionKind.Damage:
                        actions[i] = StatusEffectAction.Damage(CombatMotion.DurationUs(action.interval),
                            new AttackSnapshot(attack.Power, attack.Coefficient * rate, attack.CriticalChance,
                                attack.CriticalDamage, attack.IsMonster));
                        break;
                    case EffectActionKind.Heal:
                        actions[i] = StatusEffectAction.Heal(CombatMotion.DurationUs(action.interval),
                            BalanceMath.Round(attack.Power * attack.Coefficient * rate));
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(action.kind));
                }
            }
            return new StatusEffectDefinition(source, skillId, effect.effectKey, status, disposition, lifetime,
                CombatMotion.DurationUs(effect.duration), StackScope.ByStatusType, policy, guid, actions);
        }
#if UNITY_EDITOR
        public void SyncGuid()
        {
            string current = UnityEditor.AssetDatabase.AssetPathToGUID(UnityEditor.AssetDatabase.GetAssetPath(this));
            if (string.IsNullOrEmpty(current) || guid == current) return;
            guid = current;
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
