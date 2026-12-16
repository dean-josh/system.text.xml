using System.Buffers;
using System.Buffers.Text;

namespace XmlNext.Text.Xml;

public sealed partial class Utf8XmlWriter
{
    // A text value written in segments: which kind is open, and what a segment left for the next one (a high surrogate,
    // or the one or two bytes that do not make a whole base64 group).
    private const byte SegmentNone = 0;
    private const byte SegmentUtf16 = 1;
    private const byte SegmentUtf8 = 2;
    private const byte SegmentBase64 = 3;

    private byte _segment;
    private char _pendingHighSurrogate;
    private byte _base64Pending0;
    private byte _base64Pending1;
    private int _base64PendingCount;

    private void ClearSegment()
    {
        _segment = SegmentNone;
        _pendingHighSurrogate = '\0';
        _base64PendingCount = 0;
    }

    private void ThrowIfInSegment()
    {
        if (_segment != SegmentNone)
        {
            throw new InvalidOperationException("A value written in segments must be finished (isFinalSegment: true) before anything else is written.");
        }
    }

    /// <summary>Starts or continues a segmented value of <paramref name="kind"/> (the kind is recorded only once text may be written).</summary>
    private void BeginSegment(byte kind)
    {
        if (_segment != SegmentNone && _segment != kind)
        {
            throw new InvalidOperationException("The segments of one value must all be of the same kind (UTF-16 text, UTF-8 text or base64).");
        }

        BeginTextCore();
        _segment = kind;
    }

    /// <summary>
    /// Writes a part of escaped text content; the parts written until <paramref name="isFinalSegment"/> is true are one
    /// value (a surrogate pair may be split between parts). Nothing else may be written in between. Counterpart of
    /// <c>Utf8JsonWriter.WriteStringValueSegment</c>, for values too large to hold in memory at once.
    /// </summary>
    /// <exception cref="ArgumentException">The text has an unpaired surrogate, or a character XML 1.0 cannot represent.</exception>
    public void WriteStringValueSegment(ReadOnlySpan<char> value, bool isFinalSegment)
    {
        ThrowIfDisposed();
        BeginSegment(SegmentUtf16);

        if (_pendingHighSurrogate != '\0')
        {
            if (value.IsEmpty)
            {
                if (isFinalSegment)
                {
                    ClearSegment();
                    throw new ArgumentException("The input contains invalid UTF-16 (an unpaired surrogate).");
                }

                return;
            }

            Span<char> pair = stackalloc char[2];
            pair[0] = _pendingHighSurrogate;
            pair[1] = value[0];
            _pendingHighSurrogate = '\0';
            WriteTextChars(pair);
            value = value.Slice(1);
        }

        if (!isFinalSegment && !value.IsEmpty && char.IsHighSurrogate(value[value.Length - 1]))
        {
            _pendingHighSurrogate = value[value.Length - 1];
            value = value.Slice(0, value.Length - 1);
        }

        if (isFinalSegment)
        {
            ClearSegment();
        }

        WriteTextChars(value);
    }

    /// <summary>
    /// Writes a part of escaped UTF-8 text content; the parts written until <paramref name="isFinalSegment"/> is true are
    /// one value (a multi-byte sequence may be split between parts). Nothing else may be written in between.
    /// </summary>
    public void WriteStringValueSegment(ReadOnlySpan<byte> utf8Value, bool isFinalSegment)
    {
        ThrowIfDisposed();
        BeginSegment(SegmentUtf8);
        if (isFinalSegment)
        {
            ClearSegment();
        }

        // The bytes that are escaped are all ASCII, never part of a multi-byte sequence: parts are escaped on their own.
        WriteTextBytes(utf8Value);
    }

    /// <summary>
    /// Writes a part of binary content as base64 text; the parts written until <paramref name="isFinalSegment"/> is true
    /// are one value (encoded as if written at once, padded at the end). Nothing else may be written in between.
    /// Counterpart of <c>Utf8JsonWriter.WriteBase64StringSegment</c>. Segmented values are always written inline (not as
    /// MTOM attachments).
    /// </summary>
    public void WriteBase64StringSegment(ReadOnlySpan<byte> bytes, bool isFinalSegment)
    {
        ThrowIfDisposed();
        BeginSegment(SegmentBase64);

        if (_base64PendingCount > 0 && (!bytes.IsEmpty || isFinalSegment))
        {
            // Complete the group the last part left (or, at the end, pad it).
            Span<byte> group = stackalloc byte[3];
            group[0] = _base64Pending0;
            group[1] = _base64Pending1;
            int count = _base64PendingCount;
            while (count < 3 && !bytes.IsEmpty)
            {
                group[count++] = bytes[0];
                bytes = bytes.Slice(1);
            }

            if (count < 3 && !isFinalSegment)
            {
                _base64Pending0 = group[0];
                _base64Pending1 = group[1];
                _base64PendingCount = count;
                return;
            }

            _base64PendingCount = 0;
            EncodeBase64(group.Slice(0, count));
        }

        if (!isFinalSegment)
        {
            int rest = bytes.Length % 3;
            if (rest > 0)
            {
                _base64Pending0 = bytes[bytes.Length - rest];
                _base64Pending1 = rest == 2 ? bytes[bytes.Length - 1] : (byte)0;
                _base64PendingCount = rest;
                bytes = bytes.Slice(0, bytes.Length - rest);
            }
        }
        else
        {
            ClearSegment();
        }

        EncodeBase64(bytes);
    }

    private void EncodeBase64(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        Span<byte> span = GetSpan(Base64.GetMaxEncodedToUtf8Length(bytes.Length));
        Base64.EncodeToUtf8(bytes, span, out _, out int written);
        Advance(written);
    }

    /// <summary>Escapes and writes text (the start tag is closed already).</summary>
    private void WriteTextChars(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return;
        }

        byte[]? rented = null;
        int max = Utf8Util.MaxByteCount(value.Length);
        Span<byte> utf8 = max <= XmlConstants.StackallocByteThreshold
            ? stackalloc byte[XmlConstants.StackallocByteThreshold]
            : (rented = ArrayPool<byte>.Shared.Rent(max));
        try
        {
            int length;
            try
            {
                length = Utf8Util.GetBytes(value, utf8);
            }
            catch (ArgumentException)
            {
                ClearSegment();
                throw;
            }

            WriteTextBytes(utf8.Slice(0, length));
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Escapes and writes UTF-8 text (the start tag is closed already).</summary>
    private void WriteTextBytes(ReadOnlySpan<byte> utf8Value)
    {
        if (utf8Value.IsEmpty)
        {
            return;
        }

        if (XmlEscaping.IndexOfByteToEscape(utf8Value, isAttribute: false) < 0)
        {
            WriteBytes(utf8Value);
            return;
        }

        Span<byte> span = GetSpan(checked(utf8Value.Length * XmlEscaping.MaxExpansionFactor));
        int written;
        try
        {
            written = XmlEscaping.Escape(utf8Value, span, isAttribute: false);
        }
        catch (ArgumentException)
        {
            ClearSegment();
            throw;
        }

        Advance(written);
    }
}
