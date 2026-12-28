using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.UGUI
{
    public sealed class LoadingIndicator : MonoBehaviour
    {
        [SerializeField] internal Image image;
        [SerializeField] internal Sprite[] frames;
        private double _start;

        private void OnEnable()
        {
            _start = Time.realtimeSinceStartupAsDouble;
            Update();
        }

        private void Update()
        {
            if (frames == null || frames.Length == 0) return;
            int frame = (int)((Time.realtimeSinceStartupAsDouble - _start) * 10) % frames.Length;
            if (image.sprite != frames[frame]) image.sprite = frames[frame];
        }
    }
}
