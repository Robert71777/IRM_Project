using UnityEngine;

namespace SplintIt
{
    /// <summary>
    /// Drives the sculpted hiker's blendshapes ("Pain", "Relief", "Blink", "BreathIn") from the
    /// NPC's mood, flinches and a breathing cycle. Missing shapes are skipped, so it is harmless on
    /// models without them. Allocation-free per frame.
    /// If the mesh has mouth keys ("Viseme_A".."Viseme_H" / "JawOpen") an <see cref="NpcLipSync"/> is added
    /// automatically; while it talks, the "Pain" press eases off so the visemes can shape the mouth.
    /// </summary>
    [DisallowMultipleComponent]
    public class NpcFaceExpression : MonoBehaviour
    {
        public SkinnedMeshRenderer face;
        public NpcReaction reaction;

        [Header("Mood targets (0-100)")]
        public float painWhenHurt = 85f;
        public float painWhenSteadier = 40f;
        public float reliefWhenSteadier = 15f;
        public float reliefWhenRelieved = 100f;
        [Tooltip("Extra pain added at full flinch.")]
        public float flinchPain = 60f;
        [Tooltip("Blend speed towards the mood target (per second).")]
        public float moodLerp = 2.5f;

        [Header("Blink")]
        public Vector2 blinkInterval = new Vector2(2.2f, 5.5f);
        public float blinkDuration = 0.14f;

        [Header("Breathing")]
        public float breathRateHurt = 0.42f;
        public float breathRateCalm = 0.22f;
        public float breathWeight = 70f;

        [Header("Talking")]
        [Tooltip("Share of the Pain key released while the lip sync is talking (Pain presses the lips together).")]
        [Range(0f, 1f)] public float painEaseWhileTalking = 0.45f;
        public NpcLipSync lipSync;

        int iPain = -1, iRelief = -1, iBlink = -1, iBreath = -1;
        float pain, relief, nextBlink, blinkT = -1f, breathPhase;

        void Awake()
        {
            if (face == null) face = GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (reaction == null) reaction = GetComponentInParent<NpcReaction>();
            var mesh = face != null ? face.sharedMesh : null;
            if (mesh == null) { enabled = false; return; }
            if (lipSync == null) lipSync = GetComponent<NpcLipSync>();
            if (lipSync == null && NpcLipSync.HasMouthShapes(mesh))
            {
                lipSync = gameObject.AddComponent<NpcLipSync>();
                lipSync.reaction = reaction;
                if (lipSync.face != face) { lipSync.face = face; lipSync.Bind(); }
            }
            iPain = mesh.GetBlendShapeIndex("Pain");
            iRelief = mesh.GetBlendShapeIndex("Relief");
            iBlink = mesh.GetBlendShapeIndex("Blink");
            iBreath = mesh.GetBlendShapeIndex("BreathIn");
            if (iPain < 0 && iRelief < 0 && iBlink < 0 && iBreath < 0) { enabled = false; return; }
            pain = painWhenHurt;
            ScheduleBlink();
        }

        void ScheduleBlink() { nextBlink = Time.time + Random.Range(blinkInterval.x, blinkInterval.y); }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            var mood = reaction != null ? reaction.CurrentMood : NpcReaction.Mood.Hurt;

            float painTarget = mood == NpcReaction.Mood.Hurt ? painWhenHurt
                             : mood == NpcReaction.Mood.Steadier ? painWhenSteadier : 0f;
            float reliefTarget = mood == NpcReaction.Mood.Relieved ? reliefWhenRelieved
                               : mood == NpcReaction.Mood.Steadier ? reliefWhenSteadier : 0f;
            float k = 1f - Mathf.Exp(-moodLerp * dt);
            pain = Mathf.Lerp(pain, painTarget, k);
            relief = Mathf.Lerp(relief, reliefTarget, k);
            float flinch = reaction != null ? reaction.FlinchAmount : 0f;

            float talk = lipSync != null && lipSync.isActiveAndEnabled ? lipSync.TalkingWeight : 0f;
            float painNow = pain * (1f - talk * painEaseWhileTalking) + flinch * flinchPain;
            if (iPain >= 0) face.SetBlendShapeWeight(iPain, Mathf.Clamp(painNow, 0f, 100f));
            if (iRelief >= 0) face.SetBlendShapeWeight(iRelief, Mathf.Clamp(relief * (1f - flinch), 0f, 100f));

            // Blink: quick close/open; a flinch forces a squeeze.
            if (iBlink >= 0)
            {
                if (blinkT < 0f && (Time.time >= nextBlink || flinch > 0.8f)) blinkT = 0f;
                float b = 0f;
                if (blinkT >= 0f)
                {
                    blinkT += dt;
                    float u = blinkT / Mathf.Max(0.01f, blinkDuration);
                    b = u < 0.5f ? u * 2f : Mathf.Max(0f, 2f - u * 2f);
                    if (u >= 1f) { blinkT = -1f; ScheduleBlink(); }
                }
                face.SetBlendShapeWeight(iBlink, b * 100f);
            }

            if (iBreath >= 0)
            {
                float rate = mood == NpcReaction.Mood.Hurt ? breathRateHurt : breathRateCalm;
                breathPhase += dt * rate * Mathf.PI * 2f;
                if (breathPhase > Mathf.PI * 2f) breathPhase -= Mathf.PI * 2f;
                face.SetBlendShapeWeight(iBreath, (0.5f + 0.5f * Mathf.Sin(breathPhase)) * breathWeight);
            }
        }
    }
}
