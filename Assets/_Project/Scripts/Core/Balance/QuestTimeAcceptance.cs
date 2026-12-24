#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dto = Protocol.Message.Dto;
using KingdomIdle.UGUI;
using Newtonsoft.Json;
using UnityEngine;

namespace KingdomIdle.Balance
{
    /// <summary>서버 응답을 기간별로 투영하며 로컬 시각과 과거의 전투 이벤트는 지급 판정에 쓰지 않는다.</summary>
    public static class QuestTimeAcceptance
    {
        public static Dictionary<string, object> Run()
        {
#if UNITY_EDITOR
            using var registry = new KingdomIdle.MageTower.MageSkillAcceptance.RegistryScope();
#endif
            using var session = LocalProgression.BeginTestSession();
            var checks = new List<string>();
            void Check(bool condition, string description)
            {
                if (!condition) throw new InvalidOperationException("QUEST TIME ASSERT: " + description);
                checks.Add(description);
            }

            CheckModalTimeGate(Check);
            var fixture = new GameObject("Quest time acceptance (inactive)");
            fixture.SetActive(false);
            try
            {
                var manager = fixture.AddComponent<QuestManager>();
                foreach (string boundary in new[] { "2027-01-06T00:00:00+09:00", "2027-01-11T00:00:00+09:00" })
                {
                    long midnight = Utc(boundary);
                    bool monday = boundary.StartsWith("2027-01-11", StringComparison.Ordinal);
                    LocalProgression.TestUtcNow = midnight - 1;
                    LocalProgression.OpenTestAccount("quest-time-" + Guid.NewGuid().ToString("N"));
                    var first = QuestAcceptance.Board(midnight - 1, true);
                    var before = first.Rows.Single(x => x.QuestId == 20001);
                    before.Progress = 199;
                    manager.Apply(first, "qa-before-midnight");
                    QuestRowSnapshot Row(QuestClaimToken token) =>
                        manager.GetSnapshot(eQuestCategory.Daily).Rows.Single(x => x.Token == token);
                    var old = manager.GetSnapshot(eQuestCategory.Daily).Rows.Single(x => x.Token.QuestId == 20001);
                    var weekly = manager.GetSnapshot(eQuestCategory.Weekly);
                    Check(old.Progress == 199 && !old.CanClaim && first.DailyResetUtc == midnight,
                        "Daily row shows the last confirmed kill count before midnight");

                    // 폐기된 Activity 항목과 로컬 장치의 날짜 변경은 서버가 알린 카운터를 덮지 않는다.
                    var counters = JsonConvert.SerializeObject(LocalProgression.State.Counters);
                    BattleEconomy.TestRecordQuestTime(midnight - 5, midnight + 5, 10);
                    LocalProgression.TestUtcNow = midnight + 5;
                    Check(LocalProgression.RecordSkillCast(0) && LocalProgression.SynchronizeQuests() &&
                        BattleEconomy.TestPendingQuestSeconds == 0 &&
                        JsonConvert.SerializeObject(LocalProgression.State.Counters) == counters &&
                        ReferenceEquals(old, Row(old.Token)), "Local clock, casts and retired activity input cannot advance the board");

                    var earned = QuestAcceptance.Board(midnight - 1, true).Rows.Single(x => x.QuestId == 20001);
                    earned.Progress = earned.RequiredCount;
                    earned.State = Dto.QuestRowState.Claimable;
                    var delta = new Dto.QuestChangesDTO
                    {
                        BaseVersion = first.Version, Version = first.Version + "-complete", Rows = new() { earned }
                    };
                    Check(manager.TryApplyChanges(delta) && Row(old.Token).CanClaim &&
                        Row(old.Token).Progress == 200 && ReferenceEquals(weekly, manager.GetSnapshot(eQuestCategory.Weekly)),
                        "Confirmed 200th kill updates only the daily board");
                    long revision = manager.MenuRevision;
                    Check(manager.TryApplyChanges(delta) && manager.MenuRevision == revision,
                        "Replaying the same response does not apply progress twice");

                    var next = QuestAcceptance.Board(midnight + 1, true);
                    next.Rows.Single(x => x.QuestId == 20001).Progress = 1;
                    earned.IsPending = true;
                    earned.ExpiresUtc = midnight + 7 * 86400L;
                    next.Rows.Add(earned);
                    manager.Apply(next, "qa-after-midnight");
                    var current = manager.GetSnapshot(eQuestCategory.Daily);
                    var fresh = current.Rows.Single(x => x.Token.QuestId == 20001 && !x.IsPending);
                    Check(fresh.Progress == 1 && fresh.Token.Period != old.Token.Period && !fresh.CanClaim &&
                        Row(old.Token).IsPending && Row(old.Token).CanClaim && Row(old.Token).ExpiresUtc == earned.ExpiresUtc,
                        "Old unclaimed reward and the new day's first kill have separate tokens");
                    Check((manager.GetSnapshot(eQuestCategory.Weekly).Period != weekly.Period) == monday,
                        monday ? "Monday resets the week" : "Midweek midnight preserves the week");
                    LocalProgression.TestUtcNow = midnight - 15;
                    Check(!manager.TryApplyChanges(delta) && ReferenceEquals(current, manager.GetSnapshot(eQuestCategory.Daily)),
                        "An old response after a device clock rollback cannot replace the new board");
                    manager.Apply(QuestAcceptance.Board(earned.ExpiresUtc, true), "qa-expiry");
                    Check(!manager.GetSnapshot(eQuestCategory.Daily).Rows.Any(x => x.Token == old.Token),
                        "An expired row disappears when the server omits it");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(fixture); }
            return new Dictionary<string, object> { { "passed", checks.Count }, { "checks", checks } };
        }

        private static long Utc(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture).ToUnixTimeSeconds();

        /// <summary>스택 밖 임시 모달을 등록·비활성화하여 실제 UI 차단 조회가 팝업 생명주기를 따라가는지 검사한다.</summary>
        private static void CheckModalTimeGate(Action<bool, string> check)
        {
            bool wasOpen = ModalBackHandler.HasOpenModal;
            var modal = new GameObject("QuestTimeAcceptance_Modal");
            try
            {
                ModalBackHandler.Bind(modal, () => modal.SetActive(false));
                check(ModalBackHandler.HasOpenModal && (UIManager.Instance == null || UIManager.Instance.BlocksQuestBattleTime),
                    "Registered modal is visible to the battle-time UI gate");
                modal.SetActive(false);
                check(ModalBackHandler.HasOpenModal == wasOpen, "Closing the test modal restores the previous gate state");
            }
            finally
            {
                modal.SetActive(false);
#if UNITY_EDITOR
                UnityEngine.Object.DestroyImmediate(modal);
#else
                UnityEngine.Object.Destroy(modal);
#endif
            }
        }

    }
}
#endif
