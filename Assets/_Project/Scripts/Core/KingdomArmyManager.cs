using System;
using System.Collections.Generic;
using UnityEngine;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using PlayFab;
using Protocol.Message.Dto;
using Scripts.Core;
using Scripts.Core.Manager;

namespace KingdomIdle.KingdomArmy
{
    /// <summary>
    /// 병사별 최초 해금은 서버가 경험의 서를 먼저 쓰고, 없으면 고대주화를 사용한다.
    /// 이전 계약의 전직 파편과 이미 해금한 직업의 무료 전환은 기존 경로를 유지한다.
    /// 메인 보스 전투 중에도 전직할 수 있다.
    /// </summary>
    public class KingdomArmyManager : MonoBehaviour
    {
        public static KingdomArmyManager Instance { get; private set; }

        [SerializeField] private EquipmentDatabase equipmentDatabase;
        [SerializeField] private int defaultFragmentCost = 40;

        /// <summary>2차 전직 → 1차 전직 선행 조건 매핑</summary>
        private static readonly Dictionary<string, string> _eliteToBase = new()
        {
            { "Elite_Knight", "Knight" },
            { "Elite_Archer", "Archer" },
            { "Elite_Mage",   "Mage"   },
        };

#if UNITY_EDITOR || (REALM_DEVICE_QA && DEVELOPMENT_BUILD)
        private JobDatabase _reviewDatabase;
        internal void SetReviewDatabase(JobDatabase database) => _reviewDatabase = database;
        public JobDatabase JobDB => _reviewDatabase != null ? _reviewDatabase : RemoteSkillContent.Jobs;
#else
        public JobDatabase JobDB => RemoteSkillContent.Jobs;
#endif
        public EquipmentDatabase EquipDB => equipmentDatabase;

        /// <summary>파편 수량 / 전직 상태 변경 시 발생. UI 갱신에 사용.</summary>
        public event Action OnStateChanged;

        public enum JobChangeResult { Pending, Busy, NotAvailable, SameJob, Guard, NetworkNotReady, UnequipFailed }
        /// <summary>완료 이벤트 인자. Function은 보낸 서버 함수("OnGetJob"/"OnChangeJob"), LogLine은 하네스가 읽는 [Job] 로그다.</summary>
        public sealed class JobChangeInfo
        {
            public int Slot;
            public string JobName;
            public string Function;
            public bool Ok;
            public bool IsNewUnlock;
            public long SpentClassFragment, SpentAncientCoin, SpentExperienceBook;
            public int ErrorCode;
            public string Failure;
            public string LogLine;
        }
        public event Action<JobChangeInfo> OnJobChangeCompleted;
        /// <summary>마지막 서버 거절 또는 적용 실패. Business 오류면 CustomData에 서버 ErrorResponseDTO가 들어 있다.</summary>
        public PlayFabError LastFailure { get; private set; }
        private bool _isChangingJob;
        private NetworkManager _jobNetwork;
        private long _jobAccountGeneration, _jobNetworkGeneration;
        private int _jobRequestGeneration;
        private bool CurrentJobAccount => this != null && _jobNetwork != null && _jobNetwork == NetworkManager.Instance &&
            _jobAccountGeneration == LocalProgression.AccountGeneration && _jobNetworkGeneration == _jobNetwork.AccountGeneration;
        public bool IsChangingJob => _isChangingJob && CurrentJobAccount;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ── 파편 (통합) ──

        /// <summary>
        /// 호환성 유지용. 예전 per-job 구조가 남아있는 호출부를 위해 남겨둔다.
        /// 통합 파편 체제에서는 모든 jobName 에 대해 동일한 전체 파편 수량을 반환.
        /// </summary>
        public static string GetBaseFragmentName(string jobName) => jobName;

        /// <summary>2차 전직의 선행 조건 직업 이름. 선행 조건이 없으면 null.</summary>
        public static string GetPrerequisiteJob(string jobName) =>
            _eliteToBase.TryGetValue(jobName, out string baseName) ? baseName : null;

        /// <summary>해당 플레이어가 특정 전직을 완료했는지(플레이어 상태의 UnlockedJobs = 서버 JobTrees).</summary>
        public bool HasCompletedPromotion(Player player, string jobName)
        {
            if (player == null) return false;
            var changeJob = player.GetComponent<ChangeJob>();
            if (changeJob == null || JobDB == null) return false;

            int idx = JobDB.jobs.FindIndex(j => j.jobName == jobName);
            if (idx < 0) return false;
            return changeJob.IsJobUnlocked(idx);
        }

