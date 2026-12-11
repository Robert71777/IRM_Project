using UnityEngine;

namespace SplintIt
{
    [DefaultExecutionOrder(60)]
    public class PanicEffects : MonoBehaviour
    {
        public static PanicEffects Instance { get; private set; }

        public float VignetteAlpha { get; private set; }
        public float MuffleCutoff { get; private set; } = 22000f;
        public bool HintsLimited { get; private set; }

        AudioListener listener;
        AudioLowPassFilter lowPass;
        AudioDistortionFilter distortion;
        Camera cam;
        GameObject vignette;
        Mesh vignetteMesh;
        Material vignetteMat;
        int builtLevel = -1;
        float shownAlpha, nextListenerSearch, lastBeatPhase = -1f;
        bool weLimitedHints;

        /// <summary>Alpha cap keeps a sliver of the world visible even at HIGH; queue 2999 draws the ring before
        /// transparent world-space UI (3000+) so boards and toasts stay readable through the tunnel.</summary>
        const float MaxVignetteAlpha = 0.9f;
        const int VignetteQueue = 2999;

        const int Segments = 48;

        void Awake()
        {
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (vignetteMat != null) Destroy(vignetteMat);
            if (vignetteMesh != null) Destroy(vignetteMesh);
        }

        FlowState State => AudioDirector.Instance != null ? AudioDirector.Instance.State : FlowState.Playing;

        bool InRound
        {
            get
            {
                if (AudioDirector.Instance == null || AudioDirector.Instance.Flow == null) return false;
                var s = State;
                return s == FlowState.Cutscene || s == FlowState.Playing || s == FlowState.Paused;
            }
        }

        void LateUpdate()
        {
            UpdateMuffle();
            UpdateVignette();
            UpdateHints();
            UpdateHeartHaptics();
        }

        void UpdateMuffle()
        {
            if (listener == null || !listener.isActiveAndEnabled)
            {
                if (Time.unscaledTime < nextListenerSearch) return;
                nextListenerSearch = Time.unscaledTime + 1f;
                listener = FindAnyObjectByType<AudioListener>();
                lowPass = null;
                distortion = null;
                if (listener == null) return;
            }
            int level = InRound ? PanicMode.Level(PanicEffect.Muffle) : 0;
            float target = 22000f;
            float dist = 0f;
            if (level > 0)
            {
                float beat = Beat();
                float baseCut = level == 1 ? 5200f : (level == 2 ? 2600f : 1500f);
                if (State == FlowState.Paused) baseCut = Mathf.Lerp(baseCut, 8000f, 0.5f);
                target = baseCut * (1f - 0.12f * beat);
                dist = level == 1 ? 0.04f : (level == 2 ? 0.09f : 0.16f);
            }
            MuffleCutoff = Mathf.Lerp(MuffleCutoff, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 4f));
            bool on = MuffleCutoff < 21000f;
            if (on && lowPass == null)
            {
                lowPass = listener.GetComponent<AudioLowPassFilter>();
                if (lowPass == null) lowPass = listener.gameObject.AddComponent<AudioLowPassFilter>();
                lowPass.lowpassResonanceQ = 1f;
            }
            if (on && distortion == null)
            {
                distortion = listener.GetComponent<AudioDistortionFilter>();
                if (distortion == null) distortion = listener.gameObject.AddComponent<AudioDistortionFilter>();
            }
            if (lowPass != null)
            {
                lowPass.enabled = on;
                lowPass.cutoffFrequency = MuffleCutoff;
            }
            if (distortion != null)
            {
                distortion.enabled = on && dist > 0f;
                distortion.distortionLevel = dist;
            }
        }

        float Beat()
        {
            float phase = AudioDirector.Instance != null ? AudioDirector.Instance.HeartPhase : Mathf.Repeat(Time.unscaledTime, 1f);
            float a = Mathf.Exp(-phase * 14f);
            float b = Mathf.Exp(-Mathf.Max(0f, phase - 0.28f) * 16f) * (phase >= 0.28f ? 0.6f : 0f);
            return Mathf.Clamp01(a + b);
        }

        void UpdateVignette()
        {
            int level = InRound ? PanicMode.Level(PanicEffect.Vignette) : 0;
            float target = 0f;
            if (level > 0)
            {
                float pulse = State == FlowState.Paused ? 0f : Beat();
                target = Mathf.Min(MaxVignetteAlpha, (0.78f + 0.07f * level) * (0.88f + 0.12f * pulse));
            }
            shownAlpha = Mathf.MoveTowards(shownAlpha, target, Time.unscaledDeltaTime * 1.5f);
            VignetteAlpha = shownAlpha;

            if (shownAlpha <= 0.001f)
            {
                if (vignette != null) vignette.SetActive(false);
                return;
            }
            if (!EnsureVignette()) return;
            vignette.SetActive(true);
            int geomLevel = Mathf.Max(1, level == 0 ? builtLevel : level);
            if (geomLevel != builtLevel) BuildRing(geomLevel);
            var c = new Color(1f, 1f, 1f, shownAlpha);
            vignetteMat.color = c;
        }

