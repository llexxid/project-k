#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KingdomIdle.MageTower;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Scripts.Core;
using Scripts.Core.Manager;
using Dto = Protocol.Message.Dto;

namespace KingdomIdle.Balance
{
    /// <summary>기획 데이터의 불변조건과 실제 저장 거래를 분리해 검사하는 개발 전용 인수 검사다.</summary>
    public static class QuestAcceptance
    {
        public static Dictionary<string, object> Run()
        {
            using var scope = LocalProgression.BeginTestSession();
            var checks = new List<string>();
            void Check(bool result, string label)
            {
                if (!result) throw new InvalidOperationException("QUEST ASSERT: " + label);
                checks.Add(label);
            }

            QuestCatalog catalog = QuestCatalog.Instance;
            PureChecks(catalog, Check);
            int pureCount = checks.Count;

            // 서버의 보상 영수증과 기간 키를 로컬에서 다시 만들어 지급하면 안 된다.
            long sunday = new DateTimeOffset(2026, 9, 20, 14, 59, 59, TimeSpan.Zero).ToUnixTimeSeconds();
            var initial = Board(sunday, true);
            Check(initial.Rows.Count == catalog.Definitions.Count && initial.Rows.All(NetworkManager.IsValidQuestRow),
                "활성 목표를 서버 행 형식으로 전달할 수 있다");
            var daily = initial.Rows.Single(x => x.QuestId == 20001);
            Check(daily.Rewards.Single().IsDynamicGold &&
                  initial.Rows.Single(x => x.QuestId == 20010).Rewards.Count == 2,
                "동적 골드와 두 종류의 종합 보상을 구별한다");

            var legacy = new ProgressionState { QuestDay = "2026-09-20", QuestWeek = "2026-09-14" };
            legacy.MainClears.Add(0x20001000B);
            string key = QuestEconomy.Key(20001, legacy.QuestDay);
            legacy.PendingQuests.Add(key, new QuestPending { Id = 20001, ExpiresUtc = sunday + 1 + 7 * 86400L, Gold = 123.75m });
            legacy.Claims.Add(QuestEconomy.Key(10001, "permanent"));
            Check(QuestEconomy.Migrate(legacy) && legacy.CompletedQuests.Contains(10001) &&
                legacy.PendingQuests[key].HasFixedGold && legacy.PendingQuests[key].Gold == 123.75m,
                "구형 기록의 지급 이력과 미수령 골드 확정액을 보존한다");
            Check(!QuestEconomy.Migrate(legacy), "이미 옮긴 퀘스트 이력은 다시 변환하지 않는다");
            legacy.AttackLevel = 50;
            legacy.MageSkills[0] = new MageSave { Enhance = 50 };
            QuestEconomy.After(legacy, sunday);
            Check(!legacy.CompletedQuests.Contains(10003) && !legacy.CompletedQuests.Contains(10018) &&
                  legacy.CompletedQuests.Contains(40402) && legacy.CompletedQuests.Contains(40802),
                "기존 이력에서 미래 가이드와 업적의 달성 조건을 구분한다");
            legacy.MageSkills[0].Enhance = 0;
            Check(QuestEconomy.Progress(catalog.Get(40802), legacy) == 50, "마탑 최고 업적은 초기화 뒤에도 보존된다");

            LocalProgression.TestUtcNow = sunday;
            string account = "quest-snapshot-" + Guid.NewGuid().ToString("N");
            LocalProgression.OpenTestAccount(account);
            string bytes = File.ReadAllText(LocalProgression.SnapshotPath);
            long revision = LocalProgression.State.Revision;
            string previous = JsonConvert.SerializeObject(LocalProgression.State.Counters);
            Check(!LocalProgression.TestFailedWrite(state => { state.Modules["quest-probe"] = "test"; return true; }) &&
                  LocalProgression.State.Revision == revision &&
                  !LocalProgression.State.Modules.ContainsKey("quest-probe") &&
                  File.ReadAllText(LocalProgression.SnapshotPath) == bytes, "저장 실패는 메모리와 확정 파일을 함께 유지한다");
            Check(LocalProgression.Execute("quest-retry", state => { state.Modules["quest-probe"] = "test"; return true; }),
                "저장 경로가 복구되면 다시 저장할 수 있다");
            LocalProgression.OpenTestAccount(account);
            Check(LocalProgression.State.Modules["quest-probe"] == "test" &&
                  JsonConvert.SerializeObject(LocalProgression.State.Counters) == previous,
                "다시 접속해도 무관한 저장으로 퀘스트를 진행하지 않는다");

            // 합쳐진 전투 카탈로그와 퀘스트 보상은 4장 및 확장 ID에서도 같은 수입을 사용한다.
            foreach (int chapter in new[] { 4, 4096 })
            {
                var income = new ProgressionState
                {
                    OfflineStage = (long)StageParser.MakeStage(eStageType.Main, chapter, 1), OfflineKpm = 3
                };
                decimal expected = 6m * Scripts.Core.StageCatalogRules.MainEnemy(chapter, 1).Gold;
                Check(expected > 60 && QuestEconomy.DynamicGold(income) == expected,
                    chapter + "장 동적 퀘스트 골드는 bootstrap 대신 실제 카탈로그 수입을 사용한다");
                income.OfflineKpm = 0;
                Check(QuestEconomy.DynamicGold(income) == 60,
                    chapter + "장 복원 직후 KPM 표본이 없으면 기존 bootstrap 골드를 유지한다");
            }


            return new Dictionary<string, object>
            {
                { "catalogVersion", catalog.Version }, { "checks", checks }, { "passed", checks.Count },
                { "pureChecks", pureCount }, { "transactionChecks", checks.Count - pureCount }
            };
        }

