using Core.Stage;
using Cysharp.Threading.Tasks;
using KingdomIdle.Balance;
using Protocol.Message.Dto;
using UnityEngine;
using ClearAction = Protocol.Message.Data.eStageClearAction;

namespace Scripts.Core.Manager
{
    public partial class StageManager
    {
        private const int MaxPendingMainCompletions = 3;

        private StageSession _mainBatchClear;
        private ClearAction _mainBatchAction;
        private bool _mainBatchClearAccepted, _mainBatchAdvanceStarted, _mainBatchShowResult, _mainBatchRollback;
        private float _mainBatchPresentAfter;
        private bool _repeatSetEnded;
        private bool _pauseForOffline, _pauseForBossIntro, _pauseForReincarnation, _pauseForRealm, _pauseForRaid;
        private bool MainBattlePaused => _pauseForOffline || _pauseForStage || _pauseForBossIntro || _pauseForHunt ||
            _pauseForReincarnation || _pauseForRealm || _pauseForRaid;
        private float _beforeMainPause;
        private eStage? _bossAfterRepeat;
        internal bool IsMainWaveBatchActive => _currentSession?.UsesMainWaveBatch == true;

        private ClearAction? GetBatchedClearAction(StageSession session)
        {
            if (!session.UsesMainWaveBatch || session.IsRepeatHunt || !session.IsCleared) return null;
            MainStageRule.GetNextWave(session.Definition.Id, out var next);
            return !_bossAutoChallenge && StageParser.IsBossWave(next) ? ClearAction.Repeat : ClearAction.Advance;
        }

        private void BeginBatchedMainTransition(StageSession session, bool showResult)
        {
            if (_huntSyncFailed) return;
            if (session.IsRepeatHunt)
            {
                _repeatSetEnded = true;
                return;
            }
            if (_mainBatchClear != session)
            {
                StopMainSettlement("메인 웨이브 완료 기록을 확인하지 못했습니다. 재접속해 주세요.");
                return;
            }
            _mainBatchShowResult = showResult;
            _mainBatchPresentAfter = Time.realtimeSinceStartup + MainWaveClearHoldSeconds;
            _mainBatchAdvanceStarted = true;
        }

        private void OnBatchedMainCompletionSettled(eStage stage, EconomyCommandResultDTO result)
        {
            if (this == null || _currentSession?.UsesMainWaveBatch != true || result.Status != EconomyCommandStatus.Applied)
                return;
            if (_mainBatchClear?.Definition.Id == stage) _mainBatchClearAccepted = true;
            if (!TryGetStageDefinition(stage, out var definition)) return;

            UpdateMaxClearedStage(definition);
            _saturatedTypes.Remove((long)stage);
            OnStageCleared?.Invoke(definition);
            RubyProgression.OnWaveCleared(definition);
        }

        private void OnBatchedMainProgressReset()
        {
            if (this == null || _currentSession?.UsesMainWaveBatch != true) return;
            _mainBatchRollback = true;
            PauseMainBattle(ref _pauseForStage, true);
        }

        internal bool CanPauseForRealm => CurrentDefinition?.Type == eStageType.Main && CurrentRunState == eStageRunState.Running &&
            !_mainStageRequestPending && !_dungeonRequestPending && !_repeatSetEnded &&
            !_mainBatchRollback && !_mainBatchAdvanceStarted && !BattleHeld && Time.timeScale > 0 &&
            GameManager.Instance?.OfflineReward?.IsBusy != true;

        internal bool RaidPaused => _pauseForRaid;
        internal void PauseForRaid(bool paused) => PauseMainBattle(ref _pauseForRaid, paused);
        internal void PauseForRealm(bool paused) => PauseMainBattle(ref _pauseForRealm, paused);

