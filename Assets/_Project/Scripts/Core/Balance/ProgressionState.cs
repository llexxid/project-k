using System;
using System.Collections.Generic;

namespace KingdomIdle.Balance
{
    [Serializable]
    public sealed class ProgressionState
    {
        public int Schema = 1;
        public string BalanceVersion = BalanceMath.Version;
        public string Authority = "local-client";
        public long Revision;
        public long ServerEconomyRevision = -1;
        public EconomyLocalState Economy = new();
        public Dictionary<eCurrency, long> Wallet = new();
        // Keep the serialized name for old saves. The live Level/Exp pair belongs to this army cycle.
        public int AccountLevel = 1;
        [Newtonsoft.Json.JsonIgnore] public int ArmyLevel => AccountLevel;
        public Protocol.Message.Dto.RealmStateDTO Realm;
        public RealmIntent PendingRealm;
        public long Experience, Kills;
        public int AttackLevel, HealthLevel, RubyGoldLevel, RubyExpLevel;
        public long RubyGoldSpent, RubyExpSpent, GoldRemainder, ExpRemainder;
        public int BestRubyGoldLevel, BestRubyExpLevel;
        public string RubyResetDay;
        public int PendingRubyReset;
        public long RubyNextRequestSequence;
        public string PendingRubyRequestId;
        public bool PendingRubyRequestIsReset, PendingRubyRequestExperience;
        public int PendingRubyExpectedLevel;
        public long? PendingRubyExpectedCycle;
        public int ReincarnationLevel, ReincarnationCount, CycleBossStage, ReincarnationsToday;
        public long LastReincarnationUtc, CycleStartedUtc, LastReincarnationHighestStage;
        public string ReincarnationDay;
        public long MainStage = 0x200010001, HighestMainClear;
        public long CycleFrontierStage;
        public HashSet<long> MainClears = new();
        public HashSet<string> Claims = new();
        public KingdomIdle.CheckIn.CheckInState CheckIn = new();
        public List<KingdomIdle.Mailbox.MailMessage> Mail = new();
        public long RewardsRevision;
        public Dictionary<int, string> Jobs = new();
        public Dictionary<int, HashSet<string>> UnlockedJobs = new();
        public List<EquipmentSave> Equipment = new();
        public List<EquipmentSave> PendingEquipment = new();
        public List<LegacyEquipmentStack> LegacyEquipment = new();
        public int EquipmentSchemaVersion;
        public int AutoDismantleMask;
        public bool AutoLockFirstEnhancement = true;
        public int EquipmentRarityFilter = -1;
        public bool EquipmentUsableOnly;
        public int EquipmentSort;
        public bool EquipmentSortAscending;
        public int LastAutoDismantleMask = 1;
        public EquipmentRecommendationCriterion EquipmentRecommendation;
        public Dictionary<int, MageSave> MageSkills = new();
        public int[] MageSlots = { -1, -1, -1, -1, -1 };
        public int EquipmentPity;
        public long NextEquipmentDrawSequence = 1, PendingEquipmentDrawSequence;
        public string PendingEquipmentDrawId;
        public int PendingEquipmentDrawCount;
        public bool PendingReincarnation;
        public string ReincarnatedBattle;
        public Dictionary<string, long> Counters = new();
        public Dictionary<string, QuestPending> PendingQuests = new();
        public int BestStatTotal, BestMageTotal, BestEquipmentTotal;
        public string QuestDay, QuestWeek;
        //퀘스트 하위 스키마. 0은 기존 저장이며 로드 중 1로 이관
        public int QuestSchemaVersion;
        //조건이 내려가도 유지하는 활성 가이드 및 전체 업적의 달성 ID
        public HashSet<long> CompletedQuests = new();
        //기기 시각 역행으로 기간이 되돌아가지 않게 하는 마지막 승인 시각
        public long QuestLastObservedUtc;
        public int GoldDungeonClear, RubyDungeonClear, GoldTickets = 2, RubyTickets = 2;
        public string TicketDay;
        public string ActiveDungeon;
        public long ServerDungeonId, DungeonTicketResetUtc;
        public string ActiveBattleId;
        public int LastKillSequence;
        public string LastClearedBattle;
        public MainBattleSave MainBattle;
        public MainWaveCompletionSave PendingMainCompletion;
        public long LastDungeonGold, LastDungeonRuby;
        public long LastActiveUtc, OfflineStage;
        public decimal OfflineKpm;
        public int OfflineRubyGold, OfflineRubyExp;
        public Dictionary<string, string> Modules = new();

