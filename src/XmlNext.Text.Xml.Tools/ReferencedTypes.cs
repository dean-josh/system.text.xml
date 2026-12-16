using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace XmlNext.Text.Xml.Tools;

/// <summary>
/// The XML types of referenced assemblies (<see cref="XmlCodeGeneratorOptions.References"/>, as dotnet-svcutil's
/// <c>--reference</c>): public classes and enums with <c>[XmlType]</c> (XmlNext.Text.Xml's or System.Xml's) by their XML
/// name and namespace. Schema types that match one are not generated; the generated code uses the existing type.
/// The assemblies are read as metadata (with Roslyn), never loaded or run.
/// </summary>
internal sealed class ReferencedTypes
{
    private readonly Dictionary<(string Namespace, string Name), TypeModel> _types = new();

    public static ReferencedTypes Empty { get; } = new();

    public int Count => _types.Count;

    public static ReferencedTypes Load(IEnumerable<string> paths, List<string> warnings)
    {
        var result = new ReferencedTypes();
        var files = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
        {
            return result;
        }

        // The references, the assemblies next to them (their dependencies: XmlNext.Text.Xml...) and the runtime's.
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string file)
        {
            string name = Path.GetFileName(file);
            if (!all.ContainsKey(name))
            {
                all[name] = file;
            }
        }

        foreach (string file in files)
        {
            if (!File.Exists(file))
            {
                throw new XmlCodeGenerationException($"The referenced assembly '{file}' does not exist.");
            }

            all[Path.GetFileName(file)] = file;
        }

        foreach (string file in files)
        {
            foreach (string sibling in Directory.GetFiles(Path.GetDirectoryName(file)!, "*.dll"))
            {
                Add(sibling);
            }
        }

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string platform)
        {
            foreach (string file in platform.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                Add(file);
            }
        }

        var references = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string file) in all)
        {
            try
            {
                references[file] = MetadataReference.CreateFromFile(file);
            }
            catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException)
            {
                if (files.Contains(file, StringComparer.OrdinalIgnoreCase))
                {
                    throw new XmlCodeGenerationException($"The referenced assembly '{file}' cannot be read: {ex.Message}", ex);
                }
            }
        }

        CSharpCompilation compilation = CSharpCompilation.Create("References", references: references.Values);
        foreach (string file in files)
        {
            if (!references.TryGetValue(file, out MetadataReference? reference) || compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
            {
                throw new XmlCodeGenerationException($"The referenced assembly '{file}' cannot be read (not a .NET assembly).");
            }

            result.Collect(assembly.GlobalNamespace, warnings, Path.GetFileName(file));
        }

        return result;
    }

    /// <summary>The existing type for an XML type, or null when no referenced assembly has one.</summary>
    public TypeModel? Find(System.Xml.XmlQualifiedName name) =>
        _types.TryGetValue((name.Namespace, name.Name), out TypeModel? type) ? type : null;

    private void Collect(INamespaceSymbol ns, List<string> warnings, string file)
    {
        foreach (INamespaceOrTypeSymbol member in ns.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol child:
                    Collect(child, warnings, file);
                    break;
                case INamedTypeSymbol type:
                    CollectType(type, warnings, file);
                    break;
            }
        }
    }

    private void CollectType(INamedTypeSymbol type, List<string> warnings, string file)
    {
        if (type.DeclaredAccessibility != Accessibility.Public || type.IsGenericType || type.TypeKind is not (TypeKind.Class or TypeKind.Enum))
        {
            return;
        }

        foreach (INamedTypeSymbol nested in type.GetTypeMembers())
        {
            CollectType(nested, warnings, file);
        }

        AttributeData? xmlType = type.GetAttributes().FirstOrDefault(a => IsXmlAttribute(a, "XmlTypeAttribute"));
        if (xmlType is null || Named(xmlType, "AnonymousType") is true)
        {
            return;
        }

        string name = First(xmlType) ?? (Named(xmlType, "TypeName") as string) ?? type.Name;
        string ns = Named(xmlType, "Namespace") as string ?? string.Empty;
        string full = "global::" + type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", string.Empty);
        bool isEnum = type.TypeKind == TypeKind.Enum;
        var model = new TypeModel(full, isEnum) { XmlNamespace = ns, IsExternal = true };
        if (isEnum)
        {
            foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>().Where(f => f.IsConst))
            {
                AttributeData? xmlEnum = field.GetAttributes().FirstOrDefault(a => IsXmlAttribute(a, "XmlEnumAttribute"));
                string? xmlName = xmlEnum is null ? null : First(xmlEnum) ?? (Named(xmlEnum, "Name") as string);
                model.Values.Add(new EnumValueModel(field.Name, xmlName));
            }
        }

        if (!_types.TryAdd((ns, name), model))
        {
            warnings.Add($"{file}: the XML type '{name}' (namespace '{ns}') is both {_types[(ns, name)].Name} and {full}; the first is used.");
        }
    }

    private static bool IsXmlAttribute(AttributeData attribute, string name) =>
        attribute.AttributeClass is { } type && type.Name == name &&
        type.ContainingNamespace?.ToDisplayString() is "System.Xml.Serialization" or "XmlNext.Text.Xml.Serialization";

    private static string? First(AttributeData attribute) =>
        attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Primitive ? attribute.ConstructorArguments[0].Value as string : null;

    private static object? Named(AttributeData attribute, string name) =>
        attribute.NamedArguments.FirstOrDefault(a => a.Key == name).Value is { IsNull: false } value ? value.Value : null;
}
