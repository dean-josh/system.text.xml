using System.Buffers;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>
/// Provides a high-performance API for forward-only, non-cached writing of UTF-8 encoded XML text.
/// Counterpart of <c>System.Text.Json.Utf8JsonWriter</c>.
/// </summary>
/// <remarks>
/// Attributes must be written immediately after <see cref="WriteStartElement(string)"/> and before any content.
/// An element closed without content is written as <c>&lt;name /&gt;</c>.
/// As with <c>Utf8JsonWriter</c>, output is buffered in the writer (<see cref="BytesPending"/>): it is committed to an
/// <see cref="IBufferWriter{T}"/> when the current buffer is full and on <see cref="Flush"/> / <see cref="Dispose"/>, and
/// written to a <see cref="Stream"/> on <see cref="Flush"/> / <see cref="Dispose"/>. Call one of them before reading the output.
/// </remarks>
public sealed partial class Utf8XmlWriter : IDisposable, IAsyncDisposable
{
    private const byte FlagHasContent = 1;        // the start tag has been closed with '>'
    private const byte FlagHasChildMarkup = 2;    // child elements/comments/PIs were written (affects indentation)
    private const byte FlagHasText = 4;           // text was written (mixed content: suppress indentation)
    private const byte FlagPreserveSpace = 8;     // xml:space="preserve" in effect (suppress indentation)
    private const byte NoIndentFlags = FlagHasText | FlagPreserveSpace;

    private IBufferWriter<byte>? _output;
    private Stream? _stream;
    private PooledByteBufferWriter? _streamBuffer;
    private XmlWriterOptions _options;
    private long _bytesCommitted;

    // The output buffer in use (as Utf8JsonWriter): bytes are written at _pending and committed to _output in one
    // Advance when the buffer is full or on Flush, instead of a GetSpan/Advance pair on the output for every write.
    private const int DefaultGrowthSize = 4096;
    private Memory<byte> _memory;
    private byte[]? _array;     // the array behind _memory, when it has one (spans without Memory<T>.Span)
    private int _arrayOffset;
    private int _capacity;      // length of _memory (0 when there is none)
    private int _pending;       // bytes written to _memory and not yet committed

    // Element stack (names stored contiguously in a single buffer)
    private byte[] _nameBuffer = new byte[256];
    private int _nameBufferUsed;
    private int[] _nameOffsets = new int[16];
    private byte[] _elementFlags = new byte[16];
    private int _depth;

    private bool _inStartTag;

    /// <summary>Gets whether a start tag is open (its '&gt;' is written before the next content).</summary>
    internal bool IsInStartTag => _inStartTag;
    private bool _anythingWritten;
    private bool _rootWritten;
    private bool _rootClosed;
    private bool _documentTypeWritten;
    private List<NamespaceScopeEntry>? _namespaceScopes;

    // Namespace options (XmlWriterOptions.NamespaceHandling / Namespaces)
    private bool _omitNamespaces;
    private KeyValuePair<string, string>[]? _presetNamespaces;
    private bool _presetsDeclared;
    private bool _suppressPresetDefault;
    private bool _writingDeclaration;
    private string?[] _elementNamespaces = new string?[16]; // namespace of each open element; null = resolve from its name

    private struct NamespaceScopeEntry
    {
        public string Prefix;
        public string Uri;
        public int Depth;
    }

    /// <summary>Constructs a new writer that writes to the given <see cref="IBufferWriter{T}"/>.</summary>
    public Utf8XmlWriter(IBufferWriter<byte> bufferWriter, XmlWriterOptions options = default)
    {
        _output = bufferWriter ?? throw new ArgumentNullException(nameof(bufferWriter));
        LinkStreamingOutput(bufferWriter);
        _options = options;
        InitializeNamespaceOptions();
    }

    /// <summary>Constructs a new writer that writes to the given <see cref="Stream"/>.</summary>
    public Utf8XmlWriter(Stream utf8Xml, XmlWriterOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        if (!utf8Xml.CanWrite)
        {
            throw new ArgumentException("The stream is not writable.", nameof(utf8Xml));
        }

        _stream = utf8Xml;
        _streamBuffer = new PooledByteBufferWriter();
        _output = _streamBuffer;
        _options = options;
        InitializeNamespaceOptions();
    }

    /// <summary>Gets the custom behavior of this writer.</summary>
    public XmlWriterOptions Options => _options;

    /// <summary>The reference resolver of the serialization call in progress (<see cref="XmlSerializerOptions.ReferenceHandler"/>), or null.</summary>
    internal Serialization.XmlReferenceResolver? ReferenceResolver { get; set; }

    /// <summary>Gets the number of bytes written so far that have not yet been flushed to the output.</summary>
    public int BytesPending => _pending + (_streamBuffer?.WrittenCount ?? 0);

    /// <summary>Gets the total number of bytes committed to the output so far.</summary>
    public long BytesCommitted => _bytesCommitted;

    /// <summary>Gets the depth of the current element (number of open elements).</summary>
    public int CurrentDepth => _depth;

    // ------------------------------------------------------------------ lifetime

    /// <summary>Commits the XML text written so far to the output destination.</summary>
    public void Flush()
    {
        ThrowIfDisposed();
        CommitPending();
        if (_stream is not null && _streamBuffer is not null)
        {
            if (_streamBuffer.WrittenCount > 0)
            {
                _streamBuffer.WriteToStream(_stream);
                _bytesCommitted += _streamBuffer.WrittenCount;
                _streamBuffer.Clear();
            }

            _stream.Flush();
        }
    }

