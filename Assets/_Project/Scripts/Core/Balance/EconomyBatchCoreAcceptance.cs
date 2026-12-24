#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Protocol.Message.Dto;
using KingdomIdle.MageTower;
using Scripts.Core;
using Scripts.Core.Manager;
using UnityEngine;

namespace KingdomIdle.Balance
{
    public static class EconomyBatchCoreAcceptance
    {
        private const string Id = "12345678123456781234567812345678";
        private static readonly ulong Monster = (ulong)eMonsterType.MON_GOBLIN;

        /// <summary>계정 없는 빈 PlayMode에서 실제 응답 적용이 예약하는 퀘스트 갱신만 검사한다. HTTP를 전송하지 않는다.</summary>
        public static object RunQuestRefresh()
        {
            if (!Application.isPlaying || LocalProgression.IsReady || NetworkManager.Instance != null ||
                UserManager.Instance != null || QuestManager.Instance != null || StageManager.Instance != null ||
                StatEnhanceManager.Instance != null || KingdomIdle.UGUI.UIManager.Instance != null)
                throw new InvalidOperationException("Quest refresh acceptance requires empty signed-out PlayMode.");
            const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic, instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var checks = new List<string>();
            void Check(bool value, string name) { if (!value) throw new InvalidOperationException("Economy quest refresh: " + name); checks.Add(name); }
            var core = typeof(EconomyBatchProgression);
            void Set(string name, object value) => core.GetField(name, statics).SetValue(null, value);
            object Call(string name, params object[] args) => core.GetMethod(name, statics).Invoke(null, args);
            var queued = typeof(QuestManager).GetField("_refreshQueued", instance);
            var owner = new GameObject("EconomyQuestRefreshAcceptance"); owner.SetActive(false);
            var paths = new List<string>();
            using var session = LocalProgression.BeginTestSession();
            try
            {
                var network = owner.AddComponent<NetworkManager>(); NetworkManager.Instance = network;
                typeof(NetworkManager).GetProperty(nameof(NetworkManager.LoginState)).SetValue(network, GameLoginState.Ready);
                var quests = owner.AddComponent<QuestManager>(); QuestManager.Instance = quests;
                LocalProgression.OpenTestAccount("economy-quest-refresh-" + Guid.NewGuid().ToString("N"));
                void Case(string name, EconomyCommandKind[] kinds, bool expected, bool replayed = false, bool alreadyApplied = false, bool rejectGrowth = false, int kills = 3, bool? questRefreshRequired = null)
                {
                    Call("ResetAccount");
                    var request = new OnEconomyBatchRequestDTO
                    { RequestId = Guid.NewGuid().ToString("N"), Generation = 1, Sequence = 1, ExpectedEconomyRevision = 1, AppliedRewardEpoch = 1, Commands = new() };
                    foreach (var kind in kinds)
                        request.Commands.Add(kind == EconomyCommandKind.Hunt ? Hunt(3) : new()
                        { Kind = kind, Mode = 1, CountLimit = 1, SpendLimit = kind == EconomyCommandKind.RubyGold || kind == EconomyCommandKind.RubyExperience ? 20 : 50 });
                    var response = EconomyBatchContractAcceptance.Fixture();
                    response.RequestId = request.RequestId; response.EconomyRevision = 2; response.Replayed = replayed;
                    response.QuestRefreshRequired = questRefreshRequired;
                    response.CurrentState.MainBattle.RunId = Id;
                    if (kinds.Contains(EconomyCommandKind.Hunt)) response.CurrentState.MainBattle.AcceptedKills = Hunt(3).TotalKills;
                    response.CurrentState.EnchantATKCount = !rejectGrowth && kinds.Contains(EconomyCommandKind.GoldAttack) ? 1 : 0;
                    response.CurrentState.EnchantHPCount = !rejectGrowth && kinds.Contains(EconomyCommandKind.GoldHealth) ? 1 : 0;
                    if (!rejectGrowth && kinds.Any(k => k == EconomyCommandKind.RubyGold || k == EconomyCommandKind.RubyExperience))
                    {
                        var ruby = response.CurrentState.RubyGrowthState;
                        ruby.GoldLevel = ruby.BestGoldLevel = kinds.Contains(EconomyCommandKind.RubyGold) ? 1 : 0;
                        ruby.ExpLevel = ruby.BestExpLevel = kinds.Contains(EconomyCommandKind.RubyExperience) ? 1 : 0;
                        ruby.GoldSpent = ruby.GoldLevel * 20; ruby.ExpSpent = ruby.ExpLevel * 20;
                        response.CurrentState.EconomyBatchState.RewardEpoch = 2;
                        response.CurrentState.EconomyBatchState.RewardEpochs.Add(new() { Id = 2, GoldLevel = ruby.GoldLevel, ExpLevel = ruby.ExpLevel });
                    }
                    response.Receipt = new() { RequestId = request.RequestId, Generation = 1, Sequence = 1,
                        PayloadHash = EconomyInputJournal.Hash(request), CommittedRevision = 2, Results = new() };
                    bool rejected = false;
                    for (int i = 0; i < kinds.Length; i++)
                    {
                        var kind = kinds[i]; bool hunt = kind == EconomyCommandKind.Hunt;
                        bool ruby = kind == EconomyCommandKind.RubyGold || kind == EconomyCommandKind.RubyExperience;
                        var result = new EconomyCommandResultDTO { Index = i, Kind = kind, Status = EconomyCommandStatus.Applied, AppliedCount = hunt ? kills : 1 };
                        if (rejectGrowth && !hunt)
                        {
                            result.Status = rejected ? EconomyCommandStatus.Unprocessed : EconomyCommandStatus.Rejected;
                            result.AppliedCount = 0; if (!rejected) result.ErrorCode = Protocol.Message.Data.eErrorCode.eNotEnoughGold;
                            rejected = true;
                        }
                        else if (!hunt) { if (ruby) result.SpentRuby = 20; else result.SpentGold = 50; }
                        response.Receipt.Results.Add(result);
                    }
                    Check(LocalProgression.Execute("quest-refresh-fixture", state =>
                    {
                        state.ServerEconomyRevision = 0; state.Economy = new();
                        var initial = EconomyBatchContractAcceptance.Fixture().CurrentState;
                        initial.EnchantATKCount = 0; initial.MainBattle.RunId = Id;
                        if (kills == 0 && kinds.Contains(EconomyCommandKind.Hunt)) initial.MainBattle.AcceptedKills = Hunt(3).TotalKills;
                        if (!EconomyBatchProgression.ApplyServerState(state, alreadyApplied ? response.CurrentState : initial, 1)) return false;
                        state.Economy.LastAppliedRequestId = alreadyApplied ? request.RequestId : null; return true;
                    }), name + ": isolated authoritative state saves");
                    string path = Path.Combine(Path.GetTempPath(), "economy-quest-refresh-" + Guid.NewGuid().ToString("N") + ".json"); paths.Add(path);
                    var journal = new EconomyInputJournal(path, LocalProgression.AccountKey);
                    journal.Data.Generation = 1; journal.Data.NextInputSequence = kinds.Length + 1; journal.Data.InFlight = request;
                    journal.Data.InFlightInputs = request.Commands.Select((c, i) => new EconomyInput { Sequence = i + 1, Command = EconomyCopies.Copy(c) }).ToList();
                    journal.Changed(); journal.Pump(true);
                    Set("_journal", journal); Set("_network", network); Set("_localGeneration", LocalProgression.AccountGeneration);
                    Set("_networkGeneration", network.AccountGeneration); Set("_supported", true); Set("_recovered", true);
                    queued.SetValue(quests, false);
                    Call("ApplyResult", response, false);
                    Check(!EconomyBatchProgression.HasUnknownResult && journal.Data.InFlight == null &&
                        LocalProgression.State.Economy.LastAppliedRequestId == request.RequestId,
                        name + ": production ApplyResult durably accepts the matching receipt");
                    Check((bool)queued.GetValue(quests) == expected, name + ": refresh queued=" + expected);
                }
                Case("legacy pure hunt without quest information", new[] { EconomyCommandKind.Hunt }, true);
                Case("pure hunt explicitly unchanged quests", new[] { EconomyCommandKind.Hunt }, false, questRefreshRequired: false);
                Case("mixed hunt and gold", new[] { EconomyCommandKind.Hunt, EconomyCommandKind.GoldAttack }, true);
                Case("gold health", new[] { EconomyCommandKind.GoldHealth }, true);
                Case("ruby gold", new[] { EconomyCommandKind.RubyGold }, true);
                Case("ruby experience", new[] { EconomyCommandKind.RubyExperience }, true);
                Case("unseen replayed growth", new[] { EconomyCommandKind.GoldAttack }, true, replayed: true);
                Case("already applied mixed receipt", new[] { EconomyCommandKind.Hunt, EconomyCommandKind.GoldAttack }, false, replayed: true, alreadyApplied: true);
                Case("legacy replayed pure hunt", new[] { EconomyCommandKind.Hunt }, true, replayed: true);
                Case("replayed pure hunt explicitly unchanged quests", new[] { EconomyCommandKind.Hunt }, false, replayed: true, questRefreshRequired: false);
                Case("hunt with rejected and unprocessed growth", new[] { EconomyCommandKind.Hunt, EconomyCommandKind.GoldAttack, EconomyCommandKind.RubyGold }, true, rejectGrowth: true);
                Case("zero new kills", new[] { EconomyCommandKind.Hunt }, false, kills: 0);
                Check(typeof(NetworkManager).GetField("_context", instance).GetValue(network) == null &&
                    ((System.Collections.ICollection)typeof(NetworkManager).GetField("_pendingCalls", instance).GetValue(network)).Count == 0,
                    "all receipts stayed unauthenticated with no queued HTTP");
                return new { passed = checks.Count, checks };
            }
            finally
            {
                Call("ResetAccount"); QuestManager.Instance = null; NetworkManager.Instance = null;
                UnityEngine.Object.DestroyImmediate(owner);
                foreach (string path in paths)
                    foreach (string file in new[] { path, path + ".tmp", path + ".bak" }) if (File.Exists(file)) File.Delete(file);
            }
        }

