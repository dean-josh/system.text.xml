using System.Collections.Generic;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Soap;

/// <summary>Options for <see cref="SoapSerializer"/>.</summary>
/// <remarks>Like <see cref="XmlSerializerOptions"/>, an instance becomes read-only once it has been used.</remarks>
public sealed class SoapSerializerOptions
{
    private static SoapSerializerOptions? s_default;
    private bool _readOnly;

    /// <summary>Creates options with the defaults (SOAP 1.1, prefix <c>soap</c>).</summary>
    public SoapSerializerOptions()
    {
        KnownHeaders = new SoapKnownHeaders(this);
    }

    /// <summary>Copies the settings of <paramref name="options"/> into a new, mutable instance.</summary>
    public SoapSerializerOptions(SoapSerializerOptions options)
        : this()
    {
        ArgumentNullException.ThrowIfNull(options);

        Version = options.Version;
        EnvelopePrefix = options.EnvelopePrefix;
        SerializerOptions = options.SerializerOptions;
        MustUnderstandHandling = options.MustUnderstandHandling;
        KnownHeaders.CopyFrom(options.KnownHeaders);
    }

    /// <summary>Gets read-only default options.</summary>
    public static SoapSerializerOptions Default
    {
        get
        {
            SoapSerializerOptions? options = s_default;
            if (options is null)
            {
                options = new SoapSerializerOptions();
                options.MakeReadOnly();
                options = System.Threading.Interlocked.CompareExchange(ref s_default, options, null) ?? options;
            }

            return options;
        }
    }

    /// <summary>Gets or sets the version written when the envelope does not specify one, and used for message contracts.</summary>
    public SoapVersion Version
    {
        get;
        set
        {
            VerifyMutable();
            field = value is SoapVersion.Soap11 or SoapVersion.Soap12 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }
    } = SoapVersion.Soap11;

    /// <summary>Gets or sets the prefix of the envelope namespace (default <c>soap</c>). It cannot be empty, so body content in no namespace stays unprefixed.</summary>
    public string EnvelopePrefix
    {
        get;
        set
        {
            VerifyMutable();
            ArgumentNullException.ThrowIfNull(value);
            if (!IsValidPrefix(value))
            {
                throw new ArgumentException($"'{value}' is not a valid namespace prefix.", nameof(value));
            }

            field = value;
        }
    } = "soap";

    /// <summary>
    /// Gets or sets the options that serialize header and body content. Null uses the options of the
    /// <see cref="XmlTypeInfo{T}"/> passed to the serializer, or else <see cref="XmlSerializerOptions.Default"/>. Use a
    /// source-generated context's options for Native AOT.
    /// </summary>
    public XmlSerializerOptions? SerializerOptions
    {
        get;
        set
        {
            VerifyMutable();
            field = value;
        }
    }

    /// <summary>Gets the header types that are read as typed <see cref="SoapHeaderBlock{T}"/> values (others are kept as XML).</summary>
    public SoapKnownHeaders KnownHeaders { get; }

    /// <summary>
    /// Gets or sets how header blocks that are not understood but marked <c>mustUnderstand</c> are handled when reading; null
    /// (the default) for WCF's behavior when reading a message contract (<see cref="SoapMustUnderstandHandling.Throw"/>) and
    /// <see cref="SoapMustUnderstandHandling.Ignore"/> when reading a <see cref="SoapEnvelope{TBody}"/>, which keeps them.
    /// </summary>
    /// <remarks>
    /// A message contract understands its own headers, the <see cref="KnownHeaders"/>, and the WS-Addressing headers (which
    /// WCF's addressing layer processes).
    /// </remarks>
    public SoapMustUnderstandHandling? MustUnderstandHandling
    {
        get;
        set
        {
            VerifyMutable();
            field = value;
        }
    }

