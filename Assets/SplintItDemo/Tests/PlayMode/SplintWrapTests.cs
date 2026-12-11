using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplintIt.Tests
{
    /// <summary>The bending wrap is cosmetic: it must degrade gracefully without an arm and never touch game state.</summary>
    public class SplintWrapTests
    {
        GameObject root;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            if (root != null) Object.Destroy(root);
            root = null;
        }

        class Rig
        {
            public SplintItem item;
            public SplintWrap wrap;
            public BoxCollider mainCollider;
            public Renderer model;
        }

        Rig MakeStrap(Transform parent, SplintWrap.Shape shape, float width, float thickness, float turns, SplintWrap.Fastener fastener, float tubeRadius = 0.004f)
        {
            var r = MakeStrap(parent, shape);
            r.wrap.width = width;
            r.wrap.thickness = thickness;
            r.wrap.turns = turns;
            r.wrap.fastener = fastener;
            r.wrap.tubeRadius = tubeRadius;
            return r;
        }

        Rig MakeStrap(Transform parent, SplintWrap.Shape shape)
        {
            var go = new GameObject("Strap");
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            var r = new Rig();
            r.mainCollider = go.AddComponent<BoxCollider>();
            r.mainCollider.size = new Vector3(0.45f, 0.03f, 0.06f);

            var model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            model.name = "Model";
            Object.DestroyImmediate(model.GetComponent<Collider>());
            model.transform.SetParent(go.transform, false);
            model.transform.localScale = new Vector3(0.45f, 0.01f, 0.05f);
            r.model = model.GetComponent<Renderer>();

            var colGo = new GameObject("WrappedCollider");
            colGo.transform.SetParent(go.transform, false);
            var wrapped = colGo.AddComponent<BoxCollider>();
            wrapped.enabled = false;

            r.item = go.AddComponent<SplintItem>();
            go.GetComponent<Rigidbody>().useGravity = false;
            r.item.role = shape == SplintWrap.Shape.Sheet ? ItemRole.Padding : ItemRole.Strap;
            r.item.looseRenderers = new[] { r.model };

            r.wrap = go.AddComponent<SplintWrap>();
            r.wrap.shape = shape;
            r.wrap.width = 0.04f;
            r.wrap.thickness = 0.008f;
            r.wrap.turns = 1.25f;
            r.wrap.fastener = shape == SplintWrap.Shape.Sheet ? SplintWrap.Fastener.None : SplintWrap.Fastener.Buckle;
            r.wrap.wrappedCollider = wrapped;
            go.SetActive(true);
            return r;
        }

        static PlacementZone MakeZone(Transform parent, ZoneKind kind, Vector3 localPos)
        {
            var go = new GameObject("Zone_" + kind);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var z = go.AddComponent<PlacementZone>();
            z.kind = kind;
            z.radius = 0.13f;
            return z;
        }

        ForearmFrame MakeArm(Transform parent)
        {
            var arm = new GameObject("Arm");
            arm.transform.SetParent(parent, false);
            arm.transform.position = new Vector3(0f, 1f, 0f);
            var elbow = new GameObject("Elbow").transform;
            elbow.SetParent(arm.transform, false);
            elbow.localPosition = new Vector3(0f, 0f, -0.15f);
            var wrist = new GameObject("Wrist").transform;
            wrist.SetParent(arm.transform, false);
            wrist.localPosition = new Vector3(0f, 0f, 0.15f);
            var cap = arm.AddComponent<CapsuleCollider>();
            cap.direction = 2;
            cap.radius = 0.04f;
            cap.height = 0.3f;
            var f = arm.AddComponent<ForearmFrame>();
            f.elbow = elbow;
            f.wrist = wrist;
            f.radiusSource = cap;
            return f;
        }

        [Test]
        public void Begin_WithoutArm_ReturnsFalse_AndKeepsLooseModel()
        {
            root = new GameObject("WrapTestRoot");
            var r = MakeStrap(root.transform, SplintWrap.Shape.Band);
            var zone = MakeZone(root.transform, ZoneKind.StrapUpper, Vector3.zero);
            zone.Occupy(r.item);

            Assert.IsFalse(r.wrap.Begin(zone));
            Assert.IsFalse(r.wrap.Begin(null));
            Assert.IsFalse(r.wrap.IsActive);

            r.item.SetWrapped(true);            // no arm and no fallback band: nothing changes
            Assert.IsFalse(r.item.IsWrapped);
            Assert.IsTrue(r.model.enabled);
            Assert.IsTrue(r.mainCollider.enabled);
            Assert.IsFalse(r.wrap.wrappedCollider.enabled);
        }

        [Test]
        public void SetWrapped_WithoutArm_FallsBackToRigidBand()
        {
            root = new GameObject("WrapTestRoot");
            var r = MakeStrap(root.transform, SplintWrap.Shape.Band);
            var band = new GameObject("WrappedBand");
            band.transform.SetParent(r.item.transform, false);
            r.item.wrappedVisual = band;
            var zone = MakeZone(root.transform, ZoneKind.StrapUpper, Vector3.zero);
            zone.Occupy(r.item);

            r.item.SetWrapped(true);
            Assert.IsTrue(band.activeSelf);
            Assert.IsFalse(r.model.enabled);
            r.item.SetWrapped(false);
            Assert.IsFalse(band.activeSelf);
            Assert.IsTrue(r.model.enabled);
        }

        [UnityTest]
        public IEnumerator Begin_WithArm_BuildsWrap_SwapsCollider_AndCompletes()
        {
            root = new GameObject("WrapTestRoot");
            var arm = MakeArm(root.transform);
            var zone = MakeZone(arm.transform, ZoneKind.StrapUpper, new Vector3(0f, 0.045f, -0.09f));
            var r = MakeStrap(root.transform, SplintWrap.Shape.Band);
            Assert.AreSame(arm, zone.Arm);

            bool completed = false;
            r.item.WrapCompleted += _ => completed = true;
            zone.Occupy(r.item);
            r.item.State = ItemState.PartiallyWrapped;
            r.item.SetWrapped(true);

            Assert.IsTrue(r.wrap.IsActive);
            Assert.IsTrue(r.item.IsWrapped);
            Assert.Greater(r.wrap.VertexCount, 0);
            Assert.IsNotNull(r.wrap.WrapObject);
            Assert.IsTrue(r.wrap.WrapObject.activeSelf);
            Assert.IsFalse(r.model.enabled);
            Assert.IsTrue(r.wrap.wrappedCollider.enabled);
            Assert.IsFalse(r.mainCollider.enabled);
            Assert.AreNotSame(r.item.transform, r.wrap.WrapObject.transform.parent);

            yield return new WaitForSeconds(r.wrap.wrapSeconds + r.wrap.fastenerPopSeconds + 0.2f);
            Assert.IsTrue(completed);
            Assert.IsFalse(r.wrap.IsAnimating);
            Assert.AreEqual(ItemState.PartiallyWrapped, r.item.State);   // cosmetic only: no state change

            r.item.SetWrapped(false);
            Assert.IsFalse(r.wrap.IsActive);
            Assert.IsFalse(r.wrap.WrapObject.activeSelf);
            Assert.IsTrue(r.model.enabled);
            Assert.IsTrue(r.mainCollider.enabled);
            Assert.IsFalse(r.wrap.wrappedCollider.enabled);
        }

        [UnityTest]
        public IEnumerator Wrap_FollowsTheArm()
        {
            root = new GameObject("WrapTestRoot");
            var arm = MakeArm(root.transform);
            var zone = MakeZone(arm.transform, ZoneKind.Padding, new Vector3(0f, 0.115f, 0f));
            var r = MakeStrap(root.transform, SplintWrap.Shape.Sheet);

            zone.Occupy(r.item);
            r.item.State = ItemState.Positioned;
            r.item.transform.SetPositionAndRotation(zone.transform.position, zone.transform.rotation);
            Assert.IsTrue(r.item.AttachToArm(arm));
            r.item.SetWrapped(true);
            Assert.IsTrue(r.wrap.IsActive);
            yield return null;

            arm.transform.SetPositionAndRotation(new Vector3(0.4f, 0.6f, 0.2f), Quaternion.Euler(0f, 90f, -30f));
            yield return null;

            Assert.IsTrue(arm.TryGetFrame(out var o, out var rot, out _));
            Assert.Less(Vector3.Distance(r.wrap.WrapObject.transform.position, o), 1e-4f);
            Assert.Less(Quaternion.Angle(r.wrap.WrapObject.transform.rotation, rot), 0.1f);
            // the item itself rides along, keeping its place on the arm
            Assert.Less(Vector3.Distance(r.item.transform.position, zone.transform.position), 0.002f);
        }

        [Test]
        public void VertexBudgets_StayQuestFriendly()
        {
            root = new GameObject("WrapTestRoot");
            var arm = MakeArm(root.transform);
            var zone = MakeZone(arm.transform, ZoneKind.StrapUpper, new Vector3(0f, 0.045f, -0.09f));
            var pad = MakeZone(arm.transform, ZoneKind.Padding, new Vector3(0f, 0.115f, 0f));
            // the parameters the scene builder uses
            var wraps = new[]
            {
                MakeStrap(root.transform, SplintWrap.Shape.Band, 0.05f, 0.010f, 1.75f, SplintWrap.Fastener.Knot),        // scarf
                MakeStrap(root.transform, SplintWrap.Shape.Band, 0.036f, 0.008f, 1.08f, SplintWrap.Fastener.Buckle),     // belt
                MakeStrap(root.transform, SplintWrap.Shape.Band, 0.048f, 0.006f, 1.25f, SplintWrap.Fastener.CamBuckle),  // tow strap
                MakeStrap(root.transform, SplintWrap.Shape.Tube, 0.012f, 0.0076f, 3f, SplintWrap.Fastener.Bow, 0.0038f), // shoelace
                MakeStrap(root.transform, SplintWrap.Shape.Sheet, 0f, 0.035f, 0f, SplintWrap.Fastener.None),            // padding
            };
            int total = 0;
            var log = new System.Text.StringBuilder("Wrap vertex counts:");
            foreach (var w in wraps)
            {
                Assert.IsTrue(w.wrap.Begin(w.wrap.shape == SplintWrap.Shape.Sheet ? pad : zone));
                Assert.Greater(w.wrap.VertexCount, 1000, w.wrap.shape.ToString());   // dense enough to bend smoothly
                Assert.LessOrEqual(w.wrap.VertexCount, 4000, w.wrap.shape + " " + w.wrap.fastener);
                total += w.wrap.VertexCount;
                log.Append(' ').Append(w.wrap.shape).Append('/').Append(w.wrap.fastener).Append('=').Append(w.wrap.VertexCount);
            }
            Debug.Log(log.Append(" total=").Append(total));
            Assert.LessOrEqual(total, 15000);
        }

        [UnityTest]
        public IEnumerator SecondaryMotion_SettlesAfterTheArmMoves()
        {
            root = new GameObject("WrapTestRoot");
            var arm = MakeArm(root.transform);
            var strapZone = MakeZone(arm.transform, ZoneKind.StrapUpper, new Vector3(0f, 0.045f, -0.09f));
            var padZone = MakeZone(arm.transform, ZoneKind.Padding, new Vector3(0f, 0.115f, 0f));
            var strap = MakeStrap(root.transform, SplintWrap.Shape.Band, 0.05f, 0.010f, 1.75f, SplintWrap.Fastener.Knot);
            var pad = MakeStrap(root.transform, SplintWrap.Shape.Sheet, 0f, 0.03f, 0f, SplintWrap.Fastener.None);
            padZone.Occupy(pad.item);
            pad.item.SetWrapped(true);
            strapZone.Occupy(strap.item);
            strap.item.SetWrapped(true);
            Assert.IsTrue(strap.wrap.IsActive && pad.wrap.IsActive);

            // let the wrap animation finish and the dangling knot tails settle under gravity
            yield return new WaitForSeconds(strap.wrap.wrapSeconds + strap.wrap.fastenerPopSeconds + 1.6f);
            Assert.Less(strap.wrap.SecondaryMotion, 0.01f, "tails settle after wrapping");
            Assert.Less(pad.wrap.SecondaryMotion, 0.01f, "padding settles after draping");

            // jerk the arm sideways and twist it, like the ragdoll collapsing
            float peakStrap = 0f, peakPad = 0f;
            for (int i = 0; i < 8; i++)
            {
                arm.transform.position += new Vector3(0.03f, -0.01f, 0f);
                arm.transform.rotation = Quaternion.Euler(0f, 0f, -5f * (i + 1)) ;
                yield return null;
                peakStrap = Mathf.Max(peakStrap, strap.wrap.SecondaryMotion);
                peakPad = Mathf.Max(peakPad, pad.wrap.SecondaryMotion);
            }
            float until = Time.time + 0.2f;
            while (Time.time < until)
            {
                yield return null;
                peakStrap = Mathf.Max(peakStrap, strap.wrap.SecondaryMotion);
                peakPad = Mathf.Max(peakPad, pad.wrap.SecondaryMotion);
            }
            Assert.Greater(peakStrap, 0.02f, "the knot tails swing when the arm moves");
            Assert.Greater(peakPad, 0.02f, "the padding edges swing when the arm moves");

            yield return new WaitForSeconds(1.5f);
            Debug.Log("Secondary motion peak strap=" + peakStrap + " pad=" + peakPad + "; after 1.5 s strap=" + strap.wrap.SecondaryMotion + " pad=" + pad.wrap.SecondaryMotion);
            Assert.Less(strap.wrap.SecondaryMotion, 0.01f, "tails settle within 1.5 s");
            Assert.Less(pad.wrap.SecondaryMotion, 0.01f, "padding settles within 1.5 s");
            // still attached to the arm
            Assert.IsTrue(arm.TryGetFrame(out var o, out var rot, out _));
            Assert.Less(Vector3.Distance(strap.wrap.WrapObject.transform.position, o), 0.006f);
            Assert.Less(Quaternion.Angle(strap.wrap.WrapObject.transform.rotation, rot), 0.1f);
        }

        [UnityTest]
        public IEnumerator Wrap_FreezesWhilePaused()
        {
            root = new GameObject("WrapTestRoot");
            var arm = MakeArm(root.transform);
            var zone = MakeZone(arm.transform, ZoneKind.StrapLower, new Vector3(0f, 0.045f, 0.09f));
            var r = MakeStrap(root.transform, SplintWrap.Shape.Band, 0.05f, 0.010f, 1.75f, SplintWrap.Fastener.Knot);
            zone.Occupy(r.item);
            r.item.SetWrapped(true);
            yield return null;
            yield return null;

            Time.timeScale = 0f;
            yield return null;          // this frame's deltaTime was computed before the pause
            float t0 = r.wrap.AnimationTime;
            float m0 = r.wrap.SecondaryMotion;
            arm.transform.position += new Vector3(0.05f, 0f, 0f);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(t0, r.wrap.AnimationTime);
            Assert.AreEqual(m0, r.wrap.SecondaryMotion);
            Assert.IsTrue(r.wrap.IsAnimating);
            Time.timeScale = 1f;
            yield return new WaitForSeconds(0.1f);
            Assert.Greater(r.wrap.AnimationTime, t0);
        }

        static GameObject MakeSupport(Transform parent, PlacementZone supportZone)
        {
            var go = new GameObject("Support");
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            var cap = go.AddComponent<CapsuleCollider>();
            cap.direction = 2; cap.radius = 0.026f; cap.height = 0.5f;
            var it = go.AddComponent<SplintItem>();
            go.GetComponent<Rigidbody>().useGravity = false;
            go.GetComponent<Rigidbody>().isKinematic = true;
            it.role = ItemRole.RigidSupport;
            go.SetActive(true);
            go.transform.SetPositionAndRotation(supportZone.transform.position, supportZone.transform.rotation);
            supportZone.Occupy(it);
            it.State = ItemState.Positioned;
            return go;
        }

        [UnityTest]
        public IEnumerator Padding_HugsTheArm_UnderTheSupport_AndStaysOpenUnderneath()
        {
            root = new GameObject("WrapTestRoot");
            var arm = MakeArm(root.transform);                                   // capsule radius 0.04
            var supportZone = MakeZone(arm.transform, ZoneKind.Support, new Vector3(0f, 0.065f, 0f));
            var padZone = MakeZone(arm.transform, ZoneKind.Padding, new Vector3(0f, 0.115f, 0f));
            MakeSupport(root.transform, supportZone);
            var pad = MakeStrap(root.transform, SplintWrap.Shape.Sheet, 0f, 0.035f, 0f, SplintWrap.Fastener.None);   // thick towel
            padZone.Occupy(pad.item);
            pad.item.State = ItemState.Positioned;
            pad.item.SetWrapped(true);
            Assert.IsTrue(pad.wrap.IsActive);
            yield return new WaitForSeconds(pad.wrap.wrapSeconds + 0.6f);   // drape finished, edges settled

            var v = pad.wrap.WrapObject.GetComponent<MeshFilter>().sharedMesh.vertices;
            Assert.IsTrue(arm.TryGetFrame(out _, out _, out float len));
            float maxR = 0f, sideMin = 1f, bottomCount = 0;
            foreach (var p in v)
            {
                float rr = Mathf.Sqrt(p.x * p.x + p.y * p.y);
                float th = Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg;
                maxR = Mathf.Max(maxR, rr);
                if (Mathf.Abs(Mathf.Abs(th) - 90f) < 8f) sideMin = Mathf.Min(sideMin, rr);
                if (Mathf.Abs(th) > 140f) bottomCount++;
                Assert.GreaterOrEqual(rr, 0.04f - 1e-4f, "never inside the arm");
                Assert.That(p.z, Is.InRange(-0.001f, len + 0.001f), "inside elbow and wrist");
            }
            // laid along the arm under the support: no oversized tube around arm + support
            Assert.Less(maxR, 0.04f + 0.03f);   // arm radius + gap + cloth layer + rolled hem + sag
            // on the sides it hugs the arm (gap + one cloth layer)
            Assert.Less(sideMin, 0.04f + 0.006f);
            Assert.AreEqual(0, bottomCount, "the padding must not close into a cylinder underneath");
        }

        [Test]
        public void Strap_StaysInsideThePaddingSpan()
        {
            root = new GameObject("WrapTestRoot");
            var arm = MakeArm(root.transform);
            var padZone = MakeZone(arm.transform, ZoneKind.Padding, new Vector3(0f, 0.115f, 0f));
            // a strap spot right at the wrist end, past the end of the padding
            var strapZone = MakeZone(arm.transform, ZoneKind.StrapLower, new Vector3(0f, 0.045f, 0.14f));
            var pad = MakeStrap(root.transform, SplintWrap.Shape.Sheet, 0f, 0.035f, 0f, SplintWrap.Fastener.None);
            padZone.Occupy(pad.item);
            Assert.IsTrue(pad.wrap.Begin(padZone));
            var lace = MakeStrap(root.transform, SplintWrap.Shape.Tube, 0.012f, 0.0076f, 3f, SplintWrap.Fastener.Bow, 0.0038f);
            strapZone.Occupy(lace.item);
            Assert.IsTrue(lace.wrap.Begin(strapZone));
            Assert.LessOrEqual(lace.wrap.StrapZ + lace.wrap.StrapHalfSpan, pad.wrap.PadZMax);
            Assert.GreaterOrEqual(lace.wrap.StrapZ - lace.wrap.StrapHalfSpan, pad.wrap.PadZMin);
        }

        [Test]
        public void PickingUp_ClearsTheWrap()
        {
            root = new GameObject("WrapTestRoot");
            var arm = MakeArm(root.transform);
            var zone = MakeZone(arm.transform, ZoneKind.StrapLower, new Vector3(0f, 0.045f, 0.09f));
            var r = MakeStrap(root.transform, SplintWrap.Shape.Tube);
            zone.Occupy(r.item);
            r.item.SetWrapped(true);
            Assert.IsTrue(r.wrap.IsActive);

            r.item.ReturnTo(new Vector3(5f, 1f, 0f));   // bumps the placement token like a grab does
            Assert.IsFalse(r.wrap.IsActive);
            Assert.IsTrue(r.model.enabled);
            Assert.IsNull(zone.Occupant);
        }
    }
}
