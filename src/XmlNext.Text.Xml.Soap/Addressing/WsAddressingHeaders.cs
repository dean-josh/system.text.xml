using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Soap.Addressing;

/// <summary>
/// The WS-Addressing message addressing properties of a SOAP message: <c>Action</c>, <c>To</c>, <c>MessageID</c>,
/// <c>RelatesTo</c>, <c>From</c>, <c>ReplyTo</c> and <c>FaultTo</c>, in WS-Addressing 1.0 or August 2004.
/// </summary>
/// <remarks>
/// <para>Each property is its own header block. Write them with <see cref="ApplyTo"/> (or as a <see cref="SoapHeaderAttribute"/>
/// member of a message contract), and read them with <see cref="Read"/> / <see cref="TryRead"/>. To keep
/// <c>mustUnderstand</c> headers such as <c>Action</c> from faulting with <see cref="SoapMustUnderstandHandling.Throw"/>,
/// register them: <c>options.KnownHeaders.AddWsAddressing()</c>.</para>
/// <para>Written in this order, as WCF does, with <c>mustUnderstand</c> on <c>Action</c> and <c>To</c>:</para>
/// <code>
/// &lt;wsa:Action xmlns:wsa="http://www.w3.org/2005/08/addressing" soap:mustUnderstand="1"&gt;urn:GetQuote&lt;/wsa:Action&gt;
/// &lt;wsa:MessageID …&gt;urn:uuid:…&lt;/wsa:MessageID&gt;
/// &lt;wsa:RelatesTo …&gt;…&lt;/wsa:RelatesTo&gt;
/// &lt;wsa:From …&gt;&lt;wsa:Address&gt;…&lt;/wsa:Address&gt;&lt;/wsa:From&gt;
/// &lt;wsa:ReplyTo …&gt;&lt;wsa:Address&gt;…/anonymous&lt;/wsa:Address&gt;&lt;/wsa:ReplyTo&gt;
/// &lt;wsa:FaultTo …&gt;…&lt;/wsa:FaultTo&gt;
/// &lt;wsa:To … soap:mustUnderstand="1"&gt;https://…&lt;/wsa:To&gt;
/// (reference parameters)
/// </code>
/// </remarks>
public sealed class WsAddressingHeaders
{
    /// <summary>Creates empty WS-Addressing 1.0 headers.</summary>
    public WsAddressingHeaders()
        : this(WsAddressingVersion.WsAddressing10)
    {
    }

    /// <summary>Creates empty addressing headers of <paramref name="version"/>.</summary>
    public WsAddressingHeaders(WsAddressingVersion version)
    {
        Version = version;
    }

    /// <summary>Gets or sets the WS-Addressing version written (when read: the version that was read).</summary>
    public WsAddressingVersion Version { get; set; }

    /// <summary>Gets or sets the action (<c>wsa:Action</c>); required when writing (except in a reply created for a <c>ReplyAction</c> of <c>*</c>).</summary>
    public string? Action { get; set; }

    /// <summary>Whether no action is written: the reply of an operation whose ReplyAction is <c>*</c> (as WCF).</summary>
    internal bool OmitAction { get; set; }

    /// <summary>Gets or sets the destination (<c>wsa:To</c>), or null for none (1.0: the anonymous address).</summary>
    public Uri? To { get; set; }

    /// <summary>Gets or sets the message identifier (<c>wsa:MessageID</c>), for example from <see cref="CreateMessageId()"/>.</summary>
    public string? MessageId { get; set; }

    /// <summary>Gets or sets the identifier of the message this one relates to (<c>wsa:RelatesTo</c>).</summary>
    public string? RelatesTo { get; set; }

    /// <summary>
    /// Gets or sets the <c>RelationshipType</c> of <see cref="RelatesTo"/>; null is a reply (the default, which is not written).
    /// A URI in 1.0, a QName in August 2004.
    /// </summary>
    public string? RelationshipType { get; set; }

    /// <summary>Gets or sets the sender (<c>wsa:From</c>).</summary>
    public WsEndpointReference? From { get; set; }

