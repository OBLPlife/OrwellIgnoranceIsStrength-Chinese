using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Patcher
{
    private const string SourceHash = "E263CBDCC0F8EFD88A031643E2F3B1243DF19D0E74CECEFB00988101DFA07FEB";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private sealed record Row(int Token, int Offset, string En, string Zh);
    private sealed record Target(Row Row, MethodDefinition Method, Instruction Instruction);
    private sealed record Hook(MethodDefinition Method, MethodReference Helper);

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 3 && args[0] == "captions")
            {
                WriteCaptions(args[1], args[2]);
                return 0;
            }
            var dry = args.Length >= 1 && args[0] == "check";
            var patch = args.Length >= 1 && args[0] == "patch";
            if (!(dry && (args.Length == 3 || args.Length == 4) ||
                  patch && (args.Length == 4 || args.Length == 5)))
                throw new ArgumentException("check ORIGINAL.dll STRINGS.[json|tsv] [HELPER.dll]\npatch ORIGINAL.dll STRINGS.[json|tsv] OUTPUT.dll [HELPER.dll]\ncaptions CLIPS.json OUTPUT.tsv");
            var original = Path.GetFullPath(args[1]);
            if (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(original))) != SourceHash)
                throw new InvalidDataException("The input does not match the original Steam 17763934 Assembly-CSharp.dll.");
            using var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(original)!);
            var reader = new ReaderParameters { InMemory = true, AssemblyResolver = resolver };
            using var assembly = AssemblyDefinition.ReadAssembly(original, reader);
            var module = assembly.MainModule;
            var targets = new List<Target>();
            var locations = new HashSet<(int, int)>();
            foreach (var row in ReadRows(args[2]))
            {
                if (string.IsNullOrEmpty(row.En) || string.IsNullOrEmpty(row.Zh) || !locations.Add((row.Token, row.Offset)))
                    throw new InvalidDataException($"Empty text or duplicate at {row.Token}/{row.Offset}.");
                var method = module.LookupToken(row.Token) as MethodDefinition;
                var instruction = method?.Body?.Instructions.SingleOrDefault(i => i.Offset == row.Offset);
                if (method == null || instruction?.OpCode != OpCodes.Ldstr || (string)instruction.Operand != row.En)
                    throw new InvalidDataException($"ldstr mismatch at {row.Token}/{row.Offset}.");
                targets.Add(new Target(row, method, instruction));
            }
            if (targets.Count == 0) throw new InvalidDataException("Empty translation table.");
            foreach (var entry in targets) entry.Instruction.Operand = entry.Row.Zh;
            var helperName = args.Length == (dry ? 4 : 5) ? args[^1] : null;
            if (helperName != null) resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(helperName))!);
            using var runtime = helperName == null ? null : AssemblyDefinition.ReadAssembly(helperName, reader);
            var hooks = runtime == null ? new List<Hook>() : AddHooks(module, runtime);
            if (!dry)
            {
                var output = Path.GetFullPath(args[3]);
                if (new[] { original, Path.GetFullPath(args[2]), helperName == null ? "" : Path.GetFullPath(helperName) }
                    .Contains(output, StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException("Choose a new output path separate from the input files.");
                WriteAtomic(output, temporary =>
                {
                    assembly.Write(temporary);
                    using var written = AssemblyDefinition.ReadAssembly(temporary, reader);
                    foreach (var entry in targets)
                    {
                        var index = entry.Method.Body.Instructions.IndexOf(entry.Instruction);
                        // Cecil can reorder nested type definitions and assign them new MethodDef tokens.
                        var method = (MethodDefinition)written.MainModule.LookupToken(entry.Method.MetadataToken);
                        var value = method.Body.Instructions[index];
                        if (method.FullName != entry.Method.FullName || value.OpCode != OpCodes.Ldstr || (string)value.Operand != entry.Row.Zh)
                            throw new InvalidDataException($"Write-back mismatch at {entry.Row.Token}/{entry.Row.Offset}.");
                    }
                    foreach (var hook in hooks)
                    {
                        var method = (MethodDefinition)written.MainModule.LookupToken(hook.Method.MetadataToken);
                        if (method.Body.Instructions.Count(i => i.OpCode == OpCodes.Call &&
                            i.Operand is MethodReference m && m.FullName == hook.Helper.FullName &&
                            m.DeclaringType.Scope.Name == "OrwellZH.Runtime") != 1)
                            throw new InvalidDataException("Write-back hook mismatch in " + method.FullName);
                    }
                });
            }
            Console.WriteLine($"{(dry ? "Checked original" : "Wrote and verified")} | {targets.Count} ldstr | {hooks.Count} runtime hooks.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static IEnumerable<Row> ReadRows(string path)
    {
        if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var e in json.RootElement.EnumerateArray())
                yield return new Row(e.GetProperty("token").GetInt32(), e.GetProperty("offset").GetInt32(),
                    e.GetProperty("en").GetString()!, e.GetProperty("zh").GetString()!);
            yield break;
        }
        using var reader = new StreamReader(path, Encoding.UTF8, true);
        if (reader.ReadLine() != "token\toffset\ten\tzh")
            throw new InvalidDataException("Expected TSV header token, offset, en, zh.");
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var cells = line.Split('\t');
            if (cells.Length != 4) throw new InvalidDataException("Expected four TSV cells.");
            yield return new Row(int.Parse(cells[0], Invariant), int.Parse(cells[1], Invariant), Decode(cells[2]), Decode(cells[3]));
        }
    }

    private static string Decode(string cell)
    {
        var result = new StringBuilder();
        for (var i = 0; i < cell.Length; i++)
        {
            if (cell[i] != '\\') { result.Append(cell[i]); continue; }
            if (++i == cell.Length) throw new InvalidDataException("Truncated escape in TSV.");
            result.Append(cell[i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '\\' => '\\',
                _ => throw new InvalidDataException("Unknown escape in TSV.") });
        }
        return result.ToString();
    }

    private static MethodDefinition Method(ModuleDefinition assembly, string type, string name, params string[] args)
    {
        return assembly.GetType(type).Methods.Single(m => m.Name == name &&
            m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(args));
    }

    private static List<Hook> AddHooks(ModuleDefinition game, AssemblyDefinition helper)
    {
        if (helper.Name.Name != "OrwellZH.Runtime") throw new InvalidDataException("Wrong helper assembly.");
        var hooks = new List<Hook>();
        MethodReference Import(string type, string name, params string[] args) =>
            game.ImportReference(Method(helper.MainModule, "OrwellZH." + type, name, args));
        void Prepend(MethodDefinition method, MethodReference target, params Instruction[] instructions)
        {
            var il = method.Body.GetILProcessor();
            var original = method.Body.Instructions[0];
            foreach (var instruction in instructions) il.InsertBefore(original, instruction);
            hooks.Add(new Hook(method, target));
        }
        void Attach(string type, string receiver, string target)
        {
            var method = Method(game, type, receiver);
            var reference = Import(type == "TextDataChunk" ? "EvidenceLayout" : "CaptionPlayer", target, type);
            Prepend(method, reference, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, reference));
        }
        Attach("TextDataChunk", "Start", "Attach");
        Attach("IntroPlayer", "Awake", "AttachIntro");
        Attach("PodcastPlayButton", "StopSubtitles", "ReleasePodcast");
        Attach("PodcastPlayButton", "OnDestroy", "ReleasePodcast");

        var textChunk = game.GetType("TextDataChunk");
        var linkCache = textChunk.Fields.Single(f => f.Name == "_linkInfo");
        var refresh = Import("EvidenceLayout", "RefreshLink", "TextDataChunk", linkCache.FieldType.FullName + "&");
        Prepend(Method(game, "TextDataChunk", "SetTextColor", "System.String"), refresh,
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldflda, linkCache), Instruction.Create(OpCodes.Call, refresh));

        var hit = Method(game, "Orwell_TextUtilities", "FindIntersectingLink", "TMPro.TMP_Text", "UnityEngine.Vector3", "UnityEngine.Camera");
        var finder = Import("EvidenceLayout", "FindLink", "TMPro.TMP_Text", "UnityEngine.Vector3", "UnityEngine.Camera");
        hit.Body.Instructions.Clear();
        hit.Body.Variables.Clear();
        var processor = hit.Body.GetILProcessor();
        processor.Emit(OpCodes.Ldarg_0); processor.Emit(OpCodes.Ldarg_1); processor.Emit(OpCodes.Ldarg_2);
        processor.Emit(OpCodes.Call, finder); processor.Emit(OpCodes.Ret);
        hooks.Add(new Hook(hit, finder));

        var podcast = game.GetType("PodcastPlayButton");
        var start = Method(game, "PodcastPlayButton", "StartSubtitles");
        var sub = podcast.Fields.Single(f => f.Name == "_subtitles");
        var saved = podcast.Fields.Single(f => f.Name == "_originalSubtitlesText");
        var tryPodcast = Import("CaptionPlayer", "TryPodcast", "PodcastPlayButton", "PodcastSubtitles", "System.String&");
        var discard = Instruction.Create(OpCodes.Pop);
        Prepend(start, tryPodcast, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, sub), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldflda, saved),
            Instruction.Create(OpCodes.Call, tryPodcast), Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Brfalse, discard),
            Instruction.Create(OpCodes.Ret), discard);
        return hooks;
    }

    private static void WriteCaptions(string jsonPath, string output)
    {
        if (Path.GetFullPath(jsonPath).Equals(Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Caption input and output must be separate.");
        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        var clips = doc.RootElement.GetProperty("clips");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<string> { "clip\tstart\tend\tzh" };
        foreach (var clip in clips.EnumerateObject())
        {
            var previousEnd = 0d;
            if (string.IsNullOrWhiteSpace(clip.Name) || clip.Name.IndexOfAny(new[] { '\t', '\n', '\r' }) >= 0 ||
                !seen.Add(clip.Name) || clip.Value.GetArrayLength() == 0) throw new InvalidDataException("Invalid caption clip.");
            foreach (var cue in clip.Value.EnumerateArray())
            {
                var start = cue.GetProperty("start").GetDouble();
                var end = cue.GetProperty("end").GetDouble();
                var text = cue.GetProperty("text").GetString();
                if (!double.IsFinite(start) || !double.IsFinite(end) || start < previousEnd || end <= start ||
                    string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("Invalid caption range or text for " + clip.Name + " at " + start);
                var cell = text.Replace("\\", "\\\\").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\\n").Replace("\t", "\\t");
                rows.Add(string.Join('\t', clip.Name, start.ToString("R", Invariant), end.ToString("R", Invariant), cell));
                previousEnd = end;
            }
        }
        if (seen.Count == 0) throw new InvalidDataException("Empty caption library.");
        WriteAtomic(output, file => File.WriteAllLines(file, rows, new UTF8Encoding(false)));
        Console.WriteLine($"{seen.Count} clips; {rows.Count - 1} cues.");
    }

    private static void WriteAtomic(string output, Action<string> writeAndVerify)
    {
        var absolute = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        var temporary = absolute + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { writeAndVerify(temporary); File.Move(temporary, absolute, overwrite: true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
