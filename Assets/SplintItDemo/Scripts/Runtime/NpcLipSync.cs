using UnityEngine;

namespace SplintIt
{
    /// <summary>
    /// Lip sync for the hiker's voice lines. When a voice clip plays (AudioDirector raises
    /// <see cref="AudioDirector.VoiceStarted"/>; its voice source is also followed directly), the clip's mouth cues
    /// from <see cref="VoiceLipSyncData"/> (Rhubarb shapes A..H, X = rest) drive the "Viseme_A".."Viseme_H"
    /// blendshapes with co-articulation: neighbouring cues cross-fade over <see cref="blendTime"/>, the mouth leads
    /// the sound by <see cref="anticipation"/>, and a final critically-damped smoothing removes frame jitter.
    /// "JawOpen" follows the cues' implied jaw plus the real-time loudness of the source (GetOutputData on a
    /// preallocated buffer, auto-normalised so distance/volume do not matter); with no cues for a clip the
    /// loudness alone animates the mouth. While talking, small nods / brow raises land on stressed syllables.
    ///
    /// Runs after NpcFaceExpression and NpcBreathing (execution order 160) and only writes mouth keys, the
    /// optional brow key and a small head rotation. NpcFaceExpression reads <see cref="TalkingWeight"/> to ease
    /// its "Pain" mouth press while talking. A mesh without any viseme or JawOpen key makes this a no-op.
    /// Allocation-free per frame.
    /// </summary>
    [DefaultExecutionOrder(160)]
    [DisallowMultipleComponent]
    public class NpcLipSync : MonoBehaviour
    {
        public static readonly string[] VisemeNames =
        {
            null, "Viseme_A", "Viseme_B", "Viseme_C", "Viseme_D", "Viseme_E", "Viseme_F", "Viseme_G", "Viseme_H"
        };
        public const string JawName = "JawOpen";
        static readonly string[] BrowNames = { "BrowsUp", "BrowUp", "BrowRaise", "Brows_Up", "BrowInnerUp" };

        public SkinnedMeshRenderer face;
        public NpcReaction reaction;
        [Tooltip("Fixed voice source. Empty = the source from AudioDirector.VoiceStarted / AudioDirector.Voice.")]
        public AudioSource source;
        [Tooltip("Mouth cues. Empty = the AudioLibrary's lipSync data.")]
        public VoiceLipSyncData data;

        /// <summary>Playback state of the voice: false = silent. Otherwise the clip, the playback position in clip
        /// seconds and the live loudness (0..1).</summary>
        public delegate bool PlaybackProbe(out AudioClip clip, out float time, out float level);
        /// <summary>Replaces the AudioSource as the playback clock (tests / cutscenes with simulated time, so no
        /// audio device and no real-time waiting is needed). Null = follow the AudioSource.</summary>
        public PlaybackProbe playbackOverride;
        /// <summary>When &gt; 0 the frame time used by LateUpdate (deterministic tests); 0 = Time.deltaTime.</summary>
        public float deltaTimeOverride;

        [Header("Visemes")]
        [Range(0f, 1f)] public float intensity = 0.9f;
        [Tooltip("Cross-fade between neighbouring mouth shapes (seconds).")]
        public float blendTime = 0.075f;
        [Tooltip("The mouth leads the audio by this much (seconds).")]
        public float anticipation = 0.035f;
        [Tooltip("Time constant of the final smoothing (seconds).")]
        public float smoothing = 0.028f;
        [Tooltip("Per-shape gain, indexed X,A,B,C,D,E,F,G,H.")]
        public float[] shapeGain = { 0f, 1f, 0.85f, 0.9f, 0.95f, 0.9f, 0.95f, 0.9f, 0.85f };
        [Tooltip("How much the live loudness scales the open shapes (0 = cues only).")]
        [Range(0f, 1f)] public float loudnessAccent = 0.35f;

