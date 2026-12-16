using System.Collections.Concurrent;
using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Soap;

/// <summary>Qualified envelope names for one prefix and version, encoded once.</summary>
internal sealed class SoapWriteNames
{
    private static readonly ConcurrentDictionary<(string Prefix, SoapVersion Version), SoapWriteNames> s_cache = new();

    private SoapWriteNames(string prefix, SoapVersion version)
    {
        Prefix = prefix;
        Version = version;
        Namespace = SoapNamespaces.GetEnvelopeNamespace(version);
        Envelope = Qualified("Envelope");
        Header = Qualified("Header");
        Body = Qualified("Body");
        Fault = Qualified("Fault");
        Code = Qualified("Code");
        Value = Qualified("Value");
        Subcode = Qualified("Subcode");
        Reason = Qualified("Reason");
        Text = Qualified("Text");
        Node = Qualified("Node");
        Role = Qualified("Role");
        Detail = Qualified("Detail");
        MustUnderstand = Qualified("mustUnderstand");
        ActorOrRole = Qualified(version == SoapVersion.Soap11 ? "actor" : "role");
        Relay = Qualified("relay");
    }

    public string Prefix { get; }
    public SoapVersion Version { get; }
    public string Namespace { get; }
    public XmlEncodedName Envelope { get; }
    public XmlEncodedName Header { get; }
    public XmlEncodedName Body { get; }
    public XmlEncodedName Fault { get; }
    public XmlEncodedName Code { get; }
    public XmlEncodedName Value { get; }
    public XmlEncodedName Subcode { get; }
    public XmlEncodedName Reason { get; }
    public XmlEncodedName Text { get; }
    public XmlEncodedName Node { get; }
    public XmlEncodedName Role { get; }
    public XmlEncodedName Detail { get; }
    public XmlEncodedName MustUnderstand { get; }
    public XmlEncodedName ActorOrRole { get; }
    public XmlEncodedName Relay { get; }

    public static SoapWriteNames Get(string prefix, SoapVersion version) =>
        s_cache.GetOrAdd((prefix, version), static key => new SoapWriteNames(key.Prefix, key.Version));

    /// <summary>
    /// The names for the element being written (its start tag still open): the prefix already bound to the envelope
    /// namespace (the envelope's own), otherwise <paramref name="preferredPrefix"/>, declared on the current element.
    /// </summary>
    public static SoapWriteNames For(Utf8XmlWriter writer, SoapVersion version, string preferredPrefix)
    {
        string ns = SoapNamespaces.GetEnvelopeNamespace(version);
        string prefix = writer.LookupPrefix(ns) ?? writer.GetOrDeclarePrefix(ns, preferredPrefix) ?? preferredPrefix;
        return Get(prefix, version);
    }

    private XmlEncodedName Qualified(string localName) => XmlEncodedName.Create(Prefix + ":" + localName);
}

/// <summary>The SOAP attributes of a header block element (<c>mustUnderstand</c>, <c>actor</c> / <c>role</c>, <c>relay</c>).</summary>
internal readonly struct SoapHeaderAttributes(SoapWriteNames names, bool mustUnderstand, string? actor, bool relay)
{
    public void Write(Utf8XmlWriter writer)
    {
        if (mustUnderstand)
        {
            writer.WriteAttributeString(names.MustUnderstand, names.Version == SoapVersion.Soap11 ? "1" : "true");
        }

        if (!string.IsNullOrEmpty(actor))
        {
            writer.WriteAttributeString(names.ActorOrRole, actor);
        }

        if (relay && names.Version == SoapVersion.Soap12)
        {
            writer.WriteAttributeString(names.Relay, "true");
        }
    }
}

/// <summary>The SOAP attributes of a header block element that was read.</summary>
internal readonly struct SoapHeaderInfo(bool mustUnderstand, string? actor, bool relay)
{
    public bool MustUnderstand { get; } = mustUnderstand;
    public string? Actor { get; } = actor;
    public bool Relay { get; } = relay;

    public void ApplyTo(SoapHeaderBlock block)
    {
        block.MustUnderstand = MustUnderstand;
        block.Actor = Actor;
        block.Relay = Relay;
    }
}

