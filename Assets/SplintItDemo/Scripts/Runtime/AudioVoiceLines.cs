using System.Text;

namespace SplintIt
{
    /// <summary>Every line the injured friend speaks: a young Londoner, so the words are warm London / MLE slang
    /// (no swearing) while the first-aid guidance stays clear.
    /// <see cref="Line.text"/> is the subtitle shown with the clip, <see cref="Line.spoken"/> what the TTS reads
    /// (extra pauses for prosody), and <see cref="Line.trigger"/> the line the game code asks for (DemoFlow still says
    /// e.g. "Thanks for helping. Take your time."): AudioDirector matches the trigger, plays the clip and swaps the
    /// speech bubble to <see cref="Line.text"/>. Lines sharing a <see cref="Line.group"/> are alternates: one is
    /// picked at random, never the same take twice in a row. The performance fields drive the offline voice
    /// pipeline (TTS speed/noise and the editor's post-processing: mood pitch/tempo, breathiness, strain, breaths).</summary>
    public static class AudioVoiceLines
    {
        public enum Breath { None, Inhale, Gasp, Exhale, Sigh }

        public struct Line
        {
            public string key;
            public string text;
            public string spoken;
            /// <summary>Text the game code says for this line (matched by AudioDirector); defaults to <see cref="text"/>.</summary>
            public string trigger;
            /// <summary>Alternates share a group; the group is the base line's key.</summary>
            public string group;
            public NpcReaction.Mood mood;
            /// <summary>0..1 how strained / pained the delivery is (breathiness, tremor, saturation).</summary>
            public float strain;
            /// <summary>Phoneme length (&gt;1 slower; TTS speed = 1 / length). 0 = mood default.</summary>
            public float lengthScale;
            /// <summary>Piper generator noise (expressiveness). 0 = mood default.</summary>
            public float noiseScale;
            /// <summary>Piper phoneme-width noise (rhythm variation). 0 = mood default.</summary>
            public float noiseW;
            public Breath breath;

            public Line(string key, string text, string spoken = null)
                : this(key, text, spoken, NpcReaction.Mood.Hurt, 0.6f, Breath.None) { }

            public Line(string key, string text, string spoken, NpcReaction.Mood mood, float strain, Breath breath,
                float lengthScale = 0f, string group = null, string trigger = null, float noiseScale = 0f, float noiseW = 0f)
            {
                this.key = key;
                this.text = text;
                this.spoken = string.IsNullOrEmpty(spoken) ? text : spoken;
                this.trigger = string.IsNullOrEmpty(trigger) ? text : trigger;
                this.group = string.IsNullOrEmpty(group) ? key : group;
                this.mood = mood;
                this.strain = strain;
                this.breath = breath;
                this.lengthScale = lengthScale;
                this.noiseScale = noiseScale;
                this.noiseW = noiseW;
            }

            public float LengthScale => lengthScale > 0f ? lengthScale
                : mood == NpcReaction.Mood.Hurt ? 1.0f : mood == NpcReaction.Mood.Steadier ? 1.04f : 1.1f;
            public float NoiseScale => noiseScale > 0f ? noiseScale
                : mood == NpcReaction.Mood.Hurt ? 0.74f : mood == NpcReaction.Mood.Steadier ? 0.68f : 0.62f;
            public float NoiseW => noiseW > 0f ? noiseW
                : mood == NpcReaction.Mood.Hurt ? 0.9f : mood == NpcReaction.Mood.Steadier ? 0.8f : 0.72f;
        }

        const NpcReaction.Mood Hurt = NpcReaction.Mood.Hurt;
        const NpcReaction.Mood Steadier = NpcReaction.Mood.Steadier;
        const NpcReaction.Mood Relieved = NpcReaction.Mood.Relieved;

