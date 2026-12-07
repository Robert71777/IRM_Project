using System;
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
