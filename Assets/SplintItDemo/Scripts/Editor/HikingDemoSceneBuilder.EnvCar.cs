using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// Car-breakdown world: a rural two-lane country road (textured asphalt, markings, gravel lay-by where the player
    /// stands), delineator posts, guard rail, utility poles with sagging wires, road signs and a km stone, a tree avenue,
    /// crop fields with hedgerows, a farm (house, barn, silo, tractor, hay bales) and rolling hills. Art comes from
    /// Art/Env/Car (tools/blender/env/car/build_car_env.py): one palette atlas material for nearly every prop, a decal
    /// atlas for sign faces, tiled asphalt / gravel. Props are combined per 40 m cell with LODGroups (EnvCarArt.cs).
    /// The player stands on the gravel shoulder at the origin facing +Z; the road runs along Z on the player's left.
    /// </summary>
    public static partial class HikingDemoSceneBuilder
    {
        const float RoadLeft = -8.6f;
        const float RoadEdge = -1.4f;
        const float ShoulderRight = 1.75f;
        static readonly Vector3 CarRear = new Vector3(0.2f, 0f, 0.68f);

        const float CarWorld = 170f;           // half extent of road / fields
        const float CarPoleX = RoadLeft - 4.2f;
        const float CarRailX = RoadLeft - 0.9f;
        const float CarTrackZ = 79f;           // farm track (left) / field track (right) crossing

        static void BuildCarEnvironment(Transform env)
        {
            BuildLighting(env);
            ApplyCarLook(env);

            var pal = CarArtPaletteMat();
            var dec = CarArtDecalMat();
            FlatGround(env, "CarGround", DetailMat("CarGrass", "#8EAF57", 0.04f, 1f), 420f, 2.2f);

            BuildCarRoad(env, pal);

            var furniture = new CarArtScatter(40f);
            var veg = new CarArtScatter(40f);
            var cover = new CarArtScatter(16f);
            var fields = new CarArtScatter(60f);
            var far = new CarArtScatter(120f);
            BuildCarRoadside(env, pal, dec, furniture, cover);
            BuildCarFieldsAndFarm(env, pal, dec, furniture, veg, cover, fields, far);
            BuildCarBackdrop(pal, veg, far);

            furniture.Bake(env, "Roadside", 26f, 260f, true);
            veg.Bake(env, "Vegetation", 50f, 420f, true);
            cover.Bake(env, "GroundCover", 45f, 45f, false);
            fields.Bake(env, "Fields", 70f, 600f, false);
            far.Bake(env, "Backdrop", 2000f, 2000f, false);
            CloudRing(env, 12, 3131);
        }

        // ------------------------------------------------------------------ lighting (sky blow-out fix)

        /// <summary>Car-only lighting pass after the shared BuildLighting. The shared look (near-white horizon sky + fog,
        /// glowing sun disc at 1.6x, bloom threshold 1.05, +0.15 post exposure) clips to white on PC's HDR/tonemapped
        /// pipeline. Here: its own sky material (M_SkyCar, bluer and darker horizon, tiny sun glow), matching bluish fog,
        /// a slightly lower sun, and a higher-priority global volume that tames bloom and exposure.</summary>
        static void ApplyCarLook(Transform env)
        {
            var sun = RenderSettings.sun;
            if (sun != null)
            {
                sun.color = H("#FFE9CC");
                sun.intensity = 1.05f;
                sun.shadowStrength = 0.7f;
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = H("#93B0D0");
            RenderSettings.ambientEquatorColor = H("#B2B8A2");
            RenderSettings.ambientGroundColor = H("#6E7658");
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = H("#A9C0D6");
            RenderSettings.fogStartDistance = 60f;
            RenderSettings.fogEndDistance = 520f;

            var shader = Shader.Find("SplintIt/StylizedSky");
            if (shader != null && sun != null)
            {
                Folder(EnvRenderDir);
                string path = EnvRenderDir + "/M_SkyCar.mat";
                var sky = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (sky == null) { sky = new Material(shader); AssetDatabase.CreateAsset(sky, path); }
                sky.shader = shader;
                sky.SetColor("_TopColor", H("#3F78C2"));
                sky.SetColor("_HorizonColor", H("#A9C0D6"));
                sky.SetColor("_BottomColor", H("#8FA286"));
                sky.SetColor("_SunColor", H("#FFE2B8"));
                sky.SetVector("_SunDir", -sun.transform.forward);
                sky.SetFloat("_SunSize", 0.0025f);
                sky.SetFloat("_GlowStrength", 0.1f);
                sky.SetFloat("_HorizonPower", 0.5f);
                sky.SetFloat("_BottomBlend", 10f);
                EditorUtility.SetDirty(sky);
                RenderSettings.skybox = sky;
            }

            // priority volume layered over the shared CarBreakdownPost: less bloom, no extra exposure
            var volType = Type.GetType("UnityEngine.Rendering.Volume, Unity.RenderPipelines.Core.Runtime");
            var profType = Type.GetType("UnityEngine.Rendering.VolumeProfile, Unity.RenderPipelines.Core.Runtime");
            if (volType == null || profType == null) return;
            if (Type.GetType("UnityEngine.Rendering.Universal.Bloom, Unity.RenderPipelines.Universal.Runtime") == null) return;
            string ppath = EnvRenderDir + "/CarLookPost.asset";
            AssetDatabase.DeleteAsset(ppath);
            var profile = ScriptableObject.CreateInstance(profType);
            AssetDatabase.CreateAsset(profile, ppath);
            var bloom = AddVolumeEffect(profile, "Bloom");
            SetVolumeParam(bloom, "threshold", 1.5f);
            SetVolumeParam(bloom, "intensity", 0.08f);
            var col = AddVolumeEffect(profile, "ColorAdjustments");
            SetVolumeParam(col, "postExposure", -0.2f);
            SetVolumeParam(col, "contrast", 14f);
            EditorUtility.SetDirty(profile);
            var go = new GameObject("CarLookVolume");
            go.transform.SetParent(env, false);
            var vol = go.AddComponent(volType);
            var isGlobal = volType.GetProperty("isGlobal");
            if (isGlobal != null) isGlobal.SetValue(vol, true);
            var pr = volType.GetProperty("priority");
            if (pr != null) pr.SetValue(vol, 10f);
            var shared = volType.GetField("sharedProfile");
            if (shared != null) shared.SetValue(vol, profile);
        }

        // ------------------------------------------------------------------ road surface

        static void BuildCarRoad(Transform env, Material pal)
        {
            var asphalt = CarArtTiledMat("CarAsphaltTex", "#D9DADD", "T_CarAsphalt.png", "T_CarAsphalt_N.jpg", 0.2f, 0.5f);
            var gravel = CarArtTiledMat("CarGravelTex", "#EDE5D6", "T_CarGravel.png", "T_CarGravel_N.jpg", 0.06f, 0.7f);
            MeshObj("Road", CarArtStrip("CarRoadStrip", RoadLeft, RoadEdge, -CarWorld, CarWorld, 5f, 34), env, new Vector3(0f, 0.008f, 0f), Vector3.one, asphalt, Quaternion.identity, false);
            MeshObj("Shoulder", CarArtStrip("CarShoulderStrip", RoadEdge, ShoulderRight, -CarWorld, CarWorld, 2.5f, 34), env, new Vector3(0f, 0.006f, 0f), Vector3.one, gravel, Quaternion.identity, false);
            MeshObj("FarVerge", CarArtStrip("CarFarVergeStrip", RoadLeft - 0.75f, RoadLeft, -CarWorld, CarWorld, 2.5f, 34), env, new Vector3(0f, 0.006f, 0f), Vector3.one, gravel, Quaternion.identity, false);
            // gravel tracks crossing at CarTrackZ (left to the farm, right into the fields) and the farm yard
            MeshObj("FarmTrack", CarArtStrip("CarFarmTrack", -1.7f, 1.7f, 0f, 52f, 2.5f, 8), env, new Vector3(RoadLeft - 0.7f, 0.005f, CarTrackZ), Vector3.one, gravel, Quaternion.Euler(0f, -90f, 0f), false);
            MeshObj("FieldTrack", CarArtStrip("CarFieldTrack", -1.5f, 1.5f, 0f, 60f, 2.5f, 8), env, new Vector3(ShoulderRight - 0.05f, 0.005f, CarTrackZ), Vector3.one, gravel, Quaternion.Euler(0f, 90f, 0f), false);
            MeshObj("FarmYard", CarArtStrip("CarFarmYard", -82f, -42f, 84f, 122f, 2.5f, 6), env, new Vector3(0f, 0.004f, 0f), Vector3.one, gravel, Quaternion.identity, false);

            var b = new PropBatch();
            var line = CarArtBox("road_line");
            float roadMid = (RoadLeft + RoadEdge) * 0.5f;
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? RoadEdge - 0.16f : RoadLeft + 0.2f;
                // edge lines break at the track crossing
                b.Add(pal, line, new Vector3(x, 0.011f, (-CarWorld + CarTrackZ - 2.2f) * 0.5f), Quaternion.identity, new Vector3(0.15f, 0.004f, CarWorld + CarTrackZ - 2.2f));
                b.Add(pal, line, new Vector3(x, 0.011f, (CarWorld + CarTrackZ + 2.2f) * 0.5f), Quaternion.identity, new Vector3(0.15f, 0.004f, CarWorld - CarTrackZ - 2.2f));
            }
            for (float z = -CarWorld + 1f; z < CarWorld; z += 9f)
                b.Add(pal, line, new Vector3(roadMid, 0.011f, z), Quaternion.identity, new Vector3(0.13f, 0.004f, 3f));
            // tar patches on the worn asphalt
            var patch = CarArtBox("road_patch");
            var r = new System.Random(5);
            for (int i = 0; i < 6; i++)
            {
                float z = -60f + i * 26f + (float)r.NextDouble() * 8f;
                float x = Mathf.Lerp(RoadLeft + 0.8f, RoadEdge - 0.8f, (float)r.NextDouble());
                b.Add(pal, patch, new Vector3(x, 0.0095f, z), Quaternion.Euler(0f, (float)r.NextDouble() * 20f - 10f, 0f), new Vector3(0.45f + (float)r.NextDouble() * 0.7f, 0.002f, 0.4f + (float)r.NextDouble() * 1.1f));
            }
            BakeProps(b, env, "RoadMarkings", "CarRoadBits", false);
        }

        // ------------------------------------------------------------------ roadside furniture + verge

        static bool CarWorkArea(float x, float z, float pad)
        {
            // player / tables / NPC / car working area (+ pad)
            return x > -1.8f - pad && x < 1.5f + pad && z > -0.7f - pad && z < 5.3f + pad;
        }

        static void BuildCarRoadside(Transform env, Material pal, Material dec, CarArtScatter furn, CarArtScatter cover)
        {
            var rnd = new System.Random(77);
            Func<float, float, float> R = (a, c) => a + (float)rnd.NextDouble() * (c - a);

            // delineator posts every 25 m (right verge: orange reflector towards the player / oncoming traffic)
            Mesh delin = CarArtProp("Delineator");
            for (float z = -160f; z <= 160f; z += 25f)
            {
                if (Mathf.Abs(z - CarTrackZ) > 4f && !CarWorkArea(ShoulderRight + 1.1f, z + 10f, 1.2f))
                    furn.Add(pal, delin, null, new Vector3(ShoulderRight + 1.1f, 0f, z + 10f), 0f, 1f);
                float zl = z + 22.5f;
                if ((zl < -34f || zl > 46f) && Mathf.Abs(zl - CarTrackZ) > 4f)
                    furn.Add(pal, delin, null, new Vector3(RoadLeft - 0.55f, 0f, zl), 180f, 1f);
            }

            // guard rail on the far side (the field drops behind it), terminal ramps into the ground
            Mesh rail = CarArtProp("Rail"), railEnd = CarArtProp("RailEnd");
            for (float z = -34f; z < 42f; z += 4f)
                furn.Add(pal, rail, null, new Vector3(CarRailX, 0f, z), 0f, 1f);
            furn.Add(pal, railEnd, null, new Vector3(CarRailX, 0f, 42f), 0f, 1f);

            // utility poles + three sagging wires per span (and a service drop to the farmhouse)
            Mesh pole = CarArtProp("Pole");
            var wv = new List<Vector3>(); var wuv = new List<Vector2>(); var wt = new List<int>();
            Vector2 wireCell = CarArtFlatUV("wire");
            Vector3[] att = { new Vector3(-0.82f, 8.70f, 0f), new Vector3(0f, 9.50f, 0f), new Vector3(0.82f, 8.70f, 0f) };
            for (float z = -150f; z <= 170f; z += 40f)
            {
                Vector3 p = new Vector3(CarPoleX, 0f, z);
                furn.Add(pal, pole, null, p, R(-3f, 3f), 1f);
                if (z + 40f <= 170f)
                    foreach (var a in att)
                        CarArtWire(wv, wuv, wt, p + a, new Vector3(CarPoleX, 0f, z + 40f) + a, 0.75f, 0.028f, 10, wireCell);
            }
            CarArtWire(wv, wuv, wt, new Vector3(CarPoleX + 0.82f, 8.6f, 90f), new Vector3(-46.5f, 6.9f, 92f), 1.2f, 0.024f, 14, wireCell);
            var wires = MeshObj("Wires", CarArtFinish("CarWires", wv, wuv, wt, false), env, Vector3.zero, Vector3.one, pal, Quaternion.identity, false);
            GameObjectUtility.SetStaticEditorFlags(wires, StaticEditorFlags.BatchingStatic);

            // signs: speed limit + deer warning + direction (right verge, faces -z), priority road behind,
            // km stone right next to the car, farm-shop board at the farm track
            CarSign(furn, pal, dec, "SignSpeed", new Vector3(ShoulderRight + 1.7f, 0f, 16f), 0f);
            CarSign(furn, pal, dec, "SignDeer", new Vector3(ShoulderRight + 1.7f, 0f, 37f), 0f);
            CarSign(furn, pal, dec, "SignDirection", new Vector3(ShoulderRight + 2.4f, 0f, CarTrackZ - 7f), 0f);
            CarSign(furn, pal, dec, "SignPriority", new Vector3(ShoulderRight + 1.7f, 0f, -38f), 0f);
            CarSign(furn, pal, dec, "KmPost", new Vector3(ShoulderRight + 0.9f, 0f, 7.6f), -8f);
            CarSign(furn, pal, dec, "FarmSign", new Vector3(RoadLeft - 2.4f, 0f, CarTrackZ - 4.5f), 12f);

            // warning triangle ~25 m behind the car on the lane edge, facing approaching traffic
            var tri = new GameObject("WarningTriangle").transform;
            tri.SetParent(env, false);
            tri.position = new Vector3(RoadEdge - 0.65f, 0.008f, -24f);
            MeshObj("Frame", CarArtProp("Triangle_Frame"), tri, Vector3.zero, Vector3.one, GlowLE("CarTriangleRed", "#E8322B", 0.45f), Quaternion.identity, false);
            MeshObj("Stand", CarArtProp("Triangle_Stand"), tri, Vector3.zero, Vector3.one, pal, Quaternion.identity, false);

            // verge grass tufts and wild flowers (poppies, daisies, cornflowers, buttercups)
            Mesh tuft = CarArtProp("Tuft"), tuftTall = CarArtProp("TuftTall");
            Mesh[] flowers = { CarArtProp("FlowerRed"), CarArtProp("FlowerWhite"), CarArtProp("FlowerBlue"), CarArtProp("FlowerYellow") };
            for (int i = 0; i < 1500; i++)
            {
                bool right = i % 3 != 0;
                float x = right ? R(ShoulderRight + 0.1f, 5.6f) : R(CarPoleX - 1.5f, RoadLeft - 0.85f);
                float z = R(-70f, 110f);
                if (CarWorkArea(x, z, 1.2f)) continue;
                if (Mathf.Abs(z - CarTrackZ) < 2f) continue;
                if (right && x < ShoulderRight + 0.6f && rnd.NextDouble() < 0.5) continue;
                double k = rnd.NextDouble();
                if (k < 0.1) cover.Add(pal, flowers[rnd.Next(flowers.Length)], null, new Vector3(x, 0f, z), R(0, 360), R(0.8f, 1.15f));
                else if (k < 0.22 && x > ShoulderRight + 2.2f) cover.Add(pal, tuftTall, null, new Vector3(x, 0f, z), R(0, 360), R(0.8f, 1.2f));
                else cover.Add(pal, tuft, null, new Vector3(x, 0f, z), R(0, 360), R(0.8f, 1.4f));
            }
        }

        static void CarSign(CarArtScatter furn, Material pal, Material dec, string name, Vector3 pos, float yaw)
        {
            furn.Add(pal, CarArtProp(name), null, pos, yaw, 1f);
            furn.Add(dec, CarArtProp(name + "_Face"), null, pos, yaw, 1f);
        }

        // ------------------------------------------------------------------ fields, hedgerows, farm

        struct CarCrop
        {
            public string grad; public float spacing, ridge, height;
            public CarCrop(string g, float s, float r, float h) { grad = g; spacing = s; ridge = r; height = h; }
        }

        static readonly CarCrop CarCropWheat = new CarCrop("field_wheat", 0.45f, 0.14f, 0.7f);
        static readonly CarCrop CarCropRape = new CarCrop("field_rape", 0.6f, 0.22f, 0.9f);
        static readonly CarCrop CarCropGreen = new CarCrop("field_green", 0.75f, 0.2f, 0f);
        static readonly CarCrop CarCropSoil = new CarCrop("field_soil", 0.8f, 0.24f, 0f);
        static readonly CarCrop CarCropCorn = new CarCrop("corn", 0.75f, 0.45f, 1.55f);
        static readonly CarCrop CarCropMown = new CarCrop("field_mown", 1.6f, 0.07f, 0f);

        static void BuildCarFieldsAndFarm(Transform env, Material pal, Material dec, CarArtScatter furn, CarArtScatter veg, CarArtScatter cover, CarArtScatter fields, CarArtScatter far)
        {
            var rnd = new System.Random(4021);
            Func<float, float, float> R = (a, c) => a + (float)rnd.NextDouble() * (c - a);
            Mesh hedge = CarArtProp("Hedge"), hedge1 = CarArtProp("Hedge_Far");
            Mesh[] trees = { CarArtProp("TreeA"), CarArtProp("TreeB"), CarArtProp("TreeC") };
            Mesh[] trees1 = { CarArtProp("TreeA_Far"), CarArtProp("TreeB_Far"), CarArtProp("TreeC_Far") };

            // parcel grid: rows along z, columns away from the road on both sides
            float[] rowZ = { -170f, -124f, -78f, -34f, 10f, 34f, CarTrackZ - 2.2f, CarTrackZ + 2.2f, 124f, 170f };
            float[] colL = { RoadLeft - 6.2f, -50f, -92f, -134f, -176f };
            float[] colR = { 8.6f, 46f, 88f, 130f, 172f };
            CarCrop[] cycle = { CarCropWheat, CarCropGreen, CarCropSoil, CarCropRape, CarCropMown, CarCropWheat, CarCropGreen, CarCropCorn };
            int fieldIdx = 0;
            for (int side = 0; side < 2; side++)
            {
                float[] cols = side == 0 ? colL : colR;
                for (int ci = 0; ci < cols.Length - 1; ci++)
                    for (int ri = 0; ri < rowZ.Length - 1; ri++)
                    {
                        float z0 = rowZ[ri], z1 = rowZ[ri + 1];
                        if (z1 - z0 < 10f) continue;                         // the track gap
                        float x0 = Mathf.Min(cols[ci], cols[ci + 1]), x1 = Mathf.Max(cols[ci], cols[ci + 1]);
                        bool farmYard = side == 0 && ci == 1 && ri == 7;          // farm buildings live here
                        if (farmYard) continue;
                        CarCrop crop;
                        if (side == 0 && ci == 0 && (ri == 3 || ri == 4)) crop = CarCropWheat;          // golden wheat across the road
                        else if (side == 0 && ci == 0 && ri == 5) crop = CarCropMown;                   // meadow with tractor + bales
                        else if (side == 1 && ci == 0 && (ri == 3 || ri == 4)) crop = CarCropMown;      // meadow next to the lay-by
                        else if (side == 1 && ci == 0 && ri == 5) crop = CarCropCorn;
                        else if (side == 0 && ci == 0 && ri == 7) crop = CarCropGreen;
                        else crop = cycle[(fieldIdx * 3 + ri + side) % cycle.Length];
                        fieldIdx++;
                        float m = 1.4f;                                      // grass margin around each field
                        float fx0 = x0 + m, fx1 = x1 - m, fz0 = z0 + m, fz1 = z1 - m;
                        if (side == 1 && ci == 0) fx0 = x0 + 1.0f;
                        if (side == 0 && ci == 0 && ri == 7) fx0 = Mathf.Max(fx0, -39.5f);   // keep the yard, fence + orchard open
                        if (fx1 - fx0 < 8f || fz1 - fz0 < 8f) continue;
                        bool alongZ = ((ci + ri + side) % 2) == 0;
                        float sx = fx1 - fx0, sz = fz1 - fz0;
                        string key = "CarField" + side + "_" + ci + "_" + ri;
                        Mesh l0 = CarArtField(key, sx, sz, crop.spacing, crop.ridge, crop.height, crop.grad, alongZ);
                        Mesh l1 = CarArtField(key + "_L1", sx, sz, crop.spacing * 4f, crop.ridge, crop.height, crop.grad, alongZ);
                        fields.Add(pal, l0, l1, new Vector3((fx0 + fx1) * 0.5f, 0f, (fz0 + fz1) * 0.5f), 0f, 1f);

                        // corn plants along the road-facing edges break up the block silhouette
                        if (crop.grad == "corn")
                        {
                            Mesh corn = CarArtProp("Corn");
                            float edgeX = side == 1 ? fx0 : fx1;
                            for (float z = fz0 + 0.2f; z < fz1; z += 0.42f)
                                for (int k = 0; k < 2; k++)
                                    cover.Add(pal, corn, null, new Vector3(edgeX + (side == 1 ? 0.25f + k * 0.75f : -0.25f - k * 0.75f), 0f, z + R(-0.1f, 0.1f)), R(0, 360), R(0.85f, 1.1f));
                            float edgeZ = fz0;
                            for (float x = fx0 + 0.2f; x < fx1; x += 0.42f)
                                cover.Add(pal, corn, null, new Vector3(x, 0f, edgeZ + 0.25f), R(0, 360), R(0.85f, 1.1f));
                        }
                        // hedgerows on the outer / side boundaries (not facing the road), a tree now and then
                        if ((ci > 0 || rnd.NextDouble() < 0.4) && !(side == 0 && ci == 0 && ri == 7))
                        {
                            float hx = side == 0 ? x0 : x1;
                            for (float z = z0 + 3f; z < z1 - 2f; z += 6f)
                            {
                                veg.Add(pal, hedge, hedge1, new Vector3(hx + R(-0.3f, 0.3f), 0f, z), R(-4f, 4f), R(0.9f, 1.15f));
                                if (rnd.NextDouble() < 0.12) { int t = rnd.Next(3); veg.Add(pal, trees[t], trees1[t], new Vector3(hx + R(-0.5f, 0.5f), 0f, z + R(-2f, 2f)), R(0, 360), R(1.0f, 1.5f)); }
                            }
                        }
                        if (ri % 2 == 1)
                            for (float x = x0 + 3f; x < x1 - 2f; x += 6f)
                                veg.Add(pal, hedge, hedge1, new Vector3(x, 0f, z1 + R(-0.3f, 0.3f)), 90f + R(-4f, 4f), R(0.9f, 1.15f));
                    }
            }

            // tree avenue along the right verge, a few bushes in front of it
            for (float z = -160f; z <= 165f; z += 13f)
            {
                if (Mathf.Abs(z) < 11f || Mathf.Abs(z - CarTrackZ) < 5f) continue;
                int t = rnd.Next(3);
                veg.Add(pal, trees[t], trees1[t], new Vector3(6.2f + R(-0.3f, 0.3f), 0f, z + R(-1.5f, 1.5f)), R(0, 360), R(1.05f, 1.4f));
                if (rnd.NextDouble() < 0.35)
                    veg.Add(pal, CarArtProp("Bush"), CarArtProp("Bush_Far"), new Vector3(R(4.6f, 5.2f), 0f, z + R(4f, 8f)), R(0, 360), R(0.7f, 1.1f));
            }

            // farm: house, barn, silo, hay bales, fence, orchard, poplars along the track, tractor in the meadow
            fields.Add(dec, CarArtMesh(CarArtModelFarm, "FarmHouse"), null, new Vector3(-52f, 0f, 93f), -90f, 1f);
            fields.Add(pal, CarArtMesh(CarArtModelFarm, "Barn"), null, new Vector3(-73f, 0f, 103f), -90f, 1f);
            fields.Add(pal, CarArtMesh(CarArtModelFarm, "Silo"), null, new Vector3(-70f, 0f, 115f), 0f, 1f);
            fields.Add(dec, CarArtMesh(CarArtModelFarm, "Tractor"), null, new Vector3(-31f, 0f, 58f), 35f, 1f);
            Mesh fence = CarArtProp("Fence");
            for (float z = 84f; z < 121f; z += 3f)
                furn.Add(pal, fence, null, new Vector3(-41.5f, 0f, z), 0f, 1f);
            Mesh bale = CarArtProp("HayBale"), wrap = CarArtProp("HayBaleWrap");
            Vector3[] bales = { new Vector3(-24f, 0f, 47f), new Vector3(-26.5f, 0f, 49f), new Vector3(-22f, 0f, 63f), new Vector3(-38f, 0f, 52f), new Vector3(-36.5f, 0f, 69f),
                                new Vector3(18f, 0f, 16f), new Vector3(24f, 0f, 21f), new Vector3(16.5f, 0f, 26f), new Vector3(31f, 0f, 14f) };
            for (int i = 0; i < bales.Length; i++)
                furn.Add(pal, i < 5 ? bale : wrap, null, bales[i], R(0, 180), R(0.95f, 1.05f));
            for (int i = 0; i < 4; i++)    // stacked bales by the barn
                furn.Add(pal, bale, null, new Vector3(-62.5f, i < 3 ? 0f : 1.4f, 110f + (i < 3 ? i * 1.3f : 1.3f)), 0f, 1f);
            Mesh fruit = CarArtProp("FruitTree"), fruit1 = CarArtProp("FruitTree_Far");
            for (int i = 0; i < 8; i++)
                veg.Add(pal, fruit, fruit1, new Vector3(-48f - (i % 4) * 5.5f + R(-0.6f, 0.6f), 0f, 104f + (i / 4) * 6f + R(-0.6f, 0.6f)), R(0, 360), R(0.9f, 1.2f));
            Mesh poplar = CarArtProp("Poplar"), poplar1 = CarArtProp("Poplar_Far");
            for (float x = RoadLeft - 7f; x > -42f; x -= 7f)
                for (int s = -1; s <= 1; s += 2)
                    veg.Add(pal, poplar, poplar1, new Vector3(x + R(-0.5f, 0.5f), 0f, CarTrackZ + s * 3.2f), R(0, 360), R(0.95f, 1.2f));
        }

        // ------------------------------------------------------------------ hills, forests

        static void BuildCarBackdrop(Material pal, CarArtScatter veg, CarArtScatter far)
        {
            var rnd = new System.Random(99);
            Func<float, float, float> R = (a, c) => a + (float)rnd.NextDouble() * (c - a);
            Mesh hillA = CarArtProp("HillA"), hillB = CarArtProp("HillB"), hillFar = CarArtProp("HillFar"), clump = CarArtProp("TreeClump");
            for (int i = 0; i < 20; i++)
            {
                float a = i * Mathf.PI * 2f / 20f + R(-0.1f, 0.1f), d = R(190f, 250f);
                Vector3 p = new Vector3(Mathf.Cos(a) * d, -1f, Mathf.Sin(a) * d);
                Vector3 s = new Vector3(R(45f, 80f), R(14f, 30f), R(40f, 65f));
                far.Add(pal, i % 2 == 0 ? hillA : hillB, null, p, Quaternion.Euler(0f, R(0, 360), 0f), s);
                if (rnd.NextDouble() < 0.55)
                    far.Add(pal, clump, null, p + new Vector3(R(-0.2f, 0.2f) * s.x, s.y * 0.82f, R(-0.2f, 0.2f) * s.z), Quaternion.Euler(0f, R(0, 360), 0f), Vector3.one * R(1.6f, 2.6f));
            }
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI * 2f / 12f + R(-0.15f, 0.15f), d = R(300f, 360f);
                far.Add(pal, hillFar, null, new Vector3(Mathf.Cos(a) * d, -2f, Mathf.Sin(a) * d), Quaternion.Euler(0f, R(0, 360), 0f), new Vector3(R(100f, 150f), R(35f, 60f), R(80f, 120f)));
            }
            // pine woods + loose trees on the field horizon
            Mesh pine = CarArtProp("Pine"), pine1 = CarArtProp("Pine_Far");
            Mesh[] trees = { CarArtProp("TreeA"), CarArtProp("TreeB"), CarArtProp("TreeC") };
            Mesh[] trees1 = { CarArtProp("TreeA_Far"), CarArtProp("TreeB_Far"), CarArtProp("TreeC_Far") };
            for (int w = 0; w < 9; w++)
            {
                float a = w * Mathf.PI * 2f / 9f + 0.3f, d = R(150f, 175f);
                Vector2 c = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                int n = rnd.Next(14, 26);
                for (int k = 0; k < n; k++)
                {
                    Vector2 p = c + new Vector2(R(-14f, 14f), R(-14f, 14f));
                    if (rnd.NextDouble() < 0.6) veg.Add(pal, pine, pine1, new Vector3(p.x, 0f, p.y), R(0, 360), R(1.6f, 2.6f));
                    else { int t = rnd.Next(3); veg.Add(pal, trees[t], trees1[t], new Vector3(p.x, 0f, p.y), R(0, 360), R(1.4f, 2.0f)); }
                }
            }
        }

        // ------------------------------------------------------------------ the car (seat for the NPC)

        static void BuildCarSeat(Transform props)
        {
            var car = new GameObject("Car");
            car.transform.SetParent(props, false);
            car.transform.position = CarRear;

            var pal = CarArtPaletteMat();
            var glass = WaterMat("CarGlass", "#2B3B4B", 0.5f, 0.95f);
            var tail = GlowLE("CarTailLight", "#D62828", 0.5f);
            var amber = GlowLE("CarHazard", "#FFA41B", 0.9f);
            var dec = CarArtDecalMat();

            var model = new GameObject("Model").transform;
            model.SetParent(car.transform, false);
            var lods = new List<Renderer>[3];
            for (int lod = 0; lod < 3; lod++)
            {
                lods[lod] = new List<Renderer>();
                string[] parts = { "CarBody", "CarGlass", "CarTail", "CarHazard" };
                Material[] pm = { pal, glass, tail, amber };
                for (int i = 0; i < parts.Length; i++)
                {
                    var mesh = CarArtMesh(CarArtModelCar, parts[i] + "_LOD" + lod);
                    if (mesh == null) continue;
                    var go = MeshObj(parts[i] + "_LOD" + lod, mesh, model, Vector3.zero, Vector3.one, pm[i], Quaternion.identity, i == 0 && lod < 2);
                    lods[lod].Add(go.GetComponent<Renderer>());
                }
            }
            var plateMesh = CarArtMesh(CarArtModelCar, "CarPlate_LOD0");
            if (plateMesh != null)
            {
                var plate = MeshObj("Plate", plateMesh, model, Vector3.zero, Vector3.one, dec, Quaternion.identity, false).GetComponent<Renderer>();
                lods[0].Add(plate); lods[1].Add(plate);
            }
            var lg = model.gameObject.AddComponent<LODGroup>();
            lg.SetLODs(new[] { new LOD(0.5f, lods[0].ToArray()) });
            lg.RecalculateBounds();
            float k = 2f * Mathf.Tan(CarArtLodFov * 0.5f * Mathf.Deg2Rad), size = Mathf.Max(1f, lg.size);
            float bias = CarArtLodBias;   // hero car: LOD0 out to ~18 m even with the Quest quality lodBias
            lg.SetLODs(new[] { new LOD(size * bias / (k * 18f), lods[0].ToArray()), new LOD(size * bias / (k * 45f), lods[1].ToArray()), new LOD(size * bias / (k * 160f), lods[2].ToArray()) });
            lg.fadeMode = LODFadeMode.None;

            var bag = CarArtMesh(CarArtModelCar, "CarBag");
            if (bag != null) MeshObj("Bag", bag, car.transform, new Vector3(-0.48f, 0.56f, 0.75f), Vector3.one, pal, Quaternion.Euler(0, 12, 0), true);
            var spare = CarArtMesh(CarArtModelCar, "CarSpare");
            if (spare != null) MeshObj("SpareTyre", spare, car.transform, Vector3.zero, Vector3.one, pal, Quaternion.identity, true);

            foreach (var t in car.GetComponentsInChildren<Transform>())
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
            // hazard lights blink (1.5 Hz emission); a blinking renderer must stay out of the static batch
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>())
            {
                if (r.sharedMaterial == null || r.sharedMaterial != amber) continue;
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, 0);
                r.gameObject.AddComponent<HazardBlink>().frequency = 1.5f;
            }

            var cols = new GameObject("Colliders").transform;
            cols.SetParent(car.transform, false);
            StaticCollider(cols, "Bumper", new Vector3(0f, 0.36f, 0.07f), new Vector3(1.76f, 0.28f, 0.14f));
            StaticCollider(cols, "TrunkFloor", new Vector3(0f, 0.3f, 0.575f), new Vector3(1.76f, 0.28f, 0.85f));
            StaticCollider(cols, "WallL", new Vector3(-0.82f, 0.63f, 0.575f), new Vector3(0.12f, 0.42f, 0.85f));
            StaticCollider(cols, "WallR", new Vector3(0.82f, 0.63f, 0.575f), new Vector3(0.12f, 0.42f, 0.85f));
            StaticCollider(cols, "SeatBack", new Vector3(0f, 0.7f, 1.02f), new Vector3(1.5f, 0.56f, 0.12f));
            StaticCollider(cols, "Body", new Vector3(0f, 0.56f, 2.78f), new Vector3(1.76f, 0.68f, 3.3f));
            StaticCollider(cols, "Cabin", new Vector3(0f, 1.17f, 1.85f), new Vector3(1.5f, 0.5f, 1.9f));
            StaticCollider(cols, "Roof", new Vector3(0f, 1.43f, 1.45f), new Vector3(1.52f, 0.06f, 2.4f));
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
