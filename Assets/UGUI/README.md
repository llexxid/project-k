# UGUI 구조

공통 작업·아트·기기 검증 규칙은 [AGENTS.md](../../AGENTS.md)를 따른다.

## 코드와 에셋

| 위치 | 역할 |
|---|---|
| `Prefabs/Screens`, `Panels`, `Popups`, `Overlays`, `Huds`, `Items` | 인스펙터에서 편집하는 화면과 반복 위젯 |
| `Scripts/Core/UIManager.cs` | 화면·패널 스택, 뒤로가기, 토스트 |
| `UIViewCatalog.asset` | 프리팹·폰트·SFX·아이콘 참조 |
| `Scripts/Views/*Controller.cs` | 데이터 바인딩·사용자 동작 |
| `Scripts/Hud` | 파티·목표·전투 표시 |
| `Scripts/Bridges` | 씬별 화면 선택·전투·UGUI 연결 |
| `Scripts/Core/LoadingController.cs` | 전면 전환, 반투명 로딩 표시, 로딩 오류창 |
| `Scripts/Core/UguiTheme.cs` | 공용 색·기준 치수 |
| `Editor` | 프리팹 생성·부분 마이그레이션·검증 |
| `Art/Font/Galmuri11 SDF.asset` | UI 기본 폰트 |

## 실행·수정

### 화면 전환과 로딩

`UIManager.Loading`이 두 오버레이를 관리하고 `UIManager`가 입력과 보상 결과 순서를 관리한다. `LoadingIndicator`는 두 프리팹에서 같은 8장 이미지를 실제 시간 기준으로 0.1초씩 재생한다.

- **전면 로딩**은 타이틀과 게임 사이를 이동하거나 전장의 `StageDefinition.Type`이 달라질 때 사용한다. `Overlay_Loading`이 0.3초 동안 화면을 가린 뒤 화면을 교체한다. 준비 중에는 검은 배경 위에 원형 표시와 하단 문구를 띄우며, 프리팹의 문구 목록에서 2초마다 다른 문구를 고른다. 첫 타이틀은 검은 화면에서 시작한다. 화면이 준비되면 0.3초 동안 공개한다.
- **첫 전장**은 `LoadManager`에서 시작한 전환을 `GameManager`의 저장 복구·접속 정산부터 `StageManager`의 배경·대형·HUD 갱신과 첫 몬스터 배치까지 유지한다. `SceneRoutingBridge`는 씬 활성화 직후 화면을 연결한다. 전투와 보스 입장 연출은 전면 공개가 끝난 뒤 시작한다.
- **같은 콘텐츠 안에서 전장을 교체**할 때는 HUD를 유지하고 `CameraFade`로 전장만 가린다. 메인 전장 암전과 리소스 요청을 동시에 시작하고 둘 다 끝나면 적용한다. 암전 0.3초와 유예 0.4초를 `notBefore`에 반영해 리소스 대기가 1초를 넘길 때만 반투명 로딩을 표시한다. 메뉴가 열려 있어도 정산·전장 준비의 로딩 표시 시점에 입력을 막는다. 동일 전장의 일반 웨이브와 반복 세트도 배경을 재사용하면서 가리기와 공개를 각각 0.3초씩 진행한다. 전장 페이드만 진행 중이면 메뉴 조작을 허용하고, 공개가 끝나야 전투나 보스 연출을 시작한다.
- **반투명 로딩**은 `GameplayLoading.Scope`의 대기가 0.3초 이상이면 `Overlay_GameplayLoading`에 검정 불투명도 30% 배경과 원형 표시를 띄운다. 입력 차단은 요청 시점부터 별도로 적용하며 광고 시청 완료 후 지급 대기는 즉시 표시한다. 전면 전환이 끝나는 프레임에 남은 요청과 보상 결과를 다시 확인한다. 주기 사냥 정산·상태 조회·결과 카운트다운에는 로딩을 시작하지 않는다.

기존 씬·전장 진입 경로를 쓰는 콘텐츠는 진입 버튼에 로딩 호출을 추가하지 않는다. 독립 화면은 최상위 진입점에서 `await ui.Loading.RunTransitionAsync(PrepareAndApplyAsync, token)`을 한 번 호출한다. 준비 함수에는 화면 준비와 적용만 넣고 입장권 차감·보상 요청은 분리한다. 준비에 실패하면 화면을 가린 채 오류창을 표시한다. 저장 복구의 **다시 확인**은 `GameManager.RetryEconomyEntry()`로 이어진다.

### 획득 알림

`LootNotifications`는 서버 지급 결과를 클라이언트에 저장한 뒤 표시할 획득 내역만 보관한다. `LootFeedView`는 메인 화면의 가이드 퀘스트 아래에 아이콘·이름·수량을 표시하며 메뉴·모달이 열린 동안 대기한다. 전투 입력을 막지 않고 고정된 행을 재사용한다. 로그인이나 상태 조회를 획득으로 해석하지 않는다.

설정의 **루트피드** 탭에서 재화별·장비 등급별·마탑 스킬의 표시 여부를 바꾼다. 골드와 일반 장비는 기본으로 숨긴다. 기존 `settings_hideItem`은 전체 알림 숨기기로 유지하며 세부 선택은 `LootNotificationSettings`가 관리한다. 이 설정과 알림은 보상 지급·서버 API·저장 정책을 변경하지 않는다.

### 업데이트·점검 접속 검사

`Authentication → ClientAccessGate → OnLogIn / OnSignUpInitUser` 순서로 실행한다. PlayFab 인증 성공 후 검사하며, 통과 전에는 게임 데이터를 요청하거나 메인으로 이동하지 않는다. Bootstrap과 로그인 선택창은 기존대로 표시한다. 차단 화면은 기존 UGUI 카탈로그의 폰트·패널·버튼으로 런타임에 구성하며 뒤로가기·바깥 터치로 닫히지 않는다.

PlayFab Game Manager의 **Title Data**에 키 `ClientAccessPolicy`를 등록한다. 값은 다음 JSON이며, 최소 버전은 Player Settings의 Version과 같은 `MAJOR.MINOR.PATCH` 형식이다.

```json
{
  "minimumVersion": "0.22.0",
  "maintenance": false,
  "message": "서버 점검 중입니다. 잠시 후 다시 시도해 주세요.",
  "updateUrl": ""
}
```

업데이트를 요구하기 전 `updateUrl`에 실제 스토어 또는 배포 페이지의 HTTPS 주소를 넣는다. 빈 주소는 지원 버전 접속에는 영향을 주지 않지만, 구버전의 업데이트 안내에는 유효한 주소가 필요하다. `maintenance: true`면 버전 검사보다 점검 안내를 우선 표시하며 `message`는 일반 텍스트 200자까지 지원한다. 설정 키 미등록은 기존 접속 허용, 빈 값·잘못된 JSON·조회 실패·15초 무응답은 재시도 상태로 구별한다. `다시 확인`은 설정만 재조회하며 게임 초기화·보상 정산을 반복하지 않는다. 설정에는 비밀키나 계정 정보를 넣지 않는다.

Unity 메뉴 **KingdomIdle → Access → Skip Check in Editor**로 에디터에서만 검사를 건너뛴다. Play 전 설정하며 에디터를 다시 열면 해제된다. APK는 Development Build를 포함해 항상 검사한다. `KingdomIdle.Balance.ClientAccessAcceptance.Run()`은 버전 경계·점검 우선순위·잘못된 설정을 실제 서버 호출 없이 검증한다.

이 기능은 해당 코드가 포함된 앱의 로그인 진입 검사다. 이미 접속한 사용자를 퇴장시키거나 검사 코드가 없는 이전 APK·직접 API 호출을 막지는 않는다. PlayFab 설정 캐시로 변경 반영에 지연이 있을 수 있으므로 점검 시작 전 실제 적용을 확인한다. 이번 클라이언트 변경은 Azure 코드·PlayFab 운영 설정을 자동 변경하지 않는다.

루비 성장 카드는 `RubyProgression`의 서버 거래 상태를 읽는다. 강화·초기화 응답의 레벨·누적 지출·최고 레벨·초기화 날짜·루비 잔액을 적용하며, 미확정 요청이 있으면 해당 카드에 같은 요청 재시도와 서버 상태 확인을 제공한다. 초기화 예약은 일반 웨이브 종료 후 사냥 정산을 마치고 전송한다. 구 서버에서 성장 상태를 받지 못한 경우에는 거래 버튼을 비활성화한다. 로컬 재화 차감·환급은 수행하지 않는다.

