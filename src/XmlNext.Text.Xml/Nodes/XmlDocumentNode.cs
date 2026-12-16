using System.IO;

namespace XmlNext.Text.Xml.Nodes;

/// <summary>
/// A mutable XML document: the XML declaration, an optional DOCTYPE, comments and processing instructions before and
/// after the document element, and the document element itself. Counterpart of <c>System.Xml.XmlDocument</c>.
/// </summary>
public sealed partial class XmlDocumentNode : XmlNode
{
    private XmlNodeCollection? _childNodes;

    public XmlDocumentNode()
    {
    }

    /// <summary>Creates a document with the given document element.</summary>
    public XmlDocumentNode(XmlElementNode documentElement)
    {
        ChildNodes.Add(documentElement ?? throw new ArgumentNullException(nameof(documentElement)));
    }

    public override XmlNodeKind Kind => XmlNodeKind.Document;

    /// <summary>Gets the top-level nodes in document order.</summary>
    public XmlNodeCollection ChildNodes => _childNodes ??= new XmlNodeCollection(this);

    /// <summary>Gets or sets the XML declaration (inserted as the first node; null removes it).</summary>
    public XmlDeclarationNode? Declaration
    {
        get => Find<XmlDeclarationNode>();
        set => Replace(Find<XmlDeclarationNode>(), value, insertAt: 0);
    }

    /// <summary>Gets or sets the DOCTYPE (inserted after the declaration; null removes it).</summary>
    public XmlDocumentTypeNode? DocumentType
    {
        get => Find<XmlDocumentTypeNode>();
        set => Replace(Find<XmlDocumentTypeNode>(), value, insertAt: Declaration is not null ? 1 : 0);
    }

    /// <summary>Gets or sets the document (root) element (appended when there is none; null removes it).</summary>
    public XmlElementNode? DocumentElement
    {
        get => Find<XmlElementNode>();
        set => Replace(Find<XmlElementNode>(), value, insertAt: ChildNodes.Count);
    }

    private T? Find<T>() where T : XmlNode
    {
        if (_childNodes is not null)
        {
            foreach (XmlNode node in _childNodes)
            {
                if (node is T match)
                {
                    return match;
                }
            }
        }

        return null;
    }

    private void Replace(XmlNode? existing, XmlNode? value, int insertAt)
    {
        if (existing is not null)
        {
            int index = ChildNodes.IndexOf(existing);
            if (value is null)
            {
                ChildNodes.RemoveAt(index);
            }
            else
            {
                ChildNodes[index] = value;
            }
        }
        else if (value is not null)
        {
            ChildNodes.Insert(Math.Min(insertAt, ChildNodes.Count), value);
        }
    }

    public override string GetText() => DocumentElement?.GetText() ?? string.Empty;

    public override XmlNode DeepClone()
    {
        var clone = new XmlDocumentNode();
        if (_childNodes is not null)
        {
            foreach (XmlNode child in _childNodes)
            {
                clone.ChildNodes.Add(child.DeepClone());
            }
        }

        return clone;
    }


    public override void WriteTo(Utf8XmlWriter writer) => WriteTo(writer, "utf-8");

    private void WriteTo(Utf8XmlWriter writer, string declarationEncoding)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (_childNodes is null)
        {
            return;
        }

