using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>Implemented by the reflection-based object converter so polymorphic dispatch can bypass discriminator handling.</summary>
internal interface IObjectConverter
{
    object? ReadObject(ref Utf8XmlReader reader, XmlSerializerOptions options, string? referenceId);

    /// <summary>
    /// Reads the current element into <paramref name="instance"/> (<see cref="XmlObjectCreationHandling.Populate"/>).
    /// Returns false, without moving the reader, when the type cannot be populated (it is built through a constructor).
    /// </summary>
    bool TryPopulateObject(ref Utf8XmlReader reader, object instance, XmlSerializerOptions options);

    void WriteObject(Utf8XmlWriter writer, object value, XmlSerializerOptions options);

    /// <summary>The contract of the converted type (for streaming serialization of a polymorphic value).</summary>
    XmlTypeInfo GetObjectTypeInfo(XmlSerializerOptions options);
}

/// <summary>
/// The contract-driven object converter (counterpart of STJ's <c>ObjectDefaultConverter&lt;T&gt;</c>), implementing the
/// System.Xml.Serialization mapping: attributes, text, elements (with choices and inline collections),
/// any-element/any-attribute capture, namespace declarations, choice identifiers and <c>xsi:type</c> polymorphism.
/// </summary>
internal sealed class ObjectDefaultConverter<T> : XmlConverter<T>, IObjectConverter
{
    // [DataContract(IsReference = true)]: every instance is written with a z:Id (and later as a z:Ref), as DataContractSerializer does.
    private static readonly bool s_isReference = !typeof(T).IsValueType && DataContractAttributes.GetContract(typeof(T)) is { IsReference: true };

    private XmlTypeInfo? _typeInfo;

    internal override XmlTypeInfoKind ConverterKind => XmlTypeInfoKind.Object;

    private XmlTypeInfo GetTypeInfo(XmlSerializerOptions options)
    {
        XmlTypeInfo? typeInfo = _typeInfo;
        if (typeInfo is null || !ReferenceEquals(typeInfo.Options, options))
        {
            typeInfo = options.GetTypeInfoInternal(typeof(T));
            _typeInfo = typeInfo;
        }

        return typeInfo;
    }

    // ================================================================== read

    public override T? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        // XmlReferenceHandler.Preserve: a z:Ref element is the object read earlier; a z:Id is registered on creation.
        string? referenceId = null;
        if (!typeof(T).IsValueType && TryReadReference(ref reader, out object? referenced, out referenceId, s_isReference))
        {
            return CastReference<T>(referenced!);
        }

        XmlTypeInfo typeInfo = GetTypeInfo(options);
        if (typeInfo.PolymorphismOptions is not null)
        {
            Type? derived = ReadDerivedType(ref reader, typeInfo, options);
            if (derived is not null)
            {
                XmlConverter converter = options.GetConverterInternal(derived);
                object? result;
                if (converter is IObjectConverter objectConverter)
                {
                    result = objectConverter.ReadObject(ref reader, options, referenceId);
                }
                else
                {
                    result = converter.ReadAsObject(ref reader, derived, options);
                    if (result is not null)
                    {
                        RegisterReference(ref reader, referenceId, result);
                    }
                }

                return result is null ? default : (T)result;
            }
        }

