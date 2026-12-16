using System.IO;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Serialization;

/// <summary>
/// The base class of source-generated serializer contexts. Counterpart of <c>JsonSerializerContext</c>.
/// </summary>
/// <remarks>
/// <para>Declare a partial class deriving from this type and list the root types with <see cref="XmlSerializableAttribute"/>:</para>
/// <code>
/// [XmlSerializable(typeof(Order))]
/// [XmlSourceGenerationOptions(WriteIndented = true)]
/// internal partial class AppXmlContext : XmlSerializerContext { }
///
/// string xml = XmlSerializer.Serialize(order, AppXmlContext.Default.Order);
/// </code>
/// <para>The generator emits the contracts (members, attributes, accessors and constructors) for the listed types and
/// every object type they reach, so no reflection is used to discover or access members. The contracts follow exactly
/// the same mapping rules as <see cref="DefaultXmlTypeInfoResolver"/>.</para>
/// </remarks>
public abstract class XmlSerializerContext : IXmlTypeInfoResolver, IXmlConverterProvider
{
    private XmlSerializerOptions? _options;

    /// <summary>Creates a context bound to <paramref name="options"/> (or, when null, to options created on first use).</summary>
    /// <exception cref="InvalidOperationException">The options are read-only (already used).</exception>
    protected XmlSerializerContext(XmlSerializerOptions? options)
    {
        if (options is not null)
        {
            options.TypeInfoResolver = this;
            _options = options;
        }
    }

    /// <summary>Gets the options bound to this context. Their contracts come from this context.</summary>
    public XmlSerializerOptions Options
    {
        get
        {
            XmlSerializerOptions? options = _options;
            if (options is null)
            {
                options = GeneratedSerializerOptions is { } generated ? new XmlSerializerOptions(generated) : new XmlSerializerOptions();
                options.TypeInfoResolver = this;
                options = Interlocked.CompareExchange(ref _options, options, null) ?? options;
            }

            return options;
        }
    }

    /// <summary>Gets the options from <see cref="XmlSourceGenerationOptionsAttribute"/>, used when the context creates its own options.</summary>
    protected virtual XmlSerializerOptions? GeneratedSerializerOptions => null;

    /// <summary>Gets the contract for <paramref name="type"/> from <see cref="Options"/>, or null when the context does not handle it.</summary>
    public XmlTypeInfo? GetTypeInfo(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return Options.TryGetTypeInfoInternal(type);
    }

    /// <summary>Creates the contract for <paramref name="type"/> and <paramref name="options"/>, or returns null when the type is unknown.</summary>
    protected abstract XmlTypeInfo? GetTypeInfoCore(Type type, XmlSerializerOptions options);

    /// <summary>
    /// Creates the converter for <paramref name="type"/> (collections, dictionaries, enums, nullable values and object types
    /// the context describes), or returns null to use the built-in resolution. Generated contexts override this so that no
    /// converter is created through <c>MakeGenericType</c>, which Native AOT does not support.
    /// </summary>
    /// <remarks>Converters registered in <see cref="XmlSerializerOptions.Converters"/> or with <see cref="XmlConverterAttribute"/> take precedence.</remarks>
    protected virtual XmlConverter? GetConverterCore(Type type, XmlSerializerOptions options) => null;

    XmlTypeInfo? IXmlTypeInfoResolver.GetTypeInfo(Type type, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(options);

        return GetTypeInfoCore(type, options);
    }

    XmlConverter? IXmlConverterProvider.GetConverter(Type type, XmlSerializerOptions options) => GetConverterCore(type, options);
}

/// <summary>
/// Lists a root type for which a <see cref="XmlSerializerContext"/> generates a contract. Counterpart of
/// <c>JsonSerializableAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class XmlSerializableAttribute(Type type) : Attribute
{
    /// <summary>Gets the type.</summary>
    public Type Type { get; } = type;

    /// <summary>Gets or sets the name of the generated <c>XmlTypeInfo&lt;T&gt;</c> property (default: derived from the type name).</summary>
    public string? TypeInfoPropertyName { get; set; }

    /// <summary>
    /// Gets or sets what is generated for this type, overriding <see cref="XmlSourceGenerationOptionsAttribute.GenerationMode"/>.
    /// Counterpart of <c>JsonSerializableAttribute.GenerationMode</c>.
    /// </summary>
    public XmlSourceGenerationMode GenerationMode { get; set; }
}

