using System.Collections.Generic;
using UnityEngine;

namespace SplintIt
{
    /// <summary>Turns the gray placeholder NPC into a simple physics ragdoll for the "friend collapses" cutscene.
    ///
    /// Design constraints (see SKILL.md):
    /// - The splint placement zones are parented to the injured forearm and the game snaps items to their fixed
    ///   positions. So the injured forearm must NOT move while the player is building the splint. During the
    ///   active round it is PINNED (kinematic). The rest of the body (torso, head, legs, good arm) stays soft
    ///   and reacts to pokes/pushes.
    /// - No stored gameplay flags live here; this only drives visuals/physics. SplintBuildController still
    ///   derives completion from zone occupancy.
    ///
    /// Lifecycle:
    ///   Build()            - wired by the scene builder: collects limb parts, adds Rigidbody + collider + joints,
    ///                        starts kinematic so the NPC stands in the authored pose.
    ///   StandUp()          - freeze everything back to the standing pose (menu / before the fall).
    ///   Collapse()         - release the body to physics so the friend falls; optional shove direction.
    ///   RestInjuredArm()   - after the fall, return the injured arm to its authored pose (at the splint zones)
    ///                        and pin it; the rest of the body stays collapsed and poke-able.
    ///   PinInjuredArm(on)  - lock/unlock just the injured forearm (and hand) so the splint stays put.
    /// </summary>
    public class RagdollController : MonoBehaviour
    {
        [System.Serializable]
        public class Part
        {
            public Transform transform;
            public Rigidbody body;
            public Joint joint;         // joint connecting this limb to its parent body (null for the torso root)
            public bool isInjuredArm;   // the one limb that gets pinned during splinting
            public bool isInjuredArmChain;  // injured arm + its upper arm: restored to the authored pose for splinting

            // authored standing pose, captured at Build() so StandUp() can restore it exactly
            public Vector3 localPos;
            public Quaternion localRot;
        }

        [Tooltip("Limbs driven by physics. Filled by HikingDemoSceneBuilder via AddPart.")]
        public List<Part> parts = new List<Part>();

        [Tooltip("Root the ragdoll parts hang under (the NPC visual root).")]
        public Transform visualRoot;

        [Header("Tuning")]
        [Tooltip("Velocity-change impulse applied to each limb on collapse, so the fall reads as a stumble.")]
        public float collapseShove = 1.6f;

        public bool Collapsed { get; private set; }

        public const string StandingState = "Standing";
        public const string SeatedState = "Seated";
        public const string RelievedState = "Relieved";

        [Header("Humanoid")]
        public Animator animator;
        public HumanoidArmIK armIK;
        public ArmZoneAligner zoneAligner;
        public float recoverSeconds = 1.2f;
        public float relievedCrossfade = 0.3f;
        public Vector3 standingOffset = new Vector3(0.1f, 0f, -0.48f);
        public bool fallForward = true;

        public bool Recovered { get; private set; }

        public float RecoverDuration => animator != null ? Mathf.Max(0f, recoverSeconds) : 0f;

        Transform[] bones;
        Quaternion[] snapRot;
        Vector3[] snapPos;
        Vector3[] restPos;
        int hipsIndex = -1;
        Vector3 snapHipsPos;
        bool recovering;
        float recoverElapsed;
        bool rootCached;
        Vector3 rootLocalPos;
        Quaternion rootLocalRot;
        bool warned;
        readonly List<Collider> builtColliders = new List<Collider>();
        readonly List<Rigidbody> builtOwners = new List<Rigidbody>();