        object? value = ReadObjectCore(ref reader, typeInfo, options, referenceId);
        return value is null ? default : (T)value;
    }

    /// <summary>
    /// The derived type named by the element's <c>xsi:type</c> (registered with <see cref="XmlIncludeAttribute"/>), or null to
    /// read the element as <typeparamref name="T"/>. Throws for an unrecognized type name.
    /// </summary>
    private static Type? ReadDerivedType(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options)
    {
        XmlPolymorphismOptions polymorphism = typeInfo.PolymorphismOptions!;
        if (!TryReadXsiType(ref reader, out string typeName, out string typeNamespace))
        {
            return null;
        }

        Type? derived = null;
        foreach (XmlDerivedType d in polymorphism.DerivedTypes)
        {
            if (d.TypeDiscriminator == typeName && (d.TypeNamespace is null || options.IgnoreNamespacesOnRead || d.TypeNamespace == typeNamespace))
            {
                derived = d.DerivedType;
                break;
            }
        }

        if (derived is null && typeName != typeInfo.TypeName && !polymorphism.IgnoreUnrecognizedTypeDiscriminators)
        {
            throw new XmlException($"The specified type was not recognized: name='{typeName}', namespace='{typeNamespace}' (expected a type derived from '{typeof(T)}' registered with [XmlInclude]).");
        }

        return derived == typeof(T) ? null : derived;
    }

    object? IObjectConverter.ReadObject(ref Utf8XmlReader reader, XmlSerializerOptions options, string? referenceId)
    {
        if (reader.IsNil())
        {
            reader.Skip();
            return null;
        }

        return ReadObjectCore(ref reader, GetTypeInfo(options), options, referenceId);
    }

    bool IObjectConverter.TryPopulateObject(ref Utf8XmlReader reader, object instance, XmlSerializerOptions options)
    {
        XmlTypeInfo typeInfo = GetTypeInfo(options);
        if (typeInfo.ParameterizedConstructor is not null)
        {
            return false;
        }

        ReadObjectCore(ref reader, typeInfo, options, referenceId: null, existing: instance);
        return true;
    }

    // ------------------------------------------------------------------ streaming read (resumable)

    /// <summary>
    /// Reads an object whose element is not completely buffered, like <see cref="Read"/>, stopping at the last complete
    /// token when the input ends. Elements that are always small (nil, <c>z:Ref</c>, derived types without an object
    /// contract) are not started: the caller reads them whole once complete. Child elements that are complete are read by
    /// the normal code; incomplete ones continue resumably when their converter allows it. Contracts eligible for the fast
    /// path (<see cref="XmlTypeInfo.CanUseFastRead"/>) are read as <see cref="ReadSimpleObject"/> reads them.
    /// </summary>
    internal override bool TryReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options, XmlReadStack state, out object? value)
    {
        XmlReadFrame frame = state.Push();
        value = null;
        if (!frame.Started)
        {
            if (reader.IsNil() || (!typeof(T).IsValueType && IsReferenceElement(ref reader)))
            {
                state.Pop();
                return false;
            }

            string? referenceId = null;
            if (!typeof(T).IsValueType && (reader.ReferenceResolver is not null || s_isReference) &&
                reader.TryGetAttribute("Id"u8, XmlReferenceHandler.NamespaceUtf8, out string? id))
            {
                reader.ReferenceResolver ??= new DataContractReferenceResolver(); // [DataContract(IsReference = true)]
                referenceId = id.Trim();
            }

            XmlTypeInfo typeInfo = GetTypeInfo(options);
            if (typeInfo.PolymorphismOptions is not null && ReadDerivedType(ref reader, typeInfo, options) is { } derived)
            {
                if (options.GetConverterInternal(derived) is not IObjectConverter objectConverter)
                {
                    state.Pop();
                    return false;
                }

                typeInfo = objectConverter.GetObjectTypeInfo(options);
            }

            frame.Started = true;
            frame.TypeInfo = typeInfo;
            frame.Instance = CreateEarly(ref reader, typeInfo, ref referenceId, existing: null); // as ReadSimpleObject does for fast-path contracts
            frame.ReferenceId = referenceId;
            frame.Unmapped = typeInfo.UnmappedMemberHandling ?? options.UnmappedMemberHandling;
            frame.Namespace = reader.GetNamespaceUri();
            frame.Scratch = typeInfo.CanUseFastRead ? null : CreateReadState(typeInfo);
        }

        if (!TryReadMembers(ref reader, options, state, frame, out value))
        {
            state.Suspend();
            return false;
        }

        state.Pop();
        return true;
    }

    /// <summary>The content of the object from where it stopped; false when the input ended first.</summary>
    private static bool TryReadMembers(ref Utf8XmlReader reader, XmlSerializerOptions options, XmlReadStack state, XmlReadFrame frame, out object? value)
    {
        XmlTypeInfo typeInfo = frame.TypeInfo!;
        bool fast = typeInfo.CanUseFastRead; // members are assigned as they are read (no ReadState)
        var readState = (ReadState?)frame.Scratch;
        value = null;

        if (frame.ChildConverter is not null)
        {
            // Continue the child element that stopped.
            XmlElementChoice choice = frame.ChildChoice!;
            try
            {
                if (!frame.ChildConverter.TryReadAsObject(ref reader, frame.ChildType!, options, state, out object? childValue))
                {
                    return false;
                }

                AssignElement(typeInfo, readState, frame.Instance, frame.ChildProperty!, choice, childValue);
                MarkSeen(frame, readState, frame.ChildProperty!);
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, choice.Type, choice.Name);
            }

            frame.ClearChild();
        }

        while (true)
        {
            Utf8XmlReader.Checkpoint checkpoint = reader.GetCheckpoint();
            if (!reader.Read())
            {
                return false;
            }

            switch (reader.TokenType)
            {
                case XmlTokenType.StartElement:
                    frame.SawElement = true;
                    if (reader.TryEnterCompleteElement(out XmlElementScope scope))
                    {
                        try
                        {
                            if (fast)
                            {
                                ReadSimpleToken(ref reader, typeInfo, options, frame.Unmapped, frame.Namespace!, frame.Instance!, ref frame.SeenElements);
                            }
                            else
                            {
                                ReadElement(ref reader, typeInfo, options, readState!, frame.Unmapped, frame.Namespace!, frame.Instance);
                            }
                        }
                        catch (XmlException ex) when (ex.LineNumber is null)
                        {
                            XmlSerializer.AttachLineInfo(ex, ref reader); // the token the reader is on
                            throw;
                        }

                        reader.ExitCompleteElement(scope);
                        break;
                    }

                    if (!TryStartChild(ref reader, typeInfo, options, state, frame, readState))
                    {
                        if (!state.ChildSuspended)
                        {
                            reader.Restore(checkpoint); // read the element again once it is complete
                        }

                        return false;
                    }

                    break;

                case XmlTokenType.EndElement:
                    if (fast)
                    {
                        object instance = frame.Instance!;
                        typeInfo.OnDeserialized?.Invoke(instance);
                        value = instance;
                    }
                    else
                    {
                        value = CompleteRead(ref reader, typeInfo, options, readState!, frame.Instance, frame.ReferenceId, frame.SawElement);
                    }

                    return true;

                default:
                    if (fast)
                    {
                        ReadSimpleToken(ref reader, typeInfo, options, frame.Unmapped, frame.Namespace!, frame.Instance!, ref frame.SeenElements);
                    }
                    else
                    {
                        ReadContentToken(ref reader, typeInfo, options, readState!, frame.Unmapped);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Starts reading an incomplete child element resumably when its member allows it (an element, inline collection item
    /// or choice whose converter can stop part-way; not a member populated in place). Returns false when the child stopped
    /// (<see cref="XmlReadStack.ChildSuspended"/>) or cannot be read part-way (then it is read once complete).
    /// </summary>
    private static bool TryStartChild(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, XmlReadStack state, XmlReadFrame frame, ReadState? readState)
    {
        if (!typeInfo.FindElement(ref reader, frame.Namespace!, out XmlTypeInfo.ElementEntry entry))
        {
            return false; // skipped or captured once complete
        }

        XmlPropertyInfo property = entry.Property;
        XmlElementChoice choice = entry.Choice;
        if (IsDuplicate(frame, readState, property))
        {
            return false; // read once complete, by the code that handles duplicates
        }

        bool byChoice = property.IsInlineCollection || property.ElementChoices is not null;
        if (!byChoice && property.PopulatesExisting && frame.Instance is not null)
        {
            return false;
        }

        XmlConverter converter = byChoice ? choice.GetConverter(options) : property.EffectiveConverter;
        if (!converter.CanSuspendFor(options))
        {
            return false;
        }

        Type type = byChoice ? choice.Type : property.PropertyType;
        frame.ChildConverter = converter;
        frame.ChildType = type;
        frame.ChildProperty = property;
        frame.ChildChoice = choice;
        try
        {
            if (!converter.TryReadAsObject(ref reader, type, options, state, out object? childValue))
            {
                if (!state.ChildSuspended)
                {
                    frame.ClearChild();
                }

                return false;
            }

            AssignElement(typeInfo, readState, frame.Instance, property, choice, childValue);
            MarkSeen(frame, readState, property);
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.WrapException(ex, choice.Type, choice.Name);
        }

        frame.ClearChild();
        return true;
    }

    /// <summary>
    /// Whether a single-valued member already has its element (streaming reads). Fast-path contracts track members in
    /// <see cref="XmlReadFrame.SeenElements"/>, others in <see cref="ReadState.Assigned"/>.
    /// </summary>
    private static bool IsDuplicate(XmlReadFrame frame, ReadState? readState, XmlPropertyInfo property) =>
        !property.IsInlineCollection &&
        (readState is null ? (frame.SeenElements & (1UL << property.Index)) != 0 : readState.Assigned[property.Index]);

    private static void MarkSeen(XmlReadFrame frame, ReadState? readState, XmlPropertyInfo property)
    {
        if (readState is null && !property.IsInlineCollection)
        {
            frame.SeenElements |= 1UL << property.Index; // ReadState.Assigned is set by AssignElement
        }
    }

    /// <summary>
    /// A second element for a member that takes one value. As in System.Xml's XmlSerializer, the first one wins and the
    /// later ones are unmapped elements (ignored, captured by [XmlAnyElement], or rejected by
    /// <see cref="XmlUnmappedMemberHandling.Disallow"/>), unless <see cref="XmlSerializerOptions.AllowDuplicateElements"/>
    /// is false, which makes them an error.
    /// </summary>
    private static void ThrowIfDuplicatesDisallowed(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, XmlPropertyInfo property)
    {
        if (!options.AllowDuplicateElements)
        {
            throw new XmlException($"The element '{reader.GetName()}' is a duplicate: a value for the member '{property.MemberName}' of type '{typeInfo.Type}', which takes a single value, was already read.");
        }
    }

    /// <summary>
    /// Stores a member value read resumably, as <see cref="ReadElement"/> does (or, for fast-path contracts, as the typed
    /// accessor in <see cref="ReadSimpleObject"/> does: checked for null and assigned at once).
    /// </summary>
    private static void AssignElement(XmlTypeInfo typeInfo, ReadState? state, object? instance, XmlPropertyInfo property, XmlElementChoice choice, object? value)
    {
        if (state is null)
        {
            if (value is null && property.DisallowsNullOnRead)
            {
                throw property.NullOnRead();
            }

            property.Set!(instance!, value);
            return;
        }

        int propertyCount = typeInfo.PropertyCache.Length;
        if (property.IsInlineCollection)
        {
            IXmlCollectionConverter collection = property.InlineCollectionConverter;
            state.InlineBuffers ??= new object?[propertyCount];
            object buffer = state.InlineBuffers[property.Index] ??= collection.CreateBuffer();
            collection.AddItem(buffer, value);
        }
        else
        {
            state.Values[property.Index] = value;
        }

        state.Assigned[property.Index] = true;

        if (property.ChoiceIdentifier is not null)
        {
            state.ChoiceIds ??= new List<object>?[propertyCount];
            (state.ChoiceIds[property.Index] ??= new List<object>()).Add(ChoiceIdentifiers.ToEnum(property.ChoiceIdentifier, choice));
        }
    }

    /// <summary>Per-read scratch state.</summary>
    private sealed class ReadState
    {
        public ReadState(int propertyCount)
        {
            Values = propertyCount == 0 ? Array.Empty<object?>() : new object?[propertyCount];
            Assigned = propertyCount == 0 ? Array.Empty<bool>() : new bool[propertyCount];
        }

        public object?[] Values { get; }
        public bool[] Assigned { get; }
        public object?[]? InlineBuffers { get; set; }
        public bool[]? Populated { get; set; }                  // members read into their existing instance
        public List<object>?[]? Captured { get; set; }          // any-element captures per property
        public List<object>?[]? ChoiceIds { get; set; }         // choice identifier values per property
        public List<KeyValuePair<string, string>>? AnyAttributes { get; set; }
        public List<string>? AnyAttributeNamespaces { get; set; }  // for System.Xml.XmlAttribute members
        public XmlSerializerNamespaces? Namespaces { get; set; }
        public StringBuilder? Text { get; set; }
        public List<object>? TextItems { get; set; }            // [XmlText] string[] / XmlNode[] segments
        public XmlPropertyInfo? MixedContent { get; set; }      // [XmlAnyElement][XmlText] XmlNode[] member
        public XmlPropertyInfo? CommentTarget { get; set; }     // [XmlAnyElement] XmlNode member receiving comments

        public void Capture(XmlPropertyInfo property, object node, int propertyCount)
        {
            Captured ??= new List<object>?[propertyCount];
            (Captured[property.Index] ??= new List<object>()).Add(node);
            Assigned[property.Index] = true;
        }
    }

    /// <summary>Reads the element the reader is positioned on into a new or existing instance of the contract's type.</summary>
    /// <param name="reader">The reader, positioned on the object's start element.</param>
    /// <param name="typeInfo">The contract of the object.</param>
    /// <param name="options">The serializer options.</param>
    /// <param name="referenceId">The z:Id of the element (<see cref="XmlReferenceHandler.Preserve"/>), or null.</param>
    /// <param name="existing">The instance to populate (<see cref="XmlObjectCreationHandling.Populate"/>), or null to create one.</param>
    private static object? ReadObjectCore(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, string? referenceId, object? existing = null)
    {
        if (reader.TokenType != XmlTokenType.StartElement)
        {
            throw new XmlException($"Expected an element when reading type '{typeInfo.Type}', but the reader is positioned on '{reader.TokenType}'.");
        }

        if (typeInfo.CanUseFastRead)
        {
            return ReadSimpleObject(ref reader, typeInfo, options, referenceId, existing);
        }

        object? early = CreateEarly(ref reader, typeInfo, ref referenceId, existing);
        XmlUnmappedMemberHandling unmapped = typeInfo.UnmappedMemberHandling ?? options.UnmappedMemberHandling;
        string elementNamespace = reader.GetNamespaceUri(); // members with no explicit namespace inherit it
        ReadState state = CreateReadState(typeInfo);
        bool sawElement = false;

        while (true)
        {
            if (!reader.Read())
            {
                throw new XmlException($"Unexpected end of data while reading type '{typeInfo.Type}'.");
            }

            switch (reader.TokenType)
            {
                case XmlTokenType.StartElement:
                    sawElement = true;
                    ReadElement(ref reader, typeInfo, options, state, unmapped, elementNamespace, early);
                    break;

                case XmlTokenType.EndElement:
                    return CompleteRead(ref reader, typeInfo, options, state, early, referenceId, sawElement);

                default:
                    ReadContentToken(ref reader, typeInfo, options, state, unmapped);
                    break;
            }
        }
    }

    /// <summary>
    /// With a parameterless constructor the instance is created up front, so it can be referenced (z:Ref) from inside its
    /// own content and OnDeserializing runs before any member is assigned (the z:Id is then registered, and
    /// <paramref name="referenceId"/> cleared). Otherwise it is created at the end, and null is returned.
    /// </summary>
    private static object? CreateEarly(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, ref string? referenceId, object? existing)
    {
        if (existing is not null)
        {
            typeInfo.OnDeserializing?.Invoke(existing);
            return existing;
        }

        if (typeInfo.ParameterizedConstructor is null && typeInfo.CreateObject is not null)
        {
            object early = typeInfo.CreateObject();
            RegisterReference(ref reader, referenceId, early);
            typeInfo.OnDeserializing?.Invoke(early);
            referenceId = null;
            return early;
        }

        return null;
    }

    private static ReadState CreateReadState(XmlTypeInfo typeInfo)
    {
        var state = new ReadState(typeInfo.PropertyCache.Length);
        foreach (XmlPropertyInfo any in typeInfo.AnyElementProperties)
        {
            if (any.CapturesText)
            {
                state.MixedContent ??= any;
            }

            if (any.CanCaptureComments)
            {
                state.CommentTarget ??= any;
            }
        }

        return state;
    }

    /// <summary>Attributes, comments and text of the object's element (everything but child elements and its end).</summary>
    private static void ReadContentToken(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, ReadState state, XmlUnmappedMemberHandling unmapped)
    {
        XmlPropertyInfo? textProperty = typeInfo.TextProperty;
        int propertyCount = typeInfo.PropertyCache.Length;
        switch (reader.TokenType)
        {
            case XmlTokenType.Attribute:
                ReadAttribute(ref reader, typeInfo, options, state, unmapped);
                break;

            case XmlTokenType.Comment:
                if (state.CommentTarget is not null)
                {
                    state.Capture(state.CommentTarget, new XmlCommentNode(reader.GetString()), propertyCount);
                }

                break;

            case XmlTokenType.Text:
            case XmlTokenType.CData:
            case XmlTokenType.Whitespace:
                if (state.MixedContent is not null)
                {
                    if (reader.TokenType != XmlTokenType.Whitespace)
                    {
                        bool cdata = reader.TokenType == XmlTokenType.CData;
                        object textNode;
                        if (state.MixedContent.CollectionElementType == typeof(XmlNode))
                        {
                            textNode = cdata ? new XmlCDataNode(reader.GetString()) : (XmlNode)new XmlTextNode(reader.GetString());
                        }
                        else
                        {
                            textNode = SystemXmlNodes.CreateText(reader.GetString(), cdata); // System.Xml.XmlNode[] (xsd.exe mixed content)
                        }
                        state.Capture(state.MixedContent, textNode, propertyCount);
                    }
                }
                else if (textProperty?.TextCollectionElementType is not null)
                {
                    if (reader.TokenType != XmlTokenType.Whitespace)
                    {
                        object item = textProperty.TextCollectionElementType == typeof(string)
                            ? reader.GetString()
                            : reader.TokenType == XmlTokenType.CData && textProperty.TextCollectionElementType == typeof(XmlNode)
                                ? new XmlCDataNode(reader.GetString())
                                : (object)new XmlTextNode(reader.GetString());
                        (state.TextItems ??= new List<object>()).Add(item);
                    }
                }
                else if (textProperty is not null)
                {
                    (state.Text ??= new StringBuilder()).Append(reader.GetString());
                }
                else if (reader.TokenType != XmlTokenType.Whitespace && !XmlCharacters.IsAllWhitespace(reader.ValueSpan))
                {
                    if (unmapped == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"The type '{typeInfo.Type}' does not have a member for XML text content.");
                    }

                    UnmappedNodes.Report(ref reader, options, XmlUnmappedNodeType.Text, typeInfo.Type);
                }

                break;
        }
    }

    /// <summary>The end of the object's element: builds (or completes) the instance from the values read.</summary>
    private static object CompleteRead(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, ReadState state, object? early, string? referenceId, bool sawElement)
    {
        if (state.Text is not null && sawElement && string.IsNullOrWhiteSpace(state.Text.ToString()))
        {
            state.Text = null; // indentation between child elements is not text content
        }

        object completed = Complete(typeInfo, options, state, early, out bool created);
        if (created)
        {
            RegisterReference(ref reader, referenceId, completed);
        }

        typeInfo.OnDeserialized?.Invoke(completed);
        return completed;
    }

    /// <summary>
    /// Fast path for plain classes (parameterless constructor, only simple element/attribute members with typed setters):
    /// the instance is created up front and each value is assigned as it is read, through
    /// <see cref="XmlMemberAccessor"/>. Nothing is boxed and no per-object scratch state is allocated.
    /// </summary>
    private static object ReadSimpleObject(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, string? referenceId, object? existing)
    {
        object instance = existing ?? typeInfo.CreateObject!();
        RegisterReference(ref reader, referenceId, instance);
        typeInfo.OnDeserializing?.Invoke(instance);
        XmlUnmappedMemberHandling unmapped = typeInfo.UnmappedMemberHandling ?? options.UnmappedMemberHandling;
        string elementNamespace = reader.GetNamespaceUri(); // members with no explicit namespace inherit it
        ulong seen = 0; // members whose element has been read (fast-path contracts have at most 64 members)

        while (true)
        {
            if (!reader.Read())
            {
                throw new XmlException($"Unexpected end of data while reading type '{typeInfo.Type}'.");
            }

            if (reader.TokenType == XmlTokenType.EndElement)
            {
                typeInfo.OnDeserialized?.Invoke(instance);
                return instance;
            }

            ReadSimpleToken(ref reader, typeInfo, options, unmapped, elementNamespace, instance, ref seen);
        }
    }

    /// <summary>One token of <see cref="ReadSimpleObject"/>'s content (anything but its end): members are assigned at once.</summary>
    private static void ReadSimpleToken(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, XmlUnmappedMemberHandling unmapped, string elementNamespace, object instance, ref ulong seen)
    {
        switch (reader.TokenType)
        {
            case XmlTokenType.Attribute:
                if (IsReservedAttribute(ref reader))
                {
                    break;
                }

                XmlPropertyInfo? attribute = typeInfo.FindAttribute(ref reader);
                if (attribute is null)
                {
                    if (unmapped == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"The attribute '{reader.GetName()}' could not be mapped to any .NET member contained in type '{typeInfo.Type}'.");
                    }

                    UnmappedNodes.Report(ref reader, options, XmlUnmappedNodeType.Attribute, typeInfo.Type);
                    break;
                }

                try
                {
                    attribute.Accessor!.ReadAttribute(ref reader, instance, attribute, options);
                }
                catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
                {
                    throw XmlSerializer.WrapException(ex, attribute.PropertyType, "@" + attribute.Name);
                }

                break;

            case XmlTokenType.Text:
            case XmlTokenType.CData:
                if (!XmlCharacters.IsAllWhitespace(reader.ValueSpan))
                {
                    if (unmapped == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"The type '{typeInfo.Type}' does not have a member for XML text content.");
                    }

                    UnmappedNodes.Report(ref reader, options, XmlUnmappedNodeType.Text, typeInfo.Type);
                }

                break;

            case XmlTokenType.StartElement:
                if (!typeInfo.FindElement(ref reader, elementNamespace, out XmlTypeInfo.ElementEntry entry))
                {
                    if (unmapped == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"The element '{reader.GetName()}' (namespace '{reader.GetNamespaceUri()}') could not be mapped to any .NET member contained in type '{typeInfo.Type}'.");
                    }

                    UnmappedNodes.SkipElement(ref reader, options, typeInfo.Type);
                    break;
                }

                XmlPropertyInfo property = entry.Property;
                ulong bit = property.IsInlineCollection ? 0 : 1UL << property.Index;
                if ((seen & bit) != 0)
                {
                    // A duplicate: unmapped, as in System.Xml (fast-path contracts have no [XmlAnyElement] member).
                    ThrowIfDuplicatesDisallowed(ref reader, typeInfo, options, property);
                    if (unmapped == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"The element '{reader.GetName()}' (namespace '{reader.GetNamespaceUri()}') could not be mapped to any .NET member contained in type '{typeInfo.Type}'.");
                    }

                    UnmappedNodes.SkipElement(ref reader, options, typeInfo.Type);
                    break;
                }

                try
                {
                    property.Accessor!.ReadElement(ref reader, instance, property, options);
                }
                catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
                {
                    throw XmlSerializer.WrapException(ex, entry.Choice.Type, entry.Choice.Name);
                }

                seen |= bit;
                break;
        }
    }

    /// <summary>True for namespace declarations and <c>xml:</c> / <c>xsi:</c> attributes, which never map to members.</summary>
    private static bool IsReservedAttribute(ref Utf8XmlReader reader)
    {
        ReadOnlySpan<byte> name = reader.Name;
        if (name.Length >= 5 && name.Slice(0, 5).SequenceEqual(XmlConstants.XmlnsBytes) && (name.Length == 5 || name[5] == (byte)':'))
        {
            return true;
        }

        return IsReservedPrefixedAttribute(ref reader);
    }

    /// <summary>
    /// <c>xml:</c>, <c>xsi:</c> and (with <see cref="XmlReferenceHandler.Preserve"/>) the <c>z:Id</c>/<c>z:Ref</c> reference
    /// attributes: metadata handled by the serializer, never mapped to members.
    /// </summary>
    private static bool IsReservedPrefixedAttribute(ref Utf8XmlReader reader)
    {
        ReadOnlySpan<byte> prefix = reader.Prefix;
        if (prefix.IsEmpty)
        {
            return false;
        }

        if (prefix.SequenceEqual(XmlConstants.XmlBytes))
        {
            return true;
        }

        string ns = reader.GetNamespaceUri();
        return ns == XmlConstants.XsiNamespace ||
               (reader.ReferenceResolver is not null && ns == XmlReferenceHandler.Namespace);
    }

    private static void ReadAttribute(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, ReadState state, XmlUnmappedMemberHandling unmapped)
    {
        ReadOnlySpan<byte> name = reader.Name;
        if (name.Length >= 5 && name.Slice(0, 5).SequenceEqual(XmlConstants.XmlnsBytes) && (name.Length == 5 || name[5] == (byte)':'))
        {
            if (typeInfo.NamespaceDeclarationsProperty is not null)
            {
                state.Namespaces ??= new XmlSerializerNamespaces();
                state.Namespaces.Add(name.Length == 5 ? string.Empty : reader.GetLocalName(), reader.GetString());
            }

            return;
        }

        if (IsReservedPrefixedAttribute(ref reader))
        {
            return; // xml:lang, xml:space, xsi:type, xsi:nil, xsi:schemaLocation, z:Id, z:Ref ...
        }

        XmlPropertyInfo? property = typeInfo.FindAttribute(ref reader);
        if (property is null)
        {
            if (typeInfo.AnyAttributeProperty is not null)
            {
                (state.AnyAttributes ??= new List<KeyValuePair<string, string>>()).Add(new KeyValuePair<string, string>(reader.GetName(), reader.GetString()));
                if (typeInfo.AnyAttributeProperty.CapturesSystemXmlAttributes)
                {
                    (state.AnyAttributeNamespaces ??= new List<string>()).Add(reader.GetNamespaceUri());
                }

                return;
            }

            if (unmapped == XmlUnmappedMemberHandling.Disallow)
            {
                throw new XmlException($"The attribute '{reader.GetName()}' could not be mapped to any .NET member contained in type '{typeInfo.Type}'.");
            }

            UnmappedNodes.Report(ref reader, options, XmlUnmappedNodeType.Attribute, typeInfo.Type);
            return;
        }

        try
        {
            state.Values[property.Index] = property.EffectiveConverter.ReadAttributeAsObject(ref reader, property.PropertyType, options);
            state.Assigned[property.Index] = true;
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.WrapException(ex, property.PropertyType, "@" + property.Name);
        }
    }

    private static void ReadElement(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, ReadState state, XmlUnmappedMemberHandling unmapped, string elementNamespace, object? instance)
    {
        if (!typeInfo.FindElement(ref reader, elementNamespace, out XmlTypeInfo.ElementEntry entry))
        {
            ReadUnmappedElement(ref reader, typeInfo, options, state, unmapped);
            return;
        }

        XmlPropertyInfo property = entry.Property;
        XmlElementChoice choice = entry.Choice;
        if (!property.IsInlineCollection && state.Assigned[property.Index])
        {
            ThrowIfDuplicatesDisallowed(ref reader, typeInfo, options, property);
            ReadUnmappedElement(ref reader, typeInfo, options, state, unmapped); // as in System.Xml: the first one wins
            return;
        }

        ReadMappedElement(ref reader, typeInfo, options, state, property, choice, instance);
    }

    /// <summary>An element without a member (or a duplicate): captured by [XmlAnyElement], rejected, or skipped.</summary>
    private static void ReadUnmappedElement(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, ReadState state, XmlUnmappedMemberHandling unmapped)
    {
        XmlPropertyInfo? any = FindAnyElement(ref reader, typeInfo);
        if (any is not null)
        {
            object captured;
            if (any.CollectionElementType == typeof(XmlElement) || any.PropertyType == typeof(XmlElement))
            {
                captured = XmlElement.ParseValue(ref reader);
            }
            else if (SystemXmlNodes.IsNodeType(any.CollectionElementType ?? any.PropertyType))
            {
                captured = SystemXmlNodes.ParseElement(ref reader); // System.Xml.XmlElement (svcutil / xsd.exe models)
            }
            else
            {
                captured = XmlNode.Parse(ref reader);
            }

            state.Capture(any, captured, typeInfo.PropertyCache.Length);
            return;
        }

        if (unmapped == XmlUnmappedMemberHandling.Disallow)
        {
            throw new XmlException($"The element '{reader.GetName()}' (namespace '{reader.GetNamespaceUri()}') could not be mapped to any .NET member contained in type '{typeInfo.Type}'.");
        }

        UnmappedNodes.SkipElement(ref reader, options, typeInfo.Type);
    }

    private static void ReadMappedElement(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, XmlSerializerOptions options, ReadState state, XmlPropertyInfo property, XmlElementChoice choice, object? instance)
    {
        try
        {
            if (property.IsInlineCollection)
            {
                IXmlCollectionConverter collection = property.InlineCollectionConverter;
                state.InlineBuffers ??= new object?[typeInfo.PropertyCache.Length];
                object buffer = state.InlineBuffers[property.Index] ??= collection.CreateBuffer();
                collection.AddItem(buffer, choice.GetConverter(options).ReadAsObject(ref reader, choice.Type, options));
            }
            else if (property.ElementChoices is not null)
            {
                state.Values[property.Index] = choice.GetConverter(options).ReadAsObject(ref reader, choice.Type, options);
            }
            else if (property.PopulatesExisting && instance is not null && !reader.IsNil() &&
                     property.Get!(instance) is { } existing &&
                     TryPopulate(ref reader, property, existing, options, out object? result))
            {
                state.Values[property.Index] = result;
                if (ReferenceEquals(result, existing))
                {
                    (state.Populated ??= new bool[typeInfo.PropertyCache.Length])[property.Index] = true;
                }
            }
            else
            {
                state.Values[property.Index] = property.EffectiveConverter.ReadAsObject(ref reader, property.PropertyType, options);
            }

            state.Assigned[property.Index] = true;

            if (property.ChoiceIdentifier is not null)
            {
                state.ChoiceIds ??= new List<object>?[typeInfo.PropertyCache.Length];
                (state.ChoiceIds[property.Index] ??= new List<object>()).Add(ChoiceIdentifiers.ToEnum(property.ChoiceIdentifier, choice));
            }
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.WrapException(ex, choice.Type, choice.Name);
        }
    }

    /// <summary>
    /// <see cref="XmlObjectCreationHandling.Populate"/>: reads an object member into <paramref name="existing"/>, or appends
    /// the items of a collection member to it. <paramref name="result"/> is <paramref name="existing"/> when it was populated;
    /// a collection that cannot grow (an array, a read-only collection) is replaced by the items read. Returns false, without
    /// moving the reader, when the existing object cannot be populated.
    /// </summary>
    private static bool TryPopulate(ref Utf8XmlReader reader, XmlPropertyInfo property, object existing, XmlSerializerOptions options, out object? result)
    {
        XmlConverter converter = property.EffectiveConverter;
        if (converter is IXmlCollectionConverter)
        {
            object? items = converter.ReadAsObject(ref reader, property.PropertyType, options);
            result = items is not null && CollectionPopulation.TryAppend(converter, existing, items) ? existing : items;
            return true;
        }

        // The runtime type decides the members (the existing value may be a derived type).
        XmlConverter runtimeConverter = existing.GetType() == property.PropertyType ? converter : options.GetConverterInternal(existing.GetType());
        if (runtimeConverter is IObjectConverter objectConverter && objectConverter.TryPopulateObject(ref reader, existing, options))
        {
            result = existing;
            return true;
        }

        result = null;
        return false;
    }

    private static XmlPropertyInfo? FindAnyElement(ref Utf8XmlReader reader, XmlTypeInfo typeInfo)
    {
        XmlPropertyInfo[] candidates = typeInfo.AnyElementProperties;
        if (candidates.Length == 0)
        {
            return null;
        }

        string localName = reader.GetLocalName();
        string ns = reader.GetNamespaceUri();
        XmlPropertyInfo? catchAll = null;
        foreach (XmlPropertyInfo candidate in candidates)
        {
            foreach (KeyValuePair<string?, string?> filter in candidate.AnyElementFilters!)
            {
                bool nameMatches = filter.Key is null || filter.Key == localName;
                bool nsMatches = filter.Value is null || typeInfo.Options.IgnoreNamespacesOnRead || filter.Value == ns;
                if (nameMatches && nsMatches)
                {
                    if (filter.Key is not null || filter.Value is not null)
                    {
                        return candidate; // a specific filter wins over a catch-all
                    }

                    catchAll ??= candidate;
                }
            }
        }

        return catchAll;
    }

    /// <summary>
    /// Assigns the collected values. Uses <paramref name="instance"/> when it was created up front; otherwise constructs it
    /// (<paramref name="created"/> = true) and runs OnDeserializing before members are assigned.
    /// </summary>
    private static object Complete(XmlTypeInfo typeInfo, XmlSerializerOptions options, ReadState state, object? instance, out bool created)
    {
        XmlPropertyInfo[] properties = typeInfo.PropertyCache;
        object?[] values = state.Values;
        bool[] assigned = state.Assigned;

        XmlPropertyInfo? textProperty = typeInfo.TextProperty;
        if (textProperty is not null && state.Text is not null)
        {
            try
            {
                values[textProperty.Index] = textProperty.EffectiveConverter.ReadFromStringAsObject(state.Text.ToString(), options);
                assigned[textProperty.Index] = true;
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, textProperty.PropertyType, "text()");
            }
        }

        if (textProperty is not null && state.TextItems is not null)
        {
            values[textProperty.Index] = CapturedElements.ToCollection(textProperty.PropertyType, textProperty.TextCollectionElementType!, state.TextItems);
            assigned[textProperty.Index] = true;
        }

        if (state.InlineBuffers is not null)
        {
            for (int i = 0; i < state.InlineBuffers.Length; i++)
            {
                object? buffer = state.InlineBuffers[i];
                if (buffer is not null)
                {
                    values[i] = properties[i].InlineCollectionConverter.CompleteBuffer(buffer);
                }
            }
        }

        if (state.Captured is not null)
        {
            for (int i = 0; i < state.Captured.Length; i++)
            {
                List<object>? captured = state.Captured[i];
                if (captured is not null)
                {
                    values[i] = CapturedElements.ToMemberValue(properties[i], captured);
                }
            }
        }

        if (typeInfo.AnyAttributeProperty is not null && state.AnyAttributes is not null)
        {
            XmlPropertyInfo p = typeInfo.AnyAttributeProperty;
            values[p.Index] = p.CapturesSystemXmlAttributes
                ? SystemXmlNodes.ToAttributes(p.PropertyType, state.AnyAttributes, state.AnyAttributeNamespaces!)
                : CapturedElements.ToAttributeValue(p.PropertyType, state.AnyAttributes);
            assigned[p.Index] = true;
        }

        if (typeInfo.NamespaceDeclarationsProperty is not null && state.Namespaces is not null)
        {
            XmlPropertyInfo p = typeInfo.NamespaceDeclarationsProperty;
            values[p.Index] = SystemXmlNodes.ToMemberValue(p.PropertyType, state.Namespaces);
            assigned[p.Index] = true;
        }

        if (typeInfo.HasRequiredProperties)
        {
            List<string>? missing = null;
            foreach (XmlPropertyInfo p in properties)
            {
                if ((p.IsRequired || p.IsRequiredConstructorParameter) && !assigned[p.Index])
                {
                    (missing ??= new List<string>()).Add(p.Name);
                }
            }

            if (missing is not null)
            {
                throw new XmlException($"The type '{typeInfo.Type}' is missing required members: {string.Join(", ", missing)}.");
            }
        }

        for (int i = 0; i < properties.Length; i++)
        {
            if (assigned[i] && values[i] is null && properties[i].DisallowsNullOnRead)
            {
                throw XmlSerializer.WrapException(properties[i].NullOnRead(), properties[i].PropertyType, properties[i].Name);
            }
        }

        created = instance is null;
        if (instance is null)
        {
            instance = CreateInstance(typeInfo, properties, values, assigned);
            typeInfo.OnDeserializing?.Invoke(instance);
        }

        for (int i = 0; i < properties.Length; i++)
        {
            if (!assigned[i])
            {
                continue;
            }

            XmlPropertyInfo p = properties[i];
            if (state.Populated?[i] == true)
            {
                // Read into the existing instance; only a struct (a boxed copy) has to be stored back.
                if (p.PropertyType.IsValueType)
                {
                    p.Set!(instance, values[i]);
                }
            }
            else if (!(p.IsConstructorParameter && typeInfo.ParameterizedConstructor is not null))
            {
                object? value = values[i];
                if (!(value is null && p.IsNonNullableValueType))
                {
                    if (p.Set is not null)
                    {
                        p.Set(instance, value);
                    }
                    else if (value is not null && p.Get is not null)
                    {
                        PopulateReadOnlyMember(p, instance, value);
                    }
                }
            }

            if (p.ChoiceIdentifier?.Set is not null && state.ChoiceIds?[i] is List<object> ids)
            {
                p.ChoiceIdentifier.Set(instance, ChoiceIdentifiers.ToMemberValue(p.ChoiceIdentifier, ids, p.IsInlineCollection));
            }
        }

        return instance;
    }

    private static object CreateInstance(XmlTypeInfo typeInfo, XmlPropertyInfo[] properties, object?[] values, bool[] assigned)
    {
        if (typeInfo.ParameterizedConstructor is not null)
        {
            int[] map = typeInfo.ConstructorParameterToProperty!;
            object?[] defaults = typeInfo.ConstructorParameterDefaults!;
            object?[] args = new object?[map.Length];
            for (int j = 0; j < map.Length; j++)
            {
                int index = map[j];
                args[j] = index >= 0 && assigned[index] && (values[index] is not null || !properties[index].IsNonNullableValueType)
                    ? values[index]
                    : defaults[j];
            }

            try
            {
                return typeInfo.ParameterizedConstructor.Invoke(args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw new XmlException($"The constructor of type '{typeInfo.Type}' threw an exception: {ex.InnerException.Message}", ex.InnerException);
            }
            catch (Exception ex) when (ex is not XmlException and not OutOfMemoryException)
            {
                // Source-generated constructors are called directly; report them the same way as reflection does.
                throw new XmlException($"The constructor of type '{typeInfo.Type}' threw an exception: {ex.Message}", ex);
            }
        }

        Func<object>? create = typeInfo.CreateObject;
        if (create is null)
        {
            throw new NotSupportedException($"Deserialization of type '{typeInfo.Type}' is not supported: it has no parameterless constructor, no single public constructor and no [XmlConstructor].");
        }

        return create();
    }

    /// <summary>
    /// For a get-only member (e.g. <c>public List&lt;T&gt; Items { get; } = new();</c>), adds the read items/entries to the existing instance.
    /// </summary>
    private static void PopulateReadOnlyMember(XmlPropertyInfo property, object instance, object value)
    {
        object? existing = property.Get!(instance);
        if (existing is not null)
        {
            // An [XmlAttribute] list or a custom converter does not append itself; the member type's built-in collection
            // converter can (it is typed, so no reflection is needed).
            XmlConverter converter = property.EffectiveConverter;
            if (converter is not IXmlCollectionConverter)
            {
                try
                {
                    converter = property.Options.GetConverterInternal(property.PropertyType);
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
                {
                    // not a supported collection type: only non-generic lists can be appended to
                }
            }

            CollectionPopulation.TryAppend(converter, existing, value);
        }
    }

    // ================================================================== write

    public override void Write(Utf8XmlWriter writer, T value, XmlSerializerOptions options)
    {
        if (typeof(T).IsValueType || (writer.ReferenceResolver is null && !s_isReference))
        {
            WriteValue(writer, value, options);
            return;
        }

        // XmlReferenceHandler: z:Ref for an object written before (Preserve), nil for a cycle (IgnoreCycles).
        if (BeginReferenceWrite(writer, value!, out bool pushed, s_isReference))
        {
            return;
        }

        try
        {
            WriteValue(writer, value, options);
        }
        finally
        {
            EndReferenceWrite(writer, value!, pushed);
        }
    }

    /// <summary>
    /// The derived type to write <paramref name="value"/> as (with <c>xsi:type</c>), or null to write it as
    /// <typeparamref name="T"/>. Throws for an unknown derived type with <see cref="XmlUnknownDerivedTypeHandling.FailSerialization"/>.
    /// </summary>
    private static XmlDerivedType? FindDerivedType(object value, XmlTypeInfo typeInfo)
    {
        XmlPolymorphismOptions? polymorphism = typeInfo.PolymorphismOptions;
        Type runtimeType = value.GetType();
        if (polymorphism is null || runtimeType == typeof(T))
        {
            return null;
        }

        XmlDerivedType? target = null;
        for (Type? t = runtimeType; t is not null && t != typeof(T); t = t.BaseType)
        {
            foreach (XmlDerivedType d in polymorphism.DerivedTypes)
            {
                if (d.DerivedType == t)
                {
                    target = d;
                    break;
                }
            }

            if (target is not null || polymorphism.UnknownDerivedTypeHandling != XmlUnknownDerivedTypeHandling.FallBackToNearestAncestor)
            {
                break;
            }
        }

        if (target is null && polymorphism.UnknownDerivedTypeHandling == XmlUnknownDerivedTypeHandling.FailSerialization)
        {
            throw new InvalidOperationException($"The type '{runtimeType}' was not expected. Use the [XmlInclude] attribute on '{typeof(T)}' to specify types that are not known statically.");
        }

        return target;
    }

    private void WriteValue(Utf8XmlWriter writer, T value, XmlSerializerOptions options)
    {
        XmlTypeInfo typeInfo = GetTypeInfo(options);
        if (typeInfo.PolymorphismOptions is not null)
        {
            XmlDerivedType? target = FindDerivedType(value!, typeInfo);
            if (target is not null)
            {
                XmlDerivedType derived = target.Value;
                WriteXsiType(writer, derived.TypeDiscriminator, derived.TypeNamespace);
                XmlConverter converter = options.GetConverterInternal(derived.DerivedType);
                if (converter is IObjectConverter objectConverter)
                {
                    objectConverter.WriteObject(writer, value!, options);
                }
                else
                {
                    converter.WriteAsObject(writer, value, options);
                }

                return;
            }
        }

        WriteObjectCore(writer, value!, typeInfo, options);
    }

    void IObjectConverter.WriteObject(Utf8XmlWriter writer, object value, XmlSerializerOptions options) =>
        WriteObjectCore(writer, value, GetTypeInfo(options), options);

    XmlTypeInfo IObjectConverter.GetObjectTypeInfo(XmlSerializerOptions options) => GetTypeInfo(options);

    // ------------------------------------------------------------------ streaming write (resumable)

    internal override bool CanSuspend => true;

    /// <summary>Objects with only simple members are written whole and read once complete (they are small).</summary>
    internal override bool CanSuspendFor(XmlSerializerOptions options) => GetTypeInfo(options).HasSuspendableMembers;

    /// <summary>
    /// Writes the value like <see cref="Write"/>, stopping between child elements when the state asks for a flush. The
    /// start (references, <c>xsi:type</c>, namespace declarations, attributes, text) is written in the first pass.
    /// </summary>
    internal override bool TryWriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options, XmlWriteStack state)
    {
        XmlWriteFrame frame = state.Push();
        if (!frame.Started)
        {
            CheckDepth(writer, options);
            frame.Started = true;
            frame.Value = value;

            // XmlReferenceHandler: z:Ref for an object written before (Preserve), nil for a cycle (IgnoreCycles).
            if (!typeof(T).IsValueType && (writer.ReferenceResolver is not null || s_isReference))
            {
                if (BeginReferenceWrite(writer, value!, out bool pushed, s_isReference))
                {
                    state.Pop();
                    return true;
                }

                frame.Pushed = pushed;
            }

            XmlTypeInfo typeInfo = GetTypeInfo(options);
            XmlDerivedType? target = typeInfo.PolymorphismOptions is null ? null : FindDerivedType(value!, typeInfo);
            if (target is not null)
            {
                XmlDerivedType derived = target.Value;
                WriteXsiType(writer, derived.TypeDiscriminator, derived.TypeNamespace);
                XmlConverter converter = options.GetConverterInternal(derived.DerivedType);
                if (converter is not IObjectConverter objectConverter)
                {
                    converter.WriteAsObject(writer, value, options); // not an object contract: written whole
                    Complete(writer, state, frame);
                    return true;
                }

                typeInfo = objectConverter.GetObjectTypeInfo(options);
            }

            frame.TypeInfo = typeInfo;
            typeInfo.OnSerializing?.Invoke(value!);
            ObjectMemberWriter.WriteStartContent(writer, value!, typeInfo, options);
        }

        if (!TryWriteElements(writer, frame.Value!, frame.TypeInfo!, options, state, frame))
        {
            state.Suspend();
            return false;
        }

        frame.TypeInfo!.OnSerialized?.Invoke(frame.Value!);
        Complete(writer, state, frame);
        return true;
    }

    private static void Complete(Utf8XmlWriter writer, XmlWriteStack state, XmlWriteFrame frame)
    {
        if (frame.Pushed)
        {
            EndReferenceWrite(writer, frame.Value!, pushed: true);
        }

        state.Pop();
    }

    /// <summary>The element members from <see cref="XmlWriteFrame.Index"/> on; false when stopped for a flush.</summary>
    private static bool TryWriteElements(Utf8XmlWriter writer, object value, XmlTypeInfo typeInfo, XmlSerializerOptions options, XmlWriteStack state, XmlWriteFrame frame)
    {
        XmlPropertyInfo[] properties = typeInfo.ElementProperties;
        for (; frame.Index < properties.Length; frame.Index++)
        {
            XmlPropertyInfo property = properties[frame.Index];
            bool inProgress = frame.ChildOpen || frame.Enumerator is not null;
            if (!inProgress)
            {
                if (state.ShouldFlush)
                {
                    return false;
                }

                if (!IsSuspendable(property, options))
                {
                    ObjectMemberWriter.WriteElementProperty(writer, value, property, options);
                    continue;
                }
            }

            try
            {
                if (!TryWriteElementProperty(writer, value, property, options, state, frame, inProgress))
                {
                    return false;
                }
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, property.PropertyType, property.Name);
            }
        }

        return true;
    }

    /// <summary>Members that may stop part-way: inline collections, and elements whose value has an object or collection contract.</summary>
    private static bool IsSuspendable(XmlPropertyInfo property, XmlSerializerOptions options) =>
        property.Kind != XmlPropertyKind.AnyElement &&
        (property.IsInlineCollection || property.ElementChoices is not null || property.EffectiveConverter.CanSuspendFor(options));

    /// <summary>Writes (or continues) one suspendable member; false when stopped for a flush.</summary>
    private static bool TryWriteElementProperty(
        Utf8XmlWriter writer, object owner, XmlPropertyInfo property, XmlSerializerOptions options, XmlWriteStack state, XmlWriteFrame frame, bool inProgress)
    {
        if (!inProgress)
        {
            if (property.Get is null)
            {
                return true;
            }

            // As the typed accessor path of WriteElementProperty: a member ignored always is skipped before it is read.
            if (property.Accessor is { CanGet: true } && !property.HasDefaultValue && property.ShouldSerialize is null &&
                property.IgnoreCondition == XmlIgnoreCondition.Always)
            {
                return true;
            }

            object? propertyValue = property.Get(owner);
            if (propertyValue is null && property.DisallowsNullOnWrite)
            {
                throw property.NullOnWrite();
            }

            if (property.ShouldSkip(owner, propertyValue))
            {
                return true;
            }

            if (!property.IsInlineCollection)
            {
                if (property.ElementChoices is null)
                {
                    return TryWriteChild(writer, property.EncodedName, property.Namespace, propertyValue, property.EffectiveConverter, options, state, frame);
                }

                XmlElementChoice choice = property.ChoiceIdentifier is not null
                    ? ChoiceIdentifiers.FromEnum(property, property.ChoiceIdentifier.Get?.Invoke(owner))
                    : XmlItemMapping.Select(property.Choices, propertyValue);
                return TryWriteChild(writer, choice.EncodedName, choice.Namespace, propertyValue, propertyValue is null ? null : choice.GetConverter(options), options, state, frame);
            }

            if (propertyValue is null)
            {
                return true;
            }

            frame.Identifiers = property.ChoiceIdentifier?.Get?.Invoke(owner) as IList;
            frame.ItemIndex = 0;
            frame.Enumerator = property.InlineCollectionConverter.EnumerateItems(propertyValue).GetEnumerator();
        }
        else if (frame.ChildOpen)
        {
            // Continue the child element that stopped.
            if (!frame.ChildConverter!.TryWriteAsObject(writer, frame.ChildValue, options, state))
            {
                return false;
            }

            writer.WriteEndElement();
            frame.ClearChild();
            if (frame.Enumerator is null)
            {
                return true; // that was the member's only element
            }
        }

        // Inline collection: one element per item.
        IEnumerator items = frame.Enumerator!;
        IList? identifiers = frame.Identifiers;
        while (true)
        {
            if (state.ShouldFlush)
            {
                return false;
            }

            if (!items.MoveNext())
            {
                break;
            }

            object? item = items.Current;
            int index = frame.ItemIndex++;
            XmlElementChoice choice = identifiers is not null
                ? ChoiceIdentifiers.FromEnum(property, index < identifiers.Count ? identifiers[index] : null)
                : XmlItemMapping.Select(property.Choices, item);
            if (item is null && !choice.IsNullable)
            {
                continue;
            }

            if (!TryWriteChild(writer, choice.EncodedName, choice.Namespace, item, item is null ? null : choice.GetConverter(options), options, state, frame))
            {
                return false;
            }
        }

        frame.ClearItems();
        return true;
    }

    /// <summary>
    /// Writes a child element: start tag, the value (nil for null) and end tag. A suspendable converter that stops leaves
    /// the element open, recorded in <paramref name="frame"/>.
    /// </summary>
    private static bool TryWriteChild(
        Utf8XmlWriter writer, XmlEncodedName name, string? ns, object? value, XmlConverter? converter, XmlSerializerOptions options, XmlWriteStack state, XmlWriteFrame frame)
    {
        WriteStartElement(writer, name, ns);
        if (value is null)
        {
            WriteNil(writer);
        }
        else if (!converter!.CanSuspendFor(options))
        {
            converter.WriteAsObject(writer, value, options);
        }
        else
        {
            frame.ChildOpen = true;
            frame.ChildValue = value;
            frame.ChildConverter = converter;
            if (!converter.TryWriteAsObject(writer, value, options, state))
            {
                return false;
            }

            frame.ClearChild();
        }

        writer.WriteEndElement();
        return true;
    }

    private static void WriteObjectCore(Utf8XmlWriter writer, object value, XmlTypeInfo typeInfo, XmlSerializerOptions options)
    {
        typeInfo.OnSerializing?.Invoke(value);
        if (typeInfo.ObjectWriter is { } fast)
        {
            fast.Write(writer, value); // generated code (XmlSourceGenerationMode.Serialization)
        }
        else
        {
            ObjectMemberWriter.WriteMembers(writer, value, typeInfo, options);
        }

        typeInfo.OnSerialized?.Invoke(value);
    }
}