        /// <summary>보류 중인 퀘스트 지급을 포함한 화면용 전직 파편 수량.</summary>
        public int GetFragments() => (int)Math.Clamp(EconomyBatchProgression.GetDisplayBalance(eCurrency.ClassFragment), 0, int.MaxValue);

        /// <summary>
        /// [호환성] jobName 매개변수를 무시하고 통합 파편 수량을 반환한다.
        /// 과거 per-job 호출부를 깨지 않기 위해 남겨둔 오버로드.
        /// </summary>
        public int GetFragments(string jobName) => GetFragments();

        /// <summary>[QA 전용] 통합 전직 파편을 로컬 지갑에 더한다. 서버 잔액이 아니므로 다음 서버 응답에서 서버 값으로 덮인다.</summary>
        public void AddFragments(int amount)
        {
            if (amount == 0 || RealmProgression.Modern) return;
            EconomyBridge.Add(eCurrency.ClassFragment, amount);
            OnStateChanged?.Invoke();
        }

        /// <summary>
        /// [호환성] jobName 을 무시하고 통합 파편을 지급한다.
        /// 기존 per-job 호출부 호환용.
        /// </summary>
        public void AddFragments(string jobName, int amount) => AddFragments(amount);

        /// <summary>전직 1 회 비용(파편 수). 모든 전직에 동일 적용.</summary>
        public int GetFragmentCost() => 40;

        public int GetFragmentCost(string jobName) => UnlockCost(jobName);

        private static int UnlockCost(string jobName) => jobName == "Spearman" ? 0 : GetPrerequisiteJob(jobName) != null ? 120 : 40;

        internal static bool TierAvailable(string jobName) => !RealmProgression.Modern || jobName == "Spearman" ||
            RealmProgression.JobTier >= (GetPrerequisiteJob(jobName) == null ? 1 : 2);

        internal static bool NeedsTutorialBook => RealmProgression.Modern && RealmProgression.JobTier > 0 &&
            RealmProgression.Current?.BookGranted == false;

        // Show the projected coin balance, but recheck the confirmed wallet before a weapon is removed.
        internal static (eCurrency Currency, int Cost, long Owned) Payment(string jobName, bool confirmed = false)
        {
            int cost = UnlockCost(jobName);
            if (RealmProgression.Modern && cost > 0 && LocalProgression.Balance(eCurrency.ExperienceBook) > 0)
                return (eCurrency.ExperienceBook, 1, LocalProgression.Balance(eCurrency.ExperienceBook));
            var currency = RealmProgression.Modern ? eCurrency.AncientCoin : eCurrency.ClassFragment;
            return (currency, cost, confirmed ? LocalProgression.Balance(currency) : EconomyBatchProgression.GetDisplayBalance(currency));
        }

        public bool CanChangeJob(string jobName, Player player = null)
        {
            if (!JobData.IsAvailable(jobName) || !TierAvailable(jobName) || !ChangeJob.CanQueueChange) return false;
            if (player != null && HasCompletedPromotion(player, jobName)) return true;

            var price = Payment(jobName);
            if (NeedsTutorialBook || price.Owned < price.Cost) return false;

            string prereq = GetPrerequisiteJob(jobName);
            if (prereq != null && player != null)
                return HasCompletedPromotion(player, prereq);

            return true;
        }

        /// <summary>해당 플레이어가 이 직업을 이미 해금했는지 (UI에서 "재전직 무료" 표시 등에 사용)</summary>
        public bool IsAlreadyUnlocked(Player player, string jobName) =>
            HasCompletedPromotion(player, jobName);

        // ── 전직 실행 (서버) ──

        /// <summary>기존 UI 시그니처. onSuccess는 "요청 접수"이고 결과는 OnJobChangeCompleted로 온다.</summary>
        public void TryChangeJob(Player player, string jobName,
                                 Action onSuccess, Action<string> onError)
        {
            var result = TryChangeJobEx(player, jobName);
            if (result == JobChangeResult.Pending) { if (IsChangingJob) onSuccess?.Invoke(); }
            else onError?.Invoke(Describe(result));
        }

