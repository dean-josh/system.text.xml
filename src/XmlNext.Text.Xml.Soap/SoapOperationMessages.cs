using System.Collections.Generic;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// The body of a request or reply made of an operation's parameters, as WCF's XmlSerializer format writes it: a wrapper
/// element named after the operation (<c>{Name}</c>, or <c>{Name}Response</c> for the reply) in the contract's namespace,
/// whose children are the parts: the request's In and <c>ref</c> parameters; the reply's return value, then its
/// <c>ref</c> and <c>out</c> parameters. Document style puts the parts in the contract's namespace; RPC style in none.
/// </summary>
internal sealed class SoapOperationBody
{
    private SoapOperationBody(string wrapperName, string wrapperNamespace, SoapOperationPart[] parts, int parameterCount)
    {
        ParameterCount = parameterCount;
        WrapperName = wrapperName;
        WrapperNamespace = wrapperNamespace;
        Parts = parts;
    }

    public string WrapperName { get; }

    public string WrapperNamespace { get; }

    public SoapOperationPart[] Parts { get; }

    /// <summary>The number of parameters of the operation (the length of <see cref="SoapOperationValues.Parameters"/>).</summary>
    public int ParameterCount { get; }

    public static SoapOperationBody Create(SoapOperation operation, bool reply, XmlSerializerOptions options)
    {
        string ns = operation.Namespace;
        string partNamespace = operation.Style == SoapOperationStyle.Rpc ? string.Empty : ns;
        Type declaringType = operation.Contract?.ContractType ?? typeof(object);
        var parts = new List<SoapOperationPart>();
        if (reply && operation.ReturnParameter is { } result)
        {
            parts.Add(CreatePart(options, declaringType, result, SoapOperationPart.ReturnSlot, partNamespace));
        }

        for (int i = 0; i < operation.Parameters.Count; i++)
        {
            SoapParameter parameter = operation.Parameters[i];
            if (reply ? parameter.IsInReply : parameter.IsInRequest)
            {
                parts.Add(CreatePart(options, declaringType, parameter, i, partNamespace));
            }
        }

        return new SoapOperationBody(reply ? operation.Name + "Response" : operation.Name, ns, parts.ToArray(), operation.Parameters.Count);
    }

    private static SoapOperationPart CreatePart(XmlSerializerOptions options, Type declaringType, SoapParameter parameter, int slot, string ns)
    {
        // WCF (XmlSerializerOperationBehavior) does not apply attributes of parameters: none are given.
        return new SoapOperationPart(slot, XmlMemberElementMapping.CreateForParameter(options, declaringType, parameter.Type, parameter.Name, [], parameter.Name, ns));
    }
}

/// <summary>A part of an operation's body: a parameter (by its position in the method) or the return value.</summary>
internal sealed class SoapOperationPart(int slot, XmlMemberElementMapping mapping)
{
    public const int ReturnSlot = -1;

    /// <summary>The parameter's position, or <see cref="ReturnSlot"/>.</summary>
    public int Slot { get; } = slot;

    public XmlMemberElementMapping Mapping { get; } = mapping;

    public object? GetValue(SoapOperationValues values) => Slot == ReturnSlot ? values.Result : values.Parameters[Slot];

    public void SetValue(SoapOperationValues values, object? value)
    {
        if (Slot == ReturnSlot)
        {
            values.Result = value;
        }
        else
        {
            values.Parameters[Slot] = value;
        }
    }
}

/// <summary>The values of an operation's request or reply: the parameters (in method order) and the return value.</summary>
internal sealed class SoapOperationValues(object?[] parameters, object? result)
{
    public object?[] Parameters { get; } = parameters;

    public object? Result { get; set; } = result;
}

/// <summary>
/// An envelope whose body is an operation's request or reply made of its parameters; its header blocks are the caller's
/// (<paramref name="headers"/>: written, and on reading filled with the blocks received).
/// </summary>
internal sealed class SoapOperationShape(SoapSerializerOptions options, SoapOperationBody body, SoapHeaderCollection? headers = null) : SoapEnvelopeShape(options)
{
    public override SoapVersion? GetVersion(object value) => null;

    public override void WriteHeaders(Utf8XmlWriter writer, object value, SoapWriteNames names, XmlSerializerOptions contentOptions)
    {
        if (headers is not null)
        {
            SoapEnvelopeCodec.WriteHeaders(writer, headers, names, contentOptions);
        }
    }

    public override SoapBodyValue GetBody(object value, XmlSerializerOptions contentOptions) => new(SoapBodyKind.Parts, value);

    public override void WriteParts(Utf8XmlWriter writer, object value)
    {
        var values = (SoapOperationValues)value;
        XmlConverter.WriteStartElement(writer, XmlEncodedName.Create(body.WrapperName), body.WrapperNamespace);
        foreach (SoapOperationPart part in body.Parts)
        {
            part.Mapping.Write(writer, part.GetValue(values)); // XmlSerializer's rules decide whether a null part is written
        }

        writer.WriteEndElement();
    }