/// <summary>
/// Writes an object's members from its contract (the general path, shared by in-memory and streaming writes and used by
/// generated fast paths for the members they leave to it).
/// </summary>
internal static class ObjectMemberWriter
{
    internal static void WriteMembers(Utf8XmlWriter writer, object value, XmlTypeInfo typeInfo, XmlSerializerOptions options)
    {
        WriteStartContent(writer, value, typeInfo, options);

        // 5. Elements (and any-element members) in order
        foreach (XmlPropertyInfo property in typeInfo.ElementProperties)
        {
            WriteElementProperty(writer, value, property, options);
        }
    }

    /// <summary>Writes everything before the child elements: namespace declarations, attributes and text.</summary>
    internal static void WriteStartContent(Utf8XmlWriter writer, object value, XmlTypeInfo typeInfo, XmlSerializerOptions options)
    {
        // 1. Namespace declarations first so their prefixes are used by everything below.
        WriteNamespaceDeclarations(writer, value, typeInfo);

        // 2. Attributes
        foreach (XmlPropertyInfo property in typeInfo.AttributeProperties)
        {
            WriteAttributeProperty(writer, value, property, options);
        }

        WriteAnyAttributesAndText(writer, value, typeInfo, options);
    }

    /// <summary>The namespace declarations of an <c>[XmlNamespaceDeclarations]</c> member.</summary>
    internal static void WriteNamespaceDeclarations(Utf8XmlWriter writer, object value, XmlTypeInfo typeInfo)
    {
        XmlPropertyInfo? namespaces = typeInfo.NamespaceDeclarationsProperty;
        XmlSerializerNamespaces? declarations = null;
        if (namespaces?.Get is not null)
        {
            object? declared = namespaces.Get(value);
            declarations = declared as XmlSerializerNamespaces ?? (declared is null ? null : SystemXmlNodes.FromSystemXml(declared));
        }

        if (declarations is not null)
        {
            foreach (XmlQualifiedName declaration in declarations.ToArray())
            {
                if (declaration.Name.Length > 0 && declaration.Namespace.Length == 0)
                {
                    continue; // a prefix cannot be undeclared in XML 1.0
                }

                writer.WriteNamespaceDeclaration(declaration.Name, declaration.Namespace);
            }
        }
    }

