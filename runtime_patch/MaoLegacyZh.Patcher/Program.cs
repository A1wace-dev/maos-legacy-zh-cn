using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MaoLegacyZh.Patcher
{
internal static class Program
{
    private const string RuntimeTypeName = "MaoLegacyZh.ZhRuntime";

    private sealed class PatchResult
    {
        public string Assembly { get; private set; }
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
        if (args.Length != 2)
        {
            Console.Error.WriteLine("usage: MaoLegacyZh.Patcher <game-directory> <runtime-dll>");
            return 2;
        }

        string gameDirectory = Path.GetFullPath(args[0]);
        string runtimeSource = Path.GetFullPath(args[1]);
        string managedDirectory = Path.Combine(gameDirectory, "China_Data", "Managed");
        if (!Directory.Exists(managedDirectory))
        {
            throw new DirectoryNotFoundException(managedDirectory);
        }
        if (!File.Exists(runtimeSource))
        {
            throw new FileNotFoundException("Runtime DLL not found", runtimeSource);
        }

        string runtimeDestination = Path.Combine(managedDirectory, Path.GetFileName(runtimeSource));
        File.Copy(runtimeSource, runtimeDestination, true);

        List<PatchResult> results = new List<PatchResult>();
        foreach (string assemblyName in new[]
        {
            "Assembly-CSharp.dll",
            "Assembly-CSharp-firstpass.dll",
            "NewResolutionDialog.dll",
        })
        {
            string assemblyPath = Path.Combine(managedDirectory, assemblyName);
            if (!File.Exists(assemblyPath))
            {
                continue;
            }

            PatchResult result = PatchAssembly(assemblyPath, runtimeDestination, managedDirectory);
            results.Add(result);
        }

        foreach (PatchResult result in results)
        {
            Console.WriteLine(
                $"{result.Assembly}: init={result.InitializeCalls}, language={result.LanguageReads}, " +
                $"format={result.FormatCalls}, gui={result.GuiCallsPatched}/{result.GuiStringCalls}, " +
                $"layout={result.LayoutMethodsPatched}, " +
                $"textasset={result.TextAssetReads}, textmesh.get={result.TextMeshReads}, " +
                $"textmesh.set={result.TextMeshWrites}, ui.get={result.UiTextReads}, ui.set={result.UiTextWrites}, " +
                $"tmp.get={result.TmpTextReads}, tmp.set={result.TmpTextWrites}");
        }

        if (results.Sum(result => result.InitializeCalls) == 0
            || results.Sum(result => result.LanguageReads) == 0
            || results.Sum(result => result.FormatCalls) == 0
            || results.Sum(result => result.GuiCallsPatched) == 0
            || results.Sum(result => result.LayoutMethodsPatched) == 0
            || results.Sum(result => result.TextAssetReads) == 0
            || results.Sum(result => result.TextMeshWrites) == 0)
        {
            throw new InvalidOperationException("Required runtime hooks were not found; refusing incomplete patch");
        }

        return 0;
    }

    private static PatchResult PatchAssembly(string assemblyPath, string runtimePath, string managedDirectory)
    {
        string backupPath = assemblyPath + ".original";
        if (!File.Exists(backupPath))
        {
            File.Copy(assemblyPath, backupPath);
        }

        DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDirectory);
        resolver.AddSearchDirectory(Path.GetDirectoryName(runtimePath)!);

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
        MethodReference prepareForLayout = Import(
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
                if (!method.HasBody)
                {
                    continue;
                }

                if (method.Name == "Text"
                    && method.ReturnType.FullName == "System.String"
                    && method.Parameters.Count == 2
                    && method.Parameters[0].ParameterType.FullName == "System.String"
                    && method.Parameters[1].ParameterType.FullName == "System.Int32")
                {
                    Instruction first = method.Body.Instructions[0];
                    ILProcessor processor = method.Body.GetILProcessor();
                    processor.InsertBefore(first, Instruction.Create(OpCodes.Ldarg, method.Parameters[0]));
                    processor.InsertBefore(first, Instruction.Create(OpCodes.Ldarg, method.Parameters[1]));
                    processor.InsertBefore(first, Instruction.Create(OpCodes.Call, prepareForLayout));
                    processor.InsertBefore(first, Instruction.Create(OpCodes.Starg, method.Parameters[0]));
                    layoutMethodsPatched++;
                }

                if (method.Name == "Awake")
                {
                    method.Body.Instructions.Insert(0, Instruction.Create(OpCodes.Call, initialize));
                    initializeCalls++;
                }

                foreach (Instruction instruction in method.Body.Instructions)
                {
                    MethodReference called = instruction.Operand as MethodReference;
                    if (called == null)
                    {
                        continue;
                    }

                    MethodReference replacement = null;
                    string declaringType = called.DeclaringType.FullName;
                    if (declaringType == "UnityEngine.PlayerPrefs" && called.Name == "GetInt")
                    {
                        replacement = called.Parameters.Count == 1 ? getIntOne : getIntTwo;
                        languageReads++;
                    }
                    else if (declaringType == "System.String" && called.Name == "Format")
                    {
                        replacement = Import(
                            runtimeType,
                            module,
                            "Format",
                            called.Parameters.Select(parameter => parameter.ParameterType.FullName).ToArray());
                        formatCalls++;
                    }
                    else if ((declaringType == "UnityEngine.GUI" || declaringType == "UnityEngine.GUILayout")
                        && called.Parameters.Any(parameter =>
                            parameter.ParameterType.FullName == "System.String"
                            || parameter.ParameterType.FullName == "System.String[]"
                            || parameter.ParameterType.FullName == "UnityEngine.GUIContent"
                            || parameter.ParameterType.FullName == "UnityEngine.GUIContent[]"))
                    {
                        guiStringCalls++;
                        replacement = TryImport(
                            runtimeType,
                            module,
                            "Gui" + called.Name,
                            called.Parameters.Select(parameter => parameter.ParameterType.FullName).ToArray());
                        if (replacement != null)
                        {
                            guiCallsPatched++;
                        }
                        else
                        {
                            unsupportedGuiCalls.Add(
                                declaringType + "." + called.Name + "(" + string.Join(", ",
                                    called.Parameters.Select(parameter => parameter.ParameterType.FullName)) + ")");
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
                    else if (declaringType == "TMPro.TMP_Text" && called.Name == "get_text")
                    {
                        replacement = getTmpText;
                        tmpTextReads++;
                    }
                    else if (declaringType == "TMPro.TMP_Text" && called.Name == "set_text")
                    {
                        replacement = setTmpText;
                        tmpTextWrites++;
                    }

                    if (replacement != null)
                    {
                        instruction.OpCode = OpCodes.Call;
                        instruction.Operand = replacement;
                    }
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
        return new PatchResult(
            Path.GetFileName(assemblyPath),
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
