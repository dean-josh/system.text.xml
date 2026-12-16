using System.Buffers;
using System.IO;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>A source of raw input bytes for <see cref="XmlInputBuffer"/>: a <see cref="Stream"/> or a <see cref="PipeReader"/>.</summary>
internal abstract class XmlRawInput
{
    /// <summary>Reads up to <paramref name="count"/> bytes; returns 0 at the end of the input.</summary>
    public abstract ValueTask<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken);

    /// <summary>Reads up to <paramref name="count"/> bytes synchronously; returns 0 at the end of the input.</summary>
    public abstract int Read(byte[] buffer, int offset, int count);

    /// <summary>Called when the parser has consumed <paramref name="consumed"/> bytes of the (UTF-8) input in all.</summary>
    public virtual void OnConsumed(long consumed)
    {
    }
}

internal sealed class StreamRawInput(Stream stream) : XmlRawInput
{
    public override ValueTask<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
#if NETSTANDARD2_0
        new(stream.ReadAsync(buffer, offset, count, cancellationToken));
#else
        stream.ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
#endif

    public override int Read(byte[] buffer, int offset, int count) => stream.Read(buffer, offset, count);
}

/// <summary>Copies from a <see cref="PipeReader"/>; the reader is not completed (the caller owns it).</summary>
internal sealed class PipeRawInput(PipeReader reader) : XmlRawInput
{
    public override async ValueTask<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        while (true)
        {
            ReadResult result = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsCanceled)
            {
                reader.AdvanceTo(result.Buffer.Start); // ends the read, so the caller can still use the reader
                throw new OperationCanceledException("The PipeReader read was canceled.");
            }

            ReadOnlySequence<byte> data = result.Buffer;
            if (data.IsEmpty)
            {
                reader.AdvanceTo(data.Start, data.End);
                if (result.IsCompleted)
                {
                    return 0;
                }

                continue;
            }

            int length = (int)Math.Min(count, data.Length);
            data.Slice(0, length).CopyTo(buffer.AsSpan(offset, length));
            reader.AdvanceTo(data.GetPosition(length));
            return length;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("A PipeReader can only be read asynchronously.");
}

/// <summary>
/// A growable window of UTF-8 input read from a <see cref="XmlRawInput"/> in chunks, for parsing with a resumable
/// <see cref="Utf8XmlReader"/>: <see cref="Data"/> holds the bytes not yet consumed, <see cref="Consume"/> drops parsed
/// bytes, and <see cref="ReadAsync(CancellationToken)"/> appends more (growing the buffer when an unconsumed token or value fills it).
/// </summary>
/// <remarks>
/// The encoding is detected from the first bytes (byte order mark, XML Appendix F, declaration). Input in another encoding
/// (UTF-16, UTF-32, a declared code page) is converted to UTF-8 chunk by chunk, so it streams too.
/// </remarks>
internal sealed class XmlInputBuffer : IDisposable
{
    internal const int SniffLength = 1024;
    private const int RawChunkSize = 8 * 1024;

    private readonly XmlRawInput _input;
    private byte[] _buffer;
    private int _start;   // first unconsumed byte
    private int _filled;  // end of the valid data
    private bool _ended;  // all input has been read (and converted)

    // Conversion of non-UTF-8 input.
    private Encoding? _encoding;
    private Decoder? _decoder;
    private Encoder? _encoder;
    private byte[]? _raw;
    private char[]? _chars;

    // Limits (XmlSerializerOptions.MaxBufferSize / MaxDocumentSize; 0 = none).
    private readonly int _maxBufferSize;
    private readonly long _maxDocumentSize;
    private long _inputBytes; // raw input read so far

