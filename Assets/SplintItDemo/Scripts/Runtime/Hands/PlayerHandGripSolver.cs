using UnityEngine;

namespace SplintIt
{
    /// <summary>Bind-pose data of one hand skeleton plus anatomical landmarks (wrist space) and a scratch
    /// forward-kinematics buffer. Pure data/math: usable from tests without a mesh.</summary>
    public sealed class PlayerHandSkeleton
    {
        public readonly bool left;
        public readonly Vector3[] bindPos = new Vector3[PlayerHandJoints.Count];
        public readonly Quaternion[] bindRot = new Quaternion[PlayerHandJoints.Count];
        public readonly Vector3[] fkPos = new Vector3[PlayerHandJoints.Count];
        public readonly Quaternion[] fkRot = new Quaternion[PlayerHandJoints.Count];

        // landmarks in wrist space (bind pose)
        public Vector3 palmCenter, palmar, dorsal, forward, lateral, knuckleMid;
        /// <summary>Palm joint to palm skin (metres).</summary>
        public float palmSurface = 0.016f;
        public float fingerRadius = 0.0085f;

        public PlayerHandSkeleton(bool left) { this.left = left; }

        /// <summary>Reads the bind pose from joint transforms (index = PlayerHandJoints order).</summary>
        public static PlayerHandSkeleton FromTransforms(Transform[] joints, bool left)
        {
            var s = new PlayerHandSkeleton(left);
            for (int i = 0; i < PlayerHandJoints.Count; i++)
            {
                var t = joints[i];
                s.bindPos[i] = t != null ? t.localPosition : Vector3.zero;
                s.bindRot[i] = t != null ? t.localRotation : Quaternion.identity;
            }
            // the wrist local pose is the hand placement, not part of the skeleton shape
            s.bindPos[0] = Vector3.zero;
            s.bindRot[0] = Quaternion.identity;
            s.ComputeLandmarks();
            return s;
        }

        /// <summary>A plausible OpenXR-like skeleton without any assets (tests / fallback). Wrist at origin,
        /// +Z toward the fingers, +Y dorsal, thumb on -X for the left hand.</summary>
        public static PlayerHandSkeleton CreateProcedural(bool left)
        {
            var s = new PlayerHandSkeleton(left);
            float side = left ? -1f : 1f;      // thumb side
            Vector3[] world = new Vector3[PlayerHandJoints.Count];
            world[0] = Vector3.zero;
            world[1] = new Vector3(0f, -0.002f, 0.045f);
            float[] xs = { 0f, 0.022f, 0.002f, -0.016f, -0.032f };
            float[][] lens =
            {
                new[] { 0.035f, 0.033f, 0.025f },
                new[] { 0.062f, 0.040f, 0.024f, 0.022f },
                new[] { 0.062f, 0.044f, 0.027f, 0.024f },
                new[] { 0.058f, 0.041f, 0.026f, 0.023f },
                new[] { 0.054f, 0.032f, 0.019f, 0.021f },
            };
            for (int f = 0; f < 5; f++)
            {
                int start = PlayerHandJoints.FingerStart[f];
                Vector3 baseP = f == 0 ? new Vector3(side * 0.022f, -0.01f, 0.02f) : new Vector3(-side * xs[f], 0f, 0.01f);
                Vector3 dir = f == 0 ? new Vector3(side * 0.6f, -0.2f, 0.75f).normalized : Vector3.forward;
                world[start] = baseP;
                Vector3 p = baseP;
                for (int k = 0; k < lens[f].Length; k++)
                {
                    p += dir * lens[f][k];
                    world[start + k + 1] = p;
                }
            }
            // frames: Z along the bone to the child, Y dorsal-ish
            Quaternion[] rot = new Quaternion[PlayerHandJoints.Count];
            for (int i = 0; i < PlayerHandJoints.Count; i++)
            {
                int child = -1;
                if (i == 0) child = PlayerHandJoints.MiddleProximal;
                else if (i == 1) child = PlayerHandJoints.MiddleProximal;
                else if (!PlayerHandJoints.IsTip(i)) child = i + 1;
                Vector3 z = child >= 0 ? (world[child] - world[i]).normalized : (world[i] - world[i - 1]).normalized;
                if (z.sqrMagnitude < 1e-8f) z = Vector3.forward;
                rot[i] = Quaternion.LookRotation(z, Vector3.up);
            }
            for (int i = 0; i < PlayerHandJoints.Count; i++)
            {
                int p = PlayerHandJoints.Parent(i);
                if (p < 0) { s.bindPos[i] = Vector3.zero; s.bindRot[i] = Quaternion.identity; continue; }
                var inv = Quaternion.Inverse(rot[p]);
                s.bindPos[i] = inv * (world[i] - world[p]);
                s.bindRot[i] = inv * rot[i];
            }
            s.ComputeLandmarks();
            return s;
        }

