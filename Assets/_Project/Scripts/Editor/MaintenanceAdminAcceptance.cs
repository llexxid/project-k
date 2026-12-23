#if UNITY_EDITOR
using System;
using Newtonsoft.Json.Linq;
using static KingdomIdle.Editor.MaintenanceAdminWindow;

namespace KingdomIdle.Editor
{
    public static class MaintenanceAdminAcceptance
    {
        public static string Run()
        {
            int checks = 0;
            void Check(bool ok, string label)
            {
                if (!ok) throw new InvalidOperationException(label);
                checks++;
            }
            void Reject(Action test, string label)
            {
                try { test(); }
                catch (ArgumentException) { checks++; return; }
                catch (FormatException) { checks++; return; }
                throw new InvalidOperationException(label);
            }

            const string host = "sample.koreasouth-01.azurewebsites.net";
            const string environment = "qa", title = "TEST";
            Check(ValidTarget(host, environment, title), "Azure 호스트");
            foreach (string invalid in new[] { "", "http://" + host, host + "/path", host + ".example.org", "other@" + host })
                Check(!ValidTarget(invalid, environment, title), "잘못된 호스트");
            const long now = 1793400000;
            string end = MailAdminWindow.FormatKst(now + 300);
            Check(MailAdminWindow.FormatKst(0) == "1970-01-01 09:00:00", "KST UTC+9");
            JObject Snapshot(string channel) => new()
            {
                ["Environment"] = environment, ["TitleId"] = title, ["Channel"] = channel,
                ["Revision"] = 0L, ["Maintenance"] = true, ["FinalVerified"] = false,
                ["OpenAtUtc"] = 0L, ["ExpectedEndUtc"] = 0L,
                ["Current"] = new JObject
                {
                    ["Badge"] = channel, ["ReleaseId"] = Guid.NewGuid().ToString(),
                    ["CatalogFile"] = "catalog_0.32.2.bin",
                    ["ContentVersion"] = Guid.NewGuid().ToString("N"), ["CatalogHash"] = Guid.NewGuid().ToString("N"),
                    ["MageIds"] = new JArray(0, 1, 2, 9), ["UnregisteredMageIds"] = new JArray()
                }
            };
            var remote = Snapshot("Remote");
            var test = Snapshot("Test");
            State Read(JObject snapshot) => State.Read(snapshot.ToString(), environment, title, (string)snapshot["Channel"]);
            JObject Payload(string action, string message = "점검", string expected = "", string opening = "") =>
                Prepare(action, Read(remote), message, expected, opening, now);
            JObject Both(string action) => Prepare(action, Read(remote), "전체 점검", end, "", now, Read(test));

            var old = new Row("Remote");
            Action<long, string> delayed = null;
            old.Read(environment, title, (body, done) =>
            {
                Check((string)body["Action"] == "Status" && body.Count == 4 && (string)body["Channel"] == "Remote", "조회 전용");
                delayed = done;
            });
            var selected = new Row("Test");
            selected.Read(environment, title, (body, done) => done(200, test.ToString()));
            delayed(200, remote.ToString());
            Check(selected.Data.Channel == "Test" && old.Data.Channel == "Remote", "늦은 조회는 새 선택에 반영되지 않음");
            Reject(() => State.Read(remote.ToString(), environment, title, "Test"), "채널 불일치");
            Reject(() => State.Read(remote.ToString(), "another", title, "Remote"), "환경 불일치");
            Reject(() => Payload("Start"), "단일 채널 초기화 금지");
            Reject(() => Both("Start"), "기록 없음은 최초 전환과 구별");
            var init = Both("Initialize");
            Check((string)init["Action"] == "Start" && (bool)init["Initialize"] && (long)init["TestRevision"] == 0, "최초 전체 전환");
            remote["Revision"] = 1;
            Reject(() => Both("Initialize"), "한쪽 이력 유실");
            Reject(() => Both("Start"), "한쪽 초기화 금지");
            test["Revision"] = 3;
            var start = Both("Start");
            Check((long)start["Revision"] == 1 && (long)start["TestRevision"] == 3 &&
                  (string)start["Channel"] == "All" && start["Initialize"] == null, "전체 시작 한 건");
            Check((long)start["ExpectedEndUtc"] == now + 300 && start["OpenAtUtc"] == null, "예상 종료와 예약 구분");
            Reject(() => Payload("Update", " "), "빈 안내");
            Reject(() => Payload("Update", expected: "2027-02-29 08:00:00"), "잘못된 날짜");
            Check((string)Payload("Verify")["ReleaseId"] == (string)remote["Current"]["ReleaseId"], "실제 배지 GUID");
            Reject(() => Payload("Open"), "미검증 해제");
            Reject(() => Payload("Schedule", opening: end), "미검증 예약");
            remote["Verified"] = remote["Current"].DeepClone();
            test["Verified"] = test["Current"].DeepClone();
            Reject(() => Payload("Schedule", opening: MailAdminWindow.FormatKst(now + 60)), "최종 검사 시간 부족");
            var schedule = Payload("Schedule", opening: MailAdminWindow.FormatKst(now + 61));
            Check((long)schedule["Revision"] == 1 && (long)schedule["OpenAtUtc"] == now + 61 &&
                schedule["Badge"] == null && schedule["MageIds"] == null && schedule["CatalogHash"] == null, "예약 경계와 승인 자료 위변조 방지");
            remote["OpenAtUtc"] = now + 300;
            remote["FinalVerified"] = true;
            Check(Read(remote).Allows("Cancel") && !Read(remote).Allows("Open"), "예약 상태");
            Reject(() => Payload("Schedule", opening: end), "중복 예약");
            remote["OpenAtUtc"] = 0;
            remote["FinalVerified"] = false;
            remote["Current"]["ReleaseId"] = Guid.NewGuid().ToString();
            Reject(() => Payload("Open"), "검증 후 배지 변경");
            remote["Current"] = remote["Verified"].DeepClone();
            Check(Read(remote).Allows("Open"), "수동 배지 복원 후 재조회");
            remote["LookupError"] = "조회 실패";
            Check(Read(remote).Allows("Update") && !Read(remote).Allows("Verify") && !Read(remote).Allows("Open"), "배지 실패 시 상태 관리");
            remote["LookupError"] = "";

            var rows = new[] { new Row("Remote"), new Row("Test") };
            int writes = 0, reads = 0;
            void Api(JObject command, Action<long, string> done)
            {
                var data = (string)command["Channel"] == "Remote" ? remote : test;
                if ((string)command["Action"] == "Status") { reads++; done(200, data.ToString()); return; }
                writes++;
                if ((long)command["Revision"] != (long)data["Revision"]) { done(409, ""); return; }
                if (data == test) { done(503, "{\"ErrorCode\":1106,\"Message\":\"검증 실패\"}"); return; }
                data["Revision"] = (long)data["Revision"] + 1;
                data["Maintenance"] = false;
                data["Approved"] = data["Verified"].DeepClone();
                data["Verified"] = null;
                done(200, data.ToString());
            }

            foreach (var row in rows) row.Read(environment, title, Api);
            Check(reads == 2 && writes == 0, "전체 조회는 승인하지 않음");
            var stale = Payload("Open");
            foreach (var row in rows)
                Dispatch(rows, Prepare("Open", row.Data, "", "", "", now), "즉시 해제", Api);
            Check(writes == 2 && reads == 4 && !rows[0].Data.Maintenance && rows[1].Data.Maintenance &&
                rows[1].Notice.Contains("검증 실패") && rows[1].Data.Allows("Open"), "부분 해제와 실패 채널 재시도");
            Dispatch(rows, stale, "즉시 해제", Api);
            Check(rows[0].Notice.Contains("다른 작업") && rows[0].Data.Revision == 2, "오래된 변경 번호 재조회");
            rows[1].Read(environment, title, (body, done) => done(403, ""));
            Check(rows[1].Data == null && rows[1].Notice.Contains("권한"), "권한 오류");
            Check(!Read(remote).Allows("Apply"), "동일 승인본");
            Check(!Read(remote).CatalogChanged, "카탈로그 파일명 일치");
            remote["Current"]["ContentVersion"] = Guid.NewGuid().ToString("N");
            Check(Read(remote).Allows("Apply"), "다른 대상의 전체 검사 후 변경된 버전");
            remote["Current"]["ReleaseId"] = Guid.NewGuid().ToString();
            remote["Current"]["CatalogFile"] = "catalog_0.32.3.bin";
            Check(Read(remote).CatalogChanged && Read(remote).Allows("Apply"), "카탈로그 파일명 변경은 경고만 표시");
            remote["Current"]["MageIds"] = new JArray(9, 1, 0, 2);
            Check((string)Payload("Apply")["Channel"] == "Remote", "같은 집합 무점검 적용");
            remote["Current"]["MageIds"] = new JArray(0, 1, 2, 9, 10);
            Reject(() => Payload("Apply"), "목록 변경 시 점검 필요");
            remote["Current"]["MageIds"] = new JArray(0, 0);
            Reject(() => Read(remote), "중복 지급 목록");
            return $"점검 관리 창 로컬 검사 {checks}건 통과";
        }
    }
}
#endif
