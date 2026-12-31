using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.UGUI
{
    public sealed class GameplayLoadingOverlayView : MonoBehaviour
    {
        [SerializeField] internal Image dim;
        [SerializeField] internal LoadingIndicator indicator;
        public bool IsShowingIndicator => gameObject.activeInHierarchy && indicator != null && indicator.gameObject.activeSelf;

        private void OnEnable() => OnRectTransformDimensionsChange();
        private void OnRectTransformDimensionsChange()
        {
            if (isActiveAndEnabled && dim != null) LoadingOverlayView.FitBackground(dim.rectTransform);
        }

        internal void SetPresentation(bool visible)
        {
            if (indicator.gameObject.activeSelf == visible) return;
            dim.color = new Color(0, 0, 0, visible ? .3f : 0f);
            indicator.gameObject.SetActive(visible);
        }
    }
}