    /// <summary>Gets or sets where replies go (<c>wsa:ReplyTo</c>).</summary>
    public WsEndpointReference? ReplyTo { get; set; }

    /// <summary>Gets or sets where faults go (<c>wsa:FaultTo</c>).</summary>
    public WsEndpointReference? FaultTo { get; set; }

    /// <summary>
    /// Gets the reference parameters of the destination, sent as header blocks of their own (in 1.0 marked
    /// <c>wsa:IsReferenceParameter="true"</c>). When read (1.0 only: August 2004 has no marker, so they stay in the header
    /// collection), the marker is removed.
    /// </summary>
    public IList<XmlElementNode> ReferenceParameters { get; } = new List<XmlElementNode>();

    /// <summary>Gets or sets whether <c>Action</c> and <c>To</c> are written with <c>mustUnderstand</c> (default true, as WCF writes them).</summary>
    public bool MustUnderstand { get; set; } = true;

    /// <summary>Creates a new message identifier: <c>urn:uuid:</c> and a new GUID (the format of WCF's <c>UniqueId</c>).</summary>
    public static string CreateMessageId() => CreateMessageId(Guid.NewGuid());

    /// <summary>Creates the message identifier <c>urn:uuid:{id}</c>.</summary>
    public static string CreateMessageId(Guid id) => "urn:uuid:" + id.ToString("D");

    /// <summary>
    /// Creates the headers of a request: <paramref name="action"/>, <paramref name="to"/>, a new <see cref="MessageId"/> and
    /// an anonymous <see cref="ReplyTo"/> (the reply comes back on the same connection), as WCF writes them.
    /// </summary>
    public static WsAddressingHeaders CreateRequest(string action, Uri? to = null, WsAddressingVersion version = WsAddressingVersion.WsAddressing10)
    {
        ArgumentNullException.ThrowIfNull(action);

        return new WsAddressingHeaders(version)
        {
            Action = action,
            To = to,
            MessageId = CreateMessageId(),
            ReplyTo = WsEndpointReference.CreateAnonymous(),
        };
    }

    /// <summary>
    /// Creates the headers of a request of <paramref name="operation"/>: its <see cref="SoapOperation.Action"/>,
    /// <paramref name="to"/>, a new <see cref="MessageId"/> and an anonymous <see cref="ReplyTo"/> (a one-way operation
    /// has no ReplyTo).
    /// </summary>
    public static WsAddressingHeaders CreateRequest(SoapOperation operation, Uri? to = null, WsAddressingVersion version = WsAddressingVersion.WsAddressing10)
    {
        ArgumentNullException.ThrowIfNull(operation);

        WsAddressingHeaders headers = CreateRequest(operation.Action, to, version);
        if (operation.IsOneWay)
        {
            headers.ReplyTo = null;
        }

        return headers;
    }

    /// <summary>Creates the headers of the reply to this request of <paramref name="operation"/>, with its <see cref="SoapOperation.ReplyAction"/>.</summary>
    /// <exception cref="InvalidOperationException">The operation is one-way (it has no reply), or no reply is wanted.</exception>
    public WsAddressingHeaders CreateReply(SoapOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);

        string replyAction = operation.ReplyAction ?? throw new InvalidOperationException($"The operation '{operation.Name}' is one-way: it has no reply.");
        if (replyAction == "*")
        {
            // WCF: "*" means no action is added to the reply.
            WsAddressingHeaders reply = CreateResponse(ReplyTo ?? (Version == WsAddressingVersion.WsAddressingAugust2004 ? From : null), null, "ReplyTo");
            reply.OmitAction = true;
            return reply;
        }

