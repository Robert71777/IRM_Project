using Unity.XR.CoreUtils;
using UnityEngine;

namespace SplintIt
{
    /// <summary>Wears a small world-space canvas (the round timer) on the inside of the left wrist, like a watch
    /// face turned toward you. At Start it re-parents to the left controller (or the tracked left hand when hand
    /// tracking is active: it follows whichever is active), and fades in only while the wrist is turned toward the
    /// headset so it never clutters the view. If no left controller/hand exists it stays where the builder put it,
    /// fully visible.
    ///
    /// Offsets assume the OpenXR grip pose (Unity axes): +X out of the left palm, +Y toward the thumb,
    /// +Z toward the fingers; the wrist sits ~11 cm behind the grip centre.</summary>
    [DefaultExecutionOrder(200)]
    public class WristAttach : MonoBehaviour
    {
        [Tooltip("Local position on the controller/hand: inner (palm) side of the wrist.")]
        public Vector3 localOffset = new Vector3(0.03f, -0.012f, -0.11f);
        [Tooltip("Canvas forward points into the wrist so the face reads from the palm side; up = thumb side.")]
        public Vector3 localEuler = new Vector3(0f, -90f, 0f);
        [Tooltip("World scale of the canvas once attached (0 = keep the authored scale).")]
        public float attachedScale = 0.00042f;
        [Tooltip("Dot product (canvas forward vs. view direction) where the fade starts / is complete.")]
        public float facingStart = 0.35f, facingFull = 0.7f;
        public float maxViewDistance = 0.8f;
        public float fadeSpeed = 5f;

        Transform controllerT, handT, current, head;
        CanvasGroup group;
        UiTimerBadge badge;
        float alpha;
        bool attached;

        void Awake()
        {
            group = GetComponent<CanvasGroup>();
            badge = GetComponent<UiTimerBadge>();
        }

        void Start()
        {
            var origin = FindFirstObjectByType<XROrigin>();
            Transform searchRoot = origin != null ? origin.transform : null;
            if (origin != null && origin.Camera != null) head = origin.Camera.transform;
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (searchRoot == null) return;

            // one-time hierarchy scan (allocates once at Start only)
            int bestCtl = int.MaxValue, bestHand = int.MaxValue;
            foreach (var t in searchRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t == transform || t.IsChildOf(transform)) continue;
                string n = t.name;
                if (n.IndexOf("Left", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (Excluded(n)) continue;
                int depth = Depth(t, searchRoot);
                if (n.IndexOf("Controller", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (depth < bestCtl) { bestCtl = depth; controllerT = t; }
                }
                else if (n.IndexOf("Hand", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (depth < bestHand) { bestHand = depth; handT = t; }
                }
            }
            Follow(Pick());
        }

        static readonly string[] ExcludedNames = { "Visual", "Interactor", "Ray", "Poke", "Teleport", "Stabilized", "Model", "Attach", "Grab", "Direct", "Near", "Far", "Menu", "Affordance" };

        static bool Excluded(string n)
        {
            for (int i = 0; i < ExcludedNames.Length; i++)
                if (n.IndexOf(ExcludedNames[i], System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static int Depth(Transform t, Transform root)
        {
            int d = 0;
            while (t != null && t != root) { d++; t = t.parent; }
            return d;
        }

        Transform Pick()
        {
            if (controllerT != null && controllerT.gameObject.activeInHierarchy) return controllerT;
            if (handT != null && handT.gameObject.activeInHierarchy) return handT;
            return controllerT != null ? controllerT : handT;
        }

        void Follow(Transform target)
        {
            if (target == null || target == current) return;
            current = target;
            transform.SetParent(target, false);
            transform.localPosition = localOffset;
            transform.localRotation = Quaternion.Euler(localEuler);
            if (attachedScale > 0f)
            {
                Vector3 ps = target.lossyScale;
                float k = Mathf.Max(1e-4f, Mathf.Abs(ps.x));
                transform.localScale = Vector3.one * (attachedScale / k);
            }
            attached = true;
            alpha = 0f;
        }

        void LateUpdate()
        {
            if (!attached) return;
            // controllers <-> hands swap: follow whichever is tracked now (two activeInHierarchy reads per frame)
            if (current == null || !current.gameObject.activeInHierarchy)
            {
                var p = Pick();
                if (p != null && p != current) Follow(p);
            }

            float target = 0f;
            if (head != null)
            {
                Vector3 toFace = transform.position - head.position;
                float dist = toFace.magnitude;
                if (dist > 1e-4f && dist < maxViewDistance)
                {
                    float dot = Vector3.Dot(transform.forward, toFace / dist);
                    target = Mathf.Clamp01((dot - facingStart) / Mathf.Max(0.01f, facingFull - facingStart));
                    target = target * target * (3f - 2f * target);
                }
            }
            alpha = Mathf.MoveTowards(alpha, target, Time.unscaledDeltaTime * fadeSpeed);
            if (group != null)
            {
                float a = alpha * (badge != null ? badge.BaseAlpha : 1f);
                if (!Mathf.Approximately(group.alpha, a)) group.alpha = a;
            }
        }
    }
}
