using UnityEditor;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace SplintIt.EditorTools
{
    /// <summary>Pose-authoring helper on the PlayerHand inspector (Play Mode):
    ///  - preview inputs (grip / trigger / thumb / poke) and freeze the wrist for inspection,
    ///  - "Grab selected item": solve the procedural grip on the item selected in the Hierarchy,
    ///  - "Capture grip as Fixed rule": tweak joints / wrist in the Scene view, then store the hand pose relative to
    ///    the held item as a Fixed rule (keyword = item name) at the top of Resources/PlayerHands/PlayerHandPoses.</summary>
    [CustomEditor(typeof(PlayerHand))]
    public class PlayerHandEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var hand = (PlayerHand)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Pose authoring", EditorStyles.boldLabel);
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to preview grips and capture authored poses.", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField("Mode", hand.CurrentMode.ToString());
            EditorGUILayout.LabelField("Holding", hand.HeldItem != null ? hand.HeldItem.name + " (" + hand.CurrentGripStyle + ", rule '" + (hand.CurrentRule != null ? hand.CurrentRule.name : "-") + "')" : "-");

            if (GUILayout.Button("Freeze wrist here (debug override)"))
            {
                hand.debugWristPosition = hand.joints[0].position;
                hand.debugWristRotation = hand.joints[0].rotation;
                hand.debugOverrideWrist = true;
            }
            var sel = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<XRGrabInteractable>() : null;
            using (new EditorGUI.DisabledScope(sel == null))
            {
                if (GUILayout.Button(sel != null ? "Grab selected item: " + sel.name : "Grab selected item (select an item)"))
                    hand.DebugHold(sel);
            }
            using (new EditorGUI.DisabledScope(hand.HeldItem == null))
            {
                if (GUILayout.Button("Release")) hand.EndHold(hand.HeldItem);
                if (GUILayout.Button("Capture grip as Fixed rule")) Capture(hand);
            }
        }

        static void Capture(PlayerHand hand)
        {
            var lib = AssetDatabase.LoadAssetAtPath<PlayerHandPoseLibrary>("Assets/SplintItDemo/Resources/PlayerHands/PlayerHandPoses.asset");
            if (lib == null) { Debug.LogWarning("[PlayerHands] pose library asset not found (run SplintIt > Hands > Build Player Hand Prefabs)."); return; }
            var deltas = PlayerHandPose.NewIdentity();
            if (!hand.TryCaptureGrip(out var pos, out var rot, deltas)) return;
            var item = hand.HeldItem;
            var splint = item.GetComponent<SplintItem>();
            string key = splint != null && !string.IsNullOrEmpty(splint.displayName) ? splint.displayName : item.name;
            Undo.RecordObject(lib, "Capture hand grip");
            var rule = new PlayerHandGripRule
            {
                name = "Authored: " + key,
                keywords = key,
                style = GripStyle.Fixed,
                capturedOnLeft = hand.isLeft,
                wristPosition = pos,
                wristRotation = rot,
                fixedPose = new PlayerHandPose { name = "Grip " + key, deltas = deltas },
            };
            lib.rules.Insert(0, rule);
            lib.InvalidateLookup();
            EditorUtility.SetDirty(lib);
            AssetDatabase.SaveAssets();
            Debug.Log("[PlayerHands] captured Fixed grip for '" + key + "' (" + (hand.isLeft ? "left" : "right") + " hand; mirrored for the other hand).");
        }
    }

    [CustomEditor(typeof(PlayerHandPoseLibrary))]
    public class PlayerHandPoseLibraryEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("Poses are per-joint rotation offsets from the bind pose (left hand; mirrored for the right). " +
                                    "Rules are matched top-down by keyword (item display / object name), then by role. " +
                                    "Grab an item with a PlayerHand in Play Mode and use 'Capture grip as Fixed rule' on its inspector to author a pose.",
                MessageType.None);
            if (GUILayout.Button("Reset poses + rules to built-in defaults"))
            {
                var lib = (PlayerHandPoseLibrary)target;
                Undo.RecordObject(lib, "Reset hand poses");
                lib.ResetToDefaults();
                EditorUtility.SetDirty(lib);
            }
            EditorGUILayout.Space();
            DrawDefaultInspector();
            if (GUI.changed) ((PlayerHandPoseLibrary)target).InvalidateLookup();
        }
    }
}
