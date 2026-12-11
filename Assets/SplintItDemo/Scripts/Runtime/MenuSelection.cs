using UnityEngine;

namespace SplintIt
{
    /// <summary>What the main menu asked for: which scenario scene to load and which round to start there.
    /// MainMenuController calls <see cref="Select"/> before loading the scene; the scenario's DemoFlow calls
    /// <see cref="TryConsume"/> in Start and, when it matches, skips its own briefing board and starts the round.
    /// Plain static state (survives the scene load, reset on domain reload / app start).</summary>
    public static class MenuSelection
    {
        public const string MainMenuScene = "MainMenu";
        public const string TutorialScene = "Tutorial";

        public struct Scenario
        {
            public string id, scene, title, subtitle, blurb;
            public Scenario(string id, string scene, string title, string subtitle, string blurb)
            {
                this.id = id; this.scene = scene; this.title = title; this.subtitle = subtitle; this.blurb = blurb;
            }
        }

        /// <summary>The playable scenarios, in menu order. Ids match ScenarioInfo.id (and the SaveSystem record key).</summary>
        public static readonly Scenario[] Scenarios =
        {
            new Scenario("hiking", "HikingDemo", "Hiking Trail", "Mountain trail  ·  forearm injury",
                "Your friend slipped on the trail. Improvise a splint from camping gear."),
            new Scenario("park", "Park", "City Park", "Playground path  ·  forearm injury",
                "A fall on the park path. Use what you find around the benches and picnic area."),
            new Scenario("car", "CarBreakdown", "Roadside Breakdown", "Hard shoulder  ·  forearm injury",
                "Hurt while changing a tyre. Stay safe by the road and splint with what is in the car."),
        };

        public static bool HasPending { get; private set; }
        public static string PendingScenario { get; private set; } = "";
        public static GameMode PendingMode { get; private set; } = GameMode.Guided;

        /// <summary>True once the main menu has run in this session (in-game "Main Menu" buttons only make sense then
        /// or when the MainMenu scene is in the build).</summary>
        public static bool MainMenuVisited { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Clear();
            MainMenuVisited = false;
        }

        public static void Select(string scenarioId, GameMode mode)
        {
            PendingScenario = scenarioId ?? "";
            PendingMode = mode;
            HasPending = !string.IsNullOrEmpty(PendingScenario);
        }

        public static void Clear()
        {
            HasPending = false;
            PendingScenario = "";
            PendingMode = GameMode.Guided;
        }

        public static void MarkMainMenuVisited()
        {
            MainMenuVisited = true;
        }

        /// <summary>If a selection is pending for <paramref name="scenarioId"/> (case-insensitive), returns its mode and
        /// clears it. A pending selection for another scenario is left alone (and reported as no match).</summary>
        public static bool TryConsume(string scenarioId, out GameMode mode)
        {
            mode = PendingMode;
            if (!HasPending || !Matches(scenarioId)) return false;
            Clear();
            return true;
        }

        public static bool Matches(string scenarioId)
        {
            return HasPending && !string.IsNullOrEmpty(scenarioId) &&
                   string.Equals(PendingScenario, scenarioId, System.StringComparison.OrdinalIgnoreCase);
        }

        public static int IndexOf(string scenarioId)
        {
            for (int i = 0; i < Scenarios.Length; i++)
                if (string.Equals(Scenarios[i].id, scenarioId, System.StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Scene name for a scenario id, or null if unknown.</summary>
        public static string SceneFor(string scenarioId)
        {
            int i = IndexOf(scenarioId);
            return i >= 0 ? Scenarios[i].scene : null;
        }

        public static bool MainMenuAvailable => Application.CanStreamedLevelBeLoaded(MainMenuScene);

        /// <summary>Best evaluation record line for a scenario card ("not rated yet" when none).</summary>
        public static void GetBest(string scenarioId, out int stars, out float bestSeconds, out int plays)
        {
            var rec = SaveSystem.GetRecord(scenarioId, GameMode.Evaluation);
            stars = rec != null ? rec.bestStars : 0;
            bestSeconds = rec != null && rec.completed ? rec.bestTime : -1f;
            plays = rec != null ? rec.plays : 0;
        }
    }
}
