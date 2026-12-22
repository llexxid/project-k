using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using KingdomIdle.Balance;
using static KingdomIdle.UGUI.UguiTheme;

namespace KingdomIdle.UGUI
{
    // Fractions are measured from the top left of each parent's content area.
    internal sealed class RealmPanel : MonoBehaviour
    {
        internal RectTransform Body { get; private set; }
        internal Action Closed;
        internal Action Back;
        private bool _closed;

        internal static RectTransform Box(Transform parent, string name, float x, float y, float w, float h, Color color, bool block = false)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(x, 1-y-h);
            rect.anchorMax = new Vector2(x+w, 1-y);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            if (color.a > 0 || block)
            {
                var face = rect.gameObject.AddComponent<Image>();
                face.color = color;
                face.raycastTarget = block;
            }
            return rect;
        }

        internal static RectTransform Frame(Transform parent, string name, float x, float y, float w, float h,
            Color border, Color fill, int inset = 4)
        {
            var outer = Box(parent, name, x, y, w, h, border);
            var inner = Box(outer, "Inset", 0,0,1,1,fill);
            inner.offsetMin = new Vector2(inset,inset);
            inner.offsetMax = -inner.offsetMin;
            return inner;
        }

        internal static TMP_Text Label(Transform parent, string text, float x, float y, float w, float h, int size,
            Color color, TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var label = Box(parent, "Label", x,y,w,h,Color.clear).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = UIManager.Instance.Catalog.defaultFont;
            label.color = color;
            label.fontSize = label.fontSizeMax = size;
            label.fontSizeMin = Mathf.Min(19, size);
            label.enableAutoSizing = true;
            label.alignment = align;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.text = text;
            label.raycastTarget = false;
            return label;
        }

        internal static Button ButtonAt(Transform parent, string title, float x, float y, float w, float h,
            Action action, bool gold = false, bool enabled = true)
        {
            var body = Frame(parent, title, x,y,w,h, enabled ? BronzeLight : RusticSurface,
                enabled ? gold ? ActionGold : RoyalBlue : RusticPanel, 3);
            var button = body.gameObject.AddComponent<Button>();
            var face = body.GetComponent<Image>();
            Trim(face, UIManager.Instance.Catalog.expeditionPlate, face.color, 2f);
            button.targetGraphic = face;
            button.targetGraphic.raycastTarget = true;
            button.onClick.AddListener(() => action());
            button.interactable = enabled;
            Label(body,title,.025f,.02f,.95f,.96f,34, enabled ? gold ? InfoInk : Parchment : NavMuted);
            return button;
        }

        internal static RealmPanel Open(string title, float height = .81f, bool close = true)
        {
            var root = Box(UIManager.Instance.LayerOverlays, title,0,0,1,1,DimHeavy,true);
            var panel = root.gameObject.AddComponent<RealmPanel>();
            var wood = Frame(root, "Wood", .035f,(1-height)/2,.93f,height,RusticBarDeep,RusticSurface,8);
            panel.Body = Frame(wood, "Bronze", .007f,.005f,.986f,.99f,BronzeLight,RusticBar,4);
            var bar = Box(panel.Body,"Header",0,0,1,.082f,RusticSurface);
            var catalog = UIManager.Instance.Catalog;
            Trim(bar.GetComponent<Image>(), catalog.expeditionRail, Color.white);
            var trim = Box(wood,"ExpeditionFrame",0,0,1,1,Color.white);
            Trim(trim.GetComponent<Image>(), catalog.expeditionFrame, Color.white, 2f);
            Box(bar,"Accent",.024f,.31f,.005f,.38f,BronzeLight);
            Label(bar,title,.043f,0,.79f,1,41,Parchment,TextAlignmentOptions.Left);
            if (close)
            {
                var back = ButtonAt(bar,"닫기",.838f,.12f,.143f,.76f,panel.Close);
                back.targetGraphic.color = RusticBar;
                // The short completion and swap panels have room above their first
                // controls. Keep the visible header and all full-size targets intact.
                if (height<=.55f) back.targetGraphic.raycastPadding = new Vector4(0,-18,0,-18);
            }
            ModalBackHandler.Bind(root.gameObject, () => { if (panel.Back != null) panel.Back(); else panel.Close(); });
            LocalProgression.AccountChanged += panel.Close;
            return panel;
        }

        internal void Close()
        {
            if (_closed) return;
            _closed = true;
            LocalProgression.AccountChanged -= Close;
            gameObject.SetActive(false);
            Destroy(gameObject);
            Closed?.Invoke();
        }

        private void OnDestroy()
        {
            LocalProgression.AccountChanged -= Close;
            if (!_closed) Closed?.Invoke();
        }
    }
}
