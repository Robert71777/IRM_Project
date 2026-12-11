using UnityEngine;

namespace SplintIt
{
    /// <summary>Fallback strap band (used when the zone has no ForearmFrame): keeps the rigid "WrappedBand" child on
    /// the strap zone. Runs after the zones (150) and the arm-following items (190) have moved this frame.</summary>
    [DefaultExecutionOrder(195)]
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