        return CreateReply(replyAction);
    }

    /// <summary>
    /// Creates the headers of the reply to this request: sent to <see cref="ReplyTo"/> (with its reference parameters; no
    /// ReplyTo or an anonymous one replies on the same connection), related to this <see cref="MessageId"/>, with a new message identifier.
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="ReplyTo"/> is the <c>none</c> address: no reply is wanted.</exception>
    public WsAddressingHeaders CreateReply(string action)
    {
        ArgumentNullException.ThrowIfNull(action);

        return CreateResponse(ReplyTo ?? (Version == WsAddressingVersion.WsAddressingAugust2004 ? From : null), action, "ReplyTo");
    }

    /// <summary>
    /// Creates the headers of a fault sent in reply to this request: sent to <see cref="FaultTo"/> (or else
    /// <see cref="ReplyTo"/>), with the fault action of the version unless <paramref name="action"/> is given.
    /// </summary>
    /// <exception cref="InvalidOperationException">The fault endpoint is the <c>none</c> address: no fault is wanted.</exception>
    public WsAddressingHeaders CreateFaultReply(string? action = null) =>
        CreateResponse(
            FaultTo ?? ReplyTo ?? (Version == WsAddressingVersion.WsAddressingAugust2004 ? From : null),
            action ?? WsAddressingNamespaces.GetFaultAction(Version),
            FaultTo is not null ? "FaultTo" : "ReplyTo");

    private WsAddressingHeaders CreateResponse(WsEndpointReference? target, string? action, string header)
    {
        var response = new WsAddressingHeaders(Version)
        {
            Action = action,
            MessageId = CreateMessageId(),
            RelatesTo = this.MessageId,
            MustUnderstand = this.MustUnderstand,
        };

        if (target is not null && target.IsNone)
        {
            throw new InvalidOperationException($"The request's {header} is the 'none' address: it does not want this message.");
        }

        if (target is null || target.IsAnonymous)
        {
            // 1.0: no To means anonymous; August 2004 requires To.
            response.To = Version == WsAddressingVersion.WsAddressingAugust2004 ? new Uri(WsAddressingNamespaces.AnonymousAugust2004) : null;
            if (target is null)
            {
                return response;
            }
        }
        else
        {
            response.To = target.Address;
        }

        // The endpoint's reference parameters go back with the response, also on an anonymous reply.
        foreach (XmlElementNode element in target.GetHeaderElements())
        {
            response.ReferenceParameters.Add((XmlElementNode)element.DeepClone());
        }

        return response;
    }

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// Writes these headers into <paramref name="headers"/> as header blocks, replacing the WS-Addressing blocks already there
    /// (at the position of the first one, or else first).
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="Action"/> is null.</exception>
    public void ApplyTo(SoapHeaderCollection headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        List<SoapHeaderBlock> blocks = CreateBlocks();
        int index = 0; // the position of the first block replaced, or else first
        for (int i = headers.Count - 1; i >= 0; i--)
        {
            if (IsAddressingBlock(headers[i]))
            {
                headers.RemoveAt(i);
                index = i;
            }
        }

        foreach (SoapHeaderBlock block in blocks)
        {
            headers.Insert(index++, block);
        }
    }

    private static bool IsAddressingBlock(SoapHeaderBlock block) =>
        block.KnownNamespace is WsAddressingNamespaces.WsAddressing10 or WsAddressingNamespaces.WsAddressingAugust2004 ||
        (block is SoapRawHeaderBlock raw &&
            WsXmlHelpers.IsTrue(WsXmlHelpers.GetAttribute(raw.Element, WsaNames.IsReferenceParameter, WsAddressingNamespaces.WsAddressing10)));

    /// <summary>
    /// The header blocks of these headers, in the order they are written: typed blocks named <c>wsa:…</c>, written by the
    /// converters of their values (<see cref="string"/>, <see cref="WsRelatesTo"/>, <see cref="WsEndpointReference"/>), and
    /// the reference parameters as XML.
    /// </summary>
    internal List<SoapHeaderBlock> CreateBlocks()
    {
        if (Action is null && !OmitAction)
        {
            throw new InvalidOperationException("WS-Addressing requires an Action.");
        }

        string ns = WsAddressingNamespaces.GetNamespace(Version);
        var blocks = new List<SoapHeaderBlock>();
        if (Action is not null)
        {
            blocks.Add(new SoapHeaderBlock<string>(Action, WsaNames.Action, ns, WsaNames.Prefix) { MustUnderstand = MustUnderstand });
        }

        if (MessageId is not null)
        {
            blocks.Add(new SoapHeaderBlock<string>(MessageId, WsaNames.MessageId, ns, WsaNames.Prefix));
        }

        if (RelatesTo is not null)
        {
            blocks.Add(new SoapHeaderBlock<WsRelatesTo>(new WsRelatesTo(RelatesTo, RelationshipType), WsaNames.RelatesTo, ns, WsaNames.Prefix));
        }

        AddEndpoint(WsaNames.From, From);
        AddEndpoint(WsaNames.ReplyTo, ReplyTo);
        AddEndpoint(WsaNames.FaultTo, FaultTo);

        if (To is not null)
        {
            blocks.Add(new SoapHeaderBlock<string>(WsXmlHelpers.ToText(To), WsaNames.To, ns, WsaNames.Prefix) { MustUnderstand = MustUnderstand });
        }

        foreach (XmlElementNode parameter in ReferenceParameters)
        {
            blocks.Add(new SoapRawHeaderBlock(CreateReferenceParameter(parameter)));
        }

        return blocks;

        void AddEndpoint(string localName, WsEndpointReference? reference)
        {
            if (reference is not null)
            {
                blocks.Add(new SoapHeaderBlock<WsEndpointReference>(reference, localName, ns, WsaNames.Prefix));
            }
        }
    }

    /// <summary>A copy of a reference parameter to send as a header block (marked <c>IsReferenceParameter</c> in 1.0).</summary>
    private XmlElementNode CreateReferenceParameter(XmlElementNode parameter)
    {
        var copy = (XmlElementNode)parameter.DeepClone();
        if (WsXmlHelpers.FindAttribute(copy, WsaNames.IsReferenceParameter, WsAddressingNamespaces.WsAddressing10) is { } existing)
        {
            copy.Attributes.Remove(existing);
        }

        if (Version == WsAddressingVersion.WsAddressing10)
        {
            string prefix = WsaNames.Prefix;
            for (int n = 1; copy.LookupNamespace(prefix) is { } bound && bound != WsAddressingNamespaces.WsAddressing10; n++)
            {
                prefix = WsaNames.Prefix + n.ToString(CultureInfo.InvariantCulture);
            }

            if (copy.LookupNamespace(prefix) is null)
            {
                copy.Attributes.Add("xmlns:" + prefix, WsAddressingNamespaces.WsAddressing10);
            }

            copy.Attributes.Add(prefix + ":" + WsaNames.IsReferenceParameter, "true");
        }

        return copy;
    }

    // ------------------------------------------------------------------ reading

    /// <summary>
    /// Reads the WS-Addressing headers from headers that were read (typed blocks, when <c>AddWsAddressing</c> is registered,
    /// or raw blocks), or returns null when there are none. The version is the one the headers use.
    /// </summary>
    /// <exception cref="WsAddressingException">A header is invalid, repeated, or the two versions are mixed.</exception>
    public static WsAddressingHeaders? Read(SoapHeaderCollection headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        var reader = new WsAddressingReader();
        foreach (SoapHeaderBlock block in headers)
        {
            switch (block)
            {
                case SoapRawHeaderBlock raw when WsAddressingReader.IsAddressingHeader(raw.Element):
                    reader.Add(raw.Element, raw.MustUnderstand);
                    break;
                case SoapHeaderBlock<string> text when IsAddressingName(text.LocalName, text.NamespaceUri, out WsAddressingVersion version) && text.Value is not null:
                    reader.AddText(text.LocalName!, version, text.Value, text.MustUnderstand);
                    break;
                case SoapHeaderBlock<WsRelatesTo> relatesTo when IsAddressingName(relatesTo.LocalName, relatesTo.NamespaceUri, out WsAddressingVersion version) && relatesTo.Value is not null:
                    reader.AddRelatesTo(version, relatesTo.Value);
                    break;
                case SoapHeaderBlock<WsEndpointReference> endpoint when IsAddressingName(endpoint.LocalName, endpoint.NamespaceUri, out WsAddressingVersion version) && endpoint.Value is not null:
                    reader.AddEndpoint(endpoint.LocalName!, version, endpoint.Value);
                    break;
            }
        }

        return reader.Result;
    }

    private static bool IsAddressingName(string? localName, string? namespaceUri, out WsAddressingVersion version)
    {
        version = default;
        return localName is not null && Array.IndexOf(WsaNames.Headers, localName) >= 0 && WsAddressingNamespaces.TryGetVersion(namespaceUri, out version);
    }

    /// <summary>Reads the WS-Addressing headers from headers that were read; see <see cref="Read"/>.</summary>
    /// <exception cref="WsAddressingException">A header is invalid, repeated, or the two versions are mixed.</exception>
    public static bool TryRead(SoapHeaderCollection headers, [NotNullWhen(true)] out WsAddressingHeaders? addressing)
    {
        addressing = Read(headers);
        return addressing is not null;
    }
}

