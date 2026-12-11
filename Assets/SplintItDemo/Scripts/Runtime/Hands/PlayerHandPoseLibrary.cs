using System;
using System.Collections.Generic;
using UnityEngine;

namespace SplintIt
{
    /// <summary>How the hand takes hold of an item.</summary>
    public enum GripStyle
    {
        Auto,       // decided from the collider shape
        Power,      // cylinder power grip (branch, rolled magazine, bottle)
        Edge,       // board / phone: palm on an edge or face, thumb over, fingers wrap (picks Flat when palm faces the broad face)
        Flat,       // palm flat on the broad face, fingers hook over the far edge
        Pinch,      // thumb + index pinch on a thin band (straps, cord)
        Scoop,      // soft garment: like Edge, cupped start pose, fingers sink a little
        Sphere,     // ball
        Fixed       // authored hand pose relative to the item (captured with the pose-authoring helper)
    }

    /// <summary>Primitive the procedural solver closes the fingers onto.</summary>
    public enum GripPrimitive { FromCollider, Cylinder, Box, Sphere }

    /// <summary>A whole-hand pose: per joint local rotation offset from the bind (rest) pose, authored for the
    /// LEFT hand (the right hand uses PlayerHandJoints.Mirror). Identity = bind pose.</summary>
    [Serializable]
    public class PlayerHandPose
    {
        public string name = "Pose";
        public Quaternion[] deltas = NewIdentity();

        public static Quaternion[] NewIdentity()
        {
            var d = new Quaternion[PlayerHandJoints.Count];
            for (int i = 0; i < d.Length; i++) d[i] = Quaternion.identity;
            return d;
        }

        public Quaternion Get(int joint, bool left)
        {
            if (deltas == null || joint < 0 || joint >= deltas.Length) return Quaternion.identity;
            var q = deltas[joint];
            if (q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f) q = Quaternion.identity;
            return left ? q : PlayerHandJoints.Mirror(q);
        }
    }

    /// <summary>One item -> grip mapping. Matched by keyword (item display name or GameObject name, case
    /// insensitive, '|' separated), then by role.</summary>
    [Serializable]
    public class PlayerHandGripRule
    {
        public string name = "Rule";
        [Tooltip("'|' separated, case-insensitive substrings of the item's display name / GameObject name. Empty = role only.")]
        public string keywords = "";
        public bool matchRole;
        public ItemRole role = ItemRole.Distractor;
        public GripStyle style = GripStyle.Auto;
        public GripPrimitive primitive = GripPrimitive.FromCollider;
        [Tooltip("Pose the fingers start from (open) and close toward until they touch the item.")]
        public string openPose = "Open";
        public string closedPose = "Fist";
        [Tooltip("Metres the fingers may sink into soft items (garments).")]
        public float softness;
        [Tooltip("Power grip: angle between the item axis and the knuckle line (degrees).")]
        public float axisTilt = 12f;
        [Tooltip("Extra gap between palm skin and the item surface (metres).")]
        public float palmGap = 0.002f;
        [Tooltip("Power grip: shift of the item axis toward the fingers (metres).")]
        public float gripForward = 0.028f;

        [Header("Fixed (authored) pose, item-local")]
        public bool capturedOnLeft = true;
        public Vector3 wristPosition;
        public Quaternion wristRotation = Quaternion.identity;
        public PlayerHandPose fixedPose = new PlayerHandPose();

        public bool Matches(string a, string b)
        {
            if (string.IsNullOrEmpty(keywords)) return false;
            int start = 0;
            while (start <= keywords.Length)
            {
                int bar = keywords.IndexOf('|', start);
                int end = bar < 0 ? keywords.Length : bar;
                int len = end - start;
                if (len > 0)
                {
                    if (Contains(a, start, len) || Contains(b, start, len)) return true;
                }
                if (bar < 0) break;
                start = bar + 1;
            }
            return false;
        }

