#if NET
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
#endif

namespace XmlNext.Text.Xml;

/// <summary>
/// Which elements of a partial buffer are not complete yet, found with one fast scan of the raw bytes (streaming
/// deserialization). The scan tracks only tag nesting: an element whose end tag is in the buffer is complete, so asking
/// whether a child element is complete costs a lookup instead of a full tokenization of the child (<see cref="Utf8XmlReader.TrySkip"/>).
/// </summary>
/// <remarks>
/// The scan understands start and end tags (with quoted attribute values), comments, CDATA sections and processing
/// instructions. Anything else (a DOCTYPE in content, which is not well-formed) makes it <see cref="Valid"/> false, and the
/// reader falls back to <see cref="Utf8XmlReader.TrySkip"/>. For malformed input the scan may disagree with the reader; the
/// reader then reports the error when it reaches it, as it would for complete data.
/// </remarks>
internal sealed class XmlElementFrontier
{
    private int[] _open = new int[16];

    private XmlElementFrontier(int scanStart)
    {
        ScanStart = scanStart;
    }

    /// <summary>Gets the buffer offset the scan started at; elements starting before it are not covered.</summary>
    public int ScanStart { get; }

    /// <summary>Gets whether the scan understood everything it saw.</summary>
    public bool Valid { get; private set; } = true;

    /// <summary>
    /// Gets where the complete tokens end: the start of a partial token (or of text that may continue) at the end of the
    /// buffer, or the buffer length. Everything from <see cref="ScanStart"/> to here is complete tokens.
    /// </summary>
    public int End { get; private set; }

    /// <summary>Gets the number of elements started at or after <see cref="ScanStart"/> whose end tag is not in the buffer.</summary>
    public int Count { get; private set; }

