using System.Globalization;

namespace XmlNext.Text.Xml;

/// <summary>Specifies how <see cref="DateTime"/> values are converted. Same members as <c>System.Xml.XmlDateTimeSerializationMode</c>.</summary>
public enum XmlDateTimeSerializationMode
{
    /// <summary>Treat as local time; UTC values are converted to local time.</summary>
    Local = 0,
    /// <summary>Treat as UTC; local values are converted to UTC.</summary>
    Utc = 1,
    /// <summary>Treat as local time when converting to a string; ignore time zone information when parsing.</summary>
    Unspecified = 2,
    /// <summary>Preserve the time zone information (the <see cref="DateTime.Kind"/>).</summary>
    RoundtripKind = 3,
}

/// <summary>
/// Converts between .NET values and their XML Schema lexical forms, and encodes and checks XML names.
/// A drop-in counterpart of <c>System.Xml.XmlConvert</c>, plus UTF-8 <c>TryParse</c> / <c>TryFormat</c> overloads.
/// </summary>
/// <remarks>
/// The formats are the ones <see cref="XmlSerializer"/> uses: <c>true</c>/<c>false</c>, invariant numbers,
/// <c>INF</c>/<c>-INF</c>/<c>NaN</c>, ISO 8601 date-times and <c>xs:duration</c> for <see cref="TimeSpan"/>.
/// Numbers and booleans are parsed and written exactly as <c>System.Xml.XmlConvert</c> does (same accepted forms, same
/// results), so values System.Xml reads are read the same way. Parsing ignores surrounding whitespace and accepts
/// <c>1</c>/<c>0</c> for booleans.
/// </remarks>
public static class XmlConvert
{
    // The styles System.Xml.XmlConvert uses: signed types take a sign, unsigned types do not, decimals take no exponent.
    private const NumberStyles IntegerStyle = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign;
    private const NumberStyles UnsignedStyle = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
    private const NumberStyles DecimalStyle = IntegerStyle | NumberStyles.AllowDecimalPoint;

    // ------------------------------------------------------------------ names

    /// <summary>Encodes characters that are not valid in an XML name as <c>_xHHHH_</c>.</summary>
    public static string? EncodeName(string? name) => System.Xml.XmlConvert.EncodeName(name);

    /// <summary>Like <see cref="EncodeName"/>, but also encodes the colon (the result is an NCName).</summary>
    public static string? EncodeLocalName(string? name) => System.Xml.XmlConvert.EncodeLocalName(name);

    /// <summary>Encodes characters that are not valid in an NMTOKEN.</summary>
    public static string? EncodeNmToken(string? name) => System.Xml.XmlConvert.EncodeNmToken(name);

    /// <summary>Decodes <c>_xHHHH_</c> sequences produced by <see cref="EncodeName"/>.</summary>
    public static string? DecodeName(string? name) => System.Xml.XmlConvert.DecodeName(name);

    /// <summary>Returns <paramref name="name"/> when it is a valid XML name; otherwise throws <see cref="XmlException"/>.</summary>
    public static string VerifyName(string name) => Verify(name, System.Xml.XmlConvert.VerifyName);

    /// <summary>Returns <paramref name="name"/> when it is a valid NCName (a name without a colon); otherwise throws <see cref="XmlException"/>.</summary>
    public static string VerifyNCName(string name) => Verify(name, System.Xml.XmlConvert.VerifyNCName);

    /// <summary>Returns <paramref name="token"/> when it is a valid NMTOKEN; otherwise throws <see cref="XmlException"/>.</summary>
    public static string VerifyNMTOKEN(string token) => Verify(token, System.Xml.XmlConvert.VerifyNMTOKEN);

    /// <summary>Returns <paramref name="content"/> when every character is a legal XML character; otherwise throws <see cref="XmlException"/>.</summary>
    public static string VerifyXmlChars(string content) => Verify(content, System.Xml.XmlConvert.VerifyXmlChars);

