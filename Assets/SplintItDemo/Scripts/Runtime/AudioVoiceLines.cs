using System.Text;

namespace SplintIt
{
    public static class AudioVoiceLines
    {
        public struct Line
        {
            public string key;
            public string text;
            public string spoken;

            public Line(string key, string text, string spoken = null)
            {
                this.key = key;
                this.text = text;
                this.spoken = string.IsNullOrEmpty(spoken) ? text : spoken;
            }
        }

        public const string Briefing = "I slipped... my arm hurts. I can't move it.";
        public static readonly string[] Pain = { "Ouch! Careful...", "Ow, that hurts!", "Easy... please be gentle." };
        public static readonly string[] Hints =
        {
            "Find something stiff to keep my arm straight.",
            "Put something soft on it first, please.",
            "Now tie it, above and below where it hurts.",
            "I think it's ready. Can you check it?"
        };

        public static readonly Line[] All =
        {
            new Line("help", "Ow... my arm! Can you help me?", "Ow... my arm!  Can you help me?"),
            new Line("whoa", "Whoa-!", "Whoa!"),
            new Line("collapse", "Aah! My arm...", "Aah!  My arm..."),
            new Line("briefing", Briefing),
            new Line("start_guided", "Thanks for helping. Take your time."),
            new Line("start_eval", "It really hurts... please hurry!"),
            new Line("step_support", "Okay, that gives my arm something firm."),
            new Line("step_padding", "That's softer. Better!"),
            new Line("step_straps", "Almost there... hold it snug."),
            new Line("step_done", "That feels steady. Can you check it?"),
            new Line("thanks", "Thank you! That feels so much better."),
            new Line("fail", "It still hurts... let's try again."),
            new Line("pain_1", Pain[0], "Ouch!  Careful..."),
            new Line("pain_2", Pain[1]),
            new Line("pain_3", Pain[2]),
            new Line("hint_support", Hints[0]),
            new Line("hint_padding", Hints[1]),
            new Line("hint_straps", Hints[2]),
            new Line("hint_check", Hints[3])
        };

        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            bool inTag = false;
            foreach (char c in s)
            {
                if (c == '<') { inTag = true; continue; }
                if (c == '>') { inTag = false; continue; }
                if (inTag) continue;
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}
