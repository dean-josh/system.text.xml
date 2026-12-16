using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// Converts a <see cref="SoapFault"/>: the content of the <c>Fault</c> element its caller writes. The layout is the SOAP
/// version of the element's namespace, or <see cref="SoapSerializerOptions.Version"/> outside an envelope namespace;
/// both layouts are read.
/// </summary>
/// <remarks>
/// The children are recognized by name when reading: <c>faultcode</c> / <c>faultstring</c> / <c>faultactor</c> /
/// <c>detail</c> (SOAP 1.1) and <c>Code</c> / <c>Reason</c> / <c>Node</c> / <c>Role</c> / <c>Detail</c> (SOAP 1.2).
/// A converter for <see cref="SoapFault"/> in <see cref="XmlSerializerOptions.Converters"/> replaces this one, also inside envelopes.
/// </remarks>
public sealed class SoapFaultConverter : XmlConverter<SoapFault>
{
    private readonly SoapSerializerOptions _options;

    /// <summary>Creates the converter with the default SOAP options.</summary>
    public SoapFaultConverter()
        : this(null)
    {
    }

    /// <summary>Creates the converter with <paramref name="options"/> (its <see cref="SoapSerializerOptions.Version"/> and <see cref="SoapSerializerOptions.EnvelopePrefix"/>).</summary>
    public SoapFaultConverter(SoapSerializerOptions? options)
    {
        _options = options ?? SoapSerializerOptions.Default;
        _options.MakeReadOnly();
    }

    internal static SoapFaultConverter Default { get; } = new SoapFaultConverter();