    /// <summary>Returns true when <paramref name="name"/> is a valid qualified name (<c>NCName</c> or <c>prefix:NCName</c>).</summary>
    public static bool IsValidQualifiedName(string? name) => name is not null && XmlCharacters.IsValidQualifiedName(name) && Succeeds(name, System.Xml.XmlConvert.VerifyName);

    /// <summary>Returns true when <paramref name="ch"/> is a legal XML character.</summary>
    public static bool IsXmlChar(char ch) => System.Xml.XmlConvert.IsXmlChar(ch);

    /// <summary>Returns true when the surrogate pair is a legal XML character.</summary>
    public static bool IsXmlSurrogatePair(char lowChar, char highChar) => System.Xml.XmlConvert.IsXmlSurrogatePair(lowChar, highChar);

    /// <summary>Returns true for the XML whitespace characters (space, tab, CR, LF).</summary>
    public static bool IsWhitespaceChar(char ch) => XmlCharacters.IsWhitespace(ch);

    /// <summary>Returns true when <paramref name="ch"/> can start an NCName.</summary>
    public static bool IsStartNCNameChar(char ch) => System.Xml.XmlConvert.IsStartNCNameChar(ch);

    /// <summary>Returns true when <paramref name="ch"/> can appear in an NCName.</summary>
    public static bool IsNCNameChar(char ch) => System.Xml.XmlConvert.IsNCNameChar(ch);

    private static string Verify(string name, Func<string, string> verify)
    {
        ArgumentNullException.ThrowIfNull(name);

        try
        {
            return verify(name);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new XmlException(ex.Message, ex);
        }
    }

