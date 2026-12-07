using UnityEngine;
using UnityEngine.SceneManagement;

namespace SplintIt
{
    public static class TutorialGate
    {
        public const string SeenKey = "splintit.tutorialSeen";
        public const string TutorialScene = "Tutorial";
        public const string HikingScene = "HikingDemo";

        public static bool AutoStartEnabled = true;

        static bool checkedThisSession;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            checkedThisSession = false;
            AutoStartEnabled = true;
        }

        public static bool Seen => PlayerPrefs.GetInt(SeenKey, 0) == 1;

        public static void MarkSeen()
        {
            if (Seen) return;
            PlayerPrefs.SetInt(SeenKey, 1);
            PlayerPrefs.Save();
        }

        public static void ClearSeen()
        {
            PlayerPrefs.DeleteKey(SeenKey);
            PlayerPrefs.Save();
        }

        public static bool TryAutoStart()
        {
            if (checkedThisSession) return false;
            checkedThisSession = true;
            if (!AutoStartEnabled || Seen || !CanLoad(TutorialScene)) return false;
            Load(TutorialScene);
            return true;
        }

        public static void OpenTutorial()
        {
            checkedThisSession = true;
            Load(TutorialScene);
        }

        public static void OpenHiking()
        {
            checkedThisSession = true;
            Load(HikingScene);
        }

        public static bool CanLoad(string scene)
        {
            return Application.CanStreamedLevelBeLoaded(scene);
        }

        static void Load(string scene)
        {
            if (!CanLoad(scene))
            {
                Debug.LogWarning("[SplintIt] Scene '" + scene + "' is not in Build Settings.");
                return;
            }
            Time.timeScale = 1f;
            SceneManager.LoadScene(scene);
        }
    }
}
