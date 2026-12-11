using System.Collections.Generic;
using UnityEngine;

namespace SplintIt
{
    /// <summary>Breathing alpha/scale pulse for guidance ghosts and highlights. Uses ONE cached material
    /// instance per distinct source material (created in Awake, destroyed with the object) instead of a
    /// MaterialPropertyBlock, so the renderers stay SRP-Batcher compatible.</summary>
    public class GhostPulse : MonoBehaviour
    {
        public float speed = 2.4f;
        [Range(0f, 1f)] public float minAlpha = 0.55f;
        public float scaleAmount = 0.035f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        Material[] instances;
        Color[] baseColors;
        bool[] hasBase, hasColor;
        Vector3 baseScale;
        float startTime;

        void Awake()
        {
            var rends = GetComponentsInChildren<Renderer>(true);
            var map = new Dictionary<Material, Material>();
            var list = new List<Material>();
            foreach (var r in rends)
            {
                var shared = r.sharedMaterials;
                bool changed = false;
                for (int j = 0; j < shared.Length; j++)
                {
                    var src = shared[j];
                    if (src == null) continue;
                    if (!map.TryGetValue(src, out var inst))
                    {
                        inst = new Material(src) { name = src.name + " (Pulse)" };
                        map[src] = inst;
                        list.Add(inst);
                    }
                    shared[j] = inst;
                    changed = true;
                }
                if (changed) r.sharedMaterials = shared;
            }
            instances = list.ToArray();
            baseColors = new Color[instances.Length];
            hasBase = new bool[instances.Length];
            hasColor = new bool[instances.Length];
            for (int i = 0; i < instances.Length; i++)
            {
                var m = instances[i];
                hasBase[i] = m.HasProperty(BaseColorId);
                hasColor[i] = m.HasProperty(ColorId);
                baseColors[i] = hasBase[i] ? m.GetColor(BaseColorId) : hasColor[i] ? m.GetColor(ColorId) : Color.white;
            }
            baseScale = transform.localScale;
        }

        void OnEnable()
        {
            startTime = Time.unscaledTime;
            Apply(0f);
        }

        void OnDisable()
        {
            transform.localScale = baseScale;
        }

        void OnDestroy()
        {
            if (instances == null) return;
            foreach (var m in instances) if (m != null) Destroy(m);
        }

        void Update()
        {
            float k = 0.5f - 0.5f * Mathf.Cos((Time.unscaledTime - startTime) * speed);
            Apply(k);
        }

        void Apply(float k)
        {
            if (instances == null) return;
            float mul = Mathf.Lerp(minAlpha, 1f, k);
            for (int i = 0; i < instances.Length; i++)
            {
                var m = instances[i];
                if (m == null) continue;
                Color c = baseColors[i];
                c.a *= mul;
                if (hasBase[i]) m.SetColor(BaseColorId, c);
                if (hasColor[i]) m.SetColor(ColorId, c);
            }
            transform.localScale = baseScale * (1f + scaleAmount * k);
        }
    }
}
