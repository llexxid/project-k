using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KingdomIdle.Balance;
using KingdomIdle.UGUI;
using Newtonsoft.Json.Linq;
using PlayFab;
using PlayFab.CloudScriptModels;
using UnityEngine;

namespace Scripts.Core.Manager
{
    public sealed class ContentAccessResult
    {
        public int ErrorCode { get; private set; } = 1102;
        public string Message { get; private set; } = "서버 접속 상태를 확인할 수 없습니다. 다시 시도해 주세요.";
        public long ExpectedEndUtc { get; private set; }
        public string RequiredContentVersion { get; private set; }
        public string Channel { get; private set; }
        public bool Allowed => ErrorCode == 0;
        internal bool Terminal => ErrorCode is 1100 or 1101;
        internal string DisplayTitle => ErrorCode switch
        {
            1100 => "서버 점검",
            1101 => "콘텐츠 업데이트",
            _ => "접속 확인"
        };
        public string DisplayMessage => ExpectedEndUtc > 0 && ExpectedEndUtc <= 253402300799L
            ? $"{Message}\n예상 종료 시각  {DateTimeOffset.FromUnixTimeSeconds(ExpectedEndUtc).ToLocalTime():yyyy-MM-dd HH:mm zzz}"
            : Message;

        internal static ContentAccessResult RetryLater() => new()
        {
            ErrorCode = 1101, Message = "리소스 업데이트가 아직 반영되지 않았습니다. 잠시 후 다시 확인해 주세요."
        };

        internal static ContentAccessResult Read(JObject body)
        {
            if (body == null) return new();
            var required = body["RequiredContentVersion"];
            var version = required?.Type == JTokenType.String ? (string)required : null;
            var channel = body["Channel"]?.Type == JTokenType.String ? (string)body["Channel"] : null;
            if (body.Property("ErrorCode") == null && channel is "Remote" or "Test" &&
                Guid.TryParseExact(version, "N", out var id) && id != Guid.Empty)
                return new() { ErrorCode = 0, Message = "", Channel = channel, RequiredContentVersion = version };
            if (body["ErrorCode"]?.Type != JTokenType.Integer ||
                !int.TryParse(body["ErrorCode"].ToString(), out int code) || code is not (1100 or 1101 or 1102)) return new();
            var message = body["Message"]?.Type == JTokenType.String ? (string)body["Message"] : null;
            long.TryParse(body["ExpectedEndUtc"]?.ToString(), out long end);
            if (string.IsNullOrWhiteSpace(message)) message = code switch
            {
                1100 => "서버 점검 중입니다. 점검이 끝난 후 다시 접속해 주세요.",
                1101 => "새 콘텐츠가 필요합니다. 게임을 다시 실행해 주세요.",
                _ => "서버 접속 상태를 확인할 수 없습니다. 다시 시도해 주세요."
            };
            return new() { ErrorCode = code, Message = message, ExpectedEndUtc = end, RequiredContentVersion = version };
        }
    }

    public partial class NetworkManager
    {
        public string ContentVersion { get; set; } = "";
        public static bool ContentStopped { get; private set; }
        private double _checkAt;
        private bool _checkingContent, _paused, _resumeCheck;
        private ContentAccessResult _terminalReason;
        private ClientAccessGate _terminalGate;

        internal static JObject WirePayload(object request, string version)
        {
            var wire = JObject.FromObject(request);
            wire["ContentVersion"] = version ?? "";
            return wire;
        }

        internal static bool CheckDue(bool paused, bool checking, bool resumed, double now, double next) =>
            !paused && !checking && (resumed || now >= next);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetContentStop() => ContentStopped = false;

        public async Task<ContentAccessResult> CheckContentAccessAsync(bool beforeDownload, string contentVersion)
        {
            if (ContentStopped || _context == null) return new();
            const string route = "OnCheckContentAccess";
            var done = new TaskCompletionSource<ExecuteFunctionResult>();
            long generation = AccountGeneration;
            try
            {
                PlayFabCloudScriptAPI.ExecuteFunction(new ExecuteFunctionRequest
                {
                    AuthenticationContext = _context, FunctionName = route, GeneratePlayStreamEvent = false,
                    FunctionParameter = new Dictionary<string, object>
                    {
                        ["BeforeDownload"] = beforeDownload, ["ContentVersion"] = contentVersion ?? ""
                    }
                }, result => done.TrySetResult(result), _ => done.TrySetResult(null));
                if (await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(CallTimeoutSeconds))) != done.Task)
                    return new();
                var response = await done.Task;
                if (!this || generation != AccountGeneration || response?.FunctionResult == null || response.Error != null ||
                    response.FunctionResultTooLarge == true || !string.IsNullOrEmpty(response.FunctionName) && response.FunctionName != route)
                    return new();
                return ContentAccessResult.Read(PackedServerResponse.ReadBody(response.FunctionResult));
            }
            catch (Exception) { return new(); }
        }

        private void OnApplicationPause(bool paused)
        {
            if (_paused && !paused && IsGameDataReady) _resumeCheck = true;
            _paused = paused;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused && IsGameDataReady) _resumeCheck = true;
        }

        private void ContentContact() => _checkAt = Time.realtimeSinceStartupAsDouble + 30;

        private async void CheckSession()
        {
            long generation = AccountGeneration;
            _checkingContent = true;
            _resumeCheck = false;
            var result = await CheckContentAccessAsync(false, ContentVersion);
            if (!this || generation != AccountGeneration) return;
            _checkingContent = false;
            ContentContact();
            if (result.Terminal && IsGameDataReady) StopForContent(result);
        }

        // 거절·조회 실패는 거래 결과가 아니다. 특히 배치의 ID와 명령은 기존 복구 경로에 남긴다.
        private bool ContentRejected(JObject body, Action<PlayFabError> fail, string function)
        {
            if (ContentStopped) return true;
            if (body.Property("ErrorCode") == null) return false;
            var code = body["ErrorCode"];
            if (code.Type != JTokenType.Integer || !int.TryParse(code.ToString(), out int value) || value is not (1100 or 1101 or 1102))
                return false;
            var result = ContentAccessResult.Read(body);
            if (result.Terminal && IsGameDataReady) StopForContent(result);
            else fail(CreateError("Transport", result.DisplayMessage, function));
            return true;
        }

        private void StopForContent(ContentAccessResult reason)
        {
            if (ContentStopped || !reason.Terminal) return;
            ContentStopped = true;
            Time.timeScale = 0;
            _pendingCalls.Clear();
            _terminalReason = reason;
            if (StageManager.Instance != null) StageManager.Instance.StopForContent();
            ShowStop();
            LocalProgression.FlushSkillCounters();
            EconomyBatchProgression.FlushLocalWrites();
        }

        private void ShowStop()
        {
            Time.timeScale = 0;
            if (!_terminalGate && UIManager.Instance != null && UIManager.Instance.LayerOverlays && UIManager.Instance.Catalog)
                _terminalGate = ClientAccessGate.ShowTerminal(_terminalReason);
        }

        private void LateUpdate()
        {
            if (ContentStopped) ShowStop();
        }
    }
}