        bool EnsureVignette()
        {
            if (cam == null || !cam.isActiveAndEnabled)
            {
                cam = Camera.main;
                if (cam == null) return false;
                if (vignette != null) Destroy(vignette);
                vignette = null;
            }
            if (vignette != null) return true;

            vignette = new GameObject("PanicVignette");
            vignette.transform.SetParent(cam.transform, false);
            float d = Mathf.Max(cam.nearClipPlane * 2f, 0.6f);
            vignette.transform.localPosition = new Vector3(0f, 0f, d);
            vignette.transform.localRotation = Quaternion.identity;
            vignette.transform.localScale = Vector3.one * d;
            var mf = vignette.AddComponent<MeshFilter>();
            var mr = vignette.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            if (vignetteMat == null)
            {
                var lib = AudioLibrary.Get();
                Material src = lib != null ? lib.vignetteMaterial : null;
                if (src != null) vignetteMat = new Material(src);
                else
                {
                    var sh = Shader.Find("SplintIt/PanicVignette");
                    if (sh == null) sh = Shader.Find("Sprites/Default");
                    if (sh == null) return false;
                    vignetteMat = new Material(sh);
                }
                vignetteMat.renderQueue = VignetteQueue;
            }
            mr.sharedMaterial = vignetteMat;
            if (vignetteMesh == null)
            {
                vignetteMesh = new Mesh { name = "PanicVignetteRing" };
                vignetteMesh.MarkDynamic();
            }
            mf.sharedMesh = vignetteMesh;
            builtLevel = -1;
            return true;
        }

        void BuildRing(int level)
        {
            builtLevel = level;
            float inner = level == 1 ? 34f : (level == 2 ? 27f : 21f);
            float[] angles = { inner, inner + 6f, inner + 15f, 86f };
            float[] alphas = { 0f, 0.75f, 1f, 1f };
            int rings = angles.Length;
            var verts = new Vector3[Segments * rings];
            var cols = new Color[verts.Length];
            var uvs = new Vector2[verts.Length];
            for (int r = 0; r < rings; r++)
            {
                float rad = Mathf.Tan(angles[r] * Mathf.Deg2Rad);
                for (int i = 0; i < Segments; i++)
                {
                    float a = i * Mathf.PI * 2f / Segments;
                    int k = r * Segments + i;
                    verts[k] = new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad * 0.9f, 0f);
                    cols[k] = new Color(0f, 0f, 0f, alphas[r]);
                    uvs[k] = new Vector2(0.5f, 0.5f);
                }
            }
            var tris = new int[(rings - 1) * Segments * 6];
            int t = 0;
            for (int r = 0; r < rings - 1; r++)
            {
                for (int i = 0; i < Segments; i++)
                {
                    int a0 = r * Segments + i;
                    int a1 = r * Segments + (i + 1) % Segments;
                    int b0 = (r + 1) * Segments + i;
                    int b1 = (r + 1) * Segments + (i + 1) % Segments;
                    tris[t++] = a0; tris[t++] = b0; tris[t++] = a1;
                    tris[t++] = a1; tris[t++] = b0; tris[t++] = b1;
                }
            }
            vignetteMesh.Clear();
            vignetteMesh.vertices = verts;
            vignetteMesh.colors = cols;
            vignetteMesh.uv = uvs;
            vignetteMesh.triangles = tris;
            vignetteMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);
        }

        /// <summary>One soft lub-dub on both controllers per heartbeat while the panic heartbeat is on,
        /// synced to the same phase that drives the vignette pulse and the muffle.</summary>
        void UpdateHeartHaptics()
        {
            int level = InRound && State == FlowState.Playing ? PanicMode.Level(PanicEffect.Heartbeat) : 0;
            if (level <= 0 || AudioDirector.Instance == null) { lastBeatPhase = -1f; return; }
            float phase = AudioDirector.Instance.HeartPhase;
            if (lastBeatPhase >= 0f && phase + 0.5f < lastBeatPhase)
                Feedback.Pattern(HapticPattern.Heartbeat, HapticHand.Both, 0.45f + 0.2f * level);
            lastBeatPhase = phase;
        }

        void UpdateHints()
        {
            var flow = AudioDirector.Instance != null ? AudioDirector.Instance.Flow : null;
            if (flow == null || flow.hintButton == null || flow.build == null) { HintsLimited = false; return; }
            if (State != FlowState.Playing && State != FlowState.Paused) { weLimitedHints = false; HintsLimited = false; return; }
            bool guided = flow.build.Mode == GameMode.Guided;
            bool limited = guided && flow.build.HintsUsed >= PanicMode.HintLimit;
            HintsLimited = limited;
            if (limited)
            {
                if (flow.hintButton.interactable) flow.hintButton.interactable = false;
                weLimitedHints = true;
            }
            else if (weLimitedHints && guided)
            {
                flow.hintButton.interactable = true;
                weLimitedHints = false;
            }
        }
    }
}
