using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Soap;

/// <summary>Contract helpers shared by the envelope reader and writer.</summary>
internal static class SoapContracts
{
    /// <summary>The contract of <typeparamref name="T"/> from <paramref name="options"/> (no reflection with a source-generated resolver).</summary>
    public static XmlTypeInfo<T> GetTypeInfo<T>(XmlSerializerOptions options) => (XmlTypeInfo<T>)options.GetTypeInfo(typeof(T));

    /// <summary>The local part of the contract's root element name.</summary>
    public static string LocalName(XmlTypeInfo typeInfo)
    {
        string name = typeInfo.ElementName;
        int colon = name.IndexOf(':');
        return colon < 0 ? name : name.Substring(colon + 1);
    }

    /// <summary>Whether the reader is on the root element of <paramref name="typeInfo"/>.</summary>
    public static bool IsRootElement(ref Utf8XmlReader reader, XmlTypeInfo typeInfo) =>
        reader.LocalNameEquals(LocalName(typeInfo)) && reader.NamespaceUriEquals(typeInfo.Namespace ?? string.Empty);
}

/// <summary>
/// The envelope layout of a message contract type: its <see cref="SoapHeaderAttribute"/> and <see cref="SoapBodyAttribute"/>
/// members, read from the type's XmlNext.Text.Xml contract (so source-generated contracts work without reflection).
/// </summary>
/// <remarks>
/// Two layouts: without <see cref="SoapMessageContractAttribute"/> (or WCF's <c>MessageContract</c>), one body member whose
/// element is named after its type's contract; with it, WCF's layout (<see cref="Parts"/>, optionally wrapped).
/// </remarks>
internal sealed class SoapMessageContract
{
    private static readonly ConditionalWeakTable<XmlTypeInfo, SoapMessageContract> s_cache = new();

