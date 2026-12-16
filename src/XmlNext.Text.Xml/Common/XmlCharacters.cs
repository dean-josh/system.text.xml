namespace XmlNext.Text.Xml;

/// <summary>
/// Character classification helpers working on UTF-8 bytes.
/// Name validation is intentionally permissive for non-ASCII: any byte &gt;= 0x80 is accepted as a name character,
/// which accepts every valid XML 1.0 (5th edition) name and a small superset of invalid ones.
/// </summary>
internal static class XmlCharacters
{
    public static bool IsWhitespace(byte b) => b == (byte)' ' || b == (byte)'\n' || b == (byte)'\t' || b == (byte)'\r';

    public static bool IsWhitespace(char c) => c is ' ' or '\n' or '\t' or '\r';

    public static bool IsNameStartByte(byte b) =>
        (uint)((b | 0x20) - 'a') <= 'z' - 'a' || b == (byte)'_' || b == (byte)':' || b >= 0x80;

    public static bool IsNameByte(byte b) =>
        IsNameStartByte(b) || (uint)(b - '0') <= 9 || b == (byte)'-' || b == (byte)'.';

#if NET
    // Name bytes: letters, digits, '_', ':', '-', '.', and every byte >= 0x80 (UTF-8 sequences; validated elsewhere).
    private static readonly System.Buffers.SearchValues<byte> s_nameBytes = System.Buffers.SearchValues.Create(CreateNameBytes());

    private static byte[] CreateNameBytes()
    {
        var bytes = new System.Collections.Generic.List<byte>(256);
        for (int b = 0; b < 256; b++)
        {
            if (IsNameByte((byte)b))
            {
                bytes.Add((byte)b);
            }
        }

        return bytes.ToArray();
    }
#endif

    // 1 for name bytes: letters, digits, '_', ':', '-', '.', and every byte >= 0x80.
    private static ReadOnlySpan<byte> NameByteTable => [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,1,1,0,1,1,1,1,1,1,1,1,1,1,1,0,0,0,0,0,0,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,0,0,0,0,1,0,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,0,0,0,0,0,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1];

    /// <summary>Returns the index of the first byte at or after <paramref name="start"/> that is not a name byte (or the span length).</summary>
    /// <remarks>Most names are short, so the first 16 bytes use a table lookup; longer names continue vectorized on .NET.</remarks>
    public static int SkipNameBytes(ReadOnlySpan<byte> buffer, int start)
    {
        ReadOnlySpan<byte> table = NameByteTable;
        int pos = start;
        int limit = Math.Min(buffer.Length, start + 16);
        while (pos < limit && table[buffer[pos]] != 0)
        {
            pos++;
        }

        if (pos < limit || pos == buffer.Length)
        {
            return pos;
        }

#if NET
        int index = buffer.Slice(pos).IndexOfAnyExcept(s_nameBytes);
        return index < 0 ? buffer.Length : pos + index;
#else
        while (pos < buffer.Length && table[buffer[pos]] != 0)
        {
            pos++;
        }

        return pos;
#endif
    }

    /// <summary>Returns true when the byte is a control character that is not legal in XML 1.0 documents.</summary>
    public static bool IsInvalidControl(byte b) => b < 0x20 && b != (byte)'\t' && b != (byte)'\n' && b != (byte)'\r';

    public static bool IsAllWhitespace(ReadOnlySpan<byte> span)
    {
        for (int i = 0; i < span.Length; i++)
        {
            if (!IsWhitespace(span[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> span)
    {
        int start = 0;
        while (start < span.Length && IsWhitespace(span[start]))
        {
            start++;
        }

        int end = span.Length - 1;
        while (end >= start && IsWhitespace(span[end]))
        {
            end--;
        }

        return span.Slice(start, end - start + 1);
    }

    /// <summary>
    /// The colon rules of a qualified name (none first or last, at most one, a name start after it), for a name that
    /// <see cref="SkipNameBytes"/> scanned and whose first byte is a name start: the remaining checks of
    /// <see cref="IsValidQualifiedName(ReadOnlySpan{byte})"/>.
    /// </summary>
    public static bool HasValidColons(ReadOnlySpan<byte> scannedName) => HasValidColons(scannedName, scannedName.IndexOf((byte)':'));

    /// <summary><see cref="HasValidColons(ReadOnlySpan{byte})"/> with the index of the first colon (or -1) already known.</summary>
    public static bool HasValidColons(ReadOnlySpan<byte> scannedName, int colon)
    {
        if (colon < 0)
        {
            return true;
        }

        return colon > 0 &&
            colon < scannedName.Length - 1 &&
            scannedName.Slice(colon + 1).IndexOf((byte)':') < 0 &&
            IsNameStartByte(scannedName[colon + 1]);
    }

    /// <summary>Validates an XML qualified name (NCName or prefix:NCName).</summary>
    public static bool IsValidQualifiedName(ReadOnlySpan<byte> name)
    {
        if (name.IsEmpty || !IsNameStartByte(name[0]) || name[0] == (byte)':')
        {
            return false;
        }

        int colons = 0;
        for (int i = 1; i < name.Length; i++)
        {
            byte b = name[i];
            if (!IsNameByte(b))
            {
                return false;
            }

            if (b == (byte)':')
            {
                if (++colons > 1 || i == name.Length - 1)
                {
                    return false;
                }

                if (!IsNameStartByte(name[i + 1]) || name[i + 1] == (byte)':')
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static bool IsValidQualifiedName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        // Fast path: pure ASCII names are validated without transcoding.
        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] >= 0x80)
            {
                return IsValidQualifiedName(Utf8Util.GetBytes(name));
            }
        }

        int colons = 0;
        char c0 = name[0];
        if (!IsNameStartByte((byte)c0) || c0 == ':')
        {
            return false;
        }

        for (int i = 1; i < name.Length; i++)
        {
            char c = name[i];
            if (!IsNameByte((byte)c))
            {
                return false;
            }

            if (c == ':')
            {
                if (++colons > 1 || i == name.Length - 1 || !IsNameStartByte((byte)name[i + 1]) || name[i + 1] == ':')
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static int IndexOfColon(ReadOnlySpan<byte> name) => name.IndexOf((byte)':');
}