        void Awake()
        {
            if (animator == null) return;

            animator.applyRootMotion = false;
            animator.writeDefaultValuesOnDisable = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            rootLocalPos = animator.transform.localPosition;
            rootLocalRot = animator.transform.localRotation;
            rootCached = true;
            animator.transform.localPosition = rootLocalPos + standingOffset;

            if (!animator.isHuman || animator.avatar == null)
            {
                Warn("Animator has no humanoid avatar; humanoid ragdoll disabled.");
                bones = new Transform[0];
                return;
            }

            if (PlayState(StandingState)) animator.Update(0f);

            CacheBones();

            if (parts.Count == 0) BuildHumanoidRagdoll();
            else
            {
                foreach (var p in parts)
                {
                    if (p == null || p.body == null) continue;
                    PrepareHumanoidBody(p.body);
                }
            }
        }

        void LateUpdate()
        {
            if (!recovering) return;
            if (animator == null || !animator.enabled || bones == null)
            {
                recovering = false;
                return;
            }

            recoverElapsed += Time.deltaTime;
            float t = recoverSeconds > 0f ? Mathf.Clamp01(recoverElapsed / recoverSeconds) : 1f;
            float a = t * t * (3f - 2f * t);

            for (int i = 0; i < bones.Length; i++)
            {
                var b = bones[i];
                if (b == null) continue;
                b.localRotation = Quaternion.Slerp(snapRot[i], b.localRotation, a);
                if (i == hipsIndex) b.localPosition = Vector3.Lerp(snapHipsPos, b.localPosition, a);
                else b.localPosition = Vector3.Lerp(snapPos[i], restPos[i], a);
            }

            if (armIK != null) armIK.weight = a;

            if (t >= 1f)
            {
                recovering = false;
                Recovered = true;
                if (armIK != null) armIK.weight = 1f;
                if (zoneAligner != null) zoneAligner.Align();
            }
        }

        /// <summary>Register one limb. Called by the scene builder for each primitive body part.</summary>
        public Part AddPart(Transform t, bool injuredArm, float mass, bool injuredArmChain = false)
        {
            if (t == null) return null;

            var rb = t.GetComponent<Rigidbody>();
            if (rb == null) rb = t.gameObject.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.isKinematic = true;   // stands still until Collapse()

            var p = new Part
            {
                transform = t,
                body = rb,
                isInjuredArm = injuredArm,
                isInjuredArmChain = injuredArm || injuredArmChain,
                localPos = t.localPosition,
                localRot = t.localRotation
            };
            parts.Add(p);
            return p;
        }

        /// <summary>Freeze every limb back to the authored standing pose.</summary>
        public void StandUp()
        {
            Collapsed = false;
            Recovered = false;
            if (animator != null)
            {
                HumanoidStandUp();
                return;
            }
            foreach (var p in parts)
            {
                if (p == null || p.transform == null) continue;
                if (p.body != null)
                {
                    p.body.isKinematic = true;
#if UNITY_6000_0_OR_NEWER
                    p.body.linearVelocity = Vector3.zero;
#else
                    p.body.velocity = Vector3.zero;
#endif
                    p.body.angularVelocity = Vector3.zero;
                }
                p.transform.localPosition = p.localPos;
                p.transform.localRotation = p.localRot;
            }
        }

        /// <summary>Release the body to physics so the friend falls. shoveDir is a world-space nudge.</summary>
        public void Collapse(Vector3 shoveDir)
        {
            Collapsed = true;
            Recovered = false;
            if (animator != null)
            {
                recovering = false;
                if (armIK != null) armIK.weight = 0f;
                if (parts.Count == 0)
                {
                    Warn("No ragdoll parts; the humanoid stays animated.");
                    return;
                }
                animator.enabled = false;
                foreach (var p in parts)
                {
                    if (p == null || p.body == null) continue;
                    p.body.interpolation = RigidbodyInterpolation.Interpolate;
                }
            }
            foreach (var p in parts)
            {
                if (p == null || p.body == null) continue;
                p.body.isKinematic = false;
            }
            // a small shove so the fall reads as a stumble, not a straight drop
            foreach (var p in parts)
            {
                if (p == null || p.body == null || p.body.isKinematic) continue;
                p.body.AddForce(shoveDir.normalized * collapseShove, ForceMode.VelocityChange);
            }
        }

