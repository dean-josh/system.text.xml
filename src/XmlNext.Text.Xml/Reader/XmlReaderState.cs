namespace XmlNext.Text.Xml;

/// <summary>
/// Defines an opaque type that holds and saves all the relevant state information which must be provided
/// to the <see cref="Utf8XmlReader"/> to continue reading after processing incomplete data.
/// Counterpart of <c>JsonReaderState</c>.
/// </summary>
public readonly struct XmlReaderState
{
    internal readonly XmlReaderOptions _options;
    internal readonly ElementFrame? _frame;
    internal readonly XmlNameTable? _names;
    internal readonly ReaderFlags _flags;
    internal readonly long _lineNumber;
    internal readonly long _bytePositionInLine;
    internal readonly long _charPositionInLine;
    internal readonly long _bytesBefore; // bytes read by the readers this state continues (limits that grow with the document)

    public XmlReaderState(XmlReaderOptions options = default)
    {
        _options = options;
        _frame = null;
        _names = null;
        _flags = ReaderFlags.None;
        _lineNumber = 0;
        _bytePositionInLine = 0;
        _charPositionInLine = 0;
        _bytesBefore = 0;
    }

    internal XmlReaderState(XmlReaderOptions options, ElementFrame? frame, XmlNameTable names, ReaderFlags flags, long lineNumber, long bytePositionInLine, long charPositionInLine, long bytesBefore)
    {
        _charPositionInLine = charPositionInLine;
        _bytesBefore = bytesBefore;
        _options = options;
        _frame = frame;
        _names = names;
        _flags = flags;
        _lineNumber = lineNumber;
        _bytePositionInLine = bytePositionInLine;
    }

    /// <summary>Gets the custom behavior when reading XML that may deviate from the default.</summary>
    public XmlReaderOptions Options => _options;
}

[Flags]
internal enum ReaderFlags : byte
{
    None = 0,
    InStartTag = 1,
    RootSeen = 2,
    RootClosed = 4,
    ContentStarted = 8,
    BomChecked = 16,
    DocumentTypeSeen = 32,
}
