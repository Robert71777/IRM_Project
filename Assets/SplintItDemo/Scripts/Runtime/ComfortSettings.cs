using Unity.XR.CoreUtils;
using UnityEngine;

namespace SplintIt
{
    /// <summary>Seated/standing toggle, a manual height offset, eye-height calibration and recentring, stored
    /// locally through SaveSystem. DemoFlow calls ToggleSeated/AdjustHeight/Recenter/CalibrateEyeHeight and
    /// shows Describe() on the pause-menu button label.
    ///
    /// The offset is applied ON TOP of what the XR Origin itself wants for the camera floor offset (0 m in Floor
    /// tracking mode, CameraYOffset in Device mode / the XR Device Simulator). It is never captured once at Awake:
    /// XROrigin rewrites the floor-offset object when the tracking origin mode is applied (after Awake, and again
    /// on every tracking-origin change), which used to drop saved seated/height preferences and made the first
    /// press jump ~1.1 m. LateUpdate re-applies the offset whenever XROrigin resets it.
    ///
    /// The rig root is not moved vertically on purpose: the XRI Starter Assets rig can carry a CharacterController
    /// + gravity, which would pull a raised origin straight back to the floor.</summary>
    [DefaultExecutionOrder(100)]
    public class ComfortSettings : MonoBehaviour
    {
        [Tooltip("Extra floor height added in seated mode so a seated player reaches the arm and tables.")]
        public float seatedBoost = 0.35f;
        public float minOffset = -0.4f;
        public float maxOffset = 0.8f;
        [Tooltip("Eye height CalibrateEyeHeight() aims for (an average standing adult).")]
        public float targetEyeHeight = 1.6f;

        XROrigin origin;
        Transform offsetObject;
        bool hasAnchor;
        Vector3 anchorPosition;
        Vector3 anchorForward = Vector3.forward;

        void Awake()
        {
            origin = FindFirstObjectByType<XROrigin>();
            if (origin != null)
                offsetObject = origin.CameraFloorOffsetObject != null ? origin.CameraFloorOffsetObject.transform : null;
            SaveSystem.Load();
        }

        void Start()
        {
            // The authored play spot: where the rig stands and faces when the scene starts.
            if (origin != null)
            {
                Transform root = origin.Origin != null ? origin.Origin.transform : origin.transform;
                anchorPosition = root.position;
                Vector3 f = Vector3.ProjectOnPlane(root.forward, Vector3.up);
                anchorForward = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
                hasAnchor = true;
            }
            Apply();
        }

        void LateUpdate()
        {
            if (offsetObject == null) return;
            float want = BaseHeight() + Extra;
            if (Mathf.Abs(offsetObject.localPosition.y - want) > 0.0005f) Apply();
        }

        public bool Seated
        {
            get => SaveSystem.Data.seated;
            private set => SaveSystem.Data.seated = value;
        }

        public float HeightOffset
        {
            get => SaveSystem.Data.heightOffset;
            private set => SaveSystem.Data.heightOffset = Mathf.Clamp(value, minOffset, maxOffset);
        }

        float Extra => HeightOffset + (Seated ? seatedBoost : 0f);

        public void ToggleSeated()
        {
            Seated = !Seated;
            Apply();
            SaveSystem.SavePreferences();
        }

        public void AdjustHeight(float delta)
        {
            HeightOffset = HeightOffset + delta;
            Apply();
            SaveSystem.SavePreferences();
        }

        /// <summary>Turn and move the rig so the player's head is back on the authored play spot, facing the
        /// patient. Height is kept (only X/Z move). Safe to call any time; used at the start of every round.</summary>
        public void Recenter()
        {
            if (origin == null || origin.Camera == null || !hasAnchor) return;
            Transform cam = origin.Camera.transform;
            origin.MatchOriginUpCameraForward(Vector3.up, anchorForward);
            Vector3 target = new Vector3(anchorPosition.x, cam.position.y, anchorPosition.z);
            origin.MoveCameraToWorldLocation(target);
            Physics.SyncTransforms();   // keep a CharacterController on the rig in step with the teleport
        }

        /// <summary>"Stand (or sit) naturally and press": sets the height offset so the current pose gives a
        /// standard eye height. Works for seated players without toggling Seated.</summary>
        public void CalibrateEyeHeight()
        {
            if (origin == null || origin.Camera == null) return;
            Transform root = origin.Origin != null ? origin.Origin.transform : origin.transform;
            float eye = origin.Camera.transform.position.y - root.position.y;
            float raw = eye - Extra;                            // what the headset alone reports
            HeightOffset = targetEyeHeight - raw - (Seated ? seatedBoost : 0f);
            Apply();
            SaveSystem.SavePreferences();
        }

        /// <summary>Button label text: current mode + offset in centimetres.</summary>
        public string Describe()
        {
            int cm = Mathf.RoundToInt(HeightOffset * 100f);
            string sign = cm >= 0 ? "+" : "";
            return (Seated ? "Seated" : "Standing") + "  (" + sign + cm + " cm)";
        }

        /// <summary>What XROrigin itself puts on the floor-offset object for the current tracking mode.</summary>
        float BaseHeight()
        {
            if (origin == null) return 0f;
            return origin.CurrentTrackingOriginMode == UnityEngine.XR.TrackingOriginModeFlags.Floor ? 0f : origin.CameraYOffset;
        }

        void Apply()
        {
            if (origin == null) return;
            if (offsetObject == null && origin.CameraFloorOffsetObject != null) offsetObject = origin.CameraFloorOffsetObject.transform;
            if (offsetObject == null) return;
            var p = offsetObject.localPosition;
            offsetObject.localPosition = new Vector3(p.x, BaseHeight() + Extra, p.z);
        }
    }
}