/// <summary>Collects WS-Addressing headers into <see cref="WsAddressingHeaders"/> (envelope headers and message contracts).</summary>
internal sealed class WsAddressingReader
{
    private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);
    private WsAddressingVersion? _version;

    public WsAddressingHeaders? Result { get; private set; }

    /// <summary>Whether the element is a WS-Addressing header this reader takes (an addressing property or a 1.0 reference parameter).</summary>
    public static bool IsAddressingHeader(XmlElementNode element)
    {
        if (WsAddressingNamespaces.TryGetVersion(element.GetNamespaceUri(), out _))
        {
            return Array.IndexOf(WsaNames.Headers, element.LocalName) >= 0;
        }

        return WsXmlHelpers.IsTrue(WsXmlHelpers.GetAttribute(element, WsaNames.IsReferenceParameter, WsAddressingNamespaces.WsAddressing10));
    }

    /// <summary>Whether the reader is on the start tag of a header <see cref="IsAddressingHeader(XmlElementNode)"/> takes.</summary>
    public static bool IsAddressingHeader(ref Utf8XmlReader reader)
    {
        if (reader.NamespaceUriEquals(WsAddressingNamespaces.WsAddressing10Utf8) || reader.NamespaceUriEquals(WsAddressingNamespaces.WsAddressingAugust2004Utf8))
        {
            return reader.LocalNameEquals(WsaNames.ActionUtf8) || reader.LocalNameEquals(WsaNames.ToUtf8) ||
                reader.LocalNameEquals(WsaNames.MessageIdUtf8) || reader.LocalNameEquals(WsaNames.RelatesToUtf8) ||
                reader.LocalNameEquals(WsaNames.FromUtf8) || reader.LocalNameEquals(WsaNames.ReplyToUtf8) ||
                reader.LocalNameEquals(WsaNames.FaultToUtf8);
        }

        return reader.TryGetAttribute(WsaNames.IsReferenceParameterUtf8, WsAddressingNamespaces.WsAddressing10Utf8, out string? value) &&
            WsXmlHelpers.IsTrue(value);
    }

    /// <summary>
    /// Reads the header the reader is on (one <see cref="IsAddressingHeader(ref Utf8XmlReader)"/> takes; left on its end
    /// tag) with the converters of <paramref name="options"/>.
    /// </summary>
    public void Read(ref Utf8XmlReader reader, bool mustUnderstand, XmlSerializerOptions options)
    {
        string name = reader.GetLocalName();
        if (!WsAddressingNamespaces.TryGetVersion(reader.GetNamespaceUri(), out WsAddressingVersion version))
        {
            Add(SoapContent.ParseElement(ref reader), mustUnderstand); // a 1.0 reference parameter
            return;
        }

        switch (name)
        {
            case WsaNames.RelatesTo:
                AddRelatesTo(version, (WsRelatesTo)ReadValue(ref reader, typeof(WsRelatesTo), options));
                break;
            case WsaNames.From:
            case WsaNames.ReplyTo:
            case WsaNames.FaultTo:
                AddEndpoint(name, version, (WsEndpointReference)ReadValue(ref reader, typeof(WsEndpointReference), options));
                break;
            default:
                AddText(name, version, (string)ReadValue(ref reader, typeof(string), options), mustUnderstand);
                break;
        }
    }

    private static object ReadValue(ref Utf8XmlReader reader, Type type, XmlSerializerOptions options) =>
        SoapContent.ReadValue(ref reader, type, options.GetConverterInternal(type), options)
            ?? throw new WsAddressingException(
                WsAddressingFaultCodes.InvalidAddressingHeader(WsAddressingConverters.GetVersion(ref reader)), $"The WS-Addressing header '{reader.GetLocalName()}' is nil.",
                subcode: null, reader.GetLocalName());

    /// <summary>Adds a header element that was read as XML (one <see cref="IsAddressingHeader(XmlElementNode)"/> takes).</summary>
    public void Add(XmlElementNode element, bool mustUnderstand)
    {
        if (!WsAddressingNamespaces.TryGetVersion(element.GetNamespaceUri(), out WsAddressingVersion version))
        {
            // A 1.0 reference parameter: kept without its marker.
            XmlElementNode parameter = WsXmlHelpers.RemoveSoapAttributes((XmlElementNode)element.DeepClone());
            if (WsXmlHelpers.FindAttribute(parameter, WsaNames.IsReferenceParameter, WsAddressingNamespaces.WsAddressing10) is { } marker)
            {
                parameter.Attributes.Remove(marker);
            }

            WsXmlHelpers.RemoveUnusedDeclarations(parameter, static uri => uri == WsAddressingNamespaces.WsAddressing10);
            GetResult(WsAddressingVersion.WsAddressing10, element.LocalName).ReferenceParameters.Add(parameter);
            return;
        }

        string name = element.LocalName;
        switch (name)
        {
            case WsaNames.RelatesTo:
                string? type = WsXmlHelpers.GetAttribute(element, WsaNames.RelationshipType, string.Empty);
                string? typeNamespace = type is null ? null : element.LookupNamespace(GetQNamePrefix(type));
                AddRelatesTo(version, new WsRelatesTo(element.Text.Trim(), NormalizeRelationshipType(type, version, typeNamespace)));
                break;
            case WsaNames.From:
            case WsaNames.ReplyTo:
            case WsaNames.FaultTo:
                AddEndpoint(name, version, WsEndpointReference.Parse(element, name, version));
                break;
            default:
                AddText(name, version, element.Text, mustUnderstand);
                break;
        }
    }

    /// <summary>Adds <c>Action</c>, <c>MessageID</c> or <c>To</c>.</summary>
    public void AddText(string name, WsAddressingVersion version, string text, bool mustUnderstand)
    {
        WsAddressingHeaders result = Take(version, name);
        switch (name)
        {
            case WsaNames.Action:
                result.Action = text.Trim();
                result.MustUnderstand = mustUnderstand;
                break;
            case WsaNames.To:
                result.To = WsXmlHelpers.ParseUri(text, name, version);
                break;
            case WsaNames.MessageId:
                result.MessageId = text.Trim();
                break;
        }
    }

    public void AddRelatesTo(WsAddressingVersion version, WsRelatesTo relatesTo)
    {
        WsAddressingHeaders result = Take(version, WsaNames.RelatesTo);
        result.RelatesTo = relatesTo.Value.Trim();
        result.RelationshipType = relatesTo.RelationshipType;
    }

    public void AddEndpoint(string name, WsAddressingVersion version, WsEndpointReference reference)
    {
        WsAddressingHeaders result = Take(version, name);
        switch (name)
        {
            case WsaNames.From:
                result.From = reference;
                break;
            case WsaNames.ReplyTo:
                result.ReplyTo = reference;
                break;
            case WsaNames.FaultTo:
                result.FaultTo = reference;
                break;
        }
    }

    /// <summary>The result for a header of <paramref name="version"/>, which must not have been read before.</summary>
    private WsAddressingHeaders Take(WsAddressingVersion version, string name)
    {
        WsAddressingHeaders result = GetResult(version, name);
        if (!_seen.Add(name))
        {
            throw new WsAddressingException(
                WsAddressingFaultCodes.InvalidAddressingHeader(version), $"The WS-Addressing header '{name}' occurs more than once.",
                version == WsAddressingVersion.WsAddressing10 ? WsAddressingFaultCodes.InvalidCardinality : null, name);
        }

        return result;
    }

    private WsAddressingHeaders GetResult(WsAddressingVersion version, string header)
    {
        if (_version is { } existing && existing != version)
        {
            throw new WsAddressingException(
                WsAddressingFaultCodes.InvalidAddressingHeader(existing), "The message mixes WS-Addressing 1.0 and August 2004 headers.",
                subcode: null, header);
        }

        _version = version;
        return Result ??= new WsAddressingHeaders(version) { MustUnderstand = false };
    }

    /// <summary>The prefix of a QName ("" for none).</summary>
    public static string GetQNamePrefix(string qname)
    {
        string value = qname.Trim();
        int colon = value.IndexOf(':');
        return colon < 0 ? string.Empty : value.Substring(0, colon);
    }

    /// <summary>
    /// The relationship type, or null for a reply (the default): <paramref name="typeNamespace"/> is the namespace of the
    /// value's prefix (August 2004, where the value is a QName).
    /// </summary>
    public static string? NormalizeRelationshipType(string? type, WsAddressingVersion version, string? typeNamespace)
    {
        string? value = type?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (version == WsAddressingVersion.WsAddressing10)
        {
            return value == WsAddressingNamespaces.Reply10 ? null : value;
        }

        // August 2004: a QName; wsa:Reply is the default.
        int colon = value!.IndexOf(':');
        string local = colon < 0 ? value : value.Substring(colon + 1);
        return local == "Reply" && typeNamespace == WsAddressingNamespaces.WsAddressingAugust2004 ? null : value;
    }
}

