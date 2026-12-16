using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace XmlNext.Text.Xml.Tools;

/// <summary>How the generated types are laid out in files.</summary>
public enum XmlCodeLayout
{
    /// <summary>All types in one file.</summary>
    SingleFile,

    /// <summary>One file per type (<c>Name.cs</c>) in a directory.</summary>
    FilePerType,
}

/// <summary>A file written (or to write) by <see cref="XmlCodeGenerator.GenerateFiles(IEnumerable{string}, string, XmlCodeLayout, XmlCodeGeneratorOptions?, bool)"/>.</summary>
public sealed class XmlGeneratedFile
{
    internal XmlGeneratedFile(string path, string content, bool isNew)
    {
        Path = path;
        Content = content;
        IsNew = isNew;
    }

    /// <summary>Gets the full path of the file.</summary>
    public string Path { get; }

    /// <summary>Gets the text of the file.</summary>
    public string Content { get; }

    /// <summary>Gets a value indicating whether the file did not exist.</summary>
    public bool IsNew { get; }
}

/// <summary>The result of <see cref="XmlCodeGenerator.GenerateFiles(IEnumerable{string}, string, XmlCodeLayout, XmlCodeGeneratorOptions?, bool)"/>: the files that are new or changed, and what changed.</summary>
public sealed class XmlCodeUpdateResult
{
    internal XmlCodeUpdateResult(IReadOnlyList<XmlGeneratedFile> files, IReadOnlyList<string> removedFiles, IReadOnlyList<string> changes, IReadOnlyList<string> warnings, IReadOnlyList<string> typeNames, bool updated)
    {
        Files = files;
        RemovedFiles = removedFiles;
        Changes = changes;
        Warnings = warnings;
        TypeNames = typeNames;
        Updated = updated;
    }

    /// <summary>Gets the files that are new or whose text changed (the code and the state file); unchanged files are not listed.</summary>
    public IReadOnlyList<XmlGeneratedFile> Files { get; }

    /// <summary>Gets the generated files that a regeneration from scratch (overwrite) no longer has.</summary>
    public IReadOnlyList<string> RemovedFiles { get; }

    /// <summary>Gets what an update did (added, updated and obsoleted types and members); empty for new code.</summary>
    public IReadOnlyList<string> Changes { get; }

    /// <summary>Gets the warnings of the generation and of the update.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Gets the names of the generated types (as the schema names them).</summary>
    public IReadOnlyList<string> TypeNames { get; }

    /// <summary>Gets a value indicating whether existing code was updated (rather than written from scratch).</summary>
    public bool Updated { get; }

    /// <summary>Gets the local files the code was generated from (see <see cref="XmlCodeGenerationResult.Dependencies"/>).</summary>
    public IReadOnlyList<string> Dependencies { get; internal init; } = [];

