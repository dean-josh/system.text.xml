using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using XmlNext.Text.Xml.Serialization.Converters;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Provides XML serialization-related metadata about a property or field. Counterpart of <c>JsonPropertyInfo</c>.
/// </summary>
public sealed class XmlPropertyInfo
{
    private string _name;
    private XmlConverter? _effectiveConverter;

    internal XmlPropertyInfo(Type declaringType, Type propertyType, string name, XmlSerializerOptions options)
    {
        DeclaringType = declaringType;
        PropertyType = propertyType;
        Options = options;
        _name = name ?? throw new ArgumentNullException(nameof(name));
        MemberName = name;
        IsNonNullableValueType = propertyType.IsValueType && Nullable.GetUnderlyingType(propertyType) is null;
    }

    /// <summary>Gets the type declaring the member.</summary>
    public Type DeclaringType { get; }

    /// <summary>The contract the property was created for (null for an operation parameter mapped on its own).</summary>
    internal XmlTypeInfo? DeclaringTypeInfo { get; set; }

    /// <summary>
    /// Gets the constructor parameter whose argument this member's value becomes, or null (no parameterized constructor, or
    /// no parameter bound to it). Counterpart of <c>JsonPropertyInfo.AssociatedParameter</c>.
    /// </summary>
    public XmlParameterInfo? AssociatedParameter => DeclaringTypeInfo?.FindParameter(this);

    /// <summary>Gets the type of the member.</summary>
    public Type PropertyType { get; }

    /// <summary>Gets the options this property belongs to.</summary>
    public XmlSerializerOptions Options { get; }