        bool Contains(string s, int kwStart, int kwLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length < kwLen) return false;
            // ordinal ignore-case substring search without allocating the keyword substring
            for (int i = 0; i + kwLen <= s.Length; i++)
            {
                if (string.Compare(s, i, keywords, kwStart, kwLen, StringComparison.OrdinalIgnoreCase) == 0) return true;
            }
            return false;
        }
    }

    /// <summary>Data for the player's hands: named poses (controller curl, poke, pinch, grip open/closed) and
    /// the item -> grip rules. Loaded from Resources/PlayerHands/PlayerHandPoses. Every lookup falls back to
    /// built-in defaults, so a missing / partial asset still gives sensible hands.</summary>
    [CreateAssetMenu(menuName = "SplintIt/Player Hand Pose Library", fileName = "PlayerHandPoses")]
    public class PlayerHandPoseLibrary : ScriptableObject
    {
        public const string ResourcePath = "PlayerHands/PlayerHandPoses";

        /// <summary>Bumped when the built-in poses / rules change; the prefab builder refreshes older assets
        /// (authored Fixed rules are kept).</summary>
        public const int CurrentDefaultsVersion = 2;
        public int defaultsVersion;

        public List<PlayerHandPose> poses = new List<PlayerHandPose>();
        public List<PlayerHandGripRule> rules = new List<PlayerHandGripRule>();

        [NonSerialized] Dictionary<string, PlayerHandPose> lookup;
        [NonSerialized] static PlayerHandPoseLibrary defaults;
        [NonSerialized] static PlayerHandPoseLibrary loaded;
        [NonSerialized] static bool loadTried;

        /// <summary>The project library (Resources), or the built-in defaults when there is none.</summary>
        public static PlayerHandPoseLibrary Active
        {
            get
            {
                if (!loadTried)
                {
                    loadTried = true;
                    loaded = Resources.Load<PlayerHandPoseLibrary>(ResourcePath);
                }
                return loaded != null ? loaded : Defaults;
            }
        }

        public static PlayerHandPoseLibrary Defaults
        {
            get
            {
                if (defaults == null)
                {
                    defaults = CreateInstance<PlayerHandPoseLibrary>();
                    defaults.name = "PlayerHandPoses (built-in)";
                    defaults.hideFlags = HideFlags.DontSave;
                    defaults.ResetToDefaults();
                }
                return defaults;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { loaded = null; loadTried = false; }

        public void InvalidateLookup() { lookup = null; }

        /// <summary>Named pose; falls back to the built-in pose of that name, then the bind pose.</summary>
        public PlayerHandPose GetPose(string poseName)
        {
            if (lookup == null)
            {
                lookup = new Dictionary<string, PlayerHandPose>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in poses)
                    if (p != null && !string.IsNullOrEmpty(p.name) && p.deltas != null && p.deltas.Length == PlayerHandJoints.Count)
                        lookup[p.name] = p;
            }
            if (!string.IsNullOrEmpty(poseName) && lookup.TryGetValue(poseName, out var found)) return found;
            if (this != Defaults) return Defaults.GetPose(poseName);
            if (lookup.TryGetValue("Rest", out var rest)) return rest;
            return null;
        }

        /// <summary>Grip rule for an item: keyword match first, then role, then the generic Auto rule.</summary>
        public PlayerHandGripRule FindRule(string displayName, string objectName, ItemRole? role)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                var r = rules[i];
                if (r != null && r.Matches(displayName, objectName)) return r;
            }
            if (role.HasValue)
            {
                for (int i = 0; i < rules.Count; i++)
                {
                    var r = rules[i];
                    if (r != null && r.matchRole && string.IsNullOrEmpty(r.keywords) && r.role == role.Value) return r;
                }
            }
            if (this != Defaults) return Defaults.FindRule(displayName, objectName, role);
            return AutoRule;
        }

        static PlayerHandGripRule autoRule;
        public static PlayerHandGripRule AutoRule
        {
            get
            {
                if (autoRule == null) autoRule = new PlayerHandGripRule { name = "Auto", style = GripStyle.Auto, openPose = "Open", closedPose = "Fist" };
                return autoRule;
            }
        }

        // ------------------------------------------------------------------ defaults

        /// <summary>Rebuilds the built-in poses and rules (also used by the editor "Reset to defaults").</summary>
        public void ResetToDefaults()
        {
            poses = BuildDefaultPoses();
            rules = BuildDefaultRules();
            defaultsVersion = CurrentDefaultsVersion;
            lookup = null;
        }

        /// <summary>Refreshes built-in poses / rules to the current defaults, keeping authored (Fixed) rules on top.</summary>
        public void UpgradeDefaults()
        {
            var authored = new List<PlayerHandGripRule>();
            foreach (var r in rules) if (r != null && r.style == GripStyle.Fixed) authored.Add(r);
            ResetToDefaults();
            rules.InsertRange(0, authored);
        }

        static PlayerHandGripRule Rule(string name, string kw, GripStyle style, GripPrimitive prim, string open, string closed,
            float softness = 0f, float tilt = 12f, float fwd = 0.028f)
        {
            return new PlayerHandGripRule
            {
                name = name, keywords = kw, style = style, primitive = prim, openPose = open, closedPose = closed,
                softness = softness, axisTilt = tilt, gripForward = fwd
            };
        }

        static PlayerHandGripRule RoleRule(ItemRole role, GripStyle style, string open, string closed, float softness = 0f)
        {
            var r = Rule("Role " + role, "", style, GripPrimitive.FromCollider, open, closed, softness);
            r.matchRole = true;
            r.role = role;
            return r;
        }

        public static List<PlayerHandGripRule> BuildDefaultRules()
        {
            return new List<PlayerHandGripRule>
            {
                Rule("Folded garment (soft scoop)", "jacket|shirt|towel|sweater|hoodie|blanket|cloth|fleece|coat|pad", GripStyle.Scoop, GripPrimitive.Box, "Cup", "Fist", 0.004f),
                Rule("Long support (power grip)", "branch|stick|magazine|newspaper|pole|rolled|umbrella|log|bat|twig", GripStyle.Power, GripPrimitive.FromCollider, "Open", "Fist", 0f, 14f, 0.030f),
                Rule("Bottle / cup (power grip)", "bottle|flask|thermos|can|cup|ice cream|cone|torch|flashlight", GripStyle.Power, GripPrimitive.Cylinder, "Open", "Fist", 0f, 4f, 0.026f),
                Rule("Board / phone (thumb over)", "plank|board|phone|book|tablet|ruler|cardboard|splint|frisbee|car jack|keys|card", GripStyle.Edge, GripPrimitive.Box, "Open", "Fist"),
                Rule("Strap / cord (pinch)", "scarf|belt|strap|lace|cord|rope|bandage|tie|sling|ribbon|band", GripStyle.Pinch, GripPrimitive.Box, "PinchOpen", "PinchClosed"),
                Rule("Ball (spherical)", "ball|orange|apple", GripStyle.Sphere, GripPrimitive.Sphere, "Open", "Fist"),
                RoleRule(ItemRole.RigidSupport, GripStyle.Power, "Open", "Fist"),
                RoleRule(ItemRole.Padding, GripStyle.Scoop, "Cup", "Fist", 0.004f),
                RoleRule(ItemRole.Strap, GripStyle.Pinch, "PinchOpen", "PinchClosed"),
            };
        }

        // flexion (about local X) in degrees per joint of a finger: metacarpal, proximal (MCP), intermediate (PIP), distal (DIP)
        static PlayerHandPose Pose(string name)
        {
            return new PlayerHandPose { name = name, deltas = PlayerHandPose.NewIdentity() };
        }

        static void Curl(PlayerHandPose p, int finger, float mcp, float pip, float dip, float spread = 0f)
        {
            int s = PlayerHandJoints.FingerStart[finger];
            if (finger == 0)
            {
                p.deltas[s + 1] = Quaternion.Euler(mcp, spread, 0f);
                p.deltas[s + 2] = Quaternion.Euler(pip, 0f, 0f);
                return;
            }
            p.deltas[s + 1] = Quaternion.Euler(mcp, spread, 0f);
            p.deltas[s + 2] = Quaternion.Euler(pip, 0f, 0f);
            p.deltas[s + 3] = Quaternion.Euler(dip, 0f, 0f);
        }

        /// <summary>Thumb metacarpal: opposition (x = flexion toward the palm, y = abduction, z = roll), then MCP / IP flexion.</summary>
        static void Thumb(PlayerHandPose p, Vector3 meta, float mcp, float ip)
        {
            p.deltas[PlayerHandJoints.ThumbMetacarpal] = Quaternion.Euler(meta);
            p.deltas[PlayerHandJoints.ThumbProximal] = Quaternion.Euler(mcp, 0f, 0f);
            p.deltas[PlayerHandJoints.ThumbDistal] = Quaternion.Euler(ip, 0f, 0f);
        }

        public static List<PlayerHandPose> BuildDefaultPoses()
        {
            var list = new List<PlayerHandPose>();

            var rest = Pose("Rest");                       // natural relaxed hand (controller idle)
            Curl(rest, 1, 8f, 10f, 6f);
            Curl(rest, 2, 12f, 14f, 8f);
            Curl(rest, 3, 16f, 18f, 10f);
            Curl(rest, 4, 20f, 22f, 12f);
            Thumb(rest, new Vector3(4f, 0f, 0f), 6f, 6f);
            list.Add(rest);

            var open = Pose("Open");                       // extended, slightly spread (release / grip start)
            Curl(open, 1, -8f, -6f, -4f, -5f);
            Curl(open, 2, -8f, -6f, -4f, 0f);
            Curl(open, 3, -6f, -6f, -4f, 4f);
            Curl(open, 4, -4f, -6f, -4f, 9f);
            Thumb(open, new Vector3(-6f, -10f, 0f), -6f, -4f);
            list.Add(open);

            var fist = Pose("Fist");                       // fully closed target (fingers stop at contact)
            Curl(fist, 1, 88f, 100f, 70f);
            Curl(fist, 2, 90f, 102f, 70f);
            Curl(fist, 3, 92f, 104f, 70f);
            Curl(fist, 4, 94f, 104f, 68f);
            Thumb(fist, new Vector3(28f, 22f, -30f), 32f, 40f);
            list.Add(fist);

            var gripFist = Pose("ControllerGrip");         // middle/ring/little around a controller handle
            Curl(gripFist, 1, 62f, 72f, 40f);
            Curl(gripFist, 2, 66f, 80f, 46f);
            Curl(gripFist, 3, 70f, 84f, 48f);
            Curl(gripFist, 4, 72f, 84f, 46f);
            Thumb(gripFist, new Vector3(18f, 14f, -18f), 18f, 22f);
            list.Add(gripFist);

            var thumbDown = Pose("ThumbDown");             // thumb resting on the face buttons
            Thumb(thumbDown, new Vector3(16f, 18f, -16f), 14f, 18f);
            list.Add(thumbDown);

            var point = Pose("Point");                     // poke: index straight, others curled, thumb tucked
            Curl(point, 1, -2f, -2f, 0f);
            Curl(point, 2, 80f, 96f, 60f);
            Curl(point, 3, 84f, 98f, 60f);
            Curl(point, 4, 86f, 98f, 58f);
            Thumb(point, new Vector3(20f, 22f, -24f), 22f, 18f);
            list.Add(point);

            var pinchClosed = Pose("PinchClosed");         // thumb tip meets index pad
            Curl(pinchClosed, 1, 40f, 48f, 26f);
            Curl(pinchClosed, 2, 46f, 60f, 34f);
            Curl(pinchClosed, 3, 54f, 66f, 36f);
            Curl(pinchClosed, 4, 60f, 70f, 36f);
            Thumb(pinchClosed, new Vector3(22f, 26f, -26f), 18f, 16f);
            list.Add(pinchClosed);

            var pinchOpen = Pose("PinchOpen");
            Curl(pinchOpen, 1, 14f, 14f, 6f);
            Curl(pinchOpen, 2, 22f, 28f, 16f);
            Curl(pinchOpen, 3, 30f, 36f, 18f);
            Curl(pinchOpen, 4, 36f, 40f, 18f);
            Thumb(pinchOpen, new Vector3(4f, 10f, -8f), 0f, 0f);
            list.Add(pinchOpen);

            var cup = Pose("Cup");                         // soft scoop start
            Curl(cup, 1, 14f, 16f, 8f, -3f);
            Curl(cup, 2, 16f, 18f, 8f);
            Curl(cup, 3, 18f, 18f, 8f, 3f);
            Curl(cup, 4, 20f, 18f, 8f, 6f);
            Thumb(cup, new Vector3(0f, -6f, 0f), 4f, 4f);
            list.Add(cup);

            return list;
        }
    }
}
