using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        const string TutScenePath = Root + "/Scenes/Tutorial.unity";
        const string TutHikingScenePath = Root + "/Scenes/HikingDemo.unity";
        const string TutMeshFolder = "Meshes/Tutorial";
        static readonly Vector2 TutTableCenter = new Vector2(0f, 0.65f);
        static readonly Vector2 TutTableSize = new Vector2(1.5f, 0.7f);
        static readonly Vector3 TutArmBase = new Vector3(0.15f, 0f, 0.64f);
        const float TutArmLift = 0.09f;

        class TutUi
        {
            public GameObject stepPanel, finishPanel, progressRoot;
            public TMP_Text stepChip, stepTitle, stepBody, statusText, actionLabel, skipLabel, finishBody;
            public Image statusBackground, progressFillImage, skipFace;
            public RectTransform progressFill;
            public Image[] dots;
            public Graphic actionPulse;
            public Button actionButton, repeatButton, skipButton, exitButton, finishHikingButton, finishRepeatButton;
        }

        class TutItems
        {
            public SplintItem branch, jacket, belt, scarf;
            public GameObject branchGlow, jacketGlow, beltGlow, scarfGlow;
        }

        [MenuItem("SplintIt/Build Tutorial Scene")]
        public static void BuildTutorial()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[SplintIt] Leave Play mode before building the tutorial scene.");
                return;
            }
            if (TMP_Settings.instance == null)
            {
                EditorUtility.DisplayDialog("SplintIt",
                    "TextMeshPro Essential Resources are missing.\n\nOpen Window > TextMeshPro > Import TMP Essential Resources, then run this menu item again.", "OK");
                return;
            }

            rng = new System.Random(23);
            mats.Clear();
            meshes.Clear();
            string previousMeshDir = meshDir;
            meshDir = TutMeshFolder;
            try
            {
                Folder(Root + "/Scenes"); Folder(Root + "/Materials"); Folder(Root + "/" + TutMeshFolder);

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var env = new GameObject("Environment").transform;
                BuildLighting(env);
                TutEnvironment(env);

                var props = new GameObject("Props").transform;
                Table(props, "TutTable", TutTableCenter, TutTableSize, "#EADFC6");
                TutTableLabels(props);
                var arm = TutBuildArm(props);
                foreach (var t in env.GetComponentsInChildren<Transform>())
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
                foreach (var t in props.GetComponentsInChildren<Transform>())
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
                BuildPostVolume(env);

                var zones = TutBuildZones(props, arm);
                var items = TutBuildItems(props);
                GameObject practiceGlow, practiceMarker;
                var practice = TutBuildPractice(props, out practiceGlow, out practiceMarker);

                var rig = EnsureRig();
                KeepEnvironmentName(env);
                var ui = TutBuildUi();
                TutWire(zones, items, practice, practiceGlow, practiceMarker, ui);

                EditorSceneManager.SaveScene(scene, TutScenePath);
                TutBuildSettings();
                AssetDatabase.SaveAssets();

                Debug.Log("[SplintIt] Scene built: " + TutScenePath + (rig == null ? "  (NO XR ORIGIN FOUND)" : ""));
                if (SceneView.lastActiveSceneView != null)
                    SceneView.lastActiveSceneView.ShowNotification(new GUIContent("Tutorial scene built"), 4f);
            }
            finally
            {
                meshDir = previousMeshDir;
            }
        }

        static void TutBuildSettings()
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            list.RemoveAll(s => s.path == TutScenePath);
            int hiking = list.FindIndex(s => s.path == TutHikingScenePath);
            if (hiking < 0 && File.Exists(TutHikingScenePath))
            {
                list.Insert(0, new EditorBuildSettingsScene(TutHikingScenePath, true));
                hiking = 0;
            }
            else if (hiking > 0)
            {
                var h = list[hiking];
                list.RemoveAt(hiking);
                list.Insert(0, h);
                hiking = 0;
            }
            list.Insert(hiking < 0 ? list.Count : hiking + 1, new EditorBuildSettingsScene(TutScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        static void TutEnvironment(Transform env)
        {
            var grass = L("TutGrass", "#8AB36A", 0.05f);
            var ground = MeshObj("Ground", BlobDisc("Tut_Ground", 40, 0.05f, 21), env, Vector3.zero, new Vector3(36f, 1f, 36f), grass, Quaternion.identity, false);
            ground.GetComponent<MeshRenderer>().receiveShadows = true;
            var floor = new GameObject("FloorCollider");
            floor.transform.SetParent(env, false);
            var bc = floor.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, -0.05f, 0f);
            bc.size = new Vector3(60f, 0.1f, 60f);

            Prim(PrimitiveType.Cylinder, "DeckRim", env, new Vector3(0f, 0.006f, 0.35f), new Vector3(3.9f, 0.006f, 3.9f), L("TutDeckRim", "#9C7A55", 0.1f), false);
            Prim(PrimitiveType.Cylinder, "Deck", env, new Vector3(0f, 0.012f, 0.35f), new Vector3(3.7f, 0.006f, 3.7f), L("TutDeck", "#CDAE84", 0.15f), false);
            Prim(PrimitiveType.Cylinder, "PlayerSpot", env, new Vector3(0f, 0.02f, 0f), new Vector3(0.7f, 0.002f, 0.7f), L("TutSpot", "#5B86B8", 0.1f), false);

            var trunk = L("TutTrunk", "#7A5638", 0.08f);
            var pine = L("TutPine", "#4E8A57", 0.05f);
            var pineTop = L("TutPineTop", "#63A062", 0.05f);
            var canopy = L("TutCanopy", "#86B653", 0.06f);
            var rock = L("TutRock", "#A6A198", 0.1f);
            Mesh cone = Cone("Tut_PineCone", 7, 1f, 1.6f, 0.05f);
            for (int i = 0; i < 20; i++)
            {
                float a = (i * 18f + Rf(-6f, 6f)) * Mathf.Deg2Rad;
                float d = Rf(6.5f, 12f);
                var p = new Vector3(Mathf.Sin(a) * d, 0f, Mathf.Cos(a) * d);
                float s = Rf(0.9f, 1.5f);
                var t = new GameObject(i % 3 == 0 ? "Tree" : "Pine").transform;
                t.SetParent(env, false);
                t.position = p;
                t.rotation = Quaternion.Euler(0f, Rf(0f, 360f), 0f);
                if (i % 3 == 0)
                {
                    Prim(PrimitiveType.Cylinder, "Trunk", t, new Vector3(0, 0.9f * s, 0), new Vector3(0.25f * s, 0.9f * s, 0.25f * s), trunk, false);
                    MeshObj("Canopy", Ico(1 + i % 3), t, new Vector3(0, 2.3f * s, 0), new Vector3(1.5f * s, 1.25f * s, 1.5f * s), canopy, Quaternion.identity);
                }
                else
                {
                    Prim(PrimitiveType.Cylinder, "Trunk", t, new Vector3(0, 0.6f * s, 0), new Vector3(0.2f * s, 0.6f * s, 0.2f * s), trunk, false);
                    MeshObj("Tier1", cone, t, new Vector3(0, 0.9f * s, 0), Vector3.one * 1.15f * s, pine, Quaternion.identity);
                    MeshObj("Tier2", cone, t, new Vector3(0, 1.7f * s, 0), Vector3.one * 0.85f * s, pine, Quaternion.Euler(0, 25, 0));
                    MeshObj("Tier3", cone, t, new Vector3(0, 2.4f * s, 0), Vector3.one * 0.6f * s, pineTop, Quaternion.Euler(0, 50, 0));
                }
            }
            for (int i = 0; i < 7; i++)
            {
                float a = (i * 51f + 20f) * Mathf.Deg2Rad;
                float d = Rf(3.2f, 5.5f);
                float s = Rf(0.25f, 0.7f);
                MeshObj("Rock", Ico(1 + i % 3), env, new Vector3(Mathf.Sin(a) * d, s * 0.2f, Mathf.Cos(a) * d), new Vector3(s, s * 0.6f, s), rock, Quaternion.Euler(0, Rf(0, 360), 0));
            }
        }

        static void TutTableLabels(Transform props)
        {
            float y = TableTop + 0.004f;
            var sup = NewCanvas("SuppliesLabel", props, new Vector3(-0.42f, y, 0.355f), Quaternion.Euler(90, 0, 0), new Vector2(400, 70), 0.001f, false);
            Txt(sup.transform, "Text", "TRAINING ITEMS", 44, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Bold, "#8A5A2B");
            var arm = NewCanvas("ArmLabel", props, new Vector3(TutArmBase.x, y, 0.33f), Quaternion.Euler(90, 0, 0), new Vector2(400, 60), 0.001f, false);
            Txt(arm.transform, "Text", "TRAINING ARM", 40, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Bold, "#8A5A2B");
            var prac = NewCanvas("PracticeLabel", props, new Vector3(0.53f, y, 0.335f), Quaternion.Euler(90, 0, 0), new Vector2(300, 60), 0.001f, false);
            Txt(prac.transform, "Text", "PRACTICE", 40, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Bold, "#8A5A2B");
        }

        static Transform TutBuildArm(Transform props)
        {
            var root = new GameObject("TrainingArm").transform;
            root.SetParent(props, false);
            root.position = TutArmBase;
            root.rotation = Quaternion.Euler(0f, 180f, 0f);

            float T = TableTop;
            float y = T + TutArmLift;
            var skin = L("TutMannequin", "#D9C3A2", 0.3f);
            var joint = L("TutMannequinJoint", "#B99B75", 0.25f);
            var stand = L("TutStand", "#56657A", 0.35f);

            var plate = Prim(PrimitiveType.Cube, "StandBase", root, new Vector3(0f, T + 0.006f, -0.02f), new Vector3(0.14f, 0.012f, 0.40f), stand);
            plate.name = "StandBase";
            for (int s = -1; s <= 1; s += 2)
            {
                Prim(PrimitiveType.Cylinder, "StandPost", root, new Vector3(0f, T + 0.032f, s * 0.11f), new Vector3(0.024f, 0.022f, 0.024f), stand, false);
                Prim(PrimitiveType.Cube, "StandCradle", root, new Vector3(0f, T + 0.056f, s * 0.11f), new Vector3(0.075f, 0.008f, 0.035f), joint, false);
            }

            var fore = Prim(PrimitiveType.Capsule, "Forearm", root, new Vector3(0f, y, 0f), new Vector3(0.08f, 0.15f, 0.08f), skin);
            fore.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Prim(PrimitiveType.Sphere, "Wrist", root, new Vector3(0f, y, 0.165f), Vector3.one * 0.06f, joint, false);
            var palm = Prim(PrimitiveType.Sphere, "Hand", root, new Vector3(0f, y - 0.004f, 0.215f), new Vector3(0.085f, 0.034f, 0.105f), skin);
            palm.name = "Hand";
            var thumb = Prim(PrimitiveType.Capsule, "Thumb", root, new Vector3(0.045f, y, 0.2f), new Vector3(0.022f, 0.03f, 0.022f), skin, false);
            thumb.transform.localRotation = Quaternion.Euler(70f, 0f, -35f);
            Prim(PrimitiveType.Sphere, "Elbow", root, new Vector3(0f, y + 0.004f, -0.165f), Vector3.one * 0.085f, joint, false);
            var upper = Prim(PrimitiveType.Capsule, "UpperArmStub", root, new Vector3(0f, y + 0.055f, -0.215f), new Vector3(0.085f, 0.07f, 0.085f), skin, false);
            upper.transform.localRotation = Quaternion.Euler(-50f, 0f, 0f);
            Prim(PrimitiveType.Cylinder, "UpperArmCap", root, new Vector3(0f, y + 0.1f, -0.25f), new Vector3(0.088f, 0.004f, 0.088f), joint, false).transform.localRotation = Quaternion.Euler(-50f, 0f, 0f);

            // forearm frame (elbow sphere -> wrist sphere) so straps / padding bend around the training arm
            var elbowPoint = new GameObject("ElbowPoint").transform;
            elbowPoint.SetParent(root, false);
            elbowPoint.localPosition = new Vector3(0f, y, -0.165f);
            var wristPoint = new GameObject("WristPoint").transform;
            wristPoint.SetParent(root, false);
            wristPoint.localPosition = new Vector3(0f, y, 0.165f);
            var frame = root.gameObject.AddComponent<ForearmFrame>();
            frame.elbow = elbowPoint;
            frame.wrist = wristPoint;
            frame.radiusSource = fore.GetComponent<Collider>();
            return root;
        }

        static ZoneRefs TutBuildZones(Transform props, Transform arm)
        {
            var z = new ZoneRefs();
            Vector3 a = new Vector3(0f, TableTop + TutArmLift, 0f);
            z.support = Zone(arm, "Zone_Support", ZoneKind.Support, a + new Vector3(0, 0.065f, 0), true, 0.22f, GhostCylinder("Tut_GhostSupport", 0.03f, 0.52f, 2));
            z.padding = Zone(arm, "Zone_Padding", ZoneKind.Padding, a + new Vector3(0, 0.115f, 0), true, 0.22f, GhostRoot(GhostPadMesh(new Vector3(0.30f, 0.012f, 0.27f))));
            z.strapUpper = Zone(arm, "Zone_StrapUpper", ZoneKind.StrapUpper, a + new Vector3(0, 0.045f, -0.09f), true, 0.13f, GhostCylinder("Tut_GhostStrap", 0.105f, 0.02f, 0));
            z.strapLower = Zone(arm, "Zone_StrapLower", ZoneKind.StrapLower, a + new Vector3(0, 0.045f, 0.09f), true, 0.13f, GhostCylinder("Tut_GhostStrap", 0.105f, 0.02f, 0));
            z.prep = Zone(props, "Zone_Prep", ZoneKind.Prep, new Vector3(0.50f, TableTop + 0.03f, 0.86f), false, 0.12f, null);
            var frame = arm.GetComponent<ForearmFrame>();
            z.support.arm = frame; z.padding.arm = frame; z.strapUpper.arm = frame; z.strapLower.arm = frame;
            return z;
        }

        static TutItems TutBuildItems(Transform props)
        {
            var parent = new GameObject("Items").transform;
            parent.SetParent(props, false);
            float T = TableTop;
            var r = new TutItems();

            r.branch = NewItem(parent, "Item_Branch", "Branch", ItemRole.RigidSupport, new Vector3(-0.62f, T + 0.03f, 0.66f), 0f, 0.5f,
                "stiff and long enough to support the forearm.", "");
            ItemPart("Model", r.branch.transform, BranchMesh(), new[] { ItemLit("Bark", "#8B5530"), ItemLit("BarkDark", "#5E3519"), ItemGlow("CutWood", "#F6D7A0", 0.18f, 0.15f), ItemLit("Leaf", "#5FD35A") });
            var bcap = r.branch.gameObject.AddComponent<CapsuleCollider>();
            bcap.direction = 2; bcap.radius = 0.026f; bcap.height = 0.5f;

            r.jacket = NewItem(parent, "Item_Jacket", "Jacket", ItemRole.Padding, new Vector3(-0.36f, T + 0.03f, 0.86f), 0f, 0.26f,
                "soft, so it can pad the arm against the hard support.", "");
            var jModel = ItemPart("Model", r.jacket.transform, JacketMesh(), new[] { ItemLit("Jacket", "#FF5A36", 0.1f), ItemLit("JacketDark", "#C23A1E", 0.1f), ItemLit("JacketLining", "#FFE2B8", 0.1f), ItemGlow("Zip", "#FFD23F", 0.25f, 0.6f), ItemLit("JacketSleeve", "#FF7E57", 0.1f) });
            jModel.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var jbox = r.jacket.gameObject.AddComponent<BoxCollider>();
            jbox.size = new Vector3(0.26f, 0.06f, 0.24f); jbox.center = new Vector3(0, 0.005f, 0);
            CollectLoose(r.jacket);
            AddPaddingWrap(r.jacket, 0.03f, 0, 2, 1);

            r.scarf = NewItem(parent, "Item_Scarf", "Scarf", ItemRole.Strap, new Vector3(-0.33f, T + 0.03f, 0.62f), 0f, 0.55f,
                "long and flexible, so it can tie the splint in place.", "");
            ItemPart("Model", r.scarf.transform, ScarfMesh(), new[] { ItemLit("ScarfPurple", "#B23BDA"), ItemLit("ScarfCream", "#FFF4E0"), ItemLit("ScarfPink", "#FF6FAE") });
            var sc = r.scarf.gameObject.AddComponent<BoxCollider>(); sc.size = new Vector3(0.55f, 0.04f, 0.10f);
            Band(r.scarf, "Scarf");
            CollectLoose(r.scarf);

            r.belt = NewItem(parent, "Item_Belt", "Belt", ItemRole.Strap, new Vector3(-0.33f, T + 0.03f, 0.44f), 0f, 0.45f,
                "strong enough to hold the splint firmly.", "");
            ItemPart("Model", r.belt.transform, BeltMesh(), new[] { ItemLit("Leather", "#7A4320"), ItemLit("LeatherDark", "#3E2210"), ItemLit("Stitch", "#F2C98A"), ItemGlow("Metal", "#E3E6EE", 0.15f, 0.7f) });
            var bc = r.belt.gameObject.AddComponent<BoxCollider>(); bc.size = new Vector3(0.45f, 0.03f, 0.06f); bc.center = new Vector3(0, -0.002f, 0);
            Band(r.belt, "Belt");
            CollectLoose(r.belt);

            r.branchGlow = TutOutline(r.branch.transform, r.branch);
            r.jacketGlow = TutOutline(r.jacket.transform, r.jacket);
            r.beltGlow = TutOutline(r.belt.transform, r.belt);
            r.scarfGlow = TutOutline(r.scarf.transform, r.scarf);
            return r;
        }

        static XRGrabInteractable TutBuildPractice(Transform props, out GameObject glow, out GameObject marker)
        {
            var root = new GameObject("Practice_TrainingSplint");
            root.transform.SetParent(props, false);
            root.transform.SetPositionAndRotation(new Vector3(0.53f, TableTop + 0.022f, 0.54f), Quaternion.identity);
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.25f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            var foam = L("TutFoam", "#FF8A3D", 0.2f);
            var band = L("TutFoamBand", "#FFF1D8", 0.2f);
            Prim(PrimitiveType.Cube, "Body", root.transform, Vector3.zero, new Vector3(0.09f, 0.04f, 0.32f), foam, false);
            for (int s = -1; s <= 1; s += 2)
                Prim(PrimitiveType.Cube, "Band", root.transform, new Vector3(0f, 0f, s * 0.1f), new Vector3(0.094f, 0.044f, 0.026f), band, false);
            var box = root.AddComponent<BoxCollider>();
            box.size = new Vector3(0.09f, 0.04f, 0.32f);

            var grab = root.AddComponent<XRGrabInteractable>();
            grab.selectMode = UnityEngine.XR.Interaction.Toolkit.Interactables.InteractableSelectMode.Multiple;
            grab.useDynamicAttach = true;
            grab.throwOnDetach = false;

            marker = new GameObject("HintMarker");
            marker.transform.SetParent(root.transform, false);
            marker.transform.localPosition = new Vector3(0, 0.30f, 0);
            ItemPart("Arrow", marker.transform, HintArrowMesh(), new[] { U("Hint", "#FFE600"), U("HintEdge", "#FF9F1C") }, false);
            marker.AddComponent<ItemHintBob>();
            marker.SetActive(false);

            glow = TutOutline(root.transform, null);
            return grab;
        }

        static GameObject TutOutline(Transform root, SplintItem item)
        {
            var hl = new GameObject("TutorialHighlight");
            hl.transform.SetParent(root, false);
            var mat = GhostMat("TutGlow", "#FFD84D", 0.45f);
            var sources = new List<MeshFilter>(root.GetComponentsInChildren<MeshFilter>(true));
            foreach (var mf in sources)
            {
                if (mf.sharedMesh == null || mf.GetComponent<MeshRenderer>() == null) continue;
                var t = mf.transform;
                if (t.IsChildOf(hl.transform)) continue;
                if (t.name == "Arrow" || (t.parent != null && t.parent.name == "HintMarker")) continue;
                if (item != null && item.hintMarker != null && t.IsChildOf(item.hintMarker.transform)) continue;
                if (item != null && item.wrappedVisual != null && t.IsChildOf(item.wrappedVisual.transform)) continue;

                Vector3 lp = root.InverseTransformPoint(t.position);
                Quaternion lr = Quaternion.Inverse(root.rotation) * t.rotation;
                Vector3 ls = new Vector3(t.lossyScale.x / root.lossyScale.x, t.lossyScale.y / root.lossyScale.y, t.lossyScale.z / root.lossyScale.z);
                Bounds b = mf.sharedMesh.bounds;
                Vector3 ext = Vector3.Scale(b.extents, ls);
                Vector3 k = new Vector3(Puff(ext.x), Puff(ext.y), Puff(ext.z));
                Vector3 ls2 = Vector3.Scale(ls, k);
                Vector3 shift = lr * (Vector3.Scale(b.center, ls) - Vector3.Scale(b.center, ls2));

                var go = new GameObject("Glow_" + mf.name);
                go.transform.SetParent(hl.transform, false);
                go.transform.localPosition = lp + shift;
                go.transform.localRotation = lr;
                go.transform.localScale = ls2;
                go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var r = go.AddComponent<MeshRenderer>();
                var arr = new Material[Mathf.Max(1, mf.sharedMesh.subMeshCount)];
                for (int i = 0; i < arr.Length; i++) arr[i] = mat;
                r.sharedMaterials = arr;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            var pulse = hl.AddComponent<GhostPulse>();
            pulse.scaleAmount = 0.02f;
            pulse.minAlpha = 0.35f;
            hl.SetActive(false);
            return hl;
        }

        static float Puff(float extent)
        {
            if (extent < 0.0005f) return 1f;
            return (extent + 0.007f) / extent;
        }

        static TutUi TutBuildUi()
        {
            EnsureUiKit();
            var ui = new TutUi();
            var uiRoot = new GameObject("VR_UI").transform;
            Vector3 pos = UiOrbit(26f, 1.18f, 1.52f);
            var board = NewCanvas("TutorialBoard", uiRoot, pos, UiFace(pos), new Vector2(1040, 880), 0.0007f, true);

            var step = UiPanelRoot(board.transform, "StepPanel");
            var s = step.transform;
            UiCard(s, "Card", 0, 0, 1040, 880, 44, true);
            var header = UiHeaderStrip(s, 18, 18, 1004, 128, new Color(UiStyle.Guided.r, UiStyle.Guided.g, UiStyle.Guided.b, 0.32f));
            UiImg(s, "LogoTile", uiRoundSprite, H("#1F9D63"), 40, 34, 96, 96, 24);
            UiIcon(s, "LogoIcon", "play", Color.white, 62, 52, 60);
            UiLabel(s, "Title", "Tutorial", 54, TextAlignmentOptions.BottomLeft, 160, 26, 400, 64, FontStyles.Bold, UiTextHex);
            UiLabel(s, "Subtitle", "Learn the basics  ·  no timer", 26, TextAlignmentOptions.TopLeft, 160, 92, 400, 42, FontStyles.Normal, UiMutedHex);
            UiImg(s, "ChipBg", uiRoundSprite, UiA("#0A0F18", 0.88f), 570, 46, 264, 64, 32);
            ui.stepChip = UiLabel(s, "StepChip", "STEP 1 OF 10", 28, TextAlignmentOptions.Center, 570, 46, 264, 64, FontStyles.Bold, UiTextHex);
            ui.stepChip.textWrappingMode = TextWrappingModes.NoWrap;
            TMP_Text exitLabel;
            ui.exitButton = UiButton(s, "ExitButton", "EXIT", null, UiSlateDarkHex, 850, 36, 154, 92, 30, null, out exitLabel);
            var accent = step.AddComponent<UiAccent>();
            accent.tinted = new Graphic[] { header };

            ui.dots = new Image[TutorialFlow.StepCount];
            for (int i = 0; i < ui.dots.Length; i++)
                ui.dots[i] = UiImg(s, "Dot" + (i + 1), uiRoundSprite, i == 0 ? UiStyle.Guided : new Color(0.17f, 0.21f, 0.28f, 1f), 40 + i * 97, 162, 87, 14, 7);

            ui.stepTitle = UiLabel(s, "StepTitle", UiStyle.Icon("info", UiStyle.InfoText) + "  Select a button", 44, TextAlignmentOptions.MidlineLeft, 48, 192, 944, 72, FontStyles.Bold, UiTextHex);
            ui.stepBody = UiLabel(s, "StepBody", "Point at the green <b>SELECT ME</b> button below and press it.", 30, TextAlignmentOptions.TopLeft, 50, 268, 940, 196, FontStyles.Normal, UiBodyHex);
            ui.stepBody.lineSpacing = 4f;
            ui.stepBody.fontSizeMin = 18f;

            ui.statusBackground = UiImg(s, "StatusBg", uiRoundSprite, new Color(0.11f, 0.15f, 0.22f, 1f), 40, 472, 960, 84, 26);
            ui.statusText = UiLabel(s, "Status", UiStyle.Icon("next", UiStyle.InfoText) + "  Waiting for you to press the button.", 29, TextAlignmentOptions.MidlineLeft, 66, 474, 912, 80, FontStyles.Normal, UiTextHex);
            ui.statusText.fontSizeMin = 18f;

            var bar = UiImg(s, "Progress", uiRoundSprite, UiA("#0A0F18", 0.9f), 40, 570, 960, 16, 8);
            ui.progressRoot = bar.gameObject;
            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(bar.transform, false);
            ui.progressFill = fillGo.GetComponent<RectTransform>();
            ui.progressFill.anchorMin = Vector2.zero;
            ui.progressFill.anchorMax = new Vector2(0f, 1f);
            ui.progressFill.offsetMin = Vector2.zero;
            ui.progressFill.offsetMax = Vector2.zero;
            ui.progressFillImage = fillGo.GetComponent<Image>();
            ui.progressFillImage.sprite = uiRoundSprite;
            ui.progressFillImage.type = Image.Type.Sliced;
            ui.progressFillImage.pixelsPerUnitMultiplier = UiRoundRadius / 8f;
            ui.progressFillImage.color = UiStyle.Guided;
            ui.progressFillImage.raycastTarget = false;
            ui.progressRoot.SetActive(false);

            var pulse = UiImg(s, "ActionPulse", uiRingSprite, new Color(UiStyle.Success.r, UiStyle.Success.g, UiStyle.Success.b, 0f), 248, 590, 544, 124, 52);
            ui.actionPulse = pulse;
            ui.actionButton = UiButton(s, "ActionButton", "SELECT ME", "check", "#1F9D63", 260, 600, 520, 104, 40, null, out ui.actionLabel);

            TMP_Text repeatLabel;
            ui.repeatButton = UiButton(s, "RepeatButton", "REPEAT STEP", "retry", UiSlateHex, 40, 724, 470, 124, 34, null, out repeatLabel);
            ui.skipButton = UiButton(s, "SkipButton", "SKIP", "next", "#2F6FD6", 530, 724, 470, 124, 34, null, out ui.skipLabel);
            ui.skipFace = ui.skipButton.targetGraphic as Image;
            ui.stepPanel = step;

            var fin = UiPanelRoot(board.transform, "FinishPanel");
            var f = fin.transform;
            UiCard(f, "Card", 0, 0, 1040, 880, 44, true);
            UiHeaderStrip(f, 18, 18, 1004, 128, new Color(UiStyle.Success.r, UiStyle.Success.g, UiStyle.Success.b, 0.30f));
            UiImg(f, "Tile", uiRoundSprite, H("#E0A21A"), 40, 34, 96, 96, 24);
            UiIcon(f, "TileIcon", "star", Color.white, 58, 52, 60);
            UiLabel(f, "Title", "Tutorial complete!", 54, TextAlignmentOptions.BottomLeft, 160, 26, 840, 64, FontStyles.Bold, UiTextHex);
            UiLabel(f, "Subtitle", "You practised every step of an improvised arm splint.", 26, TextAlignmentOptions.TopLeft, 160, 92, 840, 42, FontStyles.Normal, UiMutedHex);
            ui.finishBody = UiLabel(f, "Body", "", 32, TextAlignmentOptions.TopLeft, 50, 170, 940, 510, FontStyles.Normal, UiBodyHex);
            ui.finishBody.lineSpacing = 6f;
            ui.finishBody.fontSizeMin = 18f;
            TMP_Text fl1, fl2;
            ui.finishHikingButton = UiButton(f, "HikingButton", "START HIKING DEMO", "next", "#1E9E55", 40, 702, 600, 138, 38, null, out fl1);
            ui.finishRepeatButton = UiButton(f, "ReplayButton", "REPLAY", "retry", UiSlateHex, 660, 702, 340, 138, 36, null, out fl2);
            ui.finishPanel = fin;
            fin.SetActive(false);
            return ui;
        }

        static void TutWire(ZoneRefs zones, TutItems items, XRGrabInteractable practice, GameObject practiceGlow, GameObject practiceMarker, TutUi ui)
        {
            var sys = new GameObject("TutorialSystems");
            var build = sys.AddComponent<SplintBuildController>();
            build.items = new[] { items.branch, items.jacket, items.belt, items.scarf };
            build.prepZone = zones.prep; build.supportZone = zones.support; build.paddingZone = zones.padding;
            build.strapUpperZone = zones.strapUpper; build.strapLowerZone = zones.strapLower;
            build.timer = null;
            sys.AddComponent<ComfortSettings>();

            var flow = sys.AddComponent<TutorialFlow>();
            flow.build = build;
            flow.practice = practice; flow.practiceHighlight = practiceGlow; flow.practiceMarker = practiceMarker;
            flow.supportItem = items.branch; flow.paddingItem = items.jacket; flow.strapItemA = items.belt; flow.strapItemB = items.scarf;
            flow.supportHighlight = items.branchGlow; flow.paddingHighlight = items.jacketGlow;
            flow.strapHighlightA = items.beltGlow; flow.strapHighlightB = items.scarfGlow;
            flow.stepPanel = ui.stepPanel; flow.stepChip = ui.stepChip; flow.stepTitle = ui.stepTitle; flow.stepBody = ui.stepBody;
            flow.statusText = ui.statusText; flow.statusBackground = ui.statusBackground; flow.dots = ui.dots;
            flow.progressRoot = ui.progressRoot; flow.progressFill = ui.progressFill; flow.progressFillImage = ui.progressFillImage;
            flow.actionButton = ui.actionButton; flow.actionLabel = ui.actionLabel; flow.actionPulse = ui.actionPulse;
            flow.repeatButton = ui.repeatButton; flow.skipButton = ui.skipButton; flow.skipLabel = ui.skipLabel; flow.skipFace = ui.skipFace;
            flow.exitButton = ui.exitButton;
            flow.finishPanel = ui.finishPanel; flow.finishBody = ui.finishBody;
            flow.finishHikingButton = ui.finishHikingButton; flow.finishRepeatButton = ui.finishRepeatButton;
        }
    }
}
