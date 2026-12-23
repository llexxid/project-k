using Scripts.Core.Manager;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KingdomIdle.UGUI
{
    public sealed partial class ClientAccessGate
    {
        internal static ClientAccessGate ShowTerminal(string message)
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
            gate._title.text = "서버 점검";
            gate._message.richText = false;
            gate._message.text = message;
            gate._update.gameObject.SetActive(false);
            gate._retryLabel.text = "확인";
            gate._retryLabel.color = UguiTheme.InfoInk;
            gate._retry.onClick.RemoveAllListeners();
            gate._retry.onClick.AddListener(() =>
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            });
            return gate;
        }
    }
}
