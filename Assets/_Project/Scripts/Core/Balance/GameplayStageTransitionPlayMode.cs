#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Core.Stage.Presentation;
using Cysharp.Threading.Tasks;
using KingdomIdle.Combat;
using KingdomIdle.UGUI;
using Protocol.Message.Dto;
using Reincarnation;
using Scripts.Core;
using Scripts.Core.Manager;
using Scripts.Core.SO;
using Scripts.Core.Utils;
using Scripts.Monster;
using Scripts.Monster.SO;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomIdle.Balance
{
    // 빈 PlayMode에서 Run() 호출 후 Result 확인. Game 뷰를 열어 둔다.
    public static class GameplayStageTransitionPlayMode
    {
        public static string Result { get; private set; }
        public static string Output { get; private set; }
        private static double Now => Time.realtimeSinceStartupAsDouble;
        private static FieldInfo Field(Type type, string name) =>
            type.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(type.Name, name);

        public static string Run() => Start(false);
        // 2회차는 저해상도 세로 Game 뷰에서 실행한다. 영상의 프레임 간격은 TSV의 realtime을 따른다.
        public static string CaptureVideo() => Start(true);

        private static string Start(bool video)
        {
            if (!Application.isPlaying || Application.isBatchMode || Camera.main != null ||
                LocalProgression.AccountKey != null || Result == "Running")
                throw new InvalidOperationException("Requires empty signed-out Editor PlayMode with visible Game view.");
            if (AddressableAssetSettingsDefaultObject.Settings.ActivePlayModeDataBuilder is not BuildScriptFastMode)
                throw new InvalidOperationException("Requires Addressables Use Asset Database.");
            Output = Path.Combine(Path.GetTempPath(), "ProjectK-Loading-20261229", "Stage-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(Output);
            Result = "Running";
            RunAll(video).Forget(error => { Result = error.ToString(); Debug.LogException(error); });
            return Output;
        }

        private static async UniTask RunAll(bool video)
        {
            var main = StageParser.MakeStage(eStageType.Main, 1, 2);
            var next = StageParser.MakeStage(eStageType.Main, 2);
            var dungeon = StageParser.MakeStage(eStageType.GoldDungeon, 1);
            var boss = StageParser.MakeStage(eStageType.Main, 1, (int)StageParser.BossWaveNumber);
            if (!video)
            {
                await Case("cached", main, next, 0);
                await Case("wave-reuse", main, StageParser.MakeStage(eStageType.Main, 1, 3), 0, reuse: true);
                var special = StageParser.MakeStage(eStageType.Main, 4, 4);
                await Case("wave-special", StageParser.MakeStage(eStageType.Main, 4, 3), special, 0, reuse: true);
                await Case("wave-restore", special, StageParser.MakeStage(eStageType.Main, 4, 5), 0, reuse: true);
                await Case("repeat-hunt", main, main, 0, reuse: true, speed: 2f);
                await Case("rollback-dark", main, main, 0, reuse: true, rollbackAt: .1);
                await Case("rollback-reveal", main, main, 0, reuse: true, rollbackAt: .45);
                await Case("manual-100", main, next, .1);
                await Case("auto-500", main, next, .5);
                await Case("return-900", main, eStage.Stage1_1, .9);
                await Case("manual-menu-1500", main, next, 1.5, menu: true);
                await Case("main-boss", main, boss, .1);
                await Case("exit", dungeon, main, .7);
                await Case("dungeon-retry", dungeon, dungeon, .5);
                await Case("cancel", main, next, .6, cancel: true);
                await Case("account", main, dungeon, .8, changeAccount: true);
                await Case("fail-early", main, next, .1, failure: Failure.Resources);
                await Case("fail-late", main, next, 1.2, failure: Failure.Resources);
                await Case("fail-full", main, dungeon, .7, failure: Failure.Resources);
                await Case("fail-spawn", main, dungeon, .7, failure: Failure.Spawn);
                await Case("fail-binding", dungeon, main, .7, failure: Failure.Binding);
                await Case("boss-half-speed", dungeon, boss, .7, speed: .5f);
                await Case("boss-offline-reveal", dungeon, boss, .7, speed: .5f, offline: OfflinePause.Reveal);
                await Case("boss-offline-intro", dungeon, boss, .7, speed: .5f, offline: OfflinePause.Intro);
                await Case("reincarnation-first", next, eStage.Stage1_1, .7, speed: 2f, offline: OfflinePause.AfterReincarnation);
                await Case("offline-first", next, eStage.Stage1_1, .7, speed: .5f, offline: OfflinePause.BeforeReincarnation);
                await Case("reincarnation-normal", next, eStage.Stage1_1, .7, offline: OfflinePause.AfterReincarnation);
            }
            await Case("enter", main, dungeon, .7, video: video);
            await Case("boss", dungeon, boss, .7, video: video);
            await Case("auto-1500", main, next, 1.5, video: video);
            RequireSignedOut();
            Result = "Passed";
            Debug.Log("[StageTransitionPlayMode] " + Result + " " + Output);
        }

        private static void RequireSignedOut()
        {
            if (LocalProgression.AccountKey != null || LocalProgression.IsReady)
                throw new InvalidOperationException("Stage fixture requires signed-out progression between cases.");
        }

        internal static Scripts.Users.User CreateParty(Transform root)
        {
            if (UserManager.Instance == null || UserManager.Instance.CurrentUser != null || !LocalProgression.IsReady)
                throw new InvalidOperationException("Requires a fresh signed-out fixture with test progression.");
            // 테스트 세션 종료 알림에서 Wallet.Publish가 잔액을 읽어 local-guest를 다시 열지 않게 한다.
            var subscribed = Field(typeof(Scripts.Wallets.Wallet), "_subscribed");
            var previous = subscribed.GetValue(null);
            Scripts.Users.User user;
            subscribed.SetValue(null, true);
            try { user = new Scripts.Users.User(); }
            finally { subscribed.SetValue(null, previous); }
            Field(typeof(UserManager), "_user").SetValue(UserManager.Instance, user);
            for (int i = 0; i < 3; i++)
            {
                var player = Object.Instantiate(RemoteSkillContent.PlayerPrefab, root).GetComponent<Player>();
                player.transform.position = CombatViewport.Formation(i);
                player.Init(new PlayerData("QA", i, 0, 10, 50), user);
                user.ConnectCharacters(player);
                player.GetComponent<ChangeJob>().ApplySavedJob();
            }
            return user;
        }

        private enum Failure { None, Resources, Spawn, Binding }
        private enum OfflinePause { None, Reveal, Intro, BeforeReincarnation, AfterReincarnation }

        private static async UniTask Case(string name, eStage from, eStage target, double delay,
            bool menu = false, bool cancel = false, bool changeAccount = false, bool reuse = false, double rollbackAt = 0,
            Failure failure = Failure.None, bool video = false, float speed = 1f, OfflinePause offline = OfflinePause.None)
        {
            RequireSignedOut();
            using var fixture = GameplayStageLoadingAcceptance.CreateFixture();
            using var account = LocalProgression.BeginTestSession();
            using var trace = new StringWriter();
            trace.WriteLine("frame\trealtime\tphase\tfieldAlpha\tfullAlpha\tspinner\tbackground\tcount\tbattle\tremaining\tattackUs\tfile\tcameraY\ttimeScale");
            void Mark(string phase) => trace.WriteLine(FormattableString.Invariant($"{Time.frameCount}\t{Now:F6}\t{phase}"));
            void Check(bool ok, string message)
            {
                if (!ok) throw new InvalidOperationException($"{name} frame={Time.frameCount}: {message}");
            }

            fixture.Prepare(from);
            Field(typeof(LocalProgression), "_opening").SetValue(null, false);
            LocalProgression.OpenTestAccount("transition-" + Guid.NewGuid().ToString("N"));
            var state = LocalProgression.State;
            bool reincarnate = offline is OfflinePause.BeforeReincarnation or OfflinePause.AfterReincarnation;
            bool full = StageParser.GetStageType(from) != StageParser.GetStageType(target);
            if (StageParser.GetStageType(target) == eStageType.GoldDungeon)
            {
                state.ServerDungeonId = (long)target;
                state.ActiveDungeon = Guid.NewGuid().ToString("N");
            }
            else if (reincarnate) state.CycleFrontierStage = state.MainStage = (long)from;
            else state.MainStage = (long)target;
            string acceptedDungeon = state.ActiveDungeon;
            int tickets = state.GoldTickets;
            var manager = fixture.Manager;
            var ui = UIManager.Instance;
            var layer = fixture.Overlay.transform.parent;
            var screen = layer.GetComponentInChildren<LoadingOverlayView>(true);
            var error = layer.GetComponentInChildren<LoadingErrorPopupView>(true);
            typeof(UIManager).GetProperty(nameof(UIManager.HasActiveTabPanel)).SetValue(ui, menu);
            var provider = new StageDefinitionProvider(StageCatalogRules.Database);
            Check(provider.TryGet(from, out var source) && source != null, "source definition");
            Check(provider.TryGet(target, out var destination) && destination != null, "destination definition");
            fixture.Set("_provider", provider);
            fixture.Set("_stageDatabaseSO", StageCatalogRules.Database);
            fixture.Set("_locationSO", failure == Failure.Spawn ? null :
                AssetDatabase.LoadAssetAtPath<MonsterSpawnLocationSO>("Assets/_Project/ScriptableObjects/MonsterSpawnLocationSO.asset"));
            fixture.Set("_token", new CancellationTokenSource());
            var gate = fixture.HoldRequiredResources(target);
            var root = new GameObject(name);
            var spawner = manager.GetComponent<MonsterSpawner>();
            var shots = new List<(string file, Texture2D texture)>();
            bool spawnFailed = false;
            void Log(string text, string stack, LogType type)
            {
                if (text.StartsWith("[StageLoading]")) Mark(text.Split('\n')[0]);
                if (type == LogType.Error && text.Contains("Failed to initialize monster spawning for stage"))
                {
                    spawnFailed = true;
                    Mark("first-spawn-rejected");
                }
            }
            Application.logMessageReceived += Log;
            try
            {
                MonsterSpawner.Instance = spawner;
                Field(typeof(MonsterSpawner), "_monsterInfo").SetValue(spawner,
                    AssetDatabase.LoadAssetAtPath<MonsterInfoSO>("Assets/_Project/ScriptableObjects/MonsterInfoSO.asset"));
                typeof(MonsterSpawner).GetMethod("Init", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(spawner, null);
                await spawner.LoadMonsterAssets(target, destination.MonsterEntries.Select(entry => entry.MonsterType).Distinct().ToArray());
                spawner.OnEnterScene();
                ((Transform)Field(typeof(MonsterSpawner), "_monParents").GetValue(spawner)).SetParent(root.transform);
                var camera = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
                camera.transform.SetParent(root.transform);
                camera.tag = "MainCamera";
                camera.orthographic = true;
                camera.transform.position = Vector3.back * 13;
                var fade = camera.gameObject.AddComponent<CameraFade>();
                var director = camera.gameObject.AddComponent<StageCameraDirector>();
                CinemachineCamera View(string field, int priority)
                {
                    var view = new GameObject(field).AddComponent<CinemachineCamera>();
                    view.transform.SetParent(root.transform);
                    view.transform.position = camera.transform.position;
                    view.Priority = priority;
                    view.Lens.OrthographicSize = 5;
                    Field(typeof(StageCameraDirector), field).SetValue(director, view);
                    return view;
                }
                View("_gameplayCamera", 10);
                var intro = View("_bossIntroCamera", 0);
                intro.gameObject.AddComponent<CinemachinePositionComposer>().Damping = Vector3.one;
                Check(director.IsConfigured && StageCameraDirector.Instance == director, "camera fixture not bound");
                if (StageParser.IsBossWave(target))
                    foreach (var entry in destination.MonsterEntries)
                        Mark($"boss-entry group={entry.SpawnPointGroupId} phase={entry.SpawnPhase} count={entry.Count}");
                var background = root.AddComponent<StageBackgroundController>();
                Check(await background.ApplyAsync(source, StageCatalogRules.Database), "initial background");
                var instance = Field(typeof(StageBackgroundController), "_instance");
                var previous = instance.GetValue(background);
                var user = CreateParty(root.transform);
                Check(user._players.Count == 3 && user._players.All(p => p.isActiveAndEnabled), "party not ready");
                var alpha = Field(typeof(CameraFade), "_alpha");
                var attack = Field(typeof(Monster), "_nextAttackUs");
                int waves = 0, battles = 0;
                double applied = -1, fought = -1;
                void PauseOffline(bool paused)
                {
                    manager.PauseMainBattleForOfflineClaim(paused);
                    Mark($"offline-pause={paused} speed={Time.timeScale:F2}");
                }
                manager.OnWaveChanged += (_, _, _) =>
                {
                    waves++; applied = Now; Mark("wave");
                    if (offline == OfflinePause.Reveal) PauseOffline(true);
                    // 일반 1-1에도 검사 중에만 제한 시간을 두어 공개 전후의 타이머 진행을 확인한다.
                    if (reincarnate) manager.CurrentSession.SetTimeLimit(30);
                };
                manager.OnStageEnter += _ => { battles++; fought = Now; Mark("battle"); };
                if (menu)
                {
                    fixture.Call("BeginStageLoading", "settlement", 0f);
                    await UniTask.Delay(400, ignoreTimeScale: true);
                    fixture.Refresh();
                    Check(fixture.Overlay.IsShowingIndicator, "settlement visibility");
                }
                Time.timeScale = speed;
                await UniTask.NextFrame();
                Check(Time.timeScale == speed, "unexpected pre-transition speed");
                if (failure == Failure.Binding)
                {
                    // 회차 형식은 유효하지만 서버가 승인한 위치가 목적지와 다르다.
                    state.MainBattle = new MainBattleSave { RunId = Guid.NewGuid().ToString("N"), Stage = (long)fixture.Next };
                    MainWaveProgression.ReceiveServerState(true);
                    Check(MainWaveProgression.Available && state.MainBattle.Stage != (long)target, "invalid run mismatch fixture");
                    Mark("main-run-mismatch");
                }
                if (delay == 0) gate.TrySetResult();
                bool repeat = reuse && from == target;
                double cleared = Now;
                if (reuse)
                {
                    // 마지막 처치가 끝난 회차에서 실제 배치 진행 경로로 다음 웨이브나 세트를 시작한다.
                    fixture.Session = (StageSession)fixture.Call("BuildSession", source);
                    fixture.Session.UsesMainWaveBatch = true;
                    fixture.Session.IsRepeatHunt = repeat;
                    Field(typeof(StageSession), "_spawningCompleted").SetValue(fixture.Session, true);
                    Field(typeof(StageSession), "_resultDispatched").SetValue(fixture.Session, true);
                    if (repeat)
                    {
                        state.ActiveBattleId = fixture.Session.RunId;
                        state.LastKillSequence = 7;
                        typeof(StageSession).GetProperty(nameof(StageSession.LastKillSequence)).SetValue(fixture.Session, 7);
                        fixture.Session.OnBattleStarted += _ => { battles++; fought = Now; Mark("repeat-battle"); };
                    }
                    fixture.Set("_mainBatchClear", fixture.Session);
                    fixture.Set("_mainBatchClearAccepted", true);
                    Mark("clear");
                    fixture.Call("BeginBatchedMainTransition", fixture.Session, false);
                }
                double start = Now;
                if (reuse)
                {
                    while (!fade.IsFading)
                    {
                        Check(Now - cleared < 2, "batch did not advance");
                        start = Now;
                        fixture.Call("PumpMainWaveBatch");
                        if (!fade.IsFading) await UniTask.NextFrame();
                    }
                    Check(repeat ? start - cleared < .3 : start - cleared >= .899, "wrong clear hold");
                }
                else if (reincarnate)
                {
                    // 검사 인스턴스의 정적 이벤트 구독을 다음 시나리오에 남기지 않는다.
                    var changed = Field(typeof(LocalProgression), nameof(LocalProgression.Changed));
                    var previousHandlers = changed.GetValue(null);
                    var service = new ReincarnationService(null, null, null);
                    changed.SetValue(null, previousHandlers);
                    Check(service.TryReincarnate() == ReincarnationExecutionResult.Pending && service.IsBusy &&
                        fixture.Transport.Function == "OnReincarnation" && manager.BattleHeld && Time.timeScale == 0,
                        "reincarnation request did not pause combat");
                    PauseOffline(true);
                    if (offline == OfflinePause.BeforeReincarnation) PauseOffline(false);
                    Check(manager.BattleHeld && Time.timeScale == 0, "offline release resumed a pending reincarnation");
                    fixture.Transport.Succeed(new OnReincarnationResponseDTO
                    {
                        ProtocolVersion = IdleKingdomFunction.Common.ApiVersions.ProtocolVersion, ServerVersion = 1,
                        GainedLevel = 5,
                        Reincarnation = new ReincarnationStateDTO { Level = 5, Count = 1, TodayCount = 1,
                            Day = LocalProgression.KstDay, LastUtc = LocalProgression.UtcNow, LastHighestStage = (long)from },
                        StageState = new UserStageQuery { CurrentStage = Protocol.Message.Data.eStage.Stage1_1,
                            HighestStage = Protocol.Message.Data.eStage.Stage1_1 },
                        Currency = new CurrencyQueryDTO(0, 0, 0, 0)
                    });
                    Mark($"reincarnated speed={Time.timeScale:F2}");
                    Check(!service.IsBusy && LocalProgression.State.ReincarnationCount == 1 &&
                        LocalProgression.State.MainStage == (long)target && manager.BattleHeld && Time.timeScale == 0,
                        "reincarnation did not transfer the pause to the stage");
                    if (offline == OfflinePause.AfterReincarnation) PauseOffline(false);
                }
                else Check((bool)fixture.Call("TransitionStage", target, 0f), "transition rejected");
                if (rollbackAt > 0)
                {
                    var superseded = fixture.Loading;
                    await UniTask.Delay(TimeSpan.FromSeconds(rollbackAt), DelayType.Realtime);
                    Check(fade.IsFading && waves == (rollbackAt > .3 ? 1 : 0), "missed rollback phase");
                    fixture.Call("OnBatchedMainProgressReset");
                    while (fixture.Loading == superseded)
                    {
                        Check(Now - start < 2 && battles == 0, "rollback stuck or superseded battle started");
                        fixture.Call("PumpMainWaveBatch");
                        await UniTask.NextFrame();
                    }
                    Check(battles == 0 && manager.BattleHeld && superseded.IsDisposed, "rollback lost hold");
                    reuse = repeat = false;
                    waves = 0;
                    start = Now;
                    fixture.Call("PumpMainWaveBatch");
                    Check(!manager.IsHuntSyncFailed, "rollback rejected the confirmed stage");
                }
                Check(full ? ui.GameplayInputBlocked : fade.IsFading, "missing first-frame cover");
                int revision = fade.Revision;
                bool released = delay == 0, canceled = false, sawSpinner = false, sawIntro = false, sawTracking = false;
                double covered = -1, revealed = -1;
                float longestIntroFrame = 0;
                float? remaining = null;
                Vector3 position = default;
                string last = null;
                int lastFrame = -1;
                while (true)
                {
                    double elapsed = Now - start;
                    Check(elapsed < 10, "transition timeout");
                    if (!canceled && ((cancel && elapsed >= .15) || (changeAccount && elapsed >= .55)))
                    {
                        if (cancel) fade.SetClear();
                        else LocalProgression.OpenTestAccount("transition-" + Guid.NewGuid().ToString("N"));
                        canceled = true;
                        Mark("cancel");
                    }
                    if (!released && elapsed >= delay)
                    {
                        released = true;
                        Mark(failure == Failure.Resources ? "reject" : "release");
                        if (failure == Failure.Resources) gate.TrySetException(new InvalidOperationException("expected isolated resource failure"));
                        else gate.TrySetResult();
                    }
                    await UniTask.Yield(PlayerLoopTiming.LastPreLateUpdate);
                    var session = manager.CurrentSession;
                    if (session != null && (session != fixture.Session || waves > 0) && !session.IsBattleRunning)
                        session.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                    double refresh = Now - start;
                    fixture.Refresh();
                    bool spinner = fixture.Overlay.IsShowingIndicator;
                    bool expect = !full && !canceled && waves == 0 && fixture.Loading != null;
                    if (!expect || refresh < .995) Check(!spinner, "early or unexpected spinner");
                    if (expect && refresh >= 1.005) Check(spinner, "missing spinner");
                    sawSpinner |= spinner;
                    await UniTask.WaitForEndOfFrame();
                    double time = Now;
                    float field = (float)alpha.GetValue(fade);
                    bool visible = screen.gameObject.activeInHierarchy;
                    bool failed = error.gameObject.activeInHierarchy;
                    float opacity = visible ? screen.group.alpha : 0;
                    bool dark = full ? opacity == 1 : fade.IsDark;
                    if (dark && covered < 0) covered = time;
                    if (!canceled && !failed && waves > 0 && !visible && !fade.IsFading && field == 0 && revealed < 0)
                        revealed = time;
                    var monster = session?.Monsters.FirstOrDefault();
                    long wait = monster == null ? -1 : (long)attack.GetValue(monster) - CombatMotion.NowUs;
                    bool changed = !ReferenceEquals(previous, instance.GetValue(background));
                    bool tracking = intro.Follow != null;
                    float cameraY = camera.transform.position.y;
                    if (tracking && !sawTracking)
                    {
                        sawTracking = true; Mark("boss-follow");
                        // 공개 중 시작한 정산은 연출보다 먼저, 연출 중 시작한 정산은 연출보다 늦게 끝낸다.
                        if (offline != OfflinePause.None) PauseOffline(offline == OfflinePause.Intro);
                    }
                    sawIntro |= tracking && Mathf.Abs(cameraY) > .1f;
                    if (tracking)
                    {
                        longestIntroFrame = Mathf.Max(longestIntroFrame, Time.unscaledDeltaTime);
                        Check(Time.timeScale == 0 && battles == 0 && session?.RemainingTime == remaining,
                            "combat or timer advanced during boss intro");
                    }
                    string phase = failed ? "error" : canceled ? "canceled" : revealed >= 0 ? battles > 0 ? "battle" : sawIntro ? "approach" : "intro" :
                        waves > 0 ? "reveal" : spinner ? "spinner" : dark ? "dark" : "cover";
                    if (video && lastFrame >= 0) Check(Time.frameCount == lastFrame + 1, "missing video frame");
                    lastFrame = Time.frameCount;
                    string file = video ? $"{name}-{shots.Count:D5}.jpg" : phase == last ? "" : $"{name}-{Time.frameCount}-{phase}.jpg";
                    trace.WriteLine(FormattableString.Invariant($"{Time.frameCount}\t{time:F6}\t{phase}\t{field:F4}\t{opacity:F4}\t{spinner}\t{background.CurrentPresetId}\t{session?.RemainingMonsterCount}\t{battles}\t{session?.RemainingTime}\t{wait}\t{file}\t{cameraY:F4}\t{Time.timeScale:F2}"));
                    if (file.Length != 0)
                    {
                        var image = ScreenCapture.CaptureScreenshotAsTexture();
                        shots.Add((file, image));
                        // 배경만 검고 전투원이 노출되는 정렬 오류는 페이드 알파로 잡히지 않는다.
                        if (!full && !spinner && !failed && phase != last && (dark || field >= .9999f))
                        {
                            int lit = 0;
                            foreach (var pixel in image.GetPixels32())
                                if (pixel.r > 8 || pixel.g > 8 || pixel.b > 8) lit++;
                            Mark($"black-frame litPixels={lit} monsters={session?.RemainingMonsterCount ?? 0}");
                            Check(lit == 0, $"battlefield visible under opaque fade ({lit} lit pixels, {file})");
                        }
                        last = phase;
                    }
                    Check(!failed || failure != Failure.None, "unexpected error popup");
                    Check(full ? fade.Revision == revision && field == 0 : !visible, "duplicate or wrong cover");
                    if (!released || failure == Failure.Resources || canceled) Check(!changed && battles == 0, "stale or failed apply");
                    if (failure != Failure.None)
                        Check(waves == 0 && battles == 0 && !sawTracking && (covered < 0 || dark), "failed stage exposed or started");
                    else
                    {
                        bool replaceField = !reuse || source.Encounter.EnvironmentPoolId != destination.Encounter.EnvironmentPoolId ||
                            source.Encounter.FixedPresetId != destination.Encounter.FixedPresetId;
                        Check(waves <= 1 && battles <= 1 && changed == (replaceField && waves == 1), "background and spawn must change together once");
                        if (waves == 1 && reuse && replaceField)
                            Check(background.CurrentPoolId == destination.Encounter.EnvironmentPoolId &&
                                (string.IsNullOrEmpty(destination.Encounter.FixedPresetId) ||
                                 background.CurrentPresetId == destination.Encounter.FixedPresetId), "wrong wave background");
                        if (waves == 1) Check(monster != null && applied - start >= .295, "early or empty spawn");
                    }
                    if (!canceled && !failed && revealed < 0)
                    {
                        Check(battles == 0 && !tracking, "battle or boss intro before reveal");
                        if (reincarnate) Check(manager.BattleHeld && Time.timeScale == 0, "reincarnation resumed before reveal");
                        Check(full ? visible && ui.GameplayInputBlocked : ui.GameplayInputBlocked == spinner,
                            "incorrect input cover");
                        if (StageParser.GetStageType(target) == eStageType.Main && StageParser.IsBossWave(target))
                            Check(ChangeJob.CanQueueChange, "main boss blocks job change");
                        if (monster != null)
                        {
                            if (!remaining.HasValue) { remaining = session.RemainingTime; position = monster.transform.position; }
                            Check(session.AwaitingReveal && session.RemainingTime == remaining && position == monster.transform.position &&
                                wait == 250000 && !monster.IsAttackLocked, "movement, timer or attack during reveal");
                            foreach (var player in user._players)
                                Check(player.transform.position == CombatViewport.Formation(player.PlayerIndex) && !player.IsInAttackAnimation,
                                    "party moved or attacked during reveal");
                        }
                    }
                    if (failed)
                    {
                        ui.RequestBack();
                        Check(dark && error.gameObject.activeInHierarchy && error.confirm.IsInteractable() &&
                            fixture.Loading == null && !manager.BattleHeld, "error cover, recovery button or pause ownership");
                        Check(session == null && ui.GameplayInputBlocked && LocalProgression.State.ActiveBattleId == null,
                            "failed transition left a battle or released input");
                        Check(spawnFailed == (failure == Failure.Spawn) && manager.IsHuntSyncFailed == (failure == Failure.Binding),
                            "wrong failure path");
                        if (failure == Failure.Binding)
                            Check(Time.timeScale == 0 && LocalProgression.State.MainBattle?.RunId == state.MainBattle.RunId,
                                "lost settlement hold or server run");
                        break;
                    }
                    if (canceled && released && elapsed >= delay + .15)
                    {
                        Check(!visible && !ui.GameplayInputBlocked && !manager.BattleHeld && fixture.Loading == null, "cancel cleanup");
                        break;
                    }
                    if (revealed >= 0 && battles == 1)
                    {
                        Check(covered >= 0 && revealed - applied >= .295, "missing cover or short reveal");
                        Check(fought - applied >= .295 && fought - start >= .6, "battle started before reveal");
                        if (StageParser.IsBossWave(target))
                        {
                            Check(sawTracking, $"battle began without boss tracking (boss spawned={monster?.IsBalanceBoss})");
                            Check(sawIntro, "boss tracking started without camera movement");
                            // 접근, 정지, 복귀 코루틴은 각 경계에서 한 프레임씩 차이가 날 수 있다.
                            double duration = 2 * (float)Field(typeof(StageCameraDirector), "_blendDuration").GetValue(director) +
                                (float)Field(typeof(StageCameraDirector), "_bossHoldDuration").GetValue(director);
                            if (offline == OfflinePause.Intro)
                            {
                                for (int i = 0; i < 3; i++)
                                {
                                    await UniTask.NextFrame();
                                    session.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                                    Check(manager.BattleHeld && Time.timeScale == 0 && session.RemainingTime == remaining,
                                        "boss intro released the offline pause or consumed battle time");
                                }
                                PauseOffline(false);
                            }
                            Mark(FormattableString.Invariant($"intro-seconds={fought - revealed:F3} restored-speed={Time.timeScale:F2}"));
                            Check(!tracking && Math.Abs(fought - revealed - duration) <= 6 * longestIntroFrame,
                                "boss camera did not finish on unscaled time");
                        }
                        if (repeat)
                            Check(session == fixture.Session && session.SetGeneration == 2 && session.IsBattleRunning &&
                                session.RunId == LocalProgression.State.ActiveBattleId && session.LastKillSequence == 7 &&
                                LocalProgression.State.LastKillSequence == 7,
                                "repeat hunt lost its run or advanced more than one set");
                        else if (reuse)
                            Check(session != fixture.Session && session.Definition.Id == target && fought - cleared >= 1.5,
                                "ordinary wave skipped hold or switched to the wrong stage");
                        else if (from == target && acceptedDungeon != null)
                            Check(session != fixture.Session && session.Definition.Id == target && session.RunId == LocalProgression.State.ActiveBattleId &&
                                LocalProgression.State.ActiveDungeon == acceptedDungeon && LocalProgression.State.GoldTickets == tickets,
                                "dungeon retry did not use the accepted run or changed tickets");
                        Check(!ui.GameplayInputBlocked && !manager.BattleHeld && fixture.Loading == null && Time.timeScale == speed, "release state");
                        if (offline != OfflinePause.None)
                        {
                            await UniTask.NextFrame();
                            session.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                            Check(session.RemainingTime < remaining && Time.timeScale == speed, "timer did not resume at the original speed");
                        }
                        if (delay <= .1) Check(applied - start < .7, "unnecessary grace wait");
                        break;
                    }
                    await UniTask.NextFrame();
                }
                Check(sawSpinner == (delay >= 1 && !full), "spinner window");
                Check(fixture.Transport.Unexpected == 0 && fixture.Transport.GetPendingMessages() == 0, "unexpected transport");
                Mark("pass");
            }
            finally
            {
                Application.logMessageReceived -= Log;
                if (offline != OfflinePause.None) manager.PauseMainBattleForOfflineClaim(false);
                if (failure == Failure.Binding) MainWaveProgression.ReceiveServerState(false);
                fixture.Call("EndStageLoading");
                fixture.Call("EndSession");
                ui.Loading.Cancel();
                MonsterSpawner.Instance = null;
                Object.DestroyImmediate(root);
                spawner.Clear();
                Mark("encode-start");
                try
                {
                    foreach (var shot in shots)
                        File.WriteAllBytes(Path.Combine(Output, shot.file), shot.texture.EncodeToJPG(95));
                }
                finally
                {
                    foreach (var shot in shots) Object.DestroyImmediate(shot.texture);
                    Mark("encode-end");
                    File.WriteAllText(Path.Combine(Output, name + ".tsv"), trace.ToString());
                }
            }
        }
    }
}
#endif
