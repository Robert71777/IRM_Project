using System;
using UnityEngine;

namespace SplintIt
{
    public enum PanicEffect { Heartbeat, Muffle, Vignette, FewerHints }

    public static class PanicMode
    {
        public const int MaxLevel = 3;
        public const int DefaultLevel = 2;
        public static readonly PanicEffect[] Effects = { PanicEffect.Heartbeat, PanicEffect.Muffle, PanicEffect.Vignette, PanicEffect.FewerHints };

        static bool enabled;
        static readonly int[] levels = { DefaultLevel, DefaultLevel, DefaultLevel, DefaultLevel };

        public static event Action Changed;

        public static bool Enabled => enabled;
        public static bool RoundLive { get; private set; }
        public static bool Assisted { get; private set; }
        public static bool StartedWithPanic { get; private set; }

        public static int RawLevel(PanicEffect e) { return levels[(int)e]; }
        public static int Level(PanicEffect e) { return enabled ? levels[(int)e] : 0; }
        public static float Intensity(PanicEffect e) { return Level(e) / (float)MaxLevel; }

        public static int HintLimit
        {
            get
            {
                switch (Level(PanicEffect.FewerHints))
                {
                    case 0: return int.MaxValue;
                    case 1: return 3;
                    case 2: return 2;
                    default: return 1;
                }
            }
        }

        public static void SetEnabled(bool on)
        {
            if (on == enabled) return;
            if (RoundLive && enabled && !on) Assisted = true;
            enabled = on;
            Changed?.Invoke();
        }

        public static void Toggle() { SetEnabled(!enabled); }

        public static void SetLevel(PanicEffect e, int value)
        {
            value = Mathf.Clamp(value, 0, MaxLevel);
            int i = (int)e;
            if (value == levels[i]) return;
            if (RoundLive && enabled && value < levels[i]) Assisted = true;
            levels[i] = value;
            Changed?.Invoke();
        }

        public static void Cycle(PanicEffect e)
        {
            int v = levels[(int)e];
            SetLevel(e, v >= MaxLevel ? 0 : v + 1);
        }

        public static void BeginRound()
        {
            RoundLive = true;
            Assisted = false;
            StartedWithPanic = enabled;
            Changed?.Invoke();
        }

        public static void EndRound()
        {
            RoundLive = false;
            Changed?.Invoke();
        }

        public static void ResetAll()
        {
            enabled = false;
            RoundLive = false;
            Assisted = false;
            StartedWithPanic = false;
            for (int i = 0; i < levels.Length; i++) levels[i] = DefaultLevel;
            Changed?.Invoke();
        }

        public static string LevelName(int level)
        {
            switch (level)
            {
                case 0: return "OFF";
                case 1: return "LOW";
                case 2: return "MEDIUM";
                default: return "HIGH";
            }
        }

        public static string EffectName(PanicEffect e)
        {
            switch (e)
            {
                case PanicEffect.Heartbeat: return "Heartbeat";
                case PanicEffect.Muffle: return "Muffled audio";
                case PanicEffect.Vignette: return "Tunnel vision";
                default: return "Fewer hints";
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnPlay()
        {
            ResetAll();
            Changed = null;
        }
    }
}
