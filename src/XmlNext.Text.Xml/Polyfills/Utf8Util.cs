using System.Runtime.InteropServices;

namespace XmlNext.Text.Xml;

/// <summary>
/// UTF-8 / UTF-16 transcoding helpers that work on both netstandard2.0 and modern .NET.
/// All conversions are strict: invalid input throws instead of being silently replaced.
/// </summary>
internal static class Utf8Util
{
    internal static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static string GetString(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
        {
            return string.Empty;
        }

        try
        {
#if NETSTANDARD2_0
            unsafe
            {
                fixed (byte* p = &MemoryMarshal.GetReference(utf8))
                {
                    return Strict.GetString(p, utf8.Length);
                }
            }
#else
            return Strict.GetString(utf8);
#endif
        }
        catch (DecoderFallbackException ex)
        {
            throw new XmlException("The input contains invalid UTF-8 bytes.", ex);
        }
    }

    public static int GetByteCount(ReadOnlySpan<char> chars)
    {
        if (chars.IsEmpty)
        {
            return 0;
        }

        try
        {
#if NETSTANDARD2_0
            unsafe
            {
                fixed (char* p = &MemoryMarshal.GetReference(chars))
                {
                    return Strict.GetByteCount(p, chars.Length);
                }
            }
#else
            return Strict.GetByteCount(chars);
#endif
        }
        catch (EncoderFallbackException ex)
        {
            throw new ArgumentException("The input contains invalid UTF-16 (an unpaired surrogate).", ex);
        }
    }

    /// <summary>Transcodes <paramref name="chars"/> into <paramref name="destination"/>, which must be large enough.</summary>
    public static int GetBytes(ReadOnlySpan<char> chars, Span<byte> destination)
    {
        if (chars.IsEmpty)
        {
            return 0;
        }

        try
        {
#if NETSTANDARD2_0
            unsafe
            {
                fixed (char* pc = &MemoryMarshal.GetReference(chars))
                fixed (byte* pb = &MemoryMarshal.GetReference(destination))
                {
                    return Strict.GetBytes(pc, chars.Length, pb, destination.Length);
                }
            }
#else
            return Strict.GetBytes(chars, destination);
#endif
        }
        catch (EncoderFallbackException ex)
        {
            throw new ArgumentException("The input contains invalid UTF-16 (an unpaired surrogate).", ex);
        }
    }

    public static byte[] GetBytes(string value)
    {
        if (value.Length == 0)
        {
            return [];
        }

        try
        {
            return Strict.GetBytes(value);
        }
        catch (EncoderFallbackException ex)
        {
            throw new ArgumentException("The input contains invalid UTF-16 (an unpaired surrogate).", ex);
        }
    }

    /// <summary>Compares UTF-8 bytes with a UTF-16 string for ordinal equality without allocating for ASCII.</summary>
    public static bool EqualsString(ReadOnlySpan<byte> utf8, string? value)
    {
        if (value is null)
        {
            return false;
        }

        if (utf8.Length == value.Length)
        {
            int i = 0;
            for (; i < utf8.Length; i++)
            {
                byte b = utf8[i];
                if (b >= 0x80 || value[i] >= 0x80)
                {
                    break;
                }

                if (b != value[i])
                {
                    return false;
                }
            }

            if (i == utf8.Length)
            {
                return true;
            }
        }
        else if (utf8.Length < value.Length || utf8.Length > value.Length * 3)
        {
            return false;
        }

        return utf8.SequenceEqual(GetBytes(value));
    }

    /// <summary>Upper bound of UTF-8 bytes needed for <paramref name="charCount"/> UTF-16 chars.</summary>
    public static int MaxByteCount(int charCount) => checked(charCount * 3);
}
