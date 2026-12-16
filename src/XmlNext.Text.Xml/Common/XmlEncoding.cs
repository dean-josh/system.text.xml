using System.Buffers;

namespace XmlNext.Text.Xml;

/// <summary>
/// Detects the character encoding of an XML document (byte order mark, the first bytes of the document and the
/// <c>encoding</c> pseudo-attribute, as described in Appendix F of the XML 1.0 specification) and converts
/// documents to UTF-8 for <see cref="Utf8XmlReader"/>.
/// </summary>
/// <remarks>
/// The library processes XML as UTF-8. UTF-8 input (by far the most common) is used as-is without copying; other
/// encodings are transcoded once at the boundary. Legacy code pages such as windows-1252 require
/// <c>Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)</c> on .NET (Core).
/// </remarks>
public static class XmlEncoding
{
    private static readonly UTF8Encoding s_utf8 = Utf8Util.Strict;

    /// <summary>Detects the encoding of <paramref name="xml"/>. Returns UTF-8 when nothing indicates otherwise.</summary>
    /// <exception cref="XmlException">The byte order mark, the first bytes and the declaration contradict each other, or the declared encoding is not available.</exception>
    public static Encoding Detect(ReadOnlySpan<byte> xml) => Detect(xml, out _);

    /// <summary>Detects the encoding and the length of the byte order mark (0 when there is none).</summary>
    public static Encoding Detect(ReadOnlySpan<byte> xml, out int preambleLength)
    {
        preambleLength = 0;
        if (xml.Length >= 4)
        {
            if (xml[0] == 0x00 && xml[1] == 0x00 && xml[2] == 0xFE && xml[3] == 0xFF) { preambleLength = 4; return Utf32(bigEndian: true); }
            if (xml[0] == 0xFF && xml[1] == 0xFE && xml[2] == 0x00 && xml[3] == 0x00) { preambleLength = 4; return Utf32(bigEndian: false); }
        }

        if (xml.Length >= 3 && xml[0] == 0xEF && xml[1] == 0xBB && xml[2] == 0xBF)
        {
            preambleLength = 3;
            CheckDeclaredEncoding(xml.Slice(3), isUtf8: true);
            return s_utf8;
        }

        if (xml.Length >= 2)
        {
            if (xml[0] == 0xFE && xml[1] == 0xFF) { preambleLength = 2; return Utf16(bigEndian: true); }
            if (xml[0] == 0xFF && xml[1] == 0xFE) { preambleLength = 2; return Utf16(bigEndian: false); }
        }

        if (xml.Length >= 4)
        {
            // No byte order mark: recognise '<' / '<?' in the wider encodings.
            if (xml[0] == 0x3C && xml[1] == 0x00 && xml[2] == 0x00 && xml[3] == 0x00) return Utf32(bigEndian: false);
            if (xml[0] == 0x00 && xml[1] == 0x00 && xml[2] == 0x00 && xml[3] == 0x3C) return Utf32(bigEndian: true);
            if (xml[0] == 0x3C && xml[1] == 0x00 && xml[2] == 0x3F && xml[3] == 0x00) return Utf16(bigEndian: false);
            if (xml[0] == 0x00 && xml[1] == 0x3C && xml[2] == 0x00 && xml[3] == 0x3F) return Utf16(bigEndian: true);
        }

        // ASCII-compatible: the declaration (if any) names the encoding.
        return CheckDeclaredEncoding(xml, isUtf8: false) ?? s_utf8;
    }

