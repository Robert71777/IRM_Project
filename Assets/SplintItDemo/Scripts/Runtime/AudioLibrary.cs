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
            public AudioClip clip;
        }

        public SfxEntry[] sfx = new SfxEntry[0];
        public VoiceEntry[] voices = new VoiceEntry[0];

        [Header("Loops")]
        public AudioClip forest;
        public AudioClip park;
        public AudioClip road;
        public AudioClip menuMusic;
        public AudioClip heartbeat;

        [Header("Levels")]
        [Range(0f, 1f)] public float ambientVolume = 0.45f;
        [Range(0f, 1f)] public float musicVolume = 0.22f;
        [Range(0f, 1f)] public float voiceVolume = 0.9f;

        [Header("Panic")]
        public Material vignetteMaterial;

        static AudioLibrary cached;
        static bool tried;
        Dictionary<string, VoiceEntry> voiceIndex;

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
                    if (v != null && v.clip != null) voiceIndex[AudioVoiceLines.Normalize(v.text)] = v;
            }
            voiceIndex.TryGetValue(AudioVoiceLines.Normalize(subtitle), out var hit);
            return hit;
        }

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
