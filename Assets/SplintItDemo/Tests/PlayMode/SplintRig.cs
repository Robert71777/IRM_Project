using System.Reflection;
using UnityEngine;

namespace SplintIt.Tests
{
    public class SplintRig
    {
        public GameObject root;
        public SplintBuildController controller;
        public RoundTimer timer;
        public PlacementZone prep, support, padding, strapUpper, strapLower;
        public SplintItem branch, jacket, belt, scarf, phone;
        public GameObject supportGhost, paddingGhost, strapUpperGhost, strapLowerGhost;

        public static SplintRig Build()
        {
            var r = new SplintRig();
            r.root = new GameObject("SplintTestRig");
            r.root.SetActive(false);

            r.prep = MakeZone(r.root, ZoneKind.Prep, new Vector3(0f, 1f, 5f), 0.5f, out _);
            r.support = MakeZone(r.root, ZoneKind.Support, new Vector3(0f, 1f, 0f), 0.22f, out r.supportGhost);
            r.padding = MakeZone(r.root, ZoneKind.Padding, new Vector3(1f, 1f, 0f), 0.22f, out r.paddingGhost);
            r.strapUpper = MakeZone(r.root, ZoneKind.StrapUpper, new Vector3(2f, 1f, 0f), 0.22f, out r.strapUpperGhost);
            r.strapLower = MakeZone(r.root, ZoneKind.StrapLower, new Vector3(3f, 1f, 0f), 0.22f, out r.strapLowerGhost);

            r.branch = MakeItem(r.root, "Branch", ItemRole.RigidSupport, new Vector3(10f, 1f, 0f));
            r.jacket = MakeItem(r.root, "Jacket", ItemRole.Padding, new Vector3(10f, 1f, 1f));
            r.belt = MakeItem(r.root, "Belt", ItemRole.Strap, new Vector3(10f, 1f, 2f));
            r.scarf = MakeItem(r.root, "Scarf", ItemRole.Strap, new Vector3(10f, 1f, 3f));
            r.phone = MakeItem(r.root, "Phone", ItemRole.Distractor, new Vector3(10f, 1f, 4f));

            var timerGo = new GameObject("Timer");
            timerGo.transform.SetParent(r.root.transform);
            r.timer = timerGo.AddComponent<RoundTimer>();

            var ctrlGo = new GameObject("Controller");
            ctrlGo.transform.SetParent(r.root.transform);
            r.controller = ctrlGo.AddComponent<SplintBuildController>();
            r.controller.items = new[] { r.branch, r.jacket, r.belt, r.scarf, r.phone };
            r.controller.prepZone = r.prep;
            r.controller.supportZone = r.support;
            r.controller.paddingZone = r.padding;
            r.controller.strapUpperZone = r.strapUpper;
            r.controller.strapLowerZone = r.strapLower;
            r.controller.timer = r.timer;

            r.root.SetActive(true);
            return r;
        }

        static PlacementZone MakeZone(GameObject root, ZoneKind kind, Vector3 pos, float radius, out GameObject ghost)
        {
            var go = new GameObject("Zone_" + kind);
            go.transform.SetParent(root.transform);
            go.transform.position = pos;
            var z = go.AddComponent<PlacementZone>();
            z.kind = kind;
            z.radius = radius;
            ghost = new GameObject("Ghost");
            ghost.transform.SetParent(go.transform);
            z.ghost = ghost;
            return z;
        }

        static SplintItem MakeItem(GameObject root, string name, ItemRole role, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform);
            go.transform.position = pos;
            go.AddComponent<BoxCollider>().size = new Vector3(0.05f, 0.05f, 0.4f);
            var it = go.AddComponent<SplintItem>();
            go.GetComponent<Rigidbody>().useGravity = false;
            it.displayName = name;
            it.role = role;
            it.lengthAxis = Vector3.forward;
            var hint = new GameObject("Hint");
            hint.transform.SetParent(go.transform);
            it.hintMarker = hint;
            return it;
        }

        public void Release(SplintItem item, PlacementZone zone)
        {
            Release(item, zone, item.transform.rotation);
        }

        public void Release(SplintItem item, PlacementZone zone, Quaternion rotation)
        {
            item.transform.SetPositionAndRotation(zone.transform.position, rotation);
            item.Released?.Invoke(item);
        }

        public void SetElapsed(float seconds)
        {
            var f = typeof(RoundTimer).GetField("<Elapsed>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            f.SetValue(timer, seconds);
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
        }
    }
}
