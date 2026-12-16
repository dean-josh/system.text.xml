namespace XmlNext.Text.Xml.Tools;

/// <summary>Writes the generated types as one C# file.</summary>
internal static class CSharpEmitter
{
    public static string Emit(IReadOnlyList<TypeModel> types, XmlCodeGeneratorOptions options, IReadOnlyList<string> sources)
    {
        var writer = new CodeWriter();
        string visibility = options.Internal ? "internal" : "public";
        string generatedCode = $"GeneratedCode(\"dotnet-xmlgen\", {Naming.Literal(options.ToolVersion)})";
        types = types.Where(t => !t.IsExternal).ToList();

        // One file-scoped namespace, or (with namespace mappings in use) a block per C# namespace: the default one first,
        // with the context, then the mapped ones in order of name.
        var mapped = types.Where(t => t.CSharpNamespace is not null).Select(t => t.CSharpNamespace!).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        bool blocks = mapped.Count > 0;
        writer.Raw(FileStart(options, sources, types.Any(t => t.UsesSoap), blocks ? null : options.Namespace));

        if (blocks)
        {
            writer.Line();
            writer.Line($"namespace {options.Namespace}");
            writer.Open();
        }

        bool first = true;
        foreach (TypeModel type in types.Where(t => t.CSharpNamespace is null))
        {
            if (!(blocks && first))
            {
                writer.Line();
            }

            first = false;
            EmitType(writer, type, visibility, generatedCode);
        }

        EmitContext(writer, types, options, generatedCode, visibility, blankLine: !(blocks && first));
        if (blocks)
        {
            writer.Close();
            foreach (string ns in mapped)
            {
                writer.Line();
                writer.Line($"namespace {ns}");
                writer.Open();
                bool firstInBlock = true;
                foreach (TypeModel type in types.Where(t => t.CSharpNamespace == ns))
                {
                    if (!firstInBlock)
                    {
                        writer.Line();
                    }

                    firstInBlock = false;
                    EmitType(writer, type, visibility, generatedCode);
                }

                writer.Close();
            }
        }

        return writer.ToString();
    }

    private static void EmitType(CodeWriter writer, TypeModel type, string visibility, string generatedCode)
    {
        Documentation(writer, type.Documentation);
        writer.Line($"[{generatedCode}]");
        foreach (string attribute in type.Attributes)
        {
            writer.Line($"[{attribute}]");
        }

        if (type.IsEnum)
        {
            writer.Line($"{visibility} enum {type.Name}{(type.BaseTypeName is null ? string.Empty : " : " + type.BaseTypeName)}");
            writer.Open();
            foreach (EnumValueModel value in type.Values)
            {
                Documentation(writer, value.Documentation);
                foreach (string attribute in value.Attributes)
                {
                    writer.Line($"[{attribute}]");
                }

                if (value.XmlName is not null && value.Attributes.Count == 0)
                {
                    writer.Line($"[XmlEnum({Naming.Literal(value.XmlName)})]");
                }

                writer.Line(value.Value is null ? $"{value.Name}," : $"{value.Name} = {value.Value},");
            }

            writer.Close();
            return;
        }

        if (type.IsInterface)
        {
            writer.Line($"{visibility} partial interface {type.Name}");
            writer.Open();
            for (int i = 0; i < type.Methods.Count; i++)
            {
                MethodModel method = type.Methods[i];
                if (i > 0)
                {
                    writer.Line();
                }

                Documentation(writer, method.Documentation);
                foreach (string attribute in method.Attributes)
                {
                    writer.Line($"[{attribute}]");
                }

                writer.Line($"{method.ReturnType} {method.Name}({string.Join(", ", method.Parameters)});");
            }

            writer.Close();
            return;
        }

        if (type.IsStatic)
        {
            writer.Line($"{visibility} static partial class {type.Name}");
            writer.Open();
            for (int i = 0; i < type.Constants.Count; i++)
            {
                ConstantModel constant = type.Constants[i];
                if (i > 0)
                {
                    writer.Line();
                }

                Documentation(writer, constant.Documentation);
                writer.Line($"public const string {constant.Name} = {Naming.Literal(constant.Value)};");
            }

            writer.Close();
            return;
        }

        if (type.RootAttribute is not null)
        {
            writer.Line($"[{type.RootAttribute}]");
        }

        foreach (TypeModel derived in type.Derived)
        {
            writer.Line($"[XmlInclude(typeof({derived.Name}))]");
        }

        string modifiers = type.IsAbstract ? "abstract partial" : "partial";
        string baseClause = type.Base is not null ? $" : {type.Base.Name}" : type.BaseTypeName is not null ? $" : {type.BaseTypeName}" : string.Empty;
        writer.Line($"{visibility} {modifiers} class {type.Name}{baseClause}");
        writer.Open();
        for (int i = 0; i < type.Properties.Count; i++)
        {
            PropertyModel property = type.Properties[i];
            if (i > 0)
            {
                writer.Line();
            }

            Documentation(writer, property.Documentation);
            foreach (string attribute in property.Attributes)
            {
                writer.Line($"[{attribute}]");
            }

            string initializer = property.Initializer is null ? string.Empty : $" = {property.Initializer};";
            writer.Line($"public {property.Type} {property.Name} {{ get; set; }}{initializer}");
        }

        writer.Close();
    }

