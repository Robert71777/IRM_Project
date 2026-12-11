using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace SplintIt
{
    /// <summary>Hover tick + press pulse for a menu button: a tiny haptic on the controller whose ray / poke is over
    /// the button (XRI TrackedDeviceEventData.interactor) and a soft hover sound through the owning menu.
    /// Works next to UiButtonFeedback (which does the visual hover/press).</summary>
    [RequireComponent(typeof(Button))]
    public class MenuButtonHaptics : MonoBehaviour, IPointerEnterHandler, IPointerDownHandler
    {
        public MainMenuController menu;
        public float hoverAmplitude = 0.12f;
        public float hoverSeconds = 0.02f;
        public float pressAmplitude = 0.35f;
        public float pressSeconds = 0.04f;

        Button button;

        void Awake() { button = GetComponent<Button>(); }

        public void OnPointerEnter(PointerEventData e)
        {
            if (button != null && !button.IsInteractable()) return;
            Pulse(e, hoverAmplitude, hoverSeconds);
            if (menu != null) menu.PlayHover();
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (button != null && !button.IsInteractable()) return;
            Pulse(e, pressAmplitude, pressSeconds);
        }

        static void Pulse(PointerEventData e, float amp, float seconds)
        {
            var tracked = e as TrackedDeviceEventData;
            var interactor = tracked != null ? tracked.interactor as IXRInteractor : null;
            if (interactor != null) Feedback.Haptic(interactor, amp, seconds);
            else Feedback.Haptic(HapticHand.Both, amp * 0.6f, seconds);
        }
    }
}
