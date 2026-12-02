using System;
using System.Collections.Generic;
using System.Linq;
using Protocol.Message.Dto;

namespace KingdomIdle.Balance
{
    [Serializable]
    public sealed class EconomyLocalState
    {
        public EconomyBatchStateDTO Server;
        public EconomyDungeonBattleDTO Dungeon;
        public string LastAppliedRequestId;
        public List<EconomyCommandDTO> Hunts = new();
        public List<EconomyCommandDTO> MainCommands = new();
        public List<MainOfflineSample> MainOfflineSamples = new();
        public List<MainOfflineSample> OfflineSampleHistory = new();
        public List<EconomyRewardEpochCutoffDTO> Cutoffs = new();

        public EconomyLocalState Copy() => new()
        {
            Server = EconomyCopies.Copy(Server), Dungeon = EconomyCopies.Copy(Dungeon),
            LastAppliedRequestId = LastAppliedRequestId,
            Hunts = Hunts.Select(EconomyCopies.Copy).ToList(), MainCommands = MainCommands.Select(EconomyCopies.Copy).ToList(),
            MainOfflineSamples = new(MainOfflineSamples), OfflineSampleHistory = new(OfflineSampleHistory),
            Cutoffs = Cutoffs.Select(EconomyCopies.Copy).ToList()
        };
    }

    [Serializable]
    public struct MainOfflineSample
    {
        public long Stage, EndKillOrdinal;
        public double Seconds;
        public int Kills;
        public bool Repeat;
    }

