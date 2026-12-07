using System;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        const float RoadLeft = -8.6f;
        const float RoadEdge = -1.4f;
        const float ShoulderRight = 1.75f;
        const float CurbTop = 0.15f;
        static readonly Vector3 CarRear = new Vector3(0.2f, 0f, 0.68f);

        static void BuildCarEnvironment(Transform env)
        {
            BuildLighting(env);
            RenderSettings.fogStartDistance = 35f;
            RenderSettings.fogEndDistance = 320f;

            FlatGround(env, "CarGround", DetailMat("CarGrass", "#93AE5D", 0.04f, 1f), 160f, 2.2f);

            var asphalt = DetailMat("CarAsphalt", "#4A4D53", 0.12f, 1f);
            var shoulder = DetailMat("CarShoulder", "#5B5E63", 0.1f, 1f);
            float roadMid = (RoadLeft + RoadEdge) * 0.5f, shoulderMid = (RoadEdge + ShoulderRight) * 0.5f;
            MeshObj("Road", Ribbon("CarRoad", new[] { new Vector2(roadMid, -160f), new Vector2(roadMid, 160f) }, RoadEdge - RoadLeft, 2.2f), env, new Vector3(0, 0.008f, 0), Vector3.one, asphalt, Quaternion.identity, false);
            MeshObj("Shoulder", Ribbon("CarShoulderStrip", new[] { new Vector2(shoulderMid, -160f), new Vector2(shoulderMid, 160f) }, ShoulderRight - RoadEdge, 2.2f), env, new Vector3(0, 0.008f, 0), Vector3.one, shoulder, Quaternion.identity, false);

            var b = new PropBatch();
            var paint = LE("CarLinePaint", "#F1F1EA", 0.2f);
            b.Box(paint, new Vector3(RoadEdge - 0.12f, 0.011f, 0f), new Vector3(0.15f, 0.004f, 320f));
            b.Box(paint, new Vector3(RoadLeft + 0.2f, 0.011f, 0f), new Vector3(0.15f, 0.004f, 320f));
            for (float z = -159f; z < 160f; z += 9f)
                b.Box(paint, new Vector3(roadMid, 0.011f, z), new Vector3(0.13f, 0.004f, 3f));

            var concrete = LE("CarCurb", "#BEBAB1", 0.12f);
            var walk = DetailMat("CarSidewalk", "#ABA79F", 0.1f, 1f);
            b.Box(concrete, new Vector3(ShoulderRight + 0.1f, CurbTop * 0.5f, 0f), new Vector3(0.2f, CurbTop, 320f));
            BakeProps(b, env, "RoadMarkings", "CarRoadBits", false);
            MeshObj("Sidewalk", Ribbon("CarWalk", new[] { new Vector2(ShoulderRight + 0.95f, -160f), new Vector2(ShoulderRight + 0.95f, 160f) }, 1.5f, 2.2f), env, new Vector3(0, CurbTop - 0.002f, 0), Vector3.one, walk, Quaternion.identity, false);
            StaticCollider(env, "CurbCollider", new Vector3(ShoulderRight + 0.95f, CurbTop * 0.5f, 0f), new Vector3(1.7f, CurbTop, 320f));

            BuildRoadside(env);
            BuildCarFields(env);
            HillRing(env, "Car", new[] { "#7BA862", "#5F9668", "#8BB26C" }, 16, 120f, 170f, new Vector2(10f, 22f));
            CloudRing(env, 10, 3131);
            BuildHazardTriangle(env, new Vector3(RoadEdge + 0.35f, 0f, -6.5f));
        }

        static void BuildRoadside(Transform env)
        {
            var r = new System.Random(77);
            Func<float, float, float> R = (a, c) => a + (float)r.NextDouble() * (c - a);
            var b = new PropBatch();
            var steel = LE("CarRailSteel", "#AEB4BA", 0.55f);
            var post = LE("CarRailPost", "#858C94", 0.35f);
            float railX = RoadLeft - 0.7f;
            for (float z = -90f; z <= 90f; z += 2f)
            {
                b.Box(post, new Vector3(railX - 0.05f, 0.36f, z), new Vector3(0.1f, 0.72f, 0.12f));
                b.Box(post, new Vector3(railX + 0.03f, 0.56f, z), new Vector3(0.12f, 0.24f, 0.08f));
            }
            b.Box(steel, new Vector3(railX + 0.11f, 0.6f, 0f), new Vector3(0.05f, 0.32f, 180f));
            b.Box(steel, new Vector3(railX + 0.14f, 0.6f, 0f), new Vector3(0.03f, 0.08f, 180f));

            var white = LE("CarDelineator", "#F4F4F0", 0.3f);
            var orange = LE("CarReflector", "#FF8A1F", 0.6f);
            for (float z = -100f; z <= 100f; z += 25f)
            {
                Vector3 p = new Vector3(ShoulderRight + 1.9f, CurbTop, z + 7f);
                b.Box(white, p + new Vector3(0, 0.5f, 0), new Vector3(0.12f, 1.0f, 0.12f));
                b.Box(orange, p + new Vector3(0, 0.86f, -0.062f), new Vector3(0.06f, 0.16f, 0.01f));
                b.Box(CarIronMat(), p + new Vector3(0, 0.98f, 0), new Vector3(0.125f, 0.05f, 0.125f));
            }

            var wood = LE("CarPoleWood", "#6F5640", 0.05f);
            var wire = LE("CarWire", "#2A2C30", 0.2f);
            float poleX = RoadLeft - 3.2f;
            for (float z = -120f; z <= 120f; z += 30f)
            {
                b.Cyl(wood, new Vector3(poleX, 4.5f, z), 0.13f, 9f);
                b.Box(wood, new Vector3(poleX, 8.5f, z), new Vector3(1.8f, 0.12f, 0.12f));
                if (z + 30f <= 120f)
                    for (int w = -1; w <= 1; w += 2)
                        b.Bar(wire, new Vector3(poleX + w * 0.75f, 8.6f, z), new Vector3(poleX + w * 0.75f, 8.6f, z + 30f), 0.012f);
            }

            var signPost = LE("CarSignPost", "#8E959C", 0.4f);
            var signRed = LE("CarSignRed", "#D7263D", 0.3f);
            var signWhite = LE("CarSignWhite", "#F7F7F2", 0.3f);
            Vector3 sp = new Vector3(ShoulderRight + 2.4f, CurbTop, 11f);
            b.Cyl(signPost, sp + new Vector3(0, 1.2f, 0), 0.04f, 2.4f);
            b.Cyl(signRed, sp + new Vector3(0, 2.15f, -0.05f), 0.36f, 0.03f, Quaternion.Euler(90, 0, 0));
            b.Cyl(signWhite, sp + new Vector3(0, 2.15f, -0.067f), 0.28f, 0.006f, Quaternion.Euler(90, 0, 0));
            BakeProps(b, env, "Roadside", "CarRoadside", true);

            var label = NewCanvas("SpeedSign", env, sp + new Vector3(0, 2.15f, -0.072f), Quaternion.identity, new Vector2(400, 400), 0.0012f, false);
            Txt(label.transform, "Text", "90", 260, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Bold, "#1B1B1F");

            var trees = new PropBatch();
            var trunk = LE("CarTrunk", "#6E513C", 0.05f);
            string[] canopyHex = { "#5F9A55", "#6FAE4E", "#7FA94A" };
            var canopy = new Material[canopyHex.Length];
            for (int i = 0; i < canopy.Length; i++) canopy[i] = LE("CarCanopy" + i, canopyHex[i], 0.05f);
            var pine = LE("CarPine", "#3F6E50", 0.05f);
            for (float z = -110f; z <= 110f; z += R(5f, 9f))
            {
                float x = ShoulderRight + R(6f, 14f);
                if (Mathf.Abs(z) < 6f && x < 10f) continue;
                if (r.NextDouble() < 0.4) PineInto(trees, trunk, pine, new Vector3(x, 0f, z), R(1.2f, 2.2f), R(0, 360));
                else TreeInto(trees, trunk, canopy[r.Next(canopy.Length)], new Vector3(x, 0f, z), R(1.1f, 1.9f), r.Next(3), R(0, 360));
            }
            for (int i = 0; i < 140; i++)
            {
                float a = R(-1.2f, 1.2f), d = R(30f, 90f);
                Vector3 p = new Vector3(Mathf.Cos(a) * d + 8f, -0.1f, Mathf.Sin(a) * d);
                if (p.x < ShoulderRight + 14f) continue;
                TreeInto(trees, trunk, canopy[r.Next(canopy.Length)], p, R(1.6f, 2.8f), r.Next(3), R(0, 360));
            }
            BakeProps(trees, env, "Trees", "CarTrees", false);

            var house = new PropBatch();
            var wall = LE("CarHouseWall", "#EFE6D2", 0.1f);
            var roof = LE("CarHouseRoof", "#B5523B", 0.1f);
            var winMat = LE("CarHouseWindow", "#5B7387", 0.6f);
            house.Frame(new Vector3(28f, 0f, 46f), -20f);
            house.Box(wall, new Vector3(0, 2.2f, 0), new Vector3(9f, 4.4f, 7f));
            house.Add(roof, CubeMesh, new Vector3(0, 5.3f, 0), Quaternion.Euler(0, 0, 45), new Vector3(4.9f, 4.9f, 7.4f));
            for (int w = -1; w <= 1; w++)
                house.Box(winMat, new Vector3(w * 2.6f, 2.4f, -3.52f), new Vector3(1.2f, 1.3f, 0.05f));
            house.Box(wall, new Vector3(-9f, 2.0f, 2f), new Vector3(6f, 4f, 10f));
            house.Box(roof, new Vector3(-9f, 4.1f, 2f), new Vector3(6.4f, 0.3f, 10.4f));
            BakeProps(house, env, "Farm", "CarFarm", false);
        }

        static Material CarIronMat()
        {
            return LE("CarIron", "#2F3338", 0.3f);
        }

        static void BuildCarFields(Transform env)
        {
            var b = new PropBatch();
            string[] hex = { "#CDB55C", "#7FA04A", "#A88457", "#B9C062", "#8DB255" };
            var mats = new Material[hex.Length];
            for (int i = 0; i < hex.Length; i++) mats[i] = LE("CarField" + i, hex[i], 0.03f);
            var hedge = LE("CarHedge", "#4F7F45", 0.04f);
            float x0 = RoadLeft - 5f;
            int k = 0;
            for (float z = -140f; z < 140f; z += 40f)
                for (float x = x0; x > -150f; x -= 45f)
                {
                    int idx = ((k++ * 3 + Mathf.RoundToInt(z / 40f)) % mats.Length + mats.Length) % mats.Length;
                    var m = mats[idx];
                    b.Box(m, new Vector3(x - 21f, 0.015f, z + 19f), new Vector3(41f, 0.03f, 37f));
                    b.Box(hedge, new Vector3(x - 21f, 0.5f, z + 39f), new Vector3(42f, 1f, 1.2f));
                    if (k % 2 == 0)
                        for (int row = 0; row < 12; row++)
                            b.Box(m, new Vector3(x - 21f, 0.07f, z + 2.5f + row * 3f), new Vector3(40f, 0.12f, 0.6f));
                }
            BakeProps(b, env, "Fields", "CarFields", false);
        }

        static void BuildHazardTriangle(Transform env, Vector3 pos)
        {
            var b = new PropBatch();
            var red = LE("CarTriangleRed", "#E8322B", 0.5f);
            if (red.HasProperty("_EmissionColor"))
            {
                red.EnableKeyword("_EMISSION");
                red.SetColor("_EmissionColor", H("#E8322B") * 0.35f);
                red.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                EditorUtility.SetDirty(red);
            }
            var dark = LE("CarIron", "#2F3338", 0.3f);
            b.Frame(pos, 0f);
            float side = 0.46f, h = side * 0.866f, y0 = 0.07f;
            Vector3 l = new Vector3(-side / 2f, y0, 0f), rr = new Vector3(side / 2f, y0, 0f), top = new Vector3(0f, y0 + h, 0f);
            b.Beam(red, l, rr, new Vector2(0.06f, 0.012f));
            b.Beam(red, rr, top, new Vector2(0.06f, 0.012f));
            b.Beam(red, top, l, new Vector2(0.06f, 0.012f));
            b.Bar(dark, new Vector3(-0.2f, 0.01f, 0.12f), new Vector3(0.2f, 0.01f, 0.12f), 0.01f);
            b.Bar(dark, new Vector3(-0.18f, 0.01f, -0.04f), new Vector3(-0.18f, 0.01f, 0.12f), 0.008f);
            b.Bar(dark, new Vector3(0.18f, 0.01f, -0.04f), new Vector3(0.18f, 0.01f, 0.12f), 0.008f);
            b.Bar(dark, new Vector3(0f, y0 + h * 0.4f, 0f), new Vector3(0f, 0.01f, 0.14f), 0.006f);
            BakeProps(b, env, "HazardTriangle", "CarTriangle", true);
        }

        static void BuildCarSeat(Transform props)
        {
            var car = new GameObject("Car");
            car.transform.SetParent(props, false);
            car.transform.position = CarRear;

            var b = new PropBatch();
            var body = LE("CarPaint", "#3B79CF", 0.55f);
            var trim = LE("CarTrim", "#2B2F35", 0.25f);
            var glass = LE("CarGlass", "#26323E", 0.7f);
            var carpet = LE("CarCarpet", "#3C4047", 0.02f);
            var seat = LE("CarSeatFabric", "#4A505A", 0.05f);
            var tyre = LE("CarTyre", "#1E2023", 0.1f);
            var hub = LE("CarHub", "#C9CDD2", 0.6f);
            var plate = LE("CarPlate", "#F4F4F0", 0.3f);
            var plateBlue = LE("CarPlateBlue", "#2446A8", 0.3f);
            var tail = GlowLE("CarTailLight", "#D62828", 0.5f);
            var amber = GlowLE("CarHazard", "#FFA41B", 0.9f);
            var head = GlowLE("CarHeadLight", "#F3F6FA", 0.25f);

            b.Box(trim, new Vector3(0f, 0.33f, 0.08f), new Vector3(1.82f, 0.24f, 0.16f));
            b.Box(body, new Vector3(0f, 0.29f, 0.575f), new Vector3(1.76f, 0.18f, 0.85f));
            b.Box(carpet, new Vector3(0f, 0.415f, 0.585f), new Vector3(1.52f, 0.05f, 0.83f));
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(body, new Vector3(s * 0.82f, 0.63f, 0.575f), new Vector3(0.12f, 0.42f, 0.85f));
                b.Box(trim, new Vector3(s * 0.755f, 0.63f, 0.575f), new Vector3(0.012f, 0.38f, 0.8f));
                b.Box(tail, new Vector3(s * 0.8f, 0.7f, 0.145f), new Vector3(0.15f, 0.2f, 0.03f));
                b.Box(amber, new Vector3(s * 0.8f, 0.56f, 0.145f), new Vector3(0.15f, 0.06f, 0.032f));
                b.Box(body, new Vector3(s * 0.77f, 1.12f, 0.3f), new Vector3(0.13f, 0.6f, 0.14f), Quaternion.Euler(-6, 0, 0));
                b.Box(glass, new Vector3(s * 0.8f, 1.12f, 0.66f), new Vector3(0.02f, 0.5f, 0.56f));
                b.Box(body, new Vector3(s * 0.79f, 1.12f, 0.97f), new Vector3(0.08f, 0.6f, 0.1f));
                b.Box(glass, new Vector3(s * 0.8f, 1.12f, 1.88f), new Vector3(0.02f, 0.52f, 1.75f));
                b.Box(body, new Vector3(s * 0.79f, 1.12f, 1.98f), new Vector3(0.07f, 0.58f, 0.09f));
                b.Beam(body, new Vector3(s * 0.76f, 0.84f, 3.35f), new Vector3(s * 0.74f, 1.42f, 2.8f), new Vector2(0.08f, 0.08f));
                b.Box(trim, new Vector3(s * 0.95f, 0.98f, 3.0f), new Vector3(0.14f, 0.1f, 0.16f));
                b.Box(head, new Vector3(s * 0.62f, 0.68f, 4.06f), new Vector3(0.36f, 0.12f, 0.04f));
                b.Box(amber, new Vector3(s * 0.86f, 0.68f, 4.0f), new Vector3(0.05f, 0.1f, 0.12f));
                b.Box(body, new Vector3(s * 0.86f, 0.53f, 2.5f), new Vector3(0.04f, 0.5f, 3.0f));
            }
            b.Box(seat, new Vector3(0f, 0.7f, 1.02f), new Vector3(1.5f, 0.56f, 0.12f), Quaternion.Euler(-8, 0, 0));
            b.Box(body, new Vector3(0f, 0.53f, 2.5f), new Vector3(1.76f, 0.62f, 3.0f));
            b.Box(body, new Vector3(0f, 0.86f, 3.55f), new Vector3(1.72f, 0.06f, 1.0f), Quaternion.Euler(4, 0, 0));
            b.Box(trim, new Vector3(0f, 0.38f, 4.06f), new Vector3(1.82f, 0.26f, 0.16f));
            b.Box(trim, new Vector3(0f, 0.6f, 4.05f), new Vector3(0.7f, 0.12f, 0.04f));
            b.Box(body, new Vector3(0f, 1.42f, 1.55f), new Vector3(1.52f, 0.06f, 2.6f));
            b.Box(trim, new Vector3(0f, 1.38f, 0.27f), new Vector3(1.5f, 0.06f, 0.06f));
            b.Beam(glass, new Vector3(0f, 0.86f, 3.33f), new Vector3(0f, 1.41f, 2.82f), new Vector2(1.42f, 0.02f));
            b.Box(plate, new Vector3(0f, 0.33f, -0.004f), new Vector3(0.52f, 0.11f, 0.01f));
            b.Box(plateBlue, new Vector3(-0.235f, 0.33f, -0.01f), new Vector3(0.05f, 0.11f, 0.004f));

            Vector3 hinge = new Vector3(0f, 1.44f, 0.27f);
            Quaternion hatchRot = Quaternion.Euler(55f, 0f, 0f);
            Vector3 along = hatchRot * Vector3.back;
            Vector3 normal = hatchRot * Vector3.up;
            b.Box(body, hinge + along * 0.48f, new Vector3(1.5f, 0.05f, 0.96f), Quaternion.LookRotation(along, normal));
            b.Box(glass, hinge + along * 0.38f + normal * 0.028f, new Vector3(1.3f, 0.01f, 0.55f), Quaternion.LookRotation(along, normal));
            b.Box(trim, hinge + along * 0.48f - normal * 0.03f, new Vector3(1.42f, 0.012f, 0.88f), Quaternion.LookRotation(along, normal));
            b.Box(tail, hinge + along * 0.9f + normal * 0.03f, new Vector3(1.1f, 0.012f, 0.05f), Quaternion.LookRotation(along, normal));
            for (int s = -1; s <= 1; s += 2)
                b.Bar(hub, new Vector3(s * 0.7f, 0.82f, 0.45f), hinge + along * 0.5f + new Vector3(s * 0.66f, 0f, 0f), 0.012f);

            foreach (float wz in new[] { 0.85f, 3.35f })
                for (int s = -1; s <= 1; s += 2)
                {
                    b.Cyl(tyre, new Vector3(s * 0.8f, 0.31f, wz), 0.31f, 0.21f, Quaternion.Euler(0, 0, 90));
                    b.Cyl(hub, new Vector3(s * 0.88f, 0.31f, wz), 0.17f, 0.05f, Quaternion.Euler(0, 0, 90));
                }

            b.Cyl(tyre, new Vector3(-1.28f, 0.1f, 1.7f), 0.31f, 0.2f);
            b.Cyl(hub, new Vector3(-1.28f, 0.2f, 1.7f), 0.17f, 0.02f);
            b.Bar(hub, new Vector3(-1.05f, 0.015f, 2.3f), new Vector3(-1.4f, 0.015f, 2.55f), 0.012f);
            b.Bar(hub, new Vector3(-1.4f, 0.015f, 2.45f), new Vector3(-1.4f, 0.015f, 2.65f), 0.012f);

            var bag = LE("CarBag", "#7A4E8C", 0.2f);
            b.Box(bag, new Vector3(-0.48f, 0.56f, 0.75f), new Vector3(0.42f, 0.26f, 0.3f), Quaternion.Euler(0, 12, 0));

            var model = BakeProps(b, car.transform, "Model", "CarBody", true);
            foreach (var t in model.GetComponentsInChildren<Transform>())
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);

            var cols = new GameObject("Colliders").transform;
            cols.SetParent(car.transform, false);
            StaticCollider(cols, "Bumper", new Vector3(0f, 0.33f, 0.08f), new Vector3(1.82f, 0.24f, 0.16f));
            StaticCollider(cols, "TrunkFloor", new Vector3(0f, 0.3f, 0.575f), new Vector3(1.76f, 0.28f, 0.85f));
            StaticCollider(cols, "WallL", new Vector3(-0.82f, 0.63f, 0.575f), new Vector3(0.12f, 0.42f, 0.85f));
            StaticCollider(cols, "WallR", new Vector3(0.82f, 0.63f, 0.575f), new Vector3(0.12f, 0.42f, 0.85f));
            StaticCollider(cols, "SeatBack", new Vector3(0f, 0.7f, 1.02f), new Vector3(1.5f, 0.56f, 0.12f));
            StaticCollider(cols, "Body", new Vector3(0f, 0.53f, 2.5f), new Vector3(1.76f, 0.62f, 3.0f));
            StaticCollider(cols, "Cabin", new Vector3(0f, 1.13f, 1.95f), new Vector3(1.5f, 0.58f, 1.7f));
            StaticCollider(cols, "Roof", new Vector3(0f, 1.42f, 1.55f), new Vector3(1.52f, 0.06f, 2.6f));
            StaticCollider(cols, "Bag", new Vector3(-0.48f, 0.56f, 0.75f), new Vector3(0.42f, 0.26f, 0.3f)).transform.localRotation = Quaternion.Euler(0, 12, 0);
        }

        static Material GlowLE(string name, string hex, float glow)
        {
            var m = LE(name, hex, 0.5f);
            if (m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", H(hex) * glow);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                EditorUtility.SetDirty(m);
            }
            return m;
        }
    }
}
