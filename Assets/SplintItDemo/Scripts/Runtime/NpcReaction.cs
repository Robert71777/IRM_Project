using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SplintIt
{
    /// <summary>Idle sway, speech bubble and the injury indicator. The injury is shown with a symbol
    /// ("!" then "OK"), never with graphic detail. Swap the gray placeholder body freely:
    /// only swayRoot, the bubble and the badge are referenced here.</summary>
    public class NpcReaction : MonoBehaviour
    {
        public enum Mood { Hurt, Steadier, Relieved }

        public Transform swayRoot;
        public GameObject speechBubble;
        public TMP_Text speechText;
        public TMP_Text badgeText;
        public Image badgeBackground;
        public Color hurtColor = new Color(1f, 0.55f, 0.1f);
        public Color reliefColor = new Color(0.2f, 0.8f, 0.5f);
        public Renderer bandRenderer;
        public Material bandHurtMaterial;
        public Material bandReliefMaterial;

        [Tooltip("Minimum seconds between two flinches.")]
        public float flinchCooldown = 0.35f;

        Mood mood;
        float speechUntil;
        bool swayEnabled = true;
        float flinchStart = -10f, flinchStrength;

        public Mood CurrentMood => mood;

        /// <summary>Seconds the current speech bubble stays up (0 when none is shown).</summary>
        public float SpeechRemaining => speechBubble != null && speechBubble.activeSelf ? Mathf.Max(0f, speechUntil - Time.time) : 0f;

        /// <summary>0..1 envelope of the current flinch: snaps up in ~60 ms, settles over ~0.6 s.
        /// NpcBreathing turns it into a head/torso jerk on the humanoid; the primitive body uses swayRoot.</summary>
        public float FlinchAmount
        {
            get
            {
                float dt = Time.time - flinchStart;
                if (dt < 0f || dt > 0.9f) return 0f;
                return flinchStrength * Mathf.Clamp01(dt / 0.06f) * Mathf.Exp(-dt * 6f);
            }
        }

        /// <summary>Short pain reaction (touching the injured arm, a mistake, a pain line).</summary>
        public void Flinch(float strength = 1f)
        {
            if (Time.time - flinchStart < flinchCooldown && FlinchAmount > 0.2f) return;
            flinchStart = Time.time;
            flinchStrength = Mathf.Clamp01(strength) * (mood == Mood.Relieved ? 0.5f : 1f);
        }

        void Awake()
        {
            if (speechBubble != null) speechBubble.SetActive(false);
            SetMood(Mood.Hurt);
        }

        /// <summary>Turn the idle sway off while the body is a live ragdoll (physics drives the limbs instead),
        /// and back on when it stands up. Resets the sway root to neutral when disabled.</summary>
        public void SetSwayEnabled(bool on)
        {
            swayEnabled = on;
            if (!on && swayRoot != null) swayRoot.localRotation = Quaternion.identity;
        }

        public void SetMood(Mood m)
        {
            mood = m;
            bool relieved = m == Mood.Relieved;
            if (badgeText != null) badgeText.text = relieved ? "OK" : "!";
            if (badgeBackground != null) badgeBackground.color = relieved ? reliefColor : hurtColor;
            if (bandRenderer != null && bandHurtMaterial != null && bandReliefMaterial != null)
                bandRenderer.sharedMaterial = relieved ? bandReliefMaterial : bandHurtMaterial;
        }

        public void Say(string line, float seconds = 4f)
        {
            if (speechBubble == null || speechText == null || string.IsNullOrEmpty(line)) return;
            speechText.text = line;
            speechBubble.SetActive(true);
            speechUntil = Time.time + seconds;
        }

        void Update()
        {
            if (swayEnabled && swayRoot != null)
            {
                float amp = mood == Mood.Hurt ? 1.2f : (mood == Mood.Steadier ? 0.7f : 0.3f);
                float speed = mood == Mood.Hurt ? 1.8f : 1.0f;
                float flinch = FlinchAmount;
                swayRoot.localRotation = Quaternion.Euler(-flinch * 6f, 0f, Mathf.Sin(Time.time * speed) * amp + flinch * 3f);
            }
            if (speechBubble != null && speechBubble.activeSelf && Time.time > speechUntil)
                speechBubble.SetActive(false);
        }
    }
}