    public override SoapReadTarget CreateTarget(XmlSerializerOptions contentOptions) => new SoapOperationTarget(body, Options, contentOptions, headers);
}

/// <summary>Reads a request or reply made of an operation's parameters into <see cref="SoapOperationValues"/>.</summary>
internal sealed class SoapOperationTarget(SoapOperationBody body, SoapSerializerOptions options, XmlSerializerOptions contentOptions, SoapHeaderCollection? captured = null) : SoapReadTarget
{
    private readonly SoapOperationValues _values = new(new object?[body.ParameterCount], null);
    private readonly bool[] _assigned = new bool[body.Parts.Length];
    private object?[]? _inline; // the item buffers of inline collection parts

    public override void ReadHeader(ref Utf8XmlReader reader, SoapHeaderInfo info)
    {
        // As a message contract without header members: mustUnderstand headers fault unless understood.
        SoapEnvelopeCodec.ReadOtherHeader(ref reader, info, Version, options, contentOptions, captured);
    }

    public override SoapBodyReadKind GetBodyRead(ref Utf8XmlReader reader, out XmlTypeInfo? contract)
    {
        contract = null;
        if (!reader.LocalNameEquals(body.WrapperName) || !reader.NamespaceUriEquals(body.WrapperNamespace))
        {
            throw new XmlException(
                $"<{reader.GetLocalName()} xmlns='{reader.GetNamespaceUri()}'> was not expected. The body must be <{body.WrapperName} xmlns='{body.WrapperNamespace}'>.");
        }

        return SoapBodyReadKind.Parts;
    }

    public override void SetBody(object? value) => throw new InvalidOperationException("The body is read as parts.");

    public override bool ReadsBodyParts => true;

    public override bool HasWrapper => true;

    public override void ReadBodyParts(ref Utf8XmlReader reader)
    {
        // The wrapper's children: each part read whole (left on its end tag), so the first end tag is the wrapper's.
        while (reader.Read() && reader.TokenType != XmlTokenType.EndElement)
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                ReadPart(ref reader);
            }
        }
    }

    /// <summary>Reads the part the reader is on; elements that are not parts are skipped, as WCF ignores them.</summary>
    private void ReadPart(ref Utf8XmlReader reader)
    {
        for (int i = 0; i < body.Parts.Length; i++)
        {
            SoapOperationPart part = body.Parts[i];
            if (!part.Mapping.Matches(ref reader))
            {
                continue;
            }

            if (part.Mapping.IsInline)
            {
                _inline ??= new object?[body.Parts.Length];
                part.Mapping.AddItem(_inline[i] ??= part.Mapping.CreateBuffer(), part.Mapping.Read(ref reader));
                return;
            }

            if (_assigned[i])
            {
                if (!contentOptions.AllowDuplicateElements)
                {
                    throw new XmlException(
                        $"The part '{{{reader.GetNamespaceUri()}}}{reader.GetLocalName()}' is a duplicate: it was already read.");
                }

                reader.Skip();
                return;
            }

            _assigned[i] = true;
            part.SetValue(_values, part.Mapping.Read(ref reader));
            return;
        }

        reader.Skip();
    }

    public override object GetResult()
    {
        for (int i = 0; i < body.Parts.Length; i++)
        {
            SoapOperationPart part = body.Parts[i];
            if (_inline?[i] is { } buffer)
            {
                part.SetValue(_values, part.Mapping.Complete(buffer));
            }
            else if (!_assigned[i] && part.Mapping.MissingValue is { } missing)
            {
                part.SetValue(_values, missing); // a missing value-type part is its default, as the method receives it
            }
        }

        return _values;
    }
}

/// <summary>Writes and reads an operation's request or reply envelope (<see cref="SoapOperationValues"/>).</summary>
internal sealed class SoapOperationConverter(SoapSerializerOptions options, SoapOperationBody body, SoapHeaderCollection? headers = null) : XmlConverter<object>
{
    private readonly SoapOperationShape _shape = new(options, body, headers);

    public override object? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        SoapEnvelopeCodec.Read(ref reader, options, _shape);

    public override void Write(Utf8XmlWriter writer, object value, XmlSerializerOptions options) =>
        SoapEnvelopeCodec.TryWrite(writer, value, options, _shape, state: null);

    internal override bool CanSuspend => true;

    internal override bool TryWriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options, XmlWriteStack state) =>
        SoapEnvelopeCodec.TryWrite(writer, value!, options, _shape, state);

    internal override bool TryReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options, XmlReadStack state, out object? value) =>
        SoapEnvelopeCodec.TryRead(ref reader, options, _shape, state, out value);
}
