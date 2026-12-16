using System.Reflection;
using System.Runtime.Loader;
using XmlNext.Text.Xml.Schema;
using XmlNext.Text.Xml.Serialization;
using System.Xml;
using System.Xml.Schema;

namespace XmlNext.Text.Xml.Tools.Cli;

/// <summary>
/// <c>dotnet xmlgen export</c>: the XML Schema of model types in a compiled assembly, from XmlNext.Text.Xml's contracts
/// (<see cref="XmlSchemaExporter"/>).
/// </summary>
internal static class SchemaExport
{
    /// <summary>
    /// Loads <paramref name="assemblyPath"/> (with its dependencies; XmlNext.Text.Xml is the tool's own) and writes the schemas
    /// of the types: those named, else every public type with an <c>[XmlRoot]</c>. Returns the files written.
    /// </summary>
    public static List<string> Run(string assemblyPath, IReadOnlyList<string> typeNames, string? contextName, string output)
    {
        string fullPath = Path.GetFullPath(assemblyPath);
        if (!File.Exists(fullPath))
        {
            throw new XmlCodeGenerationException($"The assembly '{assemblyPath}' does not exist.");
        }

        var context = new ModelLoadContext(fullPath);
        Assembly assembly = context.LoadFromAssemblyPath(fullPath);
        Type[] types = typeNames.Count > 0 ? typeNames.Select(n => FindType(assembly, n)).ToArray() : RootTypes(assembly);
        if (types.Length == 0)
        {
            throw new XmlCodeGenerationException($"'{Path.GetFileName(assemblyPath)}' has no public type with [XmlRoot]; name the types with --type.");
        }

        XmlSerializerOptions options = contextName is null ? new XmlSerializerOptions() : ContextOptions(FindType(assembly, contextName));
        XmlSchemaSet schemas;
        try
        {
            schemas = XmlSchemaExporter.GetXmlSchemas(options, types);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or XmlSchemaException)
        {
            throw new XmlCodeGenerationException($"The schema of the types could not be made: {ex.Message}", ex);
        }

        return Write(schemas, output);
    }

    private static Type FindType(Assembly assembly, string name) =>
        assembly.GetType(name)
        ?? assembly.GetExportedTypes().SingleOrDefault(t => t.Name == name || t.FullName == name)
        ?? throw new XmlCodeGenerationException($"The type '{name}' was not found in '{assembly.GetName().Name}' (give its full name).");

    /// <summary>The public types marked [XmlRoot] (XmlNext.Text.Xml's or System.Xml.Serialization's), in name order.</summary>
    private static Type[] RootTypes(Assembly assembly) =>
        assembly.GetExportedTypes()
            .Where(t => !t.IsGenericTypeDefinition && t.GetCustomAttributesData().Any(a => a.AttributeType.Name == "XmlRootAttribute" &&
                a.AttributeType.Namespace is "XmlNext.Text.Xml.Serialization" or "System.Xml.Serialization"))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

    /// <summary>The options of a source-generated context (its <c>Default</c> instance's).</summary>
    private static XmlSerializerOptions ContextOptions(Type contextType)
    {
        object? context = contextType.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) ?? Activator.CreateInstance(contextType);
        return context is XmlSerializerContext serializerContext
            ? serializerContext.Options
            : throw new XmlCodeGenerationException($"'{contextType}' is not an XmlSerializerContext.");
    }

    /// <summary>
    /// Writes the schemas of <paramref name="set"/> to <paramref name="output"/> (a directory: one file per namespace, named
    /// after it, or <paramref name="noNamespaceName"/> for the schema without one; or an .xsd file for a single schema), with
    /// schemaLocation on the imports between them. Returns the files written.
    /// </summary>
    internal static List<string> Write(XmlSchemaSet set, string output, string? noNamespaceName = null)
    {
        List<XmlSchema> schemas = set.Schemas().Cast<XmlSchema>().OrderBy(s => s.TargetNamespace ?? string.Empty, StringComparer.Ordinal).ToList();
        bool singleFile = output.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase);
        if (singleFile && schemas.Count > 1)
        {
            throw new XmlCodeGenerationException($"The schemas have {schemas.Count} namespaces, so they need one file each: give a directory as the output.");
        }

        string directory = singleFile ? Path.GetDirectoryName(Path.GetFullPath(output))! : Path.GetFullPath(output);
        Directory.CreateDirectory(directory);

        var fileNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XmlSchema schema in schemas)
        {
            string ns = schema.TargetNamespace ?? string.Empty;
            string name = singleFile ? Path.GetFileName(output) : ns.Length == 0 && noNamespaceName is not null ? noNamespaceName : FileName(ns);
            string unique = name;
            for (int i = 1; !taken.Add(unique); i++)
            {
                unique = Path.GetFileNameWithoutExtension(name) + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".xsd";
            }

            fileNames[ns] = unique;
        }

        var written = new List<string>();
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false) };
        foreach (XmlSchema schema in schemas)
        {
            foreach (XmlSchemaObject include in schema.Includes)
            {
                if (include is XmlSchemaImport import && fileNames.TryGetValue(import.Namespace ?? string.Empty, out string? location))
                {
                    import.SchemaLocation = location;
                }
            }

            string path = Path.Combine(directory, fileNames[schema.TargetNamespace ?? string.Empty]);
            using (XmlWriter writer = XmlWriter.Create(path, settings))
            {
                schema.Write(writer);
            }

            written.Add(path);
        }

        return written;
    }

    /// <summary>A file name for a namespace: its last meaningful part ("urn:contoso:orders" → orders.xsd), or schema.xsd.</summary>
    private static string FileName(string ns)
    {
        string[] parts = ns.Split(['/', ':', '#'], StringSplitOptions.RemoveEmptyEntries);
        string last = parts.LastOrDefault(p => p.Any(char.IsLetter)) ?? "schema";
        var builder = new StringBuilder();
        foreach (char c in last)
        {
            builder.Append(char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_');
        }

        string name = builder.ToString().Trim('.');
        return (name.Length == 0 || name.Contains("www.", StringComparison.OrdinalIgnoreCase) ? "schema" : name) + ".xsd";
    }

    /// <summary>Loads the model assembly and its dependencies; XmlNext.Text.Xml resolves to the tool's, so the contracts are the tool's.</summary>
    private sealed class ModelLoadContext(string path) : AssemblyLoadContext("xmlgen-export", isCollectible: false)
    {
        private readonly AssemblyDependencyResolver _resolver = new(path);

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == typeof(XmlSerializer).Assembly.GetName().Name)
            {
                return typeof(XmlSerializer).Assembly;
            }

            return _resolver.ResolveAssemblyToPath(name) is { } resolved ? LoadFromAssemblyPath(resolved) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) =>
            _resolver.ResolveUnmanagedDllToPath(unmanagedDllName) is { } resolved ? LoadUnmanagedDllFromPath(resolved) : IntPtr.Zero;
    }
}
