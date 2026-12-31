using System.Reflection;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

[assembly: AssemblyVersion("0.0.0.0")]

namespace TMPro
{
    public enum AtlasPopulationMode
    {
        Static = 0,
        Dynamic = 1,
    }

    public enum TextAlignmentOptions
    {
        TopLeft = 257,
        Top = 258,
        TopRight = 260,
        Left = 513,
        Center = 514,
        Right = 516,
        BottomLeft = 1025,
        Bottom = 1026,
        BottomRight = 1028,
    }

    public class TMP_FontAsset : Object
    {
        public static TMP_FontAsset CreateFontAsset(
            Font font,
            int samplingPointSize,
            int atlasPadding,
            GlyphRenderMode renderMode,
            int atlasWidth,
            int atlasHeight,
            AtlasPopulationMode atlasPopulationMode,
            bool enableMultiAtlasSupport)
        {
            return null;
        }
    }

    public abstract class TMP_Text : Graphic
    {
        public virtual string text { get; set; }
        public float fontSize { get; set; }
        public float fontSizeMin { get; set; }
        public float fontSizeMax { get; set; }
        public bool enableAutoSizing { get; set; }
        public bool richText { get; set; }
        public TextAlignmentOptions alignment { get; set; }
        public new RectTransform rectTransform { get { return null; } }
        public new Transform transform { get { return null; } }
    }

    public class TextMeshProUGUI : TMP_Text
    {
    }
}
