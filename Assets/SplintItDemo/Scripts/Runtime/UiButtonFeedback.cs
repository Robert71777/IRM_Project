using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SplintIt
{
    [RequireComponent(typeof(Button))]
    public class UiButtonFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        public Graphic hoverRing;
        public RectTransform face;
        public TMP_Text label;
        public string disabledLabel;
        public float hoverScale = 1.04f;
        public float pressScale = 0.97f;
        public float pressDepth = 4f;
        public float disabledAlpha = 0.45f;

        Button button;
        CanvasGroup group;
        Vector3 baseScale;
        Vector2 faceBase;
        string enabledLabel;
        public float ringAlpha = 0.95f;

        bool hover, down, interactable = true, animating;
        float scale = 1f, depth, ring;

        void Awake()
        {
            button = GetComponent<Button>();
            group = GetComponent<CanvasGroup>();
            baseScale = transform.localScale;
            if (face != null) faceBase = face.anchoredPosition;
            SetRing(0f);
        }

        void OnDisable()
        {
            hover = down = false;
            scale = 1f;
            depth = 0f;
            animating = false;
            transform.localScale = baseScale;
            if (face != null) face.anchoredPosition = faceBase;
            SetRing(0f);
        }

        public void OnPointerEnter(PointerEventData e) { hover = true; animating = true; }
        public void OnPointerExit(PointerEventData e) { hover = false; down = false; animating = true; }
        public void OnPointerDown(PointerEventData e) { down = true; animating = true; }
        public void OnPointerUp(PointerEventData e) { down = false; animating = true; }

        void SetRing(float a)
        {
            ring = a;
            if (hoverRing == null) return;
            var c = hoverRing.color;
            c.a = a * ringAlpha;
            hoverRing.color = c;
        }

        void Update()
        {
            bool now = button == null || button.IsInteractable();
            if (now != interactable)
            {
                interactable = now;
                if (group != null) group.alpha = now ? 1f : disabledAlpha;
                if (label != null && !string.IsNullOrEmpty(disabledLabel))
                {
                    if (!now) { enabledLabel = label.text; label.text = disabledLabel; }
                    else if (enabledLabel != null) label.text = enabledLabel;
                }
                animating = true;
            }
            if (!animating) return;

            float targetScale = !interactable ? 1f : down ? pressScale : hover ? hoverScale : 1f;
            float targetDepth = interactable && down ? pressDepth : 0f;
            float targetRing = interactable && hover ? 1f : 0f;
            float step = Mathf.Clamp01(Time.unscaledDeltaTime * 16f);
            scale = Mathf.Lerp(scale, targetScale, step);
            depth = Mathf.Lerp(depth, targetDepth, step);
            float nextRing = Mathf.Lerp(ring, targetRing, step);
            if (Mathf.Abs(scale - targetScale) < 0.001f && Mathf.Abs(depth - targetDepth) < 0.05f && Mathf.Abs(nextRing - targetRing) < 0.01f)
            {
                scale = targetScale;
                depth = targetDepth;
                nextRing = targetRing;
                animating = false;
            }
            SetRing(nextRing);
            transform.localScale = baseScale * scale;
            if (face != null) face.anchoredPosition = faceBase + new Vector2(0f, -depth);
        }
    }
}
