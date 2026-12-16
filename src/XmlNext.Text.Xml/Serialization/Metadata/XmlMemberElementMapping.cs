
namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// The elements of one member written and read on its own, outside its declaring object: a SOAP message part, as WCF's
/// XmlSerializer format maps a part (an <c>XmlReflectionMember</c> of an <c>XmlMembersMapping</c>).
/// </summary>
/// <remarks>
/// The member's System.Xml.Serialization attributes apply as on an object member, with the part's name and namespace as
/// the defaults: <c>[XmlElement]</c> (name, namespace, <c>Form</c>, <c>DataType</c>, <c>IsNullable</c>; on a collection, the
/// items are repeated elements without a wrapper), <c>[XmlArray]</c> / <c>[XmlArrayItem]</c>, and XmlSerializer's value
/// rules (a null <see cref="Nullable{T}"/> is <c>xsi:nil</c>; another null member without <c>IsNullable</c> is not written).
/// </remarks>
internal sealed class XmlMemberElementMapping
{
    private readonly XmlPropertyInfo _property;
    private readonly string _defaultNamespace;

    private XmlMemberElementMapping(XmlPropertyInfo property, string defaultNamespace)
    {
        _property = property;
        _defaultNamespace = defaultNamespace;
    }

    /// <summary>The member whose elements these are (for schema export).</summary>
    public XmlPropertyInfo Property => _property;

    /// <summary>The namespace of the elements that do not give one.</summary>
    public string DefaultNamespace => _defaultNamespace;

    /// <summary>
    /// The mapping of <paramref name="member"/> (a property of <paramref name="owner"/>), named <paramref name="defaultName"/>
    /// in <paramref name="defaultNamespace"/> unless its attributes say otherwise; null when the member has no metadata to
    /// map it from (a property added by hand to a contract).
    /// </summary>
    public static XmlMemberElementMapping? Create(XmlTypeInfo owner, XmlPropertyInfo member, string defaultName, string defaultNamespace)
    {
        if (member.SourceMetadata is not { } metadata)
        {
            return null;
        }

        // WCF's XmlSerializer format, or its DataContractSerializer format (options with DataContractRules).
        bool dataContract = owner.Options.DataContractRules;
        XmlPropertyInfo? property = ObjectContractBuilder.CreateMemberProperty(
            owner.Type, owner, metadata, canRead: member.Get is not null, canWrite: member.Set is not null, owner.Options, systemXml: !dataContract, defaultName, defaultNamespace);
        if (property is null)
        {
            return null;
        }

        if (dataContract && property.Kind == XmlPropertyKind.Element)
        {
            ObjectContractBuilder.ApplyDataContractRules(property, member.PropertyType, data: null);
        }

        // The declaring contract's accessors (a source-generated contract's included).
        property.Get = member.Get;
        property.Set = member.Set;
        return Configure(property, $"message part '{member.MemberName}' of '{owner.Type}'", defaultNamespace);
    }

    /// <summary>
    /// The mapping of an operation's parameter or return value (WCF's XmlSerializer format: a part of the operation's
    /// wrapper element), named <paramref name="defaultName"/> in <paramref name="defaultNamespace"/> unless its
    /// System.Xml.Serialization <paramref name="attributes"/> (either namespace) say otherwise. The value is passed to
    /// <see cref="Write"/> and returned by <see cref="Read"/>.
    /// </summary>
    /// <param name="options">The options whose converters write and read the value (with <see cref="XmlSerializerOptions.DataContractRules"/>, DataContractSerializer's rules apply).</param>
    /// <param name="declaringType">The service contract (its <c>[XmlInclude]</c>s apply to <c>object</c> values).</param>
    /// <param name="type">The value's type.</param>
    /// <param name="memberName">The parameter's name (for messages).</param>
    /// <param name="attributes">The parameter's attributes.</param>
    /// <param name="defaultName">The element name, unless an attribute names it.</param>
    /// <param name="defaultNamespace">The element namespace, unless an attribute gives one.</param>
    public static XmlMemberElementMapping CreateForParameter(
        XmlSerializerOptions options, Type declaringType, Type type, string memberName, Attribute[] attributes, string defaultName, string defaultNamespace)
    {
        var metadata = new StandaloneMemberMetadata(type) { Name = memberName, Attributes = attributes };
        bool dataContract = options.DataContractRules;
        XmlPropertyInfo property = ObjectContractBuilder.CreateMemberProperty(
            declaringType, typeInfo: null, metadata, canRead: false, canWrite: false, options, systemXml: !dataContract, defaultName, defaultNamespace)
            ?? throw new InvalidOperationException($"The parameter '{memberName}' of '{declaringType}' is [XmlIgnore]: an operation parameter cannot be ignored.");
        if (dataContract && property.Kind == XmlPropertyKind.Element)
        {
            ObjectContractBuilder.ApplyDataContractRules(property, type, data: null); // WCF's DataContractSerializer format
        }

        return Configure(property, $"parameter '{memberName}' of '{declaringType}'", defaultNamespace);
    }

    private static XmlMemberElementMapping Configure(XmlPropertyInfo property, string what, string defaultNamespace)
    {
        if (property.Kind != XmlPropertyKind.Element)
        {
            throw new InvalidOperationException(
                $"The {what} must be an element: [XmlAttribute], [XmlText], [XmlAnyElement] and [XmlAnyAttribute] cannot be used on it.");
        }

        if (property.ChoiceIdentifierMemberName is not null)
        {
            throw new InvalidOperationException($"The {what} cannot use [XmlChoiceIdentifier].");
        }

        property.Configure(defaultNamespace);
        return new XmlMemberElementMapping(property, defaultNamespace);
    }

