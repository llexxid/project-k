using System;

namespace KingdomIdle.Combat
{
    public sealed partial class StatusEffectController
    {
        private void Refresh(StatusEffectInstance item, long durationUs, bool keepLater)
        {
            long end = checked(NowUs + durationUs);
            if (item.ExpiresUs == end || keepLater && item.ExpiresUs > end) return;
            long previous = item.ExpiresUs;
            item.ExpiresUs = end;
            if (_items.Count > 1 && AffectsStats(item))
            {
                // 다른 만료와 순서가 바뀌거나 같은 시각에 합쳐질 때만 조합이 달라진다.
                for (int i = 0; i < _items.Count; i++)
                {
                    var other = _items[i];
                    if (other == item || other.ExpiresUs < Math.Min(previous, end) ||
                        other.ExpiresUs > Math.Max(previous, end) || !AffectsStats(other)) continue;
                    try { ValidateExpirations(); }
                    catch { item.ExpiresUs = previous; throw; }
                    break;
                }
            }
            if (_next == previous) Schedule();
            else _next = Math.Min(_next, end);
        }

        private static bool SameEffect(StatusEffectInstance item, StatusEffectDefinition definition) =>
            item.SourceKind == definition.SourceKind && item.SkillId == definition.SkillId && item.EffectKey == definition.EffectKey;

        private bool Matches(StatusEffectInstance item, StackScope scope, StatusEffectDefinition definition, long sourceId) =>
            !string.IsNullOrEmpty(definition.StatusGuid) || !string.IsNullOrEmpty(item.Definition.StatusGuid)
                ? (item.Definition.StatusGuid ?? CommonRule(item.Status).StatusGuid) ==
                    (definition.StatusGuid ?? CommonRule(definition.Status).StatusGuid)
                : item.Scope == scope && (scope == StackScope.ByStatusType
                ? item.Status == definition.Status
                : SameEffect(item, definition) && (scope != StackScope.PerSource || item.SourceId == sourceId));

        private static bool SameValues(StatusEffectInstance item, StatusEffectDefinition definition, in EffectContext context)
        {
            if (item.Strength != context.Strength || item.SourceGeneration != context.SourceGeneration ||
                item.Definition.Lifetime != definition.Lifetime) return false;
            // 반복 장판의 같은 감속은 만료 시각만 늘린다. 복합 상태와 주기 피해는 최신 행동을 반영한다.
            return item.Definition == definition ||
                definition.Status == StatusType.Slow && item.Definition.Actions.Count == 1 && definition.Actions.Count == 1;
        }