/// <summary>Registers the WS-Addressing headers with <see cref="SoapSerializerOptions.KnownHeaders"/>.</summary>
public static class WsAddressingKnownHeadersExtensions
{
    /// <summary>
    /// Reads the WS-Addressing headers of both versions as typed blocks, so that <c>mustUnderstand</c> headers such as
    /// <c>Action</c> and <c>To</c> do not fault with <see cref="SoapMustUnderstandHandling.Throw"/>: <c>Action</c>,
    /// <c>MessageID</c> and <c>To</c> as <see cref="string"/>, <c>RelatesTo</c> as <see cref="WsRelatesTo"/>, and
    /// <c>From</c>, <c>ReplyTo</c> and <c>FaultTo</c> as <see cref="WsEndpointReference"/>, each with the converter of its type.
    /// Read their values with <see cref="WsAddressingHeaders.Read"/>. (Message contracts with a <see cref="WsAddressingHeaders"/>
    /// member do not need it.)
    /// </summary>
    public static SoapKnownHeaders AddWsAddressing(this SoapKnownHeaders knownHeaders)
    {
        ArgumentNullException.ThrowIfNull(knownHeaders);

        foreach (string ns in new[] { WsAddressingNamespaces.WsAddressing10, WsAddressingNamespaces.WsAddressingAugust2004 })
        {
            knownHeaders.Add<string>(WsaNames.Action, ns);
            knownHeaders.Add<string>(WsaNames.MessageId, ns);
            knownHeaders.Add<string>(WsaNames.To, ns);
            knownHeaders.Add<WsRelatesTo>(WsaNames.RelatesTo, ns);
            knownHeaders.Add<WsEndpointReference>(WsaNames.From, ns);
            knownHeaders.Add<WsEndpointReference>(WsaNames.ReplyTo, ns);
            knownHeaders.Add<WsEndpointReference>(WsaNames.FaultTo, ns);
        }

        return knownHeaders;
    }
}
