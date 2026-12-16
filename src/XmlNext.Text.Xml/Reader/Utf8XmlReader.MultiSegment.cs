using System.Buffers;

namespace XmlNext.Text.Xml;

// Reading a ReadOnlySequence<byte> (for example the buffer of a PipeReader) without copying it into one array.
//
// The reader reads each segment in place. A token that crosses a segment boundary is read from a joined copy of the bytes
// from the token on (at least 128 bytes, doubled until the token fits), so ValueSpan is always contiguous; the reader
// reads the joined copy to its end, then goes back to the segment in place (joining again when less than 128 bytes of it
// are left). A start tag is read (validated) whole, so it is in one buffer with its attributes and TryGetAttribute sees
// all of them.
public ref partial struct Utf8XmlReader
{
    /// <summary>The smallest joined copy, and the shortest rest of a segment read in place.</summary>
    private const int MinimumJoinLength = 128;

    /// <summary>Constructs a new reader over a complete UTF-8 encoded XML document held in a sequence of segments.</summary>
    public Utf8XmlReader(ReadOnlySequence<byte> xmlData, XmlReaderOptions options = default)
        : this(xmlData, isFinalBlock: true, new XmlReaderState(options))
    {
    }

    /// <summary>
    /// Constructs a new reader over (possibly partial) UTF-8 XML data held in a sequence of segments, continuing from
    /// <paramref name="state"/>. When <see cref="Read"/> returns false on partial data, continue with a new reader over
    /// the sequence sliced at <see cref="Position"/> (or <see cref="BytesConsumed"/>) and <see cref="CurrentState"/>.
    /// </summary>
    public Utf8XmlReader(ReadOnlySequence<byte> xmlData, bool isFinalBlock, XmlReaderState state)
    {
        // At least 4 bytes in the first buffer, for the byte order mark and encoding checks.
        XmlSequenceCursor cursor = XmlSequenceCursor.Create(xmlData, isFinalBlock, xmlData.Start, 0, state._lineNumber, state._bytePositionInLine, state._charPositionInLine, minimumLength: 4);
        this = new Utf8XmlReader(cursor.Memory.Span, cursor.IsLast && isFinalBlock, state);
        _cursor = cursor;
    }

    /// <summary>
    /// Gets the position in the input <see cref="ReadOnlySequence{T}"/> after the last processed token, or a default
    /// <see cref="SequencePosition"/> when the reader was constructed with a <see cref="ReadOnlySpan{T}"/>.
    /// </summary>
    public readonly SequencePosition Position => _cursor is null ? default : _cursor.Sequence.GetPosition(_consumed, _cursor.Start);

    /// <summary>
    /// After <see cref="ReadCore"/> ran out of data in the buffer of a sequence reader: moves on to the following segments
    /// (joining the rest of the buffer with them when a token crosses the boundary) and reads the token there.
    /// </summary>
    private bool ReadNextBuffers()
    {
        bool moved = false;
        Checkpoint start = default;
        while (true)
        {
            XmlSequenceCursor cursor = _cursor!;
            if (cursor.IsLast)
            {
                if (moved && !cursor.SequenceIsFinal && BytesConsumed == start.Cursor!.AbsoluteStart + start.Consumed)
                {
                    // Partial data and nothing consumed since: like a span reader, stay on the last token (moving dropped
                    // its fields). Skipped comments or whitespace are kept consumed.
                    Restore(start);
                }

                return false; // the end of the document, or of partial data
            }

            if (!moved)
            {
                start = GetCheckpoint();
                moved = true;
            }

            // The rest of the buffer is part of a token: join it with the next segment(s).
            int remaining = _buffer.Length - _consumed;
            Reposition(_consumed, remaining == 0 ? MinimumJoinLength : Math.Max(2 * remaining, MinimumJoinLength));
            if (ReadCore())
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Moves a sequence reader to a new buffer starting at <paramref name="offset"/> of the current one (at least
    /// <paramref name="minimumLength"/> bytes long unless the input ends first), keeping its position.
    /// </summary>
    private void Reposition(int offset, int minimumLength)
    {
        XmlSequenceCursor cursor = _cursor!;
        XmlStreamingCounters.Add(ref XmlStreamingCounters.Repositions, 1);
        GetLineInfo(offset, out long line, out long bytePosition, out long charPosition);
        SequencePosition from = cursor.Sequence.GetPosition(offset, cursor.Start);
        XmlSequenceCursor next = XmlSequenceCursor.Create(cursor.Sequence, cursor.SequenceIsFinal, from, cursor.AbsoluteStart + offset, line, bytePosition, charPosition, minimumLength);
        SetCursor(next);

        // Buffer offsets move with the buffer; those of a token before the new buffer are no longer readable.
        _consumed -= offset;
        _tokenStart = Math.Max(_tokenStart - offset, 0);
        _attributeScanStart = Math.Max(_attributeScanStart - offset, 0);
        if (_nameStart < offset)
        {
            _nameStart = 0;
            _nameLength = 0;
        }
        else
        {
            _nameStart -= offset;
        }

        if (_valueStart < offset)
        {
            _valueStart = 0;
            _valueLength = 0;
        }
        else
        {
            _valueStart -= offset;
        }
    }

    /// <summary>Goes back to the buffer of <paramref name="cursor"/> (see <see cref="Restore"/>).</summary>
    private void RestoreCursor(XmlSequenceCursor cursor) => SetCursor(cursor);

    private void SetCursor(XmlSequenceCursor cursor)
    {
        _cursor = cursor;
        _buffer = cursor.Memory.Span;
        _isFinalBlock = cursor.IsLast && cursor.SequenceIsFinal;
        _lineBase = cursor.LineBase;
        _bytePositionBase = cursor.BytePositionBase;
        _charPositionBase = cursor.CharPositionBase;
        _bufferStart = cursor.AbsoluteStart;
        _frontier = null; // offsets of another buffer
    }
}
