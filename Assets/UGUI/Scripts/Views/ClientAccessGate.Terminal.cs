using Scripts.Core.Manager;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KingdomIdle.UGUI
{
    public sealed partial class ClientAccessGate
    {
        internal static ClientAccessGate ShowTerminal(ContentAccessResult reason)
        {
            var host = UIManager.Instance;
            // 보상 로딩이 LayerOverlays의 자식 입력을 잠가도 확인 버튼은 별도로 동작한다.
            var root = Rect("ContentStopped", host.LayerOverlays.parent);
            var canvas = root.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = short.MaxValue;
            root.gameObject.AddComponent<GraphicRaycaster>();
            root.gameObject.AddComponent<CanvasGroup>().ignoreParentGroups = true;
            EventSystem.current?.SetSelectedGameObject(null);
            var gate = root.gameObject.AddComponent<ClientAccessGate>();
            gate._host = host;
            gate._isCurrent = () => NetworkManager.ContentStopped;
            gate.BuildView(host.Catalog);
            gate._title.text = reason.DisplayTitle;
            gate._message.richText = false;
            gate._message.text = reason.DisplayMessage;
            gate._update.gameObject.SetActive(false);
            gate.SetQuitAction();
            return gate;
        }

        private void SetQuitAction()
        {
            _retryLabel.text = "종료";
            _retryLabel.color = UguiTheme.InfoInk;
            _retry.onClick.RemoveAllListeners();
            _retry.onClick.AddListener(() =>
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            });
        }
    }
}
