#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Dto = Protocol.Message.Dto;

namespace KingdomIdle.Balance
{
    /// <summary>
    /// 실제 Unity MonoBehaviour로 UI 조회·변경 알림·구형 가이드 계약을 검증한다.
    /// 임시 매니저는 비활성 상태로 두어 기존 singleton과 화면을 교체하지 않으며, 저장은 격리 계정만 사용한다.
    /// </summary>
    public static class QuestUiAcceptance
    {
        /// <summary>모든 검사를 동기 실행하고 검사 이름을 반환한다. 실패 시 예외를 던지되 계정과 테스트 시각은 복구한다.</summary>
        public static Dictionary<string, object> Run()
        {
            var checks = new List<string>();
            var changes = new List<QuestChangeSet>();
            QuestManager original = QuestManager.Instance;
            GameObject fixture = null;
            QuestManager manager = null;
            Action committed = null, accountChanged = null;
            double cachedReadMilliseconds = 0;
            long cachedReadAllocatedBytes = 0;

            using (LocalProgression.BeginTestSession())
            {
                try
                {
                    // 월요일 정오 KST를 시작점으로 잡아 다음 날은 일일 기간만 바뀌도록 한다.
                    LocalProgression.TestUtcNow = new DateTimeOffset(2026, 9, 14, 12, 0, 0, TimeSpan.FromHours(9)).ToUnixTimeSeconds();
                    string account = "quest-ui-" + Guid.NewGuid().ToString("N");
                    LocalProgression.OpenTestAccount(account);
                    fixture = new GameObject("Quest UI acceptance (inactive)");
                    fixture.SetActive(false);
                    manager = fixture.AddComponent<QuestManager>();
                    Check(QuestManager.Instance == original, "Fixture preserves the live QuestManager singleton", checks);

                    // 비활성 fixture에는 Unity OnEnable 대신 실제 저장 이벤트를 연결한다.
                    committed = () => Invoke(manager, "MarkDirty");
                    accountChanged = () => Invoke(manager, "OnAccountChanged");
                    LocalProgression.Changed += committed;
                    LocalProgression.AccountChanged += accountChanged;
                    manager.QuestsChanged += changes.Add;
                    int guideNotifications = 0;
                    manager.OnGuideQuestChanged += (_, _) => guideNotifications++;
                    manager.OnQuestProgressChanged += (_, _) => guideNotifications++;

                    long revision = LocalProgression.State.Revision;
                    long generation = LocalProgression.AccountGeneration;
                    var firstBoard = manager.GetSnapshot(eQuestCategory.Daily);
                    foreach (eQuestCategory category in Enum.GetValues(typeof(eQuestCategory))) manager.GetSnapshot(category);
                    Check(LocalProgression.State.Revision == revision && LocalProgression.AccountGeneration == generation,
                        "Snapshot reads neither save nor switch account", checks);
                    Check(ReferenceEquals(firstBoard, manager.GetSnapshot(eQuestCategory.Daily)),
                        "Repeated reads reuse the same committed snapshot", checks);
                    Check(!firstBoard.IsReady && firstBoard.Rows.Count == 0 && !manager.HasUnclaimedRewards,
                        "No server response means NotReady, not an unlocked empty board", checks);
                    long now = LocalProgression.UtcNow;
                    manager.Apply(QuestAcceptance.Board(now, false), "qa-before-1-11");
                    var locked = manager.GetSnapshot(eQuestCategory.Daily);
                    Check(locked.IsReady && locked.Rows.Count == 8 && locked.Rows.All(x => x.State == QuestRowState.Locked && !x.CanClaim),
                        "All eight daily rows stay locked until the server opens them", checks);
                    Check(manager.GetSnapshot(eQuestCategory.Weekly).Rows.Count == 7 &&
                        manager.GetSnapshot(eQuestCategory.Guide).Rows.Count == 1,
                        "Locked repeating rows are retained, later guide steps are hidden", checks);
                    // 워밍업된 UI 조회의 실제 할당·시간을 남긴다. 파일 저장 시간과는 별개 측정이다.
                    var readTimer = new System.Diagnostics.Stopwatch();
                    long allocationsBefore = GC.GetAllocatedBytesForCurrentThread();
                    readTimer.Start();
                    for (int i = 0; i < 10000; i++) manager.GetSnapshot(eQuestCategory.Daily);
                    readTimer.Stop();
                    cachedReadAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocationsBefore;
                    cachedReadMilliseconds = readTimer.Elapsed.TotalMilliseconds;
                    Check(LocalProgression.State.Revision == revision, "Ten thousand cached reads perform no saves", checks);
                    CheckDefensiveCopies(checks);

                    Publish(manager);
                    Check(changes.Count == 1 && guideNotifications == 1,
                        "Initial binding publishes one board change and the active guide", checks);
                    changes.Clear();
                    int originalGuideNotifications = guideNotifications;
                    Check(LocalProgression.Execute("qa-quest-ui-unrelated", s => { s.Modules["quest-ui-probe"] = "1"; return true; }),
                        "Unrelated committed revision fixture", checks);
                    Publish(manager);
                    Check(changes.Count == 0 && guideNotifications == originalGuideNotifications,
                        "Unchanged quest rows emit no events after another subsystem commits", checks);

                    manager.Apply(QuestAcceptance.Board(now, true), "qa-after-1-11");
                    Publish(manager);
                    var daily = manager.GetSnapshot(eQuestCategory.Daily);
                    Check(daily.Rows.Count == 8 && daily.Rows.All(row => row.State == QuestRowState.InProgress) &&
                        manager.GetSnapshot(eQuestCategory.Weekly).Rows.All(row => row.State == QuestRowState.InProgress),
                        "Unlock appears only after the server confirms it", checks);
                    var token = daily.Rows.Single(x => x.Token.QuestId == 20001).Token;
                    changes.Clear();
                    revision = LocalProgression.State.Revision;
                    manager.ApplyQuestEvent(new QuestEvent { EventType = eQuestEventType.MonsterKilled, Amount = 777 });
                    Publish(manager);
                    Check(LocalProgression.State.Revision == revision && ReferenceEquals(daily, manager.GetSnapshot(eQuestCategory.Daily))
                        && changes.Count == 0, "Legacy events cannot count kills twice", checks);

                    var progress = QuestAcceptance.Board(now, true).Rows.Single(x => x.QuestId == 20001);
                    progress.Progress = 1;
                    int beforeKill = guideNotifications;
                    var delta = new Dto.QuestChangesDTO
                    {
                        BaseVersion = manager.ServerQuests.Version, Version = "qa-kill", Rows = new() { progress }
                    };
                    Check(manager.TryApplyChanges(delta), "The client accepts a matching daily delta", checks);
                    Publish(manager);
                    Check(changes.Count == 1 && changes[0].ChangedCategories.SequenceEqual(new[] { eQuestCategory.Daily }) &&
                        changes[0].ChangedTokens.SequenceEqual(new[] { token }) && guideNotifications == beforeKill,
                        "A kill only redraws the changed daily row and leaves the guide alone", checks);
                    changes.Clear();
                    delta.BaseVersion = delta.Version;
                    delta.Version = "qa-invalid";
                    delta.Rows.Add(progress);
                    Check(!manager.TryApplyChanges(delta) && manager.ServerQuests.Version == "qa-kill",
                        "Duplicate rows in one delta reject the complete update", checks);

                    var completed = QuestAcceptance.Board(now, true);
                    completed.Version = "qa-completed";
                    foreach (var row in completed.Rows.Where(x => x.QuestId == 20001 || x.QuestId == 10001))
                    {
                        row.Progress = row.RequiredCount;
                        row.State = Dto.QuestRowState.Claimable;
                    }
                    manager.Apply(completed, "qa-progress");
                    Publish(manager);
                    Check(changes.Count == 1 && changes[0].ChangedTokens.Count == 2 &&
                        changes[0].ChangedTokens.Contains(token) && manager.HasUnclaimedRewards,
                        "Guide and daily progress publish one coalesced change", checks);
                    var guide = manager.GetActiveGuideState();
                    Check(guide.IsCompleted && manager.CanClaimReward(guide.QuestId) &&
                        manager.AddQuestState(guide.QuestId).QuestId == guide.QuestId,
                        "The guide HUD uses the confirmed row", checks);
                    changes.Clear();
                    var claimed = QuestAcceptance.Board(now, true);
                    claimed.Version = "qa-claimed";
                    foreach (var row in claimed.Rows.Where(x => x.QuestId == 20001 || x.QuestId == 10001))
                    {
                        row.State = Dto.QuestRowState.Claimed;
                        row.Progress = row.RequiredCount;
                    }
                    claimed.Rows.Single(x => x.QuestId == 10002).State = Dto.QuestRowState.InProgress;
                    manager.Apply(claimed, "qa-claim");
                    Publish(manager);
                    var claimedRow = manager.GetSnapshot(eQuestCategory.Daily).Rows.Single(x => x.Token == token);
                    Check(claimedRow.State == QuestRowState.Claimed && claimedRow.Progress == claimedRow.RequiredCount &&
                        !claimedRow.CanClaim && !manager.HasUnclaimedRewards && manager.GetActiveGuideState().QuestId == 10002,
                        "Claim response clears the notification and advances the guide", checks);
                    changes.Clear();
                    manager.Apply(QuestAcceptance.Board(now + 86400, true), "qa-next-day");
                    Publish(manager);
                    var nextToken = manager.GetSnapshot(eQuestCategory.Daily).Rows.Single(x => x.Token.QuestId == 20001).Token;
                    Check(nextToken.Period != token.Period && changes.Count == 1 &&
                        changes[0].ChangedTokens.Contains(token) && changes[0].ChangedTokens.Contains(nextToken),
                        "Period change reports both old and new tokens", checks);
                    var oldGuide = manager.GetSnapshot(eQuestCategory.Guide).Rows.Single().Token;
                    changes.Clear();
                    LocalProgression.OpenTestAccount(account + "-other");
                    Publish(manager);
                    var reset = manager.GetSnapshot(eQuestCategory.Daily);
                    Check(changes.Count == 1 && changes[0].AccountChanged && !reset.IsReady &&
                        reset.AccountGeneration == LocalProgression.AccountGeneration && manager.GetActiveGuideState() == null,
                        "A new account never inherits the old board", checks);
                    manager.Apply(QuestAcceptance.Board(now + 86400, true), "qa-second-account");
                    revision = LocalProgression.State.Revision;
                    Check(manager.TryClaim(nextToken).Status == QuestClaimStatus.StaleAccount &&
                        manager.TryClaim(oldGuide).Status == QuestClaimStatus.StaleAccount && LocalProgression.State.Revision == revision,
                        "Stale daily and guide buttons cannot claim another account's matching row", checks);
                }
                finally
                {
                    if (committed != null) LocalProgression.Changed -= committed;
                    if (accountChanged != null) LocalProgression.AccountChanged -= accountChanged;
                    // 비활성 fixture는 singleton을 차지하지 않는다. 예외 경로도 원래 참조를 보존한다.
                    if (manager != null && QuestManager.Instance == manager) QuestManager.Instance = original;
                    if (fixture != null) UnityEngine.Object.DestroyImmediate(fixture);
                }
            }
            Check(QuestManager.Instance == original, "Acceptance cleanup preserves the original singleton", checks);
            return new Dictionary<string, object> { { "passed", checks.Count }, { "checks", checks },
                { "cachedReadCount", 10000 }, { "cachedReadTotalMs", cachedReadMilliseconds },
                { "cachedReadAllocatedBytes", cachedReadAllocatedBytes } };
        }