/// <summary>
/// What a source-generated context generates. Counterpart of <c>JsonSourceGenerationMode</c>.
/// </summary>
/// <remarks>
/// Unlike System.Text.Json, the fast path writes from the contract built at run time (its element names, namespaces and
/// converters, after contract modifiers), so it always comes with the metadata: <see cref="Serialization"/> and
/// <see cref="Default"/> generate the same code. Members the generated code does not handle (choices, inline collections,
/// any-elements, members changed by a contract modifier, ...) are written by the general path, so the output is the same
/// with or without it.
/// </remarks>
[Flags]
public enum XmlSourceGenerationMode
{
    /// <summary>Metadata and the serialization fast path.</summary>
    Default = 0,

    /// <summary>Metadata only: contracts are built from generated metadata and written by the general (contract-driven) path.</summary>
    Metadata = 1,

    /// <summary>Metadata and generated serialization code (a fast path that reads the members directly).</summary>
    Serialization = 2,
}

/// <summary>The reference handlers a source-generated context can use. Counterpart of <c>JsonKnownReferenceHandler</c>.</summary>
public enum XmlKnownReferenceHandler
{
    /// <summary>No reference handling (the options' default).</summary>
    Unspecified = 0,

    /// <summary><see cref="XmlReferenceHandler.Preserve"/>: <c>z:Id</c> / <c>z:Ref</c>.</summary>
    Preserve = 1,

    /// <summary><see cref="XmlReferenceHandler.IgnoreCycles"/>.</summary>
    IgnoreCycles = 2,
}

/// <summary>The naming policies a source-generated context can use. Counterpart of <c>JsonKnownNamingPolicy</c>.</summary>
public enum XmlKnownNamingPolicy
{
    /// <summary>Names are used as declared.</summary>
    Unspecified = 0,
    /// <summary><see cref="XmlNamingPolicy.CamelCase"/>.</summary>
    CamelCase = 1,
    /// <summary><see cref="XmlNamingPolicy.PascalCase"/>.</summary>
    PascalCase = 2,
    /// <summary><see cref="XmlNamingPolicy.SnakeCaseLower"/>.</summary>
    SnakeCaseLower = 3,
    /// <summary><see cref="XmlNamingPolicy.SnakeCaseUpper"/>.</summary>
    SnakeCaseUpper = 4,
    /// <summary><see cref="XmlNamingPolicy.KebabCaseLower"/>.</summary>
    KebabCaseLower = 5,
    /// <summary><see cref="XmlNamingPolicy.KebabCaseUpper"/>.</summary>
    KebabCaseUpper = 6,
}

