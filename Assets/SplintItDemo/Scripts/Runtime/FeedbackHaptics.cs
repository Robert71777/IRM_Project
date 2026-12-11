using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace SplintIt
{
    /// <summary>Haptic scheduler behind <see cref="Feedback"/>. A fixed-size pulse queue flushed in LateUpdate,
    /// so multi-pulse patterns are allocation-free and need no coroutines. Each pulse is sent to, in order:
    /// the interactor that triggered it (XRBaseInputInteractor.SendHapticImpulse), the scene's
    /// HapticImpulsePlayer for that hand, then the legacy InputDevices node.</summary>
    [DefaultExecutionOrder(1000)]
    internal sealed class FeedbackHaptics : MonoBehaviour
    {
        struct Pulse
        {
            public bool used;
            public bool generic;
            public int frame;
            public float at;
            public float amp;
            public float dur;
            public HapticHand hand;
            public XRBaseInputInteractor input;
        }

        const int Capacity = 24;
        static readonly Pulse[] queue = new Pulse[Capacity];
        static FeedbackHaptics instance;
        internal static HapticHand contextHand = HapticHand.Both;
        internal static float contextTime = -100f;

        static HapticImpulsePlayer leftPlayer, rightPlayer;
        static bool playersDirty = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            for (int i = 0; i < Capacity; i++) queue[i] = default;
            instance = null;
            contextHand = HapticHand.Both;
            contextTime = -100f;
            leftPlayer = rightPlayer = null;
            playersDirty = true;
        }

        static void Ensure()
        {
            if (instance != null || !Application.isPlaying) return;
            var go = new GameObject("SplintIt_Haptics");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<FeedbackHaptics>();
        }

        void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; }
        void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }

        static void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            playersDirty = true;
            leftPlayer = rightPlayer = null;
            for (int i = 0; i < Capacity; i++) queue[i].input = null;
        }

        internal static void Enqueue(float delay, float amp, float dur, HapticHand hand, XRBaseInputInteractor input, bool generic)
        {
            if (!Application.isPlaying || amp <= 0f || dur <= 0f) return;
            Ensure();
            int slot = -1;
            float oldest = float.MaxValue;
            int oldestIdx = 0;
            for (int i = 0; i < Capacity; i++)
            {
                if (!queue[i].used) { slot = i; break; }
                if (queue[i].at < oldest) { oldest = queue[i].at; oldestIdx = i; }
            }
            if (slot < 0) slot = oldestIdx;
            queue[slot] = new Pulse
            {
                used = true,
                generic = generic,
                frame = Time.frameCount,
                at = Time.unscaledTime + Mathf.Max(0f, delay),
                amp = amp,
                dur = dur,
                hand = hand,
                input = input
            };
        }

        internal static void PlayPattern(HapticPattern p, HapticHand hand, XRBaseInputInteractor input, float scale)
        {
            if (!Application.isPlaying) return;
            Ensure();
            Feedback.LastPattern = p;
            Feedback.LastPatternFrame = Time.frameCount;
            DropGenericThisFrame(Resolve(hand));
            float s = Mathf.Clamp(scale, 0f, 1.5f);
            switch (p)
            {
                case HapticPattern.Grab:
                    Enqueue(0f, 0.22f * s, 0.03f, hand, input, false);
                    break;
                case HapticPattern.Release:
                    Enqueue(0f, 0.12f * s, 0.02f, hand, input, false);
                    break;
                case HapticPattern.Hover:
                    Enqueue(0f, 0.08f * s, 0.015f, hand, input, false);
                    break;
                case HapticPattern.Placed:
                    Enqueue(0f, 0.38f * s, 0.05f, hand, input, false);
                    break;
                case HapticPattern.Secure:      // crisp double tick
                    Enqueue(0f, 0.75f * s, 0.022f, hand, input, false);
                    Enqueue(0.075f, 0.9f * s, 0.028f, hand, input, false);
                    break;
                case HapticPattern.Mistake:     // three low buzzes
                    for (int i = 0; i < 3; i++) Enqueue(i * 0.14f, 0.5f * s, 0.075f, hand, input, false);
                    break;
                case HapticPattern.Success:     // rising triple
                    Enqueue(0f, 0.3f * s, 0.04f, hand, input, false);
                    Enqueue(0.1f, 0.5f * s, 0.04f, hand, input, false);
                    Enqueue(0.2f, 0.8f * s, 0.08f, hand, input, false);
                    break;
                case HapticPattern.StepDone:
                    Enqueue(0f, 0.35f * s, 0.03f, hand, input, false);
                    Enqueue(0.09f, 0.45f * s, 0.04f, hand, input, false);
                    break;
                case HapticPattern.Heartbeat:   // lub-dub
                    Enqueue(0f, 0.28f * s, 0.045f, hand, input, false);
                    Enqueue(0.26f, 0.16f * s, 0.04f, hand, input, false);
                    break;
                case HapticPattern.LowTime:
                    Enqueue(0f, 0.18f * s, 0.025f, hand, input, false);
                    break;
                case HapticPattern.Collapse:
                    Enqueue(0f, 0.45f * s, 0.12f, hand, input, false);
                    Enqueue(0.16f, 0.3f * s, 0.1f, hand, input, false);
                    break;
            }
        }

        /// <summary>A pattern supersedes a generic Feedback.Haptic() queued in the same frame for the same hand
        /// (e.g. SplintBuildController's mistake buzz is replaced by the three-buzz Mistake pattern).</summary>
        static void DropGenericThisFrame(HapticHand resolved)
        {
            int f = Time.frameCount;
            for (int i = 0; i < Capacity; i++)
            {
                if (!queue[i].used || !queue[i].generic || queue[i].frame != f) continue;
                var h = Resolve(queue[i].hand);
                if (resolved == HapticHand.Both || h == HapticHand.Both || h == resolved) queue[i].used = false;
            }
        }

        static HapticHand Resolve(HapticHand hand)
        {
            if (hand != HapticHand.Context) return hand;
            return Time.unscaledTime - contextTime <= Feedback.ContextWindow ? contextHand : HapticHand.Both;
        }

        void LateUpdate()
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < Capacity; i++)
            {
                if (!queue[i].used || queue[i].at > now) continue;
                var p = queue[i];
                queue[i].used = false;
                queue[i].input = null;
                float amp = Mathf.Clamp01(p.amp * Feedback.HapticStrength);
                if (amp <= 0f) continue;
                if (p.input != null && p.input.isActiveAndEnabled && p.input.SendHapticImpulse(amp, p.dur)) continue;
                var hand = Resolve(p.hand);
                if (hand == HapticHand.Both || hand == HapticHand.Left) SendHand(true, amp, p.dur);
                if (hand == HapticHand.Both || hand == HapticHand.Right) SendHand(false, amp, p.dur);
            }
        }

        static void SendHand(bool left, float amp, float dur)
        {
            if (playersDirty) FindPlayers();
            var player = left ? leftPlayer : rightPlayer;
            if (player != null && player.isActiveAndEnabled && player.SendHapticImpulse(amp, dur)) return;
            SendNode(left ? XRNode.LeftHand : XRNode.RightHand, amp, dur);
        }

        /// <summary>Runs once per scene (first haptic after a load), never per frame.</summary>
        static void FindPlayers()
        {
            playersDirty = false;
            leftPlayer = rightPlayer = null;
            var all = FindObjectsByType<HapticImpulsePlayer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var p in all)
            {
                var t = p.transform;
                for (int i = 0; i < 6 && t != null; i++, t = t.parent)
                {
                    string n = t.name;
                    if (n.IndexOf("Left", System.StringComparison.OrdinalIgnoreCase) >= 0) { if (leftPlayer == null) leftPlayer = p; break; }
                    if (n.IndexOf("Right", System.StringComparison.OrdinalIgnoreCase) >= 0) { if (rightPlayer == null) rightPlayer = p; break; }
                }
            }
        }

        static void SendNode(XRNode node, float amplitude, float seconds)
        {
            var d = InputDevices.GetDeviceAtXRNode(node);
            if (d.isValid && d.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                d.SendHapticImpulse(0, amplitude, seconds);
        }
    }
}
