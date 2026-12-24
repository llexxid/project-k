using Core.Stage;
using Core.Stage.Action;
using Cysharp.Threading.Tasks;
using KingdomIdle.Balance;
using Protocol.Message.Dto;
using Scripts.Core.Utils;
using UnityEngine;
using ClearAction = Protocol.Message.Data.eStageClearAction;

namespace Scripts.Core.Manager
{
    public partial class StageManager
    {
        private const int MaxPendingMainCompletions = 3;
        private const float RepeatFadeOutSeconds = .3f;
        private const float RepeatFadeInSeconds = .2f;

        private StageSession _mainBatchClear;
        private ClearAction _mainBatchAction;
        private bool _mainBatchClearAccepted, _mainBatchAdvanceStarted, _mainBatchShowResult, _mainBatchRollback;
        private float _mainBatchPresentAfter;
        private bool _repeatSetEnded, _repeatFadeActive;
        private bool _pauseForRepeat, _pauseForOffline, _pauseForRaid, _pauseForRealm;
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
            Time.timeScale = 0f;
        }

        internal bool CanPauseForRealm => CurrentDefinition?.Type == eStageType.Main && CurrentRunState == eStageRunState.Running &&
            !_mainStageRequestPending && !_dungeonRequestPending && !_repeatFadeActive && !_repeatSetEnded &&
            !_mainBatchRollback && !_mainBatchAdvanceStarted && !_pauseForRealm && !_pauseForRaid && !_pauseForOffline && !_pauseForRepeat && Time.timeScale > 0 &&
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
                StartRepeatFade(session);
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
                UnlocksMainContent(definition) || RubyProgression.WaitingForWave ||
                EconomyBatchProgression.PendingMainCompletions >= MaxPendingMainCompletions))
                return;

            _mainBatchAdvanceStarted = false;
            if (chainOrdinary)
            {
                SetCurrentStage(next);
                StartPreparedStage(nextDefinition, speculative: !_mainBatchClearAccepted);
                if (definition.Encounter.EnvironmentPoolId != nextDefinition.Encounter.EnvironmentPoolId &&
                    _currentSession?.Definition.Id == next)
                    RefreshWaveField(nextDefinition);
            }
            else if (!TransitionStage(next, _mainBatchPresentAfter))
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

        // 특수 배경만 교체할 때는 전투의 선행 진행과 정산 콜백을 끊지 않는다.
        private void RefreshWaveField(StageDefinition target)
        {
            var background = FindFirstObjectByType<StageBackgroundController>();
            if (background == null) return;
            var token = _token;
            // 로드가 늦더라도 다음 일반 웨이브가 같은 배경을 쓰면 복원을 마친다.
            bool Current() => this != null && _token == token && !_mainBatchRollback &&
                _currentSession?.UsesMainWaveBatch == true &&
                _currentSession.Definition.ResourceGroupId == target.ResourceGroupId &&
                _currentSession.Definition.Encounter.EnvironmentPoolId == target.Encounter.EnvironmentPoolId &&
                _currentSession.Definition.Encounter.FixedPresetId == target.Encounter.FixedPresetId;
            background.ApplyAsync(target, _stageDatabaseSO, Current).Forget(error =>
            {
                if (Current()) Debug.LogWarning($"[Stage] 이전 배경을 유지합니다. {error.Message}");
            });
        }

        private static bool UnlocksMainContent(StageDefinition definition)
        {
            var reward = definition.Encounter.FirstClear;
            return (long)definition.Id > LocalProgression.State.HighestMainClear && reward.Defined &&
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

        private void StartRepeatFade(StageSession session)
        {
            var token = _token;
            long generation = LocalProgression.AccountGeneration;
            var network = NetworkManager.Instance;
            long networkGeneration = network?.AccountGeneration ?? -1;
            bool IsCurrent() => this != null && !NetworkManager.ContentStopped && ReferenceEquals(_token, token) && _currentSession == session &&
                generation == LocalProgression.AccountGeneration && !_mainBatchRollback &&
                ReferenceEquals(NetworkManager.Instance, network) &&
                (network == null || network.AccountGeneration == networkGeneration);

            _repeatFadeActive = true;
            void RebuildSet()
            {
                if (!IsCurrent()) return;
                PauseMainBattle(ref _pauseForRepeat, true);
                RestorePartyFormation();
                if (session.RestartHunt(StageActionSequenceFactory.Create(session, _locationSO)))
                    session.Tick(0f, 0f);
            }
            void ResumeBattle()
            {
                if (!IsCurrent() || !_repeatFadeActive) return;
                EndRepeatFade();
                _currentState = eStageRunState.Running;
                OnWaveChanged?.Invoke(_currentStageNumber, _currentWaveNumber, false);
                RubyProgression.OnWaveCleared(session.Definition);
            }
            var fade = CameraFade.Instance;
            if (fade != null) fade.FadeOutIn(RepeatFadeOutSeconds, RepeatFadeInSeconds, RebuildSet, ResumeBattle);
            else { RebuildSet(); ResumeBattle(); }
        }

        private void EndRepeatFade()
        {
            PauseMainBattle(ref _pauseForRepeat, false);
            _repeatFadeActive = false;
            _repeatSetEnded = false;
        }

        internal void PauseMainBattleForOfflineClaim(bool paused) => PauseMainBattle(ref _pauseForOffline, paused);

        private void PauseMainBattle(ref bool owner, bool paused)
        {
            if (owner == paused) return;
            bool wasPaused = _pauseForRepeat || _pauseForOffline || _pauseForRaid || _pauseForRealm;
            owner = paused;
            bool isPaused = _pauseForRepeat || _pauseForOffline || _pauseForRaid || _pauseForRealm;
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
