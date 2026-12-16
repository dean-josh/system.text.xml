using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Addressing;

/// <summary>
/// A WS-Addressing endpoint reference (<c>From</c>, <c>ReplyTo</c>, <c>FaultTo</c>): an address and the reference
/// parameters to send back to it. Counterpart of WCF's <c>EndpointAddress</c>.
/// </summary>
/// <remarks>
/// The anonymous address of either version (<see cref="CreateAnonymous"/>) is written as the anonymous address of the
/// version being written. It is written and read by <see cref="WsEndpointReferenceConverter"/>.
/// </remarks>
[XmlConverter(typeof(WsEndpointReferenceConverter))]
public sealed class WsEndpointReference
{
    private Uri _address;

    /// <summary>Creates an endpoint reference.</summary>
    public WsEndpointReference(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);

        _address = address;
    }

    /// <summary>Creates an endpoint reference.</summary>
    public WsEndpointReference(string address)
        : this(new Uri(address ?? throw new ArgumentNullException(nameof(address)), UriKind.RelativeOrAbsolute))
    {
    }

    /// <summary>Gets or sets the address.</summary>
    public Uri Address
    {
        get => _address;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _address = value;
        }
    }

    /// <summary>Gets the reference parameters: elements sent as header blocks of messages to this endpoint.</summary>
    public IList<XmlElementNode> ReferenceParameters { get; } = new List<XmlElementNode>();

    /// <summary>
    /// Gets the reference properties (WS-Addressing August 2004 only; 1.0 has none, so they are written as reference
    /// parameters). Like reference parameters, they are sent as header blocks of messages to this endpoint.
    /// </summary>
    public IList<XmlElementNode> ReferenceProperties { get; } = new List<XmlElementNode>();

    /// <summary>Gets other child elements (<c>Metadata</c>, <c>PortType</c>, <c>ServiceName</c>, extensions), kept as XML.</summary>
    public IList<XmlElementNode> AdditionalElements { get; } = new List<XmlElementNode>();

    /// <summary>Gets whether the address is the anonymous address of either version.</summary>
    public bool IsAnonymous => Address.OriginalString is WsAddressingNamespaces.Anonymous10 or WsAddressingNamespaces.AnonymousAugust2004;

    /// <summary>Gets whether the address is the WS-Addressing 1.0 <c>none</c> address (nothing is sent to it).</summary>
    public bool IsNone => Address.OriginalString == WsAddressingNamespaces.None10;

    /// <summary>Creates an endpoint reference with the anonymous address (reply on the transport's back channel).</summary>
    public static WsEndpointReference CreateAnonymous() => new(new Uri(WsAddressingNamespaces.Anonymous10));

    /// <summary>Creates an endpoint reference with the WS-Addressing 1.0 <c>none</c> address.</summary>
    public static WsEndpointReference CreateNone() => new(new Uri(WsAddressingNamespaces.None10));

    /// <summary>The address text to write in <paramref name="version"/>.</summary>
    internal string GetAddressText(WsAddressingVersion version)
    {
        if (IsAnonymous)
        {
            return WsAddressingNamespaces.GetAnonymousAddress(version);
        }

        if (IsNone && version == WsAddressingVersion.WsAddressingAugust2004)
        {
            throw new InvalidOperationException("The 'none' address does not exist in WS-Addressing August 2004.");
        }

        return WsXmlHelpers.ToText(Address);
    }

    /// <summary>The elements sent as header blocks to this endpoint: reference properties, then reference parameters.</summary>
    internal IEnumerable<XmlElementNode> GetHeaderElements()
    {
        foreach (XmlElementNode element in ReferenceProperties)
        {
            yield return element;
        }

        foreach (XmlElementNode element in ReferenceParameters)
        {
            yield return element;
        }
    }

    /// <summary>
    /// Writes the content of the endpoint reference element (its start tag is open): <c>Address</c>, the reference
    /// parameters (and in August 2004 the reference properties), then the other children. The children are in the
    /// namespace of <paramref name="version"/>, with the prefix in scope for it.
    /// </summary>
    internal void WriteContent(Utf8XmlWriter writer, WsAddressingVersion version)
    {
        string ns = WsAddressingNamespaces.GetNamespace(version);
        writer.WriteStartElement(WsaNames.Address, ns);
        writer.WriteStringValue(GetAddressText(version));
        writer.WriteEndElement();

        if (version == WsAddressingVersion.WsAddressingAugust2004)
        {
            WriteContainer(writer, WsaNames.ReferenceProperties, ns, ReferenceProperties);
            WriteContainer(writer, WsaNames.ReferenceParameters, ns, ReferenceParameters);
        }
        else
        {
            WriteContainer(writer, WsaNames.ReferenceParameters, ns, GetHeaderElements());
        }

        foreach (XmlElementNode additional in AdditionalElements)
        {
            additional.WriteTo(writer);
        }
    }

    private static void WriteContainer(Utf8XmlWriter writer, string localName, string ns, IEnumerable<XmlElementNode> children)
    {
        bool open = false;
        foreach (XmlElementNode child in children)
        {
            if (!open)
            {
                writer.WriteStartElement(localName, ns);
                open = true;
            }

            child.WriteTo(writer);
        }

        if (open)
        {
            writer.WriteEndElement();
        }
    }

    /// <summary>Parses an endpoint reference element of <paramref name="version"/>.</summary>
    internal static WsEndpointReference Parse(XmlElementNode element, string header, WsAddressingVersion version)
    {
        string ns = WsAddressingNamespaces.GetNamespace(version);
        WsEndpointReference? reference = null;
        var parameters = new List<XmlElementNode>();
        var properties = new List<XmlElementNode>();
        var additional = new List<XmlElementNode>();
        foreach (XmlElementNode child in element.Elements())
        {
            if (reference is null && WsXmlHelpers.Is(child, WsaNames.Address, ns))
            {
                reference = new WsEndpointReference(WsXmlHelpers.ParseUri(child.Text, header, version));
            }
            else if (WsXmlHelpers.Is(child, WsaNames.ReferenceParameters, ns))
            {
                foreach (XmlElementNode parameter in child.Elements())
                {
                    parameters.Add(WsXmlHelpers.Detach(parameter));
                }
            }
            else if (version == WsAddressingVersion.WsAddressingAugust2004 && WsXmlHelpers.Is(child, WsaNames.ReferenceProperties, ns))
            {
                foreach (XmlElementNode property in child.Elements())
                {
                    properties.Add(WsXmlHelpers.Detach(property));
                }
            }
            else
            {
                additional.Add(WsXmlHelpers.Detach(child));
            }
        }

        if (reference is null)
        {
            throw new WsAddressingException(
                WsAddressingFaultCodes.InvalidAddressingHeader(version), $"The {header} endpoint reference has no Address.",
                version == WsAddressingVersion.WsAddressing10 ? WsAddressingFaultCodes.MissingAddressInEpr : null, header);
        }

        AddAll(reference.ReferenceParameters, parameters);
        AddAll(reference.ReferenceProperties, properties);
        AddAll(reference.AdditionalElements, additional);
        return reference;
    }

    private static void AddAll(IList<XmlElementNode> target, List<XmlElementNode> items)
    {
        foreach (XmlElementNode item in items)
        {
            target.Add(item);
        }
    }
}