        public void ComputeLandmarks()
        {
            var id = PlayerHandPose.NewIdentity();
            FK(Vector3.zero, Quaternion.identity, id);
            palmCenter = fkPos[PlayerHandJoints.Palm];
            forward = (fkPos[PlayerHandJoints.MiddleProximal] - fkPos[0]).normalized;
            Vector3 lat = (fkPos[PlayerHandJoints.LittleProximal] - fkPos[PlayerHandJoints.IndexProximal]).normalized;
            Vector3 d = Vector3.Cross(forward, lat).normalized;
            if (d.y < 0f) d = -d;
            dorsal = d;
            palmar = -d;
            lateral = Vector3.Cross(dorsal, forward).normalized;
            if (Vector3.Dot(lateral, lat) < 0f) lateral = -lateral;
            knuckleMid = 0.5f * (fkPos[PlayerHandJoints.IndexProximal] + fkPos[PlayerHandJoints.LittleProximal]);
        }

        /// <summary>World (or any parent space) forward kinematics with per-joint deltas from the bind pose.
        /// The wrist is placed at (wristPos, wristRot); its delta is ignored.</summary>
        public void FK(Vector3 wristPos, Quaternion wristRot, Quaternion[] deltas)
        {
            fkPos[0] = wristPos;
            fkRot[0] = wristRot;
            for (int i = 1; i < PlayerHandJoints.Count; i++)
            {
                int p = PlayerHandJoints.Parent(i);
                fkPos[i] = fkPos[p] + fkRot[p] * bindPos[i];
                fkRot[i] = fkRot[p] * bindRot[i] * deltas[i];
            }
        }
    }

    /// <summary>Analytic primitive the fingers close onto (world space). Cylinders run along local Z.</summary>
    public struct GripShape
    {
        public GripPrimitive kind;      // Box, Cylinder or Sphere (never FromCollider)
        public Vector3 center;
        public Quaternion rotation;
        public Vector3 half;            // box: half extents; cylinder: x = radius, z = half length (of the straight part)
        public bool roundEnds;          // capsule

        public float Radius => half.x;

        public static GripShape Box(Vector3 c, Quaternion r, Vector3 h) { return new GripShape { kind = GripPrimitive.Box, center = c, rotation = r, half = h }; }
        public static GripShape Cylinder(Vector3 c, Quaternion r, float radius, float halfLen, bool capsule)
        { return new GripShape { kind = GripPrimitive.Cylinder, center = c, rotation = r, half = new Vector3(radius, radius, halfLen), roundEnds = capsule }; }
        public static GripShape Sphere(Vector3 c, float radius) { return new GripShape { kind = GripPrimitive.Sphere, center = c, rotation = Quaternion.identity, half = new Vector3(radius, radius, radius) }; }

