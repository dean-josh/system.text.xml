namespace XmlNext.Text.Xml;

/// <summary>The parsed content of an XML declaration (<c>&lt;?xml version="1.0" encoding="..." standalone="..."?&gt;</c>).</summary>
public readonly struct XmlDeclarationInfo
{
    public XmlDeclarationInfo(string version, string? encoding, bool? standalone)
    {
        Version = version ?? throw new ArgumentNullException(nameof(version));
        Encoding = encoding;
        Standalone = standalone;
    }

    /// <summary>The XML version (normally <c>1.0</c>).</summary>
    public string Version { get; }

    /// <summary>The declared encoding name, or null when not specified.</summary>
    public string? Encoding { get; }

    /// <summary>The standalone document declaration, or null when not specified.</summary>
    public bool? Standalone { get; }

    public override string ToString()
    {
        var sb = new StringBuilder("version=\"").Append(Version).Append('"');
        if (Encoding is not null)
        {
            sb.Append(" encoding=\"").Append(Encoding).Append('"');
        }

        if (Standalone is not null)
        {
            sb.Append(" standalone=\"").Append(Standalone.Value ? "yes" : "no").Append('"');
        }

        return sb.ToString();
    }
}

/// <summary>The parsed content of a document type declaration (<c>&lt;!DOCTYPE name PUBLIC "..." "..." [ ... ]&gt;</c>).</summary>
public readonly struct XmlDocumentTypeInfo
{
    public XmlDocumentTypeInfo(string name, string? publicId, string? systemId, string? internalSubset)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        PublicId = publicId;
        SystemId = systemId;
        InternalSubset = internalSubset;
    }

    /// <summary>The name of the document element.</summary>
    public string Name { get; }

    /// <summary>The public identifier, or null.</summary>
    public string? PublicId { get; }

    /// <summary>The system identifier (URI), or null.</summary>
    public string? SystemId { get; }

    /// <summary>The raw internal subset (between <c>[</c> and <c>]</c>), or null. It is never processed.</summary>
    public string? InternalSubset { get; }
}

/// <summary>Parses the XML declaration and the DOCTYPE declaration.</summary>
internal static class XmlPrologParser
{
    private static ReadOnlySpan<byte> DeclarationStart => "<?xml"u8;

    /// <summary>
    /// Returns the <c>encoding</c> pseudo-attribute of the declaration at the start of an ASCII-compatible document,
    /// or null when there is no declaration or no encoding.
    /// </summary>
    public static string? ReadDeclaredEncoding(ReadOnlySpan<byte> xml)
    {
        if (xml.Length < 7 || !xml.Slice(0, 5).SequenceEqual(DeclarationStart) || !XmlCharacters.IsWhitespace(xml[5]))
        {
            return null;
        }

        ReadOnlySpan<byte> window = xml.Slice(5, Math.Min(xml.Length - 5, 1024));
        int end = window.IndexOf(XmlConstants.PIEnd);
        if (end < 0)
        {
            return null;
        }

        return ParseDeclaration(window.Slice(0, end)).Encoding;
    }

    /// <summary>Parses the pseudo-attributes of an XML declaration (the content between <c>&lt;?xml</c> and <c>?&gt;</c>).</summary>
    /// <exception cref="XmlException">The declaration is malformed.</exception>
    public static XmlDeclarationInfo ParseDeclaration(ReadOnlySpan<byte> content)
    {
        int pos = 0;
        string? version = null;
        string? encoding = null;
        bool? standalone = null;
        int stage = 0; // 0 = expect version, 1 = encoding/standalone, 2 = standalone only, 3 = done

        while (true)
        {
            int start = pos;
            while (pos < content.Length && XmlCharacters.IsWhitespace(content[pos]))
            {
                pos++;
            }

            if (pos >= content.Length)
            {
                break;
            }

            if (pos == start && pos > 0)
            {
                throw new XmlException("Whitespace is required between the pseudo-attributes of the XML declaration.");
            }

            int nameStart = pos;
            pos = XmlCharacters.SkipNameBytes(content, pos);

            string name = Utf8Util.GetString(content.Slice(nameStart, pos - nameStart));
            string value = ReadQuotedValue(content, ref pos, "XML declaration");

            switch (name)
            {
                case "version" when stage == 0:
                    if (value.Length < 3 || !value.StartsWith("1.", StringComparison.Ordinal) || !IsDigits(value, 2))
                    {
                        throw new XmlException($"'{value}' is not a valid XML version.");
                    }

                    version = value;
                    stage = 1;
                    break;
                case "encoding" when stage == 1:
                    if (!IsEncodingName(value))
                    {
                        throw new XmlException($"'{value}' is not a valid encoding name.");
                    }

                    encoding = value;
                    stage = 2;
                    break;
                case "standalone" when stage is 1 or 2:
                    if (value == "yes") standalone = true;
                    else if (value == "no") standalone = false;
                    else throw new XmlException($"The standalone value must be 'yes' or 'no', not '{value}'.");
                    stage = 3;
                    break;
                default:
                    throw new XmlException(stage == 0
                        ? "The XML declaration must start with the 'version' pseudo-attribute."
                        : $"Unexpected pseudo-attribute '{name}' in the XML declaration (expected version, encoding, standalone in that order).");
            }
        }

        if (version is null)
        {
            throw new XmlException("The XML declaration must contain a 'version' pseudo-attribute.");
        }

        return new XmlDeclarationInfo(version, encoding, standalone);
    }