    /// <summary>Whether the element whose start tag begins at <paramref name="position"/> is incomplete.</summary>
    public bool IsOpen(int position)
    {
        for (int i = 0; i < Count; i++)
        {
            if (_open[i] == position)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The start of the first incomplete element after <paramref name="position"/>, or -1.</summary>
    public int NextOpenAfter(int position)
    {
        for (int i = 0; i < Count; i++)
        {
            if (_open[i] > position)
            {
                return _open[i]; // ascending: elements are recorded in document order
            }
        }

        return -1;
    }

    /// <summary>Gets the start positions of the incomplete elements, in document order.</summary>
    internal ReadOnlySpan<int> OpenPositions => new(_open, 0, Count);

    /// <summary>Scans <paramref name="buffer"/> from <paramref name="start"/> (a token boundary in element content).</summary>
    public static XmlElementFrontier Scan(ReadOnlySpan<byte> buffer, int start)
    {
#if NET
        if (Vector128.IsHardwareAccelerated)
        {
            return ScanVectorized(buffer, start);
        }
#endif
        return ScanScalar(buffer, start);
    }

    /// <summary>The reference scan: one search per token part (also the netstandard2.0 implementation).</summary>
    internal static XmlElementFrontier ScanScalar(ReadOnlySpan<byte> buffer, int start)
    {
        var frontier = new XmlElementFrontier(start);
        int i = start;
        frontier.End = buffer.Length;
        while (i < buffer.Length)
        {
            frontier.End = i; // until the token starting here is found complete
            int lt = buffer.Slice(i).IndexOf((byte)'<');
            if (lt < 0)
            {
                break; // text to the end of the buffer
            }

            i += lt;
            frontier.End = i; // the text before '<' is complete
            if (i + 1 >= buffer.Length)
            {
                break; // a partial token
            }

            byte next = buffer[i + 1];
            if (next == (byte)'/')
            {
                int gt = buffer.Slice(i + 2).IndexOf((byte)'>');
                if (gt < 0)
                {
                    break;
                }

                if (frontier.Count > 0)
                {
                    frontier.Count--; // otherwise it closes an element started before the scan
                }

                i += 2 + gt + 1;
            }
            else if (next == (byte)'?' || next == (byte)'!')
            {
                i = frontier.SkipMarkup(buffer, i);
                if (i < 0)
                {
                    break;
                }
            }
            else
            {
                int tagEnd = FindTagEnd(buffer, i + 1);
                if (tagEnd < 0)
                {
                    break; // a partial start tag
                }

                if (buffer[tagEnd - 1] != (byte)'/')
                {
                    frontier.Push(i);
                }

                i = tagEnd + 1;
            }

            frontier.End = i;
        }

        return frontier;
    }

    /// <summary>
    /// A processing instruction, comment or CDATA section at <paramref name="i"/>: the position after it, or -1 when it is
    /// partial or not understood (<see cref="Valid"/> is then false).
    /// </summary>
    private int SkipMarkup(ReadOnlySpan<byte> buffer, int i)
    {
        if (buffer[i + 1] == (byte)'?')
        {
            int end = buffer.Slice(i + 2).IndexOf("?>"u8);
            return end < 0 ? -1 : i + 2 + end + 2;
        }

        ReadOnlySpan<byte> rest = buffer.Slice(i);
        if (rest.StartsWith("<!--"u8))
        {
            int end = rest.Slice(4).IndexOf("-->"u8);
            return end < 0 ? -1 : i + 4 + end + 3;
        }

        if (rest.StartsWith("<![CDATA["u8))
        {
            int end = rest.Slice(9).IndexOf("]]>"u8);
            return end < 0 ? -1 : i + 9 + end + 3;
        }

        if (rest.Length < 9 && ("<![CDATA["u8.StartsWith(rest) || "<!--"u8.StartsWith(rest.Slice(0, Math.Min(rest.Length, 4)))))
        {
            return -1; // a partial comment or CDATA start
        }

        Valid = false;
        return -1;
    }

    /// <summary>The '&gt;' of the start tag whose name starts at <paramref name="position"/>, outside quoted attribute values, or -1.</summary>
    private static int FindTagEnd(ReadOnlySpan<byte> buffer, int position)
    {
        int j = position;
        while (j < buffer.Length)
        {
            int k = buffer.Slice(j).IndexOfAny((byte)'>', (byte)'"', (byte)'\'');
            if (k < 0)
            {
                return -1;
            }

            j += k;
            if (buffer[j] == (byte)'>')
            {
                return j;
            }

            int close = buffer.Slice(j + 1).IndexOf(buffer[j]);
            if (close < 0)
            {
                return -1;
            }

            j += 1 + close + 1;
        }

        return -1;
    }

#if NET
    /// <summary>
    /// The same scan as <see cref="ScanScalar"/>, finding '&lt;', '&gt;' and quotes through bit masks of 64-byte blocks rather
    /// than one search call per token part (most tokens are a few bytes long, so the calls cost more than the bytes).
    /// </summary>
    private static XmlElementFrontier ScanVectorized(ReadOnlySpan<byte> buffer, int start)
    {
        var frontier = new XmlElementFrontier(start);
        var masks = new StructuralMasks(buffer);
        int length = buffer.Length;
        int i = start;
        frontier.End = length;
        while (i < length)
        {
            frontier.End = i;
            int lt = masks.Next(StructuralMasks.LessThan, i);
            if (lt < 0)
            {
                break;
            }

            i = lt;
            frontier.End = i;
            if (i + 1 >= length)
            {
                break;
            }

            byte next = buffer[i + 1];
            if (next == (byte)'/')
            {
                int gt = masks.Next(StructuralMasks.GreaterThan, i + 2);
                if (gt < 0)
                {
                    break;
                }

                if (frontier.Count > 0)
                {
                    frontier.Count--;
                }

                i = gt + 1;
            }
            else if (next == (byte)'?' || next == (byte)'!')
            {
                i = frontier.SkipMarkup(buffer, i);
                if (i < 0)
                {
                    break;
                }
            }
            else
            {
                int tagEnd = masks.Next(StructuralMasks.GreaterThanOrQuote, i + 1);
                if (tagEnd >= 0 && buffer[tagEnd] != (byte)'>')
                {
                    tagEnd = FindTagEnd(buffer, tagEnd); // quoted attribute values: '>' may be inside them
                }

                if (tagEnd < 0)
                {
                    break;
                }

                if (buffer[tagEnd - 1] != (byte)'/')
                {
                    frontier.Push(i);
                }

                i = tagEnd + 1;
            }

            frontier.End = i;
        }

        return frontier;
    }

    /// <summary>Bit masks of the structural bytes ('&lt;', '&gt;', quotes) of a 64-byte window that moves through the buffer.</summary>
    private ref struct StructuralMasks
    {
        public const int LessThan = 0;
        public const int GreaterThan = 1;
        public const int GreaterThanOrQuote = 2;

        private readonly ReadOnlySpan<byte> _buffer;
        private int _base;
        private ulong _lessThan;
        private ulong _greaterThan;
        private ulong _quote;

        public StructuralMasks(ReadOnlySpan<byte> buffer)
        {
            _buffer = buffer;
            _base = -64; // no window yet
        }

        /// <summary>The first position at or after <paramref name="from"/> holding a byte of <paramref name="kind"/>, or -1.</summary>
        public int Next(int kind, int from)
        {
            while (from < _buffer.Length)
            {
                if (from < _base || from - _base >= 64)
                {
                    Load(from);
                }

                ulong mask = kind switch
                {
                    LessThan => _lessThan,
                    GreaterThan => _greaterThan,
                    _ => _greaterThan | _quote,
                };
                mask >>= from - _base;
                if (mask != 0)
                {
                    return from + BitOperations.TrailingZeroCount(mask);
                }

                from = _base + 64;
            }

            return -1;
        }

        private void Load(int at)
        {
            _base = at;
            ReadOnlySpan<byte> block = _buffer.Slice(at);
            if (block.Length >= 64)
            {
                ref byte first = ref MemoryMarshal.GetReference(block);
                Vector128<byte> lt = Vector128.Create((byte)'<');
                Vector128<byte> gt = Vector128.Create((byte)'>');
                Vector128<byte> dq = Vector128.Create((byte)'"');
                Vector128<byte> sq = Vector128.Create((byte)'\'');
                ulong l = 0, g = 0, q = 0;
                for (int k = 0; k < 4; k++)
                {
                    Vector128<byte> v = Vector128.LoadUnsafe(ref first, (nuint)(k * 16));
                    int shift = k * 16;
                    l |= (ulong)Vector128.Equals(v, lt).ExtractMostSignificantBits() << shift;
                    g |= (ulong)Vector128.Equals(v, gt).ExtractMostSignificantBits() << shift;
                    q |= (ulong)(Vector128.Equals(v, dq) | Vector128.Equals(v, sq)).ExtractMostSignificantBits() << shift;
                }

                _lessThan = l;
                _greaterThan = g;
                _quote = q;
            }
            else
            {
                ulong l = 0, g = 0, q = 0;
                for (int k = 0; k < block.Length; k++)
                {
                    byte b = block[k];
                    if (b == (byte)'<')
                    {
                        l |= 1UL << k;
                    }
                    else if (b == (byte)'>')
                    {
                        g |= 1UL << k;
                    }
                    else if (b == (byte)'"' || b == (byte)'\'')
                    {
                        q |= 1UL << k;
                    }
                }

                _lessThan = l;
                _greaterThan = g;
                _quote = q;
            }
        }
    }
#endif

    private void Push(int position)
    {
        if (Count == _open.Length)
        {
            Array.Resize(ref _open, _open.Length * 2);
        }

        _open[Count++] = position;
    }
}
