using System.Collections;
using System.Reflection;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.SourceGeneration;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>Generates code from schemas, compiles it with Roslyn, and round-trips documents through it.</summary>
internal sealed class GeneratedCode
{
    private static int s_counter;

    private GeneratedCode(string directory, string[] schemaPaths, XmlCodeGenerationResult result, Assembly assembly)
    {
        Directory = directory;
        SchemaPaths = schemaPaths;
        Result = result;
        Assembly = assembly;
    }

    public string Directory { get; }

    public string[] SchemaPaths { get; }

    public XmlCodeGenerationResult Result { get; }

    public string Code => Result.Code;

    public Assembly Assembly { get; }

    /// <summary>
    /// Writes the schemas to a new directory, generates the code from the first ones (the others are imported), and
    /// compiles it; with <paramref name="sourceGenerator"/>, the XmlNext.Text.Xml source generator runs on it too.
    /// </summary>
    public static GeneratedCode From(XmlCodeGeneratorOptions? options, bool sourceGenerator, params (string Name, string Content, bool Input)[] schemas)
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        var inputs = new List<string>();
        foreach ((string name, string content, bool input) in schemas)
        {
            string path = Path.Combine(directory, name);
            File.WriteAllText(path, content);
            if (input)
            {
                inputs.Add(path);
            }
        }

        options ??= new XmlCodeGeneratorOptions { Namespace = "Generated.Test" + Interlocked.Increment(ref s_counter) };
        if (!sourceGenerator)
        {
            options.GenerateContext = false;
        }

