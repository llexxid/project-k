#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;
using System.Collections.Generic;
using KingdomIdle.Ads;
using KingdomIdle.Rewards;
using Newtonsoft.Json;

namespace KingdomIdle.Balance
{
    public static class ShopAdRewardAcceptance
    {
#if UNITY_EDITOR
        public static object RunAccountLifecycle()
        {
            if (LocalProgression.IsReady || Scripts.Core.Manager.NetworkManager.Instance != null ||
                Scripts.Core.UserManager.Instance != null || KingdomIdle.UGUI.UIManager.Instance != null)
                throw new InvalidOperationException("빈 씬에서 계정과 게임 매니저 없이 실행해 주세요.");
            using var scope = LocalProgression.BeginTestSession();
            const System.Reflection.BindingFlags statics = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags instance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var service = typeof(ShopAdRewardService);
            var controller = typeof(KingdomIdle.UGUI.ShopPopupController);
            var saved = new Dictionary<System.Reflection.FieldInfo, object>();
            foreach (string name in new[] { "_server", "_serverOffset", "<Revision>k__BackingField", "_activeClaim", "_requestGeneration" })
            { var field = service.GetField(name, statics); saved[field] = field.GetValue(null); }
            foreach (string name in new[] { "_claim", "_busy", "_revision", "_view", "_host" })
            { var field = controller.GetField(name, statics); saved[field] = field.GetValue(null); }
            controller.GetField("_view", statics).SetValue(null, null);
            controller.GetField("_host", statics).SetValue(null, null);
            var previousNetwork = Scripts.Core.Manager.NetworkManager.Instance;
            var previousUsers = Scripts.Core.UserManager.Instance;
            var owner = new UnityEngine.GameObject("ShopAdAccountAcceptance") { hideFlags = UnityEngine.HideFlags.HideAndDontSave };
            owner.SetActive(false);
            var checks = new List<string>();
            void Check(bool valid, string label)
            { if (!valid) throw new InvalidOperationException("SHOP AD ACCOUNT ASSERT: " + label); checks.Add(label); }
            try
            {
                var network = owner.AddComponent<Scripts.Core.Manager.NetworkManager>();
                Scripts.Core.Manager.NetworkManager.Instance = network;
                Scripts.Core.UserManager.Instance = null;
                typeof(Scripts.Core.Manager.NetworkManager).GetMethod("Init", instance).Invoke(network, null);
                void Ready()
                {
                    typeof(Scripts.Core.Manager.NetworkManager).GetField("_sessionGUID", instance).SetValue(network, "fixture");
                    typeof(Scripts.Core.Manager.NetworkManager).GetField("_context", instance).SetValue(network, new PlayFab.PlayFabAuthenticationContext());
                    typeof(Scripts.Core.Manager.NetworkManager).GetProperty("LoginState").SetValue(network, Scripts.Core.Manager.GameLoginState.Ready);
                    typeof(Scripts.Core.Manager.NetworkManager).GetField("_callInFlight", instance).SetValue(network, true);
                }
                Ready();
                LocalProgression.OpenTestAccount("shop-lifecycle-a-" + Guid.NewGuid().ToString("N"));
                ShopAdRewardService.Receive(new Protocol.Message.Dto.AdRewardStateDTO { Day = ShopAdRewardService.Today }, 0, "fixture");
                var pending = (Queue<Action>)typeof(Scripts.Core.Manager.NetworkManager).GetField("_pendingCalls", instance).GetValue(network);
                Action<PlayFab.PlayFabError> TakeFailure()
                {
                    var queued = pending.Dequeue();
                    return (Action<PlayFab.PlayFabError>)queued.Target.GetType().GetField("timeout",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | instance).GetValue(queued.Target);
                }
                void BindClaim(ShopAdRewardService.Claim claim)
                { controller.GetField("_claim", statics).SetValue(null, claim); controller.GetField("_busy", statics).SetValue(null, true); }
                var discard = controller.GetMethod("DiscardStaleClaim", statics);
                Check(ShopAdRewardService.Begin("rewarded.daily_equipment", out var old) == RewardStatus.Success, "open equipment ad for old session");
                old.RecordOpened(LocalProgression.UtcNow);
                Check(ShopAdRewardService.FinishAd(old, RewardedAdResult.Completed).Status == RewardStatus.Pending && pending.Count == 1 && ShopAdRewardService.IsBusy,
                    "earned request waits behind the SDK Send barrier");
                BindClaim(old); var oldFailure = TakeFailure();
                network.BeginAuthentication();
                Check(!ShopAdRewardService.IsBusy, "reauthentication invalidates the previous service lock without its callback");
                LocalProgression.OpenTestAccount("shop-lifecycle-b-" + Guid.NewGuid().ToString("N"));
                Ready();
                ShopAdRewardService.Receive(new Protocol.Message.Dto.AdRewardStateDTO { Day = ShopAdRewardService.Today }, 0, "fixture");
                discard.Invoke(null, null);
                Check(controller.GetField("_claim", statics).GetValue(null) == null && !(bool)controller.GetField("_busy", statics).GetValue(null),
                    "stale controller claim and busy state clear together even while the old request was busy");
                Check(ShopAdRewardService.Begin("rewarded.daily_mage", out var current) == RewardStatus.Success, "open mage ad for replacement session");
                current.RecordOpened(LocalProgression.UtcNow);
                Check(ShopAdRewardService.FinishAd(current, RewardedAdResult.Completed).Status == RewardStatus.Pending && pending.Count == 1,
                    "new account can start its own request after the old callback is discarded");
                var replacement = owner.AddComponent<Scripts.Core.Manager.NetworkManager>();
                typeof(Scripts.Core.Manager.NetworkManager).GetProperty("AccountGeneration").SetValue(replacement, network.AccountGeneration);
                typeof(Scripts.Core.Manager.NetworkManager).GetProperty("LoginState").SetValue(replacement, Scripts.Core.Manager.GameLoginState.Ready);
                Scripts.Core.Manager.NetworkManager.Instance = replacement;
                Check(!ShopAdRewardService.IsBusy, "replacing the network instance invalidates a claim even with the same numeric generation");
                Scripts.Core.Manager.NetworkManager.Instance = network;
                BindClaim(current);
                string before = JsonConvert.SerializeObject(LocalProgression.State);
                oldFailure(Scripts.Core.Manager.NetworkManager.CreateError("Transport", "late old request"));
                service.GetMethod("ApplyServerResult", statics).Invoke(null, new object[] { old, null });
                service.GetMethod("RejectServerResult", statics).Invoke(null, new object[] { old, Scripts.Core.Manager.NetworkManager.CreateError("Timeout", "late") });
                Check(ShopAdRewardService.IsBusy && JsonConvert.SerializeObject(LocalProgression.State) == before &&
                    ReferenceEquals(controller.GetField("_claim", statics).GetValue(null), current),
                    "old success, failure and recovery cannot overwrite balances or release the new request");
                discard.Invoke(null, null);
                Check(current.Earned && ReferenceEquals(controller.GetField("_claim", statics).GetValue(null), current) &&
                    (bool)controller.GetField("_busy", statics).GetValue(null), "same-account view cleanup preserves the earned claim and current lock");
                TakeFailure()(Scripts.Core.Manager.NetworkManager.CreateError("Transport", "fixture"));
                Check(!ShopAdRewardService.IsBusy && current.Earned && ReferenceEquals(controller.GetField("_claim", statics).GetValue(null), current),
                    "same-account failed payout retains the exact earned claim for retry without another ad");
                Ready();
                Check(ShopAdRewardService.TryGrant(current).Status == RewardStatus.Pending && pending.Count == 1,
                    "the retained claim reuses the existing server request path");
                TakeFailure()(Scripts.Core.Manager.NetworkManager.CreateError("EconomyHeld", "fixture: request was not sent"));
                Check(!ShopAdRewardService.IsBusy && current.Earned && pending.Count == 0 &&
                    ReferenceEquals(controller.GetField("_claim", statics).GetValue(null), current) &&
                    !(bool)controller.GetField("_busy", statics).GetValue(null) &&
                    JsonConvert.SerializeObject(LocalProgression.State) == before,
                    "an economy barrier before transmission retains the earned claim without granting or replaying the advertisement");
                Ready();
                Check(ShopAdRewardService.TryGrant(current).Status == RewardStatus.Pending && pending.Count == 1 &&
                    ReferenceEquals(service.GetField("_activeClaim", statics).GetValue(null), current),
                    "the same session can retry the exact retained claim once the economy barrier clears");
                TakeFailure();
                service.GetMethod("ApplyServerResult", statics).Invoke(null, new object[] { current,
                    new Protocol.Message.Dto.OnClaimAdRewardResponseDTO
                    {
                        AlreadyClaimed = true, AdType = Protocol.Message.Data.eAdType.ShopDaily, OfferId = current.OfferId, Level = 1,
                        Currency = new Protocol.Message.Dto.CurrencyQueryDTO(0, 0, 0, 0) { MageTicket = 2 },
                        AdRewards = new Protocol.Message.Dto.AdRewardStateDTO { Day = ShopAdRewardService.Today, ClaimedOfferIds = new List<string> { current.OfferId } },
                        GrantedCurrencies = new List<Protocol.Message.Dto.CurrencyAmountDTO>()
                    } });
                Check(!ShopAdRewardService.IsBusy && LocalProgression.Balance(eCurrency.MageTicket) == 2 &&
                    controller.GetField("_claim", statics).GetValue(null) == null && pending.Count == 0,
                    "server confirmed receipt closes the claim and uses its balance without an extra local grant");
                return new { passed = true, count = checks.Count, checks };
            }
            finally
            {
                foreach (var field in saved) field.Key.SetValue(null, field.Value);
                Scripts.Core.Manager.NetworkManager.Instance = previousNetwork;
                Scripts.Core.UserManager.Instance = previousUsers;
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        /// <summary>서버 오류·기수령 응답을 격리해서 적용한다. 로그인·광고 SDK·HTTP는 호출하지 않는다.</summary>
        public static Dictionary<string, object> RunServerFailureRecovery()
        {
            if (LocalProgression.IsReady || Scripts.Core.Manager.NetworkManager.Instance != null ||
                Scripts.Core.UserManager.Instance != null || KingdomIdle.UGUI.UIManager.Instance != null)
                throw new InvalidOperationException("빈 씬에서 계정과 게임 매니저 없이 실행해 주세요.");
            using var scope = LocalProgression.BeginTestSession();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var service = typeof(ShopAdRewardService);
            var busy = service.GetField("_activeClaim", flags);
            var saved = new Dictionary<System.Reflection.FieldInfo, object>();
            foreach (string name in new[] { "_server", "_serverOffset", "<Revision>k__BackingField", "_activeClaim", "_requestGeneration" })
            {
                var field = service.GetField(name, flags);
                saved[field] = field.GetValue(null);
            }
            var previousNetwork = Scripts.Core.Manager.NetworkManager.Instance;
            var previousUsers = Scripts.Core.UserManager.Instance;
            var owner = new UnityEngine.GameObject("ShopAdServerFailureAcceptance") { hideFlags = UnityEngine.HideFlags.HideAndDontSave };
            owner.SetActive(false);
            var checks = new List<string>();
            void Check(bool value, string label)
            { if (!value) throw new InvalidOperationException("SHOP AD SERVER ASSERT: " + label); checks.Add(label); }
            RewardResult completed = null;
            ShopAdRewardService.Claim completedClaim = null;
            void OnCompleted(ShopAdRewardService.Claim claim, RewardResult result, string message)
            { completedClaim = claim; completed = result; }
            ShopAdRewardService.ClaimCompleted += OnCompleted;
            try
            {
                var network = owner.AddComponent<Scripts.Core.Manager.NetworkManager>();
                typeof(Scripts.Core.Manager.NetworkManager).GetProperty("LoginState").SetValue(network, Scripts.Core.Manager.GameLoginState.Ready);
                Scripts.Core.Manager.NetworkManager.Instance = network;
                // 복구 조회를 보낼 수 없는 경우도 Earned 권한을 유지해야 한다. 실제 조회 경로는 외부 dependency fixture에서 검사한다.
                Scripts.Core.UserManager.Instance = null;
                LocalProgression.OpenTestAccount("shop-ad-server-" + Guid.NewGuid().ToString("N"));
                ShopAdRewardService.Receive(new Protocol.Message.Dto.AdRewardStateDTO
                { Day = ShopAdRewardService.Today, ClaimedOfferIds = new List<string>() }, 0, "fixture");
                var claim = new ShopAdRewardService.Claim(ShopCatalog.Find("rewarded.daily_equipment"), eCurrency.EquipmentTicket) { Earned = true };
                claim.RecordOpened(LocalProgression.UtcNow);
                string original = JsonConvert.SerializeObject(LocalProgression.State);
                var reject = service.GetMethod("RejectServerResult", flags);
                foreach (var failure in new[] { ("Business", 1014), ("Business", 1017), ("InvalidResponse", 0),
                    ("Function", 0), ("ApplyFailed", 0), ("Transport", 0), ("Timeout", 0), ("EconomyHeld", 0), ("", 0) })
                {
                    var error = Scripts.Core.Manager.NetworkManager.CreateError(failure.Item1, "fixture", null,
                        failure.Item2 == 0 ? null : new Protocol.Message.Dto.ErrorResponseDTO
                        { ErrorCode = (Protocol.Message.Data.eErrorCode)failure.Item2, Message = "fixture" });
                    completed = null; busy.SetValue(null, claim);
                    reject.Invoke(null, new object[] { claim, error });
                    Check(completed?.Status == RewardStatus.SaveFailed && ReferenceEquals(completedClaim, claim) &&
                        claim.Earned && !ShopAdRewardService.IsBusy, "uncertain result retains the same earned claim: " + failure);
                }
                foreach (var sdk in new[] { PlayFab.PlayFabErrorCode.CloudScriptHTTPRequestError, PlayFab.PlayFabErrorCode.CloudScriptAzureFunctionsHTTPRequestError })
                {
                    completed = null; busy.SetValue(null, claim);
                    reject.Invoke(null, new object[] { claim, new PlayFab.PlayFabError { Error = sdk } });
                    Check(completed?.Status == RewardStatus.SaveFailed && claim.Earned && !ShopAdRewardService.IsBusy,
                        "raw SDK HTTP failure preserves the earned claim: " + sdk);
                }
                var invalid = Scripts.Core.Manager.NetworkManager.CreateError("Business", "fixture", null,
                    new Protocol.Message.Dto.ErrorResponseDTO { ErrorCode = (Protocol.Message.Data.eErrorCode)1050, Message = "fixture" });
                busy.SetValue(null, claim);
                reject.Invoke(null, new object[] { claim, invalid });
                Check(completed.Status == RewardStatus.InvalidReward, "confirmed invalid ad request remains invalid");
                Check(JsonConvert.SerializeObject(LocalProgression.State) == original, "rejected requests never grant local currency");

                var response = new Protocol.Message.Dto.OnClaimAdRewardResponseDTO
                {
                    AdType = Protocol.Message.Data.eAdType.ShopDaily, OfferId = claim.OfferId, Level = 1,
                    Currency = new Protocol.Message.Dto.CurrencyQueryDTO(0, 0, 0, 0) { EquipmentTicket = 2 },
                    AdRewards = new Protocol.Message.Dto.AdRewardStateDTO
                    { Day = ShopAdRewardService.Today, ClaimedOfferIds = new List<string> { claim.OfferId } },
                    GrantedCurrencies = new List<Protocol.Message.Dto.CurrencyAmountDTO>
                    { new() { CurrencyType = Protocol.Message.Data.eCurrency.EquipmentTicket, Amount = 2 } }
                };
                var apply = service.GetMethod("ApplyServerResult", flags);
                busy.SetValue(null, claim);
                apply.Invoke(null, new object[] { claim, response });
                Check(completed.Succeeded && LocalProgression.Balance(eCurrency.EquipmentTicket) == 2,
                    "retry success applies the authoritative ticket balance");
                response.AlreadyClaimed = true; response.GrantedCurrencies.Clear();
                busy.SetValue(null, claim);
                apply.Invoke(null, new object[] { claim, response });
                Check(completed.Status == RewardStatus.NothingAvailable && LocalProgression.Balance(eCurrency.EquipmentTicket) == 2,
                    "replayed server receipt does not add a second local reward");
                Check(ShopAdRewardService.Begin(claim.OfferId, out _) == RewardStatus.NothingAvailable,
                    "confirmed receipt blocks another advertisement for the same day");
                LocalProgression.OpenTestAccount("shop-ad-server-other-" + Guid.NewGuid().ToString("N"));
                Check(ShopAdRewardService.FinishAd(claim, RewardedAdResult.Completed).Status == RewardStatus.Stale,
                    "account changes still reject the old earned claim");
                Check(typeof(Scripts.Core.Manager.NetworkManager).GetField("_context", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).GetValue(network) == null, "fixture stayed unauthenticated without HTTP");
                return new Dictionary<string, object> { { "passed", checks.Count }, { "checks", checks } };
            }
            finally
            {
                ShopAdRewardService.ClaimCompleted -= OnCompleted;
                foreach (var field in saved) field.Key.SetValue(null, field.Value);
                Scripts.Core.Manager.NetworkManager.Instance = previousNetwork;
                Scripts.Core.UserManager.Instance = previousUsers;
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        public static Dictionary<string, object> RunReset() => RunDaily(true);
#endif

        public static Dictionary<string, object> Run() => RunDaily(false);

        // Exercise the real claim lifecycle with the transport deliberately held. Only
        // server responses supply ticket balances and the current/previous claim sets.
        private static Dictionary<string, object> RunDaily(bool reset)
        {
            if (LocalProgression.IsReady || Scripts.Core.Manager.NetworkManager.Instance != null ||
                Scripts.Core.UserManager.Instance != null || KingdomIdle.UGUI.UIManager.Instance != null)
                throw new InvalidOperationException("빈 씬에서 계정과 게임 매니저 없이 실행해 주세요.");
            using var scope = LocalProgression.BeginTestSession();
            const string equipment = "rewarded.daily_equipment", mage = "rewarded.daily_mage";
            const string yesterday = "2026-10-30", today = "2026-10-31";
            long midnight = new DateTimeOffset(2026, 10, 31, 0, 0, 0, TimeSpan.FromHours(9)).ToUnixTimeSeconds();
            LocalProgression.TestUtcNow = midnight - 70;
            string account = "shop-ad-" + Guid.NewGuid().ToString("N");
            var checks = new List<string>();
            void Check(bool ok, string text)
            { if (!ok) throw new InvalidOperationException("SHOP AD ASSERT: " + text); checks.Add(text); }

            const System.Reflection.BindingFlags statics = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            const System.Reflection.BindingFlags instance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var service = typeof(ShopAdRewardService);
            var saved = new Dictionary<System.Reflection.FieldInfo, object>();
            foreach (string key in new[] { "_server", "_serverOffset", "<Revision>k__BackingField", "_activeClaim", "_requestGeneration" })
            {
                var field = service.GetField(key, statics);
                saved[field] = field.GetValue(null);
            }
            var owner = new UnityEngine.GameObject("ShopDailyContract") { hideFlags = UnityEngine.HideFlags.HideAndDontSave };
            owner.SetActive(false);
            RewardResult completion = null;
            void Completed(ShopAdRewardService.Claim claim, RewardResult result, string message) => completion = result;
            ShopAdRewardService.ClaimCompleted += Completed;
            try
            {
                var network = owner.AddComponent<Scripts.Core.Manager.NetworkManager>();
                var type = typeof(Scripts.Core.Manager.NetworkManager);
                Scripts.Core.Manager.NetworkManager.Instance = network;
                type.GetMethod("Init", instance).Invoke(network, null);
                type.GetField("_sessionGUID", instance).SetValue(network, "fixture");
                type.GetField("_context", instance).SetValue(network, new PlayFab.PlayFabAuthenticationContext());
                type.GetProperty("LoginState").SetValue(network, Scripts.Core.Manager.GameLoginState.Ready);
                type.GetField("_callInFlight", instance).SetValue(network, true);
                var pending = (Queue<Action>)type.GetField("_pendingCalls", instance).GetValue(network);
                LocalProgression.OpenTestAccount(account);
                var records = new Protocol.Message.Dto.AdRewardStateDTO { Day = yesterday };
                ShopAdRewardService.Receive(records, midnight - 60, "fixture");
                string Snapshot() => JsonConvert.SerializeObject(LocalProgression.State);
                string original = Snapshot();
                Check(ShopAdRewardService.Today == yesterday, "Use the server clock for KST eligibility");
                foreach (string invalid in new[] { "missing", "ki.coins.1000", "ki.gold.30m", ShopCatalog.OfflineDoublePlacement })
                    Check(ShopAdRewardService.Begin(invalid, out _) == RewardStatus.InvalidReward, "Reject non-daily offer: " + invalid);
                Check(ShopAdRewardService.Begin(equipment, out var first) == RewardStatus.Success && first.Day == null &&
                    ShopAdRewardService.TryGrant(first).Status == RewardStatus.InvalidReward && Snapshot() == original,
                    "Loading an ad grants nothing and does not choose its day");
                foreach (var outcome in new[] { RewardedAdResult.Skipped, RewardedAdResult.Failed, RewardedAdResult.Busy })
                    Check(ShopAdRewardService.FinishAd(first, outcome).Status == RewardStatus.NothingAvailable &&
                        !first.Earned && Snapshot() == original, "No reward or daily usage on " + outcome);
                Check(ShopAdRewardService.FinishAd(first, RewardedAdResult.Completed).Status == RewardStatus.InvalidReward &&
                    pending.Count == 0 && !first.Earned, "A missing open event cannot consume the wrong date");
                Check(ShopAdRewardService.Begin(mage, out var loading) == RewardStatus.Success,
                    "Capture a second ad still loading at midnight");
                ShopAdRewardService.Receive(records, LocalProgression.UtcNow, "fixture-clock");
                Check(ShopAdRewardService.Begin(mage, out var delayed) == RewardStatus.Success,
                    "Capture the offset in effect when playback was requested");
                LocalProgression.TestUtcNow = midnight + 15;
                ShopAdRewardService.Receive(records, LocalProgression.UtcNow - 5, "fixture-late-state");
                delayed.RecordOpened(midnight + 2);
                Check(delayed.Day == today && delayed.Request().ActualOpenedUtc == midnight + 2,
                    "A delayed -5 second clock update cannot move an opening two seconds after midnight into yesterday");
                first.RecordOpened(midnight - 11);
                first.RecordOpened(midnight + 15);
                loading.RecordOpened(midnight - 10);
                Check(first.Day == yesterday && first.ActualOpenedUtc == midnight - 1 &&
                    loading.Day == today && loading.ActualOpenedUtc == midnight && ShopAdRewardService.Today == today,
                    "The first actual fullscreen timestamp wins, including server skew and delayed Unity callbacks");
                var request = JsonConvert.DeserializeObject<Protocol.Message.Dto.OnClaimAdRewardRequestDTO>(JsonConvert.SerializeObject(first.Request()));
                Check(request.AdType == Protocol.Message.Data.eAdType.ShopDaily && request.OfferId == equipment &&
                    request.ActualOpenedUtc == midnight - 1 &&
                    !JsonConvert.SerializeObject(new Protocol.Message.Dto.OnClaimAdRewardRequestDTO
                    { AdType = Protocol.Message.Data.eAdType.OfflineBonus }).Contains("ActualOpenedUtc"),
                    "Shop request carries the opening time. Offline requests omit it");
                Check(ShopAdRewardService.FinishAd(first, RewardedAdResult.Completed).Status == RewardStatus.Pending &&
                    ShopAdRewardService.TryGrant(first).Status == RewardStatus.NotReady && pending.Count == 1 && Snapshot() == original,
                    "Completion queues exactly one request without a local payout");
                var response = new Protocol.Message.Dto.OnClaimAdRewardResponseDTO
                {
                    AdType = Protocol.Message.Data.eAdType.ShopDaily, OfferId = equipment, Level = 1,
                    Currency = new Protocol.Message.Dto.CurrencyQueryDTO(0, 0, 0, 0) { EquipmentTicket = 2 },
                    AdRewards = new Protocol.Message.Dto.AdRewardStateDTO
                    { Day = today, PreviousDay = yesterday, PreviousClaimedOfferIds = new List<string> { equipment } },
                    GrantedCurrencies = new List<Protocol.Message.Dto.CurrencyAmountDTO>
                    { new() { CurrencyType = Protocol.Message.Data.eCurrency.EquipmentTicket, Amount = 2 } }
                };
                void Apply(ShopAdRewardService.Claim claim)
                {
                    pending.Dequeue();
                    service.GetMethod("ApplyServerResult", statics).Invoke(null, new object[] { claim, response });
                }
                if (!reset)
                {
                    Check(!LocalProgression.TestFailedCommit(() => { Apply(first); return completion.Succeeded; }) &&
                        completion.Status == RewardStatus.SaveFailed && first.Earned && Snapshot() == original,
                        "Failed local persistence does not mutate the ticket wallet or consume the retry");
                    LocalProgression.TestUtcNow = midnight + 90;
                    Check(ShopAdRewardService.TryGrant(first).Status == RewardStatus.Pending &&
                        first.Request().ActualOpenedUtc == midnight - 1, "Retry preserves the original opening day");
                    response.AlreadyClaimed = true;
                    response.GrantedCurrencies.Clear();
                }
                Apply(first);
                Check(completion.Status == (reset ? RewardStatus.Success : RewardStatus.NothingAvailable) &&
                    LocalProgression.Balance(eCurrency.EquipmentTicket) == 2 && ShopAdRewardService.IsClaimed(equipment, yesterday) &&
                    !ShopAdRewardService.IsClaimed(equipment, today), "The server receipt reconciles yesterday without using today's offer");
                Check(ShopAdRewardService.Begin(equipment, out var next) == RewardStatus.Success, "A new day is independently claimable");
                next.RecordOpened(LocalProgression.UtcNow);
                Check(ShopAdRewardService.FinishAd(next, RewardedAdResult.Completed).Status == RewardStatus.Pending,
                    "A new day's equipment payout is also asynchronous");
                response.AlreadyClaimed = false;
                response.Currency.EquipmentTicket = 4;
                response.AdRewards = new Protocol.Message.Dto.AdRewardStateDTO
                { Day = today, ClaimedOfferIds = new List<string> { equipment }, PreviousDay = yesterday, PreviousClaimedOfferIds = new List<string> { equipment } };
                response.GrantedCurrencies = new List<Protocol.Message.Dto.CurrencyAmountDTO>
                { new() { CurrencyType = Protocol.Message.Data.eCurrency.EquipmentTicket, Amount = 2 } };
                Apply(next);
                Check(completion.Succeeded && LocalProgression.Balance(eCurrency.EquipmentTicket) == 4 &&
                    ShopAdRewardService.Begin(equipment, out _) == RewardStatus.NothingAvailable,
                    "A claimed equipment offer cannot start a new ad");
                Check(ShopAdRewardService.FinishAd(loading, RewardedAdResult.Completed).Status == RewardStatus.Pending,
                    "Mage tickets have an independent limit");
                response.OfferId = mage;
                response.Currency.MageTicket = 2;
                response.AdRewards = new Protocol.Message.Dto.AdRewardStateDTO
                { Day = today, ClaimedOfferIds = new List<string> { equipment, mage }, PreviousDay = yesterday, PreviousClaimedOfferIds = new List<string> { equipment } };
                response.GrantedCurrencies = new List<Protocol.Message.Dto.CurrencyAmountDTO>
                { new() { CurrencyType = Protocol.Message.Data.eCurrency.MageTicket, Amount = 2 } };
                Apply(loading);
                Check(completion.Succeeded && LocalProgression.Balance(eCurrency.EquipmentTicket) == 4 &&
                    LocalProgression.Balance(eCurrency.MageTicket) == 2 && LocalProgression.Balance(eCurrency.AncientCoin) == 0 &&
                    LocalProgression.State.Kills == 0 && pending.Count == 0, "Server tickets never spend coins, draw or award kills");
#if UNITY_EDITOR
                if (reset)
                {
                    original = Snapshot();
                    Check(ShopAdRewardService.ResetTodayForTesting() == RewardStatus.NotReady && Snapshot() == original &&
                        ShopAdRewardService.IsClaimed(equipment,today) && ShopAdRewardService.IsClaimed(mage,today),
                        "The retired local reset cannot erase server claims or ticket balances");
                    ShopAdRewardService.Receive(new Protocol.Message.Dto.AdRewardStateDTO { Day = "2026-11-01",
                        PreviousDay = today, PreviousClaimedOfferIds = new List<string> { equipment, mage } },
                        midnight + 86400, "fixture-next-day");
                    Check(ShopAdRewardService.Today == "2026-11-01" && ShopAdRewardService.IsClaimed(mage,today) &&
                        !ShopAdRewardService.IsClaimed(mage,ShopAdRewardService.Today) && Snapshot() == original,
                        "Only a new server day reopens the daily offers without resetting wallet contents");
                }
#endif
                LocalProgression.TestUtcNow = midnight + 86460;
                Check(ShopAdRewardService.Begin(mage, out var stale) == RewardStatus.Success, "Capture account ownership");
                LocalProgression.OpenTestAccount(account + "-other");
                original = Snapshot();
                stale.RecordOpened(LocalProgression.UtcNow);
                Check(ShopAdRewardService.FinishAd(stale, RewardedAdResult.Completed).Status == RewardStatus.Stale &&
                    stale.Day == null && Snapshot() == original && pending.Count==0, "Late events cannot pay the wrong account");
                LocalProgression.OpenTestAccount(account);
                Check(LocalProgression.Balance(eCurrency.EquipmentTicket) == 4 && LocalProgression.Balance(eCurrency.MageTicket) == 2 &&
                    !ShopAdRewardService.IsCurrentAccount(stale),"Reopening restores committed tickets and invalidates in-memory claims");
                Check(LocalProgression.Execute("shop-ad-overflow-fixture", s => { s.Wallet[eCurrency.MageTicket] = long.MaxValue; return true; }),
                    "Seed the ticket limit for the server rejection");
                Check(ShopAdRewardService.Begin(mage, out var overflow) == RewardStatus.Success, "The next eligible ad is independent");
                overflow.RecordOpened(LocalProgression.UtcNow);
                original = Snapshot();
                Check(ShopAdRewardService.FinishAd(overflow, RewardedAdResult.Completed).Status == RewardStatus.Pending &&
                    pending.Count == 1, "Only the server can accept or reject ticket headroom");
                pending.Dequeue();
                var limit = Scripts.Core.Manager.NetworkManager.CreateError("Business", "fixture", null,
                    new Protocol.Message.Dto.ErrorResponseDTO { ErrorCode = Protocol.Message.Data.eErrorCode.NumericLimit, Message = "fixture" });
                service.GetMethod("RejectServerResult", statics).Invoke(null, new object[] { overflow, limit });
                Check(completion.Status == RewardStatus.InvalidReward && !ShopAdRewardService.IsBusy &&
                    Snapshot() == original && !ShopAdRewardService.IsClaimed(mage, overflow.Day),
                    "A confirmed ticket overflow changes neither the wallet nor the daily claim set");
                Check(RewardGrants.IsValid(new RewardGrant(eCurrency.EquipmentTicket, 2)) &&
                    RewardGrants.IsValid(new RewardGrant(eCurrency.MageTicket, 2)) &&
                    RewardGrants.IsValid(new RewardGrant(eCurrency.ExperienceBook, 1)) &&
                    !RewardGrants.IsValid(new RewardGrant((eCurrency)11, 2)), "Shared reward validation supports the tickets and experience book");
                return new Dictionary<string, object> { { "passed", checks.Count }, { "checks", checks } };
            }
            finally
            {
                ShopAdRewardService.ClaimCompleted -= Completed;
                foreach (var field in saved) field.Key.SetValue(null, field.Value);
                Scripts.Core.Manager.NetworkManager.Instance = null;
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }
    }
}
#endif
