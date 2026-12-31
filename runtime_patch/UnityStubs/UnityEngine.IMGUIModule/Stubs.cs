using System.Reflection;

[assembly: AssemblyVersion("0.0.0.0")]

namespace UnityEngine
{
    public class GUILayoutOption { }

    public class GUIContent
    {
        public static GUIContent none = new GUIContent();
        public string text { get; set; }
        public Texture image { get; set; }
        public string tooltip { get; set; }
        public GUIContent() { }
        public GUIContent(string text, Texture image, string tooltip) { }
    }

    public class GUIStyle
    {
        public GUIStyle() { }
        public GUIStyle(GUIStyle other) { }
        public Font font { get; set; }
        public bool wordWrap { get; set; }
    }

    public class GUISkin : Object
    {
        public GUIStyle box { get; set; }
        public GUIStyle button { get; set; }
        public GUIStyle label { get; set; }
        public GUIStyle toggle { get; set; }
        public GUIStyle window { get; set; }
    }

    public static class GUI
    {
        public delegate void WindowFunction(int id);
        public static GUISkin skin { get; set; }

        public static bool Button(Rect position, string text, GUIStyle style) { return false; }
        public static bool Button(Rect position, GUIContent content, GUIStyle style) { return false; }
        public static void Label(Rect position, string text, GUIStyle style) { }
        public static void Label(Rect position, GUIContent content, GUIStyle style) { }
        public static void Box(Rect position, string text, GUIStyle style) { }
        public static void Box(Rect position, GUIContent content, GUIStyle style) { }
        public static bool Toggle(Rect position, bool value, string text, GUIStyle style) { return value; }
        public static bool Toggle(Rect position, bool value, GUIContent content, GUIStyle style) { return value; }
        public static Rect Window(int id, Rect clientRect, WindowFunction func, string text, GUIStyle style) { return clientRect; }
        public static Rect Window(int id, Rect clientRect, WindowFunction func, GUIContent content, GUIStyle style) { return clientRect; }
        public static Rect ModalWindow(int id, Rect clientRect, WindowFunction func, string text, GUIStyle style) { return clientRect; }
        public static Rect ModalWindow(int id, Rect clientRect, WindowFunction func, GUIContent content, GUIStyle style) { return clientRect; }
        public static int Toolbar(Rect position, int selected, string[] texts, GUIStyle style) { return selected; }
        public static int Toolbar(Rect position, int selected, GUIContent[] contents, GUIStyle style) { return selected; }
        public static int SelectionGrid(Rect position, int selected, string[] texts, int xCount, GUIStyle style) { return selected; }
        public static int SelectionGrid(Rect position, int selected, GUIContent[] contents, int xCount, GUIStyle style) { return selected; }
    }

    public static class GUILayout
    {
        public static bool Button(string text, GUIStyle style, params GUILayoutOption[] options) { return false; }
        public static bool Button(GUIContent content, GUIStyle style, params GUILayoutOption[] options) { return false; }
        public static void Label(string text, GUIStyle style, params GUILayoutOption[] options) { }
        public static void Label(GUIContent content, GUIStyle style, params GUILayoutOption[] options) { }
        public static void Box(string text, GUIStyle style, params GUILayoutOption[] options) { }
        public static void Box(GUIContent content, GUIStyle style, params GUILayoutOption[] options) { }
        public static bool Toggle(bool value, string text, GUIStyle style, params GUILayoutOption[] options) { return value; }
        public static bool Toggle(bool value, GUIContent content, GUIStyle style, params GUILayoutOption[] options) { return value; }
        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, string text, GUIStyle style, params GUILayoutOption[] options) { return screenRect; }
        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, GUIContent content, GUIStyle style, params GUILayoutOption[] options) { return screenRect; }
        public static int Toolbar(int selected, string[] texts, GUIStyle style, params GUILayoutOption[] options) { return selected; }
        public static int Toolbar(int selected, GUIContent[] contents, GUIStyle style, params GUILayoutOption[] options) { return selected; }
        public static int SelectionGrid(int selected, string[] texts, int xCount, GUIStyle style, params GUILayoutOption[] options) { return selected; }
        public static int SelectionGrid(int selected, GUIContent[] contents, int xCount, GUIStyle style, params GUILayoutOption[] options) { return selected; }
    }
}
