using System.Buffers;
using System.Collections.Generic;
using XmlNext.Text.Xml.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>
/// The output of a serialization into System.Xml's <see cref="System.Xml.XmlWriter"/>: each flush of the serializer's
/// UTF-8 output is read back with a resumable <see cref="Utf8XmlReader"/>, and its complete nodes are replayed as
/// <c>XmlWriter</c> calls. A node cut at the end of a flush waits for the next one, so memory use stays bounded by the
/// serializer's buffer.
/// </summary>
/// <remarks>
/// <para>Elements and attributes keep their prefixes and namespaces. A namespace declaration is written as an <c>xmlns</c>
/// attribute unless the writer already has that binding in scope, as System.Xml's serializer does.</para>
/// <para>An element the serializer wrote empty is closed with <c>WriteEndElement</c>, any other with
/// <c>WriteFullEndElement</c>, so the output is the serializer's (<c>&lt;x /&gt;</c> or <c>&lt;x&gt;&lt;/x&gt;</c>).</para>
/// <para>Text is written with <c>WriteString</c> (the writer escapes it and applies its new-line handling); layout comes
/// from the writer's settings, since the serializer does not indent this output.</para>
/// <para>The writer's asynchronous methods are used only for asynchronous serialization with a writer created with
/// <c>XmlWriterSettings.Async</c>.</para>
/// </remarks>
internal sealed class SystemXmlWriterOutput : XmlOutputSink
{
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    /// <summary>A namespace declaration (an <see cref="XmlTokenType.Attribute"/> in the <c>xmlns</c> namespace).</summary>
    private const XmlTokenType XmlnsAttribute = (XmlTokenType)255;

    private readonly System.Xml.XmlWriter _writer;
    private readonly bool _writerIsAsync;
    private readonly List<Node> _nodes = new();
    private readonly Stack<bool> _emptyElements = new(); // per open element: was it written empty
    private XmlReaderState _state;
    private byte[]? _carry; // the start of a node cut by the previous flush
    private int _carryLength;

    public SystemXmlWriterOutput(System.Xml.XmlWriter writer, XmlSerializerOptions options)
    {
        _writer = writer;
        _writerIsAsync = writer.Settings?.Async == true;
        _state = new XmlReaderState(new XmlReaderOptions
        {
            MaxDepth = options.GetWriterOptions().MaxDepth,
            CommentHandling = XmlCommentHandling.Allow,
            ReadProcessingInstructions = true,
            PreserveWhitespace = true,
        });
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> utf8Xml, bool final, bool async, CancellationToken cancellationToken)
    {
        ReadNodes(utf8Xml.Span, final);
        try
        {
            if (async && _writerIsAsync)
            {
                foreach (Node node in _nodes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await WriteNodeAsync(node).ConfigureAwait(false);
                }
            }
            else
            {
                foreach (Node node in _nodes)
                {
                    WriteNode(node);
                }
            }
        }
        finally
        {
            _nodes.Clear();
        }
    }

    /// <summary>Reads the complete nodes of the output so far (after what the previous call kept back) into <see cref="_nodes"/>.</summary>
    private void ReadNodes(ReadOnlySpan<byte> utf8Xml, bool final)
    {
        byte[]? joined = null;
        ReadOnlySpan<byte> input = utf8Xml;
        if (_carryLength > 0)
        {
            joined = ArrayPool<byte>.Shared.Rent(_carryLength + utf8Xml.Length);
            _carry!.AsSpan(0, _carryLength).CopyTo(joined);
            utf8Xml.CopyTo(joined.AsSpan(_carryLength));
            input = joined.AsSpan(0, _carryLength + utf8Xml.Length);
        }

        try
        {
            var reader = new Utf8XmlReader(input, final, _state);
            while (reader.Read())
            {
                AddNode(ref reader);
            }

            _state = reader.CurrentState;
            ReadOnlySpan<byte> rest = input.Slice(checked((int)reader.BytesConsumed));
            if (_carry is null || _carry.Length < rest.Length)
            {
                _carry = new byte[Math.Max(rest.Length, 256)];
            }

            rest.CopyTo(_carry);
            _carryLength = rest.Length;
        }
        finally
        {
            if (joined is not null)
            {
                ArrayPool<byte>.Shared.Return(joined);
            }
        }
    }