    /// <summary>Asynchronously commits the XML text written so far to the output destination.</summary>
    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        CommitPending();
        if (_stream is not null && _streamBuffer is not null)
        {
            if (_streamBuffer.WrittenCount > 0)
            {
                await _streamBuffer.WriteToStreamAsync(_stream, cancellationToken).ConfigureAwait(false);
                _bytesCommitted += _streamBuffer.WrittenCount;
                _streamBuffer.Clear();
            }

            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Resets the internal state so the writer can be re-used with the same output.</summary>
    public void Reset()
    {
        ThrowIfDisposed();
        DiscardPending();
        _streamBuffer?.Clear();
        ResetState();
    }

    /// <summary>Resets the writer to write to a new stream.</summary>
    public void Reset(Stream utf8Xml)
    {
        ThrowIfDisposed();
        _stream = utf8Xml ?? throw new ArgumentNullException(nameof(utf8Xml));
        DiscardPending();
        if (_streamBuffer is null)
        {
            _streamBuffer = new PooledByteBufferWriter();
        }
        else
        {
            _streamBuffer.Clear();
        }

        _output = _streamBuffer;
        ResetState();
    }

    /// <summary>Resets the writer to write to a new <see cref="IBufferWriter{T}"/>.</summary>
    public void Reset(IBufferWriter<byte> bufferWriter)
    {
        ThrowIfDisposed();
        _output = bufferWriter ?? throw new ArgumentNullException(nameof(bufferWriter));
        DiscardPending();
        LinkStreamingOutput(bufferWriter);
        _stream = null;
        _streamBuffer?.Dispose();
        _streamBuffer = null;
        ResetState();
    }

    private void ResetState()
    {
        _bytesCommitted = 0;
        _nameBufferUsed = 0;
        _depth = 0;
        _inStartTag = false;
        _anythingWritten = false;
        _rootWritten = false;
        _rootClosed = false;
        _documentTypeWritten = false;
        _namespaceScopes?.Clear();
        _presetsDeclared = false;
        _suppressPresetDefault = false;
        _writingDeclaration = false;
        ClearSegment();
    }

    private void InitializeNamespaceOptions()
    {
        _omitNamespaces = _options.NamespaceHandling == XmlNamespaceHandling.Omit;
        KeyValuePair<string, string>[]? presets = _omitNamespaces ? null : _options.Namespaces?.ToDeclarations();
        _presetNamespaces = presets is not null && presets.Length > 0 ? presets : null;
    }

    /// <summary>Flushes pending output and releases resources. Open elements are not closed automatically.</summary>
    public void Dispose()
    {
        if (_output is null)
        {
            return;
        }

        Flush();
        _streamBuffer?.Dispose();
        _streamBuffer = null;
        _output = null;
        _stream = null;
    }

    /// <summary>Asynchronously flushes pending output and releases resources.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_output is null)
        {
            return;
        }

        await FlushAsync().ConfigureAwait(false);
        _streamBuffer?.Dispose();
        _streamBuffer = null;
        _output = null;
        _stream = null;
    }

    private void ThrowIfDisposed()
    {
        if (_output is null)
        {
            throw new ObjectDisposedException(nameof(Utf8XmlWriter));
        }
    }

    // ------------------------------------------------------------------ low level output

    /// <summary>At least <paramref name="sizeHint"/> bytes of the output buffer, after the pending bytes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Span<byte> GetSpan(int sizeHint)
    {
        if (_capacity - _pending < sizeHint)
        {
            Grow(sizeHint);
        }

        return _array is not null
            ? new Span<byte>(_array, _arrayOffset + _pending, _capacity - _pending)
            : _memory.Span.Slice(_pending);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Advance(int count) => _pending += count;

    /// <summary>Commits the pending bytes and takes a new buffer of at least <paramref name="sizeHint"/> bytes from the output.</summary>
    private void Grow(int sizeHint)
    {
        ThrowIfDisposed();
        CommitPending();
        Memory<byte> memory = _output!.GetMemory(Math.Max(sizeHint, DefaultGrowthSize));
        if (memory.Length < sizeHint)
        {
            throw new InvalidOperationException($"The IBufferWriter<byte> returned a buffer of {memory.Length} bytes; at least {sizeHint} were requested.");
        }

        _memory = memory;
        _capacity = memory.Length;
        if (MemoryMarshal.TryGetArray<byte>(memory, out ArraySegment<byte> segment))
        {
            _array = segment.Array;
            _arrayOffset = segment.Offset;
        }
    }

    /// <summary>
    /// Commits the pending bytes to the output (one <see cref="IBufferWriter{T}.Advance"/>) and releases the buffer, which
    /// the output may reuse. The serializer's streaming output calls this before it sends its data on.
    /// </summary>
    internal void CommitPending()
    {
        if (_pending > 0)
        {
            _output!.Advance(_pending);
            if (_streamBuffer is null)
            {
                _bytesCommitted += _pending;
            }
        }

        DiscardPending();
    }

    /// <summary>Drops the buffer and its pending bytes (Reset, as Utf8JsonWriter.Reset).</summary>
    private void DiscardPending()
    {
        _pending = 0;
        _capacity = 0;
        _memory = default;
        _array = null;
        _arrayOffset = 0;
    }

    /// <summary>The serializer's streaming output counts this writer's pending bytes and commits them before each flush.</summary>
    private void LinkStreamingOutput(IBufferWriter<byte> output)
    {
        if (output is Serialization.XmlStreamingOutput streaming)
        {
            streaming.Writer = this;
        }
    }

    private void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        Span<byte> span = GetSpan(bytes.Length);
        bytes.CopyTo(span);
        Advance(bytes.Length);
    }

    private void WriteByte(byte b)
    {
        Span<byte> span = GetSpan(1);
        span[0] = b;
        Advance(1);
    }

    private void WriteNewLineAndIndent(int level)
    {
        string newLine = _options.NewLine;
        int indent = level * _options.IndentSize;
        Span<byte> span = GetSpan(newLine.Length + indent);
        int i = 0;
        foreach (char c in newLine)
        {
            span[i++] = (byte)c;
        }

        byte indentByte = (byte)_options.IndentCharacter;
        for (int j = 0; j < indent; j++)
        {
            span[i++] = indentByte;
        }

        Advance(i);
    }

    // ------------------------------------------------------------------ element stack

    private void PushName(ReadOnlySpan<byte> name)
    {
        if (_depth == _nameOffsets.Length)
        {
            Array.Resize(ref _nameOffsets, _depth * 2);
            Array.Resize(ref _elementFlags, _depth * 2);
        }

        if (_depth == _elementNamespaces.Length)
        {
            Array.Resize(ref _elementNamespaces, _depth * 2);
        }

        if (_nameBufferUsed + name.Length > _nameBuffer.Length)
        {
            Array.Resize(ref _nameBuffer, Math.Max(_nameBuffer.Length * 2, _nameBufferUsed + name.Length));
        }

        _nameOffsets[_depth] = _nameBufferUsed;
        _elementFlags[_depth] = _depth > 0 ? (byte)(_elementFlags[_depth - 1] & FlagPreserveSpace) : (byte)0;
        _elementNamespaces[_depth] = null;
        name.CopyTo(_nameBuffer.AsSpan(_nameBufferUsed));
        _nameBufferUsed += name.Length;
        _depth++;
    }

    /// <summary>Closes a pending start tag with '&gt;' so that content can follow.</summary>
    private void CloseStartTag()
    {
        if (_inStartTag)
        {
            WriteByte(XmlConstants.GreaterThan);
            _inStartTag = false;
            _elementFlags[_depth - 1] |= FlagHasContent;
        }
    }

