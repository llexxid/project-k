#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;
using System.Collections.Generic;
using System.Linq;
using Core.Stage;
using Core.Stage.Action;
using KingdomIdle.Balance;
using KingdomIdle.OfflineRewards;
using Scripts.Core.Manager;
using Scripts.Core.Utils;
using Scripts.Monster;
using UnityEngine;
using StageMonster = Scripts.Monster.Monster;

namespace Scripts.Core
{
    public static class StageProgressionAcceptance
    {
        public static object Run()
        {
            var checks = new List<string>();
            void Check(bool valid, string name)
            { if (!valid) throw new InvalidOperationException("Stage acceptance: " + name); checks.Add(name); }
            foreach (var type in new[] { eStageType.Main, eStageType.GoldDungeon, eStageType.RubyDungeon })
                for (int chapter = 1; chapter <= 3; chapter++)
                    Check((long)StageParser.MakeStage(type, chapter) == (0x200000001L | ((long)type << 28) | ((long)chapter << 16)), $"preserve ID {type}/{chapter}");
            MainStageRule.GetNextWave(StageParser.MakeStage(eStageType.Main, 3, 11), out var next);
            Check(next == StageParser.MakeStage(eStageType.Main, 4), "3 boss enters 4-1");
            foreach (int chapter in new[] { 4, 5, 6, 99, 4095, 4096, 10000, 1000000 })
            {
                var id = StageParser.MakeStage(eStageType.Main, chapter, 11);
                MainStageRule.GetNextWave(id, out next);
                Check(StageParser.GetStageNumber(next) == chapter + 1 && StageParser.GetStageType(next) == eStageType.Main && StageParser.GetWaveNumber(next) == 1, $"chapter boundary {chapter}");
                var record = StageCatalogRules.Get(eStageType.Main, chapter);
                var template = StageCatalogRules.Get(eStageType.Main, (chapter - 1) % 3 + 1);
                Check(record.MonsterEntries.Select(x => x.MonsterType).SequenceEqual(template.MonsterEntries.Select(x => x.MonsterType)), $"theme rotation {chapter}");
                var numbers = record.MonsterEntries[0].Combat.Numbers;
                Check(numbers.HP > 0 && numbers.Attack > 0 && numbers.Gold > 0 && numbers.Experience > 0, $"valid late-game stats {chapter}");
                var plan = OfflineRewardCalculator.CreatePlan(TimeSpan.FromHours(1), (long)record.Id, 30);
                Check(plan.estimatedKillCount == 1080, $"offline progression {chapter}");
            }
            for (int chapter = 1; chapter <= 3; chapter++)
                for (int wave = 1; wave <= 11; wave++)
                    Check(StageCatalogRules.MainEnemy(chapter, wave).HP == BalanceMath.MainEnemy(chapter, wave).HP, $"opening HP preserved {chapter}-{wave}");
            for (int chapter = 4; chapter <= 100; chapter++)
                Check(StageCatalogRules.MainEnemy(chapter, 10).HP > StageCatalogRules.MainEnemy(chapter - 1, 10).HP, $"continuous growth {chapter}");
            foreach (string flow in new[] { "GoldClear", "RubyClear" })
                Check(StageCatalogRules.Database.TryGetKillCountFlow(flow, out var record) && record.DefeatAction == eStageFlowAction.AwaitDefeatChoice, $"timed defeat result {flow}");
            Check(StageCatalogRules.Get(eStageType.Main, 257, 5).MonsterEntries
                .Single(x => x.MonsterType == eMonsterType.GOBLIN_SHAMAN).Combat.Numbers.Attack == 12789,
                "257-5 shaman attack matches server");
            Check(StageCatalogRules.Get(eStageType.Main, 320, 9).MonsterEntries
                .Single(x => x.MonsterType == eMonsterType.GOBLIN_BOMBER).Combat.Numbers.Attack == 19474,
                "320-9 bomber attack matches server");
            CheckEndlessFields(Check);
            CheckRepeatSession(Check);
            return new { passed = true, count = checks.Count, checks };
        }

