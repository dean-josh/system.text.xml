using System.Diagnostics.CodeAnalysis;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// Creates the converters of <see cref="SoapEnvelope{TBody}"/> and <see cref="SoapFault"/>, so envelopes and faults can be
/// members of other types. Both types name it in their <see cref="XmlConverterAttribute"/>, with the default
/// <see cref="SoapSerializerOptions"/>; add an instance to <see cref="XmlSerializerOptions.Converters"/> to use other SOAP
/// options (for example <see cref="SoapSerializerOptions.KnownHeaders"/>).
/// </summary>
/// <remarks>
/// The envelope converter is created with <c>MakeGenericType</c>. For Native AOT, add a
/// <see cref="SoapEnvelopeConverter{TBody}"/> for each body type to <see cref="XmlSerializerOptions.Converters"/> instead.
/// </remarks>
public sealed class SoapConverterFactory : XmlConverterFactory
{
    private readonly SoapSerializerOptions _options;
    private SoapFaultConverter? _faultConverter;

    /// <summary>Creates the factory with the default SOAP options.</summary>
    public SoapConverterFactory()
        : this(null)
    {
    }

    /// <summary>Creates the factory with <paramref name="options"/> (made read-only).</summary>
    public SoapConverterFactory(SoapSerializerOptions? options)
    {
        _options = options ?? SoapSerializerOptions.Default;
        _options.MakeReadOnly();
    }

    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert == typeof(SoapFault) ||
        (typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(SoapEnvelope<>));

    /// <inheritdoc />
    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "SoapEnvelopeConverter<T> is kept with SoapEnvelope<T>; documented: use SoapEnvelopeConverter<TBody> for Native AOT.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "SoapEnvelopeConverter<T> has a public constructor that is kept with the type.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Documented: use SoapEnvelopeConverter<TBody> for Native AOT.")]
    public override XmlConverter? CreateConverter(Type typeToConvert, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);

        if (typeToConvert == typeof(SoapFault))
        {
            return _faultConverter ??= new SoapFaultConverter(_options);
        }

        if (!CanConvert(typeToConvert))
        {
            return null;
        }

        Type converterType = typeof(SoapEnvelopeConverter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0]);
        return (XmlConverter)Activator.CreateInstance(converterType, _options)!;
    }
}

/// <summary>
/// Converts a <see cref="SoapEnvelope{TBody}"/>: the header blocks and the body inside the element its caller writes
/// (the <c>Envelope</c> element, or the member's element when the envelope is a member of another type).
/// </summary>
/// <remarks>
/// <para>The SOAP version is the one of the element's namespace when it is a SOAP envelope namespace; otherwise
/// <see cref="SoapEnvelope{TBody}.Version"/> or <see cref="SoapSerializerOptions.Version"/> when writing, and the namespace
/// of the <c>Header</c> / <c>Body</c> children when reading.</para>
/// <para>Envelopes are written and read part-way while streaming: a large body is flushed as it is written and read as
/// it arrives. Header blocks and faults are handled whole.</para>
/// </remarks>
/// <typeparam name="TBody">The body type.</typeparam>
public sealed class SoapEnvelopeConverter<TBody> : XmlConverter<SoapEnvelope<TBody>>
{
    private readonly SoapEnvelopeShape<TBody> _shape;

    /// <summary>Creates the converter with the default SOAP options.</summary>
    public SoapEnvelopeConverter()
        : this(null, null)
    {
    }

    /// <summary>Creates the converter with <paramref name="options"/> (made read-only).</summary>
    public SoapEnvelopeConverter(SoapSerializerOptions? options)
        : this(options, null)
    {
    }

    /// <summary>Creates the converter; the body uses <paramref name="bodyTypeInfo"/> (for example from a source-generated context).</summary>
    public SoapEnvelopeConverter(SoapSerializerOptions? options, XmlTypeInfo<TBody>? bodyTypeInfo)
    {
        options ??= SoapSerializerOptions.Default;
        options.MakeReadOnly();
        _shape = new SoapEnvelopeShape<TBody>(options, bodyTypeInfo);
    }

