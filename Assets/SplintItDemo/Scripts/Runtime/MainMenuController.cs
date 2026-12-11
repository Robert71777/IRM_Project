using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SplintIt
{
    /// <summary>SplintIt VR main menu (MainMenu scene). Home -> Play (scenario cards with Guided / Evaluation and the
    /// best saved evaluation) / Tutorial / Settings (comfort + audio) / Credits / Quit. Every reference is assigned by
    /// HikingDemoSceneBuilder.MainMenu; buttons are wired here at runtime. Loading a scenario stores the choice in
    /// MenuSelection and goes through SceneFader (fade to black, async load, fade in); the scenario's DemoFlow then
    /// starts the chosen round directly. Strings are only rebuilt on clicks, never per frame.</summary>
    public class MainMenuController : MonoBehaviour
    {
        public enum Page { Home, Play, Settings, Credits }

        [Serializable]
        public class ScenarioCard
        {
            public string id;
            public GameObject root;
            public Button guidedButton;
            public Button evaluationButton;
            public TMP_Text recordText;
        }

        [Serializable]
        public class VolumeRow
        {
            public Button minus, plus;
            public Image fill;
            public TMP_Text value;
        }

        public enum Volume { Master, Music, Voice, Sfx }

        [Header("Pages")]
        public GameObject homePage;
        public GameObject playPage;
        public GameObject settingsPage;
        public GameObject creditsPage;

        [Header("Home")]
        public Button playButton;
        public Button tutorialButton;
        public Button settingsButton;
        public Button creditsButton;
        public Button quitButton;
        public TMP_Text quitLabel;
        public GameObject tutorialHint;

        [Header("Play")]
        public ScenarioCard[] cards = new ScenarioCard[0];
        public Button playBackButton;

        [Header("Settings")]
        public ComfortSettings comfort;
        public Button seatedButton;
        public TMP_Text seatedLabel;
        public Button heightDownButton, heightUpButton;
        public TMP_Text heightLabel;
        public Button calibrateButton, recenterButton;
        public Button turnButton;
        public TMP_Text turnLabel;
        public Button vignetteButton;
        public TMP_Text vignetteLabel;
        public Button subtitlesButton;
        public TMP_Text subtitlesLabel;
        public VolumeRow master, music, voice, sfx;
        public Button settingsBackButton;
        public TMP_Text settingsNotice;
        public Color toggleOnColor = new Color32(0x1F, 0x9A, 0x94, 0xFF);
        public Color toggleOffColor = new Color32(0x1B, 0x58, 0x64, 0xFF);

        [Header("Credits")]
        public Button creditsBackButton;

        [Header("Audio")]
        public AudioSource musicSource;
        public AudioSource uiSource;
        public AudioClip hoverClip, clickClip, confirmClip, backClip, whooshClip;
        [Range(0f, 1f)] public float musicLevel = 0.55f;
        public float musicFadeSeconds = 2.5f;

        public Page Current { get; private set; } = Page.Home;
        public bool Leaving { get; private set; }

        bool quitPending;
        float musicTarget, musicCurrent;
        float hoverCooldown;

        void Awake()
        {
            SaveSystem.Load();
            MenuSelection.MarkMainMenuVisited();
            MenuSelection.Clear();
            // The menu offers the tutorial itself: do not let a scenario scene bounce first-time players into it.
            TutorialGate.AutoStartEnabled = false;
            Time.timeScale = 1f;
            AudioListener.volume = SaveSystem.Data.volume;
            Feedback.Volume = MenuPrefs.SfxVolume;

            Wire(playButton, () => Show(Page.Play), clickClip);
            Wire(tutorialButton, OpenTutorial, confirmClip);
            Wire(settingsButton, () => Show(Page.Settings), clickClip);
            Wire(creditsButton, () => Show(Page.Credits), clickClip);
            Wire(quitButton, OnQuit, clickClip);
            Wire(playBackButton, () => Show(Page.Home), backClip);
            Wire(settingsBackButton, () => Show(Page.Home), backClip);
            Wire(creditsBackButton, () => Show(Page.Home), backClip);

            foreach (var c in cards)
            {
                if (c == null) continue;
                string id = c.id;
                Wire(c.guidedButton, () => StartScenario(id, GameMode.Guided), confirmClip);
                Wire(c.evaluationButton, () => StartScenario(id, GameMode.Evaluation), confirmClip);
            }

            Wire(seatedButton, () => { if (comfort) comfort.ToggleSeated(); RefreshSettings(); }, clickClip);
            Wire(heightDownButton, () => { if (comfort) comfort.AdjustHeight(-0.05f); RefreshSettings(); }, clickClip);
            Wire(heightUpButton, () => { if (comfort) comfort.AdjustHeight(0.05f); RefreshSettings(); }, clickClip);
            Wire(calibrateButton, () => { if (comfort) comfort.CalibrateEyeHeight(); RefreshSettings(); Notice("Height calibrated for your current pose."); }, confirmClip);
            Wire(recenterButton, () => { if (comfort) comfort.Recenter(); Notice("View recentred."); }, confirmClip);
            Wire(turnButton, () => { MenuPrefs.SnapTurn = !MenuPrefs.SnapTurn; RefreshSettings(); }, clickClip);
            Wire(vignetteButton, () => { MenuPrefs.Vignette = !MenuPrefs.Vignette; RefreshSettings(); }, clickClip);
            Wire(subtitlesButton, () => { MenuPrefs.Subtitles = !MenuPrefs.Subtitles; RefreshSettings(); }, clickClip);
            WireVolume(master, Volume.Master);
            WireVolume(music, Volume.Music);
            WireVolume(voice, Volume.Voice);
            WireVolume(sfx, Volume.Sfx);

            SceneFader.TransitionStarted += OnTransitionStarted;
        }

        void OnDestroy()
        {
            SceneFader.TransitionStarted -= OnTransitionStarted;
        }

        void Start()
        {
            if (tutorialHint != null) tutorialHint.SetActive(!TutorialGate.Seen);
            RefreshRecords();
            RefreshSettings();
            ShowImmediate(Page.Home);
            if (musicSource != null)
            {
                musicCurrent = 0f;
                musicSource.volume = 0f;
                if (musicSource.clip != null && !musicSource.isPlaying) musicSource.Play();
            }
            musicTarget = musicLevel * MenuPrefs.MusicVolume;
            SceneFader.FadeFromBlack();
        }

        void Update()
        {
            if (musicSource != null && !Mathf.Approximately(musicCurrent, musicTarget))
            {
                float rate = Mathf.Max(0.01f, musicLevel) / Mathf.Max(0.1f, musicFadeSeconds);
                musicCurrent = Mathf.MoveTowards(musicCurrent, musicTarget, rate * Time.unscaledDeltaTime);
                musicSource.volume = musicCurrent;
            }
            if (hoverCooldown > 0f) hoverCooldown -= Time.unscaledDeltaTime;
        }

        // ------------------------------------------------------------------ navigation

        public void Show(Page page)
        {
            if (Leaving) return;
            quitPending = false;
            UpdateQuitLabel();
            if (page == Page.Play) RefreshRecords();
            if (page == Page.Settings) RefreshSettings();
            ShowImmediate(page);
        }

        void ShowImmediate(Page page)
        {
            Current = page;
            if (homePage) homePage.SetActive(page == Page.Home);
            if (playPage) playPage.SetActive(page == Page.Play);
            if (settingsPage) settingsPage.SetActive(page == Page.Settings);
            if (creditsPage) creditsPage.SetActive(page == Page.Credits);
            if (settingsNotice != null) settingsNotice.text = "";
        }

        public void StartScenario(string scenarioId, GameMode mode)
        {
            if (Leaving) return;
            string scene = MenuSelection.SceneFor(scenarioId);
            if (scene == null || !Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogWarning("[SplintIt] Scenario '" + scenarioId + "' has no loadable scene.");
                return;
            }
            MenuSelection.Select(scenarioId, mode);
            Feedback.Pattern(HapticPattern.StepDone, HapticHand.Both);
            Leave(scene);
        }

        void OpenTutorial()
        {
            if (Leaving) return;
            MenuSelection.Clear();
            Leave(MenuSelection.TutorialScene);
        }

        void Leave(string scene)
        {
            if (!SceneFader.LoadScene(scene)) { MenuSelection.Clear(); return; }
            Leaving = true;
            SetInteractable(false);
        }

        void OnTransitionStarted(string scene)
        {
            musicTarget = 0f;
            musicFadeSeconds = Mathf.Min(musicFadeSeconds, 0.6f);
            PlayClip(whooshClip, 0.8f);
        }

        void OnQuit()
        {
            if (!quitPending) { quitPending = true; UpdateQuitLabel(); return; }
            quitPending = false;
            UpdateQuitLabel();
            Debug.Log("[SplintIt] Quit from the main menu.");
            Application.Quit();
        }

        void UpdateQuitLabel()
        {
            if (quitLabel != null) quitLabel.text = quitPending ? "TAP AGAIN TO QUIT" : "QUIT";
        }

        void SetInteractable(bool on)
        {
            foreach (var g in GetComponentsInChildren<CanvasGroup>(true)) g.interactable = on;
        }

        // ------------------------------------------------------------------ content

        public void RefreshRecords()
        {
            foreach (var c in cards)
            {
                if (c == null || c.recordText == null) continue;
                int stars, plays;
                float best;
                MenuSelection.GetBest(c.id, out stars, out best, out plays);
                if (plays == 0)
                    c.recordText.text = UiStyle.Stars(0, 3) + "   <color=" + UiStyle.MutedText + ">Not evaluated yet</color>";
                else if (best < 0f)
                    c.recordText.text = UiStyle.Stars(0, 3) + "   <color=" + UiStyle.MutedText + ">" + plays + (plays == 1 ? " attempt" : " attempts") + "</color>";
                else
                {
                    int t = Mathf.FloorToInt(best);
                    c.recordText.text = UiStyle.Stars(stars, 3) + "   <color=#F6E9DA>Best " + (t / 60).ToString("0") + ":" + (t % 60).ToString("00") + "</color>";
                }
            }
        }

        public void RefreshSettings()
        {
            if (seatedLabel != null) seatedLabel.text = comfort != null && comfort.Seated ? "SEATED" : "STANDING";
            if (heightLabel != null)
            {
                int cm = comfort != null ? Mathf.RoundToInt(comfort.HeightOffset * 100f) : 0;
                heightLabel.text = (cm >= 0 ? "+" : "") + cm + " cm";
            }
            if (turnLabel != null) turnLabel.text = MenuPrefs.SnapTurn ? "SNAP" : "SMOOTH";
            if (vignetteLabel != null) vignetteLabel.text = MenuPrefs.Vignette ? "ON" : "OFF";
            if (subtitlesLabel != null) subtitlesLabel.text = MenuPrefs.Subtitles ? "ON" : "OFF";
            Tint(vignetteButton, MenuPrefs.Vignette);
            Tint(subtitlesButton, MenuPrefs.Subtitles);
            Tint(seatedButton, comfort != null && comfort.Seated);
            SetVolumeRow(master, MenuPrefs.MasterVolume);
            SetVolumeRow(music, MenuPrefs.MusicVolume);
            SetVolumeRow(voice, MenuPrefs.VoiceVolume);
            SetVolumeRow(sfx, MenuPrefs.SfxVolume);
        }

        void Tint(Button b, bool on)
        {
            if (b == null || b.targetGraphic == null) return;
            b.targetGraphic.color = on ? toggleOnColor : toggleOffColor;
        }

        static void SetVolumeRow(VolumeRow row, float v)
        {
            if (row == null) return;
            if (row.fill != null) row.fill.fillAmount = v;
            if (row.value != null) row.value.text = Mathf.RoundToInt(v * 100f) + "%";
        }

        void Notice(string text)
        {
            if (settingsNotice != null) settingsNotice.text = text;
        }

        public void StepVolume(Volume which, int dir)
        {
            switch (which)
            {
                case Volume.Master: MenuPrefs.MasterVolume = MenuPrefs.Step(MenuPrefs.MasterVolume, dir); break;
                case Volume.Music:
                    MenuPrefs.MusicVolume = MenuPrefs.Step(MenuPrefs.MusicVolume, dir);
                    if (!Leaving) musicTarget = musicLevel * MenuPrefs.MusicVolume;
                    break;
                case Volume.Voice: MenuPrefs.VoiceVolume = MenuPrefs.Step(MenuPrefs.VoiceVolume, dir); break;
                case Volume.Sfx: MenuPrefs.SfxVolume = MenuPrefs.Step(MenuPrefs.SfxVolume, dir); break;
            }
            RefreshSettings();
        }

        void WireVolume(VolumeRow row, Volume which)
        {
            if (row == null) return;
            Wire(row.minus, () => StepVolume(which, -1), clickClip);
            Wire(row.plus, () => StepVolume(which, +1), clickClip);
        }

        // ------------------------------------------------------------------ audio / wiring

        void Wire(Button b, Action action, AudioClip clip)
        {
            if (b == null) return;
            b.onClick.AddListener(() =>
            {
                if (Leaving) return;
                PlayClip(clip, 1f);
                action();
            });
            var h = b.GetComponent<MenuButtonHaptics>();
            if (h != null && h.menu == null) h.menu = this;
        }

        public void PlayHover()
        {
            if (Leaving || hoverCooldown > 0f) return;
            hoverCooldown = 0.06f;
            PlayClip(hoverClip, 1f);
        }

        void PlayClip(AudioClip clip, float scale)
        {
            if (uiSource == null || clip == null) return;
            uiSource.PlayOneShot(clip, Mathf.Clamp01(scale * MenuPrefs.SfxVolume / 0.8f));
        }
    }
}
