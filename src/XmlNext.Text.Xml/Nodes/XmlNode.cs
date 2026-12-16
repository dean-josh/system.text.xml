using System.Collections.Generic;
using System.IO;

namespace XmlNext.Text.Xml.Nodes;

/// <summary>
/// The base class of the mutable XML DOM: <see cref="XmlElementNode"/>, <see cref="XmlTextNode"/>,
/// <see cref="XmlCDataNode"/>, <see cref="XmlCommentNode"/> and <see cref="XmlProcessingInstructionNode"/>.
/// Counterpart of <c>System.Text.Json.Nodes.JsonNode</c>.
/// </summary>
public abstract partial class XmlNode
{
    private protected XmlNode()
    {
    }

    /// <summary>Gets the parent (an <see cref="XmlElementNode"/> or an <see cref="XmlDocumentNode"/>), or null for a detached node.</summary>
    public XmlNode? Parent { get; internal set; }

    private object? _lineInfo; // a boxed XmlLineInfo, when parsed with XmlDocumentOptions.PreserveLineInfo

    /// <summary>
    /// Gets where the node started in the text it was parsed from (zero-based), when it was parsed with
    /// <see cref="XmlDocumentOptions.PreserveLineInfo"/>: elements, CDATA sections, comments and processing instructions
    /// (not text, whose nodes are merged and created when needed). False for nodes built in code or copied.
    /// </summary>
    public bool TryGetLineInfo(out XmlLineInfo lineInfo)
    {
        if (_lineInfo is XmlLineInfo info)
        {
            lineInfo = info;
            return true;
        }

        lineInfo = default;
        return false;
    }

    /// <summary>Records <paramref name="info"/> as where this node started.</summary>
    internal void SetLineInfo(XmlLineInfo info) => _lineInfo = info;

    /// <summary>Records the start of the reader's current token as where this node started.</summary>
    internal void SetLineInfo(ref Utf8XmlReader reader) =>
        _lineInfo = new XmlLineInfo(reader.LineNumber, reader.BytePositionInLine, reader.CharPositionInLine);

    /// <summary>Gets the root of the tree this node belongs to.</summary>
    public XmlNode Root
    {
        get
        {
            XmlNode node = this;
            while (node.Parent is not null)
            {
                node = node.Parent;
            }

            return node;
        }
    }

    /// <summary>Gets the kind of this node.</summary>
    public abstract XmlNodeKind Kind { get; }

    /// <summary>Creates a deep copy of this node (the copy has no parent).</summary>
    public abstract XmlNode DeepClone();

    /// <summary>Writes this node to the provided writer.</summary>
    public abstract void WriteTo(Utf8XmlWriter writer);

    /// <summary>Gets the text value: for elements the concatenated descendant text, for other nodes their value.</summary>
    public abstract string GetText();

    /// <summary>Removes this node from its parent.</summary>
    public void Remove()
    {
        switch (Parent)
        {
            case XmlElementNode element:
                element.ChildNodes.Remove(this);
                break;
            case XmlDocumentNode document:
                document.ChildNodes.Remove(this);
                break;
        }
    }

    /// <summary>
    /// Converts the content of this node to <typeparamref name="T"/> using <see cref="XmlSerializer"/>
    /// (the element name is not checked against the type's root name).
    /// </summary>
    public T? GetValue<T>(XmlSerializerOptions? options = null) => XmlSerializer.ConvertNodeValue<T>(this, options);

    /// <summary>Serializes this node to an XML string.</summary>
    public string ToXmlString(XmlWriterOptions options = default)
    {
        using var buffer = new PooledByteBufferWriter();
        using (var writer = new Utf8XmlWriter(buffer, options))
        {
            WriteTo(writer);
        }

        return Utf8Util.GetString(buffer.WrittenSpan);
    }

    internal byte[] ToUtf8Bytes()
    {
        using var buffer = new PooledByteBufferWriter();
        using (var writer = new Utf8XmlWriter(buffer, new XmlWriterOptions { SkipValidation = Kind != XmlNodeKind.Element && Kind != XmlNodeKind.Document }))
        {
            WriteTo(writer);
        }

        return buffer.ToArray();
    }

    /// <summary>Returns indented XML for elements and documents, and the value for other nodes.</summary>
    public override string ToString() =>
        Kind == XmlNodeKind.Element || Kind == XmlNodeKind.Document ? ToXmlString(new XmlWriterOptions { Indented = true }) : GetText();

