using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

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

        AudioLibrary lib;
        AudioSource ambient, music, heart, voice;
        Transform voiceAnchor;
        NpcReaction npc;
        RoundTimer timer;
        SplintBuildController build;
        readonly Dictionary<SplintItem, ItemState> itemStates = new Dictionary<SplintItem, ItemState>();
        readonly List<SplintItem> hookedItems = new List<SplintItem>();
        readonly List<XRBaseInteractable> hookedLimbs = new List<XRBaseInteractable>();
        UnityEngine.UI.Button hookedHint;
        SplintBuildController hookedBuild;
        float nextBind, nextScenarioCheck, duck = 1f, painCooldownUntil, briefingAt = -1f;
        string lastSpeech = "";
        bool speechWasActive;
        int painIndex;
        bool hasPrevState;
        FlowState prevState;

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
            lib = AudioLibrary.Get();
            ambient = MakeSource("Ambient", true);
            music = MakeSource("Music", true);
            heart = MakeSource("Heartbeat", true);
            voiceAnchor = new GameObject("VoiceAnchor").transform;
            voiceAnchor.SetParent(transform, false);
            voice = voiceAnchor.gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 0.8f;
            voice.rolloffMode = AudioRolloffMode.Linear;
            voice.minDistance = 1.2f;
            voice.maxDistance = 14f;
            voice.dopplerLevel = 0f;
            voice.priority = 32;
            if (lib != null)
            {
                music.clip = lib.menuMusic;
                heart.clip = lib.heartbeat;
            }
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            Flow = null;
            nextBind = 0f;
            nextScenarioCheck = 0f;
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
            if (Flow == null && Time.unscaledTime >= nextBind)
            {
                nextBind = Time.unscaledTime + 1f;
                Bind(FindAnyObjectByType<DemoFlow>());
            }
            if (Time.unscaledTime >= nextScenarioCheck)
            {
                nextScenarioCheck = Time.unscaledTime + 2f;
                UpdateScenario();
            }

            State = Flow != null ? Flow.State : FlowState.Playing;
            TrackRoundLifecycle();
            UpdateMix();
            UpdateItems();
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
            build = flow.build;
            lastSpeech = "";
            speechWasActive = false;
            if (hookedBuild != null) hookedBuild.Toast -= OnToast;
            hookedBuild = build;
            if (build != null) build.Toast += OnToast;
            if (hookedHint != null) hookedHint.onClick.RemoveListener(OnHintPressed);
            hookedHint = flow.hintButton;
            if (hookedHint != null) hookedHint.onClick.AddListener(OnHintPressed);
            HookItems();
            HookLimbs(flow);
            UpdateScenario();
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
            foreach (var it in FindObjectsByType<SplintItem>(FindObjectsSortMode.None))
            {
                it.PickedUp += OnItemPickedUp;
                it.Released += OnItemReleased;
                hookedItems.Add(it);
                itemStates[it] = it.State;
            }
        }

        void HookLimbs(DemoFlow flow)
        {
            foreach (var l in hookedLimbs) if (l != null) l.hoverEntered.RemoveListener(OnLimbHover);
            hookedLimbs.Clear();
            Transform root = flow.ragdoll != null ? flow.ragdoll.transform : (npc != null ? npc.transform : null);
            if (root == null) return;
            foreach (var p in root.GetComponentsInChildren<Pokeable>(true))
            {
                var inter = p.GetComponent<XRBaseInteractable>();
                if (inter == null || inter is XRGrabInteractable) continue;
                inter.hoverEntered.AddListener(OnLimbHover);
                hookedLimbs.Add(inter);
            }
        }

        void UpdateScenario()
        {
            string id = DetectScenario();
            if (id == ScenarioId && ambient.clip != null) return;
            bool changed = id != ScenarioId;
            ScenarioId = id;
            if (changed && Flow != null) { HookItems(); HookLimbs(Flow); }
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

            float ambBase = lib != null ? lib.ambientVolume : 0.45f;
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
            foreach (var it in hookedItems)
            {
                if (it == null) continue;
                var s = it.State;
                if (!itemStates.TryGetValue(it, out var prev) || prev == s) { itemStates[it] = s; continue; }
                itemStates[it] = s;
                if (State != FlowState.Playing) continue;
                Vector3 p = it.transform.position;
                if (s == ItemState.PartiallyWrapped) Feedback.PlayAt(Sfx.StrapTighten, p);
                else if (s == ItemState.Secured) Feedback.PlayAt(Sfx.Buckle, p);
                else if (s == ItemState.Positioned && it.role == ItemRole.Padding) Feedback.PlayAt(Sfx.Cloth, p);
            }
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
            if (positive || State != FlowState.Playing) return;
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

        void SayPain()
        {
            if (npc == null || Time.unscaledTime < painCooldownUntil) return;
            painCooldownUntil = Time.unscaledTime + 4f;
            painIndex = (painIndex + 1) % AudioVoiceLines.Pain.Length;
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
            var entry = lib != null ? lib.FindVoice(text) : null;
            if (entry == null || entry.clip == null) return;
            voiceAnchor.position = HeadPosition();
            voice.Stop();
            voice.clip = entry.clip;
            voice.volume = lib.voiceVolume;
            voice.Play();
            LastVoiceKey = entry.key;
            if (!SaveSystem.Data.subtitles) npc.speechBubble.SetActive(false);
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