/// <summary>How the body element is read (see <see cref="SoapReadTarget.GetBodyRead"/>).</summary>
internal enum SoapBodyReadKind
{
    /// <summary>Skipped (a message contract without a body member).</summary>
    Skip,

    /// <summary>Kept as XML (<see cref="XmlElementNode"/>).</summary>
    Raw,

    /// <summary>Deserialized with a contract.</summary>
    Value,

    /// <summary>Body parts (<see cref="SoapReadTarget.ReadBodyParts"/>): the wrapper element, or one unwrapped part.</summary>
    Parts,
}

/// <summary>
/// Receives the parts of an envelope while <see cref="SoapEnvelopeCodec"/> reads it: header blocks, the body and faults.
/// One instance per envelope read.
/// </summary>
internal abstract class SoapReadTarget
{
    public SoapVersion Version { get; set; }

    /// <summary>Reads a header block (the reader is on its complete start tag and must be left on its end tag).</summary>
    public abstract void ReadHeader(ref Utf8XmlReader reader, SoapHeaderInfo info);

    /// <summary>
    /// How the body element the reader is on is read: checks its name and returns the contract for
    /// <see cref="SoapBodyReadKind.Value"/>. Does not move the reader.
    /// </summary>
    public abstract SoapBodyReadKind GetBodyRead(ref Utf8XmlReader reader, out XmlTypeInfo? contract);

    /// <summary>Receives the body value (the deserialized value, or the element for <see cref="SoapBodyReadKind.Raw"/>).</summary>
    public abstract void SetBody(object? value);

    /// <summary>Receives a fault body; by default throws <see cref="SoapFaultException"/>.</summary>
    public virtual void ReadFault(SoapFault fault) => throw new SoapFaultException(fault, Version);

    /// <summary>Whether the body is read as parts (<see cref="SoapBodyReadKind.Parts"/>).</summary>
    public virtual bool ReadsBodyParts => false;

    /// <summary>Whether the body parts are inside one wrapper element (otherwise each body element is a part).</summary>
    public virtual bool HasWrapper => false;

    /// <summary>Reads the wrapper element or unwrapped part the reader is on (complete; left on its end tag).</summary>
    public virtual void ReadBodyParts(ref Utf8XmlReader reader) => throw new InvalidOperationException("The envelope has no body parts.");

    /// <summary>The envelope or message read.</summary>
    public abstract object GetResult();
}

// Envelope checks and header blocks: written and read by the converters of their values.
internal static partial class SoapEnvelopeCodec
{
    // ------------------------------------------------------------------ envelope element

    /// <summary>
    /// Moves to the root element (the reader is before it or on its start tag) and checks that it is a SOAP envelope;
    /// returns its version.
    /// </summary>
    public static SoapVersion MoveToEnvelope(ref Utf8XmlReader reader)
    {
        if (reader.TokenType != XmlTokenType.StartElement)
        {
            while (reader.Read() && reader.TokenType != XmlTokenType.StartElement)
            {
            }

            if (reader.TokenType != XmlTokenType.StartElement)
            {
                throw new XmlException("The input does not contain a SOAP envelope.");
            }
        }

        return CheckEnvelope(ref reader);
    }

    /// <summary>Checks that the start tag the reader is on is a SOAP envelope; returns its version.</summary>
    public static SoapVersion CheckEnvelope(ref Utf8XmlReader reader)
    {
        if (!reader.LocalNameEquals(SoapNames.Envelope))
        {
            throw new XmlException($"<{reader.GetName()}> is not a SOAP envelope: the root element must be Envelope.");
        }

        if (!TryGetVersion(ref reader, out SoapVersion version))
        {
            throw new XmlException($"The envelope namespace '{reader.GetNamespaceUri()}' is not SOAP 1.1 or SOAP 1.2 (VersionMismatch).");
        }

        return version;
    }

    /// <summary>The SOAP version whose envelope namespace is the namespace of the current element.</summary>
    public static bool TryGetVersion(ref Utf8XmlReader reader, out SoapVersion version)
    {
        if (reader.NamespaceUriEquals(SoapNamespaces.Soap11EnvelopeUtf8))
        {
            version = SoapVersion.Soap11;
            return true;
        }

        if (reader.NamespaceUriEquals(SoapNamespaces.Soap12EnvelopeUtf8))
        {
            version = SoapVersion.Soap12;
            return true;
        }

        version = default;
        return false;
    }

