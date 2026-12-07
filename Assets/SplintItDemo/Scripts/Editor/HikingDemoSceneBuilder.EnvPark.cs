using System;
using System.Collections.Generic;
using UnityEngine;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        static readonly Vector2 ParkPlaza = new Vector2(0f, 0.5f);
        const float ParkPlazaRadius = 3.3f;
        static readonly Vector2 ParkPlayground = new Vector2(0f, 9.8f);
        const float ParkPlaygroundRadius = 5.2f;

        static readonly Vector2[][] ParkPaths =
        {
            new[] { new Vector2(-45f, -2.4f), new Vector2(-18f, -3.4f), new Vector2(-6f, -2.6f), new Vector2(0f, -2.5f), new Vector2(7f, -2.2f), new Vector2(18f, -1.2f), new Vector2(45f, -3.2f) },
            new[] { new Vector2(0.2f, 2.5f), new Vector2(0.5f, 5.0f) },
            new[] { new Vector2(2.6f, 1.6f), new Vector2(8f, 4f), new Vector2(16f, 6.5f), new Vector2(30f, 13f), new Vector2(45f, 16f) },
            new[] { new Vector2(-2.6f, 1.6f), new Vector2(-8f, 3.2f), new Vector2(-16f, 2.4f), new Vector2(-30f, 5f), new Vector2(-45f, 4f) },
            new[] { new Vector2(4.6f, 11.5f), new Vector2(10f, 15f), new Vector2(14f, 26f), new Vector2(16f, 45f) },
        };

        static readonly Vector2[] ParkBeds = { new Vector2(-6.0f, 0.2f), new Vector2(6.2f, -0.1f) };

        static float DistToParkPaths(Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var path in ParkPaths)
                for (int i = 0; i < path.Length - 1; i++)
                {
                    Vector2 a = path[i], b = path[i + 1], ab = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                    best = Mathf.Min(best, (p - (a + ab * t)).magnitude);
                }
            return best;
        }

        static bool ParkFree(Vector2 p, float pathClear)
        {
            if ((p - ParkPlaza).magnitude < ParkPlazaRadius + 1.6f) return false;
            if ((p - ParkPlayground).magnitude < ParkPlaygroundRadius + 1.2f) return false;
            if (DistToParkPaths(p) < pathClear) return false;
            return true;
        }

        static void BuildParkEnvironment(Transform env)
        {
            BuildLighting(env);
            RenderSettings.fogStartDistance = 30f;
            RenderSettings.fogEndDistance = 260f;

            FlatGround(env, "ParkGround", DetailMat("ParkGrass", "#86B95A", 0.04f, 1f), 150f, 2.2f);

            var gravel = DetailMat("ParkGravel", "#DCCBA6", 0.05f, 1f);
            for (int i = 0; i < ParkPaths.Length; i++)
                MeshObj("Path", Ribbon("ParkPath" + i, ParkPaths[i], 1.8f, 2.2f), env, new Vector3(0, 0.006f + i * 0.0004f, 0), Vector3.one, gravel, Quaternion.identity, false);

            MeshObj("PlazaEdge", BlobDisc("ParkDisc", 48, 0f, 3), env, new Vector3(ParkPlaza.x, 0.009f, ParkPlaza.y), new Vector3(ParkPlazaRadius + 0.18f, 1f, ParkPlazaRadius + 0.18f), LE("ParkPlazaEdge", "#A79C88", 0.1f), Quaternion.identity, false);
            MeshObj("Plaza", BlobDisc("ParkDisc", 48, 0f, 3), env, new Vector3(ParkPlaza.x, 0.011f, ParkPlaza.y), new Vector3(ParkPlazaRadius, 1f, ParkPlazaRadius), LE("ParkPlaza", "#D9CFB8", 0.12f), Quaternion.identity, false);
            MeshObj("PlaygroundEdge", BlobDisc("ParkDisc", 48, 0f, 3), env, new Vector3(ParkPlayground.x, 0.010f, ParkPlayground.y), new Vector3(ParkPlaygroundRadius + 0.2f, 1f, ParkPlaygroundRadius + 0.2f), LE("ParkRubberEdge", "#7E6A5A", 0.1f), Quaternion.identity, false);
            MeshObj("PlaygroundMat", BlobDisc("ParkDisc", 48, 0f, 3), env, new Vector3(ParkPlayground.x, 0.012f, ParkPlayground.y), new Vector3(ParkPlaygroundRadius, 1f, ParkPlaygroundRadius), LE("ParkRubber", "#E3895C", 0.08f), Quaternion.identity, false);

            BuildPlayground(env);
            BuildParkFurniture(env);
            BuildParkGreenery(env);
            BuildParkSkyline(env);
            CloudRing(env, 10, 9091);
        }

        static void BuildPlayground(Transform env)
        {
            var b = new PropBatch();
            var red = LE("ParkFrameRed", "#E04F3F", 0.35f);
            var blue = LE("ParkFrameBlue", "#2F7BE0", 0.35f);
            var yellow = LE("ParkSlideYellow", "#F4C430", 0.5f);
            var green = LE("ParkFrameGreen", "#3BB273", 0.35f);
            var metal = LE("ParkMetal", "#A7B0BA", 0.5f);
            var wood = LE("ParkWood", "#B7793F", 0.15f);
            var sand = LE("ParkSand", "#E8D49E", 0.05f);

            b.Frame(new Vector3(-2.6f, 0f, 9.4f), 0f);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 top = new Vector3(s * 1.35f, 2.2f, 0f);
                b.Bar(red, new Vector3(s * 1.5f, 0f, -0.75f), top, 0.05f);
                b.Bar(red, new Vector3(s * 1.5f, 0f, 0.75f), top, 0.05f);
                b.Bar(red, new Vector3(s * 1.45f, 0.6f, -0.52f), new Vector3(s * 1.45f, 0.6f, 0.52f), 0.03f);
            }
            b.Bar(red, new Vector3(-1.45f, 2.2f, 0f), new Vector3(1.45f, 2.2f, 0f), 0.065f);
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 0.6f;
                for (int c = -1; c <= 1; c += 2)
                    b.Bar(metal, new Vector3(x + c * 0.2f, 2.18f, 0f), new Vector3(x + c * 0.2f, 0.55f, 0f), 0.008f);
                b.Box(blue, new Vector3(x, 0.53f, 0f), new Vector3(0.46f, 0.04f, 0.2f));
            }

            b.Frame(new Vector3(2.9f, 0f, 9.0f), -25f);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    b.Cyl(blue, new Vector3(sx * 0.4f, 1.15f, sz * 0.4f), 0.05f, 2.3f);
            b.Box(green, new Vector3(0f, 1.4f, 0f), new Vector3(0.9f, 0.07f, 0.9f));
            b.Add(red, Cone("ParkRoof", 4, 1f, 1f, 0f), new Vector3(0f, 2.3f, 0f), Quaternion.Euler(0, 45, 0), new Vector3(0.78f, 0.55f, 0.78f));
            for (int s = -1; s <= 1; s += 2)
                b.Bar(yellow, new Vector3(s * 0.25f, 0f, -1.25f), new Vector3(s * 0.25f, 1.45f, -0.42f), 0.03f);
            for (int r = 1; r <= 5; r++)
            {
                float t = r / 6f;
                b.Bar(yellow, new Vector3(-0.25f, Mathf.Lerp(0f, 1.45f, t), Mathf.Lerp(-1.25f, -0.42f, t)), new Vector3(0.25f, Mathf.Lerp(0f, 1.45f, t), Mathf.Lerp(-1.25f, -0.42f, t)), 0.022f);
            }
            Vector3 c0 = new Vector3(0f, 1.42f, 0.45f), c1 = new Vector3(0f, 0.28f, 2.55f);
            b.Beam(yellow, c0, c1, new Vector2(0.56f, 0.04f));
            b.Beam(yellow, c1, c1 + new Vector3(0f, -0.06f, 0.45f), new Vector2(0.56f, 0.04f));
            for (int s = -1; s <= 1; s += 2)
                b.Beam(yellow, c0 + new Vector3(s * 0.29f, 0.09f, 0f), c1 + new Vector3(s * 0.29f, 0.09f, 0f), new Vector2(0.03f, 0.2f));
            for (int s = -1; s <= 1; s += 2)
                b.Bar(metal, new Vector3(s * 0.45f, 1.45f, 0.42f), new Vector3(s * 0.45f, 2.05f, 0.42f), 0.02f);

            b.Frame(new Vector3(0.4f, 0f, 13.2f), 8f);
            b.Box(green, new Vector3(0f, 0.22f, 0f), new Vector3(0.28f, 0.44f, 0.36f));
            b.Cyl(metal, new Vector3(0f, 0.47f, 0f), 0.05f, 0.42f, Quaternion.Euler(90, 0, 0));
            Quaternion tilt = Quaternion.Euler(0, 0, 9f);
            b.Box(wood, new Vector3(0f, 0.52f, 0f), new Vector3(3.2f, 0.06f, 0.26f), tilt);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 end = tilt * new Vector3(s * 1.3f, 0.55f, 0f) + new Vector3(0, 0.0f, 0f);
                b.Box(red, end + new Vector3(0, 0.03f, 0f), new Vector3(0.34f, 0.05f, 0.3f), tilt);
                Vector3 h = tilt * new Vector3(s * 1.05f, 0.55f, 0f);
                b.Bar(metal, h, h + new Vector3(0, 0.3f, 0), 0.02f);
                b.Bar(metal, h + new Vector3(0, 0.3f, -0.12f), h + new Vector3(0, 0.3f, 0.12f), 0.02f);
            }

            b.Frame(new Vector3(-3.3f, 0f, 13.6f), 12f);
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(wood, new Vector3(0f, 0.12f, s * 0.95f), new Vector3(2.1f, 0.24f, 0.18f));
                b.Box(wood, new Vector3(s * 0.96f, 0.12f, 0f), new Vector3(0.18f, 0.24f, 1.72f));
            }
            b.Box(sand, new Vector3(0f, 0.1f, 0f), new Vector3(1.74f, 0.2f, 1.72f));
            b.Box(red, new Vector3(0.4f, 0.24f, 0.2f), new Vector3(0.14f, 0.1f, 0.14f), Quaternion.Euler(0, 30, 0));

            var fenceMat = LE("ParkFence", "#F2EEE6", 0.2f);
            b.Frame(Vector3.zero, 0f);
            Vector3 pc = new Vector3(ParkPlayground.x, 0f, ParkPlayground.y);
            float fr = ParkPlaygroundRadius + 0.45f;
            int posts = 56;
            for (int i = 0; i < posts; i++)
            {
                float a = i * Mathf.PI * 2f / posts;
                float gapA = Mathf.DeltaAngle(a * Mathf.Rad2Deg, 270f);
                if (Mathf.Abs(gapA) < 9f) continue;
                Vector3 p = pc + new Vector3(Mathf.Cos(a) * fr, 0f, Mathf.Sin(a) * fr);
                b.Box(fenceMat, p + new Vector3(0, 0.32f, 0), new Vector3(0.06f, 0.64f, 0.06f), Quaternion.Euler(0, -a * Mathf.Rad2Deg, 0));
                float a1 = (i + 1) * Mathf.PI * 2f / posts;
                if (Mathf.Abs(Mathf.DeltaAngle(a1 * Mathf.Rad2Deg, 270f)) < 9f) continue;
                Vector3 q = pc + new Vector3(Mathf.Cos(a1) * fr, 0f, Mathf.Sin(a1) * fr);
                b.Beam(fenceMat, p + new Vector3(0, 0.5f, 0), q + new Vector3(0, 0.5f, 0), new Vector2(0.03f, 0.07f));
                b.Beam(fenceMat, p + new Vector3(0, 0.2f, 0), q + new Vector3(0, 0.2f, 0), new Vector2(0.03f, 0.07f));
            }
            BakeProps(b, env, "Playground", "ParkPlayground", true);
        }

        static void ParkBenchInto(PropBatch b, Material wood, Material iron, Vector3 pos, float yaw, bool back)
        {
            b.Frame(pos, yaw);
            for (int i = 0; i < 3; i++)
                b.Box(wood, new Vector3(0f, 0.42f, -0.13f + i * 0.13f), new Vector3(1.6f, 0.045f, 0.11f));
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 0.62f;
                b.Box(iron, new Vector3(x, 0.2f, 0.14f), new Vector3(0.06f, 0.4f, 0.06f));
                b.Box(iron, new Vector3(x, 0.2f, -0.14f), new Vector3(0.06f, 0.4f, 0.06f));
                b.Box(iron, new Vector3(x, 0.39f, 0f), new Vector3(0.07f, 0.04f, 0.42f));
                if (back)
                {
                    b.Box(iron, new Vector3(x, 0.62f, -0.2f), new Vector3(0.06f, 0.46f, 0.05f), Quaternion.Euler(-12, 0, 0));
                    b.Box(iron, new Vector3(x, 0.62f, 0.02f), new Vector3(0.05f, 0.05f, 0.4f));
                }
            }
            if (back)
                for (int i = 0; i < 2; i++)
                    b.Box(wood, new Vector3(0f, 0.6f + i * 0.17f, -0.205f - i * 0.035f), new Vector3(1.6f, 0.11f, 0.04f), Quaternion.Euler(-12, 0, 0));
        }

        static void BuildParkFurniture(Transform env)
        {
            var b = new PropBatch();
            var wood = LE("ParkBenchWood", "#B8763A", 0.18f);
            var iron = LE("ParkIron", "#2F3A40", 0.35f);
            var binMat = LE("ParkBin", "#3C6E47", 0.3f);
            var lampGlass = LE("ParkLampGlass", "#FFF1C4", 0.4f);
            if (lampGlass.HasProperty("_EmissionColor"))
            {
                lampGlass.EnableKeyword("_EMISSION");
                lampGlass.SetColor("_EmissionColor", H("#FFE7A8") * 0.35f);
                lampGlass.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }

            var benches = new[]
            {
                (new Vector3(-4.6f, 0f, 3.9f), 115f), (new Vector3(4.9f, 0f, 3.4f), -115f),
                (new Vector3(-5.9f, 0f, 9.6f), 90f), (new Vector3(6.1f, 0f, 10.6f), -95f),
                (new Vector3(-9f, 0f, -4.4f), 0f), (new Vector3(8f, 0f, -3.9f), 0f), (new Vector3(-12f, 0f, -0.9f), 180f)
            };
            foreach (var (p, yaw) in benches)
            {
                ParkBenchInto(b, wood, iron, p, yaw, true);
                b.Frame(p, yaw);
                b.Cyl(binMat, new Vector3(1.15f, 0.38f, -0.05f), 0.2f, 0.76f);
                b.Cyl(iron, new Vector3(1.15f, 0.78f, -0.05f), 0.215f, 0.05f);
            }

            b.Frame(Vector3.zero, 0f);
            var lamps = new List<Vector2>();
            foreach (var path in ParkPaths)
            {
                float acc = 0f;
                for (int i = 0; i < path.Length - 1; i++)
                {
                    Vector2 a = path[i], c = path[i + 1], dir = (c - a).normalized, side = new Vector2(dir.y, -dir.x);
                    float len = (c - a).magnitude;
                    for (float t = 3f - acc; t < len; t += 9f)
                    {
                        Vector2 q = a + dir * t + side * 1.35f;
                        if (q.magnitude > 40f || q.magnitude < 4.5f) continue;
                        if ((q - ParkPlayground).magnitude < ParkPlaygroundRadius + 0.8f) continue;
                        if (lamps.Exists(o => (o - q).magnitude < 4f)) continue;
                        bool inBed = false;
                        foreach (var bed in ParkBeds) if ((bed - q).magnitude < 1.6f) inBed = true;
                        if (inBed) continue;
                        lamps.Add(q);
                        Vector3 g = new Vector3(q.x, 0f, q.y);
                        b.Cyl(iron, g + new Vector3(0, 0.15f, 0), 0.12f, 0.3f);
                        b.Cyl(iron, g + new Vector3(0, 1.7f, 0), 0.045f, 3.4f);
                        b.Box(iron, g + new Vector3(0, 3.42f, 0), new Vector3(0.36f, 0.05f, 0.36f));
                        b.Box(lampGlass, g + new Vector3(0, 3.22f, 0), new Vector3(0.26f, 0.34f, 0.26f));
                        b.Add(iron, Cone("ParkRoof", 4, 1f, 1f, 0f), g + new Vector3(0, 3.44f, 0), Quaternion.Euler(0, 45, 0), new Vector3(0.26f, 0.2f, 0.26f));
                    }
                    acc = (acc + len) % 9f;
                }
            }
            BakeProps(b, env, "Furniture", "ParkFurniture", true);
        }

        static void BuildParkGreenery(Transform env)
        {
            var r = new System.Random(2024);
            Func<float, float, float> R = (a, c) => a + (float)r.NextDouble() * (c - a);
            var trunk = LE("ParkTrunk", "#7A5638", 0.05f);
            string[] canopyHex = { "#6FAE4E", "#5C9E4C", "#88BE58", "#D8B54E" };
            var canopies = new Material[canopyHex.Length];
            for (int i = 0; i < canopyHex.Length; i++) canopies[i] = LE("ParkCanopy" + i, canopyHex[i], 0.06f);
            var pine = LE("ParkPine", "#3F7A50", 0.05f);
            var bush = LE("ParkBush", "#4E8F45", 0.05f);
            var soil = LE("ParkSoil", "#7A5A3E", 0.05f);
            string[] flowerHex = { "#FF5D73", "#FFD23F", "#B15CFF", "#FFFFFF" };

            var near = new PropBatch();
            int placed = 0, guard = 0;
            while (placed < 46 && guard++ < 3000)
            {
                Vector2 p = new Vector2(R(-34f, 34f), R(-22f, 36f));
                if (p.magnitude < 7f || !ParkFree(p, 2.4f)) continue;
                float s = R(0.9f, 1.6f);
                if (r.NextDouble() < 0.2) PineInto(near, trunk, pine, new Vector3(p.x, 0f, p.y), s, R(0, 360));
                else TreeInto(near, trunk, canopies[r.Next(canopies.Length)], new Vector3(p.x, 0f, p.y), s, r.Next(3), R(0, 360));
                placed++;
            }
            for (int i = 0; i < 36; i++)
            {
                float a = Mathf.PI * (0.85f + i * 1.3f / 36f) + R(-0.03f, 0.03f);
                Vector2 p = ParkPlaza + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (ParkPlazaRadius + 0.75f);
                if (DistToParkPaths(p) < 1.3f) continue;
                float s = R(0.45f, 0.7f);
                near.Add(bush, Ico(1 + i % 3), new Vector3(p.x, s * 0.35f, p.y), Quaternion.Euler(0, R(0, 360), 0), new Vector3(s, s * 0.75f, s));
            }
            Vector2[] beds = ParkBeds;
            foreach (var bed in beds)
            {
                near.Cyl(soil, new Vector3(bed.x, 0.04f, bed.y), 1.05f, 0.08f);
                for (int f = 0; f < 34; f++)
                {
                    float a = R(0, Mathf.PI * 2f), d = Mathf.Sqrt(R(0f, 1f)) * 0.9f;
                    var fm = LE("ParkFlower" + (f % flowerHex.Length), flowerHex[f % flowerHex.Length], 0.15f);
                    float hs = R(0.06f, 0.1f);
                    near.Add(bush, Ico(2), new Vector3(bed.x + Mathf.Cos(a) * d, 0.1f, bed.y + Mathf.Sin(a) * d), Quaternion.identity, new Vector3(0.09f, 0.12f, 0.09f));
                    near.Add(fm, Ico(1 + f % 3), new Vector3(bed.x + Mathf.Cos(a) * d, 0.18f + hs * 0.3f, bed.y + Mathf.Sin(a) * d), Quaternion.Euler(0, R(0, 360), 0), Vector3.one * hs);
                }
            }
            BakeProps(near, env, "Trees", "ParkTrees", true);

            var far = new PropBatch();
            placed = 0; guard = 0;
            while (placed < 150 && guard++ < 4000)
            {
                float a = R(0f, Mathf.PI * 2f), d = R(38f, 68f);
                Vector2 p = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                if (DistToParkPaths(p) < 3f) continue;
                float s = R(1.5f, 2.6f);
                if (r.NextDouble() < 0.3) PineInto(far, trunk, pine, new Vector3(p.x, -0.1f, p.y), s, R(0, 360));
                else TreeInto(far, trunk, canopies[r.Next(3)], new Vector3(p.x, -0.1f, p.y), s, r.Next(3), R(0, 360));
                placed++;
            }
            BakeProps(far, env, "TreeBelt", "ParkTreeBelt", false);

            var grass = new PropBatch();
            Mesh[] tufts = { SpikeMesh("EnvTuft0", 6, 0.1f, 0.2f, 0.016f, 0.07f, 11), SpikeMesh("EnvTuft1", 8, 0.08f, 0.16f, 0.014f, 0.09f, 12) };
            var tuftMat = LE("ParkTuft", "#6E9E48", 0.05f);
            placed = 0; guard = 0;
            while (placed < 700 && guard++ < 9000)
            {
                Vector2 p = new Vector2(R(-26f, 26f), R(-18f, 30f));
                if (!ParkFree(p, 1.2f)) continue;
                float s = R(0.8f, 1.4f);
                grass.Add(tuftMat, tufts[r.Next(2)], new Vector3(p.x, -0.01f, p.y), Quaternion.Euler(0, R(0, 360), 0), new Vector3(s, s, s));
                placed++;
            }
            BakeProps(grass, env, "GrassTufts", "ParkTufts", false);
        }

        static void BuildParkSkyline(Transform env)
        {
            var r = new System.Random(515);
            Func<float, float, float> R = (a, c) => a + (float)r.NextDouble() * (c - a);
            string[] hex = { "#B9C3CE", "#A7B2BF", "#CBC3B7", "#B4AFA6" };
            var b = new PropBatch();
            var glass = LE("ParkCityWindow", "#8FA3B8", 0.5f);
            for (int i = 0; i < 46; i++)
            {
                float a = i * Mathf.PI * 2f / 46f + R(-0.04f, 0.04f), d = R(115f, 150f);
                Vector3 p = new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
                float h = R(10f, 30f), w = R(9f, 16f), dpt = R(9f, 15f);
                Quaternion q = Quaternion.Euler(0, -a * Mathf.Rad2Deg, 0);
                var m = LE("ParkCity" + (i % hex.Length), hex[i % hex.Length], 0.1f);
                b.Add(m, CubeMesh, p + new Vector3(0, h * 0.5f, 0), q, new Vector3(dpt, h, w));
                for (int f = 1; f < h / 4f; f++)
                    b.Add(glass, CubeMesh, p + new Vector3(0, f * 4f, 0), q, new Vector3(dpt + 0.2f, 1.2f, w * 0.86f));
            }
            HillRing(env, "Park", new[] { "#7BA862", "#6D9F63" }, 10, 150f, 190f, new Vector2(8f, 16f));
            BakeProps(b, env, "Skyline", "ParkSkyline", false);
        }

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
