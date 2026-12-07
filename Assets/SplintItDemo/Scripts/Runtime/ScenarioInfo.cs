using UnityEngine;

namespace SplintIt
{
    public class ScenarioInfo : MonoBehaviour
    {
        public string id = "hiking";
        public string displayName = "Hiking";
        public string subtitle = "Hiking trail  ·  improvised arm splint";
        [TextArea] public string briefing = "Your friend slipped on the trail and hurt their forearm.";

        public static ScenarioInfo Current
        {
            get { return Object.FindAnyObjectByType<ScenarioInfo>(); }
        }
    }
}