### 공지·패치노트 발행

**패치노트**는 [앱에 포함한 원문](../_Project/Resources/PatchNotes)에서 읽는다. 파일명은 `PlayerSettings.bundleVersion`에 `.json`을 붙인 값이다. `appVersion`도 같은 버전으로 적고 `publishedUtc`에는 게시 시각과 시간대를 넣는다. 예시는 [0.32.2.json](../_Project/Resources/PatchNotes/0.32.2.json)이다. 본문은 줄바꿈(`\n`)을 유지하는 일반 텍스트다. [작성 기준](../../AGENTS.md#문서)에 따라 릴리스별 변경을 확인한다.

| 공지에서 찾기 어려운 문구 | 실제 상황으로 쓴 예 |
|---|---|
| 퀘스트 수령 편의 개선 | 원하는 보상만 받으려면 해당 퀘스트 옆의 [보상받기]를 누르세요. |
| UI 크기 조정 | 획득 알림의 가로와 세로를 각각 이전의 약 60%로 줄였습니다. |
| 재접속 안정성 개선 | 3-11 오크 보스를 처음 쓰러뜨린 뒤 다시 로그인할 수 없던 문제를 고쳤습니다. |

**일반 공지**는 [PlayFab Title News](https://learn.microsoft.com/en-us/xbox/playfab/live-service-management/game-configuration/title-communications/news/quickstart)의 제목과 게시 시각을 쓴다. 본문 예시는 `{"text":"11월 정기 점검 일정을 안내합니다.\n점검 중에는 게임에 접속할 수 없습니다."}`이다. 일반 공지에는 `appVersion`을 넣지 않는다.

- 타이틀은 로그인, 접속 정책 확인, 원격 자료 준비가 끝난 뒤 [현재 버전의 내장 글](Scripts/Views/ClientAccessGate.cs)을 기기마다 한 번 연다. 실제로 창을 연 뒤에만 버전을 저장한다. 같은 버전의 글을 수정해도 타이틀에서 다시 열리지 않는다.
- 인게임에서는 메뉴의 [공지]로 연다. [최근 온라인 글 20건과 설치 버전 이하 내장 글](Scripts/Views/BundledPatchNotes.cs)을 합쳐 최신순으로 표시하며, 같은 버전의 온라인 글이 있으면 목록에는 그 글이 나온다. 제목이나 본문이 달라지면 빨간 점이 다시 켜진다. 목록을 열면 표시한 글을 한꺼번에 읽음 처리한다. 창을 닫은 뒤 도착한 글은 읽지 않은 상태로 남는다.
- 두 창은 `LayerPopups` 아래에 있고 크기는 각 프리팹의 `Panel`에서 정한다. 제목과 닫기는 고정하고 본문과 목록만 스크롤한다.

**Unity 확인**은 `KingdomIdle → UGUI → 격리 패치노트 및 공지 검사`에서 실행한다. 버전·게시일·제목·본문·폰트 글자와 실제 두 프리팹의 표시, 스크롤, 닫기, 알림을 검사한다. 글자가 빠졌으면 `KingdomIdle → UGUI → Bake Authored Korean Glyphs`를 실행하고 다시 검사한다. 로그인 경로는 `GameTest → Notice Test → 타이틀 업데이트 안내 확인 기록 초기화`로 해당 기기의 현재 버전 표시 기록을 지운 뒤 별도로 확인할 수 있다.

### 광고 단독 테스트

`KingdomIdle → Ads → Open Test Scene`으로 `Scenes/AdMobTest.unity`를 열고 Play한 뒤 `광고 보기`를 누른다. 초기화·로드·재생을 자동 처리하며 SDK 보상 콜백을 받은 후 광고를 닫으면 완료 팝업을 표시한다. 중도 종료는 완료 처리하지 않고 실패 시 같은 팝업으로 재시도를 안내한다. Editor는 SDK 모의 광고이고, Android는 Google의 고정 테스트 광고 단위를 사용한다. 로그인·실제 재화 지급은 없다.

`KingdomIdle → Ads → Build Android Test APK`는 이 씬만 `.adtest` 패키지로 빌드한다. 기본 결과 경로는 저장소 밖 `../QA/AdMobTest/Android`이며, 출력 기준은 `LOBBY_QA_OUTPUT`으로 변경한다. 버전과 빌드 번호는 APK 이름에 포함된다. 기존 게임 앱과 별도로 설치할 수 있으며 Build Settings의 게임 씬 목록은 바꾸지 않는다.

빌드 중 `mainTemplate.gradle needs to be updated` 창이 나오면 `Yes`로 진행한다. Unity 6의 `packaging` 문법으로 갱신하는 안내이며 외부 의존성 관리자가 이전 문법을 다시 쓸 때 나타날 수 있다.

공통 호출은 `KingdomIdle.Ads.RewardedAdService.Show(adUnitId, (result, error) => ...)`다. `Completed`만 보상 자격으로 인정하고, 보상 저장 성공은 호출자가 확인한다. `Skipped`, `Failed`, `Busy`를 구별하며 요청당 한 번만 완료를 반환한다. 광고 준비는 60초 후 실패로 해제되고, `IsBusy`/`IsShowing`으로 진행 상태를 확인한다. 현재 Google 광고만 검증 대상으로 삼으며 미디에이션 추가 시 보상·닫힘 콜백 순서를 재검증한다.

### 게임 내 오프라인 광고 보상

접속 시 `OfflineRewardManager.Claim()`이 기본 골드·경험치를 먼저 저장한다. 선택창의 `보상 수령`은 추가 지급 없이 결과를 표시하고, `광고보고 보상 2배`는 `RewardedAdService.Show()`의 `Completed` 후 `TryGrantAdBonus(snapshot)`으로 최초 정산 금액을 한 번 더 저장한다. 광고 ID는 `RewardedAdService`의 `OfflineRewardAdUnitId`를 사용한다. Editor·Development Build에서는 공통 서비스가 `TestAdUnitId`로 대체하고 일반 Android 빌드에서는 운영 ID를 사용한다.

정산 ID·확정 금액·계정 세대는 읽기 전용 스냅샷으로 전달한다. 광고 전후와 저장 안에서 계정을 확인하고, `LocalProgression.Execute` 거래에서 추가 보상과 중복 방지 기록을 함께 저장한다. 경험치는 기존 레벨 상승 처리를 사용하며 처치·퀘스트 횟수는 추가하지 않는다. 광고로 일시정지된 사실을 유지하므로 SDK가 먼저 종료되어도 복귀를 새 오프라인 정산으로 처리하지 않는다.

선택창은 배경·뒤로가기로 닫히지 않는다. 광고 준비·시청·저장 중에는 두 버튼을 잠근다. 완료 후 저장 실패는 실행 중 기억하며 `보상 수령`으로 지급만 재시도한다. 다른 정산이 도착해도 기존 선택을 보존한다. 강제 화면 정리는 결과 팝업도 닫는다. `RewardPopupView.ShowOfflineRewards()`는 `LayerPopups`에 골드·경험치 합계를 표시하고, 광고일 때만 `보상 2배 획득`을 보여준다. 기존 우편·출석 결과 표시는 유지한다.

`OfflineRewardPopupPrefabGen.UpgradeAdRewardPrefabs()`는 기존 테마·폰트를 유지하며 실제 프리팹의 버튼과 참조를 갱신한다. 핵심 검사는 `OfflineRewardAdAcceptance.Run()`이다. 강제 종료 후 미지급 광고 보너스 복구, 미디에이션·서버 보상 검증·일일 광고 보상은 포함하지 않는다.

결과 확인 버튼은 기존 계층의 `Popup_RewardInfo/Panel/BtnOfflineConfirm`에서 편집한다. 기본 크기는 Canvas 기준 120×100이며 LayoutElement의 Min/Preferred Width·Height를 함께 바꾸고 Flexible Width·Height는 0으로 둔다. Panel은 Control Child Size Width 켜기, Child Force Expand Width 끄기, Upper Center 정렬을 사용한다. Header·ContentScroll·RewardScroll은 Flexible Width=1로 전체 폭을 유지한다. 확인 버튼만 오프라인 결과에서 활성화하며 별도 버튼 행은 사용하지 않는다.

`bootstrap → UGUI_UIRoot(DontDestroyOnLoad) → SafeArea → 화면/패널/팝업/오버레이`.
`LoadManager → SceneRoutingBridge → UIManager.ReplaceScreen`, 탐색은 `PushPanel`을 사용한다.
화면 치수는 1080px 기준이며 실제 CanvasScaler·SafeArea는 루트 프리팹에서 확인한다.

프리팹을 직접 수정하거나 대상 프리팹만 마이그레이션한다. **Generate All은 수동 편집을 덮어쓰는 초기 뼈대 생성기**다.
새 위젯은 View 참조 → Items 프리팹 → UIViewCatalog 참조 → 컨트롤러 데이터 바인딩 순서로 추가한다.
목록 생성은 패널을 열 때 수행한다. 큰 목록은 가상화·풀링을 검토한다.

## 공통 연출과 기능 안내

### 뽑기·상점과 하단 탐색

하단바는 **육성 → 왕국군 → 던전 → 뽑기 → 상점**의 다섯 메뉴다. 육성·왕국군·던전은 기존 크기를 사용하고, 뽑기·상점은 상단 정보·현재 왕국군 정보·하단바를 남긴 중앙 영역을 채우며 긴 본문만 스크롤한다. `UIManager`의 공통 패널 스택이 열기·닫기·뒤로가기·선택 상태를 처리한다.

육성·왕국군·던전은 기존 프리팹의 크기와 계산 코드를 보존한다. 루트 프리팹의 `UIManager.expandLegacyTabPanels`는 기본 false로, 기존 세 패널의 크기·왕국군 HUD 위치를 사용한다. true로 바꾸면 세 패널도 런타임에서 확장하며 뽑기·상점은 두 설정 모두 확대를 유지한다. 세 패널의 원래 프리팹을 다시 생성하거나 역변환할 필요는 없다.

`UIViewCatalog.panelGacha → Panel_Gacha`는 기존 장비·마탑 탭과 아트, 천장, 확률표·획득 가능 보상, 뽑기 버튼을 `GachaPanelView`의 직렬화 참조로 재사용한다. 상단의 제목·탭과 하단의 비용 재화 보유량·뽑기 버튼은 고정한다. 가운데 스크롤 본문은 `FeaturedArea → Tickets → Pity → Details` 순서다. 넓은 미리보기가 남는 높이를 채우고 그 아래 뽑기권 보유량, 장비 천장, 작은 확률표·보상 목록 링크를 배치한다. 장비 천장은 서버 최종 누적값을 `N / 40회`와 게이지로 표시하며 마탑에서는 숨긴다.

뽑기 스크롤은 `F.VScroll`의 마스크·입력·ContentSizeFitter를 유지한다. `GachaPanelView`는 뷰포트 높이가 바뀔 때만 Content의 최소 높이를 맞추고, 기존 세로 레이아웃에서 `FeaturedArea`만 남는 높이를 채운다. 부모 레이아웃으로 Content의 위치를 강제하지 않아 재화 표시 갱신에도 스크롤 위치를 보존한다. 화면이 짧아 최소 콘텐츠 높이를 담지 못하면 가운데 본문만 스크롤한다. `Tickets`는 현재 탭의 장비·마탑 뽑기권 보유량을 0장도 포함해 읽기 전용으로 표시하며, 기존 지갑 변경 알림으로 갱신한다.

`Popup_GachaRewards`는 열 때만 기존 보상 카드를 구성하며 `ModalBackHandler`로 닫힌다. 팝업은 패널의 자식이므로 가림·종료 수명을 함께 따른다.

뽑기 버튼과 결과창의 다시 뽑기는 현재 종류의 뽑기권을 먼저 계산하고, 부족한 횟수에만 고대주화 50개씩 표시한다. 실제 소비는 기존 가챠 API가 처리하며 응답의 재화 절대값을 적용한다. 티켓을 로컬에서 먼저 차감하지 않는다.

`UIViewCatalog.gachaRatesUrl`은 공개 확률표 주소다. 현재 탭에 따라 `#equipment` 또는 `#mage-tower`를 외부 브라우저로 연다. 사이트 소스는 게임 저장소 밖 `바탕화면/Ludos-Interactive/gacha-rates`에서 관리한다. 해당 폴더의 `generate_rates.py`는 서버 소스와 클라이언트 카탈로그를 대조하고 페이지와 검증 기록을 만든다.

미리보기와 결과창은 아이콘이 없는 재화 보상에 `RewardPresentation.Icon`의 공통 이미지를 사용한다. `GachaPanelValidation.CheckResultCurrencyIcons()`는 Play Mode에서 서버 DTO 변환·전직 파편/비전 지식 아이콘·합산 수량을 표시용 데이터로 검사한다([0.20.1 검증 기록](../../AI/validation/gacha-result-icons-20261102/README.md)).

`GachaResultPopupController`는 확정된 결과를 합산·정렬한 뒤 장비·마탑 결과 카드에 `GachaCardReveal`을 런타임으로 연결한다. `GachaRevealBorder`가 카드 테두리의 경로와 발광을 그리며, 기존 `Item_GachaCard`의 아이콘·문구 참조를 사용한다. 마탑은 스킬 결과와 기타 재화에 서로 다른 연출 시간·강조색을 전달하며 실제 스킬 희귀도나 획득 확률을 만들지 않는다. 공용 미리보기 카드에는 연출을 붙이지 않는다. 시간과 공개 순서는 [프로젝트 행동 규칙](../../AGENTS.md)의 뽑기 결과 규격을 따르며 결과 데이터·서버 거래는 변경하지 않는다.

`UguiTypeNavPass.ApplyMainNavigation()`은 기존 `Screen_Main`에 상점 탭만 추가·연결한다. `GachaPanelPrefabGens.Prepare()`는 현재 뽑기 프리팹의 콘텐츠를 새 패널 크기에 맞춰 재배치한다. 정상 로그인 후 `GachaPanelValidation.Run()`으로 비율·안전 영역 모의·HUD와 하단바 유지·팝업·천장 표시를 검사한다. 0.20.0의 전체 화면 구성과 `Panel_Gacha_Old`, 당시 `Recordings/Gacha20261101`·`AI/validation/gacha-fullscreen-20261101` 기록은 과거 구현 출처이며 현재 레이아웃의 규격으로 사용하지 않는다. 새 캡처·성능 수치·QA 기록은 저장소 밖에 보관한다.

`bootstrap/GameManager → Direction.TutorialManager → TutorialPlayer → TutorialSurface → TutorialView`로 실행한다. Manager는 큐·저장·계정 수명을 소유하는 MonoBehaviour이고 Player와 화면 연결부는 일반 C# 클래스다. 실제 프리팹 참조·레이아웃·입력 필터는 MonoBehaviour View가 담당한다.

`Assets/_Project/Data/Direction/`의 `guide_development`, `guide_kingdom_army`, `guide_dungeon`, `guide_gacha`, `guide_mage_tower`는 독립 실습 SO다. 육성은 공격력 1회 강화, 왕국군은 대표 캐릭터의 종합·장비·전직 정보 열람, 던전은 입장 없는 정보 열람, 뽑기는 장비·마탑 스킬 각각 1회 실습이다. 기존 `first_start_menus`와 `first_reincarnation_guide`도 설명형으로 유지한다. 이전 설명형 완료를 새 실습 완료로 이관하지 않는다.

```csharp
// SO를 직접 전달하면 카탈로그 등록 없이도 요청할 수 있다.
bool accepted = Direction.TutorialManager.Instance.RequestPlay(sequenceSO);
// ID 호출은 bootstrap의 sequences에 SO를 등록해야 한다.
Direction.TutorialManager.Instance.RequestPlay("guide_development");
```

반환값은 접수 여부이며 완료 여부가 아니다. 동일 ID가 실행·대기 중이거나 이미 완료·건너뛰기 상태이면 거절하며 `LastError`로 이유를 제공한다. 다른 ID는 FIFO로 진행한다. `CancelCurrent()` 또는 실습의 ‘나중에 계속’은 완료·건너뛰기를 기록하지 않는다. 설명형만 `preview:true`로 저장 없이 반복할 수 있으며 실습형 preview는 거절한다.

### 데이터와 완료 조건

`Create → KingdomIdle → Direction → Sequence`로 SO를 만든다. 계정 저장에 사용하는 sequence ID와 각 단계 ID는 출시 후 다른 의미로 재사용하지 않는다. 단계에는 제목·본문·대상·배치, `context`(필요 화면), `completion`(Confirm/Click/Action), 클릭 이후 `destination`, `allowedTargets`, `allowScroll`을 설정한다. Action은 AttackOnce/EquipmentPullOnce/SkillPullOnce 중 하나다. `grantPracticeCoins`는 두 뽑기 Action에만 설정한다. 기존 SO의 추가 필드 기본값은 설명 확인/Main으로 호환된다. 본문의 `{dailyTickets}`는 실제 던전 카탈로그 값으로 치환한다.

- Confirm: 안내 카드 확인으로 완료한다. 지정한 스크롤만 허용할 수 있다.
- Click: 기존 실제 버튼을 누르고 목적 화면이 열린 것을 확인한다.
- Action: 기존 강화·뽑기 거래가 저장된 후 완료한다. 뽑기는 결과 창의 확인 버튼도 직접 누른다. 최대 강화 상태는 설명 확인으로 대체한다.

`FeatureGuideAnchor.Bind`로 컨트롤러가 동적 UI를 등록한다. Anchor는 자기 RectTransform만 해제해 늦은 Destroy가 새 등록을 지우지 않는다. 새로운 기능 대상은 대상 ID, 컨트롤러 등록, 화면 문맥 복원을 함께 추가한다. SO에 하이어라키 경로나 임의 메서드명을 저장하지 않는다.

### 저장과 입력 수명

장비 안내의 `ArmyEquipment`는 길이가 가변적인 콘텐츠가 아니라 실제 `ScrollRect.viewport`를 등록한다. View는 활성 조상 `RectMask2D`와 강조 영역을 교차해 화면 밖 콘텐츠가 전장까지 강조되지 않게 하며, 뷰포트 안내에서는 스크롤 위치를 자동으로 이동하거나 테두리를 확대하지 않는다.

`guide_mage_tower`는 **실제 마탑 탭 → 스킬 목록 → 장착 버튼 설명 → 해제 버튼 설명**의 네 단계다. `RequestPlay("guide_mage_tower")`로 요청하거나 Unity 상단 `GameTest → Guide Test/실제 계정 저장/5 마탑 스킬` 메뉴에서 실행한다. 장착·해제 실습은 요구하지 않으며 보유 스킬이 없어도 설명 확인으로 완료한다. `MageTower` 문맥은 기존 스킬 팝업을 정상 진행 화면으로 인정하고 미확인 단계 재개 시 복원한다. 마지막 확인 또는 건너뛰기 후에는 팝업을 닫는다. 진행 기록만 저장하며 스킬 소유·장착·재화는 변경하지 않는다. 에셋 누락 복구는 `KingdomIdle/Direction/Prepare mage tower guide`로 가능하다.

안내 진행은 로그인/상태 조회의 `Tutorials`에서 읽고 `OnSaveTutorialProgress` 성공 응답을 받은 뒤 다음 단계로 진행한다. 기존 `game-direct:` 진행과 과거 실습 성공 기록은 남겨 두되 이관하거나 재개 판단에 사용하지 않는다. 서버 기록 미수신·저장 실패는 미진행으로 덮어쓰지 않는다. 현재 세션에서 새로 받은 강화·뽑기 성공 응답은 해당 실습의 중복 조작을 막는 데만 사용한다. 주화 지급은 기존 `OnClaimGuideReward`가 안내·단계 ID별 일회 지급을 처리하며 지급 기록·재화는 초기화하지 않는다. 계정 전환은 이전 요청·대기열·지연 콜백을 무효화한다.

`FeatureGuideInputGate`는 실제 최상단 레이캐스트 대상이 허용 버튼인지 검사한다. 밝은 구멍 안이라고 모든 터치를 통과시키지 않는다. 설명 카드와 지정된 읽기 스크롤 외 조작은 막고, 버튼 복제·부모 이동·경제 처리 대체는 하지 않는다. 필요한 패널·결과 팝업은 안내 흐름에 포함하며 무관한 모달·로딩에서는 숨기고 입력 차단을 해제한다. 돌아오면 미확인 단계의 화면을 복원한다. 자동 전투 시간 배율은 변경하지 않는다. 뒤로가기는 건너뛰기이며 정상 완료 후 메인 화면으로 돌아간다.

### 직접 실행과 검증

bootstrap부터 Play하고 메인 화면에 진입한다. Unity 상단 `GameTest → Guide Test/실제 계정 저장` 메뉴에서 다섯 개를 각각 또는 순차 요청한다. 편집 모드에서는 메뉴가 비활성화된다. 실제 계정 결과가 저장되므로 완료 후 다시 실행되지 않는 것이 정상이다. 환생 설명은 별도 미리보기 메뉴로 확인한다. 에셋 연결 복구는 편집 모드 `KingdomIdle/Direction/Prepare interactive guides`를 사용하며 기존 SO의 수동 편집은 덮어쓰지 않는다.

과거 로컬 저장 계약을 전제로 한 `Validate isolated guide acceptance`는 실행을 거절한다. `KingdomIdle/Direction/Validate isolated guide preview`는 GameView를 540×960 같은 세로 비율로 설정한 뒤 실행하며 순수 미리보기·입력·표시 검사를 유지한다. 서버 진행의 비통신 검증은 `ServerTutorialAcceptance.Run()`을 사용한다. Editor 검증은 실제 서버 로그인과 Android 기기 검증을 대신하지 않는다.

로그인·서버 상태 적용 후 메인 스테이지가 시작될 때 `RequestIncompleteGuides()`가 육성·왕국군·던전·뽑기·마탑 안내의 서버 기록을 확인한다. 로그인 수단과 신규 가입 여부를 구별하지 않으며 서버가 빈 기록을 반환한 계정만 처음부터 요청한다. 로그인 세대마다 한 번만 요청하므로 던전 복귀로 반복 실행하지 않는다. 완료·건너뛰기한 안내는 제외하고 중간 진행은 서버에 확인된 다음 단계부터 이어간다. 동일 계정의 진행을 기기와 설치본 사이에서 공유하며 기존 로컬 진행은 업로드하지 않는다. 서버 데이터가 아직 없으면 자동 안내를 보류한다.

과거 `Validate new player startup`은 로컬 원장에 의존한 검사이므로 실행을 거절한다. 새로운 서버 진행 검사는 원본 로컬 기록 보존, 누락 스냅샷 보류, 정상 빈 기록 시작, 완료 억제, 계정 전환과 저장 응답 처리를 구분한다. QA 결과는 레포지토리 밖에 보관한다.

`GameTest` 순차 실행은 현재 계정에서 미완료인 안내만 요청한다. 완료·건너뛰기 항목은 ID와 함께 `안내 생략` 일반 로그를 남기며 기록을 초기화하지 않는다. 패널 복원 직후 대상이 화면·마스크 밖에 있으면 `TutorialView.TryRefreshLayout`은 false를 반환하고 호출자가 입력·참조를 정리한다. Player가 같은 미확인 단계를 다시 표시하므로 일시적인 레이아웃 미준비를 완료나 오류로 취급하지 않는다.

튜토리얼 서버 초기화 API가 없으므로 기존 실제 계정의 안내 초기화 메뉴는 실행하지 않는다. 로컬 진행·실습 성공·체험 주화 지급 기록이나 보유 재화·강화·장비·스킬을 지우지 않는다. 순수 미리보기와 격리 응답 검증으로 재현하고, 실제 계정 테스트는 서버에 남아 있는 진행부터 이어간다.

## 전투 HUD

- `CompactHudBuilder.Apply`: `Screen_Main`, `Panel_Guide`, `Item_GuideStepRow`를 갱신한다.
- 메인 상단 두 줄: 재화 바 아래 `WaveHudView`의 스테이지 선택·처치 진행도, 그 아래 `GuideGoalView`의 가이드 한 줄. 클리어 스테이지에서는 선택 버튼과 `최고 스테이지 이동`만 표시한다. 기존 목표 이동·보상 수령 기능은 유지한다.
- `StageSelectPopupView/Controller`는 `Popup_StageSelect`를 카탈로그에서 열고 `StageManager.TryMoveToMainStage`로 이동한다. `CycleFrontierStage`는 이번 환생의 최고 도전 가능 위치이며 영구 클리어 기록과 분리한다. 구 저장은 현재 위치·이번 환생의 보스 클리어로 확인되는 위치만 복원한다.
- 던전은 메인 스테이지·가이드를 접고 상단에 목표·남은 시간을 표시한다. 하단 `메인 스테이지 복귀` → `Popup_DungeonReturnConfirm`의 확인에서만 기존 복귀 경로를 호출한다. 클리어 결과의 카운트다운이 끝나면 같은 난도에 재도전한다. 다음 던전 도전을 선택하면 다음 난도를 요청한다. 입장권이 없으면 메인으로 복귀한다.
- 마탑 수동 스킬은 상단 스테이지 위치와 분리하여 우하단 왕국군 HUD 위에 유지한다. `StageBadgeAnchor`의 상단 모드는 위치를 움직이지 않고 기존 메뉴 숨김만 처리하며, 하단 던전 복귀 행은 왕국군 HUD 위에 정렬한다.
- 햄버거 메뉴에서 공지를 열 수 있다. 반복 사냥 중 스테이지 이동과 보스 자동 도전 설정은 스테이지 HUD에서 조작한다.
- `Panel_Guide`는 가이드·일일·주간·업적 네 탭을 제공한다. 상단 현재 퀘스트 카드는 가이드 탭에서만 표시하며 HUD와 같은 `QuestManager` 데이터를 쓴다.
- 하단 다섯 탭은 육성·왕국군·던전·뽑기·상점이다. 기본값 `expandLegacyTabPanels=false`에서 육성·왕국군·던전은 기존 시트 크기를 사용하고 뽑기·상점만 상단 정보와 왕국군 HUD 아래를 채운다. 시트가 열리면 HUD 목표 카드는 숨긴다.

`UguiPolishPass → UguiTypeNavPass`는 기존 스타일 보정 도구다. 스테이지 HUD의 부분 적용은 `StageHudPreparation.Apply`를 사용한다. `Screen_Main`과 두 신규 팝업, 카탈로그 참조만 저장하며 공용 스킨이나 다른 패널은 재생성하지 않는다.
일반 글자는 Galmuri11 기본 굵기·공유 머티리얼, 전투 숫자·컷인만 필요한 외곽선을 사용한다.
1080px 기준 패널 제목 40, 주요 버튼 30–34, 설명 26–28, 하단 라벨 30. 아이콘은 Layer Lab `PictoIcon/64` 명시 경로를 사용한다.

## 퀘스트 패널

`UIManager → GuidePanelController.Populate → BalanceQuestPanel.Bind`로 연결한다. `GuidePanelView`는 탭 부모·현재 가이드 카드·스크롤 목록의 직렬화 참조를 보관한다. 패널 데이터는 `QuestManager.GetSnapshot(SelectedCategory)`에서 읽는다.

- 공용 `Items/Item_NavTabButton.prefab`을 패널마다 네 개 생성하고 `NavTabButtonView`로 선택 상태를 표시한다. 선택 탭이 바뀌면 기존 스크롤 목록 하나에 해당 범주만 바인딩한다.
- 최초 열기는 가이드 탭이다. 다른 패널에 덮였다 돌아오면 선택을 유지하고 최신 값을 다시 읽는다. 완전히 닫힌 패널은 파괴되므로 새로 열면 가이드부터 시작한다.
- 현재 계정 또는 선택 범주의 변경만 목록에 반영한다. 수령 완료 행은 가득 찬 게이지·낮춘 색상·비활성 `완료` 버튼으로 남긴다. 일일·주간 완료 행은 현재 기간에만 남으며, 이전 기간 미수령 보상은 수령 또는 만료 전까지 별도 기간 표시와 함께 보관한다.
- `GuideStepRowView.SetQuest`가 재화 아이콘(복수 보상 포함)·수량·종류와 내용·진행바를 표시한다. 우측 `보상받기`는 표시 당시 `QuestClaimToken`의 퀘스트 하나만 `TryClaim`으로 요청한다. 수령 후 `완료`는 서버 확정 상태를 표시하며 미완료의 기존 `이동` 기능은 유지한다.
- 탭 바로 아래 `모두받기(N)`는 클릭 당시 현재 탭에서 수령 가능한 토큰만 기존 `TryClaimTab`으로 처리한다. 수령 가능 0개 또는 처리 중에는 비활성화한다. 탭별 레드닷은 메뉴와 동일한 `NotificationDot`·카탈로그 `circle`을 사용하며 탭을 열어도 미수령 보상이 남으면 유지한다. 비선택 탭의 진행 변경도 알림에 반영한다.
- `QuestNavigation`은 가이드 HUD와 카드의 화면 이동을 공유한다. 메뉴는 스택에 쌓아 복귀 상태를 보존하고 전투 목표는 패널을 닫는다. 마탑·환생은 기존 팝업을 사용하며 오프라인 수령/일괄 목표처럼 직접 이동할 화면이 없는 항목은 `진행 중`으로 표시한다.
- `CompactHudBuilder.ApplyQuestTabs`는 기존 `Panel_Guide`에 탭과 고정 수령 바·직렬화 참조만 적용한다. 다른 HUD·공용 버튼 프리팹을 재생성하지 않는다. 구조와 학습용 설명은 `AI/quest-tabs-implementation-20260918.md`에 기록한다.

## 검증 진입점

- `KingdomIdle/UGUI/Validate/Check view wiring`: 직렬화 참조·missing script.
- `StageHudValidation.Run()`: 명시적으로 연 `balance-qa-stage-hud-*` 계정의 Editor Play에서 스테이지 선택·최고 이동·던전 복귀·환생 기록과 네 화면 크기를 검사한다. 일반 계정에서는 실행을 거절한다.
- `KingdomIdle/UGUI/Run client regression checks`: 기존 클라이언트 회귀 검사.
- `KingdomIdle/UGUI/Apply compact battle HUD`: 이번 HUD 프리팹 적용.
- `KingdomIdle/UGUI/Apply quest category tabs` / `CompactHudBuilder.ApplyQuestTabs`: 퀘스트 패널의 탭 컨테이너·직렬화 참조만 적용.
- `KingdomIdle/UGUI/Apply quest reward cards` / `QuestCardPrefabBuilder.Apply`: 기존 행 프리팹의 GUID와 참조를 보존하며 보상·진행바·행동 버튼을 연결한다. 기존 전체 생성기도 같은 업그레이드를 사용한다.
- `KingdomIdle.UGUI.Editor.QuestTabAcceptance.Run()` / `RunClaimFailureRecovery()`: 빈 씬 PlayMode에서 실제 프리팹·메모리 서버 DTO·외부 HTTP를 막는 transport로 탭별 수령 표시, 레드닷, 개별·일괄 요청 토큰과 실패 복구를 검사한다. 사용자 프로필을 열거나 실제 서버 보상을 지급하지 않는다.
- `TitleLobbyDeviceBuild.Build`: `.lobbyqa` ARM64 Development 진단 APK. `BuildForManualTesting`은 같은 패키지를 사용하면서 자동 진단·테스트 계정 주입을 제외한다. `LOBBY_QA_OUTPUT`으로 출력 위치, `DEVICE_BUILD_PURPOSE`로 용도를 지정한다. 앱·APK 이름에는 용도와 버전·빌드 번호를 넣으며 빌드마다 versionCode가 증가한다. 성공한 APK 경로와 메타데이터는 출력 폴더의 `build.json`에서 읽는다. 기기 정리·최종 설치 기준은 [프로젝트 지침](../../AGENTS.md)을 따른다.
- `BalanceEditorValidation.BuildAndroidForManualTesting`: 밸런스·저장 데이터 이관·직렬화 참조 검사를 실행하고 글리프를 준비한 뒤 직접 플레이용 APK를 만든다.
- `CompactHudBuilder.ApplyAndBuild`: HUD 적용 후 위 Android 빌드.
- `BattleHudDeviceProbe`: QA 빌드 전용 HUD 상태·레이아웃·진행 fixture. 일반 배포에는 포함되지 않는다.

Android 검사 도우미와 실행 결과는 저장소 밖 QA 보관 폴더에서 관리한다.

## 마탑·뽑기

`MageUiPreparation`은 스킬 셀, 개화 선택이 있는 상세 창, 목재·청동 뽑기 버튼과 결과 창을 준비한다. 현재 로스터는 ID 6·8을 제외한 8종이며 제거된 ID를 재사용하지 않는다. 스킬 등급은 없으며 청동 테두리와 문구로 장착, 보라색과 아이콘 변형으로 개화를 표시한다. 스킬 셀은 재사용한다. `MageSkillPresentation`은 등록 SO와 저장 상태를 읽는다. `GachaButtonFlare`는 unscaled-time 가장자리 청색 연출을 재사용하며, 저사양에서도 재화 차감 시점·취소 동작은 동일하다. 창을 닫으면 차감 전 연출을 취소하고 연속 터치에는 한 번만 차감한다.

마탑 Android 검증 도우미와 상세 기록은 저장소 밖 QA 보관 폴더에서 관리한다.

`MageManualCastHud`는 자동 시전을 끄면 장착 슬롯을 우측 스테이지 표시 위로 순서대로 펼치고 다시 켜면 대응하는 퇴장 애니메이션으로 접는다. 준비 상태는 점등하고 쿨다운은 시계 방향 음영과 남은 초로 표시한다. 탭은 자동 조준 시전, 드래그는 전투 지점 지정이다. `MagicAimGraphic`은 실제 원형 판정 반경을 쿼터뷰 타원으로 투영하고 전장 도트 크기에 맞춰 표시한다. 빈 슬롯은 숨기며 UI 위 드롭, 화면 밖, 전투 전환, 포커스 상실은 시전 없이 취소한다. 얼음 송곳과 유성우는 탭으로만 시전한다.

장비와 가방은 `VirtualEquipmentGrid`로 화면에 보이는 카드만 만든다. 보관함 초과 보상은 기존 수량형 저장 구조에 영구 보관하여 전투·던전·뽑기를 막지 않는다. `EquipmentData.DisplayName`은 화면용 이름이며 기존 저장 키와 아이템 코드는 유지한다. 상세 스탯은 실제 `PlayerStatus` 계산을 사용하고 변경된 계산식만 다시 그린다.

`EquipmentManager.OnEquipmentStateChanged`는 저장된 장비·보류함·예비보관함·자동 분해 설정이 바뀌고 캐릭터 장착·능력치 복원까지 끝났을 때 발행한다. 인벤토리는 이 알림을 프레임당 한 번 처리하며 필터·스크롤과 열려 있는 장비 상세를 유지한다. `OnActionCompleted`는 결과 안내와 강화 후 상세 대상 ID 보정을 맡고, 실제 화면 갱신은 `InventoryPanelView.LateUpdate`에서 처리한다.

`InventoryPanelController`의 재료·기타 탭은 기존 `EquipCellView`에 `RewardPresentation`의 아이콘·이름과 지갑 보유 수량을 연결한다. 강화석은 재료, 장비·마탑 뽑기권은 기타에 표시하며 수량이 0이면 슬롯을 숨기고 모두 없으면 빈 상태 안내를 표시한다. 재화 카드는 공통 청동색을 사용하고 장착·스탯·희귀도 동작은 제공하지 않는다. 클릭 설명은 `RewardPopupView.ShowItem()`을 재사용하며 잔액 변경 시 표시를 갱신한다. 전체·장비 탭의 구성과 장비 필터는 유지하고, 인벤토리 전용 수량 저장이나 뽑기권 사용 경로는 추가하지 않는다.

현재 검증 진입점은 `PlayabilityRevisionPreparation.Validate`, Unity 실행 검사 `KingdomIdle.UGUI.Editor.PlayabilityLiveValidation.Run`, Android `AI/qa/mage/playability_checks.py`다. 증거는 `Recordings/PlayabilityRevision`과 [플레이 개선 검증 기록](../../Docs/ArtPreparation/PLAYABILITY_20260918.md)에 있다.

세션 이동 경로는 `PlayabilityRevisionPreparation.ValidateSessionRoutes`로 검사한다. 가이드 이동은 대상 탭을 한 번 지정하고, 스테이지 배지는 반복 사냥에서 다음 구간 도전을 제공한다. 프로필은 실제 진행 수치를 읽으며 던전 팝업은 짧은 웨이브 전환 동안 입장 요청을 유지하고 닫기 시 취소한다.

퀘스트 병합(2026-09-21): UI는 `QuestManager`의 snapshot/event를 읽고 수령은 `TryClaim`으로 요청한다. `LocalProgression`의 0.75초 스킬 자동 저장 성공 뒤 기존 변경 알림으로 갱신하며 별도 표시 타이머는 두지 않는다. 이동은 목표 ID까지 전달해 소환·장비·전직 탭을 선택한다. 프리팹 배치는 퀘스트 카드 작업본을 유지하고 외부 에셋 참조는 프로젝트 내 작업본으로 연결한다.

퀘스트 배치를 지원하는 서버에서는 단건·가이드 HUD·선택 탭 모두받기를 공통 경제 대기열에 넣는다. 클릭 즉시 보상 팝업과 예상 재화를 표시하고 가이드 HUD에는 서버가 내려준 다음 단계를 앞당겨 표시한다. 팝업을 닫아도 수령은 계속된다. 서버가 확정한 지급액과 진행을 반영하며, 닫힌 팝업의 수령 실패는 토스트로 알린다. 미지원 서버에서는 기존 수령 API를 사용한다.

## 상점

하단바 맨 오른쪽 `상점`은 목재·청동 테마 패널을 연다. 상단 정보·현재 왕국군 정보·하단바를 유지하고 그 사이를 채우며 상품 목록만 스크롤한다. 추천·주화 / 골드·매일 광고 세 탭과 11개 상품은 유지한다. `ShopCatalog`가 안정 상품 ID·예정 가격·수량을 관리하며 `ShopPopupController`는 현재 고대주화 잔액과 기존 `QuestEconomy` 기준의 골드 환산을 읽는다. 구매·교환·광고 제거 구매는 준비 중 토스트만 표시한다. 매일 광고 두 상품은 기존 `RewardedAdService`를 재사용하며 장비는 `ShopEquipmentAdUnitId`, 마탑은 `ShopMageAdUnitId`로 광고 단위를 구분한다. Editor·Development Build는 테스트 광고를 사용한다.

일일 광고는 이미 연결된 `ShopAdRewardService`의 서버 지급 경로를 유지한다. `Completed` 후 `OnClaimAdReward(ShopDaily)`를 요청하고, 서버가 반환한 재화 절대값과 수령 기록을 적용한다. 상품별 한국 날짜의 수령 가능 여부와 지급량은 서버가 판정하며 UI는 받은 기록을 표시한다. 이번 패널 개편은 광고 시작일·중복 지급·저장 재시도 등 보상 정책이나 서버 요청을 바꾸지 않는다.

시청 중에는 두 광고 버튼이 잠긴다. 중단·실패는 횟수를 소비하지 않는다. 완료 후 저장 실패는 같은 실행 중 기억하고 `보상 다시 받기`로 광고 없이 재시도한다. 상점 패널을 닫아도 이 권리는 유지되지만 앱 강제 종료 후 미지급 보너스 복구는 지원하지 않는다. 계정 전환은 이전 요청을 거절한다. 성공 결과는 기존 `RewardPopupView.ShowRewards()`로 표시한다.

뽑기권은 서버 지갑의 `EquipmentTicket=8`, `MageTicket=9`를 기존 로컬 모델에 반영하며 재화 ID는 바꾸지 않는다. 두 항목의 보유 수량과 오늘 수령 여부는 상점에 표시하고 각 뽑기 탭에도 해당 뽑기권 보유량을 보여 준다. 뽑기에서는 해당 종류의 티켓을 우선 사용한다. 결과 아이콘은 기존 상자·지팡이를 재사용한다.

`ShopPopupPrefabGen.Rebuild`는 상점 프리팹과 기존 메인의 상점 버튼·카탈로그 참조를 갱신한다. 상점 안내 문구는 실제 프리팹과 생성 코드에 함께 반영한다. 오프라인 보상 상한은 8시간이며 상점의 일일 광고 수령 기록과 오프라인 광고 정산은 독립적이다.

`ShopPopupPrefabGen.Validate`는 상품·프리팹 참조를 검사하고 `ValidatePlayMode`는 격리 계정에서 메뉴·탭·구매/교환 미리보기·닫기·재사용을 확인한다. 광고 지급 검사는 `ShopAdRewardAcceptance.Run()`을 사용한다.

장비·마탑 일일 광고는 종류별로 한국 시간 하루 한 번, 뽑기권 2장씩 지급한다. 광고가 실제로 열린 시각을 서버 기준으로 보정해 `ActualOpenedUtc`로 보낸다. 로딩 중 자정이 지나면 새 날짜에 해당하며 시청 도중이나 지급을 재시도하다 자정이 지나도 처음 열린 날짜를 쓴다. 수령 기록은 서버가 확정한다. 로컬에서 날짜나 저장 파일을 바꿔 이미 받은 보상을 초기화하지 않는다. `ShopAdRewardAcceptance.RunReset()`은 초기화 거절과 기존 보유량·수령 기록 보존을, `RunServerFailureRecovery()`는 응답 유실과 재시도를 확인한다.

## 서버 우편함·공통 보상 표시

0.26.0은 우편 보상을 기존 `Protocol.Message.Data.eCurrency` enum과 양수 long 수량의 목록으로 입력한다. 루비(Ruby)·고대주화(AncientCoin)·장비 뽑기권(EquipmentTicket)·마탑 뽑기권(MageTicket)을 포함한 서버의 10종 재화를 한 통에 최대 10행까지 첨부할 수 있다. `보상 추가` 후 종류·수량을 정하고 필요 없는 행은 삭제한다. 새 행의 수량은 0으로 시작해 운영자가 직접 정해야 발송할 수 있다. 원본 요청은 종류·수량·순서를 그대로 고정하며 같은 종류의 행도 임의 합산하거나 버리지 않는다. 구형 Gold 초안과 이미 고정된 단일 골드 요청을 보존하고 다중 보상 요청도 전체 목록을 복원한다. 기존 서버 계약을 사용하므로 추가 Azure 배포는 필요하지 않다.

0.25.0은 같은 에디터 창을 전체 발송·발송 이력·개별 중지까지 확장한다. `발송 대상`에서 지정(줄바꿈/쉼표 구분 1~100명) 또는 전체를 고르고 KST `yyyy-MM-dd HH:mm:ss`로 기간을 입력한다. 전체는 시작·종료를 받고, 지정은 접수 후 즉시 처리하며 종료 시각까지만 재시도한다. Key/Text를 선택하고 `CBT 문구 키 입력`으로 기존 CBT 키를 채울 수 있다. 고정 요청 ID를 직접 지정하거나 비워 자동 생성하며, 발송 사유·골드·전달 후 유효일수(0=기본30일)를 입력한다. 최초 접수에서 기간·본문을 고정하고 재전송 시 재생성하지 않는다.

`이력 새로 고침`은 관리자 이력 API로 발송 정의를 요청 ID 순으로 50건씩 읽는다. 행을 선택하면 원본·사유·기간·보상을 미리 보고 해당 발송의 전달 결과를 별도로 조회한다. 직접 RequestId 조회도 가능하며, ID 변경 시 이전 미리보기·중지 자격·커서를 지운다. 이력과 개인 전달 결과는 서로 다른 `다음 페이지` 버튼과 커서를 사용한다. `선택한 발송의 신규 전달 중지`는 이후 전달만 막고 기존 우편·수령 보상은 보존한다. 중지 전 이미 준비·확인된 전달은 완료될 수 있고, 중지된 동일 ID의 재접수로 재개하지 않는다. 이력은 수령 완료 통계가 아니다. 두 신규 관리자 API는 서버 반영이 필요하며 키를 플레이어 빌드에 포함하지 않는다.

0.24.0의 최초 `KingdomIdle > Mail > Send Test Mail` 에디터 창은 특정 계정 한 명의 Text 테스트 발송을 제공했다. Azure Function 키(default 호스트 키)와 MAIL_ADMIN_KEY는 창에서 마스킹해 입력하며 직렬화·EditorPrefs·에셋·로그에 저장하지 않고 창이 닫히면 지운다. 플레이 중에는 `현재 로그인한 계정 사용`으로 대상을 채울 수 있다. 에디터 코드만 추가하며 플레이어 빌드와 기존 게임 통신 계층에는 관리자 기능을 넣지 않는다.

발송 버튼은 실제 우편을 접수한다. 현재 Unity 세션의 SessionState에 비밀 키 없는 고정 본문을 보관해 창 닫기·스크립트 리로드 후 복원한다. 새 우편은 `새 우편 준비`로 명시적으로 준비한다. 편집기를 완전히 종료하면 이 임시 요청은 사라지므로 서버 이력에서 기존 요청을 선택해 조회·중지한다. 200은 접수 성공이며 전달 결과의 Sent=2를 우편함 전달 완료로 표시한다. 수령 여부와는 다르며 실제 발송·수령 검증은 별도로 진행한다.

0.19.4에서는 머지 중 교체됐던 우편함의 가상 스크롤·연속 수령·검증·복구를 기존 공통 표시 경로 위에 복원했다. 메인 메뉴의 우편함은 `OnGetMailList`·`OnClaimMailReward`를 사용한다. `GameManager.Mailbox`가 서버 요청과 메모리 목록을 소유하고 `MailboxPanelController`는 화면 상태와 버튼을 연결한다. 서버 저장소·DTO 계약은 변경하지 않는다.

0.23.0은 로컬 서버의 하이브리드 우편 계약을 연결한다. 목록 요청에 현재 언어 설정의 `ko`/`en` Locale을 넣는다. `TextMode=Key(0)`는 기존 하드코딩 사전으로, `Text(1)`은 응답의 Title/Body로 표시한다. TitleKey/BodyKey는 null을 허용하고 모드별 필수 값은 MailboxProtocol에서 검사한다. TextMode가 없는 기존 서버 응답은 Key=0으로 계속 읽는다. 별도 우편 상세 API·관리자 API·통신 계층·프리팹은 추가하지 않았다.

0.23.1은 가입·로그인 응답과 게임 데이터 준비·접속 보상 정산이 끝나고 메인 전투를 시작한 뒤 `GameManager`에서 계정 로그인당 한 번 `OnGetMailList(Locale, StartIndex=0, Count=1)`를 호출한다. 서버 로그인은 우편 저장소를 기다리지 않으며, 이 요청의 성공·실패는 게임 진입·목록 캐시·보상 수령 상태를 바꾸지 않는다. 실패는 경고 로그만 남기고 우편함을 열 때 재확인한다. 이미 우편함이 열려 있으면 그 조회로 대신한다. 공통 요청 큐·30초 제한시간을 사용하므로 이후의 다른 서버 요청이 잠시 대기할 수 있다. 발송 기간 안에 후속 확인이 성공해야 전달되며 접속 시각만으로 기간 종료 뒤 지급을 보장하지 않는다.

- 열 때 50통씩 최대 두 페이지(총 100통)를 받고, 전체 조회 완료 후 수령을 허용한다. 닫으면 목록을 비운다. 페이지 간 중복·개수 불일치 시 0부터 한 번만 재조회한다.
- 스택 종료 훅에서 컨트롤러를 즉시 비활성화해 구독과 연결을 정리한다. 퇴장 애니메이션 뒤의 파괴가 새 우편함을 닫지 않으며, 다른 패널에 가렸다 복귀할 때는 기존 OnEnable/OnDisable로 재연결한다.
- 개별 수령은 long MailId를 사용한다. 모두 받기는 클릭 시점의 ID를 최대 50개씩 순차 처리한다. 중간 실패 시 성공분은 유지하며 결과를 표시하고 목록을 다시 조회한다.
- 재화·장비는 응답의 절대값을 기존 UserManager 경로로 반영한다. 응답 유실·저장 실패는 수령을 재전송하지 않고 플레이어 상태를 재조회한다. 화면 종료 후에도 같은 계정의 수령 결과는 반영하며 다른 계정의 응답은 무시한다.
- 수령 성공한 우편은 즉시 제거한다. 기존 삭제 버튼은 비활성 상태로 보존하고 `수령 시 자동 삭제`를 안내한다. 최종 조회 실패에서는 경고를 표시하고 확인 후 우편함을 닫는다.

운영 목록은 `MailboxService.Messages`의 `MailDTO`만 사용하고 ID는 long을 유지한다. Open/Close/RequestRefresh/TryClaim/TryClaimAll을 통해 조작하며 Changed와 ClaimCompleted로 UI를 갱신한다. GameManager의 우편 주기 조회는 없고, 열린 Controller가 남은 시간과 서비스 Tick(만료·실패 재시도)을 확인한다. Empty/Loading/Ready/Claiming/Recovering/RecoveryRequired 상태를 구별한다. 통신·StorageFailure·PlayerBusy의 확실한 조회 실패는 완료 후 0.5초 간격으로 재시도한다. 로그인 준비·큐 대기·페이지 조회·일관성 재조회·새로고침 병합을 합쳐 총 30초, 최초를 포함해 최대 3회 전체 조회 시도로 제한한다. 51~100통의 정상 두 페이지는 한 시도다. 잘못된 응답·인증 오류는 즉시 실패하며, 최종 실패는 기존 팝업의 확인 버튼으로 경고 후 닫는다. 복구 실패에는 자동 수령 재전송이 없고, 플레이어와 우편 목록을 모두 확인하기 전에는 수령을 차단한다.

조회 시작 시 Locale을 고정한다. 언어 변경은 첫 페이지부터 다시 조회하고 이전 화면·계정·언어·마감 이후 목록 응답은 게시하지 않는다. ResolvedLocale은 서버의 기본 언어 대체 결과이므로 요청 Locale과 달라도 허용한다. 화면 마감은 전송된 SDK/서버 작업을 취소하는 동작이 아니며, 송신 직렬화와 개별 요청 30초 제한은 기존 NetworkManager 큐를 그대로 사용한다. 만료 표시는 기존 ExpiresUtc·서버 시각을 사용한다.

`VirtualizedMailList`는 기존 ScrollRect·Item_MailRow를 유지하면서 보이는 행 + 2행을 재사용한다. Content의 자동 Layout/Fitter는 실행 중 해제하고, 전체 높이와 행 위치만 직접 관리한다. 행 내부의 기존 배치는 유지한다. 우편당 보상 슬롯은 서버 한도인 10개까지 미리 준비하여 스크롤 중 생성·삭제하지 않는다. 행 재연결 시 보상·클릭 대상·만료 표시·가로 스크롤 위치를 갱신한다.

우편 첨부는 기존 가로 목록이며 재화와 장비를 모두 표시한다. `RewardGrants.FromServer → RewardSlotView → RewardPopupView`를 출석과 함께 사용한다. RewardGrant의 ServerReward·EquipmentCode·Disposition은 저장하지 않는 표시 전용 정보이며 로컬 지급에 사용할 수 없다. 장비 아이콘·이름은 기존 EquipmentDatabase에서 찾으며 희귀도는 장비에만 적용한다. 획득 결과는 서버의 자동 분해·대기·예비 보관 결과를 표시하고 종류·강화·만료·보관 위치가 같은 장비만 합산한다. 자동 분해는 실제 받은 강화석 수량과 자동 분해 문구로 표시한다. 공통 팝업의 기존 재접속 보상 경로는 유지한다.

`MailText`는 Key 우편의 TitleKey/BodyKey를 작은 문구표에서 변환하고 Text 우편은 서버 원문을 반환한다. 미등록 키는 `시스템 우편` / `첨부 보상을 확인해 주세요.`로 표시하고 키를 진단 기록에 남긴다. 서버 발송 경로가 추가되면 실제 키와 문구를 이 표에 등록한다.

우편 통신은 `NetworkManager`의 공통 요청 제한시간 30초를 사용하고, 목록 서비스는 위의 총 30초 예산도 확인한다. 엑셀 변환은 추가하지 않고 Key 우편의 현재 한국어 하드코딩 문구표를 유지한다. Text 우편 번역은 서버가 선택한 언어를 사용한다.

| 제목 키 / 본문 키 | 제목 | 본문 |
|---|---|---|
| `mail.cbt.title` / `mail.cbt.body` | 클로즈 베타 테스트에 참여해주셔서 감사합니다 | 즐겁게 플레이 해 주시고 불편한점은 자유롭게 건의해주세요! |
| `mail.maintenance.reward.title` / `mail.maintenance.reward.body` | 점검 협조 감사 보상 | 원활한 서비스 운영에 협조해 주셔서 감사합니다. 첨부된 보상을 확인해 주세요. |
| `mail.compensation.title` / `mail.compensation.body` | 서비스 이용 불편 보상 | 서비스 이용 중 겪으신 불편에 대해 사과드립니다. 첨부된 보상을 확인해 주세요. |
| `mail.update.gift.title` / `mail.update.gift.body` | 업데이트 기념 선물 | 새로운 콘텐츠와 함께 즐거운 시간을 보내시길 바랍니다. 첨부된 선물을 확인해 주세요. |
| `mail.event.reward.title` / `mail.event.reward.body` | 이벤트 보상 안내 | 이벤트와 함께해 주셔서 감사합니다. 첨부된 보상을 확인해 주세요. |
| `mail.feedback.thanks.title` / `mail.feedback.thanks.body` | 의견 전달 감사 선물 | 보내주신 의견은 게임을 개선하는 데 참고하겠습니다. 관심과 참여에 감사드립니다. |
| `mail.support.reward.title` / `mail.support.reward.body` | 플레이 지원 선물 | 모험에 도움이 되길 바라며 준비했습니다. 첨부된 보상을 확인해 주세요. |
| `mail.operations.gift.title` / `mail.operations.gift.body` | 운영팀의 선물 | 함께해 주시는 플레이어 여러분께 감사드립니다. 즐거운 모험이 되시길 바랍니다. |

문구 키는 제목·본문 표시만 결정한다. 첨부 아이템과 수량·대상·유효기간은 서버 발송 요청에서 별도로 지정한다.

목록 제목은 기존 한 줄 미리보기를 유지한다. 긴 CBT 제목도 상세 화면에서 읽을 수 있도록 `RewardPopupView.ShowMail`에서 우편 제목에 줄바꿈과 28~기존 글자 크기의 자동 맞춤을 적용한다. 아이템 설명·수령 결과 팝업에는 이 설정을 적용하지 않는다.

이번 개정은 우편함으로 한정한다. 현재 머지된 출석·광고·재접속 보상 정책은 변경하지 않으며 출석 이월 알림은 우편함 인스턴스의 갱신 요청에만 연결한다.

과거 로컬 MailMessage·Claims 데이터는 저장 호환성을 위해 유지하지만 운영 우편함은 읽거나 지급하지 않는다. LocalProgression 전체와 공통 RewardGrant는 다른 기능에서도 사용하므로 유지한다. 기존 로컬 우편 생성·지급·삭제는 Editor 전용 LocalMailboxService로 분리하고 격리 테스트 계정만 허용한다.

검증 진입점:

- `GameTest/Mailbox Test/격리 로컬 지급 검증`: Play 종료 후 기존 BeginTestSession/OpenTestAccount로 저장 실패·지급·중복·삭제를 검사하고 원래 계정·상태를 복원한다.
- `GameTest/Mailbox Test/서버 응답 시나리오 검증`: 실제 계정·통신 없이 페이지/부분 실패/닫기/계정 변경/응답 유실을 검사한다.
- `GameTest/Mailbox Test/서버 응답 실제 저장 검증`: Play 종료 후 `MailboxAcceptance.RunServerApply()`로 일반·대기·예비 보관/자동 분해 × 성공/저장 실패/응답 유실을 검사한다. 응답·복구 콜백은 격리하고 제품의 우편 적용·파일 저장·재열기 경로를 실행하며 원래 계정·상태를 복원한다.
- `MailboxUiAcceptance.Open(100)` / `VerifyRecycling()`: bootstrap Play에서 실제 프리팹을 사용하는 격리 미리보기. 서버 통합 검증과 구분한다.
- `MailboxUiAcceptance.VerifyCloseReopen()`: bootstrap Play에서 이전 패널의 지연 종료·재진입, 비활성화 후 복귀, 재진입 후 수령을 검사한다. 검사 후 `Close()`로 미리보기를 정리한다.
- `MailboxUiAcceptance.VerifyAnchorAndCompatibility()`: 수령 후 스크롤 기준 유지·오류/재시도·출석 슬롯과 재접속 팝업 호환성을 확인한다.
- `MailboxUiAcceptance.VerifyHybridDisplayAndFailure()`: 실제 행·상세의 Text 표시와 총 30초 실패 경고·확인 후 종료를 가짜 응답으로 확인한다.
- [0.19.4 검증 기록](../../AI/validation/mailbox-refactor-20261101/README.md)
- [0.19.0 당시 검증 기록](../../AI/validation/mailbox-server-20261031/README.md)