    private static bool IsValidPrefix(string prefix)
    {
        if (prefix.Length == 0 || prefix.StartsWith("xml", StringComparison.OrdinalIgnoreCase) || !XmlConvert.IsStartNCNameChar(prefix[0]))
        {
            return false;
        }

        foreach (char c in prefix)
        {
            if (!XmlConvert.IsNCNameChar(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Gets whether the options can no longer be changed.</summary>
    public bool IsReadOnly => _readOnly;

    /// <summary>Makes the options read-only.</summary>
    public void MakeReadOnly() => _readOnly = true;

    internal void VerifyMutable()
    {
        if (_readOnly)
        {
            throw new InvalidOperationException("This SoapSerializerOptions instance is read-only or has already been used.");
        }
    }

    /// <summary>The options for content: these options' <see cref="SerializerOptions"/>, else <paramref name="fallback"/>, else the default.</summary>
    internal XmlSerializerOptions GetContentOptions(XmlSerializerOptions? fallback)
    {
        MakeReadOnly();
        return SerializerOptions ?? fallback ?? XmlSerializerOptions.Default;
    }
}

/// <summary>How a header block marked <c>mustUnderstand</c> that the reader does not know is handled.</summary>
public enum SoapMustUnderstandHandling
{
    /// <summary>It is kept as a <see cref="SoapRawHeaderBlock"/> (message contracts skip it).</summary>
    Ignore = 0,

    /// <summary>
    /// Reading throws a <see cref="SoapFaultException"/> with the <see cref="SoapFaultCode.MustUnderstand"/> code, when the
    /// block targets this node (no actor/role, <c>next</c> or <c>ultimateReceiver</c>).
    /// </summary>
    Throw = 1,
}

/// <summary>
/// The header types that <see cref="SoapSerializer"/> reads as typed <see cref="SoapHeaderBlock{T}"/> values (other header
/// blocks are kept as XML): each is matched by its element name and read by the converter of its type.
/// </summary>
public sealed class SoapKnownHeaders
{
    private readonly SoapSerializerOptions _owner;
    private readonly List<SoapKnownHeader> _headers = new List<SoapKnownHeader>();

    internal SoapKnownHeaders(SoapSerializerOptions owner) => _owner = owner;

    /// <summary>Gets the number of header types.</summary>
    public int Count => _headers.Count;

    /// <summary>Adds a header type, matched by the root name of its contract from the content serializer options.</summary>
    public void Add<T>()
    {
        RejectHeaderBlock<T>();
        _owner.VerifyMutable();
        _headers.Add(new SoapKnownHeader<T>(null, null, null));
    }

    /// <summary>Adds a header type with its contract (for example from a source-generated context), matched by its root name.</summary>
    public void Add<T>(XmlTypeInfo<T> typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        RejectHeaderBlock<T>();
        _owner.VerifyMutable();
        _headers.Add(new SoapKnownHeader<T>(typeInfo, null, null));
    }

    /// <summary>
    /// Adds a header type read from elements named <paramref name="localName"/> in <paramref name="namespaceUri"/>, with the
    /// converter of <typeparamref name="T"/> (no contract needed). The blocks read keep the name and prefix of their element.
    /// </summary>
    /// <param name="localName">The local name of the header elements.</param>
    /// <param name="namespaceUri">The namespace of the header elements ("" for none).</param>
    /// <param name="typeInfo">The contract whose converter and options to use, or null for the converter of the content options.</param>
    public void Add<T>(string localName, string namespaceUri, XmlTypeInfo<T>? typeInfo = null)
    {
        ArgumentNullException.ThrowIfNull(localName);
        ArgumentNullException.ThrowIfNull(namespaceUri);

        RejectHeaderBlock<T>();
        _owner.VerifyMutable();
        _headers.Add(new SoapKnownHeader<T>(typeInfo, localName, namespaceUri));
    }

    private static void RejectHeaderBlock<T>()
    {
        if (typeof(SoapHeaderBlock).IsAssignableFrom(typeof(T)))
        {
            throw new ArgumentException($"'{typeof(T)}' is a header block, not header content: register the type of the header's value.");
        }
    }

    internal IReadOnlyList<SoapKnownHeader> Items => _headers;

    internal void CopyFrom(SoapKnownHeaders other) => _headers.AddRange(other._headers);
}

/// <summary>A known header type: matches the element it is read from, and reads it as a typed block.</summary>
internal abstract class SoapKnownHeader
{
    /// <summary>Whether the reader is on an element of this header (its start tag).</summary>
    public abstract bool Matches(ref Utf8XmlReader reader, XmlSerializerOptions options);

    /// <summary>Reads the element the reader is on (left on its end tag).</summary>
    public abstract SoapHeaderBlock Read(ref Utf8XmlReader reader, XmlSerializerOptions options);
}

/// <summary>A header type written and read by its converter (<see cref="SoapHeaderBlock{T}"/>).</summary>
internal sealed class SoapKnownHeader<T>(XmlTypeInfo<T>? typeInfo, string? localName, string? namespaceUri) : SoapKnownHeader
{
    private XmlTypeInfo GetTypeInfo(XmlSerializerOptions options) => typeInfo ?? SoapContracts.GetTypeInfo<T>(options);

    public override bool Matches(ref Utf8XmlReader reader, XmlSerializerOptions options) =>
        localName is null
            ? SoapContracts.IsRootElement(ref reader, GetTypeInfo(options))
            : reader.LocalNameEquals(localName) && reader.NamespaceUriEquals(namespaceUri!);

    public override SoapHeaderBlock Read(ref Utf8XmlReader reader, XmlSerializerOptions options)
    {
        if (localName is null)
        {
            object? value = SoapContent.ReadValue(ref reader, GetTypeInfo(options));
            return new SoapHeaderBlock<T>(value is null ? default! : (T)value, typeInfo);
        }

        string prefix = SoapContent.GetPrefix(ref reader);
        XmlSerializerOptions contentOptions = typeInfo?.Options ?? options;
        XmlConverter converter = typeInfo?.Converter ?? contentOptions.GetConverterInternal(typeof(T));
        object? read = SoapContent.ReadValue(ref reader, typeof(T), converter, contentOptions);
        return new SoapHeaderBlock<T>(read is null ? default! : (T)read, localName, namespaceUri!, prefix, typeInfo);
    }
}
