using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SplintIt
{
    public class UiAccent : MonoBehaviour
    {
        public Graphic[] tinted;
        public TMP_Text title;

        public void Set(Color color, string label)
        {
            if (tinted != null)
            {
                foreach (var g in tinted)
                {
                    if (g == null) continue;
                    g.color = new Color(color.r, color.g, color.b, g.color.a);
                }
            }
            if (title != null && label != null) title.text = label;
        }
    }
}
