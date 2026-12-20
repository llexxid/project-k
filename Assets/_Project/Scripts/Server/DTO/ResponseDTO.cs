using Protocol.Message.Data;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Protocol.Message.Dto
{

// 서버 AuthenticationFunction/Common/Dto/ResponseDTO.cs의 사본(2026-10-31: CurrentStage·StageProgress·Stage → StageState, 2026-11-01: 광고 보상·AdRewards).
// 기존 서버 호환을 명시한 필드 외에는 Required.Always이고, 서버가 nullable(T?)로 선언한 필드만 Required.AllowNull이다
// (키는 있어야 하고 값은 null일 수 있다. 서버 System.Text.Json은 null도 출력한다).

// 정상 가입·로그인 완료 시 게임 진입에 필요한 데이터. OnGetUserState도 같은 스냅샷을 돌려준다.
public class UserInitResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public string SessionID { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public int Level { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long Exp { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long KillScore { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long EnchantHPCount { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long EnchantATKCount { get; set; }
    [JsonProperty(Required = Required.Always)]
    public List<CharacterDataQuery> CharacterDatas { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<CharacterEquipmentQuery> CharacterEquipmentDatas { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<SkillCode> SkillTreeDatas { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<ItemCode> Inventory { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<JobTreeQuery> JobTrees { get; set; } = null!;
    // 상세 상태. 위 레거시 목록(Inventory, SkillTreeDatas, CharacterEquipmentDatas)은 이 상태의 투영이다.
    [JsonProperty(Required = Required.Always)]
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public MageTowerStateDTO MageTowerState { get; set; } = null!;
    // 새 API 배포 전에는 누락된다. null을 0레벨/미진행 상태로 바꾸지 않는다.
    public RubyGrowthStateDTO RubyGrowthState { get; set; }
    // 누락된 구서버에는 기존 Hunt/Clear 경로를 유지한다. 지원 여부는 현재 로그인 응답으로만 판단한다.
    public MainBattleStateDTO MainBattle { get; set; }
    public EconomyBatchStateDTO EconomyBatchState { get; set; }
    public EconomyDungeonBattleDTO EconomyDungeonBattle { get; set; }
    public List<TutorialProgressDTO> Tutorials { get; set; }
    [JsonProperty(Required = Required.Always)]
    public List<CharacterDataQuery> CharacterJobs { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public GachaStateDTO GachaState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public QuestStateDTO Quests { get; set; } = null!;
    // 현재·주기 최고 도달·영구 최고 클리어 스테이지. 서버 UserCurrentStage 키 값과 같다.
    [JsonProperty(Required = Required.Always)]
    public UserStageQuery StageState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public DungeonStateDTO DungeonState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public ReincarnationStateDTO Reincarnation { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public AttendanceStateDTO Attendance { get; set; } = null!;
    // 오늘(KST) 받은 상점 광고 상품(2026-11-01). 광고 보상 이전 서버에는 없으므로 필수로 두지 않는다.
    public AdRewardStateDTO AdRewards { get; set; } = new AdRewardStateDTO();
    // 마지막 오프라인 보상 정산 시각(UTC 초). 0이면 아직 기준 시각이 없다.
    [JsonProperty(Required = Required.Always)]
    public long OfflineLastClaimUtc { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long ServerTimeUtc { get; set; }
}
// 전체 상태 재조회. 새 세션을 발급하지 않으며 SessionID는 요청값을 그대로 돌려준다.
public sealed class OnGetUserStateResponseDTO : UserInitResponseDTO { }
public sealed class OnHuntResponseDTO : ApiResponseDTO
{
    public MainBattleStateDTO MainBattle { get; set; }
    // 구버전은 전체 인벤토리를 보내며, 장비가 바뀌지 않는 v2 사냥에서는 생략한다.
    [JsonProperty(Required = Required.Always)]
    public List<GachaRewardDTO> Drops { get; set; } = null!;
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    // 보상 적용 후의 절대값을 전달한다.
    [JsonProperty(Required = Required.Always)]
    public int Level { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long Exp { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long KillScore { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long Gold { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long AncientCoin { get; set; }
}
public sealed class OnStageClearResponseDTO : ApiResponseDTO
{
    public MainBattleStateDTO MainBattle { get; set; }
    [JsonProperty(Required = Required.Always)]
    public bool IsFirstClear { get; set; }
    [JsonProperty(Required = Required.Always)]
    public List<QuestRewardDTO> GrantedRewards { get; set; } = null!;
    // 클리어 반영 뒤 전투 위치. Repeat이면 CurrentStage는 클리어한 스테이지다.
    [JsonProperty(Required = Required.Always)]
    public UserStageQuery StageState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public MageTowerStateDTO MageTowerState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
}
public sealed class OnChangeMainStageResponseDTO : ApiResponseDTO
{
    public MainBattleStateDTO MainBattle { get; set; }
    [JsonProperty(Required = Required.Always)]
    public UserStageQuery StageState { get; set; } = null!;
}
public sealed class OnCompleteMainWaveResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public string RequestId { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public string CompletedRunId { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public bool Replayed { get; set; }
    [JsonProperty(Required = Required.Always)]
    public bool IsFirstClear { get; set; }
    [JsonProperty(Required = Required.Always)]
    public List<QuestRewardDTO> GrantedRewards { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public int Level { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long Exp { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long KillScore { get; set; }
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public MageTowerStateDTO MageTowerState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public UserStageQuery StageState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public MainBattleStateDTO MainBattle { get; set; } = null!;
}
public sealed class OnSaveTutorialProgressResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public TutorialProgressDTO Progress { get; set; } = null!;
}
public abstract class RubyActionResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public string RequestId { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public bool AlreadyApplied { get; set; }
    [JsonProperty(Required = Required.Always)]
    public RubyGrowthStateDTO RubyGrowthState { get; set; } = null!;
}
public sealed class OnEnchantRubyResponseDTO : RubyActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public long SpentRuby { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentRuby { get; set; }
}
public sealed class OnResetRubyEnhancementResponseDTO : RubyActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public long RefundedRuby { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentRuby { get; set; }
}
public sealed class OnGachaEquipmentClassFragmentResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public List<GachaRewardDTO> Rewards { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public GachaStateDTO GachaState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<ItemCode> GachaList { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public int ClassFragmentCnt { get; set; }
}
public sealed class OnGachaSkillArcaneKnowledgeResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public List<GachaRewardDTO> Rewards { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public MageTowerStateDTO MageTowerState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<SkillCode> GachaList { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public int ArcaneKnowledgeCnt { get; set; }
}
public sealed class OnEnchantResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public int AppliedCount { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long SpentGold { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentLevel { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentGold { get; set; }
}

// 장비 변경 응답의 공통 베이스. 변경 후 전체 장비 상태를 담는다.
public abstract class EquipmentActionResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
}
public sealed class OnEnchantEquipmentResponseDTO : EquipmentActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public long SpentEquipmentStone { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentEquipmentStone { get; set; }
    // 강화 후 코드.
    [JsonProperty(Required = Required.Always)]
    public ItemCode ItemCode { get; set; }
}
public sealed class OnGetEquipmentInventoryResponseDTO : EquipmentActionResponseDTO { }
public sealed class OnEquipEquipmentResponseDTO : EquipmentActionResponseDTO { }
public sealed class OnUnequipEquipmentResponseDTO : EquipmentActionResponseDTO { }
public sealed class OnSetEquipmentLockResponseDTO : EquipmentActionResponseDTO { }
public sealed class OnDismantleEquipmentResponseDTO : EquipmentActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public long GrantedEquipmentStone { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentEquipmentStone { get; set; }
}
public sealed class OnSetAutoDismantleResponseDTO : EquipmentActionResponseDTO { }
public sealed class OnClaimPendingEquipmentResponseDTO : EquipmentActionResponseDTO { }
public sealed class OnClaimReserveEquipmentResponseDTO : EquipmentActionResponseDTO { }

// 마탑 변경 응답의 공통 베이스. 변경 후 전체 마탑 상태를 담는다.
public abstract class MageActionResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public MageTowerStateDTO MageTowerState { get; set; } = null!;
}
public sealed class OnEnchantSkillResponseDTO : MageActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public long SpentArcaneKnowledge { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentArcaneKnowledge { get; set; }
    // 조각이 65,535개를 넘어 압축 코드로 표현할 수 없으면 서버가 null을 보낸다. 상태 기준은 MageTowerState다.
    [JsonProperty(Required = Required.AllowNull)]
    public SkillCode? SkillCode { get; set; }
}
public sealed class OnAwakeningSkillResponseDTO : MageActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public int SpentFragments { get; set; }
    // 조각이 65,535개를 넘어 압축 코드로 표현할 수 없으면 서버가 null을 보낸다. 상태 기준은 MageTowerState다.
    [JsonProperty(Required = Required.AllowNull)]
    public SkillCode? SkillCode { get; set; }
}
public sealed class OnSetSkillLoadoutResponseDTO : MageActionResponseDTO { }
public sealed class OnSetSkillBloomResponseDTO : MageActionResponseDTO { }
public sealed class OnResetSkillEnhancementResponseDTO : MageActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public long RefundedArcaneKnowledge { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentArcaneKnowledge { get; set; }
}

// 직업 변경 응답의 공통 베이스.
// 캐릭터 스탯과 장비 상태는 클라이언트가 자기 데이터로 갱신한다. 새 직업이 못 쓰는 장비는 먼저 해제해야 한다.
public abstract class JobActionResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public int Index { get; set; }
    [JsonProperty(Required = Required.Always)]
    public ulong JobCode { get; set; }
    [JsonProperty(Required = Required.Always)]
    public List<JobTreeQuery> JobTrees { get; set; } = null!;
}
public sealed class OnGetJobResponseDTO : JobActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public bool IsNewUnlock { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long SpentClassFragment { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long CurrentClassFragment { get; set; }
    public long? SpentExperienceBook { get; set; }
    public long? SpentAncientCoin { get; set; }
    public long? CurrentAncientCoin { get; set; }
    public long? CurrentExperienceBook { get; set; }
}
public sealed class OnChangeJobResponseDTO : JobActionResponseDTO { }
public sealed class OnSetJobTreeResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public List<JobTreeQuery> JobTrees { get; set; } = null!;
}
public sealed class OnDeleteAccountResponseDTO : ApiResponseDTO
{
    // PlayFab이 계정 삭제를 접수하면 true. 실패는 ErrorResponseDTO로 전달한다.
    [JsonProperty(Required = Required.Always)]
    public bool IsSuccess { get; set; }
}

// 던전
public abstract class DungeonActionResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public DungeonStateDTO DungeonState { get; set; } = null!;
}
// 입장 결과만 받는다. 티켓·클리어 단계는 완료·포기 응답이나 OnGetUserState의 DungeonState로 확인한다.
public sealed class OnEnterDungeonResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public long DungeonId { get; set; }
    // 이 전투의 사냥(OnHuntReward.BattleId)·완료·포기 요청에 그대로 넣는다.
    [JsonProperty(Required = Required.Always)]
    public string BattleId { get; set; } = null!;
}
public sealed class OnCompleteDungeonResponseDTO : DungeonActionResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public bool IsFirstClear { get; set; }
    [JsonProperty(Required = Required.Always)]
    public List<QuestRewardDTO> GrantedRewards { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<QuestRewardDTO> TotalRunRewards { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public MageTowerStateDTO MageTowerState { get; set; } = null!;
}
public sealed class OnExitDungeonResponseDTO : DungeonActionResponseDTO { }

// 퀘스트·업적
public abstract class QuestActionResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public QuestStateDTO Quests { get; set; } = null!;
}
public sealed class OnGetQuestStateResponseDTO : QuestActionResponseDTO { }
public sealed class OnClearQuestResponseDTO : QuestActionResponseDTO { }
public sealed class OnClearAchievementResponseDTO : QuestActionResponseDTO { }
public sealed class OnClaimQuestRewardResponseDTO : QuestActionResponseDTO
{
    public int? ClaimedCount { get; set; }
    public eErrorCode? BulkErrorCode { get; set; }
    [JsonProperty(Required = Required.Always)]
    public List<QuestRewardDTO> GrantedRewards { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public MageTowerStateDTO MageTowerState { get; set; } = null!;
}

// 환생·오프라인·루비
public sealed class OnRealmActionResponseDTO : ApiResponseDTO
{
    public List<CharacterDataQuery> Characters { get; set; }
    public EquipmentInventoryDTO Equipment { get; set; }
    public MageTowerStateDTO MageTowerState { get; set; }
    [JsonProperty(Required = Required.Always)] public string RequestId { get; set; }
    [JsonProperty(Required = Required.Always)] public ReincarnationStateDTO Reincarnation { get; set; }
    [JsonProperty(Required = Required.Always)] public CurrencyQueryDTO Currency { get; set; }
    public EconomyBatchStateDTO EconomyBatchState { get; set; }
}
public sealed class OnReincarnationResponseDTO : ApiResponseDTO
{
    public List<CharacterDataQuery> Characters { get; set; }
    public EquipmentInventoryDTO Equipment { get; set; }
    public MageTowerStateDTO MageTowerState { get; set; }
    public RubyGrowthStateDTO RubyGrowthState { get; set; }
    public string RequestId { get; set; }
    public int Level { get; set; }
    public long Exp { get; set; }
    public EconomyBatchStateDTO EconomyBatchState { get; set; }
    public MainBattleStateDTO MainBattle { get; set; }
    [JsonProperty(Required = Required.Always)]
    public int GainedLevel { get; set; }
    [JsonProperty(Required = Required.Always)]
    public ReincarnationStateDTO Reincarnation { get; set; } = null!;
    // 환생 뒤 스테이지 상태. CurrentStage·HighestStage는 1-1이고 MainClear는 유지된다.
    [JsonProperty(Required = Required.Always)]
    public UserStageQuery StageState { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public long EnchantHPCount { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long EnchantATKCount { get; set; }
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
}
public sealed class OnClaimOfflineRewardResponseDTO : ApiResponseDTO
{
    public long Ruby { get; set; }
    // 기준 시각부터 지난 실제 시간과 보상에 적용한 시간(최대 8시간). 5분 미만이면 0 보상이다.
    [JsonProperty(Required = Required.Always)]
    public long ElapsedSeconds { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long AppliedSeconds { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long KillCount { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long GainedGold { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long GainedExp { get; set; }
    [JsonProperty(Required = Required.Always)]
    public int Level { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long Exp { get; set; }
    // 정산 뒤 재화 전체. 클라이언트는 GainedGold를 더하지 않고 이 값을 덮어쓴다.
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
}
public sealed class OnClaimGuideRewardResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public string GuideId { get; set; } = null!;
    // 이미 지급한 단계면 true이고 GrantedAncientCoin은 0이다.
    [JsonProperty(Required = Required.Always)]
    public bool AlreadyClaimed { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long GrantedAncientCoin { get; set; }
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
}
// 광고 보상(2026-11-01, 상점 일일 광고·오프라인 2배를 AdType으로 분기). 두 종류가 같은 모양이다.
// 이미 받았으면 AlreadyClaimed이고 GrantedCurrencies는 비어 있으며 GrantedExp는 0이다.
public sealed class OnClaimAdRewardResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public eAdType AdType { get; set; }
    // 요청한 상점 상품 id. OfflineBonus면 null이다.
    [JsonProperty(Required = Required.AllowNull)]
    public string OfferId { get; set; }
    [JsonProperty(Required = Required.Always)]
    public bool AlreadyClaimed { get; set; }
    // 이번 지급 재화(상점: 뽑기권, 오프라인: 골드). 결과 표시에만 쓰고 잔액은 Currency로 덮어쓴다.
    [JsonProperty(Required = Required.Always)]
    public List<CurrencyAmountDTO> GrantedCurrencies { get; set; } = null!;
    // 이번 지급 경험치(오프라인 2배만).
    [JsonProperty(Required = Required.Always)]
    public long GrantedExp { get; set; }
    // 지급 후 레벨·경험치·재화 전체. 클라이언트는 더하지 않고 이 값을 덮어쓴다.
    [JsonProperty(Required = Required.Always)]
    public int Level { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long Exp { get; set; }
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    // 오늘(KST) 받은 상점 광고 상품. 오프라인 2배 응답에도 온다.
    [JsonProperty(Required = Required.Always)]
    public AdRewardStateDTO AdRewards { get; set; } = null!;
    // 상점 광고를 다시 받을 수 있는 시각(다음 KST 0시, UTC 초).
    [JsonProperty(Required = Required.Always)]
    public long NextResetUtc { get; set; }
}
public sealed class OnAddRubyResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public long GrantedRuby { get; set; }
    [JsonProperty(Required = Required.Always)]
    public bool IsFirstClear { get; set; }
    [JsonProperty(Required = Required.Always)]
    public DungeonStateDTO DungeonState { get; set; } = null!;
}

// 우편·출석
public sealed class OnGetMailListResponseDTO : ApiResponseDTO
{
    // 구버전에서는 아직 우편을 받은 적이 없으면 null이다.
    [JsonProperty(Required = Required.AllowNull)]
    public string MailboxId { get; set; }
    [JsonProperty(Required = Required.Always)]
    public int StartIndex { get; set; }
    // 만료 우편을 제외한 전체 개수. Mails는 StartIndex부터 요청한 개수까지만 담는다(0이 최신).
    [JsonProperty(Required = Required.Always)]
    public int TotalCount { get; set; }
    [JsonProperty(Required = Required.Always)]
    public List<MailDTO> Mails { get; set; } = null!;
    public long? LatestRegularMailId { get; set; }
    public long? LatestOverflowMailId { get; set; }
    public string RegularMailboxId { get; set; }
    [JsonProperty(Required = Required.Always)]
    public long ServerTimeUtc { get; set; }
}
public sealed class OnClaimMailRewardResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public string MailboxId { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<long> ClaimedMailIds { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public List<GachaRewardDTO> Rewards { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public int RemainingCount { get; set; }
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    [JsonProperty(Required = Required.Always)]
    public EquipmentInventoryDTO Equipment { get; set; } = null!;
}
public sealed class OnCheckAttendanceResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public AttendanceStateDTO Attendance { get; set; } = null!;
    // 이번 출석으로 연 칸 번호(1~28).
    [JsonProperty(Required = Required.Always)]
    public int CycleDay { get; set; }
    // 다음 출석이 가능한 시각(다음 KST 0시).
    [JsonProperty(Required = Required.Always)]
    public long NextResetUtc { get; set; }
    // 출석은 보상을 지급하지 않으므로 항상 빈 목록이다(출석판 이전 서버 호환용 필드).
    [JsonProperty(Required = Required.Always)]
    public List<GachaRewardDTO> Rewards { get; set; } = null!;
    // 출석판이 초기화되는 시각(다음 달 1일 0시 KST). 출석판 이전 서버에는 없다.
    public long BoardResetUtc { get; set; }
    // 이번 출석에서 지난 달 미수령 칸 보상을 보낸 우편 ID. 출석판 이전 서버에는 없다.
    public List<long> CarryoverMailIds { get; set; } = new List<long>();
}
public sealed class OnClaimAttendanceRewardResponseDTO : ApiResponseDTO
{
    [JsonProperty(Required = Required.Always)]
    public AttendanceStateDTO Attendance { get; set; } = null!;
    // 이번에 받은 칸 번호(오름차순).
    [JsonProperty(Required = Required.Always)]
    public List<int> Days { get; set; } = null!;
    // 지급 결과(획득 연출용). 장비는 Disposition으로 보관 위치를 알린다.
    [JsonProperty(Required = Required.Always)]
    public List<GachaRewardDTO> Rewards { get; set; } = null!;
    // 지급 후 재화 잔액 전체.
    [JsonProperty(Required = Required.Always)]
    public CurrencyQueryDTO Currency { get; set; } = null!;
    // 이번 지급으로 바뀐 장비 묶음의 지급 후 상태. 재화만 받았으면 세 목록이 비어 있다.
    [JsonProperty(Required = Required.Always)]
    public EquipmentChangesDTO EquipmentChanges { get; set; } = null!;
}

}
