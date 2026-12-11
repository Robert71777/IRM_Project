using UnityEngine;
using UnityEngine.XR.Hands;

namespace SplintIt
{
    /// <summary>XR Hands skeleton driver for the player hand mesh. XR Hands computes the joint local poses as
    /// usual (same joint layout / conventions as XRHandSkeletonDriver); instead of writing them straight to the
    /// transforms they are handed to <see cref="PlayerHand"/>, which blends in the grab pose while an item is
    /// held (no penetration) and applies the result.</summary>
    public class PlayerHandSkeletonDriver : XRHandSkeletonDriver
    {
        public PlayerHand hand;

        protected override void ApplyUpdatedTransformPoses()
        {
            if (hand == null) { base.ApplyUpdatedTransformPoses(); return; }
            if (m_JointLocalPoses.IsCreated) hand.ReceiveTrackedPoses(m_JointLocalPoses);
        }

        protected override void OnRootPoseUpdated(Pose rootPose)
        {
            // the hand root stays at the tracking-space origin; PlayerHand places the wrist itself
        }
    }
}
