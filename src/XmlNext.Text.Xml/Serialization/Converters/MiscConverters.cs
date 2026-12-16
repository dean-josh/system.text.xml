using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>Exposes the members of an enum as (XML name, boxed value) pairs in declaration order (aliases included).</summary>
internal interface IXmlEnumConverter
{
    KeyValuePair<string, object>[] GetNamedValues();
}

/// <summary>
/// Converts enums using their member names (XML convention). <c>[Flags]</c> values are written as space-separated
/// names (as in xs:list). Undefined values are written as numbers. Numeric input is accepted when reading.
/// </summary>
internal sealed class EnumConverter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields)] T> : XmlConverter<T>, IXmlEnumConverter
    where T : struct, Enum
{
    private static readonly bool s_isFlags = typeof(T).IsDefined(typeof(FlagsAttribute), inherit: false);
    private static readonly bool s_isSigned = IsSigned(Enum.GetUnderlyingType(typeof(T)));
    private readonly Dictionary<ulong, string> _valueToName = new();
    private readonly Dictionary<string, ulong> _nameToValue = new(StringComparer.Ordinal);
    private readonly List<KeyValuePair<ulong, string>> _flags = [];
    private readonly List<KeyValuePair<string, object>> _namedValues = [];

    public EnumConverter()
    {
        // The enum's public static fields are its members (kept by the annotation on T, also under trimming). In a
        // [DataContract] enum, only the [EnumMember] fields are (named by their Value), as in DataContractSerializer.
        bool dataContract = DataContractAttributes.IsDataContract(typeof(T));
        foreach (FieldInfo field in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            string? memberName = dataContract ? DataContractAttributes.GetEnumMemberName(field) : SystemXmlAttributes.GetEnumName(field);
            if (memberName is null)
            {
                continue;
            }

            string name = memberName;
            var value = (T)field.GetValue(null)!;
            ulong bits = ToBits(value);
            _namedValues.Add(new KeyValuePair<string, object>(name, value));
            if (!_valueToName.ContainsKey(bits))
            {
                _valueToName.Add(bits, name);
                if (bits != 0)
                {
                    _flags.Add(new KeyValuePair<ulong, string>(bits, name));
                }
            }

            _nameToValue[name] = bits;
        }

        // Larger flag combinations first so composite names win over their parts.
        _flags.Sort((a, b) =>
        {
            int c = CountBits(b.Key).CompareTo(CountBits(a.Key));
            return c != 0 ? c : a.Key.CompareTo(b.Key);
        });
    }

    public override bool SupportsSimpleContent => true;

    public KeyValuePair<string, object>[] GetNamedValues() => _namedValues.ToArray();

    private static bool IsSigned(Type t) => t == typeof(sbyte) || t == typeof(short) || t == typeof(int) || t == typeof(long);

    private static ulong ToBits(T value) => s_isSigned
        ? unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture))
        : Convert.ToUInt64(value, CultureInfo.InvariantCulture);

    private static T FromBits(ulong bits) => s_isSigned
        ? (T)Enum.ToObject(typeof(T), unchecked((long)bits))
        : (T)Enum.ToObject(typeof(T), bits);

    private static int CountBits(ulong v)
    {
        int count = 0;
        while (v != 0)
        {
            v &= v - 1;
            count++;
        }

        return count;
    }

    public override T Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        ReadFromString(reader.ReadContentAsString(), options);

    public override void Write(Utf8XmlWriter writer, T value, XmlSerializerOptions options) =>
        writer.WriteStringValue(WriteToString(value, options));

    public override string WriteToString(T value, XmlSerializerOptions options)
    {
        ulong bits = ToBits(value);
        if (_valueToName.TryGetValue(bits, out string? name))
        {
            return name;
        }

        if (s_isFlags && bits != 0)
        {
            var parts = new List<string>();
            ulong remaining = bits;
            foreach (KeyValuePair<ulong, string> flag in _flags)
            {
                if ((remaining & flag.Key) == flag.Key)
                {
                    parts.Add(flag.Value);
                    remaining &= ~flag.Key;
                }
            }

            if (remaining == 0)
            {
                return string.Join(" ", parts);
            }
        }

        return s_isSigned
            ? unchecked((long)bits).ToString(CultureInfo.InvariantCulture)
            : bits.ToString(CultureInfo.InvariantCulture);
    }

    public override T ReadFromString(string text, XmlSerializerOptions options)
    {
        string trimmed = text.Trim();
        if (_nameToValue.TryGetValue(trimmed, out ulong single))
        {
            return FromBits(single); // also [XmlEnum("")], as XmlSerializer
        }

        if (trimmed.Length == 0)
        {
            throw new XmlException($"An empty value cannot be converted to the enum type '{typeof(T)}'.");
        }

        if (char.IsDigit(trimmed[0]) || trimmed[0] == '-' || trimmed[0] == '+')
        {
            if (s_isSigned && long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
            {
                return FromBits(unchecked((ulong)l));
            }

            if (!s_isSigned && ulong.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong u))
            {
                return FromBits(u);
            }
        }

        string[] parts = trimmed.Split(new[] { ' ', '\t', '\n', '\r', ',' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 || !s_isFlags)
        {
            ulong combined = 0;
            foreach (string part in parts)
            {
                if (_nameToValue.TryGetValue(part, out ulong v))
                {
                    combined |= v;
                    continue;
                }

                if (TryParseIgnoreCase(part, out ulong ci))
                {
                    combined |= ci;
                    continue;
                }

                throw new XmlException($"The XML value '{text}' could not be converted to the enum type '{typeof(T)}'.");
            }

            if (parts.Length > 1 && !s_isFlags)
            {
                throw new XmlException($"The enum type '{typeof(T)}' is not a [Flags] enum, so '{text}' cannot be converted.");
            }

            return FromBits(combined);
        }

        if (TryParseIgnoreCase(trimmed, out ulong fallback))
        {
            return FromBits(fallback);
        }

        throw new XmlException($"The XML value '{text}' could not be converted to the enum type '{typeof(T)}'.");
    }

    private bool TryParseIgnoreCase(string name, out ulong value)
    {
        foreach (KeyValuePair<string, ulong> kv in _nameToValue)
        {
            if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value;
                return true;
            }
        }

        value = 0;
        return false;
    }
}