    /// <inheritdoc />
    public override SoapEnvelope<TBody>? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        (SoapEnvelope<TBody>?)SoapEnvelopeCodec.Read(ref reader, options, _shape);

    /// <inheritdoc />
    public override void Write(Utf8XmlWriter writer, SoapEnvelope<TBody> value, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);

        SoapEnvelopeCodec.TryWrite(writer, value, options, _shape, state: null);
    }

    internal override bool CanSuspend => true;

    internal override bool TryWriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options, XmlWriteStack state) =>
        SoapEnvelopeCodec.TryWrite(writer, value!, options, _shape, state);

    internal override bool TryReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options, XmlReadStack state, out object? value) =>
        SoapEnvelopeCodec.TryRead(ref reader, options, _shape, state, out value);
}

/// <summary>Converts a message contract (<see cref="SoapHeaderAttribute"/> / <see cref="SoapBodyAttribute"/> members) as the content of an envelope.</summary>
internal sealed class SoapMessageConverter<TMessage> : XmlConverter<TMessage>
{
    private readonly SoapMessageShape _shape;

    public SoapMessageConverter(SoapSerializerOptions options, SoapMessageContract contract, SoapHeaderCollection? headers = null) =>
        _shape = new SoapMessageShape(options, contract, headers);

    public override TMessage? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        (TMessage?)SoapEnvelopeCodec.Read(ref reader, options, _shape);

    public override void Write(Utf8XmlWriter writer, TMessage value, XmlSerializerOptions options) =>
        SoapEnvelopeCodec.TryWrite(writer, value!, options, _shape, state: null);

    internal override bool CanSuspend => true;

    internal override bool TryWriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options, XmlWriteStack state) =>
        SoapEnvelopeCodec.TryWrite(writer, value!, options, _shape, state);

    internal override bool TryReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options, XmlReadStack state, out object? value) =>
        SoapEnvelopeCodec.TryRead(ref reader, options, _shape, state, out value);
}

// ====================================================================== shared envelope logic

/// <summary>The kind of body being written.</summary>
internal enum SoapBodyKind
{
    Empty,
    Fault,
    Raw,
    Value,

    /// <summary>The body parts of a message contract with WCF's layout (optionally wrapped).</summary>
    Parts,
}

/// <summary>The body of an envelope being written.</summary>
internal readonly struct SoapBodyValue(SoapBodyKind kind, object? value, XmlTypeInfo? contract = null, string? localName = null, string? namespaceUri = null)
{
    public SoapBodyKind Kind { get; } = kind;
    public object? Value { get; } = value;
    public XmlTypeInfo? Contract { get; } = contract;
    public string? LocalName { get; } = localName;
    public string? Namespace { get; } = namespaceUri;

    public static SoapBodyValue Empty => new(SoapBodyKind.Empty, null);
}

/// <summary>What an envelope converter writes and reads: an envelope with header blocks, or a message contract.</summary>
internal abstract class SoapEnvelopeShape(SoapSerializerOptions options)
{
    public SoapSerializerOptions Options { get; } = options;

    /// <summary>The version the value asks for, or null.</summary>
    public abstract SoapVersion? GetVersion(object value);

    /// <summary>Writes the <c>Header</c> element (when there are header blocks).</summary>
    public abstract void WriteHeaders(Utf8XmlWriter writer, object value, SoapWriteNames names, XmlSerializerOptions contentOptions);

    public abstract SoapBodyValue GetBody(object value, XmlSerializerOptions contentOptions);

    public abstract SoapReadTarget CreateTarget(XmlSerializerOptions contentOptions);

    /// <summary>Writes the body parts of a <see cref="SoapBodyKind.Parts"/> body.</summary>
    public virtual void WriteParts(Utf8XmlWriter writer, object value) => throw new InvalidOperationException("The envelope has no body parts.");
}

