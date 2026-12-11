using UnityEngine;

namespace SplintIt
{
    /// <summary>Campfire flicker from layered Perlin noise: flame meshes breathe in height/width and lean a little,
    /// the fire light pulses in intensity and range. Put it on a flame mesh or on the fire light (or both).
    /// Objects carrying it must not be static-batched (the builder clears the flag).</summary>
    public class FireFlicker : MonoBehaviour
    {
        [Tooltip("Height/width variation of a flame mesh (fraction of its authored scale).")]
        public float scaleAmount = 0.22f;
        public float leanDegrees = 6f;
        [Tooltip("Intensity variation of a light (fraction).")]
        public float lightAmount = 0.35f;
        public float speed = 7f;

        Light lightComp;
        Vector3 baseScale;
        Quaternion baseRot;
        float baseIntensity, baseRange, seed;

        void Awake()
        {
            lightComp = GetComponent<Light>();
            baseScale = transform.localScale;
            baseRot = transform.localRotation;
            if (lightComp != null) { baseIntensity = lightComp.intensity; baseRange = lightComp.range; }
            seed = (transform.position.x * 13.1f + transform.position.z * 7.7f) % 100f + Random.value * 10f;
        }

        void Update()
        {
            float t = Time.time * speed;
            // two octaves: slow swell + fast crackle
            float n = Mathf.PerlinNoise(seed, t * 0.35f) * 0.65f + Mathf.PerlinNoise(seed + 31.7f, t) * 0.35f;
            float s = (n - 0.5f) * 2f;   // -1..1
            if (lightComp != null)
            {
                lightComp.intensity = baseIntensity * (1f + s * lightAmount);
                lightComp.range = baseRange * (1f + s * lightAmount * 0.25f);
            }
            else
            {
                float h = 1f + s * scaleAmount;
                float w = 1f - s * scaleAmount * 0.35f;
                transform.localScale = new Vector3(baseScale.x * w, baseScale.y * h, baseScale.z * w);
                float lx = (Mathf.PerlinNoise(seed + 5.3f, t * 0.5f) - 0.5f) * 2f * leanDegrees;
                float lz = (Mathf.PerlinNoise(seed + 9.1f, t * 0.5f) - 0.5f) * 2f * leanDegrees;
                transform.localRotation = baseRot * Quaternion.Euler(lx, 0f, lz);
            }
        }
    }
}