        /// <summary>Pin (true) or release (false) just the injured forearm + hand so the splint zones stay fixed
        /// while the rest of the body can still be poked.</summary>
        public void PinInjuredArm(bool pinned)
        {
            if (animator != null && animator.enabled) return;
            foreach (var p in parts)
            {
                if (p == null || p.body == null || !p.isInjuredArm) continue;
                p.body.isKinematic = pinned;
                if (pinned)
                {
#if UNITY_6000_0_OR_NEWER
                    p.body.linearVelocity = Vector3.zero;
#else
                    p.body.velocity = Vector3.zero;
#endif
                    p.body.angularVelocity = Vector3.zero;
                }
            }
        }

        /// <summary>After the collapse, restore the injured arm (upper arm + forearm + hand) to its authored
        /// resting pose so it sits forward exactly where the splint placement zones are, then pin the forearm
        /// and hand kinematic. The rest of the body stays collapsed on the ground and poke-able.
        ///
        /// This is what makes the round playable: the zones are anchored at the authored arm position, so the
        /// arm the player works on must return there rather than lie wherever it fell.</summary>
        public void RestInjuredArm()
        {
            if (animator != null)
            {
                HumanoidRest();
                return;
            }
            Recovered = true;
            foreach (var p in parts)
            {
                if (p == null || p.transform == null || !p.isInjuredArmChain) continue;

                // snap back to the authored local pose (coincides with the placement zones)
                p.transform.localPosition = p.localPos;
                p.transform.localRotation = p.localRot;

                if (p.body == null) continue;
                // pin the whole injured-arm assembly kinematic so it holds the splint pose exactly.
                p.body.isKinematic = true;
#if UNITY_6000_0_OR_NEWER
                p.body.linearVelocity = Vector3.zero;
#else
                p.body.velocity = Vector3.zero;
#endif
                p.body.angularVelocity = Vector3.zero;
            }
        }

        /// <summary>Re-stabilise soft limbs so nothing drifts while the round is paused / frozen.</summary>
        public void Stabilize()
        {
            foreach (var p in parts)
            {
                if (p == null || p.body == null || p.body.isKinematic) continue;
#if UNITY_6000_0_OR_NEWER
                p.body.linearVelocity = Vector3.zero;
#else
                p.body.velocity = Vector3.zero;
#endif
                p.body.angularVelocity = Vector3.zero;
            }
        }

        public void PlayRelieved()
        {
            if (animator == null || !animator.isActiveAndEnabled) return;
            if (!TryFindState(RelievedState, out int hash)) return;
            animator.CrossFadeInFixedTime(hash, Mathf.Max(0f, relievedCrossfade), 0);
            if (armIK != null && !recovering) armIK.weight = 1f;
        }

        void HumanoidStandUp()
        {
            recovering = false;
            FreezeAll();
            if (armIK != null) armIK.weight = 0f;
            if (rootCached) animator.transform.SetLocalPositionAndRotation(rootLocalPos + standingOffset, rootLocalRot);
            RestoreBonePositions();
            animator.enabled = true;
            if (PlayState(StandingState)) animator.Update(0f);
        }

        void HumanoidRest()
        {
            FreezeAll();
            if (armIK != null) armIK.weight = 0f;

            if (bones == null || bones.Length == 0)
            {
                animator.enabled = true;
                PlayState(SeatedState);
                recovering = false;
                Recovered = true;
                if (zoneAligner != null) zoneAligner.Align();
                return;
            }

            for (int i = 0; i < bones.Length; i++)
            {
                var b = bones[i];
                if (b == null) continue;
                snapRot[i] = b.localRotation;
                snapPos[i] = b.localPosition;
            }
            Transform hips = hipsIndex >= 0 ? bones[hipsIndex] : null;
            Vector3 hipsWorld = hips != null ? hips.position : Vector3.zero;

            if (rootCached) animator.transform.SetLocalPositionAndRotation(rootLocalPos, rootLocalRot);
            if (hips != null) snapHipsPos = hips.parent != null ? hips.parent.InverseTransformPoint(hipsWorld) : hipsWorld;
            animator.enabled = true;
            PlayState(SeatedState);

            Recovered = false;
            recoverElapsed = 0f;
            recovering = true;
        }