    /// <summary>Writes one attribute member (nothing for a null or skipped value).</summary>
    internal static void WriteAttributeProperty(Utf8XmlWriter writer, object value, XmlPropertyInfo property, XmlSerializerOptions options)
    {
        if (property.Accessor is { CanGet: true } attributeAccessor && !property.HasDefaultValue && property.ShouldSerialize is null)
        {
            try
            {
                attributeAccessor.WriteAttribute(writer, value, property, options); // typed: no boxing
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, property.PropertyType, "@" + property.Name);
            }

            return;
        }

        if (property.Get is null)
        {
            return;
        }

        object? propertyValue = property.Get(value);
        if (propertyValue is null && property.DisallowsNullOnWrite)
        {
            throw XmlSerializer.WrapException(property.NullOnWrite(), property.PropertyType, "@" + property.Name);
        }

        if (propertyValue is null || property.ShouldSkip(value, propertyValue))
        {
            return;
        }

        try
        {
            XmlEncodedName name = property.EncodedName;
            if (!string.IsNullOrEmpty(property.Namespace))
            {
                string? prefix = writer.GetOrDeclarePrefix(property.Namespace!);
                int colon = property.Name.IndexOf(':');
                string localName = colon < 0 ? property.Name : property.Name.Substring(colon + 1);
                name = XmlEncodedName.Create(prefix is null ? localName : prefix + ":" + localName);
            }

            property.EffectiveConverter.WriteAttributeAsObject(writer, name, propertyValue, options);
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.WrapException(ex, property.PropertyType, "@" + property.Name);
        }
    }

    /// <summary>Writes what follows the attribute members: captured any-attributes, then text.</summary>
    internal static void WriteAnyAttributesAndText(Utf8XmlWriter writer, object value, XmlTypeInfo typeInfo, XmlSerializerOptions options)
    {
        // 3. Any attributes
        XmlPropertyInfo? anyAttribute = typeInfo.AnyAttributeProperty;
        if (anyAttribute?.Get is not null && anyAttribute.CapturesSystemXmlAttributes)
        {
            SystemXmlNodes.WriteAttributes(writer, anyAttribute.Get(value));
        }
        else if (anyAttribute?.Get is not null && anyAttribute.Get(value) is IEnumerable<KeyValuePair<string, string>> extraAttributes)
        {
            foreach (KeyValuePair<string, string> attribute in extraAttributes)
            {
                writer.WriteAttributeString(attribute.Key, attribute.Value);
            }
        }

        // 4. Text
        XmlPropertyInfo? textProperty = typeInfo.TextProperty;
        if (textProperty?.Get is not null)
        {
            object? propertyValue = textProperty.Get(value);
            if (propertyValue is not null && !textProperty.ShouldSkip(value, propertyValue))
            {
                if (textProperty.TextCollectionElementType is not null)
                {
                    foreach (object? segment in (IEnumerable)propertyValue)
                    {
                        if (segment is string text)
                        {
                            writer.WriteStringValue(text);
                        }
                        else if (segment is XmlNode node)
                        {
                            node.WriteTo(writer);
                        }
                    }
                }
                else
                {
                    textProperty.EffectiveConverter.WriteAsObject(writer, propertyValue, options);
                }
            }
        }
    }

    /// <summary>Writes one element member (an element, an inline collection or captured any-elements) completely.</summary>
    internal static void WriteElementProperty(Utf8XmlWriter writer, object value, XmlPropertyInfo property, XmlSerializerOptions options)
    {
        if (property.Accessor is { CanGet: true } elementAccessor && !property.HasDefaultValue && property.ShouldSerialize is null)
        {
            try
            {
                elementAccessor.WriteElement(writer, value, property, options); // typed: no boxing
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, property.PropertyType, property.Name);
            }

            return;
        }

        if (property.Get is null)
        {
            return;
        }

        object? propertyValue = property.Get(value);
        if (propertyValue is null && property.DisallowsNullOnWrite)
        {
            throw XmlSerializer.WrapException(property.NullOnWrite(), property.PropertyType, property.Name);
        }

        if (property.ShouldSkip(value, propertyValue))
        {
            return;
        }

        try
        {
            if (property.Kind == XmlPropertyKind.AnyElement)
            {
                CapturedElements.Write(writer, propertyValue);
            }
            else if (property.IsInlineCollection)
            {
                WriteInlineCollection(writer, value, property, propertyValue, options);
            }
            else
            {
                WriteElementMember(writer, value, property, propertyValue, options);
            }
        }
        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
        {
            throw XmlSerializer.WrapException(ex, property.PropertyType, property.Name);
        }
    }

    internal static void WriteElementMember(Utf8XmlWriter writer, object owner, XmlPropertyInfo property, object? propertyValue, XmlSerializerOptions options)
    {
        if (property.ElementChoices is null)
        {
            XmlConverter.WriteStartElement(writer, property.EncodedName, property.Namespace);
            if (propertyValue is null)
            {
                XmlConverter.WriteNil(writer);
            }
            else
            {
                property.EffectiveConverter.WriteAsObject(writer, propertyValue, options);
            }

            writer.WriteEndElement();
            return;
        }

        XmlElementChoice choice = property.ChoiceIdentifier is not null
            ? ChoiceIdentifiers.FromEnum(property, property.ChoiceIdentifier.Get?.Invoke(owner))
            : XmlItemMapping.Select(property.Choices, propertyValue);
        WriteChoice(writer, choice, propertyValue, options);
    }

    internal static void WriteInlineCollection(Utf8XmlWriter writer, object owner, XmlPropertyInfo property, object? collection, XmlSerializerOptions options)
    {
        if (collection is null)
        {
            return;
        }

        IList? identifiers = property.ChoiceIdentifier?.Get?.Invoke(owner) as IList;
        int index = 0;
        foreach (object? item in property.InlineCollectionConverter.EnumerateItems(collection))
        {
            XmlElementChoice choice = identifiers is not null
                ? ChoiceIdentifiers.FromEnum(property, index < identifiers.Count ? identifiers[index] : null)
                : XmlItemMapping.Select(property.Choices, item);
            index++;

            if (item is null && !choice.IsNullable)
            {
                continue;
            }

            WriteChoice(writer, choice, item, options);
        }
    }

    internal static void WriteChoice(Utf8XmlWriter writer, XmlElementChoice choice, object? value, XmlSerializerOptions options)
    {
        XmlConverter.WriteStartElement(writer, choice.EncodedName, choice.Namespace);
        if (value is null)
        {
            XmlConverter.WriteNil(writer);
        }
        else
        {
            choice.GetConverter(options).WriteAsObject(writer, value, options);
        }

        writer.WriteEndElement();
    }
}

