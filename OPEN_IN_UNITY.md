# Opening SplintIt VR in Unity

This repository is a Unity project you can open directly from Unity Hub.

```
Assets/SplintItDemo/      scripts (+ asmdefs) and SETUP.md
Packages/manifest.json    package dependencies (XRI 3.6.1, XR Hands, OpenXR 1.18, URP 17.6, uGUI/TMP, ...)
ProjectSettings/          editor version + player settings
```

## 1. Open it
1. Install **Unity 6000.6.12f1** via Unity Hub (`ProjectSettings/ProjectVersion.txt` pins this version).
   Add the **Android Build Support** module only if you plan to build for standalone Quest later.
2. Unity Hub > **Add > Add project from disk** > select this folder.
3. Open it. The first import resolves the packages in `manifest.json` and may take a few minutes.

## 2. One-time setup inside Unity
1. **TextMeshPro essentials:** Window > TextMeshPro > **Import TMP Essential Resources**
   (the scene builder refuses to run until this is done).
2. **XR setup (one click):** menu **SplintIt > Setup > Configure XR Project**. It is idempotent and:
   - imports the XR Interaction Toolkit **Starter Assets** and **XR Interaction Simulator** samples
     (plus the optional XR Hands **HandVisualizer** sample),
   - assigns the **OpenXR** loader for **PC (Standalone)** and **Android**, with *Initialize XR on Startup*,
   - enables the OpenXR features: Oculus Touch, Meta Quest Touch Plus / Touch Pro controller profiles,
     Hand Interaction Profile, Hand Tracking Subsystem, Meta Hand Tracking Aim (PC + Android) and
     **Meta Quest Support** (Android),
   - names Interaction Layer 31 **Teleport** (Starter Assets convention),
   - sets the **XR Interaction Simulator** prefab to auto-start in the editor (keyboard + mouse VR),
   - sets the physics **Fixed Timestep to 1/72 s** (no jitter on held objects at 72 Hz),
   - uses per-vertex additional lights on `URP_Quest`,
   - applies the automatic OpenXR / XRI **Project Validation** fixes.
   When samples are imported the scripts recompile and a **second pass runs automatically**; check the Console
   for the summary (`[SplintIt Setup]`). If anything is listed as "manual", open
   Edit > Project Settings > XR Plug-in Management > **Project Validation**.

   Command line alternative (editor closed):
   ```
   Unity.exe -batchmode -projectPath "<this folder>" -executeMethod SplintIt.EditorTools.ProjectSetupTool.ConfigureAll -quit
   ```
   Run it **twice** in batch mode (the second run happens after the imported samples have compiled).
3. **Render pipeline:** URP assets live in `Assets/SplintItDemo/Rendering` (`URP_PC` for desktop, `URP_Quest`
   for Android). If the scene looks pink, check Project Settings > Graphics / Quality.

## 3. Build the scenes
1. Menu **SplintIt > Build All Scenes** (Hiking, Park, Car Breakdown) and **SplintIt > Build Tutorial Scene**.
   The builder places the Starter Assets **XR Origin (XR Rig)** (controllers with Near-Far + Poke interactors,
   teleport, 45 degree snap turn, continuous move with tunneling vignette).
   If the Console warns that the Starter Assets rig was not found, run step 2.2 first and rebuild.
2. Re-running a builder regenerates the scene from scratch.

## 4. Play / test on PC
- **No headset (XR Interaction Simulator):** press Play. The simulator is spawned automatically in the editor
  (WASD/QE move, hold right mouse to look, Tab cycles the manipulated device, `[` / `]` left / right controller,
  G = grip (grab), T = trigger, M = menu button (pause); the on-screen panel lists the rest).
- **Quest via Quest Link / Air Link:**
  1. In the Meta Horizon Link PC app: Settings > General > set **OpenXR Runtime** to Meta Horizon Link (active).
  2. In Unity: **SplintIt > Setup > Simulator: Disable (testing with Quest Link)** — otherwise the simulated
     devices fight with the real headset. Re-enable it with **Simulator: Enable** when you test without headset.
  3. Connect the headset (Link), then press Play.
- **Standalone Quest build (later):** File > Build Profiles > Android > Switch Platform > Build And Run
  (needs Android Build Support; run Configure XR Project again after installing it so the Android
  validation fixes are applied).

## Status / caveats
- Scripts were statically checked without a running editor, so the first real compile happens on your machine.
  If the Console shows an error, see `Assets/SplintItDemo/SETUP.md` → "If something does not compile".
- `SplintBuildController`, `SaveSystem`, `ComfortSettings`, and `Billboard` were missing
  from the original assets and were implemented to match every call site — review them
  first if behaviour looks off.
- An old `Assets/Samples/XR Interaction Toolkit/3.0.7/XR Device Simulator` sample is still in the project; it is
  not used any more (the 3.6.1 XR Interaction Simulator replaces it) and can be deleted once everything works.
- Quest performance: post-processing (Bloom, tonemapping...) is enabled on the scene cameras by the builder. That is
  fine on PC/Link; for a standalone Quest build consider disabling camera post-processing on Android and keeping
  `URP_Quest` (per-vertex additional lights, no HDR) as the Android quality level's pipeline asset.
- Layout/reach/timer values are tuning constants at the top of
  `Assets/SplintItDemo/Scripts/Editor/HikingDemoSceneBuilder.cs`.
- Educational demo only. The splint order (support → padding → straps) follows the project
  description; real splinting pads between limb and support. Content must be reviewed by a
  qualified first-aid instructor before any release.