    private SoapMessageContract(XmlTypeInfo typeInfo)
    {
        if (typeInfo.Kind != XmlTypeInfoKind.Object)
        {
            throw new InvalidOperationException($"The message contract type '{typeInfo.Type}' must be a class or struct with members, not a {typeInfo.Kind}.");
        }

        TypeInfo = typeInfo;
        SoapMessageContractAttribute? layout = ServiceModelAttributes.GetMessageContract(typeInfo.Type);
        string defaultNamespace = layout is null ? string.Empty : SoapServiceContract.GetMessageNamespace(typeInfo.Type);
        var headers = new List<SoapMessageMember>();
        var parts = new List<SoapMessageMember>();
        foreach (XmlPropertyInfo property in typeInfo.Properties)
        {
            SoapHeaderAttribute? header = GetAttribute<SoapHeaderAttribute>(property);
            SoapBodyAttribute? body = GetAttribute<SoapBodyAttribute>(property);
            if (header is null && body is null && property.AttributeProvider is MemberInfo reflected)
            {
                // A contract built by reflection: WCF's attributes, by name. (Generated metadata has them translated.)
                switch (ServiceModelAttributes.TranslateMember(reflected))
                {
                    case SoapHeaderAttribute translated:
                        header = translated;
                        break;
                    case SoapBodyAttribute translated:
                        body = translated;
                        break;
                }
            }

            if ((header is not null || body is not null) && typeof(SoapHeaderBlock).IsAssignableFrom(property.PropertyType))
            {
                throw new InvalidOperationException(
                    $"The member '{property.Name}' of message contract '{typeInfo.Type}' is a header block ('{property.PropertyType}'): declare it with the type of the header's value, " +
                    "which its converter writes and reads; [SoapHeader] sets the SOAP attributes.");
            }

            if (header is not null && body is not null)
            {
                throw new InvalidOperationException($"The member '{property.Name}' of message contract '{typeInfo.Type}' cannot be both [SoapHeader] and [SoapBody].");
            }

            if (header is null && body is null)
            {
                if (layout is not null)
                {
                    continue; // as in WCF, members that are not marked are not part of the message
                }

                throw new InvalidOperationException(
                    $"The member '{property.Name}' of message contract '{typeInfo.Type}' must be marked [SoapHeader] or [SoapBody] (or [XmlIgnore]).");
            }

            // WCF's layout: a header or part is named after its member, in the service contract's namespace.
            string? name = header is not null ? header.Name : body!.Name;
            string? ns = header is not null ? header.Namespace : body!.Namespace;
            if (layout is not null)
            {
                name ??= property.MemberName;
                ns ??= defaultNamespace;
            }

            if (header is not null)
            {
                bool isArray = header is SoapHeaderArrayAttribute;
                if (isArray && !property.PropertyType.IsArray)
                {
                    throw new InvalidOperationException(
                        $"The [SoapHeaderArray] / [MessageHeaderArray] member '{property.Name}' of message contract '{typeInfo.Type}' must be an array, not '{property.PropertyType}'.");
                }

                if (layout is not null && !isArray)
                {
                    CheckHeaderElementName(typeInfo, property, name!);
                }

                var member = new SoapMessageMember(property, name, ns, header.MustUnderstand, header.Actor, header.Relay, isArray, order: -1);
                if (layout is not null && !isArray && !member.IsRaw && !member.IsAddressing &&
                    XmlMemberElementMapping.Create(typeInfo, property, name!, ns!) is { IsInline: false } headerMapping)
                {
                    // WCF's XmlSerializer format: [XmlElement]'s DataType and IsNullable, a Nullable<T> as xsi:nil.
                    member.ElementMapping = headerMapping;
                }

                if (member.IsAddressing)
                {
                    if (header.Name is not null || header.Namespace is not null || header.MustUnderstand || header.Actor is not null || header.Relay || isArray)
                    {
                        throw new InvalidOperationException(
                            $"The WsAddressingHeaders member '{property.Name}' of message contract '{typeInfo.Type}' is written as several header blocks: " +
                            "[SoapHeader] cannot set Name, Namespace, MustUnderstand, Actor or Relay on it (use WsAddressingHeaders.MustUnderstand).");
                    }

                    if (Addressing is not null)
                    {
                        throw new InvalidOperationException($"The message contract '{typeInfo.Type}' has more than one WsAddressingHeaders member.");
                    }

                    Addressing = member;
                }

                headers.Add(member);
                continue;
            }

            var bodyMember = new SoapMessageMember(property, name, ns, mustUnderstand: false, actor: null, relay: false, isArray: false, order: body!.Order);
            if (bodyMember.IsAddressing)
            {
                throw new InvalidOperationException($"The [SoapBody] member '{property.Name}' of message contract '{typeInfo.Type}' cannot be a header block type.");
            }

            if (layout is not null)
            {
                if (property.PropertyType == typeof(SoapFault))
                {
                    throw new InvalidOperationException(
                        $"The body part '{property.Name}' of message contract '{typeInfo.Type}' cannot be a SoapFault: a fault is the whole body (use a message contract without [SoapMessageContract]).");
                }

                if (!bodyMember.IsRaw)
                {
                    // WCF's XmlSerializer format: the member's System.Xml.Serialization attributes apply to the part, with the
                    // part's name and namespace as the defaults ([XmlElement], [XmlArray] / [XmlArrayItem], nil rules).
                    bodyMember.ElementMapping = XmlMemberElementMapping.Create(typeInfo, property, name!, ns!);
                }

                parts.Add(bodyMember);
            }
            else
            {
                if (Body is not null)
                {
                    throw new InvalidOperationException($"The message contract '{typeInfo.Type}' has more than one [SoapBody] member.");
                }

                Body = bodyMember;
            }
        }

        if (layout is not null)
        {
            CheckUniqueNames(typeInfo, headers, member => member.IsAddressing);
            CheckUniqueNames(typeInfo, parts, _ => false);

            // As WCF: headers by namespace, then name (the WS-Addressing member first); parts by Order, then by name (ordinal).
            headers.Sort(static (a, b) =>
            {
                if (a.IsAddressing || b.IsAddressing)
                {
                    return a.IsAddressing == b.IsAddressing ? 0 : a.IsAddressing ? -1 : 1;
                }

                int byNamespace = string.CompareOrdinal(a.Namespace, b.Namespace);
                return byNamespace != 0 ? byNamespace : string.CompareOrdinal(a.LocalName, b.LocalName);
            });
            parts.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : string.CompareOrdinal(a.LocalName, b.LocalName));
            Parts = parts.ToArray();
            if (layout.IsWrapped)
            {
                WrapperName = string.IsNullOrEmpty(layout.WrapperName) ? typeInfo.Type.Name : layout.WrapperName;
                WrapperNamespace = layout.WrapperNamespace ?? defaultNamespace;
            }
        }