    private XmlInputBuffer(XmlRawInput input, XmlSerializerOptions options)
        : this(input, options.DefaultBufferSize)
    {
        // The pre-fill of one-shot reading holds DefaultBufferSize bytes, so the limit is never below it.
        _maxBufferSize = options.MaxBufferSize == 0 ? 0 : Math.Max(options.MaxBufferSize, options.DefaultBufferSize);
        _maxDocumentSize = options.MaxDocumentSize;
    }

    private XmlInputBuffer(XmlRawInput input, int bufferSize)
    {
        _input = input;
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(bufferSize, SniffLength));
    }

    /// <summary>Gets the bytes not yet consumed.</summary>
    public ReadOnlySpan<byte> Data => new(_buffer, _start, _filled - _start);

    /// <summary>Gets the number of bytes not yet consumed (the length of <see cref="Data"/>).</summary>
    public int Length => _filled - _start;

    /// <summary>Gets whether <see cref="Data"/> ends with the end of the input (pass it as the reader's <c>isFinalBlock</c>).</summary>
    public bool IsFinalBlock => _ended;

    /// <summary>Gets the total number of UTF-8 bytes consumed so far.</summary>
    public long BytesConsumed { get; private set; }

    /// <summary>Creates the buffer and reads enough input to detect the encoding.</summary>
    public static async ValueTask<XmlInputBuffer> CreateAsync(XmlRawInput input, XmlSerializerOptions options, CancellationToken cancellationToken)
    {
        var buffer = new XmlInputBuffer(input, options);
        try
        {
            await buffer.DetectEncodingAsync(cancellationToken).ConfigureAwait(false);
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    /// <summary>Reads enough input to detect the encoding, and starts converting when it is not UTF-8.</summary>
    private async ValueTask DetectEncodingAsync(CancellationToken cancellationToken)
    {
        while (!_ended && !CanDetectEncoding())
        {
            MakeRoom(1);
            int read = await _input.ReadAsync(_buffer, _filled, _buffer.Length - _filled, cancellationToken).ConfigureAwait(false);
            AppendRaw(read);
        }

        DetectEncoding();
    }

    /// <summary>Creates the buffer and reads enough input to detect the encoding (synchronous input).</summary>
    public static XmlInputBuffer Create(XmlRawInput input, XmlSerializerOptions options)
    {
        var buffer = new XmlInputBuffer(input, options);
        try
        {
            while (!buffer._ended && !buffer.CanDetectEncoding())
            {
                buffer.AppendRaw(input.Read(buffer._buffer, buffer._filled, buffer._buffer.Length - buffer._filled));
            }

            buffer.DetectEncoding();
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    /// <summary>Marks <paramref name="count"/> bytes at the start of <see cref="Data"/> as parsed.</summary>
    public void Consume(int count)
    {
        _start += count;
        BytesConsumed += count;
        _input.OnConsumed(BytesConsumed);
    }

    /// <summary>Appends more input to <see cref="Data"/> (possibly none, when only part of a character arrived).</summary>
    public async ValueTask ReadAsync(CancellationToken cancellationToken)
    {
        if (_ended)
        {
            return;
        }

        if (_decoder is null)
        {
            MakeRoom(RawChunkSize);
            int read = await _input.ReadAsync(_buffer, _filled, _buffer.Length - _filled, cancellationToken).ConfigureAwait(false);
            AppendRaw(read);
        }
        else
        {
            byte[] raw = _raw!;
            int read = await _input.ReadAsync(raw, 0, raw.Length, cancellationToken).ConfigureAwait(false);
            CountInput(read);
            Convert(raw, 0, read, flush: read == 0);
        }
    }

    /// <summary>
    /// Appends input until <see cref="Data"/> holds at least <paramref name="minimumLength"/> bytes or the input ends. A
    /// parser that made no progress asks for twice what it has, so rescanning an incomplete value stays linear overall.
    /// </summary>
    public async ValueTask ReadAsync(int minimumLength, CancellationToken cancellationToken)
    {
        minimumLength = CapToLimit(minimumLength);
        do
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        while (!_ended && _filled - _start < minimumLength);
    }

    /// <summary>Appends input until <see cref="Data"/> holds at least <paramref name="minimumLength"/> bytes or the input ends (synchronous input).</summary>
    public void Read(int minimumLength)
    {
        minimumLength = CapToLimit(minimumLength);
        do
        {
            Read();
        }
        while (!_ended && _filled - _start < minimumLength);
    }

    /// <summary>Appends more input to <see cref="Data"/> (synchronous input).</summary>
    public void Read()
    {
        if (_ended)
        {
            return;
        }

        if (_decoder is null)
        {
            MakeRoom(RawChunkSize);
            AppendRaw(_input.Read(_buffer, _filled, _buffer.Length - _filled));
        }
        else
        {
            byte[] raw = _raw!;
            int read = _input.Read(raw, 0, raw.Length);
            CountInput(read);
            Convert(raw, 0, read, flush: read == 0);
        }
    }

    private void AppendRaw(int read)
    {
        XmlStreamingCounters.Add(ref XmlStreamingCounters.RawReads, 1);
        XmlStreamingCounters.Add(ref XmlStreamingCounters.RawBytes, read);
        CountInput(read);
        if (read == 0)
        {
            _ended = true;
        }
        else
        {
            _filled += read;
        }
    }

    /// <summary>
    /// True when the bytes read so far decide the encoding: a byte order mark or first characters that are not the start of
    /// an XML declaration, a complete declaration (which may name the encoding), or <see cref="SniffLength"/> bytes. Stopping
    /// early matters for live input (a socket or pipe), where a short document would otherwise wait for more bytes.
    /// </summary>
    private bool CanDetectEncoding() => CanDetectEncoding(new ReadOnlySpan<byte>(_buffer, 0, _filled));

    /// <summary>True when the first bytes of the input, <paramref name="data"/>, decide the encoding (see <see cref="CanDetectEncoding()"/>).</summary>
    internal static bool CanDetectEncoding(ReadOnlySpan<byte> data)
    {
        if (data.Length >= SniffLength)
        {
            return true;
        }

        if (data.Length < 4)
        {
            return false;
        }

        if (data.StartsWith(XmlConstants.Utf8Bom))
        {
            data = data.Slice(3);
        }

        ReadOnlySpan<byte> declarationStart = "<?xml"u8;
        int prefix = Math.Min(data.Length, declarationStart.Length);
        if (!data.Slice(0, prefix).SequenceEqual(declarationStart.Slice(0, prefix)))
        {
            return true; // not a declaration (or a byte order mark / '<' in a wider encoding)
        }

        return data.Length > declarationStart.Length && data.Slice(declarationStart.Length).IndexOf("?>"u8) >= 0;
    }

    /// <summary>UTF-8 input is used as it is; other encodings switch to converting, starting with the bytes read so far.</summary>
    private void DetectEncoding()
    {
        Encoding encoding = XmlEncoding.Detect(new ReadOnlySpan<byte>(_buffer, 0, _filled), out int preamble);
        if (encoding is UTF8Encoding)
        {
            return;
        }

        _encoding = encoding;
        _decoder = encoding.GetDecoder();
        _encoder = Utf8Util.Strict.GetEncoder();
        _raw = ArrayPool<byte>.Shared.Rent(Math.Max(RawChunkSize, _filled));

        int rawLength = _filled - preamble;
        Buffer.BlockCopy(_buffer, preamble, _raw, 0, rawLength);
        _filled = 0;
        Convert(_raw, 0, rawLength, flush: _ended);
    }

    /// <summary>Converts raw bytes to UTF-8 at the end of the buffer; partial characters wait in the decoder.</summary>
    private void Convert(byte[] raw, int offset, int count, bool flush)
    {
        Encoding encoding = _encoding!;
        int maxChars = encoding.GetMaxCharCount(count + 4); // + bytes of a partial character held by the decoder
        char[]? chars = _chars;
        if (chars is null || chars.Length < maxChars)
        {
            if (chars is not null)
            {
                _chars = null;
                ArrayPool<char>.Shared.Return(chars, clearArray: true);
            }

            chars = ArrayPool<char>.Shared.Rent(Math.Max(maxChars, RawChunkSize));
            _chars = chars;
        }

        try
        {
            int charCount = _decoder!.GetChars(raw, offset, count, chars, 0, flush);
            MakeRoom(charCount * 3 + 4); // + a surrogate pair completed with a high surrogate held by the encoder
            _filled += _encoder!.GetBytes(chars, 0, charCount, _buffer, _filled, flush);
        }
        catch (Exception ex) when (ex is DecoderFallbackException or EncoderFallbackException)
        {
            throw new XmlException($"The input is not valid {encoding.WebName}.", ex);
        }

        if (flush)
        {
            _ended = true;
        }
    }

    /// <summary>Makes room for <paramref name="count"/> more bytes: drops consumed bytes, then grows if needed.</summary>
    private void MakeRoom(int count)
    {
        if (_buffer.Length - _filled >= count)
        {
            return;
        }

        if (_start > 0)
        {
            XmlStreamingCounters.Add(ref XmlStreamingCounters.Compactions, 1);
            XmlStreamingCounters.Add(ref XmlStreamingCounters.CompactedBytes, _filled - _start);
            Buffer.BlockCopy(_buffer, _start, _buffer, 0, _filled - _start);
            _filled -= _start;
            _start = 0;
        }

        if (_buffer.Length - _filled < count)
        {
            // Growing means the reader could not finish a token (or an element read whole) in what it has.
            if (_maxBufferSize > 0 && _filled - _start >= _maxBufferSize)
            {
                throw new XmlException(
                    $"A token or an element read whole is larger than the maximum buffer size ({_maxBufferSize} bytes; XmlSerializerOptions.MaxBufferSize).");
            }

            XmlStreamingCounters.Add(ref XmlStreamingCounters.Grows, 1);
            XmlStreamingCounters.Add(ref XmlStreamingCounters.GrownBytes, _filled);
            byte[] larger = ArrayPool<byte>.Shared.Rent(Math.Max(checked(_buffer.Length * 2), _filled + count));
            Buffer.BlockCopy(_buffer, 0, larger, 0, _filled);
            Return(_buffer);
            _buffer = larger;
        }
    }

    /// <summary>
    /// A parser that made no progress asks for twice what it has; with a buffer limit it asks for at most the limit, so a
    /// token just under the limit is not rejected because the request overshot it.
    /// </summary>
    private int CapToLimit(int minimumLength) =>
        _maxBufferSize > 0 && minimumLength > _maxBufferSize ? _maxBufferSize : minimumLength;

    /// <summary>Counts raw input against <see cref="XmlSerializerOptions.MaxDocumentSize"/>.</summary>
    private void CountInput(int read)
    {
        _inputBytes += read;
        if (_maxDocumentSize > 0 && _inputBytes > _maxDocumentSize)
        {
            throw new XmlException(
                $"The document is larger than the maximum document size ({_maxDocumentSize} bytes; XmlSerializerOptions.MaxDocumentSize).");
        }
    }

    public void Dispose()
    {
        Return(_buffer);
        _buffer = [];
        _start = _filled = 0;
        if (_raw is not null)
        {
            ArrayPool<byte>.Shared.Return(_raw, clearArray: true);
            _raw = null;
        }

        if (_chars is not null)
        {
            ArrayPool<char>.Shared.Return(_chars, clearArray: true);
            _chars = null;
        }
    }

    /// <summary>Clears the array (the document may contain sensitive data; compaction leaves copies behind) and returns it to the pool.</summary>
    private static void Return(byte[] array)
    {
        if (array.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(array, clearArray: true);
        }
    }
}