        void FreezeAll()
        {
            foreach (var p in parts)
            {
                if (p == null || p.body == null) continue;
                if (!p.body.isKinematic)
                {
#if UNITY_6000_0_OR_NEWER
                    p.body.linearVelocity = Vector3.zero;
#else
                    p.body.velocity = Vector3.zero;
#endif
                    p.body.angularVelocity = Vector3.zero;
                }
                p.body.isKinematic = true;
                p.body.interpolation = RigidbodyInterpolation.None;
            }
        }

        void RestoreBonePositions()
        {
            if (bones == null) return;
            for (int i = 0; i < bones.Length; i++)
            {
                if (i == hipsIndex || bones[i] == null) continue;
                bones[i].localPosition = restPos[i];
            }
        }

        void PrepareHumanoidBody(Rigidbody rb)
        {
            rb.isKinematic = true;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.interpolation = RigidbodyInterpolation.None;
        }

        bool TryFindState(string state, out int hash)
        {
            hash = 0;
            if (animator == null || !animator.isActiveAndEnabled) return false;
            if (animator.runtimeAnimatorController == null)
            {
                Warn("Animator has no controller; humanoid states cannot play.");
                return false;
            }
            if (!animator.isInitialized) animator.Rebind();
            hash = Animator.StringToHash(state);
            if (animator.HasState(0, hash)) return true;
            hash = Animator.StringToHash("Base Layer." + state);
            if (animator.HasState(0, hash)) return true;
            Warn("Animator state '" + state + "' not found on the base layer.");
            return false;
        }

        bool PlayState(string state)
        {
            if (!TryFindState(state, out int hash)) return false;
            animator.Play(hash, 0, 0f);
            return true;
        }

        void Warn(string message)
        {
            if (warned) return;
            warned = true;
            Debug.LogWarning("[RagdollController] " + message, this);
        }

        void CacheBones()
        {
            var list = new List<Transform>();
            hipsIndex = -1;
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var t = animator.GetBoneTransform((HumanBodyBones)i);
                if (t == null) continue;
                if ((HumanBodyBones)i == HumanBodyBones.Hips) hipsIndex = list.Count;
                list.Add(t);
            }
            bones = list.ToArray();
            snapRot = new Quaternion[bones.Length];
            snapPos = new Vector3[bones.Length];
            restPos = new Vector3[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                snapRot[i] = bones[i].localRotation;
                snapPos[i] = bones[i].localPosition;
                restPos[i] = bones[i].localPosition;
            }
        }

        Transform Bone(HumanBodyBones b)
        {
            return animator.GetBoneTransform(b);
        }

