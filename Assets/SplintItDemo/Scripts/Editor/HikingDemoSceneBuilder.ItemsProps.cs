using UnityEngine;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        static Color ItemShade(string hex, float k)
        {
            Color c = H(hex);
            return new Color(c.r * k, c.g * k, c.b * k, 1f);
        }

        static Mesh TableMesh(string key, Vector2 size)
        {
            var b = new ItemMesh(4);
            float sx = size.x, sz = size.y;
            int n = Mathf.Max(3, Mathf.RoundToInt(sz / 0.105f));
            float pw = sz / n, gap = 0.006f;
            var rnd = new System.Random(key.Length * 31 + n);
            for (int i = 0; i < n; i++)
            {
                float jx = ((float)rnd.NextDouble() * 2f - 1f) * 0.004f;
                float jl = (float)rnd.NextDouble() * 0.006f;
                b.At(new Vector3(jx, TableTop - 0.016f, -sz / 2f + pw * (i + 0.5f)));
                b.Box(i % 2, new Vector3(sx - jl, 0.032f, pw - gap), 0.0045f);
            }
            b.At(new Vector3(0, TableTop - 0.037f, 0));
            b.Box(3, new Vector3(sx - 0.03f, 0.01f, sz - 0.03f));
            float ay = TableTop - 0.072f;
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(0, ay, s * (sz / 2f - 0.05f)));
                b.Box(2, new Vector3(sx - 0.1f, 0.06f, 0.02f), 0.004f);
                b.At(new Vector3(s * (sx / 2f - 0.05f), ay, 0));
                b.Box(2, new Vector3(0.02f, 0.06f, sz - 0.1f), 0.004f);
                b.At(new Vector3(0, 0.16f, s * (sz / 2f - 0.06f)));
                b.Box(2, new Vector3(sx - 0.12f, 0.028f, 0.022f), 0.004f);
            }
            float legTop = TableTop - 0.042f;
            for (int sxn = -1; sxn <= 1; sxn += 2)
                for (int szn = -1; szn <= 1; szn += 2)
                {
                    b.At(new Vector3(sxn * (sx / 2f - 0.06f), 0, szn * (sz / 2f - 0.06f)));
                    b.Lathe(2, new[] { new Vector2(0f, 0f), new Vector2(0.026f, 0f), new Vector2(0.04f, legTop), new Vector2(0f, legTop) }, 4, Mathf.PI / 4f);
                    b.Lathe(3, new[] { new Vector2(0f, -0.001f), new Vector2(0.028f, -0.001f), new Vector2(0.028f, 0.012f), new Vector2(0f, 0.012f) }, 4, Mathf.PI / 4f);
                }
            return b.Build(key);
        }

        static Mesh LogMesh()
        {
            var b = new ItemMesh(4);
            const float R = 0.22f;
            var c = new Vector3[6];
            var r = new float[6];
            float[] rr = { 0.975f, 1.0f, 0.985f, 1.0f, 0.99f, 0.97f };
            float[] oy = { 0f, 0.004f, -0.002f, 0.003f, 0f, -0.003f };
            for (int i = 0; i < 6; i++) { c[i] = new Vector3(-0.8f + i * 0.32f, oy[i], oy[5 - i]); r[i] = R * rr[i]; }
            var rnd = new System.Random(77);
            var dark = new bool[5, 14];
            for (int i = 0; i < 5; i++) for (int j = 0; j < 14; j++) dark[i, j] = rnd.NextDouble() < 0.3;
            b.Tube(0, c, r, 14, 2, (i, j) => dark[i, j] ? 1 : 0, 0.05f);
            for (int e = 0; e < 2; e++)
            {
                float er = r[e == 0 ? 0 : 5] * 0.93f;
                Vector3 p = c[e == 0 ? 0 : 5] + new Vector3(e == 0 ? -0.0012f : 0.0012f, 0, 0);
                b.At(p, Quaternion.Euler(0, 0, e == 0 ? 90 : -90));
                float[] edges = { 1f, 0.94f, 0.66f, 0.61f, 0.37f, 0.33f, 0.08f, 0f };
                var prof = new Vector2[edges.Length];
                for (int k = 0; k < edges.Length; k++) prof[k] = new Vector2(edges[k] * er, 0f);
                b.Lathe(3, prof, 16, 0f, (i, j) => j % 2 == 0 ? 3 : 2);
            }
            b.At(Vector3.zero);
            b.Tube(0, new[] { new Vector3(0.42f, 0.08f, 0.19f), new Vector3(0.45f, 0.13f, 0.27f), new Vector3(0.47f, 0.16f, 0.32f) }, new[] { 0.045f, 0.034f, 0.028f }, 7, 2);
            b.At(new Vector3(-0.5f, -0.02f, -0.212f), Quaternion.Euler(10, 0, 0), new Vector3(0.05f, 0.04f, 0.02f));
            b.Blob(9, 0.12f, 2f, (nrm, cen) => 1);
            return b.Build("Item_Log");
        }

        static void BuildLog(Transform props)
        {
            var log = new GameObject("Log");
            log.transform.SetParent(props, false);
            log.transform.position = new Vector3(NpcPos.x, 0.22f, NpcPos.z + 0.05f);
            // textured seat log (tools/blender/env/hiking: bark from Poly Haven CC0 "bark_brown_02"); procedural fallback
            var seatMesh = HikeMesh("Gen_SeatLog", "Gen_SeatLog");
            if (seatMesh != null)
                MeshObj("Model", seatMesh, log.transform, Vector3.zero, Vector3.one, HikeAtlasMat("M_HikeSeatLog", "T_SeatLog.png", "T_SeatLog_N.png"), Quaternion.Euler(0f, 180f, 0f));
            else
                ItemPart("Model", log.transform, LogMesh(), new[] { ItemLit("LogBark", "#8A5A33", 0.08f), ItemLit("LogBarkDark", "#5C3920", 0.08f), ItemLit("LogCut", "#F1D7A6", 0.1f), ItemLit("LogRing", "#C9955A", 0.1f) });
            var cap = log.AddComponent<CapsuleCollider>();
            cap.direction = 0; cap.radius = 0.22f; cap.height = 1.6f;
            Vector3 basePos = log.transform.position;
            for (int i = 0; i < 2; i++)
            {
                Vector3 p = new Vector3(basePos.x - 0.86f - i * 0.07f, 0f, basePos.z + 0.08f - i * 0.1f);
                float s = 1f - i * 0.3f;
                var m = new GameObject("Mushroom");
                m.transform.SetParent(log.transform, false);
                m.transform.position = p;
                MeshObj("Stem", Cone("Item_MushStem", 6, 1f, 1.6f, 0f), m.transform, Vector3.zero, new Vector3(0.018f, 0.045f, 0.018f) * s, ItemLit("MushStem", "#FFF3D6"), Quaternion.identity, false);
                MeshObj("Cap", Ico(1), m.transform, new Vector3(0, 0.06f * s, 0), new Vector3(0.05f, 0.03f, 0.05f) * s, ItemLit("MushCap", "#E8412C", 0.3f), Quaternion.identity, false);
            }
        }

        static GameObject GhostRoot(Mesh mesh)
        {
            var root = new GameObject("Ghost");
            ItemPart("Outline", root.transform, mesh, new[] { GhostMat("Fill", "#25F4EE", 0.32f), GhostMat("Rim", "#B8FFFC", 0.95f) }, false);
            root.AddComponent<GhostPulse>();
            return root;
        }

        static Mesh GhostRodMesh(string key, float radius, float length, int sides, int midRings)
        {
            var b = new ItemMesh(2);
            float h = length / 2f;
            b.Tube(0, new[] { new Vector3(0, 0, -h), new Vector3(0, 0, h) }, new[] { radius, radius }, sides, 0);
            float rw = Mathf.Min(0.012f, length * 0.6f);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(0, 0, s * (h - rw / 2f)));
                b.Ring(1, radius + 0.002f, radius + 0.002f, rw, 0.006f, sides);
            }
            for (int i = 1; i <= midRings; i++)
            {
                b.At(new Vector3(0, 0, -h + i * length / (midRings + 1)));
                b.Ring(1, radius + 0.002f, radius + 0.002f, 0.006f, 0.005f, sides);
            }
            return b.Build(key);
        }

        static Mesh GhostPadMesh(Vector3 size)
        {
            var b = new ItemMesh(2);
            b.Box(0, size, 0.004f);
            float t = 0.012f, hh = size.y + 0.004f;
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(0, 0, s * (size.z / 2f - t / 2f)));
                b.Box(1, new Vector3(size.x, hh, t), 0.002f);
                b.At(new Vector3(s * (size.x / 2f - t / 2f), 0, 0));
                b.Box(1, new Vector3(t, hh, size.z - 2f * t), 0.002f);
            }
            return b.Build("Ghost_Padding");
        }

        static Mesh GhostFrameMesh(Vector2 half)
        {
            var b = new ItemMesh(2);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(0, 0, s * half.y));
                b.Box(1, new Vector3(half.x * 2f, 0.006f, 0.014f), 0.002f);
                b.At(new Vector3(s * half.x, 0, 0));
                b.Box(1, new Vector3(0.014f, 0.006f, half.y * 2f), 0.002f);
                for (int u = -1; u <= 1; u += 2)
                {
                    b.At(new Vector3(s * (half.x - 0.035f), 0.001f, u * half.y));
                    b.Box(1, new Vector3(0.08f, 0.008f, 0.028f), 0.003f);
                    b.At(new Vector3(s * half.x, 0.001f, u * (half.y - 0.035f)));
                    b.Box(1, new Vector3(0.028f, 0.008f, 0.08f), 0.003f);
                }
            }
            return b.Build("Ghost_Prep");
        }
    }
}
