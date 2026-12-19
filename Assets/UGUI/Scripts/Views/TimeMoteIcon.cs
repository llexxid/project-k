using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.UGUI
{
    // One 16-frame strip. Only the UV changes, so the slot never changes size.
    internal sealed class TimeMoteIcon : MonoBehaviour
    {
        private RawImage _image;
        private int _frame = -1;

        internal static void Replace(Image image)
        {
            if (image == null || image.transform.Find("Art") != null) return;
            image.enabled = false;
            Attach(image.transform);
        }

        internal static void Attach(Transform holder)
        {
            var art = RelicCollection.Icon(holder, Resources.Load<Texture2D>("Realm/RebirthEssence"),0,0,1,1);
            var hand = art.gameObject.AddComponent<TimeMoteIcon>();
            hand._image = art;
            hand.Update();
        }

        private void Update()
        {
            int frame = (int)(Time.unscaledTimeAsDouble * 8 % 16);
            if (frame == _frame) return;
            _image.uvRect = new Rect(frame / 16f, 0, 1/16f, 1);
            _frame = frame;
        }
    }
}
