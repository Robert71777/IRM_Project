# SplintIt VR - Hiking Demo: setup (about 10 minutes)

This folder contains C# scripts plus editor scripts that configure XR and build the scenes for you.
It was written without access to Unity, so the first compile happens on your machine. If the Console shows an error,
see "If something does not compile" at the bottom (usually a one-line namespace fix).

## 1. Open the project
1. Unity Hub -> install **Unity 6000.6.12f1** -> **Add project from disk** -> this repository folder.
   The packages are already listed in `Packages/manifest.json` (XR Interaction Toolkit 3.6.1, XR Hands 1.10,
   OpenXR 1.18, XR Plug-in Management 4.7, URP 17.6, uGUI/TextMeshPro, Input System).
2. Wait for the first import/compilation. The menu **SplintIt** appears in the top bar.
3. Window > TextMeshPro > **Import TMP Essential Resources** (needed once, the builder checks for it).

## 2. Configure XR (one click)
1. Menu **SplintIt > Setup > Configure XR Project**. Safe to run again at any time. It:
   - imports the XRI **Starter Assets** + **XR Interaction Simulator** samples (and the optional XR Hands **HandVisualizer**),
   - turns on **OpenXR** for **PC (Standalone)** and **Android** (Initialize XR on Startup),
   - enables OpenXR features: **Oculus Touch**, **Meta Quest Touch Plus / Pro** controller profiles, **Hand Interaction
     Profile**, **Hand Tracking Subsystem**, **Meta Hand Tracking Aim** (PC + Android) and **Meta Quest Support** (Android),
   - names Interaction Layer 31 **Teleport**, auto-starts the **XR Interaction Simulator** in the editor,
   - sets **Fixed Timestep = 1/72 s**, per-vertex additional lights on `URP_Quest`,
   - applies the automatic OpenXR / XRI project-validation fixes.
2. After the samples are imported Unity recompiles and the tool runs a second pass by itself. Read the
   `[SplintIt Setup]` summary in the Console; anything marked "manual" is fixed in
   Edit > Project Settings > XR Plug-in Management > **Project Validation**.
3. Batch mode (editor closed), run twice:
   `Unity.exe -batchmode -projectPath <project> -executeMethod SplintIt.EditorTools.ProjectSetupTool.ConfigureAll -quit`

## 3. Build the scenes
1. Menu **SplintIt > Build All Scenes** (Hiking, Park, Car Breakdown) and **SplintIt > Build Tutorial Scene**. They create the
   scenes under `Assets/SplintItDemo/Scenes/`, add them to Build Settings, and create materials/meshes under `Assets/SplintItDemo/`.
2. The player rig is the Starter Assets **XR Origin (XR Rig)**: left/right controllers with Near-Far (grab + ray) and Poke
   interactors, teleport (right stick forward), **45 degree snap turn** (right stick), continuous move on the left stick
   (1.5 m/s, with a tunneling vignette). The wrist timer is attached to the **Left Controller**.
3. If the Console warns "XRI Starter Assets rig ... not found", run step 2 first and rebuild: the fallback rig has no
   controllers, so nothing can be grabbed.
4. Re-running a builder regenerates the scene from scratch (your manual edits to that scene are overwritten, so duplicate the scene first if you customise it).

## 4. Play it
- **No headset (XR Interaction Simulator):** just press Play; the simulator is spawned automatically (editor only).
  WASD/QE move, hold right mouse to look, Tab cycles head/controllers, `[` / `]` left/right controller,
  **G = grip (grab)**, **T = trigger**, M = menu button.
- **Quest via Link / Air Link:** set Meta Horizon Link as the active OpenXR runtime (Link PC app > Settings > General), run
  **SplintIt > Setup > Simulator: Disable (testing with Quest Link)**, connect the headset, press Play.
  Use **Simulator: Enable** again for keyboard/mouse testing.
