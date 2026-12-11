using UnityEngine;

namespace SplintIt
{
    /// <summary>Places the four arm placement zones on the injured forearm and keeps them there.
    /// Align() (called by RagdollController once the humanoid arm reached its splinting pose) computes the zone poses
    /// from the forearm bones; afterwards every LateUpdate re-applies those poses relative to the ForearmFrame, so
    /// the zones (and therefore the items snapped to them) track the arm when it moves.
    /// Arms without a humanoid Animator (gray primitive NPC) bind the authored zone poses at Start.</summary>
    [DefaultExecutionOrder(150)]
    public class ArmZoneAligner : MonoBehaviour
    {
        public Animator animator;
        public ForearmFrame frame;
        public PlacementZone support, padding, strapUpper, strapLower;
        public Transform injuryBand;
        public float supportUp = 0.065f, paddingUp = 0.115f, strapUp = 0.045f, strapAlong = 0.09f;
        [Tooltip("Re-apply the zone poses relative to the forearm every frame so they follow the arm.")]
        public bool followArm = true;

        readonly Vector3[] boundPos = new Vector3[4];
        readonly Quaternion[] boundRot = new Quaternion[4];
        bool bound;

        public bool IsBound => bound;

        void Start()
        {
            if (frame == null) frame = GetComponent<ForearmFrame>();
            if (!bound && !HasHumanoid() && frame != null) Bind();
        }

        bool HasHumanoid()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            return animator != null && animator.isHuman;
        }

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

            if (frame == null) frame = GetComponent<ForearmFrame>();
            if (frame != null)
            {
                frame.Refresh();          // ragdoll colliders exist by now: re-read the forearm radius
                frame.CaptureUp();        // roll the frame like the zones: world up in this pose
                Bind();
            }
        }

        /// <summary>Stores the current zone poses relative to the forearm frame.</summary>
        public void Bind()
        {
            if (frame == null || !frame.TryGetFrame(out var o, out var r, out _)) return;
            Quaternion inv = Quaternion.Inverse(r);
            for (int i = 0; i < 4; i++)
            {
                var z = Zone(i);
                if (z == null) continue;
                boundPos[i] = inv * (z.transform.position - o);
                boundRot[i] = inv * z.transform.rotation;
            }
            bound = true;
        }

        void LateUpdate()
        {
            if (!followArm || !bound || frame == null) return;
            if (!frame.TryGetFrame(out var o, out var r, out _)) return;
            for (int i = 0; i < 4; i++)
            {
                var z = Zone(i);
                if (z == null) continue;
                z.transform.SetPositionAndRotation(o + r * boundPos[i], r * boundRot[i]);
            }
        }

        PlacementZone Zone(int i)
        {
            switch (i)
            {
                case 0: return support;
                case 1: return padding;
                case 2: return strapUpper;
                default: return strapLower;
            }
        }

        static void Place(PlacementZone zone, Vector3 position, Quaternion rotation)
        {
            if (zone == null) return;
            zone.transform.SetPositionAndRotation(position, rotation);
        }
    }
}