        Headers = headers.ToArray();
        for (int i = 0; i < Headers.Length; i++)
        {
            Headers[i].Index = i;
        }

        if (Parts is not null)
        {
            for (int i = 0; i < Parts.Length; i++)
            {
                Parts[i].Index = i;
            }
        }
    }

    public XmlTypeInfo TypeInfo { get; }

    public SoapMessageMember[] Headers { get; }

    /// <summary>The body member of a contract without WCF's layout, or null.</summary>
    public SoapMessageMember? Body { get; }

    /// <summary>The body parts in order, with WCF's layout (<see cref="SoapMessageContractAttribute"/>); otherwise null.</summary>
    public SoapMessageMember[]? Parts { get; }

    /// <summary>The local name of the element that wraps the body parts, or null when they are not wrapped.</summary>
    public string? WrapperName { get; }

    /// <summary>The namespace of the wrapper element.</summary>
    public string? WrapperNamespace { get; }

    /// <summary>The <see cref="WsAddressingHeaders"/> header member, or null.</summary>
    public SoapMessageMember? Addressing { get; }

    public static SoapMessageContract Get(XmlTypeInfo typeInfo) => s_cache.GetValue(typeInfo, static t => new SoapMessageContract(t));

    private static T? GetAttribute<T>(XmlPropertyInfo property) where T : Attribute
    {
        object[]? attributes = property.AttributeProvider?.GetCustomAttributes(typeof(T), inherit: true);
        return attributes is { Length: > 0 } ? (T)attributes[0] : null;
    }

    /// <summary>
    /// As WCF's XmlSerializer format: a header's <c>[XmlElement]</c> / <c>[XmlArray]</c> may not name its element other than
    /// the header (<c>MessageHeader.Name</c> or the member name).
    /// </summary>
    private static void CheckHeaderElementName(XmlTypeInfo typeInfo, XmlPropertyInfo property, string headerName)
    {
        if (property.SourceMetadata is not { } metadata)
        {
            return;
        }

        string? elementName = null;
        Serialization.XmlElementAttribute[] elements = metadata.GetAttributes<Serialization.XmlElementAttribute>();
        if (elements.Length == 1 && elements[0].ElementName.Length > 0)
        {
            elementName = elements[0].ElementName;
        }
        else if (metadata.GetAttribute<Serialization.XmlArrayAttribute>() is { ElementName.Length: > 0 } array)
        {
            elementName = array.ElementName;
        }

        if (elementName is not null && elementName != headerName)
        {
            throw new InvalidOperationException(
                $"Header name mismatch in member {property.MemberName} of type {typeInfo.Type}. The header name is {headerName}; the element name of its [XmlElement] or [XmlArray] is {elementName}. As in WCF, they must be the same.");
        }
    }

    /// <summary>
    /// As WCF (<c>InvalidMessageContractException</c>): two headers, or two body parts, may not have the same name and
    /// namespace, also when a base and a derived class declare them.
    /// </summary>
    private static void CheckUniqueNames(XmlTypeInfo typeInfo, List<SoapMessageMember> members, Func<SoapMessageMember, bool> unnamed)
    {
        var seen = new HashSet<(string, string)>();
        foreach (SoapMessageMember member in members)
        {
            if (!unnamed(member) && !seen.Add((member.LocalName, member.Namespace)))
            {
                throw new InvalidOperationException(
                    $"Message part {member.LocalName} in namespace {member.Namespace} appears more than once in the message contract '{typeInfo.Type}'.");
            }
        }
    }
}

