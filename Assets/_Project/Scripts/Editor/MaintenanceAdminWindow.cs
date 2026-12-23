#if UNITY_EDITOR
using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using static KingdomIdle.Editor.MailAdminWindow;

namespace KingdomIdle.Editor
{
    public sealed class MaintenanceAdminWindow : EditorWindow
    {
        [NonSerialized] private string _functionKey = "", _adminKey = "";
        private string _host, _environment, _title, _message = "", _end = "", _opening = "", _release = "";
        private string _notice;
        private Vector2 _scroll;
        private State _state;
        private UnityWebRequest _request;

        [MenuItem("KingdomIdle/Operations/점검 관리")]
        public static void ShowWindow() => GetWindow<MaintenanceAdminWindow>("점검 관리").Show();

        private void OnEnable()
        {
            minSize = new Vector2(510, 520);
            _host = Environment.GetEnvironmentVariable("KINGDOM_MAINTENANCE_HOST") ?? "";
            _environment = Environment.GetEnvironmentVariable("KINGDOM_MAINTENANCE_ENVIRONMENT") ?? "";
            _title = Environment.GetEnvironmentVariable("KINGDOM_MAINTENANCE_TITLE_ID")?.ToUpperInvariant() ?? "";
        }

        private void OnDisable()
        {
            var pending = _request;
            _request = null;
            pending?.Abort();
            pending?.Dispose();
            _functionKey = _adminKey = "";
            _state = null;
        }

        internal static bool ValidTarget(string host, string environment, string title) =>
            ValidId(environment) && ValidId(title) && host != null &&
            Regex.IsMatch(host, @"\A[a-z0-9][a-z0-9-]{0,62}(?:\.[a-z0-9-]{1,63})?\.azurewebsites\.net\z");

        internal sealed class State
        {
            [JsonProperty(Required = Required.Always)] public long Revision { get; set; }
            [JsonProperty(Required = Required.Always)] public bool Maintenance { get; set; }
            [JsonProperty(Required = Required.Always)] public bool Verified { get; set; }
            [JsonProperty(Required = Required.Always)] public bool FinalVerified { get; set; }
            [JsonProperty(Required = Required.Always)] public long ExpectedEndUtc { get; set; }
            [JsonProperty(Required = Required.Always)] public long OpenAtUtc { get; set; }
            public string Environment { get; set; }
            public string TitleId { get; set; }
            public string Message { get; set; }
            public string ReleaseId { get; set; }
            public string Badge { get; set; }
            public string ContentVersion { get; set; }
            public string CatalogHash { get; set; }
            public string RequiredContentVersion { get; set; }
            public int[] MageIds { get; set; }

            internal static State Read(string json, string environment, string title)
            {
                var state = JsonConvert.DeserializeObject<State>(json);
                if (state == null || state.TitleId != title || state.Environment != environment || state.Revision < 0 ||
                    state.ExpectedEndUtc is < 0 or > 253402268399 || state.OpenAtUtc is < 0 or > 253402268399 ||
                    state.OpenAtUtc > 0 && !state.Verified || state.FinalVerified && state.OpenAtUtc == 0 ||
                    state.Verified && (!state.Maintenance || !ValidRelease(state.ReleaseId) ||
                        !Guid.TryParseExact(state.ContentVersion, "N", out var version) || version == Guid.Empty ||
                        string.IsNullOrWhiteSpace(state.Badge) || state.CatalogHash?.Length != 32 ||
                        !state.CatalogHash.All(Uri.IsHexDigit) || state.MageIds == null || state.MageIds.Length == 0 ||
                        state.MageIds.Any(id => id is < 0 or > 999 or 6 or 8) ||
                        state.MageIds.Distinct().Count() != state.MageIds.Length))
                    throw new FormatException("점검 응답의 대상 또는 검증 결과를 확인하세요.");
                return state;
            }

            internal bool Allows(string action, string release) => action switch
            {
                "Start" => Revision == 0 || !Maintenance,
                "Update" => Revision > 0 && Maintenance,
                "Cancel" => OpenAtUtc > 0,
                "Verify" => Revision > 0 && Maintenance && OpenAtUtc == 0 && ValidRelease(release),
                "Schedule" or "Open" => Verified && OpenAtUtc == 0 && ReleaseId == release,
                _ => false
            };
        }