    /// <summary>Writes the files (UTF-8 without BOM, creating directories) and deletes <see cref="RemovedFiles"/>.</summary>
    public void Write()
    {
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        foreach (XmlGeneratedFile file in Files)
        {
            string? directory = System.IO.Path.GetDirectoryName(file.Path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(file.Path, file.Content, encoding);
        }

        foreach (string file in RemovedFiles)
        {
            File.Delete(file);
        }
    }
}

public static partial class XmlCodeGenerator
{
    /// <summary>The file next to a single output file that records what was generated (used by the next update).</summary>
    public static string StateFileFor(string output, XmlCodeLayout layout) => layout == XmlCodeLayout.SingleFile
        ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)) ?? ".", Path.GetFileNameWithoutExtension(output) + ".xmlgen.state.json")
        : Path.Combine(Path.GetFullPath(output), "xmlgen.state.json");

    /// <summary>
    /// Generates the models a settings file describes (see <see cref="GenerateFiles(IEnumerable{string}, string, XmlCodeLayout, XmlCodeGeneratorOptions?, bool)"/>).
    /// The settings are applied to <paramref name="options"/> (or new default options).
    /// </summary>
    /// <exception cref="XmlCodeGenerationException">An input does not exist, a setting is invalid, or a schema does not load or compile.</exception>
    public static XmlCodeUpdateResult GenerateFiles(XmlCodeGenerationSettings settings, bool overwrite = false, XmlCodeGeneratorOptions? options = null)
    {
        XmlCodeGeneratorOptions resolved;
        string output;
        XmlCodeLayout layout;
        try
        {
            resolved = settings.ToOptions(options ?? new XmlCodeGeneratorOptions());
            output = settings.ResolveOutput();
            layout = settings.ResolveLayout();
        }
        catch (ArgumentException ex)
        {
            throw new XmlCodeGenerationException(ex.Message, ex);
        }

        return GenerateFiles(settings.ResolveInputs(), output, layout, resolved, overwrite);
    }

    /// <summary>
    /// Generates the models of the schemas at <paramref name="paths"/> into <paramref name="output"/> (a file, or a
    /// directory for <see cref="XmlCodeLayout.FilePerType"/>). When code generated before is there, it is updated in place
    /// (unless <paramref name="overwrite"/>): types and members are added, updated or marked <c>[Obsolete]</c>, and changes
    /// made to the code (renames, added members and attributes, changed .NET types, comments, order) are kept.
    /// Nothing is written: call <see cref="XmlCodeUpdateResult.Write"/>.
    /// </summary>
    /// <exception cref="XmlCodeGenerationException">A schema does not load or compile.</exception>
    public static XmlCodeUpdateResult GenerateFiles(IEnumerable<string> paths, string output, XmlCodeLayout layout, XmlCodeGeneratorOptions? options = null, bool overwrite = false)
    {
        options ??= new XmlCodeGeneratorOptions();
        if (options.AdoptExistingCode)
        {
            if (overwrite)
            {
                throw new XmlCodeGenerationException("Adopting existing code updates it in place; it cannot be combined with overwriting it.");
            }

            options.Wcf = true; // the adopted models stay what XmlSerializer and WCF use
        }

        // The clients and service bases are written from the final code below (AddClients), not with the models.
        bool clients = options.GenerateClients;
        bool serviceBases = options.GenerateServiceBases;
        options.GenerateClients = false;
        options.GenerateServiceBases = false;
        XmlCodeGenerationResult generated;
        try
        {
            generated = Generate(paths, options);
        }
        finally
        {
            options.GenerateClients = clients;
            options.GenerateServiceBases = serviceBases;
        }

        var warnings = new List<string>(generated.Warnings);
        var changes = new List<string>();
        string statePath = StateFileFor(output, layout);
        string directory = layout == XmlCodeLayout.SingleFile ? Path.GetDirectoryName(Path.GetFullPath(output)) ?? "." : Path.GetFullPath(output);
        string? singleFile = layout == XmlCodeLayout.SingleFile ? Path.GetFullPath(output) : null;

        // The code there: the output file, or the .cs files of the directory (not its subdirectories).
        var existing = new Dictionary<string, string>(StringComparer.Ordinal);
        if (singleFile is not null)
        {
            if (File.Exists(singleFile))
            {
                existing[singleFile] = File.ReadAllText(singleFile);
            }
        }
        else if (Directory.Exists(directory))
        {
            foreach (string file in Directory.GetFiles(directory, "*.cs").OrderBy(f => f, StringComparer.Ordinal))
            {
                existing[file] = File.ReadAllText(file);
            }
        }

        // Adoption: the data types of xsd.exe and dotnet-svcutil become dotnet-xmlgen's (normalized), then are updated.
        var original = new Dictionary<string, string>(existing, StringComparer.Ordinal);
        int adopted = 0;
        if (options.AdoptExistingCode)
        {
            foreach (string path in existing.Keys.ToList())
            {
                (string text, List<string> types) = ModelAdopter.Adopt(existing[path], options.ToolVersion);
                existing[path] = text;
                adopted += types.Count;
            }

            if (adopted == 0)
            {
                warnings.Add("Nothing to adopt: no data types of xsd.exe or dotnet-svcutil ([GeneratedCode] of another tool, with [XmlType] or [XmlRoot], or enums) in the output.");
            }
            else
            {
                changes.Add($"Adopted {adopted} type{(adopted == 1 ? string.Empty : "s")} of xsd.exe or dotnet-svcutil code (now updated by dotnet-xmlgen).");
            }
        }

        var generatedFiles = existing.Where(e => IsGeneratedFile(e.Value)).Select(e => e.Key).ToList();

        // Clients are regenerated from the final code (ClientEmitter), never merged: they are taken out of the code here.
        string modelCode = ClientEmitter.Strip(generated.Code);
        foreach (string path in generatedFiles)
        {
            string stripped = ClientEmitter.Strip(existing[path]);
            if (ReferenceEquals(stripped, existing[path]))
            {
                continue;
            }

            if (ModelMerger.TopLevelTypes(CSharpSyntaxTree.ParseText(stripped).GetCompilationUnitRoot()).Any())
            {
                existing[path] = stripped;
            }
            else
            {
                existing.Remove(path); // a client's own file (one file per type): written again below, or removed
            }
        }

        bool update = !overwrite && existing.Keys.Any(generatedFiles.Contains);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var removed = new List<string>();
        ModelState state;
        if (update)
        {
            string? previousState = File.Exists(statePath) ? File.ReadAllText(statePath) : null;
            ModelState? previous = previousState is null ? null : ModelState.Deserialize(previousState);
            if (previous is null && adopted == 0)
            {
                warnings.Add($"No record of the last generation ({Path.GetFileName(statePath)}): .NET types that differ from the schema's are kept as they are in the code.");
            }

            var merger = new ModelMerger(options, generated.Sources, generated.UsesSoap, previous, changes, warnings, adopting: adopted > 0);
            (Dictionary<string, string> merged, state) = merger.Merge(modelCode, existing, singleFile, directory);
            foreach ((string path, string text) in merged)
            {
                files[path] = text;
            }

            foreach ((string path, string text) in existing)
            {
                if (!files.ContainsKey(path) && original.TryGetValue(path, out string? before) && before != text)
                {
                    files[path] = text; // normalized by the adoption, not changed by the update
                }
            }

            if (merger.KeptCodeTypes > 0)
            {
                changes.Add($"Kept the code's .NET type of {merger.KeptCodeTypes} member{(merger.KeptCodeTypes == 1 ? string.Empty : "s")} that differ from the schema's (such as arrays); later updates keep them too.");
            }
        }
        else if (singleFile is not null)
        {
            files[singleFile] = modelCode;
            state = ModelMerger.CaptureState(modelCode);
        }
        else
        {
            // One file per type; a file of that name that the generator did not write is left alone.
            CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(modelCode).GetCompilationUnitRoot();
            foreach (BaseTypeDeclarationSyntax type in ModelMerger.TopLevelTypes(root))
            {
                string file = Path.Combine(directory, type.Identifier.Text + ".cs");
                if (existing.TryGetValue(file, out string? text) && !IsGeneratedFile(text))
                {
                    file = Path.Combine(directory, type.Identifier.Text + ".xmlgen.cs");
                }

                files[file] = ModelMerger.TypeFile(options, generated.Sources, generated.UsesSoap, type);
            }

            state = ModelMerger.CaptureState(modelCode);
        }

        AddClients(generated, options, sources: generated.Sources, singleFile, directory, existing, files, warnings);
        if (singleFile is null)
        {
            removed.AddRange(generatedFiles.Where(f => !files.ContainsKey(f) && (overwrite || !existing.ContainsKey(f))));
        }

        files[statePath] = state.Serialize();
        var result = new List<XmlGeneratedFile>();
        foreach ((string path, string text) in files)
        {
            string? before = original.TryGetValue(path, out string? known) ? known : File.Exists(path) ? File.ReadAllText(path) : null;
            if (before != text)
            {
                result.Add(new XmlGeneratedFile(path, text, before is null));
            }
        }

        if (update && changes.Count == 0 && result.Any(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            changes.Add("Regenerated the client classes from the service contracts.");
        }

        return new XmlCodeUpdateResult(result, removed, changes, warnings, generated.TypeNames, update) { Dependencies = generated.Dependencies };
    }

    /// <summary>
    /// Writes the client classes of the final code's service contracts (<see cref="XmlCodeGeneratorOptions.GenerateClients"/>):
    /// at the end of the single file, or each in its own file.
    /// </summary>
    private static void AddClients(XmlCodeGenerationResult generated, XmlCodeGeneratorOptions options, IReadOnlyList<string> sources, string? singleFile,
        string directory, Dictionary<string, string> existing, Dictionary<string, string> files, List<string> warnings)
    {
        // The final code: what is written, over what stays as it is.
        var final = new Dictionary<string, string>(existing, StringComparer.Ordinal);
        foreach ((string path, string text) in files)
        {
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                final[path] = text;
            }
        }

        if (!options.GenerateClients && !options.GenerateServiceBases)
        {
            if (singleFile is not null && final.TryGetValue(singleFile, out string? models))
            {
                files[singleFile] = models; // without the clients it had
            }

            return;
        }

        var clientWarnings = new List<string>();
        if (singleFile is not null)
        {
            if (!final.TryGetValue(singleFile, out string? text))
            {
                return;
            }

            // A file without "#nullable enable" (adopted code) gets clients without annotations, in the namespace of the
            // contracts when it is a block namespace.
            string clients = ClientEmitter.Emit([text], generated.ClientBindings, options, clientWarnings, nullable: text.Contains("#nullable enable", StringComparison.Ordinal));
            warnings.AddRange(clientWarnings.Where(w => !warnings.Contains(w)));
            string eol = ClientEmitter.EndOfLine(text);
            files[singleFile] = ClientEmitter.Insert(text, eol == "\n" ? clients : clients.Replace("\n", eol));
            return;
        }

        string all = ClientEmitter.Emit(final.Values.Where(IsGeneratedFile), generated.ClientBindings, options, clientWarnings);
        warnings.AddRange(clientWarnings.Where(w => !warnings.Contains(w)));
        if (all.Length == 0)
        {
            return;
        }

        string directoryEol = final.Values.Select(ClientEmitter.EndOfLine).FirstOrDefault() ?? "\n";
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(all).GetCompilationUnitRoot();
        foreach (BaseTypeDeclarationSyntax client in ModelMerger.TopLevelTypes(root))
        {
            // Its own file, unless that file holds other code (a hand-written file, or the user's partial declaration
            // in the client's former file), which stays.
            string file = Path.Combine(directory, client.Identifier.Text + ".cs");
            if (final.ContainsKey(file) || (File.Exists(file) && !files.ContainsKey(file) && !IsGeneratedFile(File.ReadAllText(file))))
            {
                file = Path.Combine(directory, client.Identifier.Text + ".xmlgen.cs");
            }

            string text = ModelMerger.TypeFile(options, sources, soap: true, client);
            files[file] = directoryEol == "\n" ? text : text.Replace("\n", directoryEol);
        }
    }

    /// <summary>Whether a file holds types dotnet-xmlgen generated.</summary>
    private static bool IsGeneratedFile(string text) => text.Contains("GeneratedCode(\"dotnet-xmlgen\"", StringComparison.Ordinal);
}
