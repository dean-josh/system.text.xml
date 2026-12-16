using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>Options that control how an <see cref="XmlDocument"/> is parsed. Counterpart of <c>JsonDocumentOptions</c>.</summary>
public struct XmlDocumentOptions
{
    private int _maxDepth;

    /// <summary>Gets or sets the maximum element depth. 0 means the default of 64.</summary>
    public int MaxDepth
    {
        readonly get => _maxDepth;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Max depth must be non-negative.");
            }

            _maxDepth = value;
        }
    }

    private XmlCommentHandling? _commentHandling;
    private bool? _readProcessingInstructions;

    /// <summary>
    /// Gets or sets how comments are handled. Default: <see cref="XmlCommentHandling.Allow"/> (comments are kept so that
    /// documents round-trip). Use <see cref="XmlCommentHandling.Skip"/> to drop them.
    /// </summary>
    public XmlCommentHandling CommentHandling
    {
        readonly get => _commentHandling ?? XmlCommentHandling.Allow;
        set => _commentHandling = value;
    }

    /// <summary>Gets or sets how a DOCTYPE is handled (never processed).</summary>
    public XmlDocumentTypeHandling DocumentTypeHandling { readonly get; set; }

    /// <summary>Gets or sets whether whitespace-only text nodes are kept.</summary>
    public bool PreserveWhitespace { readonly get; set; }

    /// <summary>Gets or sets whether processing instructions are kept. Default: true.</summary>
    public bool ReadProcessingInstructions
    {
        readonly get => _readProcessingInstructions ?? true;
        set => _readProcessingInstructions = value;
    }

    /// <summary>
    /// Gets or sets whether the mutable DOM (<see cref="Nodes.XmlDocumentNode"/>, <see cref="Nodes.XmlNode"/>) records
    /// where each element, comment, CDATA section and processing instruction starts (<c>TryGetLineInfo</c>), as
    /// <c>LoadOptions.SetLineInfo</c> does for LINQ to XML. Default false (it costs an object per node). The read-only
    /// <see cref="XmlDocument"/> always has line information: it is computed from the text when asked for.
    /// </summary>
    public bool PreserveLineInfo { readonly get; set; }

    /// <summary>
    /// Gets or sets the largest document, in bytes, that the <see cref="Stream"/> overloads read (they read the whole
    /// stream before parsing). 0 (the default) means no limit. A longer stream causes an <see cref="XmlException"/>.
    /// </summary>
    public long MaxDocumentSize
    {
        readonly get;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "The maximum document size must be non-negative.");
            }

            field = value;
        }
    }

    internal readonly XmlReaderOptions GetReaderOptions() => new XmlReaderOptions
    {
        MaxDepth = _maxDepth,
        CommentHandling = CommentHandling,
        DocumentTypeHandling = DocumentTypeHandling,
        PreserveWhitespace = PreserveWhitespace,
        ReadProcessingInstructions = ReadProcessingInstructions,
        ReadXmlDeclaration = true,
    };
}

/// <summary>
/// Provides a mechanism for examining the structural content of an XML document without automatically
/// instantiating node objects. Counterpart of <c>System.Text.Json.JsonDocument</c>.
/// </summary>
/// <remarks>
/// The document keeps a reference to the UTF-8 input plus a compact table of rows (one per element, attribute and
/// text node). Instances created by <c>Parse</c> use pooled memory and should be disposed. Instances created by
/// <see cref="XmlElement.Clone"/> or <see cref="ParseValue"/> own private memory and need not be disposed.
/// </remarks>
public sealed partial class XmlDocument : IDisposable
{
    private ReadOnlyMemory<byte> _utf8Xml;
    private DbRow[]? _rows;
    private int _rowCount;
    private byte[]? _extraRentedBytes;
    private readonly bool _isDisposable;
    private readonly int _rootIndex;
    private readonly int _declarationIndex;
    private readonly int _documentTypeIndex;

    // Line information (see TryGetLineInfo): where _utf8Xml[0] is in the document it came from, and the declarations a
    // standalone copy inserted after the root element's name (which the original does not have).
    private bool _hasLineInfo;
    private XmlLineInfo _lineOrigin;
    private int _insertStart;
    private int _insertLength;
    private int[]? _lineFeeds; // positions of the line feeds of _utf8Xml outside the inserted declarations, built when first needed
    private CharCount? _charCount; // the last character count, to continue from on the same line (minified documents)

