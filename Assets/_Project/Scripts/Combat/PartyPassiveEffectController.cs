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

        private static JobData[] Jobs(IReadOnlyList<Player> members)
        {
            var jobs = new JobData[Slots];
            for (int i = 0; i < Slots && i < members.Count; i++)
                if (members[i] != null) jobs[i] = members[i].playerStatus.AppliedJob;
            return jobs;
        }

        private static bool Managed(StatusEffectInstance item) =>
            item.SourceKind == EffectSource.PartyAura ||
            item.SourceKind == EffectSource.Passive && item.EffectKey > 0 && item.SkillId is >= 1000 and < 2000;

        private static bool SameContribution(StatusEffectInstance current, StatusEffectDefinition next, EffectContext source)
        {
            var old = current.Definition;
            if (current.SourceId != source.SourceId || current.Strength != source.Strength ||
                old.SourceKind != next.SourceKind || old.SkillId != next.SkillId || old.EffectKey != next.EffectKey ||
                old.StatusGuid != next.StatusGuid || old.Policy != next.Policy || old.Status != next.Status ||
                old.Actions.Count != next.Actions.Count) return false;
            for (int i = 0; i < old.Actions.Count; i++)
                if (!old.Actions[i].Equals(next.Actions[i])) return false;
            return true;
        }

        public static void Refresh()
        {
            var members = UserManager.Instance?.GetPlayers();
            if (members == null || members.Count == 0) return;
            using var change = BeginChange();
            var jobs = Jobs(members);
            for (int i = 0; i < members.Count; i++)
                if (members[i] != null && !Refresh(members[i].Combatant, jobs, i)) return;
        }

        internal static bool Refresh(Combatant actor, JobData[] jobs, int target)
        {
            var pending = new List<(StatusEffectDefinition effect, EffectContext context)>(Slots);
            for (int slot = 0; slot < jobs.Length; slot++)
            {
                var job = jobs[slot];
                if (job == null) continue;
                bool hasAura = false;
                for (int s = 0; s < job.skills.Length; s++)
                {
                    var skill = job.skills[s];
                    if (skill == null || skill.Use == SkillUse.Active || Array.IndexOf(job.skills, skill) != s) continue;
                    bool party = skill.Use == SkillUse.PartyPassive;
                    if (!party && slot != target) continue;
                    hasAura |= party;
                    var source = party ? EffectSource.PartyAura : EffectSource.Passive;
                    foreach (var action in skill.actions)
                    foreach (var effect in action.effects)
                    {
                        if (effect.kind != SkillEffectKind.Status || effect.status == null) continue;
                        var definition = effect.status.Capture(source, skill.SkillId, effect, default, 0, out var strength);
                        if (definition != null) pending.Add((definition, new EffectContext(slot, strength: strength)));
                    }
                }
                // 일괄 이관 전 파티 패시브가 없는 직업에만 종전 오라를 적용한다.
                if (hasAura) continue;
                var aura = Aura(job.jobName);
                if (aura.id != 0)
                    pending.Add((Passive(EffectSource.PartyAura, aura.id, aura.attack, aura.health), new EffectContext(slot)));
            }

            // 공급자와 효과 키가 같은 기여는 유지한다. 사망은 편성 변경이 아니다.
            var effects = actor.Effects;
            var active = effects.ActiveEffects;
            List<long> removed = null;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var item = active[i];
                if (item.Removed || !Managed(item)) continue;
                int match = pending.FindIndex(p => SameContribution(item, p.effect, p.context));
                if (match >= 0) pending.RemoveAt(match);
                else (removed ??= new List<long>()).Add(item.InstanceId);
            }
            if (removed == null && pending.Count == 0) return true;
            if (!actor.Changing && !Prepare(actor)) return false;
            if (removed != null)
                foreach (var id in removed) effects.Remove(id);
            foreach (var entry in pending) effects.Apply(entry.effect, entry.context);
            return true;
        }

        public static CombatStatValues Preview(Player player, JobData job)
        {
            var members = UserManager.Instance.GetPlayers();
            var jobs = Jobs(members);
            int target = -1;
            for (int i = 0; i < members.Count && i < Slots; i++)
                if (members[i] == player) { jobs[i] = job; target = i; break; }
            var input = player.Combatant.Stats.Input;
            PlayerStatus.SetJobInput(ref input, job);
            var weapon = player.PlayerEquipmentManager?.GetSlotEquipment(eEquipmentSlot.Weapon);
            if (weapon != null && !weapon.baseData.IsAllowedForJob(job.jobName))
            {
                input.EquipmentAttack -= weapon.GetFinalAtk();
                input.EquipmentHealth -= weapon.GetFinalMaxHP();
            }
            return Preview(player.Combatant, input, jobs, target);
        }

        internal static CombatStatValues Preview(Combatant actor, in CombatStatInput input, JobData[] jobs, int target)
        {
            // 실제 전투원의 체력·주기·이벤트는 건드리지 않고 상시 효과만 다시 선정한다.
            var preview = new Combatant();
            preview.Initialize(input);
            using (preview.BeginPermanentChange())
            {
                foreach (var item in actor.Effects.ActiveEffects)
                    if (item.Permanent && !item.Removed && !Managed(item))
                        preview.Effects.Apply(item.Definition,
                            new EffectContext(item.SourceId, item.SourceGeneration, item.Strength, item.Style));
                Refresh(preview, jobs, target);
            }
            return preview.Stats.Profile;
        }
    }
}
