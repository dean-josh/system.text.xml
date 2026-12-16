using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Serialization;

/// <summary>
/// Converts an object or value to or from XML. Counterpart of <c>System.Text.Json.Serialization.JsonConverter</c>.
/// Derive from <see cref="XmlConverter{T}"/> or <see cref="XmlConverterFactory"/>.
/// </summary>
/// <remarks>
/// <para>The XML contract differs from JSON in one important way: the <em>caller</em> owns the element name.</para>
/// <list type="bullet">
/// <item><description><b>Write</b>: the caller has already written the start tag (<c>&lt;Name</c>); the converter writes
/// any attributes followed by the content. The caller writes the end tag.</description></item>
/// <item><description><b>Read</b>: the reader is positioned on the value's <see cref="XmlTokenType.StartElement"/>; the converter
/// must consume everything up to and including the matching <see cref="XmlTokenType.EndElement"/>.</description></item>
/// </list>
/// </remarks>
public abstract class XmlConverter
{
    internal XmlConverter()
    {
    }

    /// <summary>Determines whether the type can be converted.</summary>
    public abstract bool CanConvert(Type typeToConvert);

    /// <summary>Gets the type being converted by the current converter instance (null for factories).</summary>
    public abstract Type? Type { get; }

    internal virtual XmlTypeInfoKind ConverterKind => XmlTypeInfoKind.None;

    internal abstract bool SupportsSimpleContentInternal { get; }