        [Header("Jaw (0-100)")]
        [Tooltip("JawOpen range when the mesh also has visemes (they already open the mouth).")]
        public float jawWithVisemes = 30f;
        [Tooltip("JawOpen range when it is the only mouth key.")]
        public float jawOnly = 75f;
        [Tooltip("Share of the live loudness in the jaw when cues exist (the rest follows the cues).")]
        [Range(0f, 1f)] public float amplitudeJawBlend = 0.35f;

        [Header("Talking head")]
        public bool headMotion = true;
        public float nodDegrees = 2.2f;
        public float swayDegrees = 0.9f;
        public float browWeight = 40f;

        /// <summary>0..1, rises while a voice line plays and settles after it.</summary>
        public float TalkingWeight { get; private set; }
        /// <summary>Normalised live loudness of the voice (0..1).</summary>
        public float Level { get; private set; }
        public bool HasVisemes { get; private set; }
        public bool HasJaw => jawIdx >= 0;
        /// <summary>The cue track currently followed (null when idle or the clip has no cues).</summary>
        public VoiceLipSyncData.Track CurrentTrack => track;

        readonly int[] visemeIdx = new int[LipSyncMath.ShapeCount];
        readonly float[] target = new float[LipSyncMath.ShapeCount];
        readonly float[] current = new float[LipSyncMath.ShapeCount];
        readonly float[] samples = new float[256];
        int jawIdx = -1, browIdx = -1;
        float jaw, peak = 0.05f, nodT = 10f, nodAmp, lastNod = -10f, swayPhase;
        int prevDominant;
        bool idle = true, ready;
        AudioSource heard;
        AudioClip trackClip;
        VoiceLipSyncData.Track track;
        Animator anim;
        Transform head;

        /// <summary>True if the mesh has any viseme or JawOpen blendshape.</summary>
        public static bool HasMouthShapes(Mesh mesh)
        {
            if (mesh == null || mesh.blendShapeCount == 0) return false;
            if (mesh.GetBlendShapeIndex(JawName) >= 0) return true;
            for (int i = 1; i < VisemeNames.Length; i++)
                if (mesh.GetBlendShapeIndex(VisemeNames[i]) >= 0) return true;
            return false;
        }

        void Awake()
        {
            if (face == null)
            {
                foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (HasMouthShapes(smr.sharedMesh)) { face = smr; break; }
                if (face == null) face = GetComponentInChildren<SkinnedMeshRenderer>(true);
            }
            if (reaction == null) reaction = GetComponentInParent<NpcReaction>();
            Bind();
        }

        /// <summary>(Re)reads the blendshape indices from <see cref="face"/>; disables the component when the mesh
        /// has no mouth keys.</summary>
        public void Bind()
        {
            var mesh = face != null ? face.sharedMesh : null;
            HasVisemes = false;
            jawIdx = browIdx = -1;
            for (int i = 0; i < visemeIdx.Length; i++) visemeIdx[i] = -1;
            if (mesh != null)
            {
                for (int i = 1; i < VisemeNames.Length; i++)
                {
                    visemeIdx[i] = mesh.GetBlendShapeIndex(VisemeNames[i]);
                    if (visemeIdx[i] >= 0) HasVisemes = true;
                }
                jawIdx = mesh.GetBlendShapeIndex(JawName);
                foreach (var b in BrowNames)
                    if (browIdx < 0) browIdx = mesh.GetBlendShapeIndex(b);
            }
            ready = HasVisemes || jawIdx >= 0;
            if (!ready) { enabled = false; return; }
            if (!enabled) enabled = true;
            anim = GetComponent<Animator>();
            if (anim == null) anim = GetComponentInParent<Animator>();
            head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            swayPhase = Random.value * 10f;
        }

        void OnEnable() { AudioDirector.VoiceStarted += OnVoiceStarted; }
        void OnDisable()
        {
            AudioDirector.VoiceStarted -= OnVoiceStarted;
            if (ready) { for (int i = 0; i < current.Length; i++) current[i] = 0f; jaw = 0f; Write(0f); idle = true; }
            TalkingWeight = 0f;
        }

