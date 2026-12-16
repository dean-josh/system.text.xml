using System.Buffers;

namespace XmlNext.Text.Xml;

/// <summary>
/// Where the buffer of a <see cref="Utf8XmlReader"/> over a <see cref="ReadOnlySequence{T}"/> is: the rest of a segment, or
/// a joined copy of the bytes around a segment boundary (for a token that crosses it). Immutable, and joined buffers are
/// never reused, so a checkpoint can go back to an earlier buffer and spans into earlier buffers stay valid.
/// </summary>
internal sealed class XmlSequenceCursor
{
    private XmlSequenceCursor(
        in ReadOnlySequence<byte> sequence,
        bool sequenceIsFinal,
        ReadOnlyMemory<byte> memory,
        SequencePosition start,
        long absoluteStart,
        bool isLast,
        long lineBase,
        long bytePositionBase,
        long charPositionBase)
    {
        Sequence = sequence;
        SequenceIsFinal = sequenceIsFinal;
        Memory = memory;
        Start = start;
        AbsoluteStart = absoluteStart;
        IsLast = isLast;
        LineBase = lineBase;
        BytePositionBase = bytePositionBase;
        CharPositionBase = charPositionBase;
    }

    /// <summary>The whole input.</summary>
    public ReadOnlySequence<byte> Sequence { get; }

    /// <summary>The input is the end of the document (the reader's <see cref="Utf8XmlReader.IsFinalBlock"/>).</summary>
    public bool SequenceIsFinal { get; }

    /// <summary>The buffer.</summary>
    public ReadOnlyMemory<byte> Memory { get; }

    /// <summary>The position in <see cref="Sequence"/> of the first byte of <see cref="Memory"/>.</summary>
    public SequencePosition Start { get; }

    /// <summary>The offset in <see cref="Sequence"/> of the first byte of <see cref="Memory"/>.</summary>
    public long AbsoluteStart { get; }

    /// <summary>The buffer reaches the end of <see cref="Sequence"/>.</summary>
    public bool IsLast { get; }

    /// <summary>Line information of the first byte of <see cref="Memory"/>.</summary>
    public long LineBase { get; }

    /// <summary>Byte position in its line of the first byte of <see cref="Memory"/>.</summary>
    public long BytePositionBase { get; }

    /// <summary>Character (UTF-16) position in its line of the first byte of <see cref="Memory"/>.</summary>
    public long CharPositionBase { get; }

    /// <summary>
    /// The buffer from <paramref name="from"/>: the rest of its segment when it has at least <paramref name="minimumLength"/>
    /// bytes (or is the last), otherwise a joined copy of up to <paramref name="minimumLength"/> bytes.
    /// </summary>
    public static XmlSequenceCursor Create(
        in ReadOnlySequence<byte> sequence,
        bool sequenceIsFinal,
        SequencePosition from,
        long absoluteStart,
        long lineBase,
        long bytePositionBase,
        long charPositionBase,
        int minimumLength)
    {
        ReadOnlySequence<byte> rest = sequence.Slice(from);
        long restLength = rest.Length;

        // The first non-empty segment (segments may be empty).
        ReadOnlyMemory<byte> memory = default;
        SequencePosition memoryStart = rest.Start;
        SequencePosition next = rest.Start;
        while (true)
        {
            SequencePosition current = next;
            if (!rest.TryGet(ref next, out ReadOnlyMemory<byte> segment))
            {
                break;
            }

            if (!segment.IsEmpty)
            {
                memory = segment;
                memoryStart = current;
                break;
            }
        }

        if (memory.Length < minimumLength && restLength > memory.Length)
        {
            int length = (int)Math.Min(restLength, minimumLength);
            byte[] joined = new byte[length];
            rest.Slice(0, length).CopyTo(joined);
            memory = joined;
            XmlStreamingCounters.Add(ref XmlStreamingCounters.Joins, 1);
            XmlStreamingCounters.Add(ref XmlStreamingCounters.JoinedBytes, length);
        }

        return new XmlSequenceCursor(sequence, sequenceIsFinal, memory, memoryStart, absoluteStart, memory.Length == restLength, lineBase, bytePositionBase, charPositionBase);
    }
}
