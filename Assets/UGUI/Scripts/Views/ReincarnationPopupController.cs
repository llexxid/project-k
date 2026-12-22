using KingdomIdle.Balance;
using Reincarnation;
using Scripts.Core;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    /// <summary>기존 ReincarnationService를 프리팹 팝업에 연결한다.</summary>
    public static class ReincarnationPopupController
    {
        private static readonly string GainColor = "#" + ColorUtility.ToHtmlStringRGB(UguiTheme.SuccessGreenBright);
        private static readonly string HeadingColor = "#" + ColorUtility.ToHtmlStringRGB(UguiTheme.ActionGold);
        private static ReincarnationPopupView view;
        private static float nextPreviewRefresh;

        public static bool IsOpen =>
            view != null && view.gameObject.activeSelf;

        public static void Show()
        {
            if (!EnsureBuilt())
                return;

            RefreshPreview();
            view.gameObject.SetActive(true);
            view.transform.SetAsLastSibling();
            UIManager.Instance.FrameTick -= RefreshWhileOpen;
            UIManager.Instance.FrameTick += RefreshWhileOpen;
            nextPreviewRefresh = Time.unscaledTime + .25f;
            if (view.panel != null)
                UITween.PopIn(view.panel);
        }

        public static void Hide()
        {
            if (UIManager.Instance != null) UIManager.Instance.FrameTick -= RefreshWhileOpen;
            if (view != null)
                view.gameObject.SetActive(false);
        }

        private static void RefreshWhileOpen()
        {
            if (!IsOpen) { if (UIManager.Instance != null) UIManager.Instance.FrameTick -= RefreshWhileOpen; return; }
            if (Time.unscaledTime < nextPreviewRefresh) return;
            nextPreviewRefresh = Time.unscaledTime + .25f;
            RefreshPreview();
        }

        private static bool EnsureBuilt()
        {
            if (view != null)
                return true;

            UIManager host = UIManager.Instance;
            GameObject prefab =
                host != null && host.Catalog != null
                    ? host.Catalog.popupReincarnation
                    : null;
            if (host == null || prefab == null)
            {
                Debug.LogWarning(
                    "[ReincarnationPopup] 카탈로그의 팝업 프리팹이 없습니다.");
                return false;
            }

            GameObject instance = Object.Instantiate(
                prefab,
                host.LayerOverlays,
                false);
            Stretch(instance.transform as RectTransform);
            view = instance.GetComponent<ReincarnationPopupView>();
            if (view == null)
            {
                Debug.LogError(
                    "[ReincarnationPopup] ReincarnationPopupView가 없습니다.");
                Object.Destroy(instance);
                return false;
            }

            view.backdropButton.onClick.AddListener(Hide);
            ModalBackHandler.Bind(instance, Hide);
            view.cancelButton.onClick.AddListener(Hide);
            view.confirmButton.onClick.AddListener(Confirm);
            view.gameObject.SetActive(false);
            return true;
        }

        private static void RefreshPreview()
        {
            ReincarnationService service =
                GameManager.Instance != null
                    ? GameManager.Instance.Reincarnation
                    : null;
            if (service == null)
            {
                SetUnavailable("환생 정보를 불러올 수 없습니다.", showSummary: false);
                return;
            }

            ReincarnationPreview preview = service.GetPreview();
            if (!preview.CanReincarnate)
            {
                if (preview.FailureReason == eReincarnationFailureReason.RequestDuplication && !service.IsBusy)
                    SetUnavailable(LocalProgression.State.PendingRealm?.Kind switch
                    {
                        RealmProgression.Draw => "뽑기에서 유물 뽑기 결과를 확인해 주세요.",
                        RealmProgression.Train => "다시 접속해 이전 루비 사용 내역을 확인해 주세요.",
                        _ => "강화가 끝나면 다시 확인해 주세요."
                    }, "이전 요청 확인 중");
                else
                    SetUnavailable(GetFailureMessage(preview.FailureReason),
                        preview.FailureReason == eReincarnationFailureReason.RequestDuplication ? "환생 요청 중" : "환생 불가");
                return;
            }

            ShowOffer(view, preview);
        }

        internal static void ShowOffer(ReincarnationPopupView target, ReincarnationPreview preview)
        {
            var state = LocalProgression.State;
            int bosses = RealmProgression.Bosses(state);
            int today = state.ReincarnationDay == LocalProgression.KstDay ? state.ReincarnationsToday : 0;
            SetText(target.statusLabel, $"보스 {bosses:N0}회 처치  ·  오늘 환생 {3 - today}회 남음");
            target.statusLabel.color = UguiTheme.SuccessGreenBright;
            long level = preview.CurrentState.Level;
            long next = preview.NextState.Level;
            if (state.Realm != null)
            {
                target.infoLabel.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
                target.infoLabel.lineSpacing = 7;
                var reward = RealmProgression.Preview(state);
                string exp = next == BalanceMath.ReincarnationCap ? "최대 레벨" :
                    $"경험치 +{reward.Gain:N0}  ·  {reward.Remainder:N0}/{RealmProgression.NextExp((int)next):N0}";
                long motes = state.Realm.Essence;
                long draws = motes / 10 + (motes % 10 + reward.Essence) / 10;
                SetText(target.infoLabel,
                    $"<color={HeadingColor}>환생 Lv. {level} → {next}</color>     {exp}\n" +
                    $"공격력·체력 +{next}%     시간의 티끌 <color={GainColor}>+{reward.Essence:N0}개</color>  ·  총 {draws:N0}회 뽑기 가능\n" +
                    ResetSummary());
                target.confirmButton.interactable = state.PendingRealm == null || state.PendingRealm.Kind == RealmProgression.Rebirth;
                if (!target.confirmButton.interactable) SetText(target.statusLabel, "이전 요청의 결과를 확인하고 있습니다.");
                return;
            }
            SetText(target.infoLabel,
                $"환생 레벨  {level:N0} → <color={GainColor}>{next:N0} (+{preview.LevelGain:N0})</color>\n" +
                $"환생으로 얻는 공격력·체력  +{level}% → <color={GainColor}>+{next}%</color>\n" +
                ResetSummary());
            target.confirmButton.interactable = true;
        }

        private static void Confirm()
        {
            ReincarnationService service =
                GameManager.Instance != null
                    ? GameManager.Instance.Reincarnation
                    : null;
            if (service == null)
                return;

            ReincarnationExecutionResult result =
                service.TryReincarnate();
            if (result == ReincarnationExecutionResult.Pending)
            {
                // 서버 응답까지 버튼을 잠근다. 결과는 OnReincarnationCompleted로 온다.
                service.OnReincarnationCompleted -= OnCompleted;
                service.OnReincarnationCompleted += OnCompleted;
                SetUnavailable("전투 보상과 환생 결과를 확인 중입니다.", "환생 요청 중");
                return;
            }

            RefreshPreview();
            if (result == ReincarnationExecutionResult.StorageUnavailable)
                UIManager.Instance?.ShowToast(service.LastFailure?.ErrorMessage ?? "서버 로그인이 필요합니다.");
            else if (result == ReincarnationExecutionResult.AlreadyProcessing)
                UIManager.Instance?.ShowToast("환생 요청을 처리 중입니다.");
        }

        /// <summary>서버 응답 처리 결과. 성공이면 팝업을 닫고, 거절·실패면 미리보기를 다시 그린다. 문구는 서비스가 만든다.</summary>
        private static void OnCompleted(bool ok, string message)
        {
            ReincarnationService service =
                GameManager.Instance != null
                    ? GameManager.Instance.Reincarnation
                    : null;
            if (service != null)
                service.OnReincarnationCompleted -= OnCompleted;
            if (ok)
            {
                Hide();
                if (RealmProgression.Current is { } r && UIManager.Instance != null)
                {
                    ShowCompletion(r, LocalProgression.State.ReincarnationLevel);
                    return;
                }
            }
            else if (IsOpen)
                RefreshPreview();
            UIManager.Instance?.ShowToast(message);
        }

        internal static RealmPanel ShowCompletion(Protocol.Message.Dto.RealmStateDTO r, int level)
        {
            var done = RealmPanel.Open("환생 완료",.54f);
            string start = r.Version >= 3 ? RealmProgression.StageName(r.CycleStartStage) : "1-1";
            string growth = level == BalanceMath.ReincarnationCap ? "최대 레벨" : $"경험치 +{r.LastGainedExp:N0}";
            RealmPanel.Label(done.Body,$"환생 Lv. {level}   ·   {growth}",.04f,.117f,.92f,.09f,38,UguiTheme.ActionGold);
            RealmPanel.Label(done.Body,$"메인 {start}에서 왕국군 Lv. 1로 출발합니다.",.04f,.21f,.92f,.07f,31,UguiTheme.Parchment);
            var reward = RealmPanel.Frame(done.Body,"Reward",.068f,.315f,.864f,.244f,UguiTheme.Bronze,UguiTheme.InfoSurface);
            TimeMoteIcon.Attach(RealmPanel.Box(reward,"Essence",.035f,.07f,.228f,.86f,Color.clear));
            RealmPanel.Label(reward,$"시간의 티끌 +{r.LastGainedEssence:N0}개",.3f,.075f,.676f,.45f,38,UguiTheme.InfoInk,TMPro.TextAlignmentOptions.Left);
            RealmPanel.Label(reward,$"보유 {r.Essence:N0}개   ·   {r.Essence/10:N0}회 뽑기 가능",.3f,.515f,.676f,.38f,30,UguiTheme.RoyalBlue,TMPro.TextAlignmentOptions.Left);
            string hint = r.Version >= 3 ? "전투 유물은 메인 3-5부터 장착할 수 있습니다.\n패시브 유물은 얻는 즉시 적용됩니다." : "시간의 티끌 10개로 유물 1개를 뽑을 수 있습니다.";
            RealmPanel.Label(done.Body,hint,.045f,.579f,.91f,.15f,29,UguiTheme.Parchment);
            RealmPanel.ButtonAt(done.Body,"유물 뽑기",.16f,.766f,.68f,.156f,()=>{ done.Close(); RelicCollection.Show(); },true);
            return done;
        }

        private static string ResetSummary()
        {
            // 환생 요청 직전의 전투 정산으로 값이 바뀔 수 있어 현재 확정값만 안내한다.
            var state = LocalProgression.State;
            if (state.Realm?.Version >= 3)
            {
                string start = RealmProgression.StageName(RealmProgression.Starts[state.Realm.Relics[RealmProgression.Crown]]);
                return $"\n<color={HeadingColor}>메인 {start} 출발</color>    왕국군 Lv. {state.ArmyLevel} → 1  ·  경험치 0\n" +
                    $"골드 {NumberNotation.Format(LocalProgression.Balance(eCurrency.Gold))} → 0     루비 {NumberNotation.Format(LocalProgression.Balance(eCurrency.Ruby))} → 0\n" +
                    "골드·루비 강화 초기화  ·  전직과 장착 칸은 다시 개방\n\n" +
                    $"<color={HeadingColor}>유지</color>    고대주화, 시간의 티끌, 비전 지식, 경험의 서\n" +
                    "환생 레벨·경험치, 전직 해금, 장비와 강화 단계\n" +
                    "강화석, 뽑기권, 유물, 마탑, 프리셋, 최초 클리어 기록";
            }
            if (state.Realm?.Version >= 2)
            {
                string retired = LocalProgression.Balance(eCurrency.KingdomSupply) > 0 ||
                    LocalProgression.Balance(eCurrency.TrainingTome) > 0 ? "  ·  왕국 보급품과 훈련서 0" : "";
                return $"\n<color={HeadingColor}>초기화</color>    메인 1-1로 복귀  ·  왕국군 Lv. {state.ArmyLevel} → 1  ·  경험치 0\n" +
                    $"골드 {NumberNotation.Format(LocalProgression.Balance(eCurrency.Gold))}  ·  루비 {NumberNotation.Format(LocalProgression.Balance(eCurrency.Ruby))}  ·  전직 파편 {NumberNotation.Format(LocalProgression.Balance(eCurrency.ClassFragment))}  →  0\n" +
                    $"골드 강화와 루비 강화 모두 Lv. 0{retired}\n\n" +
                    $"<color={HeadingColor}>유지</color>    고대주화, 시간의 티끌, 비전 지식\n" +
                    "강화석, 장비·마탑 뽑기권, 전직, 장비와 강화 단계\n" +
                    "환생 레벨과 경험치, 유물, 마탑, 최초 클리어 기록";
            }
            if (state.Realm != null)
                return $"<color={HeadingColor}>초기화</color>  왕국군 Lv. {state.ArmyLevel} → 1  ·  경험치 → 0  ·  메인 1-1\n" +
                    $"골드 {NumberNotation.Format(LocalProgression.Balance(eCurrency.Gold))} → 0  ·  공격력·체력 골드 강화 → 0\n" +
                    $"<color={HeadingColor}>유지</color>  환생 레벨·경험치, 유물, 루비 강화, 골드 외 재화\n" +
                    "전직, 장비와 강화 단계, 마탑, 최초 클리어 기록";
            return $"<color={HeadingColor}>정산 후 초기화</color>  ·  메인 1-1로 복귀\n" +
                $"현재 확정 골드 {NumberNotation.Format(LocalProgression.Balance(eCurrency.Gold))} → 0\n" +
                $"골드 강화  공격력 {state.AttackLevel} → 0  ·  체력 {state.HealthLevel} → 0\n" +
                $"<color={HeadingColor}>유지</color>  왕국군 Lv. {state.AccountLevel}과 경험치, 전직, 장비와 강화 단계\n" +
                "마탑, 루비 강화, 골드 외 재화, 최초 클리어 기록";
        }

        private static void SetUnavailable(string reason, string status = "환생 불가", bool showSummary = true)
        {
            SetText(view.statusLabel, status);
            view.statusLabel.color = UguiTheme.Parchment;
            SetText(view.infoLabel, showSummary ? reason + "\n" + ResetSummary() : reason);
            view.confirmButton.interactable = false;
        }

        private static void SetText(TMPro.TMP_Text label, string text)
        { if (label != null && label.text != text) label.text = text; }

        internal static string FirstBoss(long startStage) =>
            $"{UserManager.CycleBossClears(startStage)+1}-11";

        private static string GetFailureMessage(
            eReincarnationFailureReason reason)
        {
            switch (reason)
            {
                case eReincarnationFailureReason.NotMainStage:
                    return "메인 일반 웨이브에서 환생할 수 있습니다.\n보스전·던전 종료 후 다시 확인하세요.";
                case eReincarnationFailureReason.StageRequirementNotMet:
                    var realm = RealmProgression.Current;
                    string boss = FirstBoss(realm?.Version >= 3 ? realm.CycleStartStage : RealmProgression.Starts[0]);
                    return $"이번 회차에 메인 {boss} 보스를 처치한 뒤\n일반 웨이브에서 환생할 수 있습니다.";
                case eReincarnationFailureReason.StateIsNotRunning:
                    return "메인 전투가 진행 중일 때 환생할 수 있습니다.";
                case eReincarnationFailureReason.MaximumLevel: return $"환생 레벨이 최대치({BalanceMath.ReincarnationCap})에 도달했습니다.";
                case eReincarnationFailureReason.Cooldown:
                    var s = KingdomIdle.Balance.LocalProgression.State;
                    long remaining = System.Math.Max(0,600 - (KingdomIdle.Balance.LocalProgression.UtcNow - s.LastReincarnationUtc));
                    return $"다음 환생까지 {remaining / 60}분 {remaining % 60:00}초";
                case eReincarnationFailureReason.DailyLimit: return "오늘 환생 3회를 모두 사용했습니다.\n한국 시간 자정부터 다시 가능합니다.";
                case eReincarnationFailureReason.RequestDuplication: return "전투 보상과 환생 결과를 확인 중입니다.";
                case eReincarnationFailureReason.NumericOverflow:
                    return "환생 수치를 계산할 수 없습니다.";
                default:
                    return "현재는 환생할 수 없습니다.";
            }
        }

        private static void Stretch(RectTransform rect)
        {
            if (rect == null)
                return;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
