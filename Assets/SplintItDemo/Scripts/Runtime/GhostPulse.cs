using UnityEngine;

namespace SplintIt
{
    public class GhostPulse : MonoBehaviour
    {
        public float speed = 2.4f;
        [Range(0f, 1f)] public float minAlpha = 0.55f;
        public float scaleAmount = 0.035f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        Renderer[] rends;
        Color[][] baseColors;
        MaterialPropertyBlock block;
        Vector3 baseScale;
        float startTime;

        void Awake()
        {
            rends = GetComponentsInChildren<Renderer>(true);
            baseColors = new Color[rends.Length][];
            for (int i = 0; i < rends.Length; i++)
            {
                var mats = rends[i].sharedMaterials;
                baseColors[i] = new Color[mats.Length];
                for (int j = 0; j < mats.Length; j++)
                {
                    var m = mats[j];
                    baseColors[i][j] = m == null ? Color.white : m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : m.HasProperty(ColorId) ? m.GetColor(ColorId) : Color.white;
                }
            }
            block = new MaterialPropertyBlock();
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

        void Update()
        {
            float k = 0.5f - 0.5f * Mathf.Cos((Time.unscaledTime - startTime) * speed);
            Apply(k);
        }

        void Apply(float k)
        {
            if (rends == null) return;
            float mul = Mathf.Lerp(minAlpha, 1f, k);
            for (int i = 0; i < rends.Length; i++)
            {
                var r = rends[i];
                if (r == null) continue;
                for (int j = 0; j < baseColors[i].Length; j++)
                {
                    Color c = baseColors[i][j];
                    c.a *= mul;
                    block.Clear();
                    block.SetColor(BaseColorId, c);
                    block.SetColor(ColorId, c);
                    r.SetPropertyBlock(block, j);
                }
            }
            transform.localScale = baseScale * (1f + scaleAmount * k);
        }
    }
}
