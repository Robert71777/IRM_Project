using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace SplintIt
{
    public enum FlowState { Menu, Cutscene, Playing, Paused, Result }

    /// <summary>Menu -> briefing -> round -> result, plus pause, tracking-loss recovery and comfort.
    /// All references are assigned by HikingDemoSceneBuilder; buttons are wired here at runtime.</summary>
    [DefaultExecutionOrder(-100)]
    public class DemoFlow : MonoBehaviour
    {
        [Header("Core")]
        public SplintBuildController build;
        public RoundTimer timer;
        public NpcReaction npc;
        public RagdollController ragdoll;
        public TrackingGuard tracking;
        public ComfortSettings comfort;
        public string scenarioName = "Hiking";
        public ScenarioInfo scenario;

        [Header("Cutscene")]
        [Tooltip("Seconds the friend tumbles before the body settles and splinting begins.")]
        public float collapseSeconds = 2f;

        [Header("Panels")]
        public GameObject menuPanel;
        public GameObject roundPanel;
        public GameObject resultPanel;
        public GameObject pausePanel;

        [Header("Menu")]
        public TMP_Text menuBriefing;
        public TMP_Text menuSubtitle;
        public TMP_Text menuNotice;
        public Button guidedButton;
        public Button evaluationButton;
        public Button tutorialButton;

        [Header("Round")]
        public TMP_Text objectiveText;
        public TMP_Text checklistText;
        public TMP_Text statusText;
        public TMP_Text toastText;
        public Button hintButton;
        public Button checkButton;
        public Button pauseButton;
        public Button returnItemsButton;

        [Header("Result")]
        public TMP_Text resultTitle;
        public TMP_Text resultBody;
        public Button retryButton;
        public Button otherModeButton;
        public TMP_Text otherModeLabel;
        public Button resultMenuButton;

        [Header("Pause")]
        public TMP_Text pauseNotice;
        public Button resumeButton;
        public Button restartButton;
        public TMP_Text restartLabel;
        public Button quitButton;
        public TMP_Text quitLabel;
        public Button seatedButton;
        public TMP_Text seatedLabel;
        public Button heightUpButton;
        public Button heightDownButton;
        [Tooltip("Optional; found by name (RecenterButton / CalibrateButton) under the pause panel if left empty.")]
        public Button recenterButton;
        public Button calibrateButton;
        [Tooltip("Recentre the rig on the play spot whenever a round starts.")]
        public bool recenterOnRoundStart = true;

        [Header("Main menu")]
        [Tooltip("Seconds after the scene fade-in before a round chosen in the main menu starts.")]
        public float autoStartDelay = 0.35f;
        /// <summary>Idle label of the pause panel's Quit button (MainMenuReturn renames it when a Main Menu button exists).</summary>
        [HideInInspector] public string quitIdleLabel = "MAIN MENU";
        /// <summary>True when this scene was entered from the main menu with a round already chosen.</summary>
        public bool StartedFromMainMenu { get; private set; }

        FlowState state;
        public FlowState State => state;
        GameMode lastMode = GameMode.Guided;
        bool pendingRestart, pendingQuit, headsetAway, menuHeld;
        float toastUntil;
        int lastStep;

        static readonly string[] NpcLines =
        {
            "", "Okay, that gives my arm something firm.", "That's softer. Better!",
            "Almost there... hold it snug.", "That feels steady. Can you check it?"
        };

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            SaveSystem.Load();
            if (scenario == null) scenario = ScenarioInfo.Current;
            if (scenario != null && !string.IsNullOrEmpty(scenario.displayName)) scenarioName = scenario.displayName;
            AudioListener.volume = SaveSystem.Data.volume;
            Time.timeScale = 1f;

            Wire(guidedButton, () => StartRound(GameMode.Guided));
            Wire(evaluationButton, () => StartRound(GameMode.Evaluation));
            if (tutorialButton == null && menuPanel != null)
            {
                var tb = menuPanel.transform.Find("TutorialButton");
                if (tb != null) tutorialButton = tb.GetComponent<Button>();
            }
            Wire(tutorialButton, OpenTutorial);
            Wire(hintButton, ShowHint);
            Wire(checkButton, () => Finish(false));
            Wire(pauseButton, Pause);
            Wire(returnItemsButton, () => build.ReturnLooseItems());
            Wire(retryButton, () => StartRound(lastMode));
            Wire(otherModeButton, () => StartRound(lastMode == GameMode.Guided ? GameMode.Evaluation : GameMode.Guided));
            Wire(resultMenuButton, ShowMenu);
            Wire(resumeButton, Resume);
            Wire(restartButton, OnRestart);
            Wire(quitButton, OnQuit);
            Wire(seatedButton, () => { if (comfort) comfort.ToggleSeated(); UpdatePauseLabels(); });
            Wire(heightUpButton, () => { if (comfort) comfort.AdjustHeight(0.05f); UpdatePauseLabels(); });
            Wire(heightDownButton, () => { if (comfort) comfort.AdjustHeight(-0.05f); UpdatePauseLabels(); });
            if (recenterButton == null) recenterButton = FindButton(pausePanel, "RecenterButton");
            if (calibrateButton == null) calibrateButton = FindButton(pausePanel, "CalibrateButton");
            Wire(recenterButton, () => { if (comfort) comfort.Recenter(); });
            Wire(calibrateButton, () => { if (comfort) comfort.CalibrateEyeHeight(); UpdatePauseLabels(); });
            MainMenuReturn.Attach(this);   // adds "Main Menu" buttons when the MainMenu scene is in the build
        }

        static Button FindButton(GameObject root, string name)
        {
            if (root == null) return null;
            foreach (var b in root.GetComponentsInChildren<Button>(true))
                if (b.name == name) return b;
            return null;
        }

        void Start()
        {
            // Main menu hand-off: a round chosen there starts directly (and never bounces into the tutorial).
            GameMode menuMode;
            StartedFromMainMenu = MenuSelection.TryConsume(scenario != null && !string.IsNullOrEmpty(scenario.id) ? scenario.id : scenarioName, out menuMode);
            if (!StartedFromMainMenu && TutorialGate.TryAutoStart()) return;
            timer.Expired += OnTimerExpired;
            build.ProgressChanged += RefreshRoundUI;
            build.Toast += OnToast;
            if (tracking != null)
            {
                tracking.PresenceChanged += OnPresenceChanged;
                tracking.FocusLost += () => { if (state == FlowState.Playing) Pause(); };
            }
            if (menuSubtitle != null && scenario != null && !string.IsNullOrEmpty(scenario.subtitle)) menuSubtitle.text = scenario.subtitle;
            if (menuBriefing != null)
                menuBriefing.text =
                    "<b><color=#FFFFFF>" + (scenario != null && !string.IsNullOrEmpty(scenario.briefing) ? scenario.briefing : "Your friend slipped on the trail and hurt their forearm.") + "</color></b>\n" +
                    "Find useful objects on the supply table and build an improvised arm splint.\n\n" +
                    "<size=78%><b><color=" + UiStyle.InfoText + ">SELECT → POSITION → PROTECT → SECURE → EVALUATE</color></b></size>\n\n" +
                    "<size=80%><color=" + UiStyle.MutedText + ">Grab: grip button or pinch.    Click: point and press the trigger.</color></size>";
            ShowMenu();
            if (StartedFromMainMenu)
            {
                SetPanels(false, false, false, false);
                StartCoroutine(AutoStartRound(menuMode));
            }
        }

        /// <summary>Wait for the scene fade-in to finish so the player sees the whole collapse cutscene, then start.</summary>
        System.Collections.IEnumerator AutoStartRound(GameMode mode)
        {
            yield return null;
            while (SceneFader.Instance != null && SceneFader.Instance.Busy) yield return null;
            float until = Time.unscaledTime + autoStartDelay;
            while (Time.unscaledTime < until) yield return null;
            StartRound(mode);
        }

        void OpenTutorial()
        {
            StopAllCoroutines();
            Time.timeScale = 1f;
            if (build != null) build.EndRound();
            TutorialGate.OpenTutorial();
        }

        static void Wire(Button b, UnityEngine.Events.UnityAction a)
        {
            if (b != null) b.onClick.AddListener(() => { Feedback.Play(Sfx.Click); a(); });
        }

        void Update()
        {
            if (toastText != null && toastText.text.Length > 0 && Time.unscaledTime > toastUntil) toastText.text = "";
            PollMenuButton();
        }

        void PollMenuButton()
        {
            var d = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (!d.isValid || !d.TryGetFeatureValue(CommonUsages.menuButton, out bool pressed)) return;
            if (pressed && !menuHeld)
            {
                menuHeld = true;
                if (state == FlowState.Playing) Pause();
                else if (state == FlowState.Paused) Resume();
            }
            else if (!pressed) menuHeld = false;
        }

        // ------------------------------------------------------------------ states

        void ShowMenu()
        {
            StopAllCoroutines();
            Time.timeScale = 1f;
            build.EndRound();
            state = FlowState.Menu;
            SetPanels(true, false, false, false);
            if (ragdoll != null)
            {
                ragdoll.PinInjuredArm(true);   // keep the arm fixed in the authored pose
                ragdoll.StandUp();             // reset the body to standing for the next round's cutscene
            }
            if (npc != null) npc.SetSwayEnabled(true);
            if (menuNotice != null)
                menuNotice.text = UiStyle.Icon("info", UiStyle.WarningText) + "   " + (SaveSystem.Message.Length > 0 ? SaveSystem.Message :
                    "<color=" + UiStyle.GuidedText + "><b>Guided</b></color>: no timer, highlights and hints.    <color=" + UiStyle.EvaluationText + "><b>Evaluation</b></color>: " + Mathf.RoundToInt(timer.durationSeconds) + " s timer, no hints.");
            npc.SetMood(NpcReaction.Mood.Hurt);
            npc.Say("Ow... my arm! Can you help me?", 6f);
        }

        void StartRound(GameMode mode)
        {
            StopAllCoroutines();
            if (recenterOnRoundStart && comfort != null) comfort.Recenter();
            StartCoroutine(CollapseThenPlay(mode));
        }

        /// <summary>The friend is standing, then collapses (ragdoll) and settles; only then does splinting begin.
        /// The injured forearm is pinned once the body rests so the splint zones stay fixed.</summary>
        System.Collections.IEnumerator CollapseThenPlay(GameMode mode)
        {
            Time.timeScale = 1f;
            lastMode = mode;
            pendingRestart = pendingQuit = false;
            state = FlowState.Cutscene;

            // hide the gameplay boards during the short cutscene; keep everything frozen/not interactable
            SetPanels(false, false, false, false);
            build.EndRound();

            if (ragdoll != null)
            {
                npc.SetSwayEnabled(false);
                ragdoll.StandUp();
            }
            npc.SetMood(NpcReaction.Mood.Hurt);
            npc.Say("Whoa-!", 1.2f);

            // let the stand pose show for a beat, then drop
            yield return new WaitForSeconds(0.4f);

            if (ragdoll != null)
            {
                // shove roughly toward the player's side so the friend slumps against the log
                Vector3 facing = npc != null ? npc.transform.forward : Vector3.forward;
                bool forwardFall = ragdoll.animator != null && ragdoll.fallForward;
                Vector3 shove = (forwardFall ? facing : -facing) + Vector3.down * 0.3f;
                ragdoll.Collapse(shove);
                Feedback.Play(Sfx.Fail);
                Feedback.Pattern(HapticPattern.Collapse, HapticHand.Both);
            }
            npc.Say("Aah! My arm...", 3f);

            yield return new WaitForSeconds(collapseSeconds);

            // body has settled: return the injured arm to the splint position and pin it, so the placement
            // zones line up with the arm the player works on (the rest of the body stays collapsed / poke-able)
            if (ragdoll != null) ragdoll.RestInjuredArm();

            if (ragdoll != null && ragdoll.RecoverDuration > 0f)
            {
                yield return new WaitForSeconds(ragdoll.RecoverDuration);
                float settle = 0.5f;
                while (!ragdoll.Recovered && settle > 0f)
                {
                    settle -= Time.deltaTime;
                    yield return null;
                }
            }

            BeginPlay(mode);
        }

        void BeginPlay(GameMode mode)
        {
            Time.timeScale = 1f;
            build.BeginRound(mode);
            lastStep = 0;
            state = FlowState.Playing;
            SetPanels(false, true, false, false);
            if (hintButton != null) hintButton.interactable = mode == GameMode.Guided;
            UiStyle.Accent(objectiveText, mode == GameMode.Guided ? UiStyle.Guided : UiStyle.Evaluation,
                mode == GameMode.Guided ? UiStyle.Icon("list") + "  GUIDED PRACTICE" : UiStyle.Icon("clock") + "  EVALUATION");
            npc.SetMood(NpcReaction.Mood.Hurt);
            npc.Say(mode == GameMode.Guided ? "Thanks for helping. Take your time." : "It really hurts... please hurry!", 5f);
            if (toastText != null) toastText.text = "";
            RefreshRoundUI();
        }

        void OnTimerExpired()
        {
            if (state == FlowState.Playing) Finish(true);
        }

        void Finish(bool timedOut)
        {
            if (state != FlowState.Playing) return;
            var r = build.Evaluate(timedOut);
            r.assisted = PanicMode.Assisted;
            build.EndRound();
            state = FlowState.Result;
            if (r.mode == GameMode.Evaluation) SaveSystem.RecordEvaluation(r, scenario != null && !string.IsNullOrEmpty(scenario.id) ? scenario.id : scenarioName);
            ShowResult(r);
            SetPanels(false, false, true, false);
            Feedback.Play(r.success ? Sfx.Success : Sfx.Fail);
            Feedback.Pattern(r.success ? HapticPattern.Success : HapticPattern.Mistake, HapticHand.Both);
            if (r.success && ragdoll != null) ragdoll.PlayRelieved();
            npc.SetMood(r.success ? NpcReaction.Mood.Relieved : NpcReaction.Mood.Hurt);
            npc.Say(r.success ? "Thank you! That feels so much better." : "It still hurts... let's try again.", 6f);
        }

        void ShowResult(EvaluationResult r)
        {
            resultTitle.text = r.success ? UiStyle.Icon("check", UiStyle.SuccessText) + "  Arm stabilized!"
                : (r.timedOut ? UiStyle.Icon("clock", UiStyle.DangerText) + "  Time is up" : UiStyle.Icon("warn", UiStyle.WarningText) + "  Splint not complete yet");
            UiStyle.Accent(resultTitle, r.success ? UiStyle.Success : (r.timedOut ? UiStyle.Danger : UiStyle.Warning), null);
            var sb = new StringBuilder();
            int t = Mathf.FloorToInt(r.secondsUsed);
            sb.Append("<color=").Append(UiStyle.MutedText).Append(">").Append(scenarioName).Append("  ·  ")
              .Append(r.mode == GameMode.Guided ? "Guided practice" : "Evaluation").Append("</color>");
            if (r.assisted) sb.Append("  <b><color=").Append(UiStyle.WarningText).Append(">ASSISTED</color></b>");
            else if (PanicMode.StartedWithPanic && PanicMode.Enabled) sb.Append("  <b><color=").Append(UiStyle.DangerText).Append(">PANIC MODE</color></b>");
            sb.Append('\n');
            sb.Append(UiStyle.Icon("clock", UiStyle.MutedText)).Append(" <b>").Append((t / 60).ToString("00")).Append(":").Append((t % 60).ToString("00")).Append("</b>");
            sb.Append("      ").Append(UiStyle.Icon("cross", UiStyle.MutedText)).Append(" Mistakes <b>").Append(r.mistakes).Append("</b>");
            if (r.mode == GameMode.Guided) sb.Append("      ").Append(UiStyle.Icon("info", UiStyle.MutedText)).Append(" Hints used <b>").Append(r.hintsUsed).Append("</b>");
            sb.Append('\n');
            if (r.mode == GameMode.Evaluation)
                sb.Append("<size=140%>").Append(UiStyle.Stars(r.success ? r.stars : 0, 3)).Append("</size>  <b>").Append(r.success ? r.stars : 0).Append(" / 3 stars</b>\n");
            else
                sb.Append("<size=85%><i><color=").Append(UiStyle.MutedText).Append(">Guided practice is not saved as an evaluation record.</color></i></size>\n");
            AppendSection(sb, r.passed, "DONE RIGHT", "check", UiStyle.SuccessText);
            AppendSection(sb, r.problems, "TO FIX", "warn", UiStyle.WarningText);
            AppendSection(sb, r.nextSteps, "NEXT TIME", "next", UiStyle.InfoText);
            resultBody.text = sb.ToString();
            if (otherModeLabel != null) otherModeLabel.text = lastMode == GameMode.Guided ? "TRY EVALUATION" : "BACK TO GUIDED";
        }

        static void AppendSection(StringBuilder sb, System.Collections.Generic.List<string> items, string title, string icon, string hex)
        {
            if (items.Count == 0) return;
            sb.Append("\n<size=78%><b><color=").Append(hex).Append(">").Append(title).Append("</color></b></size>\n");
            foreach (var s in items) sb.Append(UiStyle.Bullet(icon, hex, s)).Append('\n');
        }

        static string FormatObjective(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            if (raw.Length > 5 && raw[1] == '/' && char.IsDigit(raw[0]) && char.IsDigit(raw[2]))
                return "<size=62%><color=" + UiStyle.MutedText + ">STEP " + raw[0] + " OF " + raw[2] + "</color></size>\n" + raw.Substring(3).Trim();
            return raw;
        }

        static string FormatChecklist(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder();
            foreach (var line0 in raw.Split('\n'))
            {
                string line = line0.TrimEnd('\r');
                if (line.Length == 0) continue;
                bool done = line.StartsWith("[x]");
                bool box = line.StartsWith("[x] ") || line.StartsWith("[ ] ");
                string label = box ? line.Substring(4) : line;
                if (sb.Length > 0) sb.Append('\n');
                if (done) sb.Append(UiStyle.Icon("check", UiStyle.SuccessText)).Append("<indent=1.5em><color=#B9F3CF>").Append(label).Append("</color></indent>");
                else sb.Append(UiStyle.Icon("todo", UiStyle.FaintText)).Append("<indent=1.5em>").Append(label).Append("</indent>");
            }
            return sb.ToString();
        }

        void SetPanels(bool menu, bool round, bool result, bool pause)
        {
            if (menuPanel) menuPanel.SetActive(menu);
            if (roundPanel) roundPanel.SetActive(round);
            if (resultPanel) resultPanel.SetActive(result);
            if (pausePanel) pausePanel.SetActive(pause);
        }

        // ------------------------------------------------------------------ in-round UI

        void RefreshRoundUI()
        {
            if (objectiveText != null) objectiveText.text = FormatObjective(build.GetObjective());
            if (checklistText != null) checklistText.text = FormatChecklist(build.GetChecklistText());
            if (statusText != null)
                statusText.text = UiStyle.Icon("cross", UiStyle.MutedText) + " Mistakes <b>" + build.Mistakes + "</b>" +
                    (build.Mode == GameMode.Guided ? "        " + UiStyle.Icon("info", UiStyle.MutedText) + " Hints used <b>" + build.HintsUsed + "</b>" : "");
            int step = build.CurrentStepIndex;
            if (state == FlowState.Playing && step > lastStep && step < NpcLines.Length) npc.Say(NpcLines[step]);
            // padding on: the friend settles a little (slower breathing, still shown as "!" until the result)
            if (state == FlowState.Playing && step >= 2 && npc.CurrentMood == NpcReaction.Mood.Hurt) npc.SetMood(NpcReaction.Mood.Steadier);
            lastStep = step;
        }

        void ShowHint()
        {
            if (state != FlowState.Playing) return;
            ShowToast(UiStyle.Icon("info", UiStyle.InfoText) + "  <b>Hint:</b> " + build.GetHint(), UiStyle.Guided);
        }

        void OnToast(string message, bool positive)
        {
            ShowToast((positive ? UiStyle.Icon("check", UiStyle.SuccessText) : UiStyle.Icon("warn", UiStyle.WarningText)) + "  " + message,
                positive ? UiStyle.Success : UiStyle.Warning);
        }

        void ShowToast(string text, Color tone)
        {
            if (toastText == null) return;
            toastText.text = text;
            toastUntil = Time.unscaledTime + 5f;
            UiStyle.Accent(toastText, tone, null);
        }

        // ------------------------------------------------------------------ pause / tracking / comfort

        void Pause()
        {
            if (state != FlowState.Playing) return;
            state = FlowState.Paused;
            Time.timeScale = 0f;
            timer.SetPaused(true);
            build.SetPaused(true);
            if (ragdoll != null) ragdoll.Stabilize();
            pendingRestart = pendingQuit = false;
            if (pauseNotice != null && !headsetAway) pauseNotice.text = "Round paused. Timer, objects and the patient are frozen.";
            UpdatePauseLabels();
            if (pausePanel) pausePanel.SetActive(true);
        }

        void Resume()
        {
            if (state != FlowState.Paused) return;
            if (headsetAway || (tracking != null && !tracking.Present)) { UpdatePauseLabels(); return; }
            Time.timeScale = 1f;
            timer.SetPaused(false);
            build.SetPaused(false);
            state = FlowState.Playing;
            if (pausePanel) pausePanel.SetActive(false);
        }

        void OnRestart()
        {
            if (!pendingRestart) { pendingRestart = true; pendingQuit = false; UpdatePauseLabels(); return; }
            StartRound(lastMode);
        }

        void OnQuit()
        {
            if (!pendingQuit) { pendingQuit = true; pendingRestart = false; UpdatePauseLabels(); return; }
            ShowMenu();
        }

        void OnPresenceChanged(bool present)
        {
            headsetAway = !present;
            if (!present)
            {
                if (state == FlowState.Playing) Pause();
                if (pauseNotice != null) pauseNotice.text = "Headset removed or tracking lost. Put the headset back on, then press RESUME.";
            }
            else if (state == FlowState.Paused && pauseNotice != null)
            {
                pauseNotice.text = "Tracking restored. Check your surroundings, then press RESUME.";
            }
            UpdatePauseLabels();
        }

        void UpdatePauseLabels()
        {
            if (restartLabel != null) restartLabel.text = pendingRestart ? "TAP AGAIN TO RESTART" : "RESTART";
            if (quitLabel != null) quitLabel.text = pendingQuit ? "TAP AGAIN TO LEAVE" : quitIdleLabel;
            if (resumeButton != null) resumeButton.interactable = !headsetAway;
            if (seatedLabel != null && comfort != null) seatedLabel.text = comfort.Describe();
        }
    }
}