    /// <summary>
    /// Gets or sets the XML name: the element name, the attribute name, or for a wrapped collection the wrapper
    /// element name (<see cref="XmlArrayAttribute"/>).
    /// </summary>
    public string Name
    {
        get => _name;
        set => _name = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets or sets the namespace of the element/attribute. For elements null means "the namespace of the parent element";
    /// for attributes null means no namespace.
    /// </summary>
    public string? Namespace { get; set; }

    /// <summary>Gets or sets how the member is represented in XML.</summary>
    public XmlPropertyKind Kind { get; set; }

    /// <summary>Gets or sets the XML Schema data type (e.g. <c>date</c>, <c>hexBinary</c>).</summary>
    public string? DataType { get; set; }

    /// <summary>Gets or sets whether a null value is written as <c>xsi:nil="true"</c> (<see cref="XmlElementAttribute.IsNullable"/>).</summary>
    public bool IsNullable { get; set; }

    /// <summary>Gets or sets the getter delegate (null makes the member write-only).</summary>
    public Func<object, object?>? Get { get; set; }

    /// <summary>Gets or sets the setter delegate (null makes the member read-only).</summary>
    public Action<object, object?>? Set { get; set; }

    /// <summary>Gets or sets a converter that overrides the converter of <see cref="PropertyType"/>.</summary>
    public XmlConverter? CustomConverter { get; set; }

    /// <summary>Gets or sets a predicate deciding whether the member is serialized: (declaring object, member value) =&gt; bool.</summary>
    public Func<object, object?, bool>? ShouldSerialize { get; set; }

    /// <summary>Gets or sets a member-specific ignore condition (overrides <see cref="XmlSerializerOptions.DefaultIgnoreCondition"/>).</summary>
    public XmlIgnoreCondition? IgnoreCondition { get; set; }

    /// <summary>Gets or sets whether the member must be present when deserializing.</summary>
    public bool IsRequired { get; set; }

    /// <summary>
    /// Gets or sets whether an existing object or collection in this member is populated or replaced on deserialization
    /// (null = <see cref="XmlTypeInfo.PreferredPropertyObjectCreationHandling"/>, then
    /// <see cref="XmlSerializerOptions.PreferredObjectCreationHandling"/>). Counterpart of <c>JsonPropertyInfo.ObjectCreationHandling</c>.
    /// </summary>
    public XmlObjectCreationHandling? ObjectCreationHandling { get; set; }

    /// <summary>
    /// The handling used when neither <see cref="ObjectCreationHandling"/> nor the type sets one, before the options'
    /// preference: <c>Populate</c> for collections of System.Xml models, which XmlSerializer fills in place. Unlike an explicit
    /// <c>Populate</c>, it falls back to replacing when the member cannot be populated.
    /// </summary>
    internal XmlObjectCreationHandling? DefaultObjectCreationHandling { get; set; }

    /// <summary>
    /// Gets or sets whether the getter may return null. When false, serializing a null value throws.
    /// Set from nullable annotations when <see cref="XmlSerializerOptions.RespectNullableAnnotations"/> is enabled
    /// (default: true). Counterpart of <c>JsonPropertyInfo.IsGetNullable</c>.
    /// </summary>
    public bool IsGetNullable { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the member accepts null. When false, deserializing a null value (<c>xsi:nil</c>) throws.
    /// Set from nullable annotations when <see cref="XmlSerializerOptions.RespectNullableAnnotations"/> is enabled
    /// (default: true). Counterpart of <c>JsonPropertyInfo.IsSetNullable</c>.
    /// </summary>
    public bool IsSetNullable { get; set; } = true;

    /// <summary>Gets or sets the serialization order (lower first).</summary>
    public int Order { get; set; }

    /// <summary>
    /// Gets or sets the item element name of a wrapped collection (shorthand for a single level-0
    /// <see cref="XmlArrayItemAttribute"/>).
    /// </summary>
    public string? CollectionItemName { get; set; }

    /// <summary>Gets or sets whether a collection member is written as repeated elements without a wrapper element.</summary>
    public bool IsInlineCollection { get; set; }

    /// <summary>Gets or sets whether the member has a <c>[DefaultValue]</c>; matching values are not written.</summary>
    public bool HasDefaultValue { get; set; }

    /// <summary>Gets or sets the value from <c>[DefaultValue]</c>.</summary>
    public object? DefaultValue { get; set; }

    /// <summary>Gets or sets the reflection member this property was created from (if any).</summary>
    public ICustomAttributeProvider? AttributeProvider { get; set; }

    // ------------------------------------------------------------------ internal (populated by the resolver)

    /// <summary>The CLR member name (used to bind constructor parameters and choice identifiers).</summary>
    internal string MemberName { get; set; }

    /// <summary>Explicit element choices from several [XmlElement(Type = ...)] attributes (null = default single element).</summary>
    internal List<XmlElementChoice>? ElementChoices { get; set; }

    /// <summary>Explicit item mapping from [XmlArrayItem] attributes (null = default).</summary>
    internal XmlItemMapping? ArrayItems { get; set; }

    /// <summary>Name of the [XmlChoiceIdentifier] member.</summary>
    internal string? ChoiceIdentifierMemberName { get; set; }

    /// <summary>The reflection member behind <see cref="Get"/>/<see cref="Set"/> (enables the typed fast path).</summary>
    internal MemberInfo? ReflectionMember { get; set; }

    /// <summary>The metadata the property was built from (source-generated or reflection), for the typed accessor.</summary>
    internal XmlMemberMetadata? SourceMetadata { get; set; }

    /// <summary>The getter created by the resolver; when <see cref="Get"/> is replaced by a modifier the typed fast path is not used.</summary>
    internal Func<object, object?>? ResolverGet { get; set; }

    /// <summary>The setter created by the resolver; when <see cref="Set"/> is replaced by a modifier the typed fast path is not used.</summary>
    internal Action<object, object?>? ResolverSet { get; set; }

    private XmlMemberAccessor? _accessor;
    private bool _accessorResolved;

    /// <summary>Typed (non-boxing) read/write path for simple members, or null (see <see cref="XmlMemberAccessor"/>).</summary>
    internal XmlMemberAccessor? Accessor
    {
        get
        {
            if (!_accessorResolved)
            {
                _accessor = XmlMemberAccessor.TryCreate(this);
                _accessorResolved = true;
            }

            return _accessor;
        }
    }

    /// <summary>Name/namespace filters from [XmlAnyElement] (null name or namespace = any).</summary>
    internal List<KeyValuePair<string?, string?>>? AnyElementFilters { get; set; }

    // ------------------------------------------------------------------ configured state

    internal int Index { get; set; }
    internal byte[] NameUtf8 { get; private set; } = [];
    internal XmlEncodedName EncodedName { get; private set; }
    internal bool IsConstructorParameter { get; set; }

    /// <summary>Bound to a constructor parameter without a default value (with <see cref="XmlSerializerOptions.RespectRequiredConstructorParameters"/>).</summary>
    internal bool IsRequiredConstructorParameter { get; set; }

    /// <summary>Bound to a constructor parameter that is not annotated as nullable (with <see cref="XmlSerializerOptions.RespectNullableAnnotations"/>).</summary>
    internal bool IsNonNullableConstructorParameter { get; set; }

    /// <summary>A null value read for this member is an error.</summary>
    internal bool DisallowsNullOnRead => !PropertyType.IsValueType && (!IsSetNullable || IsNonNullableConstructorParameter);

    /// <summary>A null value written for this member is an error.</summary>
    internal bool DisallowsNullOnWrite => !PropertyType.IsValueType && !IsGetNullable;

    internal XmlException NullOnWrite() =>
        new($"The member '{MemberName}' on type '{DeclaringType}' is not nullable, but its value is null.");

    internal XmlException NullOnRead() =>
        new($"The member '{MemberName}' on type '{DeclaringType}' is not nullable, but the XML contains a null (xsi:nil) value for it.");
    internal bool IsNonNullableValueType { get; }

    /// <summary>True when deserialization reads into the member's existing object or collection (see <see cref="ObjectCreationHandling"/>).</summary>
    internal bool PopulatesExisting { get; private set; }
    internal object? TypeDefaultValue { get; private set; }

    /// <summary>For element members: the possible elements (always at least one after configuration).</summary>
    internal List<XmlElementChoice> Choices { get; private set; } = new List<XmlElementChoice>();

    /// <summary>For inline collections: the item type.</summary>
    internal Type? CollectionElementType { get; private set; }

    /// <summary>For [XmlText] members of type string[]/List&lt;string&gt;/XmlNode[]/...: the item type (each text run is one item).</summary>
    internal Type? TextCollectionElementType { get; private set; }

    /// <summary>For [XmlAnyElement][XmlText] members (XmlNode collections): text runs are captured in document order with the elements.</summary>
    internal bool CapturesText { get; set; }

    /// <summary>True when an [XmlAnyElement] member can hold comments (its item type is <see cref="Nodes.XmlNode"/>).</summary>
    internal bool CanCaptureComments => Kind == XmlPropertyKind.AnyElement && (CollectionElementType ?? PropertyType) == typeof(Nodes.XmlNode);

    /// <summary>The resolved [XmlChoiceIdentifier] member.</summary>
    internal XmlPropertyInfo? ChoiceIdentifier { get; set; }

    /// <summary>Decides <see cref="PopulatesExisting"/>; an explicit <c>Populate</c> on a member that cannot be populated throws.</summary>
    internal void ConfigureObjectCreationHandling(XmlTypeInfo declaringTypeInfo)
    {
        XmlObjectCreationHandling handling = ObjectCreationHandling
            ?? declaringTypeInfo.PreferredPropertyObjectCreationHandling
            ?? DefaultObjectCreationHandling
            ?? Options.PreferredObjectCreationHandling;
        if (handling != XmlObjectCreationHandling.Populate)
        {
            PopulatesExisting = false;
            return;
        }

        string? reason = GetPopulateRestriction(declaringTypeInfo);
        if (reason is not null && ObjectCreationHandling == XmlObjectCreationHandling.Populate)
        {
            throw new InvalidOperationException($"The member '{MemberName}' on type '{DeclaringType}' cannot use XmlObjectCreationHandling.Populate: {reason}.");
        }

        PopulatesExisting = reason is null;
    }

    private string? GetPopulateRestriction(XmlTypeInfo declaringTypeInfo)
    {
        if (Kind != XmlPropertyKind.Element || IsInlineCollection || ElementChoices is not null || ChoiceIdentifierMemberName is not null)
        {
            return "only element members that map to a single object or wrapped collection can be populated";
        }

        if (Get is null)
        {
            return "the member has no getter";
        }

        if (declaringTypeInfo.ParameterizedConstructor is not null)
        {
            return "the declaring type is deserialized through a parameterized constructor";
        }

        if (Options.ReferenceHandler is { PreservesReferences: true })
        {
            return "it cannot be combined with XmlReferenceHandler.Preserve";
        }

        XmlConverter converter = EffectiveConverter;
        if (PropertyType.IsValueType)
        {
            return Nullable.GetUnderlyingType(PropertyType) is null && converter is IObjectConverter && Set is not null
                ? null
                : "a value type can only be populated when it is a non-nullable struct with a setter";
        }

        return converter is IObjectConverter || converter is IXmlCollectionConverter
            ? null
            : "its type is not an object or collection handled by the built-in converters";
    }

    internal void Configure(string? typeNamespace)
    {
        if (Kind != XmlPropertyKind.AnyElement && Kind != XmlPropertyKind.AnyAttribute && Kind != XmlPropertyKind.NamespaceDeclarations &&
            Kind != XmlPropertyKind.Text && !XmlCharacters.IsValidQualifiedName(_name))
        {
            throw new InvalidOperationException($"The name '{_name}' of member '{MemberName}' on type '{DeclaringType}' is not a valid XML name.");
        }

        if (Kind != XmlPropertyKind.Text && XmlCharacters.IsValidQualifiedName(_name))
        {
            EncodedName = XmlEncodedName.Create(_name);
            int colon = _name.IndexOf(':');
            NameUtf8 = Utf8Util.GetBytes(colon < 0 ? _name : _name.Substring(colon + 1)); // matched against local names
        }

        TypeDefaultValue = IsNonNullableValueType ? GetValueTypeDefault() : null;
        IsConstructorParameter = false;
        IsRequiredConstructorParameter = false;
        IsNonNullableConstructorParameter = false;
        Choices = new List<XmlElementChoice>();

        TextCollectionElementType = null;
        if (Kind == XmlPropertyKind.Text && PropertyType != typeof(string))
        {
            Type? item = XmlTypeNames.GetEnumerableElementType(PropertyType);
            if (item == typeof(string) || item == typeof(Nodes.XmlNode) || item == typeof(Nodes.XmlTextNode))
            {
                TextCollectionElementType = item;
            }
        }

        if (Kind == XmlPropertyKind.AnyElement)
        {
            ValidateAnyElementType();
            if (CapturesText && CollectionElementType != typeof(Nodes.XmlNode) && !SystemXmlNodes.IsMixedNodeType(CollectionElementType))
            {
                throw new InvalidOperationException($"The member '{MemberName}' on type '{DeclaringType}' has [XmlAnyElement] and [XmlText]; its type must be an array or List of XmlNode.");
            }
        }
        else if (Kind == XmlPropertyKind.AnyAttribute)
        {
            CapturesSystemXmlAttributes = SystemXmlNodes.IsAttributeCollection(PropertyType);
            if (!CapturesSystemXmlAttributes &&
                !typeof(IDictionary<string, string>).IsAssignableFrom(PropertyType) &&
                !PropertyType.IsAssignableFrom(typeof(Dictionary<string, string>)) &&
                !PropertyType.IsAssignableFrom(typeof(List<KeyValuePair<string, string>>)))
            {
                throw new InvalidOperationException($"The [XmlAnyAttribute] member '{MemberName}' on type '{DeclaringType}' must be a Dictionary<string, string> or List<KeyValuePair<string, string>>.");
            }
        }
        else if (Kind == XmlPropertyKind.NamespaceDeclarations)
        {
            if (PropertyType != typeof(XmlSerializerNamespaces) && !SystemXmlNodes.IsNamespacesType(PropertyType))
            {
                throw new InvalidOperationException($"The [XmlNamespaceDeclarations] member '{MemberName}' on type '{DeclaringType}' must be of type XmlSerializerNamespaces.");
            }
        }
        else if (Kind == XmlPropertyKind.Element)
        {
            if (IsInlineCollection)
            {
                CollectionElementType = XmlTypeNames.GetEnumerableElementType(PropertyType)
                    ?? throw new InvalidOperationException($"The member '{MemberName}' on type '{DeclaringType}' has several [XmlElement] attributes or is marked inline, but '{PropertyType}' is not a collection.");
            }

            if (ElementChoices is not null && ElementChoices.Count > 0)
            {
                Choices.AddRange(ElementChoices);
            }
            else
            {
                Type valueType = CollectionElementType ?? PropertyType;
                var choice = new XmlElementChoice(_name, Namespace, valueType, DataType, IsNullable);
                if (IsInlineCollection)
                {
                    choice.CustomConverter = CustomConverter;
                    choice.NestedItems = ArrayItems;
                }

                Choices.Add(choice);
            }
        }
    }

    /// <summary>
    /// The boxed default of the (non-nullable value) member type. With reflection enabled this is
    /// <c>Activator.CreateInstance</c>, as before; otherwise it comes from the member type's statically typed converter
    /// (null when that converter handles a different type, e.g. a custom converter for <c>object</c>).
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = XmlSerializer.ReflectionGuardJustification)]
    private object? GetValueTypeDefault()
    {
        if (XmlSerializer.IsReflectionEnabledByDefault)
        {
            return CreateDefaultWithReflection(PropertyType);
        }

