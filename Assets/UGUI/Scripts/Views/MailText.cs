using System.Collections.Generic;
using Protocol.Message.Dto;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    internal static class MailText
    {
        private static readonly Dictionary<string, string> Text = new()
        {
            ["mail.attendance.carryover.title"] = "지난달 출석 보상",
            ["mail.attendance.carryover.body"] = "지난달에 받지 못한 출석 보상을 보내 드립니다.",
            ["mail.test.title"] = "테스트 보상",
            ["mail.test.body"] = "첨부된 테스트 보상을 확인해 주세요.",
            ["mail.cbt.title"] = "비공개 베타 참여 선물",
            ["mail.cbt.body"] = "테스트에 참여해 주셔서 감사합니다. 불편했던 점을 알려 주세요.",
            ["mail.maintenance.reward.title"] = "점검 보상",
            ["mail.maintenance.reward.body"] = "점검이 끝났습니다. 기다려 주셔서 감사합니다.",
            ["mail.compensation.title"] = "불편 보상",
            ["mail.compensation.body"] = "게임 이용에 불편을 드려 죄송합니다. 보상을 보내 드립니다.",
            ["mail.update.gift.title"] = "업데이트 기념 선물",
            ["mail.update.gift.body"] = "업데이트를 기념해 선물을 준비했습니다.",
            ["mail.event.reward.title"] = "이벤트 보상",
            ["mail.event.reward.body"] = "이벤트에 참여해 주셔서 감사합니다.",
            ["mail.feedback.thanks.title"] = "의견을 보내 주신 분께",
            ["mail.feedback.thanks.body"] = "의견을 보내 주셔서 감사합니다. 작은 선물을 준비했습니다.",
            ["mail.support.reward.title"] = "플레이 지원 선물",
            ["mail.support.reward.body"] = "왕국군의 다음 전투를 위해 준비했습니다.",
            ["mail.operations.gift.title"] = "운영팀의 선물",
            ["mail.operations.gift.body"] = "오늘도 왕국을 지켜 주셔서 감사합니다."
        };
        private static readonly HashSet<string> Warned = new();
        internal static string Title(MailDTO mail) => mail.TextMode == MailTextMode.Text ? mail.Title : Resolve(mail.TitleKey, "시스템 우편");
        internal static string Body(MailDTO mail) => mail.TextMode == MailTextMode.Text ? mail.Body : Resolve(mail.BodyKey, "첨부 보상을 확인해 주세요.");
        internal static string Sender(MailDTO mail) => mail.IsEquipmentOverflow ? "장비 보관함" :
            mail.Category == MailCategory.Attendance ? "출석 보상" : "운영팀";
        private static string Resolve(string key, string fallback)
        {
            if (key != null && Text.TryGetValue(key, out var text)) return text;
            if (Warned.Count < 100 && Warned.Add(key ?? "")) Debug.LogWarning("[Mailbox] Missing text key: " + key);
            return fallback;
        }
    }
}
