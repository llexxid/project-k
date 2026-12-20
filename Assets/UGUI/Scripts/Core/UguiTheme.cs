using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.UGUI
{
    /// <summary>
    /// GameUI.uss에서 추출한 디자인 토큰.
    /// 에디터 생성기(프리팹 구성)와 런타임 상태 변경(탭 선택, 등급 색상)이 공용으로 사용한다.
    /// 모든 px 값은 기준 해상도 1080x1920 기준.
    /// </summary>
    public static class UguiTheme
    {
        // ── 기준 해상도 ──
        public const float RefWidth = 1080f;
        public const float RefHeight = 1920f;
        public const float MatchWidthOrHeight = 0f;

        // ── 레이아웃 상수 (USS px) ──
        public const float BottomBarHeight = 190f;
        public const float HudTopHeight = 170f;
        public const float PanelSheetHeightPct = 0.60f;
        public const float GuideSheetHeightPct = 0.72f;
        public const float PanelSheetMinHeight = 380f;
        public const float PanelCornerRadiusPx = 22f;
        public const float PanelPadding = 30f;
        public const float PanelCloseBtnSize = 144f;
        public const float StageAreaTop = 180f;
        public const float StageControlsBottom = StageAreaTop + 84f;
        public const float DropdownTop = 175f;
        public const float DropdownWidth = 720f;
        public const float HamburgerDropdownWidth = 90f;
        public const float PartyHudBottom = 202f;
        // 파티 HUD 15% 확대(초상화 78→90, 스킬 슬롯 40→46) 반영 명목 높이.
        // 여유를 포함한 이 예약 밴드를 기준으로 계산한다.
        public const float PartyHudHeight = 172f;
        // (구 좌측 마탑 스킬 슬롯 열 상수들은 HUD 제거와 함께 삭제 — 마탑은 AUTO 전용)
        // 마탑 환경 오브젝트 — 파티 HUD 예약 밴드(202~374) 위로 솟게 한다.
        // 원본 200x402(석조 망루 정면도 — 기존 아트를 레퍼런스로 각도만 정면 재생성).
        // 폭 272(300에서 ~9% 축소 — 화면 과점유 완화) → 표시 높이 ≈547, 발치 y=70, 꼭대기 y≈617.
        public const float MageTowerEnvWidth = 272f;
        public const float MageTowerEnvBottom = 70f;
        // 탑 **전체가 화면 안에** 들어와야 한다(이전엔 좌측 1/3 이 잘려 나갔다).
        // 폭 272, 중심 x=170 → 좌우 경계 34~306 으로 완전히 노출된다.
        // 스프라이트 안에서 탑이 정확히 중앙(99.5/100)이라 이 중심이 곧 탑의 중심이고,
        // 같은 축에 앵커된 수정도 자동으로 탑 중앙에 온다.
        public const float MageTowerEnvCenterX = 170f;
        public const float MageTowerCrystalSize = 118f;  // 수정 표시 크기 (탑 축소에 맞춰 132→118)
        // 탑 꼭대기 위로 띄우는 간격(수정 중심 기준). 수정이 커진 만큼 같이 올려야
        // 아랫부분이 총안에 파묻히지 않는다 — 반지름 59 + 여유 27.
        public const float MageTowerCrystalRise = 86f;

        // ── 폰트 크기 (USS px) ──
        public const float FontTitleBig = 72f;
        public const float FontPressHint = 30f;
        public const float FontLoginPopupTitle = 40f;
        public const float FontStageLabel = 36f;
        public const float FontDeathTitle = 42f;
        public const float FontPanelTitle = 60f;
        public const float FontTabIcon = 56f;
        public const float FontTabLabel = 36f;
        public const float MainNavIconSize = 64f;
        public const float FontCurrencyValue = 42f;
        public const float FontCurrencyName = 36f;
        public const float FontSectionTitle = 44f;
        public const float FontBody = 42f;
        public const float FontSmall = 36f;
        public const float FontBadge = 30f;
        public const float FontDamageText = 30f;

        // ── 공통 색상 ──
        public static readonly Color PanelSheetBg = Rgba(10, 10, 15, 1f);
        public static readonly Color BottomBarBg = Rgba(8, 10, 16, 0.92f);
        public static readonly Color ModalBg = Rgba(35, 30, 45, 0.96f);
        public static readonly Color LoginBoxBg = Rgba(28, 32, 48, 0.98f);
        public static readonly Color GachaResultBg = Rgba(30, 30, 50, 0.95f);
        public static readonly Color TextPrimary = Rgba(255, 244, 219, 1f);
        public static readonly Color TextSecondary = Rgba(213, 196, 165, 1f);
        public static readonly Color TextTertiary = Rgba(185, 172, 150, 1f);
        public static readonly Color AccentGold = Rgba(255, 235, 180, 1f);
        public static readonly Color AccentGoldStrong = Rgba(255, 220, 100, 1f);
        public static readonly Color AccentBlue = Rgba(60, 120, 220, 0.85f);
        public static readonly Color AccentBlueSoft = Rgba(110, 180, 255, 0.22f);
        public static readonly Color LoginBtnBg = Rgba(104, 72, 38, 0.98f);   // 러스틱 청동-브라운(골드 텍스트와 대비)
        public static readonly Color LoginBtnBorder = Rgba(170, 130, 70, 0.80f);
        public static readonly Color SuccessGreen = Rgba(60, 180, 80, 1f);
        public static readonly Color SuccessGreenBright = Rgba(100, 210, 130, 1f);
        public static readonly Color DangerRed = Rgba(180, 60, 60, 1f);
        public static readonly Color DangerRedBright = Rgba(220, 70, 70, 1f);
        public static readonly Color WarnRed = Rgba(255, 80, 80, 1f);
        public static readonly Color PurpleDeep = Rgba(100, 60, 180, 1f);
        public static readonly Color PurpleBright = Rgba(180, 80, 255, 1f);
        public static readonly Color DimLight = Rgba(0, 0, 0, 0.35f);
        public static readonly Color DimMedium = Rgba(0, 0, 0, 0.65f);
        public static readonly Color DimHeavy = Rgba(0, 0, 0, 0.70f);
        public static readonly Color SurfaceFaint = Rgba(255, 255, 255, 0.06f);
        public static readonly Color SurfaceLight = Rgba(255, 255, 255, 0.08f);
        public static readonly Color SurfaceMid = Rgba(255, 255, 255, 0.12f);
        public static readonly Color HpGreen = Rgba(120, 255, 120, 0.85f);
        public static readonly Color TimerAmber = Rgba(255, 200, 60, 1f);
        public static readonly Color ToastBg = Rgba(0, 0, 0, 0.70f);
        public static readonly Color HudTopBg = Rgba(0, 0, 0, 0.35f);

        // ── 러스틱 판타지 테마 (따뜻한 나무/가죽/청동) — 평평한 검정 배경 대신 리치한 웜톤 ──
        public static readonly Color RusticPanel = Rgba(50, 37, 35, 1f);
        public static readonly Color RusticPanelDeep = Rgba(34, 26, 28, 1f);
        public static readonly Color RusticBar = Rgba(34, 26, 28, 1f);
        public static readonly Color RusticBarDeep = Rgba(25, 19, 24, 1f);
        public static readonly Color RusticSurface = Rgba(78, 56, 44, 1f);
        public static readonly Color RusticSurfaceDark = Rgba(29, 24, 20, 1f);
        public static readonly Color Bronze = Rgba(174, 127, 73, 1f);
        public static readonly Color BronzeLight = Rgba(225, 170, 91, 1f);
        public static readonly Color Parchment = Rgba(255, 244, 219, 1f);
        public static readonly Color NavMuted = Rgba(213, 196, 165, 1f);
        // 청동 원정대: 정보·선택·행동의 역할을 분리한다. 밝은 면에는 InfoInk를 함께 사용한다.
        public static readonly Color InfoSurface = Rgba(239, 226, 195, 1f);
        public static readonly Color InfoInk = Rgba(40, 36, 28, 1f);
        public static readonly Color InfoMuted = Rgba(98, 81, 60, 1f);
        public static readonly Color ActionGold = Rgba(255, 210, 119, 1f);
        public static readonly Color RoyalBlue = Rgba(33, 83, 120, 1f);
        public static readonly Color SelectedBorder = Rgba(159, 195, 214, 1f);
        public static readonly Color RewardReady = Rgba(255, 218, 129, 1f);
        public static readonly Color DropdownBg = Rgba(38, 29, 21, 0.98f);
        public static readonly Color GuideHintBlue = Rgba(180, 200, 255, 0.75f);
        public static readonly Color EnhanceOrange = Rgba(220, 160, 40, 0.80f);
        public static readonly Color DisabledGrey = Rgba(100, 100, 100, 0.50f);

        // ── 버튼 역할: 금색=주요 행동, 어두운 면=보조 행동, 파괴는 별도 확인창 ──
        public static readonly Color BtnSpend   = ActionGold;
        public static readonly Color BtnConfirm = ActionGold;
        public static readonly Color BtnCancel  = Rgba(54, 43, 34, 1f);    // 취소/해제/닫기 — 다크 우드

        // ── 탭 선택 상태 (tab-btn-selected) ──
        public static readonly Color TabSelectedBg = AccentBlueSoft;
        public static readonly Color TabSelectedIcon = Rgba(255, 220, 150, 1f);
        public static readonly Color TabSelectedLabel = Rgba(255, 230, 180, 1f);
        public static readonly Color TabIndicator = Rgba(255, 205, 120, 0.95f);
        public static readonly Color TabNormalBg = SurfaceFaint;
        public static readonly Color TabNormalText = Rgba(255, 255, 255, 0.88f);

        // ── 등급 색상 (gacha-rarity-* / inv-rarity-*) ──
        public static readonly Color RarityNormal = Rgba(180, 180, 180, 1f);
        public static readonly Color RarityRare = Rgba(60, 140, 255, 1f);
        public static readonly Color RarityEpic = Rgba(180, 80, 255, 1f);
        public static readonly Color RarityClassFragment = Rgba(255, 200, 80, 1f);
        public static readonly Color RarityArcane = Rgba(100, 220, 180, 1f);
        public static readonly Color RaritySkill = Rgba(100, 220, 180, 1f);

        public static Color RarityColor(eEquipmentRarity rarity)
        {
            switch (rarity)
            {
                case eEquipmentRarity.Rare: return RarityRare;
                case eEquipmentRarity.Epic: return RarityEpic;
                default: return RarityNormal;
            }
        }

        /// <summary>표시 대상 재화의 강조 색 (파편/비전지식 카드 프레임 등).</summary>
        public static Color CurrencyAccentColor(eCurrency currency)
        {
            switch (currency)
            {
                case eCurrency.ClassFragment: return RarityClassFragment;
                case eCurrency.ArcaneKnowledge: return RarityArcane;
                default: return AccentGold;
            }
        }

        /// <summary>
        /// USS :active(scale 0.94~0.9, 밝기 하락) 대응 UGUI ColorBlock.
        /// pressed는 .mobile-tap-pressed(opacity 0.85)와 동일 감쇠.
        /// </summary>
        public static ColorBlock MakeColorBlock(float pressedMul = 0.80f, float highlightMul = 1.10f)
        {
            var cb = ColorBlock.defaultColorBlock;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(highlightMul, highlightMul, highlightMul, 1f);
            cb.pressedColor = new Color(pressedMul, pressedMul, pressedMul, 1f);
            cb.selectedColor = Color.white;
            cb.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.60f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.1f;
            return cb;
        }

        // Use the existing Image and its input state. Native PPU is 100, so the
        // multiplier is reciprocal to the on-screen size of one authored pixel.
        internal static void Trim(Image image, Sprite sprite, Color tint, float pixelSize = 3f)
        {
            if (image == null || sprite == null) return;
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1f / pixelSize;
            image.color = tint;
        }

        private static Color Rgba(int r, int g, int b, float a)
        {
            return new Color(r / 255f, g / 255f, b / 255f, a);
        }
    }
}