/// <summary>Converts <see cref="Nullable{T}"/>. Nil elements, empty simple content and empty attributes read as null.</summary>
internal sealed class NullableConverter<T> : XmlConverter<T?> where T : struct
{
    private readonly XmlConverter<T> _inner;

    public NullableConverter(XmlConverter<T> inner) => _inner = inner;

    public override bool SupportsSimpleContent => _inner.SupportsSimpleContentInternal;

    public override T? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        if (_inner.SupportsSimpleContentInternal)
        {
            string text = reader.ReadContentAsString();
            return string.IsNullOrWhiteSpace(text) ? null : _inner.ReadFromString(text, options);
        }

        return _inner.ReadCore(ref reader, typeof(T), options);
    }

    public override void Write(Utf8XmlWriter writer, T? value, XmlSerializerOptions options) => _inner.WriteCore(writer, value!.Value, options);

    public override T? ReadFromString(string text, XmlSerializerOptions options) =>
        string.IsNullOrWhiteSpace(text) ? null : _inner.ReadFromString(text, options);

    public override string WriteToString(T? value, XmlSerializerOptions options) => _inner.WriteToString(value!.Value, options);

    public override T? ReadAsAttribute(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        if (reader.ValueSpan.IsEmpty || XmlCharacters.IsAllWhitespace(reader.ValueSpan))
        {
            return null;
        }

        return _inner.ReadAsAttribute(ref reader, typeof(T), options);
    }

    public override void WriteAsAttribute(Utf8XmlWriter writer, XmlEncodedName name, T? value, XmlSerializerOptions options) =>
        _inner.WriteAsAttribute(writer, name, value!.Value, options);
}