        // What DemoFlow says (kept as triggers so DemoFlow needs no change).
        const string TrHelp = "Ow... my arm! Can you help me?";
        const string TrWhoa = "Whoa-!";
        const string TrCollapse = "Aah! My arm...";
        const string TrGuided = "Thanks for helping. Take your time.";
        const string TrEval = "It really hurts... please hurry!";
        const string TrSupport = "Okay, that gives my arm something firm.";
        const string TrPadding = "That's softer. Better!";
        const string TrStraps = "Almost there... hold it snug.";
        const string TrDone = "That feels steady. Can you check it?";
        const string TrThanks = "Thank you! That feels so much better.";
        const string TrFail = "It still hurts... let's try again.";

        public const string Briefing = "I slipped, innit... my arm's proper killing me. I can't move it.";
        public static readonly string[] Pain =
        {
            "Careful, careful! That's well sore...", "Ow! Allow it, bruv!", "Easy, easy... gently, yeah?",
            "Ahh! Don't move it like that!", "Ow, ow... mind the arm, mate!"
        };
        public static readonly string[] Hints =
        {
            "Find summat stiff to keep my arm straight. A stick, anything, yeah?",
            "Pad it out first, yeah? Summat soft, like a jacket.",
            "Now tie it on... above and below where it hurts.",
            "I reckon that's it. Can you check it, yeah?"
        };

