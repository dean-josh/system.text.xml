using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>
/// Input that reads one element, with its content, from System.Xml's <see cref="System.Xml.XmlReader"/> and passes it on as
/// UTF-8, written node by node with a <see cref="Utf8XmlWriter"/> as the consumer asks for data. It feeds the serializer's
/// streaming read session like a stream would, so memory use does not grow with the element.
/// </summary>
/// <remarks>
/// <para>The element is the one the reader is on, or the next one (<c>MoveToContent</c>). Afterwards the reader is on the
/// node after the element's end tag, as System.Xml's <c>XmlSerializer.Deserialize(XmlReader)</c> and <c>ReadOuterXml</c>
/// leave it.</para>
/// <para>The copy is a standalone document: namespaces declared on ancestors are declared on its root (when the reader
/// implements <see cref="System.Xml.IXmlNamespaceResolver"/>, as System.Xml's readers do), so prefixes in values
/// (<c>xsi:type="p:T"</c>) still resolve. A reader that cannot list them (LINQ to XML's) has the prefixes of attribute
/// values looked up one by one. Names in a namespace that has no declaration in scope get one.</para>
/// <para>The reader's own settings decide DTD processing and entities: what it reports (expanded entity text, defaulted
/// attributes) is what is passed on. Entity references it does not expand are resolved with <c>ResolveEntity</c>.</para>
/// <para>Errors of the System.Xml reader become <see cref="XmlException"/>s with the original as the inner exception.</para>
/// <para>In document mode (the DOMs' <c>Parse(XmlReader)</c>) the whole rest of the reader is copied: the XML declaration
/// (with <c>utf-8</c> as its encoding, since the copy is UTF-8; <see cref="DeclaredEncoding"/> keeps the original), the
/// DOCTYPE (as data, never processed), and comments and processing instructions before and after the document element.
/// Whitespace outside the document element is dropped.</para>
/// </remarks>
internal sealed class SystemXmlReaderInput : XmlRawInput
{
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    private readonly System.Xml.XmlReader _reader;
    private readonly bool _readerIsAsync;
    private readonly bool _readerListsNamespaces;
    private readonly bool _document;
    private readonly List<string> _declaredHere = new(); // prefixes declared on the start tag being written
    private PooledByteBufferWriter? _output;
    private Utf8XmlWriter? _writer;
    private int _offset; // bytes of _output already handed out
    private int _rootDepth = -1; // the reader's depth of the element being copied; -1 before it starts
    private bool _done;
    private int _generatedPrefixes;
    private bool _started; // document mode: the first node has been looked at
    private bool _inRoot; // document mode: inside the document element
    private bool _rootSeen;

    /// <summary>Copies the element for the serializer (buffer size and depth limit from <paramref name="options"/>).</summary>
    public SystemXmlReaderInput(System.Xml.XmlReader reader, XmlSerializerOptions options)
        : this(reader, options.DefaultBufferSize, options.GetWriterOptions().MaxDepth, document: false)
    {
    }

    /// <summary>
    /// Copies the element (or, with <paramref name="document"/>, the rest of the document). <paramref name="maxDepth"/> 0
    /// means the writer's default.
    /// </summary>
    public SystemXmlReaderInput(System.Xml.XmlReader reader, int bufferSize, int maxDepth, bool document)
    {
        _reader = reader;
        _document = document;
        _readerIsAsync = reader.Settings?.Async == true;
        _readerListsNamespaces = reader is System.Xml.IXmlNamespaceResolver;
        _lineInfo = reader is System.Xml.IXmlLineInfo lineInfo && lineInfo.HasLineInfo() ? lineInfo : null;
        _output = new PooledByteBufferWriter(Math.Max(bufferSize, 256));

        // Not the options' writer settings: presets, Omit and indentation would change the input. Only the depth limit
        // follows them (the parser applies the options' own limit).
        _writer = new Utf8XmlWriter(_output, new XmlWriterOptions { MaxDepth = maxDepth });
    }

    /// <summary>Document mode: the encoding named by the original XML declaration (the copy declares utf-8), or null.</summary>
    public string? DeclaredEncoding { get; private set; }

