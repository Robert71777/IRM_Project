using System.Collections.Generic;
using UnityEngine;

namespace SplintIt
{
    /// <summary>A moving coordinate frame on the injured forearm. Placed splint items, the placement zones and the
    /// wrapped strap / padding meshes are all stored relative to this frame, so they follow the arm when it moves
    /// (idle animation, the friend collapsing on Retry, the relieved animation).
    ///
    /// Frame: origin at the elbow, +Z from elbow to wrist, +Y "up" rolled with the forearm bone (a world-up captured
    /// once in the bone's local space), +X = Y x Z. Works with a humanoid Animator (RightLowerArm / RightHand bones)
    /// or with explicit transforms (gray primitive NPC, tutorial training arm).
    ///
    /// Purely cosmetic / spatial: no gameplay state lives here.</summary>
    [DisallowMultipleComponent]
    public class ForearmFrame : MonoBehaviour
    {
        [Header("Bones (explicit transforms win; otherwise the humanoid Animator's right forearm)")]
        public Animator animator;
        [Tooltip("Elbow end of the forearm. Empty = Animator RightLowerArm bone.")]
        public Transform elbow;
        [Tooltip("Wrist end of the forearm. Empty = Animator RightHand bone.")]
        public Transform wrist;

        [Header("Thickness")]
        [Tooltip("Collider whose radius is the forearm radius. Empty = first capsule on / directly under the elbow bone (the ragdoll's RagdollCollider).")]
        public Collider radiusSource;
        [Tooltip("Used when no collider can be found.")]
        public float fallbackRadius = 0.04f;
        [Tooltip("Radius multiplier at the elbow end (t = 0).")]
        public float elbowScale = 1f;
        [Tooltip("Radius multiplier at the wrist end (t = 1).")]
        public float wristScale = 1f;

        Transform e, w;
        bool animatorSearched;
        Vector3 bindLocalUp;
        bool hasUp;
        float radius = -1f;
        Collider[] armColliders;
        PlacementZone[] zones;

        [Header("Skin profile (baked by the scene builder)")]
        [Tooltip("Skinned forearm radius per (z bin, angle bin), angles measured from skinRefLocal. Baked in the editor by BakeSkinProfile so nothing reads mesh data at runtime. Empty = tapered collider radius.")]
        [HideInInspector] public float[] skinProfile;
        [Tooltip("Elbow-bone-local direction the skin profile's angle 0 points at.")]
        public Vector3 skinRefLocal = Vector3.up;

        public const int SurfaceZBins = 8, SurfaceAngleBins = 16;   // the character's forearm is low-poly (~100 vertices)
        float skinAngle;
        bool skinAngleValid;

        public Transform Elbow { get { Resolve(); return e; } }
        public Transform Wrist { get { Resolve(); return w; } }
        public bool IsValid => Resolve();

        bool Resolve()
        {
            if (e != null && w != null) return true;
            e = elbow;
            w = wrist;
            if (e == null || w == null)
            {
                if (animator == null && !animatorSearched)
                {
                    animatorSearched = true;
                    animator = GetComponentInChildren<Animator>(true);
                }
                if (animator != null && animator.isHuman && animator.avatar != null)
                {
                    if (e == null) e = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                    if (w == null) w = animator.GetBoneTransform(HumanBodyBones.RightHand);
                }
            }
            return e != null && w != null;
        }

        /// <summary>Current world pose of the frame. False when the bones are missing or degenerate.</summary>
        public bool TryGetFrame(out Vector3 origin, out Quaternion rotation, out float length)
        {
            origin = Vector3.zero;
            rotation = Quaternion.identity;
            length = 0f;
            if (!Resolve()) return false;

            Vector3 a = e.position;
            Vector3 axis = w.position - a;
            length = axis.magnitude;
            if (length < 1e-4f) return false;
            if (!hasUp) CaptureUpInternal(Vector3.up);

            rotation = FrameRotation(axis / length, e.TransformDirection(bindLocalUp), e.up, e.right);
            origin = a;
            return true;
        }