    /// <summary>Characters of a line up to an offset (immutable: a document is read from several threads).</summary>
    private sealed class CharCount(int lineStart, int offset, long chars)
    {
        public int LineStart { get; } = lineStart;
        public int Offset { get; } = offset;
        public long Chars { get; } = chars;
    }

    private XmlDocument(ReadOnlyMemory<byte> utf8Xml, DbRow[] rows, int rowCount, byte[]? extraRentedBytes, bool isDisposable, int rootIndex, int declarationIndex, int documentTypeIndex)
    {
        _utf8Xml = utf8Xml;
        _rows = rows;
        _rowCount = rowCount;
        _extraRentedBytes = extraRentedBytes;
        _isDisposable = isDisposable;
        _rootIndex = rootIndex;
        _declarationIndex = declarationIndex;
        _documentTypeIndex = documentTypeIndex;
    }

    /// <summary>Whether whitespace-only text was kept when parsing (canonicalization needs it).</summary>
    internal bool PreservesWhitespace { get; private set; }

    /// <summary>Whether comments were kept when parsing.</summary>
    internal bool KeepsComments { get; private set; }

    /// <summary>Whether processing instructions were kept when parsing.</summary>
    internal bool KeepsProcessingInstructions { get; private set; }

    /// <summary>Gets the root element of this XML document.</summary>
    public XmlElement RootElement
    {
        get
        {
            CheckNotDisposed();
            return new XmlElement(this, _rootIndex);
        }
    }

    /// <summary>Gets the parsed XML declaration, or null when the document has none.</summary>
    public XmlDeclarationInfo? Declaration
    {
        get
        {
            CheckNotDisposed();
            return _declarationIndex < 0 ? null : XmlPrologParser.ParseDeclaration(GetRawValueSpan(_declarationIndex));
        }
    }

    /// <summary>
    /// Gets the parsed DOCTYPE declaration, or null when the document has none (or it was skipped; DOCTYPEs are only
    /// kept when <see cref="XmlDocumentOptions.DocumentTypeHandling"/> is <see cref="XmlDocumentTypeHandling.Allow"/>).
    /// </summary>
    public XmlDocumentTypeInfo? DocumentType
    {
        get
        {
            CheckNotDisposed();
            return _documentTypeIndex < 0 ? null : XmlPrologParser.ParseDocumentType(GetRawValueSpan(_documentTypeIndex));
        }
    }

    /// <summary>
    /// Enumerates the top-level nodes in document order: the XML declaration, the DOCTYPE, comments and processing
    /// instructions before and after the root element, and the root element itself.
    /// </summary>
    public XmlElement.ChildEnumerator EnumerateChildren()
    {
        CheckNotDisposed();
        return new XmlElement.ChildEnumerator(this, 0, _rowCount, elementsOnly: false, name: null);
    }

    // ------------------------------------------------------------------ parsing

    /// <summary>
    /// Parses XML bytes. UTF-8 (the common case) is used in place, so the memory must not be modified while the document is
    /// in use; other encodings (UTF-16/32 or a declared code page) are detected and transcoded to UTF-8 once.
    /// </summary>
    public static XmlDocument Parse(ReadOnlyMemory<byte> utf8Xml, XmlDocumentOptions options = default)
    {
        ReadOnlyMemory<byte> utf8 = XmlEncoding.ToUtf8Pooled(utf8Xml, out byte[]? rented);
        try
        {
            return ParseCore(utf8, options, rented, isDisposable: true);
        }
        catch
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }

            throw;
        }
    }

    /// <summary>
    /// Parses XML bytes held in a sequence of segments. A single segment is used in place (see
    /// <see cref="Parse(ReadOnlyMemory{byte}, XmlDocumentOptions)"/>); several are copied into one pooled buffer, which the
    /// document returns when disposed.
    /// </summary>
    public static XmlDocument Parse(ReadOnlySequence<byte> utf8Xml, XmlDocumentOptions options = default)
    {
        if (utf8Xml.IsSingleSegment)
        {
            return Parse(utf8Xml.First, options);
        }

        int length = checked((int)utf8Xml.Length);
        byte[] rented = ArrayPool<byte>.Shared.Rent(Math.Max(length, 1));
        utf8Xml.CopyTo(rented);
        return ParsePooled(new ArraySegment<byte>(rented, 0, length), options);
    }

    /// <summary>Parses XML read from a <see cref="TextReader"/> (read to the end).</summary>
    public static XmlDocument Parse(TextReader reader, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return Parse(reader.ReadToEnd(), options);
    }

    /// <summary>Parses a pooled buffer read from a stream, transcoding it to UTF-8 when necessary; the document takes ownership of the buffer.</summary>
    private static XmlDocument ParsePooled(ArraySegment<byte> data, XmlDocumentOptions options)
    {
        byte[]? owned = data.Array;
        try
        {
            ReadOnlyMemory<byte> utf8 = XmlEncoding.ToUtf8Pooled(new ReadOnlyMemory<byte>(data.Array!, 0, data.Count), out byte[]? transcoded);
            if (transcoded is not null)
            {
                ArrayPool<byte>.Shared.Return(data.Array!);
                owned = transcoded;
            }

            return ParseCore(utf8, options, owned, isDisposable: true);
        }
        catch
        {
            if (owned is not null)
            {
                ArrayPool<byte>.Shared.Return(owned);
            }

            throw;
        }
    }

    /// <summary>Parses XML text.</summary>
    public static XmlDocument Parse(string xml, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(xml);

        byte[] rented = ArrayPool<byte>.Shared.Rent(Math.Max(1, Utf8Util.MaxByteCount(xml.Length)));
        try
        {
            int length = Utf8Util.GetBytes(xml.AsSpan(), rented);
            return ParseCore(new ReadOnlyMemory<byte>(rented, 0, length), options, rented, isDisposable: true);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(rented);
            throw;
        }
    }

    /// <summary>Parses XML read from a stream (read to the end; the encoding is detected).</summary>
    public static XmlDocument Parse(Stream utf8Xml, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return ParsePooled(StreamHelpers.ReadToEnd(utf8Xml, options.MaxDocumentSize), options);
    }

    /// <summary>Asynchronously parses XML read from a stream (the encoding is detected).</summary>
    public static async Task<XmlDocument> ParseAsync(Stream utf8Xml, XmlDocumentOptions options = default, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        ArraySegment<byte> data = await StreamHelpers.ReadToEndAsync(utf8Xml, options.MaxDocumentSize, cancellationToken).ConfigureAwait(false);
        return ParsePooled(data, options);
    }

    /// <summary>
    /// Parses one element (and its descendants) from the reader. The reader must be positioned on a StartElement
    /// (or on <see cref="XmlTokenType.None"/>, in which case the first element is read); it is left on the matching EndElement.
    /// Namespace declarations inherited from ancestors are copied onto the new root element.
    /// </summary>
    public static XmlDocument ParseValue(ref Utf8XmlReader reader)
    {
        if (reader.TokenType == XmlTokenType.None)
        {
            while (reader.Read() && reader.TokenType != XmlTokenType.StartElement)
            {
            }
        }

        if (reader.TokenType != XmlTokenType.StartElement)
        {
            throw new InvalidOperationException($"Cannot parse a value when the reader is positioned on a '{reader.TokenType}' token; a StartElement is required.");
        }

        int maxDepth = reader.CurrentState.Options.MaxDepth;
        var origin = new XmlLineInfo(reader.LineNumber, reader.BytePositionInLine, reader.CharPositionInLine);
        int nameLength = reader.NameLengthValue;
        byte[] bytes = CopyStandaloneElement(ref reader, out int insertLength);
        var options = new XmlDocumentOptions { MaxDepth = maxDepth, CommentHandling = XmlCommentHandling.Allow, PreserveWhitespace = true, ReadProcessingInstructions = true };
        XmlDocument document = ParseCore(bytes, options, extraRentedBytes: null, isDisposable: false);
        document.SetLineOrigin(origin, 1 + nameLength, insertLength);
        return document;
    }

    /// <summary>
    /// Copies the element the reader is positioned on (a StartElement) as a standalone document: namespace declarations
    /// inherited from ancestors are added to it. The reader is left on the matching EndElement.
    /// </summary>
    internal static byte[] CopyStandaloneElement(ref Utf8XmlReader reader) => CopyStandaloneElement(ref reader, out _);

    /// <inheritdoc cref="CopyStandaloneElement(ref Utf8XmlReader)"/>
    /// <param name="reader">The reader, on the element's start tag; left on its end tag.</param>
    /// <param name="insertLength">The bytes of inherited declarations inserted after the element's name.</param>
    internal static byte[] CopyStandaloneElement(ref Utf8XmlReader reader, out int insertLength)
    {
        long start = reader.TokenStartIndex;
        int nameLength = reader.NameLengthValue;
        ElementFrame frame = reader.TokenFrame!;
        List<KeyValuePairOfStrings> inherited = FilterInherited(reader.GetInheritedNamespaces(), frame.Namespaces);

        if (!reader.TrySkip())
        {
            throw new XmlException("The element is incomplete; more data is required to parse it.");
        }

        ReadOnlySpan<byte> raw = reader.GetConsumedSince(start);
        byte[] copy = BuildStandaloneElement(raw, nameLength, inherited);
        insertLength = copy.Length - raw.Length;
        return copy;
    }

    internal static List<KeyValuePairOfStrings> FilterInherited(List<KeyValuePairOfStrings> inherited, NamespaceDeclaration[]? own)
    {
        if (own is null || inherited.Count == 0)
        {
            return inherited;
        }

        if (own.Length >= XmlHashSlots.Threshold)
        {
            // Many declarations: a set, so that filtering stays linear.
            var ownPrefixes = new HashSet<string>(StringComparer.Ordinal);
            foreach (NamespaceDeclaration d in own)
            {
                ownPrefixes.Add(d.Prefix?.Value ?? string.Empty);
            }

            inherited.RemoveAll(kv => ownPrefixes.Contains(kv.Key));
            return inherited;
        }

        inherited.RemoveAll(kv =>
        {
            foreach (NamespaceDeclaration d in own)
            {
                if ((d.Prefix?.Value ?? string.Empty) == kv.Key)
                {
                    return true;
                }
            }

            return false;
        });
        return inherited;
    }

    /// <summary>Copies an element's raw XML, adding namespace declarations inherited from ancestors to its start tag.</summary>
    internal static byte[] BuildStandaloneElement(ReadOnlySpan<byte> rawElement, int nameLength, List<KeyValuePairOfStrings> inherited)
    {
        if (inherited.Count == 0)
        {
            return rawElement.ToArray();
        }

        var sb = new StringBuilder();
        foreach (KeyValuePairOfStrings ns in inherited)
        {
            if (ns.Key.Length == 0 && ns.Value.Length == 0)
            {
                continue; // xmlns="" undeclaration at the top is meaningless
            }

            sb.Append(' ').Append(ns.Key.Length == 0 ? "xmlns" : "xmlns:" + ns.Key).Append("=\"").Append(XmlEscaping.EscapeAttributeString(ns.Value)).Append('"');
        }

        byte[] extra = Utf8Util.GetBytes(sb.ToString());
        int head = 1 + nameLength; // '<' + name
        byte[] result = new byte[rawElement.Length + extra.Length];
        rawElement.Slice(0, head).CopyTo(result);
        extra.CopyTo(result, head);
        rawElement.Slice(head).CopyTo(result.AsSpan(head + extra.Length));
        return result;
    }

    private static XmlDocument ParseCore(ReadOnlyMemory<byte> utf8Xml, XmlDocumentOptions options, byte[]? extraRentedBytes, bool isDisposable)
    {
        DbRow[] rows = isDisposable
            ? ArrayPool<DbRow>.Shared.Rent(Math.Max(16, utf8Xml.Length / 12))
            : new DbRow[Math.Max(4, utf8Xml.Length / 12)];
        int count = 0;
        int[] stack = new int[16];
        int sp = 0;
        int rootIndex = -1;
        int declarationIndex = -1;
        int documentTypeIndex = -1;

        try
        {
            var reader = new Utf8XmlReader(utf8Xml.Span, options.GetReaderOptions());
            while (reader.Read())
            {
                XmlTokenType token = reader.TokenType;
                if (count == rows.Length)
                {
                    rows = Grow(rows, count, isDisposable);
                }

                ref DbRow row = ref rows[count];
                row = default;
                row.Parent = sp > 0 ? stack[sp - 1] : -1;

                switch (token)
                {
                    case XmlTokenType.XmlDeclaration:
                        row.Kind = XmlNodeKind.XmlDeclaration;
                        row.NameStart = reader.NameStartIndex;
                        row.NameLength = reader.NameLengthValue;
                        row.ValueStart = reader.ValueStartIndex;
                        row.ValueLength = reader.ValueLengthValue;
                        declarationIndex = count;
                        count++;
                        break;

                    case XmlTokenType.DocumentType:
                        row.Kind = XmlNodeKind.DocumentType;
                        row.ValueStart = reader.ValueStartIndex;
                        row.ValueLength = reader.ValueLengthValue;
                        documentTypeIndex = count;
                        count++;
                        break;

                    case XmlTokenType.StartElement:
                        if (sp == 0)
                        {
                            rootIndex = count;
                        }

                        row.Kind = XmlNodeKind.Element;
                        row.NameStart = reader.NameStartIndex;
                        row.NameLength = reader.NameLengthValue;
                        row.ValueStart = reader.TokenStart;
                        if (sp == stack.Length)
                        {
                            Array.Resize(ref stack, sp * 2);
                        }

                        stack[sp++] = count;
                        count++;
                        break;

                    case XmlTokenType.Attribute:
                        row.Kind = XmlNodeKind.Attribute;
                        row.NameStart = reader.NameStartIndex;
                        row.NameLength = reader.NameLengthValue;
                        row.ValueStart = reader.ValueStartIndex;
                        row.ValueLength = reader.ValueLengthValue;
                        row.IsEscaped = reader.ValueIsEscaped;
                        rows[row.Parent].AttributeCount++;
                        count++;
                        break;

                    case XmlTokenType.Text:
                    case XmlTokenType.Whitespace:
                    case XmlTokenType.CData:
                    case XmlTokenType.Comment:
                        row.Kind = token == XmlTokenType.CData ? XmlNodeKind.CData : token == XmlTokenType.Comment ? XmlNodeKind.Comment : XmlNodeKind.Text;
                        row.ValueStart = reader.ValueStartIndex;
                        row.ValueLength = reader.ValueLengthValue;
                        row.IsEscaped = reader.ValueIsEscaped;
                        count++;
                        break;

                    case XmlTokenType.ProcessingInstruction:
                        row.Kind = XmlNodeKind.ProcessingInstruction;
                        row.NameStart = reader.NameStartIndex;
                        row.NameLength = reader.NameLengthValue;
                        row.ValueStart = reader.ValueStartIndex;
                        row.ValueLength = reader.ValueLengthValue;
                        row.IsEscaped = reader.ValueIsEscaped;
                        count++;
                        break;

                    case XmlTokenType.EndElement:
                        int index = stack[--sp];
                        rows[index].SubtreeRows = count - index - 1;
                        rows[index].ValueLength = reader.ConsumedIndex - rows[index].ValueStart;
                        break;
                }
            }
        }
        catch
        {
            if (isDisposable)
            {
                ArrayPool<DbRow>.Shared.Return(rows);
            }

            throw;
        }

        var document = new XmlDocument(utf8Xml, rows, count, extraRentedBytes, isDisposable, rootIndex, declarationIndex, documentTypeIndex)
        {
            PreservesWhitespace = options.PreserveWhitespace,
            KeepsComments = options.CommentHandling == XmlCommentHandling.Allow,
            KeepsProcessingInstructions = options.ReadProcessingInstructions,
        };
        ReadOnlySpan<byte> start = utf8Xml.Span;
        bool bom = start.Length >= 3 && start.Slice(0, 3).SequenceEqual(XmlConstants.Utf8Bom);
        document.SetLineOrigin(new XmlLineInfo(0, 0, bom ? -1 : 0), 0, 0); // the byte order mark is not a character
        return document;
    }

    /// <summary>
    /// Says where the parsed text starts in its original document (<paramref name="origin"/>), and which bytes of it the
    /// original does not have (declarations inserted into a standalone copy).
    /// </summary>
    internal void SetLineOrigin(XmlLineInfo origin, int insertStart, int insertLength)
    {
        _hasLineInfo = true;
        _lineOrigin = origin;
        _insertStart = insertStart;
        _insertLength = insertLength;
        _lineFeeds = null;
        _charCount = null;
    }

    /// <summary>The document's text is a copy whose lines are not those of any document the caller has.</summary>
    internal void ClearLineInfo() => _hasLineInfo = false;

    /// <summary>
    /// Where row <paramref name="index"/> starts: elements at their '&lt;', attributes at their name, text at its first
    /// character, CDATA sections, comments and processing instructions at their '&lt;'. False when the document is a copy
    /// with no known original (it came from a System.Xml reader).
    /// </summary>
    internal bool TryGetLineInfo(int index, out XmlLineInfo lineInfo)
    {
        CheckNotDisposed();
        ref readonly DbRow row = ref _rows![index];
        int offset = row.Kind switch
        {
            XmlNodeKind.Element => row.ValueStart,
            XmlNodeKind.Attribute => row.NameStart,
            XmlNodeKind.CData => row.ValueStart - 9,          // "<![CDATA["
            XmlNodeKind.Comment => row.ValueStart - 4,        // "<!--"
            XmlNodeKind.ProcessingInstruction => row.NameStart - 2, // "<?"
            XmlNodeKind.XmlDeclaration => row.NameStart - 2,
            XmlNodeKind.Text => row.ValueStart,
            _ => -1,
        };

        if (!_hasLineInfo || offset < 0 || (offset >= _insertStart && offset < _insertStart + _insertLength))
        {
            lineInfo = default; // (the declarations inserted into a copy are not in the original)
            return false;
        }

        ReadOnlySpan<byte> data = _utf8Xml.Span;
        int[] lineFeeds = _lineFeeds ??= FindLineFeeds(data);

        // The line feeds before the offset.
        int low = 0;
        int high = lineFeeds.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (lineFeeds[middle] < offset)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        int lineStart = low == 0 ? 0 : lineFeeds[low - 1] + 1;
        long bytes = offset - lineStart - Overlap(lineStart, offset);
        long chars;
        CharCount? last = _charCount;
        if (last is not null && last.LineStart == lineStart && last.Offset <= offset)
        {
            chars = last.Chars + XmlLineCache.CountChars(data.Slice(last.Offset, offset - last.Offset)) - InsertedChars(data, last.Offset, offset);
        }
        else
        {
            chars = XmlLineCache.CountChars(data.Slice(lineStart, offset - lineStart)) - InsertedChars(data, lineStart, offset);
        }

        _charCount = new CharCount(lineStart, offset, chars);
        lineInfo = low == 0
            ? new XmlLineInfo(_lineOrigin.LineNumber, _lineOrigin.BytePositionInLine + bytes, _lineOrigin.CharPositionInLine + chars)
            : new XmlLineInfo(_lineOrigin.LineNumber + low, bytes, chars);
        return true;
    }

    private int[] FindLineFeeds(ReadOnlySpan<byte> data)
    {
        var lineFeeds = new List<int>();
        int offset = 0;
        int index;
        while ((index = data.Slice(offset).IndexOf(XmlConstants.LineFeed)) >= 0)
        {
            int position = offset + index;
            if (position < _insertStart || position >= _insertStart + _insertLength)
            {
                lineFeeds.Add(position);
            }

            offset = position + 1;
        }

        return lineFeeds.ToArray();
    }

    /// <summary>Bytes of the inserted declarations between <paramref name="start"/> and <paramref name="end"/>.</summary>
    internal int InsertedBytes(int start, int end) => Overlap(start, end);

    private int Overlap(int start, int end) =>
        Math.Max(0, Math.Min(end, _insertStart + _insertLength) - Math.Max(start, _insertStart));

    private long InsertedChars(ReadOnlySpan<byte> data, int start, int end)
    {
        int from = Math.Max(start, _insertStart);
        int to = Math.Min(end, _insertStart + _insertLength);
        return to > from ? XmlLineCache.CountChars(data.Slice(from, to - from)) : 0;
    }

    private static DbRow[] Grow(DbRow[] rows, int count, bool pooled)
    {
        DbRow[] larger = pooled ? ArrayPool<DbRow>.Shared.Rent(rows.Length * 2) : new DbRow[rows.Length * 2];
        Array.Copy(rows, larger, count);
        if (pooled)
        {
            ArrayPool<DbRow>.Shared.Return(rows);
        }

        return larger;
    }

    // ------------------------------------------------------------------ output

    /// <summary>
    /// Writes the whole document (declaration, DOCTYPE, top-level comments and processing instructions, root element)
    /// to the provided writer. Use <c>RootElement.WriteTo</c> to write only the root element.
    /// </summary>
    public void WriteTo(Utf8XmlWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        foreach (XmlElement node in EnumerateChildren())
        {
            node.WriteTo(writer);
        }
    }

    /// <summary>Releases pooled resources. The document and its elements must not be used afterwards.</summary>
    public void Dispose()
    {
        if (!_isDisposable)
        {
            return;
        }

        DbRow[]? rows = _rows;
        if (rows is null)
        {
            return;
        }

        _rows = null;
        _rowCount = 0;
        ArrayPool<DbRow>.Shared.Return(rows);

        byte[]? extra = _extraRentedBytes;
        _extraRentedBytes = null;
        _utf8Xml = ReadOnlyMemory<byte>.Empty;
        if (extra is not null)
        {
            ArrayPool<byte>.Shared.Return(extra);
        }
    }

    // ------------------------------------------------------------------ row access (used by XmlElement / XmlAttribute)

    internal void CheckNotDisposed()
    {
        if (_rows is null)
        {
            throw new ObjectDisposedException(nameof(XmlDocument));
        }
    }

    internal ref readonly DbRow GetRow(int index)
    {
        CheckNotDisposed();
        return ref _rows![index];
    }

    internal int RowCount => _rowCount;

    internal ReadOnlySpan<byte> Utf8 => _utf8Xml.Span;

    internal ReadOnlySpan<byte> GetNameSpan(int index)
    {
        ref readonly DbRow row = ref GetRow(index);
        return _utf8Xml.Span.Slice(row.NameStart, row.NameLength);
    }

    internal ReadOnlySpan<byte> GetRawValueSpan(int index)
    {
        ref readonly DbRow row = ref GetRow(index);
        return _utf8Xml.Span.Slice(row.ValueStart, row.ValueLength);
    }

    /// <summary>Gets the unescaped value of an attribute / text / CDATA / comment / PI row.</summary>
    internal ReadOnlySpan<byte> GetUnescapedValueSpan(int index)
    {
        ref readonly DbRow row = ref GetRow(index);
        ReadOnlySpan<byte> raw = _utf8Xml.Span.Slice(row.ValueStart, row.ValueLength);
        if (!row.IsEscaped)
        {
            return raw;
        }

        if (row.Kind == XmlNodeKind.Attribute || row.Kind == XmlNodeKind.Text)
        {
            return XmlEscaping.UnescapeToArray(raw, row.Kind == XmlNodeKind.Attribute);
        }

        return Utf8Util.GetBytes(Utf8Util.GetString(raw).Replace("\r\n", "\n").Replace('\r', '\n'));
    }

    internal string GetUnescapedValueString(int index) => Utf8Util.GetString(GetUnescapedValueSpan(index));

    /// <summary>Resolves a namespace prefix in scope at element row <paramref name="elementIndex"/>.</summary>
    internal string? ResolvePrefix(int elementIndex, ReadOnlySpan<byte> prefix)
    {
        if (prefix.SequenceEqual(XmlConstants.XmlBytes))
        {
            return XmlConstants.XmlNamespace;
        }

        if (prefix.SequenceEqual(XmlConstants.XmlnsBytes))
        {
            return XmlConstants.XmlnsNamespace;
        }

        ReadOnlySpan<byte> utf8 = _utf8Xml.Span;
        for (int e = elementIndex; e >= 0; e = GetRow(e).Parent)
        {
            ref readonly DbRow element = ref GetRow(e);
            for (int a = e + 1; a <= e + element.AttributeCount; a++)
            {
                ref readonly DbRow attr = ref GetRow(a);
                ReadOnlySpan<byte> name = utf8.Slice(attr.NameStart, attr.NameLength);
                if (name.Length < 5 || !name.Slice(0, 5).SequenceEqual(XmlConstants.XmlnsBytes))
                {
                    continue;
                }

                bool match = prefix.IsEmpty
                    ? name.Length == 5
                    : name.Length == 6 + prefix.Length && name[5] == XmlConstants.Colon && name.Slice(6).SequenceEqual(prefix);
                if (match)
                {
                    return XmlNamespaces.GetWellKnown(GetRawValueSpan(a)) ?? GetUnescapedValueString(a);
                }
            }
        }

        return prefix.IsEmpty ? string.Empty : null;
    }

    /// <summary>Namespace declarations inherited by element <paramref name="elementIndex"/> that it does not redeclare itself.</summary>
    internal List<KeyValuePairOfStrings> GetInheritedNamespaces(int elementIndex)
    {
        var result = new List<KeyValuePairOfStrings>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ReadOnlySpan<byte> utf8 = _utf8Xml.Span;

        for (int e = elementIndex; e >= 0; e = GetRow(e).Parent)
        {
            ref readonly DbRow element = ref GetRow(e);
            for (int a = e + 1; a <= e + element.AttributeCount; a++)
            {
                ref readonly DbRow attr = ref GetRow(a);
                ReadOnlySpan<byte> name = utf8.Slice(attr.NameStart, attr.NameLength);
                if (name.Length < 5 || !name.Slice(0, 5).SequenceEqual(XmlConstants.XmlnsBytes) || (name.Length > 5 && name[5] != XmlConstants.Colon))
                {
                    continue;
                }

                string prefix = name.Length == 5 ? string.Empty : Utf8Util.GetString(name.Slice(6));
                if (seen.Add(prefix) && e != elementIndex)
                {
                    result.Add(new KeyValuePairOfStrings(prefix, GetUnescapedValueString(a)));
                }
            }
        }

        return result;
    }
}