    // ------------------------------------------------------------------ reading header blocks

    /// <summary>
    /// Reads the header block the reader is on as a known header (<see cref="SoapSerializerOptions.KnownHeaders"/>) or,
    /// when none matches, as XML; <paramref name="info"/> gives its SOAP attributes. The reader is left on its end tag.
    /// </summary>
    public static SoapHeaderBlock ReadHeaderBlock(ref Utf8XmlReader reader, SoapHeaderInfo info, SoapSerializerOptions options, XmlSerializerOptions contentOptions)
    {
        SoapHeaderBlock block = ReadKnownHeader(ref reader, options, contentOptions) ?? new SoapRawHeaderBlock(SoapContent.ParseElement(ref reader));
        info.ApplyTo(block);
        return block;
    }

    /// <summary>Reads the header block the reader is on when it is a known header; null (reader not moved) otherwise.</summary>
    public static SoapHeaderBlock? ReadKnownHeader(ref Utf8XmlReader reader, SoapSerializerOptions options, XmlSerializerOptions contentOptions)
    {
        foreach (SoapKnownHeader known in options.KnownHeaders.Items)
        {
            if (known.Matches(ref reader, contentOptions))
            {
                return known.Read(ref reader, contentOptions);
            }
        }

        return null;
    }

    /// <summary>
    /// A header block that is not a member of the message read: faults as a message contract does for an unknown
    /// mustUnderstand block, then adds it to <paramref name="captured"/> (typed when it is a known header), or skips it.
    /// </summary>
    public static void ReadOtherHeader(ref Utf8XmlReader reader, SoapHeaderInfo info, SoapVersion version, SoapSerializerOptions options, XmlSerializerOptions contentOptions, SoapHeaderCollection? captured)
    {
        if (info.MustUnderstand && !IsUnderstoodByMessage(ref reader, options, contentOptions))
        {
            CheckMustUnderstand(ref reader, info, version, options, messageContract: true);
        }

        if (captured is null)
        {
            reader.Skip();
            return;
        }

        captured.Add(ReadHeaderBlock(ref reader, info, options, contentOptions));
    }

    // ------------------------------------------------------------------ writing header blocks

    /// <summary>Writes the <c>Header</c> element of an envelope, when it has header blocks.</summary>
    public static void WriteHeaders(Utf8XmlWriter writer, SoapHeaderCollection headers, SoapWriteNames names, XmlSerializerOptions contentOptions)
    {
        if (headers.Count == 0)
        {
            return;
        }

        writer.WriteStartElement(names.Header, names.Namespace);
        foreach (SoapHeaderBlock block in headers)
        {
            block.WriteTo(writer, names, contentOptions);
        }

        writer.WriteEndElement();
    }

    /// <summary>
    /// Writes the <c>Header</c> element of a message contract, when one of its header members has a value or there are
    /// <paramref name="extra"/> blocks (written first: the caller's headers, such as WS-Addressing or WS-Security).
    /// </summary>
    public static void WriteMessageHeaders(Utf8XmlWriter writer, object message, SoapMessageContract contract, SoapWriteNames names, XmlSerializerOptions contentOptions, SoapHeaderCollection? extra = null)
    {
        bool headerOpen = false;
        if (extra is { Count: > 0 })
        {
            // A WsAddressingHeaders member of the message replaces the caller's WS-Addressing blocks (no duplicates).
            bool ownAddressing = contract.Addressing is { } addressing && GetMemberValue(addressing, message) is not null;
            foreach (SoapHeaderBlock block in extra)
            {
                if (ownAddressing && block.KnownNamespace is WsAddressingNamespaces.WsAddressing10 or WsAddressingNamespaces.WsAddressingAugust2004)
                {
                    continue;
                }

                if (!headerOpen)
                {
                    writer.WriteStartElement(names.Header, names.Namespace);
                    headerOpen = true;
                }

                block.WriteTo(writer, names, contentOptions);
            }
        }

        foreach (SoapMessageMember member in contract.Headers)
        {
            object? value = GetMemberValue(member, message);
            if ((value is null && member.ElementMapping is not { WritesNull: true }) || (member.IsArray && !HasItem((Array)value!)))
            {
                continue; // nothing to write (an empty header array writes no Header element either)
            }

            if (!headerOpen)
            {
                writer.WriteStartElement(names.Header, names.Namespace);
                headerOpen = true;
            }

            if (value is WsAddressingHeaders addressing)
            {
                foreach (SoapHeaderBlock block in addressing.CreateBlocks())
                {
                    block.WriteTo(writer, names, contentOptions);
                }

                continue;
            }

            if (member.IsArray)
            {
                // [SoapHeaderArray] / [MessageHeaderArray]: a block per item, all with the member's name.
                foreach (object? item in (Array)value!) // not null: skipped above
                {
                    if (item is not null)
                    {
                        WriteHeaderElement(writer, member, item, names);
                    }
                }

                continue;
            }

            if (member.ElementMapping is { } mapping)
            {
                var attributes = new SoapHeaderAttributes(names, member.MustUnderstand, member.Actor, member.Relay);
                mapping.Write(writer, value, attributes.Write);
                continue;
            }

            WriteHeaderElement(writer, member, value!, names);
        }

        if (headerOpen)
        {
            writer.WriteEndElement();
        }
    }