    /// <summary>
    /// Where each copied node came from: its offset in the copy and its zero-based line and character position in the
    /// System.Xml reader's document (from <c>IXmlLineInfo</c>), so errors found in the copy can name lines of the
    /// original. Entries before the last one the parser consumed past are dropped (<see cref="OnConsumed"/>).
    /// </summary>
    private readonly List<SourcePosition> _positions = new();
    private int _firstPosition;
    private readonly System.Xml.IXmlLineInfo? _lineInfo;
    private long _handedOut; // bytes of the copy returned by Read so far

    private readonly struct SourcePosition(long offset, long line, long charPosition)
    {
        public long Offset { get; } = offset;
        public long Line { get; } = line;
        public long CharPosition { get; } = charPosition;
    }

    /// <summary>The offset in the copy of the next byte the writer produces.</summary>
    private long NextOffset => _handedOut + _output!.WrittenCount + _writer!.BytesPending - _offset;

    /// <summary>
    /// Records where the node the System.Xml reader is on starts. <paramref name="markupBefore"/> is the length of the
    /// markup before the position IXmlLineInfo reports ("&lt;" before an element's name, "&lt;/" before an end tag's).
    /// </summary>
    private void RecordPosition(int markupBefore)
    {
        System.Xml.IXmlLineInfo? info = _lineInfo;
        if (info is null || info.LineNumber <= 0)
        {
            return;
        }

        // An open start tag's '>' is written before the next node: the node starts after it.
        long offset = NextOffset + (_writer!.IsInStartTag ? 1 : 0);
        _positions.Add(new SourcePosition(offset, info.LineNumber - 1, Math.Max(0, info.LinePosition - 1 - markupBefore)));
    }

    /// <inheritdoc/>
    public override void OnConsumed(long consumed)
    {
        while (_firstPosition + 1 < _positions.Count && _positions[_firstPosition + 1].Offset <= consumed)
        {
            _firstPosition++;
        }

        if (_firstPosition > 1024 && _firstPosition * 2 > _positions.Count)
        {
            _positions.RemoveRange(0, _firstPosition);
            _firstPosition = 0;
        }
    }

