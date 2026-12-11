using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplintIt.Tests
{
    public class PlayerHandTests
    {
        static PlayerHandPoseLibrary Lib => PlayerHandPoseLibrary.Defaults;

        [Test]
        public void RuleLookup_ByItemName()
        {
            Assert.AreEqual(GripStyle.Power, Lib.FindRule("Branch", "Item_Branch", ItemRole.RigidSupport).style);
            Assert.AreEqual(GripStyle.Power, Lib.FindRule("Rolled magazine", "Item_Magazine", ItemRole.RigidSupport).style);
            Assert.AreEqual(GripStyle.Power, Lib.FindRule("Water bottle", "Item_WaterBottle", ItemRole.Distractor).style);
            Assert.AreEqual(GripStyle.Edge, Lib.FindRule("Plank", "Item_Plank", ItemRole.RigidSupport).style);
            Assert.AreEqual(GripStyle.Edge, Lib.FindRule("Phone", "Item_Phone", ItemRole.Distractor).style);
            Assert.AreEqual(GripStyle.Pinch, Lib.FindRule("Scarf", "Item_Scarf", ItemRole.Strap).style);
            Assert.AreEqual(GripStyle.Pinch, Lib.FindRule("Shoelace", "Item_Shoelace", ItemRole.Strap).style);
            Assert.AreEqual(GripStyle.Pinch, Lib.FindRule("Tow strap", "Item_TowStrap", ItemRole.Strap).style);
            Assert.AreEqual(GripStyle.Scoop, Lib.FindRule("Jacket", "Item_Jacket", ItemRole.Padding).style);
            Assert.AreEqual(GripStyle.Scoop, Lib.FindRule("T-shirt", "Item_TShirt", ItemRole.Padding).style);
            Assert.AreEqual(GripStyle.Edge, Lib.FindRule("Car jack", "Item_Jack", ItemRole.Distractor).style, "'jack' must not be taken for 'jacket'");
        }

        [Test]
        public void RuleLookup_FallsBackToRoleThenAuto()
        {
            Assert.AreEqual(GripStyle.Pinch, Lib.FindRule("Mystery thing", "Item_X", ItemRole.Strap).style);
            Assert.AreEqual(GripStyle.Scoop, Lib.FindRule("Quilt", "Item_Quilt", ItemRole.Padding).style);
            Assert.AreEqual(GripStyle.Power, Lib.FindRule("Crutch", "Item_Crutch", ItemRole.RigidSupport).style);
            Assert.AreEqual(GripStyle.Auto, Lib.FindRule("Rock", "Item_Rock", ItemRole.Distractor).style);
            Assert.AreEqual(GripStyle.Auto, Lib.FindRule(null, null, null).style);
        }

        [Test]
        public void PoseLookup_FallsBackToBuiltIns()
        {
            var empty = ScriptableObject.CreateInstance<PlayerHandPoseLibrary>();
            try
            {
                var fist = empty.GetPose("Fist");
                Assert.IsNotNull(fist, "missing poses fall back to the built-in defaults");
                Assert.AreEqual("Fist", fist.name);
                Assert.IsNotNull(empty.GetPose("DoesNotExist"), "unknown pose falls back to Rest");
                Assert.AreEqual(GripStyle.Pinch, empty.FindRule("Belt", "Item_Belt", ItemRole.Strap).style, "empty rule list uses the defaults");
            }
            finally { Object.Destroy(empty); }
        }

        [Test]
        public void Mirror_IsInvolution_AndKeepsFlexion()
        {
            var q = Quaternion.Euler(30f, 12f, -7f);
            var m = PlayerHandJoints.Mirror(q);
            var back = PlayerHandJoints.Mirror(m);
            Assert.Less(Quaternion.Angle(q, back), 0.01f);
            var flex = Quaternion.Euler(40f, 0f, 0f);
            Assert.Less(Quaternion.Angle(flex, PlayerHandJoints.Mirror(flex)), 0.01f, "pure flexion is the same for both hands");
            Assert.AreEqual(PlayerHandJoints.IndexDistal, PlayerHandJoints.IndexOf("R_IndexDistal"));
            Assert.AreEqual(PlayerHandJoints.Wrist, PlayerHandJoints.Parent(PlayerHandJoints.LittleMetacarpal));
        }

        static void AssertNoPenetration(PlayerHandSkeleton sk, GripShape shape, Vector3 wp, Quaternion wr, Quaternion[] d, float tolerance)
        {
            sk.FK(wp, wr, d);
            for (int f = 1; f < 5; f++)
            {
                int start = PlayerHandJoints.FingerStart[f];
                for (int j = start + 1; j < start + 4; j++)
                {
                    Vector3 a = sk.fkPos[j], b = sk.fkPos[j + 1];
                    for (int k = 1; k <= 4; k++)
                    {
                        float dist = shape.Distance(Vector3.Lerp(a, b, k * 0.25f));
                        Assert.Greater(dist, 0.0075f - tolerance, "finger " + f + " joint " + j + " penetrates");
                    }
                }
            }
        }

        [Test]
        public void Solver_PowerGrip_WrapsCylinderWithoutPenetration()
        {
            var sk = PlayerHandSkeleton.CreateProcedural(true);
            var shape = GripShape.Cylinder(new Vector3(0f, -0.04f, 0.06f), Quaternion.Euler(0f, 90f, 0f), 0.025f, 0.22f, true);
            var d = PlayerHandPose.NewIdentity();
            bool ok = PlayerHandGripSolver.Solve(sk, Lib, Lib.FindRule("Branch", "Item_Branch", ItemRole.RigidSupport), shape,
                Vector3.zero, Quaternion.identity, d, out var wp, out var wr, out var used);
            Assert.IsTrue(ok, "grip placement within reach");
            Assert.AreEqual(GripStyle.Power, used);
            AssertNoPenetration(sk, shape, wp, wr, d, 0.002f);
            // fingers actually closed around the branch (not left open)
            Assert.Greater(Quaternion.Angle(Quaternion.identity, d[PlayerHandJoints.MiddleProximal]), 25f);
            // palm sits on the surface: palm skin within a few mm of the cylinder
            Vector3 palmSkin = wp + wr * (sk.palmCenter + sk.palmar * sk.palmSurface);
            Assert.Less(Mathf.Abs(shape.Distance(palmSkin)), 0.012f);
        }

        [Test]
        public void Solver_EdgeAndPinch_NoPenetration()
        {
            var sk = PlayerHandSkeleton.CreateProcedural(false);
            var plank = GripShape.Box(new Vector3(0.0f, -0.05f, 0.08f), Quaternion.Euler(0f, 90f, 0f), new Vector3(0.05f, 0.01f, 0.25f));
            var d = PlayerHandPose.NewIdentity();
            PlayerHandGripSolver.Solve(sk, Lib, Lib.FindRule("Plank", "Item_Plank", ItemRole.RigidSupport), plank,
                Vector3.zero, Quaternion.identity, d, out var wp, out var wr, out _);
            AssertNoPenetration(sk, plank, wp, wr, d, 0.002f);

            var belt = GripShape.Box(new Vector3(0.0f, -0.03f, 0.12f), Quaternion.identity, new Vector3(0.22f, 0.003f, 0.03f));
            PlayerHandGripSolver.Solve(sk, Lib, Lib.FindRule("Belt", "Item_Belt", ItemRole.Strap), belt,
                Vector3.zero, Quaternion.identity, d, out wp, out wr, out var used);
            Assert.AreEqual(GripStyle.Pinch, used);
            AssertNoPenetration(sk, belt, wp, wr, d, 0.002f);
        }

        [Test]
        public void Solver_TooFar_KeepsWrist()
        {
            var sk = PlayerHandSkeleton.CreateProcedural(true);
            var far = GripShape.Sphere(new Vector3(0f, 0f, 3f), 0.05f);
            var d = PlayerHandPose.NewIdentity();
            bool ok = PlayerHandGripSolver.Solve(sk, Lib, Lib.FindRule("Ball", "Item_Ball", ItemRole.Distractor), far,
                Vector3.zero, Quaternion.identity, d, out var wp, out var wr, out _);
            Assert.IsFalse(ok);
            Assert.AreEqual(Vector3.zero, wp);
            Assert.AreEqual(Quaternion.identity, wr);
        }

        [UnityTest]
        public IEnumerator Bootstrap_NoXROrigin_IsNoOp()
        {
            var go = new GameObject("Left Controller");     // a controller-looking object without an XR Origin
            yield return null;
            int n = PlayerHandsBootstrap.AttachAll();
            Assert.AreEqual(0, n);
            Assert.AreEqual(0, Object.FindObjectsByType<PlayerHandRig>().Length);
            Assert.AreEqual(0, Object.FindObjectsByType<PlayerHand>().Length);
            Object.Destroy(go);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Bootstrap_Disabled_IsNoOp()
        {
            bool was = PlayerHandsBootstrap.Enabled;
            PlayerHandsBootstrap.Enabled = false;
            try
            {
                Assert.AreEqual(0, PlayerHandsBootstrap.AttachAll());
            }
            finally { PlayerHandsBootstrap.Enabled = was; }
            yield return null;
        }
    }
}
