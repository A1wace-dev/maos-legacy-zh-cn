using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace MaoLegacyZh.Patcher
{
internal static class Program
{
    private const string RuntimeAssemblyName = "MaoLegacyZh.Runtime";
    private const string RuntimeTypeName = "MaoLegacyZh.ZhRuntime";

    private static readonly string[] TargetAssemblies =
    {
        "Assembly-CSharp.dll",
        "Assembly-CSharp-firstpass.dll",
        "NewResolutionDialog.dll",
    };

    private static readonly HashSet<string> TmpDeclaringTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "TMPro.TMP_Text",
        "TMPro.TextMeshPro",
        "TMPro.TextMeshProUGUI",
    };

    private sealed class PatchResult
    {
        public string Assembly { get; private set; }
        public bool BackupRefreshed { get; private set; }
        public int InitializeCalls { get; private set; }
        public int LanguageReads { get; private set; }
        public int FormatCalls { get; private set; }
        public int GuiStringCalls { get; private set; }
        public int GuiCallsPatched { get; private set; }
        public int LayoutMethodsPatched { get; private set; }
        public int TextAssetReads { get; private set; }
        public int TextMeshReads { get; private set; }
        public int TextMeshWrites { get; private set; }
        public int UiTextReads { get; private set; }
        public int UiTextWrites { get; private set; }
        public int TmpTextReads { get; private set; }
        public int TmpTextWrites { get; private set; }

        public PatchResult(
            string assembly,
            bool backupRefreshed,
            int initializeCalls,
            int languageReads,
            int formatCalls,
            int guiStringCalls,
            int guiCallsPatched,
            int layoutMethodsPatched,
            int textAssetReads,
            int textMeshReads,
            int textMeshWrites,
            int uiTextReads,
            int uiTextWrites,
            int tmpTextReads,
            int tmpTextWrites)
        {
            Assembly = assembly;
            BackupRefreshed = backupRefreshed;
            InitializeCalls = initializeCalls;
            LanguageReads = languageReads;
            FormatCalls = formatCalls;
            GuiStringCalls = guiStringCalls;
            GuiCallsPatched = guiCallsPatched;
            LayoutMethodsPatched = layoutMethodsPatched;
            TextAssetReads = textAssetReads;
            TextMeshReads = textMeshReads;
            TextMeshWrites = textMeshWrites;
            UiTextReads = uiTextReads;
            UiTextWrites = uiTextWrites;
            TmpTextReads = tmpTextReads;
            TmpTextWrites = tmpTextWrites;
        }
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && string.Equals(args[0], "--restore", StringComparison.OrdinalIgnoreCase))
            {
                return Restore(args[1]);
            }

            if (args.Length != 2)
            {
                Console.Error.WriteLine("usage: MaoLegacyZh.Patcher <game-directory> <runtime-dll>");
                Console.Error.WriteLine("       MaoLegacyZh.Patcher --restore <game-directory>");
                return 2;
            }

            string gameDirectory = Path.GetFullPath(args[0].Trim().TrimEnd('"', '\\', '/'));
            string runtimeSource = Path.GetFullPath(args[1].Trim().Trim('"'));
            string managedDirectory = ResolveManagedDirectory(gameDirectory);
            if (!File.Exists(runtimeSource))
            {
                throw new FileNotFoundException("Runtime DLL not found", runtimeSource);
            }

            string runtimeDestination = Path.Combine(managedDirectory, Path.GetFileName(runtimeSource));
            if (!string.Equals(
                Path.GetFullPath(runtimeSource),
                Path.GetFullPath(runtimeDestination),
                StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(runtimeSource, runtimeDestination, true);
            }

            List<PatchResult> results = new List<PatchResult>();
            foreach (string assemblyName in TargetAssemblies)
            {
                string assemblyPath = Path.Combine(managedDirectory, assemblyName);
                if (!File.Exists(assemblyPath))
                {
                    continue;
                }

                PatchResult result = PatchAssembly(assemblyPath, runtimeDestination, managedDirectory);
                results.Add(result);
            }

            if (results.Count == 0)
            {
                throw new FileNotFoundException("No target game assemblies found in " + managedDirectory);
            }

            foreach (PatchResult result in results)
            {
                Console.WriteLine(
                    $"{result.Assembly}: backupRefreshed={result.BackupRefreshed}, init={result.InitializeCalls}, " +
                    $"language={result.LanguageReads}, format={result.FormatCalls}, " +
                    $"gui={result.GuiCallsPatched}/{result.GuiStringCalls}, layout={result.LayoutMethodsPatched}, " +
                    $"textasset={result.TextAssetReads}, textmesh.get={result.TextMeshReads}, " +
                    $"textmesh.set={result.TextMeshWrites}, ui.get={result.UiTextReads}, ui.set={result.UiTextWrites}, " +
                    $"tmp.get={result.TmpTextReads}, tmp.set={result.TmpTextWrites}");
            }

            int totalInit = results.Sum(result => result.InitializeCalls);
            int totalLanguage = results.Sum(result => result.LanguageReads);
            int totalTextAsset = results.Sum(result => result.TextAssetReads);
            int totalTextWrites = results.Sum(result => result.TextMeshWrites + result.UiTextWrites + result.TmpTextWrites);
            if (totalInit == 0 || totalLanguage == 0 || totalTextAsset == 0 || totalTextWrites == 0)
            {
                throw new InvalidOperationException(
                    "Required core runtime hooks were not found; refusing incomplete patch " +
                    $"(init={totalInit}, language={totalLanguage}, textasset={totalTextAsset}, textWrites={totalTextWrites})");
            }

            if (results.Sum(result => result.FormatCalls) == 0)
            {
                Console.WriteLine("warning: no String.Format calls were patched");
            }
            if (results.Sum(result => result.GuiCallsPatched) == 0)
            {
                Console.WriteLine("warning: no IMGUI calls were patched");
            }
            if (results.Sum(result => result.LayoutMethodsPatched) == 0)
            {
                Console.WriteLine("warning: no Text(string, int) layout helper methods were patched");
            }

            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("[MaoLegacyZh.Patcher] ERROR: " + exception.Message);
            Console.Error.WriteLine(exception.ToString());
            return 1;
        }
    }

    private static int Restore(string rawGameDirectory)
    {
        string gameDirectory = Path.GetFullPath(rawGameDirectory.Trim().TrimEnd('"', '\\', '/'));
        string managedDirectory = ResolveManagedDirectory(gameDirectory);
        int restored = 0;

        foreach (string assemblyName in TargetAssemblies)
        {
            string assemblyPath = Path.Combine(managedDirectory, assemblyName);
            string backupPath = assemblyPath + ".original";
            if (!File.Exists(backupPath))
            {
                continue;
            }

            if (IsAssemblyPatched(backupPath))
            {
                Console.Error.WriteLine($"warning: backup {Path.GetFileName(backupPath)} appears patched; skipping");
                continue;
            }

            File.Copy(backupPath, assemblyPath, true);
            File.Delete(backupPath);
            restored++;
            Console.WriteLine($"restored {assemblyName} sha256={Sha256(assemblyPath)}");
        }

        string runtimePath = Path.Combine(managedDirectory, RuntimeAssemblyName + ".dll");
        if (File.Exists(runtimePath))
        {
            File.Delete(runtimePath);
            Console.WriteLine("removed " + Path.GetFileName(runtimePath));
        }

        Console.WriteLine("restored_count=" + restored);
        return 0;
    }

    private static string ResolveManagedDirectory(string gameDirectory)
    {
        string[] candidates =
        {
            Path.Combine(gameDirectory, "China_Data", "Managed"),
            Path.Combine(gameDirectory, "China.app", "Contents", "Resources", "Data", "Managed"),
        };
        foreach (string candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("Managed directory not found under " + gameDirectory);
    }

    private static bool IsAssemblyPatched(string assemblyPath)
    {
        using (ModuleDefinition module = ModuleDefinition.ReadModule(
            assemblyPath,
            new ReaderParameters { InMemory = true, ReadingMode = ReadingMode.Immediate }))
        {
            return module.AssemblyReferences.Any(reference =>
                string.Equals(reference.Name, RuntimeAssemblyName, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static PatchResult PatchAssembly(string assemblyPath, string runtimePath, string managedDirectory)
    {
        string backupPath = assemblyPath + ".original";
        bool currentlyPatched = IsAssemblyPatched(assemblyPath);
        bool backupRefreshed = false;

        if (!currentlyPatched)
        {
            // Target assembly is clean (first install or freshly updated by Steam).
            // Always refresh the backup from this clean assembly so a stale backup
            // from an older game version can never downgrade the game.
            File.Copy(assemblyPath, backupPath, true);
            backupRefreshed = true;
        }
        else
        {
            if (!File.Exists(backupPath))
            {
                throw new InvalidOperationException(
                    $"{Path.GetFileName(assemblyPath)} is already patched but {Path.GetFileName(backupPath)} is missing. " +
                    "Please verify game files in Steam and run the installer again.");
            }
            if (IsAssemblyPatched(backupPath))
            {
                throw new InvalidOperationException(
                    $"{Path.GetFileName(backupPath)} is corrupted (already patched). " +
                    "Please verify game files in Steam and run the installer again.");
            }
        }

        DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDirectory);
        string runtimeDir = Path.GetDirectoryName(runtimePath);
        if (!string.IsNullOrEmpty(runtimeDir))
        {
            resolver.AddSearchDirectory(runtimeDir);
        }

        using (ModuleDefinition runtimeModule = ModuleDefinition.ReadModule(
            runtimePath,
            new ReaderParameters { AssemblyResolver = resolver, ReadingMode = ReadingMode.Immediate }))
        using (ModuleDefinition module = ModuleDefinition.ReadModule(
            backupPath,
            new ReaderParameters
            {
                AssemblyResolver = resolver,
                InMemory = true,
                ReadingMode = ReadingMode.Immediate,
            }))
        {
            TypeDefinition runtimeType = runtimeModule.GetType(RuntimeTypeName);
            if (runtimeType == null)
            {
                throw new InvalidOperationException("Runtime type not found: " + RuntimeTypeName);
            }

            MethodReference initialize = Import(runtimeType, module, "Initialize", Array.Empty<string>());
            MethodReference getIntOne = Import(runtimeType, module, "GetInt", new[] { "System.String" });
            MethodReference getIntTwo = Import(runtimeType, module, "GetInt", new[] { "System.String", "System.Int32" });
            MethodReference getTextAsset = Import(runtimeType, module, "GetText", new[] { "UnityEngine.TextAsset" });
            MethodReference getTextMesh = Import(runtimeType, module, "GetText", new[] { "UnityEngine.TextMesh" });
            MethodReference setTextMesh = Import(runtimeType, module, "SetText", new[] { "UnityEngine.TextMesh", "System.String" });
            MethodReference getUiText = Import(runtimeType, module, "GetText", new[] { "UnityEngine.UI.Text" });
            MethodReference setUiText = Import(runtimeType, module, "SetText", new[] { "UnityEngine.UI.Text", "System.String" });
            MethodReference getTmpText = Import(runtimeType, module, "GetText", new[] { "TMPro.TMP_Text" });
            MethodReference setTmpText = Import(runtimeType, module, "SetText", new[] { "TMPro.TMP_Text", "System.String" });
            MethodReference setTmpTextWithSync = TryImport(
                runtimeType,
                module,
                "SetTmpText",
                new[] { "TMPro.TMP_Text", "System.String", "System.Boolean" });
            MethodReference prepareForLayout = TryImport(
                runtimeType,
                module,
                "PrepareForLayout",
                new[] { "System.String", "System.Int32" });

            int initializeCalls = 0;
            int languageReads = 0;
            int formatCalls = 0;
            int guiStringCalls = 0;
            int guiCallsPatched = 0;
            int layoutMethodsPatched = 0;
            HashSet<string> unsupportedGuiCalls = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> unsupportedFormatCalls = new HashSet<string>(StringComparer.Ordinal);
            int textAssetReads = 0;
            int textMeshReads = 0;
            int textMeshWrites = 0;
            int uiTextReads = 0;
            int uiTextWrites = 0;
            int tmpTextReads = 0;
            int tmpTextWrites = 0;

            foreach (TypeDefinition type in AllTypes(module.Types))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody || method.Body.Instructions.Count == 0)
                    {
                        continue;
                    }

                    bool modified = false;
                    bool shouldPatchLayout = prepareForLayout != null
                        && method.Name == "Text"
                        && method.ReturnType.FullName == "System.String"
                        && method.Parameters.Count == 2
                        && method.Parameters[0].ParameterType.FullName == "System.String"
                        && method.Parameters[1].ParameterType.FullName == "System.Int32";
                    bool shouldPatchAwake = !method.IsStatic
                        && method.Name == "Awake"
                        && method.Parameters.Count == 0;

                    if (shouldPatchLayout || shouldPatchAwake)
                    {
                        method.Body.SimplifyMacros();
                        Instruction first = method.Body.Instructions[0];
                        ILProcessor processor = method.Body.GetILProcessor();

                        if (shouldPatchLayout)
                        {
                            processor.InsertBefore(first, Instruction.Create(OpCodes.Ldarg, method.Parameters[0]));
                            processor.InsertBefore(first, Instruction.Create(OpCodes.Ldarg, method.Parameters[1]));
                            processor.InsertBefore(first, Instruction.Create(OpCodes.Call, prepareForLayout));
                            processor.InsertBefore(first, Instruction.Create(OpCodes.Starg, method.Parameters[0]));
                            layoutMethodsPatched++;
                            modified = true;
                        }

                        if (shouldPatchAwake)
                        {
                            processor.InsertBefore(first, Instruction.Create(OpCodes.Call, initialize));
                            initializeCalls++;
                            modified = true;
                        }
                    }

                    foreach (Instruction instruction in method.Body.Instructions)
                    {
                        if (instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt)
                        {
                            continue;
                        }

                        MethodReference called = instruction.Operand as MethodReference;
                        if (called == null)
                        {
                            continue;
                        }

                        MethodReference replacement = null;
                        string declaringType = called.DeclaringType.FullName;

                        if (declaringType == "UnityEngine.PlayerPrefs" && called.Name == "GetInt")
                        {
                            if (called.Parameters.Count == 1
                                && called.Parameters[0].ParameterType.FullName == "System.String")
                            {
                                replacement = getIntOne;
                                languageReads++;
                            }
                            else if (called.Parameters.Count == 2
                                && called.Parameters[0].ParameterType.FullName == "System.String"
                                && called.Parameters[1].ParameterType.FullName == "System.Int32")
                            {
                                replacement = getIntTwo;
                                languageReads++;
                            }
                        }
                        else if (declaringType == "System.String" && called.Name == "Format")
                        {
                            string[] paramTypes = called.Parameters
                                .Select(parameter => parameter.ParameterType.FullName)
                                .ToArray();
                            replacement = TryImport(runtimeType, module, "Format", paramTypes);
                            if (replacement != null)
                            {
                                formatCalls++;
                            }
                            else
                            {
                                unsupportedFormatCalls.Add(
                                    "System.String.Format(" + string.Join(", ", paramTypes) + ")");
                            }
                        }
                        else if ((declaringType == "UnityEngine.GUI" || declaringType == "UnityEngine.GUILayout")
                            && called.Parameters.Any(parameter =>
                                parameter.ParameterType.FullName == "System.String"
                                || parameter.ParameterType.FullName == "System.String[]"
                                || parameter.ParameterType.FullName == "UnityEngine.GUIContent"
                                || parameter.ParameterType.FullName == "UnityEngine.GUIContent[]"))
                        {
                            guiStringCalls++;
                            string[] paramTypes = called.Parameters
                                .Select(parameter => parameter.ParameterType.FullName)
                                .ToArray();
                            replacement = TryImport(runtimeType, module, "Gui" + called.Name, paramTypes);
                            if (replacement != null)
                            {
                                guiCallsPatched++;
                            }
                            else
                            {
                                unsupportedGuiCalls.Add(
                                    declaringType + "." + called.Name + "(" + string.Join(", ", paramTypes) + ")");
                            }
                        }
                        else if (declaringType == "UnityEngine.TextAsset" && called.Name == "get_text")
                        {
                            replacement = getTextAsset;
                            textAssetReads++;
                        }
                        else if (declaringType == "UnityEngine.TextMesh" && called.Name == "get_text")
                        {
                            replacement = getTextMesh;
                            textMeshReads++;
                        }
                        else if (declaringType == "UnityEngine.TextMesh" && called.Name == "set_text")
                        {
                            replacement = setTextMesh;
                            textMeshWrites++;
                        }
                        else if (declaringType == "UnityEngine.UI.Text" && called.Name == "get_text")
                        {
                            replacement = getUiText;
                            uiTextReads++;
                        }
                        else if (declaringType == "UnityEngine.UI.Text" && called.Name == "set_text")
                        {
                            replacement = setUiText;
                            uiTextWrites++;
                        }
                        else if (TmpDeclaringTypes.Contains(declaringType))
                        {
                            if (called.Name == "get_text" && called.Parameters.Count == 0)
                            {
                                replacement = getTmpText;
                                tmpTextReads++;
                            }
                            else if (called.Name == "set_text"
                                && called.Parameters.Count == 1
                                && called.Parameters[0].ParameterType.FullName == "System.String")
                            {
                                replacement = setTmpText;
                                tmpTextWrites++;
                            }
                            else if (called.Name == "SetText"
                                && called.Parameters.Count == 1
                                && called.Parameters[0].ParameterType.FullName == "System.String")
                            {
                                replacement = setTmpText;
                                tmpTextWrites++;
                            }
                            else if (called.Name == "SetText"
                                && setTmpTextWithSync != null
                                && called.Parameters.Count == 2
                                && called.Parameters[0].ParameterType.FullName == "System.String"
                                && called.Parameters[1].ParameterType.FullName == "System.Boolean")
                            {
                                replacement = setTmpTextWithSync;
                                tmpTextWrites++;
                            }
                        }

                        if (replacement != null)
                        {
                            instruction.OpCode = OpCodes.Call;
                            instruction.Operand = replacement;
                            modified = true;
                        }
                    }

                    if (modified)
                    {
                        method.Body.OptimizeMacros();
                    }
                }
            }

            string temporaryPath = assemblyPath + ".tmp";
            module.Write(temporaryPath, new WriterParameters { WriteSymbols = false });
            File.Copy(temporaryPath, assemblyPath, true);
            File.Delete(temporaryPath);

            Console.WriteLine($"patched {Path.GetFileName(assemblyPath)} sha256={Sha256(assemblyPath)}");
            foreach (string signature in unsupportedGuiCalls.OrderBy(value => value, StringComparer.Ordinal))
            {
                Console.WriteLine("unsupported gui call: " + signature);
            }
            foreach (string signature in unsupportedFormatCalls.OrderBy(value => value, StringComparer.Ordinal))
            {
                Console.WriteLine("unsupported format call: " + signature);
            }

            return new PatchResult(
                Path.GetFileName(assemblyPath),
                backupRefreshed,
                initializeCalls,
                languageReads,
                formatCalls,
                guiStringCalls,
                guiCallsPatched,
                layoutMethodsPatched,
                textAssetReads,
                textMeshReads,
                textMeshWrites,
                uiTextReads,
                uiTextWrites,
                tmpTextReads,
                tmpTextWrites);
        }
    }

    private static MethodReference Import(
        TypeDefinition runtimeType,
        ModuleDefinition targetModule,
        string name,
        IReadOnlyList<string> parameterTypes)
    {
        MethodDefinition method = runtimeType.Methods.Single(candidate =>
            candidate.Name == name
            && candidate.Parameters.Select(parameter => parameter.ParameterType.FullName)
                .SequenceEqual(parameterTypes));
        return targetModule.ImportReference(method);
    }

    private static MethodReference TryImport(
        TypeDefinition runtimeType,
        ModuleDefinition targetModule,
        string name,
        IReadOnlyList<string> parameterTypes)
    {
        MethodDefinition method = runtimeType.Methods.FirstOrDefault(candidate =>
            candidate.Name == name
            && candidate.Parameters.Select(parameter => parameter.ParameterType.FullName)
                .SequenceEqual(parameterTypes));
        return method == null ? null : targetModule.ImportReference(method);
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

    private static string Sha256(string path)
    {
        using (SHA256 sha256 = SHA256.Create())
        using (FileStream stream = File.OpenRead(path))
        {
            return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty);
        }
    }
}
}