        /// <summary>Signed distance (negative inside).</summary>
        public float Distance(Vector3 p)
        {
            Vector3 l = Quaternion.Inverse(rotation) * (p - center);
            switch (kind)
            {
                case GripPrimitive.Sphere:
                    return l.magnitude - half.x;
                case GripPrimitive.Cylinder:
                {
                    if (roundEnds)
                    {
                        float z = Mathf.Clamp(l.z, -half.z, half.z);
                        return new Vector3(l.x, l.y, l.z - z).magnitude - half.x;
                    }
                    float dx = new Vector2(l.x, l.y).magnitude - half.x;
                    float dz = Mathf.Abs(l.z) - half.z;
                    float outside = new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dz, 0f)).magnitude;
                    return Mathf.Min(Mathf.Max(dx, dz), 0f) + outside;
                }
                default:
                {
                    Vector3 q = new Vector3(Mathf.Abs(l.x) - half.x, Mathf.Abs(l.y) - half.y, Mathf.Abs(l.z) - half.z);
                    Vector3 o = new Vector3(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f), Mathf.Max(q.z, 0f));
                    return o.magnitude + Mathf.Min(Mathf.Max(q.x, Mathf.Max(q.y, q.z)), 0f);
                }
            }
        }

        /// <summary>Same shape re-expressed as another primitive kind (cylinder along the longest box axis, etc.).</summary>
        public GripShape As(GripPrimitive target)
        {
            if (target == GripPrimitive.FromCollider || target == kind) return this;
            if (kind == GripPrimitive.Box)
            {
                int longest = half.x >= half.y && half.x >= half.z ? 0 : (half.y >= half.z ? 1 : 2);
                if (target == GripPrimitive.Sphere) return Sphere(center, Mathf.Min(half.x, Mathf.Min(half.y, half.z)));
                Quaternion axisRot = longest == 0 ? Quaternion.Euler(0f, 90f, 0f) : longest == 1 ? Quaternion.Euler(-90f, 0f, 0f) : Quaternion.identity;
                float a = longest == 0 ? half.y : half.x;
                float b = longest == 2 ? half.y : half.z;
                float h = longest == 0 ? half.x : longest == 1 ? half.y : half.z;
                return Cylinder(center, rotation * axisRot, Mathf.Min(a, b), h, false);
            }
            if (kind == GripPrimitive.Cylinder)
            {
                float hz = half.z + (roundEnds ? half.x : 0f);
                if (target == GripPrimitive.Sphere) return Sphere(center, Mathf.Max(half.x, hz * 0.5f));
                return Box(center, rotation, new Vector3(half.x, half.x, hz));
            }
            // sphere
            if (target == GripPrimitive.Box) return Box(center, Quaternion.identity, half);
            return Cylinder(center, Quaternion.identity, half.x, 0f, true);
        }

        /// <summary>Primitive of a collider in world space (meshes / unknown colliders: their local bounds as a box).</summary>
        public static bool FromCollider(Collider c, out GripShape shape)
        {
            shape = default;
            if (c == null) return false;
            var t = c.transform;
            Vector3 s = t.lossyScale;
            s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
            var box = c as BoxCollider;
            if (box != null)
            {
                shape = Box(t.TransformPoint(box.center), t.rotation, Vector3.Scale(box.size * 0.5f, s));
                return true;
            }
            var cap = c as CapsuleCollider;
            if (cap != null)
            {
                Quaternion axisRot = cap.direction == 0 ? Quaternion.Euler(0f, 90f, 0f) : cap.direction == 1 ? Quaternion.Euler(-90f, 0f, 0f) : Quaternion.identity;
                float along = cap.direction == 0 ? s.x : cap.direction == 1 ? s.y : s.z;
                float across = cap.direction == 0 ? Mathf.Max(s.y, s.z) : cap.direction == 1 ? Mathf.Max(s.x, s.z) : Mathf.Max(s.x, s.y);
                float r = cap.radius * across;
                float h = Mathf.Max(0f, cap.height * 0.5f * along - r);
                shape = Cylinder(t.TransformPoint(cap.center), t.rotation * axisRot, r, h, true);
                return true;
            }
            var sph = c as SphereCollider;
            if (sph != null)
            {
                shape = Sphere(t.TransformPoint(sph.center), sph.radius * Mathf.Max(s.x, Mathf.Max(s.y, s.z)));
                return true;
            }
            var mc = c as MeshCollider;
            if (mc != null && mc.sharedMesh != null)
            {
                var b = mc.sharedMesh.bounds;
                shape = Box(t.TransformPoint(b.center), t.rotation, Vector3.Scale(b.extents, s));
                return true;
            }
            var wb = c.bounds;
            shape = Box(wb.center, Quaternion.identity, wb.extents);
            return true;
        }
    }

    /// <summary>Procedural grip: places the hand against the item primitive by grip style, then closes each
    /// finger from the rule's open pose toward its closed pose until the phalanx capsules touch the surface
    /// (three stages: whole finger, then middle+distal, then distal only, so fingers wrap instead of
    /// stopping straight). Allocation free.</summary>
    public static class PlayerHandGripSolver
    {
        /// <summary>Furthest the hand may be moved / turned to reach a grip; beyond it the grip keeps the wrist.</summary>
        public const float MaxSnapDistance = 0.16f;
        public const float MaxSnapAngle = 115f;

        static readonly float[] FingerRadii = { 0.0098f, 0.0088f, 0.0080f };
        static readonly float[] ThumbRadii = { 0.0110f, 0.0098f, 0.0088f };

        /// <summary>Picks the concrete style for a rule + primitive (Auto / Edge vs Flat decisions use the
        /// current wrist pose).</summary>
        public static GripStyle ResolveStyle(GripStyle style, ref GripShape shape)
        {
            if (style == GripStyle.Auto)
            {
                if (shape.kind == GripPrimitive.Sphere) style = GripStyle.Sphere;
                else if (shape.kind == GripPrimitive.Cylinder) style = shape.half.x <= 0.06f ? GripStyle.Power : GripStyle.Flat;
                else
                {
                    Sort3(shape.half, out float a, out float b, out float c);
                    if (b < 0.045f && c > 2.0f * b) style = GripStyle.Power;
                    else if (a < 0.04f) style = GripStyle.Edge;
                    else style = GripStyle.Flat;
                }
            }
            switch (style)
            {
                case GripStyle.Power: shape = shape.As(GripPrimitive.Cylinder); break;
                case GripStyle.Sphere: shape = shape.As(GripPrimitive.Sphere); break;
                case GripStyle.Edge:
                case GripStyle.Flat:
                case GripStyle.Scoop:
                case GripStyle.Pinch: shape = shape.As(GripPrimitive.Box); break;
            }
            return style;
        }

        /// <summary>Computes the grip. Returns false (and leaves the wrist where it is, fingers still closed onto the
        /// item) when the ideal placement is too far from the current hand.</summary>
        public static bool Solve(PlayerHandSkeleton sk, PlayerHandPoseLibrary lib, PlayerHandGripRule rule, GripShape shape,
            Vector3 curPos, Quaternion curRot, Quaternion[] outDeltas, out Vector3 wristPos, out Quaternion wristRot, out GripStyle used)
        {
            if (lib == null) lib = PlayerHandPoseLibrary.Defaults;
            if (rule == null) rule = PlayerHandPoseLibrary.AutoRule;
            used = ResolveStyle(rule.style, ref shape);
            bool placed;
            switch (used)
            {
                case GripStyle.Power: placed = PlacePower(sk, rule, shape, curPos, curRot, out wristPos, out wristRot); break;
                case GripStyle.Sphere: placed = PlaceSphere(sk, rule, shape, curPos, curRot, out wristPos, out wristRot); break;
                case GripStyle.Pinch: placed = PlacePinch(sk, lib, rule, shape, curPos, curRot, out wristPos, out wristRot); break;
                case GripStyle.Flat: placed = PlaceBox(sk, rule, shape, curPos, curRot, false, true, false, out wristPos, out wristRot); break;
                case GripStyle.Scoop: placed = PlaceBox(sk, rule, shape, curPos, curRot, true, false, true, out wristPos, out wristRot); break;
                default: placed = PlaceBox(sk, rule, shape, curPos, curRot, true, false, false, out wristPos, out wristRot); break;
            }
            bool ok = placed && (wristPos - curPos).magnitude <= MaxSnapDistance && Quaternion.Angle(wristRot, curRot) <= MaxSnapAngle;
            if (!ok && (used == GripStyle.Edge || used == GripStyle.Scoop))
            {
                // the edge / scoop hold is out of reach from here: lay the palm on the broad face instead
                placed = PlaceBox(sk, rule, shape, curPos, curRot, false, true, false, out wristPos, out wristRot);
                ok = placed && (wristPos - curPos).magnitude <= MaxSnapDistance && Quaternion.Angle(wristRot, curRot) <= MaxSnapAngle;
            }
            if (!ok) { wristPos = curPos; wristRot = curRot; }

            var open = lib.GetPose(rule.openPose);
            var closed = lib.GetPose(rule.closedPose);
            if (ok && used != GripStyle.Pinch && used != GripStyle.Power && lastPlacementFlat)
            {
                var flatOpen = lib.GetPose("Open");
                if (flatOpen != null) open = flatOpen;       // palm on a face: fingers start flat on it
            }
            if (ok && used == GripStyle.Power)
                SearchPower(sk, rule, shape, curPos, curRot, open, closed, ref wristPos, ref wristRot);
            if (ok && used != GripStyle.Pinch && used != GripStyle.Power) Lift(sk, open, shape, rule.softness, ref wristPos, wristRot);
            for (int i = 0; i < PlayerHandJoints.Count; i++)
                outDeltas[i] = open != null ? open.Get(i, sk.left) : Quaternion.identity;
            for (int f = 0; f < 5; f++)
                CloseFinger(sk, f, open, closed, rule.softness, shape, wristPos, wristRot, outDeltas);
            if (used == GripStyle.Pinch && ok)
            {
                // the curled middle / ring / little fingers must stay clear of the band: slide the pinch toward the
                // band edge (hand backs off along the band) until they are
                for (int it = 0; it < 6 && OthersPenetrate(sk, shape, rule.softness, wristPos, wristRot, outDeltas); it++)
                {
                    wristPos -= lastPinchBody * 0.004f;
                    for (int i = 0; i < PlayerHandJoints.Count; i++)
                        outDeltas[i] = open != null ? open.Get(i, sk.left) : Quaternion.identity;
                    for (int f = 0; f < 5; f++)
                        CloseFinger(sk, f, open, closed, rule.softness, shape, wristPos, wristRot, outDeltas);
                }
            }
            return ok;
        }

        // ------------------------------------------------------------------ placement

        /// <summary>Rotation that maps hand-local (a, b) onto world (A, B) (b / B orthogonalised).</summary>
        static Quaternion Map(Vector3 aLocal, Vector3 bLocal, Vector3 aWorld, Vector3 bWorld)
        {
            if (aWorld.sqrMagnitude < 1e-10f || bWorld.sqrMagnitude < 1e-10f) return Quaternion.identity;
            var local = Quaternion.LookRotation(aLocal, bLocal);
            var world = Quaternion.LookRotation(aWorld, bWorld);
            return world * Quaternion.Inverse(local);
        }

        static bool PlacePower(PlayerHandSkeleton sk, PlayerHandGripRule rule, GripShape s, Vector3 curPos, Quaternion curRot,
            out Vector3 pos, out Quaternion rot)
        {
            return PlacePowerAt(sk, rule, s, curPos, curRot, 0.45f, out pos, out rot);
        }

        /// <summary>seat: where along the palm the item rests, 0 = palm centre, 1 = knuckles.</summary>
        static bool PlacePowerAt(PlayerHandSkeleton sk, PlayerHandGripRule rule, GripShape s, Vector3 curPos, Quaternion curRot,
            float seat, out Vector3 pos, out Quaternion rot)
        {
            Vector3 axis = s.rotation * Vector3.forward;
            Vector3 lat = curRot * sk.lateral;
            if (Vector3.Dot(axis, lat) < 0f) axis = -axis;
            Vector3 palmW = curPos + curRot * (sk.palmCenter + sk.palmar * sk.palmSurface);
            Vector3 q = palmW - s.center;
            Vector3 radial = q - axis * Vector3.Dot(q, axis);
            if (radial.sqrMagnitude < 1e-8f) radial = -(curRot * sk.palmar);
            Vector3 toPalm = radial.normalized;
            // knuckle line tilted against the item axis (power grips are oblique)
            Vector3 latL = Quaternion.AngleAxis(rule.axisTilt * (sk.left ? 1f : -1f), sk.palmar) * sk.lateral;
            rot = Map(latL, sk.dorsal, axis, toPalm);
            float r = s.Radius;
            // the item rests on the palm skin between palm centre and knuckles; the fingers then wrap round it
            float toKnuckles = Vector3.Dot(sk.knuckleMid - sk.palmCenter, sk.forward);
            // the palm pad is soft and slightly cupped: seat the item a little into the measured skin depth
            float skin = Mathf.Lerp(sk.palmSurface * 0.8f, Mathf.Min(sk.palmSurface, 0.012f), seat);
            Vector3 seatL = sk.palmCenter + sk.forward * (toKnuckles * seat + rule.gripForward * 0.25f)
                            + sk.lateral * Vector3.Dot(sk.knuckleMid - sk.palmCenter, sk.lateral) * seat;
            Vector3 gripL = seatL + sk.palmar * (skin + r + rule.palmGap);
            float along = Vector3.Dot(palmW - s.center, axis);
            float handHalf = 0.042f;
            float lim = Mathf.Max(0f, s.half.z + (s.roundEnds ? s.Radius * 0.5f : 0f) - handHalf);
            along = Mathf.Clamp(along, -lim, lim);
            Vector3 target = s.center + axis * along;
            pos = target - rot * gripL;
            return true;
        }

        static bool PlaceSphere(PlayerHandSkeleton sk, PlayerHandGripRule rule, GripShape s, Vector3 curPos, Quaternion curRot,
            out Vector3 pos, out Quaternion rot)
        {
            Vector3 palmL = sk.palmCenter + sk.palmar * sk.palmSurface + sk.forward * 0.01f;
            Vector3 palmW = curPos + curRot * palmL;
            Vector3 dir = palmW - s.center;
            if (dir.sqrMagnitude < 1e-8f) dir = -(curRot * sk.palmar);
            dir.Normalize();
            // minimal turn that makes the palm face the centre
            Quaternion turn = Quaternion.FromToRotation(curRot * sk.palmar, -dir);
            rot = turn * curRot;
            pos = s.center + dir * (s.Radius + rule.palmGap) - rot * palmL;
            return true;
        }

        static Vector3 lastPinchBody = Vector3.forward;
        static bool lastPlacementFlat;
        static readonly Quaternion[] trial = new Quaternion[PlayerHandJoints.Count];

        /// <summary>Power grip: tries a few seats of the item across the palm (toward the fingers / deeper) and keeps
        /// the one where the closed fingers hug it best without the palm sinking in.</summary>
        static void SearchPower(PlayerHandSkeleton sk, PlayerHandGripRule rule, GripShape s, Vector3 curPos, Quaternion curRot,
            PlayerHandPose open, PlayerHandPose closed, ref Vector3 bestPos, ref Quaternion bestRot)
        {
            float bestScore = float.MaxValue;
            for (int a = 0; a < 5; a++)
            {
                float seat = a * 0.15f;                 // stays in the palm: the fingers must wrap, not drape
                {
                    PlacePowerAt(sk, rule, s, curPos, curRot, seat, out var p, out var r);
                    for (int i = 0; i < PlayerHandJoints.Count; i++) trial[i] = open != null ? open.Get(i, sk.left) : Quaternion.identity;
                    for (int f = 0; f < 5; f++) CloseFinger(sk, f, open, closed, rule.softness, s, p, r, trial);
                    float score = GripGap(sk, s, p, r, trial);
                    if (score < bestScore) { bestScore = score; bestPos = p; bestRot = r; }
                }
            }
        }

        /// <summary>Sum of finger gaps to the surface (metres) plus a heavy penalty for palm penetration.</summary>
        static float GripGap(PlayerHandSkeleton sk, GripShape s, Vector3 wp, Quaternion wr, Quaternion[] d)
        {
            sk.FK(wp, wr, d);
            float gap = 0f;
            for (int f = 0; f < 5; f++)
            {
                int start = PlayerHandJoints.FingerStart[f];
                int tip = start + PlayerHandJoints.FingerLength[f] - 1;
                float w = f == 0 ? 0.5f : 1f;
                for (int j = Mathf.Max(start + 1, tip - 3); j < tip; j++)
                {
                    float r = (f == 0 ? ThumbRadii : FingerRadii)[Mathf.Min(j - (tip - 3), 2)];
                    float dist = s.Distance(Vector3.Lerp(sk.fkPos[j], sk.fkPos[j + 1], 0.5f)) - r;
                    gap += w * Mathf.Max(0f, dist);
                }
            }
            Vector3 palmSkin = wp + wr * (sk.palmCenter + sk.palmar * sk.palmSurface);
            Vector3 knSkin = wp + wr * (sk.knuckleMid + sk.palmar * 0.010f);
            float pen = Mathf.Max(0f, -s.Distance(palmSkin)) + Mathf.Max(0f, -s.Distance(knSkin));
            return gap + pen * 20f;
        }

        static bool OthersPenetrate(PlayerHandSkeleton sk, GripShape s, float soft, Vector3 wp, Quaternion wr, Quaternion[] d)
        {
            sk.FK(wp, wr, d);
            for (int f = 2; f < 5; f++)
            {
                int start = PlayerHandJoints.FingerStart[f];
                for (int j = start + 1; j < start + 4; j++)
                {
                    float r = FingerRadii[Mathf.Min(j - start - 1, 2)] - soft - 0.0005f;
                    for (int k = 1; k <= 4; k++)
                        if (s.Distance(Vector3.Lerp(sk.fkPos[j], sk.fkPos[j + 1], k * 0.25f)) < r) return true;
                }
            }
            return false;
        }

        static void Sort3(Vector3 h, out float a, out float b, out float c)
        {
            a = Mathf.Min(h.x, Mathf.Min(h.y, h.z));
            c = Mathf.Max(h.x, Mathf.Max(h.y, h.z));
            b = h.x + h.y + h.z - a - c;
        }

        static void BoxAxes(GripShape s, out Vector3 L, out float eL, out Vector3 M, out float eM, out Vector3 T, out float eT)
        {
            Vector3 x = s.rotation * Vector3.right, y = s.rotation * Vector3.up, z = s.rotation * Vector3.forward;
            Vector3[] ax = { x, y, z };
            float[] e = { s.half.x, s.half.y, s.half.z };
            int li = 0, ti = 0;
            for (int i = 1; i < 3; i++) { if (e[i] > e[li]) li = i; if (e[i] < e[ti]) ti = i; }
            if (li == ti) ti = (li + 1) % 3;
            int mi = 3 - li - ti;
            L = ax[li]; eL = e[li]; M = ax[mi]; eM = e[mi]; T = ax[ti]; eT = e[ti];
        }

        static float Sgn(float v) { return v < 0f ? -1f : 1f; }

        /// <summary>Box grips. Edge: palm against a side face, knuckle line along that edge, fingers wrap round the
        /// thickness (thumb over the other face; fingers go underneath when the hand comes from the side). Flat: palm
        /// on the broad face, fingers along whichever box axis is closest to the current finger direction, hooking
        /// over the far edge. Edge falls back to Flat when the palm faces the broad face (except Scoop).</summary>
        static bool PlaceBox(PlayerHandSkeleton sk, PlayerHandGripRule rule, GripShape s, Vector3 curPos, Quaternion curRot,
            bool preferEdge, bool forceFlat, bool forceEdge, out Vector3 pos, out Quaternion rot)
        {
            BoxAxes(s, out var L, out float eL, out var M, out float eM, out var T, out float eT);
            Vector3 n = curRot * sk.palmar;
            Vector3 f = curRot * sk.forward;
            Vector3 palmL = sk.palmCenter + sk.palmar * sk.palmSurface;
            Vector3 palmW = curPos + curRot * palmL;
            Vector3 rel = palmW - s.center;
            bool thin = eT < 0.045f;
            bool edge = !forceFlat && thin && (forceEdge || (preferEdge && Mathf.Abs(Vector3.Dot(n, T)) < 0.6f));
            lastPlacementFlat = !edge;
            if (edge)
            {
                // side face the palm presses on: the one of +-M / +-L whose outward normal is most against the palm normal
                Vector3 face = M; float eFace = eM; Vector3 along = L; float eAlong = eL;
                float best = -2f;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 c = k == 0 ? M : k == 1 ? -M : k == 2 ? L : -L;
                    float sc = Vector3.Dot(-n, c) + 0.35f * Sgn(Vector3.Dot(rel, c)) + (k < 2 ? 0.15f : 0f);   // prefer the long edges
                    if (sc > best) { best = sc; face = c; eFace = k < 2 ? eM : eL; along = k < 2 ? L : M; eAlong = k < 2 ? eL : eM; }
                }
                Vector3 palmN = -face;
                float fs = Mathf.Abs(Vector3.Dot(f, T)) > 0.3f ? Sgn(Vector3.Dot(f, T)) : -Sgn(Vector3.Dot(T, Vector3.up));
                Vector3 fingers = T * fs;
                rot = Map(sk.forward, sk.palmar, fingers, palmN);
                Vector3 kL = sk.knuckleMid + sk.palmar * (sk.palmSurface * 0.75f);
                float lim = Mathf.Max(0f, eAlong - 0.04f);
                float a0 = Mathf.Clamp(Vector3.Dot(rel, along.normalized), -lim, lim);
                Vector3 target = s.center + along.normalized * a0 + face * (eFace + sk.palmSurface * 0.15f + rule.palmGap)
                                 + fingers * (eT + FingerRadii[0] + 0.0015f);
                pos = target - rot * kL;
            }
            else
            {
                float side = Sgn(Vector3.Dot(rel, T));
                Vector3 palmN = -side * T;
                // fingers along the box axis (in the face plane) closest to the current finger direction
                Vector3 fingers = M; float eF = eM; Vector3 lat = L; float eLat = eL;
                float best = -2f;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 c = k == 0 ? M : k == 1 ? -M : k == 2 ? L : -L;
                    float sc = Vector3.Dot(f, c);
                    if (sc > best) { best = sc; fingers = c; eF = k < 2 ? eM : eL; lat = k < 2 ? L : M; eLat = k < 2 ? eL : eM; }
                }
                rot = Map(sk.forward, sk.palmar, fingers, palmN);
                float palmToPip = Vector3.Dot(sk.knuckleMid - sk.palmCenter, sk.forward) + 0.035f;
                float m0 = Mathf.Max(eF - palmToPip, -eF - 0.01f);
                float lim = Mathf.Max(0f, eLat - 0.035f);
                float l0 = Mathf.Clamp(Vector3.Dot(rel, lat), -lim, lim);
                Vector3 target = s.center + lat * l0 + fingers * m0 + side * T * (eT + rule.palmGap);
                pos = target - rot * palmL;
            }
            return true;
        }

        /// <summary>Pinch: the index pad rests on one broad face of the band near an edge, the thumb closes onto the
        /// other face, the band leaves the hand away from palm and curled fingers. Of the 8 possible band
        /// orientations the one needing the least wrist turn is used.</summary>
        static bool PlacePinch(PlayerHandSkeleton sk, PlayerHandPoseLibrary lib, PlayerHandGripRule rule, GripShape s,
            Vector3 curPos, Quaternion curRot, out Vector3 pos, out Quaternion rot)
        {
            var closed = lib.GetPose(rule.closedPose);
            var tmp = Scratch;
            for (int i = 0; i < PlayerHandJoints.Count; i++) tmp[i] = closed != null ? closed.Get(i, sk.left) : Quaternion.identity;
            sk.FK(Vector3.zero, Quaternion.identity, tmp);
            Vector3 thumb = sk.fkPos[PlayerHandJoints.ThumbTip];
            Vector3 index = Vector3.Lerp(sk.fkPos[PlayerHandJoints.IndexDistal], sk.fkPos[PlayerHandJoints.IndexTip], 0.6f);
            Vector3 pinchL = 0.5f * (thumb + index);
            Vector3 nL = (thumb - index);
            if (nL.sqrMagnitude < 1e-8f) nL = sk.lateral; else nL.Normalize();
            Vector3 rest = (sk.fkPos[PlayerHandJoints.MiddleIntermediate] + sk.fkPos[PlayerHandJoints.MiddleDistal]
                            + sk.fkPos[PlayerHandJoints.RingIntermediate]) / 3f;
            Vector3 dL = (pinchL - sk.palmCenter).normalized + (pinchL - rest).normalized;
            dL -= nL * Vector3.Dot(dL, nL);
            if (dL.sqrMagnitude < 1e-8f) dL = sk.forward; else dL.Normalize();
            Vector3 padL = index + nL * (FingerRadii[2] * 0.9f);

            BoxAxes(s, out var L, out float eL, out var M, out float eM, out var T, out float eT);
            Vector3 rel = curPos + curRot * pinchL - s.center;
            // of the 8 band orientations take the one needing the least wrist travel (turn and move together);
            // the pinch sits near the edge the band body leaves from, the other axis keeps where the hand is
            float best = float.MaxValue;
            rot = curRot; pos = curPos;
            Vector3 body = M;
            for (int k = 0; k < 8; k++)
            {
                Vector3 bd = (k & 3) == 0 ? M : (k & 3) == 1 ? -M : (k & 3) == 2 ? L : -L;
                Vector3 nn = (k & 4) == 0 ? T : -T;
                var r = Map(dL, nL, bd, nn);
                bool bodyAlongM = (k & 3) < 2;
                Vector3 other = bodyAlongM ? L : M;
                float eBody = bodyAlongM ? eM : eL, eOther = bodyAlongM ? eL : eM;
                float lim = Mathf.Max(0f, eOther - 0.02f);
                float o0 = Mathf.Clamp(Vector3.Dot(rel, other), -lim, lim);
                float inset = Mathf.Min(0.014f, eBody);
                Vector3 target = s.center - bd * (eBody - inset) + other * o0 - nn * (eT + 0.0005f);
                Vector3 p = target - r * padL;
                float score = Quaternion.Angle(r, curRot) / MaxSnapAngle + (p - curPos).magnitude / MaxSnapDistance;
                if (score < best) { best = score; rot = r; pos = p; body = bd; }
            }
            lastPinchBody = body;
            return true;
        }

        /// <summary>Lifts the hand along the palm normal until the (open) fingers no longer sink into the item.</summary>
        static void Lift(PlayerHandSkeleton sk, PlayerHandPose open, GripShape s, float soft, ref Vector3 wp, Quaternion wr)
        {
            var d = Scratch;
            for (int i = 0; i < PlayerHandJoints.Count; i++) d[i] = open != null ? open.Get(i, sk.left) : Quaternion.identity;
            Vector3 up = wr * sk.dorsal;
            for (int it = 0; it < 10; it++)
            {
                sk.FK(wp, wr, d);
                float worst = 0f;
                for (int f = 1; f < 5; f++)
                {
                    int start = PlayerHandJoints.FingerStart[f];
                    for (int j = start + 1; j < start + 4; j++)
                    {
                        float r = FingerRadii[j - start - 1] - soft;
                        for (int k = 0; k <= 4; k += 2)
                            worst = Mathf.Max(worst, r - s.Distance(Vector3.Lerp(sk.fkPos[j], sk.fkPos[j + 1], k * 0.25f)));
                    }
                }
                if (worst <= 0.0005f) return;
                if (it >= 4) return;                         // at most ~2 cm: beyond that the pose is better left as is
                wp += up * Mathf.Min(worst + 0.0005f, 0.005f);
            }
        }

        // ------------------------------------------------------------------ fingers

        static readonly Quaternion[] scratch = new Quaternion[PlayerHandJoints.Count];
        static Quaternion[] Scratch => scratch;

        static void CloseFinger(PlayerHandSkeleton sk, int f, PlayerHandPose open, PlayerHandPose closed, float soft,
            GripShape s, Vector3 wristPos, Quaternion wristRot, Quaternion[] d)
        {
            int start = PlayerHandJoints.FingerStart[f];
            int j0 = f == 0 ? start : start + 1;            // first animated joint
            const int n = 3;
            float[] radii = f == 0 ? ThumbRadii : FingerRadii;
            float prevT = 0f;
            // already penetrating when open: curl further until the finger is clear (it tucks out of the way),
            // else leave it open
            if (Penetrates(sk, f, j0, 0, 0f, open, closed, s, soft, wristPos, wristRot, d, radii))
            {
                float free = -1f;
                for (int k = 1; k <= 10; k++)
                {
                    float t = k * 0.1f;
                    if (!Penetrates(sk, f, j0, 0, t, open, closed, s, soft, wristPos, wristRot, d, radii)) { free = t; break; }
                }
                SetParam(sk, j0, 0, free < 0f ? 0f : free, open, closed, d, n);
                if (free < 0f || free >= 1f) return;
                prevT = free;
            }
            for (int stage = 0; stage < n; stage++)
            {
                float lo = prevT, hi = 1f;
                if (!Penetrates(sk, f, j0, stage, hi, open, closed, s, soft, wristPos, wristRot, d, radii))
                {
                    lo = hi;
                }
                else
                {
                    for (int it = 0; it < 9; it++)
                    {
                        float mid = 0.5f * (lo + hi);
                        if (Penetrates(sk, f, j0, stage, mid, open, closed, s, soft, wristPos, wristRot, d, radii)) hi = mid; else lo = mid;
                    }
                }
                SetParam(sk, j0, stage, lo, open, closed, d, n);
                prevT = lo;
            }
        }

        /// <summary>Joints j0+stage .. j0+2 get parameter t (earlier joints keep what previous stages chose).</summary>
        static void SetParam(PlayerHandSkeleton sk, int j0, int stage, float t, PlayerHandPose open, PlayerHandPose closed, Quaternion[] d, int n)
        {
            for (int k = stage; k < n; k++)
            {
                int j = j0 + k;
                Quaternion a = open != null ? open.Get(j, sk.left) : Quaternion.identity;
                Quaternion b = closed != null ? closed.Get(j, sk.left) : Quaternion.identity;
                d[j] = Quaternion.Slerp(a, b, t);
            }
        }

        static bool Penetrates(PlayerHandSkeleton sk, int f, int j0, int stage, float t, PlayerHandPose open, PlayerHandPose closed,
            GripShape s, float soft, Vector3 wristPos, Quaternion wristRot, Quaternion[] d, float[] radii)
        {
            SetParam(sk, j0, stage, t, open, closed, d, 3);
            sk.FK(wristPos, wristRot, d);
            int start = PlayerHandJoints.FingerStart[f];
            int tip = start + PlayerHandJoints.FingerLength[f] - 1;
            int seg = 0;
            for (int j = tip - 3; j < tip; j++, seg++)
            {
                if (j < start) continue;
                if (f == 0 && j == start) continue;          // thumb metacarpal sits in the thenar pad
                Vector3 a = sk.fkPos[j], b = sk.fkPos[j + 1];
                float r = radii[Mathf.Min(seg, radii.Length - 1)] - soft;
                for (int k = 1; k <= 4; k++)          // k = 0 is the joint itself (fixed by the placement, not the curl)
                {
                    // the tip joint sits at the end of the finger pad where the flesh tapers
                    float rk = (j + 1 == tip && k == 4) ? r * 0.8f : r;
                    if (s.Distance(Vector3.Lerp(a, b, k * 0.25f)) < rk) return true;
                }
            }
            return false;
        }
    }
}
