using System.Xml;
using System.Xml.Schema;

namespace XmlNext.Text.Xml.Tools;

/// <summary>The result of <see cref="XmlCodeGenerator"/>: the C# code and the warnings.</summary>
public sealed class XmlCodeGenerationResult
{
    internal XmlCodeGenerationResult(string code, IReadOnlyList<string> warnings, IReadOnlyList<string> typeNames, IReadOnlyList<string> sources, bool usesSoap)
    {
        Code = code;
        Warnings = warnings;
        TypeNames = typeNames;
        Sources = sources;
        UsesSoap = usesSoap;
    }

    /// <summary>Gets the generated C# source (one file).</summary>
    public string Code { get; }

    /// <summary>Gets the parts of the schemas that were mapped approximately or not at all.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Gets the names of the generated types.</summary>
    public IReadOnlyList<string> TypeNames { get; }

    /// <summary>
    /// Gets the local files the code was generated from: the inputs and every schema and WSDL document they import or
    /// include (full paths, sorted). A build regenerates the code when one of them changes.
    /// </summary>
    public IReadOnlyList<string> Dependencies { get; internal init; } = [];

    internal IReadOnlyList<string> Sources { get; }

    internal bool UsesSoap { get; }

    /// <summary>The bindings of the WSDL port types, for the generated clients (by service contract <c>namespace|name</c>).</summary>
    internal IReadOnlyDictionary<string, ClientBinding> ClientBindings { get; init; } = new Dictionary<string, ClientBinding>();
}

