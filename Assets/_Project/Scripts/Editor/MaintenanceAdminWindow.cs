#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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
        private string _host, _environment, _title, _message = "", _end = "", _opening = "", _notice;
        private Vector2 _scroll;
        private int _selection;
        private static readonly string[] Channels = { "Remote", "Test", "전체" };
        private const string InitialWarning = "최초 전환 전용입니다. 운영 중 Remote와 Test의 상태가 모두 유실된 경우에는 초기화하지 마세요. 두 채널의 승인 이력을 백업에서 복구한 뒤 다시 검증하세요.";
        private readonly List<UnityWebRequest> _pending = new();
        private Row[] _rows = Array.Empty<Row>();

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
            _rows = Array.Empty<Row>();
            foreach (var request in _pending.ToArray())
            {
                _pending.Remove(request);
                request.Abort();
                request.Dispose();
            }
            _functionKey = _adminKey = "";
        }

        internal static bool ValidTarget(string host, string environment, string title) =>
            ValidId(environment) && ValidId(title) && host != null &&
            Regex.IsMatch(host, @"\A[a-z0-9][a-z0-9-]{0,62}(?:\.[a-z0-9-]{1,63})?\.azurewebsites\.net\z");

        internal sealed class Release
        {
            public string ReleaseId { get; set; }
            public string Badge { get; set; }
            public string ContentVersion { get; set; }
            public string CatalogFile { get; set; }
            public string CatalogHash { get; set; }
            public int[] MageIds { get; set; }
            public int[] UnregisteredMageIds { get; set; }

            internal bool Valid(string channel)
            {
                if (Badge != channel || !Guid.TryParseExact(ReleaseId, "D", out var id) || id == Guid.Empty ||
                    !Guid.TryParseExact(ContentVersion, "N", out var version) || version == Guid.Empty ||
                    CatalogHash?.Length != 32 || !CatalogHash.All(Uri.IsHexDigit) ||
                    MageIds == null || MageIds.Length == 0 || UnregisteredMageIds == null) return false;
                var seen = new HashSet<int>();
                return MageIds.Concat(UnregisteredMageIds).All(n => n is >= 0 and <= 999 and not (6 or 8) && seen.Add(n));
            }
        }

        internal sealed class State
        {
            [JsonProperty(Required = Required.Always)] public long Revision { get; set; }
            [JsonProperty(Required = Required.Always)] public bool Maintenance { get; set; }
            [JsonProperty(Required = Required.Always)] public bool FinalVerified { get; set; }
            [JsonProperty(Required = Required.Always)] public long ExpectedEndUtc { get; set; }
            [JsonProperty(Required = Required.Always)] public long OpenAtUtc { get; set; }
            public string Environment { get; set; }
            public string TitleId { get; set; }
            public string Channel { get; set; }
            public string Message { get; set; }
            public string LookupError { get; set; }
            public Release Approved { get; set; }
            public Release Verified { get; set; }
            public Release Current { get; set; }
            internal bool CatalogChanged => Approved != null && Current != null && Approved.CatalogFile != Current.CatalogFile;

            internal static State Read(string json, string environment, string title, string channel)
            {
                var state = JsonConvert.DeserializeObject<State>(json);
                if (state == null || state.TitleId != title || state.Environment != environment ||
                    state.Channel != channel || state.Revision < 0 ||
                    state.ExpectedEndUtc is < 0 or > 253402268399 || state.OpenAtUtc is < 0 or > 253402268399 ||
                    state.OpenAtUtc > 0 && state.Verified == null || state.FinalVerified && state.OpenAtUtc == 0 ||
                    !state.Maintenance && (state.Approved == null || state.Verified != null) ||
                    state.Verified?.Valid(channel) == false || state.Approved?.Valid(channel) == false ||
                    state.Current?.Valid(channel) == false)
                    throw new FormatException("점검 응답의 대상 또는 검증 결과를 확인하세요.");
                return state;
            }

            internal bool Allows(string action)
            {
                bool candidate = Current != null && string.IsNullOrEmpty(LookupError) && OpenAtUtc == 0 && Revision > 0;
                return action switch
                {
                    "Start" => Revision > 0 && !Maintenance,
                    "Update" => Revision > 0 && Maintenance,
                    "Cancel" => OpenAtUtc > 0,
                    "Verify" => candidate && Maintenance,
                    "Apply" => candidate && !Maintenance && Approved.ContentVersion != Current.ContentVersion &&
                               new HashSet<int>(Approved.MageIds).SetEquals(Current.MageIds),
                    "Schedule" or "Open" => candidate && Maintenance && Verified?.ReleaseId == Current.ReleaseId &&
                                            Verified.ContentVersion == Current.ContentVersion,
                    _ => false
                };
            }
        }

        internal static JObject Prepare(string action, State state, string message, string expected,
            string opening, long now, State test = null)
        {
            bool all = test != null;
            bool initial = action == "Initialize";
            if (state == null || (all
                ? state.Channel != "Remote" || test.Channel != "Test" || state.TitleId != test.TitleId ||
                  state.Environment != test.Environment || (initial
                      ? state.Revision != 0 || test.Revision != 0
                      : action != "Start" || state.Revision == 0 || test.Revision == 0)
                : !state.Allows(action)))
                throw new ArgumentException("현재 상태와 검증한 릴리스를 확인하세요.");
            var body = new JObject
            {
                ["Action"] = initial ? "Start" : action, ["TitleId"] = state.TitleId, ["Environment"] = state.Environment,
                ["Channel"] = all ? "All" : state.Channel, ["Revision"] = state.Revision
            };
            if (all) body["TestRevision"] = test.Revision;
            if (initial) body["Initialize"] = true;
            if (action is "Start" or "Initialize" or "Update")
            {
                if (string.IsNullOrWhiteSpace(message) || message.Length > 1024)
                    throw new ArgumentException("점검 안내를 1~1024자로 입력하세요.");
                long end = string.IsNullOrWhiteSpace(expected) ? 0 : ParseKst(expected);
                if (end < 0) throw new ArgumentException("예상 종료 시각을 확인하세요.");
                body["Message"] = message;
                body["ExpectedEndUtc"] = end;
            }
            if (action is "Verify" or "Apply" or "Schedule" or "Open") body["ReleaseId"] = state.Current.ReleaseId;
            if (action == "Schedule")
            {
                long at = ParseKst(opening);
                if (at <= now + 60) throw new ArgumentException("최종 검사를 위해 1분 뒤보다 늦은 시각을 입력하세요.");
                body["OpenAtUtc"] = at;
            }
            return body;
        }

        internal delegate void Send(JObject body, Action<long, string> done);

        // 새로 조회할 때 행을 교체한다. 이전 요청의 늦은 응답은 이전 행에만 기록된다.
        internal sealed class Row
        {
            internal readonly string Channel;
            internal State Data;
            internal string Notice;
            internal bool Busy, Writing;

            internal Row(string channel) => Channel = channel;

            internal void Read(string environment, string title, Send send)
            {
                Data = null;
                Busy = true;
                send(new JObject { ["Action"] = "Status", ["Environment"] = environment,
                    ["TitleId"] = title, ["Channel"] = Channel }, (code, json) =>
                {
                    Busy = false;
                    if (code != 200) { Notice += " " + Failure(code, json); return; }
                    try { Data = State.Read(json, environment, title, Channel); }
                    catch (Exception) { Notice += " 대상과 응답이 일치하지 않습니다. 다시 조회하세요."; }
                });
            }
        }

        internal static void Dispatch(Row[] rows, JObject command, string label, Send send)
        {
            string channel = (string)command["Channel"];
            var targets = rows.Where(r => channel == "All" || r.Channel == channel).ToArray();
            foreach (var row in targets)
            {
                row.Writing = true;
                row.Data = null;
                row.Notice = label + " 요청 중";
            }
            send(command, (code, json) =>
            {
                if (code == 200)
                {
                    try
                    {
                        var ack = JObject.Parse(json);
                        if ((string)ack["TitleId"] != (string)command["TitleId"] ||
                            (string)ack["Environment"] != (string)command["Environment"] ||
                            (string)ack["Channel"] != channel || (long?)ack["Revision"] != (long)command["Revision"] + 1)
                            code = 0;
                    }
                    catch (Exception) { code = 0; }
                }
                foreach (var row in targets)
                {
                    row.Writing = false;
                    row.Notice = code == 200 ? label + " 완료" : Failure(code, json);
                    if (code is not (401 or 403))
                        row.Read((string)command["Environment"], (string)command["TitleId"], send);
                }
            });
        }

        internal static string Failure(long code, string json)
        {
            if (code == 503)
            {
                try
                {
                    var response = JObject.Parse(json);
                    if ((int?)response["ErrorCode"] == 1106 && response["Message"]?.Type == JTokenType.String)
                        return (string)response["Message"];
                }
                catch (Exception) { }
            }
            return code switch
            {
                400 => "요청 대상과 시각을 확인하세요.",
                401 or 403 => "함수 키와 점검 관리자 권한을 확인하세요.",
                409 => "다른 작업이 먼저 반영됐습니다. 변경 번호를 확인하세요.",
                _ => "요청 결과를 확인할 수 없습니다. 상태를 다시 조회하세요."
            };
        }

        private void Refresh()
        {
            _notice = "";
            _rows = Array.Empty<Row>();
            if (!ValidKey(_functionKey) || !ValidKey(_adminKey))
            {
                _notice = "함수 키와 별도 점검 관리자 키가 필요합니다.";
                return;
            }
            _rows = _selection == 2 ? new[] { new Row("Remote"), new Row("Test") } : new[] { new Row(Channels[_selection]) };
            _message = _end = _opening = "";
            foreach (var row in _rows)
            {
                row.Read(_environment, _title, (body, done) => Post(body, (code, json) =>
                {
                    done(code, json);
                    if (_rows.Length != 1 || _rows[0] != row || row.Data == null) return;
                    _message = row.Data.Message ?? "";
                    _end = row.Data.ExpectedEndUtc > 0 ? FormatKst(row.Data.ExpectedEndUtc) : "";
                    _opening = row.Data.OpenAtUtc > 0 ? FormatKst(row.Data.OpenAtUtc) : "";
                }));
            }
        }

        private void OnGUI()
        {
            using var view = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = view.scrollPosition;
            EditorGUILayout.LabelField("환경 / 타이틀", $"{_environment} / {_title}");
            EditorGUILayout.LabelField(_host, EditorStyles.wordWrappedLabel);
            if (!ValidTarget(_host, _environment, _title))
            {
                EditorGUILayout.HelpBox("에디터 시작 전 KINGDOM_MAINTENANCE_HOST, KINGDOM_MAINTENANCE_ENVIRONMENT, KINGDOM_MAINTENANCE_TITLE_ID를 설정하세요. 호스트는 Azure Functions 도메인만 입력합니다.", MessageType.Warning);
                return;
            }

            using var writing = new EditorGUI.DisabledScope(_rows.Any(r => r.Writing) || EditorApplication.isPlayingOrWillChangePlaymode);
            EditorGUI.BeginChangeCheck();
            _functionKey = EditorGUILayout.PasswordField("함수 키", _functionKey);
            _adminKey = EditorGUILayout.PasswordField("점검 관리자 키", _adminKey);
            if (EditorGUI.EndChangeCheck())
            {
                _rows = Array.Empty<Row>();
                _notice = "";
            }
            int selection = GUILayout.Toolbar(_selection, Channels);
            bool refresh = GUILayout.Button("상태 다시 조회");
            if (selection != _selection || refresh)
            {
                _selection = selection;
                Refresh();
                GUIUtility.ExitGUI();
            }
            if (!string.IsNullOrEmpty(_notice)) EditorGUILayout.HelpBox(_notice, MessageType.Warning);
            foreach (var row in _rows) Draw(row);
            if (_rows.Length == 0 || _rows.Any(r => r.Busy || r.Writing)) return;
            bool all = _rows.Length == 2;
            EditorGUILayout.HelpBox("한국 시간 yyyy-MM-dd HH:mm:ss 형식입니다. 예상 종료는 자동 해제 시각과 다릅니다. 안내 변경과 전체 점검 시작은 기존 검증과 예약을 취소합니다.", MessageType.Info);
            GUILayout.Label("점검 안내");
            _message = EditorGUILayout.TextArea(_message, GUILayout.MinHeight(46));
            _end = EditorGUILayout.TextField("예상 종료 KST", _end);
            if (all && _rows.All(r => r.Data?.Revision == 0))
            {
                EditorGUILayout.HelpBox(InitialWarning, MessageType.Warning);
                Button("Initialize", "최초 전환 전용 · 두 채널 초기화");
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                Button("Start", all ? "전체 점검 시작" : "점검 시작");
                Button("Update", "안내 변경");
            }
            GUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                Button("Verify", "배포 검증");
                Button("Apply", "검증 및 즉시 적용");
            }
            _opening = EditorGUILayout.TextField("예약 해제 KST", _opening);
            using (new EditorGUILayout.HorizontalScope())
            {
                Button("Schedule", "해제 예약");
                Button("Cancel", "예약 취소");
                Button("Open", "즉시 해제");
            }
        }

        private static void Draw(Row row)
        {
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var state = row.Data;
            string status = row.Busy ? "조회 중" : state == null ? "" : state.Revision == 0 ? "이력 없음" :
                $"{(state.Maintenance ? "점검 중" : "접속 허용")}  ·  변경 번호 {state.Revision}";
            GUILayout.Label($"{row.Channel}  ·  {status}", EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(row.Notice)) EditorGUILayout.HelpBox(row.Notice, MessageType.Info);
            if (state == null) return;
            void Show(string label, Release release)
            {
                EditorGUILayout.LabelField(label, release == null ? "없음" :
                    $"{release.ReleaseId}\n버전 {release.ContentVersion}\n카탈로그 {release.CatalogFile}\n해시 {release.CatalogHash}\n활성 {string.Join(", ", release.MageIds)}" +
                    (release.UnregisteredMageIds.Length == 0 ? "" : $"\n미등록 {string.Join(", ", release.UnregisteredMageIds)}"),
                    EditorStyles.wordWrappedLabel);
            }
            Show("마지막 적용본", state.Approved);
            if (!string.IsNullOrEmpty(state.LookupError)) EditorGUILayout.HelpBox(state.LookupError, MessageType.Warning);
            else Show("현재 배지", state.Current);
            if (state.CatalogChanged)
                EditorGUILayout.HelpBox("승인본과 현재 배지의 카탈로그 파일명이 다릅니다. 적용 전에 동일 APK와 호환되는지, 최소 지원 버전이 맞는지 확인하세요.", MessageType.Warning);
            if (state.Current != null)
            {
                int[] prior = state.Approved?.MageIds ?? Array.Empty<int>();
                string added = string.Join(", ", state.Current.MageIds.Except(prior));
                string removed = string.Join(", ", prior.Except(state.Current.MageIds));
                EditorGUILayout.LabelField("추가 / 제외", $"{(added == "" ? "없음" : added)} / {(removed == "" ? "없음" : removed)}", EditorStyles.wordWrappedLabel);
                if (added != "" || removed != "") EditorGUILayout.HelpBox("활성 목록 변경은 점검 중에만 적용할 수 있습니다.", MessageType.Info);
            }
            if (state.Verified != null) EditorGUILayout.LabelField("검증한 릴리스", state.Verified.ReleaseId, EditorStyles.wordWrappedLabel);
            if (!string.IsNullOrEmpty(state.Message)) EditorGUILayout.LabelField("현재 안내", state.Message, EditorStyles.wordWrappedLabel);
            if (state.ExpectedEndUtc > 0)
            {
                EditorGUILayout.LabelField("예상 종료 KST", FormatKst(state.ExpectedEndUtc));
                if (state.ExpectedEndUtc <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    EditorGUILayout.HelpBox("예상 시각이 지났습니다. 점검 연장을 안내하세요.", MessageType.Warning);
            }
            if (state.OpenAtUtc > 0)
                EditorGUILayout.HelpBox($"{FormatKst(state.OpenAtUtc)} KST 해제 예약 · {(state.FinalVerified ? "최종 검사 통과" : "최종 검사 대기")}", MessageType.Info);
        }

        private void Button(string action, string label)
        {
            bool both = _rows.Length == 2 && (action is "Start" or "Initialize");
            var targets = _rows.Where(row => both ? row.Data != null : row.Data?.Allows(action) == true).ToArray();
            bool allowed = both ? targets.Length == 2 && targets.All(r => (r.Data.Revision == 0) == (action == "Initialize"))
                                : targets.Length > 0;
            using var disabled = new EditorGUI.DisabledScope(!allowed);
            string scope = _rows.Length == 2 && targets.Length == 1 ? targets[0].Channel + " " : "";
            if (!GUILayout.Button(scope + label)) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            JObject[] commands;
            try
            {
                commands = both
                    ? new[] { Prepare(action, targets[0].Data, _message, _end, _opening, now, targets[1].Data) }
                    : targets.Select(row => Prepare(action, row.Data, _message, _end, _opening, now)).ToArray();
            }
            catch (ArgumentException ex) { _notice = ex.Message; return; }

            string details = string.Join("\n", commands.Select(body => body.ToString(Formatting.Indented)));
            if (action == "Initialize") details = InitialWarning + "\n\n" + details;
            if ((action is "Apply" or "Open" or "Schedule") && targets.Any(row => row.Channel == "Remote"))
                details = "Remote용으로 별도 빌드한 릴리스인지 확인하세요. Test 릴리스를 그대로 적용하면 안 됩니다.\n\n" + details;
            if (!EditorUtility.DisplayDialog(label, $"{_environment} / {_title}\n{_host}\n{details}", label, "돌아가기")) return;
            _notice = "";
            foreach (var command in commands) Dispatch(_rows, command, label, Post);
            GUIUtility.ExitGUI();
        }

        private void Post(JObject body, Action<long, string> done)
        {
            UnityWebRequest request = null;
            try
            {
                request = new UnityWebRequest($"https://{_host}/api/OnAdminMaintenance", "POST")
                {
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Formatting.None))),
                    downloadHandler = new DownloadHandlerBuffer(), timeout = 30, redirectLimit = 0
                };
                request.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                request.SetRequestHeader("x-functions-key", _functionKey);
                request.SetRequestHeader("X-Maintenance-Admin-Key", _adminKey);
                _pending.Add(request);
                request.SendWebRequest().completed += _ =>
                {
                    if (!_pending.Remove(request)) return;
                    try
                    {
                        long code = request.responseCode;
                        if (code == 200 && request.result != UnityWebRequest.Result.Success) code = 0;
                        done(code, request.downloadHandler.text);
                    }
                    finally { request.Dispose(); Repaint(); }
                };
            }
            catch (Exception)
            {
                _pending.Remove(request);
                request?.Dispose();
                done(0, "");
            }
        }
    }
}
#endif