    private static bool HasItem(Array items)
    {
        foreach (object? item in items)
        {
            if (item is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static void WriteHeaderElement(Utf8XmlWriter writer, SoapMessageMember member, object value, SoapWriteNames names)
    {
        if (value is XmlElementNode element)
        {
            WriteMemberElement(writer, member, element);
            return;
        }

        // The member's type is written by its converter; [SoapHeader] gives the SOAP attributes (and the name).
        var attributes = new SoapHeaderAttributes(names, member.MustUnderstand, member.Actor, member.Relay);
        if (member.HasNameOverride)
        {
            SoapContent.WriteElement(writer, value, member.ContentType, member.LocalName, member.Namespace, attributes);
        }
        else
        {
            SoapContent.WriteElement(writer, value, member.ContentType, localName: null, namespaceUri: null, attributes);
        }
    }

    /// <summary>
    /// Writes the body parts of a message contract with WCF's layout, in order, inside the wrapper element when it has one.
    /// A null part is not written.
    /// </summary>
    public static void WriteMessageParts(Utf8XmlWriter writer, object message, SoapMessageContract contract)
    {
        if (contract.WrapperName is { } wrapperName)
        {
            XmlConverter.WriteStartElement(writer, XmlEncodedName.Create(wrapperName), contract.WrapperNamespace ?? string.Empty);
        }

        foreach (SoapMessageMember part in contract.Parts!)
        {
            object? value = GetMemberValue(part, message);
            if (part.ElementMapping is { } mapping)
            {
                mapping.Write(writer, value); // XmlSerializer's rules decide whether a null part is written (as xsi:nil)
                continue;
            }

            if (value is null)
            {
                continue;
            }

            if (value is XmlElementNode element)
            {
                WriteMemberElement(writer, part, element);
            }
            else
            {
                SoapContent.WriteElement(writer, value, part.ContentType, part.LocalName, part.Namespace, attributes: null);
            }
        }

        if (contract.WrapperName is not null)
        {
            writer.WriteEndElement();
        }
    }

    public static object? GetMemberValue(SoapMessageMember member, object message)
    {
        Func<object, object?> get = member.Property.Get
            ?? throw new InvalidOperationException($"The message contract member '{member.Property.Name}' cannot be read (no getter).");
        return get(message);
    }

    /// <summary>
    /// Writes an <see cref="XmlElementNode"/> member as it is (SOAP attributes such as mustUnderstand are part of the
    /// element). Its name must be the one the reader looks for.
    /// </summary>
    public static void WriteMemberElement(Utf8XmlWriter writer, SoapMessageMember member, XmlElementNode element)
    {
        CheckMemberElementName(member, element);
        element.WriteTo(writer);
    }

    public static void CheckMemberElementName(SoapMessageMember member, XmlElementNode element)
    {
        if (member.HasNameOverride && (element.LocalName != member.LocalName || element.GetNamespaceUri() != member.Namespace))
        {
            throw new InvalidOperationException(
                $"The element <{element.Name}> in message contract member '{member.Property.Name}' does not have the declared name '{{{member.Namespace}}}{member.LocalName}'.");
        }
    }

    // ------------------------------------------------------------------ reading header blocks

    public static SoapHeaderInfo ReadHeaderInfo(ref Utf8XmlReader reader, SoapVersion version)
    {
        ReadOnlySpan<byte> ns = SoapNames.EnvelopeNamespace(version);
        bool mustUnderstand = reader.TryGetAttribute(SoapNames.MustUnderstand, ns, out string? mu) && IsTrue(mu);
        reader.TryGetAttribute(version == SoapVersion.Soap11 ? SoapNames.Actor : SoapNames.Role, ns, out string? actor);
        bool relay = version == SoapVersion.Soap12 && reader.TryGetAttribute(SoapNames.Relay, ns, out string? r) && IsTrue(r);
        return new SoapHeaderInfo(mustUnderstand, actor?.Trim(), relay);
    }

    private static bool IsTrue(string value) => value.Trim() is "1" or "true";

    /// <summary>
    /// Throws the <c>MustUnderstand</c> fault for an unknown header block (the reader is on its start tag) when it is marked
    /// <c>mustUnderstand</c>, targets this node and <see cref="SoapSerializerOptions.MustUnderstandHandling"/> asks for it.
    /// </summary>
    /// <param name="reader">The reader, on the header block's start tag.</param>
    /// <param name="info">The SOAP attributes of the block.</param>
    /// <param name="version">The SOAP version of the envelope.</param>
    /// <param name="options">The options; <see cref="SoapSerializerOptions.MustUnderstandHandling"/> decides.</param>
    /// <param name="messageContract">Reading into a message contract: the default is to throw, as WCF does.</param>
    public static void CheckMustUnderstand(ref Utf8XmlReader reader, SoapHeaderInfo info, SoapVersion version, SoapSerializerOptions options, bool messageContract)
    {
        SoapMustUnderstandHandling handling = options.MustUnderstandHandling ?? (messageContract ? SoapMustUnderstandHandling.Throw : SoapMustUnderstandHandling.Ignore);
        if (handling != SoapMustUnderstandHandling.Throw || !info.MustUnderstand || !TargetsThisNode(info.Actor, version))
        {
            return;
        }

        var fault = new SoapFault(
            SoapFaultCode.MustUnderstand,
            $"The header block '{{{reader.GetNamespaceUri()}}}{reader.GetLocalName()}' was not understood.");
        throw new SoapFaultException(fault, version);
    }

    private static bool TargetsThisNode(string? actor, SoapVersion version) =>
        string.IsNullOrEmpty(actor) ||
        (version == SoapVersion.Soap11
            ? actor == SoapNamespaces.Soap11ActorNext
            : actor is SoapNamespaces.Soap12RoleNext or SoapNamespaces.Soap12RoleUltimateReceiver);
}

/// <summary>Reads an envelope into a <see cref="SoapEnvelope{TBody}"/>.</summary>
internal sealed class SoapEnvelopeTarget<TBody>(
    XmlTypeInfo<TBody>? bodyTypeInfo,
    SoapSerializerOptions options,
    XmlSerializerOptions contentOptions) : SoapReadTarget
{
    private readonly SoapEnvelope<TBody> _envelope = new();

    public override void ReadHeader(ref Utf8XmlReader reader, SoapHeaderInfo info)
    {
        // Every block is kept (in document order), so a repeated header appears again; TryGetValue returns the first one.
        if (SoapEnvelopeCodec.ReadKnownHeader(ref reader, options, contentOptions) is { } block)
        {
            Add(block, info);
            return;
        }

        SoapEnvelopeCodec.CheckMustUnderstand(ref reader, info, Version, options, messageContract: false);
        Add(new SoapRawHeaderBlock(SoapContent.ParseElement(ref reader)), info);
    }

    private void Add(SoapHeaderBlock block, SoapHeaderInfo info)
    {
        info.ApplyTo(block);
        _envelope.Headers.Add(block);
    }

    public override SoapBodyReadKind GetBodyRead(ref Utf8XmlReader reader, out XmlTypeInfo? contract)
    {
        contract = null;
        if (typeof(TBody) == typeof(SoapFault))
        {
            throw new XmlException($"A SOAP fault was expected, but the body contains <{reader.GetName()}>.");
        }

        if (typeof(TBody) == typeof(XmlElementNode))
        {
            return SoapBodyReadKind.Raw;
        }

        XmlTypeInfo typeInfo = bodyTypeInfo ?? SoapContracts.GetTypeInfo<TBody>(contentOptions);
        SoapContent.CheckRootName(ref reader, typeInfo);
        contract = typeInfo;
        return SoapBodyReadKind.Value;
    }

    public override void SetBody(object? value) => _envelope.Body = value is null ? default : (TBody)value;

    public override void ReadFault(SoapFault fault)
    {
        if (typeof(TBody) == typeof(SoapFault))
        {
            _envelope.Body = (TBody)(object)fault;
            return;
        }

        base.ReadFault(fault);
    }

    public override object GetResult()
    {
        _envelope.Version = Version;
        return _envelope;
    }
}

/// <summary>Reads an envelope into a message contract instance.</summary>
internal sealed class SoapMessageTarget(object message, SoapMessageContract contract, SoapSerializerOptions options, XmlSerializerOptions contentOptions, SoapHeaderCollection? captured = null) : SoapReadTarget
{
    private readonly bool[] _assigned = new bool[contract.Headers.Length];
    private readonly bool[]? _assignedParts = contract.Parts is null ? null : new bool[contract.Parts.Length];
    private List<object?>?[]? _arrays; // the items read for each header array member
    private object?[]? _inlineParts; // the item buffers of inline collection parts ([XmlElement] on a collection)
    private WsAddressingReader? _addressing;

    public override void ReadHeader(ref Utf8XmlReader reader, SoapHeaderInfo info)
    {
        if (contract.Addressing is { } addressingMember && WsAddressingReader.IsAddressingHeader(ref reader))
        {
            _addressing ??= new WsAddressingReader();
            _addressing.Read(ref reader, info.MustUnderstand, contentOptions);
            Set(addressingMember, _addressing.Result);
            return;
        }

        foreach (SoapMessageMember member in contract.Headers)
        {
            if (member.IsAddressing || !member.MatchesElement(ref reader))
            {
                continue;
            }

            if (member.IsArray)
            {
                _arrays ??= new List<object?>?[contract.Headers.Length];
                (_arrays[member.Index] ??= new List<object?>()).Add(ReadMemberElement(ref reader, member));
                return;
            }

            if (_assigned[member.Index])
            {
                // As System.Xml reads repeated elements: the first one wins and the others are not mapped, or an error
                // when XmlSerializerOptions.AllowDuplicateElements is false.
                if (!contentOptions.AllowDuplicateElements)
                {
                    throw new XmlException(
                        $"The header '{{{reader.GetNamespaceUri()}}}{reader.GetLocalName()}' is a duplicate: the message contract member '{member.Property.Name}' was already read.");
                }

                reader.Skip();
                return;
            }

            _assigned[member.Index] = true;
            Set(member, ReadMemberElement(ref reader, member));
            return;
        }

        SoapEnvelopeCodec.ReadOtherHeader(ref reader, info, Version, options, contentOptions, captured);
    }

    public override SoapBodyReadKind GetBodyRead(ref Utf8XmlReader reader, out XmlTypeInfo? bodyContract)
    {
        bodyContract = null;
        if (contract.Parts is not null)
        {
            if (contract.WrapperName is { } wrapperName &&
                (!reader.LocalNameEquals(wrapperName) || !reader.NamespaceUriEquals(contract.WrapperNamespace ?? string.Empty)))
            {
                throw new XmlException(
                    $"<{reader.GetLocalName()} xmlns='{reader.GetNamespaceUri()}'> was not expected. The body of message contract '{contract.TypeInfo.Type}' must be <{wrapperName} xmlns='{contract.WrapperNamespace}'>.");
            }

            return SoapBodyReadKind.Parts;
        }

        if (contract.Body is not { } body)
        {
            return SoapBodyReadKind.Skip; // the contract has no body member
        }

        if (!body.Matches(ref reader))
        {
            throw new XmlException(
                $"<{reader.GetLocalName()} xmlns='{reader.GetNamespaceUri()}'> was not expected. The body of message contract '{contract.TypeInfo.Type}' must be <{body.LocalName} xmlns='{body.Namespace}'>.");
        }

        if (body.IsRaw)
        {
            return SoapBodyReadKind.Raw;
        }

        bodyContract = body.ContentType;
        return SoapBodyReadKind.Value;
    }

    public override void SetBody(object? value) => Set(contract.Body!, value);

    public override void ReadFault(SoapFault fault)
    {
        if (contract.Body is { } body && body.Property.PropertyType == typeof(SoapFault))
        {
            Set(body, fault);
            return;
        }

        base.ReadFault(fault);
    }

    public override bool ReadsBodyParts => contract.Parts is not null;

    public override bool HasWrapper => contract.WrapperName is not null;

    public override void ReadBodyParts(ref Utf8XmlReader reader)
    {
        if (contract.WrapperName is null)
        {
            ReadPart(ref reader);
            return;
        }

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
        foreach (SoapMessageMember part in contract.Parts!)
        {
            if (!part.MatchesElement(ref reader))
            {
                continue;
            }

            if (part.ElementMapping is { IsInline: true } inline)
            {
                // Each item is an element of its own (no wrapper): gathered, then set when the message is complete.
                _inlineParts ??= new object?[contract.Parts!.Length];
                inline.AddItem(_inlineParts[part.Index] ??= inline.CreateBuffer(), inline.Read(ref reader));
                return;
            }

            if (_assignedParts![part.Index])
            {
                if (!contentOptions.AllowDuplicateElements)
                {
                    throw new XmlException(
                        $"The body part '{{{reader.GetNamespaceUri()}}}{reader.GetLocalName()}' is a duplicate: the message contract member '{part.Property.Name}' was already read.");
                }

                reader.Skip();
                return;
            }

            _assignedParts![part.Index] = true;
            Set(part, ReadMemberElement(ref reader, part));
            return;
        }

        reader.Skip();
    }

    private static object? ReadMemberElement(ref Utf8XmlReader reader, SoapMessageMember member) =>
        member.IsRaw ? SoapContent.ParseElement(ref reader)
        : member.ElementMapping is { } mapping ? mapping.Read(ref reader)
        : SoapContent.ReadValue(ref reader, member.ContentType);

    public override object GetResult()
    {
        if (_inlineParts is not null)
        {
            foreach (SoapMessageMember part in contract.Parts!)
            {
                if (_inlineParts[part.Index] is { } buffer)
                {
                    Set(part, part.ElementMapping!.Complete(buffer));
                }
            }
        }

        if (_arrays is not null)
        {
            foreach (SoapMessageMember member in contract.Headers)
            {
                if (member.IsArray && _arrays[member.Index] is { } items)
                {
                    Set(member, CreateArray(member, items));
                }
            }
        }

        return message;
    }

    private static Array CreateArray(SoapMessageMember member, List<object?> items)
    {
#if NET9_0_OR_GREATER
        Array array = Array.CreateInstanceFromArrayType(member.Property.PropertyType, items.Count);
#else
        Array array = Array.CreateInstance(member.ItemType, items.Count);
#endif
        for (int i = 0; i < items.Count; i++)
        {
            array.SetValue(items[i], i);
        }

        return array;
    }

    private void Set(SoapMessageMember member, object? value)
    {
        Action<object, object?> set = member.Property.Set
            ?? throw new InvalidOperationException($"The message contract member '{member.Property.Name}' cannot be set (no setter).");
        set(message, value);
    }
}

internal static partial class SoapEnvelopeCodec
{
    /// <summary>
    /// A header that is not a member of a message contract is still understood when it is one of the
    /// <see cref="SoapSerializerOptions.KnownHeaders"/>, or a WS-Addressing header (WCF's addressing layer processes those).
    /// </summary>
    public static bool IsUnderstoodByMessage(ref Utf8XmlReader reader, SoapSerializerOptions options, XmlSerializerOptions contentOptions)
    {
        if (WsAddressingReader.IsAddressingHeader(ref reader))
        {
            return true;
        }

        foreach (SoapKnownHeader known in options.KnownHeaders.Items)
        {
            if (known.Matches(ref reader, contentOptions))
            {
                return true;
            }
        }

        return false;
    }
}