        void OnVoiceStarted(AudioSource src, AudioClip clip)
        {
            var dir = AudioDirector.Instance;
            if (reaction != null && dir != null && dir.Speaker != null && dir.Speaker != reaction) return;
            heard = src;
            SelectClip(clip);
        }

        VoiceLipSyncData Data
        {
            get
            {
                if (data != null) return data;
                var dir = AudioDirector.Instance;
                if (dir != null && dir.LipSync != null) return dir.LipSync;
                var lib = AudioLibrary.Get();
                return lib != null ? lib.lipSync : null;
            }
        }

        void SelectClip(AudioClip clip)
        {
            if (clip == trackClip) return;
            trackClip = clip;
            var d = Data;
            track = d != null ? d.Find(clip) : null;
            peak = Mathf.Max(peak * 0.5f, 0.02f);
        }

        AudioSource ActiveSource()
        {
            if (source != null) return source;
            if (heard != null) return heard;
            var dir = AudioDirector.Instance;
            if (dir == null) return null;
            if (reaction != null && dir.Speaker != null && dir.Speaker != reaction) return null;
            return dir.Voice;
        }

        void LateUpdate()
        {
            if (!ready) return;
            float dt = deltaTimeOverride > 0f ? deltaTimeOverride : Time.deltaTime;
            float t = 0f, level = 0f;
            bool speaking;
            if (playbackOverride != null)
            {
                speaking = playbackOverride(out var pClip, out t, out level) && pClip != null;
                if (speaking) { SelectClip(pClip); Level = level = Mathf.Clamp01(level); }
                else { Level = 0f; t = 0f; level = 0f; }
            }
            else
            {
            var src = ActiveSource();
            speaking = src != null && src.isPlaying && src.clip != null;
            if (speaking)
            {
                SelectClip(src.clip);
                t = src.timeSamples / (float)Mathf.Max(1, src.clip.frequency);
                level = MeasureLevel(src, dt);
            }
            else Level = 0f;
            }
            Drive(t, speaking, level, dt);
            if (headMotion) MoveHead(dt);
        }

        float MeasureLevel(AudioSource src, float dt)
        {
            src.GetOutputData(samples, 0);
            float acc = 0f;
            for (int i = 0; i < samples.Length; i++) acc += samples[i] * samples[i];
            float rms = Mathf.Sqrt(acc / samples.Length);
            // auto-gain: follow the recent peak so 3D distance / source volume do not change the mouth
            peak = Mathf.Max(rms, peak * Mathf.Exp(-dt / 1.5f), 0.002f);
            Level = Mathf.Clamp01((rms / (peak * 0.75f) - 0.08f) / 0.92f);
            return Level;
        }

        /// <summary>One lip-sync step: <paramref name="clipTime"/> into the current clip (see
        /// <see cref="UseTrack"/>), the live loudness (0..1) and the frame time. Public for tests.</summary>
        public void Drive(float clipTime, bool speaking, float level, float dt)
        {
            if (!ready) return;
            float cueJaw = 0f;
            if (speaking && track != null)
            {
                cueJaw = LipSyncMath.Evaluate(track.cues, track.duration, clipTime + anticipation, blendTime, target);
                float accent = Mathf.Lerp(1f, Mathf.Lerp(0.75f, 1.15f, level), loudnessAccent);
                for (int s = 3; s <= 6; s++) target[s] *= accent;
            }
            else if (speaking)
            {
                // no cues for this clip: loudness alone opens the mouth
                for (int s = 0; s < target.Length; s++) target[s] = 0f;
                target[2] = Mathf.Clamp01(level * 1.6f) * (1f - level) * 0.8f;
                target[3] = level * 0.7f;
                target[4] = level * level * 0.6f;
                cueJaw = level * 0.8f;
            }
            else
            {
                for (int s = 0; s < target.Length; s++) target[s] = 0f;
                target[0] = 1f;
            }

            float k = dt > 0f ? 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, smoothing)) : 1f;
            float sum = 0f;
            for (int s = 0; s < current.Length; s++)
            {
                current[s] += (target[s] - current[s]) * k;
                if (s > 0) sum += current[s];
            }

