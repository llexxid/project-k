using System;
using System.Collections.Generic;
using KingdomIdle.Balance;
using KingdomIdle.MageTower;
using Protocol.Message.Dto;
using Scripts.Core;
using UnityEngine;

namespace Scripts.Core.Manager
{
    public partial class StageManager
    {
        private Action<bool> _onHuntsSettled;
        private bool _pauseForHunt;
        private bool _huntSyncFailed, _dungeonRequestPending;
        private Action _retryDungeon;
        private const float WaitForHuntRelease = -1f;
        private float _retryDungeonAt;
        private long _dungeonGeneration;
        private bool _economyHuntFlushPending;

        /// <summary>전투를 멈추고 기존 처치·클리어 응답까지 기다린다. 실패하면 후속 거래를 실행하지 않는다.</summary>
        public bool FlushPendingHunts(Action<bool> onDone)
        {
            if (HuntSettlementBusy || _huntSyncFailed || onDone == null ||
                NetworkManager.Instance == null || !NetworkManager.Instance.IsGameDataReady) return false;
            PauseMainBattle(ref _pauseForHunt, true);
            _onHuntsSettled = onDone;
            if (EconomyBatchProgression.Available)
            {
                var network = NetworkManager.Instance;
                long generation = LocalProgression.AccountGeneration, networkGeneration = network.AccountGeneration;
                var token = _token;
                _economyHuntFlushPending = true;
                if (!EconomyBatchProgression.FlushBeforeWrite(ok =>
                {
                    if (this == null || generation != LocalProgression.AccountGeneration || NetworkManager.Instance != network ||
                        network.AccountGeneration != networkGeneration || !ReferenceEquals(_token, token) || _onHuntsSettled != onDone) return;
                    _economyHuntFlushPending = false;
                    if (ok) TrySendNextHunt();
                    else FinishHuntSettlement(false);
                }))
                {
                    _economyHuntFlushPending = false;
                    FinishHuntSettlement(false);
                }
                return true;
            }
            FlushMainWaveHunts(true);
            foreach (long stage in new List<long>(_huntBuffer.Keys)) FlushHuntBuffer(stage);
            TrySendNextHunt();
            return true;
        }

        private void FinishHuntSettlement(bool success)
        {
            var callback = _onHuntsSettled;
            _onHuntsSettled = null;
            PauseMainBattle(ref _pauseForHunt, false);
            callback?.Invoke(success);
        }

        private void FailHuntSettlement()
        {
            // 던전 요청은 정산 콜백에서 로딩 소유권을 확인한 뒤 대기를 해제한다.
            var loading = _stageLoading;
            _huntSyncFailed = true;
            FinishHuntSettlement(false);
            if (_currentState != eStageRunState.Transitioning && ReferenceEquals(_stageLoading, loading)) EndStageLoading();
            Time.timeScale = 0f;
        }

        private bool IsCurrentDungeonRequest => this != null && !NetworkManager.ContentStopped && _dungeonRequestPending &&
            _dungeonGeneration == LocalProgression.AccountGeneration;

        private bool HuntSettlementBusy => _huntsHeld || _onHuntsSettled != null;

        private void RetryDungeonRequest()
        {
            DungeonTicketRefresh.RequestIfDue();
            if (_retryDungeon == null || !IsCurrentDungeonRequest || Time.realtimeSinceStartup < _retryDungeonAt) return;
            if (_retryDungeonAt == WaitForHuntRelease && HuntSettlementBusy) return;
            var retry = _retryDungeon;
            _retryDungeon = null;
            retry();
        }

        private void WaitForDungeonRetry(Action retry, string message)
        {
            if (!IsCurrentDungeonRequest) return;
            Time.timeScale = 0;
            _retryDungeon = retry;
            _retryDungeonAt = Time.realtimeSinceStartup + 5f;
            Debug.LogWarning("[Dungeon] " + message);
            KingdomIdle.UGUI.UIManager.Instance?.ShowToast("서버의 던전 상태를 확인하고 있습니다.");
        }