/// <summary>Helpers for [XmlChoiceIdentifier] members.</summary>
internal static class ChoiceIdentifiers
{
    private static readonly ConcurrentDictionary<Type, KeyValuePair<string, object>[]> s_names = new();

    /// <summary>The (XML name, value) pairs of an enum, in declaration order, from its statically typed converter.</summary>
    private static KeyValuePair<string, object>[] GetNames(Type enumType, XmlSerializerOptions options)
    {
        if (!s_names.TryGetValue(enumType, out KeyValuePair<string, object>[]? names))
        {
            names = options.GetConverterInternal(enumType) is IXmlEnumConverter enumConverter
                ? enumConverter.GetNamedValues()
                : GetNamesWithReflection(enumType); // a custom converter replaces the built-in enum converter
            s_names.TryAdd(enumType, names);
        }

        return names;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = XmlSerializer.ReflectionGuardJustification)]
    private static KeyValuePair<string, object>[] GetNamesWithReflection(Type enumType)
    {
        if (!XmlSerializer.IsReflectionEnabledByDefault)
        {
            throw new NotSupportedException(
                $"The names of the choice identifier enum '{enumType}' cannot be read: its converter is not the built-in enum converter, and reflection-based serialization is disabled.");
        }

        return ReadEnumFields(enumType);
    }

    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    private static KeyValuePair<string, object>[] ReadEnumFields(Type enumType)
    {
        var names = new List<KeyValuePair<string, object>>();
        foreach (FieldInfo field in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            string name = SystemXmlAttributes.GetEnumName(field);
            names.Add(new KeyValuePair<string, object>(name, field.GetValue(null)!));
        }

        return names.ToArray();
    }

    /// <summary>The enum type of an identifier member (the enum, or the item type of an array/List of the enum).</summary>
    private static Type GetEnumType(XmlPropertyInfo identifier)
    {
        Type memberType = identifier.PropertyType;
        if (memberType.IsEnum)
        {
            return memberType;
        }

        return (identifier.Options.GetConverterInternal(memberType) as IXmlCollectionConverter)?.ElementType
            ?? XmlTypeNames.GetEnumerableElementType(memberType)!;
    }

    private static bool NameMatches(string enumName, XmlElementChoice choice) =>
        enumName == choice.Name || (choice.Namespace is not null && enumName == choice.Namespace + ":" + choice.Name);

    /// <summary>The enum value that identifies <paramref name="choice"/>.</summary>
    public static object ToEnum(XmlPropertyInfo identifier, XmlElementChoice choice)
    {
        Type enumType = GetEnumType(identifier);
        foreach (KeyValuePair<string, object> entry in GetNames(enumType, identifier.Options))
        {
            if (NameMatches(entry.Key, choice))
            {
                return entry.Value;
            }
        }

        throw new XmlException($"The choice identifier enum '{enumType}' has no value for the element '{choice.Name}'.");
    }

    /// <summary>The choice identified by an enum value.</summary>
    public static XmlElementChoice FromEnum(XmlPropertyInfo property, object? enumValue)
    {
        if (enumValue is not null)
        {
            foreach (KeyValuePair<string, object> entry in GetNames(enumValue.GetType(), property.Options))
            {
                if (Equals(entry.Value, enumValue))
                {
                    foreach (XmlElementChoice choice in property.Choices)
                    {
                        if (NameMatches(entry.Key, choice))
                        {
                            return choice;
                        }
                    }
                }
            }
        }

        throw new InvalidOperationException($"The choice identifier value '{enumValue}' of member '{property.MemberName}' does not match any of its [XmlElement] names.");
    }

    /// <summary>
    /// Converts the identifiers collected while reading into the identifier member's type (an array or List of the enum,
    /// built by the member's statically typed collection converter).
    /// </summary>
    public static object? ToMemberValue(XmlPropertyInfo identifier, List<object> values, bool isCollection)
    {
        Type memberType = identifier.PropertyType;
        if (!isCollection || memberType.IsEnum)
        {
            return values[values.Count - 1];
        }

        if (identifier.Options.GetConverterInternal(memberType) is not IXmlCollectionConverter collection)
        {
            throw new InvalidOperationException($"The [XmlChoiceIdentifier] member '{identifier.MemberName}' must be an enum or an array/List of an enum.");
        }

        object buffer = collection.CreateBuffer();
        foreach (object value in values)
        {
            collection.AddItem(buffer, value);
        }

        return collection.CompleteBuffer(buffer);
    }
}