    internal abstract object? ReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options);

    internal abstract void WriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options);

    internal abstract object? ReadAttributeAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options);

    internal abstract void WriteAttributeAsObject(Utf8XmlWriter writer, XmlEncodedName name, object value, XmlSerializerOptions options);

    internal abstract object? ReadFromStringAsObject(string text, XmlSerializerOptions options);

    internal abstract string WriteToStringAsObject(object value, XmlSerializerOptions options);

    /// <summary>The boxed <c>default</c> of the converted type (statically typed, so no reflection is needed for value types).</summary>
    internal virtual object? GetDefaultValueBoxed() => null;

    /// <summary>
    /// Whether <see cref="TryWriteAsObject"/> can stop part-way so the output can be flushed (object and collection
    /// converters). Other converters, including custom ones, always write their whole value.
    /// </summary>
    internal virtual bool CanSuspend => false;

    /// <summary>
    /// Writes a value during streaming serialization. Returns false when it stopped because <paramref name="state"/> asks
    /// for a flush; it is then called again with the same value and state, and continues where it stopped. The default
    /// writes the whole value.
    /// </summary>
    internal virtual bool TryWriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options, XmlWriteStack state)
    {
        WriteAsObject(writer, value, options);
        return true;
    }

    /// <summary>
    /// Whether values of this converter are written and read part-way during streaming (see <see cref="CanSuspend"/>).
    /// Object converters say no for contracts with only simple members: such values are small, so they are written whole,
    /// and read once their element is complete, through the faster non-resumable code.
    /// </summary>
    internal virtual bool CanSuspendFor(XmlSerializerOptions options) => CanSuspend;

    /// <summary>
    /// Reads a value during streaming deserialization (the reader is on its StartElement, or anywhere when continuing).
    /// Returns false when the buffered input ended inside the element: either the converter kept its frame in
    /// <paramref name="state"/> and continues when called again (<see cref="XmlReadStack.ChildSuspended"/>), or it did not
    /// start and the caller reads the element again once it is complete. The default reads the whole (complete) element.
    /// </summary>
    internal virtual bool TryReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options, XmlReadStack state, out object? value)
    {
        value = ReadAsObject(ref reader, typeToConvert, options);
        return true;
    }

    /// <summary>Whether the current StartElement is a <c>z:Ref</c> to an object read earlier (<see cref="XmlReferenceHandler.Preserve"/>).</summary>
    internal static bool IsReferenceElement(ref Utf8XmlReader reader) =>
        reader.ReferenceResolver is not null && reader.TokenType == XmlTokenType.StartElement &&
        reader.TryGetAttribute("Ref"u8, XmlReferenceHandler.NamespaceUtf8, out _);

    /// <summary>Throws when the writer is deeper than <see cref="XmlSerializerOptions.MaxDepth"/> allows (a probable cycle).</summary>
    internal static void CheckDepth(Utf8XmlWriter writer, XmlSerializerOptions options)
    {
        if (writer.CurrentDepth > options.EffectiveMaxDepth)
        {
            throw new XmlException($"A possible object cycle was detected. This can either be due to a cycle or if the object depth is larger than the maximum allowed depth of {options.EffectiveMaxDepth}.");
        }
    }

    /// <summary>Writes <c>xsi:nil="true"</c> (and declares the xsi prefix if needed) on the current start tag.</summary>
    internal static void WriteNil(Utf8XmlWriter writer)
    {
        WriteXsiAttribute(writer, XsiNilName, "nil", TrueString);
    }

    /// <summary>
    /// Writes a start tag in <paramref name="ns"/> (null = inherit the parent's namespace). The writer picks the prefix:
    /// one from <see cref="XmlWriterOptions.Namespaces"/>, else the default namespace (declared when it differs).
    /// </summary>
    internal static void WriteStartElement(Utf8XmlWriter writer, XmlEncodedName name, string? ns)
    {
        writer.WriteStartElement(name, ns);
    }

    /// <summary>Writes <c>xsi:type</c> for a polymorphic or <c>object</c>-typed value.</summary>
    internal static void WriteXsiType(Utf8XmlWriter writer, string typeName, string? typeNamespace)
    {
        string value = typeName;
        if (!string.IsNullOrEmpty(typeNamespace) && writer.LookupNamespace(string.Empty) != typeNamespace)
        {
            string? prefix = writer.GetOrDeclarePrefix(typeNamespace!);
            if (prefix is not null)
            {
                value = prefix + ":" + typeName;
            }
        }

        WriteXsiAttribute(writer, XsiTypeName, "type", value);
    }

    /// <summary>
    /// Writes an xsi attribute followed by the xsi declaration when needed. The prefix is <c>xsi</c> unless
    /// <see cref="XmlWriterOptions.Namespaces"/> binds the xsi namespace to another prefix.
    /// </summary>
    internal static void WriteXsiAttribute(Utf8XmlWriter writer, XmlEncodedName defaultName, string localName, string value)
    {
        string prefix = writer.ChoosePrefix(XmlConstants.XsiNamespace, "xsi", out bool declare) ?? "xsi";
        if (prefix == "xsi")
        {
            writer.WriteAttributeString(defaultName, value);
        }
        else
        {
            writer.WriteAttributeString(prefix + ":" + localName, value);
        }

        if (declare)
        {
            writer.WriteNamespaceDeclaration(prefix, XmlConstants.XsiNamespace);
        }
    }

    /// <summary>Writes a reference attribute (<c>z:Id</c> or <c>z:Ref</c>) followed by the namespace declaration when needed.</summary>
    internal static void WriteReferenceAttribute(Utf8XmlWriter writer, string localName, string id)
    {
        string? prefix = writer.ChoosePrefix(XmlReferenceHandler.Namespace, "z", out bool declare);
        writer.WriteAttributeString(prefix is null ? localName : prefix + ":" + localName, id);
        if (declare)
        {
            writer.WriteNamespaceDeclaration(prefix!, XmlReferenceHandler.Namespace);
        }
    }

    /// <summary>
    /// Reference handling at the start of an object or collection being written. Returns true when the caller must
    /// stop (the value was written as <c>z:Ref</c>, or as nil because it would create a cycle). For
    /// <see cref="XmlReferenceHandler.IgnoreCycles"/>, <paramref name="pushed"/> is set and the caller must call
    /// <see cref="EndReferenceWrite"/> afterwards.
    /// </summary>
    /// <param name="writer">The writer, on the start tag of the value.</param>
    /// <param name="value">The value.</param>
    /// <param name="pushed">Whether <see cref="EndReferenceWrite"/> must pop it (cycle detection).</param>
    /// <param name="marked">The value's type is marked <c>[DataContract(IsReference = true)]</c>.</param>
    internal static bool BeginReferenceWrite(Utf8XmlWriter writer, object value, out bool pushed, bool marked = false)
    {
        pushed = false;
        XmlReferenceResolver? references = writer.ReferenceResolver;
        if (references is null)
        {
            if (!marked)
            {
                return false;
            }

            writer.ReferenceResolver = references = new DataContractReferenceResolver(); // for the rest of this call
        }
        else if (references.MarkedTypesOnly && !marked)
        {
            return false;
        }

        if (references.DetectsCyclesOnly)
        {
            if (!references.PushReferenceForCycleDetection(value))
            {
                WriteNil(writer);
                return true;
            }

            pushed = true;
            return false;
        }

        string id = references.GetReference(value, out bool alreadyExists);
        WriteReferenceAttribute(writer, alreadyExists ? "Ref" : "Id", id);
        return alreadyExists;
    }

    internal static void EndReferenceWrite(Utf8XmlWriter writer, object value, bool pushed)
    {
        if (pushed)
        {
            writer.ReferenceResolver!.PopReferenceForCycleDetection(value);
        }
    }

    /// <summary>
    /// Reference handling at the start of an object or collection being read (only with <see cref="XmlReferenceHandler.Preserve"/>).
    /// Returns true with the referenced object when the element is a <c>z:Ref</c> (the element is skipped); otherwise
    /// returns the element's <c>z:Id</c> (or null) in <paramref name="referenceId"/>, to register once the value exists.
    /// </summary>
    /// <param name="reader">The reader, on the start tag of the value.</param>
    /// <param name="referenced">The object referenced (a <c>z:Ref</c>).</param>
    /// <param name="referenceId">The element's <c>z:Id</c>, or null.</param>
    /// <param name="marked">The value's type is marked <c>[DataContract(IsReference = true)]</c>: references are read without a <see cref="XmlSerializerOptions.ReferenceHandler"/>.</param>
    internal static bool TryReadReference(ref Utf8XmlReader reader, out object? referenced, out string? referenceId, bool marked = false)
    {
        referenced = null;
        referenceId = null;
        if (reader.TokenType != XmlTokenType.StartElement)
        {
            return false;
        }

        XmlReferenceResolver? references = reader.ReferenceResolver;
        if (references is null)
        {
            if (!marked || !(reader.TryGetAttribute("Id"u8, XmlReferenceHandler.NamespaceUtf8, out _) || reader.TryGetAttribute("Ref"u8, XmlReferenceHandler.NamespaceUtf8, out _)))
            {
                return false;
            }

            reader.ReferenceResolver = references = new DataContractReferenceResolver(); // for the rest of this call
        }

        if (reader.TryGetAttribute("Ref"u8, XmlReferenceHandler.NamespaceUtf8, out string? reference))
        {
            referenced = references.ResolveReference(reference.Trim());
            reader.Skip();
            return true;
        }

        if (reader.TryGetAttribute("Id"u8, XmlReferenceHandler.NamespaceUtf8, out string? id))
        {
            referenceId = id.Trim();
        }

        return false;
    }

    /// <summary>Records a value read for a <c>z:Id</c>.</summary>
    internal static void RegisterReference(ref Utf8XmlReader reader, string? referenceId, object value)
    {
        if (referenceId is not null)
        {
            reader.ReferenceResolver!.AddReference(referenceId, value);
        }
    }

    /// <summary>Converts a resolved reference to the expected type, with a clear error when it does not match.</summary>
    internal static TValue CastReference<TValue>(object referenced) =>
        referenced is TValue typed
            ? typed
            : throw new XmlException($"A reference points to an object of type '{referenced.GetType()}', which is not assignable to '{typeof(TValue)}'.");

    /// <summary>Reads <c>xsi:type</c> from the current start element as (local name, namespace).</summary>
    internal static bool TryReadXsiType(ref Utf8XmlReader reader, out string localName, out string ns)
    {
        if (reader.TokenType == XmlTokenType.StartElement && reader.TryGetAttribute("type"u8, XmlNamespaces.XsiUtf8, out string? value))
        {
            value = value.Trim();
            int colon = value.IndexOf(':');
            string prefix = colon < 0 ? string.Empty : value.Substring(0, colon);
            localName = colon < 0 ? value : value.Substring(colon + 1);
            ns = reader.LookupNamespace(prefix) ?? string.Empty;
            return true;
        }

        localName = string.Empty;
        ns = string.Empty;
        return false;
    }

    private static readonly XmlEncodedName XsiTypeName = XmlEncodedName.Create("xsi:type");
    private static readonly XmlEncodedName XsiNilName = XmlEncodedName.Create("xsi:nil");
    private const string TrueString = "true";
}

