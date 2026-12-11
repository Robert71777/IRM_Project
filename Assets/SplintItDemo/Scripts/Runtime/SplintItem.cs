using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace SplintIt
{
    /// <summary>One grabbable everyday object. Colliders live on the root (plus an optional disabled
    /// "WrappedCollider" child used while wrapped); the root holds the Rigidbody, XRGrabInteractable and this
    /// component; the visible mesh is in child "Model".
    ///
    /// Cosmetic extras (never change gameplay state or timing):
    ///  - follows the injured forearm while placed on it (AttachToArm), so the splint stays on a moving arm;
    ///  - a short arc tween of the visual children after SnapTo / ReturnTo (the root itself teleports instantly);
    ///  - SetWrapped drives SplintWrap (bending strap / draped padding), falling back to the rigid band.</summary>
    [DefaultExecutionOrder(190)]
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(XRGrabInteractable))]
    public class SplintItem : MonoBehaviour
    {
        [Header("Identity")]
        public string displayName = "Item";
        public ItemRole role = ItemRole.Distractor;
        [TextArea] public string whyGood = "";
        [TextArea] public string whyNotSuitable = "";

        [Tooltip("Local axis running along the object's length (used for orientation checks).")]
        public Vector3 lengthAxis = Vector3.forward;
        public float length = 0.4f;

        [Header("Visuals")]
        public GameObject hintMarker;       // floating arrow, shown by Guided mode
        public GameObject wrappedVisual;    // straps only: rigid fallback band around the arm
        public Renderer[] looseRenderers;   // hidden while wrapped

        [Header("Feel")]
        [Tooltip("Seconds the visual takes to glide into a snapped / returned pose (cosmetic only).")]
        public float snapTweenSeconds = 0.18f;

        public ItemState State { get; set; } = ItemState.Available;
        public PlacementZone CurrentZone { get; set; }
        public int PlacementToken { get; private set; }
        public bool IsHeld { get; private set; }

        /// <summary>Interactor currently holding the item (null when not held).</summary>
        public IXRSelectInteractor Holder { get; private set; }
        /// <summary>Last interactor that held the item (kept after release, for targeted haptics).</summary>
        public IXRSelectInteractor LastInteractor { get; private set; }
        /// <summary>Forearm the item is currently attached to (null when not placed on an arm).</summary>
        public ForearmFrame FollowFrame { get; private set; }
        public bool IsWrapped => wrapShown || bandShown;

        public System.Action<SplintItem> Released;
        public System.Action<SplintItem> PickedUp;

        /// <summary>Raised when the item has been snapped onto an arm zone (audio / haptics hook).</summary>
        public event Action<SplintItem, PlacementZone> Snapped;
        /// <summary>Raised when the wrap / drape animation finished (knot or buckle in place).</summary>
        public event Action<SplintItem> WrapCompleted;
        /// <summary>Static versions so one listener can hear every item.</summary>
        public static event Action<SplintItem, PlacementZone> AnySnapped;
        public static event Action<SplintItem> AnyWrapCompleted;

        Rigidbody rb;
        XRGrabInteractable grab;
        SplintWrap wrap;
        Vector3 startPos;
        Quaternion startRot;
        RigidbodyInterpolation defaultInterpolation = RigidbodyInterpolation.Interpolate;
        Collider[] ownColliders;
        bool wrapShown, bandShown;

        // arm following (pose relative to the ForearmFrame)
        Vector3 followPos;
        Quaternion followRot = Quaternion.identity;

        // visual tween
        Transform[] visuals;
        Vector3[] visualPos;
        Quaternion[] visualRot;
        bool tweening;
        float tweenTime;
        Vector3 tweenFromPos, lastVisualPos;
        Quaternion tweenFromRot = Quaternion.identity, lastVisualRot = Quaternion.identity;

        Rigidbody Body { get { if (rb == null) rb = GetComponent<Rigidbody>(); return rb; } }
        XRGrabInteractable Grab { get { if (grab == null) grab = GetComponent<XRGrabInteractable>(); return grab; } }
        public SplintWrap Wrap { get { if (wrap == null) wrap = GetComponent<SplintWrap>(); return wrap; } }

        void Awake()
        {
            rb = GetComponent<Rigidbody>();
            grab = GetComponent<XRGrabInteractable>();
            wrap = GetComponent<SplintWrap>();
            startPos = transform.position;
            startRot = transform.rotation;
            if (rb != null) defaultInterpolation = rb.interpolation;

            grab.throwOnDetach = false;   // placing should never fling the object
            grab.selectEntered.AddListener(OnSelectEntered);
            grab.selectExited.AddListener(OnSelectExited);

            CacheColliders();
            CacheVisuals();
            SetHint(false);
            if (wrappedVisual != null) wrappedVisual.SetActive(false);
        }

        void OnDestroy()
        {
            if (grab != null)
            {
                grab.selectEntered.RemoveListener(OnSelectEntered);
                grab.selectExited.RemoveListener(OnSelectExited);
            }
        }

        void CacheColliders()
        {
            var all = GetComponentsInChildren<Collider>(true);
            int n = 0;
            for (int i = 0; i < all.Length; i++) if (all[i] != null) n++;
            ownColliders = new Collider[n];
            n = 0;
            for (int i = 0; i < all.Length; i++) if (all[i] != null) ownColliders[n++] = all[i];
        }

        void CacheVisuals()
        {
            int n = 0;
            for (int i = 0; i < transform.childCount; i++) if (IsTweenable(transform.GetChild(i))) n++;
            visuals = new Transform[n];
            visualPos = new Vector3[n];
            visualRot = new Quaternion[n];
            n = 0;
            for (int i = 0; i < transform.childCount; i++)
            {
                var c = transform.GetChild(i);
                if (!IsTweenable(c)) continue;
                visuals[n] = c;
                visualPos[n] = c.localPosition;
                visualRot[n] = c.localRotation;
                n++;
            }
        }

        bool IsTweenable(Transform c)
        {
            if (hintMarker != null && c == hintMarker.transform) return false;
            if (wrappedVisual != null && c == wrappedVisual.transform) return false;
            return c.GetComponentInChildren<Collider>(true) == null;   // never move colliders
        }

        // ------------------------------------------------------------------ grab / release

        void OnSelectEntered(SelectEnterEventArgs args)
        {
            var who = args != null ? args.interactorObject : null;
            Holder = who;
            if (who != null) LastInteractor = who;
            if (IsHeld) return;           // second hand joining a two-handed grab
            OnGrab();
        }

        void OnSelectExited(SelectExitEventArgs args)
        {
            var leaving = args != null ? args.interactorObject : null;
            // two-handed grab: one hand let go but the other still holds it - not a release
            var g = Grab;
            if (g != null)
            {
                var list = g.interactorsSelecting;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && list[i] != leaving)
                    {
                        Holder = list[i];
                        return;
                    }
                }
            }
            Holder = null;
            if (!IsHeld) return;
            OnRelease();
        }

        void OnGrab()
        {
            IsHeld = true;
            PlacementToken++;                         // cancels any wrapping in progress
            EndTween();
            SetWrapped(false);                        // restores the loose colliders before un-ignoring them
            DetachFromArm();
            if (CurrentZone != null) CurrentZone.Remove(this);
            State = ItemState.Grabbed;
            SetHint(false);
            PickedUp?.Invoke(this);
        }

        void OnRelease()
        {
            IsHeld = false;
            // XRI restores the pre-grab interpolation (None while it sat on the arm): use the authored one again
            if (Body != null) Body.interpolation = defaultInterpolation;
            Released?.Invoke(this);
        }

        public void SetInteractable(bool on) { if (Grab != null) Grab.enabled = on; }

        public void SetKinematic(bool kinematic)
        {
            if (Body == null) return;
            rb.isKinematic = kinematic;
            if (!kinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        }

        public void Stabilize()
        {
            if (Body != null && !rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        }

        public void SnapTo(Vector3 position, Quaternion rotation)
        {
            DetachFromArm();
            BeginTween();
            SetKinematic(true);
            Teleport(position, rotation);
        }

        void Teleport(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
            if (Body == null) return;
            rb.position = position;
            rb.rotation = rotation;
        }

        /// <summary>Rotates so the long axis matches worldDir (either direction counts).</summary>
        public void AlignLengthTo(Vector3 worldDir)
        {
            Vector3 current = transform.TransformDirection(lengthAxis);
            if (Vector3.Dot(current, worldDir) < 0f) worldDir = -worldDir;
            transform.rotation = Quaternion.FromToRotation(current, worldDir) * transform.rotation;
        }

        /// <summary>Back to a supply-table spot, in the item's authored resting orientation, then physics.</summary>
        public void ReturnTo(Vector3 position)
        {
            PlacementToken++;
            SetWrapped(false);
            DetachFromArm();
            if (CurrentZone != null) CurrentZone.Remove(this);
            BeginTween();
            SetKinematic(true);
            Teleport(position, startRot);
            SetKinematic(false);
            if (Body != null) rb.interpolation = defaultInterpolation;
            State = ItemState.Available;
        }

        public void ResetToStart()
        {
            PlacementToken++;
            EndTween();
            SetWrapped(false);
            DetachFromArm();
            if (CurrentZone != null) CurrentZone.Remove(this);
            SetKinematic(true);
            Teleport(startPos, startRot);
            SetKinematic(false);
            if (Body != null) rb.interpolation = defaultInterpolation;
            State = ItemState.Available;
            SetHint(false);
        }

        // ------------------------------------------------------------------ wrapping

        /// <summary>Wrapped look on the arm: SplintWrap's bending strap / draped padding when the zone has a
        /// ForearmFrame, otherwise the rigid fallback band. Cosmetic only.</summary>
        public void SetWrapped(bool on)
        {
            if (on)
            {
                if (wrapShown || bandShown) SetWrapped(false);
                var w = Wrap;
                if (w != null && w.Begin(CurrentZone))
                {
                    wrapShown = true;
                    if (wrappedVisual != null) wrappedVisual.SetActive(false);
                    SetLooseVisible(false);
                    return;
                }
                if (wrappedVisual == null) return;
                wrappedVisual.SetActive(true);
                bandShown = true;
                SetLooseVisible(false);
                return;
            }

            if (wrapShown && Wrap != null) Wrap.Clear();
            if (wrappedVisual != null) wrappedVisual.SetActive(false);
            if (wrapShown || bandShown) SetLooseVisible(true);
            wrapShown = bandShown = false;
        }

        void SetLooseVisible(bool visible)
        {
            if (looseRenderers == null) return;
            foreach (var r in looseRenderers) if (r != null) r.enabled = visible;
        }

        /// <summary>The material set the wrap mesh borrows (first loose renderer).</summary>
        public Material[] WrapMaterials()
        {
            if (looseRenderers != null)
                foreach (var r in looseRenderers)
                    if (r != null && r.sharedMaterials != null && r.sharedMaterials.Length > 0) return r.sharedMaterials;
            var any = GetComponentInChildren<MeshRenderer>(true);
            return any != null ? any.sharedMaterials : null;
        }

        public void NotifySnapped(PlacementZone zone)
        {
            Snapped?.Invoke(this, zone);
            AnySnapped?.Invoke(this, zone);
        }

        public void NotifyWrapCompleted()
        {
            WrapCompleted?.Invoke(this);
            AnyWrapCompleted?.Invoke(this);
        }

        public void SetHint(bool on) { if (hintMarker != null) hintMarker.SetActive(on); }

        // ------------------------------------------------------------------ following the arm

        /// <summary>Keeps the item's current pose relative to the forearm frame from now on (until grabbed or
        /// returned). Kinematic, interpolation off, no collisions with the character it is attached to.</summary>
        public bool AttachToArm(ForearmFrame frame)
        {
            DetachFromArm();
            if (frame == null || !frame.TryGetFrame(out var o, out var r, out _)) return false;
            Quaternion inv = Quaternion.Inverse(r);
            followPos = inv * (transform.position - o);
            followRot = inv * transform.rotation;
            FollowFrame = frame;
            if (Body != null)
            {
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.None;   // we move it every LateUpdate
            }
            IgnoreArmCollisions(true);
            return true;
        }

        public void DetachFromArm()
        {
            if (FollowFrame == null) return;
            IgnoreArmCollisions(false);
            FollowFrame = null;
        }

        /// <summary>Re-applies the arm collision filter after colliders were swapped (wrapped collider on/off).</summary>
        public void RefreshArmCollisions()
        {
            if (FollowFrame != null) IgnoreArmCollisions(true);
        }

        void IgnoreArmCollisions(bool ignore)
        {
            var frame = FollowFrame;
            if (frame == null || ownColliders == null) return;
            var arm = frame.ArmColliders;
            if (arm == null) return;
            for (int i = 0; i < ownColliders.Length; i++)
            {
                var a = ownColliders[i];
                if (!Usable(a)) continue;
                for (int j = 0; j < arm.Length; j++)
                {
                    var b = arm[j];
                    if (!Usable(b)) continue;
                    Physics.IgnoreCollision(a, b, ignore);
                }
            }
        }

        static bool Usable(Collider c) { return c != null && c.enabled && c.gameObject.activeInHierarchy; }

        void LateUpdate()
        {
            if (!IsHeld && FollowFrame != null && FollowFrame.TryGetFrame(out var o, out var r, out _))
                transform.SetPositionAndRotation(o + r * followPos, r * followRot);
            UpdateTween();
        }

        // ------------------------------------------------------------------ cosmetic snap tween

        void BeginTween()
        {
            if (visuals == null || visuals.Length == 0 || snapTweenSeconds <= 0f || !isActiveAndEnabled) return;
            if (tweening) { tweenFromPos = lastVisualPos; tweenFromRot = lastVisualRot; }
            else { tweenFromPos = transform.position; tweenFromRot = transform.rotation; }
            tweenTime = 0f;
            tweening = true;
        }

        void UpdateTween()
        {
            if (!tweening) return;
            if (IsHeld) { EndTween(); return; }
            tweenTime += Time.deltaTime;
            float a = Mathf.Clamp01(tweenTime / snapTweenSeconds);
            Vector3 target = transform.position;
            Quaternion targetRot = transform.rotation;
            float dist = Vector3.Distance(tweenFromPos, target);
            if (a >= 1f || (dist < 0.002f && Quaternion.Angle(tweenFromRot, targetRot) < 1f)) { EndTween(); return; }

            float k = a * a * (3f - 2f * a);
            float arc = Mathf.Min(0.12f, dist * 0.35f);
            Vector3 p = Vector3.Lerp(tweenFromPos, target, k) + Vector3.up * (Mathf.Sin(a * Mathf.PI) * arc);
            Quaternion q = Quaternion.Slerp(tweenFromRot, targetRot, k);
            lastVisualPos = p;
            lastVisualRot = q;
            Vector3 s = transform.lossyScale;
            for (int i = 0; i < visuals.Length; i++)
            {
                if (visuals[i] == null) continue;
                visuals[i].SetPositionAndRotation(p + q * Vector3.Scale(s, visualPos[i]), q * visualRot[i]);
            }
        }

        void EndTween()
        {
            if (!tweening) return;
            tweening = false;
            if (visuals == null) return;
            for (int i = 0; i < visuals.Length; i++)
                if (visuals[i] != null) visuals[i].SetLocalPositionAndRotation(visualPos[i], visualRot[i]);
        }

        void OnDisable() { EndTween(); }

        // ------------------------------------------------------------------ resting height

        /// <summary>Height of the root above its lowest collider point if it were rotated to `rotation`
        /// (used to rest items on a table without sinking or floating).</summary>
        public float BottomOffset(Quaternion rotation)
        {
            if (ownColliders == null) CacheColliders();
            Matrix4x4 toRoot = transform.worldToLocalMatrix;
            Matrix4x4 rot = Matrix4x4.Rotate(rotation);
            float minY = float.MaxValue;
            var w = Wrap;
            var wrapped = w != null ? w.wrappedCollider : null;
            for (int i = 0; i < ownColliders.Length; i++)
            {
                var c = ownColliders[i];
                if (c == null || c.isTrigger || c == wrapped) continue;
                Matrix4x4 m = rot * (toRoot * c.transform.localToWorldMatrix);
                Vector3 ls = c.transform.lossyScale;
                float sMax = Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z)));
                if (c is BoxCollider box)
                {
                    Vector3 h = box.size * 0.5f;
                    for (int k = 0; k < 8; k++)
                    {
                        Vector3 corner = box.center + new Vector3((k & 1) == 0 ? -h.x : h.x, (k & 2) == 0 ? -h.y : h.y, (k & 4) == 0 ? -h.z : h.z);
                        minY = Mathf.Min(minY, m.MultiplyPoint3x4(corner).y);
                    }
                }
                else if (c is SphereCollider sph)
                {
                    minY = Mathf.Min(minY, m.MultiplyPoint3x4(sph.center).y - sph.radius * sMax);
                }
                else if (c is CapsuleCollider cap)
                {
                    Vector3 ax = cap.direction == 0 ? Vector3.right : (cap.direction == 1 ? Vector3.up : Vector3.forward);
                    float half = Mathf.Max(0f, cap.height * 0.5f - cap.radius);
                    float y0 = m.MultiplyPoint3x4(cap.center + ax * half).y;
                    float y1 = m.MultiplyPoint3x4(cap.center - ax * half).y;
                    minY = Mathf.Min(minY, Mathf.Min(y0, y1) - cap.radius * sMax);
                }
            }
            return minY == float.MaxValue ? 0f : -minY;
        }
    }
}