/// <summary>Helpers for [XmlAnyElement] / [XmlAnyAttribute] members.</summary>
internal static class CapturedElements
{
    public static object? ToMemberValue(XmlPropertyInfo property, List<object> captured)
    {
        Type? elementType = property.CollectionElementType;
        if (elementType is null)
        {
            for (int i = captured.Count - 1; i >= 0; i--)
            {
                if (property.PropertyType.IsInstanceOfType(captured[i]))
                {
                    return captured[i];
                }
            }

            return null;
        }

        return ToCollection(property.PropertyType, elementType, captured);
    }

    /// <summary>
    /// Builds an array or <c>List&lt;T&gt;</c> (whichever <paramref name="memberType"/> accepts) from captured items. The item
    /// types are the library's own node types (validated when the contract is configured), so each case is statically typed.
    /// </summary>
    public static object ToCollection(Type memberType, Type elementType, List<object> captured)
    {
        bool array = memberType.IsArray;
        if (elementType == typeof(XmlNode))
        {
            return Build<XmlNode>(array, captured);
        }

        if (elementType == typeof(XmlElementNode))
        {
            return Build<XmlElementNode>(array, captured);
        }

        if (elementType == typeof(XmlElement))
        {
            return Build<XmlElement>(array, captured);
        }

        if (SystemXmlNodes.IsNodeType(elementType))
        {
            return SystemXmlNodes.BuildCollection(array, elementType, captured);
        }