        private void DungeonRequestFailed(string message, bool requiresReconnect = false)
        {
            EndStageLoading();
            _dungeonRequestPending = false;
            _retryDungeon = null;
            Debug.LogWarning("[Dungeon] " + message);
            if (_entryTransition != null) FailStageEntry("미완료 던전의 퇴장 결과를 확인하지 못했습니다.");
            else if (requiresReconnect) KingdomIdle.UGUI.UIManager.Instance?.Loading?.ShowError(message);
            else KingdomIdle.UGUI.UIManager.Instance?.ShowToast(message);
        }

        private bool BeginServerDungeon(eStage target)
        {
            if (_dungeonRequestPending || _mainStageRequestPending || !TryGetStageDefinition(target, out var definition) || !definition.Enabled ||
                definition.Type != eStageType.GoldDungeon || UserManager.Instance == null) return false;
            _dungeonRequestPending = true;
            BeginStageLoading("dungeon-enter");
            var loading = _stageLoading;
            var token = _token;
            bool Current() => IsCurrentDungeonRequest && OwnsStageLoading(loading, token);
            _dungeonGeneration = LocalProgression.AccountGeneration;
            var previousState = _currentState;
            bool pausedForEntry = false;
            void Reject(string message)
            {
                DungeonRequestFailed(message);
                _currentState = previousState;
                if (pausedForEntry) PauseMainBattle(ref _pauseForStage, false);
                if (previousState == eStageRunState.DefeatPending && string.IsNullOrEmpty(LocalProgression.State.ActiveDungeon))
                    ReturnToMainStage();
            }
            void StartAcceptedRun()
            {
                _saturatedTypes.Remove((long)target);
                _dungeonRequestPending = false;
                if (!TransitionStage(target)) FailStageEntry("던전 전장을 열지 못했습니다.");
            }
            void CheckEntry(bool mayEnter)
            {
                if (!Current()) return;
                UserManager.Instance.RefreshFromServer(ok =>
                {
                    if (!Current()) return;
                    if (!ok) { WaitForDungeonRetry(() => CheckEntry(mayEnter), "입장 상태 조회 실패"); return; }
                    var state = LocalProgression.State;
                    if (_mainStageSnapshot != null) _mainStageSnapshot.StageId = (eStage)state.MainStage;
                    if (!string.IsNullOrEmpty(state.ActiveDungeon))
                    {
                        if (state.ServerDungeonId == (long)target) StartAcceptedRun();
                        else Reject("다른 던전 전투가 남아 있습니다. 재접속해 주세요.");
                        return;
                    }
                    if (!mayEnter) { Reject("던전에 입장하지 못했습니다. 입장권과 입장 조건을 확인해 주세요."); return; }
                    NetworkManager.Instance.Call<OnEnterDungeonRequestDTO, OnEnterDungeonResponseDTO>(
                        new OnEnterDungeonRequestDTO { DungeonId = (long)target },
                        response =>
                        {
                            if (!Current()) return;
                            // Enter는 재전송하면 티켓을 다시 쓸 수 있다. 조회로 전투 ID와 티켓을 확정한다.
                            if (response.DungeonId != (long)target || string.IsNullOrWhiteSpace(response.BattleId))
                                Debug.LogWarning("[Dungeon] 입장 응답이 요청과 일치하지 않아 서버 상태를 조회합니다.");
                            CheckEntry(false);
                        },
                        error => CheckEntry(false));
                });
            }
            if (!FlushPendingHunts(ok =>
            {
                if (!Current()) return;
                if (!ok) { Reject("전투 보상 정산을 확인하지 못해 입장을 중단했습니다. 재접속해 주세요."); return; }
                _currentState = eStageRunState.Entering;
                pausedForEntry = !_pauseForStage;
                PauseMainBattle(ref _pauseForStage, true);
                CheckEntry(true);
            }))
            {
                Reject("전투 보상 정산을 확인한 뒤 입장할 수 있습니다. 재접속해 주세요.");
                return false;
            }
            return true;
        }

