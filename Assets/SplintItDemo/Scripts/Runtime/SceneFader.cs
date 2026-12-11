using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SplintIt
{
    /// <summary>VR-safe scene transitions: fade to black around the head, show the SplintIt logo while the next scene
    /// loads asynchronously, then fade back in once the new XR rig is tracking. The overlay is an inside-out sphere
    /// (SplintIt/MenuFade, ZTest Always, Overlay queue) that follows the active camera, so it covers both eyes at any
    /// FOV and nothing in the scene can draw over it. One persistent instance (DontDestroyOnLoad), created on demand.
    /// No per-frame allocations: the coroutine allocations happen once per transition.</summary>
    [DefaultExecutionOrder(-200)]
    public class SceneFader : MonoBehaviour
    {
        public const string FadeMaterialResource = "SplintItFade";
        public const string LogoMaterialResource = "SplintItLoadingLogo";

        public static SceneFader Instance { get; private set; }

        /// <summary>Raised just before the fade-out starts (target scene name). Menus fade their music here.</summary>
        public static event Action<string> TransitionStarted;

        [Tooltip("Seconds for the fade to / from black (unscaled time).")]
        public float fadeSeconds = 0.45f;
        [Tooltip("Minimum seconds the loading logo stays up, so very fast loads do not flash.")]
        public float minHoldSeconds = 0.6f;

        public bool Busy { get; private set; }
        /// <summary>0 = scene fully visible, 1 = fully black.</summary>
        public float Alpha { get; private set; }

        Transform root;
        MeshRenderer sphereRenderer, logoRenderer;
        Material sphereMat, logoMat;
        Transform followed;
        Color sphereColor = Color.black;
        Color logoColor = Color.white;
        float logoAlpha;
        static readonly int ColorId = Shader.PropertyToID("_Color");

        public static SceneFader Ensure()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("SplintIt_SceneFader");
            DontDestroyOnLoad(go);
            return go.AddComponent<SceneFader>();
        }

        /// <summary>Fade out, load <paramref name="scene"/> asynchronously, fade in. Ignored while a transition runs.</summary>
        public static bool LoadScene(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return false;
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogWarning("[SplintIt] Scene '" + scene + "' is not in Build Settings.");
                return false;
            }
            var f = Ensure();
            if (f.Busy) return false;
            f.StartCoroutine(f.Transition(scene));
            return true;
        }

        /// <summary>Start the scene black and fade in (used by the main menu at boot).</summary>
        public static void FadeFromBlack(float delay = 0.15f)
        {
            var f = Ensure();
            if (f.Busy) return;
            f.StartCoroutine(f.FadeInRoutine(delay, 1f));
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            BuildOverlay();
            SetAlpha(0f, 0f);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Application.onBeforeRender -= Follow;
            if (sphereMat != null) Destroy(sphereMat);
            if (logoMat != null) Destroy(logoMat);
        }

        void OnEnable() { Application.onBeforeRender += Follow; }
        void OnDisable() { Application.onBeforeRender -= Follow; }

        void LateUpdate() { Follow(); }

        void Follow()
        {
            if (Alpha <= 0f && logoAlpha <= 0f) return;
            if (followed == null)
            {
                var cam = Camera.main;
                if (cam == null) return;
                followed = cam.transform;
            }
            root.SetPositionAndRotation(followed.position, followed.rotation);
        }

        IEnumerator Transition(string scene)
        {
            Busy = true;
            var started = TransitionStarted;
            if (started != null) started(scene);
            Time.timeScale = 1f;
            followed = null;
            yield return Fade(0f, 1f, fadeSeconds, 0f);

            // logo in while black
            float t = 0f;
            while (t < 0.25f) { t += Time.unscaledDeltaTime; SetAlpha(1f, Mathf.Clamp01(t / 0.25f)); yield return null; }

            float holdUntil = Time.unscaledTime + minHoldSeconds;
            var op = SceneManager.LoadSceneAsync(scene);
            if (op == null) { Busy = false; yield return Fade(1f, 0f, fadeSeconds, 0f); yield break; }
            while (!op.isDone)
            {
                SetAlpha(1f, 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 3f));
                yield return null;
            }
            followed = null;
            while (Time.unscaledTime < holdUntil)
            {
                SetAlpha(1f, 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 3f));
                yield return null;
            }
            // let the new rig start tracking (and ComfortSettings / recentre settle) before revealing it
            yield return null;
            yield return null;
            t = 0f;
            float l0 = logoAlpha;
            while (t < 0.2f) { t += Time.unscaledDeltaTime; SetAlpha(1f, Mathf.Lerp(l0, 0f, Mathf.Clamp01(t / 0.2f))); yield return null; }
            yield return Fade(1f, 0f, fadeSeconds, 0f);
            Busy = false;
        }

        IEnumerator FadeInRoutine(float delay, float from)
        {
            Busy = true;
            followed = null;
            SetAlpha(from, 0f);
            float t = 0f;
            while (t < delay) { t += Time.unscaledDeltaTime; Follow(); yield return null; }
            yield return Fade(from, 0f, fadeSeconds * 1.6f, 0f);
            Busy = false;
        }

        IEnumerator Fade(float from, float to, float seconds, float logo)
        {
            float t = 0f;
            while (t < seconds)
            {
                t += Time.unscaledDeltaTime;
                float k = seconds > 0f ? Mathf.Clamp01(t / seconds) : 1f;
                k = k * k * (3f - 2f * k);
                SetAlpha(Mathf.Lerp(from, to, k), logo);
                yield return null;
            }
            SetAlpha(to, logo);
        }

        void SetAlpha(float a, float logo)
        {
            Alpha = a;
            logoAlpha = logo;
            if (sphereRenderer != null)
            {
                sphereRenderer.enabled = a > 0.001f;
                sphereColor.a = a;
                sphereMat.SetColor(ColorId, sphereColor);
            }
            if (logoRenderer != null)
            {
                logoRenderer.enabled = logo > 0.001f;
                logoColor.a = logo;
                logoMat.SetColor(ColorId, logoColor);
            }
            Follow();
        }

        // ------------------------------------------------------------------ overlay geometry

        void BuildOverlay()
        {
            root = new GameObject("FadeOverlay").transform;
            root.SetParent(transform, false);

            var baseMat = Resources.Load<Material>(FadeMaterialResource);
            Shader shader = baseMat != null ? baseMat.shader : Shader.Find("SplintIt/MenuFade");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            sphereMat = baseMat != null ? new Material(baseMat) : new Material(shader);
            sphereMat.renderQueue = 5000;

            var sphere = new GameObject("FadeSphere");
            sphere.transform.SetParent(root, false);
            sphere.AddComponent<MeshFilter>().sharedMesh = SphereMesh(0.35f, 12, 16);
            sphereRenderer = sphere.AddComponent<MeshRenderer>();
            sphereRenderer.sharedMaterial = sphereMat;
            Quiet(sphereRenderer);

            var logoBase = Resources.Load<Material>(LogoMaterialResource);
            if (logoBase != null)
            {
                logoMat = new Material(logoBase);
                logoMat.renderQueue = 5001;
                var logo = new GameObject("LoadingLogo");
                logo.transform.SetParent(root, false);
                logo.transform.localPosition = new Vector3(0f, 0.02f, 0.3f);
                Texture tex = logoMat.mainTexture;
                float aspect = tex != null && tex.height > 0 ? tex.width / (float)tex.height : 3.33f;
                logo.transform.localScale = new Vector3(0.2f, 0.2f / aspect, 1f);
                logo.AddComponent<MeshFilter>().sharedMesh = QuadMesh();
                logoRenderer = logo.AddComponent<MeshRenderer>();
                logoRenderer.sharedMaterial = logoMat;
                Quiet(logoRenderer);
            }
        }

        static void Quiet(MeshRenderer r)
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.allowOcclusionWhenDynamic = false;
            r.enabled = false;
        }

        static Mesh QuadMesh()
        {
            var m = new Mesh { name = "FadeQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return m;
        }

        static Mesh SphereMesh(float r, int rings, int segs)
        {
            var v = new Vector3[(rings + 1) * (segs + 1)];
            var uv = new Vector2[v.Length];
            for (int i = 0; i <= rings; i++)
                for (int j = 0; j <= segs; j++)
                {
                    float th = Mathf.PI * i / rings, ph = 2f * Mathf.PI * j / segs;
                    v[i * (segs + 1) + j] = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph)) * r;
                    uv[i * (segs + 1) + j] = new Vector2(j / (float)segs, i / (float)rings);
                }
            var tris = new int[rings * segs * 6];
            int k = 0;
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < segs; j++)
                {
                    int a = i * (segs + 1) + j, b = a + segs + 1;
                    tris[k++] = a; tris[k++] = b; tris[k++] = a + 1;
                    tris[k++] = a + 1; tris[k++] = b; tris[k++] = b + 1;
                }
            var m = new Mesh { name = "FadeSphere" };
            m.vertices = v; m.uv = uv; m.triangles = tris;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);   // never frustum-culled
            return m;
        }
    }
}
