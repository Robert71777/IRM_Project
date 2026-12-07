using UnityEngine;

namespace SplintIt
{
    public class HumanoidArmIK : MonoBehaviour
    {
        public Transform handTarget;
        public Transform elbowHint;
        public Transform lookTarget;
        [Range(0, 1)] public float weight;
        [Range(0, 1)] public float lookWeight = 0.5f;

        Animator animator;
        Transform cameraTransform;

        void Awake()
        {
            animator = GetComponent<Animator>();
        }

        void OnAnimatorIK(int layerIndex)
        {
            if (animator == null) return;

            float w = Mathf.Clamp01(weight);
            if (w > 0f && handTarget != null)
            {
                animator.SetIKPositionWeight(AvatarIKGoal.RightHand, w);
                animator.SetIKRotationWeight(AvatarIKGoal.RightHand, w);
                animator.SetIKPosition(AvatarIKGoal.RightHand, handTarget.position);
                animator.SetIKRotation(AvatarIKGoal.RightHand, handTarget.rotation);
                if (elbowHint != null)
                {
                    animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, w);
                    animator.SetIKHintPosition(AvatarIKHint.RightElbow, elbowHint.position);
                }
                else
                {
                    animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, 0f);
                }
            }
            else
            {
                animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
                animator.SetIKRotationWeight(AvatarIKGoal.RightHand, 0f);
                animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, 0f);
            }

            Transform look = lookTarget != null ? lookTarget : MainCamera();
            if (look != null && lookWeight > 0f)
            {
                animator.SetLookAtWeight(lookWeight, 0.1f, 0.8f, 1f, 0.6f);
                animator.SetLookAtPosition(look.position);
            }
            else
            {
                animator.SetLookAtWeight(0f);
            }
        }

        Transform MainCamera()
        {
            if (cameraTransform == null || !cameraTransform.gameObject.activeInHierarchy)
            {
                var cam = Camera.main;
                cameraTransform = cam != null ? cam.transform : null;
            }
            return cameraTransform;
        }
    }
}
