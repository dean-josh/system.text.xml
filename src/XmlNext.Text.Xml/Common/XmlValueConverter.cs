using System.Buffers;
using System.Buffers.Text;
using System.Globalization;

namespace XmlNext.Text.Xml;

/// <summary>
/// Formatting and parsing of primitive values using XML Schema compatible lexical forms
/// (invariant culture, <c>true</c>/<c>false</c>, <c>INF</c>/<c>-INF</c>/<c>NaN</c>, ISO 8601 dates). Numbers and booleans
/// are written and read exactly as <c>System.Xml.XmlConvert</c> writes and reads them.
/// Inputs to the parse methods must already be unescaped; surrounding whitespace is ignored.
/// </summary>
internal static class XmlValueConverter
{
    public const int MaxFormattedLength = 64;

    // ---------------------------------------------------------------- formatting

    public static int Format(long value, Span<byte> destination) => Utf8Formatter.TryFormat(value, destination, out int w) ? w : throw new InvalidOperationException();
    public static int Format(ulong value, Span<byte> destination) => Utf8Formatter.TryFormat(value, destination, out int w) ? w : throw new InvalidOperationException();
    public static int Format(int value, Span<byte> destination) => Utf8Formatter.TryFormat(value, destination, out int w) ? w : throw new InvalidOperationException();
    public static int Format(uint value, Span<byte> destination) => Utf8Formatter.TryFormat(value, destination, out int w) ? w : throw new InvalidOperationException();
    public static int Format(decimal value, Span<byte> destination) => Utf8Formatter.TryFormat(value, destination, out int w) ? w : throw new InvalidOperationException();
    public static int Format(Guid value, Span<byte> destination) => Utf8Formatter.TryFormat(value, destination, out int w) ? w : throw new InvalidOperationException();
    /// <summary>
    /// Formats as XmlSerializer does (<c>XmlConvert.ToString(value, XmlDateTimeSerializationMode.RoundtripKind)</c>):
    /// <c>yyyy-MM-ddTHH:mm:ss.FFFFFFFK</c>, the fraction without trailing zeros (as System.Text.Json writes it too).
    /// </summary>
    public static int Format(DateTime value, Span<byte> destination) =>
        Utf8Formatter.TryFormat(value, destination, out int w, new StandardFormat('O')) ? TrimFraction(destination, w) : throw new InvalidOperationException();

    /// <summary>
    /// Formats as XmlSerializer does (<c>XmlConvert.ToString(DateTimeOffset)</c>): <c>yyyy-MM-ddTHH:mm:ss.FFFFFFFzzz</c>,
    /// with <c>Z</c> for a zero offset.
    /// </summary>
    public static int Format(DateTimeOffset value, Span<byte> destination)
    {
        if (!Utf8Formatter.TryFormat(value, destination, out int w, new StandardFormat('O')))
        {
            throw new InvalidOperationException();
        }

        w = TrimFraction(destination, w);
        if (value.Offset == TimeSpan.Zero)
        {
            destination[w - 6] = (byte)'Z'; // "+00:00" at the end
            w -= 5;
        }

        return w;
    }

    /// <summary>Removes the trailing zeros of the 7-digit fraction of an 'O' formatted date (and the dot when it is all zeros).</summary>
    private static int TrimFraction(Span<byte> text, int length)
    {
        const int Dot = 19; // yyyy-MM-ddTHH:mm:ss
        if (length < Dot + 8 || text[Dot] != (byte)'.')
        {
            return length;
        }

        int end = Dot + 8; // one past the 7 digits
        int last = end;
        while (last > Dot + 1 && text[last - 1] == (byte)'0')
        {
            last--;
        }

        if (last == Dot + 1)
        {
            last = Dot; // no fraction left: drop the dot too
        }

        if (last == end)
        {
            return length;
        }

        text.Slice(end, length - end).CopyTo(text.Slice(last)); // the time zone suffix, if any
        return last + (length - end);
    }
    /// <summary>Formats as <c>xs:duration</c> (e.g. <c>PT1H30M</c>), as <c>System.Xml.Serialization.XmlSerializer</c> does.</summary>
    public static int Format(TimeSpan value, Span<byte> destination) => CopyAscii(System.Xml.XmlConvert.ToString(value), destination);

    public static int Format(bool value, Span<byte> destination)
    {
        ReadOnlySpan<byte> s = value ? XmlConstants.TrueBytes : XmlConstants.FalseBytes;
        s.CopyTo(destination);
        return s.Length;
    }

    public static int Format(double value, Span<byte> destination)
    {
        if (value == 0 && BitConverter.DoubleToInt64Bits(value) < 0) return Copy("-0"u8, destination); // as System.Xml writes it
        if (double.IsNaN(value)) return Copy(XmlConstants.NaNBytes, destination);
        if (double.IsPositiveInfinity(value)) return Copy(XmlConstants.PositiveInfinityBytes, destination);
        if (double.IsNegativeInfinity(value)) return Copy(XmlConstants.NegativeInfinityBytes, destination);
#if NETSTANDARD2_0
        return CopyAscii(value.ToString("R", CultureInfo.InvariantCulture), destination);
#else
        return value.TryFormat(destination, out int w, "R", CultureInfo.InvariantCulture) ? w : throw new InvalidOperationException();
#endif
    }

