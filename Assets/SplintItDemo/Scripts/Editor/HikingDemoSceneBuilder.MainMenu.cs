using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// Menu: SplintIt > Build Main Menu Scene
    /// The SplintIt VR main menu: the player stands on a small floating stone platform; ahead floats the badge's
    /// diorama island (stone-bordered tile, river + waterfall, snowy mountain, pines; modelled in Blender by
    /// tools/blender/mainmenu/build_island.py) under the big SplintIt wordmark, in a brand-teal sky. Near-field,
    /// poke- and ray-reachable boards: Home, Play (three curved scenario cards with thumbnails, Guided / Evaluation
    /// and the best saved evaluation), Settings (comfort + audio), Credits. Runtime: MainMenuController,
    /// SceneFader (fade + async load), MenuSelection (scenario/mode hand-off to DemoFlow), MenuPrefs.
    /// Re-run any time; it also keeps MainMenu first in Build Settings and applies the PlayerSettings branding.
    /// </summary>
    public static partial class HikingDemoSceneBuilder
    {
        const string MainMenuScenePath = Root + "/Scenes/MainMenu.unity";
        const string MMDir = Root + "/Art/MainMenu";
        const string MMBranding = Root + "/Art/Branding";
        static readonly Vector3 MMEye = new Vector3(0f, 1.6f, 0f);

        // brand palette (badge: deep teal / navy, cyan accent, cream lettering, forest greens)
        const string MMCardHex = "#0B2A31";
        const string MMSurfaceHex = "#12404A";
        const string MMCyanHex = "#2CCBC5";
        const string MMCyanBrightHex = "#5FF2EC";
        const string MMCreamHex = "#F6E9DA";
        const string MMMutedHex = "#9CC3C2";
        const string MMDimHex = "#6B9597";
        const string MMInkHex = "#072328";
        const string MMSecondaryHex = "#1B5864";
        const string MMGuidedHex = "#2F6FD6";
        const string MMEvalHex = "#E0661A";
        const string MMQuitHex = "#8A3A40";

        static TMP_FontAsset mmFontBold, mmFontBody;
        static readonly Dictionary<string, Sprite> mmIcons = new Dictionary<string, Sprite>();
        static readonly Dictionary<string, Material> mmMats = new Dictionary<string, Material>();
        static Sprite mmBarSprite;

        // ------------------------------------------------------------------ entry points

        [MenuItem("SplintIt/Build Main Menu Scene")]
        public static void BuildMainMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[SplintIt] Leave Play mode before building the main menu scene.");
                return;
            }
            if (TMP_Settings.instance == null)
            {
                EditorUtility.DisplayDialog("SplintIt",
                    "TextMeshPro Essential Resources are missing.\n\nOpen Window > TextMeshPro > Import TMP Essential Resources, then run this menu item again.", "OK");
                return;
            }

            mmIcons.Clear();
            mmMats.Clear();
            Folder(Root + "/Scenes");
            Folder(MMDir + "/Materials");
            Folder(MMDir + "/Textures");
            Folder(MMDir + "/Resources");
            Folder(MMDir + "/Thumbnails");

            ConfigureBrandingImports();
            MMConfigureArtImports();
            mmFontBold = MMFont("Fredoka-SemiBold.ttf", "MM_Fredoka_SemiBold SDF");
            mmFontBody = MMFont("Fredoka-Medium.ttf", "MM_Fredoka_Medium SDF");
            MMCaptureThumbnails(false);           // opens the scenario scenes: must run before the new scene
            MMFadeResources();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var env = new GameObject("Environment").transform;
            MMLighting(env);
            MMEnvironment(env);
            MMPostVolume(env);

            var rig = EnsureRig();
            EnableCameraPost();
            MMRigForMenu(rig);

            var ui = new GameObject("MainMenuUI").transform;
            MMLogo(ui);
            var menu = MMBuildMenu(ui);
            MMApplyFonts(ui);

            EditorSceneManager.SaveScene(scene, MainMenuScenePath);
            EnsureMainMenuFirst();
            ApplyMainMenuPlayerSettings();
            AssetDatabase.SaveAssets();

            Debug.Log("[SplintIt] Scene built: " + MainMenuScenePath + (rig == null ? "  (NO XR ORIGIN FOUND)" : "") +
                      "  (controller " + (menu != null ? "ok" : "missing") + ")");
            if (SceneView.lastActiveSceneView != null)
                SceneView.lastActiveSceneView.ShowNotification(new GUIContent("Main menu scene built"), 4f);
        }

        [MenuItem("SplintIt/Main Menu/Capture Scenario Thumbnails")]
        public static void CaptureScenarioThumbnailsMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            MMCaptureThumbnails(true);
            if (File.Exists(MainMenuScenePath)) EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
        }

        [MenuItem("SplintIt/Main Menu/Ensure Main Menu First In Build")]
        public static void EnsureMainMenuFirstMenu()
        {
            EnsureMainMenuFirst();
        }

        /// <summary>Puts MainMenu at index 0 of the build scene list (removing any other entry for it) and keeps every
        /// other scene in its current order. No-op when the MainMenu scene does not exist yet. Safe to call any time,
        /// e.g. after other builders re-insert their scenes at index 0.</summary>
        public static void EnsureMainMenuFirst()
        {
            if (!File.Exists(MainMenuScenePath)) return;
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (list.Count > 0 && list[0].path == MainMenuScenePath && list[0].enabled &&
                list.FindAll(s => s.path == MainMenuScenePath).Count == 1) return;
            list.RemoveAll(s => s.path == MainMenuScenePath);
            list.Insert(0, new EditorBuildSettingsScene(MainMenuScenePath, true));
            mmFixingBuildList = true;
            try { EditorBuildSettings.scenes = list.ToArray(); }
            finally { mmFixingBuildList = false; }
        }

        static bool mmFixingBuildList;

        /// <summary>Other builders insert their scenes at index 0 when they are missing; keep MainMenu first afterwards.</summary>
        [InitializeOnLoadMethod]
        static void MMWatchBuildList()
        {
            EditorBuildSettings.sceneListChanged -= MMOnSceneListChanged;
            EditorBuildSettings.sceneListChanged += MMOnSceneListChanged;
        }

        static void MMOnSceneListChanged()
        {
            if (mmFixingBuildList) return;
            // defer: the builder that changed the list may still be mid-way through its own edits
            EditorApplication.delayCall -= EnsureMainMenuFirst;
            EditorApplication.delayCall += EnsureMainMenuFirst;
        }

        /// <summary>Product / company / default icon / splash colour (via the PlayerSettings API, never by editing YAML).</summary>
        [MenuItem("SplintIt/Main Menu/Apply Player Settings")]
        public static void ApplyMainMenuPlayerSettings()
        {
            if (PlayerSettings.productName != "SplintIt VR") PlayerSettings.productName = "SplintIt VR";
            // keep the existing company id: it is part of the bundle id and of the save-file folder
            if (string.IsNullOrEmpty(PlayerSettings.companyName) || PlayerSettings.companyName == "DefaultCompany")
                PlayerSettings.companyName = "SplintItTeam";
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(MMBranding + "/SplintIt_AppIcon_512.png");
            if (icon != null)
                PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            PlayerSettings.SplashScreen.backgroundColor = H("#0E2F38");
            PlayerSettings.SplashScreen.unityLogoStyle = PlayerSettings.SplashScreen.UnityLogoStyle.LightOnDark;
            var wordmark = AssetDatabase.LoadAssetAtPath<Sprite>(MMBranding + "/SplintIt_Wordmark_Transparent.png");
            if (wordmark != null)
            {
                PlayerSettings.SplashScreen.logos = new[] { PlayerSettings.SplashScreenLogo.Create(2f, wordmark) };
                PlayerSettings.SplashScreen.drawMode = PlayerSettings.SplashScreen.DrawMode.AllSequential;
            }
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ imports

        static void ConfigureBrandingImports()
        {
            foreach (var path in Directory.GetFiles(MMBranding, "*.png"))
            {
                string p = path.Replace('\\', '/');
                string n = Path.GetFileNameWithoutExtension(p);
                var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                if (ti == null) continue;
                bool icon = n.StartsWith("SplintIt_AppIcon");
                bool small = n.StartsWith("SplintIt_Icon_");
                // in-world logos are minified a lot (2 m wide at ~5 m): mip maps + trilinear keep them crisp and stable;
                // icons / app icons are shown at (near) native size: no mip maps.
                bool world = n.Contains("Wordmark") || n.Contains("Badge") || n.Contains("KeyArt") || n.Contains("Banner");
                bool changed = false;
                changed |= MMSet(ti.textureType, icon ? TextureImporterType.Default : TextureImporterType.Sprite, v => ti.textureType = v);
                if (!icon)
                {
                    changed |= MMSet(ti.spriteImportMode, SpriteImportMode.Single, v => ti.spriteImportMode = v);
                    var s = new TextureImporterSettings();
                    ti.ReadTextureSettings(s);
                    if (s.spriteMeshType != SpriteMeshType.FullRect) { s.spriteMeshType = SpriteMeshType.FullRect; ti.SetTextureSettings(s); changed = true; }
                }
                changed |= MMSet(ti.alphaIsTransparency, true, v => ti.alphaIsTransparency = v);
                changed |= MMSet(ti.mipmapEnabled, world, v => ti.mipmapEnabled = v);
                changed |= MMSet(ti.wrapMode, TextureWrapMode.Clamp, v => ti.wrapMode = v);
                changed |= MMSet(ti.filterMode, world ? FilterMode.Trilinear : FilterMode.Bilinear, v => ti.filterMode = v);
                changed |= MMSet(ti.anisoLevel, world ? 8 : 1, v => ti.anisoLevel = v);
                changed |= MMSet(ti.npotScale, TextureImporterNPOTScale.None, v => ti.npotScale = v);
                int max = icon ? 512 : small ? 256 : 2048;
                changed |= MMSet(ti.maxTextureSize, max, v => ti.maxTextureSize = v);
                changed |= MMSet(ti.textureCompression, world ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed, v => ti.textureCompression = v);
                if (changed) ti.SaveAndReimport();
            }
        }

        static bool MMSet<T>(T current, T wanted, System.Action<T> set)
        {
            if (EqualityComparer<T>.Default.Equals(current, wanted)) return false;
            set(wanted);
            return true;
        }

        static void MMConfigureArtImports()
        {
            AssetDatabase.Refresh();
            foreach (var path in Directory.GetFiles(MMDir + "/Models", "*.fbx"))
            {
                var mi = AssetImporter.GetAtPath(path.Replace('\\', '/')) as ModelImporter;
                if (mi == null) continue;
                bool changed = false;
                changed |= MMSet(mi.materialImportMode, ModelImporterMaterialImportMode.None, v => mi.materialImportMode = v);
                changed |= MMSet(mi.importAnimation, false, v => mi.importAnimation = v);
                changed |= MMSet(mi.animationType, ModelImporterAnimationType.None, v => mi.animationType = v);
                changed |= MMSet(mi.importCameras, false, v => mi.importCameras = v);
                changed |= MMSet(mi.importLights, false, v => mi.importLights = v);
                changed |= MMSet(mi.importNormals, ModelImporterNormals.Import, v => mi.importNormals = v);
                changed |= MMSet(mi.isReadable, false, v => mi.isReadable = v);
                changed |= MMSet(mi.meshCompression, ModelImporterMeshCompression.Off, v => mi.meshCompression = v);
                changed |= MMSet(mi.importBlendShapes, false, v => mi.importBlendShapes = v);
                if (changed) mi.SaveAndReimport();
            }
            var pal = AssetImporter.GetAtPath(MMDir + "/Textures/T_MenuPalette.png") as TextureImporter;
            if (pal != null)
            {
                // palette atlas: no mips (cells would bleed into each other in the distance), bilinear inside a cell
                pal.textureType = TextureImporterType.Default;
                pal.mipmapEnabled = false;
                pal.filterMode = FilterMode.Bilinear;
                pal.wrapMode = TextureWrapMode.Clamp;
                pal.textureCompression = TextureImporterCompression.Uncompressed;
                pal.sRGBTexture = true;
                pal.SaveAndReimport();
            }
            foreach (var path in Directory.GetFiles(MMDir + "/Audio"))
            {
                string p = path.Replace('\\', '/');
                if (p.EndsWith(".meta")) continue;
                var ai = AssetImporter.GetAtPath(p) as AudioImporter;
                if (ai == null) continue;
                bool music = Path.GetFileName(p).StartsWith("MM_Music");
                var s = ai.defaultSampleSettings;
                s.loadType = music ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = music ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.ADPCM;
                s.quality = music ? 0.55f : 1f;
                s.preloadAudioData = !music;
                ai.defaultSampleSettings = s;
                ai.forceToMono = !music;
                ai.loadInBackground = music;
                ai.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------------ fonts (Fredoka, SIL OFL 1.1)

        const string MMChars = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~·–—’…°%";

        static TMP_FontAsset MMFont(string ttf, string assetName)
        {
            string assetPath = MMDir + "/Fonts/" + assetName + ".asset";
            var fa = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
            if (fa != null && fa.atlasTextures != null && fa.atlasTextures.Length > 0 && fa.atlasTextures[0] != null && fa.material != null)
                return fa;
            var font = AssetDatabase.LoadAssetAtPath<Font>(MMDir + "/Fonts/" + ttf);
            if (font == null) { Debug.LogWarning("[SplintIt] Main menu font missing: " + ttf); return null; }
            if (fa != null) AssetDatabase.DeleteAsset(assetPath);
            fa = TMP_FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            if (fa == null) return null;
            fa.name = assetName;
            AssetDatabase.CreateAsset(fa, assetPath);
            fa.atlasTextures[0].name = assetName + " Atlas";
            AssetDatabase.AddObjectToAsset(fa.atlasTextures[0], fa);
            fa.material.name = assetName + " Material";
            AssetDatabase.AddObjectToAsset(fa.material, fa);
            string missing;
            fa.TryAddCharacters(MMChars, out missing);
            if (TMP_Settings.defaultFontAsset != null)
                fa.fallbackFontAssetTable = new List<TMP_FontAsset> { TMP_Settings.defaultFontAsset };
            EditorUtility.SetDirty(fa);
            AssetDatabase.SaveAssets();
            return fa;
        }

        static void MMApplyFonts(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<TMP_Text>(true))
            {
                bool bold = (t.fontStyle & FontStyles.Bold) != 0;
                var f = bold ? mmFontBold : mmFontBody;
                if (f == null) continue;
                t.font = f;
                t.fontSharedMaterial = f.material;
                if (bold) t.fontStyle &= ~FontStyles.Bold;
                EditorUtility.SetDirty(t);
            }
        }

        // ------------------------------------------------------------------ generated textures / icons

        static Texture2D MMTexture(string name, int w, int h, Color32[] px, bool sprite, bool mips, float border = 0f)
        {
            string path = MMDir + "/Textures/" + name + ".png";
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            Object.DestroyImmediate(tex);
            if (!File.Exists(path) || !UiSameBytes(File.ReadAllBytes(path), png)) File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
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
            ti.alphaIsTransparency = true;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.mipmapEnabled = mips;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = mips ? FilterMode.Trilinear : FilterMode.Bilinear;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Color32[] MMRadial(int w, int h, float power, float ring)
        {
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float dx = (x + 0.5f) / w * 2f - 1f, dy = (y + 0.5f) / h * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = ring > 0f ? Mathf.Exp(-Mathf.Pow((d - ring) / 0.12f, 2f)) : Mathf.Pow(Mathf.Clamp01(1f - d), power);
                    px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            return px;
        }

        static Sprite MMIcon(string name)
        {
            Sprite s;
            if (mmIcons.TryGetValue(name, out s) && s != null) return s;
            const int N = 128, SS = 3;
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < SS; sy++)
                        for (int sx = 0; sx < SS; sx++)
                            if (MMIconHit(name, new Vector2((x + (sx + 0.5f) / SS) / N, (y + (sy + 0.5f) / SS) / N))) hits++;
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(hits * 255 / (SS * SS)));
                }
            Folder(MMDir + "/Textures/Icons");
            string path = MMDir + "/Textures/Icons/MM_Icon_" + name + ".png";
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            tex.SetPixels32(px); tex.Apply();
            byte[] png = tex.EncodeToPNG();
            Object.DestroyImmediate(tex);
            if (!File.Exists(path) || !UiSameBytes(File.ReadAllBytes(path), png)) File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            UiConfigureImporter(path, true, 0);
            s = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            mmIcons[name] = s;
            return s;
        }

        static bool MMIconHit(string name, Vector2 p)
        {
            var c = new Vector2(0.5f, 0.5f);
            float d = (p - c).magnitude;
            float ang = Mathf.Atan2(p.y - 0.5f, p.x - 0.5f);
            switch (name)
            {
                case "gear":
                {
                    bool body = d < 0.33f && d > 0.13f;
                    float k = Mathf.Repeat(ang / (Mathf.PI * 2f) * 8f + 0.25f, 1f);
                    bool tooth = d >= 0.3f && d < 0.45f && k < 0.5f;
                    return body || tooth;
                }
                case "power":
                {
                    float deg = ang * Mathf.Rad2Deg;
                    bool arc = Mathf.Abs(d - 0.32f) < 0.065f && !(deg > 55f && deg < 125f);
                    return arc || UiLine(p, 0.5f, 0.5f, 0.5f, 0.9f, 0.065f);
                }
                case "minus":
                    return UiRBox(p, 0.12f, 0.4f, 0.88f, 0.6f, 0.08f);
                case "back":
                    return UiLine(p, 0.64f, 0.18f, 0.32f, 0.5f, 0.085f) || UiLine(p, 0.32f, 0.5f, 0.64f, 0.82f, 0.085f);
                case "heart":
                {
                    float x = (p.x - 0.5f) * 2.5f, y = (p.y - 0.47f) * 2.5f;
                    float a = x * x + y * y - 1f;
                    return a * a * a - x * x * y * y * y <= 0f;
                }
                case "book":
                {
                    var l = new[] { new Vector2(0.06f, 0.22f), new Vector2(0.46f, 0.14f), new Vector2(0.46f, 0.80f), new Vector2(0.06f, 0.88f) };
                    var r = new[] { new Vector2(0.54f, 0.14f), new Vector2(0.94f, 0.22f), new Vector2(0.94f, 0.88f), new Vector2(0.54f, 0.80f) };
                    return UiInPoly(p, l) || UiInPoly(p, r);
                }
                case "target":
                    return Mathf.Abs(d - 0.3f) < 0.055f || d < 0.085f ||
                           UiLine(p, 0.5f, 0.04f, 0.5f, 0.2f, 0.05f) || UiLine(p, 0.5f, 0.8f, 0.5f, 0.96f, 0.05f) ||
                           UiLine(p, 0.04f, 0.5f, 0.2f, 0.5f, 0.05f) || UiLine(p, 0.8f, 0.5f, 0.96f, 0.5f, 0.05f);
                case "person":
                    return UiCircle(p, 0.5f, 0.76f, 0.15f) || UiRBox(p, 0.26f, 0.08f, 0.74f, 0.56f, 0.18f);
                case "eye":
                {
                    float x = (p.x - 0.5f) / 0.46f;
                    float hgt = 0.3f * (1f - x * x);
                    bool outer = Mathf.Abs(x) < 1f && Mathf.Abs(p.y - 0.5f) < hgt;
                    bool inner = Mathf.Abs(x) < 0.82f && Mathf.Abs(p.y - 0.5f) < hgt - 0.07f;
                    return (outer && !inner) || d < 0.15f;
                }
                case "cc":
                {
                    bool bubble = UiRBox(p, 0.06f, 0.3f, 0.94f, 0.9f, 0.14f) || UiTri(p, new Vector2(0.22f, 0.34f), new Vector2(0.44f, 0.34f), new Vector2(0.2f, 0.1f));
                    bool lines = UiRBox(p, 0.2f, 0.64f, 0.8f, 0.72f, 0.04f) || UiRBox(p, 0.2f, 0.47f, 0.62f, 0.55f, 0.04f);
                    return bubble && !lines;
                }
                case "note":
                    return UiCircle(p, 0.3f, 0.24f, 0.13f) || UiCircle(p, 0.7f, 0.32f, 0.13f) ||
                           UiLine(p, 0.42f, 0.24f, 0.42f, 0.84f, 0.05f) || UiLine(p, 0.82f, 0.32f, 0.82f, 0.92f, 0.05f) ||
                           UiLine(p, 0.42f, 0.84f, 0.82f, 0.92f, 0.08f);
                case "speaker":
                {
                    bool body = UiRBox(p, 0.06f, 0.36f, 0.3f, 0.64f, 0.03f) ||
                                UiInPoly(p, new[] { new Vector2(0.26f, 0.36f), new Vector2(0.54f, 0.12f), new Vector2(0.54f, 0.88f), new Vector2(0.26f, 0.64f) });
                    float dd = (p - new Vector2(0.5f, 0.5f)).magnitude;
                    float deg = Mathf.Abs(ang * Mathf.Rad2Deg);
                    bool waves = p.x > 0.62f && deg < 48f && (Mathf.Abs(dd - 0.24f) < 0.045f || Mathf.Abs(dd - 0.4f) < 0.045f);
                    return body || waves;
                }
                case "bubble":
                    return UiRBox(p, 0.06f, 0.3f, 0.94f, 0.9f, 0.2f) || UiTri(p, new Vector2(0.24f, 0.34f), new Vector2(0.46f, 0.34f), new Vector2(0.18f, 0.08f));
                case "spark":
                {
                    var star = new Vector2[8];
                    for (int i = 0; i < 8; i++)
                    {
                        float a = Mathf.PI * 0.5f + i * Mathf.PI / 4f;
                        float r = i % 2 == 0 ? 0.46f : 0.14f;
                        star[i] = new Vector2(0.5f + Mathf.Cos(a) * r, 0.5f + Mathf.Sin(a) * r);
                    }
                    return UiInPoly(p, star);
                }
                case "turn":
                {
                    float deg = ang * Mathf.Rad2Deg;
                    bool arc = Mathf.Abs(d - 0.3f) < 0.06f && (deg < 10f || deg > 60f) && deg > -170f;
                    bool head = UiTri(p, new Vector2(0.66f, 0.56f), new Vector2(0.96f, 0.56f), new Vector2(0.81f, 0.34f));
                    return arc || head;
                }
                case "height":
                    return UiLine(p, 0.5f, 0.12f, 0.5f, 0.88f, 0.06f) || UiTri(p, new Vector2(0.28f, 0.7f), new Vector2(0.72f, 0.7f), new Vector2(0.5f, 0.96f)) ||
                           UiTri(p, new Vector2(0.28f, 0.3f), new Vector2(0.72f, 0.3f), new Vector2(0.5f, 0.04f));
            }
            return false;
        }

        // ------------------------------------------------------------------ materials

        static Material MMMat(string name, string shader, System.Action<Material> setup)
        {
            Material m;
            if (mmMats.TryGetValue(name, out m) && m != null) return m;
            string path = MMDir + "/Materials/" + name + ".mat";
            var sh = Shader.Find(shader);
            if (sh == null) { Debug.LogWarning("[SplintIt] Shader not found: " + shader); sh = UnlitShader; }
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            m.shader = sh;
            m.enableInstancing = true;
            if (setup != null) setup(m);
            EditorUtility.SetDirty(m);
            mmMats[name] = m;
            return m;
        }

        static Material MMPaletteMat()
        {
            var pal = AssetDatabase.LoadAssetAtPath<Texture2D>(MMDir + "/Textures/T_MenuPalette.png");
            return MMMat("M_MenuPalette", "SplintIt/MenuPalette", m => { m.SetTexture("_BaseMap", pal); m.SetColor("_BaseColor", Color.white); });
        }

        static Material MMGlowMat(string name, Texture2D tex, string hex, float intensity, float pulse)
        {
            return MMMat(name, "SplintIt/MenuGlow", m =>
            {
                m.SetTexture("_MainTex", tex);
                m.SetColor("_Color", H(hex));
                m.SetFloat("_Intensity", intensity);
                m.SetFloat("_Pulse", pulse);
            });
        }

        /// <summary>Materials SceneFader loads from Resources (they also pull the shader / logo into player builds).</summary>
        static void MMFadeResources()
        {
            string fadePath = MMDir + "/Resources/" + SceneFader.FadeMaterialResource + ".mat";
            var fade = AssetDatabase.LoadAssetAtPath<Material>(fadePath);
            var sh = Shader.Find("SplintIt/MenuFade");
            if (sh == null) return;
            if (fade == null) { fade = new Material(sh); AssetDatabase.CreateAsset(fade, fadePath); }
            fade.shader = sh;
            fade.SetColor("_Color", Color.black);
            fade.SetTexture("_MainTex", null);
            EditorUtility.SetDirty(fade);

            string logoPath = MMDir + "/Resources/" + SceneFader.LogoMaterialResource + ".mat";
            var logo = AssetDatabase.LoadAssetAtPath<Material>(logoPath);
            if (logo == null) { logo = new Material(sh); AssetDatabase.CreateAsset(logo, logoPath); }
            logo.shader = sh;
            logo.SetColor("_Color", Color.white);
            logo.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(MMBranding + "/SplintIt_Wordmark_Transparent.png"));
            EditorUtility.SetDirty(logo);
        }

        // ------------------------------------------------------------------ lighting / sky / post

        static void MMLighting(Transform env)
        {
            var go = new GameObject("Sun");
            go.transform.SetParent(env, false);
            go.transform.rotation = Quaternion.Euler(38f, 28f, 0f);
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = H("#FFE6C6");
            l.intensity = 1.35f;
            l.shadows = LightShadows.Soft;
            l.shadowStrength = 0.55f;
            l.shadowBias = 0.02f;
            l.shadowNormalBias = 0.3f;
            RenderSettings.sun = l;

            var fill = new GameObject("RimLight");
            fill.transform.SetParent(env, false);
            fill.transform.rotation = Quaternion.Euler(20f, 200f, 0f);
            var f = fill.AddComponent<Light>();
            f.type = LightType.Directional;
            f.color = H("#5FE0D6");
            f.intensity = 0.35f;
            f.shadows = LightShadows.None;
            f.renderMode = LightRenderMode.ForceVertex;

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = H("#7FB9BC");
            RenderSettings.ambientEquatorColor = H("#4E8E90");
            RenderSettings.ambientGroundColor = H("#244E55");
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = H("#2F7377");
            RenderSettings.fogStartDistance = 14f;
            RenderSettings.fogEndDistance = 70f;
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.5f;

            var sky = MMMat("M_MenuSky", "SplintIt/MenuSky", m =>
            {
                m.SetColor("_TopColor", H("#062127"));
                m.SetColor("_MidColor", H("#0E3A42"));
                m.SetColor("_HorizonColor", H("#4FA5A2"));
                m.SetColor("_BottomColor", H("#0A2C33"));
                m.SetColor("_SunColor", H("#FFD9A0"));
                m.SetVector("_SunDir", -go.transform.forward);
                m.SetFloat("_GlowStrength", 0.5f);
                m.SetFloat("_WispStrength", 0.2f);
                m.SetFloat("_StarStrength", 0.55f);
            });
            RenderSettings.skybox = sky;
        }

        static void MMPostVolume(Transform env)
        {
            var volType = System.Type.GetType("UnityEngine.Rendering.Volume, Unity.RenderPipelines.Core.Runtime");
            var profType = System.Type.GetType("UnityEngine.Rendering.VolumeProfile, Unity.RenderPipelines.Core.Runtime");
            if (volType == null || profType == null) return;
            string path = MMDir + "/Materials/MM_MainMenuPost.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance(profType);
            AssetDatabase.CreateAsset(profile, path);
            var tone = AddVolumeEffect(profile, "Tonemapping");
            SetVolumeParam(tone, "mode", 1);
            var bloom = AddVolumeEffect(profile, "Bloom");
            SetVolumeParam(bloom, "threshold", 0.95f);
            SetVolumeParam(bloom, "intensity", 0.35f);
            SetVolumeParam(bloom, "scatter", 0.6f);
            SetVolumeParam(bloom, "highQualityFiltering", false);
            var col = AddVolumeEffect(profile, "ColorAdjustments");
            SetVolumeParam(col, "postExposure", 0.1f);
            SetVolumeParam(col, "contrast", 8f);
            SetVolumeParam(col, "saturation", 10f);
            var vig = AddVolumeEffect(profile, "Vignette");
            SetVolumeParam(vig, "intensity", 0.16f);
            SetVolumeParam(vig, "smoothness", 0.5f);
            EditorUtility.SetDirty(profile);
            var go = new GameObject("PostProcessVolume");
            go.transform.SetParent(env, false);
            var vol = go.AddComponent(volType);
            var isGlobal = volType.GetProperty("isGlobal");
            if (isGlobal != null) isGlobal.SetValue(vol, true);
            var shared = volType.GetField("sharedProfile");
            if (shared != null) shared.SetValue(vol, profile);
        }

        // ------------------------------------------------------------------ environment

        static readonly Vector3 MMIslandPos = new Vector3(0f, 0.95f, 4.6f);
        const float MMIslandTilt = -14f;

        static void MMEnvironment(Transform env)
        {
            var palette = MMPaletteMat();
            var water = MMMat("M_MenuWater", "SplintIt/MenuWater", null);
            var dot = MMTexture("MM_SoftDot", 64, 64, MMRadial(64, 64, 2.2f, 0f), false, true);
            var ringTex = MMTexture("MM_RingGlow", 128, 128, MMRadial(128, 128, 0f, 0.82f), false, true);

            // --- the player's floating platform (floor top at y = 0)
            var platModel = AssetDatabase.LoadAssetAtPath<GameObject>(MMDir + "/Models/MM_Platform.fbx");
            if (platModel != null)
            {
                var plat = MMModel(platModel, env, "Platform", Vector3.zero, Quaternion.identity, Vector3.one);
                MMAssign(plat, "MM_Platform", palette, true);
                var ring = plat.transform.Find("MM_PlatformRing");
                if (ring != null)
                {
                    var ringGrad = new Color32[64 * 4];
                    for (int i = 0; i < ringGrad.Length; i++)
                        ringGrad[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Pow(Mathf.Sin(Mathf.PI * ((i % 64) + 0.5f) / 64f), 1.5f) * 255f));
                    var ringMat = MMGlowMat("M_MenuSpotRing", MMTexture("MM_RingGrad", 64, 4, ringGrad, false, false), MMCyanBrightHex, 0.9f, 0.35f);
                    MMAssign(plat, "MM_PlatformRing", ringMat, false);
                    ClearStatic(ring);
                }
                var floor = new GameObject("FloorCollider").AddComponent<BoxCollider>();
                floor.transform.SetParent(plat.transform, false);
                floor.center = new Vector3(0f, -0.1f, 0f);
                floor.size = new Vector3(2.1f, 0.2f, 2.1f);
            }
            // soft glow under the standing spot
            MMQuad(env, "SpotGlow", new Vector3(0f, 0.012f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector2(1.3f, 1.3f),
                MMGlowMat("M_MenuSpotGlow", ringTex, MMCyanHex, 0.55f, 0.25f));

            // --- the diorama island (bobs + sways gently)
            var islandModel = AssetDatabase.LoadAssetAtPath<GameObject>(MMDir + "/Models/MM_Island.fbx");
            var pivot = new GameObject("Diorama").transform;
            pivot.SetParent(env, false);
            pivot.localPosition = MMIslandPos;
            var motion = pivot.gameObject.AddComponent<MenuAmbientMotion>();
            motion.bobAmplitude = 0.05f; motion.bobPeriod = 9f; motion.swayDegrees = 7f; motion.swayPeriod = 34f; motion.rollDegrees = 0.6f;
            if (islandModel != null)
            {
                var island = MMModel(islandModel, pivot, "Island", Vector3.zero, Quaternion.Euler(MMIslandTilt, 0f, 0f), Vector3.one * 1.15f);
                MMAssign(island, "MM_Island", palette, true);
                MMAssign(island, "MM_Water", water, false);
                ClearStatic(island.transform);
                var wmf = island.transform.Find("MM_Water");
                if (wmf != null) MMMist(wmf, dot);
            }
            MMMotes(pivot, dot);

            // --- small islets and clouds for depth
            var islets = AssetDatabase.LoadAssetAtPath<GameObject>(MMDir + "/Models/MM_Islets.fbx");
            if (islets != null)
            {
                MMIslet(env, islets, "MM_Islet_A", new Vector3(-3.9f, 1.9f, 7.6f), 25f, 1.1f, 0f, palette);
                MMIslet(env, islets, "MM_Islet_B", new Vector3(4.2f, 0.7f, 6.6f), -40f, 1.0f, 3.1f, palette);
                MMIslet(env, islets, "MM_Islet_B", new Vector3(-6.5f, -0.4f, 3.2f), 70f, 0.8f, 5.3f, palette);
                MMIslet(env, islets, "MM_Islet_A", new Vector3(6.8f, 2.6f, 2.0f), -110f, 0.7f, 1.7f, palette);
            }
            var clouds = AssetDatabase.LoadAssetAtPath<GameObject>(MMDir + "/Models/MM_Clouds.fbx");
            if (clouds != null)
            {
                var pal = AssetDatabase.LoadAssetAtPath<Texture2D>(MMDir + "/Textures/T_MenuPalette.png");
                var cloudMat = MMMat("M_MenuCloud", "SplintIt/MenuPalette", m =>
                {
                    m.SetTexture("_BaseMap", pal);
                    m.SetColor("_BaseColor", H("#D5EBEC"));
                    m.SetFloat("_Wrap", 0.7f);
                    m.SetFloat("_RimStrength", 0.35f);
                });
                var cloudRoot = new GameObject("Clouds").transform;
                cloudRoot.SetParent(env, false);
                var spin = cloudRoot.gameObject.AddComponent<MenuAmbientMotion>();
                spin.bobAmplitude = 0f; spin.spinDegreesPerSecond = 0.35f;
                string[] names = { "MM_Cloud_A", "MM_Cloud_B", "MM_Cloud_C" };
                var r = new System.Random(5);
                // a sea of clouds below the islands, plus a few higher ones on the horizon
                for (int i = 0; i < 14; i++)
                {
                    bool low = i < 9;
                    float ang = (low ? i / 9f * 360f + 12f : (i - 9) / 5f * 360f + 40f) * Mathf.Deg2Rad;
                    float dist = low ? 13f + (float)r.NextDouble() * 9f : 22f + (float)r.NextDouble() * 8f;
                    var p = new Vector3(Mathf.Sin(ang) * dist, low ? -7f - (float)r.NextDouble() * 3f : 3f + (float)r.NextDouble() * 5f, Mathf.Cos(ang) * dist);
                    float s = low ? 1.8f + (float)r.NextDouble() * 1.2f : 2.4f + (float)r.NextDouble() * 2f;
                    var c = MMModel(clouds, cloudRoot, "Cloud" + i, p, Quaternion.Euler(0f, (float)r.NextDouble() * 360f, 0f), new Vector3(s, s * 0.8f, s));
                    foreach (Transform child in c.transform) child.gameObject.SetActive(child.name == names[i % 3]);
                    MMAssign(c, names[i % 3], cloudMat, false);
                }
                ClearStatic(cloudRoot);
            }
        }

        static GameObject MMModel(GameObject model, Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
            return go;
        }

        static void MMAssign(GameObject root, string child, Material mat, bool shadows)
        {
            var t = root.name == child ? root.transform : root.transform.Find(child);
            if (t == null)
                foreach (var r0 in root.GetComponentsInChildren<MeshRenderer>(true)) if (r0.name == child) { t = r0.transform; break; }
            if (t == null) return;
            var r = t.GetComponent<MeshRenderer>();
            if (r == null) return;
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = shadows;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        static void MMIslet(Transform env, GameObject model, string which, Vector3 pos, float yaw, float scale, float phase, Material palette)
        {
            var pivot = new GameObject("Islet_" + which.Substring(which.Length - 1)).transform;
            pivot.SetParent(env, false);
            pivot.localPosition = pos;
            var m = pivot.gameObject.AddComponent<MenuAmbientMotion>();
            m.bobAmplitude = 0.08f; m.bobPeriod = 8f + phase; m.swayDegrees = 4f; m.swayPeriod = 30f; m.phase = phase;
            var go = MMModel(model, pivot, which, Vector3.zero, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale);
            foreach (Transform child in go.transform) child.gameObject.SetActive(child.name == which);
            MMAssign(go, which, palette, false);
            ClearStatic(pivot);
        }

        static GameObject MMQuad(Transform parent, string name, Vector3 pos, Quaternion rot, Vector2 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            return go;
        }

        /// <summary>Soft spray where the waterfall dissolves (found from the water mesh: its lowest vertices).</summary>
        static void MMMist(Transform waterTf, Texture2D dot)
        {
            var mf = waterTf.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;
            var verts = mf.sharedMesh.vertices;
            if (verts.Length == 0) return;
            Vector3 low = verts[0];
            foreach (var v in verts) if (v.y < low.y) low = v;
            Vector3 lip = low;
            float bestLip = float.MaxValue;
            foreach (var v in verts)
            {
                // the lip: highest vertex that is close (horizontally) to the fall's line, below the island top
                if (v.y > -0.02f || v.y < -0.15f) continue;
                float dh = new Vector2(v.x - low.x, v.z - low.z).sqrMagnitude;
                if (dh < bestLip) { bestLip = dh; lip = v; }
            }
            var go = new GameObject("WaterfallMist");
            go.transform.SetParent(waterTf, false);
            go.transform.localPosition = Vector3.Lerp(lip, low, 0.78f);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.03f, 0.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startColor = new Color(0.85f, 0.97f, 1f, 0.35f);
            main.maxParticles = 30;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.prewarm = true;
            var em = ps.emission; em.rateOverTime = 7f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.2f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sol = ps.sizeOverLifetime; sol.enabled = true; sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.4f));
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = MMGlowMat("M_MenuMist", dot, "#DFF8FA", 0.55f, 0f);
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            pr.receiveShadows = false;
        }

        /// <summary>Slow cyan sparkles drifting around the island (one draw call).</summary>
        static void MMMotes(Transform pivot, Texture2D dot)
        {
            var go = new GameObject("Motes");
            go.transform.SetParent(pivot, false);
            go.transform.localPosition = new Vector3(0f, 0.6f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 10f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.01f, 0.05f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.06f);
            main.startColor = new ParticleSystem.MinMaxGradient(H(MMCyanBrightHex), H("#FFF1C9"));
            main.maxParticles = 60;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.prewarm = true;
            var em = ps.emission; em.rateOverTime = 6f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(5f, 2.2f, 3.5f);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f); vel.y = new ParticleSystem.MinMaxCurve(0.02f, 0.06f); vel.z = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = MMGlowMat("M_MenuMotes", dot, "#FFFFFF", 1.4f, 0f);
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            pr.receiveShadows = false;
        }

        /// <summary>The menu is a stand-and-point space: keep snap/smooth turning, switch off walking and teleporting
        /// (the platform floats in the sky), and add the per-device render tuning the scenarios use.</summary>
        static void MMRigForMenu(XROrigin rig)
        {
            if (rig == null) return;
            foreach (var m in rig.GetComponentsInChildren<ContinuousMoveProvider>(true)) { m.enabled = false; EditorUtility.SetDirty(m); }
            foreach (var t in rig.GetComponentsInChildren<TeleportationProvider>(true)) { t.enabled = false; EditorUtility.SetDirty(t); }
            var cam = rig.Camera != null ? rig.Camera : Camera.main;
            if (cam != null)
            {
                if (cam.GetComponent<QuestRenderTuning>() == null) cam.gameObject.AddComponent<QuestRenderTuning>();
                cam.clearFlags = CameraClearFlags.Skybox;
            }
        }

        // ------------------------------------------------------------------ logo

        static void MMLogo(Transform ui)
        {
            var wordmark = AssetDatabase.LoadAssetAtPath<Sprite>(MMBranding + "/SplintIt_Wordmark_Transparent.png");
            var pos = new Vector3(0f, 3.85f, 6.3f);
            var pivot = new GameObject("Logo").transform;
            pivot.SetParent(ui, false);
            pivot.localPosition = pos;
            pivot.localRotation = Quaternion.LookRotation(pos - MMEye, Vector3.up);
            var motion = pivot.gameObject.AddComponent<MenuAmbientMotion>();
            motion.bobAmplitude = 0.035f; motion.bobPeriod = 6.5f; motion.phase = 1.3f;

            var halo = MMTexture("MM_Halo", 256, 128, MMRadial(256, 128, 1.8f, 0f), false, true);
            MMQuad(pivot, "Halo", new Vector3(0f, -0.08f, 0.12f), Quaternion.identity, new Vector2(5.6f, 2.3f),
                MMGlowMat("M_MenuLogoHalo", halo, MMCyanHex, 0.35f, 0.15f));

            var canvas = NewCanvas("LogoBoard", pivot, pivot.position, pivot.rotation, new Vector2(2000, 760), 0.0017f, false);
            canvas.sortingOrder = 1;
            var root = canvas.transform;
            if (wordmark != null)
            {
                var im = UiImg(root, "Wordmark", wordmark, Color.white, 0, 0, 2000, 600, 0f);
                im.preserveAspect = true;
            }
            var tag = UiLabel(root, "Tagline", "VR first-aid training  ·  improvised arm splinting", 66, TextAlignmentOptions.Center, 100, 604, 1800, 120, FontStyles.Normal, MMCreamHex);
            tag.enableAutoSizing = false;
            tag.characterSpacing = 4f;
        }

        // ------------------------------------------------------------------ menu boards

        static Vector3 MMOrbit(float azimuthDeg, float distance, float height)
        {
            float a = azimuthDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(a) * distance, height, Mathf.Cos(a) * distance);
        }

        static Quaternion MMFace(Vector3 pos)
        {
            return Quaternion.LookRotation(pos - MMEye, Vector3.up);
        }

        static Canvas MMCanvas(string name, Transform parent, float az, float dist, float height, Vector2 px, float scale = 0.0007f)
        {
            var pos = MMOrbit(az, dist, height);
            var c = NewCanvas(name, parent, pos, MMFace(pos), px, scale, true);
            c.gameObject.AddComponent<CanvasGroup>();
            c.gameObject.AddComponent<UiPanelFader>();
            return c;
        }

        static Image MMCard(Transform parent, float w, float h, string accentHex)
        {
            var body = UiCard(parent, "Card", 0, 0, w, h, 44, true);
            body.color = UiA(MMCardHex, 0.96f);
            var frame = body.transform.parent.Find("Frame");
            if (frame != null) frame.GetComponent<Image>().color = UiA(accentHex, 0.45f);
            return body;
        }

        static Button MMButton(Transform parent, string name, string label, Sprite icon, string hex, string textHex, float x, float y, float w, float h, float size, out TMP_Text labelText)
        {
            var b = UiButton(parent, name, label, icon != null ? "play" : null, hex, x, y, w, h, size, null, out labelText);
            if (icon != null)
            {
                var ic = b.transform.Find("Face/Icon");
                if (ic != null)
                {
                    var im = ic.GetComponent<Image>();
                    im.sprite = icon;
                    im.color = H(textHex);
                }
            }
            labelText.color = H(textHex);
            b.gameObject.AddComponent<MenuButtonHaptics>();
            return b;
        }

        static Button MMIconButton(Transform parent, string name, Sprite icon, string hex, float x, float y, float w, float h)
        {
            TMP_Text l;
            var b = UiButton(parent, name, "", null, hex, x, y, w, h, 20, null, out l);
            var face = b.transform.Find("Face");
            float s = Mathf.Min(w, h) * 0.46f;
            var im = UiImg(face, "Icon", icon, H(MMCreamHex), (w - s) * 0.5f, (h - 6f - s) * 0.5f, s, s, 0f);
            im.rectTransform.anchorMin = im.rectTransform.anchorMax = new Vector2(0f, 1f);
            b.gameObject.AddComponent<MenuButtonHaptics>();
            return b;
        }

        static MainMenuController MMBuildMenu(Transform ui)
        {
            var go = new GameObject("MainMenu");
            go.transform.SetParent(ui, false);
            var menu = go.AddComponent<MainMenuController>();
            menu.comfort = go.AddComponent<ComfortSettings>();

            // audio
            var musicGo = new GameObject("MenuMusic");
            musicGo.transform.SetParent(go.transform, false);
            menu.musicSource = musicGo.AddComponent<AudioSource>();
            menu.musicSource.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(MMDir + "/Audio/MM_Music_CalmTrack.ogg");
            menu.musicSource.loop = true;
            menu.musicSource.playOnAwake = false;
            menu.musicSource.spatialBlend = 0f;
            menu.musicSource.volume = 0f;
            menu.musicSource.priority = 0;
            var uiGo = new GameObject("MenuSfx");
            uiGo.transform.SetParent(go.transform, false);
            menu.uiSource = uiGo.AddComponent<AudioSource>();
            menu.uiSource.playOnAwake = false;
            menu.uiSource.spatialBlend = 0f;
            menu.uiSource.priority = 8;
            menu.hoverClip = AssetDatabase.LoadAssetAtPath<AudioClip>(MMDir + "/Audio/MM_Hover.wav");
            menu.clickClip = AssetDatabase.LoadAssetAtPath<AudioClip>(MMDir + "/Audio/MM_Click.wav");
            menu.confirmClip = AssetDatabase.LoadAssetAtPath<AudioClip>(MMDir + "/Audio/MM_Confirm.wav");
            menu.backClip = AssetDatabase.LoadAssetAtPath<AudioClip>(MMDir + "/Audio/MM_Back.wav");
            menu.whooshClip = AssetDatabase.LoadAssetAtPath<AudioClip>(MMDir + "/Audio/MM_Whoosh.wav");

            // volume bar: drawn at its native size, so the Filled fill keeps round ends
            MMTexture("MM_Bar", 384, 36, MMBarPixels(384, 36), true, false, 17f);
            mmBarSprite = AssetDatabase.LoadAssetAtPath<Sprite>(MMDir + "/Textures/MM_Bar.png");

            menu.homePage = MMHome(go.transform, menu);
            menu.playPage = MMPlay(go.transform, menu);
            menu.settingsPage = MMSettings(go.transform, menu);
            menu.creditsPage = MMCredits(go.transform, menu);
            menu.playPage.SetActive(false);
            menu.settingsPage.SetActive(false);
            menu.creditsPage.SetActive(false);
            foreach (var h in go.GetComponentsInChildren<MenuButtonHaptics>(true)) h.menu = menu;
            EditorUtility.SetDirty(menu);
            return menu;
        }

        static Color32[] MMBarPixels(int W, int Hh)
        {
            float rad = Hh * 0.5f;
            var px = new Color32[W * Hh];
            for (int y = 0; y < Hh; y++)
                for (int x = 0; x < W; x++)
                {
                    var p = new Vector2(x + 0.5f - W * 0.5f, y + 0.5f - Hh * 0.5f);
                    float qx = Mathf.Abs(p.x) - (W * 0.5f - rad), qy = Mathf.Abs(p.y) - (Hh * 0.5f - rad);
                    float d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - rad;
                    px[y * W + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d) * 255f));
                }
            return px;
        }

        // --- Home
        static GameObject MMHome(Transform parent, MainMenuController menu)
        {
            var page = new GameObject("HomePage");
            page.transform.SetParent(parent, false);
            var c = MMCanvas("HomeBoard", page.transform, 0f, 0.64f, 1.17f, new Vector2(880, 720));
            var r = c.transform;
            MMCard(r, 880, 720, MMCyanHex);
            var appIcon = AssetDatabase.LoadAssetAtPath<Sprite>(MMBranding + "/SplintIt_Icon_128.png");
            if (appIcon != null) UiImg(r, "AppIcon", appIcon, Color.white, 36, 30, 96, 96, 0f);
            UiLabel(r, "Title", "Welcome, rescuer", 50, TextAlignmentOptions.BottomLeft, 150, 22, 700, 66, FontStyles.Bold, MMCreamHex);
            UiLabel(r, "Subtitle", "Learn to splint an injured forearm with what you have at hand.", 25, TextAlignmentOptions.TopLeft, 150, 90, 700, 40, FontStyles.Normal, MMMutedHex);
            UiImg(r, "Divider", uiRoundSprite, UiA(MMCyanHex, 0.3f), 36, 148, 808, 3, 1.5f);

            TMP_Text l;
            menu.playButton = MMButton(r, "PlayButton", "PLAY\n<size=46%><alpha=#CC>Choose a scenario  ·  Guided or Evaluation</size>", UiIconSprite("play"), MMCyanHex, MMInkHex, 36, 172, 808, 196, 66, out l);
            l.lineSpacing = -14f;
            menu.tutorialButton = MMButton(r, "TutorialButton", "TUTORIAL\n<size=58%><alpha=#BB>Learn the controls</size>", MMIcon("book"), MMSecondaryHex, MMCreamHex, 36, 388, 396, 132, 38, out l);
            menu.settingsButton = MMButton(r, "SettingsButton", "SETTINGS\n<size=58%><alpha=#BB>Comfort & audio</size>", MMIcon("gear"), MMSecondaryHex, MMCreamHex, 448, 388, 396, 132, 38, out l);
            menu.creditsButton = MMButton(r, "CreditsButton", "CREDITS", MMIcon("heart"), MMSecondaryHex, MMCreamHex, 36, 536, 396, 104, 36, out l);
            menu.quitButton = MMButton(r, "QuitButton", "QUIT", MMIcon("power"), MMQuitHex, MMCreamHex, 448, 536, 396, 104, 36, out menu.quitLabel);

            // first-run hint chip on the tutorial button
            var hint = UiBox(r, "TutorialHint", 232, 372, 196, 38).gameObject;
            UiImg(hint.transform, "Chip", uiRoundSprite, H(MMCyanBrightHex), 0, 0, 196, 38, 19);
            UiLabel(hint.transform, "Text", "NEW? START HERE", 19, TextAlignmentOptions.Center, 0, 0, 196, 38, FontStyles.Bold, MMInkHex);
            menu.tutorialHint = hint;

            UiLabel(r, "Footer", UiStyle.Icon("info") + "  Educational demo. Not professional medical training.", 21, TextAlignmentOptions.Center, 36, 656, 808, 44, FontStyles.Italic, MMDimHex);
            return page;
        }

        // --- Play (three curved scenario cards)
        static readonly string[] MMCardAccent = { "#5DBB63", "#F2B544", "#F0794A" };

        static GameObject MMPlay(Transform parent, MainMenuController menu)
        {
            var page = new GameObject("PlayPage");
            page.transform.SetParent(parent, false);

            var head = MMCanvas("PlayHeader", page.transform, 0f, 0.86f, 1.52f, new Vector2(1040, 112));
            var hr = head.transform;
            UiImg(hr, "Pill", uiRoundSprite, UiA(MMCardHex, 0.92f), 0, 0, 1040, 112, 56);
            UiImg(hr, "Ring", uiRingSprite, UiA(MMCyanHex, 0.45f), 0, 0, 1040, 112, 56);
            TMP_Text bl;
            menu.playBackButton = MMButton(hr, "BackButton", "BACK", MMIcon("back"), MMSecondaryHex, MMCreamHex, 14, 12, 196, 88, 30, out bl);
            UiLabel(hr, "Title", "CHOOSE A SCENARIO", 44, TextAlignmentOptions.Center, 220, 4, 600, 104, FontStyles.Bold, MMCreamHex);
            UiLabel(hr, "Hint", "<color=" + UiStyle.GuidedText + ">Guided</color> = hints, no timer\n<color=" + UiStyle.EvaluationText + ">Evaluation</color> = timed, scored", 19, TextAlignmentOptions.MidlineRight, 800, 8, 226, 96, FontStyles.Normal, MMMutedHex);

            var cards = new List<MainMenuController.ScenarioCard>();
            float[] az = { -35f, 0f, 35f };
            for (int i = 0; i < MenuSelection.Scenarios.Length && i < 3; i++)
            {
                var s = MenuSelection.Scenarios[i];
                string accent = MMCardAccent[i];
                var c = MMCanvas("Card_" + s.id, page.transform, az[i], 0.76f, 1.16f, new Vector2(560, 800));
                var r = c.transform;
                MMCard(r, 560, 800, accent);

                // rounded thumbnail
                var mask = UiImg(r, "ThumbMask", uiRoundSprite, Color.white, 20, 20, 520, 293, 30);
                mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
                var thumb = AssetDatabase.LoadAssetAtPath<Sprite>(MMDir + "/Thumbnails/Thumb_" + s.id + ".png");
                var ti = new GameObject("Thumbnail", typeof(RectTransform), typeof(Image));
                ti.transform.SetParent(mask.transform, false);
                Stretch(ti.GetComponent<RectTransform>());
                var tim = ti.GetComponent<Image>();
                tim.sprite = thumb;
                tim.color = thumb != null ? Color.white : UiDarken(accent, 0.4f);
                tim.raycastTarget = false;
                var shade = new GameObject("Shade", typeof(RectTransform), typeof(Image));
                shade.transform.SetParent(mask.transform, false);
                var srt = shade.GetComponent<RectTransform>();
                srt.anchorMin = new Vector2(0f, 0f); srt.anchorMax = new Vector2(1f, 0.35f); srt.offsetMin = srt.offsetMax = Vector2.zero;
                var sim = shade.GetComponent<Image>();
                sim.color = new Color(0f, 0f, 0f, 0.28f); sim.raycastTarget = false;
                UiImg(r, "NumberChip", uiRoundSprite, H(accent), 36, 236, 72, 56, 22);
                UiLabel(r, "Number", (i + 1).ToString("00"), 30, TextAlignmentOptions.Center, 36, 236, 72, 56, FontStyles.Bold, MMInkHex);

                UiLabel(r, "Title", s.title, 44, TextAlignmentOptions.MidlineLeft, 26, 322, 508, 60, FontStyles.Bold, MMCreamHex);
                UiLabel(r, "Subtitle", s.subtitle.ToUpperInvariant(), 21, TextAlignmentOptions.MidlineLeft, 26, 380, 508, 34, FontStyles.Bold, accent);
                var blurb = UiLabel(r, "Blurb", s.blurb, 25, TextAlignmentOptions.TopLeft, 26, 418, 508, 96, FontStyles.Normal, "#CFE3E2");
                blurb.lineSpacing = 4f;
                UiImg(r, "RecordBg", uiRoundSprite, UiA("#000000", 0.25f), 20, 522, 520, 64, 32);
                var rec = UiLabel(r, "Record", UiStyle.Stars(0, 3) + "   <color=" + UiStyle.MutedText + ">Not evaluated yet</color>", 26, TextAlignmentOptions.MidlineLeft, 34, 522, 492, 64, FontStyles.Normal, MMCreamHex);

                TMP_Text gl, el;
                var guided = MMButton(r, "GuidedButton", "GUIDED  <size=62%><alpha=#CC>hints · no timer</size>", UiIconSprite("list"), MMGuidedHex, "#FFFFFF", 20, 600, 520, 88, 34, out gl);
                var eval = MMButton(r, "EvaluationButton", "EVALUATION  <size=62%><alpha=#CC>timed · scored</size>", UiIconSprite("clock"), MMEvalHex, "#FFFFFF", 20, 698, 520, 88, 34, out el);
                cards.Add(new MainMenuController.ScenarioCard { id = s.id, root = c.gameObject, guidedButton = guided, evaluationButton = eval, recordText = rec });
            }
            menu.cards = cards.ToArray();
            return page;
        }

        // --- Settings (two angled boards: comfort | audio)
        static GameObject MMSettings(Transform parent, MainMenuController menu)
        {
            var page = new GameObject("SettingsPage");
            page.transform.SetParent(parent, false);

            var lc = MMCanvas("ComfortBoard", page.transform, -18.5f, 0.72f, 1.17f, new Vector2(640, 800));
            var l = lc.transform;
            MMCard(l, 640, 800, MMCyanHex);
            TMP_Text t;
            menu.settingsBackButton = MMButton(l, "BackButton", "BACK", MMIcon("back"), MMSecondaryHex, MMCreamHex, 24, 24, 180, 84, 30, out t);
            UiLabel(l, "Title", "COMFORT", 46, TextAlignmentOptions.MidlineLeft, 226, 24, 390, 84, FontStyles.Bold, MMCreamHex);

            float y = 128f;
            MMRowLabel(l, "Posture", MMIcon("person"), y);
            menu.seatedButton = MMButton(l, "SeatedButton", "STANDING", null, MMSecondaryHex, MMCreamHex, 250, y, 366, 84, 30, out menu.seatedLabel);
            y += 98f;
            MMRowLabel(l, "Height", MMIcon("height"), y);
            menu.heightDownButton = MMIconButton(l, "HeightDown", UiIconSprite("down"), MMSecondaryHex, 250, y, 96, 84);
            UiImg(l, "HeightValueBg", uiRoundSprite, UiA("#000000", 0.25f), 354, y + 6, 158, 72, 30);
            menu.heightLabel = UiLabel(l, "HeightValue", "+0 cm", 32, TextAlignmentOptions.Center, 354, y + 6, 158, 72, FontStyles.Bold, MMCreamHex);
            menu.heightUpButton = MMIconButton(l, "HeightUp", UiIconSprite("up"), MMSecondaryHex, 520, y, 96, 84);
            y += 98f;
            menu.calibrateButton = MMButton(l, "CalibrateButton", "CALIBRATE", MMIcon("height"), "#1E6F6C", MMCreamHex, 24, y, 290, 84, 28, out t);
            menu.recenterButton = MMButton(l, "RecenterButton", "RECENTER", MMIcon("target"), "#1E6F6C", MMCreamHex, 326, y, 290, 84, 28, out t);
            y += 98f;
            MMRowLabel(l, "Turning", MMIcon("turn"), y);
            menu.turnButton = MMButton(l, "TurnButton", "SNAP", null, MMSecondaryHex, MMCreamHex, 250, y, 366, 84, 30, out menu.turnLabel);
            y += 98f;
            MMRowLabel(l, "Vignette", MMIcon("eye"), y);
            menu.vignetteButton = MMButton(l, "VignetteButton", "ON", null, MMSecondaryHex, MMCreamHex, 250, y, 366, 84, 30, out menu.vignetteLabel);
            y += 98f;
            MMRowLabel(l, "Subtitles", MMIcon("cc"), y);
            menu.subtitlesButton = MMButton(l, "SubtitlesButton", "ON", null, MMSecondaryHex, MMCreamHex, 250, y, 366, 84, 30, out menu.subtitlesLabel);
            menu.settingsNotice = UiLabel(l, "Notice", "", 22, TextAlignmentOptions.Center, 24, 720, 592, 56, FontStyles.Italic, MMCyanBrightHex);

            var rc = MMCanvas("AudioBoard", page.transform, 18.5f, 0.72f, 1.17f, new Vector2(640, 800));
            var r = rc.transform;
            MMCard(r, 640, 800, MMCyanHex);
            UiImg(r, "AudioIcon", MMIcon("speaker"), H(MMCyanHex), 30, 34, 64, 64, 0f);
            UiLabel(r, "Title", "AUDIO", 46, TextAlignmentOptions.MidlineLeft, 108, 24, 480, 84, FontStyles.Bold, MMCreamHex);
            menu.master = MMVolumeRow(r, "Master", "MASTER", MMIcon("speaker"), 138);
            menu.music = MMVolumeRow(r, "Music", "MUSIC", MMIcon("note"), 280);
            menu.voice = MMVolumeRow(r, "Voice", "VOICES", MMIcon("bubble"), 422);
            menu.sfx = MMVolumeRow(r, "Sfx", "EFFECTS", MMIcon("spark"), 564);
            UiLabel(r, "Footer", "Settings are saved on this headset and apply in every scenario.", 21, TextAlignmentOptions.Center, 24, 714, 592, 64, FontStyles.Italic, MMDimHex);
            return page;
        }

        static void MMRowLabel(Transform parent, string text, Sprite icon, float y)
        {
            UiImg(parent, text + "Icon", icon, H(MMCyanHex), 28, y + 22, 40, 40, 0f);
            UiLabel(parent, text + "Label", text.ToUpperInvariant(), 25, TextAlignmentOptions.MidlineLeft, 74, y, 180, 84, FontStyles.Bold, MMMutedHex);
        }

        static MainMenuController.VolumeRow MMVolumeRow(Transform parent, string key, string label, Sprite icon, float y)
        {
            var row = new MainMenuController.VolumeRow();
            UiImg(parent, key + "Icon", icon, H(MMCyanHex), 30, y + 4, 36, 36, 0f);
            UiLabel(parent, key + "Label", label, 25, TextAlignmentOptions.MidlineLeft, 76, y - 4, 300, 52, FontStyles.Bold, MMMutedHex);
            row.value = UiLabel(parent, key + "Value", "80%", 28, TextAlignmentOptions.MidlineRight, 420, y - 4, 196, 52, FontStyles.Bold, MMCreamHex);
            row.minus = MMIconButton(parent, key + "Minus", MMIcon("minus"), MMSecondaryHex, 24, y + 50, 88, 76);
            row.plus = MMIconButton(parent, key + "Plus", UiIconSprite("plus"), MMSecondaryHex, 528, y + 50, 88, 76);
            var bg = UiImg(parent, key + "BarBg", mmBarSprite, UiA("#000000", 0.35f), 128, y + 70, 384, 36, 0f);
            bg.type = Image.Type.Sliced; bg.preserveAspect = false;
            var fill = UiImg(parent, key + "BarFill", mmBarSprite, H(MMCyanHex), 128, y + 70, 384, 36, 0f);
            fill.type = Image.Type.Filled; fill.fillMethod = Image.FillMethod.Horizontal; fill.fillOrigin = 0; fill.fillAmount = 0.8f; fill.preserveAspect = false;
            row.fill = fill;
            return row;
        }

        // --- Credits
        static GameObject MMCredits(Transform parent, MainMenuController menu)
        {
            var page = new GameObject("CreditsPage");
            page.transform.SetParent(parent, false);

            var lc = MMCanvas("CreditsBoard", page.transform, -18.5f, 0.72f, 1.17f, new Vector2(640, 800));
            var l = lc.transform;
            MMCard(l, 640, 800, MMCyanHex);
            TMP_Text t;
            menu.creditsBackButton = MMButton(l, "BackButton", "BACK", MMIcon("back"), MMSecondaryHex, MMCreamHex, 24, 24, 180, 84, 30, out t);
            UiLabel(l, "Title", "CREDITS", 46, TextAlignmentOptions.MidlineLeft, 226, 24, 390, 84, FontStyles.Bold, MMCreamHex);
            var badge = AssetDatabase.LoadAssetAtPath<Sprite>(MMBranding + "/SplintIt_Badge_Transparent.png");
            if (badge != null) UiImg(l, "Badge", badge, Color.white, 180, 116, 280, 233, 0f).preserveAspect = true;
            UiLabel(l, "TeamCaption", "THE TEAM", 24, TextAlignmentOptions.Center, 24, 356, 592, 40, FontStyles.Bold, MMCyanHex);
            var team = UiLabel(l, "Team",
                "Robert71777\nRares75  <size=70%><color=" + MMMutedHex + ">(Cabalau Rares)</color></size>\nRazvanAndrei200526\ndragosreal1214",
                33, TextAlignmentOptions.Top, 24, 398, 592, 190, FontStyles.Bold, MMCreamHex);
            team.lineSpacing = 8f;
            UiLabel(l, "Built", "Made with Unity 6  ·  URP  ·  XR Interaction Toolkit\nUI font: Fredoka (SIL OFL 1.1)", 21, TextAlignmentOptions.Center, 24, 604, 592, 70, FontStyles.Normal, MMMutedHex);
            UiLabel(l, "Disclaimer", "An educational VR prototype. It does not replace certified first-aid training.", 20, TextAlignmentOptions.Center, 24, 690, 592, 80, FontStyles.Italic, MMDimHex);

            var rc = MMCanvas("AssetCreditsBoard", page.transform, 18.5f, 0.72f, 1.17f, new Vector2(640, 800));
            var r = rc.transform;
            MMCard(r, 640, 800, MMCyanHex);
            UiLabel(r, "Title", "ASSETS & LICENCES", 38, TextAlignmentOptions.MidlineLeft, 32, 24, 576, 84, FontStyles.Bold, MMCreamHex);
            UiImg(r, "Divider", uiRoundSprite, UiA(MMCyanHex, 0.3f), 32, 110, 576, 3, 1.5f);
            var view = UiBox(r, "Viewport", 24, 124, 592, 650);
            view.gameObject.AddComponent<RectMask2D>();
            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(view, false);
            var crt = content.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 1f); crt.anchorMax = new Vector2(1f, 1f); crt.pivot = new Vector2(0.5f, 1f);
            crt.anchoredPosition = Vector2.zero;
            var text = UiTextSetup(content, MMCreditsText(), 21, TextAlignmentOptions.TopLeft, FontStyles.Normal, "#D5E7E6");
            text.enableAutoSizing = false;
            text.lineSpacing = 2f;
            text.textWrappingMode = TextWrappingModes.Normal;
            crt.sizeDelta = new Vector2(-8f, 2000f);
            text.ForceMeshUpdate();
            crt.sizeDelta = new Vector2(-8f, Mathf.Ceil(text.preferredHeight) + 40f);
            var scroll = rc.gameObject.AddComponent<MenuAutoScroll>();
            scroll.content = crt;
            scroll.viewport = view;
            scroll.pixelsPerSecond = 26f;
            return page;
        }

        /// <summary>Asset credits read from Art/Env/CREDITS.md (every "| asset | author / source | licence | used for |"
        /// table row, grouped by its section heading) plus the main-menu assets.</summary>
        static string MMCreditsText()
        {
            var sb = new StringBuilder();
            string path = Root + "/Art/Env/CREDITS.md";
            string section = null;
            if (File.Exists(path))
            {
                foreach (var raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("## "))
                    {
                        section = line.Substring(3).Trim();
                        int paren = section.IndexOf('(');
                        if (paren > 0) section = section.Substring(0, paren).Trim();
                        sb.Append(sb.Length > 0 ? "\n" : "").Append("<b><color=").Append(MMCyanHex).Append(">").Append(section.ToUpperInvariant()).Append("</color></b>\n");
                        continue;
                    }
                    if (!line.StartsWith("|") || line.StartsWith("|---") || line.StartsWith("| Asset")) continue;
                    var cells = line.Trim('|').Split('|');
                    if (cells.Length < 3) continue;
                    string asset = cells[0].Trim(), author = cells[1].Trim(), licence = cells[2].Trim();
                    int url = author.IndexOf("http", System.StringComparison.Ordinal);
                    if (url > 0) { int comma = author.LastIndexOf(',', url); author = author.Substring(0, comma > 0 ? comma : url).Trim(); }
                    sb.Append("<b><color=").Append(MMCreamHex).Append(">").Append(asset).Append("</color></b>  ")
                      .Append(author).Append("  <color=").Append(MMDimHex).Append(">").Append(licence).Append("</color>\n");
                }
            }
            if (sb.ToString().IndexOf("MAIN MENU", System.StringComparison.Ordinal) < 0)
            {
                sb.Append("\n<b><color=").Append(MMCyanHex).Append(">MAIN MENU</color></b>\n");
                sb.Append("<b><color=").Append(MMCreamHex).Append(">Calm Track</color></b>  pmiller (OpenGameArt)  <color=").Append(MMDimHex).Append(">CC0 1.0</color>\n");
                sb.Append("<b><color=").Append(MMCreamHex).Append(">Fredoka</color></b>  The Fredoka Project Authors  <color=").Append(MMDimHex).Append(">SIL OFL 1.1</color>\n");
            }
            sb.Append("\n<color=").Append(MMDimHex).Append("><i>Original for this project: the floating island, menu sounds, icons, NPC, items and scene builders. Full list: Assets/SplintItDemo/Art/Env/CREDITS.md</i></color>");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ scenario thumbnails

        /// <summary>Renders each scenario scene from just behind the player (NPC, supply table and surroundings in view)
        /// into Art/MainMenu/Thumbnails/Thumb_&lt;id&gt;.png (1024 x 576, imported as sprites). Opens the scenario scenes
        /// read-only (nothing is saved); the UI boards are hidden for the shot.</summary>
        static void MMCaptureThumbnails(bool force)
        {
            Folder(MMDir + "/Thumbnails");
            bool any = false;
            foreach (var s in MenuSelection.Scenarios)
            {
                string png = MMDir + "/Thumbnails/Thumb_" + s.id + ".png";
                string scenePath = Root + "/Scenes/" + s.scene + ".unity";
                if (!File.Exists(scenePath)) continue;
                if (!force && File.Exists(png)) continue;
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                foreach (var c in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)) c.enabled = false;
                Animator npc = null;
                foreach (var a in Object.FindObjectsByType<Animator>(FindObjectsSortMode.None))
                    if (a.avatar != null && a.avatar.isHuman && a.GetComponentInParent<XROrigin>() == null) { npc = a; break; }
                AnimationClip pose = null;
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(Root + "/Art/NPC/Animations/Standing.fbx"))
                {
                    var clip = o as AnimationClip;
                    if (clip != null && !clip.name.StartsWith("__preview__")) { pose = clip; break; }
                }
                bool sampling = npc != null && pose != null;
                if (sampling)
                {
                    AnimationMode.StartAnimationMode();
                    AnimationMode.BeginSampling();
                    AnimationMode.SampleAnimationClip(npc.gameObject, pose, 0.5f);
                    AnimationMode.EndSampling();
                }
                Vector3 target = npc != null ? npc.transform.position + Vector3.up * 0.95f : new Vector3(0.26f, 0.95f, 0.85f);
                MMRenderShot(png, new Vector3(-0.55f, 1.72f, -0.85f), target + new Vector3(-0.25f, -0.05f, 0.2f), 52f);
                if (sampling) AnimationMode.StopAnimationMode();
                any = true;
            }
            if (any) AssetDatabase.Refresh();
            foreach (var s in MenuSelection.Scenarios)
            {
                string png = MMDir + "/Thumbnails/Thumb_" + s.id + ".png";
                var ti = AssetImporter.GetAtPath(png) as TextureImporter;
                if (ti == null) continue;
                bool changed = false;
                changed |= MMSet(ti.textureType, TextureImporterType.Sprite, v => ti.textureType = v);
                changed |= MMSet(ti.spriteImportMode, SpriteImportMode.Single, v => ti.spriteImportMode = v);
                changed |= MMSet(ti.mipmapEnabled, true, v => ti.mipmapEnabled = v);
                changed |= MMSet(ti.filterMode, FilterMode.Trilinear, v => ti.filterMode = v);
                changed |= MMSet(ti.maxTextureSize, 1024, v => ti.maxTextureSize = v);
                changed |= MMSet(ti.wrapMode, TextureWrapMode.Clamp, v => ti.wrapMode = v);
                changed |= MMSet(ti.textureCompression, TextureImporterCompression.CompressedHQ, v => ti.textureCompression = v);
                if (changed) ti.SaveAndReimport();
            }
        }

        static void MMRenderShot(string assetPath, Vector3 pos, Vector3 look, float fov)
        {
            var camGo = new GameObject("__ThumbCam");
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = fov; cam.nearClipPlane = 0.02f; cam.farClipPlane = 600f;
            cam.clearFlags = CameraClearFlags.Skybox;
            var urp = System.Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
            if (urp != null)
            {
                var d = camGo.AddComponent(urp);
                var p = urp.GetProperty("renderPostProcessing");
                if (p != null) p.SetValue(d, true);
            }
            var rt = new RenderTexture(1024, 576, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            cam.targetTexture = rt;
            camGo.transform.position = pos;
            camGo.transform.LookAt(look);
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            cam.targetTexture = null;
            rt.Release();
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
        }
    }

    /// <summary>Last line of defence for the build order: MainMenu must be scene 0 in every player build.</summary>
    public class MainMenuBuildOrder : IPreprocessBuildWithReport
    {
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
            HikingDemoSceneBuilder.EnsureMainMenuFirst();
        }
    }
}
