using System;
using System.Collections.Generic;
using UnityEngine;

namespace SplintIt
{
    public class AudioLibrary : ScriptableObject
    {
        public const string ResourcePath = "SplintItAudioLibrary";

        [Serializable]
        public class SfxEntry
        {
            public Sfx id;
            public AudioClip clip;
            [Range(0f, 1f)] public float volume = 0.6f;
        }

        [Serializable]
        public class VoiceEntry
        {
            public string key;
            public string text;
            [Tooltip("What the game code says for this line (DemoFlow); matched as well as the subtitle text.")]
            public string trigger;
            public AudioClip clip;
            [Tooltip("Alternates share a group (the base line's key); empty = own key.")]
            public string group;
            public NpcReaction.Mood mood;
        }

        public SfxEntry[] sfx = new SfxEntry[0];
        public VoiceEntry[] voices = new VoiceEntry[0];

        [Tooltip("Mouth cues per voice clip, read by NpcLipSync.")]
        public VoiceLipSyncData lipSync;
        [Tooltip("Engine + settings id the voice clips were generated with (editor regeneration check).")]
        public string voiceEngine = "";

        [Header("Loops")]
        public AudioClip forest;
        public AudioClip park;
        public AudioClip road;
        public AudioClip menuMusic;
        public AudioClip heartbeat;

        [Header("Spatial ambience (3D, played by AmbientEmitters / NpcBreathing)")]
        public AudioClip[] birds = new AudioClip[0];
        public AudioClip fireCrackle;
        public AudioClip carPass;
        public AudioClip trafficHum;
        [Tooltip("Pained breathing loop: BreathCycles breaths per loop at pitch 1.")]
        public AudioClip breath;

        /// <summary>Breaths contained in one loop of <see cref="breath"/> (the generator writes 2 x 2.4 s).</summary>
        public const int BreathCycles = 2;

        [Header("Levels")]
        [Range(0f, 1f)] public float ambientVolume = 0.3f;
        [Range(0f, 1f)] public float emitterVolume = 0.6f;
        [Range(0f, 1f)] public float breathVolume = 0.35f;
        [Range(0f, 1f)] public float musicVolume = 0.22f;
        [Range(0f, 1f)] public float voiceVolume = 0.9f;

        [Header("Panic")]
        public Material vignetteMaterial;

        static AudioLibrary cached;
        static bool tried;
        Dictionary<string, VoiceEntry> voiceIndex;
        Dictionary<string, List<VoiceEntry>> voiceGroups;
        Dictionary<string, VoiceEntry> lastInGroup;

        public static AudioLibrary Get()
        {
            if (cached == null && !tried)
            {
                tried = true;
                cached = Resources.Load<AudioLibrary>(ResourcePath);
            }
            return cached;
        }

        public AudioClip Clip(Sfx id, out float volume)
        {
            volume = 0.6f;
            if (sfx == null) return null;
            foreach (var e in sfx)
            {
                if (e == null || e.id != id) continue;
                volume = e.volume;
                return e.clip;
            }
            return null;
        }

        public VoiceEntry FindVoice(string subtitle)
        {
            if (voices == null) return null;
            if (voiceIndex == null)
            {
                voiceIndex = new Dictionary<string, VoiceEntry>();
                foreach (var v in voices)
                {
                    if (v == null || v.clip == null) continue;
                    if (!string.IsNullOrEmpty(v.trigger)) voiceIndex[AudioVoiceLines.Normalize(v.trigger)] = v;
                    voiceIndex[AudioVoiceLines.Normalize(v.text)] = v;
                }
            }
            voiceIndex.TryGetValue(AudioVoiceLines.Normalize(subtitle), out var hit);
            return hit;
        }

        static string GroupOf(VoiceEntry v) { return string.IsNullOrEmpty(v.group) ? v.key : v.group; }

        /// <summary>The voice for a subtitle, picking at random among its alternates (entries sharing a group). Never
        /// repeats <paramref name="avoid"/> (the clip just played) nor the take this group used last time, when
        /// another alternate exists.</summary>
        public VoiceEntry PickVoice(string subtitle, VoiceEntry avoid)
        {
            var hit = FindVoice(subtitle);
            if (hit == null) return null;
            if (voiceGroups == null)
            {
                voiceGroups = new Dictionary<string, List<VoiceEntry>>();
                foreach (var v in voices)
                {
                    if (v == null || v.clip == null) continue;
                    string g = GroupOf(v) ?? "";
                    if (!voiceGroups.TryGetValue(g, out var list)) voiceGroups[g] = list = new List<VoiceEntry>();
                    list.Add(v);
                }
            }
            string gk = GroupOf(hit) ?? "";
            if (!voiceGroups.TryGetValue(gk, out var group) || group.Count <= 1) return hit;
            if (lastInGroup == null) lastInGroup = new Dictionary<string, VoiceEntry>();
            lastInGroup.TryGetValue(gk, out var prev);
            var not = avoid != null && GroupOf(avoid) == gk ? avoid : prev;
            int n = group.Count;
            int pick = UnityEngine.Random.Range(0, n);
            if (group[pick] == not) pick = (pick + 1 + UnityEngine.Random.Range(0, n - 1)) % n;
            lastInGroup[gk] = group[pick];
            return group[pick];
        }

        /// <summary>Drop the lookup caches (after the editor rewrites the voice list).</summary>
        public void InvalidateVoices() { voiceIndex = null; voiceGroups = null; lastInGroup = null; }

        public AudioClip Ambient(string scenarioId)
        {
            switch (scenarioId)
            {
                case "park": return park != null ? park : forest;
                case "car": return road != null ? road : forest;
                default: return forest;
            }
        }
    }
}
