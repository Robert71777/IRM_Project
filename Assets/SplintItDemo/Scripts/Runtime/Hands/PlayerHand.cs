using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace SplintIt
{
    /// <summary>
    /// One first-person hand (skinned mesh on the OpenXR 26-joint skeleton). Lives under the XR Origin's
    /// Camera Offset (tracking space) and is driven every frame by one of:
    ///  - Controller mode: wrist follows the controller GRIP pose (devicePosition/Rotation), fingers curl from the
    ///    grip / trigger / thumb-touch values (smoothed, natural rest pose), index points when poking UI;
    ///  - Tracked mode: joints come from XR Hands via <see cref="PlayerHandSkeletonDriver"/>;
    ///  - Hidden when neither controller nor hand is tracked.
    /// While an item is selected the hand blends (~80 ms) into an item-specific grip solved against the item's
    /// collider (<see cref="PlayerHandGripSolver"/>, rules in <see cref="PlayerHandPoseLibrary"/>) and then rides
    /// on the item, so it neither floats nor penetrates. On release it opens with a follow-through (held open
    /// while a strap / pad wraps onto the arm) and gives subtle haptic ticks synced to the wrap progress.
    /// No allocations per frame.
    /// </summary>
    [DefaultExecutionOrder(260)]
    public class PlayerHand : MonoBehaviour
    {
        public enum Mode { Hidden, Controller, Tracked }

        [Header("Setup (filled in by the prefab builder)")]
        public bool isLeft = true;
        [Tooltip("26 joints in XR Hands order (Wrist .. LittleTip).")]
        public Transform[] joints = new Transform[PlayerHandJoints.Count];
        public SkinnedMeshRenderer skin;
        [Tooltip("Palm joint to palm skin distance of this mesh (metres).")]
        public float palmSurface = 0.016f;

        [Header("Controller placement (relative to the OpenXR grip pose)")]
        [Tooltip("Where the palm skin centre sits in grip space for the LEFT hand (mirrored for the right).")]
        public Vector3 gripPalmPosition = new Vector3(-0.018f, -0.004f, -0.006f);
        [Tooltip("Extra rotation of the hand in grip space (degrees, left hand; mirrored for the right).")]
        public Vector3 gripEuler = new Vector3(-8f, 0f, 0f);

        [Header("Feel")]
        public float inputSharpness = 16f;
        public float grabBlendSeconds = 0.08f;
        public float releaseRootSeconds = 0.16f;
        public float releaseOpenSeconds = 0.35f;
        [Tooltip("Max distance from palm to item surface at which the hand snaps onto the item.")]
        public float snapReach = 0.12f;
        public bool alignPokeToFingertip = true;
        [Range(0f, 1f)] public float wrapHapticAmplitude = 0.12f;

        // ------------------------------------------------------------------ public state
        public Mode CurrentMode { get; private set; } = Mode.Hidden;
        public bool IsHolding => holdItem != null;
        public bool HasGrip => holdItem != null && solved;
        public XRGrabInteractable HeldItem => holdItem;
        public GripStyle CurrentGripStyle { get; private set; }
        public PlayerHandGripRule CurrentRule { get; private set; }
        /// <summary>True when the last grip moved the hand onto the item (false: item out of reach, wrist kept).</summary>
        public bool LastGripSnapped { get; private set; }
        public float GripBlend { get; private set; }
        public float PokeWeight => pokeW;
        public PlayerHandSkeleton Skeleton => sk;
        public Transform PokePoint => pokePoint;
        /// <summary>True while the follow-through after a release is playing.</summary>
        public bool IsReleasing => releaseActive;
        /// <summary>Wrap haptic ticks sent since the last release (diagnostics / tests).</summary>
        public int WrapTicks { get; private set; }

        // ------------------------------------------------------------------ debug / tooling overrides
        /// <summary>Keeps the hand visible and uses this world wrist pose as the "free" pose (pose authoring, renders, tests).</summary>
        public bool debugOverrideWrist;
        public Vector3 debugWristPosition;
        public Quaternion debugWristRotation = Quaternion.identity;
        public bool debugOverrideInput;
        [Range(0f, 1f)] public float debugGrip, debugTrigger, debugThumb, debugPoke;

        /// <summary>Tooling / tests: re-evaluates and applies the pose immediately.</summary>
        public void ApplyNow() { Refresh(0f); }

        /// <summary>Tooling / tests: snaps the smoothed controller inputs to their targets (no easing).</summary>
        public void SnapInputs() { ReadInputs(10f); }

        // ------------------------------------------------------------------ runtime
        bool debugHolding;
        PlayerHandSkeleton sk;
        PlayerHandPoseLibrary lib;
        Transform space;                 // tracking space (Camera Offset)
        Transform controller;            // XRI controller transform (fallback pose)
        XRPokeInteractor poke;
        Transform pokeOriginalAttach;
        Transform pokePoint;
        XRHandTrackingEvents trackingEvents;
        bool initialised;

        InputAction aGrip, aTrigger, aTriggerTouch, aThumbTouch, aPos, aRot, aTracked;
        float grip, trigger, triggerTouch, thumbTouch, pokeW;

        readonly Quaternion[] srcDelta = new Quaternion[PlayerHandJoints.Count];
        readonly Quaternion[] gripDelta = new Quaternion[PlayerHandJoints.Count];
        readonly Quaternion[] releaseDelta = new Quaternion[PlayerHandJoints.Count];
        readonly Quaternion[] outDelta = new Quaternion[PlayerHandJoints.Count];
        readonly Pose[] trackedLocal = new Pose[PlayerHandJoints.Count];
        bool trackedValid;
        int trackedFrame = -100;

        Vector3 gripToWristPos;
        Quaternion gripToWristRot = Quaternion.identity;

        // hold
        XRGrabInteractable holdItem;
        IXRSelectInteractor holdInteractor;
        SplintItem holdSplint;
        bool solved;
        float holdStart, solveTime;
        Vector3 heldLocalPos;
        Quaternion heldLocalRot = Quaternion.identity;

        // release
        bool releaseActive;
        float releaseTime;
        Vector3 releasePos;
        Quaternion releaseRot = Quaternion.identity;
        float releaseGripBlend;
        SplintWrap releaseWrap;
        IXRSelectInteractor releaseInteractor;
        bool releaseWraps, wrapSeen;
        float openUntil;
        int lastTick;

        Vector3 lastWristPos;
        Quaternion lastWristRot = Quaternion.identity;
        Vector3 freePos;
        Quaternion freeRot = Quaternion.identity;

        // ------------------------------------------------------------------ setup

        /// <summary>Called by <see cref="PlayerHandRig"/> after instantiation.</summary>
        public void Setup(Transform trackingSpace, Transform controllerTransform, XRPokeInteractor pokeInteractor)
        {
            space = trackingSpace;
            controller = controllerTransform;
            poke = pokeInteractor;
            Init();
            if (poke != null && alignPokeToFingertip)
            {
                pokeOriginalAttach = poke.attachTransform;
            }
        }

        void Awake()
        {
            Init();
        }

        void Init()
        {
            if (initialised) return;
            initialised = true;
            lib = PlayerHandPoseLibrary.Active;
            for (int i = 0; i < joints.Length; i++)
                if (joints[i] == null) { Debug.LogWarning("[PlayerHand] missing joint " + PlayerHandJoints.JointName(i, isLeft), this); }
            sk = HasAllJoints() ? PlayerHandSkeleton.FromTransforms(joints, isLeft) : PlayerHandSkeleton.CreateProcedural(isLeft);
            sk.palmSurface = palmSurface;
            trackingEvents = GetComponent<XRHandTrackingEvents>();
            for (int i = 0; i < PlayerHandJoints.Count; i++)
            {
                srcDelta[i] = gripDelta[i] = releaseDelta[i] = outDelta[i] = Quaternion.identity;
                trackedLocal[i] = new Pose(sk.bindPos[i], sk.bindRot[i]);
            }
            ComputeGripOffset();
            CreatePokePoint();
            CreateActions();
        }

        bool HasAllJoints()
        {
            if (joints == null || joints.Length != PlayerHandJoints.Count) return false;
            for (int i = 0; i < joints.Length; i++) if (joints[i] == null) return false;
            return true;
        }

        void ComputeGripOffset()
        {
            Vector3 palmN = isLeft ? Vector3.right : Vector3.left;     // grip +X = right for both hands; left palm faces +X
            var rot = Quaternion.LookRotation(Vector3.forward, -palmN) * Quaternion.Inverse(Quaternion.LookRotation(sk.forward, sk.dorsal));
            Vector3 e = gripEuler;
            var extra = isLeft ? Quaternion.Euler(e) : PlayerHandJoints.Mirror(Quaternion.Euler(e));
            gripToWristRot = extra * rot;
            Vector3 palmSkin = sk.palmCenter + sk.palmar * sk.palmSurface;
            Vector3 target = isLeft ? gripPalmPosition : PlayerHandJoints.MirrorX(gripPalmPosition);
            gripToWristPos = target - gripToWristRot * palmSkin;
        }

        void CreatePokePoint()
        {
            if (joints[0] == null) return;
            var pt = lib.GetPose("Point");
            for (int i = 0; i < PlayerHandJoints.Count; i++) outDelta[i] = pt != null ? pt.Get(i, isLeft) : Quaternion.identity;
            sk.FK(Vector3.zero, Quaternion.identity, outDelta);
            var go = new GameObject("PokePoint");
            pokePoint = go.transform;
            pokePoint.SetParent(joints[0], false);
            Vector3 tip = sk.fkPos[PlayerHandJoints.IndexTip];
            Vector3 dir = (tip - sk.fkPos[PlayerHandJoints.IndexDistal]).normalized;
            pokePoint.localPosition = tip - dir * 0.004f;
            pokePoint.localRotation = Quaternion.LookRotation(dir, sk.dorsal);
            for (int i = 0; i < PlayerHandJoints.Count; i++) outDelta[i] = Quaternion.identity;
        }

        void CreateActions()
        {
            string h = isLeft ? "{LeftHand}" : "{RightHand}";
            aGrip = new InputAction("Grip", InputActionType.Value, "<XRController>" + h + "/{Grip}");
            aGrip.AddBinding("<XRController>" + h + "/grip");
            aTrigger = new InputAction("Trigger", InputActionType.Value, "<XRController>" + h + "/{Trigger}");
            aTrigger.AddBinding("<XRController>" + h + "/trigger");
            aTriggerTouch = new InputAction("TriggerTouch", InputActionType.PassThrough, "<XRController>" + h + "/triggerTouched");
            aThumbTouch = new InputAction("ThumbTouch", InputActionType.PassThrough, "<XRController>" + h + "/thumbstickTouched");
            aThumbTouch.AddBinding("<XRController>" + h + "/primaryTouched");
            aThumbTouch.AddBinding("<XRController>" + h + "/secondaryTouched");
            aThumbTouch.AddBinding("<XRController>" + h + "/thumbrestTouched");
            aThumbTouch.AddBinding("<XRController>" + h + "/primaryButton");
            aThumbTouch.AddBinding("<XRController>" + h + "/secondaryButton");
            aThumbTouch.AddBinding("<XRController>" + h + "/{Primary2DAxisTouch}");
            aPos = new InputAction("GripPosition", InputActionType.Value, "<XRController>" + h + "/devicePosition");
            aPos.expectedControlType = "Vector3";
            aRot = new InputAction("GripRotation", InputActionType.Value, "<XRController>" + h + "/deviceRotation");
            aRot.expectedControlType = "Quaternion";
            aTracked = new InputAction("IsTracked", InputActionType.PassThrough, "<XRController>" + h + "/isTracked");
        }

        void OnEnable()
        {
            Init();
            SetActions(true);
            Application.onBeforeRender += OnBeforeRender;
        }

        void OnDisable()
        {
            SetActions(false);
            Application.onBeforeRender -= OnBeforeRender;
            RestorePoke();
        }

        void OnDestroy()
        {
            aGrip?.Dispose(); aTrigger?.Dispose(); aTriggerTouch?.Dispose(); aThumbTouch?.Dispose();
            aPos?.Dispose(); aRot?.Dispose(); aTracked?.Dispose();
        }

        void SetActions(bool on)
        {
            if (aGrip == null) return;
            if (on) { aGrip.Enable(); aTrigger.Enable(); aTriggerTouch.Enable(); aThumbTouch.Enable(); aPos.Enable(); aRot.Enable(); aTracked.Enable(); }
            else { aGrip.Disable(); aTrigger.Disable(); aTriggerTouch.Disable(); aThumbTouch.Disable(); aPos.Disable(); aRot.Disable(); aTracked.Disable(); }
        }

        void RestorePoke()
        {
            if (poke != null && pokeOriginalAttach != null && poke.attachTransform == pokePoint)
                poke.attachTransform = pokeOriginalAttach;
        }

        // ------------------------------------------------------------------ tracked input

        /// <summary>Joint poses from XR Hands (local, XRHandSkeletonDriver layout: wrist in tracking space).</summary>
        public void ReceiveTrackedPoses(NativeArray<Pose> local)
        {
            int n = Mathf.Min(local.Length, PlayerHandJoints.Count);
            for (int i = 0; i < n; i++) trackedLocal[i] = local[i];
            trackedValid = true;
            trackedFrame = Time.frameCount;
            if (isActiveAndEnabled) Refresh(0f);
        }

        // ------------------------------------------------------------------ hold API (called by PlayerHandRig)

        public void BeginHold(XRGrabInteractable item, IXRSelectInteractor interactor)
        {
            if (item == null) return;
            holdItem = item;
            holdInteractor = interactor;
            holdSplint = item.GetComponent<SplintItem>();
            CurrentRule = lib.FindRule(holdSplint != null ? holdSplint.displayName : null, item.name,
                holdSplint != null ? holdSplint.role : (ItemRole?)null);
            solved = false;
            holdStart = Time.time;
            releaseActive = false;
            GripBlend = 0f;
            for (int i = 0; i < PlayerHandJoints.Count; i++) gripDelta[i] = outDelta[i];
        }

        public void EndHold(XRGrabInteractable item)
        {
            if (item == null || item != holdItem) return;
            releasePos = lastWristPos;
            releaseRot = lastWristRot;
            for (int i = 0; i < PlayerHandJoints.Count; i++) releaseDelta[i] = outDelta[i];
            releaseGripBlend = GripBlend;
            releaseActive = true;
            releaseTime = Time.time;
            releaseInteractor = holdInteractor;
            releaseWrap = holdSplint != null ? holdSplint.Wrap : null;
            releaseWraps = holdSplint != null && (holdSplint.role == ItemRole.Strap || holdSplint.role == ItemRole.Padding);
            wrapSeen = false;
            openUntil = releaseWraps ? 0.25f : 0.12f;
            lastTick = 0;
            WrapTicks = 0;
            holdItem = null;
            holdInteractor = null;
            holdSplint = null;
            debugHolding = false;
            solved = false;
            GripBlend = 0f;
        }

        /// <summary>Tooling: grabs an item right now at the current (or debug) wrist pose and solves the grip.</summary>
        public bool DebugHold(XRGrabInteractable item)
        {
            BeginHold(item, null);
            debugHolding = true;
            ComputeFreeWrist();
            TrySolve(true);
            solveTime = Time.time - grabBlendSeconds;      // fully blended
            Refresh(0f);
            return solved;
        }

        /// <summary>Tooling: the current wrist pose relative to the held item plus the finger deltas (left-hand
        /// space), for capturing an authored Fixed grip.</summary>
        public bool TryCaptureGrip(out Vector3 localPos, out Quaternion localRot, Quaternion[] leftDeltas)
        {
            localPos = Vector3.zero; localRot = Quaternion.identity;
            if (holdItem == null || joints[0] == null) return false;
            var t = holdItem.transform;
            localPos = t.InverseTransformPoint(joints[0].position);
            localRot = Quaternion.Inverse(t.rotation) * joints[0].rotation;
            if (leftDeltas != null)
                for (int i = 0; i < PlayerHandJoints.Count && i < leftDeltas.Length; i++)
                    leftDeltas[i] = isLeft ? outDelta[i] : PlayerHandJoints.Mirror(outDelta[i]);
            return true;
        }

        // ------------------------------------------------------------------ per frame

        void LateUpdate()
        {
            Refresh(Time.deltaTime);
        }

        void OnBeforeRender()
        {
            // controllers and grabbed items get their final pose for this frame in before-render: follow them
            if (CurrentMode != Mode.Hidden) Refresh(0f);
        }

        void Refresh(float dt)
        {
            if (!initialised || joints[0] == null) return;

            // ---- mode
            bool handTracked = trackingEvents != null && trackingEvents.handIsTracked && trackedValid;
            bool ctrlTracked = debugOverrideWrist || ControllerTracked();
            Mode mode = handTracked ? Mode.Tracked : ctrlTracked ? Mode.Controller : Mode.Hidden;
            if (mode != CurrentMode)
            {
                CurrentMode = mode;
                if (skin != null) skin.enabled = mode != Mode.Hidden;
                UpdatePokeAttach();
            }
            if (mode == Mode.Hidden)
            {
                if (holdItem != null && !holdItem.isSelected && !debugHolding) EndHold(holdItem);
                return;
            }

            // ---- inputs + source pose
            if (dt > 0f) ReadInputs(dt);
            ComputeFreeWrist();
            if (mode == Mode.Tracked)
            {
                for (int i = 1; i < PlayerHandJoints.Count; i++)
                    srcDelta[i] = Quaternion.Inverse(sk.bindRot[i]) * trackedLocal[i].rotation;
            }
            else
            {
                ControllerPose(srcDelta);
            }

            // ---- hold
            if (holdItem != null && (!holdItem.gameObject.activeInHierarchy || (!holdItem.isSelected && !debugHolding)))
                EndHold(holdItem);
            Vector3 wPos = freePos;
            Quaternion wRot = freeRot;
            float b = 0f;
            if (holdItem != null)
            {
                if (!solved) TrySolve(Time.time - holdStart > 0.6f);
                if (solved)
                {
                    float k = grabBlendSeconds > 0f ? Mathf.Clamp01((Time.time - solveTime) / grabBlendSeconds) : 1f;
                    b = k * k * (3f - 2f * k);
                    var t = holdItem.transform;
                    Vector3 hp = t.TransformPoint(heldLocalPos);
                    Quaternion hr = t.rotation * heldLocalRot;
                    wPos = Vector3.Lerp(freePos, hp, b);
                    wRot = Quaternion.Slerp(freeRot, hr, b);
                    for (int i = 1; i < PlayerHandJoints.Count; i++) outDelta[i] = Quaternion.Slerp(srcDelta[i], gripDelta[i], b);
                }
                else
                {
                    // waiting for a far-grabbed item to arrive: a relaxed closing hand
                    for (int i = 1; i < PlayerHandJoints.Count; i++) outDelta[i] = srcDelta[i];
                }
            }
            else if (releaseActive)
            {
                ReleasePose(ref wPos, ref wRot);
            }
            else
            {
                for (int i = 1; i < PlayerHandJoints.Count; i++) outDelta[i] = srcDelta[i];
            }
            GripBlend = b;

            // ---- apply
            lastWristPos = wPos;
            lastWristRot = wRot;
            joints[0].SetPositionAndRotation(wPos, wRot);
            bool trackedPos = mode == Mode.Tracked;
            for (int i = 1; i < PlayerHandJoints.Count; i++)
            {
                var j = joints[i];
                j.localRotation = sk.bindRot[i] * outDelta[i];
                if (trackedPos)
                {
                    Vector3 p = trackedLocal[i].position;
                    j.localPosition = b > 0f ? Vector3.Lerp(p, sk.bindPos[i], b) : p;
                }
                else j.localPosition = sk.bindPos[i];
            }
        }

        bool ControllerTracked()
        {
            if (aTracked != null && aTracked.controls.Count > 0) return aTracked.ReadValue<float>() > 0.5f;
            return aPos != null && aPos.controls.Count > 0;
        }

        void ReadInputs(float dt)
        {
            float tg, tt, ttch, th;
            if (debugOverrideInput)
            {
                tg = debugGrip; tt = debugTrigger; ttch = debugTrigger > 0.05f ? 1f : 0f; th = debugThumb;
            }
            else
            {
                tg = aGrip.ReadValue<float>();
                tt = aTrigger.ReadValue<float>();
                ttch = aTriggerTouch.ReadValue<float>();
                th = aThumbTouch.ReadValue<float>();
            }
            float pk = debugOverrideInput ? debugPoke : PokeTarget();
            float a = 1f - Mathf.Exp(-inputSharpness * dt);
            grip = Mathf.Lerp(grip, Mathf.Clamp01(tg), a);
            trigger = Mathf.Lerp(trigger, Mathf.Clamp01(tt), a);
            triggerTouch = Mathf.Lerp(triggerTouch, Mathf.Clamp01(ttch), a);
            thumbTouch = Mathf.Lerp(thumbTouch, Mathf.Clamp01(th), a);
            pokeW = Mathf.Lerp(pokeW, pk, 1f - Mathf.Exp(-inputSharpness * 0.7f * dt));
        }

        float PokeTarget()
        {
            if (poke == null || holdItem != null || CurrentMode != Mode.Controller) return 0f;
            if (poke.hasHover || poke.hasSelection) return 1f;
            if (poke.TryGetUIModel(out var model) && model.currentRaycast.isValid && model.currentRaycast.distance < 0.12f) return 1f;
            return 0f;
        }

        void ComputeFreeWrist()
        {
            if (debugOverrideWrist)
            {
                freePos = debugWristPosition;
                freeRot = debugWristRotation;
                return;
            }
            if (CurrentMode == Mode.Tracked)
            {
                var p = trackedLocal[0];
                if (space != null) { freePos = space.TransformPoint(p.position); freeRot = space.rotation * p.rotation; }
                else { freePos = p.position; freeRot = p.rotation; }
                return;
            }
            Vector3 gp;
            Quaternion gr;
            if (aPos != null && aPos.controls.Count > 0 && aRot.controls.Count > 0)
            {
                gp = aPos.ReadValue<Vector3>();
                gr = aRot.ReadValue<Quaternion>();
                if (gr.x == 0f && gr.y == 0f && gr.z == 0f && gr.w == 0f) gr = Quaternion.identity;
                if (space != null) { gp = space.TransformPoint(gp); gr = space.rotation * gr; }
            }
            else if (controller != null)
            {
                gp = controller.position;
                gr = controller.rotation;
            }
            else
            {
                gp = transform.position;
                gr = transform.rotation;
            }
            freeRot = gr * gripToWristRot;
            freePos = gp + gr * gripToWristPos;
        }

        void ControllerPose(Quaternion[] d)
        {
            var rest = lib.GetPose("Rest");
            var cgrip = lib.GetPose("ControllerGrip");
            var thumbDown = lib.GetPose("ThumbDown");
            var point = lib.GetPose("Point");
            bool l = isLeft;
            float idx = Mathf.Max(trigger, triggerTouch * 0.22f);
            for (int i = 1; i < PlayerHandJoints.Count; i++)
            {
                int f = PlayerHandJoints.FingerOf(i);
                Quaternion q = rest != null ? rest.Get(i, l) : Quaternion.identity;
                if (f == 1) q = Quaternion.Slerp(q, Get(cgrip, i, l), idx);
                else if (f >= 2) q = Quaternion.Slerp(q, Get(cgrip, i, l), grip);
                else if (f == 0)
                {
                    q = Quaternion.Slerp(q, Get(thumbDown, i, l), thumbTouch);
                    q = Quaternion.Slerp(q, Get(cgrip, i, l), grip * 0.55f);
                }
                if (pokeW > 0.001f) q = Quaternion.Slerp(q, Get(point, i, l), pokeW);
                d[i] = q;
            }
        }

        static Quaternion Get(PlayerHandPose p, int i, bool left) { return p != null ? p.Get(i, left) : Quaternion.identity; }

        void UpdatePokeAttach()
        {
            if (poke == null || !alignPokeToFingertip || pokePoint == null) return;
            if (CurrentMode == Mode.Controller)
            {
                if (pokeOriginalAttach == null) pokeOriginalAttach = poke.attachTransform;
                poke.attachTransform = pokePoint;
            }
            else RestorePoke();
        }

        // ------------------------------------------------------------------ grip solve

        readonly Quaternion[] solveTmp = new Quaternion[PlayerHandJoints.Count];

        void TrySolve(bool force)
        {
            if (holdItem == null) return;
            if (!PickShape(holdItem, freePos, freeRot, out var shape, out float distance)) { AcceptFallback(); return; }
            if (distance > snapReach && !force) return;        // far grab still travelling to the hand
            var rule = CurrentRule ?? PlayerHandPoseLibrary.AutoRule;
            Vector3 wp = freePos;
            Quaternion wr = freeRot;
            if (rule.style == GripStyle.Fixed && rule.fixedPose != null)
            {
                var t = holdItem.transform;
                Vector3 lp = rule.wristPosition;
                Quaternion lr = rule.wristRotation;
                if (rule.capturedOnLeft != isLeft) { lp = PlayerHandJoints.MirrorX(lp); lr = PlayerHandJoints.Mirror(lr); }
                wp = t.TransformPoint(lp);
                wr = t.rotation * lr;
                for (int i = 0; i < PlayerHandJoints.Count; i++)
                {
                    Quaternion q = rule.fixedPose.Get(i, true);
                    gripDelta[i] = isLeft ? q : PlayerHandJoints.Mirror(q);
                }
                CurrentGripStyle = GripStyle.Fixed;
            }
            else
            {
                GripStyle used = GripStyle.Auto;
                bool ok = false;
                if (distance <= snapReach) ok = PlayerHandGripSolver.Solve(sk, lib, rule, shape, freePos, freeRot, solveTmp, out wp, out wr, out used);
                if (!ok)
                {
                    // too far / too much turning: keep the wrist, still close the fingers onto the item
                    PlayerHandGripSolver.Solve(sk, lib, rule, shape, freePos, freeRot, solveTmp, out _, out _, out used);
                    wp = freePos; wr = freeRot;
                }
                for (int i = 0; i < PlayerHandJoints.Count; i++) gripDelta[i] = solveTmp[i];
                CurrentGripStyle = used;
                LastGripSnapped = ok;
            }
            var it = holdItem.transform;
            heldLocalPos = it.InverseTransformPoint(wp);
            heldLocalRot = Quaternion.Inverse(it.rotation) * wr;
            solved = true;
            solveTime = Time.time;
        }

        void AcceptFallback()
        {
            var fist = lib.GetPose("ControllerGrip");
            for (int i = 0; i < PlayerHandJoints.Count; i++) gripDelta[i] = Get(fist, i, isLeft);
            var it = holdItem.transform;
            heldLocalPos = it.InverseTransformPoint(freePos);
            heldLocalRot = Quaternion.Inverse(it.rotation) * freeRot;
            CurrentGripStyle = GripStyle.Auto;
            solved = true;
            solveTime = Time.time;
        }

        /// <summary>Collider of the item closest to the palm, as an analytic primitive (rule primitive applied).</summary>
        bool PickShape(XRGrabInteractable item, Vector3 wPos, Quaternion wRot, out GripShape shape, out float distance)
        {
            shape = default;
            distance = float.MaxValue;
            Vector3 palm = wPos + wRot * (sk.palmCenter + sk.palmar * sk.palmSurface);
            Collider best = null;
            float bestD = float.MaxValue;
            var cols = item.colliders;
            for (int i = 0; i < cols.Count; i++)
            {
                var c = cols[i];
                if (c == null || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy) continue;
                float d = (c.bounds.ClosestPoint(palm) - palm).sqrMagnitude;
                if (d < bestD) { bestD = d; best = c; }
            }
            if (best == null) return false;
            if (!GripShape.FromCollider(best, out shape)) return false;
            var rule = CurrentRule;
            if (rule != null && rule.primitive != GripPrimitive.FromCollider) shape = shape.As(rule.primitive);
            if (rule != null && rule.style == GripStyle.Pinch) ThinBand(item, ref shape);
            distance = Mathf.Max(0f, shape.Distance(palm));
            return true;
        }

        /// <summary>Strap colliders are generous boxes; pinch the visible band: thin the box to ~6 mm around the
        /// render mesh centre.</summary>
        static void ThinBand(XRGrabInteractable item, ref GripShape shape)
        {
            if (shape.kind != GripPrimitive.Box) return;
            Vector3 h = shape.half;
            int ti = h.x <= h.y && h.x <= h.z ? 0 : (h.y <= h.z ? 1 : 2);
            float t = ti == 0 ? h.x : ti == 1 ? h.y : h.z;
            const float band = 0.003f;
            if (t <= band) return;
            Vector3 axis = shape.rotation * (ti == 0 ? Vector3.right : ti == 1 ? Vector3.up : Vector3.forward);
            var r = item.GetComponentInChildren<MeshRenderer>();
            if (r != null)
            {
                float c = Vector3.Dot(r.bounds.center - shape.center, axis);
                // keep the centre inside the original box
                c = Mathf.Clamp(c, -(t - band), t - band);
                shape.center += axis * c;
            }
            if (ti == 0) h.x = band; else if (ti == 1) h.y = band; else h.z = band;
            shape.half = h;
        }

        // ------------------------------------------------------------------ release follow-through

        void ReleasePose(ref Vector3 wPos, ref Quaternion wRot)
        {
            float r = Time.time - releaseTime;
            // root: glide back from where the hand sat on the item to the controller
            float kr = releaseRootSeconds > 0f ? Mathf.Clamp01(r / releaseRootSeconds) : 1f;
            kr = kr * kr * (3f - 2f * kr);
            float stay = releaseGripBlend * (1f - kr);
            wPos = Vector3.Lerp(freePos, releasePos, stay);
            wRot = Quaternion.Slerp(freeRot, releaseRot, stay);

            // fingers: open follow-through (held open while a strap / pad wraps onto the arm)
            bool wrapping = releaseWrap != null && releaseWrap.isActiveAndEnabled && releaseWrap.IsActive && releaseWrap.IsAnimating;
            if (wrapping) wrapSeen = true;
            // keep the hand open while the wrap is (about to be) animating, then relax it
            if (releaseWraps && (wrapping || (!wrapSeen && r < 0.6f))) openUntil = Mathf.Min(Mathf.Max(openUntil, r), 1.8f);
            float holdOpen = openUntil;
            float openW;
            if (r <= holdOpen) openW = 1f;
            else
            {
                float k = Mathf.Clamp01((r - holdOpen) / Mathf.Max(0.01f, releaseOpenSeconds));
                openW = 1f - k * k * (3f - 2f * k);
            }
            var open = lib.GetPose("Open");
            float kIn = Mathf.Clamp01(r / 0.1f);
            kIn = kIn * kIn * (3f - 2f * kIn);
            for (int i = 1; i < PlayerHandJoints.Count; i++)
            {
                Quaternion target = Quaternion.Slerp(srcDelta[i], Get(open, i, isLeft), openW * 0.85f);
                outDelta[i] = Quaternion.Slerp(releaseDelta[i], target, kIn);
            }

            if (wrapping) WrapHaptics();
            if (r > holdOpen + releaseOpenSeconds && !wrapping) releaseActive = false;
        }

        void WrapHaptics()
        {
            var w = releaseWrap;
            float total = Mathf.Max(0.05f, w.wrapSeconds);
            float p = Mathf.Clamp01(w.AnimationTime / total);
            int steps = w.shape == SplintWrap.Shape.Sheet ? 3 : Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(0.5f, w.turns) * 4f), 2, 12);
            int tick = Mathf.FloorToInt(p * steps + 0.0001f);
            if (tick > lastTick && tick <= steps)
            {
                lastTick = tick;
                WrapTicks++;
                float amp = wrapHapticAmplitude * (0.55f + 0.45f * p) * (w.shape == SplintWrap.Shape.Sheet ? 0.7f : 1f);
                if (releaseInteractor != null) Feedback.Haptic(releaseInteractor, amp, 0.014f);
                else Feedback.Haptic(isLeft ? HapticHand.Left : HapticHand.Right, amp, 0.014f);
            }
        }
    }
}
