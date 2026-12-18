using System;
using System.Collections.Generic;
using System.Linq;
using Protocol.Message.Dto;
using Scripts.Core;
using UnityEngine;
using StageClearAction = Protocol.Message.Data.eStageClearAction;
using WireStage = Protocol.Message.Data.eStage;

namespace KingdomIdle.Balance
{
    public static partial class EconomyBatchProgression
    {
        public static bool SupportsMainWaveBatch => Available && LocalProgression.State.Economy.Server.SupportsMainWaveBatch;
        public static int PendingMainCompletions => CurrentSession
            ? LocalProgression.State.Economy.MainCommands.Count(IsMainCompletion) : 0;
        public static event Action<eStage, EconomyCommandResultDTO> MainCompletionSettled;
        public static event Action MainProgressReset;

        private static bool IsMainCompletion(EconomyCommandDTO command) => command.Kind == EconomyCommandKind.CompleteMainWave;

        private static long MainOrdinal(EconomyLocalState economy) =>
            economy.MainCommands.LastOrDefault(c => c.EndKillOrdinal.HasValue)?.EndKillOrdinal ??
            economy.Server.AcceptedMainKillOrdinal;

        private static bool SameMainRecord(EconomyCommandDTO a, EconomyCommandDTO b) =>
            a.Kind == b.Kind && a.Stage == b.Stage && a.EndKillOrdinal == b.EndKillOrdinal;

