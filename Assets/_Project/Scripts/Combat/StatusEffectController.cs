using System;
using System.Collections.Generic;

namespace KingdomIdle.Combat
{
    public sealed class StatusEffectController
    {
        private const int IronWill = 1;
        private readonly Combatant _owner;
        private readonly List<StatusEffectInstance> _items = new(8);
        private readonly List<StatModifier> _modifiers = new(8);
        // 동일 예정 시각의 행동만 잠시 참조한다. 만료 효력은 행동 실행 전에 정리한다.
        private readonly List<StatusEffectInstance> _due = new(4);
        private long _serial, _next = long.MaxValue;
        private long _tickEnd;
        private int _changeStart, _actionCount;
        internal bool VisibleChanges { get; private set; }
        private StatusEffectRule _stun, _slow, _taunt, _poison;
        public IReadOnlyList<StatusEffectInstance> ActiveEffects { get; }
        public CombatState State { get; private set; }
        public ControlRestriction Restrictions { get; private set; }
        public long NowUs { get; private set; }
        public event Action Changed;
        internal bool HasChanges { get; private set; }

        internal StatusEffectController(Combatant owner)
        {
            _owner = owner;
            ActiveEffects = _items.AsReadOnly();
            SetRules(new(StackScope.ByStatusType, StackPolicy.RefreshDuration),
                new(StackScope.ByStatusType, StackPolicy.Strongest),
                new(StackScope.ByStatusType, StackPolicy.Ignore), default);
        }

        internal void SetRules(StatusEffectRule stun, StatusEffectRule slow, StatusEffectRule taunt, StatusEffectRule poison)
        {
            Validate(stun, slow, taunt, poison);
            _stun = stun;
            _slow = slow;
            _taunt = taunt;
            _poison = poison;
        }

        internal static void Validate(StatusEffectRule stun, StatusEffectRule slow, StatusEffectRule taunt, StatusEffectRule poison)
        {
            stun.Resolve(StackScope.ByStatusType, StackPolicy.RefreshDuration);
            slow.Resolve(StackScope.ByStatusType, StackPolicy.Strongest);
            taunt.Resolve(StackScope.ByStatusType, StackPolicy.Ignore);
            // 중독은 현행 개별 정의가 없어 누락된 축은 실제 적용 때 검증한다.
            poison.Resolve(StackScope.ByStatusType, StackPolicy.Independent);
        }

        internal void Notify() => Changed?.Invoke();