        private static bool ValidRelease(string id) => Guid.TryParseExact(id, "D", out var value) && value != Guid.Empty;

        internal static JObject Prepare(string action, State state, string environment, string title, string message,
            string expected, string opening, string release, long now)
        {
            var body = new JObject { ["Action"] = action, ["TitleId"] = title, ["Environment"] = environment };
            if (action == "Status") return body;
            if (state == null || state.Environment != environment || state.TitleId != title || !state.Allows(action, release))
                throw new ArgumentException("현재 상태와 검증한 릴리스를 확인하세요.");
            body["Revision"] = state.Revision;
            if (action is "Start" or "Update")
            {
                if (string.IsNullOrWhiteSpace(message) || message.Length > 1024)
                    throw new ArgumentException("점검 안내를 1~1024자로 입력하세요.");
                long end = string.IsNullOrWhiteSpace(expected) ? 0 : ParseKst(expected);
                if (end < 0) throw new ArgumentException("예상 종료 시각을 확인하세요.");
                body["Message"] = message;
                body["ExpectedEndUtc"] = end;
            }
            if (action is "Verify" or "Schedule" or "Open") body["ReleaseId"] = release;
            if (action == "Schedule")
            {
                long at = ParseKst(opening);
                if (at <= now + 60) throw new ArgumentException("최종 검사를 위해 1분 뒤보다 늦은 시각을 입력하세요.");
                body["OpenAtUtc"] = at;
            }
            return body;
        }

