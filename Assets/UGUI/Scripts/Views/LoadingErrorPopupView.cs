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
            if (isActiveAndEnabled) LoadingOverlayView.FitBackground(transform.Find("Backdrop") as RectTransform);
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
