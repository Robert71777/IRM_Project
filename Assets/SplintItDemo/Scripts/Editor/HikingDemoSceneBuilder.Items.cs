using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        static SplintItem NewItem(Transform parent, string name, string display, ItemRole role, Vector3 pos, float yaw, float length, string good, string bad)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.3f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;   // thin straps / pads must not tunnel
            var grab = root.AddComponent<XRGrabInteractable>();
            grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            grab.useDynamicAttach = true;            // grab where the hand is, no jump to a fixed attach point
            grab.matchAttachPosition = true;
            grab.matchAttachRotation = true;
            grab.snapToColliderVolume = false;
            grab.attachEaseInTime = 0.1f;
            grab.smoothPosition = false;
            grab.smoothRotation = false;
            grab.throwOnDetach = false;
            if (role == ItemRole.RigidSupport && length >= 0.3f)
                grab.selectMode = InteractableSelectMode.Multiple;   // long supports can be carried with two hands
            var item = root.AddComponent<SplintItem>();
            item.displayName = display; item.role = role; item.length = length; item.lengthAxis = Vector3.forward;
            item.whyGood = good; item.whyNotSuitable = bad;

            var poke = root.AddComponent<Pokeable>();
            poke.body = rb;
            poke.pushStrength = 1.4f;

            var marker = new GameObject("HintMarker");
            marker.transform.SetParent(root.transform, false);
            marker.transform.localPosition = new Vector3(0, 0.30f, 0);
            ItemPart("Arrow", marker.transform, HintArrowMesh(), new[] { U("Hint", "#FFE600"), U("HintEdge", "#FF9F1C") }, false);
            marker.AddComponent<ItemHintBob>();
            marker.SetActive(false);
            item.hintMarker = marker;
            return item;
        }

        static Mesh HintArrowMesh()
        {
            Mesh cached;
            if (meshes.TryGetValue("Item_HintArrow", out cached)) return cached;
            var b = new ItemMesh(2);
            b.Lathe(0, new[] { new Vector2(0f, 0f), new Vector2(0.05f, 0.07f), new Vector2(0.018f, 0.07f), new Vector2(0.018f, 0.13f), new Vector2(0f, 0.13f) }, 6, 0f,
                (i, j) => j == 0 ? (i % 2 == 0 ? 0 : 1) : 0);
            return b.Build("Item_HintArrow");
        }

        /// <summary>Adds the bending wrap (SplintWrap) plus its disabled "WrappedCollider" child, and registers every
        /// collider of the item with the grab interactable so the wrapped collider can be swapped in at runtime.
        /// Material indices refer to the item's Model material list.</summary>
        static SplintWrap AddWrap(SplintItem item, SplintWrap.Shape shape, float width, float thickness, float turns,
            SplintWrap.Fastener fastener, int primary, int secondary, int detail)
        {
            var w = item.gameObject.AddComponent<SplintWrap>();
            w.shape = shape;
            w.width = width;
            w.thickness = thickness;
            w.turns = turns;
            w.fastener = fastener;
            w.primaryMaterial = primary;
            w.secondaryMaterial = secondary;
            w.detailMaterial = detail;

            var colGo = new GameObject("WrappedCollider");
            colGo.transform.SetParent(item.transform, false);
            var box = colGo.AddComponent<BoxCollider>();
            box.size = new Vector3(0.14f, 0.16f, Mathf.Max(0.04f, width + 0.02f));   // resized at runtime to the wrap
            box.enabled = false;
            w.wrappedCollider = box;

            RegisterGrabColliders(item);
            return w;
        }

        /// <summary>Padding drape: thickness in metres; outer / inner (lining) / edge material indices.</summary>
        static SplintWrap AddPaddingWrap(SplintItem item, float thickness, int outer, int inner, int edge)
        {
            var w = AddWrap(item, SplintWrap.Shape.Sheet, 0f, thickness, 0f, SplintWrap.Fastener.None, outer, inner, edge);
            w.sheetHalfAngle = 100f;   // + sheetAsymmetry on one side: drapes ~200 deg, never a closed tube
            w.sheetLength = 0.24f;
            return w;
        }

        static void RegisterGrabColliders(SplintItem item)
        {
            var grab = item.GetComponent<XRGrabInteractable>();
            if (grab == null) return;
            grab.colliders.Clear();
            foreach (var c in item.GetComponentsInChildren<Collider>(true))
                if (c != null && !c.isTrigger) grab.colliders.Add(c);
        }

        static GameObject Band(SplintItem item, string kind)
        {
            var band = new GameObject("WrappedBand");
            band.transform.SetParent(item.transform, false);
            const float rx = 0.085f, ry = 0.10f;
            if (kind == "Belt")
            {
                var b = new ItemMesh(3);
                b.Ring(0, rx, ry, 0.036f, 0.008f, 22);
                b.Ring(2, rx, ry, 0.004f, 0.0095f, 22);
                b.At(new Vector3(0, ry + 0.007f, 0));
                b.Box(1, new Vector3(0.048f, 0.006f, 0.05f), 0.002f);
                b.At(new Vector3(0, ry + 0.011f, 0));
                b.Box(0, new Vector3(0.03f, 0.004f, 0.026f), 0.001f);
                b.At(new Vector3(0.006f, ry + 0.0135f, 0), Quaternion.Euler(0, 90, 0));
                b.Box(1, new Vector3(0.004f, 0.003f, 0.03f));
                ItemPart("Strap", band.transform, b.Build("Item_BeltBand"), new[] { ItemLit("Leather", "#7A4320"), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f), ItemLit("Stitch", "#F2C98A") });
            }
            else
            {
                var b = new ItemMesh(3);
                b.Ring(0, rx, ry, 0.05f, 0.012f, 24, i => (i / 2) % 3 == 1 ? 1 : (i / 2) % 3 == 2 && i % 2 == 0 ? 2 : 0);
                b.At(new Vector3(0, ry + 0.012f, 0), Quaternion.Euler(10, 0, 0));
                b.Box(0, new Vector3(0.05f, 0.028f, 0.045f), 0.01f);
                for (int s = -1; s <= 1; s += 2)
                {
                    var tail = new[] { new Vector3(s * 0.012f, ry + 0.012f, 0.018f), new Vector3(s * 0.045f, ry + 0.004f, 0.035f), new Vector3(s * 0.078f, ry - 0.03f, 0.045f), new Vector3(s * 0.1f, ry - 0.075f, 0.05f) };
                    b.At(Vector3.zero);
                    b.Strip(0, tail, new[] { 0.04f, 0.042f, 0.042f, 0.04f }, 0.008f, Vector3.forward, i => i == 1 ? 1 : 0);
                }
                b.At(Vector3.zero);
                for (int s = -1; s <= 1; s += 2)
                    for (int f = -2; f <= 2; f++)
                    {
                        b.At(new Vector3(s * 0.1f, ry - 0.087f, 0.05f + f * 0.0075f));
                        b.Box(2, new Vector3(0.004f, 0.022f, 0.004f));
                    }
                ItemPart("Scarf", band.transform, b.Build("Item_ScarfBand"), new[] { ItemLit("ScarfPurple", "#B23BDA"), ItemLit("ScarfCream", "#FFF4E0"), ItemLit("ScarfPink", "#FF6FAE") });
            }
            band.AddComponent<ItemWrapAlign>();
            band.SetActive(false);
            item.wrappedVisual = band;

            // bending wrap (the rigid band above is only the fallback when the arm has no ForearmFrame)
            if (kind == "Belt")
                AddWrap(item, SplintWrap.Shape.Band, 0.036f, 0.008f, 1.08f, SplintWrap.Fastener.Buckle, 0, 1, 3);
            else
            {
                var w = AddWrap(item, SplintWrap.Shape.Band, 0.05f, 0.010f, 1.75f, SplintWrap.Fastener.Knot, 0, 0, 0);
                w.stripeMaterial = 2;
                w.stripeEvery = 6;
            }
            return band;
        }

        static void CollectLoose(SplintItem item)
        {
            var list = new List<Renderer>();
            foreach (var r in item.GetComponentsInChildren<Renderer>(true))
            {
                var t = r.transform;
                if (item.hintMarker != null && t.IsChildOf(item.hintMarker.transform)) continue;
                if (item.wrappedVisual != null && t.IsChildOf(item.wrappedVisual.transform)) continue;
                list.Add(r);
            }
            item.looseRenderers = list.ToArray();
        }

        static SplintItem[] BuildItems(Transform props)
        {
            var parent = new GameObject("Items").transform;
            parent.SetParent(props, false);
            float T = TableTop;

            var branch = NewItem(parent, "Item_Branch", "Branch", ItemRole.RigidSupport, new Vector3(-0.80f, T + 0.03f, 0.38f), 90f, 0.5f,
                "stiff and long enough to support the forearm.", "");
            ItemPart("Model", branch.transform, BranchMesh(), new[] { ItemLit("Bark", "#8B5530"), ItemLit("BarkDark", "#5E3519"), ItemGlow("CutWood", "#F6D7A0", 0.18f, 0.15f), ItemLit("Leaf", "#5FD35A") });
            var bcap = branch.gameObject.AddComponent<CapsuleCollider>();
            bcap.direction = 2; bcap.radius = 0.026f; bcap.height = 0.5f;

            var jacket = NewItem(parent, "Item_Jacket", "Jacket", ItemRole.Padding, new Vector3(-0.58f, T + 0.03f, 0.10f), 0f, 0.26f,
                "soft, so it can pad the arm against the hard support.", "");
            var jModel = ItemPart("Model", jacket.transform, JacketMesh(), new[] { ItemLit("Jacket", "#FF5A36", 0.1f), ItemLit("JacketDark", "#C23A1E", 0.1f), ItemLit("JacketLining", "#FFE2B8", 0.1f), ItemGlow("Zip", "#FFD23F", 0.25f, 0.6f), ItemLit("JacketSleeve", "#FF7E57", 0.1f) });
            jModel.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var jbox = jacket.gameObject.AddComponent<BoxCollider>();
            jbox.size = new Vector3(0.26f, 0.06f, 0.24f); jbox.center = new Vector3(0, 0.005f, 0);
            CollectLoose(jacket);
            AddPaddingWrap(jacket, 0.03f, 0, 2, 1);

            var belt = NewItem(parent, "Item_Belt", "Belt", ItemRole.Strap, new Vector3(-0.95f, T + 0.03f, -0.05f), 0f, 0.45f,
                "strong enough to hold the splint firmly.", "");
            ItemPart("Model", belt.transform, BeltMesh(), new[] { ItemLit("Leather", "#7A4320"), ItemLit("LeatherDark", "#3E2210"), ItemLit("Stitch", "#F2C98A"), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f) });
            var bc = belt.gameObject.AddComponent<BoxCollider>(); bc.size = new Vector3(0.45f, 0.03f, 0.06f); bc.center = new Vector3(0, -0.002f, 0);
            Band(belt, "Belt");
            CollectLoose(belt);

            var scarf = NewItem(parent, "Item_Scarf", "Scarf", ItemRole.Strap, new Vector3(-0.78f, T + 0.03f, 0.27f), 0f, 0.55f,
                "long and flexible, so it can tie the splint in place.", "");
            ItemPart("Model", scarf.transform, ScarfMesh(), new[] { ItemLit("ScarfPurple", "#B23BDA"), ItemLit("ScarfCream", "#FFF4E0"), ItemLit("ScarfPink", "#FF6FAE") });
            var sc = scarf.gameObject.AddComponent<BoxCollider>(); sc.size = new Vector3(0.55f, 0.04f, 0.10f);
            Band(scarf, "Scarf");
            CollectLoose(scarf);

            var bottle = NewItem(parent, "Item_Bottle", "Bottle", ItemRole.Distractor, new Vector3(-1.18f, T + 0.10f, 0.12f), 0f, 0.2f,
                "", "it is short and bends, so it cannot support the arm.");
            ItemPart("Model", bottle.transform, BottleMesh(), new[] { ItemLit("Bottle", "#2FB8F0", 0.75f), ItemLit("BottleCap", "#F5F7FA", 0.4f), ItemLit("BottleLabel", "#FF8A3D", 0.2f) });
            var btl = bottle.gameObject.AddComponent<BoxCollider>(); btl.size = new Vector3(0.072f, 0.242f, 0.072f); btl.center = new Vector3(0, 0.031f, 0);

            var rock = NewItem(parent, "Item_Rock", "Rock", ItemRole.Distractor, new Vector3(-1.02f, T + 0.06f, 0.12f), 0f, 0.12f,
                "", "it is heavy and hard, and it cannot hold or protect the arm.");
            ItemPart("Model", rock.transform, RockMesh(), new[] { ItemLit("Rock", "#8E8AA0", 0.15f), ItemLit("RockDark", "#6C687E", 0.1f), ItemLit("RockMoss", "#6FAE4C", 0.05f) });
            var rcap = rock.gameObject.AddComponent<CapsuleCollider>();
            rcap.direction = 0; rcap.radius = 0.047f; rcap.height = 0.13f; rcap.center = new Vector3(0, 0.003f, 0);

            var phone = NewItem(parent, "Item_Phone", "Phone", ItemRole.Distractor, new Vector3(-0.86f, T + 0.01f, 0.12f), 15f, 0.14f,
                "", "it is too small, and it is not meant for this.");
            ItemPart("Model", phone.transform, PhoneMesh(), new[] { ItemLit("PhoneCase", "#FF4F8B", 0.3f), ItemLit("PhoneScreen", "#141A2E", 0.9f), ItemGlow("PhoneGlint", "#5D6BA8", 0.3f, 0.9f) });
            var pbox = phone.gameObject.AddComponent<BoxCollider>(); pbox.size = new Vector3(0.072f, 0.014f, 0.142f);

            var pack = NewItem(parent, "Item_Backpack", "Backpack", ItemRole.Distractor, new Vector3(-1.20f, T + 0.15f, 0.30f), 0f, 0.3f,
                "", "it is bulky and cannot be shaped around the arm.");
            ItemPart("Model", pack.transform, BackpackMesh(), new[] { ItemLit("Backpack", "#23A393", 0.15f), ItemLit("BackpackDark", "#16705F", 0.15f), ItemLit("BackpackPocket", "#F2B134", 0.15f), ItemLit("BackpackStrap", "#2A2E35", 0.2f) });
            var kbox = pack.gameObject.AddComponent<BoxCollider>(); kbox.size = new Vector3(0.21f, 0.30f, 0.18f); kbox.center = new Vector3(0, 0.01f, 0);

            return new[] { branch, jacket, belt, scarf, bottle, rock, phone, pack };
        }

        static Mesh BranchMesh()
        {
            var b = new ItemMesh(4);
            var c = new Vector3[7];
            var r = new float[7];
            float[] ox = { 0f, 0.004f, -0.003f, 0.005f, -0.002f, 0.003f, 0f };
            float[] oy = { 0f, 0.002f, 0f, -0.002f, 0.001f, 0f, 0.002f };
            for (int i = 0; i < 7; i++)
            {
                c[i] = new Vector3(ox[i], oy[i], -0.25f + i * 0.5f / 6f);
                r[i] = Mathf.Lerp(0.025f, 0.019f, i / 6f) * (i == 2 || i == 5 ? 1.08f : 1f);
            }
            var rnd = new System.Random(11);
            var dark = new bool[6, 7];
            for (int i = 0; i < 6; i++) for (int j = 0; j < 7; j++) dark[i, j] = rnd.NextDouble() < 0.28;
            b.Tube(0, c, r, 7, 2, (i, j) => dark[i, j] ? 1 : 0, 0.15f);

            b.Tube(0, new[] { new Vector3(0.01f, 0.012f, 0.06f), new Vector3(0.03f, 0.04f, 0.075f), new Vector3(0.045f, 0.062f, 0.085f) }, new[] { 0.009f, 0.0065f, 0.004f }, 5, 2);
            b.Tube(0, new[] { new Vector3(-0.008f, 0.012f, -0.12f), new Vector3(-0.026f, 0.034f, -0.112f), new Vector3(-0.036f, 0.048f, -0.108f) }, new[] { 0.008f, 0.0055f, 0.0035f }, 5, 2);

            Vector3 stem = new Vector3(0.045f, 0.062f, 0.085f);
            LeafPair(b, stem, new Vector3(0.03f, 0.01f, 0.025f), new Vector3(-0.012f, 0.006f, 0.032f));

            b.At(new Vector3(0.0f, 0.021f, -0.02f), Quaternion.Euler(0, 20, 0), new Vector3(0.011f, 0.006f, 0.014f));
            b.Blob(5, 0.15f, 2f, (nrm, cen) => 1);
            b.At(new Vector3(-0.018f, 0.008f, 0.17f), Quaternion.Euler(0, 0, 60), new Vector3(0.009f, 0.005f, 0.012f));
            b.Blob(6, 0.15f, 2f, (nrm, cen) => 1);
            return b.Build("Item_Branch");
        }

        static void LeafPair(ItemMesh b, Vector3 stem, Vector3 dirA, Vector3 dirB)
        {
            b.At(Vector3.zero);
            foreach (var d in new[] { dirA, dirB })
            {
                Vector3 tip = stem + d;
                Vector3 side = Vector3.Cross(d.normalized, Vector3.up).normalized * d.magnitude * 0.32f;
                Vector3 mid = stem + d * 0.45f + Vector3.up * 0.004f;
                b.TwoSided(3, stem, mid + side, tip, Vector3.up);
                b.TwoSided(3, stem, tip, mid - side, Vector3.up);
            }
        }

        static Mesh JacketMesh()
        {
            var b = new ItemMesh(5);
            b.At(new Vector3(0, -0.005f, 0));
            b.Box(0, new Vector3(0.26f, 0.04f, 0.24f), 0.012f);
            b.At(new Vector3(0, -0.005f, 0.111f));
            b.Box(1, new Vector3(0.262f, 0.042f, 0.02f), 0.008f);
            b.At(new Vector3(0, 0.0158f, 0.01f));
            b.Box(1, new Vector3(0.016f, 0.0015f, 0.19f));
            b.At(new Vector3(0, 0.0168f, 0.01f));
            b.Box(3, new Vector3(0.006f, 0.0015f, 0.19f));
            b.At(new Vector3(0, 0.0185f, -0.072f));
            b.Box(3, new Vector3(0.012f, 0.004f, 0.022f), 0.0015f);
            b.At(new Vector3(0, 0.024f, -0.112f));
            b.Box(2, new Vector3(0.17f, 0.022f, 0.016f), 0.006f);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(s * 0.042f, 0.026f, -0.094f), Quaternion.Euler(0, s * 28f, 0));
                b.Box(1, new Vector3(0.085f, 0.012f, 0.032f), 0.005f);
                Quaternion yaw = Quaternion.Euler(0, -s * 35f, 0);
                Vector3 c = new Vector3(s * 0.045f, s < 0 ? 0.0215f : 0.0245f, 0.005f);
                b.At(c, yaw);
                b.Box(4, new Vector3(0.056f, 0.012f, 0.2f), 0.006f);
                b.At(c + yaw * new Vector3(0, 0.0005f, 0.088f), yaw);
                b.Box(1, new Vector3(0.058f, 0.014f, 0.026f), 0.005f);
                b.At(c + yaw * new Vector3(0, 0.0005f, -0.03f), yaw);
                b.Box(1, new Vector3(0.0585f, 0.0125f, 0.0025f));
                b.At(new Vector3(s * 0.085f, 0.0156f, -0.035f));
                b.Box(1, new Vector3(0.04f, 0.0015f, 0.004f), 0.0006f);
            }
            return b.Build("Item_Jacket");
        }

        static Vector3[] BeltPath(float zShift, float yShift, out float[] widths, float w)
        {
            int n = 12;
            var p = new Vector3[n];
            widths = new float[n];
            for (int i = 0; i < n; i++)
            {
                float x = Mathf.Lerp(-0.205f, 0.185f, i / (float)(n - 1));
                p[i] = new Vector3(x, -0.014f + yShift, Mathf.Sin(x * 9f) * 0.008f + zShift);
                widths[i] = w;
            }
            return p;
        }

        static Mesh BeltMesh()
        {
            var b = new ItemMesh(4);
            float[] w;
            var path = BeltPath(0f, 0f, out w, 0.035f);
            b.Strip(0, path, w, 0.006f, Vector3.forward);
            var tip = new[] { new Vector3(-0.225f, -0.014f, Mathf.Sin(-0.225f * 9f) * 0.008f), path[0] };
            b.Strip(0, tip, new[] { 0.012f, 0.035f }, 0.006f, Vector3.forward);
            for (int s = -1; s <= 1; s += 2)
            {
                float[] sw;
                var stitch = BeltPath(s * 0.0125f, 0.0033f, out sw, 0.0018f);
                b.Strip(2, stitch, sw, 0.001f, Vector3.forward);
            }
            for (int h = 0; h < 5; h++)
            {
                float x = -0.17f + h * 0.022f;
                b.At(new Vector3(x, -0.0108f, Mathf.Sin(x * 9f) * 0.008f));
                b.Lathe(1, new[] { new Vector2(0f, 0f), new Vector2(0.0042f, 0f), new Vector2(0.0042f, 0.0004f), new Vector2(0f, 0.0004f) }, 6);
            }
            float bx = 0.205f, bz = Mathf.Sin(0.185f * 9f) * 0.008f;
            b.At(new Vector3(bx - 0.035f, -0.013f, bz));
            b.Box(0, new Vector3(0.012f, 0.012f, 0.041f), 0.003f);
            float fx = 0.038f, fz = 0.052f, bar = 0.006f, fh = 0.007f;
            b.At(new Vector3(bx - fx / 2f + bar / 2f, -0.012f, bz)); b.Box(3, new Vector3(bar, fh, fz), 0.0015f);
            b.At(new Vector3(bx + fx / 2f - bar / 2f, -0.012f, bz)); b.Box(3, new Vector3(bar, fh, fz), 0.0015f);
            b.At(new Vector3(bx, -0.012f, bz - fz / 2f + bar / 2f)); b.Box(3, new Vector3(fx, fh, bar), 0.0015f);
            b.At(new Vector3(bx, -0.012f, bz + fz / 2f - bar / 2f)); b.Box(3, new Vector3(fx, fh, bar), 0.0015f);
            b.At(new Vector3(bx - 0.003f, -0.0075f, bz), Quaternion.Euler(0, 0, -4f)); b.Box(3, new Vector3(0.032f, 0.0025f, 0.004f), 0.0008f);
            return b.Build("Item_Belt");
        }

        static Mesh ScarfMesh()
        {
            var b = new ItemMesh(3);
            int n = 21;
            var path = new Vector3[n];
            var w = new float[n];
            for (int i = 0; i < n; i++)
            {
                float x = Mathf.Lerp(-0.25f, 0.25f, i / (float)(n - 1));
                path[i] = new Vector3(x, -0.013f + Mathf.Sin(x * 14f) * 0.0025f + (i % 2 == 0 ? 0.0012f : 0f), Mathf.Sin(x * 6f + 0.5f) * 0.006f);
                w[i] = 0.09f;
            }
            b.Strip(0, path, w, 0.011f, Vector3.forward, i => (i % 5 == 3) ? 1 : (i % 5 == 4 ? 2 : 0));
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 end = path[s < 0 ? 0 : n - 1];
                for (int f = 0; f < 7; f++)
                {
                    float z = end.z - 0.039f + f * 0.013f;
                    float len = 0.022f + ((f * 7 + (s + 1) * 3) % 5) * 0.0015f;
                    b.At(new Vector3(end.x + s * len * 0.5f, end.y - 0.002f, z), Quaternion.Euler(0, s * (f - 3) * 4f, 0));
                    b.Box(f % 2 == 0 ? 1 : 2, new Vector3(len, 0.005f, 0.006f), 0.0012f);
                }
            }
            return b.Build("Item_Scarf");
        }

        static Mesh BottleMesh()
        {
            var b = new ItemMesh(3);
            b.Lathe(0, new[]
            {
                new Vector2(0f, -0.09f), new Vector2(0.03f, -0.09f), new Vector2(0.035f, -0.084f), new Vector2(0.036f, -0.072f),
                new Vector2(0.036f, 0.045f), new Vector2(0.031f, 0.075f), new Vector2(0.019f, 0.098f), new Vector2(0.016f, 0.106f), new Vector2(0.016f, 0.118f), new Vector2(0f, 0.118f)
            }, 12);
            b.Lathe(2, new[] { new Vector2(0.0355f, -0.045f), new Vector2(0.0372f, -0.043f), new Vector2(0.0372f, 0.028f), new Vector2(0.0355f, 0.03f) }, 12);
            b.Lathe(1, new[] { new Vector2(0.036f, -0.016f), new Vector2(0.0377f, -0.015f), new Vector2(0.0377f, -0.003f), new Vector2(0.036f, -0.002f) }, 12);
            b.Lathe(1, new[]
            {
                new Vector2(0f, 0.113f), new Vector2(0.0195f, 0.113f), new Vector2(0.0205f, 0.117f), new Vector2(0.0205f, 0.146f), new Vector2(0.017f, 0.152f), new Vector2(0f, 0.152f)
            }, 10, 0.1f);
            b.At(new Vector3(0, 0.158f, 0), Quaternion.Euler(0, 90, 0));
            b.Ring(1, 0.011f, 0.011f, 0.005f, 0.0045f, 10);
            return b.Build("Item_Bottle");
        }

        static Mesh RockMesh()
        {
            var b = new ItemMesh(3);
            b.At(new Vector3(0, 0.003f, 0), Quaternion.Euler(0, 25, 0), new Vector3(0.066f, 0.05f, 0.058f));
            b.Blob(31, 0.09f, 0.82f, (nrm, cen) =>
            {
                if (nrm.y > 0.5f && cen.x + cen.z * 0.5f > -0.35f) return 2;
                float h = Mathf.Abs(Mathf.Sin(cen.x * 12.9f + cen.y * 78.2f + cen.z * 37.7f));
                return h > 0.72f ? 1 : 0;
            });
            return b.Build("Item_Rock");
        }

        static Mesh PhoneMesh()
        {
            var b = new ItemMesh(3);
            b.Box(0, new Vector3(0.072f, 0.011f, 0.142f), 0.0045f);
            b.At(new Vector3(0, 0.0057f, 0));
            b.Box(1, new Vector3(0.063f, 0.0012f, 0.128f), 0.0005f);
            b.At(new Vector3(0.008f, 0.0065f, 0.02f), Quaternion.Euler(0, 35, 0));
            b.Box(2, new Vector3(0.008f, 0.0004f, 0.07f));
            b.At(new Vector3(-0.014f, 0.0065f, 0.035f), Quaternion.Euler(0, 35, 0));
            b.Box(2, new Vector3(0.003f, 0.0004f, 0.04f));
            b.At(new Vector3(0, 0.0066f, -0.058f));
            b.Box(0, new Vector3(0.016f, 0.0006f, 0.0025f), 0.0003f);
            b.At(new Vector3(0, 0.0066f, 0.058f));
            b.Box(0, new Vector3(0.012f, 0.0006f, 0.002f), 0.0003f);
            b.At(new Vector3(0.0365f, 0, 0.03f));
            b.Box(1, new Vector3(0.003f, 0.004f, 0.02f), 0.001f);
            b.At(new Vector3(-0.0365f, 0, 0.035f));
            b.Box(1, new Vector3(0.003f, 0.004f, 0.012f), 0.001f);
            return b.Build("Item_Phone");
        }

        static Mesh BackpackMesh()
        {
            var b = new ItemMesh(4);
            b.At(new Vector3(0, -0.01f, 0));
            b.Box(0, new Vector3(0.20f, 0.25f, 0.12f), 0.028f);
            b.At(new Vector3(0, -0.127f, 0));
            b.Box(1, new Vector3(0.204f, 0.026f, 0.124f), 0.01f);
            b.At(new Vector3(0, 0.112f, 0.004f));
            b.Box(1, new Vector3(0.206f, 0.05f, 0.13f), 0.022f);
            b.At(new Vector3(0, 0.085f, 0.064f), Quaternion.Euler(-6, 0, 0));
            b.Box(1, new Vector3(0.085f, 0.07f, 0.012f), 0.005f);
            b.At(new Vector3(0, 0.05f, 0.071f));
            b.Box(2, new Vector3(0.03f, 0.016f, 0.008f), 0.003f);
            b.At(new Vector3(0, -0.065f, 0.07f));
            b.Box(2, new Vector3(0.15f, 0.10f, 0.04f), 0.014f);
            b.At(new Vector3(0, -0.017f, 0.082f));
            b.Box(3, new Vector3(0.13f, 0.004f, 0.006f), 0.001f);
            b.At(new Vector3(0.045f, -0.024f, 0.087f));
            b.Box(3, new Vector3(0.008f, 0.014f, 0.003f), 0.001f);
            for (int s = -1; s <= 1; s += 2)
            {
                b.At(new Vector3(s * 0.101f, -0.04f, 0));
                b.Box(2, new Vector3(0.02f, 0.09f, 0.08f), 0.008f);
                var strap = new[] { new Vector3(s * 0.055f, 0.115f, -0.058f), new Vector3(s * 0.057f, 0.08f, -0.08f), new Vector3(s * 0.06f, 0.0f, -0.088f), new Vector3(s * 0.065f, -0.075f, -0.08f), new Vector3(s * 0.07f, -0.11f, -0.062f) };
                b.At(Vector3.zero);
                b.Strip(3, strap, new[] { 0.034f, 0.038f, 0.038f, 0.034f, 0.026f }, 0.01f, Vector3.right);
            }
            var handle = new[] { new Vector3(-0.03f, 0.135f, -0.03f), new Vector3(-0.02f, 0.155f, -0.03f), new Vector3(0f, 0.16f, -0.03f), new Vector3(0.02f, 0.155f, -0.03f), new Vector3(0.03f, 0.135f, -0.03f) };
            b.At(Vector3.zero);
            b.Strip(3, handle, new[] { 0.016f, 0.016f, 0.016f, 0.016f, 0.016f }, 0.006f, Vector3.forward);
            return b.Build("Item_Backpack");
        }
    }
}