/// <summary>One node (element, attribute, text, ...) of an <see cref="XmlDocument"/>.</summary>
internal struct DbRow
{
    public XmlNodeKind Kind;
    public bool IsEscaped;
    public int NameStart;
    public int NameLength;
    /// <summary>Attribute/text/PI: value position. Element: position of '&lt;'.</summary>
    public int ValueStart;
    /// <summary>Attribute/text/PI: value length. Element: length of the whole element including its end tag.</summary>
    public int ValueLength;
    public int Parent;
    public int AttributeCount;
    /// <summary>Element: number of rows (attributes and descendants) that follow this row and belong to it.</summary>
    public int SubtreeRows;
}

internal static class StreamHelpers
{
    /// <summary>
    /// Reads a stream to the end into a pooled array. The caller must return the array to the pool. More than
    /// <paramref name="maxLength"/> bytes (when not 0) cause an <see cref="XmlException"/>.
    /// </summary>
    public static ArraySegment<byte> ReadToEnd(Stream stream, long maxLength = 0)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(InitialSize(stream, maxLength));
        int count = 0;
        try
        {
            while (true)
            {
                if (count == buffer.Length)
                {
                    byte[] larger = ArrayPool<byte>.Shared.Rent(checked(buffer.Length * 2));
                    Buffer.BlockCopy(buffer, 0, larger, 0, count);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }

                int read = stream.Read(buffer, count, buffer.Length - count);
                if (read == 0)
                {
                    return new ArraySegment<byte>(buffer, 0, count);
                }

                count += read;
                CheckLength(count, maxLength);
            }
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
    }