    /// <summary>Prepares for writing child markup (element, comment, PI) at the current position.</summary>
    private void BeginChildMarkup()
    {
        ThrowIfInSegment();
        CloseStartTag();
        bool parentHasText = false;
        if (_depth > 0)
        {
            parentHasText = (_elementFlags[_depth - 1] & NoIndentFlags) != 0;
            _elementFlags[_depth - 1] |= FlagHasChildMarkup | FlagHasContent;
        }

        if (_options.Indented && _anythingWritten && !parentHasText)
        {
            WriteNewLineAndIndent(_depth);
        }

        _anythingWritten = true;
    }

    private void BeginText()
    {
        ThrowIfInSegment();
        BeginTextCore();
    }

    private void BeginTextCore()
    {
        if (!_options.SkipValidation && _depth == 0)
        {
            throw new InvalidOperationException("Cannot write text content outside of the root element.");
        }

        CloseStartTag();
        if (_depth > 0)
        {
            _elementFlags[_depth - 1] |= FlagHasText | FlagHasContent;
        }

        _anythingWritten = true;
    }

    // ------------------------------------------------------------------ declaration

    /// <summary>Writes the XML declaration <c>&lt;?xml version="1.0" encoding="utf-8"?&gt;</c>. Must be the first thing written.</summary>
    public void WriteXmlDeclaration(bool? standalone = null) => WriteXmlDeclaration("utf-8", standalone);

    /// <summary>
    /// Writes the XML declaration with an explicit encoding name (or none when <paramref name="encoding"/> is null).
    /// Use this when the UTF-8 output is transcoded to another encoding afterwards (e.g. written to a <c>TextWriter</c>).
    /// </summary>
    public void WriteXmlDeclaration(string? encoding, bool? standalone)
    {
        ThrowIfInSegment();
        if (!_options.SkipValidation && _anythingWritten)
        {
            throw new InvalidOperationException("The XML declaration must be written before anything else.");
        }

        if (encoding is not null && !IsEncodingName(encoding))
        {
            throw new ArgumentException($"'{encoding}' is not a valid encoding name.", nameof(encoding));
        }

        WriteBytes(DeclarationVersionBytes);
        if (encoding is not null)
        {
            WriteBytes(EncodingPrefixBytes);
            WriteBytes(Utf8Util.GetBytes(encoding));
            WriteByte(XmlConstants.Quote);
        }

        if (standalone.HasValue)
        {
            WriteBytes(standalone.Value ? StandaloneYes : StandaloneNo);
        }

        WriteBytes(XmlConstants.PIEnd);
        _anythingWritten = true;
    }

    private static ReadOnlySpan<byte> DeclarationVersionBytes => new byte[]
    {
        (byte)'<', (byte)'?', (byte)'x', (byte)'m', (byte)'l', (byte)' ', (byte)'v', (byte)'e', (byte)'r', (byte)'s', (byte)'i', (byte)'o', (byte)'n',
        (byte)'=', (byte)'"', (byte)'1', (byte)'.', (byte)'0', (byte)'"',
    };

    private static ReadOnlySpan<byte> EncodingPrefixBytes => new byte[]
    {
        (byte)' ', (byte)'e', (byte)'n', (byte)'c', (byte)'o', (byte)'d', (byte)'i', (byte)'n', (byte)'g', (byte)'=', (byte)'"',
    };