        XmlCodeGenerationResult result = XmlCodeGenerator.Generate(inputs, options);
        Assembly assembly = Compile(result.Code, sourceGenerator);
        return new GeneratedCode(directory, inputs.ToArray(), result, assembly);
    }

    /// <summary>Compiles code files (models written by <see cref="XmlCodeGenerator.GenerateFiles"/>, possibly edited) for round trips.</summary>
    public static GeneratedCode FromFiles(string[] schemaPaths, IEnumerable<string> codeFiles, bool sourceGenerator = false)
    {
        var sources = codeFiles.OrderBy(f => f, StringComparer.Ordinal).Select(f => (Path: f, Code: File.ReadAllText(f))).ToList();
        Assembly assembly = Compile(sources, sourceGenerator);
        string all = string.Join("\n", sources.Select(s => $"// ---- {Path.GetFileName(s.Path)}\n{s.Code}"));
        return new GeneratedCode(Path.GetDirectoryName(schemaPaths[0])!, schemaPaths, new XmlCodeGenerationResult(all, [], [], [], false), assembly);
    }

    public static GeneratedCode From(string schema, bool sourceGenerator = false) =>
        From(null, sourceGenerator, ("schema.xsd", schema, true));

    public Type TypeNamed(string name) =>
        Assembly.GetTypes().SingleOrDefault(t => t.Name == name) ?? throw new AssertFailedException($"No generated type '{name}'. Types: {string.Join(", ", Assembly.GetTypes().Select(t => t.Name))}\n{Numbered(Code)}");

    /// <summary>Reads <paramref name="xml"/> as <paramref name="typeName"/>, writes it back, and checks that the result is the same document and valid against the schemas.</summary>
    public object RoundTrip(string typeName, string xml, XmlSerializerOptions? options = null)
    {
        Type type = TypeNamed(typeName);
        object value = XmlSerializer.Deserialize(xml, type, options) ?? throw new AssertFailedException("Deserialized null.");
        string written = XmlSerializer.Serialize(value, type, options);
        AssertEquivalent(xml, written);
        Validate(written);

        // XSD → code → XSD: the schema exported from the generated types accepts the document and what was written.
        XmlSchemaSet exported = XmlNext.Text.Xml.Schema.XmlSchemaExporter.GetXmlSchemas(options ?? new XmlSerializerOptions(), type);
        ValidateWith(exported, xml, "the document, against the exported schema");
        ValidateWith(exported, written, "the written XML, against the exported schema");
        return value;
    }

    /// <summary>Validates <paramref name="xml"/> against a compiled schema set; the failure shows the schemas.</summary>
    public static void ValidateWith(XmlSchemaSet schemas, string xml, string what)
    {
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = schemas };
        var errors = new List<string>();
        settings.ValidationEventHandler += (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error)
            {
                errors.Add($"{e.Message} ({e.Exception?.LineNumber},{e.Exception?.LinePosition})");
            }
        };

        using (var reader = XmlReader.Create(new StringReader(xml), settings))
        {
            while (reader.Read())
            {
            }
        }

        if (errors.Count > 0)
        {
            Assert.Fail($"{what}: not valid:\n{string.Join("\n", errors)}\n{xml}\n{SchemaText(schemas)}");
        }
    }

    /// <summary>The schemas of a set as text (for failure messages).</summary>
    public static string SchemaText(XmlSchemaSet schemas)
    {
        var builder = new StringBuilder();
        foreach (XmlSchema schema in schemas.Schemas())
        {
            var writer = new StringWriter();
            schema.Write(writer);
            builder.AppendLine(writer.ToString());
        }

        return builder.ToString();
    }

    /// <summary>Validates <paramref name="xml"/> against the schemas (System.Xml's validating reader).</summary>
    public void Validate(string xml)
    {
        // The schemas' imports are resolved from their files (the reader settings' own set has no resolver).
        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        foreach (string path in SchemaPaths)
        {
            schemas.Add(null, path);
        }

        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = schemas };
        var errors = new List<string>();
        settings.ValidationEventHandler += (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error) // warnings: content that lax wildcards do not check
            {
                errors.Add($"{e.Message} ({e.Exception?.LineNumber},{e.Exception?.LinePosition})");
            }
        };
        using (var reader = XmlReader.Create(new StringReader(xml), settings))
        {
            while (reader.Read())
            {
            }
        }

        if (errors.Count > 0)
        {
            Assert.Fail($"The written XML is not valid against the schema:\n{string.Join("\n", errors)}\n{xml}");
        }
    }

    public static object? Get(object value, string property) =>
        value.GetType().GetProperty(property)?.GetValue(value) ?? (value.GetType().GetProperty(property) is null
            ? throw new AssertFailedException($"No property '{property}' on '{value.GetType().Name}'.")
            : null);

    public static int Count(object value, string property) => ((ICollection)Get(value, property)!).Count;

    public static void Set(object target, string property, object? value) =>
        (target.GetType().GetProperty(property) ?? throw new AssertFailedException($"No property '{property}' on '{target.GetType().Name}'.")).SetValue(target, value);

    public object Create(string typeName) => Activator.CreateInstance(TypeNamed(typeName))!;

    // ------------------------------------------------------------------ compilation

    public static Assembly Compile(string code, bool sourceGenerator) => Compile([("Generated.cs", code)], sourceGenerator);

    public static Assembly Compile(IReadOnlyList<(string Path, string Code)> files, bool sourceGenerator) => Compile(files, sourceGenerator, []);

    /// <summary>Compiles C# to a library file (an assembly for <see cref="XmlCodeGeneratorOptions.References"/>).</summary>
    public static void EmitLibrary(string path, string code)
    {
        Compilation compilation = CSharpCompilation.Create(
            Path.GetFileNameWithoutExtension(path),
            [CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Preview))],
            References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using FileStream stream = File.Create(path);
        var emit = compilation.Emit(stream);
        if (!emit.Success)
        {
            Assert.Fail($"The library does not compile:\n{string.Join("\n", emit.Diagnostics)}");
        }
    }

    /// <summary>Compiles, also referencing <paramref name="extraReferences"/> (assembly files); the result is not loaded when there are some.</summary>
    public static Assembly Compile(IReadOnlyList<(string Path, string Code)> files, bool sourceGenerator, IReadOnlyList<string> extraReferences)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
        SyntaxTree[] trees = files.Select(f => CSharpSyntaxTree.ParseText(f.Code, parseOptions, path: f.Path)).ToArray();
        string code = string.Join("\n", files.Select(f => files.Count == 1 ? f.Code : $"// ---- {Path.GetFileName(f.Path)}\n{f.Code}"));
        string name = "Generated" + Interlocked.Increment(ref s_counter);
        Compilation compilation = CSharpCompilation.Create(
            name,
            trees,
            [.. References(), .. extraReferences.Select(p => MetadataReference.CreateFromFile(p))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        if (sourceGenerator)
        {
            GeneratorDriver driver = CSharpGeneratorDriver.Create([new XmlSourceGenerator().AsSourceGenerator()], parseOptions: parseOptions);
            driver.RunGeneratorsAndUpdateCompilation(compilation, out compilation, out var generatorDiagnostics);
            var generatorProblems = generatorDiagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();
            if (generatorProblems.Count > 0)
            {
                Assert.Fail($"The source generator reported:\n{string.Join("\n", generatorProblems)}\n{Numbered(code)}");
            }
        }

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        var problems = emit.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();
        if (problems.Count > 0)
        {
            Assert.Fail($"The generated code does not compile cleanly:\n{string.Join("\n", problems)}\n{Numbered(code)}");
        }

        return extraReferences.Count > 0 ? typeof(GeneratedCode).Assembly : Assembly.Load(stream.ToArray());
    }

    /// <summary>The diagnostics the XmlNext.Text.Xml source generator reports for <paramref name="code"/>.</summary>
    public static IReadOnlyList<Diagnostic> GeneratorDiagnostics(string code)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
        Compilation compilation = CSharpCompilation.Create(
            "Diagnostics" + Interlocked.Increment(ref s_counter),
            [CSharpSyntaxTree.ParseText(code, parseOptions, path: "Code.cs")],
            References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new XmlSourceGenerator().AsSourceGenerator()], parseOptions: parseOptions);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);
        return diagnostics;
    }

    private static List<MetadataReference> References()
    {
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        foreach (string path in trusted.Split(Path.PathSeparator))
        {
            if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                paths.TryAdd(Path.GetFileName(path), path);
            }
        }

        paths[Path.GetFileName(typeof(XmlSerializer).Assembly.Location)] = typeof(XmlSerializer).Assembly.Location;
        string soap = typeof(XmlNext.Text.Xml.Soap.SoapServiceContract).Assembly.Location;
        paths[Path.GetFileName(soap)] = soap;
        foreach (Type type in new[] { typeof(XmlNext.Text.Xml.Soap.Http.SoapClient), typeof(System.Net.Http.Xml.XmlContent), typeof(Microsoft.AspNetCore.Builder.SoapEndpointRouteBuilderExtensions) })
        {
            paths[Path.GetFileName(type.Assembly.Location)] = type.Assembly.Location; // generated clients
        }

        // WCF (--wcf): the System.ServiceModel assemblies next to the tests.
        foreach (string path in System.IO.Directory.GetFiles(AppContext.BaseDirectory, "*ServiceModel*.dll"))
        {
            paths[Path.GetFileName(path)] = path;
        }
        return paths.Values.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();
    }

    public static string Numbered(string code) =>
        string.Join("\n", code.Split('\n').Select((line, i) => $"{i + 1,4}: {line}"));

    // ------------------------------------------------------------------ comparison

    /// <summary>
    /// Compares two documents as XML: element and attribute names by namespace, attributes in any order, prefixes and
    /// namespace declarations ignored, xsi:type values compared as qualified names, whitespace-only text ignored.
    /// </summary>
    public static void AssertEquivalent(string expected, string actual)
    {
        XElement e = Normalize(XElement.Parse(expected));
        XElement a = Normalize(XElement.Parse(actual));
        if (!XNode.DeepEquals(e, a))
        {
            Assert.Fail($"The documents differ.\nExpected:\n{e}\nActual:\n{a}\nWritten:\n{actual}");
        }
    }

    private static readonly XNamespace s_xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private static XElement Normalize(XElement element)
    {
        var result = new XElement(element.Name);
        foreach (XAttribute attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration).OrderBy(a => a.Name.NamespaceName).ThenBy(a => a.Name.LocalName))
        {
            string value = attribute.Value;
            if (attribute.Name == s_xsi + "type")
            {
                int colon = value.IndexOf(':');
                XNamespace ns = colon < 0 ? element.GetDefaultNamespace() : element.GetNamespaceOfPrefix(value.Substring(0, colon)) ?? XNamespace.None;
                value = "{" + ns.NamespaceName + "}" + value.Substring(colon + 1);
            }

            result.Add(new XAttribute(attribute.Name, value));
        }

        foreach (XNode node in element.Nodes())
        {
            switch (node)
            {
                case XElement child:
                    result.Add(Normalize(child));
                    break;
                case XText text when !string.IsNullOrWhiteSpace(text.Value):
                    result.Add(new XText(text.Value));
                    break;
            }
        }

        return result;
    }
}