- **Standalone Quest build (later):** needs Android Build Support. Run Configure XR Project again (Android validation fixes),
  then File > Build Profiles > Android > Switch Platform > Build And Run.
  Performance note: camera post-processing (Bloom etc.) is enabled by the builder; on Quest consider disabling it for
  Android and keep `URP_Quest` as the Android pipeline asset (per-vertex additional lights, no HDR).

Round: **Guided** (no timer, glowing hints) or **Evaluation** (150 s, no hints). When a round starts, the friend
**collapses** in a short ragdoll cutscene and settles by the log; then splinting begins. Pick items from the SUPPLIES
table, put the useful ones on the PREP table, then: support along the arm -> padding -> two straps (release and hold
still ~1 s) -> press CHECK SPLINT. Left menu button = pause.

## Collapse cutscene, ragdoll and poke/push
- `RagdollController` (on `Props > NPC_InjuredHiker`) adds a Rigidbody + collider + `CharacterJoint` to every gray
  limb. The body is **kinematic (standing)** until the round starts, then `DemoFlow` plays the cutscene: `StandUp()` ->
  `Collapse()` (the friend falls) -> after `collapseSeconds` the **injured arm is returned to the splint pose and
  pinned** (`RestInjuredArm()`).
- The injured arm (upper arm + forearm + hand) is a self-contained assembly with no joint to the torso, so on
  collapse it falls as one piece, and `RestInjuredArm()` snaps it back to its authored resting pose - exactly where
  the splint placement zones are - then pins it kinematic. This is what keeps the round playable: the zones, ghost
  outlines and the arm the player works on all line up. The rest of the body (torso, head, legs, good arm) stays
  collapsed on the ground and can be **poked / pushed**.
- `Pokeable` (on every limb and every grabbable item) pushes the Rigidbody away from your fingertip when you touch it.
  Held items and pinned/kinematic bodies absorb the poke instead of moving.
- Tuning: cutscene length = `DemoFlow.collapseSeconds`; fall shove = `RagdollController.collapseShove`; limb push
  strength = `Pokeable.pushStrength`. The injured limb stays gray/placeholder like the rest (no gore).


## Replace the gray placeholder characters
- The NPC is `Props > NPC_InjuredHiker > Visual_REPLACE_WITH_YOUR_MODEL` (all gray primitives).
- Delete the children of that object and parent your own model there. Keep it facing local +Z, seated at the log, injured forearm
  horizontal at about `y = 1.0` and `x = 0.26` in the NPC's local space (that is where the placement zones are).
- Zones (`Zone_Support`, `Zone_Padding`, `Zone_StrapUpper`, `Zone_StrapLower`) can be moved if your arm sits elsewhere.
- `NpcReaction.swayRoot` is the transform that gently sways; assign your model's torso or leave empty.

## Tune after the first headset test
All layout numbers are constants at the top of `Scripts/Editor/HikingDemoSceneBuilder.cs`
(table positions, NPC position, zone radii). If items are too far to reach, move `SuppliesCenter`, `PrepCenter` and `NpcPos` closer, or use the
Seated/Height buttons on the pause screen. Timer length: `RoundTimer.durationSeconds` on the `GameSystems` object.

## If something does not compile
- `XRGrabInteractable` / `XRInteractionManager` not found: your XRI version differs. XRI 3.x uses
  `UnityEngine.XR.Interaction.Toolkit.Interactables` (grab) and `UnityEngine.XR.Interaction.Toolkit` (manager). XRI 2.x used only the root namespace:
  delete the `.Interactables` using line.
- `linearVelocity` not found: you are on Unity 2022; replace with `velocity`.
- `TrackedDeviceGraphicRaycaster` / `XRUIInputModule` not found: they live in `UnityEngine.XR.Interaction.Toolkit.UI`.
- `FindFirstObjectByType` not found: Unity 2022 earlier than 2022.3.? - use `FindObjectOfType`.
- Anything else: copy the error into Claude together with the file name.

*Educational demo. Not a medical certification tool; splinting content must be reviewed by a qualified first-aid instructor before release.*
