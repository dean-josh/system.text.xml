namespace XmlNext.Text.Xml;

/// <summary>What <see cref="Utf8XmlReader.ExitCompleteElement"/> restores after <see cref="Utf8XmlReader.TryEnterCompleteElement(out XmlElementScope)"/>.</summary>
internal readonly ref struct XmlElementScope
{
    public XmlElementScope(ReadOnlySpan<byte> buffer, bool wasFinal, XmlSequenceCursor? cursor)
    {
        Buffer = buffer;
        WasFinal = wasFinal;
        Cursor = cursor;
        IsActive = true;
    }

    public ReadOnlySpan<byte> Buffer { get; }

    public bool WasFinal { get; }

    /// <summary>The position of a sequence reader, which reads only <see cref="Buffer"/> inside the element.</summary>
    public XmlSequenceCursor? Cursor { get; }

    /// <summary>False when entering changed nothing (the reader was already final), so exiting changes nothing either.</summary>
    public bool IsActive { get; }
}
