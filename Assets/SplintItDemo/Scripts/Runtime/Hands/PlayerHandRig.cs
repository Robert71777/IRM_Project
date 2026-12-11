using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace SplintIt
{
    /// <summary>Added to an XR Origin by <see cref="PlayerHandsBootstrap"/>: spawns the two player hands under the
    /// Camera Offset, hides the controller models, and routes the controllers' select events (Near-Far /
    /// Direct / Ray interactors) to the hands' grip logic. Removing the component restores everything.</summary>
    [DisallowMultipleComponent]
    public class PlayerHandRig : MonoBehaviour
    {
        public PlayerHand Left { get; private set; }
        public PlayerHand Right { get; private set; }

        class Hooked
        {
            public XRBaseInteractor interactor;
            public UnityAction<SelectEnterEventArgs> enter;
            public UnityAction<SelectExitEventArgs> exit;
        }

        readonly List<Hooked> hooks = new List<Hooked>();
        readonly List<Renderer> hidden = new List<Renderer>();

        /// <summary>Attaches hands to an origin (no-op if already attached or prefabs are missing).</summary>
        public static PlayerHandRig Attach(XROrigin origin, GameObject leftPrefab, GameObject rightPrefab)
        {
            if (origin == null || leftPrefab == null || rightPrefab == null) return null;
            var existing = origin.GetComponent<PlayerHandRig>();
            if (existing != null) return existing;
            var rig = origin.gameObject.AddComponent<PlayerHandRig>();
            rig.Build(origin, leftPrefab, rightPrefab);
            return rig;
        }

        void Build(XROrigin origin, GameObject leftPrefab, GameObject rightPrefab)
        {
            Transform space = origin.CameraFloorOffsetObject != null ? origin.CameraFloorOffsetObject.transform : origin.transform;
            Transform lc = FindController(origin.transform, true);
            Transform rc = FindController(origin.transform, false);
            Left = Spawn(leftPrefab, space, lc, true);
            Right = Spawn(rightPrefab, space, rc, false);
        }

        PlayerHand Spawn(GameObject prefab, Transform space, Transform controller, bool left)
        {
            var go = Instantiate(prefab, space, false);
            go.name = left ? "PlayerHand_Left" : "PlayerHand_Right";
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            var hand = go.GetComponent<PlayerHand>();
            if (hand == null) { Destroy(go); return null; }
            hand.isLeft = left;
            XRPokeInteractor poke = controller != null ? controller.GetComponentInChildren<XRPokeInteractor>(true) : null;
            hand.Setup(space, controller, poke);
            if (controller != null)
            {
                HideControllerModel(controller);
                HookInteractors(controller, hand);
            }
            return hand;
        }

        /// <summary>Starter Assets naming ("Left Controller" / "Right Controller"), else the controller-level parent
        /// of an interactor with that handedness.</summary>
        public static Transform FindController(Transform root, bool left)
        {
            string want = left ? "Left Controller" : "Right Controller";
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++) if (all[i].name == want) return all[i];
            var interactors = root.GetComponentsInChildren<XRBaseInputInteractor>(true);
            foreach (var it in interactors)
            {
                if (it.handedness != (left ? InteractorHandedness.Left : InteractorHandedness.Right)) continue;
                var t = it.transform;
                while (t.parent != null && t.parent != root && t.parent.GetComponent<XROrigin>() == null
                       && t.parent.name.IndexOf("Camera Offset", System.StringComparison.OrdinalIgnoreCase) < 0) t = t.parent;
                return t;
            }
            return null;
        }

        void HideControllerModel(Transform controller)
        {
            foreach (var r in controller.GetComponentsInChildren<Renderer>(true))
            {
                if (r is LineRenderer || r is TrailRenderer || r is ParticleSystemRenderer) continue;
                if (!IsControllerModel(r.transform, controller)) continue;
                if (!r.enabled) continue;
                r.enabled = false;
                hidden.Add(r);
            }
        }

        static bool IsControllerModel(Transform t, Transform controller)
        {
            for (; t != null && t != controller; t = t.parent)
            {
                string n = t.name;
                if (n.IndexOf("Controller Visual", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (n.IndexOf("UniversalController", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (n.StartsWith("XR Controller", System.StringComparison.OrdinalIgnoreCase)) return true;
                if (n.IndexOf("ControllerModel", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        void HookInteractors(Transform controller, PlayerHand hand)
        {
            foreach (var it in controller.GetComponentsInChildren<XRBaseInteractor>(true))
            {
                if (it is XRPokeInteractor || it is XRSocketInteractor) continue;
                var h = new Hooked { interactor = it };
                var captured = it;
                h.enter = args =>
                {
                    var g = args.interactableObject as XRGrabInteractable;
                    if (g != null) hand.BeginHold(g, captured);
                };
                h.exit = args =>
                {
                    var g = args.interactableObject as XRGrabInteractable;
                    if (g != null) hand.EndHold(g);
                };
                it.selectEntered.AddListener(h.enter);
                it.selectExited.AddListener(h.exit);
                hooks.Add(h);
            }
        }

        void OnDestroy()
        {
            foreach (var h in hooks)
            {
                if (h.interactor == null) continue;
                h.interactor.selectEntered.RemoveListener(h.enter);
                h.interactor.selectExited.RemoveListener(h.exit);
            }
            hooks.Clear();
            foreach (var r in hidden) if (r != null) r.enabled = true;
            hidden.Clear();
            if (Left != null) Destroy(Left.gameObject);
            if (Right != null) Destroy(Right.gameObject);
        }
    }

    /// <summary>Attaches the player hands to every XR Origin in every loaded scene (game scenes, tutorial, menu)
    /// without touching scene files. Prefabs: Resources/PlayerHands/PlayerHand_Left / PlayerHand_Right.
    /// No XR Origin or no prefabs: does nothing.</summary>
    public static class PlayerHandsBootstrap
    {
        public const string LeftPrefabPath = "PlayerHands/PlayerHand_Left";
        public const string RightPrefabPath = "PlayerHands/PlayerHand_Right";

        /// <summary>Global switch (e.g. tests or a settings toggle).</summary>
        public static bool Enabled = true;

        static GameObject leftPrefab, rightPrefab;
        static bool prefabsTried;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            leftPrefab = rightPrefab = null;
            prefabsTried = false;
            Enabled = true;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            AttachAll();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) { AttachAll(); }

        /// <summary>Attaches hands to all XR Origins lacking them. Returns how many origins got hands.</summary>
        public static int AttachAll()
        {
            if (!Enabled) return 0;
            var origins = Object.FindObjectsByType<XROrigin>();
            if (origins == null || origins.Length == 0) return 0;
            if (!LoadPrefabs()) return 0;
            int n = 0;
            foreach (var o in origins)
            {
                if (o == null || o.GetComponent<PlayerHandRig>() != null) continue;
                if (PlayerHandRig.Attach(o, leftPrefab, rightPrefab) != null) n++;
            }
            return n;
        }

        static bool LoadPrefabs()
        {
            if (!prefabsTried)
            {
                prefabsTried = true;
                leftPrefab = Resources.Load<GameObject>(LeftPrefabPath);
                rightPrefab = Resources.Load<GameObject>(RightPrefabPath);
                if (leftPrefab == null || rightPrefab == null)
                    Debug.LogWarning("[PlayerHands] hand prefabs not found in Resources/PlayerHands (run SplintIt > Hands > Build Player Hand Prefabs).");
            }
            return leftPrefab != null && rightPrefab != null;
        }
    }
}