        public StatusEffectInstance Find(StatusType type)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (!item.Removed && item.Active && item.Status == type) return item;
            }
            return null;
        }

        public void ApplyPassive(EffectSource sourceKind, int skillId, long sourceId, decimal attack, decimal health)
        {
            var operation = sourceKind switch
            {
                EffectSource.PartyAura => StatOperation.PercentAdd,
                EffectSource.Passive => StatOperation.Flat,
                _ => throw new ArgumentOutOfRangeException(nameof(sourceKind))
            };
            if (Match(StackScope.PerSource, sourceKind, skillId, 0, StatusType.None, sourceId) != null) return;
            Register(new StatusEffectDefinition(sourceKind, skillId, 0, StatusType.None, EffectLifetime.WhileAssigned,
                0, StackScope.PerSource, StackPolicy.Ignore,
                StatusEffectAction.Stat(CombatStat.Attack, operation, attack),
                StatusEffectAction.Stat(CombatStat.MaxHP, operation, health)), sourceId, 0, new StatusEffectRule(StackScope.PerSource, StackPolicy.Ignore), 0, 0);
        }

        public void GrantShield(long amount, long durationUs, long sourceId)
        {
            if (_owner.Health.CurrentHP <= 0 || amount <= 0 || durationUs <= 0) return;
            var item = Find(StatusType.Shield);
            if (item != null)
            {
                // 잔량은 큰 쪽을 고르고, 만료는 새 시전 시각을 사용한다.
                Refresh(item, durationUs, false);
                long before = _owner.Health.ShieldHP;
                _owner.Health.GrantShield(amount);
                if (before != _owner.Health.ShieldHP) Notify();
                return;
            }
            Apply(new StatusEffectDefinition(EffectSource.JobSkill, IronWill, (int)StatusType.Shield,
                StatusType.Shield, EffectLifetime.Timed, durationUs, StackScope.ByStatusType, StackPolicy.Ignore,
                StatusEffectAction.Shield(amount)), sourceId);
        }

        public bool ApplyTaunt(long sourceId, int sourceGeneration)
        {
            var rule = _taunt.Resolve(StackScope.ByStatusType, StackPolicy.Ignore);
            if (rule.Policy == StackPolicy.Ignore && Match(rule.Scope, EffectSource.JobSkill, IronWill,
                    (int)StatusType.Taunt, StatusType.Taunt, sourceId) != null) return false;
            return Apply(new StatusEffectDefinition(EffectSource.JobSkill, IronWill, (int)StatusType.Taunt,
                StatusType.Taunt, EffectLifetime.WhileSourceAlive, 0, StackScope.ByStatusType, StackPolicy.Ignore),
                sourceId, sourceGeneration) != 0;
        }

        public void ApplyControl(StatusType status, long durationUs, decimal strength, int style,
            EffectSource sourceKind, int skillId, long sourceId)
        {
            if (_owner.Health.CurrentHP <= 0 || durationUs <= 0) return;
            if (status != StatusType.Slow && status != StatusType.Stun)
                throw new ArgumentOutOfRangeException(nameof(status));
            bool slow = status == StatusType.Slow;
            var rule = (slow ? _slow : _stun).Resolve(StackScope.ByStatusType,
                slow ? StackPolicy.Strongest : StackPolicy.RefreshDuration);
            int key = (int)status;
            if (slow)
            {
                strength = Math.Min(.8m, strength);
                if (strength <= 0) return;
                if (rule.Policy == StackPolicy.Strongest)
                {
                    // 같은 표현·강도의 장판 접촉은 새 정의나 행동 배열을 만들지 않는다.
                    for (int i = _items.Count - 1; i >= 0; i--)
                    {
                        var item = _items[i];
                        if (item.Status != status || item.Removed || item.Style != style ||
                            !Matches(item, rule.Scope, sourceKind, skillId, key, status, sourceId)) continue;
                        if (Math.Abs(item.Strength - strength) >= .000001m * Math.Max(item.Strength, strength)) continue;
                        Refresh(item, durationUs, true);
                        return;
                    }
                }
            }
            if (rule.Policy == StackPolicy.RefreshDuration || rule.Policy == StackPolicy.Ignore)
            {
                var match = Match(rule.Scope, sourceKind, skillId, key, status, sourceId);
                if (match != null)
                {
                    if (rule.Policy == StackPolicy.RefreshDuration) Refresh(match, durationUs, true);
                    return;
                }
            }
            var action = slow ? StatusEffectAction.Stat(CombatStat.MoveSpeed, StatOperation.PercentMultiply, 1m - strength)
                : StatusEffectAction.Restrict(ControlRestriction.Move | ControlRestriction.Attack | ControlRestriction.Skill);
            Apply(new StatusEffectDefinition(sourceKind, skillId, key, status, EffectLifetime.Timed, durationUs,
                StackScope.ByStatusType, slow ? StackPolicy.Strongest : StackPolicy.RefreshDuration, action),
                sourceId, strength: strength, style: style);
        }

        private void Refresh(StatusEffectInstance item, long durationUs, bool keepLater)
        {
            long end = checked(NowUs + durationUs);
            if (keepLater && item.ExpiresUs >= end) return;
            long previous = item.ExpiresUs;
            item.ExpiresUs = end;
            if (_next == previous) Schedule();
            else _next = Math.Min(_next, end);
        }

        private static bool Matches(StatusEffectInstance item, StackScope scope, EffectSource kind,
            int skillId, int key, StatusType status, long source) =>
            scope == StackScope.ByStatusType ? item.Status == status :
            item.SourceKind == kind && item.SkillId == skillId && item.EffectKey == key &&
            (scope != StackScope.PerSource || item.SourceId == source);

        private StatusEffectInstance Match(StackScope scope, EffectSource kind, int skillId, int key, StatusType status, long source)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (!item.Removed && Matches(item, scope, kind, skillId, key, status, source)) return item;
            }
            return null;
        }

        // 0은 신규 등록이 없다는 뜻이다. 갱신 시 원래 시전자, 수치, 독립 주기를 보존한다.
        public long Apply(StatusEffectDefinition definition, long sourceId, int sourceGeneration = 0,
            decimal strength = 0, int style = 0)
        {
            if (definition.Lifetime != EffectLifetime.WhileAssigned && _owner.Health.CurrentHP <= 0) return 0;
            StatusEffectRule common = definition.Status switch
            {
                StatusType.Stun => _stun,
                StatusType.Slow => _slow,
                StatusType.Taunt => _taunt,
                StatusType.Poison => _poison,
                StatusType.None or StatusType.Shield => default,
                _ => throw new ArgumentOutOfRangeException(nameof(definition))
            };
            var rule = common.Resolve(definition.Scope, definition.Policy);
            if (rule.Policy == StackPolicy.Ignore || rule.Policy == StackPolicy.RefreshDuration)
            {
                var match = Match(rule.Scope, definition.SourceKind, definition.SkillId, definition.EffectKey, definition.Status, sourceId);
                if (match != null)
                {
                    if (rule.Policy == StackPolicy.RefreshDuration)
                        Refresh(match, definition.DurationUs, definition.Status == StatusType.Stun || definition.Status == StatusType.Slow);
                    return 0;
                }
            }
            return Register(definition, sourceId, sourceGeneration, rule, strength, style);
        }

        private long Register(StatusEffectDefinition definition, long sourceId, int sourceGeneration,
            StatusEffectRule rule, decimal strength, int style)
        {
            var item = new StatusEffectInstance(definition, checked(++_serial), sourceId, sourceGeneration,
                _owner.Life, rule, strength, style, NowUs);
            if (!_owner.Changing) BeginChange();
            _items.Add(item);
            // 예정 시각 도달 후에는 버퍼를 확장하지 않는다. 행동 수는 보유한 변경 항 수의 상한이다.
            if (_due.Capacity < _items.Count) _due.Capacity = _items.Capacity;
            if (_modifiers.Capacity < _actionCount + definition.Actions.Count)
                _modifiers.Capacity = Math.Max(_modifiers.Capacity * 2, _actionCount + definition.Actions.Count);
            _actionCount += definition.Actions.Count;
            Flush(item.Permanent);
            return item.InstanceId;
        }

        public bool Remove(long instanceId)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.InstanceId != instanceId || item.Removed) continue;
                if (!_owner.Changing) BeginChange();
                item.Removed = true;
                Flush(item.Permanent);
                return true;
            }
            // 만료 기여가 이미 빠졌어도 같은 시각의 후속 행동은 명시 해제로 취소할 수 있다.
            for (int i = 0; i < _due.Count; i++)
                if (_due[i].InstanceId == instanceId && !_due[i].Removed)
                {
                    _due[i].Removed = true;
                    return true;
                }
            return false;
        }

        internal void BeginChange()
        {
            HasChanges = false;
            _changeStart = _items.Count;
        }

        internal void Rollback()
        {
            for (int i = 0; i < _changeStart; i++) _items[i].Removed = false;
            for (int i = _changeStart; i < _items.Count; i++) _actionCount -= _items[i].Definition.Actions.Count;
            _items.RemoveRange(_changeStart, _items.Count - _changeStart);
            HasChanges = false;
        }

        private void Flush(bool permanent)
        {
            if (_owner.Changing) { HasChanges = true; return; }
            long maximum = _owner.Stats.Final.MaxHP;
            bool changed;
            try { changed = Commit(permanent); }
            catch { Rollback(); throw; }
            if (VisibleChanges) _owner.EffectsCommitted(maximum, changed, permanent);
        }

        private bool Selected(StatusEffectInstance item)
        {
            if (item.Removed || item.ExpiresUs <= NowUs) return false;
            if (item.Policy != StackPolicy.Strongest) return true;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var other = _items[i];
                if (other.Removed || other.ExpiresUs <= NowUs || other.Policy != StackPolicy.Strongest ||
                    !Matches(other, item.Scope, item.SourceKind, item.SkillId, item.EffectKey, item.Status, item.SourceId)) continue;
                if (other.Strength > item.Strength ||
                    other.Strength == item.Strength && other.InstanceId > item.InstanceId) return false;
            }
            return true;
        }

        // 같은 시각에 끝난 효과와 되살아난 후보를 모두 반영한 후 스탯을 한 번만 계산한다.
        internal bool Commit(bool permanent)
        {
            _modifiers.Clear();
            CombatState state = 0;
            ControlRestriction restrictions = 0;
            long shield = 0;
            bool modifiersChanged = permanent;
            VisibleChanges = false;
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                item.Selected = Selected(item);
                if (item.Selected != item.Active) VisibleChanges = true;
                var actions = item.Definition.Actions;
                if (!item.Selected && !item.Active) continue;
                if (item.Selected && item.Status != StatusType.None)
                    state |= (CombatState)(1 << ((int)item.Status - 1));
                for (int j = 0; j < actions.Count; j++)
                {
                    var action = actions[j];
                    if (action.Kind == EffectActionKind.Stat && item.Selected != item.Active) modifiersChanged = true;
                    if (!item.Selected) continue;
                    switch (action.Kind)
                    {
                        case EffectActionKind.Stat:
                            _modifiers.Add(new StatModifier(item.InstanceId, action.Target, action.Operation, action.Value, item.Permanent));
                            break;
                        case EffectActionKind.Restrict: restrictions |= action.Restrictions; break;
                        case EffectActionKind.Shield: if (!item.Active) shield = (long)action.Value; break;
                    }
                }
            }
            bool changed = modifiersChanged && _owner.Stats.ReplaceModifiers(_modifiers, permanent);
            if ((state & CombatState.Shield) == 0) _owner.Health.ClearShield();
            else if (shield > 0) _owner.Health.GrantShield(shield);
            State = state;
            Restrictions = restrictions;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var item = _items[i];
                item.Active = item.Selected;
                if (item.Removed || item.ExpiresUs <= NowUs)
                {
                    _actionCount -= item.Definition.Actions.Count;
                    _items.RemoveAt(i);
                }
            }
            HasChanges = false;
            Schedule();
            return changed;
        }

        internal bool ConsumeShield()
        {
            var effect = Find(StatusType.Shield);
            if (effect == null) return false;
            if (_owner.Health.ShieldHP == 0)
            {
                effect.Removed = true;
                if (_owner.Changing)
                {
                    effect.Active = false;
                    State &= ~CombatState.Shield;
                    HasChanges = true;
                }
                else Commit(false);
            }
            return true;
        }

        internal bool Reset()
        {
            bool any = _items.Count != 0;
            for (int i = 0; i < _items.Count; i++) _items[i].Active = false;
            _items.Clear();
            _actionCount = 0;
            State = CombatState.None;
            Restrictions = ControlRestriction.None;
            _next = long.MaxValue;
            HasChanges = false;
            NowUs = _tickEnd;
            return any;
        }

        internal bool ClearTemporary(out bool changed, bool reviving = false)
        {
            for (int i = 0; i < _due.Count; i++)
                if (!_due[i].Permanent) _due[i].Removed = true;
            bool any = false;
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.Permanent) item.Life = _owner.Life;
                else { item.Removed = true; any = true; }
            }
            // 현재 Tick 도중 부활하면 새 생명은 이전 구간이 끝난 뒤 시작한다.
            if (reviving && _tickEnd != 0) SkipPeriods(_tickEnd);
            changed = any && Commit(false);
            return any;
        }

        private void Schedule()
        {
            long next = long.MaxValue;
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                next = Math.Min(next, item.ExpiresUs);
                if (item.Next == null) continue;
                for (int j = 0; j < item.Next.Length; j++)
                    if (item.Next[j] > 0) next = Math.Min(next, item.Next[j]);
            }
            _next = next;
        }

        // 사망 중에는 상시 효과의 주기만 원래 간격대로 넘긴다. 긴 경과 시간도 한 번에 처리한다.
        private void SkipPeriods(long now)
        {
            NowUs = now;
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.Next == null || !item.Permanent) continue;
                for (int j = 0; j < item.Next.Length; j++)
                {
                    long next = item.Next[j];
                    if (next <= 0 || next > now) continue;
                    long interval = item.Definition.Actions[j].IntervalUs;
                    long remaining = interval - (now - next) % interval;
                    item.Next[j] = remaining > long.MaxValue - now ? long.MaxValue : now + remaining;
                }
            }
            Schedule();
        }

        internal void Tick(long now)
        {
            if (_owner.Changing || _tickEnd != 0 || now <= NowUs) return;
            if (_next > now) { NowUs = now; return; }
            int life = _owner.Life;
            _tickEnd = now;
            try
            {
                while (_next != long.MaxValue && _next <= now)
                {
                    if (_owner.Health.IsDead) { SkipPeriods(now); return; }
                    long time = NowUs = _next;
                    bool expires = false;
                    _due.Clear();
                    for (int i = 0; i < _items.Count; i++)
                    {
                        var item = _items[i];
                        if (item.ExpiresUs == NowUs) expires = true;
                        if (item.Next == null) continue;
                        bool due = false;
                        for (int j = 0; j < item.Next.Length; j++)
                        {
                            if (item.Next[j] != NowUs) continue;
                            if (item.Active) due = true;
                            else Advance(item, j);
                        }
                        if (due) _due.Add(item);
                    }
                    // 직전 상태로 예정 행동을 고른 다음 만료된 방어·보호막부터 걷어낸다.
                    if (expires)
                    {
                        BeginChange();
                        Flush(false);
                    }
                    for (int i = 0; i < _due.Count; i++)
                    {
                        var item = _due[i];
                        for (int j = 0; j < item.Next.Length; j++)
                        {
                            if (item.Next[j] != time) continue;
                            // 같은 시각의 앞선 콜백이 사망·해제·부활을 일으켜도 예약은 소비한다.
                            Advance(item, j);
                            if (item.Removed || life != _owner.Life || item.Life != life || _owner.Health.IsDead) continue;
                            var action = item.Definition.Actions[j];
                            if (action.Kind == EffectActionKind.Damage) _owner.ApplyHit(action.Attack, out _);
                            else _owner.Heal((long)action.Value);
                        }
                    }
                    if (life != _owner.Life) return;
                    Schedule();
                }
                NowUs = now;
            }
            finally
            {
                _due.Clear();
                _tickEnd = 0;
            }
        }

        private static void Advance(StatusEffectInstance item, int index)
        {
            long interval = item.Definition.Actions[index].IntervalUs;
            long previous = item.Next[index];
            item.Next[index] = interval > long.MaxValue - previous ? long.MaxValue : previous + interval;
        }
    }
}
