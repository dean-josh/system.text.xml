using System.Buffers;

namespace XmlNext.Text.Xml;

/// <summary>Escaping (writer side) and unescaping (reader side) of XML character data.</summary>
internal static class XmlEscaping
{
    /// <summary>Worst-case growth factor when escaping one UTF-8 byte (<c>"</c> becomes <c>&amp;quot;</c>).</summary>
    public const int MaxExpansionFactor = 6;

    /// <summary>Returns the index of the first byte that must be escaped, or -1.</summary>
    public static int IndexOfByteToEscape(ReadOnlySpan<byte> value, bool isAttribute)
    {
        for (int i = 0; i < value.Length; i++)
        {
            byte b = value[i];
            if (b < 0x20)
            {
                if (b == (byte)'\n' && !isAttribute)
                {
                    continue;
                }

                if (b == (byte)'\t' && !isAttribute)
                {
                    continue;
                }

                return i;
            }

            if (b == (byte)'&' || b == (byte)'<' || b == (byte)'>' || (isAttribute && b == (byte)'"'))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Escapes <paramref name="value"/> into <paramref name="destination"/>.
    /// <paramref name="destination"/> must be at least <c>value.Length * MaxExpansionFactor</c> bytes.
    /// </summary>
    /// <exception cref="ArgumentException">The value contains a character that cannot be represented in XML 1.0.</exception>
    public static int Escape(ReadOnlySpan<byte> value, Span<byte> destination, bool isAttribute)
    {
        int written = 0;
        int runStart = 0;
        for (int i = 0; i < value.Length; i++)
        {
            byte b = value[i];
            ReadOnlySpan<byte> replacement;
            switch (b)
            {
                case (byte)'&': replacement = Amp; break;
                case (byte)'<': replacement = Lt; break;
                case (byte)'>': replacement = Gt; break;
                case (byte)'"':
                    if (!isAttribute) continue;
                    replacement = Quot;
                    break;
                case (byte)'\r': replacement = CR; break;
                case (byte)'\n':
                    if (!isAttribute) continue;
                    replacement = LF;
                    break;
                case (byte)'\t':
                    if (!isAttribute) continue;
                    replacement = TabRef;
                    break;
                default:
                    if (b < 0x20)
                    {
                        throw new ArgumentException($"The character U+{b:X4} cannot be represented in an XML 1.0 document.");
                    }

                    continue;
            }

            int run = i - runStart;
            value.Slice(runStart, run).CopyTo(destination.Slice(written));
            written += run;
            replacement.CopyTo(destination.Slice(written));
            written += replacement.Length;
            runStart = i + 1;
        }

        int tail = value.Length - runStart;
        value.Slice(runStart, tail).CopyTo(destination.Slice(written));
        return written + tail;
    }

    private static ReadOnlySpan<byte> Amp => "&amp;"u8;
    private static ReadOnlySpan<byte> Lt => "&lt;"u8;
    private static ReadOnlySpan<byte> Gt => "&gt;"u8;
    private static ReadOnlySpan<byte> Quot => "&quot;"u8;
    private static ReadOnlySpan<byte> CR => "&#xD;"u8;
    private static ReadOnlySpan<byte> LF => "&#xA;"u8;
    private static ReadOnlySpan<byte> TabRef => "&#x9;"u8;

    /// <summary>
    /// Validates the entity/character reference starting at <paramref name="value"/>[0] (which is '&amp;').
    /// Returns the length of the reference including the trailing ';', or -1 when the input ends before ';'
    /// (more data needed). Throws <see cref="XmlException"/> for malformed references.
    /// </summary>
    public static int ValidateReference(ReadOnlySpan<byte> value, out int codePoint)
    {
        codePoint = 0;
        int semi = -1;
        int max = Math.Min(value.Length, 12); // "&#x10FFFF;" is 10 bytes; names are at most "&quot;"
        for (int i = 1; i < max; i++)
        {
            if (value[i] == (byte)';')
            {
                semi = i;
                break;
            }
        }

        if (semi < 0)
        {
            if (value.Length < 12)
            {
                return -1;
            }

            throw new XmlException("An entity reference is not terminated by ';'.");
        }

        ReadOnlySpan<byte> body = value.Slice(1, semi - 1);
        if (body.Length == 0)
        {
            throw new XmlException("Empty entity reference '&;'.");
        }

        if (body[0] == (byte)'#')
        {
            bool hex = body.Length > 1 && body[1] == (byte)'x';
            ReadOnlySpan<byte> digits = body.Slice(hex ? 2 : 1);
            if (digits.Length == 0)
            {
                throw new XmlException("Invalid character reference.");
            }

            int cp = 0;
            foreach (byte d in digits)
            {
                int v;
                if ((uint)(d - '0') <= 9) v = d - '0';
                else if (hex && (uint)((d | 0x20) - 'a') <= 5) v = (d | 0x20) - 'a' + 10;
                else throw new XmlException("Invalid character reference.");

                cp = cp * (hex ? 16 : 10) + v;
                if (cp > 0x10FFFF)
                {
                    throw new XmlException("Character reference is out of range.");
                }
            }

            bool valid = cp == 0x9 || cp == 0xA || cp == 0xD || (cp >= 0x20 && cp <= 0xD7FF) || (cp >= 0xE000 && cp <= 0xFFFD) || cp >= 0x10000;
            if (!valid)
            {
                throw new XmlException($"Character reference '&#{(hex ? "x" : "")}{Utf8Util.GetString(digits)};' refers to a character that is not legal in XML.");
            }

            codePoint = cp;
            return semi + 1;
        }

        codePoint = PredefinedEntity(body);
        if (codePoint == 0)
        {
            throw new XmlException($"Reference to undeclared entity '&{Utf8Util.GetString(body)};'. Only the predefined XML entities are supported.");
        }

        return semi + 1;
    }

    private static int PredefinedEntity(ReadOnlySpan<byte> name)
    {
        switch (name.Length)
        {
            case 2:
                if (name[1] == (byte)'t')
                {
                    if (name[0] == (byte)'l') return '<';
                    if (name[0] == (byte)'g') return '>';
                }
                break;
            case 3:
                if (name[0] == (byte)'a' && name[1] == (byte)'m' && name[2] == (byte)'p') return '&';
                break;
            case 4:
                if (name[0] == (byte)'a' && name[1] == (byte)'p' && name[2] == (byte)'o' && name[3] == (byte)'s') return '\'';
                if (name[0] == (byte)'q' && name[1] == (byte)'u' && name[2] == (byte)'o' && name[3] == (byte)'t') return '"';
                break;
        }

        return 0;
    }

    /// <summary>
    /// Unescapes a raw text or attribute value: expands references, normalizes line endings to LF and,
    /// for attributes, normalizes tab/LF to spaces. The output is never longer than the input.
    /// </summary>
    public static int Unescape(ReadOnlySpan<byte> raw, Span<byte> destination, bool isAttribute)
    {
        int written = 0;
        int i = 0;
        while (i < raw.Length)
        {
            byte b = raw[i];
            if (b == (byte)'&')
            {
                int len = ValidateReference(raw.Slice(i), out int cp);
                if (len < 0)
                {
                    throw new XmlException("An entity reference is not terminated by ';'.");
                }

                written += EncodeCodePoint(cp, destination.Slice(written));
                i += len;
                continue;
            }

            if (b == (byte)'\r')
            {
                destination[written++] = isAttribute ? (byte)' ' : (byte)'\n';
                i++;
                if (i < raw.Length && raw[i] == (byte)'\n')
                {
                    i++;
                }

                continue;
            }

            if (isAttribute && (b == (byte)'\n' || b == (byte)'\t'))
            {
                destination[written++] = (byte)' ';
                i++;
                continue;
            }

            destination[written++] = b;
            i++;
        }

        return written;
    }

    public static string UnescapeToString(ReadOnlySpan<byte> raw, bool isAttribute)
    {
        byte[]? rented = null;
        Span<byte> buffer = raw.Length <= XmlConstants.StackallocByteThreshold
            ? stackalloc byte[XmlConstants.StackallocByteThreshold]
            : (rented = ArrayPool<byte>.Shared.Rent(raw.Length));
        try
        {
            int written = Unescape(raw, buffer, isAttribute);
            return Utf8Util.GetString(buffer.Slice(0, written));
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public static byte[] UnescapeToArray(ReadOnlySpan<byte> raw, bool isAttribute)
    {
        byte[] buffer = new byte[raw.Length];
        int written = Unescape(raw, buffer, isAttribute);
        if (written != buffer.Length)
        {
            Array.Resize(ref buffer, written);
        }

        return buffer;
    }

    public static int EncodeCodePoint(int cp, Span<byte> destination)
    {
        if (cp < 0x80)
        {
            destination[0] = (byte)cp;
            return 1;
        }

        if (cp < 0x800)
        {
            destination[0] = (byte)(0xC0 | (cp >> 6));
            destination[1] = (byte)(0x80 | (cp & 0x3F));
            return 2;
        }

        if (cp < 0x10000)
        {
            destination[0] = (byte)(0xE0 | (cp >> 12));
            destination[1] = (byte)(0x80 | ((cp >> 6) & 0x3F));
            destination[2] = (byte)(0x80 | (cp & 0x3F));
            return 3;
        }

        destination[0] = (byte)(0xF0 | (cp >> 18));
        destination[1] = (byte)(0x80 | ((cp >> 12) & 0x3F));
        destination[2] = (byte)(0x80 | ((cp >> 6) & 0x3F));
        destination[3] = (byte)(0x80 | (cp & 0x3F));
        return 4;
    }

    /// <summary>Escapes a .NET string for use as an attribute value (used when re-emitting namespace declarations).</summary>
    public static string EscapeAttributeString(string value)
    {
        if (value.IndexOfAny(s_attributeSpecials) < 0)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length + 16);
        foreach (char c in value)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\t': sb.Append("&#x9;"); break;
                case '\n': sb.Append("&#xA;"); break;
                case '\r': sb.Append("&#xD;"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }

    private static readonly char[] s_attributeSpecials = { '&', '<', '>', '"', '\t', '\n', '\r' };
}
