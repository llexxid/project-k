using System.Collections.Generic;
using UnityEngine;
using TMPro;

namespace KingdomIdle.UGUI
{
    /// <summary>
    /// UGUI 피격 데미지 텍스트 매니저 (UITKDamageTextManager 이식).
    /// 월드 좌표 → 캔버스 로컬 좌표로 투영, TMP 라벨 풀링, 상승+페이드 애니메이션.
    /// </summary>
    [DefaultExecutionOrder(-950)]
    public sealed class DamageTextManager : MonoBehaviour
    {
        private const string PrefKeyDamageText = "settings_damageText";

        [Header("Auto Find (optional)")]
        [SerializeField] private Camera worldCamera;
        [SerializeField] internal RectTransform layer;   // DamageTextLayer (루트/BattleUIArea 하위)

        [Header("Animation")]
        [SerializeField] private float duration = 0.8f;
        [SerializeField] private float risePixels = 80f;
        [SerializeField] private Vector2 screenOffsetPx = new Vector2(0f, 0f);

        [Header("Pooling")]
        [SerializeField] private int warmPool = 36; // 최대 웨이브(35마리) 동시 광역 타격을 커버

        private readonly Stack<TMP_Text> _pool = new();
        private readonly List<Entry> _active = new();
        private int _spawnCount;
        private bool _lowSpec;
        private float _nextPresentationTick;
        private readonly char[] _digits = new char[48];
        private static readonly Unity.Profiling.ProfilerMarker PresentationMarker = new("KingdomIdle.DamagePresentation");

        private struct Entry
        {
            public TMP_Text Label;
            public ulong Amount;
            public bool IsCritical;
            public Vector2 Start;
            public float StartTime;
            public float DriftX;
            public float BaseScale;
        }

        // PlayerPrefs 는 네이티브 조회라 히트마다 읽기엔 비싸다 — 캐시하고 설정 변경 시 갱신한다
        private bool _damageTextEnabled = true;

        private void Awake()
        {
            if (worldCamera == null)
                worldCamera = Camera.main;

            RefreshFromPrefs();
            EnsureLayer();
            WarmupPool();
        }

        private void OnEnable()
        {
            GamePresentationSettings.Changed += ApplyPresentation;
            NumberNotation.Changed += RefreshNumbers;
            RefreshFromPrefs();
            ApplyPresentation();
        }

        private void OnDisable()
        {
            GamePresentationSettings.Changed -= ApplyPresentation;
            NumberNotation.Changed -= RefreshNumbers;
            ClearActive();
        }
        private void RefreshNumbers() { foreach (var entry in _active) SetAmount(entry.Label, entry.Amount, entry.IsCritical); }
        private void ClearActive() { foreach (var entry in _active) Recycle(entry.Label); _active.Clear(); }

        private void ApplyPresentation()
        {
            _lowSpec = GamePresentationSettings.LowSpec;
            _nextPresentationTick = 0;
            if (!_lowSpec) return;
            // Keep every number and its emphasis, with a simple low-frequency vertical rise.
            foreach (var entry in _active)
            {
                float progress = Mathf.Clamp01((Time.unscaledTime - entry.StartTime) / Mathf.Max(.001f, duration));
                entry.Label.rectTransform.anchoredPosition = entry.Start + Vector2.up * (progress * risePixels);
                entry.Label.rectTransform.localScale = Vector3.one * entry.BaseScale;
                entry.Label.alpha = 1f;
            }
        }

        /// <summary>설정 팝업이 settings_damageText 를 바꾼 직후 호출해 캐시를 갱신한다.</summary>
        internal void RefreshFromPrefs()
        {
            _damageTextEnabled = PlayerPrefs.GetInt(PrefKeyDamageText, 1) == 1;
            if (!_damageTextEnabled) ClearActive();
        }

