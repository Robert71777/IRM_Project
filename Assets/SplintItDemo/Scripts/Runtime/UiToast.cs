using TMPro;
using UnityEngine;

namespace SplintIt
{
    [RequireComponent(typeof(CanvasGroup))]
    public class UiToast : MonoBehaviour
    {
        public TMP_Text text;
        public float fadeSeconds = 0.15f;
        public float popScale = 0.92f;

        CanvasGroup group;
        Vector3 baseScale;
        float alpha;
        bool shown;

        void Awake()
        {
            group = GetComponent<CanvasGroup>();
            baseScale = transform.localScale;
            alpha = 0f;
            group.alpha = 0f;
        }

        void LateUpdate()
        {
            bool visible = text != null && text.text.Length > 0;
            float target = visible ? 1f : 0f;
            if (visible && !shown) { shown = true; alpha = 0f; }
            if (!visible) shown = false;
            if (Mathf.Approximately(alpha, target)) return;
            alpha = Mathf.MoveTowards(alpha, target, Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeSeconds));
            group.alpha = alpha;
            transform.localScale = baseScale * Mathf.Lerp(popScale, 1f, alpha);
        }
    }
}
