using System;
using System.Collections.Generic;

namespace KingdomIdle.Combat
{
    public sealed partial class StatusEffectController
    {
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

        internal void Notify() => Changed?.Invoke();

        private void CheckLifetime(bool permanent)
        {
            if (_owner.Changing && !permanent)
                throw new InvalidOperationException("상시 변경을 마친 뒤 일시 효과를 변경해야 합니다.");
        }

        public StatusEffectInstance Find(StatusType type)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (!item.Removed && item.Active && item.Status == type) return item;
            }
            return null;
        }

        public bool Remove(long instanceId)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.InstanceId != instanceId || item.Removed) continue;
                CheckLifetime(item.Permanent);
                if (!_owner.Changing) BeginChange();
                item.Removed = true;
                Flush(item.Permanent);
                return true;
            }
            // 만료 기여가 이미 빠졌어도 같은 시각의 후속 행동은 명시 해제로 취소할 수 있다.
            for (int i = 0; i < _due.Count; i++)
                if (_due[i].InstanceId == instanceId && !_due[i].Removed)
                {
                    CheckLifetime(_due[i].Permanent);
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

        private void Flush(bool permanent, bool removedPermanent = false)
        {
            if (_owner.Changing) { HasChanges = true; return; }
            long maximum = _owner.Stats.Final.MaxHP;
            bool changed;
            try { changed = Commit(permanent || removedPermanent); }
            catch { Rollback(); throw; }
            if (VisibleChanges) _owner.EffectsCommitted(maximum, changed, permanent);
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
            for (int i = 0; i < _items.Count; i++) _items[i].Active = _items[i].ProfileActive = false;
            _items.Clear();
            _actionCount = 0;
            State = CombatState.None;
            Restrictions = ControlRestriction.None;
            _next = long.MaxValue;
            HasChanges = false;
            NowUs = _tickEnd;
            return any;
        }

        internal bool ClearTemporary(out bool changed, long? reviveAt = null)
        {
            // 이전 세트의 밀린 행동은 새 생명에서 실행하지 않는다.
            if (reviveAt.HasValue) NowUs = Math.Max(Math.Max(NowUs, _tickEnd), reviveAt.Value);
            for (int i = 0; i < _due.Count; i++)
                if (!_due[i].Permanent) _due[i].Removed = true;
            bool any = false;
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (!item.Permanent) { item.Removed = true; any = true; continue; }
                if (!reviveAt.HasValue) continue;
                item.Life = _owner.Life;
                if (item.Next == null) continue;
                for (int j = 0; j < item.Next.Length; j++)
                {
                    long interval = item.Definition.Actions[j].IntervalUs;
                    if (interval > 0) item.Next[j] = interval > long.MaxValue - NowUs ? long.MaxValue : NowUs + interval;
                }
            }
            changed = any && Commit(false, clearing: true);
            if (!any && reviveAt.HasValue) Schedule();
            return any;
        }
    }
}