        /// <summary>Re-captures the roll of the frame: "up" becomes the world up (projected off the forearm) in the
        /// arm's current pose, stored in the elbow bone's local space so it rolls with the bone afterwards.
        /// Called by ArmZoneAligner when the arm reaches its splinting pose.</summary>
        public void CaptureUp() { CaptureUp(Vector3.up); }

        public void CaptureUp(Vector3 worldUp)
        {
            CaptureUpInternal(worldUp);
        }

        void CaptureUpInternal(Vector3 worldUp)
        {
            if (!Resolve()) return;
            Vector3 axis = w.position - e.position;
            if (axis.sqrMagnitude < 1e-8f) return;
            Vector3 up = Vector3.ProjectOnPlane(worldUp, axis);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(transform.forward, axis);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(e.up, axis);
            if (up.sqrMagnitude < 1e-6f) return;
            bindLocalUp = e.InverseTransformDirection(up.normalized);
            hasUp = true;
            skinAngleValid = false;
        }

        /// <summary>Forgets cached radius / colliders / zones (e.g. after the ragdoll rebuilt its colliders).</summary>
        public void Refresh()
        {
            radius = -1f;
            armColliders = null;
            zones = null;
            skinAngleValid = false;
        }

        /// <summary>True when a skin profile was baked from the character's skinned mesh.</summary>
        public bool HasMeasuredSurface => skinProfile != null && skinProfile.Length == SurfaceZBins * SurfaceAngleBins;

        /// <summary>Distance from the forearm axis to the skin at t (0 = elbow, 1 = wrist) and angle theta (radians,
        /// from frame +Y towards +X). Measured from the skinned mesh when there is one, otherwise the tapered
        /// collider radius.</summary>
        public float SurfaceRadius(float t, float theta)
        {
            if (!HasMeasuredSurface) return RadiusAt(t);
            float[] surface = skinProfile;
            theta -= SkinAngle();
            float zf = Mathf.Clamp01(t) * (SurfaceZBins - 1);
            int z0 = Mathf.Min(SurfaceZBins - 2, Mathf.FloorToInt(zf));
            float fz = zf - z0;
            float af = Mathf.Repeat(theta, Mathf.PI * 2f) / (Mathf.PI * 2f) * SurfaceAngleBins;
            int a0 = Mathf.FloorToInt(af) % SurfaceAngleBins;
            float fa = af - Mathf.Floor(af);
            int a1 = (a0 + 1) % SurfaceAngleBins;
            float r0 = Mathf.Lerp(surface[z0 * SurfaceAngleBins + a0], surface[z0 * SurfaceAngleBins + a1], fa);
            float r1 = Mathf.Lerp(surface[(z0 + 1) * SurfaceAngleBins + a0], surface[(z0 + 1) * SurfaceAngleBins + a1], fa);
            return Mathf.Lerp(r0, r1, fz);
        }

        /// <summary>Angle (radians, from frame +Y towards +X) at which the baked profile's reference direction lies
        /// in the current frame. The profile rides on the elbow bone, so this only changes when the frame's roll is
        /// re-captured.</summary>
        float SkinAngle()
        {
            if (skinAngleValid) return skinAngle;
            skinAngle = 0f;
            if (Resolve())
            {
                if (!hasUp) CaptureUpInternal(Vector3.up);
                Vector3 fwd = (w.position - e.position).normalized;
                Vector3 up = Vector3.ProjectOnPlane(e.TransformDirection(bindLocalUp), fwd).normalized;
                Vector3 x = Vector3.Cross(up, fwd);
                Vector3 rf = e.TransformDirection(skinRefLocal);
                skinAngle = Mathf.Atan2(Vector3.Dot(rf, x), Vector3.Dot(rf, up));
            }
            skinAngleValid = true;
            return skinAngle;
        }

