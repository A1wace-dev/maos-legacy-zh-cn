using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MaoLegacyZh
{
    public static class ZhRuntime
    {
        private sealed class TextState<T> where T : UnityEngine.Object
        {
            public T Target;
            public string Logical;
            public string Display;
        }

        private sealed class AnchorEntry
        {
            public string Anchor;
            public string Source;
        }

        private static readonly Dictionary<string, string> Translations =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> DynamicTranslations =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> TextAssetFiles =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> TextAssetCache =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly HashSet<string> FragmentSources =
            new HashSet<string>(StringComparer.Ordinal);
        private static readonly List<AnchorEntry> AnchorEntries =
            new List<AnchorEntry>();
        private static readonly Dictionary<int, TextState<TextMesh>> TextMeshStates =
            new Dictionary<int, TextState<TextMesh>>();
        private static readonly Dictionary<int, TextState<Text>> UiTextStates =
            new Dictionary<int, TextState<Text>>();
        private static readonly Dictionary<int, TextState<TMP_Text>> TmpTextStates =
            new Dictionary<int, TextState<TMP_Text>>();
        private static readonly Dictionary<int, Text> TmpUiMirrors =
            new Dictionary<int, Text>();
        private static readonly Dictionary<int, TextMesh> TmpWorldMirrors =
            new Dictionary<int, TextMesh>();
        private static readonly Dictionary<GUIStyle, GUIStyle> GuiStyles =
            new Dictionary<GUIStyle, GUIStyle>();
        private static readonly Dictionary<GUIStyle, GUIStyle> CompactGuiStyles =
            new Dictionary<GUIStyle, GUIStyle>();
        private static readonly HashSet<string> UntranslatedSamples =
            new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> AssignmentSamples =
            new HashSet<string>(StringComparer.Ordinal);

        private static bool _initialized;
        private static string _dataRoot;
        private static Font _chineseFont;
        private static TMP_FontAsset _chineseTmpFont;
        private static bool _tmpFontCreationFailed;
        private static string[] _replacementKeys = new string[0];

        public static void Initialize()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            try
            {
                PlayerPrefs.SetInt("language", 0);
                PlayerPrefs.Save();

                string gameRoot = Directory.GetParent(Application.dataPath).FullName;
                _dataRoot = Path.Combine(gameRoot, "MaoLegacyZH");
                LoadStringMap(Path.Combine(_dataRoot, "strings.map"));
                LoadFragmentMap(Path.Combine(_dataRoot, "fragments.map"));
                LoadAnchorMap(Path.Combine(_dataRoot, "anchors.map"));
                LoadTextAssetMap(Path.Combine(_dataRoot, "textassets.map"));
                _replacementKeys = FragmentSources
                    .Where(value => value.Length >= 4)
                    .OrderByDescending(value => value.Length)
                    .ToArray();

                GameObject host = new GameObject("__MaoLegacyZhRuntime");
                host.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(host);
                host.AddComponent<ZhRuntimeBehaviour>();

                Debug.Log(string.Format(
                    "[MaoLegacyZH] initialized: {0} strings, {1} text assets, {2} anchors",
                    Translations.Count,
                    TextAssetFiles.Count,
                    AnchorEntries.Count));
            }
            catch (Exception exception)
            {
                Debug.LogError("[MaoLegacyZH] initialization failed: " + exception);
            }
        }

        public static int GetInt(string key)
        {
            Initialize();
            return string.Equals(key, "language", StringComparison.Ordinal)
                ? 0
                : PlayerPrefs.GetInt(key);
        }

        public static int GetInt(string key, int defaultValue)
        {
            Initialize();
            return string.Equals(key, "language", StringComparison.Ordinal)
                ? 0
                : PlayerPrefs.GetInt(key, defaultValue);
        }

        public static string Format(string format, object arg0)
        {
            string logical = string.Format(format, arg0);
            RegisterFormatted(logical, format, null, new[] { arg0 });
            return logical;
        }

        public static string Format(string format, object arg0, object arg1)
        {
            string logical = string.Format(format, arg0, arg1);
            RegisterFormatted(logical, format, null, new[] { arg0, arg1 });
            return logical;
        }

        public static string Format(string format, object arg0, object arg1, object arg2)
        {
            string logical = string.Format(format, arg0, arg1, arg2);
            RegisterFormatted(logical, format, null, new[] { arg0, arg1, arg2 });
            return logical;
        }

        public static string Format(string format, object[] args)
        {
            string logical = string.Format(format, args);
            RegisterFormatted(logical, format, null, args);
            return logical;
        }

        public static string Format(IFormatProvider provider, string format, object arg0)
        {
            string logical = string.Format(provider, format, arg0);
            RegisterFormatted(logical, format, provider, new[] { arg0 });
            return logical;
        }

        public static string Format(IFormatProvider provider, string format, object arg0, object arg1)
        {
            string logical = string.Format(provider, format, arg0, arg1);
            RegisterFormatted(logical, format, provider, new[] { arg0, arg1 });
            return logical;
        }

        public static string Format(IFormatProvider provider, string format, object arg0, object arg1, object arg2)
        {
            string logical = string.Format(provider, format, arg0, arg1, arg2);
            RegisterFormatted(logical, format, provider, new[] { arg0, arg1, arg2 });
            return logical;
        }

        public static string Format(IFormatProvider provider, string format, object[] args)
        {
            string logical = string.Format(provider, format, args);
            RegisterFormatted(logical, format, provider, args);
            return logical;
        }

        public static bool GuiButton(Rect position, string text)
        {
            string display = Display(text);
            return GUI.Button(position, display, ChineseStyle(GUI.skin.button, display));
        }

        public static bool GuiButton(Rect position, string text, GUIStyle style)
        {
            string display = Display(text);
            return GUI.Button(position, display, ChineseStyle(style, display));
        }

        public static bool GuiButton(Rect position, GUIContent content)
        {
            GUIContent display = DisplayContent(content);
            return GUI.Button(position, display, ChineseStyle(GUI.skin.button, display.text));
        }

        public static bool GuiButton(Rect position, GUIContent content, GUIStyle style)
        {
            GUIContent display = DisplayContent(content);
            return GUI.Button(position, display, ChineseStyle(style, display.text));
        }

        public static void GuiLabel(Rect position, string text)
        {
            string display = Display(text);
            GUI.Label(position, display, ChineseStyle(GUI.skin.label, display));
        }

        public static void GuiLabel(Rect position, string text, GUIStyle style)
        {
            string display = Display(text);
            GUI.Label(position, display, ChineseStyle(style, display));
        }

        public static void GuiLabel(Rect position, GUIContent content)
        {
            GUIContent display = DisplayContent(content);
            GUI.Label(position, display, ChineseStyle(GUI.skin.label, display.text));
        }

        public static void GuiLabel(Rect position, GUIContent content, GUIStyle style)
        {
            GUIContent display = DisplayContent(content);
            GUI.Label(position, display, ChineseStyle(style, display.text));
        }

        public static void GuiBox(Rect position, string text)
        {
            string display = Display(text);
            GUI.Box(position, display, ChineseStyle(GUI.skin.box, display));
        }

        public static void GuiBox(Rect position, string text, GUIStyle style)
        {
            string display = Display(text);
            GUI.Box(position, display, ChineseStyle(style, display));
        }

        public static void GuiBox(Rect position, GUIContent content)
        {
            GUIContent display = DisplayContent(content);
            GUI.Box(position, display, ChineseStyle(GUI.skin.box, display.text));
        }

        public static void GuiBox(Rect position, GUIContent content, GUIStyle style)
        {
            GUIContent display = DisplayContent(content);
            GUI.Box(position, display, ChineseStyle(style, display.text));
        }

        public static bool GuiToggle(Rect position, bool value, string text)
        {
            string display = Display(text);
            return GUI.Toggle(position, value, display, ChineseStyle(GUI.skin.toggle, display));
        }

        public static bool GuiToggle(Rect position, bool value, string text, GUIStyle style)
        {
            string display = Display(text);
            return GUI.Toggle(position, value, display, ChineseStyle(style, display));
        }

        public static bool GuiToggle(Rect position, bool value, GUIContent content)
        {
            GUIContent display = DisplayContent(content);
            return GUI.Toggle(position, value, display, ChineseStyle(GUI.skin.toggle, display.text));
        }

        public static bool GuiToggle(Rect position, bool value, GUIContent content, GUIStyle style)
        {
            GUIContent display = DisplayContent(content);
            return GUI.Toggle(position, value, display, ChineseStyle(style, display.text));
        }

        public static Rect GuiWindow(int id, Rect clientRect, GUI.WindowFunction function, string text)
        {
            string display = Display(text);
            return GUI.Window(id, clientRect, function, display, ChineseStyle(GUI.skin.window, display));
        }

        public static Rect GuiWindow(
            int id,
            Rect clientRect,
            GUI.WindowFunction function,
            string text,
            GUIStyle style)
        {
            string display = Display(text);
            return GUI.Window(id, clientRect, function, display, ChineseStyle(style, display));
        }

        public static Rect GuiWindow(
            int id,
            Rect clientRect,
            GUI.WindowFunction function,
            GUIContent content)
        {
            GUIContent display = DisplayContent(content);
            return GUI.Window(id, clientRect, function, display, ChineseStyle(GUI.skin.window, display.text));
        }

        public static Rect GuiWindow(
            int id,
            Rect clientRect,
            GUI.WindowFunction function,
            GUIContent content,
            GUIStyle style)
        {
            GUIContent display = DisplayContent(content);
            return GUI.Window(id, clientRect, function, display, ChineseStyle(style, display.text));
        }

        public static Rect GuiModalWindow(int id, Rect clientRect, GUI.WindowFunction function, string text)
        {
            string display = Display(text);
            return GUI.ModalWindow(id, clientRect, function, display, ChineseStyle(GUI.skin.window, display));
        }

        public static Rect GuiModalWindow(
            int id,
            Rect clientRect,
            GUI.WindowFunction function,
            string text,
            GUIStyle style)
        {
            string display = Display(text);
            return GUI.ModalWindow(id, clientRect, function, display, ChineseStyle(style, display));
        }

        public static Rect GuiModalWindow(
            int id,
            Rect clientRect,
            GUI.WindowFunction function,
            GUIContent content)
        {
            GUIContent display = DisplayContent(content);
            return GUI.ModalWindow(id, clientRect, function, display, ChineseStyle(GUI.skin.window, display.text));
        }

        public static Rect GuiModalWindow(
            int id,
            Rect clientRect,
            GUI.WindowFunction function,
            GUIContent content,
            GUIStyle style)
        {
            GUIContent display = DisplayContent(content);
            return GUI.ModalWindow(id, clientRect, function, display, ChineseStyle(style, display.text));
        }

        public static int GuiToolbar(Rect position, int selected, string[] texts)
        {
            string[] display = DisplayStrings(texts);
            return GUI.Toolbar(position, selected, display, ChineseStyle(GUI.skin.button, JoinForFont(display)));
        }

        public static int GuiToolbar(Rect position, int selected, string[] texts, GUIStyle style)
        {
            string[] display = DisplayStrings(texts);
            return GUI.Toolbar(position, selected, display, ChineseStyle(style, JoinForFont(display)));
        }

        public static int GuiToolbar(Rect position, int selected, GUIContent[] contents)
        {
            GUIContent[] display = DisplayContents(contents);
            return GUI.Toolbar(position, selected, display, ChineseStyle(GUI.skin.button, JoinForFont(display)));
        }

        public static int GuiToolbar(Rect position, int selected, GUIContent[] contents, GUIStyle style)
        {
            GUIContent[] display = DisplayContents(contents);
            return GUI.Toolbar(position, selected, display, ChineseStyle(style, JoinForFont(display)));
        }

        public static int GuiSelectionGrid(Rect position, int selected, string[] texts, int columns)
        {
            string[] display = DisplayStrings(texts);
            return GUI.SelectionGrid(
                position,
                selected,
                display,
                columns,
                ChineseStyle(GUI.skin.button, JoinForFont(display)));
        }

        public static int GuiSelectionGrid(
            Rect position,
            int selected,
            string[] texts,
            int columns,
            GUIStyle style)
        {
            string[] display = DisplayStrings(texts);
            return GUI.SelectionGrid(position, selected, display, columns, ChineseStyle(style, JoinForFont(display)));
        }

        public static int GuiSelectionGrid(
            Rect position,
            int selected,
            GUIContent[] contents,
            int columns)
        {
            GUIContent[] display = DisplayContents(contents);
            return GUI.SelectionGrid(
                position,
                selected,
                display,
                columns,
                ChineseStyle(GUI.skin.button, JoinForFont(display)));
        }

        public static int GuiSelectionGrid(
            Rect position,
            int selected,
            GUIContent[] contents,
            int columns,
            GUIStyle style)
        {
            GUIContent[] display = DisplayContents(contents);
            return GUI.SelectionGrid(position, selected, display, columns, ChineseStyle(style, JoinForFont(display)));
        }

        public static bool GuiButton(string text, params GUILayoutOption[] options)
        {
            string display = Display(text);
            return GUILayout.Button(display, ChineseStyle(GUI.skin.button, display), options);
        }

        public static bool GuiButton(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            string display = Display(text);
            return GUILayout.Button(display, ChineseStyle(style, display), options);
        }

        public static bool GuiButton(GUIContent content, params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            return GUILayout.Button(display, ChineseStyle(GUI.skin.button, display.text), options);
        }

        public static bool GuiButton(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            return GUILayout.Button(display, ChineseStyle(style, display.text), options);
        }

        public static void GuiLabel(string text, params GUILayoutOption[] options)
        {
            string display = Display(text);
            GUILayout.Label(display, ChineseStyle(GUI.skin.label, display), options);
        }

        public static void GuiLabel(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            string display = Display(text);
            GUILayout.Label(display, ChineseStyle(style, display), options);
        }

        public static void GuiLabel(GUIContent content, params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            GUILayout.Label(display, ChineseStyle(GUI.skin.label, display.text), options);
        }

        public static void GuiLabel(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            GUILayout.Label(display, ChineseStyle(style, display.text), options);
        }

        public static void GuiBox(string text, params GUILayoutOption[] options)
        {
            string display = Display(text);
            GUILayout.Box(display, ChineseStyle(GUI.skin.box, display), options);
        }

        public static void GuiBox(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            string display = Display(text);
            GUILayout.Box(display, ChineseStyle(style, display), options);
        }

        public static void GuiBox(GUIContent content, params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            GUILayout.Box(display, ChineseStyle(GUI.skin.box, display.text), options);
        }

        public static void GuiBox(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            GUILayout.Box(display, ChineseStyle(style, display.text), options);
        }

        public static bool GuiToggle(bool value, string text, params GUILayoutOption[] options)
        {
            string display = Display(text);
            return GUILayout.Toggle(value, display, ChineseStyle(GUI.skin.toggle, display), options);
        }

        public static bool GuiToggle(
            bool value,
            string text,
            GUIStyle style,
            params GUILayoutOption[] options)
        {
            string display = Display(text);
            return GUILayout.Toggle(value, display, ChineseStyle(style, display), options);
        }

        public static bool GuiToggle(bool value, GUIContent content, params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            return GUILayout.Toggle(value, display, ChineseStyle(GUI.skin.toggle, display.text), options);
        }

        public static bool GuiToggle(
            bool value,
            GUIContent content,
            GUIStyle style,
            params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            return GUILayout.Toggle(value, display, ChineseStyle(style, display.text), options);
        }

        public static Rect GuiWindow(
            int id,
            Rect screenRect,
            GUI.WindowFunction function,
            string text,
            params GUILayoutOption[] options)
        {
            string display = Display(text);
            return GUILayout.Window(
                id,
                screenRect,
                function,
                display,
                ChineseStyle(GUI.skin.window, display),
                options);
        }

        public static Rect GuiWindow(
            int id,
            Rect screenRect,
            GUI.WindowFunction function,
            string text,
            GUIStyle style,
            params GUILayoutOption[] options)
        {
            string display = Display(text);
            return GUILayout.Window(id, screenRect, function, display, ChineseStyle(style, display), options);
        }

        public static Rect GuiWindow(
            int id,
            Rect screenRect,
            GUI.WindowFunction function,
            GUIContent content,
            params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            return GUILayout.Window(
                id,
                screenRect,
                function,
                display,
                ChineseStyle(GUI.skin.window, display.text),
                options);
        }

        public static Rect GuiWindow(
            int id,
            Rect screenRect,
            GUI.WindowFunction function,
            GUIContent content,
            GUIStyle style,
            params GUILayoutOption[] options)
        {
            GUIContent display = DisplayContent(content);
            return GUILayout.Window(id, screenRect, function, display, ChineseStyle(style, display.text), options);
        }

        public static int GuiToolbar(int selected, string[] texts, params GUILayoutOption[] options)
        {
            string[] display = DisplayStrings(texts);
            return GUILayout.Toolbar(
                selected,
                display,
                ChineseStyle(GUI.skin.button, JoinForFont(display)),
                options);
        }

        public static int GuiToolbar(
            int selected,
            string[] texts,
            GUIStyle style,
            params GUILayoutOption[] options)
        {
            string[] display = DisplayStrings(texts);
            return GUILayout.Toolbar(selected, display, ChineseStyle(style, JoinForFont(display)), options);
        }

        public static int GuiToolbar(int selected, GUIContent[] contents, params GUILayoutOption[] options)
        {
            GUIContent[] display = DisplayContents(contents);
            return GUILayout.Toolbar(
                selected,
                display,
                ChineseStyle(GUI.skin.button, JoinForFont(display)),
                options);
        }

        public static int GuiToolbar(
            int selected,
            GUIContent[] contents,
            GUIStyle style,
            params GUILayoutOption[] options)
        {
            GUIContent[] display = DisplayContents(contents);
            return GUILayout.Toolbar(selected, display, ChineseStyle(style, JoinForFont(display)), options);
        }

        public static int GuiSelectionGrid(
            int selected,
            string[] texts,
            int columns,
            params GUILayoutOption[] options)
        {
            string[] display = DisplayStrings(texts);
            return GUILayout.SelectionGrid(
                selected,
                display,
                columns,
                ChineseStyle(GUI.skin.button, JoinForFont(display)),
                options);
        }

        public static int GuiSelectionGrid(
            int selected,
            string[] texts,
            int columns,
            GUIStyle style,
            params GUILayoutOption[] options)
        {
            string[] display = DisplayStrings(texts);
            return GUILayout.SelectionGrid(
                selected,
                display,
                columns,
                ChineseStyle(style, JoinForFont(display)),
                options);
        }

        public static int GuiSelectionGrid(
            int selected,
            GUIContent[] contents,
            int columns,
            params GUILayoutOption[] options)
        {
            GUIContent[] display = DisplayContents(contents);
            return GUILayout.SelectionGrid(
                selected,
                display,
                columns,
                ChineseStyle(GUI.skin.button, JoinForFont(display)),
                options);
        }

        public static int GuiSelectionGrid(
            int selected,
            GUIContent[] contents,
            int columns,
            GUIStyle style,
            params GUILayoutOption[] options)
        {
            GUIContent[] display = DisplayContents(contents);
            return GUILayout.SelectionGrid(
                selected,
                display,
                columns,
                ChineseStyle(style, JoinForFont(display)),
                options);
        }

        public static string GetText(TextAsset asset)
        {
            Initialize();
            if (asset == null)
            {
                return string.Empty;
            }

            string cached;
            if (TextAssetCache.TryGetValue(asset.name, out cached))
            {
                return cached;
            }

            string relativePath;
            if (!TextAssetFiles.TryGetValue(asset.name, out relativePath))
            {
                return asset.text;
            }

            try
            {
                string path = Path.Combine(_dataRoot, relativePath);
                string text = File.ReadAllText(path, new UTF8Encoding(false));
                TextAssetCache[asset.name] = text;
                return text;
            }
            catch (Exception exception)
            {
                Debug.LogError("[MaoLegacyZH] failed to read TextAsset " + asset.name + ": " + exception);
                return asset.text;
            }
        }

        public static void SetText(TextMesh textMesh, string logicalText)
        {
            Initialize();
            if (textMesh == null)
            {
                return;
            }

            string displayText = Translate(logicalText);
            LogAssignment("TextMesh", textMesh.name, logicalText, displayText,
                "anchor=" + textMesh.anchor + ", alignment=" + textMesh.alignment);
            textMesh.text = displayText;
            Remember(TextMeshStates, textMesh, logicalText, displayText);
            EnsureFont(textMesh, displayText);
        }

        public static string GetText(TextMesh textMesh)
        {
            Initialize();
            if (textMesh == null)
            {
                return string.Empty;
            }

            string current = textMesh.text;
            TextState<TextMesh> state;
            if (TextMeshStates.TryGetValue(textMesh.GetInstanceID(), out state)
                && state.Target == textMesh
                && string.Equals(state.Display, current, StringComparison.Ordinal))
            {
                return state.Logical;
            }

            return current;
        }

        public static void SetText(Text uiText, string logicalText)
        {
            Initialize();
            if (uiText == null)
            {
                return;
            }

            string displayText = Translate(logicalText);
            LogAssignment("UI.Text", uiText.name, logicalText, displayText,
                "alignment=" + uiText.alignment);
            uiText.text = displayText;
            Remember(UiTextStates, uiText, logicalText, displayText);
            EnsureFont(uiText, displayText);
        }

        public static string GetText(Text uiText)
        {
            Initialize();
            if (uiText == null)
            {
                return string.Empty;
            }

            string current = uiText.text;
            TextState<Text> state;
            if (UiTextStates.TryGetValue(uiText.GetInstanceID(), out state)
                && state.Target == uiText
                && string.Equals(state.Display, current, StringComparison.Ordinal))
            {
                return state.Logical;
            }

            return current;
        }

        public static void SetText(TMP_Text tmpText, string logicalText)
        {
            Initialize();
            if (tmpText == null)
            {
                return;
            }

            string displayText = Translate(logicalText);
            LogAssignment("TMP", tmpText.name, logicalText, displayText,
                "alignment=" + tmpText.alignment);
            tmpText.text = displayText;
            Remember(TmpTextStates, tmpText, logicalText, displayText);
            EnsureFont(tmpText, displayText);
        }

        public static string GetText(TMP_Text tmpText)
        {
            Initialize();
            if (tmpText == null)
            {
                return string.Empty;
            }

            string current = tmpText.text;
            TextState<TMP_Text> state;
            if (TmpTextStates.TryGetValue(tmpText.GetInstanceID(), out state)
                && state.Target == tmpText
                && string.Equals(state.Display, current, StringComparison.Ordinal))
            {
                return state.Logical;
            }

            return current;
        }

        internal static void RefreshAll()
        {
            Initialize();
            foreach (TextMesh textMesh in Resources.FindObjectsOfTypeAll<TextMesh>())
            {
                Refresh(textMesh);
            }

            foreach (Text uiText in Resources.FindObjectsOfTypeAll<Text>())
            {
                Refresh(uiText);
            }

            foreach (TMP_Text tmpText in Resources.FindObjectsOfTypeAll<TMP_Text>())
            {
                Refresh(tmpText);
            }

            foreach (Dropdown dropdown in Resources.FindObjectsOfTypeAll<Dropdown>())
            {
                Refresh(dropdown);
            }
        }

        private static void Refresh(TextMesh textMesh)
        {
            if (textMesh == null)
            {
                return;
            }

            int id = textMesh.GetInstanceID();
            string current = textMesh.text;
            TextState<TextMesh> state;
            if (TextMeshStates.TryGetValue(id, out state)
                && state.Target == textMesh
                && string.Equals(state.Display, current, StringComparison.Ordinal))
            {
                EnsureFont(textMesh, current);
                return;
            }

            string translated = Translate(current);
            if (!string.Equals(current, translated, StringComparison.Ordinal))
            {
                textMesh.text = translated;
                Remember(TextMeshStates, textMesh, current, translated);
            }
            EnsureFont(textMesh, translated);
        }

        private static void Refresh(Text uiText)
        {
            if (uiText == null)
            {
                return;
            }

            int id = uiText.GetInstanceID();
            string current = uiText.text;
            TextState<Text> state;
            if (UiTextStates.TryGetValue(id, out state)
                && state.Target == uiText
                && string.Equals(state.Display, current, StringComparison.Ordinal))
            {
                EnsureFont(uiText, current);
                return;
            }

            string translated = Translate(current);
            if (!string.Equals(current, translated, StringComparison.Ordinal))
            {
                uiText.text = translated;
                Remember(UiTextStates, uiText, current, translated);
            }
            EnsureFont(uiText, translated);
        }

        private static void Refresh(Dropdown dropdown)
        {
            if (dropdown == null || dropdown.options == null)
            {
                return;
            }

            bool changed = false;
            foreach (Dropdown.OptionData option in dropdown.options)
            {
                if (option == null)
                {
                    continue;
                }

                string current = option.text;
                string translated = Translate(current);
                if (!string.Equals(current, translated, StringComparison.Ordinal))
                {
                    option.text = translated;
                    changed = true;
                }
            }

            if (changed)
            {
                dropdown.RefreshShownValue();
            }
        }

        private static void Refresh(TMP_Text tmpText)
        {
            if (tmpText == null)
            {
                return;
            }

            int id = tmpText.GetInstanceID();
            string current = tmpText.text;
            TextState<TMP_Text> state;
            if (TmpTextStates.TryGetValue(id, out state)
                && state.Target == tmpText
                && string.Equals(state.Display, current, StringComparison.Ordinal))
            {
                EnsureFont(tmpText, current);
                return;
            }

            string translated = Translate(current);
            if (!string.Equals(current, translated, StringComparison.Ordinal))
            {
                tmpText.text = translated;
                Remember(TmpTextStates, tmpText, current, translated);
            }
            EnsureFont(tmpText, translated);
        }

        private static void Remember<T>(
            Dictionary<int, TextState<T>> states,
            T target,
            string logical,
            string display) where T : UnityEngine.Object
        {
            int id = target.GetInstanceID();
            if (string.Equals(logical, display, StringComparison.Ordinal))
            {
                states.Remove(id);
                return;
            }

            states[id] = new TextState<T>
            {
                Target = target,
                Logical = logical ?? string.Empty,
                Display = display ?? string.Empty,
            };
        }

        private static string Translate(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value ?? string.Empty;
            }

            string translated;
            if (Translations.TryGetValue(value, out translated))
            {
                return FinalizeTranslation(value, translated);
            }

            lock (DynamicTranslations)
            {
                if (DynamicTranslations.TryGetValue(value, out translated))
                {
                    return FinalizeTranslation(value, translated);
                }
            }

            if (value.Length >= 80 && ContainsLatin(value))
            {
                foreach (AnchorEntry entry in AnchorEntries)
                {
                    if (entry.Source.Length * 2 >= value.Length
                        && entry.Source.Length <= value.Length * 2
                        && value.IndexOf(entry.Anchor, StringComparison.Ordinal) >= 0
                        && Translations.TryGetValue(entry.Source, out translated))
                    {
                        return FinalizeTranslation(value, translated);
                    }
                }
            }

            string result = value;
            foreach (string source in _replacementKeys)
            {
                if (result.IndexOf(source, StringComparison.Ordinal) >= 0)
                {
                    result = result.Replace(source, Translations[source]);
                }
            }
            return FinalizeTranslation(value, result);
        }

        private static string FinalizeTranslation(string logical, string display)
        {
            string result = string.Equals(logical, display, StringComparison.Ordinal)
                ? display
                : MatchLineBreaks(logical, display);
            LogUntranslatedLongText(logical, result);
            return result;
        }

        private static void LogUntranslatedLongText(string logical, string display)
        {
            if (string.IsNullOrEmpty(display) || display.Length < 80 || UntranslatedSamples.Count >= 120)
            {
                return;
            }

            bool insideTag = false;
            int latinLetters = 0;
            int latinWords = 0;
            int wordLength = 0;
            foreach (char character in display)
            {
                if (character == '<')
                {
                    insideTag = true;
                    if (wordLength >= 3) latinWords++;
                    wordLength = 0;
                    continue;
                }
                if (character == '>')
                {
                    insideTag = false;
                    continue;
                }
                if (insideTag)
                {
                    continue;
                }
                if ((character >= 'A' && character <= 'Z') || (character >= 'a' && character <= 'z'))
                {
                    latinLetters++;
                    wordLength++;
                }
                else
                {
                    if (wordLength >= 3) latinWords++;
                    wordLength = 0;
                }
            }
            if (wordLength >= 3) latinWords++;
            if (latinLetters < 24 || latinWords < 5)
            {
                return;
            }

            string key = logical.Length <= 96 ? logical : logical.Substring(0, 96);
            if (!UntranslatedSamples.Add(key))
            {
                return;
            }
            Debug.LogWarning(
                "[MaoLegacyZH][untranslated-long] logical=" + EscapeForLog(logical)
                + " | display=" + EscapeForLog(display));
        }

        private static string EscapeForLog(string value)
        {
            string compact = (value ?? string.Empty).Replace("\r", "").Replace("\n", "\\n");
            return compact.Length <= 1200 ? compact : compact.Substring(0, 1200) + "...";
        }

        private static void LogAssignment(
            string component,
            string objectName,
            string logical,
            string display,
            string details)
        {
            if (AssignmentSamples.Count >= 120
                || (logical ?? string.Empty).Length < 60
                || string.Equals(logical, display, StringComparison.Ordinal))
            {
                return;
            }

            string key = component + "|" + objectName + "|"
                + (logical.Length <= 80 ? logical : logical.Substring(0, 80));
            if (!AssignmentSamples.Add(key))
            {
                return;
            }
            Debug.LogWarning(string.Format(
                "[MaoLegacyZH][assignment] component={0}, name={1}, {2}, logical={3} | display={4}",
                component,
                objectName,
                details,
                EscapeForLog(logical),
                EscapeForLog(display)));
        }

        private static string MatchLineBreaks(string logical, string display)
        {
            int sourceLines = logical.Count(character => character == '\n') + 1;
            int currentLines = display.Count(character => character == '\n') + 1;

            List<int> safePositions = new List<int>();
            List<int> punctuationPositions = new List<int>();
            bool insideTag = false;
            for (int index = 0; index < display.Length; index++)
            {
                char character = display[index];
                if (character == '<')
                {
                    insideTag = true;
                }
                if (!insideTag && character != '\r' && character != '\n')
                {
                    safePositions.Add(index + 1);
                    if ("，。；！？、：,.;!?".IndexOf(character) >= 0)
                    {
                        punctuationPositions.Add(index + 1);
                    }
                }
                if (character == '>')
                {
                    insideTag = false;
                }
            }
            int automaticLines = Math.Max(1, (safePositions.Count + 47) / 48);
            int desiredLines = Math.Max(sourceLines, automaticLines);
            if (desiredLines <= currentLines || display.Length < desiredLines * 4)
            {
                return display;
            }
            if (safePositions.Count < desiredLines)
            {
                return display;
            }

            HashSet<int> breaks = new HashSet<int>();
            int neededBreaks = desiredLines - currentLines;
            for (int line = 1; line <= neededBreaks; line++)
            {
                int visibleTarget = line * safePositions.Count / (neededBreaks + 1);
                int ideal = safePositions[Math.Min(visibleTarget, safePositions.Count - 1)];
                int selected = punctuationPositions
                    .Where(position => position > 0 && !breaks.Contains(position))
                    .OrderBy(position => Math.Abs(position - ideal))
                    .FirstOrDefault(position => Math.Abs(position - ideal) <= 12);
                if (selected == 0)
                {
                    selected = ideal;
                }
                breaks.Add(selected);
            }

            StringBuilder builder = new StringBuilder(display.Length + breaks.Count);
            for (int index = 0; index < display.Length; index++)
            {
                builder.Append(display[index]);
                if (breaks.Contains(index + 1))
                {
                    builder.Append('\n');
                }
            }
            return builder.ToString();
        }

        private static string Display(string value)
        {
            Initialize();
            return Translate(value);
        }

        public static string PrepareForLayout(string value, int requestedLineLength)
        {
            string display = Display(value);
            int lineLength = Math.Max(12, Math.Min(46, requestedLineLength));
            return ReflowHanForLayout(display, lineLength);
        }

        private static string ReflowHanForLayout(string value, int lineLength)
        {
            if (string.IsNullOrEmpty(value) || !ContainsHan(value))
            {
                return value ?? string.Empty;
            }

            string normalized = value.Replace("\r", string.Empty);
            int visibleTotal = normalized.Count(character => character != '\n');
            if (visibleTotal <= lineLength)
            {
                return normalized;
            }

            StringBuilder builder = new StringBuilder(normalized.Length + normalized.Length / lineLength);
            int visible = 0;
            bool insideTag = false;
            for (int index = 0; index < normalized.Length; index++)
            {
                char character = normalized[index];
                if (character == '<')
                {
                    insideTag = true;
                    builder.Append(character);
                    continue;
                }
                if (insideTag)
                {
                    builder.Append(character);
                    if (character == '>')
                    {
                        insideTag = false;
                    }
                    continue;
                }
                if (character == '\n')
                {
                    if (index + 1 < normalized.Length && normalized[index + 1] == '\n')
                    {
                        builder.Append("\n\n");
                        visible = 0;
                        index++;
                    }
                    continue;
                }

                builder.Append(character);
                visible++;
                bool naturalBreak = "，。；！？、：,.;!?".IndexOf(character) >= 0
                    && visible >= lineLength - 8;
                if (visible >= lineLength || naturalBreak)
                {
                    builder.Append('\n');
                    visible = 0;
                }
            }
            return builder.ToString().TrimEnd('\n');
        }

        private static GUIContent DisplayContent(GUIContent content)
        {
            if (content == null)
            {
                return GUIContent.none;
            }

            string text = Display(content.text);
            string tooltip = Display(content.tooltip);
            if (string.Equals(text, content.text, StringComparison.Ordinal)
                && string.Equals(tooltip, content.tooltip, StringComparison.Ordinal))
            {
                return content;
            }
            return new GUIContent(text, content.image, tooltip);
        }

        private static string[] DisplayStrings(string[] values)
        {
            if (values == null)
            {
                return null;
            }
            string[] display = new string[values.Length];
            for (int index = 0; index < values.Length; index++)
            {
                display[index] = Display(values[index]);
            }
            return display;
        }

        private static GUIContent[] DisplayContents(GUIContent[] values)
        {
            if (values == null)
            {
                return null;
            }
            GUIContent[] display = new GUIContent[values.Length];
            for (int index = 0; index < values.Length; index++)
            {
                display[index] = DisplayContent(values[index]);
            }
            return display;
        }

        private static string JoinForFont(string[] values)
        {
            return values == null ? string.Empty : string.Join(string.Empty, values);
        }

        private static string JoinForFont(GUIContent[] values)
        {
            if (values == null)
            {
                return string.Empty;
            }
            return string.Join(
                string.Empty,
                values.Select(value => value == null ? string.Empty : value.text).ToArray());
        }

        private static GUIStyle ChineseStyle(GUIStyle style, string value)
        {
            if (style == null || !ContainsHan(value))
            {
                return style;
            }

            Font font = GetChineseFont();
            if (font == null)
            {
                return style;
            }

            bool compact = value.IndexOf('\n') < 0 && value.Length <= 24;
            if (!compact && style.font == font)
            {
                return style;
            }

            Dictionary<GUIStyle, GUIStyle> cache = compact ? CompactGuiStyles : GuiStyles;
            GUIStyle cached;
            if (!cache.TryGetValue(style, out cached) || cached.font != font)
            {
                cached = new GUIStyle(style);
                cached.font = font;
                if (compact)
                {
                    cached.wordWrap = false;
                }
                cache[style] = cached;
            }
            return cached;
        }

        private static void RegisterFormatted(
            string logical,
            string format,
            IFormatProvider provider,
            object[] args)
        {
            Initialize();
            string translatedFormat = Translate(format);
            if (string.Equals(format, translatedFormat, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                string display = provider == null
                    ? string.Format(translatedFormat, args)
                    : string.Format(provider, translatedFormat, args);
                if (string.Equals(logical, display, StringComparison.Ordinal))
                {
                    return;
                }

                lock (DynamicTranslations)
                {
                    if (DynamicTranslations.Count >= 8192)
                    {
                        DynamicTranslations.Clear();
                    }
                    DynamicTranslations[logical] = display;
                }
            }
            catch (FormatException exception)
            {
                Debug.LogError("[MaoLegacyZH] failed to format translated text: " + exception.Message);
            }
        }

        private static void EnsureFont(TextMesh textMesh, string value)
        {
            if (!ContainsHan(value))
            {
                return;
            }

            Font font = GetChineseFont();
            if (font == null || textMesh.font == font)
            {
                return;
            }

            textMesh.font = font;
            Renderer renderer = textMesh.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = font.material;
            }
        }

        private static void EnsureFont(Text uiText, string value)
        {
            if (!ContainsHan(value))
            {
                return;
            }

            Font font = GetChineseFont();
            if (font != null && uiText.font != font)
            {
                uiText.font = font;
            }

            RectTransform rect = uiText.rectTransform;
            if (value.IndexOf('\n') < 0
                && value.Length >= 36
                && rect != null
                && rect.rect.width > 0f
                && (rect.rect.width >= 500f
                    || rect.rect.height > uiText.fontSize * 2.2f))
            {
                uiText.horizontalOverflow = HorizontalWrapMode.Wrap;
                uiText.verticalOverflow = VerticalWrapMode.Overflow;
                uiText.resizeTextForBestFit = false;
            }

            if (value.IndexOf('\n') < 0
                && uiText.fontSize > 0
                && rect != null
                && rect.rect.height > 0f
                && rect.rect.height <= uiText.fontSize * 1.8f)
            {
                uiText.resizeTextForBestFit = true;
                uiText.resizeTextMinSize = Math.Max(8, uiText.fontSize / 2);
                uiText.resizeTextMaxSize = uiText.fontSize;
                uiText.verticalOverflow = VerticalWrapMode.Truncate;
            }
        }

        private static void EnsureFont(TMP_Text tmpText, string value)
        {
            if (!ContainsHan(value))
            {
                return;
            }

            int id = tmpText.GetInstanceID();
            TextMeshProUGUI tmpUi = tmpText as TextMeshProUGUI;
            if (tmpUi != null)
            {
                Text mirror;
                if (!TmpUiMirrors.TryGetValue(id, out mirror) || mirror == null)
                {
                    GameObject child = new GameObject("__MaoLegacyZhUiText");
                    RectTransform rect = child.AddComponent<RectTransform>();
                    rect.SetParent(tmpUi.rectTransform, false);
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = Vector2.one;
                    rect.offsetMin = Vector2.zero;
                    rect.offsetMax = Vector2.zero;
                    rect.pivot = tmpUi.rectTransform.pivot;
                    mirror = child.AddComponent<Text>();
                    mirror.raycastTarget = false;
                    mirror.supportRichText = tmpUi.richText;
                    mirror.horizontalOverflow = HorizontalWrapMode.Overflow;
                    mirror.verticalOverflow = VerticalWrapMode.Overflow;
                    TmpUiMirrors[id] = mirror;
                    tmpUi.enabled = false;
                    Debug.Log("[MaoLegacyZH] created legacy UI mirror for TMP text");
                }

                mirror.font = GetChineseFont();
                mirror.text = value;
                mirror.fontSize = Math.Max(1, Mathf.RoundToInt(tmpUi.fontSize));
                mirror.color = tmpUi.color;
                mirror.alignment = ConvertAlignment(tmpUi.alignment);
                mirror.resizeTextForBestFit = tmpUi.enableAutoSizing;
                if (mirror.resizeTextForBestFit)
                {
                    mirror.resizeTextMinSize = Math.Max(1, Mathf.RoundToInt(tmpUi.fontSizeMin));
                    mirror.resizeTextMaxSize = Math.Max(mirror.resizeTextMinSize, Mathf.RoundToInt(tmpUi.fontSizeMax));
                }
                return;
            }

            TextMesh worldMirror;
            if (!TmpWorldMirrors.TryGetValue(id, out worldMirror) || worldMirror == null)
            {
                GameObject child = new GameObject("__MaoLegacyZhWorldText");
                child.transform.SetParent(tmpText.transform, false);
                worldMirror = child.AddComponent<TextMesh>();
                TmpWorldMirrors[id] = worldMirror;
                tmpText.enabled = false;
                Debug.Log(string.Format(
                    "[MaoLegacyZH] created legacy world mirror: name={0}, size={1}, scale={2}, alignment={3}",
                    tmpText.name,
                    tmpText.fontSize,
                    tmpText.transform.lossyScale,
                    tmpText.alignment));
            }
            worldMirror.font = GetChineseFont();
            worldMirror.text = value;
            worldMirror.fontSize = 48;
            worldMirror.characterSize = Math.Max(0.01f, tmpText.fontSize / 48f);
            worldMirror.color = tmpText.color;
            worldMirror.anchor = ConvertAlignment(tmpText.alignment);
            int horizontal = ((int)tmpText.alignment) & 0xff;
            worldMirror.alignment = horizontal == 4
                ? TextAlignment.Right
                : horizontal == 2 ? TextAlignment.Center : TextAlignment.Left;
            Renderer renderer = worldMirror.GetComponent<Renderer>();
            if (renderer != null && worldMirror.font != null)
            {
                renderer.sharedMaterial = worldMirror.font.material;
                Renderer originalRenderer = tmpText.GetComponent<Renderer>();
                if (originalRenderer != null)
                {
                    renderer.sortingLayerID = originalRenderer.sortingLayerID;
                    renderer.sortingOrder = originalRenderer.sortingOrder + 1;
                }
            }
        }

        private static TextAnchor ConvertAlignment(TextAlignmentOptions alignment)
        {
            int value = (int)alignment;
            int horizontal = value & 0xff;
            int vertical = value & 0xff00;
            int column = horizontal == 4 ? 2 : horizontal == 2 ? 1 : 0;
            int row = vertical == 0x400 ? 2 : vertical == 0x200 ? 1 : 0;
            return (TextAnchor)(row * 3 + column);
        }

        private static TMP_FontAsset GetChineseTmpFont()
        {
            if (_chineseTmpFont != null)
            {
                return _chineseTmpFont;
            }
            if (_tmpFontCreationFailed)
            {
                return null;
            }

            Font sourceFont = GetChineseFont();
            if (sourceFont == null)
            {
                return null;
            }

            _chineseTmpFont = TMP_FontAsset.CreateFontAsset(
                sourceFont,
                48,
                6,
                UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA,
                2048,
                2048,
                AtlasPopulationMode.Dynamic,
                true);
            if (_chineseTmpFont == null)
            {
                _tmpFontCreationFailed = true;
                Debug.LogError("[MaoLegacyZH] failed to create TextMeshPro Chinese font");
                return null;
            }
            _chineseTmpFont.name = "MaoLegacyZH-TMP-" + sourceFont.name;
            Debug.Log("[MaoLegacyZH] TextMeshPro Chinese font ready");
            return _chineseTmpFont;
        }

        private static Font GetChineseFont()
        {
            if (_chineseFont != null)
            {
                return _chineseFont;
            }

            string[] preferred =
            {
                "Microsoft YaHei UI",
                "Microsoft YaHei",
                "SimHei",
                "SimSun",
                "Arial Unicode MS",
            };
            string[] installed = Font.GetOSInstalledFontNames();
            string selected = preferred.FirstOrDefault(
                candidate => installed.Any(name => string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase)));
            if (selected == null)
            {
                selected = installed.FirstOrDefault();
            }
            if (selected == null)
            {
                Debug.LogError("[MaoLegacyZH] no operating-system font is available");
                return null;
            }

            _chineseFont = Font.CreateDynamicFontFromOSFont(selected, 24);
            _chineseFont.name = "MaoLegacyZH-" + selected;
            Debug.Log("[MaoLegacyZH] using font: " + selected);
            return _chineseFont;
        }

        private static void LoadStringMap(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Chinese string map is missing", path);
            }

            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#')
                {
                    continue;
                }

                string[] fields = line.Split(new[] { '\t' }, 2);
                if (fields.Length != 2)
                {
                    continue;
                }

                string source = Decode(fields[0]);
                string target = Decode(fields[1]);
                if (!string.IsNullOrEmpty(source) && !string.IsNullOrEmpty(target))
                {
                    Translations[source] = target;
                }
            }
        }

        private static void LoadFragmentMap(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Chinese fragment map is missing", path);
            }

            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#')
                {
                    continue;
                }

                string source = Decode(line);
                if (Translations.ContainsKey(source))
                {
                    FragmentSources.Add(source);
                }
            }
        }

        private static void LoadAnchorMap(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Chinese anchor map is missing", path);
            }

            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#')
                {
                    continue;
                }

                string[] fields = line.Split(new[] { '\t' }, 2);
                if (fields.Length != 2)
                {
                    continue;
                }

                string anchor = Decode(fields[0]);
                string source = Decode(fields[1]);
                if (anchor.Length >= 32 && Translations.ContainsKey(source))
                {
                    AnchorEntries.Add(new AnchorEntry { Anchor = anchor, Source = source });
                }
            }
            AnchorEntries.Sort((left, right) => right.Source.Length.CompareTo(left.Source.Length));
        }

        private static void LoadTextAssetMap(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Chinese TextAsset map is missing", path);
            }

            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#')
                {
                    continue;
                }

                string[] fields = line.Split(new[] { '\t' }, 2);
                if (fields.Length == 2)
                {
                    TextAssetFiles[Decode(fields[0])] = fields[1];
                }
            }
        }

        private static string Decode(string value)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }

        private static bool ContainsCyrillic(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            foreach (char character in value)
            {
                if ((character >= '\u0400' && character <= '\u04ff')
                    || (character >= '\u0500' && character <= '\u052f'))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsLatin(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            foreach (char character in value)
            {
                if ((character >= 'A' && character <= 'Z')
                    || (character >= 'a' && character <= 'z'))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsHan(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            foreach (char character in value)
            {
                if (character >= '\u3400' && character <= '\u9fff')
                {
                    return true;
                }
            }
            return false;
        }
    }

    public sealed class ZhRuntimeBehaviour : MonoBehaviour
    {
        private float _nextRefresh;

        private void Awake()
        {
            ZhRuntime.RefreshAll();
        }

        private void Start()
        {
            ZhRuntime.RefreshAll();
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextRefresh)
            {
                return;
            }
            _nextRefresh = Time.unscaledTime + 0.25f;
            ZhRuntime.RefreshAll();
        }

        private void OnLevelWasLoaded(int level)
        {
            ZhRuntime.RefreshAll();
        }
    }
}