        try
        {
            XmlConverter converter = CustomConverter is not null ? Options.ExpandConverter(CustomConverter, PropertyType) : Options.GetConverterInternal(PropertyType);
            return converter.Type == PropertyType ? converter.GetDefaultValueBoxed() : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null; // the member reports its converter error when it is used, as before
        }
    }

    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    private static object? CreateDefaultWithReflection(Type type) => Activator.CreateInstance(type);

    private void ValidateAnyElementType()
    {
        Type t = PropertyType;
        Type? element = IsAnyElementItemType(t) ? t : XmlTypeNames.GetEnumerableElementType(t);
        if (element is null || !IsAnyElementItemType(element))
        {
            throw new InvalidOperationException(
                $"The [XmlAnyElement] member '{MemberName}' on type '{DeclaringType}' must be XmlElement, XmlElementNode or XmlNode (or System.Xml's XmlElement or XmlNode), or an array/List of them.");
        }

        CollectionElementType = element == t ? null : element;
    }

    private static bool IsAnyElementItemType(Type type) =>
        type == typeof(XmlElement) || type == typeof(Nodes.XmlElementNode) || type == typeof(Nodes.XmlNode) || SystemXmlNodes.IsNodeType(type);

    /// <summary>The inheritance level that declares the member (0 = the type itself, 1 = its base, ...); elements are ordered per level, base first.</summary>
    internal int InheritanceLevel { get; set; }