    private static bool IsEncodingName(string value)
    {
        if (value.Length == 0 || !char.IsLetter(value[0]))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!(c < 0x80 && (char.IsLetterOrDigit(c) || c is '.' or '_' or '-')))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Writes a document type declaration <c>&lt;!DOCTYPE name PUBLIC "publicId" "systemId" [internalSubset]&gt;</c>.
    /// It must come before the root element. The internal subset is written verbatim.
    /// </summary>
    public void WriteDocumentType(string name, string? publicId, string? systemId, string? internalSubset)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!_options.SkipValidation)
        {
            if (_rootWritten)
            {
                throw new InvalidOperationException("The DOCTYPE declaration must be written before the root element.");
            }

            if (_documentTypeWritten)
            {
                throw new InvalidOperationException("A document can contain only one DOCTYPE declaration.");
            }

            if (!XmlCharacters.IsValidQualifiedName(name))
            {
                throw new ArgumentException($"'{name}' is not a valid XML name.", nameof(name));
            }

            if (publicId is not null && systemId is null)
            {
                throw new ArgumentException("A public identifier requires a system identifier.", nameof(systemId));
            }
        }

        var sb = new StringBuilder("<!DOCTYPE ").Append(name);
        if (publicId is not null)
        {
            sb.Append(" PUBLIC ").Append(QuoteLiteral(publicId)).Append(' ').Append(QuoteLiteral(systemId!));
        }
        else if (systemId is not null)
        {
            sb.Append(" SYSTEM ").Append(QuoteLiteral(systemId));
        }

        if (internalSubset is not null)
        {
            sb.Append(" [").Append(internalSubset).Append(']');
        }

        sb.Append('>');
        BeginChildMarkup();
        WriteBytes(Utf8Util.GetBytes(sb.ToString()));
        _documentTypeWritten = true;
    }

    private static string QuoteLiteral(string value)
    {
        if (value.IndexOf('"') < 0)
        {
            return "\"" + value + "\"";
        }

        if (value.IndexOf('\'') < 0)
        {
            return "'" + value + "'";
        }

        throw new ArgumentException("A DOCTYPE literal cannot contain both quote characters.");
    }

    private static ReadOnlySpan<byte> StandaloneYes => " standalone=\"yes\""u8;
    private static ReadOnlySpan<byte> StandaloneNo => " standalone=\"no\""u8;

    // ------------------------------------------------------------------ elements

    /// <summary>Writes the start of an element (<c>&lt;name</c>). Attributes may follow.</summary>
    public void WriteStartElement(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        WriteStartElement(name.AsSpan());
    }

    /// <summary>Writes the start of an element (<c>&lt;name</c>). Attributes may follow.</summary>
    public void WriteStartElement(ReadOnlySpan<char> name)
    {
        byte[]? rented = null;
        int max = Utf8Util.MaxByteCount(name.Length);
        Span<byte> utf8 = max <= XmlConstants.StackallocByteThreshold
            ? stackalloc byte[XmlConstants.StackallocByteThreshold]
            : (rented = ArrayPool<byte>.Shared.Rent(max));
        try
        {
            int len = Utf8Util.GetBytes(name, utf8);
            WriteStartElement(utf8.Slice(0, len));
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Writes the start of an element using a pre-validated name.</summary>
    public void WriteStartElement(XmlEncodedName name) => WriteStartElementCore(name.EncodedUtf8Bytes);

    /// <summary>Writes the start of an element (<c>&lt;name</c>) given its UTF-8 name.</summary>
    public void WriteStartElement(ReadOnlySpan<byte> utf8Name)
    {
        if (!_options.SkipValidation && !XmlCharacters.IsValidQualifiedName(utf8Name))
        {
            throw new ArgumentException($"'{Utf8Util.GetString(utf8Name)}' is not a valid XML element name.", nameof(utf8Name));
        }

        WriteStartElementCore(utf8Name);
    }

    /// <summary>
    /// Writes the start of an element in a namespace. A namespace declaration is emitted when
    /// <paramref name="namespaceUri"/> is not null and the prefix is not already bound to it.
    /// </summary>
    public void WriteStartElement(string? prefix, string localName, string? namespaceUri)
    {
        string qualified = string.IsNullOrEmpty(prefix) ? localName : prefix + ":" + localName;
        WriteStartElement(qualified);
        if (namespaceUri is not null)
        {
            WriteNamespaceDeclaration(prefix, namespaceUri);
        }
    }

    /// <summary>
    /// Writes the start of an element in <paramref name="namespaceUri"/>, choosing the prefix automatically:
    /// a prefix from <see cref="XmlWriterOptions.Namespaces"/> first, then the default namespace or a prefix already in
    /// scope, otherwise a default namespace declaration (<c>xmlns="..."</c>) is emitted.
    /// A null <paramref name="namespaceUri"/> places the element in its parent's namespace.
    /// </summary>
    public void WriteStartElement(string localName, string? namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(localName);

        byte[] utf8 = Utf8Util.GetBytes(localName);
        if (!_options.SkipValidation && !XmlCharacters.IsValidQualifiedName(utf8))
        {
            throw new ArgumentException($"'{localName}' is not a valid XML element name.", nameof(localName));
        }

        WriteStartElementNs(utf8, namespaceUri);
    }

    /// <inheritdoc cref="WriteStartElement(string, string?)"/>
    public void WriteStartElement(XmlEncodedName localName, string? namespaceUri)
    {
        // The common case, decided without the general prefix choice below (same result): an unprefixed name in no
        // namespace, with no preset prefixes and no namespace declared anywhere in scope.
        if (!localName.HasPrefix && _presetNamespaces is null && !_omitNamespaces && _namespaceScopes is not { Count: > 0 })
        {
            string target = namespaceUri ?? GetCurrentNamespace();
            if (target.Length == 0)
            {
                WriteStartElementCore(localName.EncodedUtf8Bytes);
                SetCurrentElementNamespace(target);
                return;
            }
        }

        WriteStartElementNs(localName.EncodedUtf8Bytes, namespaceUri);
    }

    private void WriteStartElementNs(ReadOnlySpan<byte> utf8LocalName, string? namespaceUri)
    {
        int colon = utf8LocalName.IndexOf((byte)':');
        if (colon >= 0)
        {
            // An explicit prefix: write it as given and bind it to the namespace when needed.
            WriteStartElementCore(utf8LocalName);
            if (namespaceUri is not null)
            {
                WriteNamespaceDeclaration(Utf8Util.GetString(utf8LocalName.Slice(0, colon)), namespaceUri);
            }

            SetCurrentElementNamespace(namespaceUri);
            return;
        }

        string target = namespaceUri ?? GetCurrentNamespace();
        if (_omitNamespaces)
        {
            WriteStartElementCore(utf8LocalName);
            SetCurrentElementNamespace(target);
            return;
        }

        bool presetsPending = _presetNamespaces is not null && !_presetsDeclared;
        string? presetDefault = presetsPending ? FindPreset(string.Empty) : null;
        string currentDefault = presetDefault ?? LookupNamespace(string.Empty)!;
        string prefix = string.Empty;
        bool declare = false;
        bool suppressPresetDefault = false;

        string? presetPrefix = FindPresetPrefix(target);
        if (target.Length != 0 && !string.IsNullOrEmpty(presetPrefix))
        {
            prefix = presetPrefix!;
            declare = !presetsPending && LookupNamespace(prefix) != target;
        }
        else if (currentDefault == target)
        {
            // Already the default namespace (or no namespace with no default declared).
        }
        else if (target.Length != 0 && LookupPrefix(target) is string inScope && (!presetsPending || FindPreset(inScope) is null))
        {
            prefix = inScope;
        }
        else
        {
            // Declare the default namespace on this element; a conflicting preset default yields to it.
            declare = true;
            suppressPresetDefault = presetDefault is not null;
        }

        _suppressPresetDefault = suppressPresetDefault;
        if (prefix.Length == 0)
        {
            WriteStartElementCore(utf8LocalName);
        }
        else
        {
            int length = Utf8Util.MaxByteCount(prefix.Length) + 1 + utf8LocalName.Length;
            byte[]? rented = null;
            Span<byte> qualified = length <= XmlConstants.StackallocByteThreshold
                ? stackalloc byte[XmlConstants.StackallocByteThreshold]
                : (rented = ArrayPool<byte>.Shared.Rent(length));
            try
            {
                int written = Utf8Util.GetBytes(prefix.AsSpan(), qualified);
                qualified[written++] = (byte)':';
                utf8LocalName.CopyTo(qualified.Slice(written));
                WriteStartElementCore(qualified.Slice(0, written + utf8LocalName.Length));
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }
        }

        _suppressPresetDefault = false;
        if (declare)
        {
            WriteNamespaceDeclaration(prefix, target);
        }

        SetCurrentElementNamespace(target);
    }

    private void SetCurrentElementNamespace(string? ns)
    {
        if (_depth > 0)
        {
            _elementNamespaces[_depth - 1] = ns;
        }
    }

    /// <summary>
    /// The namespace of the current (innermost open) element, or the default namespace at the top level. Lets a converter
    /// see the namespace of the element its caller started (XmlNext.Text.Xml.Soap reads the SOAP version from it).
    /// </summary>
    internal string CurrentNamespace => GetCurrentNamespace();

    /// <summary>The namespace of the current (innermost open) element, or of the default namespace at the top level.</summary>
    private string GetCurrentNamespace()
    {
        if (_depth == 0)
        {
            return LookupNamespace(string.Empty)!;
        }

        string? ns = _elementNamespaces[_depth - 1];
        if (ns is null)
        {
            // Written by name: resolve its prefix against the declarations in scope.
            int start = _nameOffsets[_depth - 1];
            ReadOnlySpan<byte> name = _nameBuffer.AsSpan(start, _nameBufferUsed - start);
            int colon = name.IndexOf((byte)':');
            string prefix = colon < 0 ? string.Empty : Utf8Util.GetString(name.Slice(0, colon));
            ns = LookupNamespace(prefix) ?? string.Empty;
            _elementNamespaces[_depth - 1] = ns;
        }

        return ns;
    }

    private void DeclarePresetNamespaces()
    {
        _presetsDeclared = true;
        foreach (KeyValuePair<string, string> preset in _presetNamespaces!)
        {
            if (preset.Key.Length == 0 && _suppressPresetDefault)
            {
                continue;
            }

            WriteNamespaceDeclaration(preset.Key, preset.Value);
        }
    }

    private string? FindPreset(string prefix)
    {
        if (_presetNamespaces is not null)
        {
            foreach (KeyValuePair<string, string> preset in _presetNamespaces)
            {
                if (preset.Key == prefix)
                {
                    return preset.Value;
                }
            }
        }

        return null;
    }

    private string? FindPresetPrefix(string namespaceUri)
    {
        if (_presetNamespaces is not null)
        {
            foreach (KeyValuePair<string, string> preset in _presetNamespaces)
            {
                if (preset.Value == namespaceUri)
                {
                    return preset.Key;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Uses <paramref name="namespaces"/> as the preset prefixes when the writer has none; they are declared on the next
    /// element. Lets <c>XmlSerializerOptions.Namespaces</c> apply to a caller-supplied writer.
    /// </summary>
    internal void ApplyPresetNamespaces(XmlNamespaceList? namespaces)
    {
        if (namespaces is null || _omitNamespaces || _presetNamespaces is not null || _inStartTag)
        {
            return;
        }

        KeyValuePair<string, string>[] presets = namespaces.ToDeclarations();
        if (presets.Length > 0)
        {
            _presetNamespaces = presets;
            _presetsDeclared = false;
        }
    }

    private static bool IsSchemaNamespace(string namespaceUri) =>
        namespaceUri == XmlConstants.XsiNamespace || namespaceUri == XmlConstants.XsdNamespace;

    private void WriteStartElementCore(ReadOnlySpan<byte> utf8Name)
    {
        if (!_options.SkipValidation && _rootClosed)
        {
            throw new InvalidOperationException("Cannot write a second root element.");
        }

        if (_depth >= _options.EffectiveMaxDepth)
        {
            throw new InvalidOperationException($"The maximum configured depth of {_options.EffectiveMaxDepth} has been exceeded.");
        }

        if (_omitNamespaces)
        {
            int colon = utf8Name.IndexOf((byte)':');
            if (colon >= 0)
            {
                utf8Name = utf8Name.Slice(colon + 1);
            }
        }

        BeginChildMarkup();

        Span<byte> span = GetSpan(utf8Name.Length + 1);
        span[0] = XmlConstants.LessThan;
        utf8Name.CopyTo(span.Slice(1));
        Advance(utf8Name.Length + 1);

        PushName(utf8Name);
        _inStartTag = true;
        _rootWritten = true;

        if (_presetNamespaces is not null && !_presetsDeclared)
        {
            DeclarePresetNamespaces();
        }
    }

    /// <summary>
    /// Declares a namespace on the current start tag (<c>xmlns:prefix="uri"</c>, or <c>xmlns="uri"</c> when prefix is null/empty),
    /// unless the same binding is already in scope.
    /// </summary>
    public void WriteNamespaceDeclaration(string? prefix, string namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(namespaceUri);

        prefix ??= string.Empty;
        if (_omitNamespaces && (prefix.Length == 0 || !IsSchemaNamespace(namespaceUri)))
        {
            return; // XmlNamespaceHandling.Omit: only xsi / xsd survive
        }

        if (IsNamespaceInScope(prefix, namespaceUri))
        {
            return;
        }

        _writingDeclaration = true;
        try
        {
            WriteAttributeString(prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix, namespaceUri);
        }
        finally
        {
            _writingDeclaration = false;
        }

        (_namespaceScopes ??= new List<NamespaceScopeEntry>()).Add(new NamespaceScopeEntry { Prefix = prefix, Uri = namespaceUri, Depth = _depth });
    }

    private bool IsNamespaceInScope(string prefix, string uri)
    {
        if (_namespaceScopes is not null)
        {
            for (int i = _namespaceScopes.Count - 1; i >= 0; i--)
            {
                NamespaceScopeEntry entry = _namespaceScopes[i];
                if (entry.Prefix == prefix)
                {
                    if (entry.Uri == uri)
                    {
                        return true;
                    }

                    if (_inStartTag && entry.Depth == _depth)
                    {
                        throw new InvalidOperationException(prefix.Length == 0
                            ? $"The default namespace is already declared as '{entry.Uri}' on this element."
                            : $"The prefix '{prefix}' is already bound to '{entry.Uri}' on this element.");
                    }

                    return false;
                }
            }
        }

        // With no declaration in scope the default namespace is "no namespace".
        return prefix.Length == 0 && uri.Length == 0;
    }

    /// <summary>
    /// Returns the namespace bound to <paramref name="prefix"/> by declarations written through this writer
    /// (empty prefix = default namespace), or null when the prefix is not declared.
    /// </summary>
    public string? LookupNamespace(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        if (_namespaceScopes is not null)
        {
            for (int i = _namespaceScopes.Count - 1; i >= 0; i--)
            {
                if (_namespaceScopes[i].Prefix == prefix)
                {
                    return _namespaceScopes[i].Uri;
                }
            }
        }

        return prefix.Length == 0 ? string.Empty : null;
    }

    /// <summary>Returns a non-empty prefix currently bound to <paramref name="namespaceUri"/>, or null.</summary>
    public string? LookupPrefix(string namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(namespaceUri);

        if (namespaceUri == XmlConstants.XmlNamespace)
        {
            return "xml";
        }

        if (_namespaceScopes is not null)
        {
            var shadowed = new HashSet<string>(StringComparer.Ordinal);
            for (int i = _namespaceScopes.Count - 1; i >= 0; i--)
            {
                NamespaceScopeEntry entry = _namespaceScopes[i];
                if (entry.Prefix.Length > 0 && entry.Uri == namespaceUri && !shadowed.Contains(entry.Prefix))
                {
                    return entry.Prefix;
                }

                shadowed.Add(entry.Prefix);
            }
        }

        return null;
    }

    /// <summary>
    /// Returns a prefix bound to <paramref name="namespaceUri"/>, declaring it on the current start tag when needed.
    /// Order of preference: the prefix from <see cref="XmlWriterOptions.Namespaces"/>, a prefix already in scope,
    /// <paramref name="preferredPrefix"/>, then a generated <c>q1</c>, <c>q2</c>, ... Returns null when namespaces are
    /// omitted (<see cref="XmlNamespaceHandling.Omit"/>), meaning the name is written without a prefix.
    /// </summary>
    internal string? GetOrDeclarePrefix(string namespaceUri, string? preferredPrefix = null)
    {
        string? prefix = ChoosePrefix(namespaceUri, preferredPrefix, out bool declare);
        if (declare)
        {
            WriteNamespaceDeclaration(prefix, namespaceUri);
        }

        return prefix;
    }

    /// <summary>
    /// Like <see cref="GetOrDeclarePrefix"/> but only chooses the prefix; when <paramref name="declare"/> is true the
    /// caller must call <see cref="WriteNamespaceDeclaration"/> (lets an attribute be written before its declaration).
    /// </summary>
    internal string? ChoosePrefix(string namespaceUri, string? preferredPrefix, out bool declare)
    {
        declare = false;
        if (namespaceUri == XmlConstants.XmlNamespace)
        {
            return "xml";
        }

        if (_omitNamespaces && !IsSchemaNamespace(namespaceUri))
        {
            return null;
        }

        string? preset = FindPresetPrefix(namespaceUri);
        if (!string.IsNullOrEmpty(preset) && (LookupNamespace(preset!) == namespaceUri || !IsDeclaredOnCurrentElement(preset!)))
        {
            declare = LookupNamespace(preset!) != namespaceUri;
            return preset;
        }

        string? existing = LookupPrefix(namespaceUri);
        if (existing is not null)
        {
            return existing;
        }

        declare = true;
        if (!string.IsNullOrEmpty(preferredPrefix) && !IsDeclaredOnCurrentElement(preferredPrefix!))
        {
            return preferredPrefix;
        }

        int n = 1;
        string prefix;
        do
        {
            prefix = "q" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            n++;
        }
        while (LookupNamespace(prefix) is not null);

        return prefix;
    }

    private bool IsDeclaredOnCurrentElement(string prefix)
    {
        if (_namespaceScopes is not null)
        {
            for (int i = _namespaceScopes.Count - 1; i >= 0 && _namespaceScopes[i].Depth == _depth; i--)
            {
                if (_namespaceScopes[i].Prefix == prefix)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Writes the end of the current element: <c>&lt;/name&gt;</c>, or <c> /&gt;</c> when it has no content.</summary>
    public void WriteEndElement()
    {
        ThrowIfDisposed();
        ThrowIfInSegment();
        if (_depth == 0)
        {
            throw new InvalidOperationException("There is no open element to close.");
        }

        int index = _depth - 1;
        int nameStart = _nameOffsets[index];
        int nameLength = _nameBufferUsed - nameStart;
        byte flags = _elementFlags[index];

        if (_inStartTag)
        {
            WriteBytes(EmptyElementEnd);
            _inStartTag = false;
        }
        else
        {
            if (_options.Indented && (flags & FlagHasChildMarkup) != 0 && (flags & NoIndentFlags) == 0)
            {
                WriteNewLineAndIndent(index);
            }

            Span<byte> span = GetSpan(nameLength + 3);
            span[0] = XmlConstants.LessThan;
            span[1] = XmlConstants.Slash;
            _nameBuffer.AsSpan(nameStart, nameLength).CopyTo(span.Slice(2));
            span[nameLength + 2] = XmlConstants.GreaterThan;
            Advance(nameLength + 3);
        }

        _nameBufferUsed = nameStart;
        _depth--;
        if (_depth == 0)
        {
            _rootClosed = true;
        }

        if (_namespaceScopes is not null)
        {
            for (int i = _namespaceScopes.Count - 1; i >= 0 && _namespaceScopes[i].Depth > _depth; i--)
            {
                _namespaceScopes.RemoveAt(i);
            }
        }
    }

    private static ReadOnlySpan<byte> XmlSpaceName => "xml:space"u8;
    private static ReadOnlySpan<byte> PreserveValue => "preserve"u8;

    private static ReadOnlySpan<byte> EmptyElementEnd => " />"u8;

    // ------------------------------------------------------------------ attributes (core)

    private void ThrowIfNotInStartTag()
    {
        if (!_inStartTag)
        {
            throw new InvalidOperationException("Attributes can only be written directly after WriteStartElement and before any content.");
        }
    }

    private void ValidateAttributeName(ReadOnlySpan<byte> utf8Name)
    {
        if (!_options.SkipValidation && !XmlCharacters.IsValidQualifiedName(utf8Name))
        {
            throw new ArgumentException($"'{Utf8Util.GetString(utf8Name)}' is not a valid XML attribute name.");
        }
    }

    /// <summary>Writes <c> name="value"</c>, escaping <paramref name="utf8Value"/> when <paramref name="escape"/> is true.</summary>
    private void WriteAttributeCore(ReadOnlySpan<byte> utf8Name, ReadOnlySpan<byte> utf8Value, bool escape)
    {
        ThrowIfInSegment();
        ThrowIfNotInStartTag();
        if (!_writingDeclaration && utf8Name.Length >= 5 && utf8Name.Slice(0, 5).SequenceEqual(XmlnsBytes) &&
            (utf8Name.Length == 5 || utf8Name[5] == (byte)':'))
        {
            // A namespace declaration written as a plain attribute (e.g. by XmlDocument.WriteTo): track it so prefix
            // lookups see it. With presets or Omit it goes through WriteNamespaceDeclaration (de-duplicated / filtered).
            string declaredPrefix = utf8Name.Length == 5 ? string.Empty : Utf8Util.GetString(utf8Name.Slice(6));
            string declaredUri = Utf8Util.GetString(utf8Value);
            if (_omitNamespaces || _presetNamespaces is not null)
            {
                WriteNamespaceDeclaration(declaredPrefix, declaredUri);
                return;
            }

            (_namespaceScopes ??= new List<NamespaceScopeEntry>()).Add(new NamespaceScopeEntry { Prefix = declaredPrefix, Uri = declaredUri, Depth = _depth });
        }

        if (_omitNamespaces && !_writingDeclaration && !FilterAttributeForOmit(ref utf8Name, utf8Value))
        {
            return;
        }

        if (utf8Name.Length == 9 && utf8Name.SequenceEqual(XmlSpaceName))
        {
            if (utf8Value.SequenceEqual(PreserveValue))
            {
                _elementFlags[_depth - 1] |= FlagPreserveSpace;
            }
            else
            {
                _elementFlags[_depth - 1] &= unchecked((byte)~FlagPreserveSpace);
            }
        }

        int valueMax = escape ? checked(utf8Value.Length * XmlEscaping.MaxExpansionFactor) : utf8Value.Length;
        Span<byte> span = GetSpan(utf8Name.Length + valueMax + 4);
        int i = 0;
        span[i++] = XmlConstants.Space;
        utf8Name.CopyTo(span.Slice(i));
        i += utf8Name.Length;
        span[i++] = XmlConstants.Equal;
        span[i++] = XmlConstants.Quote;
        if (escape)
        {
            i += XmlEscaping.Escape(utf8Value, span.Slice(i), isAttribute: true);
        }
        else
        {
            utf8Value.CopyTo(span.Slice(i));
            i += utf8Value.Length;
        }

        span[i++] = XmlConstants.Quote;
        Advance(i);
    }

    private static ReadOnlySpan<byte> XmlnsBytes => "xmlns"u8;

    /// <summary>
    /// <see cref="XmlNamespaceHandling.Omit"/>: drops raw <c>xmlns</c> attributes (except xsi / xsd bindings) and strips
    /// prefixes from attribute names, keeping <c>xml:</c> and xsi / xsd prefixed attributes. Returns false to drop the attribute.
    /// </summary>
    private bool FilterAttributeForOmit(ref ReadOnlySpan<byte> utf8Name, ReadOnlySpan<byte> utf8Value)
    {
        int colon = utf8Name.IndexOf((byte)':');
        ReadOnlySpan<byte> prefix = colon < 0 ? utf8Name : utf8Name.Slice(0, colon);
        if (prefix.SequenceEqual(XmlnsBytes))
        {
            if (colon < 0)
            {
                return false;
            }

            string uri = Utf8Util.GetString(utf8Value);
            return IsSchemaNamespace(uri);
        }

        if (colon < 0 || (colon == 3 && prefix.SequenceEqual(XmlSpaceName.Slice(0, 3))))
        {
            return true;
        }

        // Keep xsi / xsd attributes: prefix bound to a schema namespace, or the conventional xsi / xsd prefix whose
        // declaration follows the attribute (as the serializer writes xsi:nil before xmlns:xsi).
        string prefixText = Utf8Util.GetString(prefix);
        string? ns = LookupNamespace(prefixText);
        bool keep = ns is not null ? IsSchemaNamespace(ns) : (prefixText is "xsi" or "xsd");
        if (!keep)
        {
            utf8Name = utf8Name.Slice(colon + 1);
        }

        return true;
    }

    private void WriteAttributeCore(ReadOnlySpan<byte> utf8Name, ReadOnlySpan<char> value)
    {
        byte[]? rented = null;
        int max = Utf8Util.MaxByteCount(value.Length);
        Span<byte> utf8 = max <= XmlConstants.StackallocByteThreshold
            ? stackalloc byte[XmlConstants.StackallocByteThreshold]
            : (rented = ArrayPool<byte>.Shared.Rent(max));
        try
        {
            int len = Utf8Util.GetBytes(value, utf8);
            WriteAttributeCore(utf8Name, utf8.Slice(0, len), escape: true);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Writes an attribute whose name is given as a string: the name is transcoded to UTF-8 (and validated when <paramref name="validate"/> is set).</summary>
    private void WithUtf8Name(string name, ReadOnlySpan<char> value, bool validate)
    {
        ArgumentNullException.ThrowIfNull(name);

        byte[]? rented = null;
        int max = Utf8Util.MaxByteCount(name.Length);
        Span<byte> utf8 = max <= XmlConstants.StackallocByteThreshold
            ? stackalloc byte[XmlConstants.StackallocByteThreshold]
            : (rented = ArrayPool<byte>.Shared.Rent(max));
        try
        {
            int len = Utf8Util.GetBytes(name.AsSpan(), utf8);
            ReadOnlySpan<byte> utf8Name = utf8.Slice(0, len);
            if (validate)
            {
                ValidateAttributeName(utf8Name);
            }

            WriteAttributeCore(utf8Name, value);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private void WriteAttributeUnescaped(string name, ReadOnlySpan<byte> formattedValue)
    {
        ArgumentNullException.ThrowIfNull(name);

        byte[]? rented = null;
        int max = Utf8Util.MaxByteCount(name.Length);
        Span<byte> utf8 = max <= XmlConstants.StackallocByteThreshold
            ? stackalloc byte[XmlConstants.StackallocByteThreshold]
            : (rented = ArrayPool<byte>.Shared.Rent(max));
        try
        {
            int len = Utf8Util.GetBytes(name.AsSpan(), utf8);
            ReadOnlySpan<byte> utf8Name = utf8.Slice(0, len);
            ValidateAttributeName(utf8Name);
            WriteAttributeCore(utf8Name, formattedValue, escape: false);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    // ------------------------------------------------------------------ attributes (string values)

    /// <summary>Writes an attribute with a string value (escaped as needed).</summary>
    public void WriteAttributeString(string name, string? value) => WithUtf8Name(name, (value ?? string.Empty).AsSpan(), validate: true);

    /// <summary>Writes an attribute with a string value (escaped as needed).</summary>
    public void WriteAttributeString(string name, ReadOnlySpan<char> value) => WithUtf8Name(name, value, validate: true);

    /// <summary>Writes an attribute with a UTF-8 value (escaped as needed).</summary>
    public void WriteAttributeString(string name, ReadOnlySpan<byte> utf8Value)
    {
        byte[] utf8Name = Utf8Util.GetBytes(name ?? throw new ArgumentNullException(nameof(name)));
        ValidateAttributeName(utf8Name);
        WriteAttributeCore(utf8Name, utf8Value, escape: true);
    }

    /// <summary>Writes an attribute with a string value (escaped as needed).</summary>
    public void WriteAttributeString(ReadOnlySpan<byte> utf8Name, string? value)
    {
        ValidateAttributeName(utf8Name);
        WriteAttributeCore(utf8Name, (value ?? string.Empty).AsSpan());
    }

    /// <summary>Writes an attribute with a string value (escaped as needed).</summary>
    public void WriteAttributeString(ReadOnlySpan<byte> utf8Name, ReadOnlySpan<char> value)
    {
        ValidateAttributeName(utf8Name);
        WriteAttributeCore(utf8Name, value);
    }

    /// <summary>Writes an attribute with a UTF-8 value (escaped as needed).</summary>
    public void WriteAttributeString(ReadOnlySpan<byte> utf8Name, ReadOnlySpan<byte> utf8Value)
    {
        ValidateAttributeName(utf8Name);
        WriteAttributeCore(utf8Name, utf8Value, escape: true);
    }

    /// <summary>Writes an attribute with a string value (escaped as needed).</summary>
    public void WriteAttributeString(XmlEncodedName name, string? value) => WriteAttributeCore(name.EncodedUtf8Bytes, (value ?? string.Empty).AsSpan());

    /// <summary>Writes an attribute with a string value (escaped as needed).</summary>
    public void WriteAttributeString(XmlEncodedName name, ReadOnlySpan<char> value) => WriteAttributeCore(name.EncodedUtf8Bytes, value);

    /// <summary>Writes an attribute with a UTF-8 value (escaped as needed).</summary>
    public void WriteAttributeString(XmlEncodedName name, ReadOnlySpan<byte> utf8Value) => WriteAttributeCore(name.EncodedUtf8Bytes, utf8Value, escape: true);

    // ------------------------------------------------------------------ text content

    /// <summary>Writes escaped text content.</summary>
    public void WriteStringValue(string? value)
    {
        if (value is null)
        {
            WriteStringValue(ReadOnlySpan<byte>.Empty);
            return;
        }

        WriteStringValue(value.AsSpan());
    }

    /// <summary>Writes escaped text content.</summary>
    public void WriteStringValue(ReadOnlySpan<char> value)
    {
        byte[]? rented = null;
        int max = Utf8Util.MaxByteCount(value.Length);
        Span<byte> utf8 = max <= XmlConstants.StackallocByteThreshold
            ? stackalloc byte[XmlConstants.StackallocByteThreshold]
            : (rented = ArrayPool<byte>.Shared.Rent(max));
        try
        {
            int len = Utf8Util.GetBytes(value, utf8);
            WriteStringValue(utf8.Slice(0, len));
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Writes escaped UTF-8 text content.</summary>
    public void WriteStringValue(ReadOnlySpan<byte> utf8Value)
    {
        if (utf8Value.IsEmpty)
        {
            // No text: the element stays empty and is written <x />, as System.Xml's writers write an empty string.
            ThrowIfInSegment();
            if (!_options.SkipValidation && _depth == 0)
            {
                throw new InvalidOperationException("Cannot write text content outside of the root element.");
            }

            return;
        }

        BeginText();

        if (XmlEscaping.IndexOfByteToEscape(utf8Value, isAttribute: false) < 0)
        {
            WriteBytes(utf8Value);
            return;
        }

        Span<byte> span = GetSpan(checked(utf8Value.Length * XmlEscaping.MaxExpansionFactor));
        int written = XmlEscaping.Escape(utf8Value, span, isAttribute: false);
        Advance(written);
    }

    /// <summary>Writes already formatted text that is known not to need escaping.</summary>
    internal void WriteFormattedValue(ReadOnlySpan<byte> formatted)
    {
        BeginText();
        WriteBytes(formatted);
    }

    /// <summary>Writes an attribute whose value is already formatted and known not to need escaping.</summary>
    internal void WriteAttributeFormatted(XmlEncodedName name, ReadOnlySpan<byte> formatted) =>
        WriteAttributeCore(name.EncodedUtf8Bytes, formatted, escape: false);

    /// <summary>Writes <paramref name="bytes"/> as base64 text content.</summary>
    public void WriteBase64StringValue(ReadOnlySpan<byte> bytes)
    {
        BeginText();
        if (XopSink.Current is { } xop && bytes.Length >= xop.Threshold)
        {
            WriteBytes(xop.Add(bytes)); // MTOM: the value goes to a MIME part, an xop:Include refers to it
            return;
        }

        int max = Base64.GetMaxEncodedToUtf8Length(bytes.Length);
        Span<byte> span = GetSpan(max);
        Base64.EncodeToUtf8(bytes, span, out _, out int written);
        Advance(written);
    }

    /// <summary>Writes a CDATA section. Occurrences of <c>]]&gt;</c> are split across sections.</summary>
    public void WriteCData(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        BeginText();
        byte[] utf8 = Utf8Util.GetBytes(value.Replace("]]>", "]]]]><![CDATA[>"));
        foreach (byte b in utf8)
        {
            if (XmlCharacters.IsInvalidControl(b))
            {
                throw new ArgumentException($"The character U+{b:X4} cannot be represented in an XML 1.0 document.", nameof(value));
            }
        }

        WriteBytes(XmlConstants.CDataStart.Slice(0, 9));
        WriteBytes(utf8);
        WriteBytes(XmlConstants.CDataEnd);
    }

    /// <summary>Writes a comment <c>&lt;!--value--&gt;</c>.</summary>
    public void WriteComment(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Contains("--") || (value.Length > 0 && value[value.Length - 1] == '-'))
        {
            throw new ArgumentException("A comment cannot contain '--' or end with '-'.", nameof(value));
        }

        BeginChildMarkup();
        WriteBytes(XmlConstants.CommentStart);
        WriteBytes(Utf8Util.GetBytes(value));
        WriteBytes(XmlConstants.CommentEnd);
    }

    /// <summary>Writes a processing instruction <c>&lt;?target data?&gt;</c>.</summary>
    public void WriteProcessingInstruction(string target, string? data)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (!XmlCharacters.IsValidQualifiedName(target) || string.Equals(target, "xml", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"'{target}' is not a valid processing instruction target.", nameof(target));
        }

        if (data is not null && data.Contains("?>"))
        {
            throw new ArgumentException("Processing instruction data cannot contain '?>'.", nameof(data));
        }

        BeginChildMarkup();
        WriteBytes("<?"u8);
        WriteBytes(Utf8Util.GetBytes(target));
        if (!string.IsNullOrEmpty(data))
        {
            WriteByte(XmlConstants.Space);
            WriteBytes(Utf8Util.GetBytes(data!));
        }

        WriteBytes(XmlConstants.PIEnd);
    }

    /// <summary>Writes raw XML markup without any validation or escaping.</summary>
    public void WriteRawXml(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);

        WriteRawXml(Utf8Util.GetBytes(xml));
    }

    /// <summary>Writes raw UTF-8 XML markup without any validation or escaping.</summary>
    public void WriteRawXml(ReadOnlySpan<byte> utf8Xml)
    {
        ThrowIfInSegment();
        CloseStartTag();
        if (_depth > 0)
        {
            _elementFlags[_depth - 1] |= FlagHasText | FlagHasContent;
        }
        else
        {
            _rootWritten = true;
        }

        _anythingWritten = true;
        WriteBytes(utf8Xml);
    }

    // ------------------------------------------------------------------ convenience

    /// <summary>Writes <c>&lt;name&gt;value&lt;/name&gt;</c> (or <c>&lt;name /&gt;</c> when value is null).</summary>
    public void WriteElementString(string name, string? value)
    {
        WriteStartElement(name);
        if (value is not null)
        {
            WriteStringValue(value.AsSpan());
        }

        WriteEndElement();
    }

    /// <summary>Writes <c>&lt;name&gt;value&lt;/name&gt;</c> (or <c>&lt;name /&gt;</c> when value is null).</summary>
    public void WriteElementString(ReadOnlySpan<byte> utf8Name, string? value)
    {
        WriteStartElement(utf8Name);
        if (value is not null)
        {
            WriteStringValue(value.AsSpan());
        }

        WriteEndElement();
    }

    /// <summary>Writes <c>&lt;name&gt;value&lt;/name&gt;</c> (or <c>&lt;name /&gt;</c> when value is null).</summary>
    public void WriteElementString(XmlEncodedName name, string? value)
    {
        WriteStartElement(name);
        if (value is not null)
        {
            WriteStringValue(value.AsSpan());
        }

        WriteEndElement();
    }
}
