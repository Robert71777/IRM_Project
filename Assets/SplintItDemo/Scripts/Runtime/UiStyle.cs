using System.Text;
using UnityEngine;

namespace SplintIt
{
    public static class UiStyle
    {
        public static readonly Color Guided = Rgb(0x3B82F6);
        public static readonly Color Evaluation = Rgb(0xF97316);
        public static readonly Color Success = Rgb(0x22C55E);
        public static readonly Color Warning = Rgb(0xF59E0B);
        public static readonly Color Danger = Rgb(0xEF4444);
        public static readonly Color Neutral = Rgb(0x64748B);

        public const string GuidedText = "#86B6FF";
        public const string EvaluationText = "#FFA766";
        public const string SuccessText = "#62E394";
        public const string WarningText = "#FFCB52";
        public const string DangerText = "#FF8080";
        public const string InfoText = "#8EC5FF";
        public const string MutedText = "#9AA9BF";
        public const string FaintText = "#7D8CA3";
        public const string StarText = "#FFC94D";

        public static string Icon(string name)
        {
            return "<sprite name=\"" + name + "\" tint=1>";
        }

        public static string Icon(string name, string hex)
        {
            return "<color=" + hex + ">" + Icon(name) + "</color>";
        }

        public static string Stars(int filled, int total)
        {
            var sb = new StringBuilder();
            sb.Append("<color=").Append(StarText).Append('>');
            for (int i = 0; i < filled; i++) sb.Append(Icon("star"));
            sb.Append("</color><color=").Append(FaintText).Append('>');
            for (int i = filled; i < total; i++) sb.Append(Icon("star_o"));
            sb.Append("</color>");
            return sb.ToString();
        }

        public static string Bullet(string icon, string hex, string text)
        {
            return Icon(icon, hex) + "<indent=1.5em>" + text + "</indent>";
        }

        public static void Accent(Component anchor, Color color, string title)
        {
            if (anchor == null) return;
            var a = anchor.GetComponentInParent<UiAccent>(true);
            if (a != null) a.Set(color, title);
        }

        static Color Rgb(uint rgb)
        {
            return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
        }
    }
}