        private void PumpMainWaveBatch()
        {
            var session = _currentSession;
            if (session?.UsesMainWaveBatch != true || _onHuntsSettled != null || _mainStageRequestPending ||
                _dungeonRequestPending || _pauseForRaid || RealmProgression.IsBusy || RubyProgression.IsBusy || GameManager.Instance?.Reincarnation?.IsBusy == true ||
                GameManager.Instance?.OfflineReward?.IsBusy == true)
                return;

            if (_mainBatchRollback)
            {
                // 진행 중인 페이드가 로딩 소유권을 반납한 뒤 확정 위치로 복귀한다.
                if (_currentState == eStageRunState.Transitioning || session.AwaitingReveal && _stageLoading != null) return;
                _mainBatchRollback = false;
                _defeatPopupActive = false;
                OnDefeatPopupHide?.Invoke();
                if (!TransitionStage((eStage)LocalProgression.State.MainStage))
                    StopMainSettlement("확정된 메인 위치를 열지 못했습니다. 재접속해 주세요.");
                return;
            }
            if (_huntSyncFailed) return;
            if (_repeatSetEnded)
            {
                _repeatSetEnded = false;
                if (_bossAfterRepeat is eStage boss && _bossAutoChallenge && boss == CycleFrontierStage)
                {
                    if (!RequestMainStageChange(boss, false, repeatBossEntry: true)) _repeatSetEnded = true;
                    return;
                }
                PresentStage(session.Definition, session).Forget();
                return;
            }
            if (!_mainBatchAdvanceStarted || Time.realtimeSinceStartup < _mainBatchPresentAfter) return;

            var definition = session.Definition;
            MainStageRule.GetNextWave(definition.Id, out var next);
            if (_mainBatchClearAccepted)
            {
                if (_mainBatchShowResult)
                {
                    _mainBatchAdvanceStarted = false;
                    EnterResultPending();
                    return;
                }
                next = (eStage)LocalProgression.State.MainStage;
            }
            if (!TryGetStageDefinition(next, out var nextDefinition) || !nextDefinition.Enabled)
            {
                if (_mainBatchClearAccepted) StopMainSettlement("확정된 메인 위치를 열지 못했습니다. 재접속해 주세요.");
                return;
            }
            bool chainOrdinary = CanChainMainWaves(definition, nextDefinition);
            if (!_mainBatchClearAccepted && (_mainBatchAction == ClearAction.Repeat || !chainOrdinary ||
                UnlocksMainContent(definition, nextDefinition, LocalProgression.State) || RubyProgression.WaitingForWave ||
                EconomyBatchProgression.PendingMainCompletions >= MaxPendingMainCompletions))
                return;

            _mainBatchAdvanceStarted = false;
            if (chainOrdinary)
                PresentStage(nextDefinition, session).Forget();
            else if (!TransitionStage(next))
                StopMainSettlement("확정된 메인 위치를 열지 못했습니다. 재접속해 주세요.");
        }

        internal static bool CanChainMainWaves(StageDefinition current, StageDefinition next)
        {
            if (current.Type != eStageType.Main || next.Type != eStageType.Main ||
                StageParser.IsBossWave(current.Id) || StageParser.IsBossWave(next.Id) ||
                current.ResourceGroupId != next.ResourceGroupId) return false;
            return current.Encounter.EnvironmentPoolId == next.Encounter.EnvironmentPoolId ||
                !string.IsNullOrEmpty(current.Encounter.FixedPresetId) || !string.IsNullOrEmpty(next.Encounter.FixedPresetId);
        }

        internal static bool UnlocksMainContent(StageDefinition definition, StageDefinition next, ProgressionState state)
        {
            // 회차 해금은 영구 최초 클리어와 별개다. 자동 편성 전에 서버가 진입을 확정해야 한다.
            if (RealmProgression.MilestoneAt((long)next.Id) > RealmProgression.Milestone(state)) return true;
            var reward = definition.Encounter.FirstClear;
            return (long)definition.Id > state.HighestMainClear && reward.Defined &&
                (!string.IsNullOrEmpty(reward.Unlocks) || reward.UnlockSkillId >= 0);
        }

        private void QueueRepeatBossAfterSet(bool enabled)
        {
            if (!enabled) { _bossAfterRepeat = null; return; }
            var session = _currentSession;
            if (session == null || (!session.IsRepeatHunt && (_mainBatchClear != session || _mainBatchAction != ClearAction.Repeat)))
                return;
            if (MainStageRule.GetNextWave(session.Definition.Id, out var boss) == eStageResult.BossWaveEntered)
                _bossAfterRepeat = boss;
        }

        internal void PauseMainBattleForOfflineClaim(bool paused) => PauseMainBattle(ref _pauseForOffline, paused);
        internal void PauseMainBattleForReincarnation(bool paused) => PauseMainBattle(ref _pauseForReincarnation, paused);
        private void PauseMainBattleForBossIntro(bool paused) => PauseMainBattle(ref _pauseForBossIntro, paused);

        private void PauseMainBattle(ref bool owner, bool paused)
        {
            if (owner == paused) return;
            bool wasPaused = MainBattlePaused;
            owner = paused;
            bool isPaused = MainBattlePaused;
            if (!wasPaused && isPaused)
            {
                _beforeMainPause = Time.timeScale;
                Time.timeScale = 0f;
            }
            else if (!NetworkManager.ContentStopped && wasPaused && !isPaused && !_mainBatchRollback && !_huntSyncFailed && Time.timeScale == 0f)
                Time.timeScale = _beforeMainPause;
        }
    }
}