    /// <summary>Creates a text node from a string.</summary>
    public static implicit operator XmlNode(string value) => new XmlTextNode(value);

    // ------------------------------------------------------------------ parsing

    /// <summary>Parses XML read from a <see cref="TextReader"/> into a mutable tree and returns its root element.</summary>
    public static XmlElementNode Parse(TextReader reader, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return Parse(reader.ReadToEnd(), options);
    }

    /// <summary>Parses XML text into a mutable tree and returns its root element.</summary>
    public static XmlElementNode Parse(string xml, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(xml);

        // Already decoded text: any encoding named in the declaration is irrelevant.
        var reader = new Utf8XmlReader(Utf8Util.GetBytes(xml), options.GetReaderOptions());
        return Parse(ref reader, options.PreserveLineInfo);
    }

    /// <summary>Parses XML bytes (UTF-8, or another encoding detected from the BOM/declaration) into a mutable tree and returns its root element.</summary>
    public static XmlElementNode Parse(ReadOnlySpan<byte> utf8Xml, XmlDocumentOptions options = default)
    {
        ReadOnlySpan<byte> utf8 = XmlEncoding.ToUtf8Pooled(utf8Xml, out byte[]? rented, out int rentedLength);
        try
        {
            var reader = new Utf8XmlReader(utf8, options.GetReaderOptions());
            return Parse(ref reader, options.PreserveLineInfo); // the tree holds strings, not references to the buffer
        }
        finally
        {
            XmlEncoding.ReturnPooled(rented, rentedLength);
        }
    }

    /// <summary>Parses XML read from a stream (encoding detected) into a mutable tree and returns its root element.</summary>
    public static XmlElementNode Parse(Stream utf8Xml, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        ArraySegment<byte> data = StreamHelpers.ReadToEnd(utf8Xml, options.MaxDocumentSize);
        try
        {
            return Parse(new ReadOnlySpan<byte>(data.Array!, 0, data.Count), options);
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(data.Array!);
        }
    }

    /// <summary>
    /// Asynchronously parses XML read from a stream (encoding detected) into a mutable tree and returns its root element.
    /// The stream is read to its end asynchronously (within <see cref="XmlDocumentOptions.MaxDocumentSize"/>), then parsed.
    /// Counterpart of <c>JsonNode.ParseAsync</c>.
    /// </summary>
    public static async System.Threading.Tasks.Task<XmlElementNode> ParseAsync(Stream utf8Xml, XmlDocumentOptions options = default, System.Threading.CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        ArraySegment<byte> data = await StreamHelpers.ReadToEndAsync(utf8Xml, options.MaxDocumentSize, cancellationToken).ConfigureAwait(false);
        try
        {
            return Parse(new ReadOnlySpan<byte>(data.Array!, 0, data.Count), options);
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(data.Array!);
        }
    }

    /// <summary>
    /// Parses one element from the reader (positioned on a StartElement, or on None to read the first element).
    /// The reader is left on the matching EndElement. Inherited namespace declarations are copied onto the new root.
    /// </summary>
    public static XmlElementNode Parse(ref Utf8XmlReader reader) => Parse(ref reader, lineInfo: false);

