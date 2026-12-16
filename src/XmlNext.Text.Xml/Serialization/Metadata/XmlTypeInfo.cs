using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>Determines the kind of contract metadata a given <see cref="XmlTypeInfo"/> instance is customized for.</summary>
public enum XmlTypeInfoKind
{
    /// <summary>A type handled entirely by its converter (primitives, strings, enums, custom converters).</summary>
    None = 0,
    /// <summary>An object with properties (child elements, attributes, text).</summary>
    Object = 1,
    /// <summary>A collection serialized as repeated item elements.</summary>
    Enumerable = 2,
    /// <summary>A dictionary serialized as repeated <c>Item</c>/<c>Key</c>/<c>Value</c> elements.</summary>
    Dictionary = 3,
}

/// <summary>
/// Provides XML serialization-related metadata about a type. Counterpart of <c>JsonTypeInfo</c>.
/// Instances are created by an <see cref="IXmlTypeInfoResolver"/> and may be modified until first use.
/// </summary>
public abstract class XmlTypeInfo
{
    private readonly object _configureLock = new();
    private volatile bool _configured;
    private string _elementName;
    private string _typeName;
    private string? _typeNamespace;
    private string? _namespace;
    private Func<object>? _createObject;
    private XmlPolymorphismOptions? _polymorphismOptions;
    private XmlUnmappedMemberHandling? _unmappedMemberHandling;

    internal XmlTypeInfo(Type type, XmlConverter converter, XmlSerializerOptions options)
    {
        Type = type;
        Converter = converter;
        Options = options;
        Kind = converter.ConverterKind;
        Properties = new PropertyList(this);
        if (options.DataContractRules || DataContractAttributes.GetContract(type) is not null)
        {
            // DataContractSerializer's names: the data contract's name and namespace, for the root element too.
            _typeName = _elementName = DataContractAttributes.GetTypeName(type);
            _typeNamespace = _namespace = DataContractAttributes.GetTypeNamespace(type);
            UsesDataContractRules = true;
        }
        else
        {
            _typeName = XmlTypeNames.GetTypeName(type);
            _typeNamespace = XmlTypeNames.GetTypeNamespace(type);
            _elementName = XmlTypeNames.GetRootElementName(type);
            _namespace = XmlTypeNames.GetRootNamespace(type);
        }
    }

    /// <summary>Whether the contract follows DataContractSerializer's rules (<see cref="XmlSerializerOptions.DataContractRules"/> or a <c>[DataContract]</c> type).</summary>
    internal bool UsesDataContractRules { get; }

    /// <summary>Gets the type this contract describes.</summary>
    public Type Type { get; }

    /// <summary>Gets the converter used for this type.</summary>
    public XmlConverter Converter { get; }

    /// <summary>Gets the options this contract belongs to.</summary>
    public XmlSerializerOptions Options { get; }

    /// <summary>Gets the kind of contract.</summary>
    public XmlTypeInfoKind Kind { get; }

    /// <summary>True once the contract has been used and can no longer be modified.</summary>
    public bool IsReadOnly => _configured;

    /// <summary>Gets the properties (only for <see cref="XmlTypeInfoKind.Object"/>).</summary>
    public IList<XmlPropertyInfo> Properties { get; }

    /// <summary>Gets or sets the delegate used to create instances (parameterless construction).</summary>
    public Func<object>? CreateObject
    {
        get => _createObject;
        set
        {
            VerifyMutable();
            _createObject = value;
        }
    }

    /// <summary>Gets or sets the root element name (<see cref="XmlRootAttribute.ElementName"/>, default: <see cref="TypeName"/>).</summary>
    public string ElementName
    {
        get => _elementName;
        set
        {
            VerifyMutable();
            _elementName = ValidateName(value);
        }
    }

    /// <summary>Gets or sets the namespace of the root element (<see cref="XmlRootAttribute.Namespace"/>, default: <see cref="TypeNamespace"/>).</summary>
    public string? Namespace
    {
        get => _namespace;
        set
        {
            VerifyMutable();
            _namespace = value;
        }
    }

