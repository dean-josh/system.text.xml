using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Soap;

/// <summary>A header block of a SOAP envelope (a child element of <c>Header</c>).</summary>
/// <remarks>
/// <see cref="MustUnderstand"/>, <see cref="Actor"/> and <see cref="Relay"/> are the SOAP attributes of the block's element
/// (<c>mustUnderstand</c>, <c>actor</c> in SOAP 1.1 / <c>role</c> in SOAP 1.2, and <c>relay</c>, SOAP 1.2 only). The SOAP
/// library writes them on the element; the content is written by the value's converter.
/// </remarks>
public abstract class SoapHeaderBlock
{
    private protected SoapHeaderBlock()
    {
    }

    /// <summary>Gets or sets whether the receiver must process the block or fault (<c>mustUnderstand</c>).</summary>
    public bool MustUnderstand { get; set; }

    /// <summary>Gets or sets the node the block targets: <c>actor</c> (SOAP 1.1) or <c>role</c> (SOAP 1.2). Null targets the ultimate receiver.</summary>
    public string? Actor { get; set; }

    /// <summary>Gets or sets whether an intermediary that does not process the block forwards it (<c>relay</c>, SOAP 1.2 only).</summary>
    public bool Relay { get; set; }

    /// <summary>Gets the header value as an object (the typed value, or the raw element).</summary>
    public abstract object? GetValue();

    /// <summary>The namespace of the block's element when it is known without a contract (a raw element, or a named block), else null.</summary>
    internal abstract string? KnownNamespace { get; }

    /// <summary>Writes the block (nothing for a typed block without a value).</summary>
    internal abstract void WriteTo(Utf8XmlWriter writer, SoapWriteNames names, XmlSerializerOptions contentOptions);
}

/// <summary>
/// A header block whose content is a value written and read by its converter (XmlNext.Text.Xml): the converter of
/// <typeparamref name="T"/> in the serializer options (<see cref="XmlSerializerOptions.Converters"/>, the type's
/// <see cref="Serialization.XmlConverterAttribute"/>, or the built-in one).
/// </summary>
/// <typeparam name="T">The header type.</typeparam>
/// <remarks>
/// The block's element is named after the root of <typeparamref name="T"/>'s contract (<see cref="Serialization.XmlRootAttribute"/>),
/// unless the block is created with a <see cref="LocalName"/> and <see cref="NamespaceUri"/>, in which case only the
/// converter is needed (no contract).
/// </remarks>
public sealed class SoapHeaderBlock<T> : SoapHeaderBlock
{
    /// <summary>Creates a header block for <paramref name="value"/>, named after the root of its contract.</summary>
    /// <param name="value">The header value.</param>
    /// <param name="typeInfo">The contract to use (for example from a source-generated context), or null to resolve it from the options.</param>
    public SoapHeaderBlock(T value, XmlTypeInfo<T>? typeInfo = null)
    {
        Value = value;
        TypeInfo = typeInfo;
    }

    /// <summary>Creates a header block for <paramref name="value"/> with the element name <paramref name="localName"/> in <paramref name="namespaceUri"/>.</summary>
    /// <param name="value">The header value.</param>
    /// <param name="localName">The local name of the block's element.</param>
    /// <param name="namespaceUri">The namespace of the block's element ("" for none).</param>
    /// <param name="prefix">The prefix to write the element with, or null to let the writer choose.</param>
    /// <param name="typeInfo">The contract whose converter and options to use, or null for the converter of the options.</param>
    public SoapHeaderBlock(T value, string localName, string namespaceUri, string? prefix = null, XmlTypeInfo<T>? typeInfo = null)
    {
        ArgumentNullException.ThrowIfNull(localName);
        ArgumentNullException.ThrowIfNull(namespaceUri);

        Value = value;
        LocalName = localName;
        NamespaceUri = namespaceUri;
        Prefix = string.IsNullOrEmpty(prefix) ? null : prefix;
        TypeInfo = typeInfo;
    }

    /// <summary>Gets or sets the header value.</summary>
    public T Value { get; set; }

    /// <summary>Gets or sets the contract used to write the value, or null to resolve it from the serializer options.</summary>
    public XmlTypeInfo<T>? TypeInfo { get; set; }

    /// <summary>Gets the local name of the element, or null for the root name of the contract.</summary>
    public string? LocalName { get; }

    /// <summary>Gets the namespace of the element, or null for the root namespace of the contract.</summary>
    public string? NamespaceUri { get; }

    /// <summary>Gets the prefix the element is written with, or null to let the writer choose.</summary>
    public string? Prefix { get; }

    /// <inheritdoc />
    public override object? GetValue() => Value;

    internal override string? KnownNamespace => NamespaceUri;

