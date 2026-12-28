#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Cysharp.Threading.Tasks;
using KingdomIdle.KingdomArmy;
using KingdomIdle.UGUI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PlayFab;
using PlayFab.CloudScriptModels;
using PlayFab.Internal;
using Protocol.Message.Dto;
using Scripts.Core;
using Scripts.Core.Manager;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using StageId = Protocol.Message.Data.eStage;

namespace KingdomIdle.Balance
{
    // 빈 PlayMode 한 번에 한 시나리오. 실제 bootstrap과 DontDestroyOnLoad 싱글톤은 PlayMode 종료로 정리한다.
    public static class GameplayEntryPlayMode
    {
        public static string Result { get; private set; }
        public static string Output { get; private set; }
        private static double Now => Time.realtimeSinceStartupAsDouble;

        public static string Run(string scenario = "fresh")
        {
            Check(scenario == "fresh" || scenario == "retry" || scenario == "dungeon", "Use fresh, retry or dungeon.");
            Check(Application.isPlaying && !Application.isBatchMode && Result == null &&
                SceneManager.sceneCount == 1 && SceneManager.GetActiveScene().rootCount == 0 &&
                NetworkManager.Instance == null && LoadManager.Instance == null && UIManager.Instance == null &&
                !LocalProgression.IsReady && LocalProgression.AccountKey == null && !PlayFabClientAPI.IsClientLoggedIn(),
                "Requires a fresh empty, signed-out PlayMode with visible Game view.");
            Check(!EditorSettings.enterPlayModeOptionsEnabled ||
                (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) == 0,
                "This isolated test requires domain reload.");
            Output = Path.Combine(Path.GetTempPath(), "ProjectK-Loading-20261229",
                "Entry-" + scenario + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(Output);
            Result = "Running";
            Exercise(scenario).Forget(ex => Finish(ex.ToString()));
            return Output;
        }

        private static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException($"Frame {Time.frameCount}: {reason}");
        }

        private static void Finish(string result)
        {
            Result = result;
            File.WriteAllText(Path.Combine(Output, "result.txt"), result);
            Debug.Log("[GameplayEntryPlayMode] " + result + " " + Output);
        }

