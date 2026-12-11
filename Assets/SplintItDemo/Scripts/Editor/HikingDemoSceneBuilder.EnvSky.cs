using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        const string EnvRenderDir = Root + "/Rendering";
        const float SunPitch = 36f;
        const float SunYaw = -32f;
        const string SkyTopHex = "#6E9ED3";
        const string SkyHorizonHex = "#D7E3E2";
        const string SkyBelowHex = "#B9C6AE";
        const string SunHex = "#FFE6C4";

        static Material BuildSkyMaterial(Vector3 sunForward)
        {
            Folder(EnvRenderDir);
            var shader = Shader.Find("SplintIt/StylizedSky");
            bool custom = shader != null;
            if (!custom) shader = Shader.Find("Skybox/Procedural");
            if (shader == null) return null;
            string path = EnvRenderDir + "/M_Sky.mat";
            var sky = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (sky == null) { sky = new Material(shader); AssetDatabase.CreateAsset(sky, path); }
            sky.shader = shader;
            if (custom)
            {
                sky.SetColor("_TopColor", H(SkyTopHex));
                sky.SetColor("_HorizonColor", H(SkyHorizonHex));
                sky.SetColor("_BottomColor", H(SkyBelowHex));
                sky.SetColor("_SunColor", H("#FFE2B8"));
                sky.SetVector("_SunDir", -sunForward);
                sky.SetFloat("_SunSize", 0.0035f);
                sky.SetFloat("_GlowStrength", 0.3f);
                sky.SetFloat("_HorizonPower", 0.55f);
                sky.SetFloat("_BottomBlend", 10f);
            }
            else
            {
                sky.SetColor("_SkyTint", H("#8DB4E2"));
                sky.SetColor("_GroundColor", H(SkyBelowHex));
                sky.SetFloat("_Exposure", 1.1f);
                sky.SetFloat("_AtmosphereThickness", 0.75f);
            }
            EditorUtility.SetDirty(sky);
            return sky;
        }

        // ------------------------------------------------------------------ hiking look (sky, sun, ambient, fog)

        /// <summary>Hiking-only lighting pass, run after the shared BuildLighting: warm late-morning sun, warm-bounce
        /// trilight ambient, hazy horizon fog for aerial perspective on the mountain layers, and its own sky material
        /// (M_SkyHiking, so the shared M_Sky used by Park / Car / Tutorial is untouched).</summary>
        static void ApplyHikingLook(Transform env)
        {
            var sun = RenderSettings.sun;
            if (sun != null)
            {
                sun.color = H("#FFE1B3");
                sun.intensity = 1.4f;
                sun.shadowStrength = 0.75f;
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = H("#A3C6EC");
            RenderSettings.ambientEquatorColor = H("#D6CBA6");
            RenderSettings.ambientGroundColor = H("#6E7A4C");
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = H("#BFD5E6");
            RenderSettings.fogStartDistance = 35f;
            RenderSettings.fogEndDistance = 620f;

            var shader = Shader.Find("SplintIt/StylizedSky");
            if (shader == null || sun == null) return;
            Folder(HikeMatDir);
            string path = HikeMatDir + "/M_SkyHiking.mat";
            var sky = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (sky == null) { sky = new Material(shader); AssetDatabase.CreateAsset(sky, path); }
            sky.shader = shader;
            sky.SetColor("_TopColor", H("#3A83DA"));
            sky.SetColor("_HorizonColor", H("#CFE2F1"));
            sky.SetColor("_BottomColor", H("#A9BBA0"));
            sky.SetColor("_SunColor", H("#FFE4B8"));
            sky.SetVector("_SunDir", -sun.transform.forward);
            sky.SetFloat("_SunSize", 0.004f);
            sky.SetFloat("_GlowStrength", 0.38f);
            sky.SetFloat("_HorizonPower", 0.42f);
            sky.SetFloat("_BottomBlend", 10f);
            EditorUtility.SetDirty(sky);
            RenderSettings.skybox = sky;
        }

        // ------------------------------------------------------------------ distant mountain layers

        static Texture2D HikeMountainGradient()
        {
            // 4 columns (one per ridge layer) x 64 rows (v = height / layer max). Layer colours fall off toward the
            // horizon haze; the farthest layer gets snow above ~78 % of its height.
            Folder(HikeTex);
            string path = HikeTex + "/T_HikeMountainGradient.png";
            const int W = 4 * 8, Hh = 64;
            string[,] cols =
            {
                { "#2F5640", "#4C7A55" },      // forested foothills
                { "#4E7577", "#7FA1A6" },      // blue-green ridges
                { "#5F7EA6", "#8EA7C9" },      // far blue range
                { "#7E95B8", "#A9BAD4" },      // farthest
            };
            var px = new Color32[W * Hh];
            for (int y = 0; y < Hh; y++)
            {
                float t = y / (Hh - 1f);
                for (int x = 0; x < W; x++)
                {
                    int layer = x / 8;
                    Color c = Color.Lerp(H(cols[layer, 0]), H(cols[layer, 1]), Mathf.Pow(t, 0.8f));
                    if (layer >= 2) c = Color.Lerp(c, H("#F4F7FB"), Smooth(0.8f, 0.86f, t));
                    px[y * W + x] = c;
                }
            }
            var tex = new Texture2D(W, Hh, TextureFormat.RGB24, false);
            tex.SetPixels32(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null)
            {
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.filterMode = FilterMode.Bilinear;
                imp.mipmapEnabled = false;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Three layered 360-degree ridge rings (foothills, blue ridges, snowy range) in ONE mesh / material.
        /// Each ring has a base, a mid row pushed in/out by noise (faceted slopes catch the sun) and a ridge row;
        /// UV v = height / layer max picks the colour from the gradient atlas, linear fog adds the aerial haze.</summary>
        static void BuildHikingMountains(Transform env)
        {
            var sh = HikeShader("SplintIt/HikingPalette");
            var m = HikeMaterial("M_HikeMountains", sh ?? LitShader);
            HikeSetBaseMap(m, HikeMountainGradient(), Color.white);
            if (sh != null)
            {
                m.SetFloat("_WindStrength", 0f);
                m.SetFloat("_Wrap", 0.65f);
                m.SetColor("_ShadowTint", H("#D5DEF0"));
            }
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            // radius, min height, max height, noise frequency, layer column, seed
            HikeRidgeRing(v, uv, t, 112f, 8f, 26f, 2.2f, 0, 11);
            HikeRidgeRing(v, uv, t, 205f, 22f, 62f, 1.6f, 1, 23);
            HikeRidgeRing(v, uv, t, 330f, 45f, 125f, 1.25f, 2, 37);
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Save("HikeMountains", mesh);
            MeshObj("MountainRidges", mesh, env, Vector3.zero, Vector3.one, m, Quaternion.identity, false);
        }

        static void HikeRidgeRing(List<Vector3> v, List<Vector2> uv, List<int> t, float radius, float hMin, float hMax, float freq, int layer, int seed)
        {
            const int Seg = 200;
            float u = (layer * 8 + 4) / 32f;
            int start = v.Count;
            for (int i = 0; i <= Seg; i++)
            {
                float a = i * Mathf.PI * 2f / Seg;
                float cx = Mathf.Cos(a), cz = Mathf.Sin(a);
                // seamless noise around the ring; ridged (1-|2n-1|) for sharper peaks; taller toward +Z (the view)
                float n1 = Mathf.PerlinNoise(seed + cx * freq + 10f, seed * 0.7f + cz * freq + 10f);
                float n2 = Mathf.PerlinNoise(seed * 1.3f + cx * freq * 3.1f + 50f, seed + cz * freq * 3.1f + 50f);
                float ridged = 1f - Mathf.Abs(n1 * 2f - 1f);
                float h = Mathf.Lerp(hMin, hMax, Mathf.Clamp01(ridged * 0.75f + n2 * 0.35f));
                h *= 0.85f + 0.25f * Mathf.Max(0f, cz);
                int wi = i % Seg;                       // the closing column reuses column 0 (no seam crack)
                float wob = (Mathf.PerlinNoise(seed + wi * 0.37f, 3.1f) - 0.5f) * radius * 0.06f;
                float midIn = (Mathf.PerlinNoise(seed + wi * 0.61f, 8.7f) - 0.5f) * radius * 0.09f;
                Vector3 dir = new Vector3(cx, 0f, cz);
                v.Add(dir * (radius + 30f) + Vector3.down * 18f);
                v.Add(dir * (radius + midIn + 12f) + Vector3.up * (h * 0.45f));
                v.Add(dir * (radius + wob) + Vector3.up * h);
                uv.Add(new Vector2(u, 0.02f));
                uv.Add(new Vector2(u, Mathf.Clamp01(h * 0.45f / hMax)));
                uv.Add(new Vector2(u, Mathf.Clamp01(h / hMax)));
            }
            for (int i = 0; i < Seg; i++)
            {
                int a = start + i * 3, b = a + 3;
                for (int r = 0; r < 2; r++)
                {
                    // faces point toward the centre (the player)
                    t.Add(a + r); t.Add(b + r); t.Add(a + r + 1);
                    t.Add(a + r + 1); t.Add(b + r); t.Add(b + r + 1);
                }
            }
        }

        static void KeepEnvironmentName(Transform env)
        {
            if (env != null) env.name = "Environment";
        }

        static void BuildPostVolume(Transform env)
        {
            BuildPostVolume(env, "HikingDemoPost", 6f, 6f);
        }

        static void BuildPostVolume(Transform env, string profileName, float temperature, float saturation)
        {
            var volType = Type.GetType("UnityEngine.Rendering.Volume, Unity.RenderPipelines.Core.Runtime");
            var profType = Type.GetType("UnityEngine.Rendering.VolumeProfile, Unity.RenderPipelines.Core.Runtime");
            if (volType == null || profType == null) return;
            if (Type.GetType("UnityEngine.Rendering.Universal.Tonemapping, Unity.RenderPipelines.Universal.Runtime") == null) return;

            Folder(EnvRenderDir);
            string path = EnvRenderDir + "/" + profileName + ".asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance(profType);
            AssetDatabase.CreateAsset(profile, path);

            var tone = AddVolumeEffect(profile, "Tonemapping");
            SetVolumeParam(tone, "mode", 1);

            var bloom = AddVolumeEffect(profile, "Bloom");
            SetVolumeParam(bloom, "threshold", 1.05f);
            SetVolumeParam(bloom, "intensity", 0.22f);
            SetVolumeParam(bloom, "scatter", 0.55f);
            SetVolumeParam(bloom, "highQualityFiltering", false);

            var col = AddVolumeEffect(profile, "ColorAdjustments");
            SetVolumeParam(col, "postExposure", 0.15f);
            SetVolumeParam(col, "contrast", 10f);
            SetVolumeParam(col, "saturation", saturation);
            SetVolumeParam(col, "colorFilter", H("#FFF8EE"));

            var wb = AddVolumeEffect(profile, "WhiteBalance");
            SetVolumeParam(wb, "temperature", temperature);
            SetVolumeParam(wb, "tint", 2f);

            var vig = AddVolumeEffect(profile, "Vignette");
            SetVolumeParam(vig, "intensity", 0.12f);
            SetVolumeParam(vig, "smoothness", 0.45f);

            EditorUtility.SetDirty(profile);

            var go = new GameObject("PostProcessVolume");
            go.transform.SetParent(env, false);
            var vol = go.AddComponent(volType);
            var isGlobal = volType.GetProperty("isGlobal");
            if (isGlobal != null) isGlobal.SetValue(vol, true);
            var shared = volType.GetField("sharedProfile");
            if (shared != null) shared.SetValue(vol, profile);
        }

        static void EnableCameraPost()
        {
            var cam = Camera.main;
            if (cam == null) cam = UnityEngine.Object.FindAnyObjectByType<Camera>();
            if (cam == null) return;
            var dataType = Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
            if (dataType == null) return;
            var data = cam.GetComponent(dataType);
            if (data == null) data = cam.gameObject.AddComponent(dataType);
            var prop = dataType.GetProperty("renderPostProcessing");
            if (prop != null) prop.SetValue(data, true);
            EditorUtility.SetDirty(data);
        }

        static ScriptableObject AddVolumeEffect(ScriptableObject profile, string effect)
        {
            var t = Type.GetType("UnityEngine.Rendering.Universal." + effect + ", Unity.RenderPipelines.Universal.Runtime");
            if (t == null) return null;
            var add = profile.GetType().GetMethod("Add", new[] { typeof(Type), typeof(bool) });
            var comp = add.Invoke(profile, new object[] { t, false }) as ScriptableObject;
            if (comp == null) return null;
            comp.name = effect;
            comp.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(comp, profile);
            return comp;
        }

        static void SetVolumeParam(ScriptableObject comp, string field, object value)
        {
            if (comp == null) return;
            var f = comp.GetType().GetField(field);
            if (f == null) return;
            var param = f.GetValue(comp);
            if (param == null) return;
            var valueProp = param.GetType().GetProperty("value");
            if (valueProp == null) return;
            var target = valueProp.PropertyType;
            object v = target.IsEnum ? Enum.ToObject(target, value) : Convert.ChangeType(value, target);
            valueProp.SetValue(param, v);
            var ov = param.GetType().GetProperty("overrideState");
            if (ov != null) ov.SetValue(param, true);
        }
    }
}
