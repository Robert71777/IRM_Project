using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace SplintIt
{
    public enum Sfx { Click, Good, Bad, Success, Fail, Tick, Confirm, Grab, Release, Cloth, StrapTighten, Buckle }

    public static class Feedback
    {
        public static float Volume = 0.8f;

        const int PoolSize = 10;
        static readonly Dictionary<Sfx, AudioClip> fallback = new Dictionary<Sfx, AudioClip>();
        static readonly Dictionary<Sfx, float> lastPlayed = new Dictionary<Sfx, float>();
        static AudioSource[] pool;
        static int next;

        public static Sfx LastSfx { get; private set; }

        public static void Play(Sfx sfx)
        {
            PlayInternal(sfx, null, 1f);
        }

        public static void PlayAt(Sfx sfx, Vector3 position, float volumeScale = 1f)
        {
            PlayInternal(sfx, position, volumeScale);
        }

        public static void Haptic(float amplitude = 0.4f, float seconds = 0.08f)
        {
            Send(XRNode.LeftHand, amplitude, seconds);
            Send(XRNode.RightHand, amplitude, seconds);
        }

        static void Send(XRNode node, float amplitude, float seconds)
        {
            var d = InputDevices.GetDeviceAtXRNode(node);
            if (d.isValid && d.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                d.SendHapticImpulse(0, amplitude, seconds);
        }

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