        private StatusEffectInstance Match(StatusEffectDefinition definition, StatusEffectRule rule, in EffectContext source)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.Removed || !Matches(item, rule.Scope, definition, source.SourceId)) continue;
                // 같은 상태끼리 경쟁해도 갱신·교체는 해당 스킬의 같은 효과에만 적용한다.
                if ((rule.Policy == StackPolicy.Strongest || rule.Policy == StackPolicy.Additive) &&
                    (item.Policy != rule.Policy || item.SourceId != source.SourceId || !SameEffect(item, definition) ||
                     definition.SourceKind == EffectSource.MonsterSkill && item.SourceGeneration != source.SourceGeneration)) continue;
                return item;
            }
            return null;
        }

        private long Register(StatusEffectDefinition definition, in EffectContext context, StatusEffectRule rule,
            StatusEffectInstance replaced = null)
        {
            long id = replaced?.InstanceId ?? checked(++_serial);
            var item = new StatusEffectInstance(definition, id, context, _owner.Life, rule, NowUs);
            if (!_owner.Changing) BeginChange();
            if (replaced != null)
            {
                item.ReplacedIndex = replaced.ReplacedIndex >= 0 ? replaced.ReplacedIndex : _items.IndexOf(replaced);
                item.Active = replaced.Active;
                item.ProfileActive = replaced.ProfileActive;
                if (definition.Lifetime == EffectLifetime.Timed && replaced.Definition.Lifetime == EffectLifetime.Timed)
                    item.ExpiresUs = Math.Max(item.ExpiresUs, replaced.ExpiresUs);
                if (item.Next != null && replaced.Next != null)
                {
                    // 행동 배열 순서가 바뀌어도 피해와 회복 각각의 n번째 예약을 승계한다.
                    int damage = 0, heal = 0;
                    for (int i = 0; i < item.Next.Length; i++)
                    {
                        if (item.Next[i] == 0) continue;
                        var kind = definition.Actions[i].Kind;
                        ref int previous = ref (kind == EffectActionKind.Damage ? ref damage : ref heal);
                        while (previous < replaced.Next.Length && replaced.Definition.Actions[previous].Kind != kind) previous++;
                        if (previous == replaced.Next.Length) continue;
                        item.Next[i] = replaced.Next[previous++];
                        if (item.Next[i] == NowUs)
                            item.PendingDueIndex = replaced.PendingDueIndex >= 0 ? replaced.PendingDueIndex : _due.IndexOf(replaced);
                    }
                }
                replaced.Removed = true;
            }
            _items.Add(item);
            // 예정 시각 도달 후에는 버퍼를 확장하지 않는다. 행동 수는 보유한 변경 항 수의 상한이다.
            if (_due.Capacity < _items.Count) _due.Capacity = _items.Capacity;
            if (_modifiers.Capacity < _actionCount + definition.Actions.Count)
                _modifiers.Capacity = Math.Max(_modifiers.Capacity * 2, _actionCount + definition.Actions.Count);
            _actionCount += definition.Actions.Count;
            Flush(item.Permanent, replaced?.Permanent == true);
            return replaced == null ? item.InstanceId : 0;
        }

        private bool Selected(StatusEffectInstance item, bool profile, long atUs)
        {
            if (item.Removed || item.ExpiresUs <= atUs) return false;
            if (item.Policy != StackPolicy.Strongest) return true;
            bool incumbent = profile ? item.ProfileActive : item.Active;
            for (int i = 0; i < _items.Count; i++)
            {
                var other = _items[i];
                if (other == item || other.Removed || other.ExpiresUs <= atUs || other.Policy != StackPolicy.Strongest ||
                    profile && !other.Permanent || !Matches(other, item.Scope, item.Definition, item.SourceId)) continue;
                if (other.Strength > item.Strength) return false;
                if (other.Strength != item.Strength || incumbent) continue;
                if ((profile ? other.ProfileActive : other.Active) || other.InstanceId < item.InstanceId) return false;
            }
            return true;
        }

        // 억제된 후보의 계산 오류도 등록 시점에 거부해야 승자 만료와 마지막 Tick이 막히지 않는다.
        private void ValidateSuppressed(StatusEffectInstance candidate, bool profile)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var winner = _items[i];
                if (winner.Policy != StackPolicy.Strongest || !(profile ? winner.ProfileSelected : winner.Selected) ||
                    !Matches(winner, candidate.Scope, candidate.Definition, candidate.SourceId)) continue;
                _owner.Stats.ValidateActivation(_modifiers, candidate.InstanceId, winner.InstanceId, profile);
                return;
            }
        }

        // 스탯 행동이 없는 승자도 다른 후보의 수치 기여를 억제할 수 있다.
        private static bool AffectsStats(StatusEffectInstance item) =>
            item.Policy == StackPolicy.Strongest || item.Definition.HasStat;

        // 통지·예약을 건드리지 않고 같은 시각의 만료를 한꺼번에 제외한다.
        private void ValidateExpirations()
        {
            long time = NowUs;
            while (true)
            {
                long next = long.MaxValue, last = 0;
                for (int i = 0; i < _items.Count; i++)
                {
                    var item = _items[i];
                    if (item.Removed || item.ExpiresUs <= time || item.Permanent || !AffectsStats(item)) continue;
                    next = Math.Min(next, item.ExpiresUs);
                    last = Math.Max(last, item.ExpiresUs);
                }
                if (next >= last) return; // 마지막 만료 뒤의 상시값은 Profile에서 검증한다.
                time = next;
                CombatStats.Totals totals = default;
                for (int i = 0; i < _items.Count; i++)
                {
                    var item = _items[i];
                    if (!Selected(item, false, time)) continue;
                    var actions = item.Definition.Actions;
                    for (int j = 0; j < actions.Count; j++)
                    {
                        var action = actions[j];
                        if (action.Kind == EffectActionKind.Stat)
                            totals.Add(new StatModifier(item, action));
                    }
                }
                totals.Evaluate(_owner.Stats.Input);
            }
        }

        // 같은 시각에 끝난 효과와 되살아난 후보를 모두 반영한 후 스탯을 한 번만 계산한다.
        internal bool Commit(bool permanent, out bool visible, bool inputChanged = false)
        {
            // 입력 변경이나 등록·교체 때만 억제 후보의 수치 항도 모은다.
            bool collectSuppressed = inputChanged || _items.Count > _changeStart;
            bool checkExpirations = inputChanged;
            _modifiers.Clear();
            CombatState state = 0;
            ControlRestriction restrictions = 0;
            long shield = 0;
            bool modifiersChanged = permanent;
            visible = false;
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                item.Selected = Selected(item, false, NowUs);
                item.ProfileSelected = permanent ? item.Permanent && Selected(item, true, NowUs) : item.ProfileActive;
                if ((i >= _changeStart || item.Removed) && AffectsStats(item)) checkExpirations = true;
                bool selectionChanged = item.Selected != item.Active || item.ProfileSelected != item.ProfileActive ||
                    item.ReplacedIndex >= 0 && (item.Selected || item.ProfileSelected);
                if (selectionChanged) visible = true;
                var actions = item.Definition.Actions;
                bool includeSuppressed = collectSuppressed && !item.Removed;
                if (!item.Selected && !item.ProfileSelected && !selectionChanged && !includeSuppressed) continue;
                if (item.Selected && item.Status != StatusType.None)
                    state |= (CombatState)(1 << ((int)item.Status - 1));
                for (int j = 0; j < actions.Count; j++)
                {
                    var action = actions[j];
                    if (action.Kind == EffectActionKind.Stat)
                    {
                        if (selectionChanged) modifiersChanged = true;
                        if (item.Selected || item.ProfileSelected || includeSuppressed)
                            _modifiers.Add(new StatModifier(item, action));
                        continue;
                    }
                    if (!item.Selected) continue;
                    switch (action.Kind)
                    {
                        case EffectActionKind.Restrict: restrictions |= action.Restrictions; break;
                        case EffectActionKind.Shield: if (!item.Active) shield = (long)action.Value; break;
                    }
                }
            }
            // 기존 기여가 그대로여도 새 억제 후보는 등록 전에 검증한다.
            int validateFrom = collectSuppressed && modifiersChanged ? 0 : _changeStart;
            for (int i = validateFrom; i < _items.Count; i++)
            {
                var candidate = _items[i];
                if (candidate.Removed || candidate.Policy != StackPolicy.Strongest) continue;
                if (!candidate.Selected) ValidateSuppressed(candidate, false);
                if (candidate.Permanent && !candidate.ProfileSelected) ValidateSuppressed(candidate, true);
            }
            if (checkExpirations && _items.Count > 1) ValidateExpirations();
            bool changed = modifiersChanged && _owner.Stats.ReplaceModifiers(_modifiers, permanent);
            if ((state & CombatState.Shield) == 0) _owner.Health.ClearShield();
            else if (shield > 0) _owner.Health.GrantShield(shield);
            State = state;
            Restrictions = restrictions;
            // 롤백 가능 구간이 끝난 뒤 교체본을 원래 위치에 놓아 동시 틱의 등록 순서도 유지한다.
            for (int i = _changeStart; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.Removed || item.ReplacedIndex < 0) continue;
                _items[i] = _items[item.ReplacedIndex];
                _items[item.ReplacedIndex] = item;
                item.ReplacedIndex = -1;
            }
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var item = _items[i];
                item.Active = item.Selected;
                item.ProfileActive = item.ProfileSelected;
                if (item.Removed || item.ExpiresUs <= NowUs)
                {
                    _actionCount -= item.Definition.Actions.Count;
                    _items.RemoveAt(i);
                }
                else if (item.PendingDueIndex >= 0)
                {
                    _due[item.PendingDueIndex] = item;
                    item.PendingDueIndex = -1;
                }
            }
            _changeStart = _items.Count;
            HasChanges = false;
            Schedule();
            return changed;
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
                    // 상시 효과의 다음 주기는 부활 시점에 다시 정한다.
                    if (_owner.Health.IsDead) break;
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
                        for (int j = 0; j < _due[i].Next.Length; j++)
                        {
                            if (life != _owner.Life) return;
                            // 앞선 행동의 콜백이 같은 효과의 아직 실행하지 않은 행동을 교체할 수 있다.
                            var item = _due[i];
                            if (item.Next[j] != time) continue;
                            // 같은 시각의 앞선 콜백이 사망·해제·부활을 일으켜도 예약은 소비한다.
                            Advance(item, j);
                            if (item.Removed || item.Life != life || _owner.Health.IsDead) continue;
                            var action = item.Definition.Actions[j];
                            if (action.Kind == EffectActionKind.Damage) _owner.ApplyHit(action.Attack, out _);
                            else _owner.Heal((long)action.Value);
                            // 콜백에서 미실행 행동이 앞쪽으로 이동할 수 있다. 소비한 예약은 이미 Advance됐다.
                            if (_due[i] != item) j = -1;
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
