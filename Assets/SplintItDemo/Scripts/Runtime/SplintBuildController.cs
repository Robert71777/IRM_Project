using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SplintIt
{
    /// <summary>The rules of the round. Everything about completion is DERIVED from what is currently in each
    /// zone (see SKILL.md), so picking an item back up is always a safe undo - there are no stored "done" flags.
    /// Loop: SELECT -> POSITION -> PROTECT -> SECURE -> EVALUATE.
    /// Order: support first, then padding, then the two straps. A distractor placed on the prep board or the
    /// arm, or an out-of-order placement, counts as a mistake (with a one-sentence explanation) and the item
    /// is returned. A strap needs ~1 s of stillness after release to become "secured".</summary>
    public class SplintBuildController : MonoBehaviour
    {
        [Header("Wired by HikingDemoSceneBuilder")]
        public SplintItem[] items;
        public PlacementZone prepZone;
        public PlacementZone supportZone;
        public PlacementZone paddingZone;
        public PlacementZone strapUpperZone;
        public PlacementZone strapLowerZone;
        public RoundTimer timer;

        [Header("Tuning")]
        [Tooltip("How long a released strap must hold still inside its zone before it is 'secured'.")]
        public float strapSettleSeconds = 1f;
        public const int RequiredStraps = 2;
        [Tooltip("Stars: 3 needs no mistakes and at least this fraction of time left.")]
        public float threeStarTimeFraction = 0.40f;
        public float minSupportLength = 0.26f;

        [Header("Stray items")]
        [Tooltip("A loose item below this height (on the floor) is sent back to the supply table.")]
        public float strayFloorY = 0.3f;
        [Tooltip("A loose item further than this from its supply spot is sent back.")]
        public float strayDistance = 6f;
        [Tooltip("How long an item must stay stray before it is returned (lets a dropped item settle).")]
        public float straySeconds = 0.75f;

        // ---- events the UI listens to ----
        public event Action ProgressChanged;
        public event Action<string, bool> Toast;    // (message, positive)

        // ---- round state ----
        public GameMode Mode { get; private set; }
        public int Mistakes { get; private set; }
        public int HintsUsed { get; private set; }
        public bool Active { get; private set; }

        bool paused;

        // supply "home" positions so returned items go back to the table, not their random drop spot
        readonly Dictionary<SplintItem, Vector3> home = new Dictionary<SplintItem, Vector3>();
        // straps that have been released in their zone and are counting down to "secured"
        readonly Dictionary<SplintItem, float> settling = new Dictionary<SplintItem, float>();
        // per-item seconds spent on the floor / out of bounds (index matches items[])
        float[] strayTime;
        static readonly RaycastHit[] restHits = new RaycastHit[8];

        void Awake()
        {
            if (items != null)
                foreach (var it in items)
                {
                    if (it == null) continue;
                    home[it] = it.transform.position;
                    it.Released += OnItemReleased;
                    it.PickedUp += OnItemPickedUp;
                }
            EndRound();
        }

        // ------------------------------------------------------------------ round lifecycle

        public void BeginRound(GameMode mode)
        {
            Mode = mode;
            Mistakes = 0;
            HintsUsed = 0;
            Active = true;
            paused = false;
            settling.Clear();

            foreach (var it in Items())
            {
                it.ResetToStart();
                it.SetInteractable(true);
            }
            ClearZones();

            if (timer != null)
            {
                if (mode == GameMode.Evaluation) timer.StartCountdown();
                else timer.StartUntimed();
            }

            RefreshGuidance();
            ProgressChanged?.Invoke();
        }

        public void EndRound()
        {
            Active = false;
            paused = false;
            settling.Clear();
            if (timer != null) timer.Stop();
            foreach (var it in Items())
            {
                it.SetHint(false);
                it.SetInteractable(false);
            }
            ShowAllGhosts(false);
        }

        public void SetPaused(bool value)
        {
            paused = value;
            foreach (var it in Items())
            {
                it.SetInteractable(!value && Active);
                if (value) it.Stabilize();      // re-stabilise so nothing drifts while frozen
            }
        }

        // ------------------------------------------------------------------ item events

        void OnItemPickedUp(SplintItem item)
        {
            settling.Remove(item);
            ProgressChanged?.Invoke();
            RefreshGuidance();
        }

        void OnItemReleased(SplintItem item)
        {
            if (!Active || paused) return;

            PlacementZone zone = FindZoneUnder(item);

            // dropped nowhere useful (or fell on the floor): send it home to the supply table
            if (zone == null)
            {
                if (item.transform.position.y < strayFloorY) SendHome(item, silent: true);
                else item.SetKinematic(false);   // XRI restores "kinematic" if it was picked from the board/arm: let it fall
                ProgressChanged?.Invoke();
                return;
            }

            if (zone.kind == ZoneKind.Prep)
            {
                HandlePrepRelease(item);
                return;
            }

            HandleArmRelease(item, zone);
        }

        void HandlePrepRelease(SplintItem item)
        {
            if (item.role == ItemRole.Distractor)
            {
                Mistake(item.displayName + " does not help here: " + ExplainBad(item));
                SendHome(item);
                return;
            }
            // useful item resting on the prep board: lie flat where it was dropped, on the board surface
            prepZone.ShowGhost(false);
            item.CurrentZone = prepZone;
            item.State = ItemState.InPrepArea;
            Quaternion flat = FlatRotation(item.transform.rotation);
            Vector3 p = item.transform.position;
            p.y = RestHeight(item, p, flat);
            item.SnapTo(p, flat);
            Feedback.Play(Sfx.Good);
            ProgressChanged?.Invoke();
            RefreshGuidance();
        }

        void HandleArmRelease(SplintItem item, PlacementZone zone)
        {
            // wrong kind of object for this zone
            if (!zone.Accepts(item))
            {
                if (item.role == ItemRole.Distractor) Mistake(item.displayName + " cannot go on the arm: " + ExplainBad(item));
                else Mistake(item.displayName + " does not belong in that spot.");
                SendHome(item);
                return;
            }

            // order: padding only after support; straps only after padding
            if (zone.kind == ZoneKind.Padding && !SupportPlaced)
            {
                Mistake("Place the rigid support along the arm before adding padding.");
                ReturnToPrep(item);
                return;
            }
            if ((zone.kind == ZoneKind.StrapUpper || zone.kind == ZoneKind.StrapLower) && !PaddingPlaced)
            {
                Mistake("Add soft padding before securing the straps.");
                ReturnToPrep(item);
                return;
            }

            // support orientation must roughly follow the forearm
            if (zone.kind == ZoneKind.Support && item.length > 0f && item.length < minSupportLength)
            {
                Mistake(item.displayName + " is too short: the support must reach from the elbow to past the wrist.");
                ReturnToPrep(item);
                return;
            }
            if (zone.kind == ZoneKind.Support && !zone.OrientationOk(item))
            {
                Mistake("The support must run along the forearm, from the elbow to the wrist, not across it.");
                ReturnToPrep(item);
                return;
            }

            // spot already taken by another item: that one goes back to the prep board (no mistake)
            if (zone.Occupant != null && zone.Occupant != item) ReturnToPrep(zone.Occupant);

            // occupy the zone, snap neatly; soft items take the zone's (arm's) orientation so they wrap around it
            zone.Occupy(item);
            Quaternion snapRot = (zone.kind == ZoneKind.Support) ? AlignedRotation(item, zone) : zone.transform.rotation;
            item.SnapTo(zone.transform.position, snapRot);
            item.AttachToArm(zone.Arm);          // follows the forearm from now on (cosmetic; no-op without an arm)
            zone.ShowGhost(false);

            if (zone.kind == ZoneKind.StrapUpper || zone.kind == ZoneKind.StrapLower)
            {
                // partially wrapped now; it becomes secured after holding still
                item.State = ItemState.PartiallyWrapped;
                item.SetWrapped(true);
                settling[item] = Time.time + strapSettleSeconds;
                Feedback.Play(Sfx.Good);
            }
            else
            {
                item.State = ItemState.Positioned;
                if (item.role == ItemRole.Padding) item.SetWrapped(true);   // drapes over the arm (cosmetic)
                Feedback.Play(Sfx.Good);
                Feedback.Haptic(0.3f, 0.06f);
            }

            item.NotifySnapped(zone);
            ProgressChanged?.Invoke();
            RefreshGuidance();
        }

        Quaternion AlignedRotation(SplintItem item, PlacementZone zone)
        {
            Vector3 current = item.transform.TransformDirection(item.lengthAxis);
            Vector3 target = zone.transform.forward;
            if (Vector3.Dot(current, target) < 0f) target = -target;
            return Quaternion.FromToRotation(current, target) * item.transform.rotation;
        }

        void Update()
        {
            if (!Active || paused) return;
            CheckStrays();
            if (settling.Count == 0) return;

            List<SplintItem> promoted = null;
            foreach (var kv in settling)
            {
                var item = kv.Key;
                if (item == null || item.IsHeld || item.CurrentZone == null) continue;
                if (Time.time >= kv.Value)
                {
                    item.State = ItemState.Secured;
                    (promoted ??= new List<SplintItem>()).Add(item);
                }
            }
            if (promoted != null)
            {
                foreach (var it in promoted)
                {
                    settling.Remove(it);
                    Feedback.Play(Sfx.Good);
                    Feedback.Haptic(0.4f, 0.08f);
                }
                ProgressChanged?.Invoke();
                RefreshGuidance();
            }
        }

        // ------------------------------------------------------------------ derived state (never stored)

        bool SupportPlaced => supportZone.Occupant != null && supportZone.Occupant.State == ItemState.Positioned;
        bool SupportOriented => SupportPlaced && supportZone.OrientationOk(supportZone.Occupant);
        bool PaddingPlaced => paddingZone.Occupant != null && paddingZone.Occupant.State == ItemState.Positioned;
        bool StrapSecured(PlacementZone z) => z.Occupant != null && z.Occupant.State == ItemState.Secured;
        int StrapsSecured => (StrapSecured(strapUpperZone) ? 1 : 0) + (StrapSecured(strapLowerZone) ? 1 : 0);
        bool AllStrapsSecured => StrapsSecured >= RequiredStraps;

        /// <summary>0 = pick support, 1 = add padding, 2 = secure straps, 3 = ready to check.</summary>
        public int CurrentStepIndex
        {
            get
            {
                if (!SupportPlaced) return 0;
                if (!PaddingPlaced) return 1;
                if (!AllStrapsSecured) return 2;
                return 3;
            }
        }

        // ------------------------------------------------------------------ evaluation

        public EvaluationResult Evaluate(bool timedOut)
        {
            var r = new EvaluationResult
            {
                mode = Mode,
                mistakes = Mistakes,
                hintsUsed = HintsUsed,
                timedOut = timedOut,
                secondsUsed = timer != null ? timer.Elapsed : 0f
            };

            bool materials = SupportPlaced && PaddingPlaced && StrapsSecured >= 1;
            bool support = SupportPlaced && SupportOriented;
            bool padding = PaddingPlaced;
            bool straps = AllStrapsSecured;

            if (support) r.passed.Add("Rigid support placed along the forearm.");
            else r.problems.Add(SupportPlaced ? "The support is placed but not aligned with the arm." : "No rigid support along the arm.");

            if (padding) r.passed.Add("Soft padding between the arm and the support.");
            else r.problems.Add("No padding to protect the arm from the hard support.");

            if (straps) r.passed.Add("Two straps secured, above and below the injury.");
            else r.problems.Add(StrapsSecured + " of " + RequiredStraps + " straps secured (hold each one still for a moment).");

            if (!materials) r.problems.Add("Some required materials are missing.");

            r.success = support && padding && straps && !timedOut;

            if (timedOut && !r.success) r.problems.Add("The timer ran out before the splint was complete.");

            // next-step guidance always actionable
            if (!r.success)
            {
                if (!SupportPlaced) r.nextSteps.Add("Start with the " + RoleName(ItemRole.RigidSupport, "support") + ": lay it along the forearm.");
                else if (!SupportOriented) r.nextSteps.Add("Rotate the support so it runs along the arm (within ~35 deg).");
                else if (!PaddingPlaced) r.nextSteps.Add("Put the " + RoleName(ItemRole.Padding, "padding") + " on the arm as padding before the straps.");
                else if (!AllStrapsSecured) r.nextSteps.Add("Place the " + StrapNames(" and ") + " on the two strap spots and hold each still ~1 s.");
            }

            r.stars = Stars(r);
            return r;
        }

        int Stars(EvaluationResult r)
        {
            float frac = (timer != null && timer.durationSeconds > 0f) ? timer.Remaining / timer.durationSeconds : 0f;
            return ComputeStars(Mode, r.success, r.mistakes, frac, threeStarTimeFraction);
        }

        public static int ComputeStars(GameMode mode, bool success, int mistakes, float remainingFraction, float threeStarTimeFraction)
        {
            if (mode != GameMode.Evaluation || !success) return 0;
            if (mistakes == 0 && remainingFraction >= threeStarTimeFraction) return 3;
            if (mistakes <= 2) return 2;
            return 1;
        }

        // ------------------------------------------------------------------ UI text

        public string GetObjective()
        {
            switch (CurrentStepIndex)
            {
                case 0: return "1/4  Lay a rigid support along the forearm.";
                case 1: return "2/4  Add soft padding over the arm.";
                case 2: return "3/4  Secure two straps (above and below the injury).";
                default: return "4/4  Ready - press CHECK SPLINT.";
            }
        }

        public string GetChecklistText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Line(SupportPlaced && SupportOriented, "Rigid support along the arm"));
            sb.AppendLine(Line(PaddingPlaced, "Soft padding on the arm"));
            sb.AppendLine(Line(StrapSecured(strapUpperZone), "Upper strap secured"));
            sb.Append(Line(StrapSecured(strapLowerZone), "Lower strap secured"));
            return sb.ToString();
        }

        static string Line(bool done, string label)
        {
            return (done ? "[x] " : "[ ] ") + label;
        }

        public string GetHint()
        {
            HintsUsed++;
            ProgressChanged?.Invoke();
            switch (CurrentStepIndex)
            {
                case 0: return "The " + RoleName(ItemRole.RigidSupport, "support") + " is stiff and long - lay it along the forearm.";
                case 1: return "The " + RoleName(ItemRole.Padding, "padding") + " is soft - drape it over the arm as padding.";
                case 2: return "Use the " + StrapNames(" and the ") + " on the two marked spots; hold each still a moment.";
                default: return "Everything is in place - press CHECK SPLINT.";
            }
        }

        // ------------------------------------------------------------------ helpers

        public void ReturnLooseItems()
        {
            foreach (var it in Items())
            {
                if (it.IsHeld) continue;
                if (it.CurrentZone == null) SendHome(it, silent: true);
            }
            ProgressChanged?.Invoke();
            if (Toast != null) Toast("Loose items returned to the supply table.", true);
        }

        void Mistake(string explanation)
        {
            Mistakes++;
            Feedback.Play(Sfx.Bad);
            Feedback.Haptic(0.5f, 0.12f);
            Toast?.Invoke(explanation, false);
            ProgressChanged?.Invoke();
        }

        void SendHome(SplintItem item, bool silent = false)
        {
            Vector3 target = home.TryGetValue(item, out var h) ? h : item.transform.position;
            if (item.CurrentZone != null) item.CurrentZone.Remove(item);
            settling.Remove(item);
            item.ReturnTo(target);
            RefreshGuidance();
            if (!silent) ProgressChanged?.Invoke();
        }

        void ReturnToPrep(SplintItem item)
        {
            if (item.CurrentZone != null) item.CurrentZone.Remove(item);
            settling.Remove(item);
            if (item.IsWrapped) item.SetWrapped(false);
            // fan returned items out over the board instead of stacking them in the centre
            Quaternion flat = FlatRotation(item.transform.rotation);
            Vector3 p = FreePrepSpot(item);
            p.y = RestHeight(item, p, flat);
            item.SnapTo(p, flat);
            item.CurrentZone = prepZone;
            item.State = ItemState.InPrepArea;
            RefreshGuidance();
            ProgressChanged?.Invoke();
        }

        /// <summary>Which zone a released item counts as dropped in. Arm zones that accept the item win (free ones
        /// first, then the nearest), so a strap dropped mid-arm lands on a strap spot even inside the big support
        /// zone. Only when no accepting zone contains it does the nearest arm zone win (-> wrong-spot / distractor
        /// mistake). The broad prep zone comes last.</summary>
        PlacementZone FindZoneUnder(SplintItem item)
        {
            Vector3 p = item.transform.position;
            PlacementZone free = null, taken = null, nearest = null, prep = null;
            float dFree = float.MaxValue, dTaken = float.MaxValue, dNearest = float.MaxValue;
            for (int i = 0; i < 5; i++)
            {
                var z = ZoneAt(i);
                if (z == null || !z.Contains(p)) continue;
                if (z.kind == ZoneKind.Prep) { prep = z; continue; }
                float d = (p - z.transform.position).sqrMagnitude;
                if (z.Accepts(item))
                {
                    bool isFree = z.Occupant == null || z.Occupant == item;
                    if (isFree) { if (d < dFree) { dFree = d; free = z; } }
                    else if (d < dTaken) { dTaken = d; taken = z; }
                }
                if (d < dNearest) { dNearest = d; nearest = z; }
            }
            if (free != null) return free;
            if (taken != null) return taken;
            if (nearest != null) return nearest;
            return prep;
        }

        PlacementZone ZoneAt(int i)
        {
            switch (i)
            {
                case 0: return supportZone;
                case 1: return paddingZone;
                case 2: return strapUpperZone;
                case 3: return strapLowerZone;
                default: return prepZone;
            }
        }

        // ------------------------------------------------------------------ stray items (floor / thrown away)

        void CheckStrays()
        {
            if (items == null) return;
            if (strayTime == null || strayTime.Length != items.Length) strayTime = new float[items.Length];
            bool any = false;
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                if (it == null || it.IsHeld || it.CurrentZone != null) { strayTime[i] = 0f; continue; }
                Vector3 pos = it.transform.position;
                bool stray = pos.y < strayFloorY;
                if (!stray && home.TryGetValue(it, out var h)) stray = (pos - h).sqrMagnitude > strayDistance * strayDistance;
                if (!stray) { strayTime[i] = 0f; continue; }
                strayTime[i] += Time.deltaTime;
                if (strayTime[i] < straySeconds) continue;
                strayTime[i] = 0f;
                SendHome(it, silent: true);
                any = true;
            }
            if (any) ProgressChanged?.Invoke();
        }

        // ------------------------------------------------------------------ prep board placement helpers

        static Quaternion FlatRotation(Quaternion rotation)
        {
            Vector3 f = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.ProjectOnPlane(rotation * Vector3.up, Vector3.up);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            return Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        /// <summary>Root height so the item rests on the prep board surface (raycast for the table top; falls back to
        /// the prep zone height when nothing is below, e.g. in test rigs).</summary>
        float RestHeight(SplintItem item, Vector3 at, Quaternion rotation)
        {
            float fallback = prepZone != null ? prepZone.transform.position.y : at.y;
            Vector3 from = new Vector3(at.x, fallback + 0.4f, at.z);
            int n = Physics.RaycastNonAlloc(from, Vector3.down, restHits, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            float surface = 0f;
            for (int i = 0; i < n; i++)
            {
                var col = restHits[i].collider;
                if (col == null || col.GetComponentInParent<SplintItem>() != null) continue;   // not on other items
                if (restHits[i].distance < best) { best = restHits[i].distance; surface = restHits[i].point.y; }
            }
            if (best == float.MaxValue) return fallback;
            return surface + item.BottomOffset(rotation) + 0.002f;
        }

        Vector3 FreePrepSpot(SplintItem item)
        {
            Vector3 c = prepZone.transform.position;
            float step = Mathf.Clamp(prepZone.radius * 0.42f, 0.04f, 0.16f);
            float maxR = prepZone.radius * 0.85f;
            for (int ring = 0; ring < 3; ring++)
            {
                int count = ring == 0 ? 1 : 8;
                for (int k = 0; k < count; k++)
                {
                    float ang = (k * 45f + (ring == 2 ? 22.5f : 0f)) * Mathf.Deg2Rad;
                    Vector3 off = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * (step * ring);
                    if (off.magnitude > maxR) continue;
                    Vector3 cand = c + off;
                    if (PrepSpotFree(cand, item, step * 0.8f)) return cand;
                }
            }
            return c;
        }

        bool PrepSpotFree(Vector3 spot, SplintItem self, float minDist)
        {
            if (items == null) return true;
            foreach (var it in items)
            {
                if (it == null || it == self || it.CurrentZone != prepZone) continue;
                Vector3 d = it.transform.position - spot;
                d.y = 0f;
                if (d.sqrMagnitude < minDist * minDist) return false;
            }
            return true;
        }

        void ClearZones()
        {
            foreach (var z in Zones())
                if (z != null && z.Occupant != null) z.Remove(z.Occupant);
        }

        void RefreshGuidance()
        {
            bool guided = Mode == GameMode.Guided && Active && !paused;

            // target outlines on the next-needed arm zone(s)
            int step = CurrentStepIndex;
            ShowAllGhosts(false);
            if (guided)
            {
                if (step == 0) supportZone.ShowGhost(true);
                else if (step == 1) paddingZone.ShowGhost(true);
                else if (step == 2)
                {
                    if (!StrapSecured(strapUpperZone)) strapUpperZone.ShowGhost(true);
                    if (!StrapSecured(strapLowerZone)) strapLowerZone.ShowGhost(true);
                }
            }

            // floating hint arrows over the item(s) needed next
            foreach (var it in Items())
            {
                bool hint = guided && NeededNext(it, step);
                it.SetHint(hint && !it.IsHeld && it.CurrentZone == null);
            }
        }

        bool NeededNext(SplintItem it, int step)
        {
            switch (step)
            {
                case 0: return it.role == ItemRole.RigidSupport;
                case 1: return it.role == ItemRole.Padding;
                case 2: return it.role == ItemRole.Strap;
                default: return false;
            }
        }

        void ShowAllGhosts(bool on)
        {
            supportZone?.ShowGhost(on);
            paddingZone?.ShowGhost(on);
            strapUpperZone?.ShowGhost(on);
            strapLowerZone?.ShowGhost(on);
            prepZone?.ShowGhost(on);
        }

        string ExplainBad(SplintItem item)
        {
            return string.IsNullOrEmpty(item.whyNotSuitable) ? "it is not suitable for a splint." : item.whyNotSuitable;
        }

        string RoleName(ItemRole role, string fallback)
        {
            foreach (var it in Items()) if (it.role == role) return it.displayName;
            return fallback;
        }

        string StrapNames(string joiner)
        {
            var names = new List<string>();
            foreach (var it in Items()) if (it.role == ItemRole.Strap) names.Add(it.displayName);
            return names.Count > 0 ? string.Join(joiner, names) : "straps";
        }

        IEnumerable<SplintItem> Items()
        {
            if (items == null) yield break;
            foreach (var it in items) if (it != null) yield return it;
        }

        IEnumerable<PlacementZone> Zones()
        {
            yield return supportZone;
            yield return paddingZone;
            yield return strapUpperZone;
            yield return strapLowerZone;
            yield return prepZone;
        }
    }
}
