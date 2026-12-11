using UnityEngine;

namespace SplintIt
{
    /// <summary>Calm ambient motion for main-menu set dressing (floating island, logo, islets, clouds): a slow
    /// vertical bob, a gentle yaw sway or a constant spin, and an optional orbit around a pivot. Purely cosmetic,
    /// local-space, unscaled time, no allocations. Slow and small on purpose (no vection in VR).</summary>
    public class MenuAmbientMotion : MonoBehaviour
    {
        [Header("Bob")]
        public float bobAmplitude = 0.04f;
        public float bobPeriod = 7f;

        [Header("Rotation")]
        [Tooltip("Yaw sway amplitude in degrees (0 = none).")]
        public float swayDegrees = 0f;
        public float swayPeriod = 24f;
        [Tooltip("Constant spin in degrees per second (0 = none).")]
        public float spinDegreesPerSecond = 0f;
        [Tooltip("Small roll wobble in degrees (0 = none).")]
        public float rollDegrees = 0f;

        [Header("Orbit")]
        [Tooltip("Degrees per second around the parent's Y axis through orbitCenter (0 = none).")]
        public float orbitDegreesPerSecond = 0f;
        public Vector3 orbitCenter = Vector3.zero;

        [Tooltip("Phase offset in seconds so several objects do not move in sync.")]
        public float phase = 0f;

        Vector3 basePos;
        Quaternion baseRot;

        void Awake()
        {
            basePos = transform.localPosition;
            baseRot = transform.localRotation;
        }

        void Update()
        {
            float t = Time.unscaledTime + phase;
            Vector3 p = basePos;
            if (orbitDegreesPerSecond != 0f)
            {
                Vector3 off = basePos - orbitCenter;
                p = orbitCenter + Quaternion.Euler(0f, t * orbitDegreesPerSecond, 0f) * off;
            }
            if (bobAmplitude != 0f && bobPeriod > 0f) p.y += Mathf.Sin(t * 2f * Mathf.PI / bobPeriod) * bobAmplitude;
            float yaw = spinDegreesPerSecond * t;
            if (swayDegrees != 0f && swayPeriod > 0f) yaw += Mathf.Sin(t * 2f * Mathf.PI / swayPeriod) * swayDegrees;
            float roll = rollDegrees != 0f && bobPeriod > 0f ? Mathf.Sin(t * 2f * Mathf.PI / (bobPeriod * 1.7f)) * rollDegrees : 0f;
            transform.localPosition = p;
            transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * baseRot * Quaternion.Euler(0f, 0f, roll);
        }
    }
}
