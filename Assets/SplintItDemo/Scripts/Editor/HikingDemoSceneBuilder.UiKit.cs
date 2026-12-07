using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        const string UiDir = Root + "/Generated/UI";
        const int UiIconCell = 128;
        const float UiRoundRadius = 48f;
        static readonly string[] UiIconNames =
        {
            "check", "cross", "star", "star_o", "clock", "warn", "pause", "play",
            "info", "next", "retry", "home", "plus", "list", "up", "down",
            "todo"
        };

        static Sprite uiRoundSprite, uiRingSprite, uiShadowSprite;
        static TMP_SpriteAsset uiIconAsset;
        static readonly Dictionary<string, Sprite> uiIcons = new Dictionary<string, Sprite>();
        static Vector2[] uiStarPoly;

        static void EnsureUiKit()
        {
            if (uiRoundSprite != null && uiRingSprite != null && uiShadowSprite != null && uiIconAsset != null && UiIconsLoaded()) return;
            Folder(UiDir);
            uiRoundSprite = UiSpriteTexture("UiRound", 128, UiRoundPixels(128, UiRoundRadius, 0f, 0f, false), 56);
            uiRingSprite = UiSpriteTexture("UiRing", 128, UiRoundPixels(128, UiRoundRadius, 0f, 7f, false), 56);
            uiShadowSprite = UiSpriteTexture("UiShadow", 160, UiRoundPixels(160, 40f, 30f, 0f, true), 76);
            UiBuildIconAsset();
        }

        static bool UiIconsLoaded()
        {
            if (uiIcons.Count != UiIconNames.Length) return false;
            foreach (var kv in uiIcons) if (kv.Value == null) return false;
            return true;
        }

        static Sprite UiIconSprite(string name)
        {
            EnsureUiKit();
            Sprite s;
            return uiIcons.TryGetValue(name, out s) ? s : null;
        }

        static Color32[] UiRoundPixels(int size, float radius, float inset, float stroke, bool shadow)
        {
            var px = new Color32[size * size];
            float half = size * 0.5f - inset;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = UiBoxDistance(new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f), half, radius);
                    float a;
                    if (shadow)
                    {
                        a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-inset * 0.35f, inset, d));
                        a *= a;
                    }
                    else
                    {
                        a = Mathf.Clamp01(0.5f - d);
                        if (stroke > 0f) a -= Mathf.Clamp01(0.5f - (d + stroke));
                    }
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            return px;
        }

        static float UiBoxDistance(Vector2 p, float half, float radius)
        {
            float qx = Mathf.Abs(p.x) - (half - radius);
            float qy = Mathf.Abs(p.y) - (half - radius);
            return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        static string UiWritePng(string name, int w, int h, Color32[] px)
        {
            string path = UiDir + "/" + name + ".png";
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            Object.DestroyImmediate(tex);
            bool same = File.Exists(path) && UiSameBytes(File.ReadAllBytes(path), png);
            if (!same) File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        static bool UiSameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static void UiConfigureImporter(string path, bool sprite, int border)
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = sprite ? TextureImporterType.Sprite : TextureImporterType.Default;
            if (sprite)
            {
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.spritePixelsPerUnit = 100f;
                ti.spriteBorder = new Vector4(border, border, border, border);
                var s = new TextureImporterSettings();
                ti.ReadTextureSettings(s);
                s.spriteMeshType = SpriteMeshType.FullRect;
                s.spriteGenerateFallbackPhysicsShape = false;
                ti.SetTextureSettings(s);
            }
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = true;
            ti.sRGBTexture = true;
            ti.mipmapEnabled = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = 4;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.isReadable = false;
            ti.SaveAndReimport();
        }

        static Sprite UiSpriteTexture(string name, int size, Color32[] px, int border)
        {
            string path = UiWritePng(name, size, size, px);
            UiConfigureImporter(path, true, border);
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        static void UiBuildIconAsset()
        {
            int cols = 4, rows = Mathf.CeilToInt(UiIconNames.Length / (float)cols);
            int w = cols * UiIconCell, h = rows * UiIconCell;
            var px = new Color32[w * h];
            const int ss = 4;
            for (int i = 0; i < UiIconNames.Length; i++)
            {
                int ox = (i % cols) * UiIconCell, oy = (rows - 1 - i / cols) * UiIconCell;
                for (int y = 0; y < UiIconCell; y++)
                    for (int x = 0; x < UiIconCell; x++)
                    {
                        int hits = 0;
                        for (int sy = 0; sy < ss; sy++)
                            for (int sx = 0; sx < ss; sx++)
                            {
                                var p = new Vector2((x + (sx + 0.5f) / ss) / UiIconCell, (y + (sy + 0.5f) / ss) / UiIconCell);
                                if (UiIconHit(UiIconNames[i], p)) hits++;
                            }
                        px[(oy + y) * w + ox + x] = new Color32(255, 255, 255, (byte)(hits * 255 / (ss * ss)));
                    }
            }
            string texPath = UiWritePng("UiIconAtlas", w, h, px);
            UiConfigureImporter(texPath, false, 0);
            var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

            string saPath = UiDir + "/UiIcons.asset";
            var sa = AssetDatabase.LoadAssetAtPath<TMP_SpriteAsset>(saPath);
            var existing = new Dictionary<string, Sprite>();
            Material mat = null;
            if (sa != null)
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(saPath))
                {
                    if (o is Sprite) existing[o.name] = (Sprite)o;
                    else if (o is Material) mat = (Material)o;
                }
            bool valid = sa != null && mat != null && sa.spriteCharacterTable.Count == UiIconNames.Length && sa.spriteGlyphTable.Count == UiIconNames.Length;
            if (valid) foreach (var n in UiIconNames) if (!existing.ContainsKey("icon_" + n)) valid = false;

            if (!valid)
            {
                if (sa != null) AssetDatabase.DeleteAsset(saPath);
                existing.Clear();
                sa = ScriptableObject.CreateInstance<TMP_SpriteAsset>();
                sa.name = "UiIcons";
                var so = new SerializedObject(sa);
                var ver = so.FindProperty("m_Version");
                if (ver != null) { ver.stringValue = "1.1.0"; so.ApplyModifiedPropertiesWithoutUndo(); }
                sa.spriteSheet = atlas;
                AssetDatabase.CreateAsset(sa, saPath);
                mat = new Material(Shader.Find("TextMeshPro/Sprite")) { name = "UiIcons Material" };
                mat.SetTexture("_MainTex", atlas);
                AssetDatabase.AddObjectToAsset(mat, sa);
                sa.material = mat;
                for (int i = 0; i < UiIconNames.Length; i++)
                {
                    var rect = UiIconRect(i, cols, rows);
                    var sp = Sprite.Create(atlas, rect, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                    sp.name = "icon_" + UiIconNames[i];
                    AssetDatabase.AddObjectToAsset(sp, sa);
                    existing[sp.name] = sp;
                    var glyph = new TMP_SpriteGlyph((uint)i, UiIconMetrics(), new GlyphRect((int)rect.x, (int)rect.y, UiIconCell, UiIconCell), 1f, 0, sp);
                    sa.spriteGlyphTable.Add(glyph);
                    var ch = new TMP_SpriteCharacter(0xE000u + (uint)i, sa, glyph);
                    ch.name = UiIconNames[i];
                    sa.spriteCharacterTable.Add(ch);
                }
            }
            else
            {
                sa.spriteSheet = atlas;
                mat.SetTexture("_MainTex", atlas);
                foreach (var g in sa.spriteGlyphTable) { g.metrics = UiIconMetrics(); g.scale = 1f; }
            }
            sa.hashCode = TMP_TextUtilities.GetSimpleHashCode(sa.name);
            sa.materialHashCode = TMP_TextUtilities.GetSimpleHashCode(mat.name);
            sa.UpdateLookupTables();
            EditorUtility.SetDirty(sa);
            AssetDatabase.SaveAssets();

            uiIconAsset = sa;
            uiIcons.Clear();
            foreach (var n in UiIconNames)
            {
                Sprite sp;
                if (existing.TryGetValue("icon_" + n, out sp)) uiIcons[n] = sp;
            }
        }

        static Rect UiIconRect(int i, int cols, int rows)
        {
            return new Rect((i % cols) * UiIconCell, (rows - 1 - i / cols) * UiIconCell, UiIconCell, UiIconCell);
        }

        static GlyphMetrics UiIconMetrics()
        {
            return new GlyphMetrics(UiIconCell, UiIconCell, 0f, UiIconCell * 0.80f, UiIconCell * 1.04f);
        }

        static float UiSeg(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a, ba = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
            return (pa - ba * t).magnitude;
        }

        static bool UiLine(Vector2 p, float ax, float ay, float bx, float by, float halfWidth)
        {
            return UiSeg(p, new Vector2(ax, ay), new Vector2(bx, by)) <= halfWidth;
        }

        static float UiCross(Vector2 p, Vector2 a, Vector2 b)
        {
            return (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
        }

        static bool UiTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = UiCross(p, a, b), d2 = UiCross(p, b, c), d3 = UiCross(p, c, a);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        static bool UiRBox(Vector2 p, float x0, float y0, float x1, float y1, float r)
        {
            var c = new Vector2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f);
            float hx = (x1 - x0) * 0.5f, hy = (y1 - y0) * 0.5f;
            float qx = Mathf.Abs(p.x - c.x) - (hx - r), qy = Mathf.Abs(p.y - c.y) - (hy - r);
            float d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
            return d <= 0f;
        }

        static bool UiCircle(Vector2 p, float cx, float cy, float r)
        {
            return (p - new Vector2(cx, cy)).sqrMagnitude <= r * r;
        }

        static bool UiInPoly(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            return inside;
        }

        static float UiPolyEdge(Vector2 p, Vector2[] poly)
        {
            float best = float.MaxValue;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++) best = Mathf.Min(best, UiSeg(p, poly[j], poly[i]));
            return best;
        }

        static Vector2[] UiStar()
        {
            if (uiStarPoly != null) return uiStarPoly;
            uiStarPoly = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float ang = Mathf.Deg2Rad * (90f + i * 36f);
                float r = i % 2 == 0 ? 0.48f : 0.205f;
                uiStarPoly[i] = new Vector2(0.5f + Mathf.Cos(ang) * r, 0.46f + Mathf.Sin(ang) * r);
            }
            return uiStarPoly;
        }

        static bool UiIconHit(string name, Vector2 p)
        {
            const float w = 0.072f;
            switch (name)
            {
                case "check":
                    return UiLine(p, 0.14f, 0.50f, 0.40f, 0.24f, 0.085f) || UiLine(p, 0.40f, 0.24f, 0.88f, 0.74f, 0.085f);
                case "cross":
                    return UiLine(p, 0.22f, 0.22f, 0.78f, 0.78f, 0.08f) || UiLine(p, 0.22f, 0.78f, 0.78f, 0.22f, 0.08f);
                case "star":
                    return UiInPoly(p, UiStar());
                case "star_o":
                    return UiInPoly(p, UiStar()) && UiPolyEdge(p, UiStar()) <= 0.075f;
                case "clock":
                {
                    float d = (p - new Vector2(0.5f, 0.45f)).magnitude;
                    return Mathf.Abs(d - 0.33f) <= 0.06f
                        || UiLine(p, 0.5f, 0.45f, 0.5f, 0.64f, 0.05f)
                        || UiLine(p, 0.5f, 0.45f, 0.63f, 0.38f, 0.05f)
                        || UiRBox(p, 0.40f, 0.85f, 0.60f, 0.95f, 0.03f)
                        || UiRBox(p, 0.46f, 0.76f, 0.54f, 0.88f, 0.01f);
                }
                case "warn":
                {
                    bool tri = UiTri(p, new Vector2(0.5f, 0.94f), new Vector2(0.03f, 0.08f), new Vector2(0.97f, 0.08f));
                    bool mark = UiRBox(p, 0.445f, 0.38f, 0.555f, 0.72f, 0.05f) || UiCircle(p, 0.5f, 0.235f, 0.062f);
                    return tri && !mark;
                }
                case "pause":
                    return UiRBox(p, 0.24f, 0.14f, 0.42f, 0.86f, 0.05f) || UiRBox(p, 0.58f, 0.14f, 0.76f, 0.86f, 0.05f);
                case "play":
                    return UiTri(p, new Vector2(0.28f, 0.12f), new Vector2(0.28f, 0.88f), new Vector2(0.90f, 0.5f));
                case "info":
                    return UiCircle(p, 0.5f, 0.5f, 0.46f) && !UiCircle(p, 0.5f, 0.73f, 0.075f) && !UiRBox(p, 0.435f, 0.17f, 0.565f, 0.58f, 0.04f);
                case "next":
                    return UiLine(p, 0.14f, 0.5f, 0.80f, 0.5f, w) || UiLine(p, 0.52f, 0.78f, 0.82f, 0.5f, w) || UiLine(p, 0.52f, 0.22f, 0.82f, 0.5f, w);
                case "retry":
                {
                    var c = new Vector2(0.5f, 0.47f);
                    var v = p - c;
                    float ang = Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;
                    if (ang < 0f) ang += 360f;
                    bool arc = Mathf.Abs(v.magnitude - 0.31f) <= 0.07f && !(ang > 25f && ang < 85f);
                    float a0 = 25f * Mathf.Deg2Rad;
                    var on = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * 0.31f;
                    var tan = new Vector2(Mathf.Sin(a0), -Mathf.Cos(a0));
                    var rad = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
                    bool head = UiTri(p, on + tan * 0.17f, on - tan * 0.05f + rad * 0.17f, on - tan * 0.05f - rad * 0.17f);
                    return arc || head;
                }
                case "home":
                {
                    bool roof = UiTri(p, new Vector2(0.5f, 0.92f), new Vector2(0.04f, 0.50f), new Vector2(0.96f, 0.50f));
                    bool body = UiRBox(p, 0.18f, 0.10f, 0.82f, 0.56f, 0.03f);
                    bool door = UiRBox(p, 0.41f, 0.05f, 0.59f, 0.36f, 0.02f);
                    return (roof || body) && !door;
                }
                case "plus":
                    return UiRBox(p, 0.35f, 0.10f, 0.65f, 0.90f, 0.06f) || UiRBox(p, 0.10f, 0.35f, 0.90f, 0.65f, 0.06f);
                case "list":
                    for (int i = 0; i < 3; i++)
                    {
                        float y = 0.22f + 0.28f * i;
                        if (UiRBox(p, 0.36f, y - 0.06f, 0.90f, y + 0.06f, 0.05f) || UiCircle(p, 0.17f, y, 0.08f)) return true;
                    }
                    return false;
                case "up":
                    return UiLine(p, 0.5f, 0.12f, 0.5f, 0.82f, w) || UiLine(p, 0.22f, 0.54f, 0.5f, 0.84f, w) || UiLine(p, 0.78f, 0.54f, 0.5f, 0.84f, w);
                case "todo":
                {
                    float d = (p - new Vector2(0.5f, 0.46f)).magnitude;
                    return Mathf.Abs(d - 0.30f) <= 0.065f;
                }
                case "down":
                    return UiLine(p, 0.5f, 0.88f, 0.5f, 0.18f, w) || UiLine(p, 0.22f, 0.46f, 0.5f, 0.16f, w) || UiLine(p, 0.78f, 0.46f, 0.5f, 0.16f, w);
            }
            return false;
        }
    }
}