        /// <summary>실제 Update 루프를 기다리지 않고 한 프레임의 변경 알림 처리만 실행한다.</summary>
        private static void Publish(QuestManager manager) => Invoke(manager, "LateUpdate");

        /// <summary>비활성 GameObject는 SendMessage 대상에서 제외될 수 있으므로 실제 메서드를 명시적으로 호출한다.</summary>
        private static void Invoke(QuestManager manager, string method) => typeof(QuestManager)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, null);

        /// <summary>UI가 원본 컬렉션을 수정해도 이미 발행한 보상/행이 변하지 않는지 확인한다.</summary>
        private static void CheckDefensiveCopies(List<string> checks)
        {
            var token = new QuestClaimToken(1, 20001, "2026-09-14");
            var rewards = new List<QuestRewardSnapshot> { new(eCurrency.Gold, 66.3m) };
            var row = new QuestRowSnapshot(token, eQuestCategory.Daily, "Daily", "Kill", eQuestObjectiveType.MonsterKill,
                0, 10, 10, QuestRowState.Claimable, false, 0, rewards);
            rewards.Clear();
            var rows = new List<QuestRowSnapshot> { row };
            var board = new QuestBoardSnapshot(1, 1, eQuestCategory.Daily, token.Period, 0, rows);
            rows.Clear();
            Check(board.Rows.Count == 1 && row.Rewards.Count == 1 && row.Rewards[0].Amount == 66.3m,
                "Snapshot constructors defensively copy rows and fractional reward values", checks);
            bool blocked = false;
            try { ((IList<QuestRowSnapshot>)board.Rows).Clear(); }
            catch (NotSupportedException) { blocked = true; }
            Check(blocked, "Snapshot rows reject mutation through IList", checks);
        }

        /// <summary>실패한 조건은 이름을 포함해 즉시 중단하여 통과로 기록하지 않는다.</summary>
        private static void Check(bool condition, string name, List<string> checks)
        {
            if (!condition) throw new InvalidOperationException("Quest UI acceptance: " + name);
            checks.Add(name);
        }
    }
}
#endif