/// <summary>
/// Converts <see cref="object"/> members. Values are written using their runtime type with an <c>xsi:type</c>
/// (<c>xsd:int</c>, <c>xsd:string</c>, ... for primitives, the XML type name otherwise), as XmlSerializer does.
/// Reading honors <c>xsd:</c> primitive types and otherwise produces an <see cref="XmlElement"/>, or an
/// <see cref="XmlElementNode"/> with <see cref="XmlUnknownTypeHandling.XmlNode"/> (counterpart of STJ producing a
/// <c>JsonElement</c> or a <c>JsonNode</c>).
/// </summary>
internal sealed class ObjectConverter : XmlConverter<object>
{
    private static readonly XmlEncodedName s_xsiType = XmlEncodedName.Create("xsi:type");

    public override object? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        if (TryReadXsiType(ref reader, out string localName, out string ns) && (ns == Metadata.XmlTypeNames.XsdNamespace || options.IgnoreNamespacesOnRead))
        {
            Type? primitive = Metadata.XmlTypeNames.GetXsdType(localName);
            if (primitive is not null)
            {
                return options.GetConverterInternal(primitive).ReadAsObject(ref reader, primitive, options);
            }
        }

        return options.UnknownTypeHandling == XmlUnknownTypeHandling.XmlNode
            ? XmlNode.Parse(ref reader)
            : (object)XmlElement.ParseValue(ref reader);
    }

    public override void Write(Utf8XmlWriter writer, object value, XmlSerializerOptions options)
    {
        Type runtimeType = value.GetType();
        if (runtimeType == typeof(object))
        {
            return;
        }

        if (value is XmlElement || value is Nodes.XmlNode)
        {
            options.GetConverterInternal(runtimeType).WriteAsObject(writer, value, options);
            return;
        }

        if (Metadata.XmlTypeNames.TryGetXsdName(runtimeType, out string xsdName))
        {
            string prefix = writer.ChoosePrefix(Metadata.XmlTypeNames.XsdNamespace, "xsd", out bool declareXsd) ?? "xsd";
            WriteXsiAttribute(writer, s_xsiType, "type", prefix + ":" + xsdName);
            if (declareXsd)
            {
                writer.WriteNamespaceDeclaration(prefix, Metadata.XmlTypeNames.XsdNamespace);
            }
        }
        else
        {
            Metadata.XmlTypeInfo typeInfo = options.GetTypeInfoInternal(runtimeType);
            WriteXsiType(writer, typeInfo.TypeName, typeInfo.TypeNamespace);
        }

        options.GetConverterInternal(runtimeType).WriteAsObject(writer, value, options);
    }
}

internal sealed class XmlElementConverter : XmlConverter<XmlElement>
{
    public override bool HandleNull => true; // value type: nil is preserved in the element itself

    public override XmlElement Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        XmlElement.ParseValue(ref reader);

    public override void Write(Utf8XmlWriter writer, XmlElement value, XmlSerializerOptions options)
    {
        if (value.NodeKind == XmlNodeKind.Element)
        {
            value.WriteContentTo(writer);
        }
        else if (value.NodeKind != XmlNodeKind.Undefined)
        {
            value.WriteTo(writer);
        }
    }
}

internal sealed class XmlElementNodeConverter : XmlConverter<XmlElementNode>
{
    public override XmlElementNode? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        XmlNode.Parse(ref reader);

    public override void Write(Utf8XmlWriter writer, XmlElementNode value, XmlSerializerOptions options) =>
        value.WriteContentTo(writer);
}

internal sealed class XmlNodeConverter : XmlConverter<XmlNode>
{
    public override XmlNode? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        XmlNode.Parse(ref reader);

    public override void Write(Utf8XmlWriter writer, XmlNode value, XmlSerializerOptions options)
    {
        if (value is XmlElementNode element)
        {
            element.WriteContentTo(writer);
        }
        else
        {
            value.WriteTo(writer);
        }
    }
}