    internal override void WriteTo(Utf8XmlWriter writer, SoapWriteNames names, XmlSerializerOptions contentOptions)
    {
        if (Value is null)
        {
            return; // a typed block without a value has no element to write
        }

        var attributes = new SoapHeaderAttributes(names, MustUnderstand, Actor, Relay);
        if (LocalName is null)
        {
            SoapContent.WriteElement(writer, Value, TypeInfo ?? SoapContracts.GetTypeInfo<T>(contentOptions), localName: null, namespaceUri: null, attributes);
        }
        else
        {
            XmlSerializerOptions options = TypeInfo?.Options ?? contentOptions;
            XmlConverter converter = TypeInfo?.Converter ?? options.GetConverterInternal(typeof(T));
            string name = Prefix is null ? LocalName : Prefix + ":" + LocalName;
            SoapContent.WriteElement(writer, Value, typeof(T), converter, options, name, NamespaceUri!, attributes);
        }
    }
}

/// <summary>
/// A header block kept as XML: a block of a type the reader was not told about, or one built by hand. It is written back
/// exactly as <see cref="Element"/>.
/// </summary>
/// <remarks>
/// When read, <see cref="SoapHeaderBlock.MustUnderstand"/>, <see cref="SoapHeaderBlock.Actor"/> and
/// <see cref="SoapHeaderBlock.Relay"/> report the element's SOAP attributes. When written, the element is copied as it is,
/// so set those attributes on <see cref="Element"/> itself.
/// </remarks>
public sealed class SoapRawHeaderBlock : SoapHeaderBlock
{
    /// <summary>Creates a header block from an element.</summary>
    public SoapRawHeaderBlock(XmlElementNode element)
    {
        ArgumentNullException.ThrowIfNull(element);

        Element = element;
    }

    /// <summary>Gets the element of the block.</summary>
    public XmlElementNode Element { get; }

    /// <summary>Gets the local name of the element.</summary>
    public string LocalName => Element.LocalName;

    /// <summary>Gets the namespace URI of the element.</summary>
    public string NamespaceUri => Element.GetNamespaceUri();

    /// <inheritdoc />
    public override object? GetValue() => Element;

    internal override string? KnownNamespace => NamespaceUri;

    internal override void WriteTo(Utf8XmlWriter writer, SoapWriteNames names, XmlSerializerOptions contentOptions) => Element.WriteTo(writer);
}

/// <summary>The header blocks of an envelope, in document order.</summary>
public sealed class SoapHeaderCollection : Collection<SoapHeaderBlock>
{
    /// <summary>Adds a typed header block for <paramref name="value"/> and returns it.</summary>
    /// <remarks>To add an existing <see cref="SoapHeaderBlock"/>, use <c>Add(SoapHeaderBlock)</c>.</remarks>
    public SoapHeaderBlock<T> Add<T>(T value, bool mustUnderstand, string? actor = null, XmlTypeInfo<T>? typeInfo = null)
    {
        if (value is SoapHeaderBlock)
        {
            throw new ArgumentException("The value is already a header block; add it directly instead of wrapping it.", nameof(value));
        }

        var block = new SoapHeaderBlock<T>(value, typeInfo) { MustUnderstand = mustUnderstand, Actor = actor };
        base.Add(block);
        return block;
    }

    /// <summary>Adds a header block kept as XML and returns it.</summary>
    public SoapRawHeaderBlock Add(XmlElementNode element)
    {
        var block = new SoapRawHeaderBlock(element);
        base.Add(block);
        return block;
    }

    /// <summary>Gets the value of the first header block of type <typeparamref name="T"/>.</summary>
    public bool TryGetValue<T>([MaybeNullWhen(false)] out T value)
    {
        if (TryGetBlock(out SoapHeaderBlock<T>? block))
        {
            value = block.Value!;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>Gets the first header block of type <typeparamref name="T"/> (with its SOAP attributes).</summary>
    public bool TryGetBlock<T>([NotNullWhen(true)] out SoapHeaderBlock<T>? block)
    {
        foreach (SoapHeaderBlock item in this)
        {
            if (item is SoapHeaderBlock<T> typed)
            {
                block = typed;
                return true;
            }
        }

        block = null;
        return false;
    }

    /// <summary>Gets the value of the first header block of type <typeparamref name="T"/>, or the default when there is none.</summary>
    public T? GetValue<T>() => TryGetValue(out T? value) ? value : default;

    /// <summary>Gets the first header block kept as XML with the given name, or null.</summary>
    public SoapRawHeaderBlock? FindRaw(string localName, string namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(localName);
        ArgumentNullException.ThrowIfNull(namespaceUri);

        foreach (SoapHeaderBlock block in this)
        {
            if (block is SoapRawHeaderBlock raw && raw.LocalName == localName && raw.NamespaceUri == namespaceUri)
            {
                return raw;
            }
        }

        return null;
    }

    protected override void InsertItem(int index, SoapHeaderBlock item)
    {
        ArgumentNullException.ThrowIfNull(item);
        base.InsertItem(index, item);
    }

    protected override void SetItem(int index, SoapHeaderBlock item)
    {
        ArgumentNullException.ThrowIfNull(item);
        base.SetItem(index, item);
    }
}