    private static bool Succeeds(string name, Func<string, string> verify)
    {
        try
        {
            verify(name);
            return true;
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ to string

    /// <summary>Converts to <c>true</c> or <c>false</c>.</summary>
    public static string ToString(bool value) => value ? "true" : "false";

    /// <summary>Converts to the invariant character.</summary>
    public static string ToString(char value) => value.ToString();

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(sbyte value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(byte value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(short value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(ushort value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(uint value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(ulong value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts using the invariant culture.</summary>
    public static string ToString(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Converts to the shortest round-trippable form; infinities are <c>INF</c>/<c>-INF</c>.</summary>
    public static string ToString(double value) => XmlValueConverter.FormatToString(value);

    /// <summary>Converts to the shortest round-trippable form; infinities are <c>INF</c>/<c>-INF</c>.</summary>
    public static string ToString(float value) => XmlValueConverter.FormatToString(value);

    /// <summary>Converts to the <c>D</c> format (<c>xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx</c>).</summary>
    public static string ToString(Guid value) => value.ToString("D");

    /// <summary>Converts to ISO 8601 (round-trip <c>O</c> format), as the serializer writes it.</summary>
    public static string ToString(DateTimeOffset value) => Format(value);

    /// <summary>Converts to ISO 8601 according to <paramref name="dateTimeOption"/>.</summary>
    public static string ToString(DateTime value, XmlDateTimeSerializationMode dateTimeOption) =>
        System.Xml.XmlConvert.ToString(value, (System.Xml.XmlDateTimeSerializationMode)dateTimeOption);

    /// <summary>Converts to ISO 8601 (round-trip <c>O</c> format), keeping the <see cref="DateTime.Kind"/>, as the serializer writes it.</summary>
    public static string ToString(DateTime value) => Format(value);

    /// <summary>Converts to <c>xs:duration</c>, e.g. <c>PT1H30M</c>.</summary>
    public static string ToString(TimeSpan value) => System.Xml.XmlConvert.ToString(value);

    // The obsolete ToString(DateTime) keeps its 7-digit fraction (the round-trip "O" format).
    private static string Format(DateTime value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static string Format(DateTimeOffset value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        return Utf8Util.GetString(buffer.Slice(0, XmlValueConverter.Format(value, buffer)));
    }

    // ------------------------------------------------------------------ from string

    /// <summary>Parses <c>true</c>, <c>false</c>, <c>1</c> or <c>0</c>.</summary>
    /// <exception cref="FormatException">The value is not a valid boolean.</exception>
    public static bool ToBoolean(string s) => Parse(s, static (ReadOnlySpan<byte> u, out bool v) => XmlValueConverter.TryParse(u, out v), "boolean");

    /// <summary>Parses a single character.</summary>
    public static char ToChar(string s)
    {
        ArgumentNullException.ThrowIfNull(s);

        return s.Length == 1 ? s[0] : throw new FormatException($"'{s}' is not a valid char value.");
    }

    /// <summary>Parses an invariant integer.</summary>
    public static sbyte ToSByte(string s) => sbyte.Parse(NotNull(s), IntegerStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an invariant integer.</summary>
    public static byte ToByte(string s) => byte.Parse(NotNull(s), UnsignedStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an invariant integer.</summary>
    public static short ToInt16(string s) => short.Parse(NotNull(s), IntegerStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an invariant integer.</summary>
    public static ushort ToUInt16(string s) => ushort.Parse(NotNull(s), UnsignedStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an invariant integer.</summary>
    public static int ToInt32(string s) => int.Parse(NotNull(s), IntegerStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an invariant integer.</summary>
    public static uint ToUInt32(string s) => uint.Parse(NotNull(s), UnsignedStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an invariant integer.</summary>
    public static long ToInt64(string s) => long.Parse(NotNull(s), IntegerStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an invariant integer.</summary>
    public static ulong ToUInt64(string s) => ulong.Parse(NotNull(s), UnsignedStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an invariant decimal number (no exponent, as in <c>xs:decimal</c>).</summary>
    public static decimal ToDecimal(string s) => decimal.Parse(NotNull(s), DecimalStyle, CultureInfo.InvariantCulture);

    /// <summary>Parses an <c>xs:double</c>, including <c>INF</c>, <c>-INF</c> and <c>NaN</c>.</summary>
    public static double ToDouble(string s) => Parse(s, static (ReadOnlySpan<byte> u, out double v) => XmlValueConverter.TryParse(u, out v), "double");

    /// <summary>Parses an <c>xs:float</c>, including <c>INF</c>, <c>-INF</c> and <c>NaN</c>.</summary>
    public static float ToSingle(string s) => Parse(s, static (ReadOnlySpan<byte> u, out float v) => XmlValueConverter.TryParse(u, out v), "float");

    /// <summary>Parses a GUID.</summary>
    public static Guid ToGuid(string s) => Parse(s, static (ReadOnlySpan<byte> u, out Guid v) => XmlValueConverter.TryParse(u, out v), "Guid");

    /// <summary>Parses an ISO 8601 date-time, keeping the time zone information.</summary>
    public static DateTimeOffset ToDateTimeOffset(string s) => Parse(s, static (ReadOnlySpan<byte> u, out DateTimeOffset v) => XmlValueConverter.TryParse(u, out v), "DateTimeOffset");

    /// <summary>Parses an ISO 8601 date-time (<c>xs:dateTime</c>, <c>xs:date</c>, ...) according to <paramref name="dateTimeOption"/>.</summary>
    public static DateTime ToDateTime(string s, XmlDateTimeSerializationMode dateTimeOption)
    {
        try
        {
            return System.Xml.XmlConvert.ToDateTime(NotNull(s), (System.Xml.XmlDateTimeSerializationMode)dateTimeOption);
        }
        catch (FormatException)
        {
            // Also accept the forms the serializer reads (any ISO 8601 / round-trip value).
            DateTime value = Parse(s, static (ReadOnlySpan<byte> u, out DateTime v) => XmlValueConverter.TryParse(u, out v), "DateTime");
            return dateTimeOption switch
            {
                XmlDateTimeSerializationMode.Local => value.Kind == DateTimeKind.Local ? value : value.Kind == DateTimeKind.Utc ? value.ToLocalTime() : DateTime.SpecifyKind(value, DateTimeKind.Local),
                XmlDateTimeSerializationMode.Utc => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime(),
                XmlDateTimeSerializationMode.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Unspecified),
                _ => value,
            };
        }
    }

    /// <summary>Parses an ISO 8601 date-time, keeping the <see cref="DateTime.Kind"/>, as the serializer reads it.</summary>
    public static DateTime ToDateTime(string s) => Parse(s, static (ReadOnlySpan<byte> u, out DateTime v) => XmlValueConverter.TryParse(u, out v), "DateTime");

    /// <summary>Parses an <c>xs:duration</c> such as <c>PT1H30M</c> or <c>-P2D</c>.</summary>
    public static TimeSpan ToTimeSpan(string s) => System.Xml.XmlConvert.ToTimeSpan(NotNull(s).Trim());

    private delegate bool Utf8TryParse<T>(ReadOnlySpan<byte> utf8, out T value);

    private static T Parse<T>(string s, Utf8TryParse<T> tryParse, string typeName)
    {
        ArgumentNullException.ThrowIfNull(s);

        return tryParse(Utf8Util.GetBytes(s), out T value) ? value : throw new FormatException($"'{s}' is not a valid {typeName} value.");
    }

    private static string NotNull(string s, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(s))] string? paramName = null) =>
        s ?? throw new ArgumentNullException(paramName);

    // ------------------------------------------------------------------ UTF-8

    /// <summary>Parses an unescaped UTF-8 <c>xs:boolean</c>.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out bool value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 integer.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out int value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 integer.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out long value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 integer.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out uint value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 integer.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ulong value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 <c>xs:decimal</c>.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out decimal value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 <c>xs:double</c>.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out double value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 <c>xs:float</c>.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out float value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 GUID.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out Guid value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 ISO 8601 date-time.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out DateTime value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Parses an unescaped UTF-8 ISO 8601 date-time with offset.</summary>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out DateTimeOffset value) => XmlValueConverter.TryParse(utf8Text, out value);

    /// <summary>Formats as UTF-8 (<c>true</c>/<c>false</c>).</summary>
    public static bool TryFormat(bool value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    /// <summary>Formats as UTF-8 using the invariant culture.</summary>
    public static bool TryFormat(int value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    /// <summary>Formats as UTF-8 using the invariant culture.</summary>
    public static bool TryFormat(long value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    /// <summary>Formats as UTF-8 using the invariant culture.</summary>
    public static bool TryFormat(decimal value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    /// <summary>Formats as UTF-8 (shortest round-trippable form; <c>INF</c>/<c>-INF</c>/<c>NaN</c>).</summary>
    public static bool TryFormat(double value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    /// <summary>Formats as UTF-8 (shortest round-trippable form; <c>INF</c>/<c>-INF</c>/<c>NaN</c>).</summary>
    public static bool TryFormat(float value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    /// <summary>Formats as UTF-8 ISO 8601, as <c>System.Xml.XmlConvert</c>'s round-trip form (fraction without trailing zeros).</summary>
    public static bool TryFormat(DateTime value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    /// <summary>Formats as UTF-8 ISO 8601, as <c>System.Xml.XmlConvert</c>'s round-trip form (fraction without trailing zeros).</summary>
    public static bool TryFormat(DateTimeOffset value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    /// <summary>Formats as UTF-8 (<c>D</c> format).</summary>
    public static bool TryFormat(Guid value, Span<byte> destination, out int bytesWritten) =>
        TryCopy(stackalloc byte[XmlValueConverter.MaxFormattedLength], static (v, b) => XmlValueConverter.Format(v, b), value, destination, out bytesWritten);

    private delegate int SpanFormatter<T>(T value, Span<byte> buffer);

    /// <summary>Formats into a scratch buffer large enough for any value, then copies when the destination is large enough.</summary>
    private static bool TryCopy<T>(Span<byte> scratch, SpanFormatter<T> format, T value, Span<byte> destination, out int bytesWritten)
    {
        int length = format(value, scratch);
        if (length > destination.Length)
        {
            bytesWritten = 0;
            return false;
        }

        scratch.Slice(0, length).CopyTo(destination);
        bytesWritten = length;
        return true;
    }
}
