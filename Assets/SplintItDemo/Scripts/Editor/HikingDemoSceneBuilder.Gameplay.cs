using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        class NpcRefs
        {
            public Transform root; public NpcReaction reaction; public RagdollController ragdoll; public Animator animator; public ArmZoneAligner aligner;
        }

        class ZoneRefs
        {
            public PlacementZone prep, support, padding, strapUpper, strapLower;
        }

        class UiRefs
        {
            public GameObject systems;
            public GameObject menuPanel, roundPanel, resultPanel, pausePanel;
            public TMP_Text menuBriefing, menuNotice, objectiveText, checklistText, statusText, toastText;
            public TMP_Text resultTitle, resultBody, otherModeLabel, pauseNotice, restartLabel, quitLabel, seatedLabel, boardTimer, wristTimer;
            public Button guidedButton, evaluationButton, hintButton, checkButton, pauseButton, returnItemsButton;
            public Button retryButton, otherModeButton, resultMenuButton, resumeButton, restartButton, quitButton, seatedButton, heightUpButton, heightDownButton;
        }

        // ------------------------------------------------------------------ tables, log, labels

        static void Table(Transform parent, string name, Vector2 center, Vector2 size, string topHex)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.position = new Vector3(center.x, 0f, center.y);
            var top = new GameObject("Top");
            top.transform.SetParent(t, false);
            var box = top.AddComponent<BoxCollider>();
            box.center = new Vector3(0, TableTop - 0.025f, 0);
            box.size = new Vector3(size.x, 0.05f, size.y);
            var plankA = Mat("L_Item" + name + "PlankA", LitShader, H(topHex), 0.18f);
            var plankB = Mat("L_Item" + name + "PlankB", LitShader, ItemShade(topHex, 0.9f), 0.18f);
            ItemPart("Model", t, TableMesh("Item_" + name, size), new[] { plankA, plankB, ItemLit("TableWood", "#B97D4B", 0.12f), ItemLit("TableDark", "#5A3A20", 0.05f) });
        }

        static void BuildTablesAndLog(Transform props)
        {
            BuildTables(props);
            BuildLog(props);
        }

        static void BuildTables(Transform props)
        {
            Table(props, "SuppliesTable", SuppliesCenter, SuppliesSize, "#F5E6B8");
            Table(props, "PrepTable", PrepCenter, PrepSize, "#46C2CF");

            var label = NewCanvas("PrepLabel", props, new Vector3(PrepCenter.x, TableTop + 0.004f, PrepCenter.y - 0.17f), Quaternion.Euler(90, 0, 0), new Vector2(400, 100), 0.001f, false);
            Txt(label.transform, "Text", "PREP AREA", 60, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Bold, "#FFFFFF");
            var sup = NewCanvas("SuppliesLabel", props, new Vector3(SuppliesCenter.x, TableTop + 0.004f, SuppliesCenter.y + SuppliesSize.y / 2f - 0.03f), Quaternion.Euler(90, 0, 0), new Vector2(400, 80), 0.001f, false);
            Txt(sup.transform, "Text", "SUPPLIES", 48, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Bold, "#8A5A2B");
        }

        // ------------------------------------------------------------------ NPC (gray placeholder)

        // Colliders tuned to the primitive each limb uses. Capsules store a height along a local axis.
        static void LimbCapsule(GameObject go, int direction, float radiusScale = 0.5f)
        {
            // strip the primitive's default collider, add a capsule matched to the mesh
            var old = go.GetComponent<Collider>();
            if (old != null) Object.DestroyImmediate(old);
            var cc = go.AddComponent<CapsuleCollider>();
            cc.direction = direction;             // 0=X, 1=Y, 2=Z
            cc.radius = radiusScale;
            cc.height = 2f;                        // capsule primitive is 2 units tall before scale
        }

        static void LimbSphere(GameObject go)
        {
            var old = go.GetComponent<Collider>();
            if (old != null) Object.DestroyImmediate(old);
            go.AddComponent<SphereCollider>().radius = 0.5f;
        }

        static void LimbBox(GameObject go)
        {
            var old = go.GetComponent<Collider>();
            if (old != null) Object.DestroyImmediate(old);
            go.AddComponent<BoxCollider>();
        }

        /// <summary>Register a limb with the ragdoll, connect it to a parent body with a joint, and make it
        /// pokeable. parentBody null = this is the root body (the torso).</summary>
        static RagdollController.Part Limb(RagdollController rag, GameObject go, Rigidbody parentBody, float mass, bool injuredArm,
            Vector3 lowTwist, Vector3 highTwist, float swing, bool injuredArmChain = false)
        {
            var part = rag.AddPart(go.transform, injuredArm, mass, injuredArmChain);

            if (parentBody != null)
            {
                var joint = go.AddComponent<CharacterJoint>();
                joint.connectedBody = parentBody;
                joint.enableProjection = true;
                joint.lowTwistLimit = new SoftJointLimit { limit = lowTwist.x };
                joint.highTwistLimit = new SoftJointLimit { limit = highTwist.x };
                joint.swing1Limit = new SoftJointLimit { limit = swing };
                joint.swing2Limit = new SoftJointLimit { limit = swing };
                part.joint = joint;
            }

            // poke/push: a simple interactable + impulse on this body
            go.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable>();
            var poke = go.AddComponent<Pokeable>();
            poke.body = part.body;
            return part;
        }

        static NpcRefs BuildPrimitiveNpc(Transform props)
        {
            var root = new GameObject("NPC_InjuredHiker").transform;
            root.SetParent(props, false);
            root.position = NpcPos;
            root.rotation = Quaternion.Euler(0, 180, 0);   // local +Z points at the player

            var gray = L("CharacterGray", "#A8A8AC", 0.2f);
            var visual = new GameObject("Visual_REPLACE_WITH_YOUR_MODEL").transform;
            visual.SetParent(root, false);

            Vector3 hip = new Vector3(0, 0.5f, 0);
            var sway = new GameObject("Sway").transform;
            sway.SetParent(visual, false);
            sway.localPosition = hip;

            // torso, head and the relaxed arm sway gently; legs and the injured arm stay still so placed items never drift
            var torso = Prim(PrimitiveType.Capsule, "Torso", sway, new Vector3(0, 0.98f, -0.05f) - hip, new Vector3(0.34f, 0.30f, 0.22f), gray, false);
            var head = Prim(PrimitiveType.Sphere, "Head", sway, new Vector3(0, 1.50f, -0.03f) - hip, Vector3.one * 0.22f, gray, false);
            var lUpper = Prim(PrimitiveType.Capsule, "L_UpperArm", sway, new Vector3(-0.24f, 1.12f, -0.03f) - hip, new Vector3(0.09f, 0.17f, 0.09f), gray, false);
            var lf = Prim(PrimitiveType.Capsule, "L_Forearm", sway, new Vector3(-0.24f, 0.98f, 0.14f) - hip, new Vector3(0.08f, 0.14f, 0.08f), gray, false);
            lf.transform.localRotation = Quaternion.Euler(90, 0, 0);

            var legParts = new System.Collections.Generic.List<(GameObject th, GameObject sh, GameObject ft)>();
            for (int s = -1; s <= 1; s += 2)
            {
                var th = Prim(PrimitiveType.Capsule, "Thigh", visual, new Vector3(s * 0.10f, 0.50f, 0.17f), new Vector3(0.16f, 0.20f, 0.16f), gray, false);
                th.transform.localRotation = Quaternion.Euler(90, 0, 0);
                var sh = Prim(PrimitiveType.Capsule, "Shin", visual, new Vector3(s * 0.10f, 0.24f, 0.40f), new Vector3(0.14f, 0.24f, 0.14f), gray, false);
                var ft = Prim(PrimitiveType.Cube, "Foot", visual, new Vector3(s * 0.10f, 0.04f, 0.48f), new Vector3(0.10f, 0.08f, 0.22f), gray, false);
                legParts.Add((th, sh, ft));
            }

            // injured (right) arm: forearm rests forward at a comfortable height
            var rUpper = Prim(PrimitiveType.Capsule, "R_UpperArm", visual, new Vector3(0.26f, 1.15f, -0.02f), new Vector3(0.09f, 0.16f, 0.09f), gray, false);
            var fa = Prim(PrimitiveType.Capsule, "R_Forearm", visual, ArmLocal, new Vector3(0.08f, 0.15f, 0.08f), gray, false);
            fa.transform.localRotation = Quaternion.Euler(90, 0, 0);
            var rHand = Prim(PrimitiveType.Sphere, "R_Hand", visual, ArmLocal + new Vector3(0, 0, 0.19f), Vector3.one * 0.075f, gray, false);

            // ---- ragdoll: Rigidbody + collider + joints on every limb (kinematic until the friend collapses) ----
            var rag = root.gameObject.AddComponent<RagdollController>();
            rag.visualRoot = visual;

            LimbCapsule(torso, 1); LimbSphere(head);
            LimbCapsule(lUpper, 1); LimbCapsule(lf, 1);
            LimbCapsule(rUpper, 1); LimbCapsule(fa, 1); LimbSphere(rHand);

            // moving frame on the injured forearm (capsule ends: local y -1 = elbow, +1 = wrist): zones, placed
            // items and the bending wraps follow it when the arm moves (collapse on Retry)
            var elbowPoint = new GameObject("ElbowPoint").transform;
            elbowPoint.SetParent(fa.transform, false);
            elbowPoint.localPosition = new Vector3(0f, -1f, 0f);
            var wristPoint = new GameObject("WristPoint").transform;
            wristPoint.SetParent(fa.transform, false);
            wristPoint.localPosition = new Vector3(0f, 1f, 0f);
            var frame = root.gameObject.AddComponent<ForearmFrame>();
            frame.elbow = elbowPoint;
            frame.wrist = wristPoint;
            frame.radiusSource = fa.GetComponent<Collider>();
            var aligner = root.gameObject.AddComponent<ArmZoneAligner>();
            aligner.frame = frame;

            // torso is the ragdoll root; everything else hangs off it
            var torsoPart = Limb(rag, torso, null, 8f, false, Vector3.zero, Vector3.zero, 0f);
            var torsoBody = torsoPart.body;
            Limb(rag, head, torsoBody, 2f, false, new Vector3(-20, 0, 0), new Vector3(20, 0, 0), 20);
            var lUpperBody = Limb(rag, lUpper, torsoBody, 1.5f, false, new Vector3(-40, 0, 0), new Vector3(40, 0, 0), 55).body;
            Limb(rag, lf, lUpperBody, 1f, false, new Vector3(-10, 0, 0), new Vector3(80, 0, 0), 20);
            // injured right arm is its OWN pinned assembly: the upper arm has no joint to the torso, so when the
            // body collapses the arm falls as one connected piece and RestInjuredArm can return it to the splint
            // pose without a torso joint fighting it (and it survives retries, unlike destroying joints).
            var rUpperBody = Limb(rag, rUpper, null, 1.5f, false, new Vector3(-40, 0, 0), new Vector3(40, 0, 0), 55, injuredArmChain: true).body;
            // the injured forearm + hand are the pinned part: locked kinematic while the splint is built
            var faBody = Limb(rag, fa, rUpperBody, 1f, true, new Vector3(-10, 0, 0), new Vector3(80, 0, 0), 20).body;
            Limb(rag, rHand, faBody, 0.4f, true, new Vector3(-10, 0, 0), new Vector3(10, 0, 0), 15);

            foreach (var (th, sh, ft) in legParts)
            {
                LimbCapsule(th, 1); LimbCapsule(sh, 1); LimbBox(ft);
                var thBody = Limb(rag, th, torsoBody, 3f, false, new Vector3(-30, 0, 0), new Vector3(60, 0, 0), 35).body;
                var shBody = Limb(rag, sh, thBody, 2f, false, new Vector3(-80, 0, 0), new Vector3(0, 0, 0), 15).body;
                Limb(rag, ft, shBody, 0.8f, false, new Vector3(-20, 0, 0), new Vector3(20, 0, 0), 15);
            }

            // injury indicator: a simple band + "!" sign. No blood, no distorted limbs.
            var band = Prim(PrimitiveType.Cylinder, "InjuryBand", visual, ArmLocal, new Vector3(0.11f, 0.008f, 0.11f), U("InjuryBand", "#FF8A00"), false);
            band.transform.localRotation = Quaternion.Euler(90, 0, 0);

            var badge = NewCanvas("InjuryBadge", root, root.TransformPoint(ArmLocal + new Vector3(0, 0.20f, 0)), Quaternion.identity, new Vector2(140, 140), 0.001f, false);
            badge.gameObject.AddComponent<Billboard>();
            var badgeBg = Bg(badge.transform, "Bg", H("#FF8A00"));
            var badgeText = Txt(badge.transform, "Symbol", "!", 110, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Bold, "#FFFFFF");

            var bubble = NewCanvas("SpeechBubble", root, root.TransformPoint(new Vector3(0, 1.95f, 0)), Quaternion.identity, new Vector2(760, 170), 0.001f, false);
            bubble.gameObject.AddComponent<Billboard>();
            Bg(bubble.transform, "Bg", new Color(0.08f, 0.1f, 0.16f, 0.9f));
            var speech = Txt(bubble.transform, "Text", "", 46, TextAlignmentOptions.Center, 0, 0, 1, 1, FontStyles.Normal, "#FFFFFF");

            var reaction = root.gameObject.AddComponent<NpcReaction>();
            reaction.swayRoot = sway;
            reaction.speechBubble = bubble.gameObject;
            reaction.speechText = speech;
            reaction.badgeText = badgeText;
            reaction.badgeBackground = badgeBg;
            reaction.bandRenderer = band.GetComponent<Renderer>();
            reaction.bandHurtMaterial = U("InjuryBand", "#FF8A00");
            reaction.bandReliefMaterial = U("InjuryOk", "#2ED47A");

            return new NpcRefs { root = root, reaction = reaction, ragdoll = rag, aligner = aligner };
        }

        // ------------------------------------------------------------------ placement zones

        static PlacementZone Zone(Transform parent, string name, ZoneKind kind, Vector3 pos, bool localSpace, float radius, GameObject ghost)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            if (localSpace) go.transform.localPosition = pos; else go.transform.position = pos;
            var z = go.AddComponent<PlacementZone>();
            z.kind = kind;
            z.radius = radius;
            if (ghost != null) { ghost.transform.SetParent(go.transform, false); ghost.SetActive(false); z.ghost = ghost; }
            return z;
        }

        static GameObject GhostCylinder(string key, float radius, float length, int midRings)
        {
            return GhostRoot(GhostRodMesh(key, radius, length, 16, midRings));
        }

        static ZoneRefs BuildZones(Transform props, Transform npcRoot)
        {
            var z = new ZoneRefs();

            // bake the skinned forearm's radius profile now (editor: mesh data available), so the padding and
            // straps hug the real arm at runtime without reading mesh data in the player
            var forearm = npcRoot != null ? npcRoot.GetComponent<ForearmFrame>() : null;
            if (forearm != null)
            {
                bool baked = forearm.BakeSkinProfile();
                Debug.Log("[SplintIt] Forearm skin profile " + (baked ? "baked from the skinned mesh." : "not available (primitive arm): wraps use the collider radius."));
            }

            Vector2 half = PrepSize / 2f - new Vector2(0.03f, 0.03f);
            var prepGhost = GhostRoot(GhostFrameMesh(half));
            z.prep = Zone(props, "Zone_Prep", ZoneKind.Prep, new Vector3(PrepCenter.x, TableTop + 0.06f, PrepCenter.y), false, 0.42f, prepGhost);
            prepGhost.transform.localPosition = new Vector3(0, -0.053f, 0);
            prepGhost.SetActive(false);

            z.support = Zone(npcRoot, "Zone_Support", ZoneKind.Support, ArmLocal + new Vector3(0, 0.065f, 0), true, 0.22f, GhostCylinder("Ghost_Support", 0.03f, 0.52f, 2));
            z.padding = Zone(npcRoot, "Zone_Padding", ZoneKind.Padding, ArmLocal + new Vector3(0, 0.115f, 0), true, 0.22f, GhostRoot(GhostPadMesh(new Vector3(0.30f, 0.012f, 0.27f))));
            z.strapUpper = Zone(npcRoot, "Zone_StrapUpper", ZoneKind.StrapUpper, ArmLocal + new Vector3(0, 0.045f, -0.09f), true, 0.13f, GhostCylinder("Ghost_Strap", 0.105f, 0.02f, 0));
            z.strapLower = Zone(npcRoot, "Zone_StrapLower", ZoneKind.StrapLower, ArmLocal + new Vector3(0, 0.045f, 0.09f), true, 0.13f, GhostCylinder("Ghost_Strap", 0.105f, 0.02f, 0));
            return z;
        }

        // ------------------------------------------------------------------ wiring

        static void WireSystems(NpcRefs npc, ZoneRefs zones, SplintItem[] items, UiRefs ui)
        {
            var sys = ui.systems;
            var h = ui;

            var timer = sys.AddComponent<RoundTimer>();
            timer.outputs = new[] { h.boardTimer, h.wristTimer };

            var build = sys.AddComponent<SplintBuildController>();
            build.items = items;
            build.prepZone = zones.prep; build.supportZone = zones.support; build.paddingZone = zones.padding;
            build.strapUpperZone = zones.strapUpper; build.strapLowerZone = zones.strapLower;
            build.timer = timer;

            var tracking = sys.AddComponent<TrackingGuard>();
            var comfort = sys.AddComponent<ComfortSettings>();

            var flow = sys.AddComponent<DemoFlow>();
            flow.build = build; flow.timer = timer; flow.npc = npc.reaction; flow.ragdoll = npc.ragdoll; flow.tracking = tracking; flow.comfort = comfort;
            flow.menuPanel = h.menuPanel; flow.roundPanel = h.roundPanel; flow.resultPanel = h.resultPanel; flow.pausePanel = h.pausePanel;
            flow.menuBriefing = h.menuBriefing; flow.menuNotice = h.menuNotice; flow.guidedButton = h.guidedButton; flow.evaluationButton = h.evaluationButton;
            flow.objectiveText = h.objectiveText; flow.checklistText = h.checklistText; flow.statusText = h.statusText; flow.toastText = h.toastText;
            flow.hintButton = h.hintButton; flow.checkButton = h.checkButton; flow.pauseButton = h.pauseButton; flow.returnItemsButton = h.returnItemsButton;
            flow.resultTitle = h.resultTitle; flow.resultBody = h.resultBody; flow.retryButton = h.retryButton;
            flow.otherModeButton = h.otherModeButton; flow.otherModeLabel = h.otherModeLabel; flow.resultMenuButton = h.resultMenuButton;
            flow.pauseNotice = h.pauseNotice; flow.resumeButton = h.resumeButton; flow.restartButton = h.restartButton; flow.restartLabel = h.restartLabel;
            flow.quitButton = h.quitButton; flow.quitLabel = h.quitLabel; flow.seatedButton = h.seatedButton; flow.seatedLabel = h.seatedLabel;
            flow.heightUpButton = h.heightUpButton; flow.heightDownButton = h.heightDownButton;

        }

        static void WireScenario(UiRefs ui, ScenarioInfo info)
        {
            if (ui == null || info == null) return;
            var flow = ui.systems != null ? ui.systems.GetComponent<DemoFlow>() : null;
            TMP_Text subtitle = null;
            if (ui.menuPanel != null)
            {
                var t = ui.menuPanel.transform.Find("Subtitle");
                if (t != null) subtitle = t.GetComponent<TMP_Text>();
            }
            if (subtitle != null) subtitle.text = info.subtitle;
            if (flow != null)
            {
                flow.scenario = info;
                flow.menuSubtitle = subtitle;
                flow.scenarioName = info.displayName;
            }
            if (ui.menuBriefing != null)
                ui.menuBriefing.text = "<b><color=#FFFFFF>" + info.briefing + "</color></b>\nFind useful objects on the supply table and build an improvised arm splint.\n\n<size=78%><b><color=" + UiStyle.InfoText + ">SELECT → POSITION → PROTECT → SECURE → EVALUATE</color></b></size>";
            if (ui.resultBody != null)
                ui.resultBody.text = ui.resultBody.text.Replace(">Hiking  ·  ", ">" + info.displayName + "  ·  ");
        }

    }
}
