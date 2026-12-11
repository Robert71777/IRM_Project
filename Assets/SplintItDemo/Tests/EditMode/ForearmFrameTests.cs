using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace SplintIt.Tests
{
    public class ForearmFrameTests
    {
        readonly List<GameObject> created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in created) if (go != null) Object.DestroyImmediate(go);
            created.Clear();
        }

        GameObject New(string name)
        {
            var go = new GameObject(name);
            created.Add(go);
            return go;
        }

        ForearmFrame Arm(Vector3 elbowPos, Vector3 wristPos, out Transform elbow, out Transform wrist)
        {
            var root = New("Arm");
            elbow = new GameObject("Elbow").transform;
            elbow.SetParent(root.transform, false);
            elbow.position = elbowPos;
            wrist = new GameObject("Wrist").transform;
            wrist.SetParent(elbow, false);
            wrist.position = wristPos;
            var f = root.AddComponent<ForearmFrame>();
            f.elbow = elbow;
            f.wrist = wrist;
            return f;
        }

        [Test]
        public void Frame_OriginAtElbow_ForwardAlongForearm_UpNearWorldUp()
        {
            var f = Arm(new Vector3(0f, 1f, 0f), new Vector3(0.1f, 1.02f, 0.28f), out _, out _);
            Assert.IsTrue(f.TryGetFrame(out var o, out var r, out var len));
            Vector3 axis = new Vector3(0.1f, 0.02f, 0.28f);
            Assert.Less(Vector3.Distance(o, new Vector3(0f, 1f, 0f)), 1e-5f);
            Assert.AreEqual(axis.magnitude, len, 1e-5f);
            Assert.Greater(Vector3.Dot(r * Vector3.forward, axis.normalized), 0.9999f);
            Vector3 up = r * Vector3.up;
            Assert.AreEqual(0f, Vector3.Dot(up, axis.normalized), 1e-4f);
            Assert.Greater(Vector3.Dot(up, Vector3.up), 0.99f);
        }

        [Test]
        public void Frame_RollsWithTheBone()
        {
            var f = Arm(Vector3.zero, new Vector3(0f, 0f, 0.3f), out var elbow, out _);
            Assert.IsTrue(f.TryGetFrame(out _, out var r0, out _));   // captures "up" in the bone's space
            Vector3 up0 = r0 * Vector3.up;

            elbow.Rotate(0f, 0f, 90f, Space.Self);                     // twist the forearm around its own axis
            Assert.IsTrue(f.TryGetFrame(out _, out var r1, out _));
            Vector3 up1 = r1 * Vector3.up;

            Assert.AreEqual(90f, Vector3.Angle(up0, up1), 0.5f);
            Assert.Greater(Vector3.Dot(r1 * Vector3.forward, Vector3.forward), 0.9999f);
        }

        [Test]
        public void Frame_FollowsTheElbowWhenTheArmMoves()
        {
            var f = Arm(Vector3.zero, new Vector3(0f, 0f, 0.3f), out var elbow, out _);
            Assert.IsTrue(f.TryGetFrame(out var o0, out var r0, out _));
            Vector3 local = new Vector3(0f, 0.065f, 0.15f);
            Vector3 world0 = o0 + r0 * local;

            elbow.SetPositionAndRotation(new Vector3(0.5f, -0.3f, 0.2f), Quaternion.Euler(70f, 30f, 10f));
            Assert.IsTrue(f.TryGetFrame(out var o1, out var r1, out _));
            Vector3 world1 = o1 + r1 * local;

            // the point keeps its place relative to the elbow bone
            Vector3 inBone0 = Quaternion.Inverse(Quaternion.identity) * (world0 - Vector3.zero);
            Vector3 inBone1 = Quaternion.Inverse(elbow.rotation) * (world1 - elbow.position);
            Assert.Less(Vector3.Distance(inBone0, inBone1), 1e-4f);
        }

        [Test]
        public void Frame_InvalidWithoutBones()
        {
            var go = New("Empty");
            var f = go.AddComponent<ForearmFrame>();
            Assert.IsFalse(f.IsValid);
            Assert.IsFalse(f.TryGetFrame(out _, out _, out _));
        }

        [Test]
        public void FrameRotation_ParallelUpHint_UsesFallback()
        {
            Quaternion q = ForearmFrame.FrameRotation(Vector3.up, Vector3.up, Vector3.forward, Vector3.right);
            Assert.Greater(Vector3.Dot(q * Vector3.forward, Vector3.up), 0.9999f);
            Assert.Greater(Vector3.Dot(q * Vector3.up, Vector3.forward), 0.9999f);
        }

        [Test]
        public void Radius_FromCapsuleCollider_TapersToWrist()
        {
            var f = Arm(Vector3.zero, new Vector3(0f, 0f, 0.3f), out _, out _);
            var capGo = New("Forearm");
            capGo.transform.localScale = new Vector3(0.08f, 0.15f, 0.08f);
            var cap = capGo.AddComponent<CapsuleCollider>();
            cap.direction = 1;
            cap.radius = 0.5f;
            cap.height = 2f;
            f.radiusSource = cap;
            f.elbowScale = 1.1f;
            f.wristScale = 0.8f;

            Assert.AreEqual(0.04f, f.Radius, 1e-5f);
            Assert.AreEqual(0.044f, f.RadiusAt(0f), 1e-5f);
            Assert.AreEqual(0.032f, f.RadiusAt(1f), 1e-5f);
            Assert.AreEqual(0.038f, f.RadiusAt(0.5f), 1e-5f);
            Assert.AreEqual(0.044f, f.RadiusAt(-3f), 1e-5f);   // clamped
        }

        [Test]
        public void Radius_FindsCapsuleUnderElbow_ElseFallback()
        {
            var f = Arm(Vector3.zero, new Vector3(0f, 0f, 0.26f), out var elbow, out _);
            f.fallbackRadius = 0.04f;
            Assert.AreEqual(0.04f, f.Radius, 1e-6f);

            var host = new GameObject("RagdollCollider");
            host.transform.SetParent(elbow, false);
            var cap = host.AddComponent<CapsuleCollider>();
            cap.direction = 2;
            cap.radius = 0.039f;
            cap.height = 0.26f;
            f.Refresh();
            Assert.AreEqual(0.039f, f.Radius, 1e-5f);
        }

        [Test]
        public void SurfaceRadius_WithoutSkinnedMesh_FallsBackToTaperedRadius()
        {
            var f = Arm(Vector3.zero, new Vector3(0f, 0f, 0.3f), out _, out _);
            f.fallbackRadius = 0.04f;
            f.elbowScale = 1.1f;
            f.wristScale = 0.8f;
            Assert.IsFalse(f.HasMeasuredSurface);
            for (int i = 0; i < 8; i++)
            {
                float th = i * Mathf.PI / 4f;
                Assert.AreEqual(f.RadiusAt(0f), f.SurfaceRadius(0f, th), 1e-6f);
                Assert.AreEqual(f.RadiusAt(0.7f), f.SurfaceRadius(0.7f, th), 1e-6f);
            }
        }

        [Test]
        public void TaperedRadius_Interpolates()
        {
            Assert.AreEqual(0.05f, ForearmFrame.TaperedRadius(0.05f, 0.3f, 1f, 1f), 1e-6f);
            Assert.AreEqual(0.045f, ForearmFrame.TaperedRadius(0.05f, 0.5f, 1f, 0.8f), 1e-6f);
        }

        [Test]
        public void FindZone_ReturnsChildZoneOfKind()
        {
            var f = Arm(Vector3.zero, new Vector3(0f, 0f, 0.3f), out _, out _);
            var zGo = new GameObject("Zone_StrapLower");
            zGo.transform.SetParent(f.transform, false);
            var z = zGo.AddComponent<PlacementZone>();
            z.kind = ZoneKind.StrapLower;
            Assert.AreSame(z, f.FindZone(ZoneKind.StrapLower));
            Assert.IsNull(f.FindZone(ZoneKind.Support));
            Assert.AreSame(f, z.Arm);
        }
    }
}