/// <summary>Converts a value of type <typeparamref name="T"/> to or from XML. Counterpart of <c>JsonConverter&lt;T&gt;</c>.</summary>
public abstract class XmlConverter<T> : XmlConverter
{
    protected internal XmlConverter()
    {
    }

    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(T);

    /// <inheritdoc />
    public sealed override Type Type => typeof(T);

    /// <summary>
    /// Indicates whether null values (and <c>xsi:nil</c> elements) are passed to the converter.
    /// When false (default) the serializer handles them: nil elements read as default, null values are omitted/nil.
    /// </summary>
    public virtual bool HandleNull => false;

    /// <summary>
    /// Indicates whether this converter can represent values as plain text, which is required for
    /// <see cref="XmlAttributeAttribute"/> / <see cref="XmlTextAttribute"/> members. When true, override
    /// <see cref="ReadFromString"/> and <see cref="WriteToString"/>.
    /// </summary>
    public virtual bool SupportsSimpleContent => false;

    /// <summary>
    /// Reads a value. The reader is positioned on the value's StartElement; the converter must leave it on the matching EndElement.
    /// </summary>
    public abstract T? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options);

    /// <summary>
    /// Writes a value. The element's start tag is already open: write attributes first, then content. Do not write the end tag.
    /// </summary>
    public abstract void Write(Utf8XmlWriter writer, T value, XmlSerializerOptions options);

    /// <summary>Parses a value from text (attribute values and text content).</summary>
    public virtual T? ReadFromString(string text, XmlSerializerOptions options) =>
        throw new NotSupportedException($"The converter '{GetType()}' does not support reading '{typeof(T)}' from text (attributes or text content).");

    /// <summary>Formats a value as text (attribute values and text content).</summary>
    public virtual string WriteToString(T value, XmlSerializerOptions options) =>
        throw new NotSupportedException($"The converter '{GetType()}' does not support writing '{typeof(T)}' as text (attributes or text content).");

    /// <summary>Reads a value from the current <see cref="XmlTokenType.Attribute"/> token. Defaults to <see cref="ReadFromString"/>.</summary>
    public virtual T? ReadAsAttribute(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        ReadFromString(reader.GetString(), options);

    /// <summary>Writes a value as an attribute of the current start tag. Defaults to <see cref="WriteToString"/>.</summary>
    public virtual void WriteAsAttribute(Utf8XmlWriter writer, XmlEncodedName name, T value, XmlSerializerOptions options) =>
        writer.WriteAttributeString(name, WriteToString(value, options));

    // ------------------------------------------------------------------ internal plumbing

    internal override bool SupportsSimpleContentInternal => SupportsSimpleContent;

    internal sealed override object? GetDefaultValueBoxed() => default(T);

    /// <summary>Reads a value, handling <c>xsi:nil</c> unless the converter opts in via <see cref="HandleNull"/>.</summary>
    internal T? ReadCore(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        if (!HandleNull && reader.IsNil() && !IsReferenceElement(ref reader)) // a z:Ref of DataContractSerializer is also nil
        {
            reader.Skip();
            return default;
        }

        return Read(ref reader, typeToConvert, options);
    }

    /// <summary>Writes a value after checking the depth limit (cycle detection).</summary>
    internal void WriteCore(Utf8XmlWriter writer, T value, XmlSerializerOptions options)
    {
        CheckDepth(writer, options);
        Write(writer, value, options);
    }

    internal override object? ReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        ReadCore(ref reader, typeToConvert, options);

    internal override void WriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options) =>
        WriteCore(writer, (T)value!, options);

    internal override object? ReadAttributeAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        ReadAsAttribute(ref reader, typeToConvert, options);

    internal override void WriteAttributeAsObject(Utf8XmlWriter writer, XmlEncodedName name, object value, XmlSerializerOptions options) =>
        WriteAsAttribute(writer, name, (T)value, options);

    internal override object? ReadFromStringAsObject(string text, XmlSerializerOptions options) =>
        ReadFromString(text, options);

    internal override string WriteToStringAsObject(object value, XmlSerializerOptions options) =>
        WriteToString((T)value, options);
}

