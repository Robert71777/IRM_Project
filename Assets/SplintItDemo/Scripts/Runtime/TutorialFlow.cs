using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace SplintIt
{
    public enum TutorialStep { SelectUi, Grab, Hold, Rotate, TwoHands, Release, PositionSupport, Padding, Strap, Evaluate }

    [DefaultExecutionOrder(-90)]
    public class TutorialFlow : MonoBehaviour
    {
        public const int StepCount = 10;

        [Header("Scene")]
        public SplintBuildController build;
        public XRGrabInteractable practice;
        public GameObject practiceHighlight;
        public GameObject practiceMarker;
        public SplintItem supportItem;
        public SplintItem paddingItem;
        public SplintItem strapItemA;
        public SplintItem strapItemB;
        public GameObject supportHighlight;
        public GameObject paddingHighlight;
        public GameObject strapHighlightA;
        public GameObject strapHighlightB;

        [Header("Tuning")]
        public float holdSeconds = 2f;
        public float rotateDegrees = 60f;
        public float twoHandSeconds = 0.4f;
        public float floorResetHeight = 0.45f;

        [Header("Step panel")]
        public GameObject stepPanel;
        public TMP_Text stepChip;
        public TMP_Text stepTitle;
        public TMP_Text stepBody;
        public TMP_Text statusText;
        public Image statusBackground;
        public Image[] dots;
        public GameObject progressRoot;
        public RectTransform progressFill;
        public Image progressFillImage;
        public Button actionButton;
        public TMP_Text actionLabel;
        public Graphic actionPulse;
        public Button repeatButton;
        public Button skipButton;
        public TMP_Text skipLabel;
        public Image skipFace;
        public Button exitButton;

        [Header("Finish panel")]
        public GameObject finishPanel;
        public TMP_Text finishBody;
        public Button finishHikingButton;
        public Button finishRepeatButton;

        public int CurrentIndex { get; private set; }
        public TutorialStep Current => (TutorialStep)CurrentIndex;
        public bool StepDone { get; private set; }
        public bool Finished { get; private set; }
        public int CompletedCount { get { int n = 0; for (int i = 0; i < StepCount; i++) if (done[i] && !skipped[i]) n++; return n; } }
        public int SkippedCount { get { int n = 0; for (int i = 0; i < StepCount; i++) if (skipped[i]) n++; return n; } }

        public event System.Action<int> StepCompleted;

        static readonly string[] Titles =
        {
            "Select a button", "Grab the training splint", "Hold it steady", "Rotate it", "Use both hands",
            "Let go", "Position the support", "Add protective padding", "Fasten the straps", "Request evaluation"
        };

        static readonly string[] ShortNames =
        {
            "Select UI", "Grab", "Hold", "Rotate", "Two hands", "Release", "Support", "Padding", "Straps", "Evaluation"
        };

        static readonly string[] Icons = { "info", "plus", "clock", "retry", "plus", "down", "list", "list", "list", "check" };

        static readonly string[] DoneLines =
        {
            "Button selected!", "Got it!", "Nice and steady!", "Great rotation!", "Both hands, well done!",
            "Released!", "Support in place!", "Padding added!", "Both straps secured!", "Arm stabilized!"
        };

        static readonly string Ctl = "<color=" + UiStyle.GuidedText + "><b>Controllers</b></color>  ";
        static readonly string Hand = "<color=" + UiStyle.SuccessText + "><b>Hands</b></color>  ";

        static readonly string[] Bodies =
        {
            "Point at the green <b>SELECT ME</b> button below and press it.\n\n" + Ctl + "aim the ray and pull the <b>trigger</b>.\n" + Hand + "aim with your palm and <b>pinch</b> thumb and index finger.",
            "Reach for the glowing orange <b>training splint</b> on the right side of the table and pick it up.\n\n" + Ctl + "squeeze the <b>grip</b> button.\n" + Hand + "<b>pinch</b> it or close your hand around it.",
            "Keep holding the training splint for <b>2 seconds</b>.\n\nIf you let go too early, the count starts again.",
            "While you hold the splint, turn your wrist to <b>rotate</b> it by about <b>60°</b>.\n\nAny direction counts.",
            "Grab the splint with your <b>other hand</b> as well, so both hands hold it at the same time.\n\nThis is how you steady long objects.",
            "Put the splint back down on the table and <b>release</b> it.\n\n" + Ctl + "let go of the <b>grip</b>.\n" + Hand + "<b>open</b> your fingers.",
            "Grab the glowing <b>Branch</b> and lay it <b>along the forearm, from the elbow past the wrist</b>, on the blue outline.\n\nKeep it lined up with the arm: a support placed across the arm is sent back.",
            "Lay the soft <b>Jacket</b> over the arm and the branch.\n\nPadding protects the arm from the hard support.",
            "Place the <b>Belt</b> and the <b>Scarf</b> on the two outlined spots, above and below the injury.\n\nHold each one still for a moment until it is secured.",
            "When the splint is complete, press <b>CHECK SPLINT</b> to have your work evaluated."
        };

        static readonly Color DotTodo = new Color(0.17f, 0.21f, 0.28f, 1f);
        static readonly Color StatusIdle = new Color(0.11f, 0.15f, 0.22f, 1f);
        static readonly Color StatusGood = new Color(0.08f, 0.27f, 0.16f, 1f);
        static readonly Color StatusWarn = new Color(0.30f, 0.22f, 0.07f, 1f);

        readonly bool[] done = new bool[StepCount];
        readonly bool[] skipped = new bool[StepCount];

        Rigidbody practiceBody;
        Vector3 practiceStartPos;
        Quaternion practiceStartRot;
        bool roundStarted, heldThisStep, rotateRefSet, resetting;
        float holdTimer, twoHandTimer, rotateBest, dropTimer;
        int lastStrapCount = -1;
        Quaternion rotateRef;
        Color skipBaseColor;

        // per-frame UI throttles: text/geometry only change when what the player can see changes
        int lastHoldTenths = -1, lastProgressStep = -1, lastPulseStep = -1;
        Color lastProgressColor;
        const int ProgressSteps = 200;
        const int PulseSteps = 32;
        static readonly string[] TenthsCache = new string[64];

        void Awake()
        {
            SaveSystem.Load();
            AudioListener.volume = SaveSystem.Data.volume;
            Time.timeScale = 1f;
            TutorialGate.MarkSeen();

            if (skipFace != null) skipBaseColor = skipFace.color;
            // animated bits get their own nested canvas so only they re-batch, not the whole step panel
            AddNestedCanvas(actionPulse != null ? actionPulse.gameObject : null);
            AddNestedCanvas(progressRoot);
            Wire(actionButton, OnAction);
            Wire(repeatButton, RepeatStep);
            Wire(skipButton, SkipOrNext);
            Wire(exitButton, TutorialGate.OpenHiking);
            Wire(finishHikingButton, TutorialGate.OpenHiking);
            Wire(finishRepeatButton, TutorialGate.OpenTutorial);

            if (practice != null)
            {
                practiceBody = practice.GetComponent<Rigidbody>();
                practiceStartPos = practice.transform.position;
                practiceStartRot = practice.transform.rotation;
                practice.selectEntered.AddListener(OnPracticeGrabbed);
                practice.selectExited.AddListener(OnPracticeReleased);
            }
        }

        void Start()
        {
            if (build != null) build.Toast += OnBuildToast;
            ShowStep(0);
        }

        void OnDestroy()
        {
            if (build != null) build.Toast -= OnBuildToast;
            if (practice != null)
            {
                practice.selectEntered.RemoveListener(OnPracticeGrabbed);
                practice.selectExited.RemoveListener(OnPracticeReleased);
            }
        }

        static void Wire(Button b, UnityEngine.Events.UnityAction a)
        {
            if (b != null) b.onClick.AddListener(() => { Feedback.Play(Sfx.Click); a(); });
        }

        public void ShowStep(int index)
        {
            CurrentIndex = Mathf.Clamp(index, 0, StepCount - 1);
            StepDone = false;
            Finished = false;
            holdTimer = twoHandTimer = rotateBest = 0f;
            lastHoldTenths = -1;
            rotateRefSet = false;
            lastStrapCount = -1;
            heldThisStep = practice != null && practice.isSelected;

            if (stepPanel != null) stepPanel.SetActive(true);
            if (finishPanel != null) finishPanel.SetActive(false);
            if (CurrentIndex >= (int)TutorialStep.PositionSupport) EnsureRound();

            if (stepChip != null) stepChip.text = "STEP " + (CurrentIndex + 1) + " OF " + StepCount;
            if (stepTitle != null) stepTitle.text = UiStyle.Icon(Icons[CurrentIndex], UiStyle.InfoText) + "  " + Titles[CurrentIndex];
            if (stepBody != null) stepBody.text = Bodies[CurrentIndex];
            UiStyle.Accent(stepTitle, UiStyle.Guided, null);

            bool action = Current == TutorialStep.SelectUi || Current == TutorialStep.Evaluate;
            if (actionButton != null)
            {
                actionButton.gameObject.SetActive(action);
                actionButton.interactable = true;
            }
            if (actionLabel != null) actionLabel.text = Current == TutorialStep.Evaluate ? "CHECK SPLINT" : "SELECT ME";

            bool progress = Current == TutorialStep.Hold || Current == TutorialStep.Rotate || Current == TutorialStep.TwoHands || Current == TutorialStep.Strap;
            if (progressRoot != null) progressRoot.SetActive(progress);
            SetProgress(0f, UiStyle.Guided);

            SetStatus(UiStyle.Icon("next", UiStyle.InfoText) + "  " + Prompt(), StatusIdle);
            RefreshButtons();
            RefreshDots();
            RefreshHighlights();
            if (BuildStepReached()) Complete();
        }

        string Prompt()
        {
            switch (Current)
            {
                case TutorialStep.SelectUi: return "Waiting for you to press the button.";
                case TutorialStep.Grab: return "Waiting for you to grab the training splint.";
                case TutorialStep.Hold: return heldThisStep ? "Keep holding..." : "Grab the training splint and keep holding it.";
                case TutorialStep.Rotate: return heldThisStep ? "Turn your wrist to rotate it." : "Grab the splint, then turn your wrist.";
                case TutorialStep.TwoHands: return "Hold the splint with both hands.";
                case TutorialStep.Release: return heldThisStep ? "Now let go of it on the table." : "Pick the splint up, then let go of it on the table.";
                case TutorialStep.PositionSupport: return "Lay the Branch along the forearm, from the elbow past the wrist.";
                case TutorialStep.Padding: return "Lay the Jacket over the arm.";
                case TutorialStep.Strap: return "0 of 2 straps secured.";
                default: return "Press CHECK SPLINT when you are ready.";
            }
        }

        void Update()
        {
            if (Finished) return;
            UpdatePracticeSafety();
            UpdateItemSafety();
            RefreshHighlights();
            PulseAction();
            if (StepDone) return;

            switch (Current)
            {
                case TutorialStep.Hold: TickHold(); break;
                case TutorialStep.Rotate: TickRotate(); break;
                case TutorialStep.TwoHands: TickTwoHands(); break;
                case TutorialStep.Strap: TickStraps(); break;
            }
            if (BuildStepReached()) Complete();
        }

        void TickHold()
        {
            if (practice == null) return;
            if (practice.isSelected)
            {
                holdTimer += Time.deltaTime;
                SetProgress(holdTimer / holdSeconds, UiStyle.Guided);
                int tenths = Mathf.FloorToInt(Mathf.Min(holdTimer, holdSeconds) * 10f);
                if (tenths != lastHoldTenths)
                {
                    lastHoldTenths = tenths;
                    SetStatus(UiStyle.Icon("clock", UiStyle.InfoText) + "  Holding...  <b>" + Tenths(tenths) + " / " + holdSeconds.ToString("0") + " s</b>", StatusIdle);
                }
                if (holdTimer >= holdSeconds) Complete();
            }
            else if (holdTimer > 0f)
            {
                holdTimer = 0f;
                lastHoldTenths = -1;
                SetProgress(0f, UiStyle.Guided);
                SetStatus(UiStyle.Icon("warn", UiStyle.WarningText) + "  Let go too early. Grab it again and keep holding.", StatusWarn);
            }
        }

        void TickRotate()
        {
            if (practice == null) return;
            if (!practice.isSelected) { rotateRefSet = false; return; }
            if (!rotateRefSet)
            {
                rotateRef = practice.transform.rotation;
                rotateRefSet = true;
            }
            float angle = Quaternion.Angle(rotateRef, practice.transform.rotation);
            if (angle > rotateBest)
            {
                rotateBest = angle;
                SetProgress(rotateBest / rotateDegrees, UiStyle.Guided);
                SetStatus(UiStyle.Icon("retry", UiStyle.InfoText) + "  Rotated <b>" + Mathf.RoundToInt(Mathf.Min(rotateBest, rotateDegrees)) + "° / " + Mathf.RoundToInt(rotateDegrees) + "°</b>", StatusIdle);
            }
            if (rotateBest >= rotateDegrees) Complete();
        }

        void TickTwoHands()
        {
            if (practice == null) return;
            int hands = practice.interactorsSelecting.Count;
            if (hands >= 2)
            {
                twoHandTimer += Time.deltaTime;
                SetProgress(0.5f + 0.5f * Mathf.Clamp01(twoHandTimer / twoHandSeconds), UiStyle.Guided);
                if (twoHandTimer >= twoHandSeconds) Complete();
            }
            else
            {
                twoHandTimer = 0f;
                SetProgress(hands * 0.5f, UiStyle.Guided);
            }
        }

        void TickStraps()
        {
            int n = SecuredStraps();
            if (n == lastStrapCount) return;
            lastStrapCount = n;
            SetProgress(n / 2f, UiStyle.Guided);
            if (n < 2) SetStatus(UiStyle.Icon("next", UiStyle.InfoText) + "  <b>" + n + " of 2</b> straps secured. Hold each one still for a moment.", StatusIdle);
        }

        int SecuredStraps()
        {
            if (build == null) return 0;
            int n = 0;
            if (build.strapUpperZone != null && build.strapUpperZone.Occupant != null && build.strapUpperZone.Occupant.State == ItemState.Secured) n++;
            if (build.strapLowerZone != null && build.strapLowerZone.Occupant != null && build.strapLowerZone.Occupant.State == ItemState.Secured) n++;
            return n;
        }

        bool BuildStepReached()
        {
            if (StepDone || build == null || !roundStarted) return false;
            switch (Current)
            {
                case TutorialStep.PositionSupport: return build.CurrentStepIndex >= 1;
                case TutorialStep.Padding: return build.CurrentStepIndex >= 2;
                case TutorialStep.Strap: return build.CurrentStepIndex >= 3;
                default: return false;
            }
        }

        void OnPracticeGrabbed(SelectEnterEventArgs args)
        {
            if (StepDone || Finished || resetting) return;
            heldThisStep = true;
            switch (Current)
            {
                case TutorialStep.Grab: Complete(); break;
                case TutorialStep.Hold:
                case TutorialStep.Rotate:
                case TutorialStep.Release:
                    SetStatus(UiStyle.Icon("next", UiStyle.InfoText) + "  " + Prompt(), StatusIdle);
                    break;
            }
        }

        void OnPracticeReleased(SelectExitEventArgs args)
        {
            if (StepDone || Finished || resetting) return;
            if (Current == TutorialStep.Release && heldThisStep && !practice.isSelected) Complete();
        }

        void OnAction()
        {
            if (Finished || StepDone) return;
            if (Current == TutorialStep.SelectUi) { Complete(); return; }
            if (Current == TutorialStep.Evaluate) RequestEvaluation();
        }

        public void RequestEvaluation()
        {
            if (build == null) return;
            EnsureRound();
            var r = build.Evaluate(false);
            if (r.success)
            {
                var sb = new StringBuilder();
                foreach (var s in r.passed) sb.Append(UiStyle.Bullet("check", UiStyle.SuccessText, s)).Append('\n');
                if (stepBody != null) stepBody.text = sb.ToString().TrimEnd('\n');
                Complete();
                return;
            }
            Feedback.Play(Sfx.Bad);
            Feedback.Pattern(HapticPattern.Mistake, HapticHand.Context);
            string problem = r.problems.Count > 0 ? r.problems[0] : "The splint is not complete yet.";
            string next = r.nextSteps.Count > 0 ? "  " + r.nextSteps[0] : "";
            SetStatus(UiStyle.Icon("warn", UiStyle.WarningText) + "  " + problem + next, StatusWarn);
        }

        public void Complete()
        {
            if (StepDone || Finished) return;
            StepDone = true;
            done[CurrentIndex] = true;
            bool last = CurrentIndex == StepCount - 1;
            Feedback.Play(last ? Sfx.Success : Sfx.Good);
            Feedback.Pattern(last ? HapticPattern.Success : HapticPattern.StepDone, HapticHand.Context);
            if (progressRoot != null && progressRoot.activeSelf) SetProgress(1f, UiStyle.Success);
            SetStatus(UiStyle.Icon("check", UiStyle.SuccessText) + "  <b>" + DoneLines[CurrentIndex] + "</b>   <color=" + UiStyle.MutedText + "><size=85%>Press " + (last ? "FINISH" : "NEXT") + " to continue.</size></color>", StatusGood);
            UiStyle.Accent(stepTitle, UiStyle.Success, null);
            if (stepChip != null) stepChip.text = UiStyle.Icon("check", UiStyle.SuccessText) + " STEP " + (CurrentIndex + 1) + " OF " + StepCount;
            if (actionButton != null) actionButton.interactable = false;
            RefreshButtons();
            RefreshDots();
            RefreshHighlights();
            StepCompleted?.Invoke(CurrentIndex);
        }

        public void SkipOrNext()
        {
            if (Finished) return;
            if (!StepDone)
            {
                skipped[CurrentIndex] = true;
                done[CurrentIndex] = true;
                AutoDo(Current);
            }
            Advance();
        }

        public void Advance()
        {
            if (CurrentIndex >= StepCount - 1) ShowFinish();
            else ShowStep(CurrentIndex + 1);
        }

        public void RepeatStep()
        {
            if (Finished) return;
            int i = CurrentIndex;
            done[i] = false;
            skipped[i] = false;
            switch (Current)
            {
                case TutorialStep.Grab:
                case TutorialStep.Hold:
                case TutorialStep.Rotate:
                case TutorialStep.TwoHands:
                case TutorialStep.Release:
                    ResetPractice();
                    break;
                case TutorialStep.PositionSupport:
                case TutorialStep.Padding:
                case TutorialStep.Strap:
                    RebuildUpTo(Current);
                    break;
            }
            ShowStep(i);
        }

        void AutoDo(TutorialStep step)
        {
            if (build == null) return;
            switch (step)
            {
                case TutorialStep.PositionSupport:
                    EnsureRound();
                    Place(supportItem, build.supportZone);
                    break;
                case TutorialStep.Padding:
                    EnsureRound();
                    Place(supportItem, build.supportZone);
                    Place(paddingItem, build.paddingZone);
                    break;
                case TutorialStep.Strap:
                    EnsureRound();
                    Place(supportItem, build.supportZone);
                    Place(paddingItem, build.paddingZone);
                    PlaceStrap(strapItemA);
                    PlaceStrap(strapItemB);
                    break;
            }
        }

        void PlaceStrap(SplintItem strap)
        {
            if (strap == null || build == null) return;
            if (strap.CurrentZone == build.strapUpperZone || strap.CurrentZone == build.strapLowerZone) return;
            if (build.strapUpperZone != null && build.strapUpperZone.Occupant == null) Place(strap, build.strapUpperZone);
            else if (build.strapLowerZone != null && build.strapLowerZone.Occupant == null) Place(strap, build.strapLowerZone);
        }

        void Place(SplintItem item, PlacementZone zone)
        {
            if (item == null || zone == null || item.IsHeld) return;
            if (zone.Occupant == item && item.State != ItemState.Available) return;
            item.transform.position = zone.transform.position;
            if (zone.kind == ZoneKind.Support) item.AlignLengthTo(zone.transform.forward);
            item.Released?.Invoke(item);
        }

        void EnsureRound()
        {
            if (roundStarted || build == null) return;
            build.BeginRound(GameMode.Guided);
            roundStarted = true;
        }

        void RebuildUpTo(TutorialStep step)
        {
            if (build == null) return;
            build.BeginRound(GameMode.Guided);
            roundStarted = true;
            if (step > TutorialStep.PositionSupport) Place(supportItem, build.supportZone);
            if (step > TutorialStep.Padding) Place(paddingItem, build.paddingZone);
        }

        public void ResetPractice()
        {
            if (practice == null) return;
            resetting = true;
            if (practice.isSelected && practice.interactionManager != null)
                practice.interactionManager.CancelInteractableSelection((IXRSelectInteractable)practice);
            if (practiceBody != null && !practiceBody.isKinematic)
            {
                practiceBody.linearVelocity = Vector3.zero;
                practiceBody.angularVelocity = Vector3.zero;
            }
            practice.transform.SetPositionAndRotation(practiceStartPos, practiceStartRot);
            if (practiceBody != null)
            {
                practiceBody.position = practiceStartPos;
                practiceBody.rotation = practiceStartRot;
            }
            resetting = false;
            dropTimer = 0f;
        }

        void ShowFinish()
        {
            Finished = true;
            StepDone = true;
            if (build != null) build.EndRound();
            if (stepPanel != null) stepPanel.SetActive(false);
            if (finishPanel != null) finishPanel.SetActive(true);
            HideAllHighlights();
            Feedback.Play(Sfx.Success);
            Feedback.Pattern(HapticPattern.Success, HapticHand.Both);
            if (finishBody != null) finishBody.text = FinishText();
        }

        string FinishText()
        {
            var sb = new StringBuilder();
            sb.Append(UiStyle.Icon("check", UiStyle.SuccessText)).Append(" Done yourself <b>").Append(CompletedCount).Append("</b>");
            sb.Append("      ").Append(UiStyle.Icon("next", UiStyle.MutedText)).Append(" Skipped <b>").Append(SkippedCount).Append("</b>\n\n");
            sb.Append("<size=78%><b><color=").Append(UiStyle.InfoText).Append(">WHAT YOU PRACTISED</color></b></size>\n");
            for (int i = 0; i < StepCount; i++)
            {
                bool own = done[i] && !skipped[i];
                sb.Append(own ? UiStyle.Icon("check", UiStyle.SuccessText) : UiStyle.Icon("next", UiStyle.FaintText));
                sb.Append(' ').Append(own ? ShortNames[i] : "<color=" + UiStyle.FaintText + ">" + ShortNames[i] + "</color>");
                sb.Append(i == 4 ? "\n" : (i < StepCount - 1 ? "     " : ""));
            }
            sb.Append("\n\n<size=85%><color=").Append(UiStyle.MutedText).Append(">In the Hiking demo choose <b>Guided</b> for hints or <b>Evaluation</b> for a timed, scored round. You can replay this tutorial any time from the main menu.</color></size>");
            return sb.ToString();
        }

        void OnBuildToast(string message, bool positive)
        {
            if (Finished || positive) return;
            SetStatus(UiStyle.Icon("warn", UiStyle.WarningText) + "  " + message, StatusWarn);
        }

        void UpdatePracticeSafety()
        {
            if (practice == null || practice.isSelected) { dropTimer = 0f; return; }
            Vector3 p = practice.transform.position;
            if (p.y < floorResetHeight || (p - practiceStartPos).sqrMagnitude > 9f)
            {
                dropTimer += Time.deltaTime;
                if (dropTimer > 1f) ResetPractice();
            }
            else dropTimer = 0f;
        }

        void UpdateItemSafety()
        {
            if (build == null || !build.Active) return;
            CheckFloor(supportItem);
            CheckFloor(paddingItem);
            CheckFloor(strapItemA);
            CheckFloor(strapItemB);
        }

        void CheckFloor(SplintItem item)
        {
            if (item == null || item.IsHeld || item.CurrentZone != null) return;
            if (item.transform.position.y < 0.3f) item.Released?.Invoke(item);
        }

        void RefreshHighlights()
        {
            if (Finished) { HideAllHighlights(); return; }
            bool practiceStep = CurrentIndex >= (int)TutorialStep.Grab && CurrentIndex <= (int)TutorialStep.Release && !StepDone;
            SetActive(practiceHighlight, practiceStep);
            SetActive(practiceMarker, practiceStep && practice != null && !practice.isSelected);
            bool active = !StepDone;
            SetActive(supportHighlight, active && Current == TutorialStep.PositionSupport && Loose(supportItem));
            SetActive(paddingHighlight, active && Current == TutorialStep.Padding && Loose(paddingItem));
            SetActive(strapHighlightA, active && Current == TutorialStep.Strap && Loose(strapItemA));
            SetActive(strapHighlightB, active && Current == TutorialStep.Strap && Loose(strapItemB));
        }

        void HideAllHighlights()
        {
            SetActive(practiceHighlight, false);
            SetActive(practiceMarker, false);
            SetActive(supportHighlight, false);
            SetActive(paddingHighlight, false);
            SetActive(strapHighlightA, false);
            SetActive(strapHighlightB, false);
        }

        static bool Loose(SplintItem item)
        {
            return item != null && (item.CurrentZone == null || item.CurrentZone.kind == ZoneKind.Prep);
        }

        static void SetActive(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on) go.SetActive(on);
        }

        void PulseAction()
        {
            if (actionPulse == null) return;
            bool on = actionButton != null && actionButton.gameObject.activeInHierarchy && !StepDone;
            float a = on ? 0.25f + 0.6f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f)) : 0f;
            int step = Mathf.RoundToInt(a * PulseSteps);
            if (step == lastPulseStep) return;
            lastPulseStep = step;
            var c = actionPulse.color;
            c.a = step / (float)PulseSteps;
            actionPulse.color = c;
        }

        static void AddNestedCanvas(GameObject go)
        {
            if (go == null || go.GetComponent<Canvas>() != null || go.GetComponentInParent<Canvas>(true) == null) return;
            go.AddComponent<Canvas>();
        }

        static string Tenths(int tenths)
        {
            if (tenths < 0) tenths = 0;
            if (tenths >= TenthsCache.Length) return (tenths / 10f).ToString("0.0");
            return TenthsCache[tenths] ?? (TenthsCache[tenths] = (tenths / 10f).ToString("0.0"));
        }

        void SetStatus(string text, Color background)
        {
            if (statusText != null) statusText.text = text;
            if (statusBackground != null) statusBackground.color = background;
        }

        void SetProgress(float k, Color color)
        {
            k = Mathf.Clamp01(k);
            int step = Mathf.RoundToInt(k * ProgressSteps);
            if (step == lastProgressStep && color == lastProgressColor) return;
            lastProgressStep = step;
            lastProgressColor = color;
            if (progressFill != null) progressFill.anchorMax = new Vector2(step / (float)ProgressSteps, 1f);
            if (progressFillImage != null) progressFillImage.color = color;
        }

        void RefreshButtons()
        {
            bool last = CurrentIndex == StepCount - 1;
            if (skipLabel != null) skipLabel.text = StepDone ? (last ? "FINISH" : "NEXT") : "SKIP";
            if (skipFace != null) skipFace.color = StepDone ? UiStyle.Success : skipBaseColor;
            if (repeatButton != null) repeatButton.interactable = true;
        }

        void RefreshDots()
        {
            if (dots == null) return;
            for (int i = 0; i < dots.Length && i < StepCount; i++)
            {
                if (dots[i] == null) continue;
                Color c;
                if (i == CurrentIndex) c = StepDone ? UiStyle.Success : UiStyle.Guided;
                else if (done[i]) c = skipped[i] ? UiStyle.Neutral : UiStyle.Success;
                else c = DotTodo;
                dots[i].color = c;
            }
        }
    }
}