    private static void EmitContext(CodeWriter writer, IReadOnlyList<TypeModel> types, XmlCodeGeneratorOptions options, string generatedCode, string visibility, bool blankLine)
    {
        if (!options.GenerateContext)
        {
            return;
        }

        // The root types and the service contracts (the generator adds the types their operations use).
        var roots = types.Where(t => t.IsRoot || t.IsInterface).ToList();
        if (roots.Count == 0)
        {
            roots = types.Where(t => !t.IsEnum && !t.IsAbstract && !t.IsStatic).ToList();
        }

        if (roots.Count == 0)
        {
            return;
        }

        if (blankLine)
        {
            writer.Line();
        }

        writer.Line("/// <summary>Source-generated serialization metadata for the root types (no reflection; Native AOT).</summary>");
        writer.Line($"[{generatedCode}]");
        // With System.Xml's attributes in scope, XmlNext.Text.Xml's context is named in full.
        string serialization = options.Wcf ? "global::XmlNext.Text.Xml.Serialization." : string.Empty;
        foreach (TypeModel root in roots)
        {
            writer.Line($"[{serialization}XmlSerializable(typeof({root.Name}))]");
        }

        writer.Line($"{visibility} partial class {options.ResolveContextName()} : {serialization}XmlSerializerContext");
        writer.Open();
        writer.Close();
    }

    /// <summary>
    /// The usings of generated code (the contract ones when service or message contracts are generated): XmlNext.Text.Xml's
    /// attributes, or System.Xml's and WCF's (<see cref="XmlCodeGeneratorOptions.Wcf"/>); System.Runtime.Serialization's
    /// with <see cref="XmlCodeGeneratorOptions.DataContract"/>.
    /// </summary>
    public static IEnumerable<string> Usings(XmlCodeGeneratorOptions options, bool soap)
    {
        foreach (string ns in Usings(soap, options.Wcf, options.DataContract, options.UsesObjectModel))
        {
            yield return ns;
        }

        // The generated namespaces: types of one refer to those of others by their simple names.
        foreach (string ns in options.ActiveNamespaces)
        {
            yield return ns;
        }
    }

    public static IEnumerable<string> Usings(bool soap, bool wcf = false, bool dataContract = false, bool objectModel = false)
    {
        yield return "System";
        yield return "System.CodeDom.Compiler";
        yield return "System.Collections.Generic";
        if (objectModel)
        {
            yield return "System.Collections.ObjectModel";
        }

        yield return "System.ComponentModel";
        if (dataContract)
        {
            yield return "System.Runtime.Serialization";
        }

        if (wcf)
        {
            yield return "System.Xml.Schema";
            yield return "System.Xml.Serialization";
        }
        else
        {
            yield return "XmlNext.Text.Xml.Nodes";
            yield return "XmlNext.Text.Xml.Serialization";
        }

        if (soap)
        {
            yield return wcf ? "System.ServiceModel" : "XmlNext.Text.Xml.Soap";
            yield return "System.Threading.Tasks";
        }
    }

    /// <summary>
    /// The start of a generated file: the header, <c>#nullable enable</c>, the usings and the namespace. Files meant to be
    /// edited (and updated in place) say so; <see cref="XmlCodeGeneratorOptions.AutoGenerated"/> files (MSBuild's, in obj)
    /// are marked <c>&lt;auto-generated&gt;</c>.
    /// </summary>
    public static string FileStart(XmlCodeGeneratorOptions options, IReadOnlyList<string> sources, bool soap) => FileStart(options, sources, soap, options.Namespace);

    /// <summary>
    /// The start of a generated file; <paramref name="fileNamespace"/> is its file-scoped namespace, or null when the
    /// file declares block namespaces (several C# namespaces). Every mapped namespace other than the file's is imported.
    /// </summary>
    public static string FileStart(XmlCodeGeneratorOptions options, IReadOnlyList<string> sources, bool soap, string? fileNamespace)
    {
        var writer = new CodeWriter();
        if (options.AutoGenerated)
        {
            writer.Line("// <auto-generated>");
            writer.Line($"//     Generated by dotnet-xmlgen {options.ToolVersion} from {string.Join(", ", sources)}.");
            writer.Line("//     Changes to this file are lost when the code is regenerated.");
            writer.Line("// </auto-generated>");
        }
        else
        {
            writer.Line($"// Generated by dotnet-xmlgen {options.ToolVersion} from {string.Join(", ", sources)}.");
            writer.Line("// Running dotnet xmlgen again updates this file in place: your changes (renames, added members, other");
            writer.Line("// attributes, changed types, comments) are kept, and members removed from the schema are marked [Obsolete].");
        }

        writer.Line();
        writer.Line("#nullable enable");
        writer.Line();
        foreach (string ns in Usings(options, soap))
        {
            if (ns != fileNamespace)
            {
                writer.Line($"using {ns};");
            }
        }

        if (fileNamespace is not null)
        {
            writer.Line();
            writer.Line($"namespace {fileNamespace};");
        }

        return writer.ToString();
    }

    private static void Documentation(CodeWriter writer, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        writer.Line("/// <summary>");
        foreach (string line in Wrap(text.StartsWith("<see ", StringComparison.Ordinal) || text.Contains("<see cref=", StringComparison.Ordinal) ? text : Escape(text), 110))
        {
            writer.Line("/// " + line);
        }

        writer.Line("/// </summary>");
    }

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static IEnumerable<string> Wrap(string text, int width)
    {
        var line = new StringBuilder();
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                yield return line.ToString();
                line.Clear();
            }

            if (line.Length > 0)
            {
                line.Append(' ');
            }

            line.Append(word);
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }

    private sealed class CodeWriter
    {
        private readonly StringBuilder _builder = new();
        private int _indent;

        public void Line(string text = "")
        {
            if (text.Length > 0)
            {
                _builder.Append(' ', _indent * 4).Append(text);
            }

            _builder.Append('\n');
        }

        public void Raw(string text) => _builder.Append(text);

        public void Open()
        {
            Line("{");
            _indent++;
        }

        public void Close()
        {
            _indent--;
            Line("}");
        }

        public override string ToString() => _builder.ToString();
    }
}