/// <summary>
/// Options for the options instance a source-generated context creates (<see cref="XmlSerializerContext.Options"/> when no
/// options are passed, and the static <c>Default</c> context). Counterpart of <c>JsonSourceGenerationOptionsAttribute</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class XmlSourceGenerationOptionsAttribute : Attribute
{
    /// <summary>Initializes a new instance with the default settings.</summary>
    public XmlSourceGenerationOptionsAttribute()
    {
    }

    /// <summary>
    /// Initializes a new instance starting from a preset (<see cref="XmlSerializerOptions(XmlSerializerDefaults)"/>); the
    /// properties set on the attribute override it. Counterpart of <c>JsonSourceGenerationOptionsAttribute(JsonSerializerDefaults)</c>.
    /// </summary>
    public XmlSourceGenerationOptionsAttribute(XmlSerializerDefaults defaults)
    {
        Defaults = defaults;
    }

    /// <summary>Gets the preset the options start from.</summary>
    public XmlSerializerDefaults Defaults { get; }

    /// <summary>See <see cref="XmlSerializerOptions.DefaultIgnoreCondition"/>.</summary>
    public XmlIgnoreCondition DefaultIgnoreCondition { get; set; } = XmlIgnoreCondition.WhenWritingNull;

    /// <summary>See <see cref="XmlSerializerOptions.IgnoreReadOnlyProperties"/>.</summary>
    public bool IgnoreReadOnlyProperties { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.IgnoreReadOnlyFields"/>.</summary>
    public bool IgnoreReadOnlyFields { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.IncludeFields"/>.</summary>
    public bool IncludeFields { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.SystemXmlRules"/>.</summary>
    public bool SystemXmlRules { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.DataContractRules"/>.</summary>
    public bool DataContractRules { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.PropertyNamingPolicy"/>.</summary>
    public XmlKnownNamingPolicy PropertyNamingPolicy { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.WriteIndented"/>.</summary>
    public bool WriteIndented { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.WriteXmlDeclaration"/>.</summary>
    public bool WriteXmlDeclaration { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.WriteNullAsNil"/>.</summary>
    public bool WriteNullAsNil { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.NamespaceHandling"/>.</summary>
    public XmlNamespaceHandling NamespaceHandling { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.IgnoreNamespacesOnRead"/>.</summary>
    public bool IgnoreNamespacesOnRead { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.UnmappedMemberHandling"/>.</summary>
    public XmlUnmappedMemberHandling UnmappedMemberHandling { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.UnknownTypeHandling"/>.</summary>
    public XmlUnknownTypeHandling UnknownTypeHandling { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.AllowDuplicateElements"/>.</summary>
    public bool AllowDuplicateElements { get; set; } = true;

    /// <summary>See <see cref="XmlSerializerOptions.ValidateDataTypes"/>.</summary>
    public bool ValidateDataTypes { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.PreferredObjectCreationHandling"/>.</summary>
    public XmlObjectCreationHandling PreferredObjectCreationHandling { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.RespectNullableAnnotations"/>.</summary>
    public bool RespectNullableAnnotations { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.RespectRequiredConstructorParameters"/>.</summary>
    public bool RespectRequiredConstructorParameters { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.DefaultBufferSize"/>.</summary>
    public int DefaultBufferSize { get; set; } = 16 * 1024;

    /// <summary>See <see cref="XmlSerializerOptions.MaxBufferSize"/> (default 64 MB; 0 = no limit).</summary>
    public int MaxBufferSize { get; set; } = XmlConstants.DefaultMaxBufferSize;

    /// <summary>See <see cref="XmlSerializerOptions.MaxDocumentSize"/> (default 0 = no limit).</summary>
    public long MaxDocumentSize { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.MaxDepth"/> (0: the default of 64).</summary>
    public int MaxDepth { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.IndentCharacter"/> (a space or a tab).</summary>
    public char IndentCharacter { get; set; } = ' ';

    /// <summary>See <see cref="XmlSerializerOptions.IndentSize"/>.</summary>
    public int IndentSize { get; set; } = 2;

    /// <summary>See <see cref="XmlSerializerOptions.NewLine"/> (<c>"\n"</c> or <c>"\r\n"</c>; when not set, <c>Environment.NewLine</c>).</summary>
    public string? NewLine { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.ReadCommentHandling"/>.</summary>
    public XmlCommentHandling ReadCommentHandling { get; set; }

    /// <summary>See <see cref="XmlSerializerOptions.DocumentTypeHandling"/>.</summary>
    public XmlDocumentTypeHandling DocumentTypeHandling { get; set; }

    /// <summary>
    /// Gets or sets the converter types added to <see cref="XmlSerializerOptions.Converters"/>, in order. Each must derive
    /// from <see cref="XmlConverter"/> (a converter or a factory) and have an accessible parameterless constructor; others
    /// are reported (STXGEN009) and left out. Counterpart of <c>JsonSourceGenerationOptionsAttribute.Converters</c>.
    /// </summary>
    public Type[]? Converters { get; set; }

    /// <summary>
    /// Gets or sets the reference handler (<see cref="XmlSerializerOptions.ReferenceHandler"/>):
    /// <see cref="XmlReferenceHandler.Preserve"/> or <see cref="XmlReferenceHandler.IgnoreCycles"/>.
    /// </summary>
    public XmlKnownReferenceHandler ReferenceHandler { get; set; }

    /// <summary>
    /// Gets or sets namespace prefixes declared on the root element, in order (<see cref="XmlSerializerOptions.Namespaces"/>),
    /// as pairs: <c>NamespacePrefixes = new[] { "o", "urn:orders", "xsi", "http://www.w3.org/2001/XMLSchema-instance" }</c>.
    /// An empty prefix is the default namespace. An odd number of strings is reported (STXGEN010) and ignored. Replaces
    /// the prefixes of a preset.
    /// </summary>
    public string[]? NamespacePrefixes { get; set; }

    /// <summary>Gets or sets what is generated for the context's types (default: metadata and the serialization fast path).</summary>
    public XmlSourceGenerationMode GenerationMode { get; set; }
}