        /// <summary>
        /// 전직 요청을 서버로 보낸다. 보유 직업이면 OnChangeJob(무료), 아니면 OnGetJob(최초 비용 차감·해금). 새 직업이 쓸 수 없는 무기를 끼고 있으면
        /// 먼저 OnUnequipEquipment를 요청한다(세션 요청은 한 번에 하나씩 보내므로 순서가 보장된다). 로컬 검사는 안내용이다.
        /// </summary>
        public JobChangeResult TryChangeJobEx(Player player, string jobName)
        {
            if (player == null || !JobData.IsAvailable(jobName)) return JobChangeResult.NotAvailable;
            if (IsChangingJob) return JobChangeResult.Busy;
            int slot = player.PlayerIndex;
            string current = LocalProgression.State.Jobs.TryGetValue(slot, out var saved) ? saved : player.playerStatus?.JobName;
            if (current == jobName) return JobChangeResult.SameJob;
            if (!CanChangeJob(jobName, player)) return JobChangeResult.Guard;
            var network = NetworkManager.Instance;
            if (network == null || !network.IsGameDataReady) return JobChangeResult.NetworkNotReady;
            bool unlocked = HasCompletedPromotion(player, jobName);
            var info = new JobChangeInfo { Slot = slot, JobName = jobName, Function = unlocked ? "OnChangeJob" : "OnGetJob" };
            ulong code = UserManager.JobCode(jobName);
            _jobNetwork = network;
            _jobNetworkGeneration = network.AccountGeneration;
            _jobAccountGeneration = LocalProgression.AccountGeneration;
            int generation = ++_jobRequestGeneration;
            _isChangingJob = true;
            LastFailure = null;

            bool IsCurrent() => CurrentJobAccount && generation == _jobRequestGeneration;

            var quote = Payment(jobName).Currency;
            string PaymentError()
            {
                if (!TierAvailable(jobName)) return "이번 환생에서 아직 열리지 않은 직업입니다.";
                if (unlocked || HasCompletedPromotion(player, jobName)) return null;
                var price = Payment(jobName, true);
                if (NeedsTutorialBook || quote != price.Currency) return "전직 비용이 바뀌었습니다. 다시 확인해 주세요.";
                long shortfall = price.Cost - price.Owned;
                if (shortfall <= 0) return null;
                return price.Currency == eCurrency.AncientCoin ? $"고대주화가 {shortfall:N0}개 부족합니다." : $"전직 파편이 {shortfall:N0}개 부족합니다.";
            }

            bool NeedsUnequip()
            {
                var weapon = player != null ? player.PlayerEquipmentManager?.GetSlotEquipment(eEquipmentSlot.Weapon) : null;
                return weapon?.baseData != null && !weapon.baseData.IsAllowedForJob(jobName);
            }

            void Reject(PlayFabError error)
            {
                if (IsCurrent()) RejectServerResult(info, error);
            }

            JobChangeResult Send()
            {
                // 던전 승인이 도착하기 전에도 무기 해제 요청은 별도로 확정될 수 있다.
                if (player == null || !ChangeJob.CanQueueChange || StageManager.Instance?.IsDungeonRequestPending == true)
                    return JobChangeResult.Guard;
                // The server rejects an incompatible equipped weapon. Keep the existing unequip-before-change order.
                if (NeedsUnequip() && EquipmentManager.Instance?.UnequipEx(slot) != EquipmentManager.EnhancementResult.Pending)
                    return JobChangeResult.UnequipFailed;
                if (unlocked)
                    network.Call<OnChangeJobRequestDTO, OnChangeJobResponseDTO>(new OnChangeJobRequestDTO { Index = slot, JobCode = code },
                        response => { if (IsCurrent()) ApplyServerResult(player, info, response, null); }, Reject);
                else
                    network.CallWithPreflight<OnGetJobRequestDTO, OnGetJobResponseDTO>(new OnGetJobRequestDTO { Index = slot, JobCode = code }, _ => PaymentError(),
                        response => { if (IsCurrent()) ApplyServerResult(player, info, response, response); }, Reject);
                return JobChangeResult.Pending;
            }

            // If the claim is needed to afford the job, verify it before any separately committed unequip.
            if (NeedsUnequip() && PaymentError() != null)
            {
                if (EconomyBatchProgression.FlushBeforeWrite(ok =>
                {
                    if (!IsCurrent()) return;
                    string reason = ok ? PaymentError() : "이전 입력의 처리를 확인한 뒤 다시 시도해 주세요.";
                    if (reason == null)
                    {
                        var result = Send();
                        if (result == JobChangeResult.Pending) return;
                        reason = Describe(result);
                    }
                    Reject(NetworkManager.CreateError("Preflight", reason, info.Function));
                })) return JobChangeResult.Pending;
                _isChangingJob = false;
                return JobChangeResult.Guard;
            }

            var started = Send();
            if (started != JobChangeResult.Pending) _isChangingJob = false;
            return started;
        }

