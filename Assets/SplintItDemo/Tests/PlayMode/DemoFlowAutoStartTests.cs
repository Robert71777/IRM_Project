using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplintIt.Tests
{
    /// <summary>The main menu hands its choice to the scenario through MenuSelection; DemoFlow must start that round
    /// by itself (and only for the matching scenario), otherwise show its own briefing board as before.</summary>
    public class DemoFlowAutoStartTests
    {
        SplintRig rig;
        GameObject flowGo;
        bool autoStartWas;

        [SetUp]
        public void SetUp()
        {
            autoStartWas = TutorialGate.AutoStartEnabled;
            TutorialGate.AutoStartEnabled = false;      // never let the test bounce into the Tutorial scene
            MenuSelection.Clear();
            rig = SplintRig.Build();
        }

        [TearDown]
        public void TearDown()
        {
            MenuSelection.Clear();
            TutorialGate.AutoStartEnabled = autoStartWas;
            Time.timeScale = 1f;
            if (flowGo != null) Object.Destroy(flowGo);
            if (rig != null && rig.root != null) Object.Destroy(rig.root);
        }

        DemoFlow MakeFlow(string scenarioId)
        {
            flowGo = new GameObject("FlowTest");
            flowGo.SetActive(false);
            var info = flowGo.AddComponent<ScenarioInfo>();
            info.id = scenarioId;
            info.displayName = scenarioId;
            var npcGo = new GameObject("Npc");
            npcGo.transform.SetParent(flowGo.transform);
            var flow = flowGo.AddComponent<DemoFlow>();
            flow.build = rig.controller;
            flow.timer = rig.timer;
            flow.npc = npcGo.AddComponent<NpcReaction>();
            flow.scenario = info;
            flow.collapseSeconds = 0.05f;
            flow.autoStartDelay = 0f;
            flowGo.SetActive(true);
            return flow;
        }

        [UnityTest]
        public IEnumerator PendingSelection_StartsChosenRound()
        {
            MenuSelection.Select("park", GameMode.Evaluation);
            var flow = MakeFlow("park");
            float until = Time.realtimeSinceStartup + 5f;
            while (flow.State != FlowState.Playing && Time.realtimeSinceStartup < until) yield return null;
            Assert.AreEqual(FlowState.Playing, flow.State);
            Assert.AreEqual(GameMode.Evaluation, rig.controller.Mode);
            Assert.IsTrue(flow.StartedFromMainMenu);
            Assert.IsFalse(MenuSelection.HasPending, "the selection is consumed");
        }

        [UnityTest]
        public IEnumerator GuidedSelection_StartsGuided()
        {
            MenuSelection.Select("hiking", GameMode.Guided);
            var flow = MakeFlow("hiking");
            float until = Time.realtimeSinceStartup + 5f;
            while (flow.State != FlowState.Playing && Time.realtimeSinceStartup < until) yield return null;
            Assert.AreEqual(FlowState.Playing, flow.State);
            Assert.AreEqual(GameMode.Guided, rig.controller.Mode);
        }

        [UnityTest]
        public IEnumerator NoSelection_ShowsBriefingBoard()
        {
            var flow = MakeFlow("hiking");
            yield return null;
            yield return new WaitForSeconds(0.3f);
            Assert.AreEqual(FlowState.Menu, flow.State);
            Assert.IsFalse(flow.StartedFromMainMenu);
        }

        [UnityTest]
        public IEnumerator SelectionForOtherScenario_IsIgnored()
        {
            MenuSelection.Select("car", GameMode.Evaluation);
            var flow = MakeFlow("hiking");
            yield return null;
            yield return new WaitForSeconds(0.3f);
            Assert.AreEqual(FlowState.Menu, flow.State);
            Assert.IsTrue(MenuSelection.HasPending, "another scenario's selection is left alone");
        }
    }
}