        foreach (XmlNode child in _childNodes)
        {
            if (child is XmlDeclarationNode declaration)
            {
                writer.WriteXmlDeclaration(declaration.Encoding is not null ? declarationEncoding : null, declaration.Standalone);
            }
            else
            {
                child.WriteTo(writer);
            }
        }
    }

    /// <summary>Saves the document as UTF-8 to a stream.</summary>
    public void Save(Stream utf8Stream, XmlWriterOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Stream);

        using var writer = new Utf8XmlWriter(utf8Stream, options);
        WriteTo(writer, "utf-8");
    }

    /// <summary>Saves the document to a <see cref="TextWriter"/>; a declared encoding is written as the writer's encoding.</summary>
    public void Save(TextWriter textWriter, XmlWriterOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(textWriter);

        using var buffer = new PooledByteBufferWriter();
        using (var writer = new Utf8XmlWriter(buffer, options))
        {
            WriteTo(writer, textWriter.Encoding?.WebName ?? "utf-16");
        }

        textWriter.Write(Utf8Util.GetString(buffer.WrittenSpan));
        textWriter.Flush();
    }

    // ------------------------------------------------------------------ parsing

    /// <summary>Parses XML text into a mutable document.</summary>
    public static new XmlDocumentNode Parse(string xml, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(xml);

        return ParseUtf8(Utf8Util.GetBytes(xml), options);
    }

    /// <summary>Parses XML bytes (UTF-8, or another encoding detected from the BOM/declaration) into a mutable document.</summary>
    public static new XmlDocumentNode Parse(ReadOnlySpan<byte> xml, XmlDocumentOptions options = default)
    {
        ReadOnlySpan<byte> utf8 = XmlEncoding.ToUtf8Pooled(xml, out byte[]? rented, out int rentedLength);
        try
        {
            return ParseUtf8(utf8, options); // the tree holds strings, not references to the buffer
        }
        finally
        {
            XmlEncoding.ReturnPooled(rented, rentedLength);
        }
    }

    /// <summary>Parses XML read from a stream (encoding detected) into a mutable document.</summary>
    public static new XmlDocumentNode Parse(Stream stream, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        ArraySegment<byte> data = StreamHelpers.ReadToEnd(stream, options.MaxDocumentSize);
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
    /// Asynchronously parses XML read from a stream (encoding detected) into a mutable document. The stream is read to its
    /// end asynchronously (within <see cref="XmlDocumentOptions.MaxDocumentSize"/>), then parsed.
    /// </summary>
    public static new async System.Threading.Tasks.Task<XmlDocumentNode> ParseAsync(Stream stream, XmlDocumentOptions options = default, System.Threading.CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        ArraySegment<byte> data = await StreamHelpers.ReadToEndAsync(stream, options.MaxDocumentSize, cancellationToken).ConfigureAwait(false);
        try
        {
            return Parse(new ReadOnlySpan<byte>(data.Array!, 0, data.Count), options);
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(data.Array!);
        }
    }

    /// <summary>Parses XML read from a <see cref="TextReader"/> into a mutable document.</summary>
    public static new XmlDocumentNode Parse(TextReader reader, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return Parse(reader.ReadToEnd(), options);
    }

    private static XmlDocumentNode ParseUtf8(ReadOnlySpan<byte> utf8, XmlDocumentOptions options)
    {
        var document = new XmlDocumentNode();
        var reader = new Utf8XmlReader(utf8, options.GetReaderOptions());
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case XmlTokenType.XmlDeclaration:
                    XmlDeclarationInfo declaration = reader.GetXmlDeclaration();
                    document.ChildNodes.Add(new XmlDeclarationNode(declaration.Version, declaration.Encoding, declaration.Standalone));
                    break;
                case XmlTokenType.DocumentType:
                    XmlDocumentTypeInfo doctype = reader.GetDocumentType();
                    document.ChildNodes.Add(new XmlDocumentTypeNode(doctype.Name, doctype.PublicId, doctype.SystemId, doctype.InternalSubset));
                    break;
                case XmlTokenType.Comment:
                    document.ChildNodes.Add(XmlNode.WithLineInfo(new XmlCommentNode(reader.GetString()), ref reader, options.PreserveLineInfo));
                    break;
                case XmlTokenType.ProcessingInstruction:
                    document.ChildNodes.Add(XmlNode.WithLineInfo(new XmlProcessingInstructionNode(reader.GetName(), reader.GetString()), ref reader, options.PreserveLineInfo));
                    break;
                case XmlTokenType.StartElement:
                    document.ChildNodes.Add(XmlNode.Parse(ref reader, options.PreserveLineInfo));
                    break;
            }
        }

        return document;
    }
}

/// <summary>The XML declaration of an <see cref="XmlDocumentNode"/>.</summary>
public sealed class XmlDeclarationNode : XmlNode
{
    private string _version;

    public XmlDeclarationNode(string version = "1.0", string? encoding = null, bool? standalone = null)
    {
        _version = version ?? throw new ArgumentNullException(nameof(version));
        Encoding = encoding;
        Standalone = standalone;
    }

    /// <summary>The XML version. Only <c>1.0</c> documents are written.</summary>
    public string Version
    {
        get => _version;
        set => _version = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The declared encoding (as read). When written, it reflects the actual output encoding.</summary>
    public string? Encoding { get; set; }

    /// <summary>The standalone declaration, or null.</summary>
    public bool? Standalone { get; set; }

    public override XmlNodeKind Kind => XmlNodeKind.XmlDeclaration;
    public override XmlNode DeepClone() => new XmlDeclarationNode(_version, Encoding, Standalone);
    public override void WriteTo(Utf8XmlWriter writer) => writer.WriteXmlDeclaration(Encoding is not null ? "utf-8" : null, Standalone);
    public override string GetText() => string.Empty;
}

/// <summary>A DOCTYPE declaration of an <see cref="XmlDocumentNode"/>. It is preserved but never processed.</summary>
public sealed class XmlDocumentTypeNode : XmlNode
{
    private string _name;

    public XmlDocumentTypeNode(string name, string? publicId = null, string? systemId = null, string? internalSubset = null)
    {
        _name = name ?? throw new ArgumentNullException(nameof(name));
        PublicId = publicId;
        SystemId = systemId;
        InternalSubset = internalSubset;
    }

    /// <summary>The name of the document element.</summary>
    public string Name
    {
        get => _name;
        set => _name = value ?? throw new ArgumentNullException(nameof(value));
    }

    public string? PublicId { get; set; }
    public string? SystemId { get; set; }

    /// <summary>The raw internal subset (written verbatim; never processed).</summary>
    public string? InternalSubset { get; set; }

    public override XmlNodeKind Kind => XmlNodeKind.DocumentType;
    public override XmlNode DeepClone() => new XmlDocumentTypeNode(_name, PublicId, SystemId, InternalSubset);
    public override void WriteTo(Utf8XmlWriter writer) => writer.WriteDocumentType(_name, PublicId, SystemId, InternalSubset);
    public override string GetText() => string.Empty;
}