    /// <summary>
    /// Gets or sets the XML type name (<see cref="XmlTypeAttribute.TypeName"/>). It is the <c>xsi:type</c> value for
    /// polymorphic instances and the default element name of collection items.
    /// </summary>
    public string TypeName
    {
        get => _typeName;
        set
        {
            VerifyMutable();
            _typeName = ValidateName(value);
        }
    }

    /// <summary>Gets or sets the XML type namespace (<see cref="XmlTypeAttribute.Namespace"/>), which qualified child elements default to.</summary>
    public string? TypeNamespace
    {
        get => _typeNamespace;
        set
        {
            VerifyMutable();
            _typeNamespace = value;
        }
    }

    /// <summary>Gets or sets the polymorphism configuration for this type (populated from <see cref="XmlIncludeAttribute"/>).</summary>
    public XmlPolymorphismOptions? PolymorphismOptions
    {
        get => _polymorphismOptions;
        set
        {
            VerifyMutable();
            _polymorphismOptions = value;
        }
    }

    /// <summary>
    /// Gets or sets a callback invoked before an instance is serialized (only for <see cref="XmlTypeInfoKind.Object"/>).
    /// Defaults to <see cref="IXmlOnSerializing.OnSerializing"/> when the type implements it. Counterpart of <c>JsonTypeInfo.OnSerializing</c>.
    /// </summary>
    public Action<object>? OnSerializing
    {
        get;
        set
        {
            VerifyMutable();
            field = value;
        }
    }

    /// <summary>Gets or sets a callback invoked after an instance has been serialized (defaults to <see cref="IXmlOnSerialized"/>).</summary>
    public Action<object>? OnSerialized
    {
        get;
        set
        {
            VerifyMutable();
            field = value;
        }
    }

    /// <summary>
    /// Gets or sets a callback invoked on a new instance before its members are assigned (defaults to <see cref="IXmlOnDeserializing"/>).
    /// For types with constructor parameters it runs right after construction.
    /// </summary>
    public Action<object>? OnDeserializing
    {
        get;
        set
        {
            VerifyMutable();
            field = value;
        }
    }

    /// <summary>Gets or sets a callback invoked after all members have been assigned (defaults to <see cref="IXmlOnDeserialized"/>).</summary>
    public Action<object>? OnDeserialized
    {
        get;
        set
        {
            VerifyMutable();
            field = value;
        }
    }

    /// <summary>
    /// Gets or sets the object creation handling for the members of this type that do not set their own
    /// (from <see cref="XmlObjectCreationHandlingAttribute"/> on the type). Counterpart of
    /// <c>JsonTypeInfo.PreferredPropertyObjectCreationHandling</c>.
    /// </summary>
    public XmlObjectCreationHandling? PreferredPropertyObjectCreationHandling
    {
        get;
        set
        {
            VerifyMutable();
            field = value;
        }
    }

    /// <summary>Gets or sets a type-specific unmapped member handling (overrides the options value).</summary>
    public XmlUnmappedMemberHandling? UnmappedMemberHandling
    {
        get => _unmappedMemberHandling;
        set
        {
            VerifyMutable();
            _unmappedMemberHandling = value;
        }
    }

    private static string ValidateName(string value)
    {
        if (!XmlCharacters.IsValidQualifiedName(value))
        {
            throw new ArgumentException($"'{value}' is not a valid XML name.", nameof(value));
        }

        return value;
    }

    /// <summary>Creates a property for this contract (add it to <see cref="Properties"/>).</summary>
    public XmlPropertyInfo CreateXmlPropertyInfo(Type propertyType, string name)
    {
        ArgumentNullException.ThrowIfNull(propertyType);

        return new XmlPropertyInfo(Type, propertyType, name, Options) { DeclaringTypeInfo = this };
    }

    /// <summary>
    /// Gets or sets the attributes of the constructor that creates instances (its <see cref="ConstructorInfo"/> for
    /// contracts made by reflection; null from source-generated code). Counterpart of
    /// <c>JsonTypeInfo.ConstructorAttributeProvider</c>.
    /// </summary>
    public ICustomAttributeProvider? ConstructorAttributeProvider
    {
        get;
        set { VerifyMutable(); field = value; }
    }

