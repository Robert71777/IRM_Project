using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplintIt
{
    /// <summary>Soft items that bend around the forearm instead of snapping as rigid meshes.
    ///
    /// Surface: every wrap lies on the same cross-section, computed per position along the arm: the measured skin of
    /// the forearm (ForearmFrame.SurfaceRadius; tapered collider radius on primitive arms) united with the placed
    /// support's cross-section, then "closed" so the cloth bridges the crease between support and arm over a small
    /// angle instead of spanning a convex hull (no flat panels, no oversized tube).
    ///
    /// Padding (Sheet): a folded garment laid along the forearm and over the support: a thin layer hugging the
    /// surface (2-5 mm), covering ~200 deg asymmetrically (never a closed cylinder), with rolled, rounded hems, soft
    /// irregular ends, low-frequency wrinkles, pinched where the straps cinch it, and free edges that sag.
    /// Straps (Band / Tube): a dense helical strap cinched over the padding and arm (soft stadium cross-section, its
    /// columns each following their own profile so it curves across its width), kept inside the padding's span; a
    /// small knot / buckle / bow sits on it, and the tails, tips and bow loops are verlet chains that hang under
    /// gravity and swing.
    ///
    /// Secondary motion (cosmetic, fixed 120 Hz sub-steps on Time.deltaTime, so it freezes while paused): padding
    /// edges sag on damped springs, chains dangle and collide with the surface, the whole wrap lags a few mm behind an
    /// accelerating arm. It sleeps once settled. Vertices are rebuilt only while animating, simulating or when the
    /// support / padding / strap occupancy changes; allocation-free per frame after setup.
    ///
    /// The mesh lives on a separate runtime GameObject in forearm-frame space whose pose follows the ForearmFrame.
    /// Purely cosmetic: game state (PartiallyWrapped -> Secured timing) is owned by SplintBuildController.
    /// Begin() returns false when the zone has no ForearmFrame; SplintItem then shows its old rigid band.</summary>
    [DefaultExecutionOrder(200)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SplintItem))]
    public class SplintWrap : MonoBehaviour
    {
        public enum Shape { Band, Tube, Sheet }
        public enum Fastener { None, Knot, Buckle, CamBuckle, Bow }

        [Header("Shape")]
        public Shape shape = Shape.Band;
        [Tooltip("Band: strap width along the arm (m).")]
        public float width = 0.05f;
        [Tooltip("Band: strap material thickness (drawn at 60%). Sheet: bulk of the folded garment (drawn as a ~35% layer with thicker rolled hems).")]
        public float thickness = 0.01f;
        [Tooltip("Band / Tube: number of turns around the arm.")]
        public float turns = 1.5f;
        [Tooltip("Tube: lace radius (m).")]
        public float tubeRadius = 0.004f;
        [Tooltip("Metres each turn drifts along the arm. Negative = automatic.")]
        public float axialStepPerTurn = -1f;
        [Tooltip("Sheet: half angle covered around the top of the arm (deg, capped at 105).")]
        public float sheetHalfAngle = 100f;
        [Tooltip("Sheet: extra degrees the drape reaches round one side (asymmetric underside).")]
        public float sheetAsymmetry = 14f;
        [Tooltip("Sheet: length along the arm (m; kept inside elbow and wrist).")]
        public float sheetLength = 0.24f;
        [Tooltip("Clearance between the wrap and what it lies on (m).")]
        public float surfaceGap = 0.0015f;
        [Tooltip("Sheet: how far (deg) the cloth bridges dips, e.g. the crease between support and arm.")]
        public float bridgeAngle = 26f;
        [Tooltip("Band / Tube: how far (deg) the tensioned strap bridges dips, e.g. on both sides of the support.")]
        public float strapBridgeAngle = 70f;
        [Tooltip("Sheet: depth of the soft wrinkles (m).")]
        public float wrinkle = 0.0012f;
        [Tooltip("Band: how much the strap bows across its width, as a fraction of its thickness.")]
        public float cup = 0.3f;
        public Fastener fastener = Fastener.Knot;
        [Tooltip("Knot: angle (deg from the top towards frame +X, the side facing the player) where the strap ends and is tied, so the tails hang down in view.")]
        public float knotAngle = 50f;

        [Header("Materials (indices into the item's own material list)")]
        public int primaryMaterial = 0;
        public int secondaryMaterial = 0;
        [Tooltip("-1 = no stripes.")]
        public int stripeMaterial = -1;
        [Tooltip("Every Nth band segment uses the stripe material (0 = off).")]
        public int stripeEvery = 0;
        public int detailMaterial = 0;

        [Header("Grab")]
        [Tooltip("Disabled child collider of the item, registered with the grab interactable at build time. Sized to the wrap and swapped in while wrapped so grabbing matches what you see.")]
        public BoxCollider wrappedCollider;

        [Header("Animation (cosmetic)")]
        public float wrapSeconds = 0.6f;
        [Tooltip("Strap: how loose the loop starts before it tightens (m).")]
        public float slack = 0.014f;
        [Tooltip("Sheet: drape overshoot (ease-out-back strength).")]
        public float overshoot = 1.2f;
        public float fastenerPopSeconds = 0.16f;
        public float cinchSeconds = 0.3f;
        [Tooltip("Strap: radial squeeze when the strap becomes secured (m).")]
        public float cinchDepth = 0.0025f;

        [Header("Secondary motion (cosmetic)")]
        public bool secondaryMotion = true;
        [Tooltip("Sheet: how far the free edges of the padding sag under gravity (m).")]
        public float sagAmount = 0.006f;
        [Tooltip("Sheet: spring frequency of the sagging edges (Hz).")]
        public float sagFrequency = 2.2f;
        [Range(0.05f, 1f)] public float sagDampingRatio = 0.35f;
        [Tooltip("Bow loops: velocity lost per 1/120 s step.")]
        [Range(0f, 0.3f)] public float chainDamping = 0.06f;
        [Tooltip("Bow loops: pull back towards the tied shape per 1/120 s step.")]
        [Range(0f, 0.5f)] public float chainStiffness = 0.08f;
        [Tooltip("Knot tails / lace tails: pull back towards the tied shape per step (they mostly hang under gravity).")]
        [Range(0f, 0.2f)] public float tailStiffness = 0.008f;
        [Tooltip("Knot tails / lace tails / strap tips: velocity lost per step (cloth drag).")]
        [Range(0f, 0.3f)] public float tailDamping = 0.08f;
        [Tooltip("Max lag of the whole wrap behind an accelerating arm (m).")]
        public float lagAmount = 0.004f;

        public bool IsActive { get; private set; }
        public bool IsAnimating => IsActive && (animT < TotalSeconds || cinchT >= 0f);
        /// <summary>True while the secondary motion is awake (not yet settled).</summary>
        public bool IsSimulating => IsActive && simAwake;
        /// <summary>Largest speed of the secondary motion in the last step (m/s); 0 once it settled.</summary>
        public float SecondaryMotion { get; private set; }
        /// <summary>Seconds of the wrap / drape animation played so far (does not advance while paused).</summary>
        public float AnimationTime => animT;
        public GameObject WrapObject => wrapGo;
        public int VertexCount => verts != null ? verts.Length : 0;
        public event Action<SplintWrap> Completed;

        /// <summary>Drawn thickness of the padding layer (the rolled hems are thicker).</summary>
        public float PadLayer => Mathf.Clamp(thickness * 0.35f, 0.004f, 0.012f);
        float HemLayer => PadLayer * 1.6f;
        /// <summary>Drawn strap thickness.</summary>
        float StrapLayer => shape == Shape.Band ? Mathf.Clamp(thickness * 0.6f, 0.002f, 0.008f) : Mathf.Max(0.002f, thickness);
        /// <summary>Sheet: covered span along the arm and angles (radians, from frame +Y towards +X), once placed.</summary>
        public float PadZMin { get; private set; }
        public float PadZMax { get; private set; }
        public float PadThetaMin { get; private set; }
        public float PadThetaMax { get; private set; }
        /// <summary>Strap: centre along the arm and half span (frame space), once placed.</summary>
        public float StrapZ => zCenter;
        public float StrapHalfSpan => StrapSpan();

        const int SegPerTurn = 80;
        const int TubeSides = 10;
        const int ProfileSamples = 128;
        const int WidthSegs = 5;
        const int EdgeSteps = 3;
        const int BandRing = 2 * (WidthSegs + 1) + 2 * EdgeSteps;
        const int SheetRows = 24;
        const int SheetCols = 48;
        const int HemSteps = 6;
        const int ChainSides = 8;
        const int Slots = 4;     // 0 primary, 1 secondary, 2 stripe, 3 detail
        const float TwoPi = Mathf.PI * 2f;
        const float SimStep = 1f / 120f;
        const int MaxSimSteps = 8;
        const float SleepSpeed = 0.004f;
        const float SleepError = 0.0005f;
        const float PadPinch = 0.4f;

        SplintItem item;
        PlacementZone zone;
        ForearmFrame frame;
        int token;
        float armLength, zCenter, zZone, thetaStart;

        // render
        GameObject wrapGo;
        MeshFilter meshFilter;
        MeshRenderer meshRenderer;
        Mesh mesh;
        bool topologyBuilt;
        Vector3[] verts, norms;
        Vector2[] uvs;
        int samples, mainCount;
        Bounds fixedBounds;

        // band cross-section ring (stadium) and per-column profiles
        int profCols = 1;
        readonly float[] colA = new float[WidthSegs + 1];
        readonly int[] ringCol = new int[BandRing];
        readonly float[] ringA = new float[BandRing], ringB = new float[BandRing], ringNa = new float[BandRing], ringNb = new float[BandRing], ringCup = new float[BandRing];
        readonly Vector3[] colP = new Vector3[WidthSegs + 1];
        readonly Vector3[] colN = new Vector3[WidthSegs + 1];
        readonly float[] profile = new float[(WidthSegs + 1) * ProfileSamples];
        float cupAmount;

        // cross-section scratch
        readonly float[] section = new float[ProfileSamples];
        readonly float[] secTmp = new float[ProfileSamples];
        readonly float[] armSec = new float[ProfileSamples];

        // fastener (static local geometry, placed + scaled per frame)
        int fastenerStart, fastenerCount;
        Vector3[] fPos, fNrm;
        Vector3 pivotLocal;
        Quaternion pivotRot = Quaternion.identity;
        float fastenerScale;

        // chains (knot tails, strap tip, bow loops): rest shape in fastener space, simulated in world space
        sealed class Chain
        {
            public int node0, count, vert0;
            public bool pinLast, cap, tail;
            public float halfW, halfT, taper;
            public int slot, lastSlot = -1;
        }
        Chain[] chains = new Chain[0];
        Vector3[] cRest, cPos, cPrev, nodeLocal;
        float[] cLen;
        bool chainsSimulating;

        // sheet: per vertex (row * cols + col) draped radius, thickness, z, normal (2D, for the drape animation)
        float[] sheetR, sheetT, sheetZv, sheetArc;
        Vector3[] sheetInner;
        readonly float[] sheetTop = new float[SheetRows];
        readonly float[] rowSag = new float[SheetRows];
        readonly float[] colTheta = new float[SheetCols];
        readonly float[] colSag = new float[SheetCols];
        readonly Vector3[] sagX = new Vector3[SheetCols];
        readonly Vector3[] sagV = new Vector3[SheetCols];
        int hemSideStart, hemEndStart;

        // support cross-section scratch
        readonly Vector2[] pts = new Vector2[160];
        int ptCount;
        readonly Vector2[] hull = new Vector2[161];
        int hullCount;
        readonly List<Collider> colBuf = new List<Collider>();

        // animation
        float animT, cinchT = -1f;
        bool completed;
        ItemState lastState;
        SplintItem lastSupport, lastPadding, lastStrapA, lastStrapB;

        // things this wrap hides while it covers them (leaf sprig of the support, the injury band)
        Renderer hiddenDecor, hiddenBand;

        // secondary motion state
        bool motionInit, simAwake;
        Vector3 oPrev, vPrev, gRef, lagX, lagV, pendingDv;
        Quaternion rPrev = Quaternion.identity;
        float accum, quietTime;

        // collider swap
        Collider[] ownColliders;
        bool[] ownEnabled;
        bool swapped;

        float TotalSeconds => Mathf.Max(0f, wrapSeconds) + (shape == Shape.Sheet || fastener == Fastener.None ? 0f : Mathf.Max(0f, fastenerPopSeconds));

        void Awake()
        {
            Init();
            if (wrappedCollider != null) wrappedCollider.enabled = false;
        }

        void Init()
        {
            if (item == null) item = GetComponent<SplintItem>();
            if (ownColliders != null) return;
            var all = GetComponentsInChildren<Collider>(true);
            var list = new List<Collider>(all.Length);
            foreach (var c in all) if (c != null && c != wrappedCollider) list.Add(c);
            ownColliders = list.ToArray();
            ownEnabled = new bool[ownColliders.Length];
        }

        void OnDestroy()
        {
            ReleaseHidden();
            if (wrapGo != null) Destroy(wrapGo);
            if (mesh != null) Destroy(mesh);
        }

        void OnDisable()
        {
            if (wrapGo != null) wrapGo.SetActive(false);
        }

        void OnEnable()
        {
            if (IsActive && wrapGo != null) wrapGo.SetActive(true);
        }

        // ------------------------------------------------------------------ public API

        /// <summary>Starts wrapping around the zone's forearm. False (nothing shown) when the zone has no
        /// ForearmFrame, the arm is degenerate or the item has no materials to borrow.</summary>
        public bool Begin(PlacementZone target)
        {
            Clear();
            Init();
            if (target == null || item == null) return false;
            var f = target.Arm;
            if (f == null || !f.TryGetFrame(out var o, out var r, out var len)) return false;
            var mats = item.WrapMaterials();
            if (mats == null || mats.Length == 0) return false;

            zone = target;
            frame = f;
            token = item.PlacementToken;
            armLength = len;
            Vector3 local = Quaternion.Inverse(r) * (target.transform.position - o);
            zZone = Mathf.Clamp(local.z, 0f, len);
            zCenter = zZone;
            // the free end finishes on top (buckles) or on the player-facing upper side (tied knots)
            thetaStart = (fastener == Fastener.Knot ? knotAngle * Mathf.Deg2Rad : 0f) - Mathf.Max(0.05f, turns) * TwoPi;

            EnsureMesh(mats);
            BuildProfile();
            ResetMotion();

            // size the grab collider to the finished wrap, then start the animation from the beginning
            cinchT = -1f;
            animT = TotalSeconds;
            EvaluateBody();
            EvaluateChains(o, r);
            FitCollider(o, r);
            animT = 0f;
            completed = false;
            lastState = item.State;

            wrapGo.transform.SetPositionAndRotation(o, r);
            wrapGo.SetActive(isActiveAndEnabled);
            EvaluateBody();
            EvaluateChains(o, r);
            Upload();
            IsActive = true;
            simAwake = secondaryMotion;
            return true;
        }

        /// <summary>Hides the wrap and restores the item's normal colliders.</summary>
        public void Clear()
        {
            if (wrapGo != null) wrapGo.SetActive(false);
            RestoreColliders();
            ReleaseHidden();
            IsActive = false;
            lastSupport = lastPadding = lastStrapA = lastStrapB = null;
            zone = null;
            frame = null;
            cinchT = -1f;
            simAwake = false;
            chainsSimulating = false;
            SecondaryMotion = 0f;
        }

        // ------------------------------------------------------------------ per frame

        void LateUpdate()
        {
            if (!IsActive) return;
            if (item == null || item.PlacementToken != token || item.CurrentZone != zone)
            {
                if (item != null && item.IsWrapped) item.SetWrapped(false);
                Clear();
                return;
            }
            if (frame == null || !frame.TryGetFrame(out var o, out var r, out _)) return;
            float dt = Time.deltaTime;

            bool body = false;
            if (OccupancyChanged())
            {
                BuildProfile();
                RefitCollider(o, r);
                body = true;
                simAwake = secondaryMotion;
                if (chainsSimulating) SnapChains(o + lagX, r);
            }

            var st = item.State;
            if (shape != Shape.Sheet && st == ItemState.Secured && lastState != ItemState.Secured) cinchT = 0f;
            lastState = st;

            float total = TotalSeconds;
            bool fire = false;
            if (animT < total)
            {
                animT = Mathf.Min(total, animT + dt);
                body = true;
                if (animT >= total && !completed) { completed = true; fire = true; }
            }
            if (cinchT >= 0f)
            {
                cinchT += dt;
                if (cinchT >= cinchSeconds) cinchT = -1f;
                body = true;
            }
            if (body && shape != Shape.Sheet) EvaluateStrap();

            bool moved = false;
            if (secondaryMotion && dt > 0f) moved = StepSecondary(o, r, dt);

            Vector3 oRender = o + lagX;
            if (shape == Shape.Sheet && (body || moved)) EvaluateSheet();
            wrapGo.transform.SetPositionAndRotation(oRender, r);
            if (body || moved)
            {
                EvaluateChains(oRender, r);
                Upload();
            }
            if (fire)
            {
                Completed?.Invoke(this);
                if (item != null) item.NotifyWrapCompleted();
            }
        }

        bool OccupancyChanged()
        {
            if (SupportOccupant() != lastSupport) return true;
            if (shape != Shape.Sheet) return PaddingOccupant() != lastPadding;
            return ActiveStrap(ZoneKind.StrapUpper) != lastStrapA || ActiveStrap(ZoneKind.StrapLower) != lastStrapB;
        }

        SplintItem Occupant(ZoneKind kind)
        {
            var z = frame != null ? frame.FindZone(kind) : null;
            return z != null && z.Occupant != item ? z.Occupant : null;
        }

        SplintItem SupportOccupant() { return Occupant(ZoneKind.Support); }
        SplintItem PaddingOccupant() { return Occupant(ZoneKind.Padding); }

        SplintItem ActiveStrap(ZoneKind kind)
        {
            var s = Occupant(kind);
            if (s == null) return null;
            var w = s.Wrap;
            return w != null && w.IsActive ? s : null;
        }

        // ------------------------------------------------------------------ mesh setup

        void EnsureMesh(Material[] mats)
        {
            if (wrapGo == null)
            {
                wrapGo = new GameObject("Wrap_" + name);
                wrapGo.layer = gameObject.layer;
                meshFilter = wrapGo.AddComponent<MeshFilter>();
                meshRenderer = wrapGo.AddComponent<MeshRenderer>();
                mesh = new Mesh { name = "Wrap_" + name };
                mesh.MarkDynamic();
                meshFilter.sharedMesh = mesh;
                wrapGo.SetActive(false);
            }

            // map the 4 logical slots to unique materials (one submesh per distinct material)
            var slotMat = new Material[Slots];
            slotMat[0] = Pick(mats, primaryMaterial);
            slotMat[1] = Pick(mats, secondaryMaterial);
            slotMat[2] = (stripeEvery > 0 && stripeMaterial >= 0) ? Pick(mats, stripeMaterial) : slotMat[0];
            slotMat[3] = Pick(mats, detailMaterial);
            var unique = new List<Material>(Slots);
            var slotSub = new int[Slots];
            for (int s = 0; s < Slots; s++)
            {
                int idx = unique.IndexOf(slotMat[s]);
                if (idx < 0) { idx = unique.Count; unique.Add(slotMat[s]); }
                slotSub[s] = idx;
            }
            meshRenderer.sharedMaterials = unique.ToArray();

            if (!topologyBuilt)
            {
                BuildTopology(slotSub, unique.Count);
                topologyBuilt = true;
            }
        }

        static Material Pick(Material[] mats, int index)
        {
            return mats[Mathf.Clamp(index, 0, mats.Length - 1)];
        }

        void BuildTopology(int[] slotSub, int subCount)
        {
            var tris = new List<int>[Slots];
            for (int s = 0; s < Slots; s++) tris[s] = new List<int>();
            var uvList = new List<Vector2>();

            switch (shape)
            {
                case Shape.Band: BandTopology(tris, uvList); break;
                case Shape.Tube: TubeTopology(tris, uvList); break;
                default: SheetTopology(tris, uvList); break;
            }

            // fastener: static local geometry appended after the dynamic part
            fastenerStart = mainCount;
            var geo = new Geo();
            if (shape != Shape.Sheet) BuildFastener(geo);
            fastenerCount = geo.p.Count;
            fPos = geo.p.ToArray();
            fNrm = geo.n.ToArray();
            for (int s = 0; s < Slots; s++)
                foreach (int i in geo.tris[s]) tris[s].Add(fastenerStart + i);
            uvList.AddRange(geo.uv);

            // dangling chains after that
            BuildChains(mainCount + fastenerCount, tris, uvList);

            int total = uvList.Count;
            verts = new Vector3[total];
            norms = new Vector3[total];
            uvs = uvList.ToArray();
            for (int i = 0; i < total; i++) norms[i] = Vector3.up;

            var perSub = new List<int>[subCount];
            for (int i = 0; i < subCount; i++) perSub[i] = new List<int>();
            for (int s = 0; s < Slots; s++) perSub[slotSub[s]].AddRange(tris[s]);

            mesh.Clear();
            mesh.indexFormat = total > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = subCount;
            for (int i = 0; i < subCount; i++) mesh.SetTriangles(perSub[i].ToArray(), i, false);
        }

        void BandTopology(List<int>[] tris, List<Vector2> uv)
        {
            BuildRing();
            samples = Mathf.Max(8, Mathf.CeilToInt(Mathf.Max(0.05f, turns) * SegPerTurn)) + 1;
            const int R = BandRing;
            mainCount = samples * R + 2 * (R + 1);
            for (int i = 0; i < samples - 1; i++)
            {
                bool stripe = stripeEvery > 0 && stripeMaterial >= 0 && ((i / 2) % stripeEvery) == stripeEvery / 2;
                for (int k = 0; k < R; k++)
                {
                    int k1 = (k + 1) % R;
                    int a = i * R + k, b = i * R + k1;
                    var list = k < WidthSegs ? tris[stripe ? 2 : 0] : tris[1];   // outer face vs edges / inner face
                    Add(list, a, b, a + R);
                    Add(list, b, b + R, a + R);
                }
            }
            int cs = samples * R, ce = cs + R + 1;   // caps: centre, then ring
            for (int k = 0; k < R; k++)
            {
                int k1 = (k + 1) % R;
                Add(tris[1], cs, cs + 1 + k1, cs + 1 + k);
                Add(tris[1], ce, ce + 1 + k, ce + 1 + k1);
            }
            float U = Mathf.Max(0.05f, turns);
            for (int i = 0; i < samples; i++)
                for (int k = 0; k < R; k++) uv.Add(new Vector2(U * 6f * i / (samples - 1), k / (float)R));
            for (int c = 0; c < 2; c++)
            {
                uv.Add(new Vector2(0.5f, 0.5f));
                for (int k = 0; k < R; k++) uv.Add(new Vector2(0.5f, k / (float)R));
            }
        }

        /// <summary>Stadium cross-section: flat outer face (WidthSegs segments), rounded edge, flat inner face,
        /// rounded edge. a = offset along the arm, b = height above the surface the strap lies on.</summary>
        void BuildRing()
        {
            float hw = Mathf.Max(0.004f, width * 0.5f);
            float t = StrapLayer;
            float rc = t * 0.5f;
            float flat = Mathf.Max(0.001f, hw - rc);
            profCols = WidthSegs + 1;
            for (int j = 0; j <= WidthSegs; j++) colA[j] = -flat + 2f * flat * j / WidthSegs;
            cupAmount = Mathf.Max(0f, cup) * t;

            int k = 0;
            for (int j = 0; j <= WidthSegs; j++, k++) SetRing(k, j, colA[j], t, 0f, 1f);
            for (int e = 0; e < EdgeSteps; e++, k++)
            {
                float ph = Mathf.PI * (e + 1) / (EdgeSteps + 1);
                SetRing(k, WidthSegs, flat + rc * Mathf.Sin(ph), rc + rc * Mathf.Cos(ph), Mathf.Sin(ph), Mathf.Cos(ph));
            }
            for (int j = WidthSegs; j >= 0; j--, k++) SetRing(k, j, colA[j], 0f, 0f, -1f);
            for (int e = 0; e < EdgeSteps; e++, k++)
            {
                float ph = Mathf.PI + Mathf.PI * (e + 1) / (EdgeSteps + 1);
                SetRing(k, 0, -flat + rc * Mathf.Sin(ph), rc + rc * Mathf.Cos(ph), Mathf.Sin(ph), Mathf.Cos(ph));
            }
            for (int i = 0; i < BandRing; i++)
            {
                float x = ringA[i] / hw;
                ringCup[i] = cupAmount * Mathf.Max(0f, 1f - x * x);
            }
        }

        void SetRing(int k, int col, float a, float b, float na, float nb)
        {
            ringCol[k] = col; ringA[k] = a; ringB[k] = b; ringNa[k] = na; ringNb[k] = nb;
        }

        void TubeTopology(List<int>[] tris, List<Vector2> uv)
        {
            profCols = 1;
            colA[0] = 0f;
            samples = Mathf.Max(8, Mathf.CeilToInt(Mathf.Max(0.05f, turns) * SegPerTurn)) + 1;
            const int K = TubeSides;
            mainCount = samples * K + 2 * (K + 1);
            for (int i = 0; i < samples - 1; i++)
                for (int k = 0; k < K; k++)
                {
                    int a = i * K + k, b = i * K + (k + 1) % K;
                    Add(tris[0], a, b, a + K);
                    Add(tris[0], b, b + K, a + K);
                }
            int cs = samples * K, ce = cs + K + 1;   // centre, then ring
            for (int k = 0; k < K; k++)
            {
                int k1 = (k + 1) % K;
                Add(tris[0], cs, cs + 1 + k1, cs + 1 + k);
                Add(tris[0], ce, ce + 1 + k, ce + 1 + k1);
            }
            float U = Mathf.Max(0.05f, turns);
            for (int i = 0; i < samples; i++)
                for (int k = 0; k < K; k++) uv.Add(new Vector2(U * 12f * i / (samples - 1), k / (float)K));
            for (int c = 0; c < 2; c++)
            {
                uv.Add(new Vector2(0.5f, 0.5f));
                for (int k = 0; k < K; k++) uv.Add(new Vector2(0.5f, k / (float)K));
            }
        }

        /// <summary>Sheet: outer + inner surface grids, then rounded rolled hems (HemSteps points from the inner to
        /// the outer surface) along both sides and both ends.</summary>
        void SheetTopology(List<int>[] tris, List<Vector2> uv)
        {
            profCols = 1;
            const int R = SheetRows, C = SheetCols, E = HemSteps;
            int RC = R * C;
            hemSideStart = 2 * RC;
            hemEndStart = hemSideStart + 2 * R * E;
            mainCount = hemEndStart + 2 * C * E;
            sheetR = new float[RC];
            sheetT = new float[RC];
            sheetZv = new float[RC];
            sheetArc = new float[RC];
            sheetInner = new Vector3[RC];
            for (int r = 0; r < R - 1; r++)
                for (int c = 0; c < C - 1; c++)
                {
                    int p00 = r * C + c, p10 = (r + 1) * C + c, p11 = (r + 1) * C + c + 1, p01 = r * C + c + 1;
                    Quad(tris[0], p00, p10, p11, p01);                       // outer (+n)
                    Quad(tris[1], RC + p00, RC + p01, RC + p11, RC + p10);   // inner (-n)
                }
            // side hems: [side][row][k], k = 0 on the inner surface .. E-1 on the outer surface
            for (int r = 0; r < R - 1; r++)
                for (int k = 0; k < E - 1; k++)
                {
                    int a = hemSideStart + r * E + k, b = hemSideStart + (r + 1) * E + k;   // first column (-T)
                    Quad(tris[3], a, b, b + 1, a + 1);
                    a += R * E; b += R * E;                                                 // last column (+T)
                    Quad(tris[3], a, a + 1, b + 1, b);
                }
            // end hems: [end][col][k]
            for (int c = 0; c < C - 1; c++)
                for (int k = 0; k < E - 1; k++)
                {
                    int a = hemEndStart + c * E + k, b = hemEndStart + (c + 1) * E + k;      // elbow end (-Z)
                    Quad(tris[3], a, a + 1, b + 1, b);
                    a += C * E; b += C * E;                                                 // wrist end (+Z)
                    Quad(tris[3], a, b, b + 1, a + 1);
                }
            for (int s = 0; s < 2; s++)
                for (int r = 0; r < R; r++)
                    for (int c = 0; c < C; c++) uv.Add(new Vector2(c / (float)(C - 1), r / (float)(R - 1)));
            for (int s = 0; s < 2; s++)
                for (int r = 0; r < R; r++)
                    for (int k = 0; k < E; k++) uv.Add(new Vector2(s, r / (float)(R - 1)));
            for (int s = 0; s < 2; s++)
                for (int c = 0; c < C; c++)
                    for (int k = 0; k < E; k++) uv.Add(new Vector2(c / (float)(C - 1), s));

            for (int r = 0; r < R; r++)
            {
                float e = Mathf.Abs(2f * r / (R - 1) - 1f);
                rowSag[r] = 1f + 0.4f * e * e;               // corners flop a little more
            }
            for (int c = 0; c < C; c++)
            {
                float e = Mathf.Abs(2f * c / (C - 1) - 1f);
                colSag[c] = Smooth(Mathf.Clamp01((e - 0.45f) / 0.55f));   // only the free edges hang
            }
        }

        static void Add(List<int> t, int a, int b, int c) { t.Add(a); t.Add(b); t.Add(c); }
        static void Quad(List<int> t, int p0, int p1, int p2, int p3) { Add(t, p0, p1, p2); Add(t, p0, p2, p3); }

        const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

        void Upload()
        {
            mesh.SetVertices(verts, 0, verts.Length, UploadFlags);
            mesh.SetNormals(norms, 0, norms.Length, UploadFlags);
            mesh.bounds = fixedBounds;
        }

        // ------------------------------------------------------------------ surface profile

        void BuildProfile()
        {
            var support = SupportOccupant();
            if (support != lastSupport) { ReleaseDecor(); HideDecor(support); }
            lastSupport = support;
            lastPadding = shape == Shape.Sheet ? null : PaddingOccupant();
            lastStrapA = shape == Shape.Sheet ? ActiveStrap(ZoneKind.StrapUpper) : null;
            lastStrapB = shape == Shape.Sheet ? ActiveStrap(ZoneKind.StrapLower) : null;
            fixedBounds = new Bounds(new Vector3(0f, 0f, armLength * 0.5f), new Vector3(0.7f, 0.7f, armLength + 0.7f));
            if (!frame.TryGetFrame(out var o, out var r, out _)) return;
            Quaternion inv = Quaternion.Inverse(r);
            CollectSupport(lastSupport, o, inv);

            if (shape == Shape.Sheet) { BuildSheetProfile(); HideInjuryBand(); return; }

            // the padding under this strap: its span, angles and drawn layer
            var pw = lastPadding != null ? lastPadding.Wrap : null;
            bool pad = pw != null && pw.IsActive;
            float pz0 = 0f, pz1 = 0f, pt0 = 0f, pt1 = 0f, lift = 0f, hemLift = 0f;
            if (pad)
            {
                pz0 = pw.PadZMin; pz1 = pw.PadZMax; pt0 = pw.PadThetaMin; pt1 = pw.PadThetaMax;
                lift = pw.surfaceGap + pw.PadLayer * (1f - PadPinch);   // the strap squeezes the cloth
                hemLift = pw.surfaceGap + pw.HemLayer * 0.8f;
            }
            else if (lastPadding != null)
            {
                // padding without a live wrap (fallback model): keep the old generic lift
                pz0 = zZone - 0.12f; pz1 = zZone + 0.12f; pt0 = -110f * Mathf.Deg2Rad; pt1 = 110f * Mathf.Deg2Rad;
                lift = hemLift = 0.012f;
            }

            // keep the whole strap (width + drift of its turns) on the padding, clear of its hems
            zCenter = zZone;
            float half = StrapSpan();
            if (pz1 - pz0 > 2f * half + 0.03f) zCenter = Mathf.Clamp(zZone, pz0 + half + 0.015f, pz1 - half - 0.015f);
            zCenter = Mathf.Clamp(zCenter, half * 0.5f, armLength - half * 0.5f);

            for (int col = 0; col < profCols; col++)
            {
                float zc = zCenter + colA[col];
                // the padding hugs the arm and the support lies on it: the strap goes round arm + padding + support
                BuildSection(zc, false);
                Array.Copy(section, armSec, ProfileSamples);
                BuildSection(zc, true);
                float cover = pz1 > pz0 ? 1f - Smooth(Mathf.Clamp01((Mathf.Max(pz0 - zc, zc - pz1) + 0.008f) / 0.012f)) : 0f;
                int b = col * ProfileSamples;
                for (int j = 0; j < ProfileSamples; j++)
                {
                    float th = j * TwoPi / ProfileSamples;
                    float padTerm = 0f;
                    if (cover > 0f)
                    {
                        float ang = Mathf.DeltaAngle(0f, th * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                        float inside = Window(ang, pt0, pt1, 8f * Mathf.Deg2Rad);
                        float hem = Mathf.Max(Window(ang, pt0 - 0.12f, pt0 + 0.12f, 0.08f), Window(ang, pt1 - 0.12f, pt1 + 0.12f, 0.08f));
                        padTerm = cover * Mathf.Max(lift * inside, hemLift * hem);
                    }
                    profile[b + j] = Mathf.Max(section[j], armSec[j] + padTerm) + surfaceGap;
                }
            }
        }

        /// <summary>1 inside [lo, hi], fading to 0 over `soft` outside it.</summary>
        static float Window(float x, float lo, float hi, float soft)
        {
            float d = Mathf.Max(lo - x, x - hi);
            if (d <= 0f) return 1f;
            return 1f - Smooth(Mathf.Clamp01(d / Mathf.Max(1e-4f, soft)));
        }

        float StrapSpan()
        {
            float U = Mathf.Max(0.05f, turns);
            return (shape == Shape.Band ? width * 0.5f : tubeRadius) + 0.5f * U * Mathf.Abs(AxialStep());
        }

        /// <summary>Support cross-section (frame XY, convex) from its colliders; empty when there is no support.</summary>
        void CollectSupport(SplintItem support, Vector3 o, Quaternion inv)
        {
            ptCount = 0;
            hullCount = 0;
            if (support == null) return;
            colBuf.Clear();
            support.GetComponentsInChildren(false, colBuf);
            foreach (var c in colBuf)
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                var ct = c.transform;
                Vector3 ls = ct.lossyScale;
                float sMax = Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z)));
                if (c is BoxCollider box)
                {
                    Vector3 h = box.size * 0.5f;
                    for (int k = 0; k < 8; k++)
                    {
                        Vector3 corner = box.center + new Vector3((k & 1) == 0 ? -h.x : h.x, (k & 2) == 0 ? -h.y : h.y, (k & 4) == 0 ? -h.z : h.z);
                        AddPoint(ToFrame(ct.TransformPoint(corner), o, inv));
                    }
                }
                else if (c is CapsuleCollider cap)
                {
                    Vector3 ax = cap.direction == 0 ? Vector3.right : (cap.direction == 1 ? Vector3.up : Vector3.forward);
                    float halfLen = Mathf.Max(0f, cap.height * 0.5f - cap.radius);
                    float rad = cap.radius * sMax * 1.2f;   // bark / rolled paper is a little lumpier than the capsule
                    Vector2 a = ToFrame(ct.TransformPoint(cap.center + ax * halfLen), o, inv);
                    Vector2 b = ToFrame(ct.TransformPoint(cap.center - ax * halfLen), o, inv);
                    AddCircle(a, rad, 16);
                    if ((a - b).sqrMagnitude > 1e-8f) AddCircle(b, rad, 16);
                }
                else if (c is SphereCollider sph)
                {
                    AddCircle(ToFrame(ct.TransformPoint(sph.center), o, inv), sph.radius * sMax, 16);
                }
            }
            if (ptCount >= 3) ComputeHull();
        }

        /// <summary>Cross-section radius around the arm at z, into section[]: the larger of the measured skin and the
        /// support, then a morphological closing over bridgeAngle (fills narrow dips such as the crease under the
        /// support, never lowers anything) and a light smoothing.</summary>
        void BuildSection(float z, bool withSupport = true)
        {
            float bridge = shape == Shape.Sheet ? bridgeAngle : strapBridgeAngle;
            float t = armLength > 1e-4f ? Mathf.Clamp01(z / armLength) : 0.5f;
            const int N = ProfileSamples;
            for (int j = 0; j < N; j++)
            {
                float th = j * TwoPi / N;
                float skin = frame.SurfaceRadius(t, th);
                float sup = withSupport && hullCount >= 3 ? RayPoly(new Vector2(Mathf.Sin(th), Mathf.Cos(th))) : 0f;
                section[j] = Mathf.Max(skin, sup);
            }
            int w = Mathf.Clamp(Mathf.RoundToInt(bridge * 0.5f / 360f * N), 0, N / 4);
            if (w > 0)
            {
                for (int j = 0; j < N; j++)                       // dilate
                {
                    float m = section[j];
                    for (int k = -w; k <= w; k++) m = Mathf.Max(m, section[(j + k + N) % N]);
                    secTmp[j] = m;
                }
                for (int j = 0; j < N; j++)                       // erode -> closing
                {
                    float m = secTmp[j];
                    for (int k = -w; k <= w; k++) m = Mathf.Min(m, secTmp[(j + k + N) % N]);
                    section[j] = Mathf.Max(section[j], m);
                }
            }
            for (int pass = 0; pass < 2; pass++)
            {
                for (int j = 0; j < N; j++)
                    secTmp[j] = 0.25f * section[(j + N - 1) % N] + 0.5f * section[j] + 0.25f * section[(j + 1) % N];
                for (int j = 0; j < N; j++) section[j] = Mathf.Max(secTmp[j], section[j] - 0.0006f);
            }
        }

        float SectionAt(float theta)
        {
            float x = Mathf.Repeat(theta, TwoPi) / TwoPi * ProfileSamples;
            int j0 = Mathf.FloorToInt(x);
            float f = x - j0;
            j0 %= ProfileSamples;
            return Mathf.Lerp(section[j0], section[(j0 + 1) % ProfileSamples], f);
        }

        void BuildSheetProfile()
        {
            const int R = SheetRows, C = SheetCols;
            float half = Mathf.Clamp(Mathf.Min(sheetHalfAngle, 105f), 30f, 105f);
            float asym = Mathf.Clamp(sheetAsymmetry, 0f, 30f);
            float t0 = -(half - asym) * Mathf.Deg2Rad, t1 = (half + asym) * Mathf.Deg2Rad;
            PadThetaMin = t0;
            PadThetaMax = t1;
            for (int c = 0; c < C; c++) colTheta[c] = Mathf.Lerp(t0, t1, c / (float)(C - 1));

            // span along the arm: centred on the zone, kept inside elbow and wrist
            const float margin = 0.012f;
            float len = Mathf.Min(sheetLength, armLength - 2f * margin);
            float z0 = Mathf.Clamp(zZone - len * 0.5f, margin, armLength - margin - len);
            float z1 = z0 + len;
            zCenter = (z0 + z1) * 0.5f;
            PadZMin = z0;
            PadZMax = z1;

            // where the straps cinch the cloth
            float sa = 0f, ha = 0f, sb = 0f, hb = 0f;
            if (lastStrapA != null) { sa = lastStrapA.Wrap.StrapZ; ha = lastStrapA.Wrap.StrapHalfSpan; }
            if (lastStrapB != null) { sb = lastStrapB.Wrap.StrapZ; hb = lastStrapB.Wrap.StrapHalfSpan; }

            float layer = PadLayer, hemT = HemLayer;
            float maxAbs = Mathf.Max(-t0, t1);
            for (int r = 0; r < R; r++)
            {
                float v = r / (float)(R - 1);
                float zr = Mathf.Lerp(z0, z1, v);
                BuildSection(zr, false);   // laid along the forearm, under the support
                float pinch = 0f;
                if (lastStrapA != null) pinch = Mathf.Max(pinch, 1f - Smooth(Mathf.Clamp01((Mathf.Abs(zr - sa) - ha) / 0.012f)));
                if (lastStrapB != null) pinch = Mathf.Max(pinch, 1f - Smooth(Mathf.Clamp01((Mathf.Abs(zr - sb) - hb) / 0.012f)));
                float rowHem = r == 0 || r == R - 1 ? 1f : (r == 1 || r == R - 2 ? 0.45f : 0f);
                float top = 0f;
                for (int c = 0; c < C; c++)
                {
                    int i = r * C + c;
                    float th = colTheta[c];
                    float side = Smooth(Mathf.Clamp01(Mathf.Abs(th) / maxAbs));
                    // low-frequency wrinkles (deterministic), only ever lifting the cloth off the surface
                    float wave = 0.5f + 0.5f * (0.6f * Mathf.Sin(th * 6f + zr * 9f + 0.7f) + 0.4f * Mathf.Sin(th * 11f - zr * 15f + 2.3f));
                    float wr = wrinkle * (0.55f + 0.45f * side) * wave * (1f - pinch);
                    // the longer (underside) edge falls a little away from the arm
                    float fold = th > 0f ? 0.003f * Smooth(Mathf.Clamp01((th - 1.45f) / 0.6f)) : 0f;
                    sheetR[i] = SectionAt(th) + surfaceGap + wr + fold;
                    float colHem = c == 0 || c == C - 1 ? 1f : (c == 1 || c == C - 2 ? 0.45f : 0f);
                    float hem = Mathf.Max(rowHem, colHem);
                    sheetT[i] = Mathf.Lerp(layer, hemT, hem) * (1f - PadPinch * pinch);
                    // soft, irregular hems at both ends
                    float zOff = r == 0 ? 0.004f * Mathf.Sin(c * 0.33f + 0.4f) + 0.0015f * Mathf.Sin(c * 0.9f + 1.7f)
                               : r == R - 1 ? 0.004f * Mathf.Sin(c * 0.29f + 2.2f) + 0.0015f * Mathf.Sin(c * 0.8f + 0.3f) : 0f;
                    sheetZv[i] = Mathf.Clamp(zr + zOff, 0.004f, armLength - 0.004f);
                    top = Mathf.Max(top, Mathf.Cos(th) * sheetR[i]);
                }
                sheetTop[r] = top;
                // signed arc length from the column nearest the top (the flat state before draping)
                int c0 = 0;
                for (int c = 1; c < C; c++) if (Mathf.Abs(colTheta[c]) < Mathf.Abs(colTheta[c0])) c0 = c;
                sheetArc[r * C + c0] = colTheta[c0] * sheetR[r * C + c0];
                for (int c = c0 + 1; c < C; c++) sheetArc[r * C + c] = sheetArc[r * C + c - 1] + (Draped(r, c) - Draped(r, c - 1)).magnitude;
                for (int c = c0 - 1; c >= 0; c--) sheetArc[r * C + c] = sheetArc[r * C + c + 1] - (Draped(r, c + 1) - Draped(r, c)).magnitude;
            }
        }

        Vector2 Draped(int r, int c)
        {
            float th = colTheta[c];
            float rho = sheetR[r * SheetCols + c];
            return new Vector2(Mathf.Sin(th) * rho, Mathf.Cos(th) * rho);
        }

        static Vector2 ToFrame(Vector3 world, Vector3 o, Quaternion inv)
        {
            Vector3 l = inv * (world - o);
            return new Vector2(l.x, l.y);
        }

        void AddCircle(Vector2 c, float radius, int n)
        {
            for (int i = 0; i < n; i++)
            {
                float a = i * TwoPi / n;
                AddPoint(c + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * radius);
            }
        }

        void AddPoint(Vector2 p) { if (ptCount < pts.Length) pts[ptCount++] = p; }

        /// <summary>Andrew's monotone chain (counter-clockwise), allocation-free.</summary>
        void ComputeHull()
        {
            for (int i = 1; i < ptCount; i++)
            {
                Vector2 key = pts[i];
                int j = i - 1;
                while (j >= 0 && (pts[j].x > key.x || (pts[j].x == key.x && pts[j].y > key.y))) { pts[j + 1] = pts[j]; j--; }
                pts[j + 1] = key;
            }
            int k = 0;
            for (int i = 0; i < ptCount; i++)
            {
                while (k >= 2 && Cross(hull[k - 2], hull[k - 1], pts[i]) <= 0f) k--;
                hull[k++] = pts[i];
            }
            for (int i = ptCount - 2, lower = k + 1; i >= 0; i--)
            {
                while (k >= lower && Cross(hull[k - 2], hull[k - 1], pts[i]) <= 0f) k--;
                hull[k++] = pts[i];
            }
            hullCount = Mathf.Max(0, k - 1);
        }

        static float Cross(Vector2 o, Vector2 a, Vector2 b) { return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x); }

        /// <summary>Farthest distance from the arm axis along dir at which the ray leaves the support polygon
        /// (0 when it misses it).</summary>
        float RayPoly(Vector2 dir)
        {
            float best = 0f;
            for (int i = 0; i < hullCount; i++)
            {
                Vector2 a = hull[i], b = hull[(i + 1) % hullCount];
                Vector2 e = b - a;
                float denom = dir.x * e.y - dir.y * e.x;
                if (Mathf.Abs(denom) < 1e-9f) continue;
                float t = (a.x * e.y - a.y * e.x) / denom;
                float s = (a.x * dir.y - a.y * dir.x) / denom;
                if (t > 0f && s >= -1e-4f && s <= 1.0001f && t > best) best = t;
            }
            return best;
        }

        float ProfileRho(int col, float theta)
        {
            float x = Mathf.Repeat(theta, TwoPi) / TwoPi * ProfileSamples;
            int j0 = Mathf.FloorToInt(x);
            float f = x - j0;
            j0 %= ProfileSamples;
            int b = col * ProfileSamples;
            return Mathf.Lerp(profile[b + j0], profile[b + (j0 + 1) % ProfileSamples], f);
        }

        /// <summary>Base radius and outward XY normal of a strap profile column at angle theta.</summary>
        void EvalProfile(int col, float theta, out float rho, out Vector2 normal)
        {
            float x = Mathf.Repeat(theta, TwoPi) / TwoPi * ProfileSamples;
            int j0 = Mathf.FloorToInt(x);
            float f = x - j0;
            j0 %= ProfileSamples;
            int j1 = (j0 + 1) % ProfileSamples;
            int b = col * ProfileSamples;
            rho = Mathf.Lerp(profile[b + j0], profile[b + j1], f);
            float dRho = (profile[b + j1] - profile[b + j0]) / (TwoPi / ProfileSamples);
            float sn = Mathf.Sin(theta), cs = Mathf.Cos(theta);
            // P = rho * (sin, cos); dP/dtheta = dRho * (sin, cos) + rho * (cos, -sin); outward n = (-T.y, T.x)
            Vector2 tan = new Vector2(dRho * sn + rho * cs, dRho * cs - rho * sn);
            normal = new Vector2(-tan.y, tan.x);
            float m = normal.magnitude;
            normal = m > 1e-9f ? normal / m : new Vector2(sn, cs);
        }

        // ------------------------------------------------------------------ hidden decorations

        static readonly Dictionary<Renderer, Material[]> decorOriginal = new Dictionary<Renderer, Material[]>();
        static readonly Dictionary<Renderer, int> decorCount = new Dictionary<Renderer, int>();
        static readonly Dictionary<Renderer, int> bandCount = new Dictionary<Renderer, int>();

        /// <summary>Leaf sprigs and twigs on the support would poke through the cloth: when their materials (names
        /// containing "Leaf" or "Twig") are the support model's trailing submeshes, drop them while this wrap covers
        /// the support (a renderer draws no submesh that has no material). Restored on Clear / support change.</summary>
        void HideDecor(SplintItem support)
        {
            if (support == null) return;
            Renderer target = null;
            int keep = -1;
            foreach (var rend in support.GetComponentsInChildren<MeshRenderer>(false))
            {
                var mats = decorOriginal.TryGetValue(rend, out var orig) ? orig : rend.sharedMaterials;
                int n = mats.Length;
                while (n > 1 && IsDecor(mats[n - 1])) n--;
                if (n < mats.Length) { target = rend; keep = n; break; }
            }
            if (target == null) return;
            if (!decorOriginal.ContainsKey(target))
            {
                var orig = target.sharedMaterials;
                decorOriginal[target] = orig;
                decorCount[target] = 0;
                var reduced = new Material[keep];
                Array.Copy(orig, reduced, keep);
                target.sharedMaterials = reduced;
            }
            decorCount[target]++;
            hiddenDecor = target;
        }

        /// <summary>Leaf / twig decoration on a support (builder materials L_ItemLeaf, ...Twig...).</summary>
        static bool IsDecor(Material m)
        {
            if (m == null) return false;
            return m.name.IndexOf("Leaf", StringComparison.OrdinalIgnoreCase) >= 0 || m.name.IndexOf("Twig", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void ReleaseDecor()
        {
            var t = hiddenDecor;
            hiddenDecor = null;
            if (t == null || !decorCount.TryGetValue(t, out var n)) return;
            if (--n > 0) { decorCount[t] = n; return; }
            t.sharedMaterials = decorOriginal[t];
            decorOriginal.Remove(t);
            decorCount.Remove(t);
        }

        /// <summary>The orange injury band is wider than the arm; the hugging padding covers it, so hide it.</summary>
        void HideInjuryBand()
        {
            if (hiddenBand != null || frame == null) return;
            var aligner = frame.GetComponent<ArmZoneAligner>();
            var band = aligner != null && aligner.injuryBand != null ? aligner.injuryBand.GetComponent<Renderer>() : null;
            if (band == null) return;
            bandCount.TryGetValue(band, out var n);
            if (n == 0) band.enabled = false;
            bandCount[band] = n + 1;
            hiddenBand = band;
        }

        void ReleaseHidden()
        {
            ReleaseDecor();
            var b = hiddenBand;
            hiddenBand = null;
            if (b == null || !bandCount.TryGetValue(b, out var n)) return;
            if (--n > 0) { bandCount[b] = n; return; }
            bandCount.Remove(b);
            b.enabled = true;
        }

        // ------------------------------------------------------------------ evaluation (per animated frame)

        void EvaluateBody()
        {
            if (verts == null) return;
            if (shape == Shape.Sheet) EvaluateSheet();
            else EvaluateStrap();
        }

        float AxialStep()
        {
            if (axialStepPerTurn >= 0f) return axialStepPerTurn;
            return shape == Shape.Tube ? tubeRadius * 2.6f : width * 0.12f;
        }

        float LayerStep() { return shape == Shape.Tube ? tubeRadius * 0.4f : StrapLayer * 1.15f; }

        void EvaluateStrap()
        {
            if (verts == null) return;
            float U = Mathf.Max(0.05f, turns);
            float a = wrapSeconds > 0f ? Mathf.Clamp01(animT / wrapSeconds) : 1f;
            float reveal = Smooth(Mathf.Clamp01(a / 0.8f));
            float tight = Smooth(Mathf.Clamp01((a - 0.45f) / 0.55f));
            float uVis = Mathf.Max(0.002f, U * reveal);
            float loose = Mathf.Max(0f, slack) * (1f - tight);
            float cinch = cinchT >= 0f && cinchSeconds > 0f ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(cinchT / cinchSeconds)) : 0f;
            float squeeze = -cinchDepth * cinch;
            float layer = LayerStep(), axial = AxialStep(), t = StrapLayer;
            Vector3 Z = Vector3.forward;
            int mid = profCols / 2;
            int midB = profCols > 1 ? mid - 1 : mid;
            int R = shape == Shape.Band ? BandRing : TubeSides;

            Vector3 endC = Vector3.zero, endN = Vector3.up, endT = Vector3.right, startT = Vector3.right;
            for (int i = 0; i < samples; i++)
            {
                float u = Mathf.Min(U * i / (samples - 1), uVis);
                float theta = thetaStart + u * TwoPi;
                float sn = Mathf.Sin(theta), cs = Mathf.Cos(theta);
                float extra = u * layer + loose + squeeze;
                float sag = loose * 0.6f;   // the loose loop sags a little before it is pulled tight
                float zBase = zCenter + (u - U * 0.5f) * axial;
                for (int c = 0; c < profCols; c++)
                {
                    EvalProfile(c, theta, out float rho, out Vector2 n2);
                    float rad = rho + extra;
                    colP[c] = new Vector3(sn * rad, cs * rad - sag, zBase + colA[c]);
                    colN[c] = new Vector3(n2.x, n2.y, 0f);
                }
                Vector3 nMid = (colN[mid] + colN[midB]).normalized;
                Vector3 tMid = new Vector3(nMid.y, -nMid.x, 0f);
                if (i == 0) startT = tMid;

                int b = i * R;
                if (shape == Shape.Band)
                {
                    for (int k = 0; k < R; k++)
                    {
                        int c = ringCol[k];
                        Vector3 nc = colN[c];
                        verts[b + k] = colP[c] + Z * (ringA[k] - colA[c]) + nc * (ringB[k] + ringCup[k]);
                        norms[b + k] = (nc * ringNb[k] + Z * ringNa[k]).normalized;
                    }
                    endC = (colP[mid] + colP[midB]) * 0.5f + nMid * (t + cupAmount);
                }
                else
                {
                    Vector3 centre = colP[0] + colN[0] * tubeRadius;
                    for (int k = 0; k < R; k++)
                    {
                        float phi = k * TwoPi / R;
                        Vector3 d = colN[0] * Mathf.Cos(phi) + Z * Mathf.Sin(phi);
                        verts[b + k] = centre + d * tubeRadius;
                        norms[b + k] = d;
                    }
                    endC = centre + colN[0] * tubeRadius;
                }
                endN = nMid;
                endT = tMid;
            }

            // end caps (start at u = 0, end at the current tip): centre of the ring + a copy of the ring
            Cap(samples * R, 0, R, -startT);
            Cap(samples * R + R + 1, (samples - 1) * R, R, endT);

            // fastener on the strap's outer surface, centred on the strap so it never overhangs the padding
            endC.z = zCenter;
            pivotLocal = endC;
            pivotRot = Quaternion.LookRotation(Z, endN);
            float pop;
            if (fastenerPopSeconds <= 0f) pop = animT >= wrapSeconds ? 1f : 0f;
            else pop = EaseOutBack(Mathf.Clamp01((animT - wrapSeconds) / fastenerPopSeconds), 1.7f);
            fastenerScale = Mathf.Max(0f, pop) * (1f + 0.12f * cinch);
            for (int i = 0; i < fastenerCount; i++)
            {
                verts[fastenerStart + i] = pivotLocal + pivotRot * (fPos[i] * fastenerScale);
                norms[fastenerStart + i] = pivotRot * fNrm[i];
            }
        }

        void Cap(int at, int ring, int R, Vector3 facing)
        {
            Vector3 c = Vector3.zero;
            for (int k = 0; k < R; k++) c += verts[ring + k];
            c /= R;
            verts[at] = c;
            norms[at] = facing;
            for (int k = 0; k < R; k++)
            {
                verts[at + 1 + k] = verts[ring + k];
                norms[at + 1 + k] = facing;
            }
        }

        void EvaluateSheet()
        {
            if (verts == null || sheetInner == null) return;
            const int R = SheetRows, C = SheetCols, E = HemSteps;
            int RC = R * C;
            float a = wrapSeconds > 0f ? Mathf.Clamp01(animT / wrapSeconds) : 1f;
            float lift = (1f - Smooth(Mathf.Clamp01(a / 0.3f))) * 0.035f;   // starts a little above, settles down
            const float maxDelay = 0.35f;
            float halfCols = (C - 1) * 0.5f;

            for (int r = 0; r < R; r++)
            {
                for (int c = 0; c < C; c++)
                {
                    int i = r * C + c;
                    float edge = Mathf.Abs(c - halfCols) / halfCols;             // centre drapes first, edges follow
                    float pc = Mathf.Clamp01((a - maxDelay * edge) / (1f - maxDelay));
                    float e = EaseOutBack(pc, overshoot);
                    float th = colTheta[c];
                    float rho = sheetR[i];
                    float z = sheetZv[i];
                    Vector3 draped = new Vector3(Mathf.Sin(th) * rho, Mathf.Cos(th) * rho, z);
                    Vector3 flat = new Vector3(sheetArc[i], sheetTop[r] + lift, z);
                    Vector3 pos = Vector3.LerpUnclamped(flat, draped, e) + sagX[c] * rowSag[r];
                    // never sink into the arm / support
                    float rr = Mathf.Sqrt(pos.x * pos.x + pos.y * pos.y);
                    if (rr < rho && rr > 1e-6f) { float k = rho / rr; pos.x *= k; pos.y *= k; }
                    sheetInner[i] = pos;
                }
            }

            // normals: cheap finite differences over the grid (n = dRow x dCol, i.e. Z x T); outer = inner + n * t
            for (int r = 0; r < R; r++)
            {
                int r0 = Mathf.Max(0, r - 1), r1 = Mathf.Min(R - 1, r + 1);
                for (int c = 0; c < C; c++)
                {
                    int c0 = Mathf.Max(0, c - 1), c1 = Mathf.Min(C - 1, c + 1);
                    int i = r * C + c;
                    Vector3 n = Vector3.Cross(sheetInner[r1 * C + c] - sheetInner[r0 * C + c], sheetInner[r * C + c1] - sheetInner[r * C + c0]);
                    float m = n.magnitude;
                    n = m > 1e-12f ? n / m : Vector3.up;
                    verts[i] = sheetInner[i] + n * sheetT[i];
                    norms[i] = n;
                    verts[RC + i] = sheetInner[i];
                    norms[RC + i] = -n;
                }
            }

            // rolled hems: half-round from the inner to the outer surface, bulging outward past the cloth edge
            for (int r = 0; r < R; r++)
            {
                int i0 = r * C, i1 = r * C + C - 1;
                Vector3 tA = sheetInner[i0] - sheetInner[i0 + 1];
                Vector3 tB = sheetInner[i1] - sheetInner[i1 - 1];
                Hem(hemSideStart + r * E, RC + i0, i0, tA);
                Hem(hemSideStart + R * E + r * E, RC + i1, i1, tB);
            }
            for (int c = 0; c < C; c++)
            {
                int i0 = c, i1 = (R - 1) * C + c;
                Vector3 zA = sheetInner[i0] - sheetInner[C + c];
                Vector3 zB = sheetInner[i1] - sheetInner[i1 - C];
                Hem(hemEndStart + c * E, RC + i0, i0, zA);
                Hem(hemEndStart + C * E + c * E, RC + i1, i1, zB);
            }
        }

        /// <summary>Writes a half-round hem strip: E points from verts[inner] to verts[outer], bulging along out.</summary>
        void Hem(int at, int inner, int outer, Vector3 outDir)
        {
            Vector3 pi = verts[inner], po = verts[outer];
            Vector3 m = (pi + po) * 0.5f;
            Vector3 h = (po - pi) * 0.5f;
            float rad = h.magnitude;
            Vector3 hn = rad > 1e-7f ? h / rad : Vector3.up;
            Vector3 b = Vector3.ProjectOnPlane(outDir, hn);
            b = b.sqrMagnitude > 1e-12f ? b.normalized : Vector3.Cross(hn, Vector3.forward).normalized;
            for (int k = 0; k < HemSteps; k++)
            {
                float ph = Mathf.PI * k / (HemSteps - 1);
                float cs = Mathf.Cos(ph), sn = Mathf.Sin(ph);
                verts[at + k] = m - h * cs + b * (rad * sn);
                norms[at + k] = (-hn * cs + b * sn).normalized;
            }
        }

        static float Smooth(float x) { return x * x * (3f - 2f * x); }

        static float EaseOutBack(float x, float s)
        {
            float c3 = s + 1f;
            float y = x - 1f;
            return 1f + c3 * y * y * y + s * y * y;
        }

        // ------------------------------------------------------------------ chains: setup + rendering

        void BuildChains(int vertStart, List<int>[] tris, List<Vector2> uv)
        {
            var defs = new List<Chain>();
            var rest = new List<Vector3>();
            float w = width, t = StrapLayer, tr = Mathf.Max(0.0015f, tubeRadius);
            if (shape != Shape.Sheet)
            {
                switch (fastener)
                {
                    case Fastener.Knot:
                    {
                        // a flat square knot on the player-facing side, with two long tails that leave the band over
                        // its edges and hang down from it under gravity
                        float ky = Mathf.Max(0.003f, 0.09f * w);
                        for (int s = -1; s <= 1; s += 2)
                            AddLine(defs, rest, new Vector3(0.004f, ky * 0.4f, s * (0.5f * w * 0.6f)), new Vector3(0.5f, -0.8f, s * 0.3f), 0.14f, 12, 0f,
                                0.28f * w, t * 0.5f, 0.45f, 0, -1, true, true);
                        break;
                    }
                    case Fastener.Buckle:
                        AddLine(defs, rest, new Vector3(0.016f, 0.0015f, 0f), new Vector3(1f, -0.45f, 0f), 0.07f, 9, 0f,
                            0.47f * w, t * 0.5f, 0.55f, 0, -1, true, false);
                        break;
                    case Fastener.CamBuckle:
                        AddLine(defs, rest, new Vector3(0.018f, 0.002f, 0f), new Vector3(1f, -0.45f, 0f), 0.08f, 9, 0f,
                            0.47f * w, t * 0.5f, 0.9f, 0, -1, true, false);
                        break;
                    case Fastener.Bow:
                    {
                        for (int s = -1; s <= 1; s += 2)
                        {
                            var loop = new Vector3[10];
                            for (int i = 0; i < loop.Length; i++)
                            {
                                float a = i / (float)(loop.Length - 1) * TwoPi;
                                loop[i] = new Vector3(s * (0.0135f - Mathf.Cos(a) * 0.0125f), 0.003f + Mathf.Sin(a) * 0.0015f, Mathf.Sin(a) * 0.0075f);
                            }
                            AddChain(defs, rest, loop, tr, tr, 1f, 0, -1, true, false, false);
                        }
                        for (int s = -1; s <= 1; s += 2)
                            AddLine(defs, rest, new Vector3(s * 0.002f, 0.002f, 0.002f), new Vector3(s * 0.35f, -0.75f, 0.45f), 0.075f, 10, 0f,
                                tr, tr, 1f, 0, 3, true, true);
                        break;
                    }
                }
            }

            chains = defs.ToArray();
            cRest = rest.ToArray();
            int nodes = cRest.Length;
            cPos = new Vector3[nodes];
            cPrev = new Vector3[nodes];
            nodeLocal = new Vector3[nodes];
            cLen = new float[nodes];
            foreach (var ch in chains)
                for (int i = 0; i < ch.count - 1; i++) cLen[ch.node0 + i] = Vector3.Distance(cRest[ch.node0 + i], cRest[ch.node0 + i + 1]);

            // topology
            int v = vertStart;
            const int S = ChainSides;
            foreach (var ch in chains)
            {
                ch.vert0 = v;
                for (int i = 0; i < ch.count - 1; i++)
                {
                    var list = tris[(ch.lastSlot >= 0 && i == ch.count - 2) ? ch.lastSlot : ch.slot];
                    for (int k = 0; k < S; k++)
                    {
                        int a = v + i * S + k, b = v + i * S + (k + 1) % S;
                        Add(list, a, b, a + S);
                        Add(list, b, b + S, a + S);
                    }
                }
                for (int i = 0; i < ch.count; i++)
                    for (int k = 0; k < S; k++) uv.Add(new Vector2(i / (float)(ch.count - 1), k / (float)S));
                v += ch.count * S;
                if (ch.cap)
                {
                    var list = tris[ch.lastSlot >= 0 ? ch.lastSlot : ch.slot];
                    for (int k = 0; k < S; k++) Add(list, v, v + 1 + k, v + 1 + (k + 1) % S);
                    uv.Add(new Vector2(1f, 0.5f));
                    for (int k = 0; k < S; k++) uv.Add(new Vector2(1f, k / (float)S));
                    v += S + 1;
                }
            }
        }

        static void AddLine(List<Chain> defs, List<Vector3> rest, Vector3 start, Vector3 dir, float length, int nodes, float curl,
            float halfW, float halfT, float taper, int slot, int lastSlot, bool cap, bool tail)
        {
            dir.Normalize();
            var p = new Vector3[nodes];
            for (int i = 0; i < nodes; i++)
            {
                float f = i / (float)(nodes - 1);
                p[i] = start + dir * (length * f) + Vector3.down * (curl * length * f * f);
            }
            AddChain(defs, rest, p, halfW, halfT, taper, slot, lastSlot, false, cap, tail);
        }

        static void AddChain(List<Chain> defs, List<Vector3> rest, Vector3[] p, float halfW, float halfT, float taper, int slot, int lastSlot, bool pinLast, bool cap, bool tail)
        {
            defs.Add(new Chain { node0 = rest.Count, count = p.Length, halfW = halfW, halfT = halfT, taper = taper, slot = slot, lastSlot = lastSlot, pinLast = pinLast, cap = cap, tail = tail && !pinLast });
            rest.AddRange(p);
        }

        Vector3 Anchor(int n, Vector3 oRender, Quaternion r)
        {
            return oRender + r * (pivotLocal + pivotRot * (cRest[n] * fastenerScale));
        }

        /// <summary>Writes the chain ribbons / tubes into the vertex arrays (frame-local).</summary>
        void EvaluateChains(Vector3 oRender, Quaternion r)
        {
            if (chains.Length == 0 || verts == null) return;
            Quaternion inv = Quaternion.Inverse(r);
            Vector3 refUp = pivotRot * Vector3.up;
            const int S = ChainSides;
            foreach (var ch in chains)
            {
                int n0 = ch.node0, cnt = ch.count;
                // asleep: keep the last arm-space shape (it rides along rigidly with the arm)
                if (!chainsSimulating || simAwake)
                    for (int i = 0; i < cnt; i++)
                    {
                        int n = n0 + i;
                        nodeLocal[n] = chainsSimulating ? inv * (cPos[n] - oRender) : pivotLocal + pivotRot * (cRest[n] * fastenerScale);
                    }
                float grow = chainsSimulating ? 1f : Mathf.Max(0f, fastenerScale);
                Vector3 T = Vector3.right;
                for (int i = 0; i < cnt; i++)
                {
                    int n = n0 + i;
                    T = nodeLocal[n0 + Mathf.Min(cnt - 1, i + 1)] - nodeLocal[n0 + Mathf.Max(0, i - 1)];
                    T = T.sqrMagnitude > 1e-14f ? T.normalized : pivotRot * Vector3.right;
                    // flat ribbons lie against the arm: their wide side faces away from the axis
                    Vector3 up = refUp;
                    if (chainsSimulating)
                    {
                        Vector3 radial = new Vector3(nodeLocal[n].x, nodeLocal[n].y, 0f);
                        if (radial.sqrMagnitude > 1e-8f) up = radial.normalized;
                    }
                    Vector3 W = Vector3.Cross(up, T);
                    if (W.sqrMagnitude < 1e-8f) W = Vector3.Cross(Vector3.forward, T);
                    W.Normalize();
                    Vector3 N = Vector3.Cross(T, W);
                    float f = cnt > 1 ? i / (float)(cnt - 1) : 0f;
                    float s = Mathf.Lerp(1f, ch.taper, f) * (ch.lastSlot >= 0 && i >= cnt - 2 ? 1.25f : 1f);
                    float hw = ch.halfW * s * grow, ht = ch.halfT * s * grow;
                    int b = ch.vert0 + i * S;
                    for (int k = 0; k < S; k++)
                    {
                        float phi = k * TwoPi / S;
                        float c = Mathf.Cos(phi), sn = Mathf.Sin(phi);
                        verts[b + k] = nodeLocal[n] + W * (c * hw) + N * (sn * ht);
                        norms[b + k] = (W * (c / ch.halfW) + N * (sn / ch.halfT)).normalized;
                    }
                }
                if (ch.cap)
                {
                    int at = ch.vert0 + cnt * S, last = ch.vert0 + (cnt - 1) * S;
                    verts[at] = nodeLocal[n0 + cnt - 1];
                    norms[at] = T;
                    for (int k = 0; k < S; k++) { verts[at + 1 + k] = verts[last + k]; norms[at + 1 + k] = T; }
                }
            }
        }

        // ------------------------------------------------------------------ secondary motion

        void ResetMotion()
        {
            motionInit = false;
            accum = 0f;
            quietTime = 0f;
            lagX = lagV = Vector3.zero;
            vPrev = pendingDv = Vector3.zero;
            for (int c = 0; c < SheetCols; c++) { sagX[c] = Vector3.zero; sagV[c] = Vector3.zero; }
            chainsSimulating = false;
            SecondaryMotion = 0f;
        }

        /// <summary>Starts the chains from their tied shape, lifted out of the arm / padding. The tied shape itself is
        /// left alone: the tails only feel a weak pull towards it, so they hang under gravity.</summary>
        void InitChains(Vector3 oRender, Quaternion r)
        {
            chainsSimulating = true;
            SnapChains(oRender, r);
            simAwake = true;
            quietTime = 0f;
        }

        void SnapChains(Vector3 oRender, Quaternion r)
        {
            Quaternion inv = Quaternion.Inverse(r);
            foreach (var ch in chains)
            {
                float nodeR = Mathf.Min(ch.halfW, ch.halfT);
                for (int i = 0; i < ch.count; i++)
                {
                    int n = ch.node0 + i;
                    Vector3 p = Anchor(n, oRender, r);
                    if (!Pinned(ch, i)) p = ProjectOut(p, oRender, r, inv, nodeR);
                    cPos[n] = cPrev[n] = p;
                }
            }
        }

        /// <summary>Advances the cosmetic simulation by dt in fixed sub-steps. Returns true while awake.</summary>
        bool StepSecondary(Vector3 o, Quaternion r, float dt)
        {
            if (!motionInit)
            {
                motionInit = true;
                oPrev = o; rPrev = r; vPrev = Vector3.zero;
                gRef = Quaternion.Inverse(r) * Vector3.down;
            }

            // arm motion: velocity / acceleration of the frame origin; big jumps are teleports (no impulse)
            Vector3 delta = o - oPrev;
            bool teleport = delta.sqrMagnitude > 0.25f * 0.25f || Quaternion.Angle(r, rPrev) > 75f;
            // the arm's change of velocity is accumulated until a fixed sub-step consumes it, so the kick is the
            // same at any frame rate
            Vector3 dv = Vector3.zero;
            if (teleport) { vPrev = Vector3.zero; pendingDv = Vector3.zero; }
            else
            {
                Vector3 v = delta / dt;
                dv = Vector3.ClampMagnitude(v - vPrev, 3f);
                pendingDv = Vector3.ClampMagnitude(pendingDv + dv, 3f);
                vPrev = v;
            }
            oPrev = o; rPrev = r;

            Vector3 gLocal = Quaternion.Inverse(r) * Vector3.down;
            if (teleport) SnapSecondary(o, r, gLocal);
            // wake on acceleration or once gravity has turned noticeably in arm space since we settled.
            // Smooth rigid motion of the arm needs no simulation: asleep, everything rides along in arm space.
            if (teleport || dv.sqrMagnitude > 0.002f * 0.002f || (gLocal - gRef).sqrMagnitude > 2.5e-5f)
            {
                if (!simAwake && !teleport && chainsSimulating)
                    for (int n = 0; n < cRest.Length; n++) cPos[n] = cPrev[n] = o + lagX + r * nodeLocal[n];
                simAwake = true;
                quietTime = 0f;
            }
            if (simAwake) gRef = gLocal;

            bool wantChains = chains.Length > 0 && !chainsSimulating && animT >= TotalSeconds;
            if (wantChains) InitChains(o + lagX, r);
            if (!simAwake) return false;

            accum += Mathf.Min(dt, 0.1f);
            int todo = Mathf.Min(MaxSimSteps, Mathf.FloorToInt(accum / SimStep));
            Vector3 accel = todo > 0 ? Vector3.ClampMagnitude(pendingDv / (todo * SimStep), 60f) : Vector3.zero;
            if (todo > 0) pendingDv = Vector3.zero;
            int steps = 0;
            float maxSpeed = 0f, maxErr = 0f;
            while (accum >= SimStep && steps < MaxSimSteps)
            {
                accum -= SimStep;
                steps++;
                SubStep(o, r, accel, gLocal, ref maxSpeed, ref maxErr);
            }
            if (steps == MaxSimSteps) accum = 0f;
            if (steps == 0) return true;   // nothing advanced this frame, but stay awake

            SecondaryMotion = maxSpeed;
            if (maxSpeed < SleepSpeed && maxErr < SleepError)
            {
                quietTime += dt;
                if (quietTime > 0.3f)
                {
                    simAwake = false;
                    SecondaryMotion = 0f;
                }
            }
            else quietTime = 0f;
            return true;
        }

        void SubStep(Vector3 o, Quaternion r, Vector3 accel, Vector3 gLocal, ref float maxSpeed, ref float maxErr)
        {
            const float h = SimStep;

            // whole-wrap lag: damped spring pushed opposite to the arm's acceleration
            if (lagAmount > 0f)
            {
                const float k = 355f, d = 18.8f;
                lagV += (-k * lagX - d * lagV - accel) * h;
                lagX += lagV * h;
                if (lagX.sqrMagnitude > lagAmount * lagAmount) { lagX = lagX.normalized * lagAmount; lagV *= 0.5f; }
                maxSpeed = Mathf.Max(maxSpeed, lagV.magnitude);
                maxErr = Mathf.Max(maxErr, lagX.magnitude);
            }
            else { lagX = lagV = Vector3.zero; }

            // padding: free edges sag towards gravity (in arm space) on damped springs
            if (shape == Shape.Sheet)
            {
                float w0 = TwoPi * Mathf.Max(0.1f, sagFrequency);
                float k = w0 * w0, d = 2f * sagDampingRatio * w0;
                float progress = wrapSeconds > 0f ? Mathf.Clamp01(animT / wrapSeconds) : 1f;
                Vector3 aLocal = Quaternion.Inverse(r) * accel;
                for (int c = 0; c < SheetCols; c++)
                {
                    float wc = colSag[c];
                    if (wc <= 0f) continue;
                    Vector3 target = gLocal * (sagAmount * wc * progress);
                    Vector3 acc = k * (target - sagX[c]) - d * sagV[c] - aLocal * wc;
                    sagV[c] += acc * h;
                    sagX[c] += sagV[c] * h;
                    sagX[c] = Vector3.ClampMagnitude(sagX[c], 0.03f);
                    maxSpeed = Mathf.Max(maxSpeed, sagV[c].magnitude);
                    maxErr = Mathf.Max(maxErr, (target - sagX[c]).magnitude);
                }
            }

            // tails / tips / bow loops: verlet chains pinned to the knot. Loops keep their shape, tails mostly hang.
            if (chainsSimulating)
            {
                Vector3 oR = o + lagX;
                Quaternion inv = Quaternion.Inverse(r);
                Vector3 gStep = Physics.gravity * (h * h);
                foreach (var ch in chains)
                {
                    int n0 = ch.node0, cnt = ch.count;
                    float keep = 1f - (ch.tail ? tailDamping : chainDamping);
                    float stiff = ch.tail ? tailStiffness : chainStiffness;
                    for (int i = 0; i < cnt; i++)
                    {
                        int n = n0 + i;
                        Vector3 target = Anchor(n, oR, r);
                        if (Pinned(ch, i)) { cPrev[n] = cPos[n]; cPos[n] = target; continue; }
                        Vector3 vel = (cPos[n] - cPrev[n]) * keep;
                        cPrev[n] = cPos[n];
                        Vector3 p = cPos[n] + vel + gStep;
                        cPos[n] = p + (target - p) * stiff;
                    }
                    float nodeR = Mathf.Min(ch.halfW, ch.halfT);
                    for (int it = 0; it < 3; it++)
                    {
                        for (int i = 0; i < cnt - 1; i++)
                        {
                            int a = n0 + i, b = a + 1;
                            float wa = Pinned(ch, i) ? 0f : 1f, wb = Pinned(ch, i + 1) ? 0f : 1f;
                            float sum = wa + wb;
                            if (sum <= 0f) continue;
                            Vector3 dd = cPos[b] - cPos[a];
                            float len = dd.magnitude;
                            if (len < 1e-7f) continue;
                            Vector3 corr = dd * ((len - cLen[a]) / (len * sum));
                            cPos[a] += corr * wa;
                            cPos[b] -= corr * wb;
                        }
                        for (int i = 1; i < cnt; i++)
                            if (!Pinned(ch, i)) Collide(n0 + i, oR, r, inv, nodeR, it == 2);
                    }
                    for (int i = 1; i < cnt; i++)
                        if (!Pinned(ch, i)) maxSpeed = Mathf.Max(maxSpeed, (cPos[n0 + i] - cPrev[n0 + i]).magnitude / h);
                }
            }
        }

        static bool Pinned(Chain ch, int i) { return i == 0 || (ch.pinLast && i == ch.count - 1); }

        /// <summary>Keeps a chain node outside the arm + support + padding (+ the strap itself). Intermediate passes
        /// only move it; the final pass takes the velocity from this step's net motion minus anything going into the
        /// surface, with a little friction (no bouncing, no stationary jitter).</summary>
        void Collide(int n, Vector3 oR, Quaternion r, Quaternion inv, float nodeR, bool final)
        {
            if (!SurfaceCorrection(cPos[n], oR, r, inv, nodeR, out Vector3 corr, out Vector3 outDir)) return;
            if (!final)
            {
                cPos[n] += corr;   // intermediate pass: positions only; velocity is settled in the final pass
                return;
            }
            cPos[n] += corr;
            Vector3 v = cPos[n] - cPrev[n];
            float vn = Vector3.Dot(v, outDir);
            if (vn < 0f) v -= outDir * vn;   // no bouncing
            v *= 0.8f;                       // contact friction
            cPrev[n] = cPos[n] - v;
        }

        Vector3 ProjectOut(Vector3 p, Vector3 oR, Quaternion r, Quaternion inv, float nodeR)
        {
            return SurfaceCorrection(p, oR, r, inv, nodeR, out Vector3 corr, out _) ? p + corr : p;
        }

        /// <summary>Radial push that keeps a point outside the arm + support + padding (+ the strap itself, blended
        /// smoothly at the strap's edges so nothing toggles in and out).</summary>
        bool SurfaceCorrection(Vector3 p, Vector3 oR, Quaternion r, Quaternion inv, float nodeR, out Vector3 corr, out Vector3 outDir)
        {
            corr = outDir = Vector3.zero;
            Vector3 l = inv * (p - oR);
            if (l.z < -0.02f || l.z > armLength + 0.02f) return false;
            float rr = Mathf.Sqrt(l.x * l.x + l.y * l.y);
            if (rr < 1e-6f) return false;
            float th = Mathf.Atan2(l.x, l.y);
            float U = Mathf.Max(0.05f, turns);
            float band = shape == Shape.Band ? U * LayerStep() + StrapLayer + cupAmount : U * LayerStep() + 2f * tubeRadius;
            float onBand = 1f - Smooth(Mathf.Clamp01((Mathf.Abs(l.z - zCenter) - StrapSpan()) / 0.012f));
            float min = ProfileRho(profCols / 2, th) + nodeR + band * onBand;
            if (rr >= min) return false;
            float k = min / rr - 1f;
            corr = r * new Vector3(l.x * k, l.y * k, 0f);
            outDir = r * new Vector3(l.x / rr, l.y / rr, 0f);
            return true;
        }

        /// <summary>After a teleport (e.g. the arm snapping back to its splint pose) start the secondary motion from
        /// rest instead of flinging everything.</summary>
        void SnapSecondary(Vector3 o, Quaternion r, Vector3 gLocal)
        {
            lagX = lagV = Vector3.zero;
            float progress = wrapSeconds > 0f ? Mathf.Clamp01(animT / wrapSeconds) : 1f;
            for (int c = 0; c < SheetCols; c++) { sagX[c] = gLocal * (sagAmount * colSag[c] * progress); sagV[c] = Vector3.zero; }
            if (chainsSimulating) SnapChains(o, r);
        }

        // ------------------------------------------------------------------ grab collider

        void FitCollider(Vector3 o, Quaternion r)
        {
            if (wrappedCollider == null || verts == null || verts.Length == 0) return;
            Vector3 min = verts[0], max = verts[0];
            for (int i = 1; i < verts.Length; i++) { min = Vector3.Min(min, verts[i]); max = Vector3.Max(max, verts[i]); }
            Vector3 centre = (min + max) * 0.5f;
            Vector3 size = (max - min) + Vector3.one * 0.012f;

            var ct = wrappedCollider.transform;
            ct.SetPositionAndRotation(o + r * centre, r);
            Vector3 ls = ct.lossyScale;
            wrappedCollider.center = Vector3.zero;
            wrappedCollider.size = new Vector3(size.x / Mathf.Max(1e-4f, Mathf.Abs(ls.x)), size.y / Mathf.Max(1e-4f, Mathf.Abs(ls.y)), size.z / Mathf.Max(1e-4f, Mathf.Abs(ls.z)));

            if (!swapped)
            {
                for (int i = 0; i < ownColliders.Length; i++)
                {
                    var c = ownColliders[i];
                    ownEnabled[i] = c != null && c.enabled;
                    if (c != null) c.enabled = false;
                }
                swapped = true;
            }
            wrappedCollider.enabled = true;
            if (item != null) item.RefreshArmCollisions();
        }

        void RefitCollider(Vector3 o, Quaternion r)
        {
            if (wrappedCollider == null) return;
            float keep = animT, keepCinch = cinchT;
            animT = TotalSeconds;
            cinchT = -1f;
            EvaluateBody();
            EvaluateChains(o + lagX, r);
            FitCollider(o, r);
            animT = keep;
            cinchT = keepCinch;
        }

        void RestoreColliders()
        {
            if (!swapped) return;
            swapped = false;
            if (wrappedCollider != null) wrappedCollider.enabled = false;
            for (int i = 0; i < ownColliders.Length; i++)
                if (ownColliders[i] != null) ownColliders[i].enabled = ownEnabled[i];
        }

        // ------------------------------------------------------------------ fasteners (static local geometry)
        // local axes: X = along the strap (past its end), Y = out of the arm, Z = along the forearm.
        // Tails / tips / bow loops are chains (see BuildChains); only the rigid / knotted parts live here, kept small
        // and low so they sit on the strap.

        void BuildFastener(Geo g)
        {
            float w = width, tr = Mathf.Max(0.0015f, tubeRadius);
            switch (fastener)
            {
                case Fastener.Knot:
                {
                    float ky = Mathf.Max(0.003f, 0.09f * w);
                    g.Ellipsoid(new Vector3(0f, ky * 0.6f, 0f), new Vector3(0.24f * w, ky, 0.22f * w), Quaternion.identity, 3);
                    break;
                }
                case Fastener.Buckle:
                {
                    float fx = 0.034f, fz = w + 0.008f, bar = 0.004f, fh = 0.004f, y = fh * 0.5f;
                    g.Box(new Vector3(-(fx - bar) * 0.5f, y, 0f), new Vector3(bar, fh, fz), Quaternion.identity, 3);
                    g.Box(new Vector3((fx - bar) * 0.5f, y, 0f), new Vector3(bar, fh, fz), Quaternion.identity, 3);
                    g.Box(new Vector3(0f, y, -(fz - bar) * 0.5f), new Vector3(fx, fh, bar), Quaternion.identity, 3);
                    g.Box(new Vector3(0f, y, (fz - bar) * 0.5f), new Vector3(fx, fh, bar), Quaternion.identity, 3);
                    g.Box(new Vector3(-0.003f, y + 0.002f, 0f), new Vector3(0.024f, 0.002f, 0.0035f), Quaternion.Euler(0f, 0f, -4f), 3);
                    break;
                }
                case Fastener.CamBuckle:
                {
                    g.Box(new Vector3(0f, 0.005f, 0f), new Vector3(0.032f, 0.01f, w + 0.004f), Quaternion.identity, 3);
                    g.Box(new Vector3(0.003f, 0.011f, 0f), new Vector3(0.024f, 0.003f, w * 0.65f), Quaternion.Euler(0f, 0f, 6f), 3);
                    break;
                }
                case Fastener.Bow:
                    g.Ellipsoid(new Vector3(0f, 0.003f, 0f), new Vector3(tr * 1.8f, tr * 1.4f, tr * 1.8f), Quaternion.identity, 0);
                    break;
            }
        }

        /// <summary>Setup-time geometry collector for the fastener (allocates; used once per item).</summary>
        sealed class Geo
        {
            public readonly List<Vector3> p = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int>[] tris = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };

            public void Box(Vector3 c, Vector3 size, Quaternion rot, int slot)
            {
                Vector3 h = size * 0.5f;
                for (int f = 0; f < 6; f++)
                {
                    int axis = f / 2;
                    float sign = (f % 2 == 0) ? 1f : -1f;
                    Vector3 nrm = Vector3.zero; nrm[axis] = sign;
                    Vector3 u = Vector3.zero; u[(axis + 1) % 3] = h[(axis + 1) % 3];
                    Vector3 v = Vector3.zero; v[(axis + 2) % 3] = h[(axis + 2) % 3];
                    Vector3 fc = nrm * h[axis];
                    Quad(c + rot * (fc - u - v), c + rot * (fc + u - v), c + rot * (fc + u + v), c + rot * (fc - u + v), rot * nrm, slot);
                }
            }

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nrm, int slot)
            {
                int i = p.Count;
                p.Add(a); p.Add(b); p.Add(c); p.Add(d);
                n.Add(nrm); n.Add(nrm); n.Add(nrm); n.Add(nrm);
                uv.Add(new Vector2(0f, 0f)); uv.Add(new Vector2(1f, 0f)); uv.Add(new Vector2(1f, 1f)); uv.Add(new Vector2(0f, 1f));
                var t = tris[slot];
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), nrm) >= 0f) { t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3); }
                else { t.Add(i); t.Add(i + 2); t.Add(i + 1); t.Add(i); t.Add(i + 3); t.Add(i + 2); }
            }

            void Tri(int a, int b, int c, int slot)
            {
                Vector3 fn = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
                Vector3 hint = n[a] + n[b] + n[c];
                var t = tris[slot];
                if (Vector3.Dot(fn, hint) >= 0f) { t.Add(a); t.Add(b); t.Add(c); }
                else { t.Add(a); t.Add(c); t.Add(b); }
            }

            public void Ellipsoid(Vector3 c, Vector3 radii, Quaternion rot, int slot, int lat = 7, int lon = 14)
            {
                int start = p.Count;
                for (int a = 0; a <= lat; a++)
                {
                    float phi = Mathf.PI * a / lat;
                    for (int b = 0; b <= lon; b++)
                    {
                        float th = TwoPi * b / lon;
                        Vector3 unit = new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th));
                        p.Add(c + rot * Vector3.Scale(unit, radii));
                        Vector3 nn = new Vector3(unit.x / radii.x, unit.y / radii.y, unit.z / radii.z);
                        n.Add((rot * nn).normalized);
                        uv.Add(new Vector2(b / (float)lon, a / (float)lat));
                    }
                }
                for (int a = 0; a < lat; a++)
                    for (int b = 0; b < lon; b++)
                    {
                        int i0 = start + a * (lon + 1) + b, i1 = i0 + 1, i2 = i0 + lon + 1, i3 = i2 + 1;
                        Tri(i0, i2, i1, slot);
                        Tri(i1, i2, i3, slot);
                    }
            }
        }
    }
}
