using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        const string UiPanicOffHex = "#4A5A72";
        const string UiPanicOnHex = "#C8443F";
        const string UiEffectHex = "#3A475C";

        static GameObject UiPanicHinge(Transform parent, float x, float y, float w, float h)
        {
            var hinge = UiBox(parent, "PanicHinge", x, y, 0, h);
            hinge.localRotation = Quaternion.Euler(0f, 26f, 0f);
            return UiBox(hinge, "PanicCard", 0, 0, w, h).gameObject;
        }

        static PanicUi UiBuildPanicMenu(Transform menu)
        {
            var root = UiPanicHinge(menu, 1062, 300, 400, 500);
            var rt = root.transform;
            UiCard(rt, "Card", 0, 0, 400, 500, 36, true);
            UiHeaderStrip(rt, 14, 14, 372, 92, H(UiSurfaceHex));
            UiIcon(rt, "Icon", "warn", H(UiStyle.WarningText), 34, 36, 48);
            UiLabel(rt, "Title", "STRESS SETTINGS", 30, TextAlignmentOptions.MidlineLeft, 96, 14, 280, 92, FontStyles.Bold, UiTextHex);
            var status = UiLabel(rt, "Info", "", 24, TextAlignmentOptions.TopLeft, 30, 120, 340, 150, FontStyles.Normal, UiBodyHex);
            status.fontSizeMin = 16f;
            TMP_Text pl, sl;
            var panic = UiButton(rt, "PanicButton", "PANIC MODE  <b>OFF</b>", "warn", UiPanicOffHex, 24, 278, 352, 104, 28, null, out pl);
            var subs = UiButton(rt, "SubtitlesButton", "SUBTITLES  <b>ON</b>", "list", UiSlateDarkHex, 24, 390, 352, 92, 26, null, out sl);
            var ui = root.AddComponent<PanicUi>();
            ui.panicButton = panic; ui.panicLabel = pl;
            ui.subtitlesButton = subs; ui.subtitlesLabel = sl;
            ui.status = status;
            ui.onColor = H(UiPanicOnHex);
            ui.offColor = H(UiPanicOffHex);
            return ui;
        }

        static PanicUi UiBuildPanicPause(Transform pause)
        {
            var root = UiPanicHinge(pause, 960, 40, 410, 836);
            var rt = root.transform;
            UiCard(rt, "Card", 0, 0, 410, 836, 36, true);
            UiHeaderStrip(rt, 14, 14, 382, 92, H(UiSurfaceHex));
            UiIcon(rt, "Icon", "warn", H(UiStyle.WarningText), 34, 36, 48);
            UiLabel(rt, "Title", "STRESS EFFECTS", 30, TextAlignmentOptions.MidlineLeft, 96, 14, 290, 92, FontStyles.Bold, UiTextHex);
            TMP_Text pl, sl;
            var panic = UiButton(rt, "PanicButton", "PANIC MODE  <b>OFF</b>", "warn", UiPanicOffHex, 24, 118, 362, 96, 28, null, out pl);
            var names = new[] { "Heartbeat", "Muffle", "Vignette", "FewerHints" };
            var buttons = new Button[names.Length];
            var labels = new TMP_Text[names.Length];
            for (int i = 0; i < names.Length; i++)
                buttons[i] = UiButton(rt, names[i] + "Button", names[i], null, UiEffectHex, 24, 222 + i * 82, 362, 78, 24, null, out labels[i]);
            var subs = UiButton(rt, "SubtitlesButton", "SUBTITLES  <b>ON</b>", "list", UiSlateDarkHex, 24, 556, 362, 80, 24, null, out sl);
            // comfort: wired by name in DemoFlow (RecenterButton -> ComfortSettings.Recenter,
            // CalibrateButton -> ComfortSettings.CalibrateEyeHeight)
            UiButton(rt, "RecenterButton", "RECENTER", "retry", UiSlateHex, 24, 644, 177, 80, 22, null, out _);
            UiButton(rt, "CalibrateButton", "SET HEIGHT", "next", UiSlateHex, 209, 644, 177, 80, 22, null, out _);
            var status = UiLabel(rt, "Status", "", 20, TextAlignmentOptions.TopLeft, 28, 734, 356, 92, FontStyles.Normal, UiMutedHex);
            status.fontSizeMin = 14f;
            var ui = root.AddComponent<PanicUi>();
            ui.panicButton = panic; ui.panicLabel = pl;
            ui.subtitlesButton = subs; ui.subtitlesLabel = sl;
            ui.effectButtons = buttons; ui.effectLabels = labels;
            ui.status = status;
            ui.onColor = H(UiPanicOnHex);
            ui.offColor = H(UiPanicOffHex);
            return ui;
        }
    }
}