    /// <summary>Asynchronously reads a stream to the end into a pooled array. The caller must return the array to the pool.</summary>
    public static async Task<ArraySegment<byte>> ReadToEndAsync(Stream stream, long maxLength, CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(InitialSize(stream, maxLength));
        int count = 0;
        try
        {
            while (true)
            {
                if (count == buffer.Length)
                {
                    byte[] larger = ArrayPool<byte>.Shared.Rent(checked(buffer.Length * 2));
                    Buffer.BlockCopy(buffer, 0, larger, 0, count);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }

                int read = await stream.ReadAsync(buffer, count, buffer.Length - count, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return new ArraySegment<byte>(buffer, 0, count);
                }

                count += read;
                CheckLength(count, maxLength);
            }
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
    }

    /// <summary>
    /// The first buffer size: the rest of a seekable stream (checked against <paramref name="maxLength"/> before anything
    /// is allocated), else 4 KB.
    /// </summary>
    private static int InitialSize(Stream stream, long maxLength)
    {
        if (!stream.CanSeek)
        {
            return 4096;
        }

        long remaining = stream.Length - stream.Position;
        CheckLength(remaining, maxLength);
        return (int)Math.Max(256, Math.Min(int.MaxValue / 2, remaining + 1));
    }

    /// <summary>Throws when <paramref name="length"/> bytes exceed <paramref name="maxLength"/> (0 = no limit).</summary>
    internal static void CheckLength(long length, long maxLength)
    {
        if (maxLength > 0 && length > maxLength)
        {
            throw new XmlException($"The document is larger than the maximum document size ({maxLength} bytes).");
        }
    }
}
