using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MaoLegacyZh.Exporter
{
internal static class Program
{
    private static readonly Regex Cyrillic = new Regex("[\\u0400-\\u052f]", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new Regex("\\{[^{}]+\\}|%[0-9$+\\-.]*[a-zA-Z]", RegexOptions.Compiled);
    private static readonly Regex RichText = new Regex("</?[a-zA-Z][^>]*>", RegexOptions.Compiled);

    private sealed class Entry
    {
        public string Source { get; private set; }
        public HashSet<string> Assemblies { get; private set; }
        public HashSet<string> Contexts { get; private set; }
        public int Occurrences { get; set; }
        public int CompositionOccurrences { get; set; }

        public Entry(string source)
        {
            Source = source;
            Assemblies = new HashSet<string>(StringComparer.Ordinal);
            Contexts = new HashSet<string>(StringComparer.Ordinal);
        }
    }

    private sealed class LiteralEntry
    {
        public int Offset { get; private set; }
        public string Value { get; private set; }
        public bool UsedInComposition { get; private set; }

        public LiteralEntry(int offset, string value, bool usedInComposition)
        {
            Offset = offset;
            Value = value;
            UsedInComposition = usedInComposition;
        }
    }

    private sealed class MethodEntry
    {
        public string Assembly { get; private set; }
        public string Type { get; private set; }
        public string Method { get; private set; }
        public List<LiteralEntry> Literals { get; private set; }

        public MethodEntry(string assembly, string type, string method, List<LiteralEntry> literals)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            Literals = literals;
        }
    }

    private sealed class TextCallEntry
    {
        public string Signature { get; private set; }
        public HashSet<string> Contexts { get; private set; }
        public int Occurrences { get; set; }

        public TextCallEntry(string signature)
        {
            Signature = signature;
            Contexts = new HashSet<string>(StringComparer.Ordinal);
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("usage: MaoLegacyZh.Exporter <game-directory> <output-directory>");
            return 2;
        }

        string gameDirectory = Path.GetFullPath(args[0]);
        string managedDirectory = Path.Combine(gameDirectory, "China_Data", "Managed");
        string outputDirectory = Path.GetFullPath(args[1]);
        if (!Directory.Exists(managedDirectory))
        {
            throw new DirectoryNotFoundException(managedDirectory);
        }
        Directory.CreateDirectory(outputDirectory);

        SortedDictionary<string, Entry> entries = new SortedDictionary<string, Entry>(StringComparer.Ordinal);
        List<MethodEntry> methods = new List<MethodEntry>();
        SortedDictionary<string, TextCallEntry> textCalls =
            new SortedDictionary<string, TextCallEntry>(StringComparer.Ordinal);
        List<string> skipped = new List<string>();
        int scannedAssemblies = 0;

        DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDirectory);
        AddSearchDirectory(resolver, RuntimeEnvironment.GetRuntimeDirectory());
        string frameworkRoot = Path.GetDirectoryName(
            RuntimeEnvironment.GetRuntimeDirectory().TrimEnd(Path.DirectorySeparatorChar));
        if (!String.IsNullOrEmpty(frameworkRoot))
        {
            AddSearchDirectory(resolver, Path.Combine(frameworkRoot, "v4.0.30319"));
            AddSearchDirectory(resolver, Path.Combine(frameworkRoot, "v2.0.50727"));
        }

        foreach (string installedPath in Directory.GetFiles(managedDirectory, "*.dll").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            if (Path.GetFileName(installedPath).StartsWith("MaoLegacyZh.", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string originalPath = installedPath + ".original";
            string scanPath = File.Exists(originalPath) ? originalPath : installedPath;
            try
            {
                ScanAssembly(scanPath, Path.GetFileName(installedPath), resolver, entries, methods, textCalls);
                scannedAssemblies++;
            }
            catch (Exception exception)
            {
                skipped.Add(Path.GetFileName(installedPath) + ": " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        string tsvPath = Path.Combine(outputDirectory, "managed_strings_ru.tsv");
        string jsonlPath = Path.Combine(outputDirectory, "managed_strings_ru.jsonl");
        string methodsPath = Path.Combine(outputDirectory, "managed_methods_literals.jsonl");
        string textCallsPath = Path.Combine(outputDirectory, "managed_text_api_calls.tsv");
        WriteTsv(tsvPath, entries.Values);
        WriteJsonLines(jsonlPath, entries.Values);
        WriteMethodJsonLines(methodsPath, methods);
        WriteTextCalls(textCallsPath, textCalls.Values);

        Console.WriteLine("assemblies_scanned=" + scannedAssemblies);
        Console.WriteLine("assemblies_skipped=" + skipped.Count);
        Console.WriteLine("unique_cyrillic_strings=" + entries.Count);
        Console.WriteLine("occurrences=" + entries.Values.Sum(entry => entry.Occurrences));
        Console.WriteLine("tsv=" + tsvPath);
        Console.WriteLine("jsonl=" + jsonlPath);
        Console.WriteLine("methods=" + methodsPath);
        Console.WriteLine("text_calls=" + textCallsPath);
        foreach (string message in skipped)
        {
            Console.Error.WriteLine("skipped " + message);
        }
        return entries.Count == 0 ? 1 : 0;
    }

    private static void ScanAssembly(
        string path,
        string assemblyName,
        IAssemblyResolver resolver,
        IDictionary<string, Entry> entries,
        ICollection<MethodEntry> methods,
        IDictionary<string, TextCallEntry> textCalls)
    {
        using (ModuleDefinition module = ModuleDefinition.ReadModule(
            path,
            new ReaderParameters
            {
                AssemblyResolver = resolver,
                InMemory = true,
                ReadingMode = ReadingMode.Immediate,
            }))
        {
            foreach (TypeDefinition type in AllTypes(module.Types))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (Instruction instruction in method.Body.Instructions)
                    {
                        MethodReference called = instruction.Operand as MethodReference;
                        if (called == null || !IsTextApi(called.DeclaringType.FullName))
                        {
                            continue;
                        }
                        string signature = called.FullName;
                        TextCallEntry callEntry;
                        if (!textCalls.TryGetValue(signature, out callEntry))
                        {
                            callEntry = new TextCallEntry(signature);
                            textCalls.Add(signature, callEntry);
                        }
                        callEntry.Occurrences++;
                        callEntry.Contexts.Add(assemblyName + ":" + type.FullName + "::" + method.Name);
                    }

                    List<LiteralEntry> literals = new List<LiteralEntry>();
                    for (int instructionIndex = 0; instructionIndex < method.Body.Instructions.Count; instructionIndex++)
                    {
                        Instruction instruction = method.Body.Instructions[instructionIndex];
                        if (instruction.OpCode.Code != Code.Ldstr)
                        {
                            continue;
                        }
                        string value = instruction.Operand as string ?? String.Empty;
                        if (!String.IsNullOrEmpty(value))
                        {
                            literals.Add(new LiteralEntry(
                                instruction.Offset,
                                value,
                                IsUsedInComposition(method.Body.Instructions, instructionIndex)));
                        }
                    }
                    if (literals.Any(literal => Cyrillic.IsMatch(literal.Value)))
                    {
                        methods.Add(new MethodEntry(assemblyName, type.FullName, method.FullName, literals));
                    }

                    foreach (LiteralEntry literal in literals)
                    {
                        string source = literal.Value;
                        if (String.IsNullOrEmpty(source) || !Cyrillic.IsMatch(source))
                        {
                            continue;
                        }

                        Entry entry;
                        if (!entries.TryGetValue(source, out entry))
                        {
                            entry = new Entry(source);
                            entries.Add(source, entry);
                        }
                        entry.Occurrences++;
                        if (literal.UsedInComposition)
                        {
                            entry.CompositionOccurrences++;
                        }
                        entry.Assemblies.Add(assemblyName);
                        entry.Contexts.Add(type.FullName + "::" + method.Name);
                    }
                }
            }
        }
    }

    private static void AddSearchDirectory(DefaultAssemblyResolver resolver, string path)
    {
        if (!String.IsNullOrEmpty(path) && Directory.Exists(path))
        {
            resolver.AddSearchDirectory(path);
        }
    }

    private static bool IsUsedInComposition(
        Mono.Collections.Generic.Collection<Instruction> instructions,
        int sourceIndex)
    {
        int end = Math.Min(instructions.Count, sourceIndex + 20);
        for (int index = sourceIndex + 1; index < end; index++)
        {
            MethodReference called = instructions[index].Operand as MethodReference;
            if (called == null)
            {
                continue;
            }

            string declaringType = called.DeclaringType.FullName;
            if (declaringType == "System.String"
                && (called.Name == "Concat" || called.Name == "Format" || called.Name == "Join"))
            {
                return true;
            }
            if (declaringType == "System.Text.StringBuilder"
                && (called.Name == "Append" || called.Name == "AppendFormat"))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsTextApi(string declaringType)
    {
        return declaringType == "UnityEngine.TextMesh"
            || declaringType == "UnityEngine.UI.Text"
            || declaringType == "UnityEngine.GUI"
            || declaringType == "UnityEngine.GUILayout"
            || declaringType == "UnityEngine.GUIContent"
            || declaringType.StartsWith("TMPro.", StringComparison.Ordinal);
    }

    private static void WriteTsv(string path, IEnumerable<Entry> entries)
    {
        using (StreamWriter writer = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            writer.NewLine = "\n";
            writer.WriteLine("id\tbase64_source\tlength\toccurrences\tcomposition_occurrences\tassemblies\tcontexts\tplaceholders\trich_text");
            foreach (Entry entry in entries.OrderBy(entry => StableId(entry.Source), StringComparer.Ordinal))
            {
                writer.WriteLine(String.Join("\t", new[]
                {
                    StableId(entry.Source),
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(entry.Source)),
                    entry.Source.Length.ToString(),
                    entry.Occurrences.ToString(),
                    entry.CompositionOccurrences.ToString(),
                    String.Join(";", entry.Assemblies.OrderBy(value => value, StringComparer.Ordinal)),
                    String.Join(";", entry.Contexts.OrderBy(value => value, StringComparer.Ordinal)),
                    String.Join(";", Placeholder.Matches(entry.Source).Cast<Match>().Select(match => match.Value).Distinct()),
                    RichText.IsMatch(entry.Source) ? "1" : "0",
                }));
            }
        }
    }

    private static void WriteJsonLines(string path, IEnumerable<Entry> entries)
    {
        using (StreamWriter writer = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            writer.NewLine = "\n";
            foreach (Entry entry in entries.OrderBy(entry => StableId(entry.Source), StringComparer.Ordinal))
            {
                writer.Write("{\"id\":\"");
                writer.Write(StableId(entry.Source));
                writer.Write("\",\"source\":\"");
                writer.Write(JsonEscape(entry.Source));
                writer.Write("\",\"occurrences\":");
                writer.Write(entry.Occurrences);
                writer.Write(",\"composition_occurrences\":");
                writer.Write(entry.CompositionOccurrences);
                writer.Write(",\"assemblies\":[");
                WriteJsonArray(writer, entry.Assemblies);
                writer.Write("],\"contexts\":[");
                WriteJsonArray(writer, entry.Contexts);
                writer.WriteLine("]}");
            }
        }
    }

    private static void WriteMethodJsonLines(string path, IEnumerable<MethodEntry> methods)
    {
        using (StreamWriter writer = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            writer.NewLine = "\n";
            foreach (MethodEntry method in methods
                .OrderBy(item => item.Assembly, StringComparer.Ordinal)
                .ThenBy(item => item.Type, StringComparer.Ordinal)
                .ThenBy(item => item.Method, StringComparer.Ordinal))
            {
                writer.Write("{\"assembly\":\"");
                writer.Write(JsonEscape(method.Assembly));
                writer.Write("\",\"type\":\"");
                writer.Write(JsonEscape(method.Type));
                writer.Write("\",\"method\":\"");
                writer.Write(JsonEscape(method.Method));
                writer.Write("\",\"literals\":[");
                bool first = true;
                foreach (LiteralEntry literal in method.Literals)
                {
                    if (!first)
                    {
                        writer.Write(',');
                    }
                    first = false;
                    writer.Write("{\"offset\":");
                    writer.Write(literal.Offset);
                    writer.Write(",\"value\":\"");
                    writer.Write(JsonEscape(literal.Value));
                    writer.Write("\",\"used_in_composition\":");
                    writer.Write(literal.UsedInComposition ? "true" : "false");
                    writer.Write("}");
                }
                writer.WriteLine("]}");
            }
        }
    }

    private static void WriteTextCalls(string path, IEnumerable<TextCallEntry> calls)
    {
        using (StreamWriter writer = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            writer.NewLine = "\n";
            writer.WriteLine("occurrences\tbase64_signature\tcontexts");
            foreach (TextCallEntry call in calls.OrderBy(item => item.Signature, StringComparer.Ordinal))
            {
                writer.WriteLine(String.Join("\t", new[]
                {
                    call.Occurrences.ToString(),
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(call.Signature)),
                    String.Join(";", call.Contexts.OrderBy(value => value, StringComparer.Ordinal)),
                }));
            }
        }
    }

    private static void WriteJsonArray(TextWriter writer, IEnumerable<string> values)
    {
        bool first = true;
        foreach (string value in values.OrderBy(item => item, StringComparer.Ordinal))
        {
            if (!first)
            {
                writer.Write(',');
            }
            first = false;
            writer.Write('"');
            writer.Write(JsonEscape(value));
            writer.Write('"');
        }
    }

    private static string StableId(string value)
    {
        using (SHA256 sha256 = SHA256.Create())
        {
            byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(value));
            return BitConverter.ToString(hash, 0, 12).Replace("-", String.Empty).ToLowerInvariant();
        }
    }

    private static string JsonEscape(string value)
    {
        StringBuilder result = new StringBuilder(value.Length + 16);
        foreach (char character in value)
        {
            switch (character)
            {
                case '\\': result.Append("\\\\"); break;
                case '"': result.Append("\\\""); break;
                case '\b': result.Append("\\b"); break;
                case '\f': result.Append("\\f"); break;
                case '\n': result.Append("\\n"); break;
                case '\r': result.Append("\\r"); break;
                case '\t': result.Append("\\t"); break;
                default:
                    if (character < 0x20)
                    {
                        result.Append("\\u");
                        result.Append(((int)character).ToString("x4"));
                    }
                    else
                    {
                        result.Append(character);
                    }
                    break;
            }
        }
        return result.ToString();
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