        public static object Run()
        {
            using var registry = new MageSkillAcceptance.RegistryScope();
            var checks = new List<string>();
            void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
            var request = new OnEconomyBatchRequestDTO
            {
                RequestId = Id, Generation = 1, Sequence = 1, ExpectedEconomyRevision = 1, AppliedRewardEpoch = 1,
                Commands = new() { new() { Kind = EconomyCommandKind.GoldAttack, Mode = 1, CountLimit = 1, SpendLimit = 50 } }
            };
            Check(EconomyInputJournal.Hash(request) == "47301BBC4516EA916E315779AF9C80E8DE82E72AA5BB1B0306340922CF06EFBB", "canonical hash agrees with server golden vector");
            request.SessionID = "replacement-session";
            Check(EconomyInputJournal.Hash(request) == "47301BBC4516EA916E315779AF9C80E8DE82E72AA5BB1B0306340922CF06EFBB", "session replacement cannot change the immutable economic body");
            request.QuestVersion = "quest-observer";
            Check(EconomyInputJournal.Hash(request) == "47301BBC4516EA916E315779AF9C80E8DE82E72AA5BB1B0306340922CF06EFBB", "quest version cannot change the durable economy payload hash");
            request.IndependentGrowthFailures = true;
            Check(EconomyInputJournal.Hash(request) == "FBF629DFACC67009691376D05C38930442D44C8777A757DBAC54B05871FAF398",
                "opt-in uses the same immutable body hash as the server");
            request.IndependentGrowthFailures = false;

            var state = Fixture(); state.Wallet[eCurrency.Gold] = 104;
            state.Wallet[eCurrency.EquipmentStone] = 16;
            int rareCode = ItemCode.Encode(eEquipmentRarity.Rare, eEquipmentSlot.Weapon, eJobFlag.None, 3);
            state.Equipment.Add(new EquipmentSave { Id = "first", ServerInstanceId = 12, Code = rareCode });
            state.Equipment.Add(new EquipmentSave { Id = "second", ServerInstanceId = 13, Code = rareCode });
            var initial = EconomyProjectionMath.Calculate(state, Array.Empty<EconomyCommandDTO>());
            var gear = EconomyProjectionMath.Quote(initial, EconomyCommandKind.EquipmentEnhance, 1, gearId: 12);
            var advanced = EconomyProjectionMath.Calculate(state, new[] { gear });
            Check(gear.SpendLimit == 8 && advanced.EquipmentStone == 8 && advanced.Level(gear.Kind,gearId:12) == 1 &&
                advanced.Level(gear.Kind,gearId:13) == 0 && state.Equipment[0].Level == 0,
                "equipment preview reserves only the selected instance and keeps battle stats server-confirmed");
            var secondGear = EconomyProjectionMath.Quote(advanced, gear.Kind, 1, gearId:12);
            Check(secondGear.ExpectedLevel == 1 && EconomyProjectionMath.Calculate(state,new[]{gear,secondGear}).EquipmentStone == 0,
                "two rapid enhancement taps quote consecutive levels and stone costs");
            Check(EconomyProjectionMath.Quote(initial, gear.Kind, 1, gearId:99) == null && EconomyInputJournal.ValidCommand(gear),
                "unknown equipment cannot enter the queue");
            var variant = EconomyCopies.Copy(gear); variant.EquipmentInstanceId = 13;
            var gearRequest = new OnEconomyBatchRequestDTO { RequestId = Id, Generation = 1, Sequence = 1,
                ExpectedEconomyRevision = 1, AppliedRewardEpoch = 1, Commands = new() { gear } };
            string hash = EconomyInputJournal.Hash(gearRequest);
            gearRequest.Commands[0] = variant;
            Check(hash != EconomyInputJournal.Hash(gearRequest), "equipment instance identity participates in the immutable request hash");
            var first = EconomyProjectionMath.Quote(initial, EconomyCommandKind.GoldAttack, 1);
            var second = EconomyProjectionMath.Quote(EconomyProjectionMath.Calculate(state, new[] { first }), EconomyCommandKind.GoldAttack, 1);
            var consecutive = EconomyProjectionMath.Calculate(state, new[] { first, second });
            Check(consecutive.Valid && consecutive.AttackLevel == 2 && consecutive.Gold == 0, "x1 repeats preserve level and spending order");
            Check(EconomyProjectionMath.Quote(initial, EconomyCommandKind.GoldAttack, 10) == null, "x10 is rejected whole when only two levels are affordable");
            var maximum = EconomyProjectionMath.Quote(initial, EconomyCommandKind.GoldAttack, -1);
            state.Wallet[eCurrency.Gold] = 100000;
            var capped = EconomyProjectionMath.Calculate(state, new[] { maximum });
            Check(capped.AttackLevel == 2 && capped.Gold == 100000 - 104, "MAX keeps the click-time count and spending ceiling after later income");
            Check(state.AttackLevel == 0 && state.Wallet[eCurrency.Gold] == 100000, "projection never mutates confirmed combat or currency");

            state = Fixture();
            var stage = new StageDefinition(eStage.Stage1_1, eStageFlowType.MainProgression, eEnvironmentId.MainField1, 1,
                new[]
                {
                    new StageMonsterEntry(eMonsterType.MON_GOBLIN, 4, 1, eMonsterSpawnPhase.Initial, "Melee", 0).WithCombat(new StageEnemyData(10, 1, 10, 1, 1, 1)),
                    new StageMonsterEntry(eMonsterType.MON_GOBLIN, 2, 1, eMonsterSpawnPhase.Initial, "Melee", 0).WithCombat(new StageEnemyData(10, 1, 20, 1, 1, 1))
                }, "test");
            var hunts = new[] { Hunt(3), Hunt(5) };
            var hunted = EconomyProjectionMath.Calculate(state, hunts, _ => stage);
            Check(hunted.Valid && hunted.Gold == 60, "cumulative 3 then 5 credits five kills using catalogue row order");
            state.Economy.Server.RewardEpoch = 2;
            state.Economy.Server.RewardEpochs.Add(new() { Id = 2, GoldLevel = 50 });
            hunts[1].RewardEpoch = 2;
            Check(EconomyProjectionMath.Calculate(state, hunts, _ => stage).Gold == 90, "new reward multiplier only affects kills in its acknowledged epoch");
            state.Economy.Server.GoldRemainderMicros = 980000;
            state.Economy.Server.RewardEpochs[0].GoldLevel = 1;
            Check(EconomyProjectionMath.Calculate(state, new[] { Hunt(1), Hunt(2) }, _ => stage).Gold == 21, "fractional income carries across cumulative commands");
            CheckQuestAwakeningProjection(Check);
            CheckSparseMageProjection(Check);

            state = Fixture(); state.Economy.Hunts.Add(Hunt(3));
            var changed = NextMetadata(state);
            var draft = state.DeepClone();
            Check(EconomyBatchProgression.ApplyBatchMetadata(draft, changed, 2), "ACK metadata applies to isolated transaction draft");
            Check(state.Economy.Server.RewardEpoch == 1 && state.Economy.Cutoffs.Count == 0 && draft.Economy.Cutoffs.Single().TotalKills.Single().Count == 3,
                "ACK cutoff captures all old-epoch kills without mutating live state");
            var migrated = state.DeepClone();
            var jump = NextMetadata(state);
            jump.RewardEpoch = 3;
            jump.RewardEpochs.Add(new() { Id = 3 });
            Check(EconomyBatchProgression.ApplyBatchMetadata(migrated, jump, 3) &&
                migrated.Economy.Cutoffs.Select(x=>x.Epoch).SequenceEqual(new long[]{1,2}) &&
                migrated.Economy.Cutoffs.All(x=>x.TotalKills.Single().Count == 3),
                "Lost upgrade response followed by migration cannot reprice old hunts");
            var leaving = Fixture();
            leaving.ActiveDungeon = Id;
            leaving.Economy.Server.SupportsMainWaveBatch = true;
            leaving.Economy.Server.AcceptedMainKillOrdinal = 13;
            var after = NextMetadata(leaving);
            Check(EconomyBatchProgression.ApplyBatchMetadata(leaving, after, 2) &&
                leaving.Economy.Cutoffs.Single().EndKillOrdinal == 13, "Migration in an idle dungeon has no stale battle boundary");
            leaving.Economy.Cutoffs[0] = new EconomyRewardEpochCutoffDTO { Epoch = 1, BattleId = Id };
            var unpaid = Hunt(1);
            unpaid.BattleId = Id;
            leaving.Economy.Hunts.Add(unpaid);
            EconomyBatchProgression.CloseDungeonBoundaries(leaving.Economy, Id);
            Check(leaving.Economy.Cutoffs.Single().BattleId == Id, "Pending dungeon kills keep the original boundary");
            leaving.Economy.Hunts.Clear();
            EconomyBatchProgression.CloseDungeonBoundaries(leaving.Economy, Id);
            Check(leaving.Economy.Cutoffs.Single().EndKillOrdinal == after.AcceptedMainKillOrdinal,
                "A settled dungeon boundary survives exit as a main kill ordinal");
            changed.RewardEpochs[0].GoldLevel = 50;
            Check(draft.Economy.Server.RewardEpochs[0].GoldLevel == 0, "saved epoch metadata does not alias transport objects");
            Check(!EconomyBatchProgression.ApplyBatchMetadata(draft, NextMetadata(state), 0), "old authoritative snapshots cannot roll back economic revision");
            var takeover = EconomyCopies.Copy(state.Economy.Server); takeover.Generation = 2;
            state.PendingRubyRequestId = Id;
            Check(EconomyBatchProgression.ApplyBatchMetadata(state, takeover, 2) && state.Economy.Hunts.Count == 0 &&
                state.Modules.ContainsKey("retired-economy-hunts") && state.PendingRubyRequestId == Id,
                "owner generation change archives old hunts without discarding the legacy Ruby ID");