/// <summary>A header or body member of a message contract.</summary>
internal sealed class SoapMessageMember
{
    private readonly string? _name;
    private readonly string? _namespace;
    private XmlTypeInfo? _contentType;

    public SoapMessageMember(XmlPropertyInfo property, string? name, string? ns, bool mustUnderstand, string? actor, bool relay, bool isArray, int order)
    {
        Property = property;
        _name = name;
        _namespace = ns;
        MustUnderstand = mustUnderstand;
        Actor = actor;
        Relay = relay;
        IsArray = isArray;
        Order = order;
        ItemType = isArray ? property.PropertyType.GetElementType()! : property.PropertyType;
        IsRaw = ItemType == typeof(XmlElementNode);
        IsAddressing = property.PropertyType == typeof(WsAddressingHeaders);
    }

    /// <summary>The member is <see cref="WsAddressingHeaders"/>: written as several header blocks and read from them.</summary>
    public bool IsAddressing { get; }

    public XmlPropertyInfo Property { get; }

    /// <summary>The position of the member in <see cref="SoapMessageContract.Headers"/> or <see cref="SoapMessageContract.Parts"/>.</summary>
    public int Index { get; set; }

    public bool MustUnderstand { get; }

    public string? Actor { get; }

    public bool Relay { get; }

    /// <summary>A header array (<see cref="SoapHeaderArrayAttribute"/>): each item is a header block of its own.</summary>
    public bool IsArray { get; }

    /// <summary>
    /// The elements of a body part or header with WCF's layout (not an <see cref="XmlElementNode"/>, a header array or
    /// WS-Addressing): the member's System.Xml.Serialization attributes, with the part's name and namespace as the defaults;
    /// null otherwise.
    /// </summary>
    public XmlMemberElementMapping? ElementMapping { get; set; }

    /// <summary>Whether the reader is on one of the member's elements.</summary>
    public bool MatchesElement(ref Utf8XmlReader reader) => ElementMapping is { } mapping ? mapping.Matches(ref reader) : Matches(ref reader);

    /// <summary>The sort key of a body part.</summary>
    public int Order { get; }

    /// <summary>The type of the elements: the member type, or the item type of a header array.</summary>
    public Type ItemType { get; }

    /// <summary>The elements are <see cref="XmlElementNode"/>: written and read as XML.</summary>
    public bool IsRaw { get; }

    /// <summary>Whether the element name or namespace is set (by the attribute, or by WCF's layout).</summary>
    public bool HasNameOverride => _name is not null || _namespace is not null;

    /// <summary>The contract of the elements' type.</summary>
    public XmlTypeInfo ContentType => _contentType ??= Property.Options.GetTypeInfo(ItemType);

    /// <summary>The local name of the member's element.</summary>
    public string LocalName =>
        _name ?? (IsRaw
            ? throw new InvalidOperationException($"The XmlElementNode member '{Property.Name}' of a message contract needs [SoapHeader(Name = ...)] or [SoapBody(Name = ...)] to be read.")
            : SoapContracts.LocalName(ContentType));

    /// <summary>The namespace of the member's element.</summary>
    public string Namespace => _namespace ?? (IsRaw ? string.Empty : ContentType.Namespace ?? string.Empty);

    public bool Matches(ref Utf8XmlReader reader) => reader.LocalNameEquals(LocalName) && reader.NamespaceUriEquals(Namespace);
}