        private void OnGUI()
        {
            using var view = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = view.scrollPosition;
            GUILayout.Label("점검 대상", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("환경 / 타이틀", $"{_environment} / {_title}");
            EditorGUILayout.LabelField(_host, EditorStyles.wordWrappedLabel);
            if (!ValidTarget(_host, _environment, _title))
            {
                EditorGUILayout.HelpBox("에디터 시작 전 KINGDOM_MAINTENANCE_HOST, KINGDOM_MAINTENANCE_ENVIRONMENT, KINGDOM_MAINTENANCE_TITLE_ID를 설정하세요. 호스트는 Azure Functions 도메인만 입력합니다.", MessageType.Warning);
                return;
            }
            using var busy = new EditorGUI.DisabledScope(_request != null || EditorApplication.isPlayingOrWillChangePlaymode);
            _functionKey = EditorGUILayout.PasswordField("함수 키", _functionKey);
            _adminKey = EditorGUILayout.PasswordField("점검 관리자 키", _adminKey);
            if (GUILayout.Button("상태 조회")) Send("Status", "상태 조회");
            if (!string.IsNullOrEmpty(_notice)) EditorGUILayout.HelpBox(_notice, MessageType.Info);
            var state = _state;
            if (state == null) return;
            GUILayout.Space(8);
            string status = state.Revision == 0 ? "초기 설정 필요" : state.Maintenance ? "점검 중" : "접속 허용";
            GUILayout.Label($"{status}  ·  변경 번호 {state.Revision}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("현재 요구 버전", state.RequiredContentVersion);
            if (!state.Verified && state.MageIds is { Length: > 0 })
                EditorGUILayout.LabelField("기존 지급 ID", string.Join(", ", state.MageIds), EditorStyles.wordWrappedLabel);
            if (state.ExpectedEndUtc > 0)
            {
                EditorGUILayout.LabelField("예상 종료 KST", FormatKst(state.ExpectedEndUtc));
                if (state.ExpectedEndUtc <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    EditorGUILayout.HelpBox("예상 시각이 지났습니다. 점검 연장을 안내하세요.", MessageType.Warning);
            }
            EditorGUILayout.HelpBox("한국 시간 yyyy-MM-dd HH:mm:ss 형식입니다. 예상 종료만 입력하면 자동으로 열리지 않습니다. 안내를 변경하면 검증과 예약이 취소됩니다.", MessageType.Info);
            GUILayout.Label("점검 안내");
            _message = EditorGUILayout.TextArea(_message, GUILayout.MinHeight(50));
            _end = EditorGUILayout.TextField("예상 종료 KST", _end);
            using (new EditorGUILayout.HorizontalScope())
            {
                Button(state, "Start", "점검 시작");
                Button(state, "Update", "안내 변경");
            }
            GUILayout.Space(8);
            GUILayout.Label("배포 검증과 해제", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("대상 배지", state.Badge);
            _release = EditorGUILayout.TextField("릴리스 ID", _release);
            Button(state, "Verify", "배포 검증");
            if (state.Verified)
            {
                EditorGUILayout.LabelField("검증한 릴리스", state.ReleaseId);
                EditorGUILayout.LabelField("호환 버전", state.ContentVersion);
                EditorGUILayout.LabelField("카탈로그 해시", state.CatalogHash);
                EditorGUILayout.LabelField("해제 시 적용할 마탑 ID", string.Join(", ", state.MageIds), EditorStyles.wordWrappedLabel);
            }
            if (state.OpenAtUtc > 0)
                EditorGUILayout.HelpBox($"{FormatKst(state.OpenAtUtc)} KST 해제 예약 · {(state.FinalVerified ? "최종 검사 통과" : "최종 검사 대기")}\n상태 조회로 최신 결과를 확인하세요.", MessageType.Info);
            _opening = EditorGUILayout.TextField("예약 해제 KST", _opening);
            using (new EditorGUILayout.HorizontalScope())
            {
                Button(state, "Schedule", "해제 예약");
                Button(state, "Cancel", "예약 취소");
                Button(state, "Open", "즉시 해제");
            }
        }

        private void Button(State state, string action, string label)
        {
            using var disabled = new EditorGUI.DisabledScope(!state.Allows(action, _release));
            if (GUILayout.Button(label)) Send(action, label);
        }

        private void Send(string action, string label)
        {
            if (!ValidKey(_adminKey) || !ValidKey(_functionKey)) { _notice = "함수 키와 별도 점검 관리자 키가 필요합니다."; return; }
            JObject body;
            try { body = Prepare(action, _state, _environment, _title, _message, _end, _opening, _release, DateTimeOffset.UtcNow.ToUnixTimeSeconds()); }
            catch (ArgumentException ex) { _notice = ex.Message; return; }
            if (action != "Status" && !EditorUtility.DisplayDialog(label,
                    $"{_environment} / {_title}\n{_host}\n{body.ToString(Formatting.Indented)}", label, "돌아가기")) return;
            _state = null;
            _notice = "요청 중입니다…";
            try
            {
                var request = _request = new UnityWebRequest($"https://{_host}/api/OnAdminMaintenance", "POST")
                {
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Formatting.None))),
                    downloadHandler = new DownloadHandlerBuffer(), timeout = 30, redirectLimit = 0
                };
                request.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                request.SetRequestHeader("x-functions-key", _functionKey);
                request.SetRequestHeader("X-Maintenance-Admin-Key", _adminKey);
                request.SendWebRequest().completed += _ => Complete(request, label);
            }
            catch (Exception)
            {
                _request?.Dispose();
                _request = null;
                _notice = "요청을 시작하지 못했습니다. 상태를 다시 조회하세요.";
            }
        }

        private void Complete(UnityWebRequest request, string label)
        {
            if (request != _request) return;
            _request = null;
            try
            {
                if (request.result != UnityWebRequest.Result.Success || request.responseCode != 200)
                {
                    _notice = request.responseCode switch
                    {
                        400 => "요청 대상과 시각을 확인하세요.",
                        401 or 403 => "함수 키와 점검 관리자 권한을 확인하세요.",
                        409 => "다른 작업이 먼저 반영됐습니다. 상태를 다시 조회하세요.",
                        _ => "저장소와 배포 검증 결과를 확인할 수 없습니다. 상태를 다시 조회하세요."
                    };
                    return;
                }
                var state = State.Read(request.downloadHandler.text, _environment, _title);
                _message = state.Message ?? "";
                _end = state.ExpectedEndUtc > 0 ? FormatKst(state.ExpectedEndUtc) : "";
                if (state.Verified) _release = state.ReleaseId;
                if (state.OpenAtUtc > 0) _opening = FormatKst(state.OpenAtUtc);
                _state = state;
                _notice = $"{label} 완료";
            }
            catch (Exception) { _notice = "대상과 응답이 일치하지 않습니다. 상태를 다시 조회하세요."; }
            finally { request.Dispose(); Repaint(); }
        }
    }
}
#endif