        internal static bool ValidPayment(OnGetJobResponseDTO result, string job)
        {
            if (result == null || result.SpentClassFragment != 0 || result.CurrentClassFragment != 0 ||
                result.CurrentAncientCoin is not >= 0 || result.CurrentExperienceBook is not >= 0 ||
                result.SpentAncientCoin is not >= 0 || result.SpentExperienceBook is not (0 or 1)) return false;
            if (!result.IsNewUnlock) return result.SpentAncientCoin == 0 && result.SpentExperienceBook == 0;
            return result.SpentExperienceBook == 1 ? result.SpentAncientCoin == 0 :
                result.CurrentExperienceBook == 0 && result.SpentAncientCoin == UnlockCost(job);
        }

        /// <summary>서버가 확정한 직업·해금 트리·잔액을 한 트랜잭션에 쓰고 그 캐릭터의 런타임 직업을 바로 적용한다.</summary>
        private void ApplyServerResult(Player player, JobChangeInfo info, JobActionResponseDTO response, OnGetJobResponseDTO unlock)
        {
            long account = LocalProgression.AccountGeneration;
            string op = unlock != null ? "getjob" : "changejob";
            bool modern = RealmProgression.Modern;
            if (response == null || response.Index != info.Slot || response.JobCode != UserManager.JobCode(info.JobName) ||
                modern && info.Function == "OnGetJob" && !ValidPayment(unlock, info.JobName))
            {
                RejectServerResult(info, NetworkManager.CreateError("InvalidResponse", "전직 결과를 확인하고 있습니다.", info.Function));
                return;
            }
            long fragmentBefore = LocalProgression.Balance(eCurrency.ClassFragment);
            bool saved;
            try
            {
                saved = LocalProgression.Execute("server-job", s =>
                {
                    UserManager.ApplyJob(s, response.Index, response.JobCode, response.JobTrees);
                    if (unlock != null && modern)
                    {
                        s.Wallet[eCurrency.AncientCoin] = unlock.CurrentAncientCoin.Value;
                        s.Wallet[eCurrency.ExperienceBook] = unlock.CurrentExperienceBook.Value;
                    }
                    else if (unlock != null) s.Wallet[eCurrency.ClassFragment] = Math.Max(0, unlock.CurrentClassFragment);
                    return true;
                });
            }
            finally { _isChangingJob = false; }
            var state = LocalProgression.State;
            string stateJob = state.Jobs.TryGetValue(response.Index, out var name) ? UserManager.JobCode(name).ToString() : "-";
            string serverFragment = unlock != null ? unlock.CurrentClassFragment.ToString() : "-";
            info.Ok = saved;
            info.IsNewUnlock = unlock != null && unlock.IsNewUnlock;
            info.SpentClassFragment = unlock != null ? unlock.SpentClassFragment : 0;
            info.SpentAncientCoin = unlock?.SpentAncientCoin ?? 0;
            info.SpentExperienceBook = unlock?.SpentExperienceBook ?? 0;
            info.LogLine = modern
                ? $"[Job] {op} char={response.Index} job={info.JobName} state={stateJob} new={info.IsNewUnlock} coins={info.SpentAncientCoin} books={info.SpentExperienceBook} saved={saved}"
                : $"[Job] {op} char={response.Index} job={info.JobName} code={response.JobCode} new={info.IsNewUnlock} spent={info.SpentClassFragment} fragmentBefore={fragmentBefore}" +
                $" | server job={response.JobCode} unlocked={UserManager.CountUnlocked(response.JobTrees)} fragment={serverFragment}" +
                $" | state job={stateJob} unlocked={UserManager.CountUnlocked(state)} fragment={LocalProgression.Balance(eCurrency.ClassFragment)} | saved={saved}";
            Debug.Log(info.LogLine);
            if (!saved)
            {
                Direction.GameDirectInteraction.ReportSaveFailure();
                LastFailure = NetworkManager.CreateError("ApplyFailed", "서버 전직 결과를 저장하지 못했습니다: " + LocalProgression.LastError, info.Function);
                info.Failure = "서버 전직 결과를 저장하지 못했습니다. 다시 로그인하면 서버 값으로 맞춰집니다.";
                OnJobChangeCompleted?.Invoke(info);
                return;
            }
            // 서버가 이미 바꿨으므로 그 캐릭터의 런타임 직업(스탯·스킬·스프라이트), 파티 보너스, 장비 슬롯을 바로 맞춘다.
            if (account != LocalProgression.AccountGeneration) return;
            using (PartyPassiveEffectController.BeginChange())
            {
                if (player != null) player.GetComponent<ChangeJob>()?.NotifyServerJobApplied(info.IsNewUnlock);
                PartyPassiveEffectController.Refresh();
                EquipmentManager.Instance?.RestoreEquipment();
            }
            if (account != LocalProgression.AccountGeneration) return;
            OnStateChanged?.Invoke();
            OnJobChangeCompleted?.Invoke(info);
        }

