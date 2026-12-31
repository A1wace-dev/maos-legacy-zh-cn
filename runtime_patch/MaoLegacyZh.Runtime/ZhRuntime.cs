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
            public bool Changed;
        }

        private sealed class AnchorEntry
        {
            public string Anchor;
            public string Target;
            public int SourceLength;
        }

        private const int MaxDynamicTranslations = 8192;
        private const int MaxTranslationCache = 16384;
        private const int MaxUntranslatedSamples = 40;
        private const string TrailingPunctuation = "，。；！？、：,.;!?";
        private const string NoLineStartChars = "，。；！？、：,.;!?）」』》】\"'%]";

        private static readonly Dictionary<string, string> Translations =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> NormalizedTranslations =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly List<string> IndexedTargets =
            new List<string>();
        private static readonly List<int> IndexedSourceLengths =
            new List<int>();
        private static readonly Dictionary<string, string> DynamicTranslations =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> TranslationCache =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> TextAssetFiles =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> TextAssetCache =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly HashSet<string> FragmentSources =
            new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<ulong, List<AnchorEntry>> AnchorIndex =
            new Dictionary<ulong, List<AnchorEntry>>();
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

        private static bool _initialized;
        private static string _dataRoot;
        private static string _selectedFontName;
        private static Font _chineseFont;
        private static Font _chineseGuiFont;
        private static TMP_FontAsset _chineseTmpFont;
        private static bool _tmpFontCreationFailed;
        private static string[] _replacementKeys = new string[0];
        private static int _anchorCount;
        private static int _refreshTicks;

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

                _dataRoot = ResolveDataRoot();
                LoadStringMap(Path.Combine(_dataRoot, "strings.map"));
                LoadFragmentMap(Path.Combine(_dataRoot, "fragments.map"));
                LoadAnchorMap(Path.Combine(_dataRoot, "anchors.map"));
                LoadTextAssetMap(Path.Combine(_dataRoot, "textassets.map"));
                _replacementKeys = FragmentSources
                    .Where(value => value.Length >= 5)
                    .OrderByDescending(value => value.Length)
                    .ToArray();

                GameObject host = new GameObject("__MaoLegacyZhRuntime");
                host.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(host);
                host.AddComponent<ZhRuntimeBehaviour>();

                Debug.Log(string.Format(
                    "[MaoLegacyZH] initialized: {0} strings, {1} normalized, {2} fragments, {3} text assets, {4} anchors",
                    Translations.Count,
                    NormalizedTranslations.Count,
                    _replacementKeys.Length,
                    TextAssetFiles.Count,
                    _anchorCount));
            }
            catch (Exception exception)
            {
                Debug.LogError("[MaoLegacyZH] initialization failed: " + exception);
            }
        }

        private static string ResolveDataRoot()
        {
            string dataPath = Application.dataPath;
            DirectoryInfo parent = Directory.GetParent(dataPath);
            if (parent != null)
            {
                string standard = Path.Combine(parent.FullName, "MaoLegacyZH");
                if (Directory.Exists(standard))
                {
                    return standard;
                }
                // macOS app bundle fallback (China.app/Contents/Resources/Data -> alongside China.app)
                if (parent.Parent != null && parent.Parent.Parent != null)
                {
                    string macFallback = Path.Combine(parent.Parent.Parent.FullName, "MaoLegacyZH");
                    if (Directory.Exists(macFallback))
                    {
                        return macFallback;
                    }
                }
                return standard;
            }
            return Path.Combine(dataPath, "MaoLegacyZH");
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

            string safeLogical = logicalText ?? string.Empty;
            string translated = Translate(safeLogical);
            string displayText = FormatForTextMesh(safeLogical, translated);
            textMesh.text = displayText;
            Remember(TextMeshStates, textMesh, safeLogical, displayText);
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
                && state.Changed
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

            string safeLogical = logicalText ?? string.Empty;
            string displayText = Translate(safeLogical);
            uiText.text = displayText;
            Remember(UiTextStates, uiText, safeLogical, displayText);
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
                && state.Changed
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

            string safeLogical = logicalText ?? string.Empty;
            string displayText = Translate(safeLogical);
            tmpText.text = displayText;
            Remember(TmpTextStates, tmpText, safeLogical, displayText);
            EnsureFont(tmpText, displayText);
        }

        public static void SetTmpText(TMP_Text tmpText, string logicalText, bool syncTextInputBox)
        {
            SetText(tmpText, logicalText);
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
                && state.Changed
                && string.Equals(state.Display, current, StringComparison.Ordinal))
            {
                return state.Logical;
            }

            return current;
        }

        internal static void RefreshAll(bool pruneDead)
        {
            Initialize();
            _refreshTicks++;
            if (pruneDead || (_refreshTicks % 24 == 0))
            {
                PruneDestroyed();
            }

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

        private static void PruneDestroyed()
        {
            PruneStates(TextMeshStates);
            PruneStates(UiTextStates);
            PruneStates(TmpTextStates);
            PruneUnityDictionary(TmpUiMirrors);
            PruneUnityDictionary(TmpWorldMirrors);
        }

        private static void PruneStates<T>(Dictionary<int, TextState<T>> states) where T : UnityEngine.Object
        {
            if (states.Count == 0)
            {
                return;
            }

            List<int> dead = null;
            foreach (KeyValuePair<int, TextState<T>> pair in states)
            {
                if (pair.Value == null || pair.Value.Target == null)
                {
                    if (dead == null)
                    {
                        dead = new List<int>();
                    }
                    dead.Add(pair.Key);
                }
            }
            if (dead != null)
            {
                foreach (int id in dead)
                {
                    states.Remove(id);
                }
            }
        }

        private static void PruneUnityDictionary<T>(Dictionary<int, T> dict) where T : UnityEngine.Object
        {
            if (dict.Count == 0)
            {
                return;
            }

            List<int> dead = null;
            foreach (KeyValuePair<int, T> pair in dict)
            {
                if (pair.Value == null)
                {
                    if (dead == null)
                    {
                        dead = new List<int>();
                    }
                    dead.Add(pair.Key);
                }
            }
            if (dead != null)
            {
                foreach (int id in dead)
                {
                    dict.Remove(id);
                }
            }
        }

        private static void Refresh(TextMesh textMesh)
        {
            if (textMesh == null)
            {
                return;
            }

            int id = textMesh.GetInstanceID();
            string current = textMesh.text ?? string.Empty;
            TextState<TextMesh> state;
            if (TextMeshStates.TryGetValue(id, out state)
                && state.Target == textMesh
                && string.Equals(state.Display, current, StringComparison.Ordinal))
            {
                EnsureFont(textMesh, current);
                return;
            }

            string translated = Translate(current);
            string displayText = FormatForTextMesh(current, translated);
            if (!string.Equals(current, displayText, StringComparison.Ordinal))
            {
                textMesh.text = displayText;
            }
            Remember(TextMeshStates, textMesh, current, displayText);
            EnsureFont(textMesh, displayText);
        }

        private static void Refresh(Text uiText)
        {
            if (uiText == null)
            {
                return;
            }

            // Skip mirrors created by ZhRuntime itself.
            if (string.Equals(uiText.name, "__MaoLegacyZhUiText", StringComparison.Ordinal))
            {
                return;
            }

            int id = uiText.GetInstanceID();
            string current = uiText.text ?? string.Empty;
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
            }
            Remember(UiTextStates, uiText, current, translated);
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

                string current = option.text ?? string.Empty;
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
            string current = tmpText.text ?? string.Empty;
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
            }
            Remember(TmpTextStates, tmpText, current, translated);
            EnsureFont(tmpText, translated);
        }

        private static void Remember<T>(
            Dictionary<int, TextState<T>> states,
            T target,
            string logical,
            string display) where T : UnityEngine.Object
        {
            int id = target.GetInstanceID();
            string safeLogical = logical ?? string.Empty;
            string safeDisplay = display ?? string.Empty;
            bool changed = !string.Equals(safeLogical, safeDisplay, StringComparison.Ordinal);

            // Always remember the observed display text (even when unchanged) so
            // RefreshAll does not re-run Translate on static numbers or already-Chinese text.
            states[id] = new TextState<T>
            {
                Target = target,
                Logical = safeLogical,
                Display = safeDisplay,
                Changed = changed,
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
                return translated;
            }

            lock (DynamicTranslations)
            {
                if (DynamicTranslations.TryGetValue(value, out translated))
                {
                    return translated;
                }
            }

            lock (TranslationCache)
            {
                if (TranslationCache.TryGetValue(value, out translated))
                {
                    return translated;
                }
            }

            translated = TranslateSlow(value);

            lock (TranslationCache)
            {
                if (TranslationCache.Count >= MaxTranslationCache)
                {
                    TranslationCache.Clear();
                }
                TranslationCache[value] = translated;
            }

            return translated;
        }

        private static string TranslateSlow(string value)
        {
            // Fast path: if visible text (outside rich-text <...> tags) has no ASCII
            // letters at all (pure numbers, symbols, or already-translated Chinese), return as-is.
            int visibleLatin = CountVisibleLatinLetters(value);
            if (visibleLatin == 0)
            {
                return value;
            }

            string translated;

            // 1. Trimmed exact match preserving leading/trailing whitespace & newlines.
            if (TryTranslateTrimmed(value, out translated))
            {
                return translated;
            }

            // 2. Normalized exact match (handles wrapped/multiline English with differing line breaks).
            if (value.Length >= 20 && visibleLatin >= 10)
            {
                string norm = NormalizeForAnchor(value);
                if (norm.Length >= 20 && NormalizedTranslations.TryGetValue(norm, out translated))
                {
                    return translated;
                }

                // 3. Indexed O(L) anchor lookup for long English texts (>= 80 chars, >= 24 visible Latin letters).
                if (value.Length >= 80 && visibleLatin >= 24 && norm.Length >= 36)
                {
                    if (TryMatchAnchor(norm, value.Length, out translated))
                    {
                        return translated;
                    }
                }
            }

            // 4. Multi-line structural translation (translate individual lines when full block didn't match).
            if (value.IndexOf('\n') >= 0)
            {
                string multilineResult;
                if (TryTranslateByLines(value, out multilineResult))
                {
                    return multilineResult;
                }
            }

            // 5. Structural "Label: Value" translation (e.g. "Budget: 120", "Army: 45").
            string structural;
            if (TryTranslateKeyValue(value, out structural))
            {
                return structural;
            }

            // 6. Safe tag-aware, word-boundary-aware fragment replacement for composite phrases.
            string result = ReplaceSafeFragments(value);
            LogUntranslatedLongText(value, result);
            return result;
        }

        private static bool TryTranslateTrimmed(string value, out string translated)
        {
            int start = 0;
            int end = value.Length - 1;
            while (start <= end && char.IsWhiteSpace(value[start]))
            {
                start++;
            }
            while (end >= start && char.IsWhiteSpace(value[end]))
            {
                end--;
            }

            if (start == 0 && end == value.Length - 1)
            {
                translated = null;
                return false;
            }

            if (start > end)
            {
                translated = value;
                return true;
            }

            string core = value.Substring(start, end - start + 1);
            string coreTranslated;
            if (Translations.TryGetValue(core, out coreTranslated))
            {
                translated = value.Substring(0, start) + coreTranslated + value.Substring(end + 1);
                return true;
            }

            lock (DynamicTranslations)
            {
                if (DynamicTranslations.TryGetValue(core, out coreTranslated))
                {
                    translated = value.Substring(0, start) + coreTranslated + value.Substring(end + 1);
                    return true;
                }
            }

            translated = null;
            return false;
        }

        private static bool TryTranslateByLines(string value, out string result)
        {
            string[] lines = value.Split('\n');
            if (lines.Length <= 1 || lines.Length > 64)
            {
                result = value;
                return false;
            }

            bool anyChanged = false;
            StringBuilder builder = new StringBuilder(value.Length);
            for (int index = 0; index < lines.Length; index++)
            {
                if (index > 0)
                {
                    builder.Append('\n');
                }
                string line = lines[index];
                if (line.Length == 0 || CountVisibleLatinLetters(line) == 0)
                {
                    builder.Append(line);
                    continue;
                }

                string lineTranslated;
                if (Translations.TryGetValue(line, out lineTranslated)
                    || TryTranslateTrimmed(line, out lineTranslated)
                    || TryTranslateKeyValue(line, out lineTranslated))
                {
                    builder.Append(lineTranslated);
                    anyChanged = true;
                }
                else
                {
                    string replaced = ReplaceSafeFragments(line);
                    if (!string.Equals(replaced, line, StringComparison.Ordinal))
                    {
                        anyChanged = true;
                    }
                    builder.Append(replaced);
                }
            }

            result = anyChanged ? builder.ToString() : value;
            return anyChanged;
        }

        private static bool TryTranslateKeyValue(string value, out string result)
        {
            int colon = value.IndexOf(':');
            if (colon <= 0 || colon >= value.Length - 1 || colon > 48)
            {
                result = null;
                return false;
            }

            // Do not split inside rich-text tags or URLs.
            string prefix = value.Substring(0, colon);
            if (prefix.IndexOf('<') >= 0 || prefix.IndexOf("http", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                result = null;
                return false;
            }

            string rest = value.Substring(colon + 1);
            string translatedPrefix;
            string prefixWithColon = prefix + ":";
            string prefixWithColonSpace = rest.Length > 0 && rest[0] == ' ' ? prefix + ": " : null;

            bool matched = false;
            string labelOut = null;
            string remainder = rest;
            if (prefixWithColonSpace != null && Translations.TryGetValue(prefixWithColonSpace, out translatedPrefix))
            {
                labelOut = translatedPrefix;
                remainder = rest.Substring(1);
                matched = true;
            }
            else if (Translations.TryGetValue(prefixWithColon, out translatedPrefix))
            {
                labelOut = translatedPrefix;
                matched = true;
            }
            else if (Translations.TryGetValue(prefix.Trim(), out translatedPrefix))
            {
                int lead = 0;
                while (lead < prefix.Length && char.IsWhiteSpace(prefix[lead])) lead++;
                labelOut = prefix.Substring(0, lead) + translatedPrefix + "：";
                remainder = rest.TrimStart(' ');
                matched = true;
            }

            if (!matched)
            {
                result = null;
                return false;
            }

            if (CountVisibleLatinLetters(remainder) > 0)
            {
                string translatedRest;
                if (Translations.TryGetValue(remainder, out translatedRest)
                    || TryTranslateTrimmed(remainder, out translatedRest))
                {
                    remainder = translatedRest;
                }
                else
                {
                    remainder = ReplaceSafeFragments(remainder);
                }
            }

            result = labelOut + remainder;
            return true;
        }

        private static bool TryMatchAnchor(string normValue, int originalLength, out string target)
        {
            if (AnchorIndex.Count == 0 || normValue.Length < 36)
            {
                target = null;
                return false;
            }

            ulong windowKey = PackPrefix8(normValue, 0);
            int lastStart = normValue.Length - 36;
            for (int i = 0; i <= lastStart; i++)
            {
                if (i > 0)
                {
                    windowKey = (windowKey >> 8) | ((ulong)ToAsciiByte(normValue[i + 7]) << 56);
                }

                List<AnchorEntry> bucket;
                if (!AnchorIndex.TryGetValue(windowKey, out bucket))
                {
                    continue;
                }

                for (int j = 0; j < bucket.Count; j++)
                {
                    AnchorEntry entry = bucket[j];
                    if (entry.SourceLength * 2 < originalLength || entry.SourceLength > originalLength * 2)
                    {
                        continue;
                    }
                    if (i + entry.Anchor.Length <= normValue.Length
                        && string.CompareOrdinal(normValue, i, entry.Anchor, 0, entry.Anchor.Length) == 0)
                    {
                        target = entry.Target;
                        return true;
                    }
                }
            }

            target = null;
            return false;
        }

        private static string ReplaceSafeFragments(string value)
        {
            if (_replacementKeys.Length == 0 || value.Length < 5)
            {
                return value;
            }

            string result = value;
            for (int k = 0; k < _replacementKeys.Length; k++)
            {
                string source = _replacementKeys[k];
                if (source.Length > result.Length)
                {
                    continue;
                }

                int searchFrom = 0;
                int found = result.IndexOf(source, searchFrom, StringComparison.Ordinal);
                if (found < 0)
                {
                    continue;
                }

                bool isTagWrapped = source[0] == '<' && source[source.Length - 1] == '>';
                bool startsWithLetter = IsAsciiLetter(source[0]);
                bool endsWithLetter = IsAsciiLetter(source[source.Length - 1]);
                string replacement = Translations[source];

                StringBuilder builder = null;
                int copiedUpTo = 0;
                while (found >= 0)
                {
                    bool boundaryOk = (!startsWithLetter || found == 0 || !IsAsciiLetter(result[found - 1]))
                        && (!endsWithLetter || found + source.Length >= result.Length || !IsAsciiLetter(result[found + source.Length]));
                    bool tagOk = isTagWrapped || !IsInsideRichTextTag(result, found);

                    if (boundaryOk && tagOk)
                    {
                        if (builder == null)
                        {
                            builder = new StringBuilder(result.Length);
                        }
                        builder.Append(result, copiedUpTo, found - copiedUpTo);
                        builder.Append(replacement);
                        copiedUpTo = found + source.Length;
                        searchFrom = copiedUpTo;
                    }
                    else
                    {
                        searchFrom = found + 1;
                    }

                    if (searchFrom >= result.Length)
                    {
                        break;
                    }
                    found = result.IndexOf(source, searchFrom, StringComparison.Ordinal);
                }

                if (builder != null)
                {
                    builder.Append(result, copiedUpTo, result.Length - copiedUpTo);
                    result = builder.ToString();
                    if (CountVisibleLatinLetters(result) < 5)
                    {
                        break;
                    }
                }
            }

            return result;
        }

        private static bool IsInsideRichTextTag(string text, int index)
        {
            for (int i = index - 1; i >= 0; i--)
            {
                char c = text[i];
                if (c == '>')
                {
                    return false;
                }
                if (c == '<')
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        private static int CountVisibleLatinLetters(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return 0;
            }

            int count = 0;
            bool insideTag = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '<')
                {
                    insideTag = true;
                    continue;
                }
                if (c == '>')
                {
                    insideTag = false;
                    continue;
                }
                if (!insideTag && IsAsciiLetter(c))
                {
                    count++;
                }
            }
            return count;
        }

        private static string FormatForTextMesh(string logical, string display)
        {
            if (string.IsNullOrEmpty(display) || !ContainsHan(display))
            {
                return display ?? string.Empty;
            }

            if (string.Equals(logical, display, StringComparison.Ordinal))
            {
                return display;
            }

            return MatchLineBreaksForWorldText(logical, display);
        }

        private static string MatchLineBreaksForWorldText(string logical, string display)
        {
            int sourceLines = CountChar(logical, '\n') + 1;
            int currentLines = CountChar(display, '\n') + 1;

            // Only force-wrap TextMesh when the source was multi-line OR a single line is very long.
            if (currentLines >= sourceLines && MaxVisibleLineLength(display) <= 44)
            {
                return display;
            }

            int targetLineLen = 44;
            if (sourceLines > 1)
            {
                int visibleTotal = CountVisibleChars(display);
                int estimated = Math.Max(16, Math.Min(44, (visibleTotal + sourceLines - 1) / sourceLines + 2));
                targetLineLen = estimated;
            }

            return WrapLongChineseLines(display, targetLineLen);
        }

        private static string WrapLongChineseLines(string value, int lineLength)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            string normalized = value.Replace("\r", string.Empty);
            string[] lines = normalized.Split('\n');
            StringBuilder output = new StringBuilder(normalized.Length + 16);

            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                if (lineIndex > 0)
                {
                    output.Append('\n');
                }
                string line = lines[lineIndex];
                if (CountVisibleChars(line) <= lineLength)
                {
                    output.Append(line);
                    continue;
                }

                WrapSingleLine(line, lineLength, output);
            }

            return output.ToString();
        }

        private static void WrapSingleLine(string line, int lineLength, StringBuilder builder)
        {
            int visible = 0;
            bool insideTag = false;
            int lastPunctuationBuilderIndex = -1;
            int lastPunctuationVisible = 0;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '<')
                {
                    insideTag = true;
                    builder.Append(c);
                    continue;
                }
                if (insideTag)
                {
                    builder.Append(c);
                    if (c == '>')
                    {
                        insideTag = false;
                    }
                    continue;
                }

                builder.Append(c);
                visible++;

                if (TrailingPunctuation.IndexOf(c) >= 0)
                {
                    lastPunctuationBuilderIndex = builder.Length;
                    lastPunctuationVisible = visible;
                    if (visible >= lineLength - 6 && i + 1 < line.Length)
                    {
                        builder.Append('\n');
                        visible = 0;
                        lastPunctuationBuilderIndex = -1;
                        continue;
                    }
                }

                if (visible >= lineLength && i + 1 < line.Length)
                {
                    // Avoid breaking right before a closing punctuation mark.
                    char next = line[i + 1];
                    if (NoLineStartChars.IndexOf(next) >= 0 && visible < lineLength + 2)
                    {
                        continue;
                    }

                    if (lastPunctuationBuilderIndex > 0 && visible - lastPunctuationVisible <= 10)
                    {
                        builder.Insert(lastPunctuationBuilderIndex, '\n');
                        visible -= lastPunctuationVisible;
                        lastPunctuationBuilderIndex = -1;
                    }
                    else
                    {
                        builder.Append('\n');
                        visible = 0;
                        lastPunctuationBuilderIndex = -1;
                    }
                }
            }
        }

        private static int CountChar(string value, char target)
        {
            int count = 0;
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] == target) count++;
            }
            return count;
        }

        private static int CountVisibleChars(string value)
        {
            int count = 0;
            bool insideTag = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '<') { insideTag = true; continue; }
                if (c == '>') { insideTag = false; continue; }
                if (!insideTag && c != '\r' && c != '\n') count++;
            }
            return count;
        }

        private static int MaxVisibleLineLength(string value)
        {
            int max = 0;
            int current = 0;
            bool insideTag = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '<') { insideTag = true; continue; }
                if (c == '>') { insideTag = false; continue; }
                if (c == '\n')
                {
                    if (current > max) max = current;
                    current = 0;
                }
                else if (!insideTag && c != '\r')
                {
                    current++;
                }
            }
            return current > max ? current : max;
        }

        private static void LogUntranslatedLongText(string logical, string display)
        {
            if (string.IsNullOrEmpty(display) || display.Length < 80 || UntranslatedSamples.Count >= MaxUntranslatedSamples)
            {
                return;
            }

            bool insideTag = false;
            int latinLetters = 0;
            int latinWords = 0;
            int wordLength = 0;
            for (int i = 0; i < display.Length; i++)
            {
                char character = display[i];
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
                if (IsAsciiLetter(character))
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
            string compact = (value ?? string.Empty).Replace("\r", string.Empty).Replace("\n", "\\n");
            return compact.Length <= 600 ? compact : compact.Substring(0, 600) + "...";
        }

        private static string Display(string value)
        {
            Initialize();
            return Translate(value);
        }

        public static string PrepareForLayout(string value, int requestedLineLength)
        {
            string display = Display(value);
            if (string.IsNullOrEmpty(display) || !ContainsHan(display))
            {
                return display ?? string.Empty;
            }

            // Convert requested English character width to a comfortable Chinese CJK column width.
            int chineseCols = Math.Max(14, Math.Min(42, (int)(requestedLineLength * 0.62f)));
            return WrapLongChineseLines(display, chineseCols);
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

            // Use a 14pt dynamic font for IMGUI so styles without an explicit fontSize
            // match Unity's default IMGUI scale instead of expanding to 24pt.
            Font font = GetChineseGuiFont();
            if (font == null)
            {
                return style;
            }

            bool compact = value.IndexOf('\n') < 0 && value.Length <= 20;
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
            if (string.IsNullOrEmpty(format) || string.IsNullOrEmpty(logical))
            {
                return;
            }

            string translatedFormat = Translate(format);
            if (string.Equals(format, translatedFormat, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                object[] displayArgs = args;
                if (args != null && args.Length > 0)
                {
                    bool anyArgTranslated = false;
                    for (int i = 0; i < args.Length; i++)
                    {
                        string strArg = args[i] as string;
                        if (strArg != null && strArg.Length > 0 && CountVisibleLatinLetters(strArg) > 0)
                        {
                            string tArg = Translate(strArg);
                            if (!string.Equals(strArg, tArg, StringComparison.Ordinal))
                            {
                                if (!anyArgTranslated)
                                {
                                    displayArgs = (object[])args.Clone();
                                    anyArgTranslated = true;
                                }
                                displayArgs[i] = tArg;
                            }
                        }
                    }
                }

                string display = provider == null
                    ? string.Format(translatedFormat, displayArgs)
                    : string.Format(provider, translatedFormat, displayArgs);
                if (string.Equals(logical, display, StringComparison.Ordinal))
                {
                    return;
                }

                lock (DynamicTranslations)
                {
                    if (DynamicTranslations.Count >= MaxDynamicTranslations)
                    {
                        DynamicTranslations.Clear();
                    }
                    DynamicTranslations[logical] = display;
                }
                lock (TranslationCache)
                {
                    TranslationCache.Remove(logical);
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
            if (rect == null)
            {
                return;
            }

            float width = rect.rect.width;
            float height = rect.rect.height;

            if (value.IndexOf('\n') < 0
                && value.Length >= 24
                && width > 0f
                && (width >= 320f || (uiText.fontSize > 0 && height > uiText.fontSize * 2.1f)))
            {
                uiText.horizontalOverflow = HorizontalWrapMode.Wrap;
                uiText.verticalOverflow = VerticalWrapMode.Overflow;
                uiText.resizeTextForBestFit = false;
            }
            else if (value.IndexOf('\n') < 0
                && uiText.fontSize > 0
                && height > 0f
                && height <= uiText.fontSize * 1.85f)
            {
                uiText.resizeTextForBestFit = true;
                uiText.resizeTextMinSize = Math.Max(8, uiText.fontSize / 2);
                uiText.resizeTextMaxSize = uiText.fontSize;
                uiText.verticalOverflow = VerticalWrapMode.Truncate;
            }
        }

        private static void EnsureFont(TMP_Text tmpText, string value)
        {
            int id = tmpText.GetInstanceID();

            // Critical fix: when a TMP_Text is cleared or switched to non-Chinese text
            // (e.g. numbers or empty string), hide any previously created mirror and
            // restore the original TMP_Text so old Chinese text never ghosts on screen.
            if (!ContainsHan(value))
            {
                Text existingUiMirror;
                if (TmpUiMirrors.TryGetValue(id, out existingUiMirror) && existingUiMirror != null)
                {
                    existingUiMirror.text = string.Empty;
                    existingUiMirror.enabled = false;
                    tmpText.enabled = true;
                }

                TextMesh existingWorldMirror;
                if (TmpWorldMirrors.TryGetValue(id, out existingWorldMirror) && existingWorldMirror != null)
                {
                    existingWorldMirror.text = string.Empty;
                    tmpText.enabled = true;
                }
                return;
            }

            Font font = GetChineseFont();
            if (font == null)
            {
                return;
            }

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
                    TmpUiMirrors[id] = mirror;
                }

                tmpUi.enabled = false;
                mirror.enabled = true;
                mirror.font = font;
                mirror.text = value;
                mirror.supportRichText = tmpUi.richText;
                mirror.fontSize = Math.Max(1, Mathf.RoundToInt(tmpUi.fontSize));
                mirror.color = tmpUi.color;
                mirror.alignment = ConvertAlignment(tmpUi.alignment);

                RectTransform mirrorRect = tmpUi.rectTransform;
                bool shouldWrap = mirrorRect != null
                    && mirrorRect.rect.width > 40f
                    && (value.Length >= 16 || value.IndexOf('\n') >= 0);
                mirror.horizontalOverflow = shouldWrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
                mirror.verticalOverflow = VerticalWrapMode.Overflow;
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
            }

            tmpText.enabled = false;
            worldMirror.font = font;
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
            return _chineseTmpFont;
        }

        private static string SelectChineseFontName()
        {
            if (_selectedFontName != null)
            {
                return _selectedFontName;
            }

            string[] preferred =
            {
                "Microsoft YaHei UI",
                "Microsoft YaHei",
                "SimHei",
                "SimSun",
                "DengXian",
                "PingFang SC",
                "Hiragino Sans GB",
                "Heiti SC",
                "STHeiti",
                "Noto Sans CJK SC",
                "Noto Sans SC",
                "Source Han Sans SC",
                "WenQuanYi Micro Hei",
                "WenQuanYi Zen Hei",
                "Droid Sans Fallback",
                "Arial Unicode MS",
            };
            string[] installed = Font.GetOSInstalledFontNames();
            if (installed == null || installed.Length == 0)
            {
                Debug.LogError("[MaoLegacyZH] no operating-system font is available");
                return null;
            }

            string selected = preferred.FirstOrDefault(
                candidate => installed.Any(name => string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase)));
            if (selected == null)
            {
                selected = installed.FirstOrDefault(
                    name => name.IndexOf("CJK", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("SC", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("YaHei", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("Hei", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("Song", StringComparison.OrdinalIgnoreCase) >= 0);
            }
            if (selected == null)
            {
                selected = installed.FirstOrDefault();
            }

            _selectedFontName = selected;
            if (selected != null)
            {
                Debug.Log("[MaoLegacyZH] using font: " + selected);
            }
            return _selectedFontName;
        }

        private static Font GetChineseFont()
        {
            if (_chineseFont != null)
            {
                return _chineseFont;
            }

            string selected = SelectChineseFontName();
            if (selected == null)
            {
                return null;
            }

            _chineseFont = Font.CreateDynamicFontFromOSFont(selected, 24);
            _chineseFont.name = "MaoLegacyZH-" + selected;
            return _chineseFont;
        }

        private static Font GetChineseGuiFont()
        {
            if (_chineseGuiFont != null)
            {
                return _chineseGuiFont;
            }

            string selected = SelectChineseFontName();
            if (selected == null)
            {
                return GetChineseFont();
            }

            _chineseGuiFont = Font.CreateDynamicFontFromOSFont(selected, 14);
            _chineseGuiFont.name = "MaoLegacyZH-GUI-" + selected;
            return _chineseGuiFont;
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
                    IndexedTargets.Add(target);
                    IndexedSourceLengths.Add(source.Length);

                    if (source.Length >= 20 && CountVisibleLatinLetters(source) >= 10)
                    {
                        string norm = NormalizeForAnchor(source);
                        if (norm.Length >= 20 && !NormalizedTranslations.ContainsKey(norm))
                        {
                            NormalizedTranslations[norm] = target;
                        }
                    }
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
                if (anchor.Length < 32)
                {
                    continue;
                }

                string target = null;
                int sourceLength = 0;
                int stringIndex;
                if (int.TryParse(fields[1], out stringIndex))
                {
                    // Compact v2 format: base64(normalized-anchor)\t<index-into-strings.map>
                    if (stringIndex >= 0 && stringIndex < IndexedTargets.Count)
                    {
                        target = IndexedTargets[stringIndex];
                        sourceLength = IndexedSourceLengths[stringIndex];
                    }
                }
                else
                {
                    // Backwards-compatible v1 format: base64(anchor)\tbase64(full-source)
                    string source = Decode(fields[1]);
                    if (Translations.TryGetValue(source, out target))
                    {
                        anchor = NormalizeForAnchor(anchor);
                        sourceLength = source.Length;
                    }
                }

                if (target != null && anchor.Length >= 32)
                {
                    ulong key = PackPrefix8(anchor, 0);
                    List<AnchorEntry> bucket;
                    if (!AnchorIndex.TryGetValue(key, out bucket))
                    {
                        bucket = new List<AnchorEntry>(2);
                        AnchorIndex[key] = bucket;
                    }
                    bucket.Add(new AnchorEntry
                    {
                        Anchor = anchor,
                        Target = target,
                        SourceLength = sourceLength,
                    });
                    _anchorCount++;
                }
            }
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

        private static string NormalizeForAnchor(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(text.Length);
            bool insideTag = false;
            bool lastWasSpace = true;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<')
                {
                    insideTag = true;
                    continue;
                }
                if (c == '>')
                {
                    insideTag = false;
                    continue;
                }
                if (insideTag || c == '\r')
                {
                    continue;
                }

                if (c == '\n' || c == '|' || char.IsWhiteSpace(c))
                {
                    if (!lastWasSpace)
                    {
                        builder.Append(' ');
                        lastWasSpace = true;
                    }
                    continue;
                }

                if (c >= 32 && c < 127)
                {
                    builder.Append(c);
                    lastWasSpace = false;
                }
                else if (!lastWasSpace)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }
            }

            if (builder.Length > 0 && builder[builder.Length - 1] == ' ')
            {
                builder.Length--;
            }
            return builder.ToString();
        }

        private static byte ToAsciiByte(char c)
        {
            return c < 128 ? (byte)c : (byte)0xFF;
        }

        private static ulong PackPrefix8(string text, int start)
        {
            return ((ulong)ToAsciiByte(text[start]))
                | ((ulong)ToAsciiByte(text[start + 1]) << 8)
                | ((ulong)ToAsciiByte(text[start + 2]) << 16)
                | ((ulong)ToAsciiByte(text[start + 3]) << 24)
                | ((ulong)ToAsciiByte(text[start + 4]) << 32)
                | ((ulong)ToAsciiByte(text[start + 5]) << 40)
                | ((ulong)ToAsciiByte(text[start + 6]) << 48)
                | ((ulong)ToAsciiByte(text[start + 7]) << 56);
        }

        private static string Decode(string value)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }

        private static bool ContainsHan(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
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
            ZhRuntime.RefreshAll(true);
        }

        private void Start()
        {
            ZhRuntime.RefreshAll(false);
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextRefresh)
            {
                return;
            }
            _nextRefresh = Time.unscaledTime + 0.5f;
            ZhRuntime.RefreshAll(false);
        }

        private void OnLevelWasLoaded(int level)
        {
            ZhRuntime.RefreshAll(true);
        }
    }
}
