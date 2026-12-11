using UnityEngine;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        static SplintItem[] BuildParkItems(Transform props)
        {
            var parent = new GameObject("Items").transform;
            parent.SetParent(props, false);
            float T = TableTop;

            var plank = NewItem(parent, "Item_Plank", "Plank", ItemRole.RigidSupport, new Vector3(-0.80f, T + 0.011f, 0.38f), 90f, 0.5f,
                "flat, stiff and long enough to support the whole forearm.", "");
            ItemPart("Model", plank.transform, PlankMesh(), new[] { ItemLit("PlankWood", "#E0AE6E"), ItemLit("PlankGrain", "#AE7740"), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f) });
            var pbox = plank.gameObject.AddComponent<BoxCollider>();
            pbox.size = new Vector3(0.085f, 0.022f, 0.5f);

            var towel = NewItem(parent, "Item_Towel", "Towel", ItemRole.Padding, new Vector3(-0.58f, T + 0.026f, 0.10f), 0f, 0.24f,
                "thick and soft, so it cushions the arm against the hard plank.", "");
            ItemPart("Model", towel.transform, TowelMesh(), new[] { ItemLit("Towel", "#2EC4B6", 0.05f), ItemLit("TowelStripe", "#FFFFFF", 0.05f), ItemLit("TowelDark", "#1E9E92", 0.05f) });
            var tbox = towel.gameObject.AddComponent<BoxCollider>();
            tbox.size = new Vector3(0.24f, 0.052f, 0.20f);
            CollectLoose(towel);
            AddPaddingWrap(towel, 0.035f, 0, 2, 1);

            var lace = NewItem(parent, "Item_Shoelace", "Shoelace", ItemRole.Strap, new Vector3(-0.78f, T + 0.006f, 0.27f), 0f, 0.55f,
                "long and thin, so it can be tied around the splint.", "");
            ItemPart("Model", lace.transform, ShoelaceMesh(), new[] { ItemLit("Lace", "#E4483B", 0.15f), ItemLit("LaceTip", "#24262B", 0.5f) });
            var lbox = lace.gameObject.AddComponent<BoxCollider>();
            lbox.size = new Vector3(0.56f, 0.012f, 0.06f);
            LaceBand(lace);
            CollectLoose(lace);

            var belt = NewItem(parent, "Item_Belt", "Belt", ItemRole.Strap, new Vector3(-0.95f, T + 0.03f, -0.05f), 0f, 0.45f,
                "strong enough to hold the splint firmly.", "");
            ItemPart("Model", belt.transform, BeltMesh(), new[] { ItemLit("Leather", "#7A4320"), ItemLit("LeatherDark", "#3E2210"), ItemLit("Stitch", "#F2C98A"), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f) });
            var bc = belt.gameObject.AddComponent<BoxCollider>(); bc.size = new Vector3(0.45f, 0.03f, 0.06f); bc.center = new Vector3(0, -0.002f, 0);
            Band(belt, "Belt");
            CollectLoose(belt);

            var ball = NewItem(parent, "Item_Ball", "Ball", ItemRole.Distractor, new Vector3(-1.19f, T + 0.082f, 0.31f), 0f, 0.17f,
                "", "it is round and rolls away, so it cannot keep the arm straight.");
            ItemPart("Model", ball.transform, BeachBallMesh(), new[] { ItemLit("BallRed", "#FF4D4D", 0.45f), ItemLit("BallYellow", "#FFD23F", 0.45f), ItemLit("BallBlue", "#3A86FF", 0.45f), ItemLit("BallWhite", "#F7F7F7", 0.45f) });
            var ballCol = ball.gameObject.AddComponent<BoxCollider>();
            ballCol.size = Vector3.one * 0.164f;

            var cone = NewItem(parent, "Item_IceCream", "Ice cream", ItemRole.Distractor, new Vector3(-1.07f, T + 0.037f, 0.11f), 0f, 0.2f,
                "", "it is soft and melting, and it would only make a sticky mess.");
            var coneModel = ItemPart("Model", cone.transform, IceCreamMesh(), new[] { ItemLit("Waffle", "#E0A85E", 0.1f), ItemLit("Scoop", "#FF9EC0", 0.25f), ItemLit("Sprinkle", "#7B61FF", 0.3f), ItemLit("WaffleDark", "#B9803F", 0.1f), ItemLit("Sprinkle2", "#2EC4B6", 0.3f) });
            coneModel.transform.localRotation = Quaternion.Euler(90, 0, 0);
            var ccap = cone.gameObject.AddComponent<CapsuleCollider>();
            ccap.direction = 2; ccap.radius = 0.037f; ccap.height = 0.2f;

            var disc = NewItem(parent, "Item_Frisbee", "Frisbee", ItemRole.Distractor, new Vector3(-0.84f, T + 0.012f, 0.11f), 0f, 0.24f,
                "", "it is a round, thin disc, so it cannot run along the arm or tie around it.");
            ItemPart("Model", disc.transform, FrisbeeMesh(), new[] { ItemLit("Frisbee", "#FF7A1A", 0.55f), ItemLit("FrisbeeStripe", "#FFFFFF", 0.55f) });
            var dbox = disc.gameObject.AddComponent<BoxCollider>();
            dbox.size = new Vector3(0.23f, 0.024f, 0.23f);

            var bottle = NewItem(parent, "Item_WaterBottle", "Water bottle", ItemRole.Distractor, new Vector3(-1.20f, T + 0.10f, 0.12f), 0f, 0.2f,
                "", "it is short and bends, so it cannot support the arm.");
            ItemPart("Model", bottle.transform, BottleMesh(), new[] { ItemLit("ParkBottle", "#43C463", 0.75f), ItemLit("ParkBottleCap", "#1B1F24", 0.4f), ItemLit("ParkBottleLabel", "#FFFFFF", 0.2f) });
            var btl = bottle.gameObject.AddComponent<BoxCollider>(); btl.size = new Vector3(0.072f, 0.242f, 0.072f); btl.center = new Vector3(0, 0.031f, 0);

            return new[] { plank, towel, lace, belt, ball, cone, disc, bottle };
        }

        static Mesh PlankMesh()
        {
            var b = new ItemMesh(3);
            b.Box(0, new Vector3(0.085f, 0.022f, 0.5f), 0.003f);
            var rnd = new System.Random(5);
            for (int i = 0; i < 5; i++)
            {
                float x = -0.032f + i * 0.016f + (float)rnd.NextDouble() * 0.004f;
                float len = 0.25f + (float)rnd.NextDouble() * 0.2f;
                float z = ((float)rnd.NextDouble() - 0.5f) * (0.48f - len);
                b.At(new Vector3(x, 0.0112f, z));
                b.Box(1, new Vector3(0.0025f, 0.0006f, len));
                b.At(new Vector3(x + 0.003f, -0.0112f, -z));
                b.Box(1, new Vector3(0.0025f, 0.0006f, len * 0.8f));
            }
            b.At(new Vector3(0.012f, 0.0112f, 0.08f), Quaternion.identity, new Vector3(0.012f, 0.0012f, 0.02f));
            b.Blob(8, 0.1f, 2f, (n, c) => 1);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(s * 0.022f, 0.011f, 0.225f));
                b.Lathe(2, new[] { new Vector2(0f, 0f), new Vector2(0.0045f, 0f), new Vector2(0.0035f, 0.0012f), new Vector2(0f, 0.0012f) }, 6);
            }
            return b.Build("Item_Plank");
        }

        static Mesh TowelMesh()
        {
            var b = new ItemMesh(3);
            b.Box(0, new Vector3(0.24f, 0.05f, 0.2f), 0.014f);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(s * 0.08f, 0f, 0f));
                b.Box(1, new Vector3(0.018f, 0.0515f, 0.2015f), 0.013f);
                b.At(new Vector3(s * 0.058f, 0f, 0f));
                b.Box(2, new Vector3(0.008f, 0.0512f, 0.2012f), 0.013f);
            }
            b.At(new Vector3(0f, 0.0015f, 0.096f));
            b.Box(2, new Vector3(0.242f, 0.016f, 0.012f), 0.004f);
            b.At(new Vector3(0f, -0.0105f, 0.096f));
            b.Box(2, new Vector3(0.242f, 0.016f, 0.012f), 0.004f);
            for (int f = 0; f < 12; f++)
            {
                b.At(new Vector3(-0.11f + f * 0.02f, -0.022f, -0.104f));
                b.Box(1, new Vector3(0.006f, 0.004f, 0.012f), 0.001f);
            }
            return b.Build("Item_Towel");
        }

        static Vector3[] LacePath(int n, float halfLen)
        {
            var p = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float x = Mathf.Lerp(-halfLen, halfLen, i / (float)(n - 1));
                p[i] = new Vector3(x, 0f, Mathf.Sin(x * 17f) * 0.016f + Mathf.Sin(x * 5f) * 0.006f);
            }
            return p;
        }

        static Mesh ShoelaceMesh()
        {
            var b = new ItemMesh(2);
            var path = LacePath(36, 0.255f);
            var r = new float[path.Length];
            for (int i = 0; i < r.Length; i++) r[i] = 0.0038f;
            b.Tube(0, path, r, 6, 0);
            for (int e = 0; e < 2; e++)
            {
                Vector3 end = path[e == 0 ? 0 : path.Length - 1];
                Vector3 dir = (e == 0 ? path[0] - path[1] : path[path.Length - 1] - path[path.Length - 2]).normalized;
                b.Tube(1, new[] { end, end + dir * 0.016f }, new[] { 0.0036f, 0.0032f }, 6, 1);
            }
            return b.Build("Item_Shoelace");
        }

        static void LaceBand(SplintItem item)
        {
            var band = new GameObject("WrappedBand");
            band.transform.SetParent(item.transform, false);
            const float rx = 0.085f, ry = 0.10f;
            var b = new ItemMesh(2);
            b.Ring(0, rx, ry, 0.008f, 0.007f, 24);
            for (int s = -1; s <= 1; s += 2)
            {
                var loop = new Vector3[9];
                var lr = new float[9];
                for (int i = 0; i < 9; i++)
                {
                    float a = i / 8f * Mathf.PI * 2f;
                    loop[i] = new Vector3(s * (0.022f - Mathf.Cos(a) * 0.022f), ry + 0.012f + Mathf.Sin(a) * 0.006f, Mathf.Sin(a) * 0.012f);
                    lr[i] = 0.0035f;
                }
                b.Tube(0, loop, lr, 5, 0);
                var tail = new[] { new Vector3(0, ry + 0.008f, 0.004f), new Vector3(s * 0.012f, ry + 0.004f, 0.02f), new Vector3(s * 0.02f, ry - 0.012f, 0.032f), new Vector3(s * 0.024f, ry - 0.03f, 0.036f) };
                b.Tube(0, tail, new[] { 0.0035f, 0.0035f, 0.0035f, 0.0035f }, 5, 0);
                b.Tube(1, new[] { tail[3], tail[3] + new Vector3(0, -0.015f, 0.002f) }, new[] { 0.0036f, 0.0032f }, 6, 1);
            }
            b.At(new Vector3(0, ry + 0.01f, 0.003f));
            b.Box(0, new Vector3(0.012f, 0.01f, 0.012f), 0.003f);
            ItemPart("Lace", band.transform, b.Build("Item_LaceBand"), new[] { ItemLit("Lace", "#E4483B", 0.15f), ItemLit("LaceTip", "#24262B", 0.5f) });
            band.AddComponent<ItemWrapAlign>();
            band.SetActive(false);
            item.wrappedVisual = band;

            // bending wrap: a thin lace, three turns side by side, tied in a bow with dark aglets
            var w = AddWrap(item, SplintWrap.Shape.Tube, 0.012f, 0.0076f, 3f, SplintWrap.Fastener.Bow, 0, 0, 1);
            w.tubeRadius = 0.0038f;
        }

        static Mesh BeachBallMesh()
        {
            var b = new ItemMesh(4);
            const float R = 0.085f;
            int rings = 8;
            var prof = new Vector2[rings + 1];
            for (int j = 0; j <= rings; j++)
            {
                float a = -Mathf.PI / 2f + j * Mathf.PI / rings;
                prof[j] = new Vector2(Mathf.Cos(a) * R, Mathf.Sin(a) * R);
            }
            prof[0].x = 0f; prof[rings].x = 0f;
            b.Lathe(0, prof, 12, 0f, (i, j) => (j == 0 || j == rings - 1) ? 3 : (i / 2) % 3);
            b.At(new Vector3(0, R - 0.001f, 0));
            b.Lathe(3, new[] { new Vector2(0f, 0f), new Vector2(0.008f, 0f), new Vector2(0.006f, 0.004f), new Vector2(0f, 0.004f) }, 8);
            return b.Build("Item_BeachBall");
        }

        static Mesh IceCreamMesh()
        {
            var b = new ItemMesh(5);
            int n = 6;
            var prof = new Vector2[n + 2];
            prof[0] = new Vector2(0f, -0.1f);
            for (int j = 1; j <= n; j++)
            {
                float t = j / (float)n;
                prof[j] = new Vector2(Mathf.Lerp(0.004f, 0.031f, t), Mathf.Lerp(-0.094f, 0.03f, t));
            }
            prof[n + 1] = new Vector2(0f, 0.03f);
            b.Lathe(0, prof, 10, 0f, (i, j) => j >= n ? 0 : ((i + j) % 2 == 0 ? 0 : 3));
            b.Lathe(0, new[] { new Vector2(0.029f, 0.024f), new Vector2(0.034f, 0.026f), new Vector2(0.034f, 0.036f), new Vector2(0.029f, 0.038f) }, 10);
            b.At(new Vector3(0f, 0.06f, 0f), Quaternion.identity, new Vector3(0.037f, 0.034f, 0.037f));
            b.Blob(21, 0.07f, 0.8f, (nrm, c) => 1);
            var rnd = new System.Random(3);
            for (int i = 0; i < 14; i++)
            {
                float a = (float)rnd.NextDouble() * Mathf.PI * 2f, h = 0.3f + (float)rnd.NextDouble() * 0.6f;
                Vector3 d = new Vector3(Mathf.Cos(a) * Mathf.Sqrt(1f - h * h), h, Mathf.Sin(a) * Mathf.Sqrt(1f - h * h));
                b.At(new Vector3(0f, 0.06f, 0f) + Vector3.Scale(d, new Vector3(0.037f, 0.034f, 0.037f)), Quaternion.LookRotation(Vector3.Cross(d, Vector3.right).normalized, d));
                b.Box(i % 2 == 0 ? 2 : 4, new Vector3(0.0022f, 0.0022f, 0.008f));
            }
            return b.Build("Item_IceCream");
        }

        static Mesh FrisbeeMesh()
        {
            var b = new ItemMesh(2);
            b.Lathe(0, new[]
            {
                new Vector2(0f, 0.012f), new Vector2(0.05f, 0.0115f), new Vector2(0.07f, 0.0105f), new Vector2(0.09f, 0.009f), new Vector2(0.106f, 0.006f),
                new Vector2(0.114f, 0.0f), new Vector2(0.115f, -0.008f), new Vector2(0.109f, -0.012f), new Vector2(0.102f, -0.006f), new Vector2(0f, -0.005f)
            }, 18, 0f, (i, j) => j == 2 ? 1 : 0);
            b.At(new Vector3(0f, 0.0121f, 0f));
            b.Lathe(1, new[] { new Vector2(0.022f, 0f), new Vector2(0.03f, 0f), new Vector2(0.03f, 0.0004f), new Vector2(0.022f, 0.0004f) }, 18);
            return b.Build("Item_Frisbee");
        }
    }
}