    /// <summary>Metadata for a value that is not a member of an object (no accessors).</summary>
    private sealed class StandaloneMemberMetadata(Type type) : XmlMemberMetadata
    {
        public override Type MemberType { get; } = type;

        public override Func<object, object?>? Getter => null;

        public override Action<object, object?>? Setter => null;
    }

    /// <summary>The local name of the (first) element.</summary>
    public string LocalName
    {
        get
        {
            string name = _property.Choices[0].Name;
            int colon = name.IndexOf(':');
            return colon < 0 ? name : name.Substring(colon + 1);
        }
    }

    /// <summary>The namespace of the (first) element.</summary>
    public string Namespace => _property.Choices[0].Namespace ?? _defaultNamespace;

    /// <summary>The value of a missing element: the default of a non-nullable value type, otherwise null.</summary>
    public object? MissingValue => _property.TypeDefaultValue;

    /// <summary>The items of a collection are repeated elements, without a wrapper (<c>[XmlElement]</c> on a collection).</summary>
    public bool IsInline => _property.IsInlineCollection;

    /// <summary>Whether the reader is on one of the member's elements.</summary>
    public bool Matches(ref Utf8XmlReader reader) => FindChoice(ref reader) is not null;

    private XmlElementChoice? FindChoice(ref Utf8XmlReader reader)
    {
        foreach (XmlElementChoice choice in _property.Choices)
        {
            if (reader.LocalNameEquals(choice.LocalNameUtf8) && reader.NamespaceUriEquals(choice.Namespace ?? _defaultNamespace))
            {
                return choice;
            }
        }

        return null;
    }

    /// <summary>Whether a null value is written (as <c>xsi:nil</c>): <c>IsNullable</c>, or a <see cref="Nullable{T}"/>.</summary>
    public bool WritesNull => !_property.IsInlineCollection && _property.IsNullable;

    /// <summary>
    /// Writes the member's value: its element (or its items' elements); nothing for a null value that is not nillable.
    /// <paramref name="writeAttributes"/> writes extra attributes on each start tag (a SOAP header's mustUnderstand).
    /// </summary>
    public void Write(Utf8XmlWriter writer, object? value, Action<Utf8XmlWriter>? writeAttributes = null)
    {
        XmlSerializerOptions options = _property.Options;
        try
        {
            if (_property.IsInlineCollection)
            {
                if (value is null)
                {
                    return;
                }

                foreach (object? item in _property.InlineCollectionConverter.EnumerateItems(value))
                {
                    XmlElementChoice choice = XmlItemMapping.Select(_property.Choices, item);
                    if (item is null && !choice.IsNullable)
                    {
                        continue;
                    }

                    WriteElement(writer, choice.EncodedName, choice.Namespace ?? _defaultNamespace, item, choice.GetConverter(options), options, writeAttributes);
                }

                return;
            }

            if (value is null && !_property.IsNullable)
            {
                return; // XmlSerializer: a null member is not written unless it is nillable
            }

            if (_property.ElementChoices is null)
            {
                WriteElement(writer, _property.EncodedName, _property.Namespace ?? _defaultNamespace, value, _property.EffectiveConverter, options, writeAttributes);
            }
            else
            {
                XmlElementChoice choice = XmlItemMapping.Select(_property.Choices, value);
                WriteElement(writer, choice.EncodedName, choice.Namespace ?? _defaultNamespace, value, choice.GetConverter(options), options, writeAttributes);
            }
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.WrapException(ex, _property.PropertyType, _property.Name);
        }
    }

    private static void WriteElement(
        Utf8XmlWriter writer, XmlEncodedName name, string? ns, object? value, XmlConverter converter, XmlSerializerOptions options, Action<Utf8XmlWriter>? writeAttributes)
    {
        XmlConverter.WriteStartElement(writer, name, ns);
        writeAttributes?.Invoke(writer);
        if (value is null)
        {
            XmlConverter.WriteNil(writer);
        }
        else
        {
            converter.WriteAsObject(writer, value, options);
        }

        writer.WriteEndElement();
    }

    /// <summary>
    /// Reads the element the reader is on (complete; left on its end tag): the member's value, or one item of an inline
    /// collection (<see cref="IsInline"/>: gather them with <see cref="CreateBuffer"/>, <see cref="AddItem"/> and <see cref="Complete"/>).
    /// </summary>
    public object? Read(ref Utf8XmlReader reader)
    {
        XmlSerializerOptions options = _property.Options;
        XmlElementChoice choice = FindChoice(ref reader) ?? _property.Choices[0];
        string segment = reader.GetName();
        try
        {
            return _property.IsInlineCollection || _property.ElementChoices is not null
                ? choice.GetConverter(options).ReadAsObject(ref reader, choice.Type, options)
                : _property.EffectiveConverter.ReadAsObject(ref reader, _property.PropertyType, options);
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.AttachLineInfo(XmlSerializer.WrapException(ex, choice.Type, segment), ref reader);
        }
    }

    /// <summary>A buffer for the items of an inline collection.</summary>
    public object CreateBuffer() => _property.InlineCollectionConverter.CreateBuffer();

    /// <summary>Adds an item read with <see cref="Read"/> to the buffer.</summary>
    public void AddItem(object buffer, object? item) => _property.InlineCollectionConverter.AddItem(buffer, item);

    /// <summary>The collection of the items in the buffer.</summary>
    public object? Complete(object buffer) => _property.InlineCollectionConverter.CompleteBuffer(buffer);
}
