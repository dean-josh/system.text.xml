namespace XmlNext.Text.Xml.Tools;

/// <summary>C# identifiers from XML names, and unique names within a scope.</summary>
internal static class Naming
{
    private static readonly HashSet<string> s_keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue",
        "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally",
        "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected",
        "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
        "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while",
    };

    /// <summary>
    /// Type names the generated code uses unqualified (with its usings), so a generated type must not take them.
    /// </summary>
    public static readonly HashSet<string> ReservedTypeNames = new(StringComparer.Ordinal)
    {
        "System", "Object", "String", "Attribute", "Type", "Nullable", "DateTime", "DateOnly", "DateTimeOffset", "TimeSpan",
        "List", "Dictionary", "XmlElementNode", "XmlRoot", "XmlRootAttribute", "XmlType", "XmlTypeAttribute", "XmlElement",
        "XmlElementAttribute", "XmlAttribute", "XmlAttributeAttribute", "XmlText", "XmlTextAttribute", "XmlIgnore",
        "XmlIgnoreAttribute", "XmlEnum", "XmlEnumAttribute", "XmlInclude", "XmlIncludeAttribute", "XmlAnyElement",
        "XmlAnyElementAttribute", "XmlAnyAttribute", "XmlAnyAttributeAttribute", "XmlChoiceIdentifier",
        "XmlChoiceIdentifierAttribute", "XmlSchemaForm", "DefaultValue", "DefaultValueAttribute", "XmlSerializable",
        "XmlSerializableAttribute", "XmlSerializerContext", "GeneratedCode", "GeneratedCodeAttribute",
        "Task", "SoapServiceContract", "SoapServiceContractAttribute", "SoapOperationContract", "SoapOperationContractAttribute",
        "SoapFaultContract", "SoapFaultContractAttribute", "SoapMessageContract", "SoapMessageContractAttribute", "SoapBody",
        "SoapBodyAttribute", "SoapHeader", "SoapHeaderAttribute", "SoapOperationStyle", "SoapMessageParameter",
        "SoapMessageParameterAttribute",
    };

    /// <summary>A name as a C# identifier: a keyword gets <c>@</c>.</summary>
    public static string Escape(string name) => s_keywords.Contains(name) ? "@" + name : name;

    /// <summary>A PascalCase identifier: parts split at characters that cannot be in an identifier, each capitalized.</summary>
    public static string ToIdentifier(string xmlName)
    {
        var builder = new StringBuilder(xmlName.Length);
        bool upper = true;
        foreach (char c in xmlName)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else
            {
                upper = true; // '-', '.', '_', ':' and the like separate words
            }
        }

        if (builder.Length == 0)
        {
            return "Item";
        }

        if (char.IsDigit(builder[0]))
        {
            builder.Insert(0, '_');
        }

        string name = builder.ToString();
        return s_keywords.Contains(name) ? "@" + name : name;
    }

    /// <summary>A camelCase identifier (a parameter name): <c>ToIdentifier</c>, first letter lowercased, escaped if a keyword.</summary>
    public static string ToParameterName(string xmlName)
    {
        string name = ToIdentifier(xmlName).TrimStart('@');
        if (name.Length > 0 && char.IsUpper(name[0]))
        {
            name = char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        return s_keywords.Contains(name) ? "@" + name : name;
    }

    /// <summary>Returns <paramref name="name"/>, or it with the lowest number appended that is not in <paramref name="taken"/>; and takes it.</summary>
    public static string Unique(string name, HashSet<string> taken)
    {
        string candidate = name;
        for (int i = 1; !taken.Add(candidate); i++)
        {
            candidate = name + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    /// <summary>A C# string literal.</summary>
    public static string Literal(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\0': builder.Append("\\0"); break;
                default:
                    if (char.IsControl(c))
                    {
                        builder.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        return builder.Append('"').ToString();
    }
}