        /// <summary>Editor / build time (the scene builder calls this): measures the skinned forearm by baking every
        /// skinned mesh that uses the forearm bone twice (once with the bone nudged sideways) to find the vertices
        /// that ride on the forearm without bone weights, records the outermost skin radius per (z, angle) bin and
        /// stores it in skinProfile, relative to the elbow bone. Nothing is read from meshes at runtime.
        /// Returns false (profile cleared) when there is no usable skinned mesh.</summary>
        public bool BakeSkinProfile()
        {
            skinProfile = null;
            skinAngleValid = false;
            hasUp = false;
            if (!Resolve() || !TryGetFrame(out var o, out var r, out var len)) return false;
            Transform root = animator != null ? animator.transform : transform;
            var smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (smrs.Length == 0) return false;

            int Z = SurfaceZBins, A = SurfaceAngleBins;
            var maxR = new float[Z * A];
            for (int i = 0; i < maxR.Length; i++) maxR[i] = -1f;
            Quaternion inv = Quaternion.Inverse(r);
            const float nudge = 0.04f;
            Vector3 push = r * Vector3.right * nudge;
            float rLimit = 0.065f;                          // a forearm is at most ~5 cm thick
            var a = new Mesh();
            var b = new Mesh();
            try
            {
                foreach (var smr in smrs)
                {
                    if (smr == null || smr.sharedMesh == null || smr.bones == null || System.Array.IndexOf(smr.bones, e) < 0) continue;
                    smr.BakeMesh(a, true);
                    Vector3 keep = e.position;
                    e.position = keep + push;
                    smr.BakeMesh(b, true);
                    e.position = keep;
                    var va = a.vertices;
                    var vb = b.vertices;
                    if (va.Length != vb.Length) continue;
                    // Calibrate baked-mesh space against the world: vertices fully on the forearm moved by exactly
                    // the nudge, so the largest baked displacement gives the scale (robust to however BakeMesh
                    // treats parent / model scaling).
                    float dmax = 0f;
                    for (int i = 0; i < va.Length; i++) dmax = Mathf.Max(dmax, (vb[i] - va[i]).sqrMagnitude);
                    dmax = Mathf.Sqrt(dmax);
                    if (dmax < 1e-6f) continue;
                    float toWorld = nudge / dmax;
                    Vector3 sp = smr.transform.position;
                    Quaternion sr = smr.transform.rotation;
                    for (int i = 0; i < va.Length; i++)
                    {
                        if ((vb[i] - va[i]).sqrMagnitude < (0.6f * dmax) * (0.6f * dmax)) continue;   // not on the forearm
                        Vector3 p = inv * (sp + sr * (va[i] * toWorld) - o);
                        if (p.z < -0.01f || p.z > len + 0.005f) continue;
                        float rr = Mathf.Sqrt(p.x * p.x + p.y * p.y);
                        if (rr > rLimit) continue;
                        int zi = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(p.z / len) * (Z - 1)), 0, Z - 1);
                        int ai = Mathf.FloorToInt(Mathf.Repeat(Mathf.Atan2(p.x, p.y), Mathf.PI * 2f) / (Mathf.PI * 2f) * A) % A;
                        int k = zi * A + ai;
                        if (rr > maxR[k]) maxR[k] = rr;
                    }
                }
            }
            finally
            {
                if (Application.isPlaying) { Destroy(a); Destroy(b); }
                else { DestroyImmediate(a); DestroyImmediate(b); }
            }

