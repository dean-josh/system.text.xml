using System.Collections.Generic;

namespace XmlNext.Text.Xml;

/// <summary>
/// Defines a custom exception object that is thrown when invalid XML text is encountered,
/// when the defined maximum depth is passed, or the XML text is not compatible with the type
/// of a property on an object. Counterpart of <c>System.Text.Json.JsonException</c>.
/// </summary>
[Serializable]
public class XmlException : Exception
{
    private string? _message;
    private List<string>? _pathSegments;
    private string? _path;

    public XmlException() : this(null, null) { }

    public XmlException(string? message) : this(message, null) { }

    public XmlException(string? message, Exception? innerException) : base(message, innerException)
    {
        _message = message;
    }

    public XmlException(string? message, string? path, long? lineNumber, long? bytePositionInLine, Exception? innerException = null)
        : base(message, innerException)
    {
        _message = message;
        _path = path;
        LineNumber = lineNumber;
        BytePositionInLine = bytePositionInLine;
    }

    /// <summary>The zero-based number of lines read before the exception (if known).</summary>
    public long? LineNumber { get; internal set; }

    /// <summary>The zero-based number of bytes read within the current line before the exception (if known).</summary>
    public long? BytePositionInLine { get; internal set; }

    /// <summary>
    /// The zero-based number of characters (UTF-16 code units) read within the current line before the exception (if
    /// known): the column an editor shows, minus one.
    /// </summary>
    public long? CharPositionInLine { get; internal set; }

    /// <summary>The offset in the document read of the line information (to map it to another document's lines).</summary>
    internal long? DocumentOffset { get; set; }

    /// <summary>The path within the XML (for example <c>/Order/Lines/Item[2]</c>) where the exception was encountered.</summary>
    public string? Path
    {
        get => _path ?? BuildPath();
        internal set => _path = value;
    }

    public override string Message
    {
        get
        {
            string message = _message ?? base.Message;
            string? path = Path;
            if (path is not null || LineNumber is not null)
            {
                var sb = new StringBuilder(message);
                if (path is not null)
                {
                    sb.Append(" Path: ").Append(path);
                }

                if (LineNumber is not null)
                {
                    sb.Append(" | LineNumber: ").Append(LineNumber.Value);
                    if (BytePositionInLine is not null)
                    {
                        sb.Append(" | BytePositionInLine: ").Append(BytePositionInLine.Value);
                    }
                }

                sb.Append('.');
                return sb.ToString();
            }

            return message;
        }
    }

    /// <summary>Prepends a path segment while the exception propagates up through the serializer.</summary>
    internal void PrependPathSegment(string segment)
    {
        if (_path is not null)
        {
            return; // An explicit path was supplied; keep it.
        }

        (_pathSegments ??= new List<string>()).Add(segment);
    }

    private string? BuildPath()
    {
        if (_pathSegments is null || _pathSegments.Count == 0)
        {
            return null;
        }

        var sb = new StringBuilder();
        for (int i = _pathSegments.Count - 1; i >= 0; i--)
        {
            sb.Append('/').Append(_pathSegments[i]);
        }

        return sb.ToString();
    }
}
