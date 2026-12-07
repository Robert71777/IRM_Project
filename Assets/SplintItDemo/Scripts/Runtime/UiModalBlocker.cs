using UnityEngine;

namespace SplintIt
{
    public class UiModalBlocker : MonoBehaviour
    {
        public CanvasGroup behind;
        public float dimAlpha = 0.3f;

        bool applied;

        void OnEnable()
        {
            if (behind == null) return;
            behind.alpha = dimAlpha;
            behind.blocksRaycasts = false;
            applied = true;
        }

        void OnDisable()
        {
            if (behind == null || !applied) return;
            behind.alpha = 1f;
            behind.blocksRaycasts = true;
            applied = false;
        }
    }
}