        private void Update()
        {
            if (_active.Count == 0) return;

            float now = Time.unscaledTime;
            if (_lowSpec && now < _nextPresentationTick) return;
            _nextPresentationTick = now + 1f / 15f;
            using var measure = PresentationMarker.Auto();
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var e = _active[i];
                float t = (now - e.StartTime) / Mathf.Max(0.001f, duration);
                if (t >= 1f)
                {
                    Recycle(e.Label);
                    _active.RemoveAt(i);
                    continue;
                }

                if (_lowSpec)
                {
                    // Keep successive hits separated: a 15 Hz linear rise, fixed scale and three fade steps.
                    e.Label.rectTransform.anchoredPosition = new Vector2(e.Start.x, e.Start.y + t * risePixels);
                    float alpha = t < .65f ? 1f : t < .80f ? .7f : .35f;
                    if (e.Label.alpha != alpha) e.Label.alpha = alpha;
                    continue;
                }

                var rt = e.Label.rectTransform;

                // 팝 스케일: 0.4 → 1.22(오버슈트) → 1.0 정착 (메이플스토리식 튀어나오는 느낌)
                float s;
                if (t < 0.16f) s = Mathf.Lerp(0.4f, 1.22f, t / 0.16f);
                else if (t < 0.30f) s = Mathf.Lerp(1.22f, 1f, (t - 0.16f) / 0.14f);
                else s = 1f;
                rt.localScale = Vector3.one * (s * e.BaseScale);

                // 이즈아웃 상승 + 좌우 흩뿌림 드리프트
                float riseK = 1f - (1f - t) * (1f - t);
                rt.anchoredPosition = new Vector2(e.Start.x + e.DriftX * t, e.Start.y + riseK * risePixels);

                // 후반부(55%~)만 페이드아웃 — 숫자가 충분히 읽힌 뒤 사라짐
                e.Label.alpha = t < 0.55f ? 1f : Mathf.Clamp01(1f - (t - 0.55f) / 0.45f);
            }
        }

        public void ShowWorldDamage(Vector3 worldPos, ulong amount, bool isCritical = false)
        {
            ShowWorldDamageInternal(worldPos, amount, null, isCritical);
        }

        public void ShowWorldDamage(Vector3 worldPos, ulong amount, Color color)
        {
            ShowWorldDamageInternal(worldPos, amount, color, false);
        }

