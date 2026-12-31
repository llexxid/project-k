using System.Linq;
using TMPro;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    public sealed class LoadingOverlayView : MonoBehaviour
    {
        [SerializeField] internal CanvasGroup group;
        [SerializeField] internal RectTransform background;
        [SerializeField] internal LoadingIndicator indicator;
        [SerializeField] internal TMP_Text caption;
        [SerializeField] internal string[] messages =
        {
            "왕국군의 무기를 수리하는 중...", "새로운 지역을 정찰하는 중...",
            "기사의 갑옷을 손질하는 중...", "마탑의 마력을 충전하는 중...",
            "원정대의 식량을 챙기는 중...", "고블린의 발자국을 추적하는 중...",
            "대장장이가 망치를 두드리는 중...", "졸고 있는 병사를 깨우는 중...",
            "슬라임에게 길을 물어보는 중...", "보물 상자가 미믹인지 확인하는 중..."
        };

        private string[] _choices;
        private int _index = -1;
        private double _next;

        private void OnEnable() => FitBackground(background);
        private void OnRectTransformDimensionsChange()
        {
            if (isActiveAndEnabled) FitBackground(background);
        }

        internal static void FitBackground(RectTransform background)
        {
            if (background == null) return;
            var canvas = background.GetComponentInParent<Canvas>()?.rootCanvas;
            if (canvas == null) return;
            var root = (RectTransform)canvas.transform;
            Vector2 lo = background.parent.InverseTransformPoint(root.TransformPoint(root.rect.min));
            Vector2 hi = background.parent.InverseTransformPoint(root.TransformPoint(root.rect.max));
            background.anchorMin = background.anchorMax = new Vector2(.5f, .5f);
            background.anchoredPosition = (lo + hi) * .5f;
            background.sizeDelta = hi - lo;
        }

        internal void ShowContent(bool show)
        {
            indicator.gameObject.SetActive(show);
            if (show)
            {
                _choices = (messages ?? System.Array.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim()).Distinct().ToArray();
                _index = System.Array.IndexOf(_choices, caption.text);
                if (_choices.Length == 1) caption.text = _choices[0];
                else if (_choices.Length > 1) ChangeMessage();
            }
            caption.gameObject.SetActive(show && _choices.Length > 0);
        }

        private void Update()
        {
            if (caption.gameObject.activeSelf && _choices.Length > 1 && Time.realtimeSinceStartupAsDouble >= _next)
                ChangeMessage();
        }

        private void ChangeMessage()
        {
            int next = Random.Range(0, _choices.Length - (_index >= 0 ? 1 : 0));
            _index = _index >= 0 && next >= _index ? next + 1 : next;
            caption.text = _choices[_index];
            _next = Time.realtimeSinceStartupAsDouble + 2;
        }
    }
}