        // 화면과 저장 경계를 시험하기 위한 서버 응답 샘플이다. 지급 판정은 서버 테스트에서 다룬다.
        internal static Dto.QuestStateDTO Board(long utc, bool unlocked)
        {
            var period = QuestPeriod.At(utc);
            var board = new Dto.QuestStateDTO
            {
                ServerTimeUtc = utc, DailyPeriodKey = period.Day, WeeklyPeriodKey = period.Week,
                DailyResetUtc = period.DayEndUtc, WeeklyResetUtc = period.WeekEndUtc,
                Version = utc.ToString() + (unlocked ? "-open" : "-locked"), Rows = new()
            };
            var catalog = QuestCatalog.Instance;
            foreach (var goal in catalog.Definitions)
            {
                bool locked = goal.IsRepeatable ? !unlocked : catalog.GetPredecessor(goal.QuestId) != 0;
                board.Rows.Add(new Dto.QuestRowDTO
                {
                    QuestId = goal.QuestId, NextQuestId = goal.NextQuestId, Category = (Dto.QuestCategory)goal.Category,
                    PeriodKey = goal.Category == eQuestCategory.Daily ? period.Day :
                        goal.Category == eQuestCategory.Weekly ? period.Week : "permanent",
                    Title = goal.Title, Description = goal.Description, PresentationType = goal.PresentationType.ToString(),
                    ObjectiveType = goal.ObjectiveType.ToString(), RequiredCount = goal.RequiredCount, TargetId = goal.TargetId,
                    State = locked ? Dto.QuestRowState.Locked : Dto.QuestRowState.InProgress,
                    Rewards = catalog.GetRewards(goal.RewardGroupId).Select(x => new Dto.QuestRewardDTO
                    {
                        Kind = Dto.RewardKind.Currency, CurrencyType = (Protocol.Message.Data.eCurrency)(int)x.Currency,
                        Amount = x.Amount, IsDynamicGold = x.IsDynamicGold
                    }).ToList()
                });
            }
            return board;
        }