internal sealed class SoapEnvelopeShape<TBody>(SoapSerializerOptions options, XmlTypeInfo<TBody>? bodyTypeInfo) : SoapEnvelopeShape(options)
{
    public override SoapVersion? GetVersion(object value) => ((SoapEnvelope<TBody>)value).Version;

    public override void WriteHeaders(Utf8XmlWriter writer, object value, SoapWriteNames names, XmlSerializerOptions contentOptions) =>
        SoapEnvelopeCodec.WriteHeaders(writer, ((SoapEnvelope<TBody>)value).Headers, names, contentOptions);

    public override SoapBodyValue GetBody(object value, XmlSerializerOptions contentOptions) => ((SoapEnvelope<TBody>)value).Body switch
    {
        null => SoapBodyValue.Empty,
        SoapFault fault => new SoapBodyValue(SoapBodyKind.Fault, fault),
        XmlElementNode element => new SoapBodyValue(SoapBodyKind.Raw, element),
        { } body => new SoapBodyValue(SoapBodyKind.Value, body, bodyTypeInfo ?? SoapContracts.GetTypeInfo<TBody>(contentOptions)),
    };

    public override SoapReadTarget CreateTarget(XmlSerializerOptions contentOptions) =>
        new SoapEnvelopeTarget<TBody>(bodyTypeInfo, Options, contentOptions);
}

/// <summary>A message contract envelope; <paramref name="headers"/> are the caller's extra blocks (written first; on reading, filled with the blocks that are not members).</summary>
internal sealed class SoapMessageShape(SoapSerializerOptions options, SoapMessageContract contract, SoapHeaderCollection? headers = null) : SoapEnvelopeShape(options)
{
    public override SoapVersion? GetVersion(object value) => null;

    public override void WriteHeaders(Utf8XmlWriter writer, object value, SoapWriteNames names, XmlSerializerOptions contentOptions) =>
        SoapEnvelopeCodec.WriteMessageHeaders(writer, value, contract, names, contentOptions, headers);

    public override SoapBodyValue GetBody(object value, XmlSerializerOptions contentOptions)
    {
        if (contract.Parts is not null)
        {
            return new SoapBodyValue(SoapBodyKind.Parts, value);
        }

        if (contract.Body is not { } body || SoapEnvelopeCodec.GetMemberValue(body, value) is not { } bodyValue)
        {
            return SoapBodyValue.Empty;
        }

        switch (bodyValue)
        {
            case SoapFault fault:
                return new SoapBodyValue(SoapBodyKind.Fault, fault);
            case XmlElementNode element:
                SoapEnvelopeCodec.CheckMemberElementName(body, element);
                return new SoapBodyValue(SoapBodyKind.Raw, element);
            default:
                return body.HasNameOverride
                    ? new SoapBodyValue(SoapBodyKind.Value, bodyValue, body.ContentType, body.LocalName, body.Namespace)
                    : new SoapBodyValue(SoapBodyKind.Value, bodyValue, body.ContentType);
        }
    }

    public override SoapReadTarget CreateTarget(XmlSerializerOptions contentOptions)
    {
        Func<object> create = contract.TypeInfo.CreateObject
            ?? throw new InvalidOperationException($"The message contract type '{contract.TypeInfo.Type}' needs a parameterless constructor to be read.");
        return new SoapMessageTarget(create(), contract, Options, contentOptions, headers);
    }

    public override void WriteParts(Utf8XmlWriter writer, object value) => SoapEnvelopeCodec.WriteMessageParts(writer, value, contract);
}

/// <summary>The progress of an envelope being read part-way (kept in <see cref="XmlReadFrame.Scratch"/>).</summary>
internal sealed class SoapReadProgress(SoapReadTarget target)
{
    public const int InEnvelope = 0;
    public const int InHeader = 1;
    public const int InBody = 2;
    public const int AfterBodyElement = 3;

    public SoapReadTarget Target { get; } = target;

    public int Phase;

    public bool VersionKnown;

    public bool SawBody;
}

