using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using PlayFab;
using PlayFab.ClientModels;
using Scripts.Core;
using Scripts.Core.Manager;
using TMPro;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    public sealed partial class ClientAccessGate : MonoBehaviour
    {
        private readonly TaskCompletionSource<bool> _completion = new();
        private readonly CancellationTokenSource _lifetime = new();
        private UIManager _host;
        private PlayFabClientInstanceAPI _client;
        private Func<bool> _isCurrent;
        private RectTransform _panel, _progress, _progressFill;
        private UnityEngine.UI.Image _dim;
        private TMP_Text _title, _message, _retryLabel, _progressLabel;
        private UnityEngine.UI.Button _retry, _update;
        private UniTaskCompletionSource _confirmation;
        private string _updateUrl;
        private bool _checking, _showingPatch;
        private long _displayedBytes = -1, _displayedTotal = -1;

        private bool IsCurrent => this != null && !_completion.Task.IsCompleted && _host != null && _isCurrent();

#if UNITY_EDITOR
        public static bool SkipInEditor
        {
            get => UnityEditor.SessionState.GetBool("KingdomIdle.SkipClientAccessCheck", false);
            set => UnityEditor.SessionState.SetBool("KingdomIdle.SkipClientAccessCheck", value);
        }
#endif

        public static Task<bool> WaitAsync(PlayFabClientInstanceAPI client, Func<bool> isCurrent)
        {
            var host = UIManager.Instance;
            if (host == null || host.Catalog == null || host.Catalog.defaultFont == null || host.LayerOverlays == null)
                throw new InvalidOperationException("Client access UI is not ready.");
            var root = Rect("ClientAccessGate", host.LayerOverlays);
            var gate = root.gameObject.AddComponent<ClientAccessGate>();
            gate._host = host;
            gate._client = client;
            gate._isCurrent = isCurrent;
            gate.BuildView(host.Catalog);
            gate.Check();
            return gate._completion.Task;
        }

        private async void Check()
        {
            if (_checking || !IsCurrent) return;
            _checking = true;
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
            _retry.interactable = false;
            _update.gameObject.SetActive(false);
            try
            {
                if (!await CheckAccessPolicy() || !IsCurrent || !await PrepareResources() || !IsCurrent) return;

                _panel.gameObject.SetActive(false);
                _progress.gameObject.SetActive(false);
                _dim.enabled = false;
                GetComponent<ModalBackHandler>().enabled = false;
                _showingPatch = true;
                NoticePopupController.ShowTitlePatchThen(_host, () =>
                {
                    _showingPatch = false;
                    Finish(IsCurrent);
                });
            }
            finally
            {
                _checking = false;
                if (IsCurrent && !_showingPatch)
                {
                    _retry.gameObject.SetActive(true);
                    _retry.interactable = true;
                    UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(_retry.gameObject);
                }
            }
        }

        private async Task<bool> CheckAccessPolicy()
        {
#if UNITY_EDITOR
            if (SkipInEditor)
            {
                Debug.LogWarning("[ClientAccessGate] Editor-only access check bypass is enabled.");
                return true;
            }
#endif
            _title.text = "접속 확인";
            _message.text = "게임 접속 가능 여부를 확인하고 있습니다.";
            _retryLabel.text = Localize("다시 확인", "Check again");
            try
            {
                var received = new TaskCompletionSource<GetTitleDataResult>();
                _client.GetTitleData(new GetTitleDataRequest { Keys = new List<string> { ClientAccessPolicy.TitleDataKey } },
                    result => received.TrySetResult(result), error => received.TrySetResult(null));
                await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(15), _lifetime.Token));
                if (!IsCurrent) return false;
                if (!received.Task.IsCompleted || received.Task.Result == null)
                    throw new InvalidOperationException("Client access settings could not be retrieved.");
                var data = received.Task.Result.Data;
                // A successful response without the key keeps pre-configuration clients working.
                if (data == null || !data.TryGetValue(ClientAccessPolicy.TitleDataKey, out string json))
                    return true;
                var policy = ClientAccessPolicy.Parse(json);
                switch (policy.Evaluate(Application.version))
                {
                    case ClientAccessState.Allowed:
                        return true;
                    case ClientAccessState.UpdateRequired:
                        _title.text = "업데이트 안내";
                        _message.text = $"새 버전으로 업데이트해 주세요.\n\n현재 버전 {Application.version}\n최소 지원 버전 {policy.MinimumVersion}";
                        _updateUrl = policy.UpdateUrl;
                        _update.gameObject.SetActive(true);
                        break;
                }
            }
            catch (Exception ex)
            {
                if (!IsCurrent) return false;
                Debug.LogWarning("[ClientAccessGate] Access check failed: " + ex.GetType().Name);
                _title.text = "접속 확인 실패";
                _message.text = "접속 정보를 확인하지 못했습니다.\n인터넷 연결을 확인한 뒤 다시 시도해 주세요.";
            }
            return false;
        }

        private async UniTask<bool> PrepareResources()
        {
            _retry.gameObject.SetActive(false);
            _title.text = Localize("리소스 확인", "Checking resources");
            _message.text = Localize("게임 리소스를 확인하고 있습니다.", "Checking game resources.");
            try
            {
                var network = NetworkManager.Instance;
                var result = await VerifyAsync(network.CheckContentAccessAsync, PrepareContent, WaitForUpdate,
                    () => IsCurrent, () => Time.realtimeSinceStartupAsDouble);
                if (!IsCurrent) return false;
                if (result.Allowed)
                {
                    network.ContentVersion = result.RequiredContentVersion;
                    return true;
                }
                ShowAccessMessage(result.DisplayTitle, result.DisplayMessage);
                return false;
            }
            catch (ChannelChangedException)
            {
                if (!IsCurrent) return false;
                ShowAccessMessage("재시작 안내", "계정의 리소스가 달라졌습니다. 게임을 종료한 뒤 다시 실행해 주세요.");
                SetQuitAction();
                return false;
            }
            catch (OperationCanceledException) when (!IsCurrent || _lifetime.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                if (!IsCurrent) return false;
                Debug.LogWarning("[ClientAccessGate] Resource preparation failed: " + ex);
                _progress.gameObject.SetActive(false);
                _panel.gameObject.SetActive(true);
                _dim.color = UguiTheme.DimHeavy;
                _title.text = Localize("리소스 준비 실패", "Resources unavailable");
#if UNITY_EDITOR
                _message.text = "에디터의 로컬 리소스를 확인해 주세요.\n" + ex.Message;
#else
                _message.text = ex is RemoteContentStartupException { CheckingCatalog: true }
                    ? Localize("리소스 업데이트를 확인하지 못했습니다.\n인터넷 연결을 확인한 뒤 다시 시도해 주세요.",
                        "Could not check for resource updates.\nCheck your internet connection and try again.")
                    : Localize("리소스를 다운로드하지 못했습니다.\n인터넷 연결을 확인한 뒤 다시 시도해 주세요.",
                        "Could not download resources.\nCheck your internet connection and try again.");
#endif
                _retryLabel.text = Localize("다시 시도", "Retry");
                return false;
            }
        }

        private void ShowAccessMessage(string title, string message)
        {
            _panel.gameObject.SetActive(true);
            _progress.gameObject.SetActive(false);
            _dim.color = UguiTheme.DimHeavy;
            _title.text = title;
            _message.text = message;
            _retryLabel.text = Localize("다시 확인", "Check again");
        }

        private UniTask<string> PrepareContent(ContentAccessResult before)
        {
#if UNITY_EDITOR
            if (before.Channel != "Test") throw new InvalidOperationException("에디터에서는 시험 계정으로 접속하세요.");
            RemoteSkillContent.PrepareEditor();
            if (!RemoteSkillContent.Ready) throw new RemoteContentStartupException(true);
            return UniTask.FromResult(before.RequiredContentVersion);
#else
            return RemoteContentStartup.PrepareAsync(before.Channel, ConfirmDownload, ShowProgress, _lifetime.Token);
#endif
        }

        private UniTask WaitForUpdate(double seconds)
        {
            ShowAccessMessage("리소스 확인", "리소스 업데이트를 기다리고 있습니다. 잠시 후 자동으로 다시 확인합니다.");
            _retry.gameObject.SetActive(false);
            return UniTask.Delay(TimeSpan.FromSeconds(seconds), ignoreTimeScale: true, cancellationToken: _lifetime.Token);
        }

        internal static async UniTask<ContentAccessResult> VerifyAsync(
            Func<bool, string, Task<ContentAccessResult>> check, Func<ContentAccessResult, UniTask<string>> prepare,
            Func<double, UniTask> delay, Func<bool> current, Func<double> now)
        {
            double start = 0;
            for (int retry = 0; current();)
            {
                var before = await check(true, "");
                if (!current()) break;
                if (!before.Allowed) return before;
                string version = await prepare(before);
                if (!current()) break;
                var after = await check(false, version);
                if (!current()) break;
                if (after.Allowed)
                {
                    RemoteContentStartup.CheckChannel(before.Channel, after.Channel);
                    if (before.RequiredContentVersion == version && after.RequiredContentVersion == version) return after;
                }
                else if (after.ErrorCode != 1101) return after;

                // 전파 지연만 최초 불일치 이후 5초 간격으로 재확인한다. 느린 요청이 지난 회차는 건너뛴다.
                if (retry == 0) start = now();
                double elapsed = now() - start;
                do { retry++; } while (retry <= 6 && retry * 5 < elapsed);
                if (retry > 6) return ContentAccessResult.RetryLater();
                await delay(retry * 5 - elapsed);
            }
            throw new OperationCanceledException();
        }

        private async UniTask ConfirmDownload(long total)
        {
            _lifetime.Token.ThrowIfCancellationRequested();
            if (!IsCurrent) throw new OperationCanceledException();
            _progress.gameObject.SetActive(false);
            _panel.gameObject.SetActive(true);
            _dim.color = UguiTheme.DimHeavy;
            _title.text = Localize("리소스 다운로드", "Resource download");
            _message.text = Localize($"다운로드 용량 {FormatSize(total)}\n\nWi-Fi 환경이 아닐 경우 추가 요금이 발생할 수 있습니다",
                $"Download size {FormatSize(total)}\n\nAdditional charges may apply outside Wi-Fi.");
            _retryLabel.text = Localize("확인", "OK");
            _confirmation = new UniTaskCompletionSource();
            _retry.gameObject.SetActive(true);
            _retry.interactable = true;
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(_retry.gameObject);

            await _confirmation.Task;
            ShowProgress(0, total);
        }

        private void UsePrimaryAction()
        {
            if (_confirmation == null)
            {
                Check();
                return;
            }
            var confirmation = _confirmation;
            _confirmation = null;
            _retry.interactable = false;
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
            confirmation.TrySetResult();
        }

        private void ShowProgress(long downloaded, long total)
        {
            if (!IsCurrent || total <= 0) return;
            downloaded = Math.Clamp(downloaded, 0, total);
            if (!_progress.gameObject.activeSelf)
            {
                _panel.gameObject.SetActive(false);
                _dim.color = new Color(0, 0, 0, .15f);
                _progress.gameObject.SetActive(true);
                _displayedBytes = _displayedTotal = -1;
            }
            if (_displayedBytes == downloaded && _displayedTotal == total) return;
            _displayedBytes = downloaded;
            _displayedTotal = total;
            double fraction = (double)downloaded / total;
            _progressFill.anchorMax = new Vector2((float)fraction, 1);
            _progressLabel.text = $"{Math.Floor(fraction * 100)}% ({FormatSize(downloaded)} / {FormatSize(total)})";
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1_000) return $"{bytes} B";
            if (bytes < 1_000_000) return $"{bytes / 1_000d:0.##} KB";
            return $"{bytes / 1_000_000d:0.##} MB";
        }

        private static string Localize(string korean, string english) => TitleLobbyPresentation.SavedEnglish ? english : korean;

        private void Update()
        {
            if (!IsCurrent) Finish(false);
        }

        private void Finish(bool allowed)
        {
            gameObject.SetActive(false);
            _completion.TrySetResult(allowed);
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            _completion.TrySetResult(false);
            if (_showingPatch) NoticePopupController.CloseForScreenChange();
            _lifetime.Cancel();
            _confirmation?.TrySetCanceled(_lifetime.Token);
            _lifetime.Dispose();
        }

        private void BuildView(UIViewCatalog catalog)
        {
            var root = (RectTransform)transform;
            Stretch(root);
            _dim = root.gameObject.AddComponent<UnityEngine.UI.Image>();
            _dim.color = UguiTheme.DimHeavy;
            ModalBackHandler.Bind(gameObject, () => { });
            var panel = Rect("Panel", root);
            _panel = panel;
            panel.anchorMin = panel.anchorMax = new Vector2(.5f, .5f);
            panel.sizeDelta = new Vector2(960, 860);
            var background = panel.gameObject.AddComponent<UnityEngine.UI.Image>();
            background.sprite = catalog.kitWindow;
            background.type = UnityEngine.UI.Image.Type.Sliced;
            background.color = UguiTheme.RusticPanelDeep;
            panel.gameObject.AddComponent<ModalSizeFitter>();
            _title = Text("Title", panel, catalog, 44, UguiTheme.AccentGold, 44, 100);
            _message = Text("Message", panel, catalog, 34, UguiTheme.Parchment, 158, 370);
            _message.enableAutoSizing = true;
            _message.fontSizeMin = 26;
            _message.fontSizeMax = 34;
            _update = Button("Update", "업데이트", panel, catalog, 564, () => Application.OpenURL(_updateUrl));
            _retry = Button("Primary", "다시 확인", panel, catalog, 700, UsePrimaryAction);
            _retryLabel = _retry.GetComponentInChildren<TMP_Text>();
            UITween.PopIn(panel, .2f, .96f);

            _progress = Rect("DownloadProgress", root);
            _progress.anchorMin = Vector2.zero;
            _progress.anchorMax = new Vector2(1, 0);
            _progress.offsetMin = Vector2.zero;
            _progress.offsetMax = new Vector2(0, 88);
            var progressBackground = _progress.gameObject.AddComponent<UnityEngine.UI.Image>();
            progressBackground.color = UguiTheme.RusticPanelDeep;
            progressBackground.raycastTarget = false;
            _progressLabel = Text("DownloadSize", _progress, catalog, 32, UguiTheme.Parchment, 0, 64);
            var track = Rect("ProgressTrack", _progress);
            Position(track, 64, 16);
            var trackImage = track.gameObject.AddComponent<UnityEngine.UI.Image>();
            trackImage.color = UguiTheme.RusticPanel;
            trackImage.raycastTarget = false;
            _progressFill = Rect("ProgressFill", track);
            Stretch(_progressFill);
            var progressImage = _progressFill.gameObject.AddComponent<UnityEngine.UI.Image>();
            progressImage.color = UguiTheme.ActionGold;
            progressImage.raycastTarget = false;
            _progress.gameObject.SetActive(false);
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void Position(RectTransform rect, float top, float height)
        {
            rect.anchorMin = new Vector2(0, 1); rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, 1);
            rect.offsetMin = new Vector2(48, -top - height); rect.offsetMax = new Vector2(-48, -top);
        }

        private static TMP_Text Text(string name, Transform parent, UIViewCatalog catalog, float size, Color color, float top, float height)
        {
            var rect = Rect(name, parent);
            Position(rect, top, height);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = catalog.defaultFont; label.fontSize = size; label.color = color;
            label.alignment = TextAlignmentOptions.Center; label.richText = false; label.raycastTarget = false;
            return label;
        }

        private static UnityEngine.UI.Button Button(string name, string text, Transform parent, UIViewCatalog catalog, float top, UnityEngine.Events.UnityAction action)
        {
            var rect = Rect(name, parent);
            Position(rect, top, 112);
            var image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
            var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            UguiPixelSkin.ApplyButton(image, button, UguiTheme.BtnConfirm, catalog);
            var label = Text("Label", rect, catalog, 36, UguiTheme.Parchment, 0, 112);
            label.text = text;
            button.onClick.AddListener(action);
            return button;
        }
    }
}