        private void RejectServerResult(JobChangeInfo info, PlayFabError error)
        {
            _isChangingJob = false;
            LastFailure = error;
            string kind = NetworkManager.GetFailureKind(error);
            int code = NetworkManager.TryGetBusinessError(error, out var business) ? (int)business.ErrorCode : 0;
            info.Ok = false;
            info.ErrorCode = code;
            info.LogLine = $"[Job] {(info.Function == "OnGetJob" ? "getjob" : "changejob")} char={info.Slot} job={info.JobName} rejected code={code} kind={kind} message={error?.ErrorMessage}";
            Debug.LogWarning(info.LogLine);
            if ((kind is "Timeout" or "Transport" or "InvalidResponse") && UserManager.Instance != null)
            {
                // 응답 유실: 서버가 이미 바꿨을 수 있다. 재전송하지 않고 서버 상태를 다시 받아 적용한다.
                int generation = _jobRequestGeneration;
                UserManager.Instance?.RefreshFromServer(ok =>
                {
                    if (!CurrentJobAccount || generation != _jobRequestGeneration) return;
                    // 재조회로 확정된 편성·장비·오라는 UserManager가 함께 반영했다.
                    info.Failure = ok ? "전직 결과를 서버에서 다시 확인했습니다." : NetworkManager.DescribeFailure(error, "전직");
                    OnStateChanged?.Invoke();
                    OnJobChangeCompleted?.Invoke(info);
                });
                return;
            }
            // 거절: 서버도 저장하지 않았으므로 로컬 상태를 건드리지 않는다.
            info.Failure = kind == "Preflight" ? error.ErrorMessage : NetworkManager.DescribeFailure(error, "전직");
            OnJobChangeCompleted?.Invoke(info);
        }

        /// <summary>로컬 가드 결과의 안내 문구. 서버 거절 문구는 NetworkManager.DescribeFailure가 만든다.</summary>
        public static string Describe(JobChangeResult result) => result switch
        {
            JobChangeResult.Pending => "전직을 요청했습니다.",
            JobChangeResult.Busy => "이전 전직 요청을 처리 중입니다.",
            JobChangeResult.NotAvailable => "선택할 수 없는 직업입니다.",
            JobChangeResult.SameJob => "이미 그 직업입니다.",
            JobChangeResult.Guard when !ChangeJob.CanQueueChange => "던전 진행 중에는 전직할 수 없습니다.",
            JobChangeResult.Guard when StageManager.Instance?.IsDungeonRequestPending == true => "던전 요청을 처리 중입니다. 잠시 후 다시 시도해 주세요.",
            JobChangeResult.Guard => "전직 조건을 확인해 주세요.",
            JobChangeResult.NetworkNotReady => "서버 로그인이 필요합니다.",
            JobChangeResult.UnequipFailed => "새 직업이 쓸 수 없는 장비를 먼저 해제하지 못했습니다.",
            _ => "전직에 실패했습니다."
        };

        // ── 플레이어 접근 헬퍼 ──

        public List<Player> GetPlayers()
        {
            return new List<Player>(UserManager.Instance?.GetPlayers() ?? Array.Empty<Player>());
        }
    }
}