        // This list is written in the same account transaction as LastKillSequence. A frozen journal request
        // refers to whole records, so making another kill never modifies a scheduled record or its payload.
        internal static bool RecordMainCombat(ProgressionState state, StageSession session, eMonsterType monster,
            StageClearAction? completion)
        {
            var economy = state.Economy;
            var stage = (WireStage)session.Definition.Id;
            var commands = economy.MainCommands;
            var run = state.MainBattle;
            var priorCompletion = commands.LastOrDefault(IsMainCompletion);
            if (!economy.Server.SupportsMainWaveBatch || run == null) return false;
            if (priorCompletion == null)
            {
                if (run.Stage != (long)stage) return false;
            }
            else
            {
                Core.Stage.MainStageRule.GetNextWave((eStage)priorCompletion.Stage, out var next);
                if (priorCompletion.NextAction != StageClearAction.Advance || next != session.Definition.Id) return false;
            }

            string runId = run.Stage == (long)stage ? run.RunId : null;
            long epoch = economy.Server.RewardEpoch;
            var latest = commands.LastOrDefault(x => x.Stage == stage && x.EndKillOrdinal.HasValue);
            var counts = session.IsRepeatHunt ? null : latest != null ? EconomyCopies.Counts(latest.TotalKills)
                : runId != null ? new Dictionary<ulong, int>(run.AcceptedKills) : new Dictionary<ulong, int>();
            ulong type = (ulong)monster;
            if (session.IsRepeatHunt || session.GetKillCount(monster) > counts.GetValueOrDefault(type))
            {
                long ordinal = checked(MainOrdinal(economy) + 1);
                var tail = commands.LastOrDefault();
                var journal = _journal?.Data;
                bool extend = latest != null && ReferenceEquals(tail, latest) && latest.RewardEpoch == epoch &&
                    (latest.KillDeltas?.Sum(x => x.Count) ?? CountUnacceptedMainKills(economy, latest)) < MaxBatchKills &&
                    (journal == null || !journal.InFlightInputs.Concat(journal.Inputs).Any(x => SameMainRecord(x.Command, latest)));
                if (!extend)
                {
                    tail = new EconomyCommandDTO
                    {
                        Kind = EconomyCommandKind.Hunt, Stage = stage, MainRunId = runId, RewardEpoch = epoch
                    };
                    commands.Add(tail);
                }
                if (session.IsRepeatHunt) counts = EconomyCopies.Counts(tail.KillDeltas);
                counts[type] = counts.GetValueOrDefault(type) + 1;
                if (session.IsRepeatHunt) tail.KillDeltas = EconomyCopies.Kills(counts);
                else tail.TotalKills = EconomyCopies.Kills(counts);
                tail.EndKillOrdinal = ordinal;
                tail.LastKillUtcMs = Math.Max(latest?.LastKillUtcMs ?? 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }
            if (completion.HasValue)
            {
                if (session.IsRepeatHunt) return false;
                commands.Add(new EconomyCommandDTO
                {
                    Kind = EconomyCommandKind.CompleteMainWave, Stage = stage, MainRunId = runId, NextAction = completion
                });
            }
            return true;
        }

        internal static bool HasPendingMainCombat(ProgressionState state) => state.Economy.MainCommands.Count != 0;

        internal static void RecordMainOfflineSample(ProgressionState state, StageSession session, double seconds) =>
            state.Economy.MainOfflineSamples.Add(new MainOfflineSample
            {
                Stage = (long)session.Definition.Id, EndKillOrdinal = MainOrdinal(state.Economy),
                Seconds = seconds, Kills = session.TotalKillCount, Repeat = session.IsRepeatHunt
            });

        private static int CountUnacceptedMainKills(EconomyLocalState economy, EconomyCommandDTO command)
        {
            int index = economy.MainCommands.IndexOf(command);
            long start = economy.Server.AcceptedMainKillOrdinal;
            while (--index >= 0)
                if (economy.MainCommands[index].EndKillOrdinal is long prior) { start = prior; break; }
            return checked((int)(command.EndKillOrdinal.Value - start));
        }

        private static IEnumerable<EconomyCommandDTO> RemainingMainCommands(ProgressionState state)
        {
            var journal = _journal?.Data;
            foreach (var command in state.Economy.MainCommands)
                if (journal == null || !journal.InFlightInputs.Concat(journal.Inputs).Any(x => SameMainRecord(x.Command, command)))
                    yield return command;
        }

        // Bind only the request copy. Earlier requests and their journal inputs stay byte-for-byte replayable.
        private static bool BindMainCommand(EconomyCommandDTO command, ref long stage, ref string run)
        {
            if ((long)command.Stage != stage || stage == 0) return false;
            if (command.MainRunId != null && command.MainRunId != run) return false;
            command.MainRunId = run;
            if (IsMainCompletion(command))
            {
                var transition = Core.Stage.MainStageRule.GetNextWave((eStage)stage, out var next);
                stage = command.NextAction == StageClearAction.Advance &&
                    transition == Scripts.Core.Manager.eStageResult.WaveChanged ? (long)next : 0;
                run = null;
            }
            return true;
        }

        private static bool RejectsMainCombat(OnEconomyBatchRequestDTO request, EconomyBatchReceiptDTO receipt) =>
            request != null && receipt.Results.Any(r => r.Status == EconomyCommandStatus.Rejected &&
                r.ErrorCode != Protocol.Message.Data.eErrorCode.EconomyRevisionMismatch &&
                EconomyBatchProtocol.IsMainCommand(request.Commands[r.Index]));

        private static void ApplyMainReceipt(ProgressionState state, OnEconomyBatchRequestDTO request, EconomyBatchReceiptDTO receipt,
            bool reset)
        {
            var economy = state.Economy;
            var completions = new HashSet<long>();
            foreach (var result in receipt.Results)
            {
                var command = request.Commands[result.Index];
                if (!EconomyBatchProtocol.IsMainCommand(command) || result.Status != EconomyCommandStatus.Applied) continue;
                economy.MainCommands.RemoveAll(x => SameMainRecord(x, command));
                if (IsMainCompletion(command))
                {
                    completions.Add((long)command.Stage);
                    state.MainClears.Add((long)command.Stage);
                }
            }
            long accepted = economy.Server.AcceptedMainKillOrdinal;
            economy.MainOfflineSamples.RemoveAll(sample =>
            {
                bool confirmed = sample.Repeat ? sample.EndKillOrdinal <= accepted : completions.Contains(sample.Stage);
                if (confirmed && (state.Realm != null || sample.Stage >= state.OfflineStage))
                {
                    var history = economy.OfflineSampleHistory;
                    if (sample.Stage != state.OfflineStage || history.Count != 0 && history[0].Stage != sample.Stage)
                        history.Clear();
                    history.Add(sample);
                    double seconds = history.Sum(item => item.Seconds);
                    int expired = 0;
                    while (expired < history.Count - 1 && seconds - history[expired].Seconds >= 300)
                        seconds -= history[expired++].Seconds;
                    history.RemoveRange(0, expired);
                    state.OfflineStage = sample.Stage;
                    state.OfflineKpm = Math.Min(seconds < 300 ? 15m : 30m, (decimal)(history.Sum(item => (long)item.Kills) * 60d / seconds));
                    state.OfflineRubyGold = state.RubyGoldLevel; state.OfflineRubyExp = state.RubyExpLevel;
                }
                return confirmed || reset;
            });
            if (reset)
            {
                economy.MainCommands.Clear();
                foreach (var cutoff in economy.Cutoffs)
                    if (cutoff.EndKillOrdinal > accepted) cutoff.EndKillOrdinal = accepted;
            }
            else if (state.MainBattle != null)
                foreach (var pending in economy.MainCommands)
                    if ((long)pending.Stage == state.MainBattle.Stage) pending.MainRunId = state.MainBattle.RunId;
        }

        private static void PublishMainReceipt(OnEconomyBatchRequestDTO request, EconomyBatchReceiptDTO receipt, bool reset)
        {
            foreach (var result in receipt.Results)
                if (result.Kind == EconomyCommandKind.CompleteMainWave && result.Status == EconomyCommandStatus.Applied &&
                    MainCompletionSettled != null)
                    foreach (Action<eStage, EconomyCommandResultDTO> observer in MainCompletionSettled.GetInvocationList())
                        try { observer((eStage)request.Commands[result.Index].Stage, result); }
                        catch (Exception error) { Debug.LogException(error); }
            if (reset && MainProgressReset != null)
                foreach (Action observer in MainProgressReset.GetInvocationList())
                    try { observer(); } catch (Exception error) { Debug.LogException(error); }
        }
    }
}
