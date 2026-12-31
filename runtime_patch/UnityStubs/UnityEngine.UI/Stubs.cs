using System.Collections.Generic;
using System.Reflection;

[assembly: AssemblyVersion("1.0.0.0")]

namespace UnityEngine.UI
{
    public abstract class Graphic : MonoBehaviour
    {
        public virtual Color color { get; set; }
        public virtual bool raycastTarget { get; set; }
        public RectTransform rectTransform { get { return null; } }
    }

    public class Text : Graphic
    {
        public virtual string text { get; set; }
        public Font font { get; set; }
        public int fontSize { get; set; }
        public TextAnchor alignment { get; set; }
        public bool supportRichText { get; set; }
        public bool resizeTextForBestFit { get; set; }
        public int resizeTextMinSize { get; set; }
        public int resizeTextMaxSize { get; set; }
        public HorizontalWrapMode horizontalOverflow { get; set; }
        public VerticalWrapMode verticalOverflow { get; set; }
    }

    public class Dropdown : MonoBehaviour
    {
        public class OptionData
        {
            public string text { get; set; }
        }

        public List<OptionData> options { get; set; }
        public void RefreshShownValue() { }
    }
}
