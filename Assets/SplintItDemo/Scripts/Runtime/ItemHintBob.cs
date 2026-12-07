using UnityEngine;

namespace SplintIt
{
    public class ItemHintBob : MonoBehaviour
    {
        public float height = 0.30f;
        public float amplitude = 0.025f;
        public float speed = 3.2f;
        public float spinDegreesPerSecond = 90f;

        Transform anchor;

        void Awake()
        {
            anchor = transform.parent;
        }

        void LateUpdate()
        {
            if (anchor == null) return;
            float t = Time.unscaledTime;
            transform.SetPositionAndRotation(
                anchor.position + Vector3.up * (height + Mathf.Sin(t * speed) * amplitude),
                Quaternion.Euler(0f, t * spinDegreesPerSecond, 0f));
        }
    }
}
