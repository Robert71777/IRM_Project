using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.XR.CoreUtils.Editor;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using PmPackageInfo = UnityEditor.PackageManager.PackageInfo;
using PmSample = UnityEditor.PackageManager.UI.Sample;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// Menu: SplintIt > Setup > Configure XR Project
    /// Batch: Unity.exe -batchmode -projectPath . -executeMethod SplintIt.EditorTools.ProjectSetupTool.ConfigureAll -quit
    ///
    /// Idempotent one-click project setup for Quest (OpenXR) + PC testing (Quest Link / XR Interaction Simulator):
    ///  1. imports the XRI "Starter Assets" + "XR Interaction Simulator" samples (and the optional XR Hands "HandVisualizer"),
    ///  2. assigns the OpenXR loader for Standalone and Android ("Initialize XR on Startup" on),
    ///  3. enables the OpenXR interaction profiles / hand tracking features (and Meta Quest Support on Android),
    ///  4. names Interaction Layer 31 "Teleport" (Starter Assets convention),
    ///  5. assigns the simulator prefab to the XRI simulator settings with auto-instantiate ON (editor only),
    ///  6. sets Fixed Timestep to 1/72 s, per-vertex additional lights on URP_Quest,
    ///  7. runs the automatic OpenXR / XRI project-validation fixes.
    /// Safe to run any number of times. When samples are imported, a second pass runs automatically after
    /// the scripts recompile (so sample-provided validation rules are applied too).
    /// </summary>
    public static class ProjectSetupTool
    {
        const string LogPrefix = "[SplintIt Setup] ";
        const string XriPackage = "com.unity.xr.interaction.toolkit";
        const string HandsPackage = "com.unity.xr.hands";
        const string StarterAssetsSample = "Starter Assets";
        const string InteractionSimulatorSample = "XR Interaction Simulator";
        const string DeviceSimulatorSample = "XR Device Simulator";
        const string HandVisualizerSample = "HandVisualizer";
        const string OpenXRLoaderTypeName = "UnityEngine.XR.OpenXR.OpenXRLoader";
        const string SimulatorSettingsPath = "Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset";
        const string SimulatorSettingsTypeName = "UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation.XRDeviceSimulatorSettings, Unity.XR.Interaction.Toolkit";
        const string InteractionLayerSettingsPath = "Assets/XRI/Settings/Resources/InteractionLayerSettings.asset";
        const string QuestUrpAssetPath = "Assets/SplintItDemo/Rendering/URP_Quest.asset";
        const string SecondPassKey = "SplintIt.ProjectSetup.SecondPassPending";

        const int TeleportLayerIndex = 31;
        const string TeleportLayerName = "Teleport";

        /// <summary>Physics rate matched to the Quest display (72 Hz) so grabbed rigidbodies do not jitter.</summary>
        public const float TargetFixedDeltaTime = 1f / 72f;
        // TimeManager stores the fixed timestep as a rational: m_Count / (m_Numerator / m_Denominator) seconds.
        // 141 120 000 ticks per second is divisible by 72 (and by 90), so 1/72 s is exact.
        const long TimeTicksPerSecond = 141120000;
        const long FixedTimestepTicks72Hz = TimeTicksPerSecond / 72;

        // URP LightRenderingMode: Disabled = 0, PerPixel = 1, PerVertex = 2.
        const int UrpLightRenderingModePerVertex = 2;

        /// <summary>OpenXR features for both PC (Quest Link) and Android (Quest). Matched by feature id string so
        /// the tool compiles and runs even if a feature type is missing from the installed packages.</summary>
        static readonly string[] CommonFeatureIds =
        {
            "com.unity.openxr.feature.input.oculustouch",            // Oculus Touch Controller Profile
            "com.unity.openxr.feature.input.metaquestplus",          // Meta Quest Touch Plus Controller Profile (Quest 3)
            "com.unity.openxr.feature.input.metaquestpro",           // Meta Quest Touch Pro Controller Profile
            "com.unity.openxr.feature.input.handinteraction",        // Hand Interaction Profile
            "com.unity.openxr.feature.input.handtrackingsubsystem",  // XR Hands: Hand Tracking Subsystem (NOT ...input.handtracking = Microsoft Hand Interaction)
            "com.unity.openxr.feature.input.metahandtrackingaim",    // XR Hands: Meta Hand Tracking Aim
        };

        static readonly string[] AndroidOnlyFeatureIds =
        {
            "com.unity.openxr.feature.metaquest",                    // Meta Quest Support
        };

        // ------------------------------------------------------------------ menu

        [MenuItem("SplintIt/Setup/Configure XR Project", false, 0)]
        static void ConfigureFromMenu()
        {
            string summary = RunConfigure();
            if (!Application.isBatchMode)
                EditorUtility.DisplayDialog("SplintIt - Configure XR Project", summary, "OK");
        }

        [MenuItem("SplintIt/Setup/Simulator: Enable (play without headset)", false, 20)]
        static void EnableSimulatorMenu()
        {
            SetSimulatorAutoInstantiate(true, null);
            AssetDatabase.SaveAssets();
        }

        [MenuItem("SplintIt/Setup/Simulator: Disable (testing with Quest Link)", false, 21)]
        static void DisableSimulatorMenu()
        {
            SetSimulatorAutoInstantiate(false, null);
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ entry point

        /// <summary>Runs every setup step. Idempotent. Entry point for
        /// -executeMethod SplintIt.EditorTools.ProjectSetupTool.ConfigureAll</summary>
        public static void ConfigureAll()
        {
            RunConfigure();
        }

        /// <summary>Runs every setup step and returns a human readable summary.</summary>
        public static string RunConfigure()
        {
            var report = new List<string>();
            bool importedSamples = false;

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                const string msg = "Exit Play mode first: XR settings cannot be changed while playing.";
                Debug.LogWarning(LogPrefix + msg);
                return msg;
            }

            Step("Import samples", report, () => importedSamples = ImportSamples(report));
            Step("OpenXR loader", report, () => ConfigureLoaders(report));
            Step("OpenXR features", report, () =>
            {
                EnableOpenXRFeatures(BuildTargetGroup.Standalone, CommonFeatureIds, report);
                EnableOpenXRFeatures(BuildTargetGroup.Android, CommonFeatureIds.Concat(AndroidOnlyFeatureIds), report);
            });
            Step("Teleport interaction layer", report, () => EnsureTeleportInteractionLayer(report));
            Step("XR Interaction Simulator", report, () => SetSimulatorAutoInstantiate(true, report));
            Step("Fixed timestep", report, () => EnsureFixedTimestep(report));
            Step("URP Quest lights", report, () => EnsureQuestPerVertexLights(report));
            Step("OpenXR validation", report, () =>
            {
                RunOpenXRValidationFixes(BuildTargetGroup.Standalone, report);
                if (BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                    RunOpenXRValidationFixes(BuildTargetGroup.Android, report);
                else
                    report.Add("Android Build Support not installed: skipped Android OpenXR validation fixes.");
            });
            Step("XRI validation", report, () =>
            {
                RunXriValidationFixes(BuildTargetGroup.Standalone, report);
                if (BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                    RunXriValidationFixes(BuildTargetGroup.Android, report);
            });

            AssetDatabase.SaveAssets();

            if (importedSamples)
            {
                // Sample scripts (and their project-validation rules) only exist after the next compile.
                SessionState.SetBool(SecondPassKey, true);
                report.Add("Samples were imported: a second setup pass runs automatically after scripts recompile. " +
                           "In -batchmode, run ConfigureAll once more after the editor has reopened the project.");
            }

            report.Add("Next: SplintIt > Build All Scenes (or the individual scene builders).");

            var sb = new StringBuilder();
            foreach (var line in report) sb.AppendLine("- " + line);
            string summary = sb.ToString();
            Debug.Log(LogPrefix + "Configure XR Project finished:\n" + summary);
            return summary;
        }

        [InitializeOnLoadMethod]
        static void ResumeSecondPassAfterReload()
        {
            if (!SessionState.GetBool(SecondPassKey, false)) return;
            SessionState.EraseBool(SecondPassKey);
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
                Debug.Log(LogPrefix + "Running the second setup pass after sample import.");
                RunConfigure();
            };
        }

        static void Step(string name, List<string> report, Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                report.Add(name + ": FAILED (" + e.GetType().Name + ": " + e.Message + ") - see Console.");
                Debug.LogException(e);
            }
        }

        // ------------------------------------------------------------------ 1. samples

        static bool ImportSamples(List<string> report)
        {
            bool imported = false;
            imported |= ImportSample(XriPackage, StarterAssetsSample, true, report);

            // Prefer the new XR Interaction Simulator. Only fall back to the legacy XR Device Simulator if the
            // package has no such sample (OverridePreviousImports then replaces the stale 3.0.7 copy).
            if (FindSample(XriPackage, InteractionSimulatorSample, out _))
                imported |= ImportSample(XriPackage, InteractionSimulatorSample, true, report);
            else
                imported |= ImportSample(XriPackage, DeviceSimulatorSample, true, report);

            // Optional: XR Hands visualizer (only if the package is installed; failures are not fatal).
            if (InstalledVersion(HandsPackage) != null)
            {
                try { imported |= ImportSample(HandsPackage, HandVisualizerSample, false, report); }
                catch (Exception e) { report.Add("Optional XR Hands HandVisualizer sample not imported: " + e.Message); }
            }
            return imported;
        }

        static string InstalledVersion(string packageName)
        {
            var info = PmPackageInfo.FindForPackageName(packageName);
            return info != null ? info.version : null;
        }

        static bool FindSample(string packageName, string sampleName, out PmSample sample)
        {
            sample = default(PmSample);
            string version = InstalledVersion(packageName);
            if (version == null) return false;
            foreach (var s in PmSample.FindByPackage(packageName, version))
            {
                if (string.Equals(s.displayName, sampleName, StringComparison.OrdinalIgnoreCase))
                {
                    sample = s;
                    return true;
                }
            }
            return false;
        }

        /// <returns>true if the sample was imported during this call.</returns>
        static bool ImportSample(string packageName, string sampleName, bool required, List<string> report)
        {
            string version = InstalledVersion(packageName);
            if (version == null)
            {
                report.Add(packageName + " is not installed: cannot import sample '" + sampleName + "'.");
                return false;
            }

            if (!FindSample(packageName, sampleName, out var sample))
            {
                string msg = "Sample '" + sampleName + "' not found in " + packageName + " " + version + ".";
                report.Add(msg);
                if (required) Debug.LogWarning(LogPrefix + msg);
                return false;
            }

            if (sample.isImported)
            {
                report.Add("Sample '" + sampleName + "' already imported (" + sample.importPath + ").");
                return false;
            }

            bool ok = sample.Import(PmSample.ImportOptions.OverridePreviousImports | PmSample.ImportOptions.HideImportWindow);
            report.Add(ok
                ? "Imported sample '" + sampleName + "' " + version + " -> " + sample.importPath
                : "FAILED to import sample '" + sampleName + "' (Window > Package Manager > " + packageName + " > Samples).");
            return ok;
        }

        // ------------------------------------------------------------------ 2. loaders

        static XRGeneralSettingsPerBuildTarget GetOrCreatePerBuildTargetSettings()
        {
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget perTarget);
            if (perTarget != null) return perTarget;

            var guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
            if (guids.Length > 0)
                perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(AssetDatabase.GUIDToAssetPath(guids[0]));

            if (perTarget == null)
            {
                if (!AssetDatabase.IsValidFolder("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            }

            EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);
            return perTarget;
        }

        static void ConfigureLoaders(List<string> report)
        {
            var perTarget = GetOrCreatePerBuildTargetSettings();
            foreach (var group in new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android })
            {
                if (!perTarget.HasSettingsForBuildTarget(group))
                    perTarget.CreateDefaultSettingsForBuildTarget(group);
                if (!perTarget.HasManagerSettingsForBuildTarget(group))
                    perTarget.CreateDefaultManagerSettingsForBuildTarget(group);

                var general = perTarget.SettingsForBuildTarget(group);
                if (general != null && !general.InitManagerOnStart)
                {
                    general.InitManagerOnStart = true;
                    EditorUtility.SetDirty(general);
                }

                var manager = perTarget.ManagerSettingsForBuildTarget(group);
                if (manager == null)
                {
                    report.Add(group + ": no XR manager settings, OpenXR loader NOT assigned.");
                    continue;
                }

                bool has = manager.activeLoaders.Any(l => l != null && l.GetType().FullName == OpenXRLoaderTypeName);
                if (has)
                {
                    report.Add(group + ": OpenXR loader already active.");
                    continue;
                }

                bool ok = XRPackageMetadataStore.AssignLoader(manager, OpenXRLoaderTypeName, group);
                EditorUtility.SetDirty(manager);
                report.Add(group + (ok ? ": OpenXR loader assigned." : ": FAILED to assign the OpenXR loader (Project Settings > XR Plug-in Management)."));
            }
            EditorUtility.SetDirty(perTarget);
        }

        // ------------------------------------------------------------------ 3. OpenXR features

        static void EnableOpenXRFeatures(BuildTargetGroup group, IEnumerable<string> featureIds, List<string> report)
        {
            UnityEditor.XR.OpenXR.Features.FeatureHelpers.RefreshFeatures(group);
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (settings == null)
            {
                report.Add(group + ": OpenXR settings not found (open Project Settings > XR Plug-in Management > OpenXR once).");
                return;
            }

            var enabled = new List<string>();
            var already = new List<string>();
            var missing = new List<string>();
            foreach (var id in featureIds)
            {
                var feature = UnityEditor.XR.OpenXR.Features.FeatureHelpers.GetFeatureWithIdForBuildTarget(group, id);
                if (feature == null) { missing.Add(id); continue; }
                if (feature.enabled) { already.Add(ShortId(id)); continue; }
                feature.enabled = true;
                EditorUtility.SetDirty(feature);
                if (feature.enabled) enabled.Add(ShortId(id));
                else missing.Add(id + " (refused)");
            }
            EditorUtility.SetDirty(settings);

            report.Add(group + " OpenXR features - enabled: " + Join(enabled) + "; already on: " + Join(already) +
                       (missing.Count > 0 ? "; NOT FOUND: " + Join(missing) : ""));
        }

        static string ShortId(string id)
        {
            int i = id.LastIndexOf('.');
            return i >= 0 ? id.Substring(i + 1) : id;
        }

        static string Join(List<string> items) { return items.Count == 0 ? "none" : string.Join(", ", items); }

        // ------------------------------------------------------------------ 4. interaction layer

        static void EnsureTeleportInteractionLayer(List<string> report)
        {
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(InteractionLayerSettingsPath);
            if (asset == null)
            {
                report.Add("InteractionLayerSettings asset not found; Interaction Layer 31 not named (XRI creates it on first use).");
                return;
            }
            var so = new SerializedObject(asset);
            var names = so.FindProperty("m_LayerNames");
            if (names == null || !names.isArray || names.arraySize <= TeleportLayerIndex)
            {
                report.Add("InteractionLayerSettings has an unexpected layout; Interaction Layer 31 not named.");
                return;
            }
            var layer = names.GetArrayElementAtIndex(TeleportLayerIndex);
            if (layer.stringValue == TeleportLayerName) { report.Add("Interaction Layer 31 already 'Teleport'."); return; }
            if (!string.IsNullOrEmpty(layer.stringValue))
            {
                report.Add("Interaction Layer 31 is '" + layer.stringValue + "' (left unchanged; Starter Assets teleport expects 'Teleport').");
                return;
            }
            layer.stringValue = TeleportLayerName;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            report.Add("Interaction Layer 31 named 'Teleport'.");
        }

        // ------------------------------------------------------------------ 5. simulator

        static ScriptableObject LoadSimulatorSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(SimulatorSettingsPath);
            if (settings != null) return settings;

            // XRDeviceSimulatorSettings is internal: create it through ScriptableSettings<T>.Instance.
            var type = Type.GetType(SimulatorSettingsTypeName);
            var instanceProp = type?.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            return instanceProp?.GetValue(null) as ScriptableObject;
        }

        static GameObject FindSimulatorPrefab(out bool classic)
        {
            classic = false;
            string path = FindSamplePrefab(InteractionSimulatorSample, null);
            if (path == null)
            {
                path = FindSamplePrefab(DeviceSimulatorSample, null);
                classic = path != null;
            }
            return path != null ? AssetDatabase.LoadAssetAtPath<GameObject>(path) : null;
        }

        /// <summary>Finds a prefab by exact file name under Assets/Samples/XR Interaction Toolkit, preferring the
        /// installed package version, then the highest version folder.</summary>
        internal static string FindSamplePrefab(string prefabName, string mustContain)
        {
            const string root = "Assets/Samples";
            if (!AssetDatabase.IsValidFolder(root)) return null;
            string installed = InstalledVersion(XriPackage);
            string best = null;
            Version bestVersion = null;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { root }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.Equals(Path.GetFileNameWithoutExtension(path), prefabName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!path.Contains("/XR Interaction Toolkit/")) continue;
                if (mustContain != null && !path.Contains(mustContain)) continue;
                if (installed != null && path.Contains("/" + installed + "/")) return path;
                var v = SampleFolderVersion(path);
                if (best == null || v > bestVersion) { best = path; bestVersion = v; }
            }
            return best;
        }

        static Version SampleFolderVersion(string path)
        {
            const string marker = "/XR Interaction Toolkit/";
            int i = path.IndexOf(marker, StringComparison.Ordinal);
            if (i < 0) return new Version(0, 0);
            string rest = path.Substring(i + marker.Length);
            int slash = rest.IndexOf('/');
            string ver = slash >= 0 ? rest.Substring(0, slash) : rest;
            int dash = ver.IndexOf('-');
            if (dash >= 0) ver = ver.Substring(0, dash);
            return Version.TryParse(ver, out var v) ? v : new Version(0, 0);
        }

        /// <summary>Editor-only auto-instantiation of the XR Interaction Simulator prefab (keyboard + mouse VR).
        /// Turn it OFF when testing with a real headset over Quest Link, otherwise simulated and real devices fight.</summary>
        static void SetSimulatorAutoInstantiate(bool on, List<string> report)
        {
            var settings = LoadSimulatorSettings();
            if (settings == null)
            {
                string msg = "XRDeviceSimulatorSettings not found (Project Settings > XR Plug-in Management > XR Interaction Toolkit).";
                if (report != null) report.Add(msg); else Debug.LogWarning(LogPrefix + msg);
                return;
            }

            var so = new SerializedObject(settings);
            var prefab = FindSimulatorPrefab(out bool classic);
            if (on && prefab == null)
            {
                string msg = "Simulator prefab not found under Assets/Samples: import the 'XR Interaction Simulator' sample (run Configure XR Project).";
                if (report != null) report.Add(msg); else Debug.LogWarning(LogPrefix + msg);
            }

            SetBool(so, "m_AutomaticallyInstantiateSimulatorPrefab", on && prefab != null);
            SetBool(so, "m_AutomaticallyInstantiateInEditorOnly", true);
            if (prefab != null)
            {
                SetBool(so, "m_UseClassic", classic);
                var p = so.FindProperty("m_SimulatorPrefab");
                if (p != null) p.objectReferenceValue = prefab;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);

            string result = on && prefab != null
                ? "Simulator auto-instantiate ON (editor only): " + AssetDatabase.GetAssetPath(prefab)
                : "Simulator auto-instantiate OFF.";
            if (report != null) report.Add(result); else Debug.Log(LogPrefix + result);
        }

        static void SetBool(SerializedObject so, string prop, bool value)
        {
            var p = so.FindProperty(prop);
            if (p != null) p.boolValue = value;
        }

        // ------------------------------------------------------------------ 6. time / rendering

        static void EnsureFixedTimestep(List<string> report)
        {
            var objs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TimeManager.asset");
            bool done = false;
            if (objs != null && objs.Length > 0 && objs[0] != null)
            {
                var so = new SerializedObject(objs[0]);
                var p = so.FindProperty("Fixed Timestep");
                if (p != null && p.propertyType == SerializedPropertyType.Float)
                {
                    if (Mathf.Abs(p.floatValue - TargetFixedDeltaTime) > 1e-6f) p.floatValue = TargetFixedDeltaTime;
                    done = true;
                }
                else if (p != null)
                {
                    var count = p.FindPropertyRelative("m_Count");
                    var num = p.FindPropertyRelative("m_Rate.m_Numerator");
                    var den = p.FindPropertyRelative("m_Rate.m_Denominator");
                    if (count != null && num != null && den != null)
                    {
                        count.longValue = FixedTimestepTicks72Hz;
                        num.longValue = TimeTicksPerSecond;
                        den.longValue = 1;
                        done = true;
                    }
                }
                if (done)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(objs[0]);
                }
            }

            // Fallback when the serialized layout is unknown: the Time API writes the same project setting.
            if (!done) Time.fixedDeltaTime = TargetFixedDeltaTime;

            report.Add("Fixed Timestep = 1/72 s (" + TargetFixedDeltaTime.ToString("0.000000") + " s).");
        }

        static void EnsureQuestPerVertexLights(List<string> report)
        {
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(QuestUrpAssetPath);
            if (asset == null) { report.Add("URP_Quest asset not found; lights unchanged."); return; }
            var so = new SerializedObject(asset);
            var p = so.FindProperty("m_AdditionalLightsRenderingMode");
            if (p == null) { report.Add("URP_Quest: m_AdditionalLightsRenderingMode not found."); return; }
            if (p.intValue != UrpLightRenderingModePerVertex)
            {
                p.intValue = UrpLightRenderingModePerVertex;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(asset);
            }
            report.Add("URP_Quest additional lights: per-vertex.");
        }

        // ------------------------------------------------------------------ 7. validation

        static void RunOpenXRValidationFixes(BuildTargetGroup group, List<string> report)
        {
            var issues = new List<UnityEngine.XR.OpenXR.Features.OpenXRFeature.ValidationRule>();
            UnityEditor.XR.OpenXR.OpenXRProjectValidation.GetCurrentValidationIssues(issues, group);
            int fixedCount = 0;
            var manual = new List<string>();
            foreach (var rule in issues)
            {
                if (rule == null) continue;
                if (rule.fixIt != null && rule.fixItAutomatic)
                {
                    try { rule.fixIt(); fixedCount++; }
                    catch (Exception e) { manual.Add(rule.message + " (auto-fix threw " + e.GetType().Name + ")"); }
                }
                else manual.Add(rule.message);
            }
            report.Add(group + " OpenXR validation: " + issues.Count + " issue(s), " + fixedCount + " auto-fixed" +
                       (manual.Count > 0 ? ", manual: " + string.Join(" | ", manual) : "."));
        }

        static void RunXriValidationFixes(BuildTargetGroup group, List<string> report)
        {
            var method = typeof(BuildValidator).GetMethod("GetCurrentValidationIssues", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (method == null) { report.Add("XRI validation: BuildValidator API not found, skipped (use Project Settings > XR Plug-in Management > Project Validation)."); return; }

            var issues = new HashSet<BuildValidationRule>();
            method.Invoke(null, new object[] { issues, group });
            int fixedCount = 0, total = 0;
            var manual = new List<string>();
            foreach (var rule in issues.ToList())
            {
                if (rule == null || rule.SceneOnlyValidation) continue;
                string cat = rule.Category ?? string.Empty;
                if (cat.IndexOf("XR Interaction Toolkit", StringComparison.OrdinalIgnoreCase) < 0 &&
                    cat.IndexOf("XR Hands", StringComparison.OrdinalIgnoreCase) < 0) continue;
                total++;
                if (rule.FixIt != null && rule.FixItAutomatic)
                {
                    try { rule.FixIt(); fixedCount++; }
                    catch (Exception e) { manual.Add(rule.Message + " (auto-fix threw " + e.GetType().Name + ")"); }
                }
                else manual.Add(rule.Message);
            }
            report.Add(group + " XRI/XR Hands validation: " + total + " issue(s), " + fixedCount + " auto-fixed" +
                       (manual.Count > 0 ? ", manual: " + string.Join(" | ", manual) : "."));
        }
    }
}
