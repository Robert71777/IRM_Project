using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace SplintIt
{
    public enum Sfx { Click, Good, Bad, Success, Fail, Tick, Confirm, Grab, Release, Cloth, StrapTighten, Buckle }

    /// <summary>Which controller a haptic goes to. Context = the hand that last grabbed/released something
    /// (within <see cref="Feedback.ContextWindow"/> seconds), otherwise both.</summary>
    public enum HapticHand { Both, Left, Right, Context }

    /// <summary>Distinct, learnable vibration patterns. Mistakes and successes never feel the same.</summary>
    public enum HapticPattern
    {
        Grab,       // soft single tick
        Release,    // lighter tick
        Hover,      // tiny tick (item enters a zone that accepts it)
        Placed,     // firm single pulse
        Secure,     // crisp double tick
        Mistake,    // three low buzzes
        Success,    // rising triple
        StepDone,   // short double (tutorial)
        Heartbeat,  // lub-dub, scaled by panic level
        LowTime,    // short tick (left hand)
        Collapse    // long rumble
    }

    public static class Feedback
    {
        public static float Volume = 0.8f;
        public static float HapticStrength = 1f;
        /// <summary>Seconds a grab/release keeps "owning" generic Haptic() calls.</summary>
        public const float ContextWindow = 3f;

        const int PoolSize = 10;
        static readonly Dictionary<Sfx, AudioClip> fallback = new Dictionary<Sfx, AudioClip>();
        static readonly Dictionary<Sfx, float> lastPlayed = new Dictionary<Sfx, float>();
        static AudioSource[] pool;
        static int next;

        public static Sfx LastSfx { get; private set; }
        public static HapticPattern LastPattern { get; internal set; }
        /// <summary>Time.frameCount of the last Pattern() call (lets callers avoid stacking a weaker tick on top).</summary>
        public static int LastPatternFrame { get; internal set; } = -1;

        public static void Play(Sfx sfx)
        {
            PlayInternal(sfx, null, 1f);
        }

        public static void PlayAt(Sfx sfx, Vector3 position, float volumeScale = 1f)
        {
            PlayInternal(sfx, position, volumeScale);
        }

        // ------------------------------------------------------------------ haptics (public API)

        /// <summary>Generic pulse kept for existing callers. Routed to the hand that most recently grabbed or
        /// released an item (so a mistake on release buzzes that hand only); both hands otherwise. If a pattern
        /// is requested for the same hand in the same frame, the pattern wins and this pulse is dropped.</summary>
        public static void Haptic(float amplitude = 0.4f, float seconds = 0.08f)
        {
            FeedbackHaptics.Enqueue(0f, amplitude, seconds, HapticHand.Context, null, true);
        }

        public static void Haptic(HapticHand hand, float amplitude, float seconds)
        {
            FeedbackHaptics.Enqueue(0f, amplitude, seconds, hand, null, false);
        }

        /// <summary>Pulse on the controller that drives this interactor (XRI first, legacy InputDevices fallback).</summary>
        public static void Haptic(IXRInteractor interactor, float amplitude, float seconds)
        {
            FeedbackHaptics.Enqueue(0f, amplitude, seconds, HandOf(interactor), interactor as XRBaseInputInteractor, false);
        }

        public static void Pattern(HapticPattern pattern, HapticHand hand = HapticHand.Context, float scale = 1f)
        {
            FeedbackHaptics.PlayPattern(pattern, hand, null, scale);
        }

        public static void Pattern(HapticPattern pattern, IXRInteractor interactor, float scale = 1f)
        {
            FeedbackHaptics.PlayPattern(pattern, HandOf(interactor), interactor as XRBaseInputInteractor, scale);
        }

        /// <summary>Remember which hand is "busy" so generic haptics from gameplay code go to it.</summary>
        public static void SetContextHand(HapticHand hand)
        {
            if (hand != HapticHand.Left && hand != HapticHand.Right) return;
            FeedbackHaptics.contextHand = hand;
            FeedbackHaptics.contextTime = Time.unscaledTime;
        }

        public static HapticHand HandOf(IXRInteractor interactor)
        {
            if (interactor == null) return HapticHand.Both;
            switch (interactor.handedness)
            {
                case InteractorHandedness.Left: return HapticHand.Left;
                case InteractorHandedness.Right: return HapticHand.Right;
            }
            var t = interactor.transform;
            for (int i = 0; i < 6 && t != null; i++, t = t.parent)
            {
                string n = t.name;
                if (n.IndexOf("Left", System.StringComparison.OrdinalIgnoreCase) >= 0) return HapticHand.Left;
                if (n.IndexOf("Right", System.StringComparison.OrdinalIgnoreCase) >= 0) return HapticHand.Right;
            }
            return HapticHand.Both;
        }

        // ------------------------------------------------------------------ audio

        static void PlayInternal(Sfx sfx, Vector3? position, float volumeScale)
        {
            if (!Application.isPlaying) return;
            float now = Time.unscaledTime;
            if (lastPlayed.TryGetValue(sfx, out var last) && now - last < 0.05f) return;
            lastPlayed[sfx] = now;

            float clipVolume = 0.6f;
            AudioClip clip = null;
            var lib = AudioLibrary.Get();
            if (lib != null) clip = lib.Clip(sfx, out clipVolume);
            if (clip == null)
            {
                clip = Fallback(sfx);
                clipVolume = 0.6f;
            }
            if (clip == null) return;

            var src = NextSource();
            if (src == null) return;
            if (position.HasValue)
            {
                src.transform.position = position.Value;
                src.spatialBlend = 0.75f;
            }
            else
            {
                var cam = Camera.main;
                src.transform.position = cam != null ? cam.transform.position : Vector3.zero;
                src.spatialBlend = 0f;
            }
            src.pitch = 1f;
            src.clip = clip;
            src.volume = Mathf.Clamp01(clipVolume * Volume * volumeScale);
            src.Play();
            LastSfx = sfx;
        }

        static AudioSource NextSource()
        {
            if (pool == null || pool[0] == null)
            {
                var host = new GameObject("SplintIt_FeedbackAudio");
                Object.DontDestroyOnLoad(host);
                pool = new AudioSource[PoolSize];
                for (int i = 0; i < PoolSize; i++)
                {
                    var child = new GameObject("Sfx" + i);
                    child.transform.SetParent(host.transform, false);
                    var s = child.AddComponent<AudioSource>();
                    s.playOnAwake = false;
                    s.loop = false;
                    s.dopplerLevel = 0f;
                    s.rolloffMode = AudioRolloffMode.Linear;
                    s.minDistance = 1.5f;
                    s.maxDistance = 12f;
                    s.priority = 64;
                    pool[i] = s;
                }
                next = 0;
            }
            for (int i = 0; i < PoolSize; i++)
            {
                var s = pool[(next + i) % PoolSize];
                if (!s.isPlaying)
                {
                    next = (next + i + 1) % PoolSize;
                    return s;
                }
            }
            var oldest = pool[next];
            next = (next + 1) % PoolSize;
            return oldest;
        }

        static AudioClip Fallback(Sfx sfx)
        {
            if (fallback.TryGetValue(sfx, out var c) && c != null) return c;
            c = Build(sfx);
            fallback[sfx] = c;
            return c;
        }

        static AudioClip Build(Sfx sfx)
        {
            float[][] notes;
            switch (sfx)
            {
                case Sfx.Click:
                case Sfx.Confirm: notes = new[] { new[] { 880f, 0.05f } }; break;
                case Sfx.Good:
                case Sfx.Buckle: notes = new[] { new[] { 660f, 0.07f }, new[] { 880f, 0.10f } }; break;
                case Sfx.Bad: notes = new[] { new[] { 220f, 0.15f }, new[] { 180f, 0.18f } }; break;
                case Sfx.Success: notes = new[] { new[] { 523f, 0.10f }, new[] { 659f, 0.10f }, new[] { 784f, 0.22f } }; break;
                case Sfx.Fail: notes = new[] { new[] { 330f, 0.15f }, new[] { 262f, 0.25f } }; break;
                case Sfx.Grab:
                case Sfx.Release:
                case Sfx.Cloth:
                case Sfx.StrapTighten: notes = new[] { new[] { 440f, 0.04f } }; break;
                default: notes = new[] { new[] { 1000f, 0.03f } }; break;
            }

            const int rate = 22050;
            float total = 0f;
            foreach (var n in notes) total += n[1];
            var data = new float[Mathf.CeilToInt(total * rate)];
            int pos = 0;
            foreach (var n in notes)
            {
                int len = Mathf.CeilToInt(n[1] * rate);
                for (int i = 0; i < len && pos < data.Length; i++, pos++)
                {
                    float t = (float)i / len;
                    float env = Mathf.Clamp01(Mathf.Min(t * 12f, (1f - t) * 6f));
                    data[pos] = Mathf.Sin(2f * Mathf.PI * n[0] * i / rate) * 0.3f * env;
                }
            }
            var clip = AudioClip.Create("sfx_" + sfx, data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
