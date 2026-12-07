using UnityEngine;

namespace SplintIt
{
    [RequireComponent(typeof(CanvasGroup))]
    public class UiPanelFader : MonoBehaviour
    {
        public float duration = 0.18f;
        public float startScale = 0.96f;

        CanvasGroup group;
        Vector3 baseScale;
        float t = -1f;

        void Awake()
        {
            group = GetComponent<CanvasGroup>();
            baseScale = transform.localScale;
        }

        void OnEnable()
        {
            t = 0f;
            Apply(0f);
        }

        void OnDisable()
        {
            t = -1f;
            Apply(1f);
        }

        void Update()
        {
            if (t < 0f) return;
            t += Time.unscaledDeltaTime;
            float k = duration > 0f ? Mathf.Clamp01(t / duration) : 1f;
            Apply(k);
            if (k >= 1f) t = -1f;
        }

        void Apply(float k)
        {
            float e = 1f - (1f - k) * (1f - k) * (1f - k);
            if (group != null) group.alpha = e;
            transform.localScale = baseScale * Mathf.LerpUnclamped(startScale, 1f, e);
        }
    }
}