    private XmlParameterInfo?[]? _parameterInfos;

    /// <summary>
    /// The constructor parameter that <paramref name="property"/> is bound to, by the rule <see cref="Configure"/> applies:
    /// each parameter takes the first property with its name (ignoring case) whose type it accepts.
    /// </summary>
    internal XmlParameterInfo? FindParameter(XmlPropertyInfo property)
    {
        XmlConstructorParameterMetadata[]? parameters = ConstructorParameters;
        if (ParameterizedConstructor is null || parameters is null)
        {
            return null;
        }

        for (int j = 0; j < parameters.Length; j++)
        {
            XmlConstructorParameterMetadata parameter = parameters[j];
            foreach (XmlPropertyInfo candidate in Properties)
            {
                if (string.Equals(candidate.MemberName, parameter.Name, StringComparison.OrdinalIgnoreCase) &&
                    parameter.ParameterType.IsAssignableFrom(candidate.PropertyType))
                {
                    if (ReferenceEquals(candidate, property))
                    {
                        // Contracts in use are shared between threads: publish one instance per parameter.
                        XmlParameterInfo?[] infos = _parameterInfos
                            ?? System.Threading.Interlocked.CompareExchange(ref _parameterInfos, new XmlParameterInfo?[parameters.Length], null)
                            ?? _parameterInfos!;
                        return infos[j] ?? System.Threading.Interlocked.CompareExchange(ref infos[j], new XmlParameterInfo(Type, j, parameter), null) ?? infos[j]!;
                    }

                    break;
                }
            }
        }

        return null;
    }

    /// <summary>Creates a blank contract for <typeparamref name="T"/> using the converter resolved from <paramref name="options"/>.</summary>
    public static XmlTypeInfo<T> CreateXmlTypeInfo<T>(XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return new XmlTypeInfo<T>(options.GetConverterInternal(typeof(T)), options);
    }

    /// <summary>Creates a blank contract for <paramref name="type"/> using the converter resolved from <paramref name="options"/>.</summary>
    /// <remarks>Creates <c>XmlTypeInfo&lt;T&gt;</c> through reflection; use <see cref="CreateXmlTypeInfo{T}"/> where the type is known statically.</remarks>
    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
    public static XmlTypeInfo CreateXmlTypeInfo(Type type, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(type);

        ArgumentNullException.ThrowIfNull(options);

        XmlConverter converter = options.GetConverterInternal(type);
        Type infoType = typeof(XmlTypeInfo<>).MakeGenericType(type);
        return (XmlTypeInfo)Activator.CreateInstance(
            infoType,
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { converter, options },
            culture: null)!;
    }

    internal void VerifyMutable()
    {
        if (_configured)
        {
            throw new InvalidOperationException($"The contract for type '{Type}' is already in use and can no longer be modified.");
        }
    }

    // ------------------------------------------------------------------ configured state (used by the object converter)

    /// <summary>The parameterized constructor (receives one argument per <see cref="ConstructorParameters"/> entry), or null.</summary>
    internal Func<object?[], object>? ParameterizedConstructor { get; set; }

    internal XmlConstructorParameterMetadata[]? ConstructorParameters { get; set; }

    internal int[]? ConstructorParameterToProperty { get; private set; }
    internal object?[]? ConstructorParameterDefaults { get; private set; }

    internal XmlPropertyInfo[] PropertyCache { get; private set; } = [];
    internal XmlPropertyInfo[] AttributeProperties { get; private set; } = [];

    /// <summary>Element and any-element members in write order.</summary>
    internal XmlPropertyInfo[] ElementProperties { get; private set; } = [];

    /// <summary>Every (element name, member) pair used for look-up when reading.</summary>
    internal ElementEntry[] ElementEntries { get; private set; } = [];

    internal XmlPropertyInfo[] AnyElementProperties { get; private set; } = [];
    internal XmlPropertyInfo? AnyAttributeProperty { get; private set; }
    internal XmlPropertyInfo? NamespaceDeclarationsProperty { get; private set; }
    internal XmlPropertyInfo? TextProperty { get; private set; }
    internal XmlEncodedName EncodedElementName { get; private set; }
    internal bool HasRequiredProperties { get; private set; }

