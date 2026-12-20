using System;
using System.IO;
using KingdomIdle.Balance;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace KingdomIdle.UGUI.Editor
{
    /// <summary>실계정 없이 실제 프리팹 입력 경로를 검사하고 원래 편집 씬으로 돌아간다.</summary>
    [InitializeOnLoad]
    public static class BronzeUiPlayAcceptance
    {
        private const string Active = "BronzeUiPlayAcceptance.Active";
        private const string Previous = "BronzeUiPlayAcceptance.PreviousScenes";
        private const string OutputKey = "BronzeUiPlayAcceptance.Output";
        private const string Failed = "BronzeUiPlayAcceptance.Failed";
        private const string ModeKey = "BronzeUiPlayAcceptance.Mode";
        private static System.Collections.IEnumerator _lootLifetime;
        private static readonly System.Collections.Generic.Stack<System.Collections.IEnumerator> Routines = new();
        private static CustomYieldInstruction _wait;
        [Serializable] private sealed class Scenes { public SceneSetup[] items; }

        static BronzeUiPlayAcceptance() => EditorApplication.playModeStateChanged += OnState;

        [MenuItem("KingdomIdle/UGUI/청동 원정대/격리 퀘스트 입력 검사")]
        public static void Run() => Start("quest");

        [MenuItem("KingdomIdle/UGUI/청동 원정대/격리 오프라인 광고 지급 오류 검사")]
        public static void RunOfflineFailureRecovery() => Start("offline-failure");

        [MenuItem("KingdomIdle/UGUI/청동 원정대/격리 퀘스트 지급 오류 검사")]
        public static void RunQuestFailureRecovery() => Start("quest-failure");

        [MenuItem("KingdomIdle/UGUI/청동 원정대/격리 장비·상점 통신 복구 검사")]
        public static void RunCommerceFailureRecovery() => Start("commerce-failure");

        public static void RunAllRequestFailureRecovery() => Start("all-request-failure");
        public static void RunQuestEconomy() => Start("quest-economy");

        [MenuItem("KingdomIdle/UGUI/격리 패치노트 및 공지 검사")]
        public static void RunNotices() => Start("notices");

        public static void RunProgression() => Start("progression");

        // Compile the non-editor Android branches without changing project settings or packaging a release.
        public static void RunAndroidProgression()
        {
            string folder = Path.Combine(Environment.GetEnvironmentVariable("BRONZE_UI_QA_OUTPUT"), "android-scripts");
            Directory.CreateDirectory(folder);
            var settings = new UnityEditor.Build.Player.ScriptCompilationSettings
            {
                target = BuildTarget.Android, group = BuildTargetGroup.Android
            };
            var result = UnityEditor.Build.Player.PlayerBuildInterface.CompilePlayerScripts(settings,folder);
            if (result.assemblies == null || !File.Exists(Path.Combine(folder,"Assembly-CSharp.dll")))
                throw new InvalidOperationException("Android player assembly missing.");
            Debug.Log("Android player scripts passed.");
            RunProgression();
        }

        [MenuItem("KingdomIdle/UGUI/청동 원정대/격리 획득 알림 검사")]
        public static void RunLootFeed() => Start("loot-feed");

        [MenuItem("KingdomIdle/UGUI/청동 원정대/격리 UI 시뮬레이션 검사")]
        public static void RunUiSimulation() => Start("ui-simulation");

        [MenuItem("KingdomIdle/UGUI/청동 원정대/격리 획득 알림 Game View 미리보기")]
        public static void RunUiPreview() => Start("ui-preview");

        // 실제 프리팹도 갱신한 뒤 획득 알림 관련 검사만 실행한다.
        public static void RunCompactLootFeed()
        {
            LootFeedPreparation.Prepare();
            Start("compact-loot");
        }

        public static void PrepareLootFeed()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before preparing Loot Feed prefabs.");
            F.Init();
            F.Catalog = AssetDatabase.LoadAssetAtPath<UIViewCatalog>(PrefabGenUtil.CatalogPath);
            if (F.Catalog == null) throw new InvalidOperationException("UI catalog is missing.");
            SettingsRevisionBuilder.Generate();
            LootFeedPreparation.Prepare();
            MagePolishPreparation.BakeAuthoredGlyphs();
            AssetDatabase.SaveAssets();
            Debug.Log("LOOT FEED PREFABS AND GLYPHS PREPARED");
        }

        private static void Start(string mode)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before the isolated acceptance run.");
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("Save the edited scenes before the isolated acceptance run.");
            string output = Environment.GetEnvironmentVariable("BRONZE_UI_QA_OUTPUT");
            if (string.IsNullOrWhiteSpace(output)) output = Path.Combine(Path.GetTempPath(), "KingdomIdle-BronzeUiQA");
            output = Path.GetFullPath(output);
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (output.StartsWith(project, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(output.TrimEnd(Path.DirectorySeparatorChar), project.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("QA output must be outside the project.");
            Directory.CreateDirectory(output);
            if (mode == "ui-preview") File.Delete(Path.Combine(output, "preview-stop.txt"));
            SessionState.SetString(OutputKey, output);
            SessionState.SetString(ModeKey, mode);
            SessionState.SetString(Previous, JsonUtility.ToJson(new Scenes { items = EditorSceneManager.GetSceneManagerSetup() }));
            SessionState.SetBool(Failed, false);
            if (mode == "progression") SaveSimulationReport("growth-density", GrowthQuestDensityAcceptance.Validate());
            if (mode == "ui-simulation")
            {
                SaveSimulationReport("common-ui", BronzeUiAcceptance.Run());
                SaveSimulationReport("equipment-grid", BronzeEquipmentGridAcceptance.Run());
            }
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetBool(Active, true);
            EditorApplication.isPlaying = true;
        }

        private static void OnState(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(Active, false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                EditorApplication.delayCall += () =>
                {
                    bool offlineFailure = SessionState.GetString(ModeKey, "quest") == "offline-failure";
                    bool questFailure = SessionState.GetString(ModeKey, "quest") == "quest-failure";
                    bool allRequests = SessionState.GetString(ModeKey, "quest") == "all-request-failure";
                    bool commerceFailure = allRequests || SessionState.GetString(ModeKey, "quest") == "commerce-failure";
                    bool loot = SessionState.GetString(ModeKey, "quest") == "loot-feed";
                    bool simulation = SessionState.GetString(ModeKey, "quest") == "ui-simulation";
                    bool preview = SessionState.GetString(ModeKey, "quest") == "ui-preview";
                    bool compactLoot = SessionState.GetString(ModeKey, "quest") == "compact-loot";
                    bool questEconomy = SessionState.GetString(ModeKey, "quest") == "quest-economy";
                    bool awaitingLifetime = false;
                    string filePrefix = compactLoot ? "compact-loot" : preview ? "ui-preview" : simulation ? "ui-simulation" : loot ? "loot-feed-play" : commerceFailure ? "commerce-failure-recovery-play" : offlineFailure ? "offline-failure-recovery-play" : questFailure ? "quest-failure-recovery-play" : "quest-play";
                    try
                    {
                        if (LocalProgression.IsReady)
                            throw new InvalidOperationException("The empty test scene unexpectedly opened a profile.");
                        if (SessionState.GetString(ModeKey, "") == "progression")
                        {
                            filePrefix = "progression";
                            SaveSimulationReport("cycle-tutorial", ServerTutorialAcceptance.Run());
                            SaveSimulationReport("stage-variation", Scripts.Core.StageProgressionAcceptance.Run());
                            SaveSimulationReport("raid", KingdomIdle.Raid.CrownRaidAcceptance.Run());
                            SaveSimulationReport("rebirth", ServerReincarnationAcceptance.Run());
                            SaveSimulationReport("ruby", new { checks = RubyServerAcceptance.Run(), passed = true });
                            SaveSimulationReport("dungeon", ServerDungeonAcceptance.Run());
                            SaveSimulationReport("progression-ui", EconomyGrowthUiAcceptance.RunProgressionPreview(SessionState.GetString(OutputKey, "")));
                            SaveSimulationReport("inventory-items", InventoryCurrencyAcceptance.Run());
                            _lootLifetime = CheckMainFields();
                            Routines.Push(_lootLifetime);
                            EditorApplication.update += TickLootLifetime;
                            awaitingLifetime = true;
                            return;
                        }
                        if (SessionState.GetString(ModeKey, "") == "notices")
                        {
                            filePrefix = "notices";
                            NoticePopupAcceptance.RunBatch();
                            return;
                        }
                        if (questEconomy)
                        {
                            RunQuestEconomyChecks();
                            return;
                        }
                        if (compactLoot)
                        {
                            SaveSimulationReport("loot-feed-regression", RunLootChecks());
                            SaveSimulationReport("loot-feed-motion", LootFeedMotionAcceptance.Run());
                            SaveSimulationReport("loot-feed-simulation", LootFeedAcceptance.RunSimulation(SessionState.GetString(OutputKey, "")));
                            _lootLifetime = LootFeedAcceptance.VerifyUnscaledLifetime(report => SaveSimulationReport("loot-feed-lifetime", report));
                            Routines.Push(_lootLifetime);
                            EditorApplication.update += TickLootLifetime;
                            awaitingLifetime = true;
                            return;
                        }
                        if (preview)
                        {
                            _lootLifetime = LootFeedAcceptance.Preview(SessionState.GetString(OutputKey, ""));
                            Routines.Push(_lootLifetime);
                            EditorApplication.update += TickLootLifetime;
                            awaitingLifetime = true;
                            return;
                        }
                        if (simulation)
                        {
                            RunUiSimulationChecks();
                            _lootLifetime = RunUiSimulationTiming();
                            Routines.Push(_lootLifetime);
                            EditorApplication.update += TickLootLifetime;
                            awaitingLifetime = true;
                            return;
                        }
                        var report = loot ? RunLootChecks() : commerceFailure ? RunCommerceChecks() : offlineFailure ? OfflineRewardAdAcceptance.RunFailureRecovery() :
                            questFailure ? QuestTabAcceptance.RunClaimFailureRecovery() : QuestTabAcceptance.Run();
                        File.WriteAllText(Path.Combine(SessionState.GetString(OutputKey, ""), filePrefix + "-acceptance.json"),
                            JsonConvert.SerializeObject(report, Formatting.Indented));
                        Debug.Log((loot ? "LOOT FEED PLAY ACCEPTANCE PASSED " : commerceFailure ? "BRONZE COMMERCE FAILURE RECOVERY PLAY ACCEPTANCE PASSED " : offlineFailure ? "BRONZE OFFLINE FAILURE RECOVERY PLAY ACCEPTANCE PASSED " :
                            questFailure ? "BRONZE QUEST FAILURE RECOVERY PLAY ACCEPTANCE PASSED " : "BRONZE QUEST PLAY ACCEPTANCE PASSED ") + report["passed"]);
                        if (loot)
                        {
                            _lootLifetime = LootFeedAcceptance.VerifyUnscaledLifetime(lifetime =>
                            {
                                File.WriteAllText(Path.Combine(SessionState.GetString(OutputKey, ""), "loot-feed-lifetime.json"),
                                    JsonConvert.SerializeObject(lifetime, Formatting.Indented));
                                Debug.Log("LOOT FEED UNSCALED LIFETIME PASSED " + lifetime["passed"]);
                            });
                            Routines.Push(_lootLifetime);
                            EditorApplication.update += TickLootLifetime;
                            awaitingLifetime = true;
                        }
                        if (allRequests)
                        {
                            filePrefix = "quest-failure-recovery-play";
                            var questReport = QuestTabAcceptance.RunClaimFailureRecovery();
                            File.WriteAllText(Path.Combine(SessionState.GetString(OutputKey, ""), filePrefix + "-acceptance.json"),
                                JsonConvert.SerializeObject(questReport, Formatting.Indented));
                            Debug.Log("BRONZE QUEST FAILURE RECOVERY PLAY ACCEPTANCE PASSED " + questReport["passed"]);
                        }
                    }
                    catch (Exception error)
                    {
                        SessionState.SetBool(Failed, true);
                        File.WriteAllText(Path.Combine(SessionState.GetString(OutputKey, ""), filePrefix + "-failure.txt"), error.ToString());
                        Debug.LogException(error);
                    }
                    finally { if (!awaitingLifetime) EditorApplication.isPlaying = false; }
                };
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetBool(Active, false);
                var scenes = JsonUtility.FromJson<Scenes>(SessionState.GetString(Previous, "{}"));
                if (scenes?.items != null && scenes.items.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(scenes.items);
                if (Application.isBatchMode) EditorApplication.Exit(SessionState.GetBool(Failed, true) ? 1 : 0);
            }
        }

        private static System.Collections.IEnumerator CheckMainFields()
        {
            yield return EconomyGrowthUiAcceptance.RunRecoveryLabels(report => SaveSimulationReport("growth-recovery", report));
            var fields = new System.Collections.Generic.HashSet<string>();
            var db = Scripts.Core.StageCatalogRules.Database;
            var provider = new StageDefinitionProvider(db);
            var owner = new GameObject("MainFieldAcceptance");
            var controller = owner.AddComponent<StageBackgroundController>();
            var camera = new GameObject("FieldCamera").AddComponent<Camera>();
            camera.transform.SetParent(owner.transform, false);
            camera.enabled = false;
            EnvironmentPolishValidation.ReadCameraSpec().Apply(camera);
            try
            {
                for (int chapter = 4; chapter <= 18; chapter++)
                {
                    string normal = null;
                    foreach (int wave in new[] { 3, 4, 5, 8, 9 })
                    {
                        var id = Scripts.Core.Manager.StageParser.MakeStage(Scripts.Core.eStageType.Main, chapter, wave);
                        if (!provider.TryGet(id, out var stage)) throw new InvalidOperationException($"Missing stage {chapter}-{wave}");
                        double deadline = EditorApplication.timeSinceStartup + 30;
                        if (wave == 4)
                        {
                            // Simulate a reply belonging to a cancelled transition.
                            var stale = controller.ApplyAsync(stage, db, () => false).GetAwaiter();
                            while (!stale.IsCompleted && EditorApplication.timeSinceStartup < deadline) yield return null;
                            if (!stale.IsCompleted) throw new TimeoutException("Stale field did not resolve");
                            if (stale.GetResult() || controller.CurrentPresetId != normal)
                                throw new InvalidOperationException("Stale field replaced the current arena");
                        }
                        var request = controller.ApplyAsync(stage, db, wave == 3 ? null : () => true).GetAwaiter();
                        while (!request.IsCompleted && EditorApplication.timeSinceStartup < deadline) yield return null;
                        if (!request.IsCompleted) throw new TimeoutException($"Field timed out {chapter}-{wave}");
                        if (!request.GetResult()) throw new InvalidOperationException($"Field did not load {chapter}-{wave}");
                        if (wave == 3) normal = controller.CurrentPresetId;
                        string preset = stage.Encounter.FixedPresetId;
                        if (controller.CurrentPresetId != (preset ?? normal) || controller.CurrentPoolId != stage.Encounter.EnvironmentPoolId ||
                            controller.GetComponentsInChildren<Renderer>().Length == 0 || controller.GetComponentInChildren<Collider2D>() != null)
                            throw new InvalidOperationException($"Invalid field {chapter}-{wave}");
                        if (preset == null || !fields.Add(preset)) continue;
                        yield return null;
                        if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                            UguiPreviewCapture.Render(camera, Path.Combine(SessionState.GetString(OutputKey, ""), $"field-{chapter}-{wave}.png"));
                    }
                }
                if (fields.Count != 15) throw new InvalidOperationException("Incomplete special field rotation");
                SaveSimulationReport("stage-prefabs", new { passed = true, fields });
            }
            finally { UnityEngine.Object.DestroyImmediate(owner); }
        }

        private static void RunQuestEconomyChecks()
        {
            var cases = new (string Name, Func<object> Verify)[]
            {
                ("economy-core", EconomyBatchCoreAcceptance.Run),
                ("economy-quest-refresh", EconomyBatchCoreAcceptance.RunQuestRefresh),
                ("economy-contract", EconomyBatchContractAcceptance.Run),
                ("server-api-contract", ServerApiContractAcceptance.Run),
                ("quest-legacy", QuestTabAcceptance.Run),
                ("quest-batched", QuestTabAcceptance.RunBatchedClaims),
                ("quest-snapshot-admission", EconomyGrowthUiAcceptance.RunQuestSnapshotAdmission),
                ("quest-funded-pull", EconomyGrowthUiAcceptance.RunQuestFundedPull),
                ("quest-funded-promotion", EconomyGrowthUiAcceptance.RunQuestFundedPromotion),
                ("quest-funded-growth", EconomyGrowthUiAcceptance.RunQuestFundedGrowth),
                ("mage-enhancement", EconomyGrowthUiAcceptance.RunMageEnhance),
                ("mage-awakening", EconomyGrowthUiAcceptance.RunMageAwakening),
                ("economy-loot", KingdomIdle.Rewards.EconomyBatchLootAcceptance.Run)
            };
            foreach (var item in cases)
                try { SaveSimulationReport(item.Name, item.Verify()); }
                catch (Exception error)
                {
                    SessionState.SetBool(Failed, true);
                    File.WriteAllText(Path.Combine(SessionState.GetString(OutputKey, ""), item.Name + "-failure.txt"), error.ToString());
                    Debug.LogException(error);
                }
        }

        private static void TickLootLifetime()
        {
            try
            {
                if (_wait != null && _wait.keepWaiting) return;
                _wait = null;
                while (Routines.Count > 0)
                {
                    var routine = Routines.Peek();
                    if (!routine.MoveNext()) { (routine as IDisposable)?.Dispose(); Routines.Pop(); continue; }
                    if (routine.Current is CustomYieldInstruction wait) { _wait = wait; return; }
                    if (routine.Current is System.Collections.IEnumerator nested) { Routines.Push(nested); continue; }
                    return;
                }
            }
            catch (Exception error)
            {
                SessionState.SetBool(Failed, true);
                string failure = SessionState.GetString(ModeKey, "") == "progression" ? "progression-failure.txt" : "loot-feed-lifetime-failure.txt";
                File.WriteAllText(Path.Combine(SessionState.GetString(OutputKey, ""), failure), error.ToString());
                Debug.LogException(error);
            }
            EditorApplication.update -= TickLootLifetime;
            while (Routines.Count > 0) (Routines.Pop() as IDisposable)?.Dispose();
            _lootLifetime = null;
            _wait = null;
            EditorApplication.isPlaying = false;
        }

        private static void RunUiSimulationChecks()
        {
            string output = SessionState.GetString(OutputKey, "");
            SaveSimulationReport("async-equipment-ui", AsyncEquipmentUiAcceptance.Run());
            SaveSimulationReport("equipment-cell-presentation", EquipmentCellPresentationAcceptance.Run());
            SaveSimulationReport("loot-feed-simulation", LootFeedAcceptance.RunSimulation(output));
            SaveSimulationReport("equipment-gallery", EquipmentCellPresentationAcceptance.Snapshot(Path.Combine(output, "equipment-cells.png")));
            SaveSimulationReport("loot-feed-regression", RunLootChecks());
            SaveSimulationReport("quest-cell-regression", QuestTabAcceptance.Run());
        }

        private static System.Collections.IEnumerator RunUiSimulationTiming()
        {
            yield return SettingsInteractionAcceptance.Run(report => SaveSimulationReport("settings-interaction", report));
            yield return LootFeedAcceptance.VerifyUnscaledLifetime(report => SaveSimulationReport("loot-feed-lifetime", report));
        }

        private static void SaveSimulationReport(string name, object report)
        {
            File.WriteAllText(Path.Combine(SessionState.GetString(OutputKey, ""), name + ".json"),
                JsonConvert.SerializeObject(report, Formatting.Indented));
            var json = Newtonsoft.Json.Linq.JObject.FromObject(report);
            int failures = (json["failures"] as Newtonsoft.Json.Linq.JArray)?.Count ?? 0;
            var passed = json["passed"] ?? json["success"];
            if (failures > 0 || (passed?.Type == Newtonsoft.Json.Linq.JTokenType.Boolean && !(bool)passed)) SessionState.SetBool(Failed, true);
            Debug.Log($"UI SIMULATION {name}: passed={passed}, failures={failures}");
        }

        private static System.Collections.Generic.Dictionary<string, object> RunCommerceChecks()
        {
            var equipment = Newtonsoft.Json.Linq.JObject.FromObject(EquipmentEconomyAcceptance.RunFailureRecovery());
            var account = Newtonsoft.Json.Linq.JObject.FromObject(ShopAdRewardAcceptance.RunAccountLifecycle());
            var shop = ShopAdRewardAcceptance.RunServerFailureRecovery();
            return new System.Collections.Generic.Dictionary<string, object>
            {
                { "passed", (int)equipment["count"] + (int)account["count"] + (int)shop["passed"] },
                { "equipment", equipment }, { "shopAccount", account }, { "shopFailure", shop }
            };
        }

        private static System.Collections.Generic.Dictionary<string, object> RunLootChecks()
        {
            var rewards = KingdomIdle.Rewards.LootNotificationsAcceptance.Run();
            var settings = LootNotificationSettingsAcceptance.Run();
            var view = LootFeedAcceptance.Run();
            return new System.Collections.Generic.Dictionary<string, object>
            {
                { "passed", (int)rewards["passed"] + (int)settings["passed"] + (int)view["passed"] },
                { "rewards", rewards }, { "settings", settings }, { "view", view }
            };
        }
    }
}
