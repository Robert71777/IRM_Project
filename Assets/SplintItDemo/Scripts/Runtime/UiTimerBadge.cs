using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SplintIt
{
    public class UiTimerBadge : MonoBehaviour
    {
        public TMP_Text source;
        public TMP_Text digits;
        public TMP_Text caption;
        public Image icon;
        public Graphic[] tinted;
        public CanvasGroup group;
        public bool hideWhenIdle;
        public Sprite clockSprite, warnSprite, pauseSprite, doneSprite;

        enum Look { Idle, Normal, Untimed, Low, Paused, Expired }

        /// <summary>Alpha the badge wants for its CanvasGroup (0 when hidden while idle). A WristAttach on the same
        /// object multiplies this by its facing fade and owns group.alpha.</summary>
        public float BaseAlpha { get; private set; } = 1f;

        string last;
        Look look = (Look)(-1);
        WristAttach wrist;
        int lastPulseStep = -1;

        const int PulseSteps = 24;

        void Awake()
        {
            wrist = GetComponent<WristAttach>();
            // The low-time pulse animates the icon every frame: give it its own nested canvas so only that one
            // quad is re-batched, not the whole board / wrist canvas.
            if (icon != null && icon.GetComponent<Canvas>() == null && icon.canvas != null)
                icon.gameObject.AddComponent<Canvas>();
        }

        void Start()
        {
            if (source != null) source.enabled = false;
            Refresh();
        }

        void LateUpdate()
        {
            if (source == null) return;
            if (!ReferenceEquals(source.text, last) && source.text != last) Refresh();
            if (look == Look.Low && icon != null)
            {
                float a = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f));
                int step = Mathf.RoundToInt(a * PulseSteps);
                if (step != lastPulseStep)
                {
                    lastPulseStep = step;
                    icon.canvasRenderer.SetAlpha(step / (float)PulseSteps);
                }
            }
        }

        void Refresh()
        {
            last = source != null ? source.text : "";
            string s = last ?? "";
            Look next = Look.Normal;
            if (s.Length == 0 || s.StartsWith("TIME --")) next = Look.Idle;
            else if (s.StartsWith("||")) next = Look.Paused;
            else if (s.StartsWith("(X)")) next = Look.Expired;
            else if (s.StartsWith("(!)")) next = Look.Low;
            else if (s.StartsWith("NO TIME")) next = Look.Untimed;

            string time = ExtractTime(s);
            if (digits != null) digits.text = "<mspace=0.6em>" + (time ?? "--:--") + "</mspace>";
            if (next == look) return;
            look = next;
            lastPulseStep = -1;

            string cap; Color c; Sprite sp;
            switch (look)
            {
                case Look.Idle: cap = "TIMER"; c = UiStyle.Neutral; sp = clockSprite; break;
                case Look.Untimed: cap = "ELAPSED  ·  NO LIMIT"; c = UiStyle.Guided; sp = clockSprite; break;
                case Look.Low: cap = "LOW TIME!"; c = UiStyle.Warning; sp = warnSprite; break;
                case Look.Paused: cap = "PAUSED"; c = UiStyle.Neutral; sp = pauseSprite; break;
                case Look.Expired: cap = "TIME UP"; c = UiStyle.Danger; sp = doneSprite; break;
                default: cap = "TIME LEFT"; c = UiStyle.Success; sp = clockSprite; break;
            }
            if (caption != null) { caption.text = cap; caption.color = Color.Lerp(c, Color.white, 0.35f); }
            if (icon != null)
            {
                if (sp != null) icon.sprite = sp;
                icon.color = Color.Lerp(c, Color.white, 0.2f);
                icon.canvasRenderer.SetAlpha(1f);
            }
            if (tinted != null)
                foreach (var g in tinted)
                    if (g != null) g.color = new Color(c.r, c.g, c.b, g.color.a);
            BaseAlpha = hideWhenIdle && look == Look.Idle ? 0f : 1f;
            if (group != null && (wrist == null || !wrist.isActiveAndEnabled)) group.alpha = BaseAlpha;
        }

        static string ExtractTime(string s)
        {
            int i = s.LastIndexOf(':');
            if (i < 2 || i + 2 >= s.Length) return null;
            if (!char.IsDigit(s[i - 1]) || !char.IsDigit(s[i + 1])) return null;
            return s.Substring(i - 2, 5);
        }
    }
}