            string path = Path.Combine(Path.GetTempPath(), "economy-core-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var journal = new EconomyInputJournal(path, "test");
                journal.Data.Generation = 1; journal.Data.NextInputSequence = 2;
                journal.Data.Inputs.Add(new() { Sequence = 1, Command = first }); journal.Changed(); journal.Pump();
                Check(journal.Committed.Inputs.Count == 0, "input is not accepted before the asynchronous write completes");
                journal.Pump(true);
                Check(journal.Committed.Inputs.Count == 1 && !journal.IsDirty, "durable small journal publishes the accepted input");
                journal.Data.InFlight = request; journal.Data.InFlightInputs.Add(journal.Data.Inputs.Single()); journal.Data.Inputs.Clear();
                journal.Changed(); journal.Pump(true);
                var reopened = new EconomyInputJournal(path, "test");
                Check(EconomyInputJournal.Hash(reopened.Data.InFlight) == EconomyInputJournal.Hash(request), "restart preserves the exact sealed request");
                reopened.Data.AbandonedRequest = reopened.Data.InFlight; reopened.Data.AbandonedAtRevision = 2;
                reopened.Data.Inputs.AddRange(reopened.Data.InFlightInputs); reopened.Data.Inputs.ForEach(x => x.Held = true);
                reopened.Data.InFlight = null; reopened.Data.InFlightInputs.Clear(); reopened.Changed(); reopened.Pump(true);
                var split = new EconomyInputJournal(path, "test");
                Check(split.Data.InFlight == null && split.Data.Inputs.Single().Held && split.Data.AbandonedRequest.RequestId == Id,
                    "startup disposition and held spending survive together before a new nonce can be sent");
                var failed = new EconomyInputJournal(Path.Combine(path, "unwritable.json"), "test");
                failed.Data.NextInputSequence = 2; failed.Data.Inputs.Add(new() { Sequence = 1, Command = first }); failed.Changed(); failed.Pump(true);
                Check(failed.Error != null && failed.Committed.Inputs.Count == 0, "failed disk write cannot accept spending");
                failed.RestoreCommitted(); Check(failed.Data.Inputs.Count == 0, "failed draft can be removed without deleting committed input");
            }
            finally { foreach (string file in new[] { path, path + ".tmp", path + ".bak" }) if (File.Exists(file)) File.Delete(file); }

            using (LocalProgression.BeginTestSession())
            {
                LocalProgression.OpenTestAccount("economy-core-" + Guid.NewGuid().ToString("N"));
                Check(LocalProgression.Execute("economy-test-initial", s =>
                { var fixture = Fixture(); s.ServerEconomyRevision = 1; s.Economy = fixture.Economy; s.MainBattle = fixture.MainBattle; s.Economy.Hunts.Add(Hunt(3)); return true; }), "initial durable epoch fixture");
                bool ApplyAck(ProgressionState s)
                {
                    if (!EconomyBatchProgression.ApplyBatchMetadata(s, NextMetadata(s), 2)) return false;
                    s.RubyGoldLevel = s.BestRubyGoldLevel = 1; s.RubyGoldSpent = 20; return true;
                }
                Check(!LocalProgression.TestFailedWrite(ApplyAck) && LocalProgression.State.Economy.Server.RewardEpoch == 1 && LocalProgression.State.RubyGoldLevel == 0,
                    "ACK disk failure leaves actual multiplier and epoch unchanged");
                Check(LocalProgression.Execute("economy-test-ack", ApplyAck) && LocalProgression.State.Economy.Server.RewardEpoch == 2 && LocalProgression.State.RubyGoldLevel == 1,
                    "successful ACK atomically publishes multiplier and cutoff");
                using (var response = EconomyResponseApply.Begin(new OnGetQuestStateResponseDTO { EconomyRevision = 3 }))
                {
                    Check(!LocalProgression.Execute("expected-rejection", _ => false), "failed response apply is observed");
                    LocalProgression.Execute("unrelated-save", s => { s.LastActiveUtc++; return true; });
                    Check(!response.Complete(true, false) && LocalProgression.State.ServerEconomyRevision == 2, "unrelated save cannot hide a failed response apply");
                }
                long observed = -1;
                void Observe() => observed = LocalProgression.State.ServerEconomyRevision;
                LocalProgression.Changed += Observe;
                try
                {
                    using var response = EconomyResponseApply.Begin(new OnGetQuestStateResponseDTO { EconomyRevision = 3 });
                    Check(LocalProgression.Execute("response-revision", s => { s.LastActiveUtc++; return true; }) && response.Complete(true, false) && observed == 3,
                        "response revision is durable before observers run");
                }
                finally { LocalProgression.Changed -= Observe; }
                var pending = new EconomyInputJournal(LocalProgression.EconomyJournalPath, LocalProgression.AccountKey);
                pending.Data.NextInputSequence = 2; pending.Data.Inputs.Add(new() { Sequence = 1, Command = first });
                pending.Changed(); pending.Pump(true);
                EconomyBatchProgression.ReceiveServerState(false);
                Check(!EconomyBatchProgression.Available && EconomyBatchProgression.HasUnknownResult, "unsupported server retains the pending journal and blocks economic fallback");
                EconomyBatchProgression.ConfirmFullRefresh();
                Check(EconomyBatchProgression.HasUnknownResult, "full refresh cannot erase unsupported journal protection");
                int before = LocalProgression.State.Economy.Hunts.Count;
                var noCapability = LocalProgression.State.DeepClone();
                EconomyBatchProgression.RecordHunt(noCapability, (long)eStage.Stage1_1, Id, null, new Dictionary<eMonsterType, int> { [eMonsterType.MON_GOBLIN] = 5 });
                Check(noCapability.Economy.Hunts.Count == before && noCapability.Economy.Hunts[0].TotalKills[0].Count == 3,
                    "stale saved metadata cannot record new hunts without current-login capability");
                var core = typeof(EconomyBatchProgression);
                FieldInfo Field(string name) => core.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
                var recoveryJournal = (EconomyInputJournal)Field("_journal").GetValue(null);
                recoveryJournal.Data.InFlight = request;
                recoveryJournal.Data.InFlightInputs = recoveryJournal.Data.Inputs.ToList(); recoveryJournal.Data.Inputs.Clear();
                recoveryJournal.Changed(); recoveryJournal.Pump(true);
                int failures = 0;
                Field("_recovering").SetValue(null, true); Field("_recovered").SetValue(null, false);
                Field("_startupMaySplit").SetValue(null, true); Field("_sentThisSession").SetValue(null, false);
                Field("_recoveryDone").SetValue(null, new Action<bool>(ok => { if (!ok) failures++; }));
                core.GetMethod("FailRequest", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { null });
                Check(failures == 1 && !(bool)Field("_recovering").GetValue(null) && !(bool)Field("_recovered").GetValue(null) &&
                    (bool)Field("_queryRequired").GetValue(null) && (bool)Field("_startupMaySplit").GetValue(null) &&
                    recoveryJournal.Data.InFlight.RequestId == Id,
                    "startup transport failure ends loading but preserves original request and fresh-session query proof");
                Field("_recovering").SetValue(null, true);
                Field("_recoveryDone").SetValue(null, new Action<bool>(ok => { if (!ok) failures++; }));
                core.GetMethod("ApplyResult", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { new OnEconomyBatchResponseDTO(), true });
                Check(failures == 2 && !(bool)Field("_recovering").GetValue(null) && recoveryJournal.Data.InFlight.RequestId == Id,
                    "invalid startup result also completes failure without replacing the sealed request");
                CheckFencesAndDiscard(Check);
                CheckStorageRetry(Check);
                CheckIndependentGrowthRecovery(Check);
                CheckMainStartupReplay(Check);
            }
            return new { passed = checks.Count, checks };
        }

