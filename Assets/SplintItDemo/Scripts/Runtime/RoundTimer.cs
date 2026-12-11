using System;
using TMPro;
using UnityEngine;

namespace SplintIt
{
    /// <summary>Countdown (Evaluation) or free stopwatch (Guided). Text always carries a symbol,
    /// never colour alone: normal / (!) low / || paused / (X) expired.
    /// Outputs are only rewritten when the displayed second or state changes, and every label string is cached,
    /// so a running round allocates nothing and does not dirty the canvas every frame.</summary>
    public class RoundTimer : MonoBehaviour
    {
        public float durationSeconds = 150f;
        public float lowTimeSeconds = 30f;
        public TMP_Text[] outputs;

        public TimerState State { get; private set; } = TimerState.Idle;
        public bool Timed { get; private set; }
        public float Elapsed { get; private set; }
        public float Remaining => Mathf.Max(0f, durationSeconds - Elapsed);
        public event Action Expired;

        bool paused;
        int lastWholeSecond = -1;
        int shownKey = int.MinValue;

        // label caches, filled lazily (one string per distinct second ever shown)
        const int CacheSeconds = 60 * 60;
        enum Label { Time, Low, PausedTimed, Untimed, Count }
        static readonly string[][] labels = new string[(int)Label.Count][];
        static readonly string[] Prefixes = { "TIME  ", "(!) LOW TIME  ", "|| PAUSED  ", "NO TIME LIMIT  " };
        const string IdleText = "TIME --:--";
        const string PausedUntimedText = "|| PAUSED";
        const string ExpiredText = "(X) TIME UP  00:00";

        public void StartCountdown() { Begin(true); }
        public void StartUntimed() { Begin(false); }

        void Begin(bool timed)
        {
            Timed = timed;
            Elapsed = 0f;
            paused = false;
            lastWholeSecond = -1;
            State = TimerState.Normal;
            Refresh();
        }

        public void Stop()
        {
            State = TimerState.Idle;
            paused = false;
            Refresh();
        }

        public void SetPaused(bool value)
        {
            if (State == TimerState.Idle || State == TimerState.Expired) return;
            paused = value;
            Refresh();
        }

        void Update()
        {
            if (State != TimerState.Normal && State != TimerState.Low) return;
            if (paused) return;

            Elapsed += Time.deltaTime;
            if (Timed)
            {
                if (Remaining <= 0f)
                {
                    State = TimerState.Expired;
                    Refresh();
                    Expired?.Invoke();
                    return;
                }
                if (Remaining <= lowTimeSeconds)
                {
                    State = TimerState.Low;
                    int s = Mathf.CeilToInt(Remaining);
                    if (s != lastWholeSecond)
                    {
                        lastWholeSecond = s;
                        Feedback.Play(Sfx.Tick);
                        // felt on the wrist that wears the timer; stronger in the last 10 s
                        Feedback.Pattern(HapticPattern.LowTime, HapticHand.Left, s <= 10 ? 1.4f : 1f);
                    }
                }
            }
            Refresh();
        }

        /// <summary>Formats seconds as mm:ss without allocating after the first time a value is seen.</summary>
        public static string Mmss(int total)
        {
            total = Mathf.Max(0, total);
            return Cached(Label.Count, total);
        }

        static readonly string[] mmssCache = new string[CacheSeconds];

        static string Cached(Label label, int seconds)
        {
            if (seconds >= CacheSeconds) return label == Label.Count ? Format(seconds) : Prefixes[(int)label] + Format(seconds);
            if (label == Label.Count)
                return mmssCache[seconds] ?? (mmssCache[seconds] = Format(seconds));
            var arr = labels[(int)label] ?? (labels[(int)label] = new string[CacheSeconds]);
            return arr[seconds] ?? (arr[seconds] = Prefixes[(int)label] + Mmss(seconds));
        }

        static string Format(int total) { return (total / 60).ToString("00") + ":" + (total % 60).ToString("00"); }

        int ShownSeconds()
        {
            if (!Timed) return Mathf.FloorToInt(Elapsed);
            return Mathf.CeilToInt(Remaining);
        }

        int DisplayKey()
        {
            // state (3 bits) | paused | timed | seconds
            int s = State == TimerState.Idle || State == TimerState.Expired ? 0 : Mathf.Min(ShownSeconds(), 1 << 22);
            return ((int)State << 26) | ((paused ? 1 : 0) << 25) | ((Timed ? 1 : 0) << 24) | s;
        }

        string Describe()
        {
            if (State == TimerState.Idle) return IdleText;
            int secs = ShownSeconds();
            if (paused) return Timed ? Cached(Label.PausedTimed, secs) : PausedUntimedText;
            if (State == TimerState.Expired) return ExpiredText;
            if (!Timed) return Cached(Label.Untimed, secs);
            if (State == TimerState.Low) return Cached(Label.Low, secs);
            return Cached(Label.Time, secs);
        }

        void Refresh()
        {
            int key = DisplayKey();
            if (key == shownKey) return;
            shownKey = key;
            if (outputs == null) return;
            string text = Describe();
            for (int i = 0; i < outputs.Length; i++)
            {
                var o = outputs[i];
                if (o != null && !ReferenceEquals(o.text, text)) o.text = text;
            }
        }
    }
}
