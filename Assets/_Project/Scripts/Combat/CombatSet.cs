using Scripts.Core;
using Scripts.Core.Manager;

namespace KingdomIdle.Combat
{
    /// <summary>반복 사냥은 같은 세션과 회차를 유지하므로 공격이 시작된 세트까지 구분한다.</summary>
    internal readonly struct CombatSet
    {
        private readonly StageSession _session;
        private readonly long _generation;

        private CombatSet(StageSession session)
        {
            _session = session;
            _generation = session?.SetGeneration ?? -1;
        }

        public static CombatSet Capture()
        {
            var manager = StageManager.Instance;
            if (manager == null) return new CombatSet(null);
            // 전장 전환 중에는 세션이 아직 없어도 매니저가 있으므로 격리 검사와 구분한다.
            var session = manager.CurrentSession;
            return session == null ? default : new CombatSet(session);
        }

        public bool IsCurrent
        {
            get
            {
                if (NetworkManager.ContentStopped) return false;
                var manager = StageManager.Instance;
                if (_session == null) return _generation == -1 && manager == null;
                if (manager == null || _session != manager.CurrentSession) return false;
                return _session.IsRunning && !_session.HasPendingResult && _session.SetGeneration == _generation;
            }
        }
    }
}
