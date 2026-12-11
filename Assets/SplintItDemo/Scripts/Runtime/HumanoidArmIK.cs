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

        [Header("Life")]
        [Tooltip("Look-at weight while the friend is talking (they hold your gaze).")]
        [Range(0, 1)] public float speakingLookWeight = 0.85f;
        [Tooltip("Small random eye/head re-targets around the player's face (metres at the look target).")]
        public Vector2 saccadeRange = new Vector2(0.05f, 0.03f);
        public Vector2 saccadeInterval = new Vector2(0.45f, 1.6f);

        Animator animator;
        Transform cameraTransform;
        float currentLookWeight;
        Vector3 saccade, saccadeTarget;
        float nextSaccade;

        void Awake()
        {
            animator = GetComponent<Animator>();
            currentLookWeight = lookWeight;
            // breathing/flinch layer for every NPC that uses this IK (scenario scenes get it from the builder,
            // other scenes such as the tutorial get it here)
            if (animator != null && animator.isHuman && GetComponent<NpcBreathing>() == null)
                gameObject.AddComponent<NpcBreathing>();
        }

        void Update()
        {
            bool speaking = AudioDirector.Instance != null && AudioDirector.Instance.VoiceActive;
            float targetWeight = speaking ? Mathf.Max(lookWeight, speakingLookWeight) : lookWeight;
            currentLookWeight = Mathf.MoveTowards(currentLookWeight, targetWeight, Time.deltaTime * 1.5f);

            if (Time.time >= nextSaccade)
            {
                nextSaccade = Time.time + Random.Range(saccadeInterval.x, saccadeInterval.y) * (speaking ? 1.4f : 1f);
                saccadeTarget = new Vector3(Random.Range(-saccadeRange.x, saccadeRange.x), Random.Range(-saccadeRange.y, saccadeRange.y), 0f);
            }
            // saccades are quick jumps, not drifts
            saccade = Vector3.Lerp(saccade, saccadeTarget, 1f - Mathf.Exp(-Time.deltaTime * 25f));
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
            if (look != null && currentLookWeight > 0f)
            {
                animator.SetLookAtWeight(currentLookWeight, 0.1f, 0.8f, 1f, 0.6f);
                animator.SetLookAtPosition(look.position + look.rotation * saccade);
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