        void BuildHumanoidRagdoll()
        {
            Transform hips = Bone(HumanBodyBones.Hips);
            Transform spine = Bone(HumanBodyBones.Spine);
            Transform head = Bone(HumanBodyBones.Head);
            Transform neck = Bone(HumanBodyBones.Neck);
            Transform lua = Bone(HumanBodyBones.LeftUpperArm);
            Transform lla = Bone(HumanBodyBones.LeftLowerArm);
            Transform lh = Bone(HumanBodyBones.LeftHand);
            Transform rua = Bone(HumanBodyBones.RightUpperArm);
            Transform rla = Bone(HumanBodyBones.RightLowerArm);
            Transform rh = Bone(HumanBodyBones.RightHand);
            Transform lul = Bone(HumanBodyBones.LeftUpperLeg);
            Transform lll = Bone(HumanBodyBones.LeftLowerLeg);
            Transform lf = Bone(HumanBodyBones.LeftFoot);
            Transform rul = Bone(HumanBodyBones.RightUpperLeg);
            Transform rll = Bone(HumanBodyBones.RightLowerLeg);
            Transform rf = Bone(HumanBodyBones.RightFoot);

            if (hips == null || spine == null || head == null || lua == null || lla == null || lh == null ||
                rua == null || rla == null || rh == null || lul == null || lll == null || lf == null ||
                rul == null || rll == null || rf == null)
            {
                Warn("Required humanoid bones are missing; ragdoll not built.");
                return;
            }

            builtColliders.Clear();
            builtOwners.Clear();

            Vector3 up = head.position - hips.position;
            up = up.sqrMagnitude > 1e-6f ? up.normalized : animator.transform.up;
            Vector3 right = Vector3.ProjectOnPlane(rul.position - lul.position, up);
            if (right.sqrMagnitude < 1e-6f) right = Vector3.ProjectOnPlane(animator.transform.right, up);
            right.Normalize();
            Vector3 fwd = Vector3.Cross(right, up);

            float height = Vector3.Distance(lul.position, lll.position) + Vector3.Distance(lll.position, lf.position) + Vector3.Distance(hips.position, head.position);
            float s = Mathf.Clamp(height / 1.45f, 0.3f, 3f);

            var hipsPart = HumanoidPart(hips, 11f, false, false);
            Vector3 legsMid = (lul.position + rul.position) * 0.5f;
            float top = Vector3.Dot(spine.position - legsMid, up);
            float bottom = -0.08f * s;
            if (top - bottom < 0.12f * s) top = bottom + 0.12f * s;
            Vector3 hipsSize = new Vector3(Vector3.Distance(lul.position, rul.position) + 0.12f * s, top - bottom, 0.2f * s);
            BoxCol(hipsPart, hips, legsMid + up * ((top + bottom) * 0.5f), Quaternion.LookRotation(fwd, up), hipsSize, true);

            var spinePart = HumanoidPart(spine, 17f, false, false);
            Transform torsoTop = neck != null ? neck : head;
            Vector3 tUp = torsoTop.position - spine.position;
            float tLen = tUp.magnitude;
            tUp = tLen > 1e-4f ? tUp / tLen : up;
            tLen = Mathf.Max(tLen, 0.15f * s);
            Vector3 tRight = Vector3.ProjectOnPlane(rua.position - lua.position, tUp);
            float shoulders = tRight.magnitude;
            tRight = shoulders > 1e-4f ? tRight / shoulders : right;
            Vector3 tFwd = Vector3.Cross(tRight, tUp);
            Vector3 torsoSize = new Vector3(Mathf.Max(shoulders * 0.9f, 0.24f * s), tLen, 0.21f * s);
            BoxCol(spinePart, spine, spine.position + tUp * (tLen * 0.5f), Quaternion.LookRotation(tFwd, tUp), torsoSize, true);
            HumanoidJoint(spinePart, hipsPart.body, tUp, fwd, -up, -35f, 20f, 20f, 20f);

            var headPart = HumanoidPart(head, 5f, false, false);
            Vector3 hUp = head.position - (neck != null ? neck.position : spine.position);
            hUp = hUp.sqrMagnitude > 1e-6f ? hUp.normalized : tUp;
            SphereCol(headPart, head, head.position + hUp * (0.09f * s), 0.1f * s, true);
            HumanoidJoint(headPart, spinePart.body, hUp, fwd, -up, -40f, 30f, 30f, 30f);

            BuildArm(lua, lla, lh, HumanBodyBones.LeftMiddleProximal, spinePart.body, false, fwd, up);
            BuildArm(rua, rla, rh, HumanBodyBones.RightMiddleProximal, spinePart.body, true, fwd, up);

            BuildLeg(lul, lll, lf, HumanBodyBones.LeftToes, hipsPart.body, fwd, up, s);
            BuildLeg(rul, rll, rf, HumanBodyBones.RightToes, hipsPart.body, fwd, up, s);

            IgnoreOverlaps();
            builtColliders.Clear();
            builtOwners.Clear();
        }