    /// <summary>An [XmlAnyAttribute] member of System.Xml's <c>XmlAttribute</c> (an array or a list), as in svcutil / xsd.exe models.</summary>
    internal bool CapturesSystemXmlAttributes { get; private set; }

    /// <summary>The converter used for a single-element member or a wrapped collection.</summary>
    internal XmlConverter EffectiveConverter => _effectiveConverter ??= ResolveConverter();

    private XmlConverter ResolveConverter()
    {
        XmlConverter converter = CustomConverter is not null
            ? Options.ExpandConverter(CustomConverter, PropertyType)
            : Options.GetConverterInternal(PropertyType);

        // [XmlAttribute] on a collection of simple values: a whitespace-separated list (xs:list), as in XmlSerializer.
        if (Kind == XmlPropertyKind.Attribute && CustomConverter is null && !converter.SupportsSimpleContentInternal && converter is IXmlCollectionConverter list)
        {
            XmlConverter item = Options.GetConverterInternal(list.ElementType);
            if (DataType is not null)
            {
                item = DataTypeConverters.Apply(item, list.ElementType, DataType);
            }

            if (!item.SupportsSimpleContentInternal)
            {
                throw new InvalidOperationException($"The member '{MemberName}' on type '{DeclaringType}' cannot be an XML attribute: its items of type '{list.ElementType}' are not simple values.");
            }

            return new ListAttributeConverter(list, item);
        }

        if (Kind == XmlPropertyKind.Text && TextCollectionElementType is not null)
        {
            return converter; // text segments are handled by the object converter
        }

        if (DataType is not null && !IsInlineCollection)
        {
            converter = DataTypeConverters.Apply(converter, PropertyType, DataType);
        }

        if (!IsInlineCollection && (ArrayItems is not null || CollectionItemName is not null))
        {
            if (converter is not IXmlCollectionConverter collection)
            {
                throw new InvalidOperationException($"The member '{MemberName}' on type '{DeclaringType}' has [XmlArrayItem] but its type '{PropertyType}' is not a supported collection.");
            }

            XmlItemMapping mapping = ArrayItems ?? new XmlItemMapping(
                new List<XmlElementChoice> { new XmlElementChoice(CollectionItemName!, null, collection.ElementType, null, isNullable: true) },
                nested: null);
            converter = collection.WithItemMapping(mapping);
        }

        if ((Kind == XmlPropertyKind.Attribute || Kind == XmlPropertyKind.Text) && !converter.SupportsSimpleContentInternal)
        {
            throw new InvalidOperationException($"The member '{MemberName}' on type '{DeclaringType}' cannot be serialized as XML {(Kind == XmlPropertyKind.Attribute ? "attribute" : "text")} because its type '{PropertyType}' is not a simple type.");
        }

        return converter;
    }