    private int _fastRead; // 0 = not computed, 1 = eligible, 2 = not eligible
    private XmlObjectWriterSlot _objectWriter;

    /// <summary>The generated serialization code of an object contract (<see cref="XmlObjectMetadata.SerializeHandler"/>), or null.</summary>
    internal Action<Utf8XmlWriter, object, XmlObjectWriter>? SerializeHandler { get; set; }

    /// <summary>The generated member metadata the handler's cases refer to (<see cref="XmlObjectMetadata.Members"/>).</summary>
    internal XmlMemberMetadata[]? SourceMembers { get; set; }

    /// <summary>
    /// The generated fast path bound to this (configured) contract's members, or null to write the members through the general
    /// path: no generated code, or none of the members can use it.
    /// </summary>
    internal XmlObjectWriter? ObjectWriter => SerializeHandler is null ? null : _objectWriter.Get(this);
    private int _suspendable; // 0 = not computed, 1 = yes, 2 = no

    /// <summary>
    /// True when streaming serialization and deserialization read and write this object part-way: it is polymorphic, or
    /// has an element member that is an inline collection, a choice, or an object or collection. Objects with only simple
    /// members are small and are handled whole (see <see cref="XmlConverter.CanSuspendFor"/>).
    /// </summary>
    internal bool HasSuspendableMembers
    {
        get
        {
            if (_suspendable == 0)
            {
                bool suspendable = PolymorphismOptions is not null;
                foreach (XmlPropertyInfo property in ElementProperties)
                {
                    if (suspendable)
                    {
                        break;
                    }

                    suspendable = IsSuspendableMember(property);
                }

                _suspendable = suspendable ? 1 : 2;
            }

            return _suspendable == 1;
        }
    }

    private static bool IsSuspendableMember(XmlPropertyInfo property)
    {
        if (property.Kind == XmlPropertyKind.AnyElement)
        {
            return false;
        }

        if (property.IsInlineCollection || property.ElementChoices is not null)
        {
            return true;
        }

        try
        {
            return property.EffectiveConverter.CanSuspend;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return false; // an unsupported member type is reported where the member is read or written, as before
        }
    }

    /// <summary>
    /// True when the object converter can use its allocation-free read path: a class with a parameterless constructor whose
    /// members are all simple elements/attributes with typed setters (no text, any-element/attribute, namespace
    /// declarations, required members, choices, inline collections or constructor parameters).
    /// </summary>
    internal bool CanUseFastRead
    {
        get
        {
            if (_fastRead == 0)
            {
                _fastRead = ComputeCanUseFastRead() ? 1 : 2;
            }

            return _fastRead == 1;
        }
    }

    private bool ComputeCanUseFastRead()
    {
        if (Type.IsValueType || ParameterizedConstructor is not null || CreateObject is null || TextProperty is not null || PropertyCache.Length > 64 ||
            AnyElementProperties.Length > 0 || AnyAttributeProperty is not null || NamespaceDeclarationsProperty is not null || HasRequiredProperties)
        {
            return false;
        }

        foreach (XmlPropertyInfo property in PropertyCache)
        {
            if (property.Kind is not (XmlPropertyKind.Element or XmlPropertyKind.Attribute) || property.Accessor is not { CanSet: true } ||
                property.PopulatesExisting)
            {
                return false;
            }
        }

        return true;
    }

    internal readonly struct ElementEntry
    {
        public ElementEntry(XmlPropertyInfo property, XmlElementChoice choice)
        {
            Property = property;
            Choice = choice;
        }

        public XmlPropertyInfo Property { get; }
        public XmlElementChoice Choice { get; }
    }

    /// <summary>Freezes the contract and builds the lookup structures. Thread-safe and idempotent.</summary>
    internal void EnsureConfigured()
    {
        if (_configured)
        {
            return;
        }

        lock (_configureLock)
        {
            if (_configured)
            {
                return;
            }

            Configure();
            _configured = true;
        }
    }

