using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace SplintIt
{
    [DefaultExecutionOrder(50)]
    public class AudioDirector : MonoBehaviour
    {
        public static AudioDirector Instance { get; private set; }

        public DemoFlow Flow { get; private set; }
        public FlowState State { get; private set; } = FlowState.Playing;
        public string ScenarioId { get; private set; } = "hiking";
        public AudioSource Ambient => ambient;
        public AudioSource Music => music;
        public AudioSource Heart => heart;
        public AudioSource Voice => voice;
        public string LastVoiceKey { get; private set; } = "";
        public bool VoiceActive => voice != null && voice.isPlaying;
        /// <summary>The NPC the voice belongs to (null outside a round scene).</summary>
        public NpcReaction Speaker => npc;
        /// <summary>Mouth cues for the voice clips (null if the library has none).</summary>
        public VoiceLipSyncData LipSync => lib != null ? lib.lipSync : null;

        /// <summary>Raised whenever a voice line starts: the source playing it and the clip. NpcLipSync listens.</summary>
        public static event Action<AudioSource, AudioClip> VoiceStarted;

        // The clips carry their own mood pitch/tempo now, so the runtime jitter stays small.
        const float VoicePitchJitter = 0.02f;
        const int SetupAttempts = 3;

        AudioLibrary lib;
        AudioSource ambient, music, heart, voice;
        Transform voiceAnchor;
        NpcReaction npc;
        RoundTimer timer;
        SplintBuildController build;
        readonly Dictionary<SplintItem, ItemState> itemStates = new Dictionary<SplintItem, ItemState>();
        readonly Dictionary<SplintItem, HapticHand> itemHand = new Dictionary<SplintItem, HapticHand>();
        readonly List<SplintItem> hookedItems = new List<SplintItem>();
        readonly List<XRBaseInteractable> hookedLimbs = new List<XRBaseInteractable>();
        readonly List<XRGrabInteractable> hookedGrabs = new List<XRGrabInteractable>();
        UnityEngine.UI.Button hookedHint;
        SplintBuildController hookedBuild;
        float nextSetup, duck = 1f, painCooldownUntil, briefingAt = -1f;
        int setupTries;
        bool setupPending = true;
        string lastSpeech = "";
        bool speechWasActive;
        int painIndex = -1;
        AudioLibrary.VoiceEntry lastVoice;
        bool hasPrevState;
        FlowState prevState;

        // held items per hand, for zone-hover ticks and context haptics
        SplintItem heldLeft, heldRight;
        IXRSelectInteractor heldLeftBy, heldRightBy;
        PlacementZone hoverLeft, hoverRight;

        UnityAction<SelectEnterEventArgs> onGrabEntered;
        UnityAction<SelectExitEventArgs> onGrabExited;
        UnityAction<HoverEnterEventArgs> onLimbHover;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Instance != null) return;
            var go = new GameObject("SplintIt_AudioDirector");
            DontDestroyOnLoad(go);
            go.AddComponent<AudioDirector>();
            go.AddComponent<PanicEffects>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            onGrabEntered = OnGrabEntered;
            onGrabExited = OnGrabExited;
            onLimbHover = OnLimbHover;
            lib = AudioLibrary.Get();
            ambient = MakeSource("Ambient", true);
            music = MakeSource("Music", true);
            heart = MakeSource("Heartbeat", true);
            voiceAnchor = new GameObject("VoiceAnchor").transform;
            voiceAnchor.SetParent(transform, false);
            voice = voiceAnchor.gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1f;
            voice.rolloffMode = AudioRolloffMode.Logarithmic;
            voice.minDistance = 0.6f;
            voice.maxDistance = 15f;
            voice.dopplerLevel = 0f;
            voice.spread = 30f;
            voice.priority = 32;
            if (lib != null)
            {
                music.clip = lib.menuMusic;
                heart.clip = lib.heartbeat;
            }
            SceneManager.sceneLoaded += OnSceneLoaded;
            setupPending = true;
            setupTries = 0;
            nextSetup = 0f;
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            UnhookAll();
            if (Instance == this) Instance = null;
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            Flow = null;
            npc = null;
            timer = null;
            build = null;
            heldLeft = heldRight = null;
            heldLeftBy = heldRightBy = null;
            hoverLeft = hoverRight = null;
            setupPending = true;
            setupTries = 0;
            nextSetup = 0f;
        }

        AudioSource MakeSource(string name, bool loop)
        {
            var child = new GameObject(name);
            child.transform.SetParent(transform, false);
            var s = child.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0f;
            s.volume = 0f;
            s.priority = 16;
            return s;
        }

        void Update()
        {
            // Scene lookups happen only right after a scene load (a few retries), never on a timer forever.
            // The tutorial has no DemoFlow: it still gets item/grab hooks, just no round lifecycle.
            if (setupPending && Time.unscaledTime >= nextSetup) SceneSetup();

            State = Flow != null ? Flow.State : FlowState.Playing;
            TrackRoundLifecycle();
            UpdateMix();
            UpdateItems();
            UpdateHeld();
            if (State == FlowState.Menu && briefingAt > 0f && Time.unscaledTime >= briefingAt && !VoiceActive)
            {
                briefingAt = -1f;
                if (npc != null) npc.Say(AudioVoiceLines.Briefing, 4.5f);
            }
        }

        void LateUpdate()
        {
            PollSpeech();
            if (voice != null && voiceAnchor != null) voiceAnchor.position = HeadPosition();
        }

        void SceneSetup()
        {
            setupTries++;
            nextSetup = Time.unscaledTime + 1f;
            var flow = FindAnyObjectByType<DemoFlow>();
            if (flow != null) Bind(flow);
            else BindBuild(FindAnyObjectByType<SplintBuildController>());
            HookItems();
            HookGrabs();
            UpdateScenario();
            if (flow != null || setupTries >= SetupAttempts) setupPending = false;
        }

        void TrackRoundLifecycle()
        {
            if (!hasPrevState) { hasPrevState = true; prevState = State; if (State == FlowState.Menu) briefingAt = Time.unscaledTime + 8f; return; }
            if (State == prevState) return;
            if (State == FlowState.Cutscene || (State == FlowState.Playing && prevState != FlowState.Paused && prevState != FlowState.Cutscene))
                PanicMode.BeginRound();
            if (State == FlowState.Menu || State == FlowState.Result)
                PanicMode.EndRound();
            if (State == FlowState.Menu) briefingAt = Time.unscaledTime + 8f;
            else briefingAt = -1f;
            prevState = State;
        }

        void Bind(DemoFlow flow)
        {
            if (flow == null) return;
            Flow = flow;
            npc = flow.npc;
            timer = flow.timer;
            lastSpeech = "";
            speechWasActive = false;
            BindBuild(flow.build);
            if (hookedHint != null) hookedHint.onClick.RemoveListener(OnHintPressed);
            hookedHint = flow.hintButton;
            if (hookedHint != null) hookedHint.onClick.AddListener(OnHintPressed);
            HookLimbs(flow);
        }

        void BindBuild(SplintBuildController b)
        {
            build = b;
            if (hookedBuild == b) return;
            if (hookedBuild != null) hookedBuild.Toast -= OnToast;
            hookedBuild = b;
            if (b != null) b.Toast += OnToast;
        }

        void HookItems()
        {
            foreach (var it in hookedItems)
            {
                if (it == null) continue;
                it.PickedUp -= OnItemPickedUp;
                it.Released -= OnItemReleased;
            }
            hookedItems.Clear();
            itemStates.Clear();
            itemHand.Clear();
            foreach (var it in FindObjectsByType<SplintItem>(FindObjectsInactive.Include))
            {
                it.PickedUp += OnItemPickedUp;
                it.Released += OnItemReleased;
                hookedItems.Add(it);
                itemStates[it] = it.State;
            }
        }

        /// <summary>Every grabbable (splint items and the tutorial's practice splint) reports which hand grabbed
        /// or released it, so haptics go to that controller only.</summary>
        void HookGrabs()
        {
            foreach (var g in hookedGrabs)
            {
                if (g == null) continue;
                g.selectEntered.RemoveListener(onGrabEntered);
                g.selectExited.RemoveListener(onGrabExited);
            }
            hookedGrabs.Clear();
            foreach (var g in FindObjectsByType<XRGrabInteractable>(FindObjectsInactive.Include))
            {
                g.selectEntered.AddListener(onGrabEntered);
                g.selectExited.AddListener(onGrabExited);
                hookedGrabs.Add(g);
            }
        }

        void HookLimbs(DemoFlow flow)
        {
            foreach (var l in hookedLimbs) if (l != null) l.hoverEntered.RemoveListener(onLimbHover);
            hookedLimbs.Clear();
            Transform root = flow.ragdoll != null ? flow.ragdoll.transform : (npc != null ? npc.transform : null);
            if (root == null) return;
            foreach (var p in root.GetComponentsInChildren<Pokeable>(true))
            {
                var inter = p.GetComponent<XRBaseInteractable>();
                if (inter == null || inter is XRGrabInteractable) continue;
                inter.hoverEntered.AddListener(onLimbHover);
                hookedLimbs.Add(inter);
            }
        }

        void UnhookAll()
        {
            foreach (var g in hookedGrabs)
            {
                if (g == null) continue;
                g.selectEntered.RemoveListener(onGrabEntered);
                g.selectExited.RemoveListener(onGrabExited);
            }
            hookedGrabs.Clear();
            foreach (var l in hookedLimbs) if (l != null) l.hoverEntered.RemoveListener(onLimbHover);
            hookedLimbs.Clear();
            if (hookedBuild != null) hookedBuild.Toast -= OnToast;
            hookedBuild = null;
            if (hookedHint != null) hookedHint.onClick.RemoveListener(OnHintPressed);
            hookedHint = null;
        }

        void UpdateScenario()
        {
            string id = DetectScenario();
            if (id == ScenarioId && ambient.clip != null) return;
            ScenarioId = id;
            if (lib == null) return;
            var clip = lib.Ambient(id);
            if (clip != ambient.clip)
            {
                ambient.clip = clip;
                if (clip != null) ambient.Play();
            }
        }

        string DetectScenario()
        {
            var info = FindAnyObjectByType<ScenarioInfo>();
            if (info != null && !string.IsNullOrEmpty(info.id)) return MapScenario(info.id);
            string hint = SceneManager.GetActiveScene().name + " " + (Flow != null ? Flow.scenarioName : "");
            return MapScenario(hint);
        }

        static string MapScenario(string raw)
        {
            string s = raw.ToLowerInvariant();
            if (s.Contains("park")) return "park";
            if (s.Contains("car") || s.Contains("road") || s.Contains("traffic")) return "car";
            return "hiking";
        }

        void UpdateMix()
        {
            float dt = Time.unscaledDeltaTime;
            float duckTarget = VoiceActive ? 0.45f : 1f;
            duck = Mathf.MoveTowards(duck, duckTarget, dt * (duckTarget < duck ? 3f : 0.8f));

            float ambBase = lib != null ? lib.ambientVolume : 0.3f;
            float musBase = lib != null ? lib.musicVolume : 0.22f;
            float ambTarget = (State == FlowState.Menu ? ambBase * 0.6f : ambBase) * duck;
            float musTarget = State == FlowState.Menu ? musBase * duck : 0f;

            ambient.volume = Mathf.MoveTowards(ambient.volume, ambTarget, dt * 0.4f);
            if (ambient.clip != null && !ambient.isPlaying) ambient.Play();

            if (music.clip != null)
            {
                music.volume = Mathf.MoveTowards(music.volume, musTarget, dt * 0.25f);
                if (musTarget > 0f && !music.isPlaying) music.Play();
                if (musTarget <= 0f && music.volume <= 0.001f && music.isPlaying) music.Pause();
            }

            if (heart.clip != null)
            {
                bool low = timer != null && timer.State == TimerState.Low && (State == FlowState.Playing);
                bool round = Flow != null && (State == FlowState.Playing || State == FlowState.Paused || State == FlowState.Cutscene);
                float panic = round ? PanicMode.Intensity(PanicEffect.Heartbeat) : 0f;
                float target = Mathf.Max(low ? 0.22f : 0f, panic * 0.34f);
                if (State == FlowState.Paused) target *= 0.5f;
                float pitch = 0.92f + panic * 0.12f + (low ? 0.22f : 0f);
                heart.pitch = Mathf.MoveTowards(heart.pitch, pitch, dt * 0.3f);
                heart.volume = Mathf.MoveTowards(heart.volume, target, dt * 0.35f);
                if (target > 0f && !heart.isPlaying) heart.Play();
                if (target <= 0f && heart.volume <= 0.001f && heart.isPlaying) heart.Stop();
            }
        }

        public float HeartPhase
        {
            get
            {
                if (heart == null || heart.clip == null || !heart.isPlaying) return Mathf.Repeat(Time.unscaledTime * 1.1f, 1f);
                return heart.timeSamples / (float)Mathf.Max(1, heart.clip.samples);
            }
        }

        void UpdateItems()
        {
            if (hookedItems.Count == 0) return;
            for (int i = 0; i < hookedItems.Count; i++)
            {
                var it = hookedItems[i];
                if (it == null) continue;
                var s = it.State;
                if (!itemStates.TryGetValue(it, out var prev) || prev == s) { itemStates[it] = s; continue; }
                itemStates[it] = s;
                if (State != FlowState.Playing) continue;
                Vector3 p = it.transform.position;
                HapticHand hand = itemHand.TryGetValue(it, out var h) ? h : HapticHand.Context;
                if (s == ItemState.PartiallyWrapped)
                {
                    Feedback.PlayAt(Sfx.StrapTighten, p);
                    Feedback.Pattern(HapticPattern.Placed, hand, 0.8f);
                }
                else if (s == ItemState.Secured)
                {
                    Feedback.PlayAt(Sfx.Buckle, p);
                    Feedback.Pattern(HapticPattern.Secure, hand);
                }
                else if (s == ItemState.Positioned)
                {
                    if (it.role == ItemRole.Padding) Feedback.PlayAt(Sfx.Cloth, p);
                    Feedback.Pattern(HapticPattern.Placed, hand);
                }
            }
        }

        /// <summary>Keeps the "busy hand" fresh while something is held, and gives a tiny tick when a held item
        /// enters an arm zone that accepts it (4 distance checks per held item, no physics).</summary>
        void UpdateHeld()
        {
            if (heldLeft != null && !heldLeft.IsHeld) { heldLeft = null; heldLeftBy = null; hoverLeft = null; }
            if (heldRight != null && !heldRight.IsHeld) { heldRight = null; heldRightBy = null; hoverRight = null; }
            if (heldRight != null) Feedback.SetContextHand(HapticHand.Right);
            else if (heldLeft != null) Feedback.SetContextHand(HapticHand.Left);

            if (build == null || !build.Active || State != FlowState.Playing) return;
            CheckHover(heldLeft, heldLeftBy, ref hoverLeft);
            CheckHover(heldRight, heldRightBy, ref hoverRight);
        }

        void CheckHover(SplintItem item, IXRSelectInteractor by, ref PlacementZone current)
        {
            if (item == null) { current = null; return; }
            Vector3 p = item.transform.position;
            PlacementZone hit = null;
            if (InZone(build.supportZone, item, p)) hit = build.supportZone;
            else if (InZone(build.paddingZone, item, p)) hit = build.paddingZone;
            else if (InZone(build.strapUpperZone, item, p)) hit = build.strapUpperZone;
            else if (InZone(build.strapLowerZone, item, p)) hit = build.strapLowerZone;
            if (hit != null && hit != current) Feedback.Pattern(HapticPattern.Hover, by);
            current = hit;
        }

        static bool InZone(PlacementZone z, SplintItem item, Vector3 p)
        {
            return z != null && (z.Occupant == null || z.Occupant == item) && z.Accepts(item) && z.Contains(p);
        }

        void OnGrabEntered(SelectEnterEventArgs args)
        {
            if (args == null || args.interactorObject == null) return;
            var hand = Feedback.HandOf(args.interactorObject);
            Feedback.SetContextHand(hand);
            if (Feedback.LastPatternFrame != Time.frameCount) Feedback.Pattern(HapticPattern.Grab, args.interactorObject);
            var t = args.interactableObject != null ? args.interactableObject.transform : null;
            var item = t != null ? t.GetComponent<SplintItem>() : null;
            if (item == null) return;
            itemHand[item] = hand;
            if (hand == HapticHand.Left) { heldLeft = item; heldLeftBy = args.interactorObject; hoverLeft = null; }
            else if (hand == HapticHand.Right) { heldRight = item; heldRightBy = args.interactorObject; hoverRight = null; }
        }

        void OnGrabExited(SelectExitEventArgs args)
        {
            if (args == null || args.interactorObject == null) return;
            var hand = Feedback.HandOf(args.interactorObject);
            Feedback.SetContextHand(hand);
            // A mistake / secure pattern triggered by this same release (SplintBuildController runs first) wins.
            if (Feedback.LastPatternFrame != Time.frameCount) Feedback.Pattern(HapticPattern.Release, args.interactorObject);
            var t = args.interactableObject != null ? args.interactableObject.transform : null;
            var item = t != null ? t.GetComponent<SplintItem>() : null;
            if (item == null) return;
            itemHand[item] = hand;
            if (heldLeft == item && hand == HapticHand.Left) { heldLeft = null; heldLeftBy = null; hoverLeft = null; }
            if (heldRight == item && hand == HapticHand.Right) { heldRight = null; heldRightBy = null; hoverRight = null; }
        }

        void OnItemPickedUp(SplintItem it)
        {
            if (it == null) return;
            bool soft = it.role == ItemRole.Padding || it.role == ItemRole.Strap;
            Feedback.PlayAt(soft ? Sfx.Cloth : Sfx.Grab, it.transform.position, soft ? 0.8f : 1f);
        }

        void OnItemReleased(SplintItem it)
        {
            if (it == null) return;
            Feedback.PlayAt(Sfx.Release, it.transform.position);
        }

        void OnToast(string message, bool positive)
        {
            if (positive) return;
            Feedback.Pattern(HapticPattern.Mistake, HapticHand.Context);
            if (State != FlowState.Playing || Flow == null) return;
            SayPain();
        }

        void OnHintPressed()
        {
            if (State != FlowState.Playing || build == null || npc == null) return;
            int step = Mathf.Clamp(build.CurrentStepIndex, 0, AudioVoiceLines.Hints.Length - 1);
            npc.Say(AudioVoiceLines.Hints[step], 4.5f);
        }

        void OnLimbHover(HoverEnterEventArgs args)
        {
            if (State != FlowState.Playing || args == null || args.interactorObject == null) return;
            var inter = args.interactableObject as XRBaseInteractable;
            Transform attach = args.interactorObject.GetAttachTransform(args.interactableObject);
            if (inter == null || attach == null) return;
            float d = float.MaxValue;
            foreach (var c in inter.colliders)
                if (c != null && c.enabled) d = Mathf.Min(d, Vector3.Distance(c.ClosestPoint(attach.position), attach.position));
            if (d > 0.15f) return;
            SayPain();
        }

        /// <summary>Pain reaction: the friend flinches every time, and says a line at most every 4 s.</summary>
        public void SayPain()
        {
            if (npc == null) return;
            npc.Flinch(1f);
            if (Time.unscaledTime < painCooldownUntil) return;
            painCooldownUntil = Time.unscaledTime + 4f;
            int n = AudioVoiceLines.Pain.Length;
            int next = UnityEngine.Random.Range(0, n);
            if (next == painIndex && n > 1) next = (next + 1 + UnityEngine.Random.Range(0, n - 1)) % n;
            painIndex = next;
            npc.Say(AudioVoiceLines.Pain[painIndex], 2.5f);
        }

        void PollSpeech()
        {
            if (npc == null || npc.speechBubble == null || npc.speechText == null) return;
            bool active = npc.speechBubble.activeSelf;
            string text = npc.speechText.text ?? "";
            if (active && (!speechWasActive || text != lastSpeech))
            {
                lastSpeech = text;
                OnLine(text);
            }
            speechWasActive = npc.speechBubble.activeSelf;
        }

        void OnLine(string text)
        {
            var entry = lib != null ? lib.PickVoice(text, lastVoice) : null;
            if (entry == null || entry.clip == null) return;
            // an alternate take: show its own words, and keep the bubble up for the whole clip
            if (AudioVoiceLines.Normalize(entry.text) != AudioVoiceLines.Normalize(text))
            {
                npc.Say(entry.text, Mathf.Max(npc.SpeechRemaining, entry.clip.length + 0.6f));
                lastSpeech = npc.speechText.text ?? "";
            }
            voiceAnchor.position = HeadPosition();
            voice.Stop();
            voice.clip = entry.clip;
            voice.volume = lib.voiceVolume;
            voice.pitch = 1f + UnityEngine.Random.Range(-VoicePitchJitter, VoicePitchJitter);
            voice.Play();
            lastVoice = entry;
            LastVoiceKey = entry.key;
            if (!SaveSystem.Data.subtitles) npc.speechBubble.SetActive(false);
            var started = VoiceStarted;
            if (started != null) started(voice, entry.clip);
        }

        Vector3 HeadPosition()
        {
            if (Flow != null && Flow.ragdoll != null && Flow.ragdoll.animator != null && Flow.ragdoll.animator.isHuman)
            {
                var head = Flow.ragdoll.animator.GetBoneTransform(HumanBodyBones.Head);
                if (head != null) return head.position;
            }
            if (npc != null)
            {
                if (npc.speechBubble != null) return npc.speechBubble.transform.position + Vector3.down * 0.3f;
                return npc.transform.position + Vector3.up * 1.4f;
            }
            var cam = Camera.main;
            return cam != null ? cam.transform.position + cam.transform.forward : Vector3.zero;
        }
    }
}
