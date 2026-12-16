using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// A SOAP fault, for both versions: <c>faultcode</c> / <c>faultstring</c> / <c>faultactor</c> / <c>detail</c> (SOAP 1.1) and
/// <c>Code</c> (with subcodes) / <c>Reason</c> / <c>Node</c> / <c>Role</c> / <c>Detail</c> (SOAP 1.2).
/// </summary>
/// <remarks>
/// Information one version cannot carry is dropped when writing it: SOAP 1.1 has no subcodes, no <c>Node</c> and a single
/// reason text. A fault can also be a member of another type (<see cref="SoapFaultConverter"/>).
/// </remarks>
[XmlConverter(typeof(SoapConverterFactory))]
public sealed class SoapFault
{
    /// <summary>Creates a fault with the <see cref="SoapFaultCode.Receiver"/> code and no reason.</summary>
    public SoapFault()
    {
    }

    /// <summary>Creates a fault.</summary>
    public SoapFault(SoapFaultCode code, string reason, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(reason);

        Code = code;
        Reasons.Add(new SoapFaultReason(reason, language));
    }

    /// <summary>Gets or sets the fault code.</summary>
    public SoapFaultCode Code
    {
        get;
        set => field = value ?? throw new ArgumentNullException(nameof(value));
    } = SoapFaultCode.Receiver;

    /// <summary>Gets the reason texts (one per language in SOAP 1.2; SOAP 1.1 writes the first).</summary>
    public IList<SoapFaultReason> Reasons { get; } = new List<SoapFaultReason>();

    /// <summary>Gets or sets the first reason text ("" when there is none).</summary>
    public string Reason
    {
        get => Reasons.Count > 0 ? Reasons[0].Text : string.Empty;
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            if (Reasons.Count == 0)
            {
                Reasons.Add(new SoapFaultReason(value));
            }
            else
            {
                Reasons[0] = new SoapFaultReason(value, Reasons[0].Language);
            }
        }
    }

    /// <summary>Gets or sets the URI of the node that faulted (<c>Node</c>, SOAP 1.2 only).</summary>
    public string? Node { get; set; }

    /// <summary>Gets or sets the role of the node that faulted: <c>faultactor</c> (SOAP 1.1) or <c>Role</c> (SOAP 1.2).</summary>
    public string? Actor { get; set; }

    /// <summary>Gets the detail entries (the child elements of <c>detail</c> / <c>Detail</c>).</summary>
    public IList<XmlElementNode> Details { get; } = new List<XmlElementNode>();

    /// <summary>Gets the first detail entry whose element matches the root name of <paramref name="typeInfo"/>, deserialized.</summary>
    public bool TryGetDetail<T>(XmlTypeInfo<T> typeInfo, out T? detail)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        string localName = SoapContracts.LocalName(typeInfo);
        string ns = typeInfo.Namespace ?? string.Empty;
        foreach (XmlElementNode element in Details)
        {
            if (element.LocalName == localName && element.GetNamespaceUri() == ns)
            {
                detail = XmlSerializer.Deserialize<T>(element, typeInfo.Options);
                return true;
            }
        }

        detail = default;
        return false;
    }

    /// <summary>Gets the first detail entry of type <typeparamref name="T"/>, or the default when there is none.</summary>
    public T? GetDetail<T>(XmlTypeInfo<T> typeInfo) => TryGetDetail(typeInfo, out T? detail) ? detail : default;

    /// <summary>Gets the first detail entry of type <typeparamref name="T"/> (contract from <paramref name="options"/>), or the default.</summary>
    public T? GetDetail<T>(XmlSerializerOptions? options = null) =>
        GetDetail(SoapContracts.GetTypeInfo<T>(options ?? XmlSerializerOptions.Default));

    /// <summary>Adds a detail entry serialized from <paramref name="detail"/>.</summary>
    public void AddDetail<T>(T detail, XmlTypeInfo<T> typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        Details.Add(XmlNode.Parse(XmlSerializer.SerializeToUtf8Bytes(detail, typeInfo)));
    }

    /// <summary>Adds a detail entry serialized from <paramref name="detail"/> (contract from <paramref name="options"/>).</summary>
    public void AddDetail<T>(T detail, XmlSerializerOptions? options = null) =>
        AddDetail(detail, SoapContracts.GetTypeInfo<T>(options ?? XmlSerializerOptions.Default));

    /// <inheritdoc />
    public override string ToString() => Reason.Length == 0 ? Code.ToString() : $"{Code}: {Reason}";
}

/// <summary>A reason text of a fault, with its language (<c>xml:lang</c>).</summary>
public sealed class SoapFaultReason
{
    /// <summary>Creates a reason text.</summary>
    public SoapFaultReason(string text, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        Text = text;
        Language = language;
    }

    /// <summary>Gets the text.</summary>
    public string Text { get; }

    /// <summary>Gets the language (<c>xml:lang</c>); SOAP 1.2 requires one, so null is written as <c>en</c>.</summary>
    public string? Language { get; }

    /// <inheritdoc />
    public override string ToString() => Language is null ? Text : $"[{Language}] {Text}";
}

/// <summary>
/// A fault code: a qualified name with an optional subcode (SOAP 1.2). The standard codes are version neutral and are
/// written in each version's vocabulary (<see cref="Sender"/> is <c>Client</c> in SOAP 1.1, <see cref="Receiver"/> is
/// <c>Server</c>).
/// </summary>
public sealed class SoapFaultCode
{
    /// <summary>The message was malformed or incorrect (SOAP 1.1 <c>Client</c>).</summary>
    public static SoapFaultCode Sender { get; } = new SoapFaultCode("Sender");

