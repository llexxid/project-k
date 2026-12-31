using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using KingdomIdle.Balance;
using KingdomIdle.Rewards;
using Scripts.Core;
using Scripts.Core.Manager;
using Scripts.Core.Utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace KingdomIdle.UGUI.Editor
{
    // 빈 씬 PlayMode 전용. UIManager의 게임 초기화를 실행하지 않고 카탈로그 프리팹만 연결한다.
    public sealed class FullLoadingUiAcceptance
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly string output = Path.Combine(Path.GetTempPath(), "ProjectK-Loading-20261229",
            $"UI-{Screen.width}x{Screen.height}-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
        private readonly Vector2 center = new(Screen.width / 2f, Screen.height / 2f);
        private UIManager ui;
        private LoadingOverlayView full;
        private GameplayLoadingOverlayView dim;
        private LoadingErrorPopupView error;
        private Button hud;
        private ScrollRect scroll;
        private int clicks;
        private Action refresh;
        private StreamWriter log;
        private static double Now => Time.realtimeSinceStartupAsDouble;

        public static string Start()
        {
            if (!Application.isPlaying || EditorApplication.isPaused || SceneManager.sceneCount != 1 ||
                SceneManager.GetActiveScene().rootCount != 0 || LocalProgression.IsReady ||
                !string.IsNullOrEmpty(LocalProgression.AccountKey) || NetworkManager.Instance != null ||
                UserManager.Instance != null || StageManager.Instance != null || UIManager.Instance != null ||
                EventSystem.current != null || GameplayLoading.IsInputBlocked || GameplayLoading.IsVisible)
                throw new InvalidOperationException("Use unpaused empty PlayMode without a session or pending work.");
            var test = new FullLoadingUiAcceptance();
            Directory.CreateDirectory(test.output);
            test.Run().Forget();
            return test.output;
        }

        private async UniTask Run()
        {
            using var writer = new StreamWriter(Path.Combine(output, "timeline.txt")) { AutoFlush = true };
            log = writer;
            var generation = LocalProgression.AccountGeneration;
            var random = UnityEngine.Random.state;
            float scale = Time.timeScale;
            var root = new GameObject("FullLoadingUiAcceptance", typeof(Camera), typeof(EventSystem));
            var canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var host = new GameObject("InactiveHost");
            host.SetActive(false);
            host.transform.SetParent(root.transform);
            var instance = typeof(UIManager).GetProperty(nameof(UIManager.Instance));
            try
            {
                root.GetComponent<Camera>().clearFlags = CameraClearFlags.SolidColor;
                ui = host.AddComponent<UIManager>();
                instance.SetValue(null, ui);
                ui.catalog = AssetDatabase.LoadAssetAtPath<UIViewCatalog>("Assets/UGUI/UIViewCatalog.asset");
                canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = canvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1080, 1920);
                var safe = Layer("SimulatedSafeArea", canvas.transform);
                ui.layerScreens = Layer("Screens", safe);
                var image = ui.layerScreens.gameObject.AddComponent<Image>();
                hud = ui.layerScreens.gameObject.AddComponent<Button>();
                hud.targetGraphic = image;
                hud.targetGraphic.color = new Color(.15f, .25f, .35f);
                hud.onClick.AddListener(() => clicks++);
                scroll = hud.gameObject.AddComponent<ScrollRect>();
                scroll.content = Layer("Content", ui.layerScreens);
                scroll.content.sizeDelta = new Vector2(0, 1000);
                scroll.movementType = ScrollRect.MovementType.Unrestricted;
                ui.layerOverlays = Layer("Overlays", safe);
                typeof(UIManager).GetMethod("BuildOverlays", Private).Invoke(ui, null);
                refresh = (Action)typeof(UIManager).GetMethod("RefreshLoading", Private).CreateDelegate(typeof(Action), ui);
                full = canvas.GetComponentInChildren<LoadingOverlayView>(true);
                dim = canvas.GetComponentInChildren<GameplayLoadingOverlayView>(true);
                error = canvas.GetComponentInChildren<LoadingErrorPopupView>(true);
                // GraphicRaycaster는 아직 그려지지 않은 그래픽(depth == -1)을 제외한다.
                Mark($"before render hudDepth={image.depth} rendered={Time.renderedFrameCount}");
                await Capture("baseline");
                var surface = canvas.GetComponent<Canvas>();
                Mark($"rendered={Time.renderedFrameCount} canvas={surface.pixelRect} display={surface.targetDisplay} " +
                    $"events={EventSystem.current == root.GetComponent<EventSystem>()} " +
                    $"raycaster={RaycasterManager.GetRaycasters().Contains(canvas.GetComponent<GraphicRaycaster>())} " +
                    $"hudActive={image.isActiveAndEnabled} registered={GraphicRegistry.GetRaycastableGraphicsForCanvas(surface).Contains(image)} " +
                    $"depth={image.depth} cull={image.canvasRenderer.cull} inside={RectTransformUtility.RectangleContainsScreenPoint(image.rectTransform, center)}");
                Check(Hit(center) == hud.gameObject && error && full && dim, "catalog and baseline HUD");
                ProbeHud("baseline", unlocked: true);
                using (GameplayLoading.Begin("immediate", blockInput: true))
                {
                    refresh();
                    ProbeHud("transparent");
                }
                refresh();
                Time.timeScale = 0;
                await Captions(safe);
                await Rewards();
                Time.timeScale = 3;
                await Independent();
                refresh();
                Check(!ui.GameplayInputBlocked && !ui.IsLoadingVisible && hud.IsInteractable() &&
                    Hit(center) == hud.gameObject && !LocalProgression.IsReady &&
                    generation == LocalProgression.AccountGeneration && string.IsNullOrEmpty(LocalProgression.AccountKey),
                    "no residual blocker or account change");
                await Capture("released");
                Mark("PASS");
            }
            catch (Exception e) { Mark("FAIL " + e); throw; }
            finally
            {
                Time.timeScale = scale;
                UnityEngine.Random.state = random;
                instance.SetValue(null, null);
                try { ui?.Loading?.Cancel(); }
                finally { Object.DestroyImmediate(canvas); Object.DestroyImmediate(root); }
            }
        }

        private static RectTransform Layer(string name, Transform parent)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = rect.anchoredPosition = Vector2.zero;
            return rect;
        }

        private async UniTask Captions(RectTransform safe)
        {
            var original = full.messages;
            Check(original.Distinct().Count() > 1 && full.indicator.frames.Length == 8 &&
                full.indicator.frames.All(s => s != null) && full.indicator.frames.SequenceEqual(dim.indicator.frames),
                "shared eight frames and serialized messages");
            var baked = new HashSet<uint>(full.caption.font.characterTable.Select(c => c.unicode));
            Check(string.Concat(original).Where(c => c >= '가' && c <= '힣').All(c => baked.Contains(c)),
                "loading captions need no dynamic Hangul glyphs");
            full.messages = new[] { "", " " };
            ui.Loading.BeginTransition(true);
            Check(!full.caption.gameObject.activeSelf && full.indicator.isActiveAndEnabled, "empty messages");
            await Capture("empty");
            ui.Loading.Cancel();
            full.messages = new[] { "고정 문구" };
            ui.Loading.BeginTransition(true);
            await UniTask.Delay(TimeSpan.FromSeconds(2.1), DelayType.Realtime);
            Check(full.caption.isActiveAndEnabled && full.caption.text == "고정 문구", "single message");
            await Capture("single");
            ui.Loading.Cancel();

            full.messages = original;
            double changed = Now;
            ui.Loading.BeginTransition(true);
            safe.anchorMin = new Vector2(.04f, .06f);
            safe.anchorMax = new Vector2(.98f, .9f);
            var frames = new HashSet<Sprite>();
            Sprite previous = null;
            double firstFrame = 0;
            int changes = 0;
            string last = full.caption.text;
            for (int i = 0; i < 2; ++i)
            {
                while (last == full.caption.text && Now - changed < 2.5)
                {
                    await UniTask.NextFrame(PlayerLoopTiming.LastPostLateUpdate);
                    var sprite = full.indicator.image.sprite;
                    frames.Add(sprite);
                    if (sprite == previous) continue;
                    previous = sprite;
                    if (++changes == 1) firstFrame = Now;
                    Mark("spinner " + sprite.name);
                }
                Check(last != full.caption.text && original.Contains(full.caption.text) &&
                    Now - changed >= 1.9 && Now - changed < 2.5, "caption " + full.caption.text);
                changed = Now;
                last = full.caption.text;
            }
            double secondsPerFrame = (Now - firstFrame) / changes;
            Check(frames.SetEquals(full.indicator.frames) && Time.timeScale == 0 &&
                secondsPerFrame > .08 && secondsPerFrame < .125, "paused animation " + secondsPerFrame);
            Check(full.background.GetComponent<Image>().color == Color.black && full.group.alpha == 1 &&
                Inside(safe, full.caption.rectTransform), "black cover and safe caption");
            foreach (var p in new[] { Vector2.one, center * 2 - Vector2.one,
                new Vector2(1, Screen.height - 1), new Vector2(Screen.width - 1, 1) })
                Check(Hit(p).transform.IsChildOf(full.transform), "covered corner " + p);
            await Capture("notch");
            ui.Loading.Cancel();
        }

        private async UniTask Rewards()
        {
            using var a = ui.BeginRewardRequest("first", () => false);
            ProbeHud("reward-transparent");
            using var b = ui.BeginRewardRequest("second", () => false);
            var owner = ui.Loading.BeginTransition();
            ProbeHud("cover-start");
            await Fade(owner.CoverAsync(), .3, "cover");
            ui.CompleteRewardRequest(a, new[] { new RewardGrant(eCurrency.Gold, 11) });
            ui.CompleteRewardRequest(b, new[] { new RewardGrant(eCurrency.Gold, 22) });
            ui.RequestBack();
            Check(!a.IsDisposed && !b.IsDisposed && !dim.IsShowingIndicator && owner.IsCurrent, "back under full");
            await Capture("hidden-reward");
            async UniTask RevealToResult()
            {
                await owner.RevealAsync();
                ProbeHud("reveal-to-result");
            }
            await Fade(RevealToResult(), .3, "reveal");
            foreach (int amount in new[] { 11, 22 })
            {
                await UniTask.Delay(TimeSpan.FromSeconds(.3), DelayType.Realtime);
                var result = ui.layerOverlays.GetComponentsInChildren<RewardPopupView>().Single();
                Check(ui.GameplayInputBlocked && !hud.IsInteractable() && result.closeButton.IsInteractable() &&
                    result.slots.GetComponentInChildren<RewardSlotView>().quantity.text == amount.ToString() &&
                    Hit(center).transform.IsChildOf(result.transform), "owned reward " + amount);
                await Capture("reward-" + amount);
                ui.RequestBack();
                Check(a.IsDisposed && b.IsDisposed == (amount == 22), "ordered scope release");
            }
            Check(!ui.GameplayInputBlocked && Hit(center) == hud.gameObject, "last reward released");
            ProbeHud("reward released", unlocked: true);
        }

        private async UniTask Fade(UniTask task, double duration, string name)
        {
            double start = Now;
            int firstFrame = Time.frameCount;
            Mark(name);
            while (!task.GetAwaiter().IsCompleted)
            {
                if (Now - start > 3 || !ui.GameplayInputBlocked || hud.IsInteractable() ||
                    dim.gameObject.activeSelf || !full.isActiveAndEnabled ||
                    ((Time.frameCount != firstFrame || full.group.alpha > 0) && !Hit(center).transform.IsChildOf(full.transform)))
                    throw new InvalidOperationException(name + " timeout or input leak");
                Mark(name + " alpha=" + full.group.alpha);
                await UniTask.NextFrame(PlayerLoopTiming.LastPostLateUpdate);
            }
            await task;
            Check(Now - start >= duration - .03 && Now - start < duration + .25, name + " complete");
        }

        private async UniTask Independent()
        {
            int applied = 0;
            double start = Now;
            await ui.Loading.RunTransitionAsync(_ =>
            {
                Check(full.group.alpha == 1 && Now - start >= .29, "instant prepare after cover");
                applied++;
                start = Now;
                return UniTask.CompletedTask;
            }, CancellationToken.None);
            Check(applied == 1 && !ui.GameplayInputBlocked && Now - start >= .29 && Time.timeScale == 3,
                "independent reveal at 3x");

            using var other = GameplayLoading.Begin("unrelated", blockInput: true);
            var failure = new InvalidOperationException("fixture");
            try
            {
                await ui.Loading.RunTransitionAsync(_ => UniTask.FromException(failure), CancellationToken.None);
                throw new InvalidOperationException("failed transition returned successfully");
            }
            catch (InvalidOperationException e) when (e == failure) { }
            ui.RequestBack();
            Check(error.isActiveAndEnabled && error.label.text == "게임 종료" && full.group.alpha == 1 &&
                !full.indicator.isActiveAndEnabled && !full.caption.isActiveAndEnabled, "failed prepare stays covered");
            await Capture("failure");
            int retries = 0;
            var failed = ui.Loading.Current;
            failed.ShowError("저장 복구 검사", () => retries++, "다시 확인");
            await Capture("retry");
            var outside = center * .25f;
            ExecuteEvents.ExecuteHierarchy(Hit(outside), new PointerEventData(EventSystem.current)
                { position = outside, button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
            ui.RequestBack();
            var button = (RectTransform)error.confirm.transform;
            var window = (RectTransform)error.transform.Find("Window");
            var overlays = ui.layerOverlays;
            var originalSize = overlays.sizeDelta;
            var originalScale = window.localScale;
            overlays.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 340f);
            await UniTask.WaitForEndOfFrame();
            Check(Inside(overlays, window) && Inside(overlays, button) &&
                Hit(button.TransformPoint(button.rect.center)).transform.IsChildOf(button), "short viewport retry reachable");
            overlays.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, window.rect.height + 80f);
            overlays.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, window.rect.width * .5f);
            Check(Inside(overlays, window) && Mathf.Approximately(window.localScale.x, .5f), "narrow error window");
            overlays.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, window.rect.width + 60f);
            Check(window.localScale == Vector3.one, "full size error window");
            overlays.sizeDelta = originalSize;
            await UniTask.WaitForEndOfFrame();
            Check(Inside(overlays, window) && window.localScale == originalScale, "error window restored after resize");
            var point = (Vector2)button.TransformPoint(button.rect.center);
            var target = Hit(point);
            Check(retries == 0 && error.isActiveAndEnabled && error.label.text == "다시 확인" && error.confirm.IsInteractable() &&
                Inside(ui.layerOverlays, button) && target.transform.IsChildOf(button), "retry reachable");
            ExecuteEvents.ExecuteHierarchy(target, new PointerEventData(EventSystem.current)
                { position = point, button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
            Check(retries == 1 && !error.isActiveAndEnabled && failed.IsCurrent, "retry once");
            await failed.RevealAsync();
            await CheckDimHandoff("retry-to-locked-dim", other);
            await Capture("resumed");
            other.Dispose();
            refresh();
            ProbeHud("locked dim released", unlocked: true);

            using (var delayed = GameplayLoading.Begin("default"))
            {
                var owner = ui.Loading.BeginTransition();
                ProbeHud("cover-from-idle");
                await owner.CoverAsync();
                await owner.RevealAsync();
                Check(!delayed.BlocksInput && ui.GameplayInputBlocked, "visible overlay blocks input without an immediate request lock");
                await CheckDimHandoff("reveal-to-default-dim", delayed);
            }
            refresh();
            ProbeHud("default dim released", unlocked: true);

            using var stop = new CancellationTokenSource();
            var pending = new UniTaskCompletionSource();
            var started = new UniTaskCompletionSource();
            var task = ui.Loading.RunTransitionAsync(_ =>
            {
                started.TrySetResult();
                return pending.Task;
            }, stop.Token);
            await started.Task.Timeout(TimeSpan.FromSeconds(3), DelayType.Realtime);
            var old = ui.Loading.Current;
            stop.Cancel();
            var current = ui.Loading.BeginTransition(true);
            pending.TrySetResult();
            Check(await task.SuppressCancellationThrow() && current.IsCurrent, "cancelled late completion");
            old.ShowError("stale");
            Check(!error.isActiveAndEnabled && current.IsCurrent, "stale error ignored");

            // 실제 계정이나 저장 세대는 건드리지 않고 이 전환의 소유권만 만료시킨다.
            var scope = (GameplayLoading.Scope)typeof(LoadingController.Transition)
                .GetField("_account", Private).GetValue(current);
            scope.Dispose();
            refresh();
            current.ShowError("expired");
            Check(!current.IsCurrent && !error.isActiveAndEnabled && !full.isActiveAndEnabled &&
                ui.Loading.Current == null, "expired account owner");
        }

        private async UniTask CheckDimHandoff(string phase, GameplayLoading.Scope scope)
        {
            ProbeHud(phase);
            Check(!full.isActiveAndEnabled && !error.isActiveAndEnabled && dim.IsShowingIndicator &&
                Mathf.Approximately(dim.dim.color.a, .3f), "same-frame presentation");
            Check(!scope.IsDisposed && (!scope.BlocksInput || (GameplayLoading.IsInputBlocked &&
                ui.GameplayInputBlocked && !hud.IsInteractable())), "same-frame input ownership");
            await UniTask.WaitForEndOfFrame();
            var hit = ProbeHud("rendered " + phase);
            Check(hit != null && hit.transform.IsChildOf(dim.transform) &&
                (!scope.BlocksInput || (ui.GameplayInputBlocked && !hud.IsInteractable())), "rendered dim");
        }

        private GameObject ProbeHud(string phase, bool unlocked = false)
        {
            // 강제 갱신 없이 첫 렌더 전의 적중 결과를 사용한다. 차단막 깊이가 -1이어도 HUD가 잡히면 실패다.
            var pointer = new PointerEventData(EventSystem.current)
                { position = center, button = PointerEventData.InputButton.Left, scrollDelta = Vector2.down };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            var hit = hits.FirstOrDefault().gameObject;
            int before = clicks;
            var position = scroll.content.anchoredPosition;
            if (hit != null && hit.transform.IsChildOf(hud.transform))
            {
                ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerClickHandler);
                ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.scrollHandler);
            }
            bool reached = hits.Any(h => h.gameObject.transform.IsChildOf(hud.transform));
            bool moved = position != scroll.content.anchoredPosition;
            Mark($"{phase} hit={hit?.name ?? "none"} depth(full,dim,hud)={full.background.GetComponent<Image>().depth}," +
                $"{dim.dim.depth},{hud.targetGraphic.depth} reached={reached} blocked={ui.GameplayInputBlocked} " +
                $"interactable={hud.IsInteractable()} clicks={clicks - before} scroll={moved}");
            Check(reached == unlocked && clicks - before == (unlocked ? 1 : 0) && moved == unlocked, phase);
            return hit;
        }

        private static bool Inside(RectTransform area, RectTransform child)
        {
            var corners = new Vector3[4];
            child.GetWorldCorners(corners);
            var r = area.rect;
            return corners.All(c =>
            {
                var p = area.InverseTransformPoint(c);
                return p.x >= r.xMin - 1 && p.x <= r.xMax + 1 && p.y >= r.yMin - 1 && p.y <= r.yMax + 1;
            });
        }

        private static GameObject Hit(Vector2 point)
        {
            Canvas.ForceUpdateCanvases();
            var hits = new List<RaycastResult>();
            var events = EventSystem.current;
            events.RaycastAll(new PointerEventData(events) { position = point }, hits);
            if (hits.Count == 0) throw new InvalidOperationException("No raycast at " + point);
            return hits[0].gameObject;
        }

        private async UniTask Capture(string name)
        {
            await UniTask.NextFrame();
            await UniTask.WaitForEndOfFrame();
            Mark(name + ".png");
            var image = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                File.WriteAllBytes(Path.Combine(output, name + ".png"), image.EncodeToPNG());
                if (name == "notch")
                    foreach (int x in new[] { 0, image.width - 1 })
                        foreach (int y in new[] { 0, image.height - 1 })
                            Check(image.GetPixel(x, y).maxColorComponent < .03f, $"black pixel {x},{y}");
            }
            finally { Object.DestroyImmediate(image); }
            await UniTask.NextFrame();
        }

        private void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            Mark(name);
        }

        private void Mark(string name) => log.WriteLine($"{Now:F4} frame={Time.frameCount} speed={Time.timeScale} {name}");
    }
}
