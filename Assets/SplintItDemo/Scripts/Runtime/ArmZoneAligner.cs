using UnityEngine;

namespace SplintIt
{
    public class ArmZoneAligner : MonoBehaviour
    {
        public Animator animator;
        public PlacementZone support, padding, strapUpper, strapLower;
        public Transform injuryBand;
        public float supportUp = 0.065f, paddingUp = 0.115f, strapUp = 0.045f, strapAlong = 0.09f;

        public void Align()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) return;

            Transform elbow = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform wrist = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (elbow == null || wrist == null) return;

            Vector3 e = elbow.position;
            Vector3 w = wrist.position;
            Vector3 axis = w - e;
            if (axis.sqrMagnitude < 1e-6f) return;

            Vector3 forward = axis.normalized;
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, forward);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(transform.forward, forward);
            if (up.sqrMagnitude < 1e-6f) return;
            up.Normalize();

            Vector3 centre = (e + w) * 0.5f;
            Quaternion rot = Quaternion.LookRotation(forward, up);

            Place(support, centre + up * supportUp, rot);
            Place(padding, centre + up * paddingUp, rot);
            Place(strapUpper, centre + up * strapUp - forward * strapAlong, rot);
            Place(strapLower, centre + up * strapUp + forward * strapAlong, rot);

            if (injuryBand != null) injuryBand.SetPositionAndRotation(centre, rot * Quaternion.Euler(90f, 0f, 0f));
        }

        static void Place(PlacementZone zone, Vector3 position, Quaternion rotation)
        {
            if (zone == null) return;
            zone.transform.SetPositionAndRotation(position, rotation);
        }
    }
}