        void BuildArm(Transform upper, Transform lower, Transform hand, HumanBodyBones middle, Rigidbody torso, bool injured, Vector3 fwd, Vector3 up)
        {
            var upperPart = HumanoidPart(upper, 2.2f, false, injured);
            float l1 = Mathf.Max(Vector3.Distance(upper.position, lower.position), 0.01f);
            CapsuleCol(upperPart, upper, upper.position, lower.position, 0.17f * l1, true);
            HumanoidJoint(upperPart, torso, lower.position - upper.position, fwd, up, -100f, 40f, 70f, 30f);

            var lowerPart = HumanoidPart(lower, 1.6f, injured, injured);
            float l2 = Mathf.Max(Vector3.Distance(lower.position, hand.position), 0.01f);
            Vector3 dir = (hand.position - lower.position) / l2;
            Transform mid = Bone(middle);
            float handLen = mid != null ? Vector3.Distance(mid.position, hand.position) * 1.8f : 0.4f * l2;
            handLen = Mathf.Clamp(handLen, 0.25f * l2, 0.8f * l2);
            CapsuleCol(lowerPart, lower, lower.position, hand.position + dir * handLen, 0.15f * l2, true);
            HumanoidJoint(lowerPart, upperPart.body, dir, fwd, up, -130f, 5f, 10f, 10f);
        }

        void BuildLeg(Transform upper, Transform lower, Transform foot, HumanBodyBones toesBone, Rigidbody hipsBody, Vector3 fwd, Vector3 up, float s)
        {
            var upperPart = HumanoidPart(upper, 7.5f, false, false);
            float l1 = Mathf.Max(Vector3.Distance(upper.position, lower.position), 0.01f);
            CapsuleCol(upperPart, upper, upper.position, lower.position, 0.17f * l1, true);
            HumanoidJoint(upperPart, hipsBody, lower.position - upper.position, fwd, up, -110f, 20f, 30f, 15f);

            var lowerPart = HumanoidPart(lower, 4.5f, false, false);
            float l2 = Mathf.Max(Vector3.Distance(lower.position, foot.position), 0.01f);
            CapsuleCol(lowerPart, lower, lower.position, foot.position, 0.12f * l2, true);
            HumanoidJoint(lowerPart, upperPart.body, foot.position - lower.position, -fwd, up, -120f, 2f, 5f, 5f);

            Transform toes = Bone(toesBone);
            Vector3 along = toes != null ? toes.position - foot.position : fwd * (0.13f * s);
            along = Vector3.ProjectOnPlane(along, up);
            if (along.sqrMagnitude < 1e-6f) along = fwd * (0.13f * s);
            float toeLen = along.magnitude;
            Vector3 an = along / toeLen;
            Vector3 centre = foot.position + an * (toeLen * 0.5f) - up * (0.04f * s);
            BoxCol(lowerPart, foot, centre, Quaternion.LookRotation(an, up), new Vector3(0.09f * s, 0.07f * s, toeLen + 0.1f * s), false);
        }

        Part HumanoidPart(Transform bone, float mass, bool injuredArm, bool injuredArmChain)
        {
            var p = AddPart(bone, injuredArm, mass, injuredArmChain);
            PrepareHumanoidBody(p.body);
            return p;
        }

        GameObject ColliderHost(Transform bone, Vector3 centre, Quaternion rotation)
        {
            var go = new GameObject("RagdollCollider");
            go.layer = bone.gameObject.layer;
            go.transform.SetPositionAndRotation(centre, rotation);
            go.transform.SetParent(bone, true);
            return go;
        }

        float WorldToLocal(GameObject host)
        {
            float k = host.transform.lossyScale.x;
            return Mathf.Abs(k) > 1e-5f ? 1f / Mathf.Abs(k) : 1f;
        }