/// <summary>
/// Writes and reads the content of an envelope element (the caller owns the element itself): <c>Header</c> with its
/// blocks, then <c>Body</c>. With an <see cref="XmlWriteStack"/> / <see cref="XmlReadStack"/> the body is written and read
/// part-way, as the object and collection converters do.
/// </summary>
internal static partial class SoapEnvelopeCodec
{
    // ------------------------------------------------------------------ write

    /// <summary>Writes the envelope content; with <paramref name="state"/>, returns false when it stopped for a flush.</summary>
    public static bool TryWrite(Utf8XmlWriter writer, object value, XmlSerializerOptions options, SoapEnvelopeShape shape, XmlWriteStack? state)
    {
        XmlWriteFrame? frame = state?.Push();
        SoapWriteNames names;
        if (frame is null || !frame.Started)
        {
            XmlConverter.CheckDepth(writer, options);
            SoapVersion version = ResolveVersion(writer, shape.GetVersion(value), shape.Options);
            names = SoapWriteNames.For(writer, version, shape.Options.EnvelopePrefix);
            shape.WriteHeaders(writer, value, names, options);
            writer.WriteStartElement(names.Body, names.Namespace);
            if (frame is not null)
            {
                frame.Started = true;
                frame.Value = value;
                frame.Source = names; // not an IAsyncDisposable: only kept for the next passes
            }
        }
        else
        {
            value = frame.Value!;
            names = (SoapWriteNames)frame.Source!;
        }

        SoapBodyValue body = shape.GetBody(value, options);
        if (frame is not null && !frame.ChildOpen && body.Kind != SoapBodyKind.Empty && state!.ShouldFlush)
        {
            state.Suspend(); // the headers are flushed before the body starts
            return false;
        }

        switch (body.Kind)
        {
            case SoapBodyKind.Fault:
                writer.WriteStartElement(names.Fault, names.Namespace);
                SoapFaultConverter.Get(options).WriteAsObject(writer, body.Value, options);
                writer.WriteEndElement();
                break;
            case SoapBodyKind.Raw:
                ((XmlElementNode)body.Value!).WriteTo(writer);
                break;
            case SoapBodyKind.Parts:
                shape.WriteParts(writer, body.Value!); // written whole: parts are usually small
                break;
            case SoapBodyKind.Value:
                if (frame is null)
                {
                    SoapContent.WriteElement(writer, body.Value, body.Contract!, body.LocalName, body.Namespace, attributes: null);
                }
                else if (!SoapContent.TryWriteElement(writer, body.Value, body.Contract!, body.LocalName, body.Namespace, state!, frame))
                {
                    state!.Suspend();
                    return false;
                }

                break;
        }

        writer.WriteEndElement(); // Body
        state?.Pop();
        return true;
    }

    /// <summary>
    /// The version of the envelope being written: the one of the element's namespace when it is an envelope namespace
    /// (it must agree with the version asked for), otherwise the one asked for or the options' version.
    /// </summary>
    private static SoapVersion ResolveVersion(Utf8XmlWriter writer, SoapVersion? requested, SoapSerializerOptions options)
    {
        if (SoapNamespaces.TryGetVersion(writer.CurrentNamespace, out SoapVersion own))
        {
            if (requested is { } version && version != own)
            {
                throw new InvalidOperationException(
                    $"The envelope's Version is {version}, but its element is in the {own} envelope namespace '{SoapNamespaces.GetEnvelopeNamespace(own)}'.");
            }

            return own;
        }

        return requested ?? options.Version;
    }

    // ------------------------------------------------------------------ read

    /// <summary>Reads a complete envelope element (the reader is on its start tag and is left on its end tag).</summary>
    public static object? Read(ref Utf8XmlReader reader, XmlSerializerOptions options, SoapEnvelopeShape shape)
    {
        if (!TryRead(ref reader, options, shape, new XmlReadStack(), out object? value))
        {
            throw new XmlException("Unexpected end of data: the SOAP envelope is not complete.");
        }

        return value;
    }