        private static void CheckEndlessFields(Action<bool, string> check)
        {
            var provider = new StageDefinitionProvider(StageCatalogRules.Database);
            var fields = new HashSet<string>();
            int[] counts = { 3, 6, 8, 10, 12, 14, 16, 18, 20, 24 };
            int[,] starts = { { 1, 4 }, { 2, 5 }, { 3, 4 } };
            for (int chapter = 1; chapter <= 21; chapter++)
            {
                int theme = (chapter - 1) % 3;
                StageDefinition previous = null;
                for (int wave = 1; wave <= 11; wave++)
                {
                    var id = StageParser.MakeStage(eStageType.Main, chapter, wave);
                    if (!provider.TryGet(id, out var stage) ||
                        !provider.TryGet(StageParser.MakeStage(eStageType.Main, theme + 1, wave), out var template))
                        throw new InvalidOperationException($"Missing stage {chapter}-{wave}");
                    if (previous != null && StageManager.CanChainMainWaves(previous, stage) != (wave < 11))
                        throw new InvalidOperationException($"Unexpected server wait boundary {chapter}-{wave}");
                    if (wave == 5 && chapter <= 6)
                    {
                        var state = new ProgressionState
                        {
                            Realm = new Protocol.Message.Dto.RealmStateDTO { Version = 3 },
                            HighestMainClear = (long)stage.Id, MainStage = (long)previous.Id,
                            CycleFrontierStage = (long)previous.Id
                        };
                        check(StageManager.UnlocksMainContent(previous, stage, state) == (chapter <= 5),
                            $"New cycle waits only at a new preset unlock {chapter}-5");
                        state.CycleFrontierStage = (long)stage.Id;
                        check(!StageManager.UnlocksMainContent(previous, stage, state),
                            $"Confirmed cycle unlock permits chaining {chapter}-5");
                        state.CycleFrontierStage = state.MainStage;
                        state.Realm.Version = 2;
                        check(!StageManager.UnlocksMainContent(previous, stage, state),
                            $"Legacy progression keeps its original wait policy {chapter}-5");
                    }
                    previous = stage;
                    var encounter = stage.Encounter;
                    var pool = template.Encounter.EnvironmentPoolId;
                    bool special = chapter > 3 && (wave == 4 || wave == 8);
                    if (special)
                    {
                        int slot = 1 + (starts[theme, wave == 4 ? 0 : 1] - 1 + (chapter - 4) / 3) % 5;
                        string expected = pool.Replace("/Main", $"_Special_{slot:00}");
                        check(encounter.FixedPresetId == expected && encounter.EnvironmentPoolId == pool.Replace("/Main", "/Special"),
                            $"special field {chapter}-{wave} {expected}");
                        fields.Add(expected);
                    }
                    else if (!string.IsNullOrEmpty(encounter.FixedPresetId) || encounter.EnvironmentPoolId != pool)
                        throw new InvalidOperationException($"Changed ordinary or boss field {chapter}-{wave}");
                    if (wave < 11 && (stage.MonsterEntries.Sum(x => x.Count) != counts[wave - 1] ||
                        !stage.MonsterEntries.Select(x => (x.MonsterType, x.Count)).SequenceEqual(template.MonsterEntries.Select(x => (x.MonsterType, x.Count)))))
                        throw new InvalidOperationException($"Changed monster order or count {chapter}-{wave}");
                    if (chapter > 3 && wave == 11)
                        check(encounter.FirstClear.AncientCoins == 100 && encounter.FirstClear.ClassFragments == 40,
                            $"preserve first boss rewards {chapter}");
                }
            }
            check(fields.Count == 15, "all fifteen special fields rotate and wrap");
        }

        private static void CheckRepeatSession(Action<bool, string> check)
        {
            var owner = new GameObject("RepeatSessionAcceptance") { hideFlags = HideFlags.HideAndDontSave };
            owner.SetActive(false);
            try
            {
                var spawner = owner.AddComponent<MonsterSpawner>();
                var monster = owner.AddComponent<StageMonster>();
                var provider = new StageDefinitionProvider(StageCatalogRules.Database);
                if (!provider.TryGet(eStage.Stage1_1, out var definition))
                    throw new InvalidOperationException("Repeat acceptance requires stage 1-1.");
                var session = new StageSession(definition, new MainStageRule(), spawner)
                {
                    UsesMainWaveBatch = true,
                    IsRepeatHunt = true
                };
                string runId = session.RunId;
                var controller = session.SpawnController;
                StageActionSequence Sequence() => new(new StageActionContext(session, controller, null, null),
                    Array.Empty<StageActionTask>());
                int results = 0;
                session.OnResultProduced += (_, _) => results++;
                session.Enter(Sequence());
                for (int set = 1; set <= 3; set++)
                {
                    check(session.SetGeneration == set, $"set {set} has its own local generation");
                    check(session.RegisterMonster(monster), $"set {set} accepts the same pooled monster");
                    session.CompleteSpawning();
                    monster.OnDead();
                    session.Tick(0f, 0f);
                    check(session.IsCleared && results == set && session.TotalKillCount == 1 && session.LastKillSequence == set,
                        $"set {set} records its kill exactly once and advances the session sequence");
                    if (set == 3) break;
                    check(session.RestartHunt(Sequence()) && session.RunId == runId &&
                        ReferenceEquals(session.SpawnController, controller) && session.TotalKillCount == 0 &&
                        session.LastKillSequence == set && !session.IsCleared && !session.HasPendingResult,
                        $"set {set} resets wave counters and retains the session, spawn controller and kill sequence");
                }
                session.Exit();

                BattleEconomy.OnAccountOpened(0);
                try
                {
                    var state = new ProgressionState { Realm = new Protocol.Message.Dto.RealmStateDTO(), ActiveBattleId = runId };
                    session.UsesMainWaveBatch = false;
                    BattleEconomy.Tick(10);
                    check(BattleEconomy.ApplyConfirmedClear(state,session) && state.OfflineKpm == 6m,
                        "first 1-1 kill in ten seconds yields 6 KPM");
                    state.ReincarnationCount++;
                    state.LastClearedBattle = null;
                    BattleEconomy.Tick(50);
                    check(BattleEconomy.ApplyConfirmedClear(state,session) && state.OfflineKpm == 1m,
                        "post-rebirth 1-1 uses only this cycle's samples");
                }
                finally { BattleEconomy.OnAccountOpened(0); }
            }
            finally { UnityEngine.Object.DestroyImmediate(owner); }
        }
    }
}
#endif
