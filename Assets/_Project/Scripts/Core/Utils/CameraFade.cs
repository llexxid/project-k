using System.Collections;
using UnityEngine;

namespace Scripts.Core.Utils
{
    /// <summary>
    /// 카메라 앞에 검은 SpriteRenderer를 배치해 게임 화면만 페이드한다.
    /// 월드에 고정된 체력바와 피해 숫자도 함께 페이드한다. 공용 HUD는 유지한다.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CameraFade : MonoBehaviour
    {
        public static CameraFade Instance { get; private set; }

        private SpriteRenderer _fadeRenderer;
        private float _alpha;
        private bool _fading;
        private Camera _cam;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            _cam = GetComponent<Camera>();
            CreateFadeSprite();
        }

        private void CreateFadeSprite()
        {
            var go = new GameObject("__FadeOverlay");
            go.transform.SetParent(transform);

            _fadeRenderer = go.AddComponent<SpriteRenderer>();
            // 레이어가 정렬 순서보다 우선하므로 몸체와 투사체까지 덮는 전투 최상단에 둔다.
            _fadeRenderer.sortingLayerName = "CombatVFX";
            _fadeRenderer.sortingOrder = 30000;

            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            _fadeRenderer.sprite = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
            _fadeRenderer.color = new Color(0, 0, 0, 0);

            UpdateScale();
        }

        private void LateUpdate()
        {
            if (_fadeRenderer != null)
                UpdateScale();
        }

        private void UpdateScale()
        {
            if (_cam == null || _fadeRenderer == null) return;

            float camDist = Mathf.Abs(_cam.transform.position.z);
            float height = _cam.orthographic
                ? _cam.orthographicSize * 2f
                : 2f * camDist * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float width = height * _cam.aspect;

            // 여유분 추가
            _fadeRenderer.transform.localPosition = new Vector3(0, 0, camDist + 0.1f);
            _fadeRenderer.transform.localScale = new Vector3(width + 2f, height + 2f, 1f);
        }

        private void ApplyAlpha()
        {
            if (_fadeRenderer != null)
                _fadeRenderer.color = new Color(0, 0, 0, _alpha);
            HpBarManager.Instance?.SetBattlefieldOpacity(1f - _alpha);
        }

        internal int Revision { get; private set; }

        private void CancelFade()
        {
            Revision++;
            StopAllCoroutines();
            _fading = false;
        }

        private void OnDisable() => CancelFade();

        public bool IsFading => _fading;
        public bool IsDark => _alpha >= 1f;

        public void SetDark()
        {
            CancelFade();
            _alpha = 1f;
            ApplyAlpha();
        }

        public void SetClear()
        {
            CancelFade();
            _alpha = 0f;
            ApplyAlpha();
        }

        internal void FadeOut() => FadeTo(1f);
        internal void FadeIn() => FadeTo(0f);

        private void FadeTo(float target)
        {
            CancelFade();
            StartCoroutine(FadeRoutine(_alpha, target));
        }

        private IEnumerator FadeRoutine(float from, float to)
        {
            _fading = true;
            double start = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - start < GameplayLoading.FadeSeconds)
            {
                _alpha = Mathf.Lerp(from, to, (float)(Time.realtimeSinceStartupAsDouble - start) / GameplayLoading.FadeSeconds);
                ApplyAlpha();
                yield return null;
            }
            _alpha = to;
            ApplyAlpha();
            _fading = false;
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            HpBarManager.Instance?.SetBattlefieldOpacity(1f);
            Instance = null;
        }
    }
}