        private static async UniTask Exercise(string scenario)
        {
            var http = new LocalTransport(scenario);
            var account = "entry-" + Guid.NewGuid().ToString("N");
            // 이 전용 PlayMode의 마지막 프레임까지 전송을 차단한다. 도메인 재로드 전에는 실제 플러그인으로 복귀하지 않는다.
            PluginManager.SetPlugin(http, PluginContract.PlayFab_Transport);
            LocalProgression.OpenTestAccount(account);
            RemoteSkillContent.PrepareEditor();
            Check(RemoteSkillContent.Ready && LocalProgression.IsTestAccount, "Local content/account initialization failed.");
            Check(LocalProgression.Execute("entry-fixture", s =>
            {
                s.MainStage = s.CycleFrontierStage = (long)eStage.Stage1_1;
                s.MainBattle = new MainBattleSave { Stage = s.MainStage, RunId = http.RunId };
                if (scenario == "fresh")
                {
                    s.ServerEconomyRevision = 1;
                    s.Economy.Server = new EconomyBatchStateDTO
                    {
                        Version = 1, OwnerClientId = http.RunId, Generation = 1, NextSequence = 1, OwnershipChanged = true,
                        RewardEpoch = 1, RewardEpochs = new() { new() { Id = 1 } }
                    };
                }
                s.GoldTickets = 1;
                s.DungeonTicketResetUtc = LocalProgression.UtcNow + 86400;
                if (scenario == "retry")
                    s.PendingMainCompletion = new MainWaveCompletionSave
                    {
                        RunId = http.RunId, RequestId = http.RequestId, Stage = s.MainStage,
                        TotalKills = new Dictionary<ulong, int> { [4294967574UL] = 1 }
                    };
                if (scenario == "dungeon")
                {
                    s.ActiveDungeon = http.DungeonId;
                    s.ServerDungeonId = (long)eStage.GoldDungeon1_1;
                    s.Jobs[0] = "Spearman";
                    s.UnlockedJobs[0] = new() { "Spearman", "Knight" };
                }
                return true;
            }), "Test snapshot was not saved.");

            Exception setupError = null;
            int waves = 0, battles = 0;
            double applied = -1, started = -1;
            void OnLoaded(Scene scene, LoadSceneMode mode)
            {
                if (scene.name != "bootstrap") return;
                var bootstrap = Object.FindFirstObjectByType<BootstrapEntry>();
                try
                {
                    bootstrap.enabled = false;
                    var net = NetworkManager.Instance;
                    Check(net != null && net.LoginState == GameLoginState.SignedOut && string.IsNullOrEmpty(net.GetSessionID()),
                        "Unexpected live session.");
                    net.SetAuthenticatedAccount(LocalProgression.AccountKey, "entry-test", new PlayFabAuthenticationContext { EntityToken = "entry-test" });
                    net.SetGameSession("entry-test");
                    net.CompleteLogin();
                    MainWaveProgression.ReceiveServerState(true);
                    StageManager.Instance.OnWaveChanged += (_, _, _) => { waves++; applied = Now; };
                    StageManager.Instance.OnStageEnter += _ => { battles++; started = Now; };
                    bootstrap.enabled = true;
                }
                catch (Exception ex) { setupError = ex; }
            }

            using var trace = new StreamWriter(Path.Combine(Output, "frames.tsv")) { AutoFlush = true };
            trace.WriteLine("frame\trealtime\tscene\talpha\tblocked\ttitle\thud\tplayers\tbackground\tmonsters\twaiting\tstate\twaves\tbattles\terror\trequest\tfile");
            var phases = new HashSet<string>();
            var captures = new Dictionary<string, Texture2D>();
            SceneManager.sceneLoaded += OnLoaded;
            try
            {
                Check(SceneManager.LoadSceneAsync("bootstrap") != null, "Bootstrap load failed.");
                var deadline = Now + 60;
                LoadingController.Transition entry = null;
                bool titleShown = false, retried = false, covered = false, revealed = false, openedResult = false;
                while (true)
                {
                    await UniTask.WaitForEndOfFrame();
                    if (setupError != null) throw setupError;
                    Check(Now < deadline, "Entry timeout, last request " + http.Function);
                    Check(PluginManager.GetPlugin<ITransportPlugin>(PluginContract.PlayFab_Transport) == http &&
                        LocalProgression.AccountKey == "balance-qa-" + account && !PlayFabClientAPI.IsClientLoggedIn(), "Isolation lost.");
                    var ui = UIManager.Instance;
                    if (ui == null) continue;
                    string scene = SceneManager.GetActiveScene().name;
                    var stage = StageManager.Instance;
                    var session = stage.CurrentSession;
                    int monsters = session?.RemainingMonsterCount ?? 0;
                    var loading = ui.LayerOverlays.GetComponentInChildren<LoadingOverlayView>(true);
                    var error = ui.LayerOverlays.GetComponentInChildren<LoadingErrorPopupView>();
                    float alpha = loading.gameObject.activeInHierarchy ? loading.group.alpha : 0;
                    bool title = ui.LayerScreens.GetComponentInChildren<TitleScreenView>() != null;
                    bool hud = ui.ActiveMain != null && ui.HudTop != null && ui.HudTop.gameObject.activeInHierarchy;
                    int players = UserManager.Instance.GetPlayers().Count;
                    string background = Object.FindFirstObjectByType<StageBackgroundController>()?.CurrentPresetId;
                    bool ready = hud && players == 3 && monsters > 0 && !string.IsNullOrEmpty(background);
                    var owner = ui.Loading.Current;
                    if (title && owner == null) titleShown = true;
                    if (titleShown && owner != null) entry ??= owner;
                    string phase = error != null ? "error" : battles > 0 ? "running" :
                        ready ? (alpha == 1 ? "placed" : "reveal") : hud ? http.Function ?? "hud" :
                        title && owner == null ? "title" : titleShown ? "cover" : title ? "title-reveal" : "initial";
                    string file = "";
                    double sampled = Now;
                    if (phases.Add(phase) && captures.Count < 14)
                    {
                        file = $"{Time.frameCount}-{phase}.png";
                        captures.Add(file, ScreenCapture.CaptureScreenshotAsTexture());
                    }
                    trace.WriteLine(FormattableString.Invariant($"{Time.frameCount}\t{sampled:F6}\t{scene}\t{alpha:F4}\t{ui.GameplayInputBlocked}\t{title}\t{hud}\t{players}\t{background}\t{monsters}\t{session?.AwaitingReveal}\t{stage.CurrentRunState}\t{waves}\t{battles}\t{error != null}\t{http.Function}\t{file}"));
                    if (!titleShown && !title) Check(alpha == 1 && ui.GameplayInputBlocked, "Uncovered bootstrap.");
                    if (entry != null && (!ready || alpha > 0))
                        Check(owner == entry && ui.GameplayInputBlocked, "Entry owner or input lock lost.");
                    if (scene == "main")
                    {
                        Check(entry != null && titleShown, "Title was never revealed.");
                        if (scenario == "dungeon" && !openedResult && http.Function == "OnExitDungeon")
                        {
                            var army = KingdomArmyManager.Instance;
                            var player = UserManager.Instance.GetPlayers()[0];
                            Check(!ChangeJob.CanQueueChange && army.HasCompletedPromotion(player, "Knight") &&
                                army.TryChangeJobEx(player, "Knight") == KingdomArmyManager.JobChangeResult.Guard && !army.IsChangingJob,
                                "Active dungeon permits promotion while the stage session is empty.");
                            Check(stage.TryGetStageDefinition(eStage.GoldDungeon1_1, out var dungeon), "Missing dungeon definition.");
                            DungeonClearPopupController.Show(dungeon);
                            openedResult = DungeonClearPopupController.IsOpen;
                            ui.LayerPopups.GetComponentInChildren<DungeonClearPopupView>().exitButton.onClick.Invoke();
                            Check(DungeonClearPopupController.IsOpen, "An ignored exit closed the result while a request was pending.");
                        }
                        if (openedResult)
                            Check(DungeonClearPopupController.IsOpen == (waves == 0), "Dungeon result was not closed at placement.");
                        if (scenario == "fresh")
                        {
                            var toast = ui.LayerOverlays.GetComponentInChildren<ToastView>();
                            bool notice = toast != null && toast.label.text.Contains("다른 기기");
                            Check(notice == (owner == null), "Account notice must start on reveal completion.");
                        }
                        if (ready && alpha < 1)
                        {
                            var main = ui.LayerScreens.GetComponentInChildren<MainScreenView>();
                            Check(main.lblNickname.text == UserManager.Instance.GetUserName() && main.lblProfileLevel.text == "2",
                                "First visible HUD did not use the settled account.");
                        }
                        if (!ready) Check(alpha == 1 && owner == entry, "Incomplete main scene exposed.");
                        covered |= alpha == 1 && hud && players == 3;
                        revealed |= alpha > 0 && alpha < 1 && ready;
                        if (owner != null) Check(battles == 0, "Battle started before reveal.");
                        if (monsters > 0 && owner != null) Check(session.AwaitingReveal, "First spawn is already active.");
                    }
                    if (error != null)
                    {
                        Check(scenario == "retry" && !retried && error.label.text == "다시 확인" &&
                            LocalProgression.State.PendingMainCompletion?.RequestId == http.RequestId &&
                            error.confirm.IsInteractable() && alpha == 1, "Unexpected error: " + error.message.text);
                        var point = RectTransformUtility.WorldToScreenPoint(null, error.confirm.transform.position);
                        var pointer = new PointerEventData(EventSystem.current) { position = point };
                        var hits = new List<RaycastResult>();
                        EventSystem.current.RaycastAll(pointer, hits);
                        Check(hits.Count > 0 && hits[0].gameObject.transform.IsChildOf(error.confirm.transform), "Retry is obstructed.");
                        retried = true;
                        ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer, ExecuteEvents.pointerClickHandler);
                    }
                    if (battles > 0)
                    {
                        Check(covered && revealed && ready && owner == null && alpha == 0 && waves == 1 && battles == 1 &&
                            started - applied >= .299 && stage.CurrentRunState == eStageRunState.Running, "Battle/reveal ordering failed.");
                        var state = LocalProgression.State;
                        Check(ChangeJob.CanQueueChange && (scenario != "dungeon" || openedResult &&
                            KingdomArmyManager.Instance.CanChangeJob("Knight", UserManager.Instance.GetPlayers()[0])),
                            "Dungeon handoff was not exercised or promotion stayed blocked.");
                        Check(stage.CurrentStage == StageParser.MakeStage(eStageType.Main, 1, retried ? 2 : 1) &&
                            state.MainStage == (long)stage.CurrentStage && state.MainBattle?.Stage == state.MainStage,
                            "Stage did not use the confirmed recovery position.");
                        Check(http.Claims == 1 && GameManager.Instance.OfflineReward.LastFailure == null &&
                            state.PendingMainCompletion == null && state.ActiveDungeon == null &&
                            http.Exits == (scenario == "dungeon" ? 1 : 0) && state.GoldTickets == 1 &&
                            http.Completions == (scenario == "retry" ? 2 : 0) && retried == (scenario == "retry"),
                            "Recovery or settlement count mismatch.");
                        Finish(FormattableString.Invariant($"Passed {scenario} applied={applied:F6} battle={started:F6} claims={http.Claims} completions={http.Completions} exits={http.Exits}"));
                        return;
                    }
                    http.Pump();
                }
            }
            finally
            {
                SceneManager.sceneLoaded -= OnLoaded;
                // PNG 인코딩은 페이드 측정이 끝난 뒤에만 수행한다.
                foreach (var pair in captures)
                {
                    File.WriteAllBytes(Path.Combine(Output, pair.Key), pair.Value.EncodeToPNG());
                    Object.Destroy(pair.Value);
                }
            }
        }

