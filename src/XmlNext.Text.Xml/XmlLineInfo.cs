namespace XmlNext.Text.Xml;

/// <summary>
/// Where a node starts in the document it was parsed from: zero-based, as <see cref="XmlException.LineNumber"/> and
/// <see cref="Utf8XmlReader.LineNumber"/> (System.Xml's <c>IXmlLineInfo</c> is one-based).
/// </summary>
public readonly struct XmlLineInfo : IEquatable<XmlLineInfo>
{
    public XmlLineInfo(long lineNumber, long bytePositionInLine, long charPositionInLine)
    {
        LineNumber = lineNumber;
        BytePositionInLine = bytePositionInLine;
        CharPositionInLine = charPositionInLine;
    }

    /// <summary>Gets the zero-based line (lines end with a line feed).</summary>
    public long LineNumber { get; }

    /// <summary>Gets the zero-based position in the line, in bytes of UTF-8.</summary>
    public long BytePositionInLine { get; }

    /// <summary>Gets the zero-based position in the line, in characters (UTF-16 code units): the column an editor shows, minus one.</summary>
    public long CharPositionInLine { get; }

    public bool Equals(XmlLineInfo other) =>
        LineNumber == other.LineNumber && BytePositionInLine == other.BytePositionInLine && CharPositionInLine == other.CharPositionInLine;

    public override bool Equals(object? obj) => obj is XmlLineInfo other && Equals(other);

    public override int GetHashCode() => unchecked((int)(LineNumber * 397) ^ (int)CharPositionInLine ^ ((int)BytePositionInLine << 16));

    public static bool operator ==(XmlLineInfo left, XmlLineInfo right) => left.Equals(right);

    public static bool operator !=(XmlLineInfo left, XmlLineInfo right) => !left.Equals(right);

    /// <summary>"line N, position M" (one-based, as an editor shows them).</summary>
    public override string ToString() =>
        $"line {(LineNumber + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}, position {(CharPositionInLine + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
}
