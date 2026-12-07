using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        class ItemMesh
        {
            readonly List<Vector3> verts = new List<Vector3>();
            readonly List<List<int>> subs = new List<List<int>>();
            Matrix4x4 m = Matrix4x4.identity;
            Matrix4x4 n = Matrix4x4.identity;

            public ItemMesh(int submeshes)
            {
                for (int i = 0; i < submeshes; i++) subs.Add(new List<int>());
            }

            public ItemMesh At(Vector3 pos, Quaternion rot, Vector3 scale)
            {
                m = Matrix4x4.TRS(pos, rot, scale);
                n = m.inverse.transpose;
                return this;
            }

            public ItemMesh At(Vector3 pos) { return At(pos, Quaternion.identity, Vector3.one); }
            public ItemMesh At(Vector3 pos, Quaternion rot) { return At(pos, rot, Vector3.one); }

            public void Tri(int s, Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
            {
                a = m.MultiplyPoint3x4(a); b = m.MultiplyPoint3x4(b); c = m.MultiplyPoint3x4(c);
                Vector3 f = Vector3.Cross(b - a, c - a);
                if (f.sqrMagnitude < 1e-20f) return;
                if (Vector3.Dot(f, n.MultiplyVector(outward)) < 0f) { Vector3 t = b; b = c; c = t; }
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                subs[s].Add(i); subs[s].Add(i + 1); subs[s].Add(i + 2);
            }

            public void Quad(int s, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
            {
                Tri(s, a, b, c, outward);
                Tri(s, a, c, d, outward);
            }

            public void TwoSided(int s, Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
            {
                Tri(s, a, b, c, normal);
                Tri(s, a, b, c, -normal);
            }

            public void Box(int s, Vector3 size, float bevel = 0f)
            {
                Vector3 h = size * 0.5f;
                float b = Mathf.Min(bevel, Mathf.Min(h.x, Mathf.Min(h.y, h.z)) * 0.9f);
                Func<int, Vector3, Vector3> C = (ax, sg) => new Vector3(
                    sg.x * (h.x - (ax == 0 ? 0f : b)),
                    sg.y * (h.y - (ax == 1 ? 0f : b)),
                    sg.z * (h.z - (ax == 2 ? 0f : b)));
                for (int ax = 0; ax < 3; ax++)
                {
                    int u = (ax + 1) % 3, v = (ax + 2) % 3;
                    for (int sg = -1; sg <= 1; sg += 2)
                    {
                        var q = new Vector3[4];
                        float[] su = { -1, 1, 1, -1 }, sv = { -1, -1, 1, 1 };
                        for (int k = 0; k < 4; k++)
                        {
                            Vector3 sgn = Vector3.zero;
                            sgn[ax] = sg; sgn[u] = su[k]; sgn[v] = sv[k];
                            q[k] = C(ax, sgn);
                        }
                        Vector3 o = Vector3.zero; o[ax] = sg;
                        Quad(s, q[0], q[1], q[2], q[3], o);
                    }
                }
                if (b <= 0f) return;
                for (int ax = 0; ax < 3; ax++)
                {
                    int u = (ax + 1) % 3, v = (ax + 2) % 3;
                    for (int su = -1; su <= 1; su += 2)
                        for (int sv = -1; sv <= 1; sv += 2)
                        {
                            Vector3 lo = Vector3.zero, hi = Vector3.zero;
                            lo[u] = su; lo[v] = sv; lo[ax] = -1;
                            hi[u] = su; hi[v] = sv; hi[ax] = 1;
                            Vector3 o = Vector3.zero; o[u] = su; o[v] = sv;
                            Quad(s, C(u, lo), C(u, hi), C(v, hi), C(v, lo), o);
                        }
                }
                for (int x = -1; x <= 1; x += 2)
                    for (int y = -1; y <= 1; y += 2)
                        for (int z = -1; z <= 1; z += 2)
                        {
                            var sg = new Vector3(x, y, z);
                            Tri(s, C(0, sg), C(1, sg), C(2, sg), sg);
                        }
            }

            public void Lathe(int s, Vector2[] prof, int seg, float angleOffset = 0f, Func<int, int, int> sub = null)
            {
                for (int i = 0; i < seg; i++)
                {
                    float a0 = angleOffset + i * Mathf.PI * 2f / seg, a1 = angleOffset + (i + 1) * Mathf.PI * 2f / seg, am = (a0 + a1) * 0.5f;
                    Vector3 radial = new Vector3(Mathf.Cos(am), 0f, Mathf.Sin(am));
                    for (int j = 0; j < prof.Length - 1; j++)
                    {
                        Vector2 p = prof[j], q = prof[j + 1];
                        float dr = q.x - p.x, dy = q.y - p.y;
                        if (Mathf.Abs(dr) + Mathf.Abs(dy) < 1e-7f) continue;
                        Vector3 o = radial * dy + Vector3.up * -dr;
                        Quad(sub != null ? sub(i, j) : s,
                            new Vector3(Mathf.Cos(a0) * p.x, p.y, Mathf.Sin(a0) * p.x),
                            new Vector3(Mathf.Cos(a1) * p.x, p.y, Mathf.Sin(a1) * p.x),
                            new Vector3(Mathf.Cos(a1) * q.x, q.y, Mathf.Sin(a1) * q.x),
                            new Vector3(Mathf.Cos(a0) * q.x, q.y, Mathf.Sin(a0) * q.x), o);
                    }
                }
            }

            public void Tube(int s, Vector3[] c, float[] r, int sides, int capSub, Func<int, int, int> sideSub = null, float twist = 0f)
            {
                int k = c.Length;
                var rings = new Vector3[k][];
                var tan = new Vector3[k];
                for (int i = 0; i < k; i++)
                {
                    Vector3 t = (c[Mathf.Min(i + 1, k - 1)] - c[Mathf.Max(i - 1, 0)]).normalized;
                    tan[i] = t;
                    Vector3 refv = Mathf.Abs(Vector3.Dot(t, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up;
                    Vector3 nx = Vector3.Cross(t, refv).normalized;
                    Vector3 ny = Vector3.Cross(t, nx).normalized;
                    rings[i] = new Vector3[sides];
                    for (int j = 0; j < sides; j++)
                    {
                        float a = j * Mathf.PI * 2f / sides + twist * i;
                        rings[i][j] = c[i] + (nx * Mathf.Cos(a) + ny * Mathf.Sin(a)) * r[i];
                    }
                }
                for (int i = 0; i < k - 1; i++)
                    for (int j = 0; j < sides; j++)
                    {
                        int j1 = (j + 1) % sides;
                        Vector3 a = rings[i][j], b = rings[i][j1], cc = rings[i + 1][j1], d = rings[i + 1][j];
                        Vector3 mid = (c[i] + c[i + 1]) * 0.5f;
                        Quad(sideSub != null ? sideSub(i, j) : s, a, b, cc, d, (a + b + cc + d) * 0.25f - mid);
                    }
                if (capSub < 0) return;
                for (int j = 0; j < sides; j++)
                {
                    int j1 = (j + 1) % sides;
                    Tri(capSub, c[0], rings[0][j], rings[0][j1], -tan[0]);
                    Tri(capSub, c[k - 1], rings[k - 1][j], rings[k - 1][j1], tan[k - 1]);
                }
            }

            public void Ring(int s, float rx, float ry, float width, float thick, int seg, Func<int, int> sub = null)
            {
                float w = width * 0.5f, t = thick * 0.5f;
                for (int i = 0; i < seg; i++)
                {
                    float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg, am = (a0 + a1) * 0.5f;
                    int sm = sub != null ? sub(i) : s;
                    Vector3 rad = new Vector3(Mathf.Cos(am), Mathf.Sin(am), 0f);
                    Vector3 o0 = new Vector3(Mathf.Cos(a0) * (rx + t), Mathf.Sin(a0) * (ry + t), 0f);
                    Vector3 o1 = new Vector3(Mathf.Cos(a1) * (rx + t), Mathf.Sin(a1) * (ry + t), 0f);
                    Vector3 i0 = new Vector3(Mathf.Cos(a0) * (rx - t), Mathf.Sin(a0) * (ry - t), 0f);
                    Vector3 i1 = new Vector3(Mathf.Cos(a1) * (rx - t), Mathf.Sin(a1) * (ry - t), 0f);
                    Vector3 zf = new Vector3(0, 0, w), zb = new Vector3(0, 0, -w);
                    Quad(sm, o0 + zb, o1 + zb, o1 + zf, o0 + zf, rad);
                    Quad(sm, i0 + zb, i1 + zb, i1 + zf, i0 + zf, -rad);
                    Quad(sm, o0 + zf, o1 + zf, i1 + zf, i0 + zf, Vector3.forward);
                    Quad(sm, o0 + zb, o1 + zb, i1 + zb, i0 + zb, Vector3.back);
                }
            }

            public void Strip(int s, Vector3[] path, float[] widths, float thick, Vector3 side, Func<int, int> sub = null)
            {
                int k = path.Length;
                var L = new Vector3[k]; var R = new Vector3[k]; var tan = new Vector3[k]; var ups = new Vector3[k];
                for (int i = 0; i < k; i++)
                {
                    Vector3 t = (path[Mathf.Min(i + 1, k - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                    Vector3 sd = Vector3.ProjectOnPlane(side, t).normalized;
                    tan[i] = t;
                    ups[i] = Vector3.Cross(t, sd).normalized * thick * 0.5f;
                    L[i] = path[i] - sd * widths[i] * 0.5f;
                    R[i] = path[i] + sd * widths[i] * 0.5f;
                }
                for (int i = 0; i < k - 1; i++)
                {
                    int sm = sub != null ? sub(i) : s;
                    Vector3 u0 = ups[i], u1 = ups[i + 1];
                    Vector3 up = (u0 + u1).normalized;
                    Vector3 sd = (R[i] - L[i] + R[i + 1] - L[i + 1]).normalized;
                    Quad(sm, L[i] + u0, R[i] + u0, R[i + 1] + u1, L[i + 1] + u1, up);
                    Quad(sm, L[i] - u0, R[i] - u0, R[i + 1] - u1, L[i + 1] - u1, -up);
                    Quad(sm, R[i] + u0, R[i] - u0, R[i + 1] - u1, R[i + 1] + u1, sd);
                    Quad(sm, L[i] + u0, L[i] - u0, L[i + 1] - u1, L[i + 1] + u1, -sd);
                }
                int s0 = sub != null ? sub(0) : s, s1 = sub != null ? sub(k - 2) : s;
                Quad(s0, L[0] + ups[0], R[0] + ups[0], R[0] - ups[0], L[0] - ups[0], -tan[0]);
                Quad(s1, L[k - 1] + ups[k - 1], R[k - 1] + ups[k - 1], R[k - 1] - ups[k - 1], L[k - 1] - ups[k - 1], tan[k - 1]);
            }

            public void Blob(int seed, float jitter, float flatBottom, Func<Vector3, Vector3, int> sub)
            {
                float g = (1f + Mathf.Sqrt(5f)) / 2f;
                var v = new List<Vector3>
                {
                    new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0),
                    new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g),
                    new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1)
                };
                for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
                int[] f =
                {
                    0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                    3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
                };
                var mid = new Dictionary<long, int>();
                Func<int, int, int> M = (a, b) =>
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    int idx;
                    if (mid.TryGetValue(key, out idx)) return idx;
                    v.Add(((v[a] + v[b]) * 0.5f).normalized);
                    mid[key] = v.Count - 1;
                    return v.Count - 1;
                };
                var tris = new List<int>();
                for (int i = 0; i < f.Length; i += 3)
                {
                    int a = f[i], b = f[i + 1], c = f[i + 2];
                    int ab = M(a, b), bc = M(b, c), ca = M(c, a);
                    tris.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                var rnd = new System.Random(seed);
                for (int i = 0; i < v.Count; i++)
                {
                    float k = 1f + ((float)rnd.NextDouble() * 2f - 1f) * jitter;
                    Vector3 p = v[i] * k;
                    if (p.y < -flatBottom) p.y = -flatBottom;
                    v[i] = p;
                }
                for (int i = 0; i < tris.Count; i += 3)
                {
                    Vector3 a = v[tris[i]], b = v[tris[i + 1]], c = v[tris[i + 2]];
                    Vector3 cen = (a + b + c) / 3f;
                    Vector3 nrm = Vector3.Cross(b - a, c - a).normalized;
                    if (Vector3.Dot(nrm, cen) < 0f) nrm = -nrm;
                    Tri(sub(nrm, cen), a, b, c, cen);
                }
            }

            public Mesh Build(string key)
            {
                var mesh = new Mesh();
                mesh.SetVertices(verts);
                mesh.subMeshCount = subs.Count;
                for (int i = 0; i < subs.Count; i++) mesh.SetTriangles(subs[i], i);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return Save(key, mesh);
            }
        }

        static GameObject ItemPart(string name, Transform parent, Mesh mesh, Material[] mats, bool shadows = true)
        {
            var go = MeshObj(name, mesh, parent, Vector3.zero, Vector3.one, mats[0], Quaternion.identity, shadows);
            go.GetComponent<MeshRenderer>().sharedMaterials = mats;
            return go;
        }

        static Material ItemLit(string name, string hex, float smooth = 0.2f)
        {
            var m = Mat("L_Item" + name, LitShader, H(hex), smooth);
            if (m.IsKeywordEnabled("_EMISSION")) { m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); }
            return m;
        }

        static Material ItemGlow(string name, string hex, float glow, float smooth = 0.35f)
        {
            var m = Mat("L_ItemGlow" + name, LitShader, H(hex), smooth);
            if (m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", H(hex) * glow);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material GhostMat(string name, string hex, float alpha)
        {
            Color c = H(hex); c.a = alpha;
            Shader sh = UsingSrp ? UnlitShader : (Shader.Find("Sprites/Default") ?? UnlitShader);
            var m = Mat("U_Ghost" + name, sh, c, 0f);
            if (!UsingSrp) m.renderQueue = (int)RenderQueue.Transparent;
            if (UsingSrp)
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_Cull", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
