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

        string last;
        Look look = (Look)(-1);

        void Start()
        {
            if (source != null) source.enabled = false;
            Refresh();
        }

        void LateUpdate()
        {
            if (source == null) return;
            if (source.text != last) Refresh();
            if (look == Look.Low && icon != null)
                icon.canvasRenderer.SetAlpha(0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f)));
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
            if (group != null) group.alpha = hideWhenIdle && look == Look.Idle ? 0f : 1f;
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