        private static void PureChecks(QuestCatalog catalog, Action<bool, string> check)
        {
            check(catalog.Definitions.Count == 92 && catalog.Definitions.Count(x => x.Category == eQuestCategory.Guide) == 28 &&
                catalog.Definitions.Count(x => x.Category == eQuestCategory.Daily) == 8 &&
                catalog.Definitions.Count(x => x.Category == eQuestCategory.Weekly) == 7 &&
                catalog.Definitions.Count(x => x.Category == eQuestCategory.Achievement) == 49, "활성 카탈로그 28/8/7/49를 등록한다");
            check(catalog.Get(10026) == null && catalog.Get(10027) == null && catalog.Get(20008) == null &&
                catalog.Get(40104) == null && catalog.RawJson.Contains("DivineEquip"), "폐기·보류 행은 원문에 남고 활성 정의에서 제외된다");
            check(catalog.Get(10025).NextQuestId == 10028 && catalog.GetPredecessor(10028) == 10025 &&
                catalog.GetFamilyRoot(10030) == 10001 && catalog.GetFamilyRoot(40505) == 40501,
                "FamilyId 컬럼 없이 명시 NextQuestId에서 계열과 선행을 얻는다");
            check(catalog.Get(10003).PresentationType == eQuestPresentationType.HighlightButton &&
                (int)eQuestObjectiveType.PlayerLevel == 12 && (int)eQuestObjectiveType.SkillCast == 25,
                "가이드 연출과 기존 목표 enum 번호를 유지한다");
            check(catalog.GetRewards(2001).Single().IsDynamicGold && catalog.GetRewards(2005).Count == 2,
                "동적 0골드 표식과 다중 재화를 typed 보상으로 읽는다");
            check(QuestCatalog.Parse(JObject.Parse(catalog.RawJson).ToString(Formatting.None)).Version == catalog.Version,
                "JSON 공백 변경은 카탈로그 버전을 바꾸지 않는다");

            void Reject(Action<JObject> mutate, string label)
            {
                JObject source = JObject.Parse(catalog.RawJson);
                mutate(source);
                bool rejected = false;
                try { QuestCatalog.Parse(source.ToString()); }
                catch (InvalidDataException) { rejected = true; }
                check(rejected, label);
            }
            Reject(source => ((JArray)source["guide"]).Add(source["guide"][0].DeepClone()), "중복 QuestId를 전체 검증에서 거절한다");
            Reject(source => ((JObject)source["guide"][0]).Remove("targetid"), "필수 Stage Target 누락을 0으로 보정하지 않는다");
            Reject(source => source["guide"][0]["type"] = "23", "숫자 문자열을 목표 enum 이름으로 받지 않는다");
            Reject(source => source["guide"][0]["reward"] = 999999, "없는 보상 그룹을 참조한 정의를 거절한다");
            Reject(source => source["guide"][0]["next"] = 40101, "카테고리를 넘는 후행 체인을 거절한다");
            Reject(source => source["guide"][0]["next"] = 10001, "후행 순환 체인을 거절한다");
            Reject(source => source["guide"][0]["next"] = 10003, "한 목표에 선행 두 개가 생기는 체인을 거절한다");
            Reject(source => source["rewards"][0]["amount1"] = 0, "일반 보상의 실제 0원 지급을 거절한다");
            Reject(source => source["guide"][0]["presentation"] = "Unknown", "알 수 없는 Presentation을 거절한다");
            Reject(source =>
            {
                source["quests"][0]["type"] = "EquipmentObtain";
                source["quests"][0]["targetid"] = 2;
            }, "등급별 입력이 없는 장비 획득 누적 목표를 등록하지 않는다");

            long edge = new DateTimeOffset(2026, 9, 20, 15, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            QuestPeriod before = QuestPeriod.At(edge - 1), after = QuestPeriod.At(edge);
            check(before.Day == "2026-09-20" && before.Week == "2026-09-14" && before.DayEndUtc == edge &&
                before.WeekEndUtc == edge && after.Day == "2026-09-21" && after.Week == "2026-09-21",
                "KST 월요일 0시의 두 기간을 같은 UTC로 판정한다");
            var state = new ProgressionState();
            state.Equipment.Add(new EquipmentSave { Id = "normal", Code = 1, Player = 0 });
            state.Equipment.Add(new EquipmentSave { Id = "epic", Code = 3, Player = 1 });
            var rarityGoal = new QuestDefinition { ObjectiveType = eQuestObjectiveType.EquipmentEquip,
                ProgressMode = eQuestProgressMode.CurrentState, TargetId = 2 };
            check(QuestProgressEvaluator.Evaluate(rarityGoal, state, catalog, code => code, MageSkillRules.IsAvailable) == 1,
                "장비 레어도 목표는 해당 등급 이상을 외부 메타데이터로 판정한다");
            string initial = JsonConvert.SerializeObject(state);
            QuestProgressEvaluator.Evaluate(catalog.Get(10011), state, catalog, _ => 1, MageSkillRules.IsAvailable);
            check(JsonConvert.SerializeObject(state) == initial, "순수 목표 조회는 전달한 상태를 변경하지 않는다");

            var mage = new ProgressionState { MageSlots = new[] { 0, -1, 10, -1, -1 } };
            mage.MageSkills[0] = new MageSave();
            mage.MageSkills[10] = new MageSave { Enhance = 5, Awaken = 10, BloomEnabled = true };
            long SkillProgress(eQuestObjectiveType type) => QuestProgressEvaluator.Evaluate(
                new QuestDefinition { ObjectiveType = type, ProgressMode = eQuestProgressMode.CurrentState },
                mage, catalog, null, id => id == 0);
            check(SkillProgress(eQuestObjectiveType.SkillObtain) == 2 && SkillProgress(eQuestObjectiveType.SkillEnhance) == 5 &&
                SkillProgress(eQuestObjectiveType.SkillAwaken) == 10 && SkillProgress(eQuestObjectiveType.SkillEquip) == 1 &&
                mage.MageSlots[2] == 10, "미등록 스킬의 획득·성장은 인정하고 장착은 유효한 스킬만 센다");

            // 기존 보유 장비 이관은 수량을 모두 보존하되 새 획득·일일·주간 이벤트로 세지 않는다.
            var restored = new ProgressionState { QuestDay = "2026-09-20", QuestWeek = "2026-09-14" };
            QuestEconomy.Count(restored, eQuestObjectiveType.EquipmentObtain, 0, 7);
            string previousCounters = JsonConvert.SerializeObject(restored.Counters);
            EquipmentManager.ImportLegacy(restored, 1, 2, 65535);
            check(restored.Equipment.Count == EquipmentManager.Capacity && restored.PendingEquipment.Count == 0 &&
                restored.LegacyEquipment.Single().Count + restored.Equipment.Count == 65535 &&
                JsonConvert.SerializeObject(restored.Counters) == previousCounters,
                "장비 65535개 복원은 소유 수량과 기존 집계를 보존하고 오늘의 획득을 늘리지 않는다");
            check(EquipmentManager.Grant(restored, new EquipmentSave { Id = "post-import-drop", Code = 1 }, true) &&
                restored.PendingEquipment.Single().Id == "post-import-drop" &&
                JsonConvert.SerializeObject(restored.Counters) == previousCounters,
                "로컬 지급 샘플을 보관해도 서버 장비 획득 수를 다시 집계하지 않는다");

            var corrupt = new ProgressionState { QuestSchemaVersion = QuestEconomy.SchemaVersion, CompletedQuests = null };
            bool migratedCorrupt = QuestEconomy.Migrate(corrupt);
            bool rejectedCorrupt = false;
            try { LocalProgression.Validate(corrupt); }
            catch (InvalidDataException) { rejectedCorrupt = true; }
            check(!migratedCorrupt && corrupt.CompletedQuests == null && rejectedCorrupt,
                "최신 저장의 null 달성 이력은 이관이 빈집합으로 고치지 않고 저장 검증에서 거절한다");
            bool rejectedFuture = false;
            try { QuestEconomy.Migrate(new ProgressionState { QuestSchemaVersion = QuestEconomy.SchemaVersion + 1 }); }
            catch (InvalidDataException) { rejectedFuture = true; }
            check(rejectedFuture, "지원하지 않는 미래 퀘스트 스키마는 현재 버전으로 낮추지 않고 거절한다");
        }
    }
}
#endif