    /// <summary>
    /// Reads the envelope from where it stopped (the reader is on its start tag the first time). Returns false when the
    /// input ended first: its frame is kept in <paramref name="state"/>, and the call continues once there is more input.
    /// Header blocks, faults and raw bodies are read once complete; the body value is read part-way when its converter can.
    /// </summary>
    public static bool TryRead(ref Utf8XmlReader reader, XmlSerializerOptions options, SoapEnvelopeShape shape, XmlReadStack state, out object? value)
    {
        value = null;
        XmlReadFrame frame = state.Push();
        SoapReadProgress progress;
        if (!frame.Started)
        {
            if (reader.IsNil() || XmlConverter.IsReferenceElement(ref reader))
            {
                // Read once complete, as the object converter does (nil and references have no content to stream).
                state.Pop();
                return false;
            }

            frame.Started = true;
            progress = new SoapReadProgress(shape.CreateTarget(options));
            if (TryGetVersion(ref reader, out SoapVersion version))
            {
                progress.Target.Version = version;
                progress.VersionKnown = true;
            }

            frame.Scratch = progress;
        }
        else
        {
            progress = (SoapReadProgress)frame.Scratch!;
        }

        SoapReadTarget target = progress.Target;
        if (frame.ChildConverter is not null)
        {
            // Continue the body value that stopped.
            XmlTypeInfo contract = frame.TypeInfo!;
            try
            {
                if (!frame.ChildConverter.TryReadAsObject(ref reader, frame.ChildType!, contract.Options, state, out object? bodyValue))
                {
                    state.Suspend();
                    return false;
                }

                target.SetBody(bodyValue);
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, contract.Type, contract.ElementName);
            }

            frame.ClearChild();
            frame.TypeInfo = null;
            progress.Phase = SoapReadProgress.AfterBodyElement;
        }

