using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace SplintIt.Tests
{
    public class PlacementZoneTests
    {
        readonly List<GameObject> created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in created) if (go != null) Object.DestroyImmediate(go);
            created.Clear();
        }

        PlacementZone Zone(ZoneKind kind)
        {
            var go = new GameObject("Zone_" + kind);
            created.Add(go);
            var z = go.AddComponent<PlacementZone>();
            z.kind = kind;
            return z;
        }

        SplintItem Item(ItemRole role)
        {
            var go = new GameObject("Item_" + role);
            created.Add(go);
            var it = go.AddComponent<SplintItem>();
            it.role = role;
            it.lengthAxis = Vector3.forward;
            return it;
        }

        [Test]
        public void Accepts_OnlyMatchingRoles()
        {
            var support = Item(ItemRole.RigidSupport);
            var padding = Item(ItemRole.Padding);
            var strap = Item(ItemRole.Strap);
            var distractor = Item(ItemRole.Distractor);

            var sz = Zone(ZoneKind.Support);
            Assert.IsTrue(sz.Accepts(support));
            Assert.IsFalse(sz.Accepts(padding));
            Assert.IsFalse(sz.Accepts(strap));
            Assert.IsFalse(sz.Accepts(distractor));

            var pz = Zone(ZoneKind.Padding);
            Assert.IsTrue(pz.Accepts(padding));
            Assert.IsFalse(pz.Accepts(support));
            Assert.IsFalse(pz.Accepts(distractor));

            foreach (var k in new[] { ZoneKind.StrapUpper, ZoneKind.StrapLower })
            {
                var s = Zone(k);
                Assert.IsTrue(s.Accepts(strap));
                Assert.IsFalse(s.Accepts(padding));
                Assert.IsFalse(s.Accepts(support));
                Assert.IsFalse(s.Accepts(distractor));
            }

            var prep = Zone(ZoneKind.Prep);
            Assert.IsTrue(prep.Accepts(distractor));
            Assert.IsTrue(prep.Accepts(support));
        }

        [Test]
        public void Contains_RespectsRadiusBoundary()
        {
            var z = Zone(ZoneKind.Support);
            z.radius = 0.22f;
            z.transform.position = new Vector3(1f, 2f, 3f);
            Assert.IsTrue(z.Contains(z.transform.position));
            Assert.IsTrue(z.Contains(z.transform.position + Vector3.right * 0.219f));
            Assert.IsFalse(z.Contains(z.transform.position + Vector3.right * 0.221f));
        }

        [TestCase(0f, true)]
        [TestCase(20f, true)]
        [TestCase(34.9f, true)]
        [TestCase(35.1f, false)]
        [TestCase(60f, false)]
        [TestCase(90f, false)]
        [TestCase(144.9f, false)]
        [TestCase(145.1f, true)]
        [TestCase(180f, true)]
        public void SupportOrientation_ToleranceBoundary(float yaw, bool expected)
        {
            var z = Zone(ZoneKind.Support);
            Assert.AreEqual(35f, z.maxAngle);
            var it = Item(ItemRole.RigidSupport);
            it.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Assert.AreEqual(expected, z.OrientationOk(it));
        }

        [Test]
        public void SupportOrientation_UsesItemLengthAxisAndZoneForward()
        {
            var z = Zone(ZoneKind.Support);
            z.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            var it = Item(ItemRole.RigidSupport);
            it.lengthAxis = Vector3.right;
            Assert.IsTrue(z.OrientationOk(it));
            it.lengthAxis = Vector3.forward;
            Assert.IsFalse(z.OrientationOk(it));
        }

        [Test]
        public void NonSupportZones_IgnoreOrientation()
        {
            var it = Item(ItemRole.Strap);
            it.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            foreach (var k in new[] { ZoneKind.Padding, ZoneKind.StrapUpper, ZoneKind.StrapLower, ZoneKind.Prep })
                Assert.IsTrue(Zone(k).OrientationOk(it), k.ToString());
        }

        [Test]
        public void OccupyAndRemove_TrackOccupant()
        {
            var z = Zone(ZoneKind.Padding);
            var it = Item(ItemRole.Padding);
            z.Occupy(it);
            Assert.AreSame(it, z.Occupant);
            Assert.AreSame(z, it.CurrentZone);
            z.Remove(it);
            Assert.IsNull(z.Occupant);
            Assert.IsNull(it.CurrentZone);
        }
    }
}