    public static int Format(float value, Span<byte> destination)
    {
        if (value == 0 && BitConverter.DoubleToInt64Bits(value) < 0) return Copy("-0"u8, destination); // as System.Xml writes it
        if (float.IsNaN(value)) return Copy(XmlConstants.NaNBytes, destination);
        if (float.IsPositiveInfinity(value)) return Copy(XmlConstants.PositiveInfinityBytes, destination);
        if (float.IsNegativeInfinity(value)) return Copy(XmlConstants.NegativeInfinityBytes, destination);
#if NETSTANDARD2_0
        return CopyAscii(value.ToString("R", CultureInfo.InvariantCulture), destination);
#else
        return value.TryFormat(destination, out int w, "R", CultureInfo.InvariantCulture) ? w : throw new InvalidOperationException();
#endif
    }

    private static int Copy(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        source.CopyTo(destination);
        return source.Length;
    }

    private static int CopyAscii(string s, Span<byte> destination)
    {
        for (int i = 0; i < s.Length; i++)
        {
            destination[i] = (byte)s[i];
        }

        return s.Length;
    }

    public static string FormatToString(double value)
    {
        Span<byte> buffer = stackalloc byte[MaxFormattedLength];
        return Utf8Util.GetString(buffer.Slice(0, Format(value, buffer)));
    }

    public static string FormatToString(float value)
    {
        Span<byte> buffer = stackalloc byte[MaxFormattedLength];
        return Utf8Util.GetString(buffer.Slice(0, Format(value, buffer)));
    }

    // ---------------------------------------------------------------- parsing
    //
    // Numbers and booleans are parsed exactly as System.Xml.XmlConvert parses them (the forms XmlSerializer accepts), so
    // documents that System.Xml reads are read the same way:
    //   * integers: the runtime's integer parser with AllowLeadingSign (signed types only) and leading/trailing white
    //     space; unsigned types take no sign;
    //   * decimal: also AllowDecimalPoint, no exponent;
    //   * float/double: trimmed of XML white space, "INF"/"-INF", otherwise the runtime's parser with sign, decimal point
    //     and exponent (it also takes NaN and the invariant Infinity names); a zero starting with '-' is -0;
    //   * boolean: "true", "false", "1", "0" (trimmed), nothing else.
    // Utf8Parser reads the common forms first (for integers, exactly the forms it accepts are accepted by System.Xml too,
    // except a '+' on unsigned types; for decimals see IsExactDecimal); anything else goes to the runtime's parser with
    // System.Xml's styles, which decides.

    private const NumberStyles SignedStyle = NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
    private const NumberStyles UnsignedStyle = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
    private const NumberStyles DecimalStyle = SignedStyle | NumberStyles.AllowDecimalPoint;
    private const NumberStyles DoubleStyle = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
    private const NumberStyles SingleStyle = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

    private static NumberFormatInfo Invariant => NumberFormatInfo.InvariantInfo;

    /// <summary>
    /// Whether <see cref="Utf8Parser"/>'s result for a decimal (fixed format: no exponent, as System.Xml) is certainly the
    /// runtime parser's: at most 28 digits (no rounding), no trailing fraction zeros (whose scale must be kept, "1.50"), and
    /// not a negative zero (whose sign bit the runtime parser decides). Other forms go to the runtime parser.
    /// </summary>
    private static bool IsExactDecimal(ReadOnlySpan<byte> utf8, decimal value) =>
        utf8.Length <= 29 &&
        (utf8[utf8.Length - 1] != (byte)'0' || utf8.IndexOf((byte)'.') < 0) &&
        (value != 0 || utf8[0] != (byte)'-');

#if NETSTANDARD2_0
    private static string Text(ReadOnlySpan<byte> utf8) => Utf8Util.GetString(utf8);
#endif

    public static bool TryParse(ReadOnlySpan<byte> utf8, out int value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed) && consumed == trimmed.Length)
        {
            return true;
        }

#if NETSTANDARD2_0
        return int.TryParse(Text(utf8), SignedStyle, Invariant, out value);
#else
        return int.TryParse(utf8, SignedStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out long value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed) && consumed == trimmed.Length)
        {
            return true;
        }

#if NETSTANDARD2_0
        return long.TryParse(Text(utf8), SignedStyle, Invariant, out value);
#else
        return long.TryParse(utf8, SignedStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out short value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed) && consumed == trimmed.Length)
        {
            return true;
        }

#if NETSTANDARD2_0
        return short.TryParse(Text(utf8), SignedStyle, Invariant, out value);
#else
        return short.TryParse(utf8, SignedStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out sbyte value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed) && consumed == trimmed.Length)
        {
            return true;
        }

#if NETSTANDARD2_0
        return sbyte.TryParse(Text(utf8), SignedStyle, Invariant, out value);
#else
        return sbyte.TryParse(utf8, SignedStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out uint value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed) && consumed == trimmed.Length && trimmed[0] != (byte)'+')
        {
            return true;
        }

