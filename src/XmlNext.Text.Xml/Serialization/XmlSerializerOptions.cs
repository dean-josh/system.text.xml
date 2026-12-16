using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Converters;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml;

/// <summary>
/// Provides options to be used with <see cref="XmlSerializer"/>. Counterpart of <c>JsonSerializerOptions</c>.
/// </summary>
/// <remarks>
/// Options instances cache contracts and converters. Reuse them; an instance becomes read-only once it has been used.
/// </remarks>
public sealed class XmlSerializerOptions
{
    private static XmlSerializerOptions? s_default;
    private static XmlSerializerOptions? s_strict;

    private readonly ConcurrentDictionary<Type, XmlTypeInfo> _typeInfoCache = new();
    private readonly ConcurrentDictionary<Type, XmlConverter> _converterCache = new();
    private readonly ConverterList _converters;

    private volatile bool _isReadOnly;
    private IXmlTypeInfoResolver? _typeInfoResolver;
    private XmlTypeInfoResolverChain? _resolverChain;

    /// <summary>Initializes a new instance with default settings.</summary>
    public XmlSerializerOptions()
    {
        _converters = new ConverterList(this);
    }

    /// <summary>
    /// Initializes a new instance with the settings of a preset. Counterpart of
    /// <c>JsonSerializerOptions(JsonSerializerDefaults)</c>.
    /// </summary>
    public XmlSerializerOptions(XmlSerializerDefaults defaults) : this()
    {
        switch (defaults)
        {
            case XmlSerializerDefaults.General:
                break;
            case XmlSerializerDefaults.Strict:
                UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow;
                AllowDuplicateElements = false;
                ValidateDataTypes = true;
                RespectNullableAnnotations = true;
                RespectRequiredConstructorParameters = true;
                break;
            case XmlSerializerDefaults.SystemXml:
                SystemXmlRules = true;
                WriteXmlDeclaration = true;
                WriteIndented = true;
                Namespaces = new XmlSerializerNamespaces
                {
                    { "xsi", XmlNamespaces.Xsi },
                    { "xsd", XmlNamespaces.Xsd },
                };
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(defaults));
        }
    }

    /// <summary>Copies the settings (not the caches) of another instance.</summary>
    public XmlSerializerOptions(XmlSerializerOptions options) : this()
    {
        ArgumentNullException.ThrowIfNull(options);

        foreach (XmlConverter converter in options._converters)
        {
            _converters.Add(converter);
        }

        TypeInfoResolver = options.TypeInfoResolver is XmlTypeInfoResolverChain chain ? XmlTypeInfoResolver.Combine([.. chain]) : options.TypeInfoResolver;
        PropertyNamingPolicy = options.PropertyNamingPolicy;
        DefaultIgnoreCondition = options.DefaultIgnoreCondition;
        IgnoreReadOnlyProperties = options.IgnoreReadOnlyProperties;
        IgnoreReadOnlyFields = options.IgnoreReadOnlyFields;
        IncludeFields = options.IncludeFields;
        SystemXmlRules = options.SystemXmlRules;
        DataContractRules = options.DataContractRules;
        MaxDepth = options.MaxDepth;
        DefaultBufferSize = options.DefaultBufferSize;
        MaxBufferSize = options.MaxBufferSize;
        MaxDocumentSize = options.MaxDocumentSize;
        UnmappedMemberHandling = options.UnmappedMemberHandling;
        UnknownTypeHandling = options.UnknownTypeHandling;
        OnUnmappedNode = options.OnUnmappedNode;
        AllowDuplicateElements = options.AllowDuplicateElements;
        ValidateDataTypes = options.ValidateDataTypes;
        PreferredObjectCreationHandling = options.PreferredObjectCreationHandling;
        RespectNullableAnnotations = options.RespectNullableAnnotations;
        RespectRequiredConstructorParameters = options.RespectRequiredConstructorParameters;
        WriteIndented = options.WriteIndented;
        IndentCharacter = options.IndentCharacter;
        IndentSize = options.IndentSize;
        NewLine = options.NewLine;
        WriteXmlDeclaration = options.WriteXmlDeclaration;
        DocumentTypeHandling = options.DocumentTypeHandling;
        Namespaces = options.Namespaces;
        ReadCommentHandling = options.ReadCommentHandling;
        XmlDeclarationStandalone = options.XmlDeclarationStandalone;
        WriteNullAsNil = options.WriteNullAsNil;
        NamespaceHandling = options.NamespaceHandling;
        IgnoreNamespacesOnRead = options.IgnoreNamespacesOnRead;
        ReferenceHandler = options.ReferenceHandler;
    }

    /// <summary>Gets a read-only, singleton instance that uses the default configuration.</summary>
    public static XmlSerializerOptions Default
    {
        get
        {
            XmlSerializerOptions? options = s_default;
            if (options is null)
            {
                options = new XmlSerializerOptions();
                options.MakeReadOnly();
                options = System.Threading.Interlocked.CompareExchange(ref s_default, options, null) ?? options;
            }

            return options;
        }
    }

    /// <summary>
    /// Gets a read-only, singleton instance of the <see cref="XmlSerializerDefaults.Strict"/> preset: unmapped elements and
    /// attributes, duplicate elements, null for non-nullable members and missing required constructor parameters are
    /// errors. Counterpart of <c>JsonSerializerOptions.Strict</c>.
    /// </summary>
    public static XmlSerializerOptions Strict
    {
        get
        {
            XmlSerializerOptions? options = s_strict;
            if (options is null)
            {
                options = new XmlSerializerOptions(XmlSerializerDefaults.Strict);
                options.MakeReadOnly();
                options = System.Threading.Interlocked.CompareExchange(ref s_strict, options, null) ?? options;
            }

            return options;
        }
    }

    // ------------------------------------------------------------------ settings

    /// <summary>Gets the list of user-defined converters (consulted before the built-in converters).</summary>
    public IList<XmlConverter> Converters => _converters;

    /// <summary>
    /// Gets or sets the contract resolver. Default: null, which uses a <see cref="DefaultXmlTypeInfoResolver"/>.
    /// Setting it also replaces the contents of <see cref="TypeInfoResolverChain"/>.
    /// </summary>
    public IXmlTypeInfoResolver? TypeInfoResolver
    {
        get => _typeInfoResolver;
        set
        {
            VerifyMutable();
            _resolverChain?.Reset(value);
            _typeInfoResolver = value;
        }
    }

    /// <summary>
    /// Gets the list of contract resolvers, consulted in order (the first that returns a contract wins).
    /// Kept in sync with <see cref="TypeInfoResolver"/>. Counterpart of <c>JsonSerializerOptions.TypeInfoResolverChain</c>.
    /// </summary>
    public IList<IXmlTypeInfoResolver> TypeInfoResolverChain
    {
        get
        {
            if (_resolverChain is null)
            {
                var chain = new XmlTypeInfoResolverChain(this);
                chain.Reset(_typeInfoResolver);
                _resolverChain = chain;
            }

            return _resolverChain;
        }
    }

    /// <summary>Called by <see cref="XmlTypeInfoResolverChain"/> after the chain was changed.</summary>
    internal void OnResolverChainChanged() => _typeInfoResolver = _resolverChain!.Count == 0 ? null : _resolverChain;

    /// <summary>
    /// Gets or sets how object references are handled. Default: null (shared references are written in full each time;
    /// a cycle fails with "possible object cycle"). Use <see cref="XmlReferenceHandler.Preserve"/> to write shared objects
    /// once with <c>z:Id</c>/<c>z:Ref</c>, or <see cref="XmlReferenceHandler.IgnoreCycles"/> to write cycles as null.
    /// Counterpart of <c>JsonSerializerOptions.ReferenceHandler</c>.
    /// </summary>
    public XmlReferenceHandler? ReferenceHandler { get; set { VerifyMutable(); field = value; } }

    /// <summary>Gets or sets the policy used to convert member names to XML names. Default: null (names unchanged).</summary>
    public XmlNamingPolicy? PropertyNamingPolicy { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets when members are ignored on serialization. Default: <see cref="XmlIgnoreCondition.WhenWritingNull"/>
    /// (XML has no null literal; set <see cref="WriteNullAsNil"/> or use <see cref="XmlIgnoreCondition.Never"/> to write <c>xsi:nil</c>).
    /// </summary>
    public XmlIgnoreCondition DefaultIgnoreCondition
    {
        get;
        set
        {
            VerifyMutable();
            if (value == XmlIgnoreCondition.Always)
            {
                throw new ArgumentException("XmlIgnoreCondition.Always is not a valid default ignore condition.", nameof(value));
            }

            field = value;
        }
    } = XmlIgnoreCondition.WhenWritingNull;

    /// <summary>Gets or sets whether properties without a public setter are ignored.</summary>
    public bool IgnoreReadOnlyProperties { get; set { VerifyMutable(); field = value; } }

    /// <summary>Gets or sets whether read-only fields are ignored (only relevant with <see cref="IncludeFields"/>).</summary>
    public bool IgnoreReadOnlyFields { get; set { VerifyMutable(); field = value; } }

    /// <summary>Gets or sets whether public fields are serialized.</summary>
    public bool IncludeFields { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets whether every type follows System.Xml's <c>XmlSerializer</c> rules. Types that carry
    /// System.Xml.Serialization attributes (xsd.exe and dotnet-svcutil models) always do. The rules:
    /// <list type="bullet">
    /// <item>Members are the public fields that are not read-only and the public properties with a public getter and setter,
    /// or a getter only for a collection (which is then filled in place); per class, fields come before properties.</item>
    /// <item>A null <see cref="Nullable{T}"/> element is written as <c>xsi:nil</c>, unless <c>IsNullable</c> is set to false.</item>
    /// <item><c>char</c> is written as its number; <c>object</c> members read without <c>xsi:type</c> are
    /// <c>System.Xml.XmlNode[]</c>, and an <c>xsi:type</c> of an included type gives that type.</item>
    /// <item><c>{Member}Specified</c> and <c>ShouldSerialize{Member}()</c> decide whether a member is written.</item>
    /// </list>
    /// Default: false (the System.Text.Json conventions for other types).
    /// </summary>
    public bool SystemXmlRules { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets whether every type is serialized with DataContractSerializer's rules (WCF's default format); types marked
    /// <c>[DataContract]</c> or <c>[CollectionDataContract]</c> (System.Runtime.Serialization) always are. The rules:
    /// <list type="bullet">
    /// <item>A <c>[DataContract]</c> type's members are its <c>[DataMember]</c> fields and properties (of any visibility);
    /// other types' are their public fields and public read/write properties, without <c>[IgnoreDataMember]</c>.</item>
    /// <item>Names: <c>[DataContract(Name, Namespace)]</c> and <c>[DataMember(Name)]</c>, otherwise the type and member names,
    /// in <c>http://schemas.datacontract.org/2004/07/{CLR namespace}</c> (or the assembly's <c>[ContractNamespace]</c>);
    /// each class's members are in its own namespace.</item>
    /// <item>Order: base class members first; then by <c>[DataMember(Order)]</c> (members without one first), then by name.</item>
    /// <item>A null member is written as <c>xsi:nil</c>, unless <c>EmitDefaultValue = false</c> (then a member with its
    /// default value is not written); <c>IsRequired</c> members must be present when reading.</item>
    /// <item>Collections are <c>ArrayOf{item}</c>, with items named after their type, in the Arrays namespace
    /// (<c>http://schemas.microsoft.com/2003/10/Serialization/Arrays</c>) for primitive items.</item>
    /// <item><c>char</c> is written as its number, <see cref="DateTimeOffset"/> as its <c>DateTime</c> (UTC) and
    /// <c>OffsetMinutes</c>, enums by name (<c>[EnumMember(Value)]</c> in a <c>[DataContract]</c> enum).</item>
    /// </list>
    /// Default: false.
    /// </summary>
    public bool DataContractRules { get; set { VerifyMutable(); field = value; } }

    /// <summary>Gets or sets the maximum object depth. 0 means the default of 64.</summary>
    public int MaxDepth
    {
        get;
        set
        {
            VerifyMutable();
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Max depth must be non-negative.");
            }

            field = value;
        }
    }

    internal int EffectiveMaxDepth => MaxDepth == 0 ? XmlConstants.DefaultMaxDepth : MaxDepth;

    /// <summary>
    /// Gets or sets the size of the buffers used when reading from or writing to a stream or pipe, in bytes. Default 16 KB.
    /// Streaming serialization flushes when 90% of it is filled.
    /// </summary>
    public int DefaultBufferSize
    {
        get;
        set
        {
            VerifyMutable();
            if (value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "The buffer size must be positive.");
            }

            field = value;
        }
    } = 16 * 1024;

    /// <summary>
    /// Gets or sets the most unread input, in bytes, buffered while reading from a stream or pipe: the largest single
    /// token (a text node, an attribute value, a start tag) or element that a converter reads whole (a DOM member, an any
    /// element, an <c>IXmlSerializable</c>) can be no larger. Default 64 MB; 0 means no limit. Larger input causes an
    /// <see cref="XmlException"/> instead of buffering without bound. In-memory input (strings, spans) is not limited.
    /// </summary>
    public int MaxBufferSize
    {
        get;
        set
        {
            VerifyMutable();
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "The maximum buffer size must be non-negative.");
            }

            field = value;
        }
    } = XmlConstants.DefaultMaxBufferSize;

    /// <summary>
    /// Gets or sets the largest document, in bytes, read from a stream or pipe. 0 (the default) means no limit. Longer
    /// input causes an <see cref="XmlException"/>. Streaming deserialization uses bounded memory without this limit
    /// (see <see cref="MaxBufferSize"/>); set it to bound the work one document can cause.
    /// </summary>
    public long MaxDocumentSize
    {
        get;
        set
        {
            VerifyMutable();
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "The maximum document size must be non-negative.");
            }

            field = value;
        }
    }

    /// <summary>Gets or sets how elements and attributes without a matching member are handled.</summary>
    public XmlUnmappedMemberHandling UnmappedMemberHandling { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets what an <see cref="object"/> member (or root) is read as when its element has no <c>xsi:type</c> of a
    /// known primitive: a read-only <see cref="XmlNext.Text.Xml.XmlElement"/> (default) or a mutable
    /// <see cref="Nodes.XmlElementNode"/>. Counterpart of <c>JsonSerializerOptions.UnknownTypeHandling</c>. Under
    /// <see cref="SystemXmlRules"/> such members are <c>System.Xml.XmlNode[]</c>, as with XmlSerializer.
    /// </summary>
    public XmlUnknownTypeHandling UnknownTypeHandling { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets what is told about content skipped because nothing maps it, with <see cref="XmlUnmappedMemberHandling.Skip"/>
    /// (the counterpart of the <c>UnknownElement</c> / <c>UnknownAttribute</c> / <c>UnknownNode</c> events of System.Xml's
    /// XmlSerializer): elements without a member (and repeated elements of single-valued members), attributes without a
    /// member, and text in elements without a text member, of objects and collections. Content captured by
    /// <see cref="XmlAnyElementAttribute"/> / <see cref="XmlAnyAttributeAttribute"/>, namespace declarations and the
    /// reserved <c>xsi:</c>, <c>xml:</c> and reference attributes are not reported, nor are attributes of a collection's
    /// wrapper element and what <c>DeserializeAsyncEnumerable</c> passes over between items. Default: null (nothing is reported).
    /// </summary>
    /// <remarks>
    /// The handler runs while the value is read, once per skipped node, in document order; an exception it throws stops
    /// deserialization. Through the System.Xml <c>XmlReader</c> overloads, the positions are those of the serializer's
    /// internal UTF-8 copy, not of the original text.
    /// </remarks>
    public Action<XmlUnmappedNode>? OnUnmappedNode { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets whether an element may appear again for a member that takes a single value: every member except
    /// <c>[XmlElement]</c> inline collections, whose items are repeated elements (a wrapped collection is one element). Default:
    /// true, which behaves as System.Xml's XmlSerializer: the first element is read and the later ones are treated as
    /// unmapped (ignored, captured by <see cref="XmlAnyElementAttribute"/>, or rejected by
    /// <see cref="XmlUnmappedMemberHandling.Disallow"/>). When false, a duplicate throws <see cref="XmlException"/>.
    /// Counterpart of <c>JsonSerializerOptions.AllowDuplicateProperties</c>.
    /// </summary>
    public bool AllowDuplicateElements { get; set { VerifyMutable(); field = value; } } = true;

    /// <summary>
    /// Gets or sets whether string members with an XML Schema <c>DataType</c> (<see cref="XmlElementAttribute.DataType"/> and
    /// the other member attributes) are checked against the type's lexical rules: for example a <c>token</c>, an
    /// <c>NCName</c>, a <c>language</c> code, an <c>integer</c> written as text, a <c>gYear</c> or a <c>duration</c>. When
    /// true, the schema's whitespace rule is applied on read (the value read is the normalized one) and a value that does not
    /// match throws <see cref="XmlException"/> on read and <see cref="InvalidOperationException"/> on write. Default: false,
    /// which behaves as System.Xml's XmlSerializer: the text is kept as written. Members of other types (numbers, dates,
    /// <see cref="System.Xml.XmlQualifiedName"/>) are always checked by their parsers. Set by <see cref="XmlSerializerDefaults.Strict"/>.
    /// </summary>
    public bool ValidateDataTypes { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets the preferred handling of object and collection members on deserialization: replace them with new
    /// instances (default) or populate the existing instances. Members that cannot be populated (no getter, immutable
    /// collections, simple values) are replaced. Counterpart of <c>JsonSerializerOptions.PreferredObjectCreationHandling</c>.
    /// </summary>
    public XmlObjectCreationHandling PreferredObjectCreationHandling { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets whether nullable reference type annotations are enforced: serializing null from a non-nullable member,
    /// or deserializing <c>xsi:nil</c> into one (including constructor parameters), throws <see cref="XmlException"/>.
    /// Default: false. Counterpart of <c>JsonSerializerOptions.RespectNullableAnnotations</c>.
    /// </summary>
    public bool RespectNullableAnnotations { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets whether constructor parameters without a default value are required: deserializing XML that does not
    /// contain them throws <see cref="XmlException"/>. Default: false (missing parameters get their default value).
    /// Counterpart of <c>JsonSerializerOptions.RespectRequiredConstructorParameters</c>.
    /// </summary>
    public bool RespectRequiredConstructorParameters { get; set { VerifyMutable(); field = value; } }

    /// <summary>Gets or sets whether the output is indented.</summary>
    public bool WriteIndented { get; set { VerifyMutable(); field = value; } }

    /// <summary>Gets or sets the indentation character (space or tab).</summary>
    public char IndentCharacter
    {
        get;
        set
        {
            VerifyMutable();
            if (value is not (' ' or '\t'))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Supported indent characters are space and horizontal tab.");
            }

            field = value;
        }
    } = ' ';

    /// <summary>Gets or sets the number of indent characters per level.</summary>
    public int IndentSize
    {
        get;
        set
        {
            VerifyMutable();
            if (value < 0 || value > 127)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Indent size must be between 0 and 127.");
            }

            field = value;
        }
    } = 2;

    /// <summary>Gets or sets the new line string used when indenting.</summary>
    public string NewLine
    {
        get;
        set
        {
            VerifyMutable();
            if (value != "\n" && value != "\r\n")
            {
                throw new ArgumentOutOfRangeException(nameof(value), "New line must be \"\\n\" or \"\\r\\n\".");
            }

            field = value;
        }
    } = Environment.NewLine;

    /// <summary>Gets or sets whether <c>&lt;?xml version="1.0" encoding="utf-8"?&gt;</c> is written at the start of documents. Default: false.</summary>
    public bool WriteXmlDeclaration { get; set { VerifyMutable(); field = value; } }

    /// <summary>Gets or sets how a DOCTYPE in the input is handled. Default: disallowed (DTDs are never processed).</summary>
    public XmlDocumentTypeHandling DocumentTypeHandling { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets prefix/namespace pairs declared on the root element in the order added (the counterpart of the
    /// <c>XmlSerializerNamespaces</c> argument of <c>System.Xml.Serialization.XmlSerializer.Serialize</c>).
    /// Elements, attributes and <c>xsi:type</c> values in these namespaces use exactly these prefixes; binding the xsi
    /// namespace changes the <c>xsi</c> prefix too. Passed to <see cref="XmlWriterOptions.Namespaces"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// options.Namespaces = new XmlSerializerNamespaces
    /// {
    ///     { "soap", "http://schemas.xmlsoap.org/soap/envelope/" },
    ///     { "ord", "urn:orders" },
    ///     { "xsi", "http://www.w3.org/2001/XMLSchema-instance" },
    /// };
    /// </code>
    /// </example>
    public XmlSerializerNamespaces? Namespaces { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets how comments in the input are handled. Default: <see cref="XmlCommentHandling.Skip"/>.
    /// With <see cref="XmlCommentHandling.Allow"/>, comments are captured by <see cref="XmlAnyElementAttribute"/>
    /// members whose item type is <see cref="Nodes.XmlNode"/> (and ignored elsewhere). Counterpart of <c>JsonSerializerOptions.ReadCommentHandling</c>.
    /// </summary>
    public XmlCommentHandling ReadCommentHandling { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets how namespaces are written (passed to <see cref="XmlWriterOptions.NamespaceHandling"/>).
    /// <see cref="XmlNamespaceHandling.Omit"/> writes no namespaces at all, even for types that declare them; like
    /// System.Xml, <c>xsi</c> is still declared on elements that need <c>xsi:nil</c> or <c>xsi:type</c>.
    /// Default: <see cref="XmlNamespaceHandling.Default"/>. A caller-supplied <see cref="Utf8XmlWriter"/> uses its own options.
    /// </summary>
    public XmlNamespaceHandling NamespaceHandling { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets whether namespaces are ignored when deserializing: elements, attributes and the root are matched by
    /// local name only, and <c>xsi:type</c> by type name. Use it when the other side sends XML without (or with different)
    /// namespaces. Default: false (strict namespace matching).
    /// </summary>
    public bool IgnoreNamespacesOnRead { get; set { VerifyMutable(); field = value; } }

    /// <summary>
    /// Gets or sets whether null element members are written as <c>&lt;Name xsi:nil="true" /&gt;</c> instead of being
    /// omitted. Default: false. Members can opt out with <c>[XmlIgnore(Condition = XmlIgnoreCondition.WhenWritingNull)]</c>.
    /// Combines with <see cref="DefaultIgnoreCondition"/>: e.g. <see cref="XmlIgnoreCondition.WhenWritingDefault"/> plus
    /// this option skips default values but still sends nil for nulls. Attributes and text have no nil form and are always omitted.
    /// </summary>
    public bool WriteNullAsNil { get; set { VerifyMutable(); field = value; } }

    /// <summary>Gets or sets the <c>standalone</c> value written in the XML declaration (null = omitted). Requires <see cref="WriteXmlDeclaration"/>.</summary>
    public bool? XmlDeclarationStandalone { get; set { VerifyMutable(); field = value; } }

    // ------------------------------------------------------------------ read-only state

    /// <summary>Gets whether the instance has been locked for modification.</summary>
    public bool IsReadOnly => _isReadOnly;

    /// <summary>Locks the instance for further modification.</summary>
    public void MakeReadOnly() => _isReadOnly = true;

    internal void VerifyMutable()
    {
        if (_isReadOnly)
        {
            throw new InvalidOperationException("This XmlSerializerOptions instance is read-only or has already been used in serialization or deserialization.");
        }
    }

    internal XmlWriterOptions GetWriterOptions() => new XmlWriterOptions
    {
        Indented = WriteIndented,
        IndentCharacter = IndentCharacter,
        IndentSize = IndentSize,
        NewLine = NewLine,
        MaxDepth = Math.Max(XmlConstants.DefaultWriterMaxDepth, EffectiveMaxDepth * 2 + 2),
        NamespaceHandling = NamespaceHandling,
        Namespaces = Namespaces,
    };

    internal XmlReaderOptions GetReaderOptions() => new XmlReaderOptions
    {
        // Collections add a wrapper level per nesting level, so allow twice the object depth.
        MaxDepth = EffectiveMaxDepth * 2 + 2,
        CommentHandling = ReadCommentHandling,
        // Whitespace-only content is significant for strings ("  " must round-trip); converters ignore it elsewhere.
        PreserveWhitespace = true,
        DocumentTypeHandling = DocumentTypeHandling == XmlDocumentTypeHandling.Allow ? XmlDocumentTypeHandling.Skip : DocumentTypeHandling,
    };

    // ------------------------------------------------------------------ contracts & converters

    /// <summary>Gets the contract for <paramref name="type"/>.</summary>
    public XmlTypeInfo GetTypeInfo(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return GetTypeInfoInternal(type);
    }

    /// <summary>Gets the converter used for <paramref name="typeToConvert"/>.</summary>
    public XmlConverter GetConverter(Type typeToConvert)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);

        return GetConverterInternal(typeToConvert);
    }

    internal XmlTypeInfo GetTypeInfoInternal(Type type) =>
        TryGetTypeInfoInternal(type) ?? throw new NotSupportedException($"The type info resolver did not provide a contract for type '{type}'.");

    /// <summary>The cached or newly resolved contract, or null when the resolver does not handle the type.</summary>
    internal XmlTypeInfo? TryGetTypeInfoInternal(Type type)
    {
        if (_typeInfoCache.TryGetValue(type, out XmlTypeInfo? cached))
        {
            return cached;
        }

        MakeReadOnly();
        IXmlTypeInfoResolver resolver = TypeInfoResolver ?? GetDefaultResolver();
        XmlTypeInfo? typeInfo = resolver.GetTypeInfo(type, this);
        if (typeInfo is null)
        {
            return null;
        }

        if (typeInfo.Type != type || !ReferenceEquals(typeInfo.Options, this))
        {
            throw new InvalidOperationException($"The type info resolver returned a contract for '{typeInfo.Type}' (or for different options) when '{type}' was requested.");
        }

        typeInfo.EnsureConfigured();
        return _typeInfoCache.GetOrAdd(type, typeInfo);
    }

    /// <summary>The resolver of options without <see cref="TypeInfoResolver"/> (for copies that add a modifier).</summary>
    internal static IXmlTypeInfoResolver DefaultResolver => GetDefaultResolver();

    /// <summary>The reflection-based resolver used by options without <see cref="TypeInfoResolver"/>.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = XmlSerializer.ReflectionGuardJustification)]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = XmlSerializer.ReflectionGuardJustification)]
    private static IXmlTypeInfoResolver GetDefaultResolver()
    {
        if (!XmlSerializer.IsReflectionEnabledByDefault)
        {
            throw new InvalidOperationException(
                "Reflection-based serialization is disabled (XmlSerializer.IsReflectionEnabledByDefault is false), so options need a " +
                "TypeInfoResolver: pass a source-generated XmlSerializerContext's XmlTypeInfo<T>, or set TypeInfoResolver to the context.");
        }

        return DefaultXmlTypeInfoResolver.Instance;
    }

    internal XmlConverter GetConverterInternal(Type type)
    {
        if (_converterCache.TryGetValue(type, out XmlConverter? cached))
        {
            return cached;
        }

        MakeReadOnly();
        XmlConverter converter = ResolveConverter(type);
        return _converterCache.GetOrAdd(type, converter);
    }

    private XmlConverter ResolveConverter(Type type)
    {
        foreach (XmlConverter converter in _converters)
        {
            if (converter.CanConvert(type))
            {
                return ExpandConverter(converter, type);
            }
        }

        object[] attributes = type.GetCustomAttributes(typeof(XmlConverterAttribute), inherit: false);
        if (attributes.Length > 0)
        {
            return ExpandConverter(CreateConverterFromAttribute((XmlConverterAttribute)attributes[0], type, type), type);
        }

        // Built-in simple types, then the source-generated converters (no MakeGenericType), then run-time creation.
        XmlConverter? resolved = DefaultConverters.TryGetSimple(type) ?? (TypeInfoResolver as IXmlConverterProvider)?.GetConverter(type, this);
        return ExpandConverter(resolved ?? DefaultConverters.Resolve(type, this), type);
    }

    internal XmlConverter ExpandConverter(XmlConverter converter, Type type)
    {
        if (converter is XmlConverterFactory factory)
        {
            XmlConverter? created = factory.CreateConverter(type, this);
            if (created is null || created is XmlConverterFactory)
            {
                throw new InvalidOperationException($"The converter factory '{factory.GetType()}' returned an invalid converter for type '{type}'.");
            }

            converter = created;
        }

        if (converter.Type is not null && !converter.Type.IsAssignableFrom(type) && !type.IsAssignableFrom(converter.Type))
        {
            throw new InvalidOperationException($"The converter '{converter.GetType()}' handles '{converter.Type}' and is not compatible with '{type}'.");
        }

        return converter;
    }

    internal static XmlConverter CreateConverterFromAttribute(XmlConverterAttribute attribute, Type typeToConvert, object member)
    {
        XmlConverter? converter;
        if (attribute.ConverterType is null)
        {
            converter = attribute.CreateConverter(typeToConvert);
        }
        else
        {
            if (!typeof(XmlConverter).IsAssignableFrom(attribute.ConverterType))
            {
                throw new InvalidOperationException($"The converter type '{attribute.ConverterType}' specified on '{member}' does not derive from XmlConverter.");
            }

            converter = (XmlConverter?)Activator.CreateInstance(attribute.ConverterType);
        }

        return converter ?? throw new InvalidOperationException($"The [XmlConverter] on '{member}' did not produce a converter.");
    }

    private sealed class ConverterList : Collection<XmlConverter>
    {
        private readonly XmlSerializerOptions _owner;

        public ConverterList(XmlSerializerOptions owner) => _owner = owner;

        protected override void InsertItem(int index, XmlConverter item)
        {
            _owner.VerifyMutable();
            base.InsertItem(index, item ?? throw new ArgumentNullException(nameof(item)));
        }

        protected override void SetItem(int index, XmlConverter item)
        {
            _owner.VerifyMutable();
            base.SetItem(index, item ?? throw new ArgumentNullException(nameof(item)));
        }

        protected override void RemoveItem(int index)
        {
            _owner.VerifyMutable();
            base.RemoveItem(index);
        }

        protected override void ClearItems()
        {
            _owner.VerifyMutable();
            base.ClearItems();
        }
    }
}