    /// <summary>Parses a DOCTYPE declaration (the content between <c>&lt;!DOCTYPE</c> and the final <c>&gt;</c>).</summary>
    /// <exception cref="XmlException">The declaration is malformed.</exception>
    public static XmlDocumentTypeInfo ParseDocumentType(ReadOnlySpan<byte> content)
    {
        int pos = 0;
        SkipWhitespace(content, ref pos);
        int nameStart = pos;
        pos = XmlCharacters.SkipNameBytes(content, pos);

        if (pos == nameStart || !XmlCharacters.IsValidQualifiedName(content.Slice(nameStart, pos - nameStart)))
        {
            throw new XmlException("The DOCTYPE declaration must start with the name of the document element.");
        }

        string name = Utf8Util.GetString(content.Slice(nameStart, pos - nameStart));
        string? publicId = null;
        string? systemId = null;
        string? internalSubset = null;

        SkipWhitespace(content, ref pos);
        if (StartsWithKeyword(content, pos, "PUBLIC"))
        {
            pos += 6;
            RequireWhitespace(content, ref pos);
            publicId = ReadLiteral(content, ref pos);
            RequireWhitespace(content, ref pos);
            systemId = ReadLiteral(content, ref pos);
            SkipWhitespace(content, ref pos);
        }
        else if (StartsWithKeyword(content, pos, "SYSTEM"))
        {
            pos += 6;
            RequireWhitespace(content, ref pos);
            systemId = ReadLiteral(content, ref pos);
            SkipWhitespace(content, ref pos);
        }

        if (pos < content.Length && content[pos] == XmlConstants.OpenBracket)
        {
            int close = content.LastIndexOf(XmlConstants.CloseBracket);
            if (close < pos)
            {
                throw new XmlException("The internal subset of the DOCTYPE declaration is not terminated by ']'.");
            }

            internalSubset = Utf8Util.GetString(content.Slice(pos + 1, close - pos - 1));
            pos = close + 1;
            SkipWhitespace(content, ref pos);
        }

        if (pos != content.Length)
        {
            throw new XmlException("Unexpected content in the DOCTYPE declaration.");
        }

        return new XmlDocumentTypeInfo(name, publicId, systemId, internalSubset);
    }

    private static void SkipWhitespace(ReadOnlySpan<byte> content, ref int pos)
    {
        while (pos < content.Length && XmlCharacters.IsWhitespace(content[pos]))
        {
            pos++;
        }
    }

    private static void RequireWhitespace(ReadOnlySpan<byte> content, ref int pos)
    {
        if (pos >= content.Length || !XmlCharacters.IsWhitespace(content[pos]))
        {
            throw new XmlException("Whitespace is required in the DOCTYPE declaration.");
        }

        SkipWhitespace(content, ref pos);
    }

    private static bool StartsWithKeyword(ReadOnlySpan<byte> content, int pos, string keyword)
    {
        if (content.Length - pos < keyword.Length)
        {
            return false;
        }

        for (int i = 0; i < keyword.Length; i++)
        {
            if (content[pos + i] != (byte)keyword[i])
            {
                return false;
            }
        }

        return true;
    }

    private static string ReadLiteral(ReadOnlySpan<byte> content, ref int pos)
    {
        if (pos >= content.Length || (content[pos] != XmlConstants.Quote && content[pos] != XmlConstants.Apostrophe))
        {
            throw new XmlException("Expected a quoted literal in the DOCTYPE declaration.");
        }

        byte quote = content[pos];
        int close = content.Slice(pos + 1).IndexOf(quote);
        if (close < 0)
        {
            throw new XmlException("A literal in the DOCTYPE declaration is not terminated.");
        }

        string value = Utf8Util.GetString(content.Slice(pos + 1, close));
        pos += close + 2;
        return value;
    }

    private static string ReadQuotedValue(ReadOnlySpan<byte> content, ref int pos, string context)
    {
        SkipWhitespace(content, ref pos);
        if (pos >= content.Length || content[pos] != XmlConstants.Equal)
        {
            throw new XmlException($"Expected '=' in the {context}.");
        }

        pos++;
        SkipWhitespace(content, ref pos);
        if (pos >= content.Length || (content[pos] != XmlConstants.Quote && content[pos] != XmlConstants.Apostrophe))
        {
            throw new XmlException($"Expected a quoted value in the {context}.");
        }

        byte quote = content[pos];
        int close = content.Slice(pos + 1).IndexOf(quote);
        if (close < 0)
        {
            throw new XmlException($"A value in the {context} is not terminated.");
        }

        string value = Utf8Util.GetString(content.Slice(pos + 1, close));
        pos += close + 2;
        return value;
    }

    private static bool IsDigits(string value, int start)
    {
        for (int i = start; i < value.Length; i++)
        {
            if (value[i] < '0' || value[i] > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsEncodingName(string value)
    {
        if (value.Length == 0 || !((value[0] | 0x20) >= 'a' && (value[0] | 0x20) <= 'z'))
        {
            return false;
        }

        foreach (char c in value)
        {
            bool ok = ((c | 0x20) >= 'a' && (c | 0x20) <= 'z') || (c >= '0' && c <= '9') || c is '.' or '_' or '-';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }
}