    /// <summary>The receiver could not process a correct message (SOAP 1.1 <c>Server</c>).</summary>
    public static SoapFaultCode Receiver { get; } = new SoapFaultCode("Receiver");

    /// <summary>A header block with <c>mustUnderstand</c> was not understood.</summary>
    public static SoapFaultCode MustUnderstand { get; } = new SoapFaultCode("MustUnderstand");

    /// <summary>The envelope namespace (SOAP version) is not supported.</summary>
    public static SoapFaultCode VersionMismatch { get; } = new SoapFaultCode("VersionMismatch");

    /// <summary>The <c>encodingStyle</c> is not supported (SOAP 1.2).</summary>
    public static SoapFaultCode DataEncodingUnknown { get; } = new SoapFaultCode("DataEncodingUnknown");

    /// <summary>Creates a fault code.</summary>
    /// <param name="name">The local name.</param>
    /// <param name="namespaceUri">The namespace; null for a standard SOAP code (the envelope namespace when written).</param>
    /// <param name="subcode">The subcode (SOAP 1.2), or null.</param>
    public SoapFaultCode(string name, string? namespaceUri = null, SoapFaultCode? subcode = null)
    {
        ArgumentNullException.ThrowIfNull(name);

        Name = name;
        Namespace = namespaceUri;
        Subcode = subcode;
    }

    /// <summary>Gets the local name.</summary>
    public string Name { get; }

    /// <summary>Gets the namespace, or null for a standard SOAP code.</summary>
    public string? Namespace { get; }

    /// <summary>Gets the subcode, or null.</summary>
    public SoapFaultCode? Subcode { get; }

    /// <summary>Gets whether this is a standard SOAP code (in the envelope namespace).</summary>
    public bool IsStandard => Namespace is null;

    /// <summary>Returns a copy of this code with <paramref name="subcode"/>.</summary>
    public SoapFaultCode WithSubcode(SoapFaultCode? subcode) => new SoapFaultCode(Name, Namespace, subcode);

    /// <summary>Whether this code has the same name and namespace as <paramref name="other"/> (subcodes are not compared).</summary>
    public bool Matches(SoapFaultCode other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Name == other.Name && Namespace == other.Namespace;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        string text = Namespace is null ? Name : "{" + Namespace + "}" + Name;
        return Subcode is null ? text : text + "/" + Subcode;
    }

    /// <summary>The SOAP 1.1 name of a standard code (<c>Client</c>, <c>Server</c>, or the name itself).</summary>
    internal string GetSoap11Name() => Name switch
    {
        "Sender" => "Client",
        "Receiver" => "Server",
        _ => Name,
    };

    /// <summary>Whether <paramref name="name"/> is a standard SOAP 1.1 code.</summary>
    internal static bool IsSoap11StandardName(string name) => name is "Client" or "Server" or "MustUnderstand" or "VersionMismatch";

    /// <summary>The standard code for a SOAP 1.1 name (<c>Client</c> → <see cref="Sender"/>, <c>Server</c> → <see cref="Receiver"/>).</summary>
    internal static string FromSoap11Name(string name) => name switch
    {
        "Client" => "Sender",
        "Server" => "Receiver",
        _ => name,
    };
}

/// <summary>The exception thrown when a SOAP envelope that was read contains a fault.</summary>
public class SoapFaultException : Exception
{
    /// <summary>Creates the exception for a fault.</summary>
    public SoapFaultException(SoapFault fault, SoapVersion version)
        : base(fault?.Reason is { Length: > 0 } reason ? $"SOAP fault ({fault.Code}): {reason}" : $"SOAP fault ({fault?.Code}).")
    {
        ArgumentNullException.ThrowIfNull(fault);

        Fault = fault;
        Version = version;
    }

    /// <summary>Gets the fault.</summary>
    public SoapFault Fault { get; }

    /// <summary>Gets the SOAP version of the envelope.</summary>
    public SoapVersion Version { get; }

    /// <summary>Gets the type of the fault's detail (<see cref="SoapFaultException{TDetail}"/>), or null.</summary>
    public virtual Type? DetailType => null;

    /// <summary>
    /// Gets the fault to send for this exception: <see cref="Fault"/>, with the detail of a
    /// <see cref="SoapFaultException{TDetail}"/> added as a detail entry when the fault has none.
    /// </summary>
    /// <param name="contentOptions">The options the detail is serialized with (default <see cref="XmlSerializerOptions.Default"/>).</param>
    public virtual SoapFault GetFault(XmlSerializerOptions? contentOptions = null) => Fault;
}

/// <summary>
/// The exception thrown for a fault an operation declares (<see cref="SoapFaultContract{TDetail}"/>), with its detail:
/// the counterpart of WCF's <c>FaultException&lt;TDetail&gt;</c>.
/// </summary>
/// <typeparam name="TDetail">The type of the fault detail.</typeparam>
public class SoapFaultException<TDetail> : SoapFaultException
{
    /// <summary>Creates the exception for a fault and its detail.</summary>
    public SoapFaultException(SoapFault fault, SoapVersion version, TDetail detail)
        : base(fault, version)
    {
        Detail = detail;
    }

    /// <summary>Gets the fault detail.</summary>
    public TDetail Detail { get; }

    /// <inheritdoc/>
    public override Type? DetailType => typeof(TDetail);

    /// <inheritdoc/>
    public override SoapFault GetFault(XmlSerializerOptions? contentOptions = null)
    {
        lock (Fault) // an exception instance may be thrown by several requests
        {
            if (Fault.Details.Count == 0 && Detail is not null)
            {
                Fault.AddDetail(Detail, SoapContracts.GetTypeInfo<TDetail>(contentOptions ?? XmlSerializerOptions.Default));
            }
        }

        return Fault;
    }
}
