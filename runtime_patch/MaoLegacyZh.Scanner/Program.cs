using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MaoLegacyZh.Scanner
{
internal static class Program
{
    private static readonly string[] TargetAssemblies =
    {
        "Assembly-CSharp.dll",
        "Assembly-CSharp-firstpass.dll",
        "NewResolutionDialog.dll",
    };

    private static readonly Regex LatinRe = new Regex("[A-Za-z]", RegexOptions.Compiled);
    private static readonly Regex LatinWordRe = new Regex("[A-Za-z]{2,}", RegexOptions.Compiled);
    private static readonly Regex CyrillicRe = new Regex("[\\u0400-\\u052f]", RegexOptions.Compiled);
    private static readonly Regex HanRe = new Regex("[\\u3400-\\u9fff]", RegexOptions.Compiled);
    private static readonly Regex RichTextRe = new Regex("</?[a-zA-Z][^>]*>", RegexOptions.Compiled);
    private static readonly Regex PlaceholderRe = new Regex("\\{[^{}]+\\}|%[0-9$+\\-.]*[a-zA-Z]", RegexOptions.Compiled);
    private static readonly Regex ControlRe = new Regex("[\\x00-\\x08\\x0b\\x0c\\x0e-\\x1f]", RegexOptions.Compiled);
    private static readonly Regex AssetExtRe = new Regex(
        "\\.(?:txt|json|xml|csv|tsv|png|jpg|jpeg|bmp|tga|psd|wav|mp3|ogg|prefab|mat|shader|anim|controller|asset|unity|dll|exe|save|smeta|ttf|otf|fbx|obj|meta|bytes)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IdentifierNoiseRe = new Regex(
        "^(?:[a-z][a-z0-9_]*_[a-z0-9_]+|[A-Z0-9_]{2,}_[A-Z0-9_]+|m_[A-Z][A-Za-z0-9_]*|k_[A-Z][A-Za-z0-9_]*|_[A-Za-z0-9_]+|gamerules\\d+|UnityEngine\\..*|UnityEditor\\..*|System\\..*|TMPro\\..*|Hidden/.*|GUI/.*|UI/.*|Sprites/.*|Fonts/.*|Textures/.*|Audio/.*|Prefabs/.*|Materials/.*|Shaders/.*|Legacy Shaders/.*|TextMeshPro/.*|https?://.*|www\\..*)$",
        RegexOptions.Compiled);
    private static readonly Regex InternalKeyExactRe = new Regex(
        "^(?:Data|Text|name|desc|icon|title|language|data14|save_diff|titleresult|newway|endway|COUNT|newevent|endevent|option|result|locked|none|null|true|false|default|Default|Main|Camera|Canvas|Panel|Button|Image|ScrollView|Viewport|Content|Scrollbar|Handle|Background|Checkmark|Label|Dropdown|Template|Arrow|Item|Placeholder|InputField|Slider|Toggle|Mask|RawImage|TextMeshPro|TMP|EventSystem|AudioSource|AudioListener|Main Camera|Directional Light|Global\\(Clone\\)|Standard|Sprites-Default|UI/Default|Arial|LiberationSans.*|Capture_it)$",
        RegexOptions.Compiled);

    private static readonly HashSet<string> DirectUiTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "UnityEngine.TextMesh",
        "UnityEngine.UI.Text",
        "UnityEngine.GUI",
        "UnityEngine.GUILayout",
        "UnityEngine.GUIContent",
        "UnityEngine.UI.Dropdown",
        "UnityEngine.UI.Dropdown/OptionData",
        "TMPro.TMP_Text",
        "TMPro.TextMeshPro",
        "TMPro.TextMeshProUGUI",
        "MaoLegacyZh.ZhRuntime",
    };

    private static readonly HashSet<string> NonDisplayMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "GetInt", "SetInt", "GetFloat", "SetFloat", "GetString", "SetString", "HasKey", "DeleteKey",
        "Find", "FindGameObjectWithTag", "FindGameObjectsWithTag", "CompareTag",
        "Load", "LoadAll", "LoadAsync", "LoadScene", "LoadSceneAsync", "LoadLevel",
        "GetComponent", "AddComponent", "SendMessage", "BroadcastMessage", "Invoke", "InvokeRepeating",
        "StartCoroutine", "StopCoroutine", "Play", "PlayOneShot", "SetTrigger", "SetBool", "SetFloat",
        "Log", "LogWarning", "LogError", "LogFormat", "LogException",
        "ReadAllText", "WriteAllText", "ReadAllLines", "WriteAllLines", "Exists", "Combine",
        "GetFiles", "GetDirectories", "CreateDirectory", "Delete", "Copy", "Move",
        "OpenURL", "GetProperty", "GetField", "GetMethod", "GetType", "Parse", "TryParse",
        "IsMatch", "Match", "Matches", "SetColor", "SetTexture", "SetFloat", "FindShader",
    };

    private sealed class ManagedFinding
    {
        public string Source;
        public string Priority; // ui_direct, composed_text, data_or_table
        public int Occurrences;
        public bool InCyrillicMethod;
        public HashSet<string> Assemblies = new HashSet<string>(StringComparer.Ordinal);
        public HashSet<string> Contexts = new HashSet<string>(StringComparer.Ordinal);
    }

    private sealed class AssetFinding
    {
        public string Source;
        public HashSet<string> Files = new HashSet<string>(StringComparer.Ordinal);
    }

    private sealed class TranslationCoverage
    {
        public Dictionary<string, string> Exact = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, string> Normalized = new Dictionary<string, string>(StringComparer.Ordinal);
        public HashSet<string> TextAssetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string[] Fragments = new string[0];
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length < 1 || args.Length > 3)
            {
                Console.Error.WriteLine("usage: MaoLegacyZh.Scanner <game-directory> [output-directory] [strings-map-dir]");
                return 2;
            }

            string gameDir = Path.GetFullPath(args[0].Trim().Trim('"').TrimEnd('\\', '/'));
            string outDir = args.Length >= 2 && !string.IsNullOrWhiteSpace(args[1])
                ? Path.GetFullPath(args[1].Trim().Trim('"').TrimEnd('\\', '/'))
                : Path.Combine(gameDir, "MaoLegacyZH_ScanReport");
            string dataDir = args.Length >= 3 && !string.IsNullOrWhiteSpace(args[2])
                ? Path.GetFullPath(args[2].Trim().Trim('"').TrimEnd('\\', '/'))
                : Path.Combine(gameDir, "MaoLegacyZH");

            string chinaData = ResolveDataDirectory(gameDir);
            string managedDir = Path.Combine(chinaData, "Managed");
            if (!Directory.Exists(managedDir))
            {
                throw new DirectoryNotFoundException("Managed directory not found: " + managedDir);
            }

            Directory.CreateDirectory(outDir);

            Console.WriteLine("[Scanner] Loading existing Chinese maps from: " + SanitizePath(dataDir, gameDir));
            TranslationCoverage coverage = LoadCoverage(dataDir);
            Console.WriteLine($"[Scanner] Loaded {coverage.Exact.Count} strings, {coverage.Fragments.Length} fragments, {coverage.TextAssetNames.Count} textassets.");

            Console.WriteLine("[Scanner] Scanning managed assemblies (ALL methods, including English-only)...");
            Dictionary<string, ManagedFinding> managedFindings = ScanManagedAssemblies(managedDir, coverage);

            Console.WriteLine("[Scanner] Scanning Unity binary assets (resources/level/sharedassets)...");
            List<string> missingEnTextAssets;
            Dictionary<string, AssetFinding> assetFindings = ScanUnityAssets(chinaData, coverage, out missingEnTextAssets);

            Console.WriteLine("[Scanner] Checking Unity runtime logs for [MaoLegacyZH] untranslated warnings...");
            List<string> logWarnings = CollectRuntimeLogWarnings(gameDir, chinaData);

            string jsonPath = Path.Combine(outDir, "untranslated_report.json");
            string txtPath = Path.Combine(outDir, "untranslated_report.txt");

            WriteJsonReport(jsonPath, coverage, managedFindings, assetFindings, missingEnTextAssets, logWarnings);
            WriteTextReport(txtPath, coverage, managedFindings, assetFindings, missingEnTextAssets, logWarnings);

            int uiDirectCount = managedFindings.Values.Count(f => f.Priority == "ui_direct");
            int composedCount = managedFindings.Values.Count(f => f.Priority == "composed_text");
            int tableCount = managedFindings.Values.Count(f => f.Priority == "data_or_table");

            Console.WriteLine();
            Console.WriteLine("=== 扫描完成 ===");
            Console.WriteLine($"  程序集直接显示漏译 (ui_direct)     : {uiDirectCount}");
            Console.WriteLine($"  程序集动态拼接漏译 (composed_text) : {composedCount}");
            Console.WriteLine($"  程序集其他英文候选 (data_or_table) : {tableCount}");
            Console.WriteLine($"  Unity 场景/资源英文候选            : {assetFindings.Count}");
            Console.WriteLine($"  未覆盖的 *_en* TextAsset 名称      : {missingEnTextAssets.Count}");
            Console.WriteLine($"  运行日志中的 [MaoLegacyZH] 警告    : {logWarnings.Count}");
            Console.WriteLine($"  JSON 报告: {jsonPath}");
            Console.WriteLine($"  可读摘要 : {txtPath}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[MaoLegacyZh.Scanner] ERROR: " + ex.Message);
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }

    private static string ResolveDataDirectory(string gameDir)
    {
        string winLinux = Path.Combine(gameDir, "China_Data");
        if (Directory.Exists(winLinux))
        {
            return winLinux;
        }
        string mac = Path.Combine(gameDir, "China.app", "Contents", "Resources", "Data");
        if (Directory.Exists(mac))
        {
            return mac;
        }
        throw new DirectoryNotFoundException("China_Data not found under " + gameDir);
    }

    private static TranslationCoverage LoadCoverage(string dataDir)
    {
        TranslationCoverage cov = new TranslationCoverage();
        string stringsPath = Path.Combine(dataDir, "strings.map");
        if (!File.Exists(stringsPath))
        {
            throw new FileNotFoundException("strings.map not found (install the v2 patch first or pass strings-map-dir)", stringsPath);
        }

        foreach (string line in File.ReadAllLines(stringsPath, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line) || line[0] == '#') continue;
            string[] parts = line.Split(new[] { '\t' }, 2);
            if (parts.Length != 2) continue;
            string src = DecodeB64(parts[0]);
            string tgt = DecodeB64(parts[1]);
            if (!string.IsNullOrEmpty(src) && !string.IsNullOrEmpty(tgt))
            {
                cov.Exact[src] = tgt;
                string norm = NormalizeForMatch(src);
                if (norm.Length >= 16 && !cov.Normalized.ContainsKey(norm))
                {
                    cov.Normalized[norm] = tgt;
                }
            }
        }

        string fragPath = Path.Combine(dataDir, "fragments.map");
        if (File.Exists(fragPath))
        {
            List<string> frags = new List<string>();
            foreach (string line in File.ReadAllLines(fragPath, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#') continue;
                string src = DecodeB64(line);
                if (src.Length >= 5 && cov.Exact.ContainsKey(src))
                {
                    frags.Add(src);
                }
            }
            cov.Fragments = frags.OrderByDescending(s => s.Length).ToArray();
        }

        string taMapPath = Path.Combine(dataDir, "textassets.map");
        if (File.Exists(taMapPath))
        {
            foreach (string line in File.ReadAllLines(taMapPath, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#') continue;
                string[] parts = line.Split(new[] { '\t' }, 2);
                if (parts.Length == 2)
                {
                    string assetName = DecodeB64(parts[0]);
                    cov.TextAssetNames.Add(assetName);
                }
            }
        }

        return cov;
    }

    private static bool IsCoveredByRuntime(string value, TranslationCoverage cov)
    {
        if (string.IsNullOrEmpty(value)) return true;
        if (cov.Exact.ContainsKey(value)) return true;
        string trimmed = value.Trim();
        if (cov.Exact.ContainsKey(trimmed)) return true;

        // Pipe / newline variants
        if (value.Contains("|") && cov.Exact.ContainsKey(value.Replace("|", "\n"))) return true;
        if (value.Contains("\n") && cov.Exact.ContainsKey(value.Replace("\n", "|"))) return true;

        // Normalized match
        string norm = NormalizeForMatch(value);
        if (norm.Length >= 16 && cov.Normalized.ContainsKey(norm)) return true;

        // Structural Key: Value match (mirrors ZhRuntime.TryTranslateKeyValue)
        int colon = value.IndexOf(':');
        if (colon > 0 && colon <= 48 && value.IndexOf('<') < 0)
        {
            string prefix = value.Substring(0, colon);
            string rest = value.Substring(colon + 1).Trim();
            bool prefixCovered = cov.Exact.ContainsKey(prefix + ":")
                || cov.Exact.ContainsKey(prefix + ": ")
                || cov.Exact.ContainsKey(prefix.Trim());
            if (prefixCovered && (CountVisibleLatin(rest) == 0 || cov.Exact.ContainsKey(rest)))
            {
                return true;
            }
        }

        // Line-by-line coverage for multiline strings
        if (value.Contains("\n"))
        {
            string[] lines = value.Split('\n');
            bool allLinesCovered = true;
            foreach (string line in lines)
            {
                string lt = line.Trim();
                if (lt.Length == 0 || CountVisibleLatin(lt) == 0) continue;
                if (!cov.Exact.ContainsKey(line) && !cov.Exact.ContainsKey(lt))
                {
                    allLinesCovered = false;
                    break;
                }
            }
            if (allLinesCovered) return true;
        }

        // Safe fragment coverage check: if replacing fragments leaves < 3 Latin letters
        if (cov.Fragments.Length > 0 && value.Length >= 5)
        {
            string sim = value;
            foreach (string frag in cov.Fragments)
            {
                if (frag.Length <= sim.Length && sim.IndexOf(frag, StringComparison.Ordinal) >= 0)
                {
                    sim = sim.Replace(frag, "中");
                }
            }
            if (CountVisibleLatin(sim) < 3) return true;
        }

        return false;
    }

    private static Dictionary<string, ManagedFinding> ScanManagedAssemblies(
        string managedDir,
        TranslationCoverage cov)
    {
        var findings = new Dictionary<string, ManagedFinding>(StringComparer.Ordinal);
        DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDir);

        foreach (string asmName in TargetAssemblies)
        {
            string installed = Path.Combine(managedDir, asmName);
            string original = installed + ".original";
            string scanPath = File.Exists(original) ? original : installed;
            if (!File.Exists(scanPath)) continue;

            using (ModuleDefinition module = ModuleDefinition.ReadModule(
                scanPath,
                new ReaderParameters { AssemblyResolver = resolver, InMemory = true, ReadingMode = ReadingMode.Immediate }))
            {
                foreach (TypeDefinition type in AllTypes(module.Types))
                {
                    foreach (MethodDefinition method in type.Methods)
                    {
                        if (!method.HasBody) continue;
                        var instructions = method.Body.Instructions;
                        bool methodHasCyrillic = false;
                        for (int i = 0; i < instructions.Count; i++)
                        {
                            if (instructions[i].OpCode.Code == Code.Ldstr)
                            {
                                string s = instructions[i].Operand as string;
                                if (!string.IsNullOrEmpty(s) && CyrillicRe.IsMatch(s))
                                {
                                    methodHasCyrillic = true;
                                    break;
                                }
                            }
                        }

                        for (int i = 0; i < instructions.Count; i++)
                        {
                            if (instructions[i].OpCode.Code != Code.Ldstr) continue;
                            string literal = instructions[i].Operand as string;
                            if (!IsCandidateEnglishText(literal, isAssetScan: false)) continue;
                            if (IsCoveredByRuntime(literal, cov)) continue;

                            string priority = ClassifyUsage(instructions, i);
                            if (priority == "internal_logic") continue;

                            // For English-only methods, require stronger evidence for data_or_table
                            // so random internal identifiers don't flood the report.
                            if (!methodHasCyrillic && priority == "data_or_table" && !LooksStronglyHumanText(literal))
                            {
                                continue;
                            }

                            ManagedFinding finding;
                            if (!findings.TryGetValue(literal, out finding))
                            {
                                finding = new ManagedFinding
                                {
                                    Source = literal,
                                    Priority = priority,
                                    InCyrillicMethod = methodHasCyrillic,
                                };
                                findings[literal] = finding;
                            }
                            else
                            {
                                finding.Priority = HigherPriority(finding.Priority, priority);
                                finding.InCyrillicMethod |= methodHasCyrillic;
                            }

                            finding.Occurrences++;
                            finding.Assemblies.Add(asmName);
                            finding.Contexts.Add(type.FullName + "::" + method.Name);
                        }
                    }
                }
            }
        }

        return findings;
    }

    private static string ClassifyUsage(Mono.Collections.Generic.Collection<Instruction> instructions, int idx)
    {
        int end = Math.Min(instructions.Count, idx + 18);
        bool sawCompose = false;
        bool sawNonDisplay = false;
        bool sawStore = false;

        for (int j = idx + 1; j < end; j++)
        {
            Instruction ins = instructions[j];
            if (ins.OpCode == OpCodes.Stfld || ins.OpCode == OpCodes.Stsfld || ins.OpCode == OpCodes.Stelem_Ref)
            {
                sawStore = true;
            }

            MethodReference called = ins.Operand as MethodReference;
            if (called == null) continue;

            string decl = called.DeclaringType.FullName;
            string name = called.Name;

            if (DirectUiTypes.Contains(decl) && (name == "set_text" || name == "SetText" || name == ".ctor"
                || name.StartsWith("Gui", StringComparison.Ordinal)
                || name == "Label" || name == "Button" || name == "Box" || name == "Toggle"
                || name == "Window" || name == "ModalWindow" || name == "Toolbar" || name == "SelectionGrid"))
            {
                return "ui_direct";
            }

            if ((decl == "System.String" && (name == "Format" || name == "Concat" || name == "Join"))
                || (decl == "System.Text.StringBuilder" && (name == "Append" || name == "AppendLine" || name == "AppendFormat")))
            {
                sawCompose = true;
                continue;
            }

            if (decl == "UnityEngine.Debug" || decl == "UnityEngine.PlayerPrefs"
                || decl == "UnityEngine.Resources" || decl == "UnityEngine.SceneManagement.SceneManager"
                || decl == "UnityEngine.GameObject" || decl == "UnityEngine.Transform"
                || decl == "UnityEngine.Shader" || decl == "UnityEngine.Animator"
                || decl == "System.IO.File" || decl == "System.IO.Path" || decl == "System.IO.Directory"
                || decl == "System.Text.RegularExpressions.Regex"
                || NonDisplayMethodNames.Contains(name))
            {
                sawNonDisplay = true;
                if (!sawCompose)
                {
                    return "internal_logic";
                }
            }

            if (decl == "System.String" && (name == "op_Equality" || name == "op_Inequality"
                || name == "Equals" || name == "Compare" || name == "Contains"
                || name == "StartsWith" || name == "EndsWith" || name == "IndexOf"))
            {
                if (!sawCompose)
                {
                    return "internal_logic";
                }
            }
        }

        if (sawCompose) return "composed_text";
        if (sawNonDisplay && !sawStore) return "internal_logic";
        return "data_or_table";
    }

    private static string HigherPriority(string a, string b)
    {
        if (a == "ui_direct" || b == "ui_direct") return "ui_direct";
        if (a == "composed_text" || b == "composed_text") return "composed_text";
        return "data_or_table";
    }

    private static Dictionary<string, AssetFinding> ScanUnityAssets(
        string chinaData,
        TranslationCoverage cov,
        out List<string> missingEnTextAssets)
    {
        var findings = new Dictionary<string, AssetFinding>(StringComparer.Ordinal);
        var missingTaSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        List<string> files = new List<string>();
        files.AddRange(Directory.GetFiles(chinaData, "level*"));
        files.AddRange(Directory.GetFiles(chinaData, "sharedassets*.assets"));
        string resources = Path.Combine(chinaData, "resources.assets");
        if (File.Exists(resources)) files.Add(resources);

        foreach (string filePath in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            string fileName = Path.GetFileName(filePath);
            if (fileName.EndsWith(".resS", StringComparison.OrdinalIgnoreCase)
                || fileName.EndsWith(".resource", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            byte[] data = File.ReadAllBytes(filePath);
            bool isResources = string.Equals(fileName, "resources.assets", StringComparison.OrdinalIgnoreCase);

            bool skipNextTextAssetBody = false;
            foreach (string text in IterUnityAlignedStrings(data))
            {
                if (skipNextTextAssetBody)
                {
                    skipNextTextAssetBody = false;
                    continue;
                }

                if (isResources && cov.TextAssetNames.Contains(text))
                {
                    // In Unity TextAsset binary layout, m_Name is immediately followed by m_Script.
                    skipNextTextAssetBody = true;
                    continue;
                }

                // Detect potentially missing *_en* TextAsset names inside resources.assets
                if (isResources && text.Length >= 4 && text.Length <= 48
                    && text.IndexOf("_en", StringComparison.OrdinalIgnoreCase) >= 0
                    && Regex.IsMatch(text, "^[A-Za-z0-9_]+$")
                    && !cov.TextAssetNames.Contains(text))
                {
                    missingTaSet.Add(text);
                }

                // Skip huge raw TextAsset bodies (already covered by textassets.map) and noisy engine metadata
                if (isResources && text.Length > 1500) continue;
                if (!IsCandidateEnglishText(text, isAssetScan: true)) continue;
                if (!LooksStronglyHumanText(text)) continue;
                if (IsCoveredByRuntime(text, cov)) continue;

                AssetFinding finding;
                if (!findings.TryGetValue(text, out finding))
                {
                    finding = new AssetFinding { Source = text };
                    findings[text] = finding;
                }
                finding.Files.Add(fileName);
            }
        }

        missingEnTextAssets = missingTaSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        return findings;
    }

    private static IEnumerable<string> IterUnityAlignedStrings(byte[] data)
    {
        int offset = 0;
        int end = data.Length;
        while (offset + 8 <= end)
        {
            uint len = BitConverter.ToUInt32(data, offset);
            if (len >= 3 && len <= 4000 && offset + 4 + len <= end)
            {
                int iLen = (int)len;
                int paddedEnd = offset + 4 + ((iLen + 3) & ~3);
                if (paddedEnd <= end)
                {
                    bool padZero = true;
                    for (int p = offset + 4 + iLen; p < paddedEnd; p++)
                    {
                        if (data[p] != 0) { padZero = false; break; }
                    }
                    if (padZero && LooksAsciiOrUtf8Printable(data, offset + 4, iLen))
                    {
                        string text = null;
                        try
                        {
                            text = new UTF8Encoding(false, true).GetString(data, offset + 4, iLen);
                        }
                        catch
                        {
                            text = null;
                        }
                        if (text != null)
                        {
                            yield return text;
                            offset = Math.Max(offset + 4, paddedEnd);
                            continue;
                        }
                    }
                }
            }
            offset += 4;
        }
    }

    private static bool LooksAsciiOrUtf8Printable(byte[] data, int start, int length)
    {
        bool hasAsciiLetter = false;
        for (int i = 0; i < length; i++)
        {
            byte b = data[start + i];
            if (b < 0x20 && b != 0x09 && b != 0x0A && b != 0x0D) return false;
            if (b == 0x7F) return false;
            if ((b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z')) hasAsciiLetter = true;
        }
        return hasAsciiLetter;
    }

    private static bool IsCandidateEnglishText(string value, bool isAssetScan)
    {
        if (string.IsNullOrEmpty(value)) return false;
        string trimmed = value.Trim();
        if (trimmed.Length < 2) return false;
        if (ControlRe.IsMatch(value)) return false;
        if (CyrillicRe.IsMatch(value) || HanRe.IsMatch(value)) return false;
        if (value.Contains("Ð") || value.Contains("Ñ")) return false;
        if (RichTextRe.IsMatch(trimmed) && RichTextRe.Replace(trimmed, "").Trim().Length == 0) return false;
        if (AssetExtRe.IsMatch(trimmed)) return false;
        if (IdentifierNoiseRe.IsMatch(trimmed)) return false;
        if (InternalKeyExactRe.IsMatch(trimmed)) return false;

        string plain = PlaceholderRe.Replace(RichTextRe.Replace(trimmed, ""), "").Trim();
        if (CountVisibleLatin(plain) < 2) return false;

        // Skip file/resource paths without spaces
        if (!plain.Contains(" ") && (plain.Contains("/") || plain.Contains("\\"))) return false;
        // Skip hex colors, GUIDs, shader/property names
        if (Regex.IsMatch(plain, "^#?[0-9A-Fa-f]{6,8}$")) return false;
        if (Regex.IsMatch(plain, "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")) return false;

        if (isAssetScan)
        {
            // Filter out Unity shader / engine / font / MonoScript strings common in binary assets
            if (plain.StartsWith("Unity", StringComparison.Ordinal)
                || plain.StartsWith("Shader", StringComparison.Ordinal)
                || plain.StartsWith("HLSL", StringComparison.Ordinal)
                || plain.StartsWith("GLSL", StringComparison.Ordinal)
                || plain.StartsWith("CGPROGRAM", StringComparison.Ordinal)
                || plain.Contains("SubShader")
                || plain.Contains("Pass {")
                || plain.Contains("Texture2D")
                || plain.Contains("Copyright (c)")
                || plain.Contains("Licensed under")
                || plain.Contains("SIL Open Font")
                || plain.Contains("Microsoft Corporation")
                || plain.Contains("TMP_")
                || plain.Contains("TextMeshPro")
                || plain.Contains("m_Enabled")
                || plain.Contains("m_Script")
                || plain.Contains("Assembly-CSharp"))
            {
                return false;
            }
        }

        return true;
    }

    private static bool LooksStronglyHumanText(string value)
    {
        string plain = PlaceholderRe.Replace(RichTextRe.Replace(value, ""), "").Trim();
        if (plain.Length < 4) return false;
        // Multi-word English text with spaces (most reliable indicator of UI/prose text)
        MatchCollection words = LatinWordRe.Matches(plain);
        if (plain.Contains(" ") && words.Count >= 2)
        {
            // Reject code-like strings with lots of braces/semicolons/slashes
            if (plain.Contains("()") || plain.Contains("::") || plain.Contains("->")
                || plain.Contains("==") || plain.Contains("!="))
            {
                return false;
            }
            return true;
        }
        // Single capitalized UI word with punctuation (e.g. "Settings:", "Continue!", "Budget:")
        if (words.Count == 1 && char.IsUpper(plain[0]) && Regex.IsMatch(plain, "^[A-Z][a-z]{2,18}[:!?]?$"))
        {
            return true;
        }
        return false;
    }

    private static List<string> CollectRuntimeLogWarnings(string gameDir, string chinaData)
    {
        List<string> results = new List<string>();
        List<string> candidates = new List<string>
        {
            Path.Combine(chinaData, "output_log.txt"),
            Path.Combine(gameDir, "output_log.txt"),
        };

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            string localLow = Path.Combine(userProfile, "AppData", "LocalLow");
            if (Directory.Exists(localLow))
            {
                try
                {
                    foreach (string dir in Directory.GetDirectories(localLow))
                    {
                        foreach (string sub in Directory.GetDirectories(dir))
                        {
                            string name = Path.GetFileName(sub);
                            if (name.IndexOf("Mao", StringComparison.OrdinalIgnoreCase) >= 0
                                || name.IndexOf("China", StringComparison.OrdinalIgnoreCase) >= 0
                                || Path.GetFileName(dir).IndexOf("Nostalgames", StringComparison.OrdinalIgnoreCase) >= 0
                                || Path.GetFileName(dir).IndexOf("Kremlingames", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                string p1 = Path.Combine(sub, "output_log.txt");
                                string p2 = Path.Combine(sub, "Player.log");
                                if (File.Exists(p1)) candidates.Add(p1);
                                if (File.Exists(p2)) candidates.Add(p2);
                            }
                        }
                    }
                }
                catch
                {
                    // Best-effort log lookup
                }
            }
        }

        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string logPath in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(logPath)) continue;
            try
            {
                foreach (string line in File.ReadAllLines(logPath, Encoding.UTF8))
                {
                    if (line.IndexOf("[MaoLegacyZH]", StringComparison.Ordinal) >= 0 && seen.Add(line))
                    {
                        results.Add(SanitizePath(line, gameDir));
                    }
                }
            }
            catch
            {
                // Ignore locked log file
            }
        }
        return results;
    }

    private static void WriteJsonReport(
        string path,
        TranslationCoverage cov,
        Dictionary<string, ManagedFinding> managed,
        Dictionary<string, AssetFinding> assets,
        List<string> missingEnTextAssets,
        List<string> logWarnings)
    {
        var orderedManaged = managed.Values
            .OrderBy(f => PriorityRank(f.Priority))
            .ThenByDescending(f => f.Occurrences)
            .ThenBy(f => f.Source, StringComparer.Ordinal)
            .ToList();
        var orderedAssets = assets.Values
            .OrderBy(f => f.Source, StringComparer.Ordinal)
            .ToList();

        using (StreamWriter w = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            w.NewLine = "\n";
            w.WriteLine("{");
            w.WriteLine("  \"summary\": {");
            w.WriteLine($"    \"loaded_strings_map\": {cov.Exact.Count},");
            w.WriteLine($"    \"loaded_textassets\": {cov.TextAssetNames.Count},");
            w.WriteLine($"    \"managed_ui_direct\": {orderedManaged.Count(f => f.Priority == "ui_direct")},");
            w.WriteLine($"    \"managed_composed_text\": {orderedManaged.Count(f => f.Priority == "composed_text")},");
            w.WriteLine($"    \"managed_data_or_table\": {orderedManaged.Count(f => f.Priority == "data_or_table")},");
            w.WriteLine($"    \"unity_asset_candidates\": {orderedAssets.Count},");
            w.WriteLine($"    \"missing_en_textasset_names\": {missingEnTextAssets.Count},");
            w.WriteLine($"    \"runtime_log_entries\": {logWarnings.Count}");
            w.WriteLine("  },");

            w.Write("  \"missing_en_textasset_names\": [");
            WriteStringArray(w, missingEnTextAssets);
            w.WriteLine("],");

            w.Write("  \"runtime_log_entries\": [");
            WriteStringArray(w, logWarnings);
            w.WriteLine("],");

            w.WriteLine("  \"managed_untranslated\": [");
            for (int i = 0; i < orderedManaged.Count; i++)
            {
                ManagedFinding f = orderedManaged[i];
                w.Write("    {\"priority\":\"");
                w.Write(JsonEscape(f.Priority));
                w.Write("\",\"occurrences\":");
                w.Write(f.Occurrences);
                w.Write(",\"in_cyrillic_method\":");
                w.Write(f.InCyrillicMethod ? "true" : "false");
                w.Write(",\"source\":\"");
                w.Write(JsonEscape(f.Source));
                w.Write("\",\"assemblies\":[");
                WriteStringArray(w, f.Assemblies.OrderBy(s => s, StringComparer.Ordinal));
                w.Write("],\"contexts\":[");
                WriteStringArray(w, f.Contexts.OrderBy(s => s, StringComparer.Ordinal).Take(8));
                w.Write("]}");
                w.WriteLine(i + 1 < orderedManaged.Count ? "," : "");
            }
            w.WriteLine("  ],");

            w.WriteLine("  \"unity_asset_untranslated\": [");
            for (int i = 0; i < orderedAssets.Count; i++)
            {
                AssetFinding f = orderedAssets[i];
                w.Write("    {\"source\":\"");
                w.Write(JsonEscape(f.Source));
                w.Write("\",\"files\":[");
                WriteStringArray(w, f.Files.OrderBy(s => s, StringComparer.Ordinal));
                w.Write("]}");
                w.WriteLine(i + 1 < orderedAssets.Count ? "," : "");
            }
            w.WriteLine("  ]");
            w.WriteLine("}");
        }
    }

    private static void WriteTextReport(
        string path,
        TranslationCoverage cov,
        Dictionary<string, ManagedFinding> managed,
        Dictionary<string, AssetFinding> assets,
        List<string> missingEnTextAssets,
        List<string> logWarnings)
    {
        var orderedManaged = managed.Values
            .OrderBy(f => PriorityRank(f.Priority))
            .ThenByDescending(f => f.Occurrences)
            .ThenBy(f => f.Source, StringComparer.Ordinal)
            .ToList();

        using (StreamWriter w = new StreamWriter(path, false, new UTF8Encoding(true)))
        {
            w.NewLine = "\r\n";
            w.WriteLine("Mao's Legacy 简体中文补丁 - 本地漏译扫描报告");
            w.WriteLine("================================================");
            w.WriteLine($"已加载词库条目：{cov.Exact.Count} 条，已覆盖 TextAsset：{cov.TextAssetNames.Count} 个");
            w.WriteLine($"程序集直接显示漏译 (ui_direct)     : {orderedManaged.Count(f => f.Priority == "ui_direct")}");
            w.WriteLine($"程序集动态拼接漏译 (composed_text) : {orderedManaged.Count(f => f.Priority == "composed_text")}");
            w.WriteLine($"程序集其他英文候选 (data_or_table) : {orderedManaged.Count(f => f.Priority == "data_or_table")}");
            w.WriteLine($"Unity 场景/资源英文候选            : {assets.Count}");
            w.WriteLine($"未覆盖的 *_en* TextAsset 名称      : {missingEnTextAssets.Count}");
            w.WriteLine($"运行日志中的 [MaoLegacyZH] 记录    : {logWarnings.Count}");
            w.WriteLine();

            if (missingEnTextAssets.Count > 0)
            {
                w.WriteLine("--- 未覆盖的 *_en* TextAsset 名称 ---");
                foreach (string name in missingEnTextAssets) w.WriteLine("  " + name);
                w.WriteLine();
            }

            foreach (string prio in new[] { "ui_direct", "composed_text", "data_or_table" })
            {
                var group = orderedManaged.Where(f => f.Priority == prio).ToList();
                w.WriteLine($"--- 程序集漏译 [{prio}] ({group.Count} 条) ---");
                foreach (ManagedFinding f in group)
                {
                    string preview = f.Source.Replace("\r", "").Replace("\n", "\\n");
                    string ctx = string.Join(", ", f.Contexts.Take(3));
                    w.WriteLine($"  [{f.Occurrences}x | ru_method={f.InCyrillicMethod}] {preview}");
                    w.WriteLine($"      @ {ctx}");
                }
                w.WriteLine();
            }

            w.WriteLine($"--- Unity 场景/资源英文候选 ({assets.Count} 条) ---");
            foreach (AssetFinding f in assets.Values.OrderBy(a => a.Source, StringComparer.Ordinal))
            {
                string preview = f.Source.Replace("\r", "").Replace("\n", "\\n");
                w.WriteLine($"  [{string.Join(",", f.Files)}] {preview}");
            }
            w.WriteLine();

            if (logWarnings.Count > 0)
            {
                w.WriteLine($"--- 运行日志 [MaoLegacyZH] 记录 ({logWarnings.Count} 条) ---");
                foreach (string line in logWarnings) w.WriteLine("  " + line);
            }
        }
    }

    private static int PriorityRank(string prio)
    {
        if (prio == "ui_direct") return 0;
        if (prio == "composed_text") return 1;
        return 2;
    }

    private static int CountVisibleLatin(string value)
    {
        if (string.IsNullOrEmpty(value)) return 0;
        int count = 0;
        bool inTag = false;
        foreach (char c in value)
        {
            if (c == '<') { inTag = true; continue; }
            if (c == '>') { inTag = false; continue; }
            if (!inTag && ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))) count++;
        }
        return count;
    }

    private static string NormalizeForMatch(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string plain = RichTextRe.Replace(text, "");
        plain = plain.Replace("\r", "").Replace("\n", " ").Replace("|", " ");
        plain = Regex.Replace(plain, "\\s+", " ").Trim();
        return plain;
    }

    private static string SanitizePath(string text, string gameDir)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string cleaned = text;
        if (!string.IsNullOrEmpty(gameDir))
        {
            cleaned = Regex.Replace(cleaned, Regex.Escape(gameDir), "<game-root>", RegexOptions.IgnoreCase);
            string altGameDir = gameDir.Replace('\\', '/');
            if (altGameDir != gameDir)
            {
                cleaned = Regex.Replace(cleaned, Regex.Escape(altGameDir), "<game-root>", RegexOptions.IgnoreCase);
            }
        }
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            cleaned = Regex.Replace(cleaned, Regex.Escape(userProfile), "<user-profile>", RegexOptions.IgnoreCase);
            string altProfile = userProfile.Replace('\\', '/');
            if (altProfile != userProfile)
            {
                cleaned = Regex.Replace(cleaned, Regex.Escape(altProfile), "<user-profile>", RegexOptions.IgnoreCase);
            }
        }
        cleaned = Regex.Replace(cleaned, @"[A-Za-z]:[/\\]Users[/\\][^/\\:\r\n""']+", "<user-profile>", RegexOptions.IgnoreCase);
        return cleaned;
    }

    private static string DecodeB64(string b64)
    {
        return Encoding.UTF8.GetString(Convert.FromBase64String(b64));
    }

    private static void WriteStringArray(TextWriter w, IEnumerable<string> values)
    {
        bool first = true;
        foreach (string v in values)
        {
            if (!first) w.Write(',');
            first = false;
            w.Write('"');
            w.Write(JsonEscape(v));
            w.Write('"');
        }
    }

    private static string JsonEscape(string value)
    {
        if (value == null) return string.Empty;
        StringBuilder sb = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) { sb.Append("\\u"); sb.Append(((int)c).ToString("x4")); }
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> roots)
    {
        foreach (TypeDefinition type in roots)
        {
            yield return type;
            foreach (TypeDefinition nested in AllTypes(type.NestedTypes))
            {
                yield return nested;
            }
        }
    }
}
}