#if NETSTANDARD2_0
        return uint.TryParse(Text(utf8), UnsignedStyle, Invariant, out value);
#else
        return uint.TryParse(utf8, UnsignedStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out ulong value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed) && consumed == trimmed.Length && trimmed[0] != (byte)'+')
        {
            return true;
        }

#if NETSTANDARD2_0
        return ulong.TryParse(Text(utf8), UnsignedStyle, Invariant, out value);
#else
        return ulong.TryParse(utf8, UnsignedStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out ushort value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed) && consumed == trimmed.Length && trimmed[0] != (byte)'+')
        {
            return true;
        }

#if NETSTANDARD2_0
        return ushort.TryParse(Text(utf8), UnsignedStyle, Invariant, out value);
#else
        return ushort.TryParse(utf8, UnsignedStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out byte value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed) && consumed == trimmed.Length && trimmed[0] != (byte)'+')
        {
            return true;
        }

#if NETSTANDARD2_0
        return byte.TryParse(Text(utf8), UnsignedStyle, Invariant, out value);
#else
        return byte.TryParse(utf8, UnsignedStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out decimal value)
    {
        ReadOnlySpan<byte> trimmed = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(trimmed, out value, out int consumed, 'F') && consumed == trimmed.Length && IsExactDecimal(trimmed, value))
        {
            return true;
        }

#if NETSTANDARD2_0
        return decimal.TryParse(Text(utf8), DecimalStyle, Invariant, out value);
#else
        return decimal.TryParse(utf8, DecimalStyle, Invariant, out value);
#endif
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out double value)
    {
        utf8 = XmlCharacters.Trim(utf8);
        if (utf8.SequenceEqual(XmlConstants.PositiveInfinityBytes))
        {
            value = double.PositiveInfinity;
            return true;
        }

        if (utf8.SequenceEqual(XmlConstants.NegativeInfinityBytes))
        {
            value = double.NegativeInfinity;
            return true;
        }

#if NETSTANDARD2_0
        if (!double.TryParse(Text(utf8), DoubleStyle, Invariant, out value))
#else
        if (!double.TryParse(utf8, DoubleStyle, Invariant, out value))
#endif
        {
            return false;
        }

        if (value == 0 && utf8[0] == (byte)'-')
        {
            value = -0d;
        }

        return true;
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out float value)
    {
        utf8 = XmlCharacters.Trim(utf8);
        if (utf8.SequenceEqual(XmlConstants.PositiveInfinityBytes))
        {
            value = float.PositiveInfinity;
            return true;
        }

        if (utf8.SequenceEqual(XmlConstants.NegativeInfinityBytes))
        {
            value = float.NegativeInfinity;
            return true;
        }

#if NETSTANDARD2_0
        if (!float.TryParse(Text(utf8), SingleStyle, Invariant, out value))
#else
        if (!float.TryParse(utf8, SingleStyle, Invariant, out value))
#endif
        {
            return false;
        }

        if (value == 0 && utf8[0] == (byte)'-')
        {
            value = -0f;
        }

        return true;
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out bool value)
    {
        utf8 = XmlCharacters.Trim(utf8);
        if (utf8.SequenceEqual(XmlConstants.TrueBytes) || (utf8.Length == 1 && utf8[0] == (byte)'1'))
        {
            value = true;
            return true;
        }

        value = false;
        return utf8.SequenceEqual(XmlConstants.FalseBytes) || (utf8.Length == 1 && utf8[0] == (byte)'0');
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out Guid value)
    {
        utf8 = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(utf8, out value, out int consumed) && consumed == utf8.Length)
        {
            return true;
        }

        return Guid.TryParse(Utf8Util.GetString(utf8), out value);
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out DateTime value)
    {
        utf8 = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(utf8, out value, out int consumed, 'O') && consumed == utf8.Length)
        {
            return true;
        }

        return DateTime.TryParse(Utf8Util.GetString(utf8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out value);
    }

    public static bool TryParse(ReadOnlySpan<byte> utf8, out DateTimeOffset value)
    {
        utf8 = XmlCharacters.Trim(utf8);
        if (Utf8Parser.TryParse(utf8, out value, out int consumed, 'O') && consumed == utf8.Length)
        {
            return true;
        }

        return DateTimeOffset.TryParse(Utf8Util.GetString(utf8), CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    /// <summary>Parses <c>xs:duration</c>; the .NET constant format (<c>01:30:00</c>) is accepted as well.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8, out TimeSpan value)
    {
        utf8 = XmlCharacters.Trim(utf8);
        if (!utf8.IsEmpty && (utf8[0] == (byte)'P' || (utf8.Length > 1 && utf8[0] == (byte)'-' && utf8[1] == (byte)'P')))
        {
            try
            {
                value = System.Xml.XmlConvert.ToTimeSpan(Utf8Util.GetString(utf8));
                return true;
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                value = default;
                return false;
            }
        }

        if (Utf8Parser.TryParse(utf8, out value, out int consumed) && consumed == utf8.Length)
        {
            return true;
        }

        return TimeSpan.TryParse(Utf8Util.GetString(utf8), CultureInfo.InvariantCulture, out value);
    }
}
