using UnityEngine;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        static SplintItem[] BuildCarItems(Transform props)
        {
            var parent = new GameObject("Items").transform;
            parent.SetParent(props, false);
            float T = TableTop;

            var mag = NewItem(parent, "Item_Magazine", "Rolled magazine", ItemRole.RigidSupport, new Vector3(-0.80f, T + 0.029f, 0.38f), 90f, 0.34f,
                "rolled up tight, it is stiff and long enough to support the forearm.", "");
            ItemPart("Model", mag.transform, MagazineMesh(), new[] { ItemLit("MagCover", "#E83F6F", 0.45f), ItemLit("MagCoverAlt", "#FFD23F", 0.45f), ItemLit("MagPaper", "#F3F0E8", 0.1f), ItemLit("MagPaperDark", "#BDB8AE", 0.1f), ItemLit("MagBand", "#24262B", 0.3f) });
            var mcap = mag.gameObject.AddComponent<CapsuleCollider>();
            mcap.direction = 2; mcap.radius = 0.029f; mcap.height = 0.34f;

            var shirt = NewItem(parent, "Item_TShirt", "T-shirt", ItemRole.Padding, new Vector3(-0.58f, T + 0.021f, 0.10f), 0f, 0.24f,
                "soft cotton, so it pads the arm against the hard support.", "");
            ItemPart("Model", shirt.transform, TShirtMesh(), new[] { ItemLit("Shirt", "#FFB703", 0.08f), ItemLit("ShirtDark", "#E09600", 0.08f), ItemLit("ShirtPrint", "#1D3557", 0.1f) });
            var sbox = shirt.gameObject.AddComponent<BoxCollider>();
            sbox.size = new Vector3(0.23f, 0.042f, 0.24f);
            CollectLoose(shirt);
            AddPaddingWrap(shirt, 0.02f, 0, 1, 1);

            var tow = NewItem(parent, "Item_TowStrap", "Tow strap", ItemRole.Strap, new Vector3(-0.78f, T + 0.008f, 0.27f), 0f, 0.55f,
                "strong and flat, so it holds the splint firmly without cutting in.", "");
            ItemPart("Model", tow.transform, TowStrapMesh(), new[] { ItemLit("TowStrap", "#FF7B00", 0.2f), ItemLit("TowStitch", "#B84F00", 0.2f), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f) });
            var tbox = tow.gameObject.AddComponent<BoxCollider>();
            tbox.size = new Vector3(0.56f, 0.016f, 0.06f);
            TowBand(tow);
            CollectLoose(tow);

            var belt = NewItem(parent, "Item_Belt", "Belt", ItemRole.Strap, new Vector3(-0.95f, T + 0.03f, -0.05f), 0f, 0.45f,
                "strong enough to hold the splint firmly.", "");
            ItemPart("Model", belt.transform, BeltMesh(), new[] { ItemLit("Leather", "#7A4320"), ItemLit("LeatherDark", "#3E2210"), ItemLit("Stitch", "#F2C98A"), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f) });
            var bc = belt.gameObject.AddComponent<BoxCollider>(); bc.size = new Vector3(0.45f, 0.03f, 0.06f); bc.center = new Vector3(0, -0.002f, 0);
            Band(belt, "Belt");
            CollectLoose(belt);

            var jack = NewItem(parent, "Item_Jack", "Car jack", ItemRole.Distractor, new Vector3(-1.18f, T + 0.046f, 0.31f), 90f, 0.22f,
                "", "it is heavy metal with sharp edges, and it could hurt the arm.");
            ItemPart("Model", jack.transform, JackMesh(), new[] { ItemLit("JackBody", "#3A3D42", 0.35f), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f), ItemLit("JackRed", "#D7263D", 0.4f) });
            var jbox = jack.gameObject.AddComponent<BoxCollider>();
            jbox.size = new Vector3(0.22f, 0.09f, 0.09f);
            jack.GetComponent<Rigidbody>().mass = 1.5f;

            var phone = NewItem(parent, "Item_Phone", "Phone", ItemRole.Distractor, new Vector3(-0.86f, T + 0.01f, 0.12f), 15f, 0.14f,
                "", "it is too small, and you need it to call for help.");
            ItemPart("Model", phone.transform, PhoneMesh(), new[] { ItemLit("CarPhoneCase", "#2B2D42", 0.3f), ItemLit("PhoneScreen", "#141A2E", 0.9f), ItemGlow("PhoneGlint", "#5D6BA8", 0.3f, 0.9f) });
            var pbox = phone.gameObject.AddComponent<BoxCollider>(); pbox.size = new Vector3(0.072f, 0.014f, 0.142f);

            var keys = NewItem(parent, "Item_CarKeys", "Car keys", ItemRole.Distractor, new Vector3(-1.02f, T + 0.009f, 0.10f), -10f, 0.1f,
                "", "they are tiny and hard, so they cannot support or hold anything.");
            ItemPart("Model", keys.transform, CarKeysMesh(), new[] { ItemLit("KeyFob", "#1F2125", 0.4f), ItemLit("KeyButton", "#D7263D", 0.4f), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f), ItemLit("KeyHead", "#3A86FF", 0.4f) });
            var kbox = keys.gameObject.AddComponent<BoxCollider>();
            kbox.size = new Vector3(0.06f, 0.016f, 0.12f); kbox.center = new Vector3(0f, 0f, 0.01f);

            var cup = NewItem(parent, "Item_CoffeeCup", "Coffee cup", ItemRole.Distractor, new Vector3(-1.20f, T + 0.057f, 0.10f), 0f, 0.12f,
                "", "it is a small cup of hot coffee, not something to build a splint with.");
            ItemPart("Model", cup.transform, CoffeeCupMesh(), new[] { ItemLit("CupPaper", "#F7F3EA", 0.15f), ItemLit("CupSleeve", "#A46A3B", 0.1f), ItemLit("CupLid", "#3B2F2F", 0.35f) });
            var cbox = cup.gameObject.AddComponent<BoxCollider>();
            cbox.size = new Vector3(0.084f, 0.12f, 0.084f); cbox.center = new Vector3(0f, 0.004f, 0f);

            return new[] { mag, shirt, tow, belt, jack, phone, keys, cup };
        }

        static Mesh MagazineMesh()
        {
            var b = new ItemMesh(5);
            const float R = 0.029f, L = 0.34f;
            var c = new Vector3[7];
            var r = new float[7];
            for (int i = 0; i < 7; i++) { c[i] = new Vector3(0f, 0f, -L / 2f + i * L / 6f); r[i] = R * (i == 0 || i == 6 ? 0.97f : 1f); }
            b.Tube(0, c, r, 12, -1, (i, j) => (j >= 4 && j <= 7) ? (i % 3 == 1 ? 2 : 1) : 0, 0.02f);
            for (int e = 0; e < 2; e++)
            {
                float z = e == 0 ? -L / 2f : L / 2f;
                b.At(new Vector3(0f, 0f, z), Quaternion.Euler(e == 0 ? -90f : 90f, 0f, 0f));
                float[] edges = { 0.97f, 0.82f, 0.66f, 0.5f, 0.34f, 0f };
                var prof = new Vector2[edges.Length];
                for (int k = 0; k < edges.Length; k++) prof[k] = new Vector2(edges[k] * R, 0f);
                b.Lathe(2, prof, 12, 0f, (i, j) => j % 2 == 0 ? 2 : 3);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(0f, 0f, s * 0.09f));
                b.Ring(4, R + 0.0015f, R + 0.0015f, 0.006f, 0.003f, 12);
            }
            b.At(new Vector3(0f, R * 0.98f, -0.035f));
            b.Box(1, new Vector3(0.024f, 0.0015f, 0.07f));
            return b.Build("Item_Magazine");
        }

        static Mesh TShirtMesh()
        {
            var b = new ItemMesh(3);
            b.Box(0, new Vector3(0.2f, 0.036f, 0.23f), 0.01f);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(s * 0.095f, 0.006f, 0.065f), Quaternion.Euler(0, s * 18f, 0));
                b.Box(1, new Vector3(0.04f, 0.03f, 0.08f), 0.008f);
                b.At(new Vector3(s * 0.098f, -0.002f, -0.06f));
                b.Box(1, new Vector3(0.008f, 0.03f, 0.1f), 0.003f);
            }
            var collar = new Vector3[9];
            var cr = new float[9];
            for (int i = 0; i < 9; i++)
            {
                float a = Mathf.PI * (i / 8f);
                collar[i] = new Vector3(Mathf.Cos(a) * 0.04f, 0.0185f, 0.105f - Mathf.Sin(a) * 0.025f);
                cr[i] = 0.005f;
            }
            b.Tube(1, collar, cr, 6, 1);
            b.At(new Vector3(0f, 0.0182f, -0.02f));
            b.Lathe(2, new[] { new Vector2(0f, 0f), new Vector2(0.042f, 0f), new Vector2(0.042f, 0.0006f), new Vector2(0f, 0.0006f) }, 16);
            b.At(new Vector3(0f, 0.0189f, -0.02f));
            b.Lathe(0, new[] { new Vector2(0f, 0f), new Vector2(0.026f, 0f), new Vector2(0.026f, 0.0004f), new Vector2(0f, 0.0004f) }, 5, Mathf.PI / 2f);
            b.At(new Vector3(0f, 0.0001f, -0.115f));
            b.Box(1, new Vector3(0.2f, 0.034f, 0.006f), 0.003f);
            return b.Build("Item_TShirt");
        }

        static Mesh TowStrapMesh()
        {
            var b = new ItemMesh(3);
            int n = 14;
            var path = new Vector3[n];
            var w = new float[n];
            var ws = new float[n];
            for (int i = 0; i < n; i++)
            {
                float x = Mathf.Lerp(-0.22f, 0.24f, i / (float)(n - 1));
                path[i] = new Vector3(x, -0.004f, Mathf.Sin(x * 8f) * 0.01f);
                w[i] = 0.048f; ws[i] = 0.003f;
            }
            b.Strip(0, path, w, 0.004f, Vector3.forward);
            for (int s = -1; s <= 1; s += 2)
            {
                var sp = new Vector3[n];
                for (int i = 0; i < n; i++) sp[i] = path[i] + new Vector3(0f, 0.0022f, s * 0.017f);
                b.Strip(1, sp, ws, 0.0006f, Vector3.forward);
            }
            var loop = new[] { new Vector3(0.24f, -0.004f, 0.01f), new Vector3(0.262f, -0.001f, 0.018f), new Vector3(0.272f, 0.002f, 0f), new Vector3(0.262f, -0.001f, -0.018f), new Vector3(0.24f, -0.004f, -0.01f) };
            b.At(Vector3.zero);
            b.Strip(0, loop, new[] { 0.016f, 0.016f, 0.016f, 0.016f, 0.016f }, 0.004f, Vector3.up);
            float hx = -0.22f, hz = Mathf.Sin(hx * 8f) * 0.01f;
            b.At(new Vector3(hx - 0.012f, -0.003f, hz));
            b.Box(2, new Vector3(0.024f, 0.006f, 0.05f), 0.002f);
            var hook = new[] { new Vector3(hx - 0.024f, -0.002f, hz), new Vector3(hx - 0.05f, -0.002f, hz), new Vector3(hx - 0.062f, -0.002f, hz + 0.012f), new Vector3(hx - 0.058f, -0.002f, hz + 0.026f), new Vector3(hx - 0.044f, -0.002f, hz + 0.028f) };
            b.At(Vector3.zero);
            b.Tube(2, hook, new[] { 0.005f, 0.005f, 0.005f, 0.0045f, 0.004f }, 6, 2);
            return b.Build("Item_TowStrap");
        }

        static void TowBand(SplintItem item)
        {
            var band = new GameObject("WrappedBand");
            band.transform.SetParent(item.transform, false);
            const float rx = 0.085f, ry = 0.10f;
            var b = new ItemMesh(3);
            b.Ring(0, rx, ry, 0.048f, 0.006f, 24);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(0f, 0f, s * 0.017f));
                b.Ring(1, rx, ry, 0.003f, 0.0072f, 24);
            }
            b.At(new Vector3(0f, ry + 0.01f, 0f));
            b.Box(2, new Vector3(0.05f, 0.014f, 0.054f), 0.003f);
            b.At(new Vector3(0f, ry + 0.019f, 0f), Quaternion.Euler(0, 0, 8));
            b.Box(2, new Vector3(0.04f, 0.004f, 0.02f), 0.0015f);
            ItemPart("Strap", band.transform, b.Build("Item_TowBand"), new[] { ItemLit("TowStrap", "#FF7B00", 0.2f), ItemLit("TowStitch", "#B84F00", 0.2f), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f) });
            band.AddComponent<ItemWrapAlign>();
            band.SetActive(false);
            item.wrappedVisual = band;

            // bending wrap (the rigid band above is only the fallback when the arm has no ForearmFrame)
            AddWrap(item, SplintWrap.Shape.Band, 0.048f, 0.006f, 1.25f, SplintWrap.Fastener.CamBuckle, 0, 1, 2);
        }

        static Mesh JackMesh()
        {
            var b = new ItemMesh(3);
            b.At(new Vector3(0f, -0.038f, 0f));
            b.Box(0, new Vector3(0.2f, 0.014f, 0.085f), 0.003f);
            b.At(new Vector3(0f, 0.037f, 0f));
            b.Box(0, new Vector3(0.07f, 0.016f, 0.06f), 0.003f);
            b.At(new Vector3(0f, 0.046f, 0f));
            b.Box(2, new Vector3(0.05f, 0.004f, 0.04f), 0.001f);
            Vector3 lowL = new Vector3(-0.085f, -0.03f, 0f), lowR = new Vector3(0.085f, -0.03f, 0f);
            Vector3 midL = new Vector3(-0.09f, 0f, 0f), midR = new Vector3(0.09f, 0f, 0f);
            Vector3 topL = new Vector3(-0.025f, 0.03f, 0f), topR = new Vector3(0.025f, 0.03f, 0f);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 off = new Vector3(0f, 0f, s * 0.026f);
                b.At(Vector3.zero);
                b.Tube(0, new[] { lowL * 0.3f + off, midL + off }, new[] { 0.007f, 0.007f }, 4, 0);
                b.Tube(0, new[] { lowR * 0.3f + off, midR + off }, new[] { 0.007f, 0.007f }, 4, 0);
                b.Tube(0, new[] { midL + off, topL + off }, new[] { 0.007f, 0.007f }, 4, 0);
                b.Tube(0, new[] { midR + off, topR + off }, new[] { 0.007f, 0.007f }, 4, 0);
            }
            b.At(Vector3.zero);
            b.Tube(1, new[] { new Vector3(-0.11f, 0f, 0f), new Vector3(0.1f, 0f, 0f) }, new[] { 0.0055f, 0.0055f }, 8, 1);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(s * 0.09f, 0f, 0f), Quaternion.Euler(0, 90, 0));
                b.Ring(1, 0.01f, 0.01f, 0.06f, 0.006f, 8);
            }
            b.At(new Vector3(-0.116f, 0f, 0f), Quaternion.Euler(0, 90, 0));
            b.Ring(2, 0.007f, 0.007f, 0.004f, 0.004f, 8);
            return b.Build("Item_Jack");
        }

        static Mesh CarKeysMesh()
        {
            var b = new ItemMesh(4);
            b.At(new Vector3(0f, 0f, -0.02f));
            b.Box(0, new Vector3(0.034f, 0.014f, 0.058f), 0.006f);
            for (int i = 0; i < 3; i++)
            {
                b.At(new Vector3(0f, 0.0072f, -0.036f + i * 0.015f));
                b.Lathe(i == 0 ? 1 : 2, new[] { new Vector2(0f, 0f), new Vector2(0.005f, 0f), new Vector2(0.0045f, 0.0012f), new Vector2(0f, 0.0012f) }, 8);
            }
            b.At(new Vector3(0f, 0f, 0.022f), Quaternion.Euler(90, 0, 0));
            b.Ring(2, 0.014f, 0.014f, 0.003f, 0.0025f, 14);
            b.At(new Vector3(0.006f, 0f, 0.046f), Quaternion.Euler(0, 15, 0));
            b.Box(3, new Vector3(0.018f, 0.006f, 0.022f), 0.003f);
            b.At(new Vector3(0.006f, 0f, 0.046f) + Quaternion.Euler(0, 15, 0) * new Vector3(0f, 0f, 0.03f), Quaternion.Euler(0, 15, 0));
            b.Box(2, new Vector3(0.008f, 0.0025f, 0.04f), 0.0008f);
            b.At(new Vector3(-0.01f, -0.002f, 0.04f), Quaternion.Euler(0, -25, 0));
            b.Box(2, new Vector3(0.012f, 0.004f, 0.012f), 0.002f);
            b.At(new Vector3(-0.01f, -0.002f, 0.04f) + Quaternion.Euler(0, -25, 0) * new Vector3(0f, 0f, 0.022f), Quaternion.Euler(0, -25, 0));
            b.Box(2, new Vector3(0.007f, 0.0022f, 0.032f), 0.0008f);
            return b.Build("Item_CarKeys");
        }

        static Mesh CoffeeCupMesh()
        {
            var b = new ItemMesh(3);
            b.Lathe(0, new[] { new Vector2(0f, -0.055f), new Vector2(0.029f, -0.055f), new Vector2(0.03f, -0.052f), new Vector2(0.039f, 0.05f), new Vector2(0f, 0.05f) }, 14);
            b.Lathe(1, new[] { new Vector2(0.0336f, -0.022f), new Vector2(0.0346f, -0.022f), new Vector2(0.0372f, 0.02f), new Vector2(0.0362f, 0.02f) }, 14);
            b.Lathe(2, new[] { new Vector2(0f, 0.048f), new Vector2(0.041f, 0.048f), new Vector2(0.042f, 0.054f), new Vector2(0.037f, 0.058f), new Vector2(0.034f, 0.064f), new Vector2(0f, 0.064f) }, 14);
            b.At(new Vector3(0.02f, 0.064f, 0f));
            b.Box(2, new Vector3(0.012f, 0.004f, 0.006f), 0.001f);
            return b.Build("Item_CoffeeCup");
        }
    }
}