/// <summary>An error in the input (a schema that does not load or compile).</summary>
public sealed class XmlCodeGenerationException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>Generates XmlNext.Text.Xml models (C#) from XML Schema and WSDL 1.1 files (service contracts use XmlNext.Text.Xml.Soap).</summary>
public static partial class XmlCodeGenerator
{
    /// <summary>Generates the types of the schemas and WSDL documents at <paramref name="paths"/> (files or URLs; imports and includes are followed).</summary>
    /// <exception cref="XmlCodeGenerationException">A schema does not load or compile.</exception>
    public static XmlCodeGenerationResult Generate(IEnumerable<string> paths, XmlCodeGeneratorOptions? options = null)
    {
        options ??= new XmlCodeGeneratorOptions();
        var warnings = new List<string>();
        var sources = new List<string>();
        var uris = new List<string>();
        XmlSchemaSet set = CreateSchemaSet(warnings);
        WsdlImporter? wsdl = null;
        foreach (string path in paths)
        {
            sources.Add(Path.GetFileName(path));
            string uri = ToUri(path);
            uris.Add(uri);
            try
            {
                if (WsdlImporter.IsWsdl(uri))
                {
                    (wsdl ??= new WsdlImporter(set, warnings)).Load(uri);
                }
                else
                {
                    set.Add(null, uri);
                }
            }
            catch (Exception ex) when (ex is XmlSchemaException or XmlException or IOException or UnauthorizedAccessException or System.Net.WebException or System.Net.Http.HttpRequestException)
            {
                throw new XmlCodeGenerationException($"{path}: {ex.Message}", ex);
            }
        }

        return Generate(set, options, sources, warnings, wsdl, uris);
    }

    /// <summary>Generates the types of a schema set (compiled here if needed).</summary>
    public static XmlCodeGenerationResult Generate(XmlSchemaSet schemas, XmlCodeGeneratorOptions? options = null) =>
        Generate(schemas, options ?? new XmlCodeGeneratorOptions(), ["schemas"], []);

    private static XmlCodeGenerationResult Generate(XmlSchemaSet set, XmlCodeGeneratorOptions options, List<string> sources, List<string> warnings, WsdlImporter? wsdl = null, List<string>? inputs = null)
    {
        if (options.Wcf && options.IntegerType == XmlIntegerMapping.BigInteger)
        {
            throw new XmlCodeGenerationException("The integer type BigInteger cannot be used with WCF compatibility (XmlSerializer does not support it): use long, decimal or string.");
        }

        try
        {
            if (!set.IsCompiled)
            {
                set.Compile();
            }
        }
        catch (XmlSchemaException ex)
        {
            throw new XmlCodeGenerationException(Describe(ex), ex);
        }

        if (options.DataContract && options.AdoptExistingCode)
        {
            throw new XmlCodeGenerationException("Data contracts cannot be generated while adopting xsd.exe or dotnet-svcutil code: leave out one of the two options.");
        }

        List<TypeModel> types;
        ReferencedTypes references = ReferencedTypes.Load(options.References, warnings);
        if (options.DataContract && references.Count > 0)
        {
            warnings.Add("Referenced assemblies are not used for data contract types (--data-contract): their types are generated.");
        }

        if (options.DataContract && DataContractImporter.TryImport(set, options, warnings) is { } contracts)
        {
            wsdl?.Import(contracts);
            types = contracts.Complete();
        }
        else
        {
            var importer = new XsdImporter(set, options, warnings, references);
            importer.ImportDeclarations();
            wsdl?.Import(importer);
            types = importer.Complete();
        }
        // Several C# namespaces (namespace mappings): every file imports them all.
        var mappedNamespaces = types.Where(t => !t.IsExternal && t.CSharpNamespace is not null).Select(t => t.CSharpNamespace!).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        bool defaultUsed = types.Any(t => !t.IsExternal && t.CSharpNamespace is null)
            || (options.GenerateContext && types.Any(t => !t.IsExternal && (t.IsRoot || t.IsInterface || !(t.IsEnum || t.IsAbstract || t.IsStatic))));
        options.ActiveNamespaces = mappedNamespaces.Count == 0 ? [] : defaultUsed ? [options.Namespace, .. mappedNamespaces] : mappedNamespaces;
        string code = CSharpEmitter.Emit(types, options, sources);
        IReadOnlyDictionary<string, ClientBinding> bindings = wsdl?.ClientBindings ?? new Dictionary<string, ClientBinding>();
        if ((options.GenerateClients || options.GenerateServiceBases) && wsdl is not null)
        {
            string clients = ClientEmitter.Emit([code], bindings, options, warnings);
            code = options.ActiveNamespaces.Count > 0 ? ClientEmitter.Insert(code, clients) : code + clients; // into the contracts' block namespace
        }

        return new XmlCodeGenerationResult(code, warnings, types.Select(t => t.Name).ToList(), sources, types.Any(t => t.UsesSoap))
        {
            Dependencies = CollectDependencies(set, (inputs ?? new List<string>()).Concat(wsdl?.LoadedDocuments ?? Enumerable.Empty<string>())),
            ClientBindings = bindings,
        };
    }

    /// <summary>The local files of the schema set (with their includes and imports, recursively) and of <paramref name="documents"/>.</summary>
    internal static List<string> CollectDependencies(XmlSchemaSet set, IEnumerable<string> documents)
    {
        var files = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddFile(string? uri)
        {
            if (uri is not null && Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) && parsed.IsFile)
            {
                files.Add(Path.GetFullPath(parsed.LocalPath));
            }
        }

        var seen = new HashSet<XmlSchema>();
        void Visit(XmlSchema schema)
        {
            if (!seen.Add(schema))
            {
                return;
            }

            AddFile(schema.SourceUri);
            foreach (XmlSchemaObject external in schema.Includes)
            {
                if (external is XmlSchemaExternal { Schema: { } referenced })
                {
                    Visit(referenced);
                }
            }
        }

        foreach (XmlSchema schema in set.Schemas())
        {
            Visit(schema);
        }

        foreach (string document in documents)
        {
            AddFile(document);
        }

        return [.. files];
    }

    internal static XmlSchemaSet CreateSchemaSet(List<string> warnings)
    {
        var set = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        set.ValidationEventHandler += (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error)
            {
                throw new XmlCodeGenerationException(Describe(e.Exception), e.Exception);
            }

            warnings.Add(Describe(e.Exception));
        };
        return set;
    }

    internal static string ToUri(string path) =>
        Uri.TryCreate(path, UriKind.Absolute, out Uri? uri) && !uri.IsFile ? path : Path.GetFullPath(path);

    private static string Describe(XmlSchemaException ex)
    {
        string file = string.IsNullOrEmpty(ex.SourceUri) ? string.Empty : Path.GetFileName(ex.SourceUri);
        return file.Length > 0 ? $"{file}({ex.LineNumber},{ex.LinePosition}): {ex.Message}" : ex.Message;
    }
}