        public static readonly Line[] All =
        {
            // --- calls for help / the fall
            new Line("help", "Ahh, my arm... mate, can you help me?", "Ahh...  my arm.  Mate, can you help me?", Hurt, 1f, Breath.Gasp, 1.02f, null, TrHelp),
            new Line("help_b", "Ow, ow... my arm's proper killing me. Help us out, bruv?", "Ow, ow...  my arm's proper killing me.  Help us out, bruv?", Hurt, 1f, Breath.Inhale, 1.0f, "help"),
            new Line("help_c", "Oi, mate! My arm... can you help me, yeah?", "Oi, mate!  My arm...  can you help me, yeah?", Hurt, 1f, Breath.Gasp, 1.0f, "help"),
            new Line("whoa", "Whoa, whoa-!", "Whoa, whoa!", Hurt, 0.5f, Breath.None, 0.92f, null, TrWhoa),
            new Line("collapse", "Ahh! My arm, man...", "Ahh!  My arm, man...", Hurt, 1f, Breath.Gasp, 1.04f, null, TrCollapse),
            new Line("collapse_b", "Ahh! Nah, nah... my arm...", "Ahh!  Nah, nah...  my arm...", Hurt, 1f, Breath.Gasp, 1.04f, "collapse"),
            new Line("briefing", Briefing, "I slipped, innit...  my arm's proper killing me.  I can't move it.", Hurt, 0.8f, Breath.Inhale, 1.04f),
            new Line("briefing_b", "Bruv, I went flying on them rocks... I think it's broken. I can't move it.", "Bruv, I went flying on them rocks...  I think it's broken.  I can't move it.", Hurt, 0.8f, Breath.Inhale, 1.02f, "briefing"),

            // --- round start
            new Line("start_guided", "Cheers for stopping, fam. Take your time, yeah?", "Cheers for stopping, fam...  Take your time, yeah?", Hurt, 0.45f, Breath.Exhale, 1.04f, null, TrGuided),
            new Line("start_guided_b", "You're a lifesaver, bruv. No rush, yeah?", "You're a lifesaver, bruv...  No rush, yeah?", Hurt, 0.45f, Breath.Exhale, 1.04f, "start_guided"),
            new Line("start_eval", "It's well painful, bruv... be quick, yeah?", "It's well painful, bruv...  be quick, yeah?", Hurt, 1f, Breath.Inhale, 0.96f, null, TrEval),
            new Line("start_eval_b", "Mate, it's killing me... hurry up, please!", "Mate, it's killing me...  hurry up, please!", Hurt, 1f, Breath.Inhale, 0.96f, "start_eval"),

            // --- splint progress
            new Line("step_support", "Okay, that's solid... my arm's got summat firm now.", "Okay, that's solid...  my arm's got summat firm now.", Hurt, 0.6f, Breath.Exhale, 1.02f, null, TrSupport),
            new Line("step_support_b", "Yeah, that's it... that keeps it straight, innit.", "Yeah, that's it...  that keeps it straight, innit.", Hurt, 0.6f, Breath.Exhale, 1.02f, "step_support"),
            new Line("step_padding", "Ahh, that's softer. Much better.", "Ahh, that's softer...  Much better.", Steadier, 0.35f, Breath.Exhale, 0f, null, TrPadding),
            new Line("step_padding_b", "Safe, that padding's helping, you know.", "Safe...  that padding's helping, you know.", Steadier, 0.35f, Breath.Exhale, 0f, "step_padding"),
            new Line("step_straps", "Nearly there, bruv... keep it snug.", "Nearly there, bruv...  keep it snug.", Steadier, 0.4f, Breath.None, 0f, null, TrStraps),
            new Line("step_straps_b", "Almost done, yeah... nice and snug.", "Almost done, yeah...  nice and snug.", Steadier, 0.4f, Breath.None, 0f, "step_straps"),
            new Line("step_done", "That feels proper steady. Check it, yeah?", "That feels proper steady.  Check it, yeah?", Steadier, 0.3f, Breath.Exhale, 0f, null, TrDone),
            new Line("step_done_b", "Rah, that's solid now. Can you check it over?", "Rah, that's solid now.  Can you check it over?", Steadier, 0.3f, Breath.Exhale, 0f, "step_done"),

            // --- result
            new Line("thanks", "Safe, cheers bruv! That's so much better.", "Safe, cheers bruv!  That's so much better.", Relieved, 0.1f, Breath.Sigh, 0f, null, TrThanks),
            new Line("thanks_b", "Phew... you're a lifesaver, fam. Thank you.", "Phew...  you're a lifesaver, fam.  Thank you.", Relieved, 0.1f, Breath.Sigh, 0f, "thanks"),
            new Line("thanks_c", "Cheers, mate, honestly... that feels loads better.", "Cheers, mate, honestly...  that feels loads better.", Relieved, 0.1f, Breath.Sigh, 0f, "thanks"),
            new Line("fail", "Nah, it still hurts... let's try again, yeah?", "Nah, it still hurts...  let's try again, yeah?", Hurt, 0.8f, Breath.Inhale, 1.04f, null, TrFail),
            new Line("fail_b", "Ah, it's still well sore... can we try again?", "Ah...  it's still well sore.  Can we try again?", Hurt, 0.8f, Breath.Inhale, 1.04f, "fail"),

            // --- pain reactions (AudioDirector.SayPain picks one at random, never the same twice)
            new Line("pain_1", Pain[0], "Careful, careful!  That's well sore...", Hurt, 1f, Breath.Gasp, 0.98f),
            new Line("pain_2", Pain[1], "Ow!  Allow it, bruv!", Hurt, 1f, Breath.Gasp, 0.96f),
            new Line("pain_3", Pain[2], "Easy, easy...  gently, yeah?", Hurt, 0.9f, Breath.Inhale, 1.04f),
            new Line("pain_4", Pain[3], "Ahh!  Don't move it like that!", Hurt, 1f, Breath.Gasp, 0.98f),
            new Line("pain_5", Pain[4], "Ow, ow...  mind the arm, mate!", Hurt, 1f, Breath.Gasp, 0.98f),

            // --- guidance (hint button): slang, but the instruction stays plain
            new Line("hint_support", Hints[0], "Find summat stiff...  to keep my arm straight.  A stick, anything, yeah?", Hurt, 0.5f, Breath.Inhale, 1.02f),
            new Line("hint_padding", Hints[1], "Pad it out first, yeah?  Summat soft, like a jacket.", Hurt, 0.45f, Breath.None, 1.02f),
            new Line("hint_straps", Hints[2], "Now tie it on...  above and below where it hurts.", Steadier, 0.4f, Breath.Inhale, 1.04f),
            new Line("hint_check", Hints[3], "I reckon that's it.  Can you check it, yeah?", Steadier, 0.3f, Breath.None)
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