        private void ShowWorldDamageInternal(Vector3 worldPos, ulong amount, Color? overrideColor, bool isCritical)
        {
            // 설정(데미지 문구 출력) OFF면 표시하지 않음 (Awake 에서 캐시, 설정 변경 시 RefreshFromPrefs)
            if (!_damageTextEnabled)
                return;

            if (worldCamera == null) worldCamera = Camera.main;
            if (worldCamera == null) return;

            EnsureLayer();
            if (layer == null) return;

            // 카메라 뒤(화면 밖)면 스킵
            var sp = worldCamera.WorldToScreenPoint(worldPos);
            if (sp.z <= 0f) return;

            // Screen Space Overlay 캔버스 → 카메라 파라미터 null
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, sp, null, out Vector2 local))
                return;

            local += screenOffsetPx;

            // 일반 고액 피해의 금색과 치명타의 청록색·느낌표를 구분한다.
            _spawnCount++;
            float driftX = ((_spawnCount & 1) == 0 ? 1f : -1f) * (18f + (_spawnCount % 3) * 10f);
            float baseScale = amount >= 100000 ? 1.4f : amount >= 10000 ? 1.18f : 1f;
            Color col = isCritical ? (Color)new Color32(78, 241, 255, 255) :
                overrideColor ?? (amount >= 10000 ? UguiTheme.AccentGoldStrong : UguiTheme.WarnRed);

            var lbl = GetOrCreate();
            SetAmount(lbl, amount, isCritical);
            lbl.alpha = 1f;
            lbl.color = col;

            var rt = lbl.rectTransform;
            rt.SetParent(layer, false);
            rt.anchoredPosition = local;
            rt.localScale = Vector3.one * baseScale;
            lbl.gameObject.SetActive(true);

            _active.Add(new Entry
            {
                Label = lbl,
                Amount = amount,
                IsCritical = isCritical,
                Start = local,
                StartTime = Time.unscaledTime,
                DriftX = driftX,
                BaseScale = baseScale
            });
        }

        private void SetAmount(TMP_Text label, ulong amount, bool isCritical)
        {
            int length = NumberNotation.Write(amount, NumberNotation.Style, _digits);
            if (isCritical) _digits[length++] = '!';
            label.SetCharArray(_digits, 0, length);
        }

        private void EnsureLayer()
        {
            if (layer != null) return;

            var mgr = UIManager.Instance;
            // 데미지 텍스트는 루트/BattleUIArea 하위(SafeArea 앞 = 모든 메뉴 뒤)에 둔다.
            // 전체 화면 rect 기준이라 월드→스크린 좌표 변환이 정확하다 (RootCanvasGen 참조).
            if (mgr == null) return;

            var root = mgr.transform as RectTransform;
            if (root == null) return;

            var battleArea = root.Find("BattleUIArea") as RectTransform;
            if (battleArea == null)
            {
                // 구버전 루트 폴백 — BattleUIArea 가 없으면 만들어 SafeArea 앞에 세운다
                var areaGo = new GameObject("BattleUIArea", typeof(RectTransform));
                battleArea = (RectTransform)areaGo.transform;
                battleArea.SetParent(root, false);
                battleArea.anchorMin = Vector2.zero;
                battleArea.anchorMax = Vector2.one;
                battleArea.offsetMin = Vector2.zero;
                battleArea.offsetMax = Vector2.zero;
                battleArea.SetAsFirstSibling();
            }

            var existing = battleArea.Find("DamageTextLayer") as RectTransform;
            if (existing != null)
            {
                layer = existing;
                return;
            }

            var go = new GameObject("DamageTextLayer", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(battleArea, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.SetAsFirstSibling();   // HP바 레이어보다 뒤
            go.AddComponent<Canvas>();   // 리빌드 격리 (생성기 산출물과 동일 구조)
            layer = rt;
        }

        private void WarmupPool()
        {
            if (layer == null) return;
            for (int i = 0; i < warmPool; i++)
            {
                var lbl = CreateLabel();
                if (lbl == null) break;
                lbl.gameObject.SetActive(false);
                _pool.Push(lbl);
            }
        }

        private TMP_Text GetOrCreate()
        {
            while (_pool.Count > 0)
            {
                var pooled = _pool.Pop();
                if (pooled != null) return pooled;
            }
            return CreateLabel();
        }

        private TMP_Text CreateLabel()
        {
            var catalog = UIManager.Instance != null ? UIManager.Instance.Catalog : null;

            // 카탈로그의 아이템 프리팹(아웃라인 머티리얼 포함) 우선 사용
            if (catalog != null && catalog.itemDamageText != null && layer != null)
            {
                var go = Object.Instantiate(catalog.itemDamageText, layer, false);
                var tmp = go.GetComponent<TMP_Text>();
                if (tmp != null) return tmp;
                Object.Destroy(go);
            }

            // 폴백: 코드로 생성
            var fallbackGo = new GameObject("DamageText", typeof(RectTransform));
            if (layer != null) fallbackGo.transform.SetParent(layer, false);
            var text = fallbackGo.AddComponent<TextMeshProUGUI>();
            if (catalog != null && catalog.defaultFont != null) text.font = catalog.defaultFont;
            text.fontSize = UguiTheme.FontDamageText;
            text.fontStyle = FontStyles.Bold;
            text.color = UguiTheme.WarnRed;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            var rt = text.rectTransform;
            rt.sizeDelta = new Vector2(240f, 44f);
            return text;
        }

        private void Recycle(TMP_Text lbl)
        {
            if (lbl == null) return;
            lbl.gameObject.SetActive(false);
            lbl.alpha = 1f;
            lbl.rectTransform.localScale = Vector3.one;
            _pool.Push(lbl);
        }
    }
}