    /// <summary>The converter that holds the items of an inline collection.</summary>
    internal IXmlCollectionConverter InlineCollectionConverter =>
        Options.GetConverterInternal(PropertyType) as IXmlCollectionConverter
        ?? throw new InvalidOperationException($"The type '{PropertyType}' of member '{MemberName}' is not a supported collection.");

    /// <summary>Decides whether a value should be skipped when writing.</summary>
    internal bool ShouldSkip(object declaringObject, object? value)
    {
        if (HasDefaultValue && Equals(DefaultValue, value))
        {
            return true;
        }

        if (IgnoreCondition == XmlIgnoreCondition.Always)
        {
            return true;
        }

        if (value is null)
        {
            if (ShouldSkipNull())
            {
                return true;
            }
        }
        else if (SkipsTypeDefault && TypeDefaultValue is not null && TypeDefaultValue.Equals(value))
        {
            return true;
        }

        return ShouldSerialize is not null && !ShouldSerialize(declaringObject, value);
    }

    /// <summary>
    /// For a null value (ignoring <see cref="HasDefaultValue"/> and <see cref="ShouldSerialize"/>): true to omit it,
    /// false to write <c>xsi:nil</c>. Null is written as nil when the member asks for it (IsNullable /
    /// [XmlIgnore(Condition = Never)]) or <see cref="XmlSerializerOptions.WriteNullAsNil"/> is set, unless the member opts out.
    /// </summary>
    internal bool ShouldSkipNull()
    {
        if (IgnoreCondition is XmlIgnoreCondition.Always or XmlIgnoreCondition.WhenWritingNull or XmlIgnoreCondition.WhenWritingDefault)
        {
            return true;
        }

        // Any-element members and inline (flattened) collections have no element of their own to carry xsi:nil.
        if (Kind == XmlPropertyKind.AnyElement || IsInlineCollection)
        {
            return true;
        }

        bool writeNil = IgnoreCondition == XmlIgnoreCondition.Never || IsNullable || Options.WriteNullAsNil ||
                        Options.DefaultIgnoreCondition == XmlIgnoreCondition.Never;
        return !writeNil;
    }

    /// <summary>True when non-null values equal to the type's default (0, false, ...) are omitted (WhenWritingDefault on a non-nullable value type).</summary>
    internal bool SkipsTypeDefault =>
        IsNonNullableValueType && (IgnoreCondition ?? Options.DefaultIgnoreCondition) == XmlIgnoreCondition.WhenWritingDefault;

    public override string ToString() => $"{Name} ({Kind}, {PropertyType.Name})";
}