/// <summary>Supports converting several types by creating converters on demand. Counterpart of <c>JsonConverterFactory</c>.</summary>
public abstract class XmlConverterFactory : XmlConverter
{
    protected XmlConverterFactory()
    {
    }

    /// <inheritdoc />
    public sealed override Type? Type => null;

    /// <summary>Creates a converter for the specified type.</summary>
    public abstract XmlConverter? CreateConverter(Type typeToConvert, XmlSerializerOptions options);

    internal override bool SupportsSimpleContentInternal => false;

    internal override object? ReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) => throw new InvalidOperationException("Converter factories cannot read values.");

    internal override void WriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options) => throw new InvalidOperationException("Converter factories cannot write values.");

    internal override object? ReadAttributeAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) => throw new InvalidOperationException("Converter factories cannot read values.");

    internal override void WriteAttributeAsObject(Utf8XmlWriter writer, XmlEncodedName name, object value, XmlSerializerOptions options) => throw new InvalidOperationException("Converter factories cannot write values.");

    internal override object? ReadFromStringAsObject(string text, XmlSerializerOptions options) => throw new InvalidOperationException("Converter factories cannot read values.");

    internal override string WriteToStringAsObject(object value, XmlSerializerOptions options) => throw new InvalidOperationException("Converter factories cannot write values.");
}
