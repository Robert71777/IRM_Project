using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace SplintIt
{
    /// <summary>Per-camera / per-device render tuning, applied at runtime so the same scenes serve PC and Quest.
    ///  - All platforms: clamp near/far (fewer depth-precision artefacts on distant hills and mountains).
    ///  - Mobile (Quest): post-processing off on the camera, tighter near/far, URP shadow distance ~8 m,
    ///    directional light shadows Hard.
    ///  - XR: fixed foveated rendering (gaze allowed), 90 Hz on Quest 3-class devices when the runtime offers it,
    ///    physics step = display refresh, capped maximumDeltaTime.
    /// URP and Meta-specific APIs are reached by reflection because the runtime assembly does not reference
    /// those packages; every step degrades to "leave as is" when an API is missing.
    /// The builder adds this to the scenario cameras; a bootstrap also adds it to the main camera of any other
    /// scene (e.g. the tutorial).</summary>
    [DefaultExecutionOrder(-200)]
    public class QuestRenderTuning : MonoBehaviour
    {
        [Header("Clip planes")]
        public float nearClip = 0.02f;
        public float farClip = 600f;
        public float mobileNearClip = 0.03f;
        public float mobileFarClip = 500f;

        [Header("Mobile (Quest)")]
        public bool disablePostOnMobile = true;
        public float mobileShadowDistance = 8f;
        public bool hardShadowsOnMobile = true;

        [Header("XR display")]
        [Range(0f, 1f)] public float foveationLevel = 0.75f;
        public float preferredRefreshRate = 90f;
        public float maximumDeltaTime = 0.05f;

        static bool displayConfigured;
        static bool loggedRefresh;

        Camera cam;

        // -------------------------------------------------------------- bootstrap for scenes the builder did not touch

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsureOnMainCamera();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            displayConfigured = false;
            loggedRefresh = false;
        }

        static void OnSceneLoaded(Scene s, LoadSceneMode m) { EnsureOnMainCamera(); }

        static void EnsureOnMainCamera()
        {
            var c = Camera.main;
            if (c != null && c.GetComponent<QuestRenderTuning>() == null) c.gameObject.AddComponent<QuestRenderTuning>();
        }

        // -------------------------------------------------------------- per camera

        void Start()
        {
            cam = GetComponent<Camera>();
            if (cam == null) cam = Camera.main;
            bool mobile = Application.isMobilePlatform;
            ApplyClipPlanes(mobile);
            if (mobile)
            {
                if (disablePostOnMobile) DisablePost();
                ApplyMobileShadows();
            }
            Time.maximumDeltaTime = maximumDeltaTime;
            if (!displayConfigured) StartCoroutine(ConfigureDisplay());
        }

        void ApplyClipPlanes(bool mobile)
        {
            if (cam == null) return;
            if (mobile)
            {
                cam.nearClipPlane = mobileNearClip;
                cam.farClipPlane = mobileFarClip;
            }
            else
            {
                cam.nearClipPlane = Mathf.Max(cam.nearClipPlane, nearClip);
                cam.farClipPlane = Mathf.Clamp(cam.farClipPlane, cam.nearClipPlane + 1f, farClip);
            }
        }

        void DisablePost()
        {
            if (cam == null) return;
            var dataType = Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
            if (dataType != null)
            {
                var data = cam.GetComponent(dataType);
                var prop = dataType.GetProperty("renderPostProcessing", BindingFlags.Public | BindingFlags.Instance);
                if (data != null && prop != null && prop.CanWrite)
                {
                    prop.SetValue(data, false);
                    return;
                }
            }
            // fallback: switch the global volumes off so the post stack has nothing to do
            var volType = Type.GetType("UnityEngine.Rendering.Volume, Unity.RenderPipelines.Core.Runtime");
            if (volType == null) return;
            foreach (var v in FindObjectsByType(volType, FindObjectsSortMode.None))
                if (v is Behaviour b) b.enabled = false;
        }

        void ApplyMobileShadows()
        {
            // Only on device: in the editor this would write into the URP asset on disk.
            if (!Application.isEditor)
            {
                var rp = GraphicsSettings.currentRenderPipeline;
                if (rp != null)
                {
                    var p = rp.GetType().GetProperty("shadowDistance", BindingFlags.Public | BindingFlags.Instance);
                    if (p != null && p.CanWrite && p.PropertyType == typeof(float))
                    {
                        float current = (float)p.GetValue(rp);
                        if (current > mobileShadowDistance) p.SetValue(rp, mobileShadowDistance);
                    }
                }
            }
            if (!hardShadowsOnMobile) return;
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional && l.shadows == LightShadows.Soft) l.shadows = LightShadows.Hard;
        }

        // -------------------------------------------------------------- XR display (once per app)

        IEnumerator ConfigureDisplay()
        {
            // wait for the XR display to come up (it may start a few frames after the first scene)
            XRDisplaySubsystem display = null;
            var list = new List<XRDisplaySubsystem>();
            for (int i = 0; i < 60 && display == null; i++)
            {
                SubsystemManager.GetSubsystems(list);
                foreach (var d in list) if (d != null && d.running) { display = d; break; }
                if (display == null) yield return null;
            }
            if (display == null) yield break;
            displayConfigured = true;

            display.foveatedRenderingLevel = foveationLevel;
            display.foveatedRenderingFlags = XRDisplaySubsystem.FoveatedRenderingFlags.GazeAllowed;

            if (IsQuest3Class()) TryRequestRefreshRate(display, preferredRefreshRate);

            // the runtime switches rate asynchronously: follow it for a few seconds
            float lastApplied = -1f;
            for (int i = 0; i < 10; i++)
            {
                if (display.TryGetDisplayRefreshRate(out float hz) && hz >= 50f && hz <= 144f && !Mathf.Approximately(hz, lastApplied))
                {
                    lastApplied = hz;
                    Time.fixedDeltaTime = 1f / hz;
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }

        static bool IsQuest3Class()
        {
            if (!Application.isMobilePlatform) return false;
            string model = SystemInfo.deviceModel ?? "";
            string gpu = SystemInfo.graphicsDeviceName ?? "";
            if (model.IndexOf("Quest 3", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (model.IndexOf("Quest Pro", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            // Quest 3 / 3S: Snapdragon XR2 Gen 2 (Adreno 740); Quest 2: Adreno 650
            return gpu.IndexOf("Adreno (TM) 74", StringComparison.OrdinalIgnoreCase) >= 0
                || gpu.IndexOf("Adreno (TM) 75", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Uses whichever Meta refresh-rate API is installed (Unity OpenXR: Meta, or the Oculus XR
        /// plugin). Only requests a rate the runtime lists as supported; otherwise stays at the default 72 Hz.</summary>
        static void TryRequestRefreshRate(XRDisplaySubsystem display, float hz)
        {
            try
            {
                var meta = Type.GetType("UnityEngine.XR.OpenXR.Features.Meta.DisplayUtilities, Unity.XR.MetaOpenXR");
                if (meta != null)
                {
                    var getRates = meta.GetMethod("TryGetSupportedDisplayRefreshRates", BindingFlags.Public | BindingFlags.Static);
                    var request = meta.GetMethod("TryRequestDisplayRefreshRate", BindingFlags.Public | BindingFlags.Static);
                    if (getRates != null && request != null)
                    {
                        var rates = new List<float>();
                        bool ok = (bool)getRates.Invoke(null, new object[] { display, rates });
                        if (ok && Contains(rates, hz)) request.Invoke(null, new object[] { display, hz });
                        return;
                    }
                }
                var oculus = Type.GetType("Unity.XR.Oculus.Performance, Unity.XR.Oculus");
                if (oculus != null)
                {
                    var getRates = oculus.GetMethod("TryGetAvailableDisplayRefreshRates", BindingFlags.Public | BindingFlags.Static);
                    var set = oculus.GetMethod("TrySetDisplayRefreshRate", BindingFlags.Public | BindingFlags.Static);
                    if (getRates != null && set != null)
                    {
                        var args = new object[] { null };
                        bool ok = (bool)getRates.Invoke(null, args);
                        if (ok && args[0] is float[] arr && Contains(arr, hz)) set.Invoke(null, new object[] { hz });
                        return;
                    }
                }
                if (!loggedRefresh)
                {
                    loggedRefresh = true;
                    Debug.Log("[SplintIt] No Meta refresh-rate API found (install com.unity.xr.meta-openxr for 90 Hz); staying at the runtime default.");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SplintIt] Refresh-rate request failed: " + e.Message);
            }
        }

        static bool Contains(IList<float> rates, float hz)
        {
            for (int i = 0; i < rates.Count; i++) if (Mathf.Abs(rates[i] - hz) < 0.5f) return true;
            return false;
        }
    }
}
