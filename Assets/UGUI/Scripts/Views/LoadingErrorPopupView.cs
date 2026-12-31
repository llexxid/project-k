using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.UGUI
{
    public sealed class LoadingErrorPopupView : MonoBehaviour
    {
        [SerializeField] internal TMP_Text message;
        [SerializeField] internal TMP_Text label;
        [SerializeField] internal Button confirm;

        private void OnEnable() => OnRectTransformDimensionsChange();
        private void OnRectTransformDimensionsChange()
        {
            if (!isActiveAndEnabled) return;
            LoadingOverlayView.FitBackground(transform.Find("Backdrop") as RectTransform);

            // 가로로 넓은 창에서도 닫기·재시도 버튼은 안전 영역 안에 둔다.
            if (transform.Find("Window") is not RectTransform window) return;
            var area = ((RectTransform)transform).rect;
            var size = window.rect;
            if (area.width <= 0 || area.height <= 0 || size.width <= 0 || size.height <= 0) return;
            float scale = Mathf.Min(1f, Mathf.Min(area.width / size.width, area.height / size.height));
            window.localScale = new Vector3(scale, scale, 1f);
        }

        internal void Show(string text, Action retry, string retryLabel)
        {
            message.text = retry == null ? text + "\n게임을 종료한 뒤 다시 접속해 주세요." : text;
            label.text = retry == null ? "게임 종료" : retryLabel;
            confirm.onClick.RemoveAllListeners();
            confirm.onClick.AddListener(() =>
            {
                if (retry != null) retry();
                else
                {
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                }
            });
            gameObject.SetActive(true);
        }

        private void OnDisable() => confirm.onClick.RemoveAllListeners();
    }
}
