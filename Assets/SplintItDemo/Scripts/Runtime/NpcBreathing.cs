using UnityEngine;

namespace SplintIt
{
    /// <summary>Procedural breathing + pain flinch layered on top of the humanoid Animator (runs in LateUpdate,
    /// after animation and IK). Breathing pitches the chest a little; it is faster and deeper while the friend is
    /// hurt and calms down as the splint goes on. A quiet pained-breath loop plays as a 3D source at the chest and
    /// the visible breathing follows that audio's phase, so sound and motion stay in sync.
    ///
    /// The injured (IK) arm's upper-arm world rotation is restored after the chest moves, so the forearm the
    /// player is splinting stays put (it only shifts by a few millimetres with the chest pivot).
    /// Does nothing while the body is a live ragdoll (Animator disabled: physics owns the bones).</summary>
    [DefaultExecutionOrder(150)]
    public class NpcBreathing : MonoBehaviour
    {
        public Animator animator;
        public NpcReaction reaction;

        [Header("Breathing")]
        [Tooltip("Breaths per second for Hurt / Steadier / Relieved.")]
        public Vector3 breathRate = new Vector3(0.42f, 0.3f, 0.22f);
        [Tooltip("Chest pitch amplitude (degrees) for Hurt / Steadier / Relieved.")]
        public Vector3 chestDegrees = new Vector3(1.1f, 0.8f, 0.6f);
        [Tooltip("Arm whose world rotation is held still while the chest breathes (the splinted arm).")]
        public HumanBodyBones stabilisedArm = HumanBodyBones.RightUpperArm;

        [Header("Flinch")]
        public float flinchSpineDegrees = 3f;
        public float flinchNeckDegrees = 9f;
        public float flinchTurnDegrees = 6f;

        [Header("Audio")]
        public bool playBreathAudio = true;
        public float minDistance = 0.35f;
        public float maxDistance = 6f;

        Transform spine, chest, neck, head, arm, root;
        AudioSource breath;
        AudioLibrary lib;
        float phase, rateSmoothed, depthSmoothed, volume;
        bool ready;

        void Awake()
        {
            if (animator == null) animator = GetComponent<Animator>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (reaction == null) reaction = GetComponentInParent<NpcReaction>();
            if (animator == null || !animator.isHuman) return;
            root = animator.transform;
            spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
            if (chest == null) chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (chest == null) chest = spine;
            neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            arm = animator.GetBoneTransform(stabilisedArm);
            ready = chest != null;
            rateSmoothed = breathRate.x;
            depthSmoothed = chestDegrees.x;
            phase = Random.value;
        }

        void Start()
        {
            if (!ready || !playBreathAudio) return;
            lib = AudioLibrary.Get();
            if (lib == null || lib.breath == null) return;
            var go = new GameObject("BreathAudio");
            go.transform.SetParent(chest, false);
            breath = go.AddComponent<AudioSource>();
            breath.clip = lib.breath;
            breath.loop = true;
            breath.playOnAwake = false;
            breath.spatialBlend = 1f;
            breath.rolloffMode = AudioRolloffMode.Logarithmic;
            breath.minDistance = minDistance;
            breath.maxDistance = maxDistance;
            breath.dopplerLevel = 0f;
            breath.priority = 120;
            breath.volume = 0f;
            breath.timeSamples = Mathf.FloorToInt(Random.value * Mathf.Max(1, lib.breath.samples - 1));
            breath.Play();
        }

        void LateUpdate()
        {
            if (!ready) return;
            float dt = Time.deltaTime;
            int m = reaction != null ? (int)reaction.CurrentMood : 0;
            float rate = m == 0 ? breathRate.x : (m == 1 ? breathRate.y : breathRate.z);
            float depth = m == 0 ? chestDegrees.x : (m == 1 ? chestDegrees.y : chestDegrees.z);
            rateSmoothed = Mathf.MoveTowards(rateSmoothed, rate, dt * 0.05f);
            depthSmoothed = Mathf.MoveTowards(depthSmoothed, depth, dt * 0.2f);

            UpdateAudio(dt, m);

            // phase: follow the audio loop when it plays (sound and chest stay in sync), else free-run
            if (breath != null && breath.isPlaying && breath.clip != null)
                phase = Mathf.Repeat(breath.timeSamples / (float)breath.clip.samples * AudioLibrary.BreathCycles, 1f);
            else
                phase = Mathf.Repeat(phase + dt * rateSmoothed, 1f);

            if (animator == null || !animator.isActiveAndEnabled) return;   // ragdoll: physics owns the bones

            // inhale 40% (eased), exhale 60%
            float b = phase < 0.4f ? Ease(phase / 0.4f) : 1f - Ease((phase - 0.4f) / 0.6f);
            float flinch = reaction != null ? reaction.FlinchAmount : 0f;

            Quaternion armRot = arm != null ? arm.rotation : Quaternion.identity;
            Vector3 right = root.right, up = root.up;

            // inhale lifts/opens the chest (lean back), flinch pulls the torso back
            chest.rotation = Quaternion.AngleAxis(-b * depthSmoothed, right) * chest.rotation;
            if (flinch > 0f && spine != null && spine != chest)
                spine.rotation = Quaternion.AngleAxis(-flinch * flinchSpineDegrees, right) * spine.rotation;

            if (arm != null) arm.rotation = armRot;   // keep the splinted arm where the zones are

            if (flinch > 0f)
            {
                Transform n = neck != null ? neck : head;
                if (n != null)
                    n.rotation = Quaternion.AngleAxis(-flinch * flinchNeckDegrees, right) * Quaternion.AngleAxis(flinch * flinchTurnDegrees, up) * n.rotation;
            }
            else if (head != null)
            {
                // tiny counter-nod so the gaze holds while the chest moves
                head.rotation = Quaternion.AngleAxis(b * depthSmoothed * 0.5f, right) * head.rotation;
            }
        }

        void UpdateAudio(float dt, int mood)
        {
            if (breath == null || lib == null) return;
            float baseRate = AudioLibrary.BreathCycles / Mathf.Max(0.1f, breath.clip.length);
            breath.pitch = Mathf.Clamp(rateSmoothed / Mathf.Max(0.01f, baseRate), 0.5f, 1.5f);
            float moodVol = mood == 0 ? 1f : (mood == 1 ? 0.55f : 0.3f);
            bool talking = AudioDirector.Instance != null && AudioDirector.Instance.VoiceActive;
            float target = lib.breathVolume * moodVol * (talking ? 0.2f : 1f);
            volume = Mathf.MoveTowards(volume, target, dt * 0.6f);
            breath.volume = volume;
        }

        static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        void OnDisable()
        {
            if (breath != null) breath.volume = 0f;
            volume = 0f;
        }
    }
}
