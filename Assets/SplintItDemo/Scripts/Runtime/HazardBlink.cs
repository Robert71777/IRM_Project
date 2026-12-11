using UnityEngine;

namespace SplintIt
{
    /// <summary>Hazard-light blink (default 1.5 Hz) on an emissive renderer: the emission switches between a
    /// bright "on" and a dim "off" level with a short ramp, like an incandescent bulb. Uses one material
    /// instance (SRP-Batcher friendly). Purely atmospheric, carries no gameplay meaning.</summary>
    public class HazardBlink : MonoBehaviour
    {
        public float frequency = 1.5f;
        [Range(0f, 1f)] public float duty = 0.5f;
        public float onBoost = 3.2f;
        public float offLevel = 0.15f;
        public float ramp = 0.06f;
        [Tooltip("Optional light that blinks with the lamp (e.g. a small amber point light).")]
        public Light lamp;

        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        Renderer rend;
        Material inst;
        Color baseEmission;
        float lampIntensity;

        void Awake()
        {
            rend = GetComponent<Renderer>();
            if (rend != null && rend.sharedMaterial != null && rend.sharedMaterial.HasProperty(EmissionId))
            {
                inst = new Material(rend.sharedMaterial) { name = rend.sharedMaterial.name + " (Blink)" };
                inst.EnableKeyword("_EMISSION");
                baseEmission = inst.GetColor(EmissionId);
                if (baseEmission.maxColorComponent < 0.01f) baseEmission = inst.HasProperty("_BaseColor") ? inst.GetColor("_BaseColor") * 0.5f : Color.white * 0.5f;
                rend.sharedMaterial = inst;
            }
            if (lamp != null) lampIntensity = lamp.intensity;
        }

        void OnDestroy()
        {
            if (inst != null) Destroy(inst);
        }

        void Update()
        {
            float phase = Mathf.Repeat(Time.time * frequency, 1f);
            float r = Mathf.Max(0.001f, ramp * frequency);
            float on;
            if (phase < duty) on = Mathf.Clamp01(phase / r);
            else on = 1f - Mathf.Clamp01((phase - duty) / r);
            float level = Mathf.Lerp(offLevel, onBoost, on);
            if (inst != null) inst.SetColor(EmissionId, baseEmission * level);
            if (lamp != null) lamp.intensity = lampIntensity * on;
        }
    }
}