    internal static class EconomyCopies
    {
        internal static List<HuntResult> Kills(IEnumerable<HuntResult> value) => value?.OrderBy(x => (ulong)x.MonsterType).ToList();
        internal static EconomyCommandDTO Copy(EconomyCommandDTO x) => x == null ? null : new()
        {
            Kind = x.Kind, Mode = x.Mode, ExpectedLevel = x.ExpectedLevel, CountLimit = x.CountLimit, SpendLimit = x.SpendLimit,
            Stage = x.Stage, MainRunId = x.MainRunId, BattleId = x.BattleId, RewardEpoch = x.RewardEpoch, TotalKills = Kills(x.TotalKills),
            KillDeltas = Kills(x.KillDeltas), EndKillOrdinal = x.EndKillOrdinal, NextAction = x.NextAction, LastKillUtcMs = x.LastKillUtcMs,
            SkillId = x.SkillId, EquipmentInstanceId = x.EquipmentInstanceId,
            QuestClaim = x.QuestClaim == null ? null : new()
            {
                Category = x.QuestClaim.Category, BoardPeriod = x.QuestClaim.BoardPeriod,
                Targets = x.QuestClaim.Targets.Select(t => new QuestClaimTargetDTO { QuestId = t.QuestId, PeriodKey = t.PeriodKey }).ToList()
            }
        };
        internal static EconomyRewardEpochCutoffDTO Copy(EconomyRewardEpochCutoffDTO x) => x == null ? null : new()
        { Epoch = x.Epoch, Stage = x.Stage, MainRunId = x.MainRunId, BattleId = x.BattleId, TotalKills = Kills(x.TotalKills), EndKillOrdinal = x.EndKillOrdinal };
        internal static EconomyDungeonBattleDTO Copy(EconomyDungeonBattleDTO x) => x == null ? null : new()
        { BattleId = x.BattleId, DungeonId = x.DungeonId, RunGold = x.RunGold, AcceptedKills = Kills(x.AcceptedKills) };
        internal static EconomyBatchReceiptDTO Copy(EconomyBatchReceiptDTO x) => x == null ? null : new()
        {
            RequestId = x.RequestId, Generation = x.Generation, Sequence = x.Sequence, PayloadHash = x.PayloadHash,
            CommittedRevision = x.CommittedRevision, IndependentGrowthFailures = x.IndependentGrowthFailures,
            Results = x.Results.Select(r => new EconomyCommandResultDTO
            {
                Index = r.Index, Kind = r.Kind, Status = r.Status, AppliedCount = r.AppliedCount,
                SpentGold = r.SpentGold, SpentRuby = r.SpentRuby, SpentArcaneKnowledge = r.SpentArcaneKnowledge, SpentEquipmentStone = r.SpentEquipmentStone,
                GrantedGold = r.GrantedGold, GrantedExp = r.GrantedExp, ErrorCode = r.ErrorCode,
                SkillId = r.SkillId, AwakeningLevel = r.AwakeningLevel, SpentFragments = r.SpentFragments,
                IsFirstClear = r.IsFirstClear, GrantedRewards = CopyRewards(r.GrantedRewards),
                QuestClaimResults = r.QuestClaimResults?.Select(t => new QuestClaimResultDTO
                {
                    QuestId = t.QuestId, PeriodKey = t.PeriodKey, Status = t.Status, ErrorCode = t.ErrorCode,
                    GrantedRewards = CopyRewards(t.GrantedRewards)
                }).ToList()
            }).ToList()
        };
        internal static EconomyBatchStateDTO Copy(EconomyBatchStateDTO x) => x == null ? null : new()
        {
            Version = x.Version, OwnerClientId = x.OwnerClientId, Generation = x.Generation, NextSequence = x.NextSequence,
            RewardEpoch = x.RewardEpoch, GoldRemainderMicros = x.GoldRemainderMicros, ExpRemainderMicros = x.ExpRemainderMicros,
            PendingReceipt = Copy(x.PendingReceipt), OwnershipChanged = x.OwnershipChanged,
            SupportsMageEnhance = x.SupportsMageEnhance, MageEnhanceMode = x.MageEnhanceMode,
            IndependentGrowthFailures = x.IndependentGrowthFailures, EquipmentEnhanceAvailable = x.EquipmentEnhanceAvailable,
            SupportsQuestAwakeningBatch = x.SupportsQuestAwakeningBatch, SupportsQuestAwakeningRecovery = x.SupportsQuestAwakeningRecovery,
            SupportsMainWaveBatch = x.SupportsMainWaveBatch, AcceptedMainKillOrdinal = x.AcceptedMainKillOrdinal,
            QuestGoldPreview = x.QuestGoldPreview == null ? null : new()
            { BaseAmount = x.QuestGoldPreview.BaseAmount, UsesRubyMultiplier = x.QuestGoldPreview.UsesRubyMultiplier },
            RewardEpochs = x.RewardEpochs.Select(e => new EconomyRewardEpochDTO { Id = e.Id, GoldLevel = e.GoldLevel, ExpLevel = e.ExpLevel }).ToList()
        };
        private static List<QuestRewardDTO> CopyRewards(List<QuestRewardDTO> rewards) => rewards?.Select(g => new QuestRewardDTO
        {
            Kind = g.Kind, CurrencyType = g.CurrencyType, DefinitionId = g.DefinitionId,
            Amount = g.Amount, IsDynamicGold = g.IsDynamicGold
        }).ToList();
        internal static bool SameRun(EconomyCommandDTO a, EconomyCommandDTO b) => a.Stage == b.Stage && a.MainRunId == b.MainRunId && a.BattleId == b.BattleId;
        internal static Dictionary<ulong, int> Counts(IEnumerable<HuntResult> kills) => kills?.ToDictionary(x => (ulong)x.MonsterType, x => (int)x.Count) ?? new();
        internal static List<HuntResult> Kills(IReadOnlyDictionary<ulong, int> counts) => counts.OrderBy(x => x.Key)
            .Where(x => x.Value > 0).Select(x => new HuntResult { MonsterType = (Protocol.Message.Data.eMonsterType)x.Key, Count = checked((short)x.Value) }).ToList();
        internal static bool ValidKills(List<HuntResult> kills) => kills != null && kills.Count <= 10 &&
            kills.All(x => (ulong)x.MonsterType != 0 && x.Count > 0) && kills.Select(x => x.MonsterType).Distinct().Count() == kills.Count;
        internal static bool ValidRun(long stage, string main, string dungeon) => stage > 0 &&
            ((MainWaveProgression.ValidId(main) && dungeon == null) || (main == null && MainWaveProgression.ValidId(dungeon)));
    }
}