        private void CompleteServerDungeon(StageSession session)
        {
            if (_dungeonRequestPending) return;
            _dungeonRequestPending = true;
            BeginStageLoading("dungeon-complete");
            _dungeonGeneration = LocalProgression.AccountGeneration;
            string battleId = LocalProgression.State.ActiveDungeon;
            long dungeonId = (long)session.Definition.Id;
            var network = NetworkManager.Instance;
            long networkGeneration = network?.AccountGeneration ?? -1;
            var token = _token;
            bool completionAttempted = false;
            bool OwnsCompletion() => IsCurrentDungeonRequest && network != null && NetworkManager.Instance == network &&
                network.AccountGeneration == networkGeneration && ReferenceEquals(_token, token) &&
                ReferenceEquals(_currentSession, session) &&
                (LocalProgression.State.ActiveDungeon == battleId && LocalProgression.State.ServerDungeonId == dungeonId ||
                    completionAttempted && LocalProgression.State.ActiveDungeon == null);
            void RetryAfterEconomyConfirmation()
            {
                if (!OwnsCompletion()) return;
                if (EconomyBatchProgression.HasUnknownResult)
                {
                    _retryDungeon = RetryAfterEconomyConfirmation;
                    _retryDungeonAt = Time.realtimeSinceStartup + 5f;
                    return;
                }
                if (completionAttempted && LocalProgression.State.ActiveDungeon == null)
                {
                    BeginStageLoading("dungeon-complete");
                    Complete();
                    return;
                }
                _dungeonRequestPending = false;
                CompleteServerDungeon(session);
            }
            void SettlementFailed()
            {
                if (!OwnsCompletion()) return;
                if (!EconomyBatchProgression.HasUnknownResult)
                { DungeonRequestFailed("던전 처치 정산을 확인하지 못했습니다. 재접속해 주세요."); return; }
                EndStageLoading();
                _retryDungeon = RetryAfterEconomyConfirmation;
                _retryDungeonAt = Time.realtimeSinceStartup + 5f;
                KingdomIdle.UGUI.UIManager.Instance?.ShowToast("던전 정산 결과를 확인하지 못했습니다. 육성에서 결과 확인을 눌러 주세요.");
            }
            void Complete()
            {
                if (!OwnsCompletion()) return;
                if (EconomyBatchProgression.HasUnknownResult) { SettlementFailed(); return; }
                completionAttempted = true;
                network.Call<OnCompleteDungeonRequestDTO, OnCompleteDungeonResponseDTO>(
                    new OnCompleteDungeonRequestDTO { DungeonId = dungeonId, BattleId = battleId },
                    result =>
                    {
                        if (!OwnsCompletion()) return;
                        var loot = KingdomIdle.Rewards.LootNotifications.Capture();
                        bool saved = LocalProgression.Execute("server-dungeon-complete", s =>
                        {
                            if (!UserManager.ApplyDungeonState(s, result.DungeonState) || result.DungeonState.ActiveBattleId != null ||
                                result.Currency == null || result.TotalRunRewards == null) return false;
                            UserManager.ApplyCurrency(s, result.Currency);
                            UserManager.ApplyEquipment(s, result.Equipment);
                            UserManager.ApplyMageTower(s, result.MageTowerState);
                            s.LastDungeonGold = s.LastDungeonRuby = 0;
                            foreach (var reward in result.TotalRunRewards)
                            {
                                if (reward == null || reward.Amount < 0 || reward.Amount > long.MaxValue) return false;
                                if (reward.Kind != RewardKind.Currency || !reward.CurrencyType.HasValue) continue;
                                if (reward.CurrencyType.Value == Protocol.Message.Data.eCurrency.Gold) s.LastDungeonGold = checked(s.LastDungeonGold + (long)reward.Amount);
                                if (reward.CurrencyType.Value == Protocol.Message.Data.eCurrency.Ruby) s.LastDungeonRuby = checked(s.LastDungeonRuby + (long)reward.Amount);
                            }
                            s.LastClearedBattle = session.RunId;
                            return true;
                        });
                        if (!saved) { WaitForDungeonRetry(Complete, "클리어 결과 저장 실패"); return; }
                        KingdomIdle.Rewards.LootNotifications.PublishBattle(loot, result.GrantedRewards, "dungeon:" + battleId);
                        _dungeonRequestPending = false;
                        EquipmentManager.Instance?.RestoreEquipment();
                        MageTowerManager.Instance?.NotifyCommitted();
                        QuestManager.Instance?.RequestRefresh("dungeon-clear");
                        OnStageCleared?.Invoke(session.Definition);
                        EnterResultPending();
                    },
                    error => { if (OwnsCompletion()) HandleDungeonSettlementError(error, Complete); });
            }
            if (HuntSettlementBusy)
            {
                PauseMainBattle(ref _pauseForStage, true);
                var loading = _stageLoading;
                _retryDungeon = () =>
                {
                    if (!OwnsCompletion() || !OwnsStageLoading(loading, token)) return;
                    _dungeonRequestPending = false;
                    CompleteServerDungeon(session);
                };
                _retryDungeonAt = WaitForHuntRelease;
                return;
            }
            if (!FlushPendingHunts(ok =>
            {
                if (!OwnsCompletion()) return;
                PauseMainBattle(ref _pauseForStage, true);
                if (ok) Complete();
                else SettlementFailed();
            }))
            {
                Time.timeScale = 0;
                SettlementFailed();
            }
        }