        // Copy scalars with MemberwiseClone, and every mutable collection/item explicitly.
        // Transactions no longer serialize and parse the complete account just to make a draft.
        public ProgressionState DeepClone()
        {
            var copy = (ProgressionState)MemberwiseClone();
            copy.Realm = Realm?.Copy();
            copy.PendingRealm = PendingRealm?.Copy();
            copy.Economy = Economy?.Copy() ?? new EconomyLocalState();
            copy.Wallet = new(Wallet); copy.MainClears = new(MainClears); copy.Claims = new(Claims);
            copy.CheckIn = CheckIn.Copy();
            copy.Mail = new(Mail.Count);
            foreach (var mail in Mail) copy.Mail.Add(mail.Copy());
            copy.CompletedQuests = new(CompletedQuests);
            copy.Jobs = new(Jobs); copy.UnlockedJobs = new();
            foreach (var pair in UnlockedJobs) copy.UnlockedJobs.Add(pair.Key, new(pair.Value));
            copy.Equipment = new(Equipment.Count); copy.PendingEquipment = new(PendingEquipment.Count);
            foreach (var item in Equipment) copy.Equipment.Add(item.Copy());
            foreach (var item in PendingEquipment) copy.PendingEquipment.Add(item.Copy());
            copy.LegacyEquipment = new(LegacyEquipment.Count);
            foreach (var item in LegacyEquipment) copy.LegacyEquipment.Add(item.Copy());
            copy.MageSkills = new();
            foreach (var pair in MageSkills) copy.MageSkills.Add(pair.Key, pair.Value.Copy());
            copy.MageSlots = (int[])MageSlots.Clone(); copy.Counters = new(Counters);
            copy.PendingQuests = new();
            foreach (var pair in PendingQuests) copy.PendingQuests.Add(pair.Key, pair.Value.Copy());
            copy.Modules = new(Modules);
            copy.MainBattle = MainBattle?.Copy();
            copy.PendingMainCompletion = PendingMainCompletion?.Copy();
            return copy;
        }
    }
    [Serializable]
    public sealed class QuestPending
    {
        // 기존 세 필드는 이전 버전 JSON과 고정 골드 보상 복원을 위해 유지한다.
        public long Id, ExpiresUtc;
        public decimal Gold;
        /// <summary>이전 저장의 달성 시점 골드를 보존하는지 나타낸다.</summary>
        public bool HasFixedGold;
        /// <summary>달성 당시 카탈로그 버전과 표시 정보. 정의가 비활성화되어도 수령할 수 있다.</summary>
        public string DefinitionVersion, Title, Description;
        public eQuestCategory Category;
        public eQuestObjectiveType ObjectiveType;
        public eQuestPresentationType PresentationType;
        public long TargetId;
        public int RequiredCount;
        /// <summary>고정 재화 또는 수령 시 계산할 골드 규칙의 복사본이다.</summary>
        public List<QuestRewardSave> Rewards = new();

        /// <summary>지급 명세도 복사하여 실패한 거래가 원본 보류 보상을 변경하지 않게 한다.</summary>
        public QuestPending Copy()
        {
            var copy = (QuestPending)MemberwiseClone();
            copy.Rewards = new(Rewards.Count);
            foreach (var reward in Rewards) copy.Rewards.Add(reward.Copy());
            return copy;
        }
    }
    /// <summary>카탈로그 수정과 독립적으로 보존하는 미수령 지급 명세다.</summary>
    [Serializable]
    public sealed class QuestRewardSave
    {
        public eCurrency Currency;
        public long Amount;
        public bool IsDynamicGold;
        public QuestRewardSave Copy() => (QuestRewardSave)MemberwiseClone();
    }
    [Serializable]
    public sealed class EquipmentSave
    {
        public string Id;
        public long? ServerInstanceId;
        public int Code, Level;
        public int? Player;
        public bool Locked;
        public long ExpiresUtc;
        public long EnhancementStonesSpent;
        public EquipmentSave Copy() => (EquipmentSave)MemberwiseClone();
    }
    [Serializable]
    public sealed class LegacyEquipmentStack
    {
        public int Code, Level, Count;
        /// <summary>서버 예비 묶음이 잠겨 있으면 일괄 분해 대상에서 제외한다.</summary>
        public bool Locked;
        public LegacyEquipmentStack Copy() => (LegacyEquipmentStack)MemberwiseClone();
    }
    [Serializable]
    public sealed class MageSave
    {
        public int Enhance, Awaken, Fragments;
        public long Spent;
        // Absent in old snapshots: false. Kept outside the legacy packed skill code.
        public bool BloomEnabled;
        public MageSave Copy() => (MageSave)MemberwiseClone();
    }
}
