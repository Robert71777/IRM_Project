using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SplintIt
{
    public class PanicUi : MonoBehaviour
    {
        public Button panicButton;
        public TMP_Text panicLabel;
        public Button subtitlesButton;
        public TMP_Text subtitlesLabel;
        public Button[] effectButtons = new Button[0];
        public TMP_Text[] effectLabels = new TMP_Text[0];
        public TMP_Text status;
        public Color onColor = new Color(0.78f, 0.27f, 0.25f);
        public Color offColor = new Color(0.29f, 0.35f, 0.45f);

        void Awake()
        {
            if (panicButton != null) panicButton.onClick.AddListener(() => { Feedback.Play(Sfx.Click); PanicMode.Toggle(); });
            if (subtitlesButton != null) subtitlesButton.onClick.AddListener(() =>
            {
                Feedback.Play(Sfx.Click);
                SaveSystem.Load();
                SaveSystem.Data.subtitles = !SaveSystem.Data.subtitles;
                SaveSystem.SavePreferences();
                Refresh();
            });
            for (int i = 0; i < effectButtons.Length && i < PanicMode.Effects.Length; i++)
            {
                var e = PanicMode.Effects[i];
                if (effectButtons[i] != null) effectButtons[i].onClick.AddListener(() => { Feedback.Play(Sfx.Click); PanicMode.Cycle(e); });
            }
        }

        void OnEnable()
        {
            PanicMode.Changed += Refresh;
            Refresh();
        }

        void OnDisable()
        {
            PanicMode.Changed -= Refresh;
        }

        public void Refresh()
        {
            bool on = PanicMode.Enabled;
            if (panicLabel != null) panicLabel.text = "PANIC MODE  <b>" + (on ? "ON" : "OFF") + "</b>";
            Tint(panicButton, on ? onColor : offColor);
            if (subtitlesLabel != null) subtitlesLabel.text = "SUBTITLES  <b>" + (SaveSystem.Data.subtitles ? "ON" : "OFF") + "</b>";
            for (int i = 0; i < effectButtons.Length && i < PanicMode.Effects.Length; i++)
            {
                var e = PanicMode.Effects[i];
                int lv = PanicMode.RawLevel(e);
                if (effectLabels.Length > i && effectLabels[i] != null)
                    effectLabels[i].text = PanicMode.EffectName(e) + "  <color=" + (on && lv > 0 ? UiStyle.WarningText : UiStyle.MutedText) + "><b>" + PanicMode.LevelName(lv) + "</b></color>";
                if (effectButtons[i] != null) effectButtons[i].interactable = on;
            }
            if (status != null)
            {
                if (PanicMode.RoundLive && PanicMode.Assisted)
                    status.text = UiStyle.Icon("info", UiStyle.WarningText) + "  Effects were reduced: this round is marked <b><color=" + UiStyle.WarningText + ">ASSISTED</color></b>.";
                else if (PanicMode.RoundLive)
                    status.text = UiStyle.Icon("info", UiStyle.MutedText) + "  Lowering or turning off an effect marks this round <b>ASSISTED</b>.";
                else
                    status.text = UiStyle.Icon("info", UiStyle.MutedText) + "  Optional stress effects: heartbeat, muffled sound, tunnel vision, fewer hints. Off by default; adjust any time from Pause.";
            }
        }

        static void Tint(Button b, Color c)
        {
            if (b == null || b.targetGraphic == null) return;
            b.targetGraphic.color = c;
            var lip = b.GetComponent<Image>();
            if (lip != null && lip != b.targetGraphic) lip.color = new Color(c.r * 0.55f, c.g * 0.55f, c.b * 0.55f, 1f);
        }
    }
}