        private static void CheckMainStartupReplay(Action<bool, string> check)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var core = typeof(EconomyBatchProgression);
            FieldInfo Field(string name) => core.GetField(name, flags);
            void Set(string name, object value) => Field(name).SetValue(null, value);
            void Call(string name, params object[] args) => core.GetMethod(name, flags).Invoke(null, args);
            var previousNetwork = NetworkManager.Instance;
            var previousClientId = Field("_clientId").GetValue(null);
            var owner = new GameObject("MainBatchStartupAcceptance");
            owner.SetActive(false);
            try
            {
                Call("ResetAccount");
                var network = owner.AddComponent<NetworkManager>();
                NetworkManager.Instance = network;
                typeof(NetworkManager).GetProperty(nameof(NetworkManager.LoginState)).SetValue(network, GameLoginState.Ready);
                Set("_clientId", Id);
                LocalProgression.OpenTestAccount("main-recovery-" + Guid.NewGuid().ToString("N"));

                var absent = EconomyBatchContractAcceptance.Fixture();
                absent.Status = EconomyBatchStatus.NotFound; absent.Receipt = null;
                absent.CurrentState.EconomyBatchState.NextSequence = 1;
                absent.CurrentState.EconomyBatchState.OwnerClientId = Id;
                absent.CurrentState.EconomyBatchState.SupportsMainWaveBatch = true;
                check(LocalProgression.Execute("main-recovery-snapshot", state =>
                    EconomyBatchProgression.ApplyServerState(state, absent.CurrentState, absent.EconomyRevision.Value)), "main recovery snapshot saves");
                EconomyBatchProgression.ReceiveServerState(true);
                var journal = (EconomyInputJournal)Field("_journal").GetValue(null);
                var hunt = Hunt(2); hunt.EndKillOrdinal = 2; hunt.LastKillUtcMs = 1796173200000;
                var gold = new EconomyCommandDTO { Kind = EconomyCommandKind.GoldAttack, Mode = 1, ExpectedLevel = 1, CountLimit = 1, SpendLimit = 100 };
                var request = new OnEconomyBatchRequestDTO
                {
                    RequestId = absent.RequestId, Generation = 1, Sequence = 1, ExpectedEconomyRevision = absent.EconomyRevision.Value,
                    AppliedRewardEpoch = 1, Commands = new() { hunt, gold }
                };
                journal.Data.InFlight = request;
                journal.Data.InFlightInputs.Add(new() { Sequence = 1, Command = hunt });
                journal.Data.InFlightInputs.Add(new() { Sequence = 2, Command = gold });
                journal.Data.Inputs.Add(new()
                {
                    Sequence = 3, Held = true, Command = new() { Kind = EconomyCommandKind.RubyGold, Mode = 1, CountLimit = 1, SpendLimit = 20 }
                });
                journal.Data.NextInputSequence = 4;
                journal.Changed(); journal.Pump(true);
                string hash = EconomyInputJournal.Hash(request);
                Set("_retryAt", float.MaxValue);
                check(EconomyBatchProgression.RecoverPending(_ => { }, previousSessionReplaced: true), "same device begins recovery with mixed battle and saved growth");
                Call("ApplyResult", absent, true);
                journal.Pump(true);
                check(journal.Committed.InFlight?.RequestId == request.RequestId && EconomyInputJournal.Hash(journal.Committed.InFlight) == hash &&
                    journal.Committed.AbandonedRequest == null && journal.Committed.Inputs.Single().Sequence == 3 && !journal.Committed.Inputs.Single().Held,
                    "NotFound keeps the frozen mixed body and resumes durable queued growth in order");
            }
            finally
            {
                Call("ResetAccount"); Set("_clientId", previousClientId);
                NetworkManager.Instance = previousNetwork;
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        private static void CheckFencesAndDiscard(Action<bool, string> check)
        {
            var core = typeof(EconomyBatchProgression);
            FieldInfo Field(string name) => core.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
            object Call(string name, params object[] args) => core.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
            void Set(string name, object value) => Field(name).SetValue(null, value);
            var previousNetwork = NetworkManager.Instance;
            var owner = new GameObject("EconomyFenceAcceptance"); owner.SetActive(false);
            var previousClientId = Field("_clientId").GetValue(null);
            string path = Path.Combine(Path.GetTempPath(), "economy-fences-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                Call("ResetAccount");
                var network = owner.AddComponent<NetworkManager>(); NetworkManager.Instance = network;
                typeof(NetworkManager).GetProperty("LoginState").SetValue(network, GameLoginState.Ready);
                var journal = new EconomyInputJournal(path, LocalProgression.AccountKey);
                void Bind()
                {
                    Set("_journal", journal); Set("_network", network);
                    Set("_localGeneration", LocalProgression.AccountGeneration); Set("_networkGeneration", network.AccountGeneration);
                    Set("_supported", true); Set("_recovered", true); Set("_recovering", false);
                    Set("_batchUnknown", false); Set("_queryRequired", false); Set("_externalUnknown", false); Set("_blocked", false);
                    Set("_requestPending", false); Set("_externalWrite", true); Set("_nextHuntAt", float.MaxValue);
                }
                Bind();
                Set("_externalUnknown", true);
                check(!EconomyBatchProgression.CanQueueMenuSnapshot && EconomyBatchProgression.CanRefreshMenuRecovery &&
                    EconomyBatchProgression.CanRetryMenuSnapshot, "menu can schedule recovery when only an external result is unknown");
                Set("_blocked", true);
                check(!EconomyBatchProgression.CanRetryMenuSnapshot, "manual storage hold cannot generate recurring menu reads");
                Set("_blocked", false); Set("_externalUnknown", false);

                LocalProgression.Execute("economy-fence-fixture", s =>
                {
                    var fixture = Fixture(); s.Economy = fixture.Economy; s.MainBattle = fixture.MainBattle;
                    s.AttackLevel = s.HealthLevel = s.RubyGoldLevel = s.RubyExpLevel = 0;
                    s.Economy.Hunts.Add(Hunt(3)); return true;
                });
                var finished = new List<string>();
                check(EconomyBatchProgression.FlushBeforeWrite(ok => { finished.Add("quest:" + ok); EconomyBatchProgression.SetExternalWritePending(true); }),
                    "background quest fence is accepted");
                journal.Pump(true);
                LocalProgression.Execute("economy-five-kills", s => { s.Economy.Hunts[0] = Hunt(5); return true; });
                check(EconomyBatchProgression.FlushBeforeWrite(ok => finished.Add("wave:" + ok)), "wave completion queues behind an existing finite fence");
                journal.Pump(true);
                LocalProgression.Execute("economy-later-kills", s => { s.Economy.Hunts[0] = Hunt(7); return true; });
                check(journal.Data.Inputs.Count == 2 && journal.Data.Inputs[0].Command.TotalKills[0].Count == 3 &&
                    journal.Data.Inputs[1].Command.TotalKills[0].Count == 5, "each waiter captures its own cumulative boundary without later kills");
                journal.Data.Inputs.RemoveAt(0); journal.Changed(); journal.Pump(true);
                EconomyBatchProgression.SetExternalWritePending(false);
                check((bool)Call("TryFinishFence") && finished.SequenceEqual(new[] { "quest:True" }), "first fence completes without waiting for the later wave boundary");
                journal.Data.Inputs.Clear(); journal.Changed(); journal.Pump(true);
                check(!(bool)Call("TryFinishFence") && finished.Count == 1, "queued external write owns the boundary until Network Done");
                EconomyBatchProgression.SetExternalWritePending(false);
                check((bool)Call("TryFinishFence") && !(bool)Call("TryFinishFence") && finished.SequenceEqual(new[] { "quest:True", "wave:True" }),
                    "wave fence resumes once and is not extended by kills after capture");
                EconomyBatchProgression.SetExternalWritePending(true);
                EconomyBatchProgression.FlushBeforeWrite(ok => finished.Add("a:" + ok));
                EconomyBatchProgression.FlushBeforeWrite(ok => finished.Add("b:" + ok)); journal.Pump(true);
                Call("FinishFences", false); Call("FinishFences", false);
                check(finished.Skip(2).SequenceEqual(new[] { "a:False", "b:False" }) && journal.Data.Inputs.Count == 1,
                    "failure completes all queued waiters once and preserves unsent hunts");
                bool staleCallback = false;
                EconomyBatchProgression.FlushBeforeWrite(_ => staleCallback = true); Call("ResetAccount");
                check(!staleCallback, "account reset drops stale fence callbacks");
                Bind();

                var attack = new EconomyCommandDTO { Kind = EconomyCommandKind.GoldAttack, Mode = 1, CountLimit = 1, SpendLimit = 50 };
                var health = new EconomyCommandDTO { Kind = EconomyCommandKind.GoldHealth, Mode = 1, CountLimit = 1, SpendLimit = 50 };
                var ruby = new EconomyCommandDTO { Kind = EconomyCommandKind.RubyGold, Mode = 1, CountLimit = 1, SpendLimit = 20 };
                var request = new OnEconomyBatchRequestDTO
                { RequestId = Id, Generation = 1, Sequence = 1, ExpectedEconomyRevision = 1, AppliedRewardEpoch = 1, Commands = new() { attack, health, ruby, Hunt(3) } };
                journal.Data.NextInputSequence = 7; journal.Data.InFlight = request;
                journal.Data.InFlightInputs = request.Commands.Select((c, i) => new EconomyInput { Sequence = i + 1, Command = EconomyCopies.Copy(c) }).ToList();
                journal.Data.Inputs = new() { new() { Sequence = 5, Command = health }, new() { Sequence = 6, Command = Hunt(5) } };
                journal.Changed(); journal.Pump(true);
                var receipt = new EconomyBatchReceiptDTO
                {
                    Results = new()
                    {
                        new() { Index = 0, Kind = EconomyCommandKind.GoldAttack, Status = EconomyCommandStatus.Applied, AppliedCount = 1, SpentGold = 50 },
                        new() { Index = 1, Kind = EconomyCommandKind.GoldHealth, Status = EconomyCommandStatus.Rejected, ErrorCode = Protocol.Message.Data.eErrorCode.eNotEnoughGold },
                        new() { Index = 2, Kind = EconomyCommandKind.RubyGold, Status = EconomyCommandStatus.Unprocessed },
                        new() { Index = 3, Kind = EconomyCommandKind.Hunt, Status = EconomyCommandStatus.Unprocessed }
                    }
                };
                int successes = 0, failures = 0, notices = 0;
                void Completed(EconomyInputCompletion result)
                { if (result.Success) successes++; else { failures++; if (result.Message != EconomyBatchProgression.FailureMessage) throw new InvalidOperationException("Unexpected failure message"); } }
                void Failed() => notices++;
                EconomyBatchProgression.InputCompleted += Completed; EconomyBatchProgression.SpendingFailed += Failed;
                try
                {
                    Call("ResolveCompletedInputs", receipt, false);
                    check(successes == 1 && failures == 0 && notices == 0 && journal.Data.Inputs.All(x => x.Command.Kind == EconomyCommandKind.Hunt),
                        "terminal rejection preserves success and hunts while deferring all discard notifications");
                    check(journal.Committed.InFlight != null, "failure message cannot precede publishing the durable journal removal");
                    journal.Pump(true); Call("PublishDiscardedInputs"); Call("PublishDiscardedInputs");
                    check(failures == 3 && notices == 1 && journal.Data.Inputs.Count == 2 &&
                        new EconomyInputJournal(path, LocalProgression.AccountKey).Data.InFlight == null,
                        "mixed suffix and dependent queued growth are removed durably with one exact failure notice");
                    journal.Data.Inputs.Clear();
                    journal.Data.Inputs.Add(new() { Sequence = 7, Held = true, Command = attack }); journal.Data.NextInputSequence = 8;
                    journal.Changed(); journal.Pump(true);
                    LocalProgression.Execute("economy-held-cost-change", s => { s.AttackLevel = 1; s.Wallet[eCurrency.Gold] = 1000; s.Economy.Hunts.Clear(); return true; });
                    check(!EconomyBatchProgression.TryGetHeldPreview(out _, out _, out _, out _) && journal.Data.Inputs.Count == 1,
                        "busy held preview does not discard a known unexecuted input");
                    EconomyBatchProgression.SetExternalWritePending(false);
                    check(!EconomyBatchProgression.TryGetHeldPreview(out _, out _, out _, out _) && !EconomyBatchProgression.HasHeldSpending && notices == 1,
                        "held plan beyond its original spending cap is removed without a new dialog");
                    journal.Pump(true); Call("PublishDiscardedInputs");
                    check(failures == 4 && notices == 2, "invalid held plan emits one notice only after durable removal");
                    journal.Data.Inputs.Add(new() { Sequence = 8, Held = true, Command = health }); journal.Data.NextInputSequence = 9;
                    journal.Changed(); journal.Pump(true);
                    check(EconomyBatchProgression.TryGetHeldPreview(out int count, out long gold, out long rubyCost, out long knowledge) && count == 1 && gold == 50 && rubyCost == 0 && knowledge == 0 && journal.Data.Inputs[0].Held,
                        "valid same-device restart input remains held for explicit confirmation");

                    var mage = new EconomyCommandDTO { Kind = EconomyCommandKind.MageEnhance, SkillId = 3, Mode = 1, CountLimit = 1, SpendLimit = 10 };
                    var otherMage = EconomyCopies.Copy(mage); otherMage.SkillId = 1;
                    request.Commands = new() { mage, attack, ruby };
                    journal.Data.InFlight = request;
                    journal.Data.InFlightInputs = request.Commands.Select((c, i) => new EconomyInput { Sequence = 9 + i, Command = c }).ToList();
                    journal.Data.Inputs = new() { new() { Sequence = 12, Command = mage }, new() { Sequence = 13, Command = otherMage },
                        new() { Sequence = 14, Command = health }, new() { Sequence = 15, Command = ruby } };
                    journal.Data.NextInputSequence = 16;
                    receipt.Results = new()
                    {
                        new() { Index = 0, Kind = mage.Kind, Status = EconomyCommandStatus.Rejected, ErrorCode = Protocol.Message.Data.eErrorCode.eNotEnoughArcaneKnowledge },
                        new() { Index = 1, Kind = attack.Kind, Status = EconomyCommandStatus.Applied, AppliedCount = 1, SpentGold = 50 },
                        new() { Index = 2, Kind = ruby.Kind, Status = EconomyCommandStatus.Applied, AppliedCount = 1, SpentRuby = 20 }
                    };
                    Call("ResolveCompletedInputs", receipt, false);
                    journal.Pump(true); Call("PublishDiscardedInputs");
                    check(successes == 3 && notices == 3 && failures == 6 &&
                        new EconomyInputJournal(path, LocalProgression.AccountKey).Data.Inputs.Select(x => x.Sequence).SequenceEqual(new long[] { 13, 14, 15 }),
                        "rejected mage restores that skill only across the batch boundary; both character upgrades complete");

                    LocalProgression.Execute("mage-restart-fixture", s =>
                    {
                        s.Economy.Server.SupportsMageEnhance = true;
                        s.MageSkills[1] = new();
                        s.MageSkills.Remove(3); s.Wallet[eCurrency.ArcaneKnowledge] = 10;
                        return true;
                    });
                    journal.Data.Inputs = new() { new() { Sequence = 16, Held = true, Command = mage }, new() { Sequence = 17, Held = true, Command = otherMage },
                        new() { Sequence = 18, Held = true, Command = health } };
                    journal.Data.NextInputSequence = 19; journal.Changed(); journal.Pump(true);
                    check(!EconomyBatchProgression.TryGetHeldPreview(out _, out _, out _, out _) && journal.Data.Inputs.Count == 2 &&
                        EconomyBatchProgression.HasPendingFailureNotice,
                        "a lost mage target on restart preserves independently affordable held inputs");
                    journal.Pump(true);
                    check(EconomyBatchProgression.TryGetHeldPreview(out count, out gold, out rubyCost, out knowledge) &&
                        count == 2 && gold == 50 && rubyCost == 0 && knowledge == 10 && EconomyBatchProgression.ResumeHeldInputs(),
                        "same-device recovery confirms the knowledge cost together with gold before resuming");
                    journal.Pump(true);
                    Set("_clientId", Id);
                    LocalProgression.Execute("mage-older-server", s => { s.Economy.Server.SupportsMageEnhance = false; return true; });
                    EconomyBatchProgression.ReceiveServerState(true); EconomyBatchProgression.ConfirmFullRefresh();
                    check(!EconomyBatchProgression.Available && EconomyBatchProgression.HasUnknownResult && journal.Data.Inputs.Count == 2,
                        "older server keeps a saved mage batch and blocks fallback spending");
                    LocalProgression.Execute("mage-capable-server", s => { s.Economy.Server.SupportsMageEnhance = true; return true; });
                    EconomyBatchProgression.ReceiveServerState(true); EconomyBatchProgression.ConfirmFullRefresh();
                    check(EconomyBatchProgression.SupportsMageEnhance && !EconomyBatchProgression.HasUnknownResult && journal.Data.Inputs.Count == 2,
                        "restored server capability resumes the same journal without restarting the app");
                    request.Commands = new() { mage, health };
                    journal.Data.InFlight = request;
                    journal.Data.InFlightInputs = request.Commands.Select((c, i) => new EconomyInput { Sequence = 19 + i, Command = c }).ToList();
                    journal.Data.Inputs.Add(new() { Sequence = 21, Command = mage, Held = true });
                    journal.Data.Inputs.Add(new() { Sequence = 22, Command = ruby, Held = true });
                    journal.Data.Inputs.Add(new() { Sequence = 23, Command = Hunt(5) });
                    journal.Data.NextInputSequence = 24;
                    journal.Changed(); journal.Pump(true);
                    string frozen = EconomyInputJournal.Hash(request);
                    LocalProgression.Execute("mage-rollback", s =>
                    { s.Economy.Server.SupportsMageEnhance = false; s.Economy.Server.MageEnhanceMode = MageEnhanceBatchMode.RecoveryOnly; return true; });
                    EconomyBatchProgression.ReceiveServerState(true); EconomyBatchProgression.ConfirmFullRefresh();
                    journal.Pump(true); Call("PublishDiscardedInputs");
                    var rollback = new EconomyInputJournal(path, LocalProgression.AccountKey).Data;
                    check(EconomyBatchProgression.Available && !EconomyBatchProgression.SupportsMageEnhance && !EconomyBatchProgression.CanStartSingleMageEnhance &&
                        rollback.InFlight.RequestId == request.RequestId && EconomyInputJournal.Hash(rollback.InFlight) == frozen &&
                        rollback.Inputs.Select(x => x.Sequence).SequenceEqual(new long[] { 18, 22, 23 }) && rollback.Inputs[1].Held,
                        "rollback preserves frozen mage identity, held ruby, live gold and hunt, and cancels only unsent mage inputs");
                    var knownFailed = new EconomyBatchReceiptDTO { Results = new()
                    {
                        new() { Kind = mage.Kind, Status = EconomyCommandStatus.Rejected, ErrorCode = Protocol.Message.Data.eErrorCode.UnsupportedProtocolVersion },
                        new() { Index = 1, Kind = health.Kind, Status = EconomyCommandStatus.Applied, AppliedCount = 1, SpentGold = 50 }
                    } };
                    Call("ResolveCompletedInputs", knownFailed, false);
                    journal.Pump(true); Call("PublishDiscardedInputs");
                    check(journal.Data.InFlight == null && journal.Data.Inputs.Select(x => x.Sequence).SequenceEqual(new long[] { 18, 22, 23 }) &&
                        !EconomyBatchProgression.CanStartSingleMageEnhance, "a terminal rollback rejection preserves independent inputs and the held-input confirmation");
                    request.RequestId = Guid.NewGuid().ToString("N");
                    journal.Data.InFlight = request;
                    journal.Data.InFlightInputs = request.Commands.Select((c, i) => new EconomyInput { Sequence = 24 + i, Command = c }).ToList();
                    journal.Data.NextInputSequence = 26; journal.Changed(); journal.Pump(true);
                    Set("_retryAt", float.MaxValue); Set("_recovered", false); Set("_sentThisSession", false);
                    check(EconomyBatchProgression.RecoverPending(_ => { }, previousSessionReplaced: true), "restart checks the original mixed batch");
                    var absent = EconomyBatchContractAcceptance.Fixture();
                    absent.Status = EconomyBatchStatus.NotFound; absent.RequestId = request.RequestId; absent.Receipt = null;
                    absent.EconomyRevision = LocalProgression.State.ServerEconomyRevision;
                    absent.CurrentState.EconomyBatchState = EconomyCopies.Copy(LocalProgression.State.Economy.Server);
                    absent.CurrentState.EconomyBatchState.NextSequence = request.Sequence;
                    absent.CurrentState.MainBattle.RunId = Id;
                    absent.CurrentState.MageTowerState = new() { Skills = new(), EquippedSkillIds = new[] { -1, -1, -1, -1, -1 } };
                    Call("ApplyResult", absent, true); journal.Pump(true);
                    var unexecuted = new EconomyInputJournal(path, LocalProgression.AccountKey).Data;
                    check(unexecuted.InFlight == null && unexecuted.AbandonedRequest?.RequestId == request.RequestId &&
                        EconomyInputJournal.Hash(unexecuted.AbandonedRequest) == EconomyInputJournal.Hash(request) &&
                        unexecuted.Inputs.Select(x => x.Sequence).SequenceEqual(new long[] { 18, 22, 23, 25 }) &&
                        unexecuted.Inputs.All(x => x.Held == (x.Command.Kind != EconomyCommandKind.Hunt)),
                        "restart NotFound archives the original ID and body, cancels only unexecuted mage and requires confirmation for independent spending");
                }
                finally { EconomyBatchProgression.InputCompleted -= Completed; EconomyBatchProgression.SpendingFailed -= Failed; }
            }
            finally
            {
                Call("ResetAccount"); Set("_clientId", previousClientId); NetworkManager.Instance = previousNetwork; UnityEngine.Object.DestroyImmediate(owner);
                foreach (string file in new[] { path, path + ".tmp", path + ".bak" }) if (File.Exists(file)) File.Delete(file);
            }
        }

        private static void CheckStorageRetry(Action<bool, string> check)
        {
            var core = typeof(EconomyBatchProgression);
            FieldInfo Field(string name) => core.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
            object Call(string name, params object[] args) => core.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
            void Set(string name, object value) => Field(name).SetValue(null, value);
            var previousNetwork = NetworkManager.Instance;
            var received = typeof(QuestManager).GetField("_received", BindingFlags.Static | BindingFlags.NonPublic);
            var source = typeof(QuestManager).GetField("_receivedSource", BindingFlags.Static | BindingFlags.NonPublic);
            var previousQuests = received.GetValue(null); var previousSource = source.GetValue(null);
            var owner = new GameObject("EconomyStorageRetryAcceptance"); owner.SetActive(false);
            string path = Path.Combine(Path.GetTempPath(), "economy-retry-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                Call("ResetAccount");
                var network = owner.AddComponent<NetworkManager>(); NetworkManager.Instance = network;
                typeof(NetworkManager).GetProperty("LoginState").SetValue(network, GameLoginState.Ready);
                LocalProgression.Execute("storage-retry-fixture", s =>
                {
                    var fixture = Fixture(); s.Economy = fixture.Economy; s.MainBattle = fixture.MainBattle; s.ServerEconomyRevision = 1;
                    s.AttackLevel = s.HealthLevel = s.RubyGoldLevel = s.RubyExpLevel = 0;
                    s.Wallet[eCurrency.Gold] = 1000000000; s.Wallet[eCurrency.Ruby] = 100;
                    s.HighestMainClear = 0x200020005; s.PendingRubyRequestId = null; s.PendingMainCompletion = null; return true;
                });
                var request = new OnEconomyBatchRequestDTO
                {
                    RequestId = Id, Generation = 1, Sequence = 1, ExpectedEconomyRevision = 1, AppliedRewardEpoch = 1,
                    Commands = new() { new() { Kind = EconomyCommandKind.GoldAttack, Mode = 1, CountLimit = 1, SpendLimit = 50 } }
                };
                string hash = EconomyInputJournal.Hash(request);
                var journal = new EconomyInputJournal(path, LocalProgression.AccountKey);
                journal.Data.Generation = 1; journal.Data.NextInputSequence = 2; journal.Data.InFlight = request;
                journal.Data.InFlightInputs.Add(new() { Sequence = 1, Command = EconomyCopies.Copy(request.Commands[0]) });
                journal.Changed(); journal.Pump(true);
                Set("_journal", journal); Set("_network", network); Set("_localGeneration", LocalProgression.AccountGeneration);
                Set("_networkGeneration", network.AccountGeneration); Set("_supported", true); Set("_recovered", true);
                Set("_nextHuntAt", float.MaxValue);
                var ordinary = NetworkManager.CreateError("Business", "storage failure", details: new ErrorResponseDTO { ErrorCode = Protocol.Message.Data.eErrorCode.StorageFailure });
                Call("FailRequest", ordinary);
                check(!EconomyBatchProgression.IsStorageRetryWaiting && !EconomyBatchProgression.CanAcceptGrowth,
                    "unclassified storage failure cannot accept more growth");
                var throttle = NetworkManager.CreateError("Business", "storage throttle", details: new ErrorResponseDTO
                { ErrorCode = Protocol.Message.Data.eErrorCode.StorageFailure, StorageThrottled = true, RetryAfterSeconds = 5 });
                float before = Time.realtimeSinceStartup;
                Call("FailRequest", throttle);
                check(EconomyBatchProgression.IsStorageRetryWaiting && EconomyBatchProgression.CanAcceptGrowth &&
                    (float)Field("_retryAt").GetValue(null) >= before + 5, "confirmed live throttle permits projection while honoring server cooldown");
                Call("SendQuery"); Call("SendBatch");
                check(!(bool)Field("_requestPending").GetValue(null) && (int)Field("_storageRetryRemaining").GetValue(null) == 3,
                    "neither query nor resubmission can send early or consume retry budget");
                for (int i = 0; i < 62; i++)
                    check(EconomyBatchProgression.TryQueueGold(true, 1, null, out _) == EconomyInputStatus.PendingSave, "throttled input remains ordered " + (i + 2));
                check(EconomyBatchProgression.TryQueueRuby(false, out _) == EconomyInputStatus.PendingSave &&
                    EconomyBatchProgression.GetProjection().RubyGoldLevel == 1 && LocalProgression.State.RubyGoldLevel == 0 &&
                    LocalProgression.Balance(eCurrency.Ruby) == 100, "ruby input projects during 429 without consuming ruby or applying the multiplier");
                check(EconomyBatchProgression.PendingSpendingCount == 64 && EconomyBatchProgression.TryQueueGold(true, 1, null, out _) == EconomyInputStatus.QueueFull &&
                    EconomyBatchProgression.GetProjection().AttackLevel == 63 && LocalProgression.State.AttackLevel == 0 && LocalProgression.Balance(eCurrency.Gold) == 1000000000 &&
                    EconomyInputJournal.Hash(journal.Data.InFlight) == hash, "429 inputs retain cap and sealed body without changing combat or actual gold");
                journal.Pump(true);
                var reopened = new EconomyInputJournal(path, LocalProgression.AccountKey);
                check(EconomyInputJournal.Hash(reopened.Data.InFlight) == hash && reopened.Data.Inputs.Count == 63 &&
                    reopened.Data.StorageRetryNotBeforeUtcMs > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    "process restart rehydrates original request, durable follow-up inputs and throttle deadline");
                Set("_journal", reopened); Set("_retryAt", 0f); Call("RestoreStorageRetryDeadline");
                check((float)Field("_retryAt").GetValue(null) > Time.realtimeSinceStartup && !(bool)Call("TryBeginRetrySend"),
                    "rehydrated request still cannot query before its durable cooldown");
                reopened.Data.InFlight.Generation = 2; Set("_retryAt", 0f); Call("RestoreStorageRetryDeadline");
                check((float)Field("_retryAt").GetValue(null) == 0, "old owner generation cannot apply a retained cooldown to another request");
                reopened.Data.InFlight.Generation = 1; Set("_journal", journal);
                var noDelay = NetworkManager.CreateError("Business", "storage throttle", details: new ErrorResponseDTO
                { ErrorCode = Protocol.Message.Data.eErrorCode.StorageFailure, StorageThrottled = true });
                for (int i = 1; i <= 3; i++)
                {
                    Set("_retryAt", 0f);
                    check((bool)Call("TryBeginRetrySend"), "bounded retry transmission " + i);
                    float retryStarted = Time.realtimeSinceStartup;
                    Call("FailRequest", noDelay);
                    float deadline = (float)Field("_retryAt").GetValue(null);
                    check(deadline >= retryStarted + Math.Min(30, 2 << i) &&
                        deadline <= Time.realtimeSinceStartup + Math.Min(30, 2 << i), "missing Retry-After backs off " + i);
                }
                check(!EconomyBatchProgression.IsStorageRetryWaiting && !EconomyBatchProgression.CanAcceptGrowth &&
                    !EconomyBatchProgression.TryResumeStorageRetry() && journal.Data.InFlight.RequestId == Id && journal.Data.Inputs.Count == 63,
                    "exhaustion preserves pending spending and manual confirmation cannot bypass cooldown");
                Set("_retryAt", 0f); journal.Changed();
                check(EconomyBatchProgression.TryResumeStorageRetry(), "one manual retry can resume after cooldown");
                // Pump above only starts this dirty journal write; this test never dispatches an SDK call.
                journal.Pump(true);
                check((bool)Call("TryBeginRetrySend") && (int)Field("_storageRetryRemaining").GetValue(null) == 0,
                    "manual confirmation grants exactly one further transmission");
                Call("FailRequest", noDelay);
                journal.Pump(true);
                Set("_journal", reopened); Set("_recovered", false); Set("_retryAt", float.MaxValue);
                int recoveryFailures = 0;
                check(EconomyBatchProgression.RecoverPending(ok => { if (!ok) recoveryFailures++; }, previousSessionReplaced: true), "restart begins by checking retained request");
                reopened.Pump(true); Call("FailRequest", throttle);
                check(recoveryFailures == 1 && !EconomyBatchProgression.IsStorageRetryWaiting && !EconomyBatchProgression.CanAcceptGrowth &&
                    reopened.Data.Inputs.All(x => x.Held) && EconomyInputJournal.Hash(reopened.Data.InFlight) == hash,
                    "restart throttle keeps spending held and completes failure for explicit reconfirmation");

                var response = EconomyBatchContractAcceptance.Fixture();
                response.RequestId = Id; response.EconomyRevision = 2;
                response.Receipt.RequestId = Id; response.Receipt.CommittedRevision = 2; response.Receipt.PayloadHash = hash;
                response.Receipt.Results = response.Receipt.Results.Take(1).ToList();
                response.CurrentState.Currency.Gold = 999999950;
                response.CurrentState.MainBattle.RunId = Id; response.CurrentState.EconomyBatchState.OwnerClientId = Id;
                response.Quests = new() { DailyPeriodKey = "2026-11-19", WeeklyPeriodKey = "2026-11-16", ServerTimeUtc = 1, Rows = new() };
                int completed = 0;
                void Completed(EconomyInputCompletion result) { if (result.Success) completed++; }
                EconomyBatchProgression.InputCompleted += Completed;
                try
                {
                    Set("_recovered", true); Set("_retryAt", 0f);
                    Call("ApplyResult", response, true);
                    check(completed == 1 && LocalProgression.State.AttackLevel == 1 && LocalProgression.Balance(eCurrency.Gold) == 999999950 &&
                        ReferenceEquals(received.GetValue(null), response.Quests) && reopened.Data.StorageRetryNotBeforeUtcMs == 0 &&
                        (float)Field("_retryAt").GetValue(null) == 0, "missing ACK recovers growth once and clears cooldown after applying optional quests");
                    reopened.Pump(true);
                    reopened.Data.InFlight = request; reopened.Data.InFlightInputs = new() { new() { Sequence = 1, Command = EconomyCopies.Copy(request.Commands[0]) } };
                    reopened.Changed(); reopened.Pump(true);
                    var existingQuests = received.GetValue(null);
                    response.Quests = new() { DailyPeriodKey = "2026-11-19", WeeklyPeriodKey = "2026-11-16", ServerTimeUtc = 2, Rows = new() };
                    Call("ApplyResult", response, true);
                    check(completed == 1 && LocalProgression.State.AttackLevel == 1 && LocalProgression.Balance(eCurrency.Gold) == 999999950 &&
                        ReferenceEquals(received.GetValue(null), existingQuests), "already committed receipt neither debits twice nor repeats callbacks or quest UI");
                    check(!(bool)Call("Owns", LocalProgression.AccountGeneration, network.AccountGeneration, Id), "late ACK loses ownership after its journal entry is cleared");
                    reopened.Pump(true);
                }
                finally { EconomyBatchProgression.InputCompleted -= Completed; }
            }
            finally
            {
                Call("ResetAccount"); NetworkManager.Instance = previousNetwork; UnityEngine.Object.DestroyImmediate(owner);
                received.SetValue(null, previousQuests); source.SetValue(null, previousSource);
                foreach (string file in new[] { path, path + ".tmp", path + ".bak" }) if (File.Exists(file)) File.Delete(file);
            }
        }

        private static void CheckIndependentGrowthRecovery(Action<bool, string> check)
        {
            var core = typeof(EconomyBatchProgression);
            object Call(string name, params object[] args) => core.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
            void Set(string name, object value) => core.GetField(name, BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, value);
            var previousNetwork = NetworkManager.Instance;
            var owner = new GameObject("IndependentGrowthRecoveryAcceptance"); owner.SetActive(false);
            string path = Path.Combine(Path.GetTempPath(), "independent-growth-" + Guid.NewGuid().ToString("N") + ".json");
            var completions = new List<EconomyInputCompletion>();
            void Completed(EconomyInputCompletion result) => completions.Add(result);
            try
            {
                Call("ResetAccount");
                var network = owner.AddComponent<NetworkManager>(); NetworkManager.Instance = network;
                typeof(NetworkManager).GetProperty("LoginState").SetValue(network, GameLoginState.Ready);
                var (request, response) = EconomyBatchContractAcceptance.IndependentGrowthFixture();
                response.Replayed = true;
                response.CurrentState.EconomyBatchState.IndependentGrowthFailures = false;
                LocalProgression.Execute("independent-growth-fixture", s =>
                {
                    var fixture = Fixture(); s.Economy = fixture.Economy; s.MainBattle = fixture.MainBattle;
                    s.ServerEconomyRevision = request.ExpectedEconomyRevision; s.MainBattle.RunId = request.RequestId;
                    s.AttackLevel = s.HealthLevel = s.RubyGoldLevel = s.RubyExpLevel = 0;
                    s.Wallet[eCurrency.Gold] = 1000; s.Wallet[eCurrency.Ruby] = 100;
                    s.Economy.Hunts.Add(EconomyCopies.Copy(request.Commands[7])); return true;
                });
                EconomyInput Input(long sequence, int index, bool held = false) => new()
                { Sequence = sequence, Held = held, Command = EconomyCopies.Copy(request.Commands[index]) };
                var journal = new EconomyInputJournal(path, LocalProgression.AccountKey);
                journal.Data.Generation = 1; journal.Data.NextInputSequence = 14; journal.Data.InFlight = request;
                journal.Data.InFlightInputs = request.Commands.Select((_, i) => Input(i + 1, i)).ToList();
                journal.Data.Inputs = new() { Input(9, 3, true), Input(10, 2, true), Input(11, 6, true), Input(12, 5, true), Input(13, 7) };
                journal.Data.Inputs[4].Command.TotalKills[0] = new() { MonsterType = Protocol.Message.Data.eMonsterType.MON_GOBLIN, Count = 5 };
                journal.Changed(); journal.Pump(true);
                string beforeReceipt = File.ReadAllText(path);
                journal = new EconomyInputJournal(path, LocalProgression.AccountKey);
                Set("_journal", journal); Set("_network", network); Set("_localGeneration", LocalProgression.AccountGeneration);
                Set("_networkGeneration", network.AccountGeneration); Set("_supported", true); Set("_recovered", true);
                EconomyBatchProgression.InputCompleted += Completed;
                Call("ApplyResult", response, true);
                check(!EconomyBatchProgression.HasUnknownResult && LocalProgression.State.AttackLevel == 1 && LocalProgression.State.HealthLevel == 1 &&
                    LocalProgression.State.RubyGoldLevel == 0 && LocalProgression.State.RubyExpLevel == 1 &&
                    LocalProgression.Balance(eCurrency.Gold) == 930 && LocalProgression.Balance(eCurrency.Ruby) == 80 &&
                    LocalProgression.State.MainBattle.AcceptedKills[Monster] == 3,
                    "recovered partial receipt applies confirmed prefix, independent spending, and hunt once");
                check(completions.Select(x => x.Sequence).SequenceEqual(new long[] { 1, 3, 6 }) && completions.All(x => x.Success),
                    "partial result publishes only successes before journal rewrite is durable");
                journal.Pump(true); Call("PublishDiscardedInputs");
                var saved = new EconomyInputJournal(path, LocalProgression.AccountKey).Data;
                check(saved.InFlight == null && saved.Inputs.Select(x => x.Sequence).SequenceEqual(new long[] { 10, 12, 13 }) &&
                    saved.Inputs[0].Held && saved.Inputs[1].Held && !saved.Inputs[2].Held &&
                    completions.Where(x => !x.Success).Select(x => x.Sequence).SequenceEqual(new long[] { 2, 4, 5, 7, 9, 11 }),
                    "journal recovery cancels only failed targets, preserving held growth and a later hunt");

                // Simulate a restart after confirmed state was saved but before the journal was cleared.
                File.WriteAllText(path, beforeReceipt);
                journal = new EconomyInputJournal(path, LocalProgression.AccountKey);
                Set("_journal", journal);
                completions.Clear();
                Call("ApplyResult", response, true);
                journal.Pump(true); Call("PublishDiscardedInputs");
                check(journal.Data.InFlight == null && journal.Data.Inputs.Select(x => x.Sequence).SequenceEqual(new long[] { 10, 12, 13 }) &&
                    completions.Count == 6 && completions.All(x => !x.Success) &&
                    LocalProgression.Balance(eCurrency.Gold) == 930 && LocalProgression.Balance(eCurrency.Ruby) == 80,
                    "restarting with a saved partial result clears only its failed inputs without applying success twice");

                long healthCost = BalanceMath.GoldTotal(1, 1), expCost = BalanceMath.RubyCost(1).Value;
                LocalProgression.Execute("independent-growth-held-change", s =>
                {
                    s.RubyGoldLevel = s.BestRubyGoldLevel = 1; s.RubyGoldSpent = 20;
                    s.Economy.Server.RewardEpochs[1].GoldLevel = 1;
                    s.Wallet[eCurrency.Gold] = healthCost; s.Wallet[eCurrency.Ruby] = expCost; return true;
                });
                journal.Data.Inputs = new() { Input(14, 0, true), Input(15, 1, true), Input(16, 4, true),
                    Input(17, 6, true), Input(18, 2, true), Input(19, 5, true) };
                journal.Data.Inputs[2].Command.SpendLimit = 20;
                journal.Data.Inputs[4].Command.SpendLimit = healthCost; journal.Data.Inputs[5].Command.SpendLimit = expCost;
                journal.Data.NextInputSequence = 20; journal.Changed(); journal.Pump(true);
                check(!EconomyBatchProgression.TryGetHeldPreview(out _, out _, out _, out _) &&
                    journal.Data.Inputs.Select(x => x.Sequence).SequenceEqual(new long[] { 18, 19 }),
                    "held reconfirmation prunes unaffordable quotes and their same-target dependents across both shared wallets");
                journal.Pump(true); Call("PublishDiscardedInputs");
                check(EconomyBatchProgression.TryGetHeldPreview(out int count, out long gold, out long ruby, out _) &&
                    count == 2 && gold == healthCost && ruby == expCost && EconomyBatchProgression.ResumeHeldInputs(),
                    "remaining held gold and ruby are requoted against the restored shared balances and require confirmation");
                journal.Pump(true); Call("SealBatch"); journal.Pump(true);
                check(!journal.Data.InFlight.IndependentGrowthFailures && journal.Data.InFlight.AcknowledgedRequestId == request.RequestId,
                    "next batch uses current rollback capability while preserving the partial receipt acknowledgement");
            }
            finally
            {
                EconomyBatchProgression.InputCompleted -= Completed;
                Call("ResetAccount"); NetworkManager.Instance = previousNetwork; UnityEngine.Object.DestroyImmediate(owner);
                foreach (string file in new[] { path, path + ".tmp", path + ".bak" }) if (File.Exists(file)) File.Delete(file);
            }
        }

        private static void CheckSparseMageProjection(Action<bool, string> check)
        {
            var state = Fixture();
            var tower = new MageTowerStateDTO { Skills = new(), EquippedSkillIds = new[] { 0, 32, -1, 10, 999 } };
            foreach (int id in new[] { 0, 6, 8, 10, 32, 999 })
                tower.Skills.Add(new() { SkillId = id, Fragments = 100000 + id, KnowledgeSpent = id });
            NetworkManager.ValidateMageTower(tower);
            UserManager.ApplyMageTower(state, tower);
            check(state.MageSlots.SequenceEqual(tower.EquippedSkillIds) && state.MageSkills.Count == 6 &&
                tower.Skills.All(x => state.MageSkills[x.SkillId].Spent == x.KnowledgeSpent &&
                    state.MageSkills[x.SkillId].Fragments == x.Fragments), "stored IDs and empty slots survive account import");
            state.Wallet[eCurrency.ArcaneKnowledge] = 30;
            var enhance = EconomyCommandKind.MageEnhance;
            var awaken = EconomyCommandKind.MageAwakening;
            var preview = EconomyProjectionMath.Calculate(state, new EconomyCommandDTO[]
            {
                new() { Kind = enhance, SkillId = 32, Mode = 1, CountLimit = 1, SpendLimit = 10 },
                new() { Kind = awaken, SkillId = 999, Mode = 1, CountLimit = 1, SpendLimit = 1 }
            });
            check(preview.Valid && preview.Level(enhance, 0) == 0 && preview.Level(enhance, 32) == 1 &&
                preview.Level(awaken, 999) == 1 && preview.Fragments(999) == 100998 && preview.ArcaneKnowledge == 20 &&
                state.MageSkills[999].Fragments == 100999 && state.MageSkills[32].Enhance == 0,
                "saved sparse commands project independently without mutating confirmed ownership");
            foreach (int id in new[] { -1, 6, 8, 10, 32, 999, 1000 })
            {
                bool available = (id is 10 or 32 or 999) && KingdomIdle.MageTower.MageSkillRules.IsAvailable(id);
                check((EconomyProjectionMath.Quote(preview, enhance, 1, id) != null) == available &&
                    (EconomyProjectionMath.Quote(preview, awaken, 1, id) != null) == available,
                    "new quotes require registration and ownership " + id);
            }
        }

        private static void CheckQuestAwakeningProjection(Action<bool, string> check)
        {
            var state = Fixture();
            state.Wallet[eCurrency.AncientCoin] = 30;
            state.MageSkills[0] = new() { Awaken = 8, Fragments = 19 };
            state.Economy.Server.QuestGoldPreview = new() { BaseAmount = 48.5m, UsesRubyMultiplier = true };
            state.Economy.Server.GoldRemainderMicros = 700000;
            var claim = new EconomyCommandDTO
            {
                Kind = EconomyCommandKind.QuestClaim,
                QuestClaim = new() { Targets = new() { new() { QuestId = 123, PeriodKey = "permanent" } } }
            };
            QuestRowDTO FindRow(QuestClaimTargetDTO target) => new()
            {
                QuestId = target.QuestId, PeriodKey = target.PeriodKey, State = Protocol.Message.Dto.QuestRowState.Claimable,
                Rewards = new()
                {
                    new() { Kind = RewardKind.Currency, CurrencyType = Protocol.Message.Data.eCurrency.Gold, IsDynamicGold = true },
                    new() { Kind = RewardKind.Currency, CurrencyType = Protocol.Message.Data.eCurrency.AncientCoin, Amount = 20 },
                    new() { Kind = RewardKind.Currency, CurrencyType = Protocol.Message.Data.eCurrency.ArcaneKnowledge, Amount = 10 }
                }
            };
            EconomyProjection Calculate(params EconomyCommandDTO[] commands) =>
                EconomyProjectionMath.Calculate(state, commands, questRow: FindRow);
            var ruby = EconomyProjectionMath.Quote(Calculate(), EconomyCommandKind.RubyGold, 1);
            var awake = EconomyProjectionMath.Quote(Calculate(), EconomyCommandKind.MageAwakening, 1, skillId: 0);
            var next = Calculate(ruby, claim, awake);
            var second = EconomyProjectionMath.Quote(next, EconomyCommandKind.MageAwakening, 1, skillId: 0);
            var gold = EconomyProjectionMath.Quote(next, EconomyCommandKind.GoldAttack, 1);
            var mage = EconomyProjectionMath.Quote(next, EconomyCommandKind.MageEnhance, 1, skillId: 0);
            check(next.Valid && next.Gold == 50 && next.Balance(eCurrency.AncientCoin) == 50 && next.ArcaneKnowledge == 10 &&
                awake.SpendLimit == 9 && second.SpendLimit == 10 && gold.SpendLimit == 50 && mage.SpendLimit == 10,
                "ordered quest and ruby inputs fund growth and successive awakening uses the projected fragment quote");
            var projected = Calculate(ruby, claim, awake, second, gold, mage);
            check(projected.Valid && projected.Level(awake.Kind, 0) == 10 && projected.Fragments(0) == 0 &&
                EconomyProjectionMath.Quote(projected, awake.Kind, 1, skillId: 0) == null &&
                projected.Gold == 0 && projected.ArcaneKnowledge == 0 && state.Wallet[eCurrency.Gold] == 0 &&
                state.MageSkills[0].Awaken == 8 && state.MageSkills[0].Fragments == 19 && !state.MageSkills[0].BloomEnabled,
                "the shared preview caps awakening and leaves confirmed combat, fragments and wallet alone");
            var noReward = EconomyProjectionMath.Calculate(state, new[] { claim, gold, mage, awake }, allowUnavailable: true);
            check(noReward.Valid && noReward.Gold == 0 && noReward.AttackLevel == 0 && noReward.Level(mage.Kind, 0) == 0 &&
                noReward.Level(awake.Kind, 0) == 9 && noReward.Balance(eCurrency.AncientCoin) == 30,
                "unavailable rewards remove previews for unfunded growth and preserve independently affordable commands");
        }

        private static ProgressionState Fixture() => new()
        {
            ServerEconomyRevision = 1, Wallet = new() { [eCurrency.Gold] = 0, [eCurrency.Ruby] = 100 },
            MainBattle = new() { RunId = Id, Stage = (long)eStage.Stage1_1 },
            Economy = new() { Server = new() { Version = 1, OwnerClientId = Id, Generation = 1, NextSequence = 1, RewardEpoch = 1, RewardEpochs = new() { new() { Id = 1 } } } }
        };
        private static EconomyCommandDTO Hunt(short count) => new()
        {
            Kind = EconomyCommandKind.Hunt, RewardEpoch = 1, MainRunId = Id, Stage = Protocol.Message.Data.eStage.Stage1_1,
            TotalKills = new() { new() { MonsterType = (Protocol.Message.Data.eMonsterType)Monster, Count = count } }
        };
        private static EconomyBatchStateDTO NextMetadata(ProgressionState s)
        {
            var result = EconomyCopies.Copy(s.Economy.Server); result.RewardEpoch = 2;
            result.RewardEpochs = new() { new() { Id = 1 }, new() { Id = 2, GoldLevel = 1 } };
            return result;
        }
    }
}
#endif
