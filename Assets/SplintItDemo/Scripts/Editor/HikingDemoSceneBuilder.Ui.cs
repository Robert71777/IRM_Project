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
        static readonly Vector3 UiEye = new Vector3(0f, 1.55f, 0f);

        const string UiCardHex = "#111926";
        const string UiSurfaceHex = "#1C2738";
        const string UiTextHex = "#F3F6FA";
        const string UiBodyHex = "#DCE4EF";
        const string UiMutedHex = "#9AA9BF";
        const string UiNoticeHex = "#FFD27A";
        const string UiSlateHex = "#4A5A72";
        const string UiSlateDarkHex = "#3A475C";

        static Canvas NewCanvas(string name, Transform parent, Vector3 worldPos, Quaternion rot, Vector2 px, float scale, bool interactive)
        {
            EnsureUiKit();
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(worldPos, rot);
            go.transform.localScale = Vector3.one * scale;
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            c.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            go.GetComponent<RectTransform>().sizeDelta = px;
            if (interactive) go.AddComponent<TrackedDeviceGraphicRaycaster>();
            return c;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        }

        static Image Bg(Transform parent, string name, Color c)
        {
            EnsureUiKit();
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Stretch(go.GetComponent<RectTransform>());
            var im = go.GetComponent<Image>();
            im.sprite = uiRoundSprite;
            im.type = Image.Type.Sliced;
            im.pixelsPerUnitMultiplier = UiRoundRadius / 36f;
            im.color = c;
            im.raycastTarget = false;
            return im;
        }

        static GameObject Panel(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Stretch(go.GetComponent<RectTransform>());
            return go;
        }

        static TMP_Text Txt(Transform parent, string name, string text, float size, TextAlignmentOptions align, float x0, float y0, float x1, float y1, FontStyles style, string color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(x0, y0); rt.anchorMax = new Vector2(x1, y1);
            rt.offsetMin = new Vector2(14, 6); rt.offsetMax = new Vector2(-14, -6);
            return UiTextSetup(go, text, size, align, style, color);
        }

        static TMP_Text UiTextSetup(GameObject go, string text, float size, TextAlignmentOptions align, FontStyles style, string color)
        {
            EnsureUiKit();
            var t = go.AddComponent<TextMeshProUGUI>();
            t.spriteAsset = uiIconAsset;
            t.text = text; t.fontSize = size; t.alignment = align; t.fontStyle = style; t.color = H(color);
            t.enableAutoSizing = true; t.fontSizeMax = size; t.fontSizeMin = size * 0.5f;
            t.richText = true;
            t.raycastTarget = false;
            return t;
        }

        static Button Btn(Transform parent, string name, string label, float x0, float y0, float x1, float y1, string hex, float size, out TMP_Text labelText)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(x0, y0); rt.anchorMax = new Vector2(x1, y1);
            rt.offsetMin = new Vector2(5, 5); rt.offsetMax = new Vector2(-5, -5);
            return UiButtonBody(go, label, null, hex, size, 0f, null, out labelText);
        }

        /// <summary>The tracked left-hand anchor the wrist timer is parented to. Starter Assets rig: "Left Controller"
        /// (TrackedPoseDriver); hands rigs: "Left Hand". Skips helper children such as "Left Controller Stabilized
        /// Attach" / "Left Controller Teleport Stabilized Origin", interactors and visuals.</summary>
        static Transform FindLeftController(XROrigin rig)
        {
            if (rig == null) return null;
            Transform controller = null, hand = null, tracked = null, fallback = null;
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n == "left controller") { if (controller == null) controller = t; continue; }
                if (n == "left hand" || n == "lefthand" || n == "left hand controller") { if (hand == null) hand = t; continue; }
                if (!n.Contains("left")) continue;
                if (n.Contains("interactor") || n.Contains("visual") || n.Contains("stabilized") || n.Contains("attach") ||
                    n.Contains("teleport") || n.Contains("origin") || n.Contains("model")) continue;
                if (tracked == null && t.GetComponent<UnityEngine.InputSystem.XR.TrackedPoseDriver>() != null) tracked = t;
                if (fallback == null && (n.Contains("controller") || n.Contains("hand"))) fallback = t;
            }
            if (controller != null) return controller;
            if (hand != null) return hand;
            if (tracked != null) return tracked;
            return fallback;
        }

        static Vector3 UiOrbit(float azimuthDeg, float distance, float height)
        {
            float a = azimuthDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(a) * distance, height, Mathf.Cos(a) * distance);
        }

        static Quaternion UiFace(Vector3 pos)
        {
            return Quaternion.LookRotation(pos - UiEye, Vector3.up);
        }

        static RectTransform UiBox(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x + w * 0.5f, -(y + h * 0.5f));
            return rt;
        }

        static Image UiImg(Transform parent, string name, Sprite sprite, Color c, float x, float y, float w, float h, float radius)
        {
            var im = UiBox(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            im.sprite = sprite;
            im.color = c;
            im.raycastTarget = false;
            if (sprite == uiRoundSprite || sprite == uiRingSprite)
            {
                im.type = Image.Type.Sliced;
                im.pixelsPerUnitMultiplier = UiRoundRadius / Mathf.Max(1f, radius);
            }
            else if (sprite == uiShadowSprite)
            {
                im.type = Image.Type.Sliced;
                im.pixelsPerUnitMultiplier = 1f;
            }
            else im.preserveAspect = true;
            return im;
        }

        static Image UiIcon(Transform parent, string name, string icon, Color c, float x, float y, float size)
        {
            return UiImg(parent, name, UiIconSprite(icon), c, x, y, size, size, 0f);
        }

        static TMP_Text UiLabel(Transform parent, string name, string text, float size, TextAlignmentOptions align, float x, float y, float w, float h, FontStyles style, string hex)
        {
            var t = UiTextSetup(UiBox(parent, name, x, y, w, h).gameObject, text, size, align, style, hex);
            return t;
        }

        static Color UiA(string hex, float a)
        {
            var c = H(hex); c.a = a; return c;
        }

        static Color UiDarken(string hex, float k)
        {
            var c = H(hex); return new Color(c.r * k, c.g * k, c.b * k, 1f);
        }

        static Image UiCard(Transform parent, string name, float x, float y, float w, float h, float radius, bool blockRays)
        {
            var root = UiBox(parent, name, x, y, w, h);
            UiImg(root, "Shadow", uiShadowSprite, new Color(0f, 0f, 0f, 0.55f), -34f, -22f, w + 68f, h + 72f, 0f);
            UiImg(root, "Frame", uiRoundSprite, new Color(1f, 1f, 1f, 0.10f), -3f, -3f, w + 6f, h + 6f, radius + 3f);
            var body = UiImg(root, "Body", uiRoundSprite, UiA(UiCardHex, 0.96f), 0f, 0f, w, h, radius);
            body.raycastTarget = blockRays;
            return body;
        }

        static Button UiButton(Transform parent, string name, string label, string icon, string hex, float x, float y, float w, float h, float size, string disabledLabel, out TMP_Text labelText)
        {
            var go = UiBox(parent, name, x, y, w, h).gameObject;
            return UiButtonBody(go, label, icon, hex, size, h, disabledLabel, out labelText);
        }

        static Button UiButtonBody(GameObject go, string label, string icon, string hex, float size, float h, string disabledLabel, out TMP_Text labelText)
        {
            EnsureUiKit();
            go.AddComponent<CanvasGroup>();
            var lip = go.AddComponent<Image>();
            lip.sprite = uiRoundSprite; lip.type = Image.Type.Sliced; lip.pixelsPerUnitMultiplier = UiRoundRadius / 26f;
            lip.color = UiDarken(hex, 0.55f);
            lip.raycastTarget = false;

            var faceGo = new GameObject("Face", typeof(RectTransform), typeof(Image));
            faceGo.transform.SetParent(go.transform, false);
            var face = faceGo.GetComponent<RectTransform>();
            Stretch(face);
            face.offsetMin = new Vector2(0f, 6f);
            var img = faceGo.GetComponent<Image>();
            img.sprite = uiRoundSprite; img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = UiRoundRadius / 26f;
            img.color = H(hex);
            img.raycastTarget = true;

            var b = go.AddComponent<Button>();
            b.targetGraphic = img;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            var cb = b.colors;
            cb.normalColor = new Color(0.88f, 0.88f, 0.88f, 1f);
            cb.highlightedColor = Color.white;
            cb.pressedColor = new Color(0.70f, 0.70f, 0.70f, 1f);
            cb.selectedColor = new Color(0.88f, 0.88f, 0.88f, 1f);
            cb.disabledColor = new Color(0.50f, 0.52f, 0.56f, 1f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            b.colors = cb;

            var ringGo = new GameObject("HoverRing", typeof(RectTransform), typeof(Image));
            ringGo.transform.SetParent(face, false);
            var ringRt = ringGo.GetComponent<RectTransform>();
            Stretch(ringRt);
            ringRt.offsetMin = new Vector2(-5f, -5f); ringRt.offsetMax = new Vector2(5f, 5f);
            var ring = ringGo.GetComponent<Image>();
            ring.sprite = uiRingSprite; ring.type = Image.Type.Sliced; ring.pixelsPerUnitMultiplier = UiRoundRadius / 31f;
            ring.color = new Color(1f, 1f, 1f, 0f);
            ring.raycastTarget = false;

            float pad = 24f;
            float iconSize = 0f;
            if (!string.IsNullOrEmpty(icon))
            {
                float bh = h > 0f ? h - 6f : 90f;
                iconSize = Mathf.Clamp(bh * 0.42f, 36f, 64f);
                var ic = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                ic.transform.SetParent(face, false);
                var irt = ic.GetComponent<RectTransform>();
                irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f);
                irt.pivot = new Vector2(0f, 0.5f);
                irt.sizeDelta = new Vector2(iconSize, iconSize);
                irt.anchoredPosition = new Vector2(pad + 4f, 0f);
                var iim = ic.GetComponent<Image>();
                iim.sprite = UiIconSprite(icon); iim.preserveAspect = true; iim.raycastTarget = false;
                iim.color = Color.white;
            }

            var lg = new GameObject("Label", typeof(RectTransform));
            lg.transform.SetParent(face, false);
            var lrt = lg.GetComponent<RectTransform>();
            Stretch(lrt);
            float left = iconSize > 0f ? pad + iconSize + 18f : 14f;
            lrt.offsetMin = new Vector2(left, 4f); lrt.offsetMax = new Vector2(-14f, -4f);
            labelText = UiTextSetup(lg, label, size, iconSize > 0f ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center, FontStyles.Bold, "#FFFFFF");
            labelText.lineSpacing = -8f;
            if (label.IndexOf('\n') < 0) labelText.textWrappingMode = TextWrappingModes.NoWrap;

            var fb = go.AddComponent<UiButtonFeedback>();
            fb.hoverRing = ring;
            fb.face = face;
            fb.label = labelText;
            fb.disabledLabel = disabledLabel;
            return b;
        }

        static GameObject UiPanelRoot(Transform parent, string name)
        {
            var go = Panel(parent, name);
            go.AddComponent<CanvasGroup>();
            go.AddComponent<UiPanelFader>();
            return go;
        }

        static Image UiHeaderStrip(Transform parent, float x, float y, float w, float h, Color c)
        {
            return UiImg(parent, "Header", uiRoundSprite, c, x, y, w, h, 30f);
        }

        static UiRefs BuildUi(XROrigin rig)
        {
            EnsureUiKit();
            var ui = new UiRefs();
            var flow = new GameObject("GameSystems");
            var uiRoot = new GameObject("VR_UI").transform;

            Vector3 mainPos = UiOrbit(33f, 1.07f, 1.52f);
            var main = NewCanvas("MainBoard", uiRoot, mainPos, UiFace(mainPos), new Vector2(1040, 880), 0.0007f, true);

            var menu = UiPanelRoot(main.transform, "MenuPanel");
            UiCard(menu.transform, "Card", 0, 0, 1040, 880, 44, true);
            UiHeaderStrip(menu.transform, 18, 18, 1004, 128, H(UiSurfaceHex));
            UiImg(menu.transform, "LogoTile", uiRoundSprite, H("#1F9D63"), 40, 34, 96, 96, 24);
            UiIcon(menu.transform, "LogoIcon", "plus", Color.white, 58, 52, 60);
            UiLabel(menu.transform, "Title", "SplintIt VR", 56, TextAlignmentOptions.BottomLeft, 160, 26, 560, 64, FontStyles.Bold, UiTextHex);
            UiLabel(menu.transform, "Subtitle", "Hiking trail  ·  improvised arm splint", 28, TextAlignmentOptions.TopLeft, 160, 92, 560, 42, FontStyles.Normal, UiMutedHex);
            UiImg(menu.transform, "DemoChip", uiRoundSprite, UiA("#FFFFFF", 0.08f), 566, 40, 200, 42, 21);
            UiLabel(menu.transform, "DemoChipText", "FIRST-AID DEMO", 19, TextAlignmentOptions.Center, 566, 40, 200, 42, FontStyles.Bold, UiMutedHex);
            TMP_Text tutorialLabel;
            UiButton(menu.transform, "TutorialButton", "TUTORIAL", "play", "#1F9D63", 788, 32, 216, 100, 30, null, out tutorialLabel);
            var briefing = UiLabel(menu.transform, "Briefing", "", 33, TextAlignmentOptions.TopLeft, 50, 166, 940, 296, FontStyles.Normal, UiBodyHex);
            briefing.lineSpacing = 6f;
            UiImg(menu.transform, "NoticeBg", uiRoundSprite, UiA("#3A2F12", 0.85f), 40, 474, 960, 94, 34);
            var notice = UiLabel(menu.transform, "Notice", "", 27, TextAlignmentOptions.MidlineLeft, 66, 476, 912, 90, FontStyles.Normal, UiNoticeHex);
            notice.fontSizeMin = 20f;
            TMP_Text l1, l2;
            var guided = UiButton(menu.transform, "GuidedButton",
                "GUIDED\n<size=56%><alpha=#DD>Step by step with hints\nNo timer · not scored</size>",
                "list", "#2F6FD6", 40, 584, 470, 196, 48, null, out l1);
            var eval = UiButton(menu.transform, "EvaluationButton",
                "EVALUATION\n<size=56%><alpha=#DD>Timed · no hints\nScored with " + UiStyle.Icon("star") + " stars</size>",
                "clock", "#E0661A", 530, 584, 470, 196, 48, null, out l2);
            UiLabel(menu.transform, "Footer", UiStyle.Icon("info") + "  Educational demo. Not professional medical training.", 24, TextAlignmentOptions.Center, 40, 806, 960, 52, FontStyles.Italic, "#7F8EA6");

            var result = UiPanelRoot(main.transform, "ResultPanel");
            UiCard(result.transform, "Card", 0, 0, 1040, 880, 44, true);
            var rHeader = UiHeaderStrip(result.transform, 18, 18, 1004, 128, new Color(UiStyle.Success.r, UiStyle.Success.g, UiStyle.Success.b, 0.30f));
            var rTitle = UiLabel(result.transform, "Title", "", 52, TextAlignmentOptions.MidlineLeft, 48, 18, 950, 128, FontStyles.Bold, UiTextHex);
            var rBody = UiLabel(result.transform, "Body", "", 32, TextAlignmentOptions.TopLeft, 50, 164, 940, 520, FontStyles.Normal, UiBodyHex);
            rBody.fontSizeMin = 17f;
            rBody.lineSpacing = 4f;
            var rAccent = result.AddComponent<UiAccent>();
            rAccent.tinted = new Graphic[] { rHeader };
            TMP_Text rl1, rl2, rl3;
            var retry = UiButton(result.transform, "RetryButton", "RETRY", "retry", "#2F6FD6", 40, 702, 300, 138, 38, null, out rl1);
            var other = UiButton(result.transform, "OtherModeButton", "TRY EVALUATION", "next", UiSlateHex, 360, 702, 320, 138, 32, null, out rl2);
            var rmenu = UiButton(result.transform, "MenuButton", "MENU", "home", UiSlateDarkHex, 700, 702, 300, 138, 38, null, out rl3);

            var pause = UiPanelRoot(main.transform, "PausePanel");
            var pauseBody = UiCard(pause.transform, "Card", 100, 40, 840, 740, 44, true);
            pauseBody.color = H(UiCardHex);
            UiHeaderStrip(pause.transform, 118, 58, 804, 116, H(UiSurfaceHex));
            UiImg(pause.transform, "PauseTile", uiRoundSprite, H("#5B6B85"), 140, 76, 80, 80, 22);
            UiIcon(pause.transform, "PauseIcon", "pause", Color.white, 156, 92, 48);
            UiLabel(pause.transform, "Title", "Paused", 54, TextAlignmentOptions.MidlineLeft, 240, 58, 520, 116, FontStyles.Bold, UiTextHex);
            var pNotice = UiLabel(pause.transform, "Notice", "", 28, TextAlignmentOptions.Center, 150, 186, 740, 96, FontStyles.Normal, UiNoticeHex);
            TMP_Text pl1, pl2, pl3, pl4, pl5, pl6;
            var resume = UiButton(pause.transform, "ResumeButton", "RESUME", "play", "#1E9E55", 140, 294, 760, 128, 46, "WAITING FOR HEADSET", out pl1);
            var restart = UiButton(pause.transform, "RestartButton", "RESTART", "retry", "#C8443F", 140, 440, 370, 112, 32, null, out pl2);
            var quit = UiButton(pause.transform, "QuitButton", "MAIN MENU", "home", UiSlateHex, 530, 440, 370, 112, 32, null, out pl3);
            UiLabel(pause.transform, "ComfortCaption", "COMFORT  ·  POSTURE AND HEIGHT", 22, TextAlignmentOptions.MidlineLeft, 144, 566, 760, 40, FontStyles.Bold, "#8C9AB0");
            var seated = UiButton(pause.transform, "SeatedButton", "Standing", null, "#35598F", 140, 610, 350, 100, 28, null, out pl4);
            var hDown = UiButton(pause.transform, "HeightDown", "-5 cm", "down", UiSlateDarkHex, 505, 610, 190, 100, 28, null, out pl5);
            var hUp = UiButton(pause.transform, "HeightUp", "+5 cm", "up", UiSlateDarkHex, 710, 610, 190, 100, 28, null, out pl6);
            UiBuildPanicMenu(menu.transform);
            UiBuildPanicPause(pause.transform);

            Vector3 roundPos = UiOrbit(33f, 1.15f, 1.52f);
            var round = NewCanvas("RoundBoard", uiRoot, roundPos, UiFace(roundPos), new Vector2(820, 960), 0.0008f, true);
            round.gameObject.AddComponent<CanvasGroup>();
            round.gameObject.AddComponent<UiPanelFader>();
            var roundPanel = round.gameObject;
            var rt = round.transform;
            UiCard(rt, "Card", 0, 0, 820, 960, 44, true);
            var roundHeader = UiHeaderStrip(rt, 16, 16, 788, 112, new Color(UiStyle.Guided.r, UiStyle.Guided.g, UiStyle.Guided.b, 0.32f));
            var modeTitle = UiLabel(rt, "ModeTitle", UiStyle.Icon("list") + "  ROUND", 34, TextAlignmentOptions.MidlineLeft, 34, 16, 430, 112, FontStyles.Bold, UiTextHex);
            UiImg(rt, "TimerPill", uiRoundSprite, UiA("#0A0F18", 0.88f), 466, 30, 322, 84, 42);
            var timerRing = UiImg(rt, "TimerRing", uiRingSprite, UiA("#22C55E", 0.9f), 466, 30, 322, 84, 42);
            var timerIcon = UiIcon(rt, "TimerIcon", "clock", Color.white, 486, 48, 48);
            var timerDigits = UiLabel(rt, "TimerDigits", "--:--", 44, TextAlignmentOptions.MidlineLeft, 548, 30, 230, 54, FontStyles.Bold, UiTextHex);
            timerDigits.enableAutoSizing = false;
            var timerCaption = UiLabel(rt, "TimerCaption", "TIMER", 18, TextAlignmentOptions.TopLeft, 549, 82, 232, 28, FontStyles.Bold, UiMutedHex);
            var timerText = UiLabel(rt, "Timer", "TIME --:--", 20, TextAlignmentOptions.Center, 466, 30, 322, 84, FontStyles.Bold, UiTextHex);
            timerText.enabled = false;
            var boardBadge = round.gameObject.AddComponent<UiTimerBadge>();
            UiWireTimer(boardBadge, timerText, timerDigits, timerCaption, timerIcon, new Graphic[] { timerRing }, null, false);

            UiImg(rt, "ObjectiveBg", uiRoundSprite, H(UiSurfaceHex), 24, 146, 772, 156, 26);
            var objBar = UiImg(rt, "ObjectiveBar", uiRoundSprite, UiStyle.Guided, 40, 166, 10, 116, 5);
            var objective = UiLabel(rt, "Objective", "", 32, TextAlignmentOptions.MidlineLeft, 66, 150, 716, 148, FontStyles.Bold, UiTextHex);
            objective.lineSpacing = -4f;
            UiLabel(rt, "ChecklistCaption", UiStyle.Icon("list") + "  CHECKLIST", 22, TextAlignmentOptions.MidlineLeft, 40, 316, 740, 38, FontStyles.Bold, "#8C9AB0");
            var checklist = UiLabel(rt, "Checklist", "", 34, TextAlignmentOptions.TopLeft, 40, 356, 744, 226, FontStyles.Normal, UiTextHex);
            checklist.lineSpacing = 6f;
            var status = UiLabel(rt, "Status", "", 26, TextAlignmentOptions.MidlineLeft, 40, 582, 744, 46, FontStyles.Normal, UiMutedHex);
            var roundAccent = round.gameObject.AddComponent<UiAccent>();
            roundAccent.tinted = new Graphic[] { roundHeader, objBar };
            roundAccent.title = modeTitle;

            TMP_Text bl1, bl2, bl3, bl4;
            var check = UiButton(rt, "CheckButton", "CHECK SPLINT", "check", "#1E9E55", 24, 640, 504, 132, 38, null, out bl2);
            var hint = UiButton(rt, "HintButton", "HINT", "info", "#2F6FD6", 544, 640, 252, 132, 36, "NO HINTS", out bl1);
            var pauseBtn = UiButton(rt, "PauseButton", "PAUSE", "pause", UiSlateHex, 24, 790, 380, 120, 32, null, out bl3);
            var ret = UiButton(rt, "ReturnButton", "RETURN ITEMS", "retry", UiSlateDarkHex, 416, 790, 380, 120, 28, null, out bl4);

            var toast = UiBuildToast(rt, new Vector3(0f, 1.66f, 1.30f));
            var blocker = pause.AddComponent<UiModalBlocker>();
            blocker.behind = round.GetComponent<CanvasGroup>();

            Transform left = FindLeftController(rig);
            Canvas wrist;
            if (left != null)
            {
                wrist = NewCanvas("WristTimer", left, left.position, left.rotation, new Vector2(420, 124), 0.0005f, false);
                wrist.transform.localPosition = new Vector3(0f, 0.035f, -0.06f);
                wrist.transform.localRotation = Quaternion.Euler(55f, 0f, 0f);
            }
            else
            {
                Vector3 wp = new Vector3(0f, 1.80f, 1.40f);
                wrist = NewCanvas("WristTimer", uiRoot, wp, UiFace(wp), new Vector2(420, 124), 0.0007f, false);
            }
            var wristText = UiBuildWrist(wrist);

            var holder = ui;
            holder.systems = flow;
            holder.menuPanel = menu; holder.roundPanel = roundPanel; holder.resultPanel = result; holder.pausePanel = pause;
            holder.menuBriefing = briefing; holder.menuNotice = notice; holder.guidedButton = guided; holder.evaluationButton = eval;
            holder.objectiveText = objective; holder.checklistText = checklist; holder.statusText = status; holder.toastText = toast;
            holder.hintButton = hint; holder.checkButton = check; holder.pauseButton = pauseBtn; holder.returnItemsButton = ret;
            holder.resultTitle = rTitle; holder.resultBody = rBody; holder.retryButton = retry; holder.otherModeButton = other; holder.otherModeLabel = rl2; holder.resultMenuButton = rmenu;
            holder.pauseNotice = pNotice; holder.resumeButton = resume; holder.restartButton = restart; holder.restartLabel = pl2;
            holder.quitButton = quit; holder.quitLabel = pl3; holder.seatedButton = seated; holder.seatedLabel = pl4;
            holder.heightUpButton = hUp; holder.heightDownButton = hDown;
            holder.boardTimer = timerText; holder.wristTimer = wristText;
            UiPreviewTexts(ui);
            return ui;
        }

        static void UiPreviewTexts(UiRefs ui)
        {
            ui.menuBriefing.text = "<b><color=#FFFFFF>Your friend slipped on the trail and hurt their forearm.</color></b>\nFind useful objects on the supply table and build an improvised arm splint.\n\n<size=78%><b><color=" + UiStyle.InfoText + ">SELECT → POSITION → PROTECT → SECURE → EVALUATE</color></b></size>";
            ui.menuNotice.text = UiStyle.Icon("info", UiStyle.WarningText) + "   <color=" + UiStyle.GuidedText + "><b>Guided</b></color>: no timer, highlights and hints.    <color=" + UiStyle.EvaluationText + "><b>Evaluation</b></color>: timer, no hints.";
            ui.objectiveText.text = "<size=62%><color=" + UiStyle.MutedText + ">STEP 1 OF 4</color></size>\nLay a rigid support along the forearm.";
            ui.checklistText.text = UiStyle.Icon("check", UiStyle.SuccessText) + "<indent=1.5em><color=#B9F3CF>Rigid support along the arm</color></indent>\n" + UiStyle.Icon("todo", UiStyle.FaintText) + "<indent=1.5em>Soft padding on the arm</indent>\n" + UiStyle.Icon("todo", UiStyle.FaintText) + "<indent=1.5em>Upper strap secured</indent>\n" + UiStyle.Icon("todo", UiStyle.FaintText) + "<indent=1.5em>Lower strap secured</indent>";
            ui.statusText.text = UiStyle.Icon("cross", UiStyle.MutedText) + " Mistakes <b>0</b>        " + UiStyle.Icon("info", UiStyle.MutedText) + " Hints used <b>0</b>";
            ui.resultTitle.text = UiStyle.Icon("check", UiStyle.SuccessText) + "  Arm stabilized!";
            ui.resultBody.text = "<color=" + UiStyle.MutedText + ">Hiking  ·  Evaluation</color>\n" + UiStyle.Icon("clock", UiStyle.MutedText) + " <b>01:42</b>      " + UiStyle.Icon("cross", UiStyle.MutedText) + " Mistakes <b>1</b>\n<size=140%>" + UiStyle.Stars(2, 3) + "</size>  <b>2 / 3 stars</b>\n\n<size=78%><b><color=" + UiStyle.SuccessText + ">DONE RIGHT</color></b></size>\n" + UiStyle.Bullet("check", UiStyle.SuccessText, "Rigid support placed along the forearm") + "\n\n<size=78%><b><color=" + UiStyle.WarningText + ">TO FIX</color></b></size>\n" + UiStyle.Bullet("warn", UiStyle.WarningText, "One strap was placed over the injury") + "\n\n<size=78%><b><color=" + UiStyle.InfoText + ">NEXT TIME</color></b></size>\n" + UiStyle.Bullet("next", UiStyle.InfoText, "Secure straps above and below the injury, never on it");
            ui.pauseNotice.text = "Round paused. Timer, objects and the patient are frozen.";
        }

        static void UiWireTimer(UiTimerBadge badge, TMP_Text source, TMP_Text digits, TMP_Text caption, Image icon, Graphic[] tinted, CanvasGroup group, bool hideWhenIdle)
        {
            badge.source = source; badge.digits = digits; badge.caption = caption; badge.icon = icon;
            badge.tinted = tinted; badge.group = group; badge.hideWhenIdle = hideWhenIdle;
            badge.clockSprite = UiIconSprite("clock");
            badge.warnSprite = UiIconSprite("warn");
            badge.pauseSprite = UiIconSprite("pause");
            badge.doneSprite = UiIconSprite("cross");
        }

        static TMP_Text UiBuildToast(Transform roundCanvas, Vector3 worldPos)
        {
            var box = UiBox(roundCanvas, "Toast", 0, 0, 940, 132);
            box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f);
            box.SetPositionAndRotation(worldPos, UiFace(worldPos));
            box.gameObject.AddComponent<CanvasGroup>();
            UiImg(box, "Shadow", uiShadowSprite, new Color(0f, 0f, 0f, 0.5f), -30f, -18f, 1000f, 174f, 0f);
            UiImg(box, "Pill", uiRoundSprite, UiA("#0C1320", 0.95f), 0, 0, 940, 132, 66);
            var ring = UiImg(box, "Ring", uiRingSprite, UiA("#22C55E", 0.95f), 0, 0, 940, 132, 66);
            var text = UiLabel(box, "Toast", "", 36, TextAlignmentOptions.Center, 50, 8, 840, 116, FontStyles.Normal, UiTextHex);
            text.fontSizeMin = 24f;
            text.lineSpacing = -6f;
            var accent = box.gameObject.AddComponent<UiAccent>();
            accent.tinted = new Graphic[] { ring };
            var t = box.gameObject.AddComponent<UiToast>();
            t.text = text;
            return text;
        }

        static TMP_Text UiBuildWrist(Canvas wrist)
        {
            var w = wrist.transform;
            var group = wrist.gameObject.AddComponent<CanvasGroup>();
            UiImg(w, "Shadow", uiShadowSprite, new Color(0f, 0f, 0f, 0.5f), -26f, -16f, 472f, 164f, 0f);
            UiImg(w, "Pill", uiRoundSprite, UiA("#0C1320", 0.94f), 0, 0, 420, 124, 62);
            var ring = UiImg(w, "Ring", uiRingSprite, UiA("#22C55E", 0.95f), 0, 0, 420, 124, 62);
            var icon = UiIcon(w, "Icon", "clock", Color.white, 34, 30, 64);
            var digits = UiLabel(w, "Digits", "--:--", 52, TextAlignmentOptions.MidlineLeft, 116, 8, 280, 70, FontStyles.Bold, UiTextHex);
            digits.enableAutoSizing = false;
            var caption = UiLabel(w, "Caption", "TIMER", 20, TextAlignmentOptions.TopLeft, 118, 78, 290, 34, FontStyles.Bold, UiMutedHex);
            var source = UiLabel(w, "Text", "TIME --:--", 20, TextAlignmentOptions.Center, 0, 0, 420, 124, FontStyles.Bold, UiTextHex);
            source.enabled = false;
            var badge = wrist.gameObject.AddComponent<UiTimerBadge>();
            UiWireTimer(badge, source, digits, caption, icon, new Graphic[] { ring }, group, true);
            return source;
        }
    }
}