        private sealed class LocalTransport : ITransportPlugin
        {
            private readonly string _scenario;
            public readonly string RunId = Guid.NewGuid().ToString("N"), RequestId = Guid.NewGuid().ToString("N"), DungeonId = Guid.NewGuid().ToString("N");
            public int Claims, Completions, Exits;
            private readonly Queue<CallRequestContainer> _requests = new();
            public LocalTransport(string scenario) => _scenario = scenario;
            public string Function => _requests.Count == 0 ? null : (_requests.Peek().ApiRequest as ExecuteFunctionRequest)?.FunctionName;
            public bool IsInitialized => true;
            public void Initialize() { }
            public void Update() { }
            public void OnDestroy() { }
            public int GetPendingMessages() => _requests.Count;
            public void MakeApiCall(object request) => _requests.Enqueue((CallRequestContainer)request);
            public void SimpleGetCall(string url, Action<byte[]> success, Action<string> error) => error("Test HTTP blocked");
            public void SimplePutCall(string url, byte[] body, Action<byte[]> success, Action<string> error) => error("Test HTTP blocked");
            public void SimplePostCall(string url, byte[] body, Action<byte[]> success, Action<string> error) => error("Test HTTP blocked");

            public void Pump()
            {
                if (_requests.Count == 0) return;
                string function = Function;
                var pending = _requests.Dequeue();
                var request = pending.ApiRequest as ExecuteFunctionRequest;
                ApiResponseDTO response;
                switch (function)
                {
                    case "OnCompleteMainWave":
                        Check(_scenario == "retry" && JObject.FromObject(request.FunctionParameter).Value<string>("RequestId") == RequestId,
                            "Recovery request ID changed.");
                        if (++Completions == 1)
                        {
                            pending.ErrorCallback(NetworkManager.CreateError("InvalidResponse", "Entry test interruption"));
                            return;
                        }
                        var source = (UserInitResponseDTO)typeof(ServerApiContractAcceptance)
                            .GetMethod("LegacyLogin", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                        var next = (StageId)(long)StageParser.MakeStage(eStageType.Main, 1, 2);
                        response = new OnCompleteMainWaveResponseDTO
                        {
                            RequestId = RequestId, CompletedRunId = RunId, Level = 1, GrantedRewards = new(),
                            Currency = source.Currency, Equipment = source.Equipment, MageTowerState = source.MageTowerState,
                            StageState = new UserStageQuery { CurrentStage = next, HighestStage = next, MainClear = (StageId)(long)eStage.Stage1_1 },
                            MainBattle = new MainBattleStateDTO { Stage = next, RunId = Guid.NewGuid().ToString("N"), AcceptedKills = new() }
                        };
                        break;
                    case "OnClaimOfflineReward":
                        Claims++;
                        response = new OnClaimOfflineRewardResponseDTO { Level = 2, Currency = new CurrencyQueryDTO(0, 0, 0, 0) };
                        break;
                    case "OnExitDungeon":
                        Check(_scenario == "dungeon" && JObject.FromObject(request.FunctionParameter).Value<string>("BattleId") == DungeonId,
                            "Unexpected dungeon exit.");
                        Exits++;
                        response = new OnExitDungeonResponseDTO { DungeonState = new DungeonStateDTO { GoldTickets = 1, TicketResetUtc = LocalProgression.UtcNow + 86400 } };
                        break;
                    default:
                        pending.ErrorCallback(NetworkManager.CreateError("Transport", "Entry test isolated: " + function));
                        return;
                }
                response.ProtocolVersion = IdleKingdomFunction.Common.ApiVersions.ProtocolVersion;
                pending.ApiResult = new ExecuteFunctionResult { FunctionResult = JsonConvert.SerializeObject(response) };
                pending.InvokeSuccessCallback();
            }
        }
    }
}
#endif
