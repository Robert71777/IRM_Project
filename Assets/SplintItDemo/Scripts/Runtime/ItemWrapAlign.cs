using UnityEngine;

namespace SplintIt
{
    public class ItemWrapAlign : MonoBehaviour
    {
        SplintItem item;

        void Awake()
        {
            item = GetComponentInParent<SplintItem>(true);
        }

        void OnEnable()
        {
            Align();
        }

        void LateUpdate()
        {
            Align();
        }

        void Align()
        {
            if (item == null || item.CurrentZone == null) return;
            var zone = item.CurrentZone.transform;
            transform.SetPositionAndRotation(zone.position, zone.rotation);
        }
    }
}
