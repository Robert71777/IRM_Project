using UnityEngine;

namespace SplintIt
{
    /// <summary>The 26 XR Hands / OpenXR joints in XRHandJointID.ToIndex() order (Wrist = 0 ... LittleTip = 25).
    /// Joint frames follow the OpenXR convention used by XRHandSkeletonDriver: +Z along the bone toward the
    /// fingertip, +Y out of the back of the hand / nail. Flexion is therefore a +X rotation for both hands, and a
    /// left-hand local rotation maps to the right hand by mirroring across local X: (x, -y, -z, w).</summary>
    public static class PlayerHandJoints
    {
        public const int Count = 26;
        public const int Wrist = 0, Palm = 1;
        public const int ThumbMetacarpal = 2, ThumbProximal = 3, ThumbDistal = 4, ThumbTip = 5;
        public const int IndexMetacarpal = 6, IndexProximal = 7, IndexIntermediate = 8, IndexDistal = 9, IndexTip = 10;
        public const int MiddleMetacarpal = 11, MiddleProximal = 12, MiddleIntermediate = 13, MiddleDistal = 14, MiddleTip = 15;
        public const int RingMetacarpal = 16, RingProximal = 17, RingIntermediate = 18, RingDistal = 19, RingTip = 20;
        public const int LittleMetacarpal = 21, LittleProximal = 22, LittleIntermediate = 23, LittleDistal = 24, LittleTip = 25;

        /// <summary>First joint (metacarpal) and joint count (incl. tip) per finger: thumb, index, middle, ring, little.</summary>
        public static readonly int[] FingerStart = { 2, 6, 11, 16, 21 };
        public static readonly int[] FingerLength = { 4, 5, 5, 5, 5 };

        static readonly string[] Suffix =
        {
            "Wrist", "Palm",
            "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip",
            "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip",
            "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip",
            "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip",
            "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip",
        };

        public static string JointSuffix(int i) { return Suffix[i]; }
        public static string JointName(int i, bool left) { return (left ? "L_" : "R_") + Suffix[i]; }

        /// <summary>Index of a joint name such as "L_IndexDistal" / "R_IndexDistal" / "IndexDistal"; -1 if unknown.</summary>
        public static int IndexOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            string s = name;
            if (s.Length > 2 && (s[0] == 'L' || s[0] == 'R') && s[1] == '_') s = s.Substring(2);
            for (int i = 0; i < Count; i++) if (Suffix[i] == s) return i;
            return -1;
        }

        /// <summary>Hierarchy parent (-1 for the wrist). Metacarpals and the palm hang off the wrist.</summary>
        public static int Parent(int i)
        {
            if (i <= Wrist) return -1;
            if (i == Palm) return Wrist;
            for (int f = 0; f < 5; f++) if (i == FingerStart[f]) return Wrist;
            return i - 1;
        }

        /// <summary>Finger of a joint (0 thumb .. 4 little), -1 for wrist / palm.</summary>
        public static int FingerOf(int i)
        {
            for (int f = 4; f >= 0; f--) if (i >= FingerStart[f]) return f;
            return -1;
        }

        public static bool IsTip(int i) { int f = FingerOf(i); return f >= 0 && i == FingerStart[f] + FingerLength[f] - 1; }

        /// <summary>Left-hand local rotation -> right-hand local rotation (and back).</summary>
        public static Quaternion Mirror(Quaternion q) { return new Quaternion(q.x, -q.y, -q.z, q.w); }

        /// <summary>Mirrors a pose expressed in some frame across that frame's local X (used for hand-agnostic
        /// item-relative wrist poses).</summary>
        public static Vector3 MirrorX(Vector3 v) { return new Vector3(-v.x, v.y, v.z); }
    }
}