        while (true)
        {
            Utf8XmlReader.Checkpoint checkpoint = reader.GetCheckpoint();
            if (!reader.Read())
            {
                state.Suspend();
                return false;
            }

            if (reader.TokenType == XmlTokenType.StartElement)
            {
                if (!TryReadChild(ref reader, options, progress, state, frame, checkpoint))
                {
                    state.Suspend();
                    return false;
                }
            }
            else if (reader.TokenType == XmlTokenType.EndElement)
            {
                if (progress.Phase != SoapReadProgress.InEnvelope)
                {
                    progress.Phase = SoapReadProgress.InEnvelope; // </Header> or </Body>
                    continue;
                }

                if (!progress.SawBody)
                {
                    throw new XmlException("The SOAP envelope has no Body.");
                }

                value = target.GetResult();
                state.Pop();
                return true;
            }
        }
    }

    /// <summary>Handles a child element by phase; false when it must be read again once more input has arrived.</summary>
    private static bool TryReadChild(
        ref Utf8XmlReader reader, XmlSerializerOptions options, SoapReadProgress progress, XmlReadStack state, XmlReadFrame frame, in Utf8XmlReader.Checkpoint checkpoint)
    {
        SoapReadTarget target = progress.Target;
        switch (progress.Phase)
        {
            case SoapReadProgress.InEnvelope:
                if (!progress.SawBody && IsEnvelopeChild(ref reader, progress))
                {
                    if (reader.LocalNameEquals(SoapNames.Header))
                    {
                        progress.Phase = SoapReadProgress.InHeader;
                        return true;
                    }

                    if (reader.LocalNameEquals(SoapNames.Body))
                    {
                        progress.Phase = SoapReadProgress.InBody;
                        progress.SawBody = true;
                        return true;
                    }
                }

                return TrySkip(ref reader, checkpoint); // other elements, and elements after the body (allowed by SOAP 1.1)

            case SoapReadProgress.InHeader:
                if (!reader.TryEnterCompleteElement(out XmlElementScope headerScope))
                {
                    reader.Restore(checkpoint);
                    return false;
                }

                target.ReadHeader(ref reader, ReadHeaderInfo(ref reader, target.Version));
                reader.ExitCompleteElement(headerScope);
                return true;

            case SoapReadProgress.InBody:
                if (!TryReadBodyElement(ref reader, options, target, state, frame, checkpoint))
                {
                    return false;
                }

                // Unwrapped body parts are siblings: the body may have more than one element.
                progress.Phase = target.ReadsBodyParts && !target.HasWrapper ? SoapReadProgress.InBody : SoapReadProgress.AfterBodyElement;
                return true;

            default:
                return TrySkip(ref reader, checkpoint); // document/literal bodies have a single element
        }
    }

    /// <summary>Whether the element is in the envelope namespace (the first <c>Header</c> or <c>Body</c> sets the version when the envelope element did not).</summary>
    private static bool IsEnvelopeChild(ref Utf8XmlReader reader, SoapReadProgress progress)
    {
        if (progress.VersionKnown)
        {
            return reader.NamespaceUriEquals(SoapNames.EnvelopeNamespace(progress.Target.Version));
        }

        if (TryGetVersion(ref reader, out SoapVersion version) &&
            (reader.LocalNameEquals(SoapNames.Header) || reader.LocalNameEquals(SoapNames.Body)))
        {
            progress.Target.Version = version;
            progress.VersionKnown = true;
            return true;
        }

        return false;
    }

    private static bool TryReadBodyElement(
        ref Utf8XmlReader reader, XmlSerializerOptions options, SoapReadTarget target, XmlReadStack state, XmlReadFrame frame, in Utf8XmlReader.Checkpoint checkpoint)
    {
        bool isFault = reader.LocalNameEquals(SoapNames.Fault) && reader.NamespaceUriEquals(SoapNames.EnvelopeNamespace(target.Version));
        XmlTypeInfo? contract = null;
        SoapBodyReadKind kind = isFault ? SoapBodyReadKind.Raw : target.GetBodyRead(ref reader, out contract);
        if (kind == SoapBodyReadKind.Skip)
        {
            return TrySkip(ref reader, checkpoint);
        }

        if (reader.TryEnterCompleteElement(out XmlElementScope scope))
        {
            if (kind == SoapBodyReadKind.Parts)
            {
                target.ReadBodyParts(ref reader);
            }
            else if (isFault)
            {
                object? fault = SoapFaultConverter.Get(options).ReadAsObject(ref reader, typeof(SoapFault), options);
                target.ReadFault(fault as SoapFault ?? new SoapFault());
            }
            else if (kind == SoapBodyReadKind.Raw)
            {
                target.SetBody(SoapContent.ParseElement(ref reader));
            }
            else
            {
                target.SetBody(SoapContent.ReadValue(ref reader, contract!));
            }

            reader.ExitCompleteElement(scope);
            return true;
        }

        // Faults, raw bodies and body parts are read once complete.
        if (kind != SoapBodyReadKind.Value || isFault || !contract!.Converter.CanSuspendFor(contract.Options))
        {
            reader.Restore(checkpoint); // read once complete
            return false;
        }

        frame.ChildConverter = contract.Converter;
        frame.ChildType = contract.Type;
        frame.TypeInfo = contract;
        try
        {
            if (!contract.Converter.TryReadAsObject(ref reader, contract.Type, contract.Options, state, out object? bodyValue))
            {
                if (!state.ChildSuspended)
                {
                    frame.ClearChild();
                    frame.TypeInfo = null;
                    reader.Restore(checkpoint);
                }

                return false;
            }

            target.SetBody(bodyValue);
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.WrapException(ex, contract.Type, contract.ElementName);
        }

        frame.ClearChild();
        frame.TypeInfo = null;
        return true;
    }

    /// <summary>Skips the element the reader is on when it is complete; otherwise goes back before it.</summary>
    private static bool TrySkip(ref Utf8XmlReader reader, in Utf8XmlReader.Checkpoint checkpoint)
    {
        if (reader.TrySkip())
        {
            return true;
        }

        reader.Restore(checkpoint);
        return false;
    }
}