    private void Configure()
    {
        EncodedElementName = XmlEncodedName.Create(_elementName);
        if (Kind != XmlTypeInfoKind.Object)
        {
            return;
        }

        var all = new List<XmlPropertyInfo>(Properties);
        var elementNames = new HashSet<string>(StringComparer.Ordinal);
        var attributeNames = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<ElementEntry>();
        var anyElements = new List<XmlPropertyInfo>();
        XmlPropertyInfo? text = null;
        XmlPropertyInfo? anyAttribute = null;
        XmlPropertyInfo? namespaceDeclarations = null;

        for (int i = 0; i < all.Count; i++)
        {
            XmlPropertyInfo p = all[i];
            p.Index = i;
            p.Configure(_typeNamespace);
            p.ConfigureObjectCreationHandling(this);

            switch (p.Kind)
            {
                case XmlPropertyKind.Text:
                    text = Single(text, p, "[XmlText]");
                    break;
                case XmlPropertyKind.AnyAttribute:
                    anyAttribute = Single(anyAttribute, p, "[XmlAnyAttribute]");
                    break;
                case XmlPropertyKind.NamespaceDeclarations:
                    namespaceDeclarations = Single(namespaceDeclarations, p, "[XmlNamespaceDeclarations]");
                    break;
                case XmlPropertyKind.AnyElement:
                    anyElements.Add(p);
                    break;
                case XmlPropertyKind.Attribute:
                    if (!attributeNames.Add("{" + p.Namespace + "}" + p.Name))
                    {
                        throw new InvalidOperationException($"The XML attribute '{p.Name}' is used by more than one member of type '{Type}'.");
                    }

                    break;
                case XmlPropertyKind.Element:
                    foreach (XmlElementChoice choice in p.Choices)
                    {
                        if (!elementNames.Add(choice.ToString()))
                        {
                            throw new InvalidOperationException($"The XML element '{choice.Name}' is used by more than one member of type '{Type}'. Use [XmlElement], [XmlArray] or [XmlIgnore] to resolve the conflict.");
                        }

                        entries.Add(new ElementEntry(p, choice));
                    }

                    break;
            }
        }

        // Stable sort by Order within each class, base classes first (XmlSerializer orders each class's sequence on its own).
        var ordered = new List<KeyValuePair<int, XmlPropertyInfo>>();
        for (int i = 0; i < all.Count; i++)
        {
            ordered.Add(new KeyValuePair<int, XmlPropertyInfo>(i, all[i]));
        }

        ordered.Sort((a, b) =>
        {
            int c = b.Value.InheritanceLevel.CompareTo(a.Value.InheritanceLevel);
            if (c == 0)
            {
                c = a.Value.Order.CompareTo(b.Value.Order);
            }

            return c != 0 ? c : a.Key.CompareTo(b.Key);
        });

        var attributes = new List<XmlPropertyInfo>();
        var elements = new List<XmlPropertyInfo>();
        foreach (KeyValuePair<int, XmlPropertyInfo> kv in ordered)
        {
            if (kv.Value.Kind == XmlPropertyKind.Attribute)
            {
                attributes.Add(kv.Value);
            }
            else if (kv.Value.Kind == XmlPropertyKind.Element || kv.Value.Kind == XmlPropertyKind.AnyElement)
            {
                elements.Add(kv.Value);
            }
        }

        PropertyCache = all.ToArray();
        AttributeProperties = attributes.ToArray();
        ElementProperties = elements.ToArray();
        ElementEntries = entries.ToArray();
        AnyElementProperties = anyElements.ToArray();
        AnyAttributeProperty = anyAttribute;
        NamespaceDeclarationsProperty = namespaceDeclarations;
        TextProperty = text;
        HasRequiredProperties = all.Exists(p => p.IsRequired);

        // Constructor parameter binding
        if (ParameterizedConstructor is not null)
        {
            XmlConstructorParameterMetadata[] parameters = ConstructorParameters ?? [];
            var map = new int[parameters.Length];
            var defaults = new object?[parameters.Length];
            for (int j = 0; j < parameters.Length; j++)
            {
                XmlConstructorParameterMetadata parameter = parameters[j];
                map[j] = -1;
                for (int i = 0; i < all.Count; i++)
                {
                    XmlPropertyInfo p = all[i];
                    if (string.Equals(p.MemberName, parameter.Name, StringComparison.OrdinalIgnoreCase) &&
                        parameter.ParameterType.IsAssignableFrom(p.PropertyType))
                    {
                        map[j] = i;
                        p.IsConstructorParameter = true;
                        p.IsRequiredConstructorParameter = Options.RespectRequiredConstructorParameters && !parameter.IsOptional;
                        p.IsNonNullableConstructorParameter = Options.RespectNullableAnnotations && !parameter.IsNullable;
                        break;
                    }
                }

                defaults[j] = parameter.DefaultValue;
            }

            ConstructorParameterToProperty = map;
            ConstructorParameterDefaults = defaults;
            HasRequiredProperties |= all.Exists(p => p.IsRequiredConstructorParameter);
        }
    }

