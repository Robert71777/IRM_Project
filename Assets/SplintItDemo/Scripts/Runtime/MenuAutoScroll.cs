using UnityEngine;

namespace SplintIt
{
    /// <summary>Slow credits roll: scrolls a content RectTransform up inside a masked viewport, pauses at the top
    /// and bottom, then starts over. Restarts from the top whenever the panel is shown. No allocations.</summary>
    public class MenuAutoScroll : MonoBehaviour
    {
        public RectTransform content;
        public RectTransform viewport;
        public float pixelsPerSecond = 28f;
        public float pauseSeconds = 2.5f;

        float offset, wait;

        void OnEnable()
        {
            offset = 0f;
            wait = pauseSeconds;
            Apply();
        }

        void Update()
        {
            if (content == null || viewport == null) return;
            float range = Mathf.Max(0f, content.rect.height - viewport.rect.height);
            if (range <= 0f) return;
            if (wait > 0f) { wait -= Time.unscaledDeltaTime; return; }
            offset += pixelsPerSecond * Time.unscaledDeltaTime;
            if (offset >= range)
            {
                if (offset >= range + pixelsPerSecond * pauseSeconds) { offset = 0f; wait = pauseSeconds; }
                else { Apply(Mathf.Min(offset, range)); return; }
            }
            Apply();
        }

        void Apply() { Apply(offset); }

        void Apply(float y)
        {
            if (content == null) return;
            var p = content.anchoredPosition;
            p.y = y;
            content.anchoredPosition = p;
        }
    }
}