    /// <summary>
    /// Replaces the line information of <paramref name="exception"/>, which counts lines of the copy, with that of the
    /// System.Xml reader's document: the start of the copied node the error is in, or, for an error of the System.Xml
    /// reader itself, its own position. Byte positions of the original are not known (its encoding may differ), so
    /// <see cref="XmlException.BytePositionInLine"/> is cleared.
    /// </summary>
    public void MapLineInfo(XmlException exception)
    {
        long? offset = exception.DocumentOffset;
        exception.LineNumber = null;
        exception.BytePositionInLine = null;
        exception.CharPositionInLine = null;
        exception.DocumentOffset = null;

        if (exception.InnerException is System.Xml.XmlException systemXml)
        {
            if (systemXml.LineNumber > 0)
            {
                exception.LineNumber = systemXml.LineNumber - 1;
                exception.CharPositionInLine = Math.Max(0, systemXml.LinePosition - 1);
            }

            return;
        }

        if (offset is long position)
        {
            // The last node that starts at or before the position.
            int low = _firstPosition;
            int high = _positions.Count - 1;
            int found = -1;
            while (low <= high)
            {
                int middle = low + ((high - low) >> 1);
                if (_positions[middle].Offset <= position)
                {
                    found = middle;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            if (found >= 0)
            {
                exception.LineNumber = _positions[found].Line;
                exception.CharPositionInLine = _positions[found].CharPosition;
            }
        }
        else if (_lineInfo is { LineNumber: > 0 } info)
        {
            // An error about the System.Xml reader itself (it ended early, it is on the wrong node): where it is.
            exception.LineNumber = info.LineNumber - 1;
            exception.CharPositionInLine = Math.Max(0, info.LinePosition - 1);
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValueTask<int> read = ReadCoreAsync(buffer, offset, count, async: false, CancellationToken.None);
        return read.GetAwaiter().GetResult(); // completed: no asynchronous reader call was made
    }

    public override ValueTask<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadCoreAsync(buffer, offset, count, _readerIsAsync, cancellationToken);

    /// <summary>Returns the pooled buffer (also when the copy was not finished, after a failure). Safe to call twice.</summary>
    public void Release()
    {
        Utf8XmlWriter? writer = _writer;
        PooledByteBufferWriter? output = _output;
        _writer = null;
        _output = null;
        writer?.Dispose();
        output?.Dispose();
    }

    private int Available => _output is null ? 0 : _output.WrittenCount + _writer!.BytesPending - _offset;

    private async ValueTask<int> ReadCoreAsync(byte[] buffer, int offset, int count, bool async, CancellationToken cancellationToken)
    {
        if (count == 0 || _output is null)
        {
            return 0;
        }

        while (!_done && Available < count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await WriteNextAsync(async).ConfigureAwait(false);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new XmlException(ex.Message, ex);
            }
            catch (System.Xml.Schema.XmlSchemaException ex)
            {
                throw new XmlException(ex.Message, ex); // a validating reader
            }
            catch (ArgumentException ex)
            {
                // A node the UTF-8 writer cannot write (for example a DOCTYPE with a public identifier but no system one,
                // from a DOM built in code).
                throw new XmlException($"The System.Xml reader reports a node that cannot be written as XML: {ex.Message}", ex);
            }
        }

        // Always flushed: afterwards the writer holds no buffer from _output, so its content can be moved.
        _writer!.Flush();

        int n = Math.Min(_output.WrittenCount - _offset, count);
        _output.WrittenSpan.Slice(_offset, n).CopyTo(buffer.AsSpan(offset, n));
        _offset += n;
        _handedOut += n;
        if (_offset == _output.WrittenCount)
        {
            _output.Clear();
            _offset = 0;
            if (_done)
            {
                Release();
            }
        }
        else
        {
            // The start of a node stays for the next call; what was handed out is dropped, so the buffer holds at most one
            // read's worth plus a node, not the whole element.
            _output.DiscardStart(_offset);
            _offset = 0;
        }

        return n;
    }

    /// <summary>Copies the next node of the System.Xml reader (the start of the element, the first time).</summary>
    private async ValueTask WriteNextAsync(bool async)
    {
        System.Xml.XmlReader reader = _reader;
        if (_document && !_inRoot)
        {
            await WriteNextOutsideRootAsync(async).ConfigureAwait(false);
            return;
        }

        if (_rootDepth < 0)
        {
            if (reader.NodeType != System.Xml.XmlNodeType.Element)
            {
                _ = async ? await reader.MoveToContentAsync().ConfigureAwait(false) : reader.MoveToContent();
            }

            if (reader.NodeType != System.Xml.XmlNodeType.Element)
            {
                throw new XmlException(reader.EOF
                    ? "The System.Xml reader has no element left to read."
                    : $"An element was expected, but the System.Xml reader is on a node of type '{reader.NodeType}'.");
            }

            _rootDepth = reader.Depth;
            RecordPosition(1);
            if (WriteStartElement(root: true))
            {
                await FinishAsync(async).ConfigureAwait(false);
            }

            return;
        }

        if (!(async ? await reader.ReadAsync().ConfigureAwait(false) : reader.Read()))
        {
            throw new XmlException("The System.Xml reader ended inside the element being read.");
        }

        Utf8XmlWriter writer = _writer!;
        RecordPosition(reader.NodeType switch
        {
            System.Xml.XmlNodeType.Element => 1,                // "<"
            System.Xml.XmlNodeType.EndElement => 2,             // "</"
            System.Xml.XmlNodeType.CDATA => 9,                  // "<![CDATA["
            System.Xml.XmlNodeType.Comment => 4,                // "<!--"
            System.Xml.XmlNodeType.ProcessingInstruction => 2,  // "<?"
            _ => 0,
        });
        switch (reader.NodeType)
        {
            case System.Xml.XmlNodeType.Element:
                WriteStartElement(root: false);
                break;
            case System.Xml.XmlNodeType.EndElement:
                writer.WriteEndElement();
                if (reader.Depth == _rootDepth)
                {
                    if (_document)
                    {
                        _inRoot = false; // the nodes after the document element follow
                    }
                    else
                    {
                        await FinishAsync(async).ConfigureAwait(false);
                    }
                }

                break;
            case System.Xml.XmlNodeType.Text:
            case System.Xml.XmlNodeType.Whitespace:
            case System.Xml.XmlNodeType.SignificantWhitespace:
                writer.WriteStringValue(async ? await reader.GetValueAsync().ConfigureAwait(false) : reader.Value);
                break;
            case System.Xml.XmlNodeType.CDATA:
                writer.WriteCData(async ? await reader.GetValueAsync().ConfigureAwait(false) : reader.Value);
                break;
            case System.Xml.XmlNodeType.Comment:
                writer.WriteComment(async ? await reader.GetValueAsync().ConfigureAwait(false) : reader.Value);
                break;
            case System.Xml.XmlNodeType.ProcessingInstruction:
                writer.WriteProcessingInstruction(reader.Name, async ? await reader.GetValueAsync().ConfigureAwait(false) : reader.Value);
                break;
            case System.Xml.XmlNodeType.EntityReference:
                if (!reader.CanResolveEntity)
                {
                    throw new XmlException($"The System.Xml reader reports the entity reference '&{reader.Name};' without its content.");
                }

                reader.ResolveEntity(); // its content follows as ordinary nodes, then EndEntity
                break;

            // EndEntity and anything else carries no content of its own.
        }
    }

    /// <summary>Document mode: copies the next node before or after the document element (or starts the document element).</summary>
    private async ValueTask WriteNextOutsideRootAsync(bool async)
    {
        System.Xml.XmlReader reader = _reader;
        if (!_started && reader.ReadState == System.Xml.ReadState.Interactive)
        {
            if (reader.NodeType == System.Xml.XmlNodeType.Attribute)
            {
                reader.MoveToElement();
            }

            if (reader.Depth > 0)
            {
                throw new XmlException("The System.Xml reader is inside an element; read one element with XmlNode.Parse.");
            }
        }

        bool positioned;
        if (!_started && reader.ReadState == System.Xml.ReadState.Interactive && reader.NodeType != System.Xml.XmlNodeType.None)
        {
            positioned = true; // the reader is already on the first node to copy
        }
        else
        {
            positioned = async ? await reader.ReadAsync().ConfigureAwait(false) : reader.Read();
        }

        _started = true;
        if (!positioned || reader.EOF)
        {
            if (!_rootSeen)
            {
                throw new XmlException("The System.Xml reader has no document element.");
            }

            _done = true;
            return;
        }

        Utf8XmlWriter writer = _writer!;
        switch (reader.NodeType)
        {
            case System.Xml.XmlNodeType.XmlDeclaration:
                string? encoding = reader.GetAttribute("encoding");
                DeclaredEncoding = string.IsNullOrEmpty(encoding) ? null : encoding;
                writer.WriteXmlDeclaration(DeclaredEncoding is null ? null : "utf-8", reader.GetAttribute("standalone") switch
                {
                    "yes" => true,
                    "no" => false,
                    _ => null,
                });
                break;
            case System.Xml.XmlNodeType.DocumentType:
                string? publicId = reader.GetAttribute("PUBLIC");
                string? systemId = reader.GetAttribute("SYSTEM");
                string subset = reader.Value;
                writer.WriteDocumentType(reader.Name, string.IsNullOrEmpty(publicId) ? null : publicId, string.IsNullOrEmpty(systemId) ? null : systemId, subset.Length == 0 ? null : subset);
                break;
            case System.Xml.XmlNodeType.Comment:
                writer.WriteComment(reader.Value);
                break;
            case System.Xml.XmlNodeType.ProcessingInstruction:
                writer.WriteProcessingInstruction(reader.Name, reader.Value);
                break;
            case System.Xml.XmlNodeType.Element:
                if (_rootSeen)
                {
                    throw new XmlException("The System.Xml reader reports a second document element.");
                }

                _rootSeen = true;
                _rootDepth = reader.Depth;
                RecordPosition(1);
                _inRoot = !WriteStartElement(root: true); // an empty document element is complete already
                break;

            // Whitespace outside the document element (and anything else at this level) is not copied.
        }
    }

    /// <summary>The element is copied: moves the System.Xml reader past its end, as System.Xml's serializer leaves it.</summary>
    private async ValueTask FinishAsync(bool async)
    {
        _done = true;
        _ = async ? await _reader.ReadAsync().ConfigureAwait(false) : _reader.Read();
    }

    /// <summary>Writes the start tag of the element the reader is on; true when the element is empty (already closed).</summary>
    private bool WriteStartElement(bool root)
    {
        System.Xml.XmlReader reader = _reader;
        Utf8XmlWriter writer = _writer!;
        string prefix = reader.Prefix;
        string ns = reader.NamespaceURI;
        bool empty = reader.IsEmptyElement;
        writer.WriteStartElement(prefix.Length == 0 ? reader.LocalName : prefix + ":" + reader.LocalName);
        _declaredHere.Clear();

        // The element's own declarations, in their order.
        if (reader.MoveToFirstAttribute())
        {
            do
            {
                if (reader.NamespaceURI == XmlnsNamespace)
                {
                    Declare(reader.Prefix.Length == 0 ? string.Empty : reader.LocalName, reader.Value);
                }
            }
            while (reader.MoveToNextAttribute());

            reader.MoveToElement();
        }

        // The root also gets the declarations it inherits, so the copy stands on its own.
        if (root && reader is System.Xml.IXmlNamespaceResolver resolver)
        {
            foreach (KeyValuePair<string, string> binding in resolver.GetNamespacesInScope(System.Xml.XmlNamespaceScope.ExcludeXml))
            {
                if (!_declaredHere.Contains(binding.Key))
                {
                    Declare(binding.Key, binding.Value);
                }
            }
        }

        // The element's own name may need a declaration the reader did not report.
        if (prefix != "xml" && writer.LookupNamespace(prefix) != ns)
        {
            if (prefix.Length > 0 && ns.Length == 0)
            {
                throw new XmlException($"The System.Xml reader reports the element '{reader.Name}' with a prefix but no namespace.");
            }

            Declare(prefix, ns);
        }

        if (reader.MoveToFirstAttribute())
        {
            do
            {
                string attributeNamespace = reader.NamespaceURI;
                if (attributeNamespace == XmlnsNamespace)
                {
                    continue;
                }

                string attributePrefix = reader.Prefix;
                if (attributeNamespace.Length > 0 && attributePrefix != "xml")
                {
                    attributePrefix = PrefixFor(attributePrefix, attributeNamespace);
                }
                else if (attributeNamespace.Length == 0)
                {
                    attributePrefix = string.Empty;
                }

                string value = reader.Value;
                writer.WriteAttributeString(attributePrefix.Length == 0 ? reader.LocalName : attributePrefix + ":" + reader.LocalName, value);
                if (!_readerListsNamespaces)
                {
                    DeclareValuePrefix(value);
                }
            }
            while (reader.MoveToNextAttribute());

            reader.MoveToElement();
        }

        if (empty)
        {
            writer.WriteEndElement();
        }

        return empty;
    }

    /// <summary>
    /// A reader that cannot list the declarations in scope: a prefix used in an attribute value (<c>xsi:type="p:T"</c>) that
    /// was declared outside the copy is declared from the reader's lookup.
    /// </summary>
    private void DeclareValuePrefix(string value)
    {
        int colon = value.IndexOf(':');
        if (colon <= 0 || colon == value.Length - 1)
        {
            return;
        }

        string prefix = value.Substring(0, colon);
        if (_writer!.LookupNamespace(prefix) is null && _reader.LookupNamespace(prefix) is { Length: > 0 } namespaceUri)
        {
            try
            {
                System.Xml.XmlConvert.VerifyNCName(prefix);
            }
            catch (System.Xml.XmlException)
            {
                return; // not a prefix
            }

            Declare(prefix, namespaceUri);
        }
    }

    private void Declare(string prefix, string namespaceUri)
    {
        if (prefix is "xml" or "xmlns" || (prefix.Length > 0 && namespaceUri.Length == 0))
        {
            return; // reserved, or an XML 1.1 undeclaration
        }

        _writer!.WriteNamespaceDeclaration(prefix, namespaceUri);
        _declaredHere.Add(prefix);
    }

    /// <summary>The prefix to write a namespaced attribute with, declaring it when needed.</summary>
    private string PrefixFor(string prefix, string namespaceUri)
    {
        Utf8XmlWriter writer = _writer!;
        if (prefix.Length > 0)
        {
            string? bound = writer.LookupNamespace(prefix);
            if (bound == namespaceUri)
            {
                return prefix;
            }

            if (bound is null || !_declaredHere.Contains(prefix))
            {
                Declare(prefix, namespaceUri);
                return prefix;
            }
        }

        // No usable prefix (an attribute in a namespace without one, as XNode readers can report): one in scope, or a new one.
        string? existing = writer.LookupPrefix(namespaceUri);
        if (existing is not null && writer.LookupNamespace(existing) == namespaceUri)
        {
            return existing;
        }

        string generated;
        do
        {
            generated = "p" + (++_generatedPrefixes).ToString(CultureInfo.InvariantCulture);
        }
        while (writer.LookupNamespace(generated) is not null);

        Declare(generated, namespaceUri);
        return generated;
    }
}
