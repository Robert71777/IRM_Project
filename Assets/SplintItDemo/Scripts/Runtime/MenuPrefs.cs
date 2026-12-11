using System.Reflection;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

namespace SplintIt
{
    /// <summary>Main-menu settings that the existing SaveSystem has no field for, stored in PlayerPrefs
    /// (keys "splintit.menu.*"), plus helpers that apply ALL comfort/audio preferences in every scene:
    ///  - master volume, seated mode, height offset and subtitles stay in SaveSystem.Data (volume / seated /
    ///    heightOffset / subtitles) exactly as the in-game boards use them;
    ///  - snap vs smooth turn and the tunnelling vignette are applied to the XR rig of every loaded scene;
    ///  - SFX volume drives Feedback.Volume, voice volume scales each NPC line (AudioDirector.VoiceStarted) and music
    ///    volume scales the AudioDirector music source and the main-menu track (see MenuAudioPrefs).</summary>
    public static class MenuPrefs
    {
        const string KSnap = "splintit.menu.snapTurn";
        const string KVignette = "splintit.menu.vignette";
        const string KMusic = "splintit.menu.musicVolume";
        const string KVoice = "splintit.menu.voiceVolume";
        const string KSfx = "splintit.menu.sfxVolume";

        public static bool SnapTurn
        {
            get => PlayerPrefs.GetInt(KSnap, 1) == 1;
            set { PlayerPrefs.SetInt(KSnap, value ? 1 : 0); PlayerPrefs.Save(); ApplyToScene(); }
        }

        public static bool Vignette
        {
            get => PlayerPrefs.GetInt(KVignette, 1) == 1;
            set { PlayerPrefs.SetInt(KVignette, value ? 1 : 0); PlayerPrefs.Save(); ApplyToScene(); }
        }

        public static float MusicVolume
        {
            get => PlayerPrefs.GetFloat(KMusic, 0.8f);
            set { PlayerPrefs.SetFloat(KMusic, Mathf.Clamp01(value)); PlayerPrefs.Save(); }
        }

        public static float VoiceVolume
        {
            get => PlayerPrefs.GetFloat(KVoice, 1f);
            set { PlayerPrefs.SetFloat(KVoice, Mathf.Clamp01(value)); PlayerPrefs.Save(); }
        }

        public static float SfxVolume
        {
            get => PlayerPrefs.GetFloat(KSfx, 0.8f);
            set { PlayerPrefs.SetFloat(KSfx, Mathf.Clamp01(value)); PlayerPrefs.Save(); Feedback.Volume = SfxVolume; }
        }

        /// <summary>Master volume (SaveSystem.Data.volume, applied through AudioListener.volume like DemoFlow does).</summary>
        public static float MasterVolume
        {
            get { SaveSystem.Load(); return SaveSystem.Data.volume; }
            set
            {
                SaveSystem.Load();
                SaveSystem.Data.volume = Mathf.Clamp01(value);
                AudioListener.volume = SaveSystem.Data.volume;
                SaveSystem.SavePreferences();
            }
        }

        public static bool Subtitles
        {
            get { SaveSystem.Load(); return SaveSystem.Data.subtitles; }
            set { SaveSystem.Load(); SaveSystem.Data.subtitles = value; SaveSystem.SavePreferences(); }
        }

        /// <summary>Volume steps used by the menu (0, 10 .. 100 %).</summary>
        public static float Step(float v, int dir)
        {
            return Mathf.Clamp01(Mathf.Round(v * 10f + dir) / 10f);
        }

        // ------------------------------------------------------------------ apply to every scene

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            MenuAudioPrefs.Ensure();
            ApplyToScene();
        }

        static void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ApplyToScene();
        }

        /// <summary>Applies turn style, vignette and SFX volume to whatever is loaded now. Runs once per scene load
        /// (and when a setting changes), never per frame.</summary>
        public static void ApplyToScene()
        {
            if (!Application.isPlaying) return;
            Feedback.Volume = SfxVolume;
            var rig = Object.FindAnyObjectByType<XROrigin>();
            if (rig != null) ApplyToRig(rig);
        }

        public static void ApplyToRig(XROrigin rig)
        {
            bool snap = SnapTurn;
            // Starter Assets: ControllerInputActionManager.smoothTurnEnabled switches the turn input between the
            // snap and continuous providers (that class lives in the Samples assembly, so reach it by name).
            bool handled = false;
            foreach (var mb in rig.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || mb.GetType().Name != "ControllerInputActionManager") continue;
                var p = mb.GetType().GetProperty("smoothTurnEnabled", BindingFlags.Public | BindingFlags.Instance);
                if (p != null && p.CanWrite) { p.SetValue(mb, !snap); handled = true; }
            }
            if (!handled)
            {
                foreach (var s in rig.GetComponentsInChildren<SnapTurnProvider>(true)) s.enabled = snap;
                foreach (var c in rig.GetComponentsInChildren<ContinuousTurnProvider>(true)) c.enabled = !snap;
            }
            bool vignette = Vignette;
            foreach (var v in rig.GetComponentsInChildren<TunnelingVignetteController>(true))
                v.gameObject.SetActive(vignette);
        }
    }

    /// <summary>Persistent helper that applies the music / voice volume preferences on top of AudioDirector without
    /// touching it: it restores AudioDirector's own (unscaled) music volume before AudioDirector.Update runs
    /// (execution order 40 &lt; 50) and writes the scaled value after it in LateUpdate, so AudioDirector's fades keep
    /// working; voice lines are scaled once when they start. No allocations per frame.</summary>
    [DefaultExecutionOrder(40)]
    public class MenuAudioPrefs : MonoBehaviour
    {
        static MenuAudioPrefs instance;
        AudioSource music;
        float unscaled = -1f;

        public static void Ensure()
        {
            if (instance != null || !Application.isPlaying) return;
            var go = new GameObject("SplintIt_MenuAudioPrefs");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<MenuAudioPrefs>();
        }

        void OnEnable() { AudioDirector.VoiceStarted += OnVoice; }
        void OnDisable() { AudioDirector.VoiceStarted -= OnVoice; }
        void OnDestroy() { if (instance == this) instance = null; }

        static void OnVoice(AudioSource src, AudioClip clip)
        {
            if (src != null) src.volume *= MenuPrefs.VoiceVolume;
        }

        float musicScale = 1f;
        float nextPrefRead;

        void Update()
        {
            if (music == null)
            {
                var ad = AudioDirector.Instance;
                if (ad == null) return;
                music = ad.Music;
                unscaled = -1f;
                if (music == null) return;
            }
            if (unscaled >= 0f) music.volume = unscaled;
        }

        void LateUpdate()
        {
            if (music == null) return;
            if (Time.unscaledTime >= nextPrefRead) { musicScale = MenuPrefs.MusicVolume; nextPrefRead = Time.unscaledTime + 0.5f; }
            unscaled = music.volume;
            music.volume = unscaled * musicScale;
        }
    }
}