            float jawTarget = speaking ? (track != null ? Mathf.Lerp(cueJaw, level, amplitudeJawBlend) : cueJaw) : 0f;
            jaw += (jawTarget - jaw) * k;

            float rise = speaking ? 1f - Mathf.Exp(-dt / 0.12f) : 1f - Mathf.Exp(-dt / 0.35f);
            TalkingWeight = Mathf.Clamp01(TalkingWeight + ((speaking ? 1f : 0f) - TalkingWeight) * rise);

            // dominant open shape for stress-synced head motion
            int dom = 0;
            float best = 0.35f;
            for (int s = 1; s < target.Length; s++) if (target[s] > best) { best = target[s]; dom = s; }
            if (speaking && dom != prevDominant && (dom == 3 || dom == 4 || dom == 5) && level > 0.55f && Time.time - lastNod > 0.32f)
            {
                lastNod = Time.time;
                nodT = 0f;
                nodAmp = Random.Range(0.6f, 1f) * (dom == 4 ? 1f : 0.75f);
            }
            prevDominant = dom;

            if (!speaking && idle && sum < 1e-3f && jaw < 1e-3f) return;
            idle = !speaking && sum < 1e-3f && jaw < 1e-3f;
            Write(1f);
        }

        void Write(float scale)
        {
            if (face == null) return;
            for (int s = 1; s < visemeIdx.Length; s++)
            {
                int idx = visemeIdx[s];
                if (idx < 0) continue;
                float g = shapeGain != null && s < shapeGain.Length ? shapeGain[s] : 1f;
                face.SetBlendShapeWeight(idx, Mathf.Clamp(current[s] * g * intensity * 100f * scale, 0f, 100f));
            }
            if (jawIdx >= 0)
                face.SetBlendShapeWeight(jawIdx, Mathf.Clamp(jaw * (HasVisemes ? jawWithVisemes : jawOnly) * scale, 0f, 100f));
        }

        void MoveHead(float dt)
        {
            nodT += dt;
            // alpha-function nod: quick dip (~90 ms) and a soft return
            float u = nodT / 0.09f;
            float nod = nodT < 0.8f ? nodAmp * u * Mathf.Exp(1f - u) : 0f;
            if (browIdx >= 0) face.SetBlendShapeWeight(browIdx, Mathf.Clamp01(nod) * browWeight * TalkingWeight);
            if (head == null || anim == null || !anim.isActiveAndEnabled || TalkingWeight < 0.001f) return;
            swayPhase += dt;
            float w = TalkingWeight;
            Transform root = anim.transform;
            float pitch = nod * nodDegrees * w;
            float tilt = Mathf.Sin(swayPhase * 0.9f) * swayDegrees * w;
            float yaw = Mathf.Sin(swayPhase * 0.55f + 1.3f) * swayDegrees * 0.7f * w;
            head.rotation = Quaternion.AngleAxis(pitch, root.right) * Quaternion.AngleAxis(yaw, root.up)
                          * Quaternion.AngleAxis(tilt, root.forward) * head.rotation;
        }

        /// <summary>Follow a specific cue track (tests / manual playback); null = none.</summary>
        public void UseTrack(VoiceLipSyncData.Track t)
        {
            track = t;
            trackClip = t != null ? t.clip : null;
        }

        /// <summary>Current smoothed weight (0..1) of a mouth shape, before gains.</summary>
        public float ShapeWeight(MouthShape s) { return current[(int)s]; }
        public float JawWeight => jaw;
    }
}