    private XmlPropertyInfo Single(XmlPropertyInfo? existing, XmlPropertyInfo candidate, string what)
    {
        if (existing is not null)
        {
            throw new InvalidOperationException($"The type '{Type}' has more than one {what} member ('{existing.MemberName}' and '{candidate.MemberName}').");
        }

        return candidate;
    }

    /// <summary>Finds an attribute member by local name (and namespace, compared only when the name matches).</summary>
    internal XmlPropertyInfo? FindAttribute(ref Utf8XmlReader reader)
    {
        ReadOnlySpan<byte> localName = reader.LocalName;
        XmlPropertyInfo[] candidates = AttributeProperties;
        bool ignoreNamespaces = Options.IgnoreNamespacesOnRead;
        for (int i = 0; i < candidates.Length; i++)
        {
            if (NameMatches(candidates[i].NameUtf8, candidates[i].Name, localName) &&
                (ignoreNamespaces || (candidates[i].Namespace ?? string.Empty) == reader.GetNamespaceUri()))
            {
                return candidates[i];
            }
        }

        return null;
    }

    /// <summary>Finds the element member/choice for the current StartElement (local name + namespace).</summary>
    internal bool FindElement(ref Utf8XmlReader reader, string parentNamespace, out ElementEntry entry)
    {
        ReadOnlySpan<byte> localName = reader.LocalName;
        ElementEntry[] entries = ElementEntries;
        string? actualNamespace = null;
        for (int i = 0; i < entries.Length; i++)
        {
            XmlElementChoice choice = entries[i].Choice;
            if (!NameMatches(choice.LocalNameUtf8, choice.Name, localName))
            {
                continue;
            }

            if (Options.IgnoreNamespacesOnRead)
            {
                entry = entries[i];
                return true;
            }

            actualNamespace ??= reader.GetNamespaceUri();
            if ((choice.Namespace ?? parentNamespace) == actualNamespace)
            {
                entry = entries[i];
                return true;
            }
        }

        entry = default;
        return false;
    }

    /// <summary>XML names are case-sensitive: compares the expected local name with the actual one byte for byte.</summary>
    private static bool NameMatches(byte[] expectedUtf8, string expected, ReadOnlySpan<byte> actual) =>
        expectedUtf8.AsSpan().SequenceEqual(actual);

    private sealed class PropertyList : Collection<XmlPropertyInfo>
    {
        private readonly XmlTypeInfo _owner;

        public PropertyList(XmlTypeInfo owner) => _owner = owner;

        protected override void InsertItem(int index, XmlPropertyInfo item)
        {
            _owner.VerifyMutable();
            ArgumentNullException.ThrowIfNull(item);

            if (_owner.Kind != XmlTypeInfoKind.Object)
            {
                throw new InvalidOperationException($"Properties can only be added to contracts of kind '{XmlTypeInfoKind.Object}'.");
            }

            base.InsertItem(index, item);
        }

        protected override void SetItem(int index, XmlPropertyInfo item)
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

/// <summary>Provides XML serialization-related metadata about <typeparamref name="T"/>. Counterpart of <c>JsonTypeInfo&lt;T&gt;</c>.</summary>
public sealed class XmlTypeInfo<T> : XmlTypeInfo
{
    internal XmlTypeInfo(XmlConverter converter, XmlSerializerOptions options)
        : base(typeof(T), converter, options)
    {
    }
}