/// <summary>Header and body content: values written and read with their contracts, inside the envelope's document.</summary>
internal static class SoapContent
{
    /// <summary>
    /// Writes <paramref name="value"/> as an element: the contract's root name and namespace (no namespace when it has
    /// none, rather than the parent's), or <paramref name="localName"/> in <paramref name="namespaceUri"/>. Null is written
    /// as <c>xsi:nil</c>.
    /// </summary>
    public static void WriteElement(Utf8XmlWriter writer, object? value, XmlTypeInfo typeInfo, string? localName, string? namespaceUri, SoapHeaderAttributes? attributes)
    {
        string segment = WriteStartElement(writer, typeInfo, localName, namespaceUri);
        attributes?.Write(writer);
        if (value is null)
        {
            XmlConverter.WriteNil(writer);
        }
        else
        {
            try
            {
                typeInfo.Converter.WriteAsObject(writer, value, typeInfo.Options);
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, typeInfo.Type, segment);
            }
        }

        writer.WriteEndElement();
    }

    /// <summary>
    /// Writes <paramref name="value"/> with <paramref name="converter"/> as the element <paramref name="name"/> (a prefix may
    /// be given as <c>p:name</c>) in <paramref name="namespaceUri"/>: no contract is needed. Null is written as <c>xsi:nil</c>.
    /// </summary>
    public static void WriteElement(
        Utf8XmlWriter writer, object? value, Type type, XmlConverter converter, XmlSerializerOptions options, string name, string namespaceUri, SoapHeaderAttributes? attributes)
    {
        XmlConverter.WriteStartElement(writer, XmlEncodedName.Create(name), namespaceUri);
        attributes?.Write(writer);
        if (value is null)
        {
            XmlConverter.WriteNil(writer);
        }
        else
        {
            try
            {
                converter.WriteAsObject(writer, value, options);
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, type, name);
            }
        }

        writer.WriteEndElement();
    }

    /// <summary>
    /// Writes (or continues) an element like <see cref="WriteElement(Utf8XmlWriter, object?, XmlTypeInfo, string?, string?, SoapHeaderAttributes?)"/>, part-way when its converter can: false when it
    /// stopped for a flush (the element is left open, recorded in <paramref name="frame"/>).
    /// </summary>
    public static bool TryWriteElement(
        Utf8XmlWriter writer, object? value, XmlTypeInfo typeInfo, string? localName, string? namespaceUri, XmlWriteStack state, XmlWriteFrame frame)
    {
        string segment = localName ?? typeInfo.ElementName;
        if (!frame.ChildOpen)
        {
            WriteStartElement(writer, typeInfo, localName, namespaceUri);
            XmlConverter converter = typeInfo.Converter;
            if (value is null || !converter.CanSuspendFor(typeInfo.Options))
            {
                if (value is null)
                {
                    XmlConverter.WriteNil(writer);
                }
                else
                {
                    try
                    {
                        converter.WriteAsObject(writer, value, typeInfo.Options);
                    }
                    catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
                    {
                        throw XmlSerializer.WrapException(ex, typeInfo.Type, segment);
                    }
                }

                writer.WriteEndElement();
                return true;
            }

            frame.ChildOpen = true;
            frame.ChildValue = value;
            frame.ChildConverter = converter;
        }

        try
        {
            if (!frame.ChildConverter!.TryWriteAsObject(writer, frame.ChildValue, typeInfo.Options, state))
            {
                return false;
            }
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.WrapException(ex, typeInfo.Type, segment);
        }

        writer.WriteEndElement();
        frame.ClearChild();
        return true;
    }

    private static string WriteStartElement(Utf8XmlWriter writer, XmlTypeInfo typeInfo, string? localName, string? namespaceUri)
    {
        if (localName is null)
        {
            // A contract without a namespace is in no namespace here (not the parent's, e.g. soap:Body's).
            XmlConverter.WriteStartElement(writer, typeInfo.EncodedElementName, typeInfo.Namespace ?? string.Empty);
            return typeInfo.ElementName;
        }

        XmlConverter.WriteStartElement(writer, XmlEncodedName.Create(localName), namespaceUri ?? string.Empty);
        return localName;
    }

    /// <summary>Reads the element the reader is on (complete; left on its end tag) as a value of the contract's type.</summary>
    public static object? ReadValue(ref Utf8XmlReader reader, XmlTypeInfo typeInfo)
    {
        string segment = reader.GetName();
        try
        {
            return typeInfo.Converter.ReadAsObject(ref reader, typeInfo.Type, typeInfo.Options);
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.AttachLineInfo(XmlSerializer.WrapException(ex, typeInfo.Type, segment), ref reader);
        }
    }

    /// <summary>Reads the element the reader is on (complete; left on its end tag) with <paramref name="converter"/> (no contract needed).</summary>
    public static object? ReadValue(ref Utf8XmlReader reader, Type type, XmlConverter converter, XmlSerializerOptions options)
    {
        string segment = reader.GetName();
        try
        {
            return converter.ReadAsObject(ref reader, type, options);
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.AttachLineInfo(XmlSerializer.WrapException(ex, type, segment), ref reader);
        }
    }

    /// <summary>The prefix of the element the reader is on ("" for none).</summary>
    public static string GetPrefix(ref Utf8XmlReader reader)
    {
        string name = reader.GetName();
        int colon = name.IndexOf(':');
        return colon < 0 ? string.Empty : name.Substring(0, colon);
    }

    /// <summary>
    /// Parses the element the reader is on (left on its end tag) as XML. <see cref="XmlNode.Parse(ref Utf8XmlReader)"/>
    /// copies the declarations in scope onto it; envelope namespace declarations are dropped unless the element uses their
    /// prefix (for example in <c>soap:mustUnderstand</c>), so writing it into another envelope does not carry them along.
    /// </summary>
    public static XmlElementNode ParseElement(ref Utf8XmlReader reader)
    {
        XmlElementNode element = XmlNode.Parse(ref reader);
        System.Collections.Generic.List<string>? unused = null;
        foreach (System.Collections.Generic.KeyValuePair<string, string> attribute in element.Attributes)
        {
            if (attribute.Value is SoapNamespaces.Soap11Envelope or SoapNamespaces.Soap12Envelope &&
                attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal) &&
                !UsesPrefix(element, attribute.Key.Substring("xmlns:".Length)))
            {
                (unused ??= new System.Collections.Generic.List<string>()).Add(attribute.Key);
            }
        }

        if (unused is not null)
        {
            foreach (string name in unused)
            {
                element.Attributes.Remove(name);
            }
        }

        return element;
    }

    /// <summary>Whether the element or a descendant uses <paramref name="prefix"/> in an element or attribute name.</summary>
    public static bool UsesPrefix(XmlElementNode element, string prefix)
    {
        if (element.Prefix == prefix)
        {
            return true;
        }

        foreach (System.Collections.Generic.KeyValuePair<string, string> attribute in element.Attributes)
        {
            if (attribute.Key.Length > prefix.Length && attribute.Key[prefix.Length] == ':' &&
                attribute.Key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        foreach (XmlElementNode child in element.Elements())
        {
            if (UsesPrefix(child, prefix))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks the element the reader is on against the contract's root name and namespace (any namespace with
    /// <see cref="XmlSerializerOptions.IgnoreNamespacesOnRead"/>), as the serializer checks a document's root.
    /// </summary>
    public static void CheckRootName(ref Utf8XmlReader reader, XmlTypeInfo typeInfo)
    {
        string expectedLocalName = SoapContracts.LocalName(typeInfo);
        string expectedNamespace = typeInfo.Namespace ?? string.Empty;
        if (!reader.LocalNameEquals(expectedLocalName) || (!typeInfo.Options.IgnoreNamespacesOnRead && !reader.NamespaceUriEquals(expectedNamespace)))
        {
            throw XmlSerializer.AttachLineInfo(
                new XmlException(
                    $"<{reader.GetLocalName()} xmlns='{reader.GetNamespaceUri()}'> was not expected. The body element for type '{typeInfo.Type}' must be <{expectedLocalName} xmlns='{expectedNamespace}'>."),
                ref reader);
        }
    }
}