            // fill empty bins around each ring, then empty rings from their neighbours
            int filledRings = 0;
            for (int z = 0; z < Z; z++)
                if (FillRing(maxR, z * A, A)) filledRings++;
            if (filledRings == 0) return false;
            for (int pass = 0; pass < Z; pass++)
                for (int z = 0; z < Z; z++)
                {
                    if (maxR[z * A] >= 0f) continue;
                    int src = z > 0 && maxR[(z - 1) * A] >= 0f ? z - 1 : (z < Z - 1 && maxR[(z + 1) * A] >= 0f ? z + 1 : -1);
                    if (src >= 0) System.Array.Copy(maxR, src * A, maxR, z * A, A);
                }
            // light smoothing around each ring
            var tmp = new float[A];
            for (int z = 0; z < Z; z++)
            {
                for (int i = 0; i < A; i++)
                    tmp[i] = 0.25f * maxR[z * A + (i + A - 1) % A] + 0.5f * maxR[z * A + i] + 0.25f * maxR[z * A + (i + 1) % A];
                System.Array.Copy(tmp, 0, maxR, z * A, A);
            }
            // sanity: the measured forearm must be in the same ballpark as the collider
            float sum = 0f;
            for (int i = 0; i < maxR.Length; i++) sum += maxR[i];
            float mean = sum / maxR.Length;
            if (mean < 0.012f || mean > 0.07f || mean > Radius * 2f) return false;   // a forearm is 2.5-5 cm thick
            skinProfile = maxR;
            skinRefLocal = bindLocalUp;      // angle 0 of the profile = the frame's up at bake time, in bone space
            skinAngleValid = false;
            return true;
        }

        static bool FillRing(float[] v, int start, int n)
        {
            int first = -1;
            for (int i = 0; i < n; i++) if (v[start + i] >= 0f) { first = i; break; }
            if (first < 0) return false;
            for (int step = 0; step < n; step++)
            {
                int i = (first + step) % n;
                if (v[start + i] >= 0f) continue;
                int lo = i, hi = i, dl = 0, dh = 0;
                while (v[start + lo] < 0f) { lo = (lo + n - 1) % n; dl++; }
                while (v[start + hi] < 0f) { hi = (hi + 1) % n; dh++; }
                v[start + i] = Mathf.Lerp(v[start + lo], v[start + hi], dl / (float)(dl + dh));
            }
            return true;
        }

        /// <summary>Mid-forearm radius in metres (lazily read from the forearm capsule; fallback 0.04).</summary>
        public float Radius
        {
            get
            {
                if (radius > 0f) return radius;
                float r = ComputeRadius();
                if (r > 0f) { radius = r; return r; }
                return Mathf.Max(0.005f, fallbackRadius);   // not cached: the collider may appear later
            }
        }

        /// <summary>Radius at t (0 = elbow, 1 = wrist), tapering by elbowScale / wristScale.</summary>
        public float RadiusAt(float t) { return TaperedRadius(Radius, t, elbowScale, wristScale); }

        public static float TaperedRadius(float baseRadius, float t, float elbowScale, float wristScale)
        {
            return baseRadius * Mathf.Lerp(elbowScale, wristScale, Mathf.Clamp01(t));
        }

        /// <summary>Frame rotation from a forearm direction and an "up" hint; falls back to the other hints when the
        /// up hint is parallel to the forearm. Result: forward = forward, up = hint projected off forward.</summary>
        public static Quaternion FrameRotation(Vector3 forward, Vector3 upHint, Vector3 fallbackA, Vector3 fallbackB)
        {
            if (forward.sqrMagnitude < 1e-10f) return Quaternion.identity;
            forward.Normalize();
            Vector3 up = Vector3.ProjectOnPlane(upHint, forward);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(fallbackA, forward);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(fallbackB, forward);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.up, forward);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.right, forward);
            return Quaternion.LookRotation(forward, up.normalized);
        }

        float ComputeRadius()
        {
            if (!Resolve()) return -1f;
            Vector3 axis = (w.position - e.position);
            if (axis.sqrMagnitude < 1e-8f) return -1f;
            axis.Normalize();

            Collider c = radiusSource;
            if (c == null) c = FindForearmCapsule(axis);
            if (c == null) return -1f;
            float r = WorldRadius(c, axis);
            return (r > 0.008f && r < 0.2f) ? r : -1f;
        }

        Collider FindForearmCapsule(Vector3 axis)
        {
            CapsuleCollider best = null;
            float bestDot = 0.5f;
            Consider(e.GetComponent<CapsuleCollider>(), axis, ref best, ref bestDot);
            for (int i = 0; i < e.childCount; i++)
                Consider(e.GetChild(i).GetComponent<CapsuleCollider>(), axis, ref best, ref bestDot);
            return best;
        }

        static void Consider(CapsuleCollider c, Vector3 axis, ref CapsuleCollider best, ref float bestDot)
        {
            if (c == null || c.isTrigger) return;
            float d = Mathf.Abs(Vector3.Dot(CapsuleAxis(c), axis));
            if (d > bestDot) { bestDot = d; best = c; }
        }

        static Vector3 CapsuleAxis(CapsuleCollider c)
        {
            var t = c.transform;
            switch (c.direction)
            {
                case 0: return t.right;
                case 1: return t.up;
                default: return t.forward;
            }
        }

        /// <summary>World-space cross-section radius of a collider (capsule / sphere / box).</summary>
        public static float WorldRadius(Collider c, Vector3 axis)
        {
            if (c == null) return -1f;
            Vector3 s = c.transform.lossyScale;
            s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
            var cap = c as CapsuleCollider;
            if (cap != null)
            {
                float k;
                switch (cap.direction)
                {
                    case 0: k = Mathf.Max(s.y, s.z); break;
                    case 1: k = Mathf.Max(s.x, s.z); break;
                    default: k = Mathf.Max(s.x, s.y); break;
                }
                return cap.radius * k;
            }
            var sph = c as SphereCollider;
            if (sph != null) return sph.radius * Mathf.Max(s.x, Mathf.Max(s.y, s.z));
            var box = c as BoxCollider;
            if (box != null)
            {
                Vector3 size = Vector3.Scale(box.size, s);
                Vector3 la = c.transform.InverseTransformDirection(axis);
                la = new Vector3(Mathf.Abs(la.x), Mathf.Abs(la.y), Mathf.Abs(la.z));
                // the two box dimensions most perpendicular to the forearm
                if (la.x >= la.y && la.x >= la.z) return 0.25f * (size.y + size.z);
                if (la.y >= la.z) return 0.25f * (size.x + size.z);
                return 0.25f * (size.x + size.y);
            }
            return -1f;
        }

        /// <summary>Solid colliders of the character this frame belongs to (forearm, hand, the rest of the body).
        /// Items attached to the arm ignore collisions with these so a moving / collapsing ragdoll is not pushed
        /// apart by the splint that overlaps it.</summary>
        public Collider[] ArmColliders
        {
            get
            {
                if (armColliders != null) return armColliders;
                Resolve();
                var list = new List<Collider>();
                GetComponentsInChildren(true, list);
                if (e != null && !e.IsChildOf(transform))
                {
                    var extra = new List<Collider>();
                    e.GetComponentsInChildren(true, extra);
                    list.AddRange(extra);
                }
                list.RemoveAll(c => c == null || c.isTrigger || c.GetComponentInParent<SplintItem>() != null);
                armColliders = list.ToArray();
                return armColliders;
            }
        }

        /// <summary>The placement zone of the given kind that belongs to this arm (zones are children of the same
        /// root). Null when there is none.</summary>
        public PlacementZone FindZone(ZoneKind kind)
        {
            if (zones == null) zones = GetComponentsInChildren<PlacementZone>(true);
            for (int i = 0; i < zones.Length; i++)
                if (zones[i] != null && zones[i].kind == kind) return zones[i];
            return null;
        }

        void OnDrawGizmosSelected()
        {
            if (!TryGetFrame(out var o, out var r, out var len)) return;
            Gizmos.color = Color.blue;
            Gizmos.DrawLine(o, o + r * Vector3.forward * len);
            Gizmos.color = Color.green;
            Gizmos.DrawLine(o, o + r * Vector3.up * 0.08f);
            Gizmos.color = Color.red;
            Gizmos.DrawLine(o, o + r * Vector3.right * 0.08f);
        }
    }
}