    private void AddNode(ref Utf8XmlReader reader)
    {
        switch (reader.TokenType)
        {
            case XmlTokenType.StartElement:
                _nodes.Add(new Node(XmlTokenType.StartElement, Utf8Util.GetString(reader.Prefix), reader.GetLocalName(), reader.GetNamespaceUri(), null, reader.IsEmptyElement));
                break;
            case XmlTokenType.Attribute:
                string name = reader.GetName();
                string value = reader.GetString();
                if (name == "xmlns")
                {
                    _nodes.Add(new Node(XmlnsAttribute, null, "xmlns", XmlnsNamespace, value, false));
                }
                else if (name.StartsWith("xmlns:", StringComparison.Ordinal))
                {
                    _nodes.Add(new Node(XmlnsAttribute, "xmlns", name.Substring(6), XmlnsNamespace, value, false));
                }
                else
                {
                    int colon = name.IndexOf(':');
                    if (colon < 0)
                    {
                        _nodes.Add(new Node(XmlTokenType.Attribute, string.Empty, name, string.Empty, value, false));
                    }
                    else
                    {
                        string prefix = name.Substring(0, colon);
                        string ns = prefix == "xml" ? XmlNamespace : reader.LookupNamespace(prefix)
                            ?? throw new XmlException($"The prefix '{prefix}' of the attribute '{name}' is not declared.");
                        _nodes.Add(new Node(XmlTokenType.Attribute, prefix, name.Substring(colon + 1), ns, value, false));
                    }
                }

                break;
            case XmlTokenType.EndElement:
                _nodes.Add(new Node(XmlTokenType.EndElement, null, null, null, null, false));
                break;
            case XmlTokenType.Text:
            case XmlTokenType.Whitespace:
                _nodes.Add(new Node(XmlTokenType.Text, null, null, null, reader.GetString(), false));
                break;
            case XmlTokenType.CData:
            case XmlTokenType.Comment:
                _nodes.Add(new Node(reader.TokenType, null, null, null, reader.GetString(), false));
                break;
            case XmlTokenType.ProcessingInstruction:
                _nodes.Add(new Node(XmlTokenType.ProcessingInstruction, null, reader.GetName(), null, reader.GetString(), false));
                break;

            // The declaration (never written for this output) and DOCTYPE carry no content for the writer.
        }
    }

    private void WriteNode(Node node)
    {
        System.Xml.XmlWriter writer = _writer;
        switch (node.Kind)
        {
            case XmlTokenType.StartElement:
                writer.WriteStartElement(node.Prefix, node.LocalName!, node.Namespace);
                _emptyElements.Push(node.IsEmpty);
                break;
            case XmlnsAttribute:
                if (!IsInScope(node))
                {
                    writer.WriteAttributeString(node.Prefix, node.LocalName!, node.Namespace, node.Value);
                }

                break;
            case XmlTokenType.Attribute:
                writer.WriteAttributeString(node.Prefix, node.LocalName!, node.Namespace, node.Value);
                break;
            case XmlTokenType.EndElement:
                if (_emptyElements.Pop())
                {
                    writer.WriteEndElement();
                }
                else
                {
                    writer.WriteFullEndElement();
                }

                break;
            case XmlTokenType.Text:
                writer.WriteString(node.Value);
                break;
            case XmlTokenType.CData:
                writer.WriteCData(node.Value);
                break;
            case XmlTokenType.Comment:
                writer.WriteComment(node.Value);
                break;
            case XmlTokenType.ProcessingInstruction:
                writer.WriteProcessingInstruction(node.LocalName!, node.Value);
                break;
        }
    }

    private Task WriteNodeAsync(Node node)
    {
        System.Xml.XmlWriter writer = _writer;
        switch (node.Kind)
        {
            case XmlTokenType.StartElement:
                _emptyElements.Push(node.IsEmpty);
                return writer.WriteStartElementAsync(node.Prefix, node.LocalName!, node.Namespace);
            case XmlnsAttribute:
                return IsInScope(node) ? Task.CompletedTask : writer.WriteAttributeStringAsync(node.Prefix, node.LocalName!, node.Namespace, node.Value);
            case XmlTokenType.Attribute:
                return writer.WriteAttributeStringAsync(node.Prefix, node.LocalName!, node.Namespace, node.Value);
            case XmlTokenType.EndElement:
                return _emptyElements.Pop() ? writer.WriteEndElementAsync() : writer.WriteFullEndElementAsync();
            case XmlTokenType.Text:
                return writer.WriteStringAsync(node.Value);
            case XmlTokenType.CData:
                return writer.WriteCDataAsync(node.Value);
            case XmlTokenType.Comment:
                return writer.WriteCommentAsync(node.Value);
            case XmlTokenType.ProcessingInstruction:
                return writer.WriteProcessingInstructionAsync(node.LocalName!, node.Value);
            default:
                return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Whether the declaration's prefix is already bound to its namespace in the writer (by the document around the value,
    /// or implied by the element just started). System.Xml's serializer writes a declaration only when it is not in scope;
    /// the writer adds the implied ones itself, after the attributes, as it does for System.Xml's serializer.
    /// </summary>
    /// <remarks><c>XmlWriter</c> only looks up prefixes: the declaration is in scope when the prefix the writer finds for
    /// its namespace is its own.</remarks>
    private bool IsInScope(Node declaration) =>
        _writer.LookupPrefix(declaration.Value!) == (declaration.Prefix is null ? string.Empty : declaration.LocalName);

    /// <summary>A node to replay; the strings are what <c>XmlWriter</c>'s methods take.</summary>
    private readonly struct Node
    {
        public Node(XmlTokenType kind, string? prefix, string? localName, string? ns, string? value, bool isEmpty)
        {
            Kind = kind;
            Prefix = prefix;
            LocalName = localName;
            Namespace = ns;
            Value = value;
            IsEmpty = isEmpty;
        }

        public XmlTokenType Kind { get; }

        public string? Prefix { get; }

        public string? LocalName { get; }

        public string? Namespace { get; }

        public string? Value { get; }

        public bool IsEmpty { get; }
    }
}