        if (elementType == typeof(string))
        {
            return Build<string>(array, captured);
        }

        if (elementType == typeof(XmlTextNode))
        {
            return Build<XmlTextNode>(array, captured);
        }

        throw new InvalidOperationException($"Captured content cannot be stored in a collection of '{elementType}'.");
    }

    private static object Build<T>(bool array, List<object> captured)
    {
        var items = new List<T>(captured.Count);
        foreach (object item in captured)
        {
            items.Add((T)item);
        }

        return array ? items.ToArray() : items;
    }

    public static object ToAttributeValue(Type memberType, List<KeyValuePair<string, string>> attributes)
    {
        if (memberType.IsAssignableFrom(typeof(List<KeyValuePair<string, string>>)))
        {
            return attributes;
        }

        var dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> attribute in attributes)
        {
            dictionary[attribute.Key] = attribute.Value;
        }

        return dictionary;
    }

    public static void Write(Utf8XmlWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                return;
            case XmlElement element:
                element.WriteTo(writer);
                return;
            case XmlNode node:
                node.WriteTo(writer);
                return;
            case IEnumerable items when !SystemXmlNodes.TryWrite(writer, items): // a System.Xml node is IEnumerable too
                foreach (object? item in items)
                {
                    Write(writer, item);
                }

                return;
        }
    }
}