    /// <inheritdoc />
    public override SoapFault? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        var fault = new SoapFault();
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                ReadPart(ref reader, fault);
            }
            else if (reader.TokenType == XmlTokenType.EndElement)
            {
                break; // </Fault>
            }
        }

        return fault;
    }

    /// <inheritdoc />
    public override void Write(Utf8XmlWriter writer, SoapFault value, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);

        SoapVersion version = SoapNamespaces.TryGetVersion(writer.CurrentNamespace, out SoapVersion own) ? own : _options.Version;
        SoapWriteNames names = SoapWriteNames.For(writer, version, _options.EnvelopePrefix);
        if (version == SoapVersion.Soap11)
        {
            Write11(writer, value, names);
        }
        else
        {
            Write12(writer, value, names);
        }
    }

    /// <summary>The converter for faults in <paramref name="options"/>: one of its <see cref="XmlSerializerOptions.Converters"/>, else the built-in one.</summary>
    internal static XmlConverter Get(XmlSerializerOptions options)
    {
        foreach (XmlConverter converter in options.Converters)
        {
            if (converter.CanConvert(typeof(SoapFault)))
            {
                return options.GetConverterInternal(typeof(SoapFault));
            }
        }

        return Default;
    }

    // ------------------------------------------------------------------ read

    private static void ReadPart(ref Utf8XmlReader reader, SoapFault fault)
    {
        // SOAP 1.1 children are unqualified, SOAP 1.2 ones are in the envelope namespace; their names do not overlap.
        if (reader.LocalNameEquals(SoapNames.FaultCode))
        {
            string text = reader.ReadContentAsString();
            fault.Code = ParseCode(ref reader, text, SoapVersion.Soap11, subcode: null);
        }
        else if (reader.LocalNameEquals(SoapNames.FaultString))
        {
            reader.TryGetAttribute(SoapNames.Lang, SoapNames.XmlNamespace, out string? language);
            fault.Reasons.Add(new SoapFaultReason(reader.ReadContentAsString(), language));
        }
        else if (reader.LocalNameEquals(SoapNames.FaultActor) || reader.LocalNameEquals(SoapNames.Role12))
        {
            fault.Actor = reader.ReadContentAsString().Trim();
        }
        else if (reader.LocalNameEquals(SoapNames.Detail11))
        {
            ReadDetails(ref reader, fault);
        }
        else if (reader.LocalNameEquals(SoapNames.Code))
        {
            fault.Code = ReadCode12(ref reader);
        }
        else if (reader.LocalNameEquals(SoapNames.Reason))
        {
            ReadReasons12(ref reader, fault);
        }
        else if (reader.LocalNameEquals(SoapNames.Node))
        {
            fault.Node = reader.ReadContentAsString().Trim();
        }
        else if (reader.LocalNameEquals(SoapNames.Detail12))
        {
            ReadDetails(ref reader, fault);
        }
        else
        {
            reader.Skip();
        }
    }

    private static void ReadReasons12(ref Utf8XmlReader reader, SoapFault fault)
    {
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                if (reader.LocalNameEquals(SoapNames.Text))
                {
                    reader.TryGetAttribute(SoapNames.Lang, SoapNames.XmlNamespace, out string? language);
                    fault.Reasons.Add(new SoapFaultReason(reader.ReadContentAsString(), language));
                }
                else
                {
                    reader.Skip();
                }
            }
            else if (reader.TokenType == XmlTokenType.EndElement)
            {
                break; // </Reason>
            }
        }
    }

    /// <summary>Reads <c>Value</c> and nested <c>Subcode</c>s of a SOAP 1.2 <c>Code</c> or <c>Subcode</c> element.</summary>
    private static SoapFaultCode ReadCode12(ref Utf8XmlReader reader)
    {
        string? value = null;
        string? valueNamespace = null;
        SoapFaultCode? subcode = null;
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                if (reader.LocalNameEquals(SoapNames.Value))
                {
                    string text = reader.ReadContentAsString();
                    SoapFaultCode parsed = ParseCode(ref reader, text, SoapVersion.Soap12, subcode: null);
                    value = parsed.Name;
                    valueNamespace = parsed.Namespace;
                }
                else if (reader.LocalNameEquals(SoapNames.Subcode))
                {
                    subcode = ReadCode12(ref reader);
                }
                else
                {
                    reader.Skip();
                }
            }
            else if (reader.TokenType == XmlTokenType.EndElement)
            {
                break;
            }
        }

        return new SoapFaultCode(value ?? SoapFaultCode.Receiver.Name, valueNamespace, subcode);
    }

    /// <summary>
    /// Resolves a QName code (the reader is on the end tag of the element that contained it, so its namespace declarations
    /// are in scope). Codes in the envelope namespace are standard codes (SOAP 1.1 names mapped to the SOAP 1.2 ones).
    /// </summary>
    private static SoapFaultCode ParseCode(ref Utf8XmlReader reader, string text, SoapVersion version, SoapFaultCode? subcode)
    {
        text = text.Trim();
        int colon = text.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : text.Substring(0, colon);
        string localName = colon < 0 ? text : text.Substring(colon + 1);
        string ns = reader.LookupNamespace(prefix) ?? string.Empty;
        if (version == SoapVersion.Soap12)
        {
            return ns == SoapNamespaces.Soap12Envelope ? new SoapFaultCode(localName, null, subcode) : new SoapFaultCode(localName, ns, subcode);
        }

        // SOAP 1.1: "Client.Authentication" is the standard Client code refined by "Authentication" (kept as an unqualified
        // subcode); an unprefixed standard name without a default namespace is read as the standard code too.
        int dot = localName.IndexOf('.');
        string baseName = dot < 0 ? localName : localName.Substring(0, dot);
        bool standard = ns == SoapNamespaces.Soap11Envelope || (ns.Length == 0 && SoapFaultCode.IsSoap11StandardName(baseName));
        if (!standard)
        {
            return new SoapFaultCode(localName, ns, subcode);
        }

        SoapFaultCode? refinement = dot < 0 ? subcode : new SoapFaultCode(localName.Substring(dot + 1), string.Empty, subcode);
        return new SoapFaultCode(SoapFaultCode.FromSoap11Name(baseName), null, refinement);
    }

    private static void ReadDetails(ref Utf8XmlReader reader, SoapFault fault)
    {
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                fault.Details.Add(SoapContent.ParseElement(ref reader));
            }
            else if (reader.TokenType == XmlTokenType.EndElement)
            {
                return; // </detail>
            }
        }
    }

    // ------------------------------------------------------------------ write

    private static void Write11(Utf8XmlWriter writer, SoapFault fault, SoapWriteNames names)
    {
        // The children of a SOAP 1.1 fault are unqualified.
        writer.WriteStartElement("faultcode", string.Empty);
        writer.WriteStringValue(GetQualifiedCode(writer, fault.Code, names));
        writer.WriteEndElement();

        writer.WriteStartElement("faultstring", string.Empty);
        if (fault.Reasons.Count > 0 && fault.Reasons[0].Language is { Length: > 0 } language)
        {
            writer.WriteAttributeString("xml:lang", language);
        }

        writer.WriteStringValue(fault.Reason);
        writer.WriteEndElement();

        if (!string.IsNullOrEmpty(fault.Actor))
        {
            writer.WriteStartElement("faultactor", string.Empty);
            writer.WriteStringValue(fault.Actor!);
            writer.WriteEndElement();
        }

        if (fault.Details.Count > 0)
        {
            writer.WriteStartElement("detail", string.Empty);
            WriteDetails(writer, fault.Details);
            writer.WriteEndElement();
        }
    }

    private static void Write12(Utf8XmlWriter writer, SoapFault fault, SoapWriteNames names)
    {
        writer.WriteStartElement(names.Code, names.Namespace);
        WriteCode12(writer, fault.Code, names);
        writer.WriteEndElement();

        writer.WriteStartElement(names.Reason, names.Namespace);
        IList<SoapFaultReason> reasons = fault.Reasons.Count > 0 ? fault.Reasons : [new SoapFaultReason(string.Empty)];
        foreach (SoapFaultReason reason in reasons)
        {
            writer.WriteStartElement(names.Text, names.Namespace);
            writer.WriteAttributeString("xml:lang", string.IsNullOrEmpty(reason.Language) ? "en" : reason.Language);
            writer.WriteStringValue(reason.Text);
            writer.WriteEndElement();
        }

        writer.WriteEndElement();

        if (!string.IsNullOrEmpty(fault.Node))
        {
            writer.WriteStartElement(names.Node, names.Namespace);
            writer.WriteStringValue(fault.Node);
            writer.WriteEndElement();
        }

        if (!string.IsNullOrEmpty(fault.Actor))
        {
            writer.WriteStartElement(names.Role, names.Namespace);
            writer.WriteStringValue(fault.Actor);
            writer.WriteEndElement();
        }

        if (fault.Details.Count > 0)
        {
            writer.WriteStartElement(names.Detail, names.Namespace);
            WriteDetails(writer, fault.Details);
            writer.WriteEndElement();
        }
    }

    /// <summary>Writes <c>Value</c> and the nested <c>Subcode</c>s of a SOAP 1.2 code (the writer is inside <c>Code</c> or <c>Subcode</c>).</summary>
    private static void WriteCode12(Utf8XmlWriter writer, SoapFaultCode code, SoapWriteNames names)
    {
        writer.WriteStartElement(names.Value, names.Namespace);
        writer.WriteStringValue(GetQualifiedCode(writer, code, names));
        writer.WriteEndElement();

        if (code.Subcode is { } subcode)
        {
            writer.WriteStartElement(names.Subcode, names.Namespace);
            WriteCode12(writer, subcode, names);
            writer.WriteEndElement();
        }
    }

    /// <summary>The QName text of a code, declaring its namespace on the current element when needed.</summary>
    private static string GetQualifiedCode(Utf8XmlWriter writer, SoapFaultCode code, SoapWriteNames names)
    {
        if (code.Namespace is null)
        {
            return names.Prefix + ":" + (names.Version == SoapVersion.Soap11 ? code.GetSoap11Name() : code.Name);
        }

        if (code.Namespace.Length == 0)
        {
            return code.Name;
        }

        string? prefix = writer.GetOrDeclarePrefix(code.Namespace, "c");
        return string.IsNullOrEmpty(prefix) ? code.Name : prefix + ":" + code.Name;
    }

    private static void WriteDetails(Utf8XmlWriter writer, IList<XmlElementNode> details)
    {
        foreach (XmlElementNode detail in details)
        {
            detail.WriteTo(writer);
        }
    }
}
