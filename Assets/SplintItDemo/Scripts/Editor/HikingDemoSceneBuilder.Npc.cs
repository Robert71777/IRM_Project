using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        const string NpcArtDir = Root + "/Art/NPC";
        // Sculpted Blender hiker (tools/blender/character) when present; the original Mixamo
        // "Alpha" bot otherwise. Both share the same Mixamo skeleton, so clips, IK and ragdoll match.
        const string NpcHikerPath = NpcArtDir + "/HikerCharacter.fbx";
        const string NpcLegacyPath = NpcArtDir + "/Character.fbx";
        const string NpcHikerTexDir = NpcArtDir + "/Hiker";
        static string NpcCharacterPath { get { return File.Exists(NpcHikerPath) ? NpcHikerPath : NpcLegacyPath; } }
        static bool NpcIsHiker { get { return NpcCharacterPath == NpcHikerPath; } }
        const string NpcAnimDir = NpcArtDir + "/Animations";
        const string NpcControllerPath = NpcArtDir + "/NpcAnimator.controller";
        const float NpcTargetHeight = 1.8f;
        const float NpcMinHeight = 1.75f;
        const float NpcMaxHeight = 1.85f;
        static readonly Vector3 NpcModelOffset = Vector3.zero;

        static readonly (string file, string state, bool loop)[] NpcClipFiles =
        {
            ("Standing.fbx", RagdollController.StandingState, true),
            ("Seated.fbx", RagdollController.SeatedState, true),
            ("Relieved.fbx", RagdollController.RelievedState, false),
        };

        [MenuItem("SplintIt/Setup NPC Model")]
        public static void SetupNpcModelMenu()
        {
            Avatar avatar;
            AnimatorController controller;
            if (SetupNpcModel(out avatar, out controller))
                Debug.Log("[SplintIt] NPC model set up. Avatar: " + avatar.name + ", controller: " + NpcControllerPath);
        }

        static NpcRefs BuildNpc(Transform props)
        {
            if (!File.Exists(NpcCharacterPath)) return BuildPrimitiveNpc(props);

            Avatar avatar;
            AnimatorController controller;
            if (!SetupNpcModel(out avatar, out controller))
            {
                Debug.LogWarning("[SplintIt] " + NpcCharacterPath + " could not be set up as a humanoid; using the gray primitive NPC instead.");
                return BuildPrimitiveNpc(props);
            }
            return BuildHumanoidNpc(props, avatar, controller);
        }

        static bool SetupNpcModel(out Avatar avatar, out AnimatorController controller)
        {
            avatar = null;
            controller = null;

            if (!File.Exists(NpcCharacterPath))
            {
                Debug.LogWarning("[SplintIt] NPC character not found at " + NpcCharacterPath + ". Download Mixamo \"Y Bot\" (FBX for Unity, T-pose, with skin) and save it there.");
                return false;
            }

            var mi = GetModelImporter(NpcCharacterPath);
            if (mi == null)
            {
                Debug.LogError("[SplintIt] " + NpcCharacterPath + " is not imported as a model.");
                return false;
            }

            bool dirty = false;
            if (mi.animationType != ModelImporterAnimationType.Human) { mi.animationType = ModelImporterAnimationType.Human; dirty = true; }
            if (mi.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel) { mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel; dirty = true; }
            if (mi.materialImportMode == ModelImporterMaterialImportMode.None) { mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription; dirty = true; }
            if (NpcIsHiker)
            {
                if (!mi.importBlendShapes) { mi.importBlendShapes = true; dirty = true; }
                if (mi.isReadable) { mi.isReadable = false; dirty = true; }
                if (Mathf.Abs(mi.globalScale - 1f) > 1e-4f) { mi.globalScale = 1f; dirty = true; }
                if (!mi.useFileScale) { mi.useFileScale = true; dirty = true; }
                if (mi.skinWeights != ModelImporterSkinWeights.Standard) { mi.skinWeights = ModelImporterSkinWeights.Standard; dirty = true; } // 4 bones/vertex
                SetupHikerTextures();
            }
            if (dirty) mi.SaveAndReimport();

            avatar = LoadSubAsset<Avatar>(NpcCharacterPath);
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                Debug.LogError("[SplintIt] " + NpcCharacterPath + " did not produce a valid humanoid Avatar. Check the Rig tab of the model import settings.");
                avatar = null;
                return false;
            }

            var clips = new Dictionary<string, AnimationClip>();
            foreach (var spec in NpcClipFiles)
            {
                string path = NpcAnimDir + "/" + spec.file;
                if (!File.Exists(path))
                {
                    Debug.LogWarning("[SplintIt] NPC animation missing: " + path + ". The \"" + spec.state + "\" state will have no motion. Download it from Mixamo (FBX for Unity, Without Skin) and run SplintIt > Setup NPC Model again.");
                    continue;
                }
                var clip = ImportNpcClip(path, spec.state, spec.loop, avatar);
                if (clip == null)
                    Debug.LogWarning("[SplintIt] " + path + " contains no usable animation clip. The \"" + spec.state + "\" state will have no motion.");
                else
                    clips[spec.state] = clip;
            }

            controller = BuildNpcController(clips);
            return controller != null;
        }

        // ---- Sculpted hiker: baked atlas textures + NPC_* material slots -------------------------

        static readonly Dictionary<string, (string hex, float smooth)> HikerSlots = new Dictionary<string, (string, float)>
        {
            { "NPC_Skin",         ("#D49A78", 0.45f) },
            { "NPC_Cloth_Top",    ("#2E7A87", 0.28f) },
            { "NPC_Cloth_Bottom", ("#6A6452", 0.15f) },
            { "NPC_Hair_Boots",   ("#6B4931", 0.38f) },
        };

        static void SetupHikerTextures()
        {
            ConfigureTexture(NpcHikerTexDir + "/HikerCharacter_BaseColor.png", TextureImporterType.Default, true);
            ConfigureTexture(NpcHikerTexDir + "/HikerCharacter_Normal.png", TextureImporterType.NormalMap, false);
            ConfigureTexture(NpcHikerTexDir + "/HikerCharacter_AO.png", TextureImporterType.Default, false);
        }

        static void ConfigureTexture(string path, TextureImporterType type, bool srgb)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return;
            bool dirty = false;
            if (ti.textureType != type) { ti.textureType = type; dirty = true; }
            if (type != TextureImporterType.NormalMap && ti.sRGBTexture != srgb) { ti.sRGBTexture = srgb; dirty = true; }
            if (ti.maxTextureSize != 2048) { ti.maxTextureSize = 2048; dirty = true; }
            if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }

        /// <summary>URP Lit material for one hiker slot (atlas carries the colour); null for unknown slots.</summary>
        static Material HikerMaterial(string slotName)
        {
            string key = slotName.Replace(" (Instance)", "");
            int dot = key.IndexOf('.');
            if (dot > 0) key = key.Substring(0, dot);
            if (!HikerSlots.TryGetValue(key, out var spec)) return null;

            var baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(NpcHikerTexDir + "/HikerCharacter_BaseColor.png");
            var nrmTex = AssetDatabase.LoadAssetAtPath<Texture2D>(NpcHikerTexDir + "/HikerCharacter_Normal.png");
            var aoTex = AssetDatabase.LoadAssetAtPath<Texture2D>(NpcHikerTexDir + "/HikerCharacter_AO.png");

            var m = Mat("L_" + key, LitShader, baseTex != null ? Color.white : H(spec.hex), spec.smooth);
            if (baseTex != null)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", baseTex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", baseTex);
            }
            if (nrmTex != null && m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", nrmTex);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1f);
                m.EnableKeyword("_NORMALMAP");
            }
            if (aoTex != null && m.HasProperty("_OcclusionMap"))
            {
                m.SetTexture("_OcclusionMap", aoTex);
                if (m.HasProperty("_OcclusionStrength")) m.SetFloat("_OcclusionStrength", 1f);
                m.EnableKeyword("_OCCLUSIONMAP");
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static ModelImporter GetModelImporter(string path)
        {
            var mi = AssetImporter.GetAtPath(path) as ModelImporter;
            if (mi != null) return mi;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetImporter.GetAtPath(path) as ModelImporter;
        }

        static T LoadSubAsset<T>(string path) where T : Object
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var t = o as T;
                if (t != null && !t.name.StartsWith("__preview__")) return t;
            }
            return null;
        }

        static AnimationClip ImportNpcClip(string path, string clipName, bool loop, Avatar avatar)
        {
            var mi = GetModelImporter(path);
            if (mi == null) return null;

            bool dirty = false;
            if (mi.animationType != ModelImporterAnimationType.Human) { mi.animationType = ModelImporterAnimationType.Human; dirty = true; }
            // Mixamo clips carry their own skeleton. Copying the character's avatar only works when the
            // transform hierarchies match exactly (they don't for the Blender-exported hiker, which has
            // an extra "Armature" root), so each clip builds its own humanoid avatar and Unity's
            // humanoid retargeting maps it onto whichever character model is used.
            if (NpcIsHiker)
            {
                if (mi.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel) { mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel; dirty = true; }
            }
            else
            {
                if (mi.avatarSetup != ModelImporterAvatarSetup.CopyFromOther) { mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther; dirty = true; }
                if (mi.sourceAvatar != avatar) { mi.sourceAvatar = avatar; dirty = true; }
            }
            if (!mi.importAnimation) { mi.importAnimation = true; dirty = true; }
            if (dirty) mi.SaveAndReimport();

            var current = mi.clipAnimations;
            var source = current != null && current.Length > 0 ? current : mi.defaultClipAnimations;
            if (source == null || source.Length == 0) return null;

            var c = source[0];
            bool changed = current == null || current.Length != 1
                || c.name != clipName || c.loopTime != loop
                || !c.lockRootRotation || !c.keepOriginalOrientation
                || !c.lockRootHeightY || !c.keepOriginalPositionY
                || !c.lockRootPositionXZ || !c.keepOriginalPositionXZ;

            if (changed)
            {
                c.name = clipName;
                c.loopTime = loop;
                c.lockRootRotation = true;
                c.keepOriginalOrientation = true;
                c.lockRootHeightY = true;
                c.keepOriginalPositionY = true;
                c.lockRootPositionXZ = true;
                c.keepOriginalPositionXZ = true;
                mi.clipAnimations = new[] { c };
                mi.SaveAndReimport();
            }

            return LoadSubAsset<AnimationClip>(path);
        }

        static AnimatorController BuildNpcController(Dictionary<string, AnimationClip> clips)
        {
            Folder(NpcArtDir);
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(NpcControllerPath);
            if (ctrl == null || ctrl.layers.Length == 0 || ctrl.layers[0].stateMachine == null)
            {
                AssetDatabase.DeleteAsset(NpcControllerPath);
                ctrl = AnimatorController.CreateAnimatorControllerAtPath(NpcControllerPath);
            }
            if (ctrl == null)
            {
                Debug.LogError("[SplintIt] Could not create " + NpcControllerPath);
                return null;
            }

            while (ctrl.layers.Length > 1) ctrl.RemoveLayer(ctrl.layers.Length - 1);
            foreach (var p in ctrl.parameters) ctrl.RemoveParameter(p);

            var layers = ctrl.layers;
            layers[0].iKPass = true;
            ctrl.layers = layers;

            var sm = ctrl.layers[0].stateMachine;
            foreach (var t in sm.anyStateTransitions) sm.RemoveAnyStateTransition(t);
            foreach (var t in sm.entryTransitions) sm.RemoveEntryTransition(t);
            foreach (var child in sm.stateMachines) sm.RemoveStateMachine(child.stateMachine);
            foreach (var child in sm.states) sm.RemoveState(child.state);

            AnimatorState first = null;
            for (int i = 0; i < NpcClipFiles.Length; i++)
            {
                string stateName = NpcClipFiles[i].state;
                var st = sm.AddState(stateName, new Vector3(300f, 60f * i, 0f));
                AnimationClip clip;
                clips.TryGetValue(stateName, out clip);
                st.motion = clip;
                if (first == null) first = st;
            }
            sm.defaultState = first;

            EditorUtility.SetDirty(sm);
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        static Transform FindBone(Animator animator, Transform model, HumanBodyBones bone, string nameSuffix)
        {
            var t = animator != null ? animator.GetBoneTransform(bone) : null;
            if (t != null) return t;
            foreach (var c in model.GetComponentsInChildren<Transform>(true))
                if (c.name.EndsWith(nameSuffix)) return c;
            return null;
        }

        static bool ModelBounds(Transform model, out Bounds bounds)
        {
            bounds = new Bounds();
            bool has = false;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (!has) { bounds = r.bounds; has = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return has && bounds.size.y > 0.3f && bounds.size.y < 5f;
        }

        static float ModelTop(Transform root, Transform model, Animator animator)
        {
            Bounds b;
            if (ModelBounds(model, out b)) return b.max.y - root.position.y;
            var head = FindBone(animator, model, HumanBodyBones.Head, "Head");
            var footL = FindBone(animator, model, HumanBodyBones.LeftFoot, "LeftFoot");
            var footR = FindBone(animator, model, HumanBodyBones.RightFoot, "RightFoot");
            if (head == null || footL == null || footR == null) return NpcTargetHeight;
            float feet = Mathf.Min(footL.position.y, footR.position.y);
            return (head.position.y - feet) * 1.2f + feet - root.position.y;
        }

        static float ModelHeight(Transform root, Transform model, Animator animator)
        {
            Bounds b;
            if (ModelBounds(model, out b)) return b.size.y;
            return ModelTop(root, model, animator) - (model.position.y - root.position.y);
        }

        static NpcRefs BuildHumanoidNpc(Transform props, Avatar avatar, AnimatorController controller)
        {
            var root = new GameObject("NPC_InjuredHiker").transform;
            root.SetParent(props, false);
            root.position = NpcPos;
            root.rotation = Quaternion.Euler(0, 180, 0);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(NpcCharacterPath);
            var modelGo = PrefabUtility.InstantiatePrefab(prefab, root) as GameObject;
            if (modelGo == null) modelGo = Object.Instantiate(prefab, root);
            modelGo.name = "Model";
            var model = modelGo.transform;
            model.localPosition = NpcModelOffset;
            model.localRotation = Quaternion.identity;
            model.localScale = Vector3.one;

            var gray = L("CharacterGray", "#A8A8AC", 0.2f);
            foreach (var r in modelGo.GetComponentsInChildren<Renderer>(true))
            {
                var src = r.sharedMaterials;
                var slots = new Material[Mathf.Max(1, src.Length)];
                for (int i = 0; i < slots.Length; i++)
                    slots[i] = (NpcIsHiker && i < src.Length && src[i] != null) ? HikerMaterial(src[i].name) ?? gray : gray;
                r.sharedMaterials = slots;
            }
            if (NpcIsHiker)
            {
                var smr = modelGo.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr != null && smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > 0)
                    modelGo.AddComponent<NpcFaceExpression>();
            }

            var animator = modelGo.GetComponent<Animator>();
            if (animator == null) animator = modelGo.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.updateMode = AnimatorUpdateMode.Normal;

            float height = ModelHeight(root, model, animator);
            if (height > 0.01f && (height < NpcMinHeight || height > NpcMaxHeight))
            {
                model.localScale = Vector3.one * (NpcTargetHeight / height);
                Debug.Log("[SplintIt] NPC model was " + height.ToString("0.00") + " m tall; scaled by " + model.localScale.x.ToString("0.###") + " to " + NpcTargetHeight + " m.");
            }
            float top = ModelTop(root, model, animator);

            var handTarget = new GameObject("ArmIK_HandTarget").transform;
            handTarget.SetParent(root, false);
            handTarget.localPosition = ArmLocal + new Vector3(0f, 0f, 0.14f);
            handTarget.localRotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);

            var elbowHint = new GameObject("ArmIK_ElbowHint").transform;
            elbowHint.SetParent(root, false);
            elbowHint.localPosition = ArmLocal + new Vector3(0.25f, -0.15f, -0.2f);
            elbowHint.localRotation = Quaternion.identity;

            var armIK = modelGo.AddComponent<HumanoidArmIK>();
            armIK.handTarget = handTarget;
            armIK.elbowHint = elbowHint;
            armIK.lookTarget = null;
            armIK.weight = 1f;

            var rag = root.gameObject.AddComponent<RagdollController>();
            rag.animator = animator;
            rag.armIK = armIK;
            rag.visualRoot = model;
            rag.recoverSeconds = 1.2f;

            var band = Prim(PrimitiveType.Cylinder, "InjuryBand", root, ArmLocal, new Vector3(0.11f, 0.008f, 0.11f), U("InjuryBand", "#FF8A00"), false);
            band.transform.localRotation = Quaternion.Euler(90, 0, 0);
            var lowerArm = FindBone(animator, model, HumanBodyBones.RightLowerArm, "RightForeArm");
            var hand = FindBone(animator, model, HumanBodyBones.RightHand, "RightHand");
            if (lowerArm != null)
            {
                if (hand != null)
                {
                    Vector3 along = hand.position - lowerArm.position;
                    band.transform.position = lowerArm.position + along * 0.5f;
                    if (along.sqrMagnitude > 1e-6f) band.transform.rotation = Quaternion.FromToRotation(Vector3.up, along);
                }
                else band.transform.position = lowerArm.position;
                band.transform.SetParent(lowerArm, true);
            }
            else
            {
                Debug.LogWarning("[SplintIt] RightLowerArm bone not found on the NPC model; the injury band stays at the default arm position.");
            }

            var badge = NewCanvas("InjuryBadge", root, root.TransformPoint(ArmLocal + new Vector3(0, 0.20f, 0)), Quaternion.identity, new Vector2(140, 140), 0.001f, false);
            badge.gameObject.AddComponent<Billboard>();
            var badgeBg = Bg(badge.transform, "Bg", H("#FF8A00"));
            var badgeText = Txt(badge.transform, "Symbol", "!", 110, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Bold, "#FFFFFF");

            var bubble = NewCanvas("SpeechBubble", root, root.TransformPoint(new Vector3(0, top + 0.25f, 0)), Quaternion.identity, new Vector2(760, 170), 0.001f, false);
            bubble.gameObject.AddComponent<Billboard>();
            Bg(bubble.transform, "Bg", new Color(0.08f, 0.1f, 0.16f, 0.9f));
            var speech = Txt(bubble.transform, "Text", "", 46, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Normal, "#FFFFFF");

            var reaction = root.gameObject.AddComponent<NpcReaction>();
            reaction.swayRoot = null;
            reaction.speechBubble = bubble.gameObject;
            reaction.speechText = speech;
            reaction.badgeText = badgeText;
            reaction.badgeBackground = badgeBg;
            reaction.bandRenderer = band.GetComponent<Renderer>();
            reaction.bandHurtMaterial = U("InjuryBand", "#FF8A00");
            reaction.bandReliefMaterial = U("InjuryOk", "#2ED47A");

            // moving frame on the injured forearm: zones, placed items and the bending wraps follow it.
            // Radius comes from the ragdoll's forearm capsule at runtime; the skinned forearm tapers to the wrist.
            var frame = root.gameObject.AddComponent<ForearmFrame>();
            frame.animator = animator;
            frame.elbow = lowerArm;
            frame.wrist = hand;
            frame.fallbackRadius = 0.04f;
            frame.elbowScale = 1.1f;
            frame.wristScale = 0.82f;

            var aligner = root.gameObject.AddComponent<ArmZoneAligner>();
            aligner.animator = animator;
            aligner.frame = frame;
            aligner.injuryBand = band.transform;

            return new NpcRefs { root = root, reaction = reaction, ragdoll = rag, animator = animator, aligner = aligner };
        }

        static void WireNpcZones(NpcRefs npc, ZoneRefs zones)
        {
            if (npc == null || zones == null) return;
            var frame = npc.root != null ? npc.root.GetComponent<ForearmFrame>() : null;
            foreach (var z in new[] { zones.support, zones.padding, zones.strapUpper, zones.strapLower })
                if (z != null) z.arm = frame;
            if (npc.aligner == null) return;
            npc.aligner.support = zones.support;
            npc.aligner.padding = zones.padding;
            npc.aligner.strapUpper = zones.strapUpper;
            npc.aligner.strapLower = zones.strapLower;
            if (npc.ragdoll != null) npc.ragdoll.zoneAligner = npc.aligner;
        }
    }
}