        void CapsuleCol(Part part, Transform bone, Vector3 a, Vector3 b, float radius, bool pokeable)
        {
            Vector3 ab = b - a;
            float len = ab.magnitude;
            Quaternion rot = len > 1e-5f ? Quaternion.FromToRotation(Vector3.forward, ab / len) : bone.rotation;
            var host = ColliderHost(bone, (a + b) * 0.5f, rot);
            float k = WorldToLocal(host);
            radius = Mathf.Min(radius, len * 0.45f);
            var c = host.AddComponent<CapsuleCollider>();
            c.direction = 2;
            c.radius = radius * k;
            c.height = Mathf.Max(len, radius * 2f) * k;
            RegisterCollider(part, host, c, pokeable);
        }

        void BoxCol(Part part, Transform bone, Vector3 centre, Quaternion rotation, Vector3 size, bool pokeable)
        {
            var host = ColliderHost(bone, centre, rotation);
            var c = host.AddComponent<BoxCollider>();
            c.size = size * WorldToLocal(host);
            RegisterCollider(part, host, c, pokeable);
        }

        void SphereCol(Part part, Transform bone, Vector3 centre, float radius, bool pokeable)
        {
            var host = ColliderHost(bone, centre, bone.rotation);
            var c = host.AddComponent<SphereCollider>();
            c.radius = radius * WorldToLocal(host);
            RegisterCollider(part, host, c, pokeable);
        }

        void RegisterCollider(Part part, GameObject host, Collider collider, bool pokeable)
        {
            builtColliders.Add(collider);
            builtOwners.Add(part.body);
            if (!pokeable) return;
            host.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable>();
            var poke = host.AddComponent<Pokeable>();
            poke.body = part.body;
        }

        void HumanoidJoint(Part part, Rigidbody parentBody, Vector3 boneDir, Vector3 flexDir, Vector3 fallback, float low, float high, float swing1, float swing2)
        {
            if (part == null || part.body == null || parentBody == null) return;
            Vector3 d = boneDir.sqrMagnitude > 1e-8f ? boneDir.normalized : Vector3.up;
            Vector3 f = Vector3.ProjectOnPlane(flexDir, d);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.ProjectOnPlane(fallback, d);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.ProjectOnPlane(Vector3.forward, d);
            f.Normalize();
            Vector3 axis = Vector3.Cross(d, f).normalized;

            var t = part.body.transform;
            var joint = t.GetComponent<CharacterJoint>();
            if (joint == null) joint = t.gameObject.AddComponent<CharacterJoint>();
            joint.autoConfigureConnectedAnchor = true;
            joint.anchor = Vector3.zero;
            joint.axis = t.InverseTransformDirection(axis);
            joint.swingAxis = t.InverseTransformDirection(f);
            joint.lowTwistLimit = new SoftJointLimit { limit = low };
            joint.highTwistLimit = new SoftJointLimit { limit = high };
            joint.swing1Limit = new SoftJointLimit { limit = swing1 };
            joint.swing2Limit = new SoftJointLimit { limit = swing2 };
            joint.enablePreprocessing = false;
            joint.enableProjection = true;
            joint.connectedBody = parentBody;
            part.joint = joint;
        }

        void IgnoreOverlaps()
        {
            for (int i = 0; i < builtColliders.Count; i++)
            {
                var a = builtColliders[i];
                if (a == null) continue;
                for (int j = i + 1; j < builtColliders.Count; j++)
                {
                    var b = builtColliders[j];
                    if (b == null || builtOwners[i] == builtOwners[j]) continue;
                    if (Physics.ComputePenetration(a, a.transform.position, a.transform.rotation,
                                                   b, b.transform.position, b.transform.rotation, out _, out _))
                        Physics.IgnoreCollision(a, b, true);
                }
            }
        }
    }
}
