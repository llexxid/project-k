using System;
using System.Collections.Generic;
using KingdomIdle.Balance;
using Scripts.Core;

namespace KingdomIdle.Combat
{
    // 확정 응답 하나에 포함된 전직·장비·성장과 오라를 함께 반영한다.
    public static class PartyPassiveEffectController
    {
        private const int Slots = 3;
        private static Change _current;
        // 반올림한 최종값이 같아도 원래 입력을 표시하는 화면은 갱신해야 한다.
        internal static event Action PermanentInputsChanged;

        public static IDisposable BeginChange()
        {
            if (_current == null || _current.Account != LocalProgression.AccountGeneration)
                _current = new Change(_current);
            _current.Depth++;
            return _current;
        }

        private sealed class Change : IDisposable
        {
            internal readonly long Account = LocalProgression.AccountGeneration;
            internal int Depth;
            internal Action Completed;
            private readonly Change _parent;
            private readonly List<(Combatant actor, Combatant.PermanentChange scope)> _actors = new(Slots);
            private bool _advanced;

            internal Change(Change parent) { _parent = parent; }

            internal bool Prepare(Combatant actor)
            {
                if (Account != LocalProgression.AccountGeneration) return false;
                if (!_advanced)
                {
                    _advanced = true;
                    // 저장 실패·동일 입력에서는 여기까지 오지 않는다. 이전 편성의 경과분을 먼저 처리한다.
                    var members = UserManager.Instance?.GetPlayers();
                    if (members != null)
                    {
                        long now = CombatMotion.NowUs;
                        for (int i = 0; i < members.Count && i < Slots; i++)
                        {
                            var member = members[i];
                            if (member != null) member.Combatant.Tick(now);
                            if (Account != LocalProgression.AccountGeneration) return false;
                        }
                    }
                }
                foreach (var entry in _actors)
                    if (entry.actor == actor) return true;
                actor.Tick(CombatMotion.NowUs);
                if (Account != LocalProgression.AccountGeneration) return false;
                _actors.Add((actor, actor.BeginPermanentChange()));
                return true;
            }

            public void Dispose()
            {
                if (--Depth != 0) return;
                _current = _parent;
                // 한 캐릭터의 구독자가 예외를 내도 다른 캐릭터의 변경 범위가 열린 채로 남지 않는다.
                Exception failure = null;
                foreach (var entry in _actors)
                {
                    try { entry.scope.Dispose(); }
                    catch (Exception ex) { failure ??= ex; }
                }
                if (failure != null) throw failure;
                if (_actors.Count != 0) Notify(PermanentInputsChanged, Account);
                Notify(Completed, Account);
            }
        }

        private static void Notify(Action listeners, long account)
        {
            if (listeners == null) return;
            foreach (Action notify in listeners.GetInvocationList())
            {
                if (account != LocalProgression.AccountGeneration) break;
                try { notify(); }
                catch (Exception ex) { UnityEngine.Debug.LogException(ex); }
            }
        }

        internal static bool Prepare(Combatant actor)
        {
            if (_current != null) return _current.Prepare(actor);
            long account = LocalProgression.AccountGeneration;
            actor.Tick(CombatMotion.NowUs);
            return account == LocalProgression.AccountGeneration;
        }

        internal static void ApplyInput(Combatant actor, in CombatStatInput input)
        {
            long account = LocalProgression.AccountGeneration;
            actor.SetInput(input);
            if (_current == null) Notify(PermanentInputsChanged, account);
        }

        internal static void AfterChange(Action notify)
        {
            if (_current == null) notify();
            else _current.Completed += notify;
        }

        private static (int id, decimal attack, decimal health) Aura(string job) => job switch
        {
            "Knight" or "Elite_Knight" => ((int)eJobCode.Knight, 0m, .10m),
            "Mage" or "Elite_Mage" => ((int)eJobCode.Mage, .05m, .05m),
            _ => default
        };

        internal static StatusEffectDefinition Passive(EffectSource sourceKind, int skillId, decimal attack, decimal health)
        {
            var operation = sourceKind switch
            {
                EffectSource.PartyAura => StatOperation.PercentAdd,
                EffectSource.Passive => StatOperation.Flat,
                _ => throw new ArgumentOutOfRangeException(nameof(sourceKind))
            };
            return new StatusEffectDefinition(sourceKind, skillId, 0, StatusType.None, EffectDisposition.Buff,
                EffectLifetime.WhileAssigned, 0, StackScope.PerSource, StackPolicy.Ignore,
                StatusEffectAction.Stat(CombatStat.Attack, operation, attack),
                StatusEffectAction.Stat(CombatStat.MaxHP, operation, health));
        }

        public static void Refresh()
        {
            var members = UserManager.Instance?.GetPlayers();
            if (members == null || members.Count == 0) return;
            using var change = BeginChange();
            foreach (var target in members)
            {
                if (target == null) continue;
                var actor = target.Combatant;
                var effects = actor.Effects;
                for (int slot = 0; slot < Slots; slot++)
                {
                    var aura = slot < members.Count ? Aura(members[slot]?.playerStatus.JobName) : default;
                    StatusEffectInstance previous = null;
                    var active = effects.ActiveEffects;
                    for (int i = 0; i < active.Count; i++)
                    {
                        var item = active[i];
                        if (item.SourceKind == EffectSource.PartyAura && item.SourceId == slot && !item.Removed)
                        { previous = item; break; }
                    }
                    if ((previous?.SkillId ?? 0) == aura.id) continue;
                    if (!Prepare(actor)) return;
                    if (previous != null) effects.Remove(previous.InstanceId);
                    if (aura.id != 0)
                        effects.Apply(Passive(EffectSource.PartyAura, aura.id, aura.attack, aura.health), new EffectContext(slot));
                }
            }
        }

        public static CombatStatValues Preview(Player player, JobData job)
        {
            var members = UserManager.Instance.GetPlayers();
            decimal attack = 0m, health = 0m;
            for (int i = 0; i < members.Count && i < Slots; i++)
            {
                var aura = Aura(members[i] == player ? job.jobName : members[i]?.playerStatus.JobName);
                attack += aura.attack;
                health += aura.health;
            }
            var input = player.Combatant.Stats.Input;
            PlayerStatus.SetJobInput(ref input, job);
            var weapon = player.PlayerEquipmentManager?.GetSlotEquipment(eEquipmentSlot.Weapon);
            if (weapon != null && !weapon.baseData.IsAllowedForJob(job.jobName))
            {
                input.EquipmentAttack -= weapon.GetFinalAtk();
                input.EquipmentHealth -= weapon.GetFinalMaxHP();
            }
            return player.Combatant.Stats.Preview(input, attack, health);
        }
    }
}
