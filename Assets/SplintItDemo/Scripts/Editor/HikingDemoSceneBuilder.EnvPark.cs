using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// PARK scenario environment: a city park next to a modern playground. The player stands on a paved plaza
    /// at the origin facing +Z (tables + seated NPC, untouched). Ahead: the fenced playground on rubber surfacing;
    /// left: a fountain plaza with benches and flower beds; right: a picnic lawn; behind: the main avenue with
    /// benches, hedges, lamps and a bike rack. Beyond the tree belt a ring road, mid-rise KayKit blocks and two
    /// rings of facade-textured towers give a skyline with depth. Props are CC0 kits processed in Blender
    /// (tools/blender/env/park) into one shared gradient atlas, batched into a few region chunks.
    /// </summary>
    public static partial class HikingDemoSceneBuilder
    {
        static readonly Vector2 ParkPlaza = new Vector2(0f, 0.5f);
        const float ParkPlazaRadius = 3.3f;
        static readonly Vector2 ParkPlayground = new Vector2(0f, 10.6f);
        const float ParkPlaygroundRadius = 5.4f;
        static readonly Vector2 ParkFountain = new Vector2(-12f, 6.2f);
        const float ParkFountainRadius = 4.2f;
        const float ParkPathWidth = 2.0f;

        static readonly Vector2[][] ParkPaths =
        {
            new[] { new Vector2(-60f, -2.8f), new Vector2(-30f, -3.8f), new Vector2(-14f, -3.4f), new Vector2(-6f, -2.8f), new Vector2(0f, -2.6f), new Vector2(7f, -2.4f), new Vector2(18f, -1.6f), new Vector2(32f, -3.0f), new Vector2(60f, -4.2f) },
            new[] { new Vector2(0.15f, 3.4f), new Vector2(0.05f, 5.6f) },
            new[] { new Vector2(2.6f, 1.8f), new Vector2(8f, 3.6f), new Vector2(16f, 5.4f), new Vector2(30f, 12f), new Vector2(60f, 18f) },
            new[] { new Vector2(-2.6f, 1.8f), new Vector2(-8.2f, 4.4f), new Vector2(-12f, 6.2f), new Vector2(-16.4f, 6.8f), new Vector2(-30f, 8.6f), new Vector2(-60f, 8f) },
            new[] { new Vector2(4.4f, 14.2f), new Vector2(9f, 18.5f), new Vector2(13f, 28f), new Vector2(16f, 60f) },
            new[] { new Vector2(-12f, 10.2f), new Vector2(-13.6f, 20f), new Vector2(-21f, 40f), new Vector2(-25f, 60f) },
        };

        static readonly Vector2[] ParkBeds = { new Vector2(-6.3f, 0.1f), new Vector2(6.5f, -0.1f), new Vector2(-15.6f, 10.2f), new Vector2(-8.4f, 10.2f) };

        struct ParkTree { public Vector2 p; public string model; public float scale, yaw, radius; }
        static readonly List<ParkTree> parkTrees = new List<ParkTree>();
        static readonly List<Vector3> parkSeats = new List<Vector3>();   // bench/table footprints (x, z, radius) kept clear of trees

        static float DistToParkPaths(Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var path in ParkPaths) best = Mathf.Min(best, DistToParkPath(path, p));
            return best;
        }

        static float DistToParkPath(Vector2[] path, Vector2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < path.Length - 1; i++)
            {
                Vector2 a = path[i], b = path[i + 1], ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, (p - (a + ab * t)).magnitude);
            }
            return best;
        }

        static float ParkPathZ(float x)
        {
            var path = ParkPaths[0];
            for (int i = 0; i < path.Length - 1; i++)
                if (x >= path[i].x && x <= path[i + 1].x)
                    return Mathf.Lerp(path[i].y, path[i + 1].y, (x - path[i].x) / (path[i + 1].x - path[i].x));
            return path[0].y;
        }

        static bool ParkFree(Vector2 p, float pathClear)
        {
            if ((p - ParkPlaza).magnitude < ParkPlazaRadius + 1.6f) return false;
            if ((p - ParkPlayground).magnitude < ParkPlaygroundRadius + 1.2f) return false;
            if ((p - ParkFountain).magnitude < ParkFountainRadius + 1.0f) return false;
            if (DistToParkPaths(p) < pathClear) return false;
            return true;
        }

        static void BuildParkEnvironment(Transform env)
        {
            ParkArtReset();
            parkTrees.Clear();
            parkSeats.Clear();
            BuildLighting(env);
            RenderSettings.fogStartDistance = 40f;
            RenderSettings.fogEndDistance = 380f;

            BuildParkFurniture();         // benches, bins, lamps, bike rack, sign (records seats)
            PlanParkTrees();              // tree positions first: the lawn paint darkens under canopies
            BuildParkGround(env);
            BuildParkPaving(env);
            BuildPlayground(env);
            BuildParkFountain();
            BuildParkGreenery(env);
            BuildParkCity(env);
            ParkArtBakeChunks(env);
            ParkArtBakeBlobs(env);
            CloudRing(env, 10, 9091);
        }

        // ------------------------------------------------------------------ ground + paving

        static void BuildParkGround(Transform env)
        {
            const float Extent = 60f;
            Color lawnA = H("#7CB552"), lawnB = H("#69A447"), dry = H("#A6BA62"), lush = H("#5A9A46"), worn = H("#B9AC7C"), edge = H("#73AC4E");
            Func<float, float, Color> paint = (x, z) =>
            {
                Vector2 p = new Vector2(x, z);
                float n1 = Fbm(x * 0.045f + 11.3f, z * 0.045f + 7.1f);
                float n2 = Fbm(x * 0.16f + 3.7f, z * 0.16f + 19.2f);
                Color c = Color.Lerp(lawnA, lawnB, n1);
                c = Color.Lerp(c, dry, Smooth(0.6f, 0.88f, n2) * 0.45f);
                c = Color.Lerp(c, lush, Smooth(0.42f, 0.15f, n2) * 0.5f);
                float stripe = Mathf.Repeat((x * 0.94f + z * 0.34f) / 2.6f, 2f) < 1f ? 1.035f : 0.965f;
                float fade = Smooth(48f, 30f, p.magnitude);
                c *= Mathf.Lerp(1f, stripe, fade);
                float dPath = DistToParkPaths(p) - ParkPathWidth * 0.5f;
                c = Color.Lerp(c, worn, Smooth(0.7f, 0.08f, dPath) * 0.32f);
                foreach (var s in parkSeats)
                {
                    float ds = (p - new Vector2(s.x, s.y)).magnitude / s.z;
                    c = Color.Lerp(c, worn, Smooth(1.3f, 0.4f, ds) * 0.28f);
                }
                foreach (var t in parkTrees)
                {
                    float dd = (p - t.p - new Vector2(-0.5f, 0.75f) * t.scale).magnitude / (t.radius * t.scale);
                    float sh = Smooth(1.15f, 0.25f, dd);
                    c = Color.Lerp(c, lush, sh * 0.35f) * (1f - sh * 0.22f);
                }
                c = Color.Lerp(c, edge, Smooth(Extent - 14f, Extent - 2f, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z))));
                c.a = 1f;
                return c;
            };
            var tex = ParkArtGroundPaint(Extent, 1024, paint);
            var m = ParkArtMat("ParkLawn", tex, "#FFFFFF", 0.04f);
            var detail = ParkArtTex("T_ParkGrassDetail", 512, TextureWrapMode.Repeat);
            if (m.HasProperty("_DetailAlbedoMap"))
            {
                m.SetTexture("_DetailAlbedoMap", detail);
                m.SetTextureScale("_DetailAlbedoMap", Vector2.one * (Extent * 2f / 1.6f));
                if (m.HasProperty("_DetailAlbedoMapScale")) m.SetFloat("_DetailAlbedoMapScale", 1f);
                m.EnableKeyword("_DETAIL_MULX2");
            }
            UnityEditor.EditorUtility.SetDirty(m);

            const float Half = 150f;
            var v = new List<Vector3> { new Vector3(-Half, 0, -Half), new Vector3(-Half, 0, Half), new Vector3(Half, 0, Half), new Vector3(Half, 0, -Half) };
            var uv = new List<Vector2>();
            foreach (var p in v) uv.Add(new Vector2((p.x + Extent) / (2f * Extent), (p.z + Extent) / (2f * Extent)));
            var mesh = ParkArtFlatMesh("ParkGroundQuad", v, uv, new List<int> { 0, 1, 2, 0, 2, 3 });
            var go = MeshObj("Ground", mesh, env, Vector3.zero, Vector3.one, m, Quaternion.identity, false);
            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, -0.1f, 0f);
            col.size = new Vector3(Half * 2f, 0.2f, Half * 2f);
        }

        static void BuildParkPaving(Transform env)
        {
            var pavers = ParkArtMat("ParkPavers", ParkArtTex("T_ParkPavers", 512, TextureWrapMode.Repeat), "#FFFFFF", 0.08f);
            var slabs = ParkArtMat("ParkSlabs", ParkArtTex("T_ParkSlabs", 512, TextureWrapMode.Repeat), "#FFFFFF", 0.08f);

            var paths = new PropBatch();
            for (int i = 0; i < ParkPaths.Length; i++)
                paths.Add(pavers, Ribbon("ParkPath" + i, ParkPaths[i], ParkPathWidth, 1.25f), new Vector3(0f, 0.010f + i * 0.0003f, 0f), Quaternion.identity, Vector3.one);
            paths.Add(slabs, ParkArtDisc("ParkPlazaSlabs", ParkPlaza, ParkPlazaRadius, 56, 2.0f, 0.014f), Vector3.zero, Quaternion.identity, Vector3.one);
            paths.Add(slabs, ParkArtDisc("ParkFountainSlabs", ParkFountain, ParkFountainRadius, 56, 2.0f, 0.014f), Vector3.zero, Quaternion.identity, Vector3.one);
            BakeProps(paths, env, "Paving", "ParkPaving", false);

            // kerbs: path edges (clipped where paths meet plazas or other paths) + plaza / playground rings
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var t = new List<int>();
            const float KerbW = 0.12f, KerbH = 0.05f;
            float off = ParkPathWidth * 0.5f + KerbW * 0.5f;
            for (int pi = 0; pi < ParkPaths.Length; pi++)
            {
                var path = ParkPaths[pi];
                for (int i = 0; i < path.Length - 1; i++)
                {
                    Vector2 a = path[i], b = path[i + 1], dir = (b - a).normalized, side = new Vector2(-dir.y, dir.x);
                    float len = (b - a).magnitude;
                    int steps = Mathf.Max(1, Mathf.CeilToInt(len / 0.8f));
                    for (int k = 0; k < steps; k++)
                        for (int s = -1; s <= 1; s += 2)
                        {
                            Vector2 p0 = a + dir * (len * k / steps) + side * off * s;
                            Vector2 p1 = a + dir * (len * (k + 1) / steps) + side * off * s;
                            Vector2 mid = (p0 + p1) * 0.5f;
                            if (mid.magnitude > 72f) continue;
                            if ((mid - ParkPlaza).magnitude < ParkPlazaRadius + 0.12f) continue;
                            if ((mid - ParkPlayground).magnitude < ParkPlaygroundRadius + 0.2f) continue;
                            if ((mid - ParkFountain).magnitude < ParkFountainRadius + 0.12f) continue;
                            bool covered = false;
                            for (int oj = 0; oj < ParkPaths.Length && !covered; oj++)
                                if (oj != pi && DistToParkPath(ParkPaths[oj], mid) < ParkPathWidth * 0.5f + 0.1f) covered = true;
                            if (covered) continue;
                            ParkArtKerbSegment(v, uv, n, t, p0, p1, KerbW, KerbH);
                        }
                }
            }
            ParkRingKerb(v, uv, n, t, ParkPlaza, ParkPlazaRadius + KerbW * 0.5f, KerbW, KerbH, true);
            ParkRingKerb(v, uv, n, t, ParkFountain, ParkFountainRadius + KerbW * 0.5f, KerbW, KerbH, true);
            ParkRingKerb(v, uv, n, t, ParkPlayground, ParkPlaygroundRadius + 0.08f, 0.16f, 0.07f, false);
            var km = new Mesh { indexFormat = IndexFormat.UInt32 };
            km.SetVertices(v); km.SetUVs(0, uv); km.SetNormals(n); km.SetTriangles(t, 0); km.RecalculateBounds();
            Save("ParkKerbs", km);
            MeshObj("Kerbs", km, env, Vector3.zero, Vector3.one, ParkAtlasMat(), Quaternion.identity, false);
        }

        static void ParkRingKerb(List<Vector3> v, List<Vector2> uv, List<Vector3> n, List<int> t, Vector2 c, float r, float w, float h, bool gapsForPaths)
        {
            int seg = Mathf.CeilToInt(2f * Mathf.PI * r / 0.5f);
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
                Vector2 p0 = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, p1 = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r;
                Vector2 mid = (p0 + p1) * 0.5f;
                if (gapsForPaths && DistToParkPaths(mid) < ParkPathWidth * 0.5f + 0.05f) continue;
                if (!gapsForPaths && DistToParkPath(ParkPaths[1], mid) < 1.0f) continue;   // playground gate
                ParkArtKerbSegment(v, uv, n, t, p0, p1, w, h);
            }
        }

        // ------------------------------------------------------------------ playground

        static void BuildPlayground(Transform env)
        {
            Vector2 c = ParkPlayground;
            Func<float, float, Vector3> P = (x, z) => new Vector3(c.x + x, 0f, c.y + z);
            var rubberTex = ParkArtTex("T_ParkRubber", 512, TextureWrapMode.Repeat);
            var red = ParkArtMat("ParkRubberRed", rubberTex, "#D9754F", 0.05f);
            var blue = ParkArtMat("ParkRubberBlue", rubberTex, "#5297D2", 0.05f);
            var green = ParkArtMat("ParkRubberGreen", rubberTex, "#83C266", 0.05f);
            var mats = new PropBatch();
            mats.Add(red, ParkArtDisc("ParkRubberBase", c, ParkPlaygroundRadius, 64, 1.2f, 0.016f), Vector3.zero, Quaternion.identity, Vector3.one);
            mats.Add(blue, ParkArtDisc("ParkRubberRound", c + new Vector2(2.9f, -1.7f), 2.0f, 40, 1.2f, 0.019f), Vector3.zero, Quaternion.identity, Vector3.one);
            mats.Add(green, ParkArtDisc("ParkRubberSwing", c + new Vector2(2.3f, 2.6f), 2.25f, 40, 1.2f, 0.018f), Vector3.zero, Quaternion.identity, Vector3.one);
            mats.Add(blue, ParkArtDisc("ParkRubberSlide", c + new Vector2(-2.6f, 1.6f), 1.7f, 36, 1.2f, 0.0185f), Vector3.zero, Quaternion.identity, Vector3.one);
            BakeProps(mats, env, "PlaygroundSurface", "ParkPlaySurface", false);

            // equipment (yaw 0 = model front towards +Z)
            ParkPut("PK_SlideTower", P(-2.7f, 1.4f), 200f, 1f, "Play"); ParkBlob(P(-2.7f, 1.4f), 1.6f);
            ParkPut("PK_Swing", P(2.3f, 2.6f), 0f, 1f, "Play"); ParkBlob(P(2.3f, 2.6f), 1.9f);
            ParkPut("PK_Roundabout", P(2.9f, -1.7f), 15f, 1f, "Play"); ParkBlob(P(2.9f, -1.7f), 1.4f);
            ParkPut("PK_Sandpit", P(-2.5f, -2.3f), 30f, 1f, "Play"); ParkBlob(P(-2.5f, -2.3f), 1.7f);
            ParkPut("PK_SpringRiderA", P(-0.7f, -0.9f), 160f, 1f, "Play"); ParkBlob(P(-0.7f, -0.9f), 0.6f);
            ParkPut("PK_SpringRiderB", P(0.6f, 0.3f), 200f, 1f, "Play"); ParkBlob(P(0.6f, 0.3f), 0.6f);
            ParkPut("PK_Seesaw", P(-0.4f, 4.1f), 90f, 1f, "Play"); ParkBlob(P(-0.4f, 4.1f), 1.4f);
            ParkPut("PK_ClimbArch", P(-4.3f, -0.6f), 90f, 1f, "Play"); ParkBlob(P(-4.3f, -0.6f), 1.2f);
            ParkPut("PK_Stumps", P(-1.3f, -3.9f), 20f, 1.2f, "Play");
            ParkPut("PK_Stumps", P(1.4f, -3.8f), -25f, 1.2f, "Play");
            ParkPut("PK_TireBlue", P(4.4f, 1.1f), 70f, 1.3f, "Play");

            // fence ring with a gate towards the plaza
            float fr = ParkPlaygroundRadius + 0.38f;
            int segs = Mathf.RoundToInt(2f * Mathf.PI * fr / 1.44f);
            float chord = 2f * fr * Mathf.Sin(Mathf.PI / segs);
            for (int i = 0; i < segs; i++)
            {
                float a = (i + 0.5f) * Mathf.PI * 2f / segs;
                float gate = Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, 270f));
                Vector3 mid = P(Mathf.Cos(a) * fr * Mathf.Cos(Mathf.PI / segs), Mathf.Sin(a) * fr * Mathf.Cos(Mathf.PI / segs));
                float yaw = ParkYawTo(P(0, 0), mid);
                if (gate > 9f) ParkPut("PK_FenceLong", mid, yaw, new Vector3(chord / 1.44f, 1f, 1f));
                float a0 = i * Mathf.PI * 2f / segs;
                if (Mathf.Abs(Mathf.DeltaAngle(a0 * Mathf.Rad2Deg, 270f)) > 3f)
                    ParkPut("PK_FencePost", P(Mathf.Cos(a0) * fr, Mathf.Sin(a0) * fr), a0 * Mathf.Rad2Deg, 1f);
            }
            // parents' benches outside the fence
            ParkBench(new Vector3(-7.1f, 0f, 9.0f), ParkYawTo(new Vector3(-7.1f, 0f, 9.0f), P(0, 0)), true);
            ParkBench(new Vector3(7.0f, 0f, 10.4f), ParkYawTo(new Vector3(7.0f, 0f, 10.4f), P(0, 0)), true);
        }

        // ------------------------------------------------------------------ furniture

        static void ParkBench(Vector3 p, float yaw, bool bin)
        {
            ParkPut("PK_Bench", p, yaw, 1f);
            ParkBlob(p + Quaternion.Euler(0, yaw, 0) * new Vector3(0f, 0f, -0.05f), 0.95f);
            parkSeats.Add(new Vector3(p.x, p.z, 1.6f));
            if (!bin) return;
            Vector3 b = p + Quaternion.Euler(0, yaw, 0) * new Vector3(1.25f, 0f, -0.1f);
            ParkPut("PK_Bin", b, yaw, 1f);
            ParkBlob(b, 0.42f);
        }

        static void BuildParkFurniture()
        {
            // avenue benches (south side faces north, north side faces south)
            foreach (float x in new[] { -21f, -9.5f, 9.5f, 21f })
                ParkBench(new Vector3(x, 0f, ParkPathZ(x) - 1.55f), 0f, true);
            foreach (float x in new[] { -15f, 15f })
                ParkBench(new Vector3(x, 0f, ParkPathZ(x) + 1.55f), 180f, x > 0f);
            // fountain plaza benches facing the fountain
            foreach (float ang in new[] { 45f, 135f, 225f, 315f })
            {
                float a = ang * Mathf.Deg2Rad;
                Vector3 p = new Vector3(ParkFountain.x + Mathf.Cos(a) * 3.35f, 0f, ParkFountain.y + Mathf.Sin(a) * 3.35f);
                ParkBench(p, ParkYawTo(p, new Vector3(ParkFountain.x, 0f, ParkFountain.y)), ang == 135f || ang == 315f);
            }
            // picnic lawn (right)
            ParkPut("PK_PicnicTable", new Vector3(10.6f, 0f, 9.4f), 18f, 1f); ParkBlob(new Vector3(10.6f, 0f, 9.4f), 1.35f);
            ParkPut("PK_PicnicTable", new Vector3(13.8f, 0f, 7.9f), -12f, 1f); ParkBlob(new Vector3(13.8f, 0f, 7.9f), 1.35f);
            ParkPutDetail("PK_Basket", new Vector3(10.4f, 0.78f, 9.5f), 35f, 0.62f);
            ParkPutDetail("PK_Cooler", new Vector3(12.3f, 0f, 9.9f), 70f, 0.75f);
            ParkPut("PK_Bin", new Vector3(12.0f, 0f, 6.3f), 0f, 1f); ParkBlob(new Vector3(12.0f, 0f, 6.3f), 0.42f);
            parkSeats.Add(new Vector3(10.6f, 9.4f, 2.2f)); parkSeats.Add(new Vector3(13.8f, 7.9f, 2.2f));

            // bike rack by the main path, park sign at the playground approach
            ParkPut("PK_BikeRack", new Vector3(4.9f, 0f, ParkPathZ(4.9f) - 2.0f), 0f, 1f);
            ParkBlob(new Vector3(4.9f, 0f, ParkPathZ(4.9f) - 2.0f), 1.0f);
            parkSeats.Add(new Vector3(4.9f, ParkPathZ(4.9f) - 2.0f, 2.4f));
            BuildParkSign(new Vector3(-2.75f, 0f, 5.0f));

            // lamps along the paths, alternating sides
            var lamps = new List<Vector2>();
            foreach (var path in ParkPaths)
            {
                float acc = 0f; int side = 1;
                for (int i = 0; i < path.Length - 1; i++)
                {
                    Vector2 a = path[i], b = path[i + 1], dir = (b - a).normalized, nrm = new Vector2(dir.y, -dir.x);
                    float len = (b - a).magnitude;
                    for (float s = 4f - acc; s < len; s += 11f)
                    {
                        side = -side;
                        Vector2 q = a + dir * Mathf.Max(0f, s) + nrm * 1.45f * side;
                        if (q.magnitude > 46f || q.magnitude < 5.5f) continue;
                        if ((q - ParkPlayground).magnitude < ParkPlaygroundRadius + 1.0f) continue;
                        if ((q - ParkFountain).magnitude < ParkFountainRadius + 0.6f) continue;
                        if ((q - ParkPlaza).magnitude < ParkPlazaRadius + 1.6f) continue;
                        if (lamps.Exists(o => (o - q).magnitude < 6f)) continue;
                        if (parkSeats.Exists(o => (new Vector2(o.x, o.y) - q).magnitude < 1.8f)) continue;
                        bool inBed = false;
                        foreach (var bed in ParkBeds) if ((bed - q).magnitude < 2f) inBed = true;
                        if (inBed) continue;
                        lamps.Add(q);
                        ParkPut("PK_Lantern", new Vector3(q.x, 0f, q.y), Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg, 1f);
                        ParkBlob(new Vector3(q.x, 0f, q.y), 0.35f);
                    }
                    acc = (acc + len) % 11f;
                }
            }
            // two plaza lamps flanking the fountain path entry
            foreach (float ang in new[] { 20f, -20f })
            {
                float a = ang * Mathf.Deg2Rad;
                Vector3 p = new Vector3(ParkFountain.x + Mathf.Cos(a) * (ParkFountainRadius + 0.45f), 0f, ParkFountain.y + Mathf.Sin(a) * (ParkFountainRadius + 0.45f));
                ParkPut("PK_Lantern", p, 0f, 1f);
            }
        }

        static void BuildParkSign(Vector3 p)
        {
            float yaw = ParkYawTo(p, new Vector3(0.6f, 0f, 0f));
            ParkPut("PK_Sign", p, yaw, 1f);
            ParkBlob(p, 0.8f);
            var go = new GameObject("ParkSignText");
            go.transform.position = p + Quaternion.Euler(0, yaw, 0) * new Vector3(0f, 1.05f, 0.056f);
            go.transform.rotation = Quaternion.Euler(0, yaw + 180f, 0);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = "<b>LINDEN PARK</b>\n<size=60%>Playground  •  Fountain  •  Picnic lawn</size>";
            tmp.fontSize = 1.6f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = H("#FFF8E6");
            tmp.rectTransform.sizeDelta = new Vector2(1.36f, 0.6f);
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            // stays at the scene root: the Environment subtree is flagged batching-static, TMP meshes must not be
        }

        // ------------------------------------------------------------------ fountain plaza

        static void BuildParkFountain()
        {
            Vector3 c = new Vector3(ParkFountain.x, 0f, ParkFountain.y);
            ParkPut("PK_Fountain", c, 15f, 1f);
            ParkBlob(c, 2.6f);
            ParkPutDetail("PK_Bird", c + new Vector3(2.6f, 0.014f, -1.4f), 200f, 1f);
            ParkPutDetail("PK_Bird", c + new Vector3(2.9f, 0.014f, -1.0f), 120f, 1f);
        }

        // ------------------------------------------------------------------ trees, beds, hedges, grass

        static float ParkTreeRadius(string model)
        {
            switch (model)
            {
                case "PK_TreeOak": return 2.9f;
                case "PK_TreePlane": return 3.5f;
                case "PK_TreeLinden": return 2.0f;
                case "PK_TreeBirch": return 1.4f;
                case "PK_TreeBlossom": return 2.0f;
                default: return 1.9f;
            }
        }

        static bool ParkTreeSpot(Vector2 p, float s, float minGap)
        {
            if (!ParkFree(p, 2.6f + s)) return false;
            foreach (var t in parkTrees) if ((t.p - p).magnitude < minGap) return false;
            foreach (var st in parkSeats) if ((new Vector2(st.x, st.y) - p).magnitude < st.z + 1.0f) return false;
            foreach (var bed in ParkBeds) if ((bed - p).magnitude < 2.8f) return false;
            return true;
        }

        static void ParkAddTree(Vector2 p, string model, float scale, float yaw)
        {
            parkTrees.Add(new ParkTree { p = p, model = model, scale = scale, yaw = yaw, radius = ParkTreeRadius(model) });
        }

        static void PlanParkTrees()
        {
            var r = new System.Random(2024);
            Func<float, float, float> R = (a, c) => a + (float)r.NextDouble() * (c - a);
            // avenue along the main path (linden / plane alternating)
            int k = 0;
            for (float x = -40f; x <= 40f; x += 9f, k++)
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector2 p = new Vector2(x + R(-0.6f, 0.6f), ParkPathZ(x) + s * 3.6f);
                    if (s > 0 && Mathf.Abs(x) < 8f) continue;              // keep the plaza view open
                    if (!ParkTreeSpot(p, 0.4f, 5f)) continue;
                    ParkAddTree(p, (k + (s > 0 ? 1 : 0)) % 2 == 0 ? "PK_TreeLinden" : "PK_TreePlane", R(0.9f, 1.1f), R(0, 360));
                }
            // feature trees framing the playground and the fountain
            ParkAddTree(new Vector2(-8.4f, 16.0f), "PK_TreePlane", 1.05f, 40f);
            ParkAddTree(new Vector2(8.0f, 17.2f), "PK_TreeOak", 1.1f, 130f);
            ParkAddTree(new Vector2(-18.5f, 3.2f), "PK_TreeBlossom", 1.0f, 10f);
            ParkAddTree(new Vector2(-17.5f, 11.0f), "PK_TreeBlossom", 0.9f, 75f);
            ParkAddTree(new Vector2(7.6f, 3.4f + 3.6f), "PK_TreeBlossom", 0.85f, 200f);
            // scattered lawn trees
            string[] kinds = { "PK_TreeOak", "PK_TreeOak", "PK_TreeOak", "PK_TreePlane", "PK_TreeLinden", "PK_TreeLinden", "PK_TreeBirch", "PK_TreeBirch", "PK_TreeBlossom", "PK_TreeConifer" };
            int placed = 0, guard = 0;
            while (placed < 34 && guard++ < 6000)
            {
                Vector2 p = new Vector2(R(-36f, 36f), R(-26f, 38f));
                if (p.magnitude < 9f) continue;
                string kind = kinds[r.Next(kinds.Length)];
                float s = R(0.85f, 1.2f);
                if (!ParkTreeSpot(p, ParkTreeRadius(kind) * 0.25f, 5.5f)) continue;
                ParkAddTree(p, kind, s, R(0, 360));
                placed++;
            }
        }

        static void BuildParkGreenery(Transform env)
        {
            var r = new System.Random(77);
            Func<float, float, float> R = (a, c) => a + (float)r.NextDouble() * (c - a);

            foreach (var t in parkTrees)
            {
                string model = t.model == "PK_TreeConifer" ? t.model : t.model + "_LOD0";
                ParkPut(model, new Vector3(t.p.x, 0f, t.p.y), t.yaw, t.scale);
                ParkBlob(new Vector3(t.p.x - 0.4f * t.scale, 0f, t.p.y + 0.6f * t.scale), t.radius * t.scale * 0.85f);
            }

            // raised flower beds: kerb ring, soil, flowers around a bush
            var soil = ParkArtCellDisc("ParkSoilDisc", 1.12f, 24, ParkArtCellUv(6, 0, 0.05f));
            foreach (var bed in ParkBeds)
            {
                Vector3 c = new Vector3(bed.x, 0f, bed.y);
                ParkPut("PK_BedRing", c, R(0, 360), 1f);
                ParkPutMesh(soil, c + new Vector3(0f, 0.13f, 0f), 0f, Vector3.one);
                ParkPut("PK_BushLarge", c + new Vector3(0f, 0.1f, 0f), R(0, 360), 0.9f);
                for (int f = 0; f < 9; f++)
                {
                    float a = f * Mathf.PI * 2f / 9f + R(-0.2f, 0.2f), d = R(0.62f, 0.88f);
                    ParkPutDetail(f % 3 == 0 ? "PK_FlowerB" : "PK_FlowerA", c + new Vector3(Mathf.Cos(a) * d, 0.12f, Mathf.Sin(a) * d), R(0, 360), R(1.15f, 1.5f));
                }
                ParkBlob(c, 1.4f);
            }

            // hedges: behind the south avenue benches, and a backdrop behind the playground
            for (float x = -30f; x <= 30f; x += 4.1f)
            {
                if (Mathf.Abs(x) < 2.5f) continue;
                if (Mathf.Abs(x - 4.9f) < 2.6f) continue;                  // bike rack opening
                float z0 = ParkPathZ(x - 2f), z1 = ParkPathZ(x + 2f);
                Vector3 p = new Vector3(x, 0f, (z0 + z1) * 0.5f - 3.0f);
                ParkPut("PK_HedgeLong", p, Mathf.Atan2(4f, z1 - z0) * Mathf.Rad2Deg - 90f, new Vector3(1.03f, 1f, 1f));
            }
            for (int i = -2; i <= 2; i++)
            {
                float a = (90f + i * 21f) * Mathf.Deg2Rad, rr = ParkPlaygroundRadius + 2.3f;
                Vector3 p = new Vector3(ParkPlayground.x + Mathf.Cos(a) * rr, 0f, ParkPlayground.y + Mathf.Sin(a) * rr);
                if (DistToParkPaths(new Vector2(p.x, p.z)) < 2.4f) continue;
                ParkPut("PK_Hedge", p, ParkYawTo(p, new Vector3(ParkPlayground.x, 0f, ParkPlayground.y)), new Vector3(1.4f, 1f, 1f));
            }

            // shrubs around the plaza back and the fountain plaza
            for (int i = 0; i < 26; i++)
            {
                float a = R(0f, Mathf.PI * 2f);
                bool fountain = i % 2 == 0;
                Vector2 c = fountain ? ParkFountain : ParkPlaza;
                float rad = (fountain ? ParkFountainRadius : ParkPlazaRadius) + R(1.0f, 1.6f);
                Vector2 p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rad;
                if (DistToParkPaths(p) < 1.7f) continue;
                if ((p - ParkPlayground).magnitude < ParkPlaygroundRadius + 1.2f) continue;
                if (parkSeats.Exists(o => (new Vector2(o.x, o.y) - p).magnitude < o.z + 0.4f)) continue;
                if (!fountain && (p - ParkPlaza).magnitude < ParkPlazaRadius + 1.2f) continue;
                ParkPut(r.NextDouble() < 0.5 ? "PK_Bush" : "PK_BushLarge", new Vector3(p.x, 0f, p.y), R(0, 360), R(0.8f, 1.15f));
                ParkBlob(new Vector3(p.x, 0f, p.y), 0.8f);
            }

            // lawn flowers (daisy patches) and grass clumps
            int clusters = 0, guard = 0;
            while (clusters < 26 && guard++ < 2000)
            {
                Vector2 c = new Vector2(R(-26f, 26f), R(-18f, 30f));
                if (!ParkFree(c, 1.8f)) continue;
                for (int f = 0; f < 6; f++)
                {
                    Vector2 p = c + new Vector2(R(-0.9f, 0.9f), R(-0.9f, 0.9f));
                    if (!ParkFree(p, 1.4f)) continue;
                    ParkPutDetail(r.NextDouble() < 0.6 ? "PK_FlowerA" : "PK_FlowerB", new Vector3(p.x, 0f, p.y), R(0, 360), R(1.1f, 1.6f));
                }
                clusters++;
            }
            int clumps = 0; guard = 0;
            while (clumps < 80 && guard++ < 4000)
            {
                Vector2 p = new Vector2(R(-28f, 28f), R(-20f, 32f));
                bool nearThing = DistToParkPaths(p) < 1.6f;
                foreach (var t in parkTrees) if ((t.p - p).magnitude < 1.2f) nearThing = true;
                if (!nearThing && r.NextDouble() < 0.7) continue;
                if (!ParkFree(p, 1.15f)) continue;
                ParkPutDetail(r.NextDouble() < 0.5 ? "PK_GrassA" : "PK_GrassB", new Vector3(p.x, 0f, p.y), R(0, 360), R(1.4f, 2.2f));
                clumps++;
            }

            // fine wind-swayed tufts (shared procedural blades)
            var grass = new PropBatch();
            Mesh[] tufts = { SpikeMesh("EnvTuft0", 6, 0.1f, 0.2f, 0.016f, 0.07f, 11), SpikeMesh("EnvTuft1", 8, 0.08f, 0.16f, 0.014f, 0.09f, 12) };
            var tuftMat = WindLE("ParkTuft", "#6FA448", 0.025f);
            int placed = 0; guard = 0;
            while (placed < 320 && guard++ < 9000)
            {
                Vector2 p = new Vector2(R(-24f, 24f), R(-16f, 28f));
                if (!ParkFree(p, 1.2f)) continue;
                float s = R(0.8f, 1.4f);
                grass.Add(tuftMat, tufts[r.Next(2)], new Vector3(p.x, -0.01f, p.y), Quaternion.Euler(0, R(0, 360), 0), new Vector3(s, s, s));
                placed++;
            }
            BakeProps(grass, env, "GrassTufts", "ParkTufts", false);

            // far tree belt: low-poly LOD1 trees
            string[] far = { "PK_TreeOak_LOD1", "PK_TreeOak_LOD1", "PK_TreePlane_LOD1", "PK_TreeLinden_LOD1", "PK_TreeLinden_LOD1", "PK_TreeBirch_LOD1", "PK_TreeConifer" };
            placed = 0; guard = 0;
            while (placed < 150 && guard++ < 6000)
            {
                float a = R(0f, Mathf.PI * 2f), d = R(40f, 74f);
                Vector2 p = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                if (DistToParkPaths(p) < 3.2f) continue;
                ParkPut(far[r.Next(far.Length)], new Vector3(p.x, 0f, p.y), R(0, 360), R(1.05f, 1.5f), "Belt");
                placed++;
            }
        }

        static Mesh ParkArtCellDisc(string key, float radius, int seg, Vector2 cellUv)
        {
            var v = new List<Vector3> { Vector3.zero };
            var uv = new List<Vector2> { cellUv };
            var t = new List<int>();
            for (int i = 0; i < seg; i++)
            {
                float a = -i * Mathf.PI * 2f / seg;
                v.Add(new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius)); uv.Add(cellUv);
                t.AddRange(new[] { 0, 1 + i, 1 + (i + 1) % seg });
            }
            return ParkArtFlatMesh(key, v, uv, t);
        }

        static void ParkPutMesh(Mesh mesh, Vector3 pos, float yaw, Vector3 scale)
        {
            var cell = ParkCellOf(ParkChunkFor(pos, "Park"));
            cell.l0.frame = Matrix4x4.identity;
            cell.l0.Add(ParkAtlasMat(), mesh, pos, Quaternion.Euler(0f, yaw, 0f), scale);
        }

        // ------------------------------------------------------------------ city: ring road, mid-rise blocks, towers

        static void BuildParkCity(Transform env)
        {
            var r = new System.Random(515);
            Func<float, float, float> R = (a, c) => a + (float)r.NextDouble() * (c - a);

            var rings = new PropBatch();
            rings.Add(LE("ParkRoad", "#5A5E64", 0.15f), ParkArtAnnulus("ParkRoadRing", 79f, 87f, 96, 4f, 0.03f), Vector3.zero, Quaternion.identity, Vector3.one);
            rings.Add(LE("ParkSidewalk", "#C9C3B6", 0.1f), ParkArtAnnulus("ParkSidewalkRing", 87f, 93f, 96, 4f, 0.05f), Vector3.zero, Quaternion.identity, Vector3.one);
            rings.Add(LE("ParkCityFloor", "#AEB0AC", 0.1f), ParkArtAnnulus("ParkCityFloorRing", 93f, 300f, 64, 8f, 0.06f), Vector3.zero, Quaternion.identity, Vector3.one);
            rings.Add(LE("ParkLaneMark", "#E9E4D2", 0.2f), ParkArtAnnulus("ParkLaneRing", 82.9f, 83.1f, 128, 4f, 0.04f), Vector3.zero, Quaternion.identity, Vector3.one);
            BakeProps(rings, env, "CityGround", "ParkCityGround", false);

            // parked cars on the outer lane
            string[] cars = { "PK_Carsedan", "PK_Carhatchback", "PK_Cartaxi", "PK_Carstationwagon" };
            var cityMat = ParkCityMat();
            for (int i = 0; i < 16; i++)
            {
                float a = R(0f, Mathf.PI * 2f), d = 85.6f;
                Vector3 p = new Vector3(Mathf.Cos(a) * d, 0.03f, Mathf.Sin(a) * d);
                ParkPut(cars[r.Next(cars.Length)], p, -a * Mathf.Rad2Deg + (r.NextDouble() < 0.5 ? 0f : 180f), Vector3.one, "City", cityMat);
            }

            // ring 1: KayKit mid-rise blocks shoulder to shoulder, facing the park
            string[] blocks = { "PK_BuildingA", "PK_BuildingB", "PK_BuildingC", "PK_BuildingD", "PK_BuildingE", "PK_BuildingF", "PK_BuildingG", "PK_BuildingH" };
            float ang = 0f, rad = 99f;
            while (ang < Mathf.PI * 2f - 0.05f)
            {
                string m = blocks[r.Next(blocks.Length)];
                var mesh = ParkArtMesh(m);
                float w = mesh.bounds.size.x, dep = mesh.bounds.size.z;
                float hs = R(1.0f, 1.45f);
                float step = (w + R(0.5f, 3.5f)) / rad;
                float a = ang + step * 0.5f;
                Vector3 p = new Vector3(Mathf.Cos(a) * (rad + dep * 0.5f), 0.06f, Mathf.Sin(a) * (rad + dep * 0.5f));
                ParkPut(m, p, ParkYawTo(p, Vector3.zero), new Vector3(1f, hs, 1f), "City", cityMat);
                ang += step;
            }

            // rings 2 + 3: facade-textured towers (taller "downtown" cluster ahead-right, behind the playground)
            var facade = ParkArtTex("T_ParkFacade", 256, TextureWrapMode.Repeat);
            Material[] fm =
            {
                ParkArtMat("ParkFacadeWarm", facade, "#F1E6D6", 0.1f),
                ParkArtMat("ParkFacadeBlue", facade, "#C9D8E6", 0.25f),
                ParkArtMat("ParkFacadeSand", facade, "#E2C7A8", 0.1f),
                ParkArtMat("ParkFacadeGlass", facade, "#A9C0D6", 0.3f),
                ParkArtMat("ParkFacadeBrick", facade, "#D8A58A", 0.1f),
                ParkArtMat("ParkFacadeSlate", facade, "#AEB7C2", 0.15f),
            };
            var towers = new Dictionary<string, PropBatch>();
            var order = new List<string>();
            Action<string, Material, Mesh, Vector3, float> addTower = (key, mat, mesh, p, yaw) =>
            {
                PropBatch b;
                if (!towers.TryGetValue(key, out b)) { b = new PropBatch(); towers[key] = b; order.Add(key); }
                b.Add(mat, mesh, p, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
            };
            for (int ring = 0; ring < 2; ring++)
            {
                int count = ring == 0 ? 40 : 30;
                for (int i = 0; i < count; i++)
                {
                    float a = (i + R(-0.3f, 0.3f)) * Mathf.PI * 2f / count;
                    float deg = Mathf.Repeat(a * Mathf.Rad2Deg, 360f);
                    bool downtown = deg > 40f && deg < 95f;
                    float d = ring == 0 ? R(128f, 165f) : R(205f, 245f);
                    float h = ring == 0 ? (downtown ? R(48f, 95f) : R(24f, 58f)) : (downtown ? R(80f, 140f) : R(35f, 85f));
                    float w = R(15f, 26f), dep = R(14f, 22f);
                    Vector3 p = new Vector3(Mathf.Cos(a) * d, 0.06f, Mathf.Sin(a) * d);
                    var mesh = ParkTowerMesh("ParkTower" + ring + "_" + i, w, dep, h, r.NextDouble() < 0.4);
                    string sector = deg < 90f ? "NE" : deg < 180f ? "NW" : deg < 270f ? "SW" : "SE";
                    addTower("Towers" + ring + sector, fm[r.Next(fm.Length)], mesh, p, ParkYawTo(p, Vector3.zero) + R(-12f, 12f));
                }
            }
            // landmark: one slender super-tall tower in the downtown cluster (ahead-right, like a 432 Park Ave)
            {
                float a = 64f * Mathf.Deg2Rad;
                Vector3 p = new Vector3(Mathf.Cos(a) * 232f, 0.06f, Mathf.Sin(a) * 232f);
                addTower("Towers1NE", fm[3], ParkTowerMesh("ParkTowerLandmark", 13f, 13f, 170f, false), p, ParkYawTo(p, Vector3.zero));
            }
            var root = new GameObject("Skyline").transform;
            root.SetParent(env, false);
            foreach (var key in order) BakeProps(towers[key], root, key, "Park" + key, false);
        }

        /// <summary>Box tower (optionally set back near the top) with facade UVs: 1 tile = 3.6 m bay x 3.4 m storey.</summary>
        static Mesh ParkTowerMesh(string key, float w, float d, float h, bool setback)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var t = new List<int>();
            Action<Vector3, Vector3, float, float> box = (c, size, uOff, vOff) =>
            {
                Vector3 hs = size * 0.5f;
                Vector3[] dirs = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
                foreach (var f in dirs)
                {
                    Vector3 right = Vector3.Cross(Vector3.up, f);
                    float halfW = Mathf.Abs(Vector3.Dot(right, hs)), halfD = Mathf.Abs(Vector3.Dot(f, hs));
                    Vector3 o = c + f * halfD;
                    int s = v.Count;
                    v.Add(o - right * halfW + Vector3.down * hs.y); v.Add(o + right * halfW + Vector3.down * hs.y);
                    v.Add(o + right * halfW + Vector3.up * hs.y); v.Add(o - right * halfW + Vector3.up * hs.y);
                    float u1 = halfW * 2f / 3.6f, v1 = size.y / 3.4f;
                    uv.Add(new Vector2(uOff, vOff)); uv.Add(new Vector2(uOff + u1, vOff)); uv.Add(new Vector2(uOff + u1, vOff + v1)); uv.Add(new Vector2(uOff, vOff + v1));
                    for (int k = 0; k < 4; k++) n.Add(f);
                    var tri = new[] { s, s + 1, s + 2, s, s + 2, s + 3 };
                    if (Vector3.Dot(Vector3.Cross(v[s + 1] - v[s], v[s + 2] - v[s]), f) < 0f) tri = new[] { s, s + 2, s + 1, s, s + 3, s + 2 };
                    t.AddRange(tri);
                }
                int tp = v.Count;
                v.Add(c + new Vector3(-hs.x, hs.y, -hs.z)); v.Add(c + new Vector3(hs.x, hs.y, -hs.z)); v.Add(c + new Vector3(hs.x, hs.y, hs.z)); v.Add(c + new Vector3(-hs.x, hs.y, hs.z));
                for (int k = 0; k < 4; k++) { n.Add(Vector3.up); uv.Add(new Vector2(0.06f, 0.5f)); }
                t.AddRange(new[] { tp, tp + 1, tp + 2, tp, tp + 2, tp + 3 });
                ParkArtFixUpWinding(v, t, t.Count - 6, 6);
            };
            float h0 = setback ? h * 0.72f : h;
            box(new Vector3(0f, h0 * 0.5f, 0f), new Vector3(w, h0, d), 0f, 0f);
            if (setback) box(new Vector3(0f, h0 + (h - h0) * 0.5f, 0f), new Vector3(w * 0.7f, h - h0, d * 0.7f), 0.5f, 0f);
            box(new Vector3(w * 0.12f, h + 1.4f, 0f), new Vector3(w * 0.3f, 2.8f, d * 0.3f), 0.06f, 0.02f);   // rooftop plant room
            var m = new Mesh();
            m.SetVertices(v); m.SetUVs(0, uv); m.SetNormals(n); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return Save(key, m);
        }

        // ------------------------------------------------------------------ NPC seat (gameplay; unchanged)

        static void BuildParkBench(Transform props)
        {
            var bench = new GameObject("Bench");
            bench.transform.SetParent(props, false);
            bench.transform.position = new Vector3(NpcPos.x, 0f, NpcPos.z + 0.05f);
            ItemPart("Model", bench.transform, ParkSeatBenchMesh(), new[] { ItemLit("BenchWood", "#C98345", 0.15f), ItemLit("BenchWoodDark", "#9C6232", 0.12f), ItemLit("BenchIron", "#2F3A40", 0.35f) });
            var seat = bench.AddComponent<BoxCollider>();
            seat.center = new Vector3(0f, 0.415f, 0f);
            seat.size = new Vector3(1.6f, 0.05f, 0.42f);
            for (int s = -1; s <= 1; s += 2)
                StaticCollider(bench.transform, "LegCollider", new Vector3(s * 0.62f, 0.2f, 0f), new Vector3(0.08f, 0.4f, 0.36f));
        }

        static Mesh ParkSeatBenchMesh()
        {
            var b = new ItemMesh(3);
            for (int i = 0; i < 3; i++)
            {
                b.At(new Vector3(0f, 0.4175f, -0.14f + i * 0.14f));
                b.Box(i == 1 ? 1 : 0, new Vector3(1.6f, 0.045f, 0.125f), 0.006f);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 0.62f;
                b.At(new Vector3(x, 0.38f, 0f)); b.Box(2, new Vector3(0.07f, 0.035f, 0.42f), 0.006f);
                for (int z = -1; z <= 1; z += 2)
                {
                    b.At(new Vector3(x, 0.19f, z * 0.15f), Quaternion.Euler(z * 6f, 0, 0));
                    b.Box(2, new Vector3(0.055f, 0.39f, 0.055f), 0.008f);
                }
                b.At(new Vector3(x, 0.1f, 0f)); b.Box(2, new Vector3(0.04f, 0.035f, 0.3f), 0.005f);
                b.At(new Vector3(x, 0.012f, 0f)); b.Box(2, new Vector3(0.1f, 0.024f, 0.42f), 0.006f);
            }
            for (int i = 0; i < 3; i++)
                for (int s = -1; s <= 1; s += 2)
                {
                    b.At(new Vector3(s * 0.62f, 0.4415f, -0.14f + i * 0.14f));
                    b.Lathe(2, new[] { new Vector2(0f, 0f), new Vector2(0.008f, 0f), new Vector2(0.006f, 0.002f), new Vector2(0f, 0.002f) }, 6);
                }
            return b.Build("Item_ParkSeatBench");
        }
    }
}
