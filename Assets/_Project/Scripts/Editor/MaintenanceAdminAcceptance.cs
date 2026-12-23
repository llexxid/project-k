#if UNITY_EDITOR
using System;
using Newtonsoft.Json.Linq;
using static KingdomIdle.Editor.MaintenanceAdminWindow;

namespace KingdomIdle.Editor
{
    public static class MaintenanceAdminAcceptance
    {
        // 서버 요청과 창 생성을 생략하고 실제 버튼 조건 및 전송 본문만 검사한다.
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
            string release = Guid.NewGuid().ToString();
            var data = new JObject
            {
                ["Environment"] = environment, ["TitleId"] = title, ["Revision"] = 0L, ["Maintenance"] = true,
                ["Verified"] = false, ["FinalVerified"] = false, ["OpenAtUtc"] = 0L, ["ExpectedEndUtc"] = 0L
            };
            State Read() => State.Read(data.ToString(), environment, title);
            JObject Payload(string action, string message = "점검", string expected = "", string opening = "") =>
                Prepare(action, Read(), environment, title, message, expected, opening, release, now);
            Check(MailAdminWindow.FormatKst(0) == "1970-01-01 09:00:00", "KST UTC+9");
            Check(Payload("Status").Count == 3 && Read().Allows("Start", release), "최초 조회");
            var start = Payload("Start", expected: end);
            Check((long)start["ExpectedEndUtc"] == now + 300 && start["OpenAtUtc"] == null, "예상 시각은 예약과 독립");
            Reject(() => Payload("Start", " "), "빈 안내");
            Reject(() => Payload("Start", expected: "2027-02-29 08:00:00"), "잘못된 날짜");
            Reject(() => Payload("Verify"), "최초 설정 전 검증");
            data["Revision"] = 1L;
            Check(Read().Allows("Update", release) && !Read().Allows("Start", release), "점검 중 안내 변경");
            Check(!Read().Allows("Verify", "wrong") && (string)Payload("Verify")["ReleaseId"] == release, "릴리스 형식");
            Reject(() => Payload("Open"), "미검증 해제");
            Reject(() => Payload("Schedule", opening: end), "미검증 예약");
            data["ReleaseId"] = release;
            data["Verified"] = true;
            data["Badge"] = "test";
            data["ContentVersion"] = Guid.NewGuid().ToString("N");
            data["CatalogHash"] = Guid.NewGuid().ToString("N");
            data["MageIds"] = new JArray(0, 1, 2, 32);
            Check(!Read().Allows("Open", Guid.NewGuid().ToString()) && Payload("Open")["OpenAtUtc"] == null, "검증한 릴리스만 즉시 해제");
            Reject(() => Payload("Schedule", opening: MailAdminWindow.FormatKst(now + 60)), "최종 검사 시간 부족");
            var schedule = Payload("Schedule", opening: end);
            Check((long)schedule["Revision"] == 1 && (long)schedule["OpenAtUtc"] == now + 300 &&
                schedule["Badge"] == null && schedule["MageIds"] == null && schedule["CatalogHash"] == null, "신뢰 자료는 서버에서 확인");
            data["OpenAtUtc"] = now + 300;
            data["FinalVerified"] = true;
            Check(Read().Allows("Cancel", release) && !Read().Allows("Open", release), "예약 상태");
            Reject(() => Payload("Schedule", opening: end), "중복 예약");
            Reject(() => State.Read(data.ToString(), "another", title), "대상 환경 불일치");
            data["MageIds"] = new JArray(0, 0);
            Reject(() => Read(), "중복 지급 목록");
            return $"점검 관리 창 로컬 검사 {checks}건 통과";
        }
    }
}
#endif
