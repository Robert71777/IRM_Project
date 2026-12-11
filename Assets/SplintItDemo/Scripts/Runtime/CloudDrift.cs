using UnityEngine;

namespace SplintIt
{
    /// <summary>Very slow drift of distant clouds around the world origin, plus a gentle bob. Far enough away
    /// (95-170 m) that the motion reads as weather, never as the player moving (no vection).
    /// The object must not be static-batched (the builder clears the flag on clouds).</summary>
    public class CloudDrift : MonoBehaviour
    {
        [Tooltip("Orbit speed around the world Y axis (degrees per second).")]
        public float degreesPerSecond = 0.25f;
        public float bobAmplitude = 0.6f;
        public float bobPeriod = 40f;
        public Vector3 pivot = Vector3.zero;

        Vector3 startPos;
        Quaternion startRot;
        float phase;

        void Awake()
        {
            startPos = transform.position;
            startRot = transform.rotation;
            phase = Mathf.Repeat(startPos.x * 0.013f + startPos.z * 0.007f, 1f) * Mathf.PI * 2f;
        }

        void Update()
        {
            float t = Time.time;
            Quaternion orbit = Quaternion.AngleAxis(t * degreesPerSecond, Vector3.up);
            Vector3 p = pivot + orbit * (startPos - pivot);
            p.y = startPos.y + Mathf.Sin(t * Mathf.PI * 2f / Mathf.Max(1f, bobPeriod) + phase) * bobAmplitude;
            transform.SetPositionAndRotation(p, orbit * startRot);
        }
    }
}