    /// <summary>
    /// Returns the encoding named by the declaration of an ASCII-compatible document, null for UTF-8 or when there is no declaration.
    /// </summary>
    private static Encoding? CheckDeclaredEncoding(ReadOnlySpan<byte> xml, bool isUtf8)
    {
        string? name = XmlPrologParser.ReadDeclaredEncoding(xml);
        if (name is null)
        {
            return null;
        }

        switch (name.ToLowerInvariant())
        {
            case "utf-8":
            case "utf8":
            case "us-ascii":
            case "ascii":
                return null; // ASCII is a subset of UTF-8
            case "utf-16":
            case "utf-16le":
            case "utf-16be":
            case "unicode":
            case "utf-32":
            case "ucs-2":
            case "ucs-4":
                throw new XmlException($"The document declares encoding '{name}' but is not encoded with it (no byte order mark and the first bytes are single-byte characters).");
        }

        if (isUtf8)
        {
            throw new XmlException($"The document starts with a UTF-8 byte order mark but declares encoding '{name}'.");
        }

        try
        {
            return Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (ArgumentException ex)
        {
            throw new XmlException(
                $"The declared encoding '{name}' is not available. On .NET (Core), legacy code pages require Encoding.RegisterProvider(CodePagesEncodingProvider.Instance) from the System.Text.Encoding.CodePages package.",
                ex);
        }
    }

    private static Encoding Utf16(bool bigEndian) => new UnicodeEncoding(bigEndian, byteOrderMark: false, throwOnInvalidBytes: true);

    private static Encoding Utf32(bool bigEndian) => new UTF32Encoding(bigEndian, byteOrderMark: false, throwOnInvalidCharacters: true);

    /// <summary>Converts an XML document in any supported encoding to UTF-8 (returns a copy).</summary>
    public static byte[] ToUtf8(ReadOnlySpan<byte> xml)
    {
        Encoding encoding = Detect(xml, out int preamble);
        if (encoding is UTF8Encoding)
        {
            return xml.ToArray();
        }

        return Transcode(xml.Slice(preamble), encoding);
    }

    /// <summary>
    /// Returns <paramref name="xml"/> itself when it is UTF-8; otherwise transcodes it into a buffer rented from
    /// <see cref="ArrayPool{T}.Shared"/> (<paramref name="rented"/>), which the caller must release with
    /// <see cref="ReturnPooled"/> once parsing is finished. No per-call array is allocated for non-UTF-8 input.
    /// </summary>
    internal static ReadOnlySpan<byte> ToUtf8Pooled(ReadOnlySpan<byte> xml, out byte[]? rented, out int length)
    {
        rented = null;
        length = 0;
        Encoding encoding = Detect(xml, out int preamble);
        if (encoding is UTF8Encoding)
        {
            return xml;
        }

        ReadOnlySpan<byte> source = xml.Slice(preamble);
        char[] chars = ArrayPool<char>.Shared.Rent(Math.Max(1, encoding.GetMaxCharCount(source.Length)));
        try
        {
            int charCount = GetChars(encoding, source, chars);
            rented = ArrayPool<byte>.Shared.Rent(Math.Max(1, Utf8Util.MaxByteCount(charCount)));
            length = Utf8Util.GetBytes(new ReadOnlySpan<char>(chars, 0, charCount), rented);
            return new ReadOnlySpan<byte>(rented, 0, length);
        }
        finally
        {
            chars.AsSpan().Clear();
            ArrayPool<char>.Shared.Return(chars);
        }
    }

    /// <summary>Clears the used part of a buffer from <see cref="ToUtf8Pooled(ReadOnlySpan{byte}, out byte[], out int)"/> and returns it to the pool.</summary>
    internal static void ReturnPooled(byte[]? rented, int length)
    {
        if (rented is not null)
        {
            rented.AsSpan(0, length).Clear(); // the document may contain sensitive data
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Returns UTF-8 bytes for <paramref name="xml"/>: the input itself when it is already UTF-8, otherwise a pooled
    /// buffer (returned via <paramref name="rented"/>, which the caller must give back to <see cref="ArrayPool{T}.Shared"/>).
    /// </summary>
    internal static ReadOnlyMemory<byte> ToUtf8Pooled(ReadOnlyMemory<byte> xml, out byte[]? rented)
    {
        rented = null;
        Encoding encoding = Detect(xml.Span, out int preamble);
        if (encoding is UTF8Encoding)
        {
            return xml;
        }

        ReadOnlySpan<byte> source = xml.Span.Slice(preamble);
        char[] chars = ArrayPool<char>.Shared.Rent(Math.Max(1, encoding.GetMaxCharCount(source.Length)));
        try
        {
            int charCount = GetChars(encoding, source, chars);
            rented = ArrayPool<byte>.Shared.Rent(Math.Max(1, Utf8Util.MaxByteCount(charCount)));
            int byteCount = Utf8Util.GetBytes(new ReadOnlySpan<char>(chars, 0, charCount), rented);
            return new ReadOnlyMemory<byte>(rented, 0, byteCount);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(chars);
        }
    }

    private static byte[] Transcode(ReadOnlySpan<byte> source, Encoding encoding)
    {
        char[] chars = ArrayPool<char>.Shared.Rent(Math.Max(1, encoding.GetMaxCharCount(source.Length)));
        try
        {
            int charCount = GetChars(encoding, source, chars);
            var result = new byte[Utf8Util.GetByteCount(new ReadOnlySpan<char>(chars, 0, charCount))];
            Utf8Util.GetBytes(new ReadOnlySpan<char>(chars, 0, charCount), result);
            return result;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(chars);
        }
    }

    private static int GetChars(Encoding encoding, ReadOnlySpan<byte> source, char[] destination)
    {
        if (source.IsEmpty)
        {
            return 0;
        }

        try
        {
#if NETSTANDARD2_0
            unsafe
            {
                fixed (byte* pb = &System.Runtime.InteropServices.MemoryMarshal.GetReference(source))
                fixed (char* pc = destination)
                {
                    return encoding.GetChars(pb, source.Length, pc, destination.Length);
                }
            }
#else
            return encoding.GetChars(source, destination);
#endif
        }
        catch (DecoderFallbackException ex)
        {
            throw new XmlException($"The input is not valid {encoding.WebName}.", ex);
        }
    }

    /// <summary>True when the bytes look like UTF-16 or UTF-32 (used to give a helpful error in <see cref="Utf8XmlReader"/>).</summary>
    internal static bool LooksLikeWideEncoding(ReadOnlySpan<byte> xml) =>
        xml.Length >= 2 &&
        ((xml[0] == 0xFF && xml[1] == 0xFE) || (xml[0] == 0xFE && xml[1] == 0xFF) ||
         (xml[0] == 0x3C && xml[1] == 0x00) || (xml[0] == 0x00 && xml[1] == 0x3C) ||
         (xml.Length >= 4 && xml[0] == 0x00 && xml[1] == 0x00 && (xml[2] == 0x00 || xml[2] == 0xFE)));
}
