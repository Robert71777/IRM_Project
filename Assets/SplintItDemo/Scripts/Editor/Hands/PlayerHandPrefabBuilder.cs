using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// SplintIt > Hands > Build Player Hand Prefabs.
    /// Re-binds the Blender hand meshes (Art/Hands/PlayerHand_L/R.fbx, see tools/blender/hands) onto the XR Hands
    /// HandVisualizer skeleton, so every joint keeps exactly the OpenXR orientation XRHandSkeletonDriver expects,
    /// then writes: Art/Hands/PlayerHand_L/R_Mesh.asset, Art/Hands/PlayerHandSkin.mat,
    /// Resources/PlayerHands/PlayerHand_Left/Right.prefab and (if missing) Resources/PlayerHands/PlayerHandPoses.asset.
    /// Idempotent.
    /// </summary>
    public static class PlayerHandPrefabBuilder
    {
        const string ArtDir = "Assets/SplintItDemo/Art/Hands";
        const string ResDir = "Assets/SplintItDemo/Resources/PlayerHands";
        const string HvDir = "Assets/Samples/XR Hands/1.10.0/HandVisualizer/Models";
        const string MatPath = ArtDir + "/PlayerHandSkin.mat";
        const string LibPath = ResDir + "/PlayerHandPoses.asset";

        [MenuItem("SplintIt/Hands/Build Player Hand Prefabs", false, 60)]
        public static void BuildMenu()
        {
            string report = Build();
            Debug.Log("[PlayerHands] " + report);
        }

        public static string Build()
        {
            var log = new System.Text.StringBuilder();
            EnsureFolder(ResDir);
            ConfigureImporters(log);
            var mat = BuildMaterial();
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                string err = BuildHand(left, mat, log);
                if (err != null) { log.Append("ERROR ").Append(err); return log.ToString(); }
            }
            EnsureLibrary(log);
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static void ConfigureImporters(System.Text.StringBuilder log)
        {
            foreach (string side in new[] { "L", "R" })
            {
                string p = ArtDir + "/PlayerHand_" + side + ".fbx";
                var mi = AssetImporter.GetAtPath(p) as ModelImporter;
                if (mi == null) continue;
                bool dirty = false;
                if (mi.animationType != ModelImporterAnimationType.Generic) { mi.animationType = ModelImporterAnimationType.Generic; dirty = true; }
                if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
                if (mi.materialImportMode != ModelImporterMaterialImportMode.None) { mi.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
                if (!mi.isReadable) { mi.isReadable = true; dirty = true; }
                if (mi.importNormals != ModelImporterNormals.Import) { mi.importNormals = ModelImporterNormals.Import; dirty = true; }
                if (mi.importBlendShapes) { mi.importBlendShapes = false; dirty = true; }
                if (dirty) mi.SaveAndReimport();
            }
            var bc = AssetImporter.GetAtPath(ArtDir + "/PlayerHand_BaseColor.png") as TextureImporter;
            if (bc != null && (bc.textureType != TextureImporterType.Default || !bc.sRGBTexture || bc.alphaIsTransparency || bc.maxTextureSize != 1024))
            {
                bc.textureType = TextureImporterType.Default;
                bc.sRGBTexture = true;
                bc.alphaIsTransparency = false;
                bc.alphaSource = TextureImporterAlphaSource.FromInput;
                bc.maxTextureSize = 1024;
                bc.mipmapEnabled = true;
                bc.anisoLevel = 2;
                bc.SaveAndReimport();
            }
            var nm = AssetImporter.GetAtPath(ArtDir + "/PlayerHand_Normal.png") as TextureImporter;
            if (nm != null && (nm.textureType != TextureImporterType.NormalMap || nm.maxTextureSize != 1024))
            {
                nm.textureType = TextureImporterType.NormalMap;
                nm.maxTextureSize = 1024;
                nm.mipmapEnabled = true;
                nm.SaveAndReimport();
            }
        }

        static Material BuildMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (mat == null)
            {
                mat = new Material(shader) { name = "PlayerHandSkin" };
                AssetDatabase.CreateAsset(mat, MatPath);
            }
            else if (shader != null && mat.shader != shader) mat.shader = shader;
            var baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtDir + "/PlayerHand_BaseColor.png");
            var nrmTex = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtDir + "/PlayerHand_Normal.png");
            mat.SetTexture("_BaseMap", baseTex);
            mat.SetTexture("_MainTex", baseTex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BumpMap", nrmTex);
            mat.SetFloat("_BumpScale", 1f);
            mat.SetFloat("_SmoothnessTextureChannel", 1f);   // albedo alpha
            mat.SetFloat("_Smoothness", 0.82f);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_SpecularHighlights", 1f);
            mat.SetFloat("_EnvironmentReflections", 1f);
            mat.EnableKeyword("_NORMALMAP");
            mat.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var r = FindDeep(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        static string BuildHand(bool left, Material mat, System.Text.StringBuilder log)
        {
            string side = left ? "L" : "R";
            var hvModel = AssetDatabase.LoadAssetAtPath<GameObject>(HvDir + (left ? "/LeftHand.fbx" : "/RightHand.fbx"));
            var myModel = AssetDatabase.LoadAssetAtPath<GameObject>(ArtDir + "/PlayerHand_" + side + ".fbx");
            if (hvModel == null) return "HandVisualizer model missing (import the XR Hands HandVisualizer sample)";
            if (myModel == null) return "PlayerHand_" + side + ".fbx missing (run tools/blender/hands/build_player_hands.py)";

            var hv = (GameObject)Object.Instantiate(hvModel);
            var mine = (GameObject)Object.Instantiate(myModel);
            try
            {
                hv.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                mine.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var hvSmr = hv.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var mySmr = mine.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (hvSmr == null || mySmr == null) return "no SkinnedMeshRenderer in source models";

                // joints in both
                var hvJ = new Transform[PlayerHandJoints.Count];
                var myJ = new Transform[PlayerHandJoints.Count];
                for (int i = 0; i < PlayerHandJoints.Count; i++)
                {
                    string n = PlayerHandJoints.JointName(i, left);
                    hvJ[i] = FindDeep(hv.transform, n);
                    myJ[i] = FindDeep(mine.transform, n);
                    if (hvJ[i] == null || myJ[i] == null) return "joint " + n + " missing";
                }

                // similarity transform my-space -> hv-space from the joint clouds (frame from wrist/index/little)
                Vector3 ca = Vector3.zero, cb = Vector3.zero;
                for (int i = 0; i < PlayerHandJoints.Count; i++) { ca += myJ[i].position; cb += hvJ[i].position; }
                ca /= PlayerHandJoints.Count; cb /= PlayerHandJoints.Count;
                float sa = 0f, sb = 0f;
                for (int i = 0; i < PlayerHandJoints.Count; i++) { sa += (myJ[i].position - ca).magnitude; sb += (hvJ[i].position - cb).magnitude; }
                float scale = sa > 1e-6f ? sb / sa : 1f;
                Quaternion ra = Frame(myJ), rb = Frame(hvJ);
                Quaternion rot = rb * Quaternion.Inverse(ra);
                float rms = 0f;
                for (int i = 0; i < PlayerHandJoints.Count; i++)
                {
                    Vector3 p = rot * ((myJ[i].position - ca) * scale) + cb;
                    rms += (p - hvJ[i].position).sqrMagnitude;
                }
                rms = Mathf.Sqrt(rms / PlayerHandJoints.Count);
                log.Append(side).Append(": scale ").Append(scale.ToString("F4")).Append(" joint rms ").Append((rms * 1000f).ToString("F2")).Append(" mm; ");

                // my mesh at rest, in world (= my root space)
                var baked = new Mesh();
                mySmr.BakeMesh(baked, true);
                var src = mySmr.sharedMesh;
                Vector3[] v = baked.vertices;
                Vector3[] nrm = baked.normals;
                var toWorld = mySmr.transform.localToWorldMatrix;
                var hvToLocal = hvSmr.transform.worldToLocalMatrix;
                for (int i = 0; i < v.Length; i++)
                {
                    Vector3 w = toWorld.MultiplyPoint3x4(v[i]);
                    Vector3 wn = toWorld.MultiplyVector(nrm[i]).normalized;
                    w = rot * ((w - ca) * scale) + cb;
                    wn = rot * wn;
                    v[i] = hvToLocal.MultiplyPoint3x4(w);
                    nrm[i] = hvToLocal.MultiplyVector(wn).normalized;
                }
                Object.DestroyImmediate(baked);

                // bone index remap by joint name
                var hvBones = hvSmr.bones;
                var myBones = mySmr.bones;
                var remap = new int[myBones.Length];
                for (int b = 0; b < myBones.Length; b++)
                {
                    remap[b] = 0;
                    int ji = myBones[b] != null ? PlayerHandJoints.IndexOf(myBones[b].name) : -1;
                    for (int h = 0; h < hvBones.Length; h++)
                        if (hvBones[h] != null && ji >= 0 && PlayerHandJoints.IndexOf(hvBones[h].name) == ji) { remap[b] = h; break; }
                }
                var bw = src.boneWeights;
                for (int i = 0; i < bw.Length; i++)
                {
                    var w = bw[i];
                    w.boneIndex0 = remap[w.boneIndex0]; w.boneIndex1 = remap[w.boneIndex1];
                    w.boneIndex2 = remap[w.boneIndex2]; w.boneIndex3 = remap[w.boneIndex3];
                    bw[i] = w;
                }
                var bind = new Matrix4x4[hvBones.Length];
                for (int b = 0; b < hvBones.Length; b++) bind[b] = hvBones[b].worldToLocalMatrix * hvSmr.transform.localToWorldMatrix;

                string meshPath = ArtDir + "/PlayerHand_" + side + "_Mesh.asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                bool create = mesh == null;
                if (create) mesh = new Mesh();
                mesh.Clear();
                mesh.name = "PlayerHand_" + side;
                mesh.vertices = v;
                mesh.normals = nrm;
                mesh.uv = src.uv;
                mesh.boneWeights = bw;
                mesh.bindposes = bind;
                mesh.subMeshCount = 1;
                mesh.SetTriangles(src.triangles, 0);
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                mesh.UploadMeshData(false);
                if (create) AssetDatabase.CreateAsset(mesh, meshPath); else EditorUtility.SetDirty(mesh);
                log.Append(mesh.vertexCount).Append(" verts / ").Append(mesh.triangles.Length / 3).Append(" tris; ");

                // prefab from the HandVisualizer instance (keeps its joint transforms)
                hv.name = left ? "PlayerHand_Left" : "PlayerHand_Right";
                foreach (var an in hv.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(an);
                hvSmr.sharedMesh = mesh;
                hvSmr.sharedMaterials = new[] { mat };
                hvSmr.rootBone = hvJ[0];
                hvSmr.updateWhenOffscreen = false;
                hvSmr.quality = SkinQuality.Bone4;
                hvSmr.skinnedMotionVectors = false;
                hvSmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                hvSmr.localBounds = new Bounds(new Vector3(0f, 0f, 0.05f), new Vector3(0.32f, 0.32f, 0.36f));
                hvSmr.gameObject.name = "HandMesh";

                var events = hv.GetComponent<XRHandTrackingEvents>();
                if (events == null) events = hv.AddComponent<XRHandTrackingEvents>();
                events.handedness = left ? Handedness.Left : Handedness.Right;
                var hand = hv.GetComponent<PlayerHand>();
                if (hand == null) hand = hv.AddComponent<PlayerHand>();
                hand.isLeft = left;
                hand.joints = hvJ;
                hand.skin = hvSmr;
                hand.palmSurface = MeasurePalm(hvJ, left, v, hvSmr.transform);
                var driver = hv.GetComponent<PlayerHandSkeletonDriver>();
                if (driver == null) driver = hv.AddComponent<PlayerHandSkeletonDriver>();
                driver.handTrackingEvents = events;
                driver.hand = hand;
                var refs = new List<JointToTransformReference>();
                for (int i = 0; i < PlayerHandJoints.Count; i++)
                    refs.Add(new JointToTransformReference { xrHandJointID = XRHandJointIDUtility.FromIndex(i), jointTransform = hvJ[i] });
                driver.jointTransformReferences = refs;
                driver.InitializeFromSerializedReferences();
                log.Append("palm ").Append((hand.palmSurface * 1000f).ToString("F1")).Append(" mm; ");

                string prefabPath = ResDir + "/" + hv.name + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(hv, prefabPath, out bool ok);
                if (!ok) return "could not save " + prefabPath;
                log.Append("saved ").Append(prefabPath).Append(". ");
                return null;
            }
            finally
            {
                Object.DestroyImmediate(hv);
                Object.DestroyImmediate(mine);
            }
        }

        static Quaternion Frame(Transform[] j)
        {
            Vector3 w = j[PlayerHandJoints.Wrist].position;
            Vector3 f = (j[PlayerHandJoints.MiddleProximal].position - w).normalized;
            Vector3 l = (j[PlayerHandJoints.LittleProximal].position - j[PlayerHandJoints.IndexProximal].position).normalized;
            return Quaternion.LookRotation(f, Vector3.Cross(f, l));
        }

        /// <summary>Palm joint -> palm skin along the palmar normal, from the rebound rest mesh.</summary>
        static float MeasurePalm(Transform[] j, bool left, Vector3[] meshVerts, Transform meshTf)
        {
            var sk = PlayerHandSkeleton.FromTransforms(j, left);
            Vector3 palm = j[PlayerHandJoints.Palm].position;
            Vector3 dir = j[0].rotation * sk.palmar;
            float best = float.MaxValue;
            int hits = 0;
            for (int i = 0; i < meshVerts.Length; i++)
            {
                Vector3 p = meshTf.TransformPoint(meshVerts[i]) - palm;
                float along = Vector3.Dot(p, dir);
                if (along <= 0.004f) continue;
                if ((p - dir * along).magnitude > 0.006f) continue;
                best = Mathf.Min(best, along);   // first skin crossing along the palmar ray
                hits++;
            }
            return hits > 0 ? Mathf.Clamp(best, 0.008f, 0.03f) : 0.016f;
        }

        static void EnsureLibrary(System.Text.StringBuilder log)
        {
            var lib = AssetDatabase.LoadAssetAtPath<PlayerHandPoseLibrary>(LibPath);
            if (lib != null)
            {
                if (lib.defaultsVersion < PlayerHandPoseLibrary.CurrentDefaultsVersion)
                {
                    lib.UpgradeDefaults();
                    EditorUtility.SetDirty(lib);
                    log.Append("pose library defaults upgraded (authored grips kept).");
                }
                else log.Append("pose library kept.");
                return;
            }
            lib = ScriptableObject.CreateInstance<PlayerHandPoseLibrary>();
            lib.ResetToDefaults();
            AssetDatabase.CreateAsset(lib, LibPath);
            log.Append("pose library created.");
        }
    }
}