    /// <inheritdoc cref="Parse(ref Utf8XmlReader)"/>
    /// <param name="reader">The reader.</param>
    /// <param name="lineInfo">Whether the nodes record where they start (<see cref="TryGetLineInfo"/>).</param>
    internal static XmlElementNode Parse(ref Utf8XmlReader reader, bool lineInfo)
    {
        if (reader.TokenType == XmlTokenType.None)
        {
            while (reader.Read() && reader.TokenType != XmlTokenType.StartElement)
            {
            }
        }

        if (reader.TokenType != XmlTokenType.StartElement)
        {
            throw new InvalidOperationException($"Cannot parse a node when the reader is positioned on a '{reader.TokenType}' token; a StartElement is required.");
        }

        var root = new XmlElementNode(reader.GetName(), validate: false);
        if (lineInfo)
        {
            root.SetLineInfo(ref reader);
        }

        List<KeyValuePairOfStrings> inherited = XmlDocument.FilterInherited(reader.GetInheritedNamespaces(), reader.TokenFrame!.Namespaces);
        foreach (KeyValuePairOfStrings ns in inherited)
        {
            if (ns.Key.Length == 0 && ns.Value.Length == 0)
            {
                continue;
            }

            root.Attributes.AddUnchecked(ns.Key.Length == 0 ? "xmlns" : "xmlns:" + ns.Key, ns.Value);
        }

        if (reader.IsEmptyElement)
        {
            // Consume the attributes and the synthetic end element.
            while (reader.Read())
            {
                if (reader.TokenType == XmlTokenType.Attribute)
                {
                    root.Attributes.AddUnchecked(reader.GetName(), reader.GetString());
                }
                else
                {
                    return root; // EndElement
                }
            }
        }

        XmlElementNode current = root;
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case XmlTokenType.Attribute:
                    current.Attributes.AddUnchecked(reader.GetName(), reader.GetString());
                    break;
                case XmlTokenType.StartElement:
                    var element = new XmlElementNode(reader.GetName(), validate: false);
                    if (lineInfo)
                    {
                        element.SetLineInfo(ref reader);
                    }

                    current.AddParsedChild(element);
                    current = element;
                    break;
                case XmlTokenType.EndElement:
                    if (ReferenceEquals(current, root))
                    {
                        return root;
                    }

                    current = (XmlElementNode)current.Parent!;
                    break;
                case XmlTokenType.Text:
                case XmlTokenType.Whitespace:
                    current.AddParsedText(reader.GetString());
                    break;
                case XmlTokenType.CData:
                    current.AddParsedChild(WithLineInfo(new XmlCDataNode(reader.GetString()), ref reader, lineInfo));
                    break;
                case XmlTokenType.Comment:
                    current.AddParsedChild(WithLineInfo(new XmlCommentNode(reader.GetString()), ref reader, lineInfo));
                    break;
                case XmlTokenType.ProcessingInstruction:
                    current.AddParsedChild(WithLineInfo(new XmlProcessingInstructionNode(reader.GetName(), reader.GetString()), ref reader, lineInfo));
                    break;
            }
        }

        throw new XmlException("Unexpected end of data while parsing an element.");
    }

    internal static XmlNode WithLineInfo(XmlNode node, ref Utf8XmlReader reader, bool lineInfo)
    {
        if (lineInfo)
        {
            node.SetLineInfo(ref reader);
        }

        return node;
    }
}

/// <summary>A text node.</summary>
public sealed class XmlTextNode : XmlNode
{
    private string _value;

    public XmlTextNode(string value) => _value = value ?? throw new ArgumentNullException(nameof(value));

    public string Value
    {
        get => _value;
        set => _value = value ?? throw new ArgumentNullException(nameof(value));
    }

    public override XmlNodeKind Kind => XmlNodeKind.Text;
    public override XmlNode DeepClone() => new XmlTextNode(_value);
    public override void WriteTo(Utf8XmlWriter writer) => writer.WriteStringValue(_value);
    public override string GetText() => _value;
}

/// <summary>A CDATA section node.</summary>
public sealed class XmlCDataNode : XmlNode
{
    private string _value;

    public XmlCDataNode(string value) => _value = value ?? throw new ArgumentNullException(nameof(value));

    public string Value
    {
        get => _value;
        set => _value = value ?? throw new ArgumentNullException(nameof(value));
    }

    public override XmlNodeKind Kind => XmlNodeKind.CData;
    public override XmlNode DeepClone() => new XmlCDataNode(_value);
    public override void WriteTo(Utf8XmlWriter writer) => writer.WriteCData(_value);
    public override string GetText() => _value;
}

/// <summary>A comment node.</summary>
public sealed class XmlCommentNode : XmlNode
{
    private string _value;

    public XmlCommentNode(string value) => _value = value ?? throw new ArgumentNullException(nameof(value));

    public string Value
    {
        get => _value;
        set => _value = value ?? throw new ArgumentNullException(nameof(value));
    }

    public override XmlNodeKind Kind => XmlNodeKind.Comment;
    public override XmlNode DeepClone() => new XmlCommentNode(_value);
    public override void WriteTo(Utf8XmlWriter writer) => writer.WriteComment(_value);
    public override string GetText() => _value;
}

/// <summary>A processing instruction node.</summary>
public sealed class XmlProcessingInstructionNode : XmlNode
{
    public XmlProcessingInstructionNode(string target, string? data)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Data = data ?? string.Empty;
    }

    public string Target { get; set; }
    public string Data { get; set; }

    public override XmlNodeKind Kind => XmlNodeKind.ProcessingInstruction;
    public override XmlNode DeepClone() => new XmlProcessingInstructionNode(Target, Data);
    public override void WriteTo(Utf8XmlWriter writer) => writer.WriteProcessingInstruction(Target, Data);
    public override string GetText() => Data;
}