        private void ExitServerDungeon(Action onExited)
        {
            if (_dungeonRequestPending) return;
            _dungeonRequestPending = true;
            BeginStageLoading("dungeon-exit");
            var loading = _stageLoading;
            var token = _token;
            bool Current() => IsCurrentDungeonRequest && OwnsStageLoading(loading, token) && _entryTransition?.IsCurrent != false;
            // 첫 전장이 시작되기 전에는 취소 정리를 맡을 전장 전환 작업이 아직 없다.
            _entryTransition?.Token.Register(() =>
            {
                if (this != null && _dungeonRequestPending && ReferenceEquals(_stageLoading, loading) && ReferenceEquals(_token, token))
                    LeaveStageScene();
            });
            _dungeonGeneration = LocalProgression.AccountGeneration;
            string battleId = LocalProgression.State.ActiveDungeon;
            var reason = _currentState == eStageRunState.DefeatPending ? DungeonExitReason.Failed : DungeonExitReason.Abandoned;
            void Exit()
            {
                if (!Current()) return;
                NetworkManager.Instance.Call<OnExitDungeonRequestDTO, OnExitDungeonResponseDTO>(
                    new OnExitDungeonRequestDTO { BattleId = battleId, Reason = reason },
                    result =>
                    {
                        if (!Current()) return;
                        bool saved = LocalProgression.Execute("server-dungeon-exit", s =>
                            UserManager.ApplyDungeonState(s, result.DungeonState) && result.DungeonState.ActiveBattleId == null);
                        if (!saved) { WaitForDungeonRetry(Exit, "퇴장 결과 저장 실패"); return; }
                        _dungeonRequestPending = false;
                        onExited();
                    },
                    error => { if (Current()) HandleDungeonSettlementError(error, Exit); });
            }
            if (!FlushPendingHunts(ok =>
            {
                if (!Current()) return;
                PauseMainBattle(ref _pauseForStage, true);
                if (ok) Exit();
                else DungeonRequestFailed("던전 보상 정산을 확인하지 못했습니다. 재접속해 주세요.");
            })) DungeonRequestFailed("던전 보상 정산을 확인하지 못했습니다. 재접속해 주세요.");
        }

        private void HandleDungeonSettlementError(PlayFab.PlayFabError error, Action retry)
        {
            if (!IsCurrentDungeonRequest) return;
            int code = NetworkManager.TryGetBusinessError(error, out var business) ? (int)business.ErrorCode : 0;
            string kind = NetworkManager.GetFailureKind(error);
            // Complete/Exit는 같은 마지막 BattleId에 대해 멱등이다. 다음 입장 전까지만 재시도한다.
            if ((code == 0 && (string.IsNullOrEmpty(kind) || kind == "Timeout" || kind == "Transport")) ||
                code == 20 || code == 1014 || code == 1017)
                WaitForDungeonRetry(retry, error?.ErrorMessage);
            else
            {
                Time.timeScale = 0;
                if (business != null) DungeonRequestFailed($"던전 정산이 거절되었습니다. (오류 {code})", requiresReconnect: true);
                else DungeonRequestFailed("던전 정산을 확인하지 못했습니다. 재접속해 주세요. (" + code + ")");
            }
        }
    }
}
