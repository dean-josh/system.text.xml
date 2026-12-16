using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>
/// The XML Schema built-in types of the <c>DataType</c> of <see cref="XmlElementAttribute"/> and the other member
/// attributes, beyond those that map to a .NET type one to one: the string-derived types, the integer family, the partial
/// dates (<c>gYear</c> ...), <c>duration</c> and <c>anySimpleType</c>.
/// </summary>
/// <remarks>
/// Values of string members are kept as written unless <see cref="XmlSerializerOptions.ValidateDataTypes"/> is set (as
/// System.Xml's XmlSerializer does); then the schema's whitespace rule is applied on read and the lexical rules of the type
/// are checked on read and write.
/// </remarks>
internal static class XsdDataTypes
{
    /// <summary>The kinds of the integer family, by the sign their values must have.</summary>
    internal enum IntegerKind
    {
        Integer,
        PositiveInteger,
        NonNegativeInteger,
        NegativeInteger,
        NonPositiveInteger,
    }

    public static bool TryGetIntegerKind(string dataType, out IntegerKind kind)
    {
        switch (dataType)
        {
            case "integer": kind = IntegerKind.Integer; return true;
            case "positiveInteger": kind = IntegerKind.PositiveInteger; return true;
            case "nonNegativeInteger": kind = IntegerKind.NonNegativeInteger; return true;
            case "negativeInteger": kind = IntegerKind.NegativeInteger; return true;
            case "nonPositiveInteger": kind = IntegerKind.NonPositiveInteger; return true;
            default: kind = default; return false;
        }
    }

    public static bool IsPartialDate(string dataType) =>
        dataType is "gYear" or "gYearMonth" or "gMonth" or "gMonthDay" or "gDay";

    // ------------------------------------------------------------------ whitespace

    public static bool IsXmlWhitespace(char c) => c is ' ' or '\t' or '\n' or '\r';

    /// <summary>The schema's <c>collapse</c> rule: whitespace runs become one space, leading and trailing whitespace go.</summary>
    public static string Collapse(string text)
    {
        int i = 0;
        while (i < text.Length && !IsXmlWhitespace(text[i]))
        {
            i++;
        }

        if (i == text.Length)
        {
            return text; // nothing to collapse
        }

        var sb = new StringBuilder(text.Length);
        bool pendingSpace = false;
        foreach (char c in text)
        {
            if (IsXmlWhitespace(c))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>The schema's <c>replace</c> rule: tabs, line feeds and carriage returns become spaces.</summary>
    public static string Replace(string text) =>
        text.IndexOfAny(['\t', '\n', '\r']) < 0 ? text : text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    /// <summary>Trims XML whitespace (not the other characters <see cref="string.Trim()"/> removes).</summary>
    public static string TrimXml(string text)
    {
        int start = 0;
        int end = text.Length;
        while (start < end && IsXmlWhitespace(text[start]))
        {
            start++;
        }

        while (end > start && IsXmlWhitespace(text[end - 1]))
        {
            end--;
        }

        return start == 0 && end == text.Length ? text : text.Substring(start, end - start);
    }

    // ------------------------------------------------------------------ lexical rules

    private static readonly Regex s_language = new(@"^[a-zA-Z]{1,8}(-[a-zA-Z0-9]{1,8})*$", RegexOptions.CultureInvariant);

    private static readonly Regex s_duration = new(
        @"^-?P(?=\d|T\d)(\d+Y)?(\d+M)?(\d+D)?(T(?=\d)(\d+H)?(\d+M)?(\d+(\.\d+)?S)?)?$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The value of a string member of <paramref name="dataType"/> after the schema's whitespace rule, or the reason it is
    /// not valid. Returns true for the types without lexical rules (string, anySimpleType).
    /// </summary>
    public static bool TryNormalizeString(string dataType, string text, out string normalized, out string? error)
    {
        error = null;
        switch (dataType)
        {
            case "string":
            case "anySimpleType":
                normalized = text;
                return true;
            case "normalizedString":
                normalized = Replace(text);
                return true;
        }

        normalized = Collapse(text);
        string value = normalized;
        bool valid;
        switch (dataType)
        {
            case "token":
                valid = true; // a collapsed string is a token
                break;
            case "language":
                valid = s_language.IsMatch(value);
                break;
            case "Name":
                valid = IsName(value);
                break;
            case "NCName":
            case "ID":
            case "IDREF":
            case "ENTITY":
                valid = IsNCName(value);
                break;
            case "NMTOKEN":
                valid = IsNmToken(value);
                break;
            case "NMTOKENS":
                valid = IsList(value, IsNmToken);
                break;
            case "IDREFS":
            case "ENTITIES":
                valid = IsList(value, IsNCName);
                break;
            case "QName":
            case "NOTATION":
                valid = IsQName(value);
                break;
            case "anyURI":
                valid = Uri.TryCreate(value, UriKind.RelativeOrAbsolute, out _);
                break;
            case "duration":
                valid = s_duration.IsMatch(value);
                break;
            default:
                if (TryGetIntegerKind(dataType, out IntegerKind kind))
                {
                    valid = TryCheckInteger(value, kind, out error);
                    return valid;
                }

                if (IsPartialDate(dataType))
                {
                    valid = PartialDates.TryParse(dataType, value, out _, out _, out _) is null;
                    break;
                }

                valid = true;
                break;
        }

        if (!valid)
        {
            error = $"'{text}' is not a valid xs:{dataType} value.";
        }

        return valid;
    }

    private static bool IsList(string value, Func<string, bool> isItem)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (string item in value.Split(' '))
        {
            if (!isItem(item))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsName(string value) => Verify(() => System.Xml.XmlConvert.VerifyName(value));

    public static bool IsNCName(string value) => Verify(() => System.Xml.XmlConvert.VerifyNCName(value));

    public static bool IsNmToken(string value) => Verify(() => System.Xml.XmlConvert.VerifyNMTOKEN(value));

    public static bool IsQName(string value)
    {
        int colon = value.IndexOf(':');
        return colon < 0 ? IsNCName(value) : IsNCName(value.Substring(0, colon)) && IsNCName(value.Substring(colon + 1));
    }

    private static bool Verify(Action verify)
    {
        try
        {
            verify();
            return true;
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Checks a collapsed value against the integer lexical form (<c>[+-]?[0-9]+</c>) and the sign of <paramref name="kind"/>.
    /// </summary>
    public static bool TryCheckInteger(string value, IntegerKind kind, out string? error)
    {
        error = null;
        int i = value.Length > 0 && (value[0] == '+' || value[0] == '-') ? 1 : 0;
        if (i == value.Length)
        {
            error = $"'{value}' is not a valid xs:{Name(kind)} value.";
            return false;
        }

        bool zero = true;
        for (int j = i; j < value.Length; j++)
        {
            char c = value[j];
            if (c < '0' || c > '9')
            {
                error = $"'{value}' is not a valid xs:{Name(kind)} value.";
                return false;
            }

            zero &= c == '0';
        }

        int sign = zero ? 0 : value[0] == '-' ? -1 : 1;
        bool inRange = kind switch
        {
            IntegerKind.PositiveInteger => sign > 0,
            IntegerKind.NonNegativeInteger => sign >= 0,
            IntegerKind.NegativeInteger => sign < 0,
            IntegerKind.NonPositiveInteger => sign <= 0,
            _ => true,
        };

        if (!inRange)
        {
            error = $"'{value}' is out of the range of xs:{Name(kind)}.";
        }

        return inRange;
    }

    public static string Name(IntegerKind kind) => kind switch
    {
        IntegerKind.PositiveInteger => "positiveInteger",
        IntegerKind.NonNegativeInteger => "nonNegativeInteger",
        IntegerKind.NegativeInteger => "negativeInteger",
        IntegerKind.NonPositiveInteger => "nonPositiveInteger",
        _ => "integer",
    };

    /// <summary>
    /// The text to give the parser of a .NET number type: without a leading '+' and with a zero written as "0", since the
    /// System.Xml rules of unsigned types reject both "+5" and "-0", which are valid integers.
    /// </summary>
    public static string ToParserForm(string value)
    {
        if (value.Length > 0 && value[0] == '+')
        {
            value = value.Substring(1);
        }

        foreach (char c in value)
        {
            if (c != '0' && c != '-')
            {
                return value;
            }
        }

        return "0";
    }

    /// <summary>The text of a decimal written by its converter, without a fraction of zeros ("5.00" → "5").</summary>
    public static string WithoutZeroFraction(string text)
    {
        int dot = text.IndexOf('.');
        if (dot < 0)
        {
            return text;
        }

        int end = text.Length;
        while (end > dot + 1 && text[end - 1] == '0')
        {
            end--;
        }

        return end == dot + 1 ? text.Substring(0, dot) : text;
    }
}

/// <summary>A converter of simple content whose parsing and formatting depend on the options.</summary>
internal abstract class XsdTextConverter<T> : XmlConverter<T>
{
    public sealed override bool SupportsSimpleContent => true;

    public override T? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        ReadFromString(reader.ReadContentAsString(), options);

    public override void Write(Utf8XmlWriter writer, T value, XmlSerializerOptions options) =>
        writer.WriteStringValue(WriteToString(value, options));
}

/// <summary>A string member with a string-derived <c>DataType</c> (also the integer family, partial dates and duration as text).</summary>
internal sealed class XsdStringConverter(string dataType) : XsdTextConverter<string>
{
    public override string? ReadFromString(string text, XmlSerializerOptions options)
    {
        if (!options.ValidateDataTypes)
        {
            return text;
        }

        if (!XsdDataTypes.TryNormalizeString(dataType, text, out string normalized, out string? error))
        {
            throw new XmlException(error!);
        }

        return normalized;
    }

    public override string? ReadAsAttribute(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        ReadFromString(reader.GetString(), options);

    public override string WriteToString(string value, XmlSerializerOptions options)
    {
        if (options.ValidateDataTypes && !XsdDataTypes.TryNormalizeString(dataType, value, out _, out string? error))
        {
            throw new InvalidOperationException(error);
        }

        return value;
    }
}

/// <summary>A number member with a <c>DataType</c> of the integer family: the integer lexical form and the type's sign are checked.</summary>
internal sealed class XsdIntegerConverter<T>(XmlConverter<T> inner, XsdDataTypes.IntegerKind kind, bool isDecimal) : XsdTextConverter<T>
    where T : struct
{
    public override T ReadFromString(string text, XmlSerializerOptions options)
    {
        string value = XsdDataTypes.Collapse(text);
        if (!XsdDataTypes.TryCheckInteger(value, kind, out string? error))
        {
            throw new XmlException(error!);
        }

        return inner.ReadFromString(XsdDataTypes.ToParserForm(value), options);
    }

    public override string WriteToString(T value, XmlSerializerOptions options)
    {
        string text = inner.WriteToString(value, options);
        if (isDecimal)
        {
            text = XsdDataTypes.WithoutZeroFraction(text);
        }

        if (!XsdDataTypes.TryCheckInteger(text, kind, out string? error))
        {
            throw new InvalidOperationException(error);
        }

        return text;
    }
}

/// <summary>Parsing and formatting of <c>gYear</c>, <c>gYearMonth</c>, <c>gMonth</c>, <c>gMonthDay</c> and <c>gDay</c>.</summary>
internal static class PartialDates
{
    /// <summary>
    /// Parses a collapsed value (an optional time zone suffix is accepted and ignored). Returns null when valid, otherwise
    /// the reason. Missing parts are 0.
    /// </summary>
    public static string? TryParse(string dataType, string value, out int year, out int month, out int day)
    {
        year = month = day = 0;
        string body = StripTimeZone(value, out bool zoneValid);
        if (!zoneValid)
        {
            return $"'{value}' has an invalid time zone.";
        }

        int i = 0;
        switch (dataType)
        {
            case "gYear":
                if (!TryYear(body, ref i, out year) || i != body.Length)
                {
                    return Invalid(value, dataType);
                }

                return null;
            case "gYearMonth":
                if (!TryYear(body, ref i, out year) || !Expect(body, ref i, '-') || !TryTwoDigits(body, ref i, out month) || i != body.Length || month is < 1 or > 12)
                {
                    return Invalid(value, dataType);
                }

                return null;
            case "gMonth":
                if (!Expect(body, ref i, '-') || !Expect(body, ref i, '-') || !TryTwoDigits(body, ref i, out month) || month is < 1 or > 12)
                {
                    return Invalid(value, dataType);
                }

                // "--MM--" is the form of the first edition of XML Schema, which System.Xml also writes.
                if (i != body.Length && !(i + 2 == body.Length && body[i] == '-' && body[i + 1] == '-'))
                {
                    return Invalid(value, dataType);
                }

                return null;
            case "gMonthDay":
                if (!Expect(body, ref i, '-') || !Expect(body, ref i, '-') || !TryTwoDigits(body, ref i, out month) || !Expect(body, ref i, '-') ||
                    !TryTwoDigits(body, ref i, out day) || i != body.Length || month is < 1 or > 12 || day < 1 || day > DaysInMonth(month))
                {
                    return Invalid(value, dataType);
                }

                return null;
            case "gDay":
                if (!Expect(body, ref i, '-') || !Expect(body, ref i, '-') || !Expect(body, ref i, '-') || !TryTwoDigits(body, ref i, out day) ||
                    i != body.Length || day is < 1 or > 31)
                {
                    return Invalid(value, dataType);
                }

                return null;
            default:
                return Invalid(value, dataType);
        }
    }

    private static string Invalid(string value, string dataType) => $"'{value}' is not a valid xs:{dataType} value.";

    /// <summary>The largest day of a month in any year (29 for February), as gMonthDay allows.</summary>
    private static int DaysInMonth(int month) => month switch { 2 => 29, 4 or 6 or 9 or 11 => 30, _ => 31 };

    private static string StripTimeZone(string value, out bool valid)
    {
        valid = true;
        if (value.EndsWith("Z", StringComparison.Ordinal))
        {
            return value.Substring(0, value.Length - 1);
        }

        // ±hh:mm at the end (a '-' further left belongs to the date).
        if (value.Length >= 6 && value[value.Length - 3] == ':' && (value[value.Length - 6] == '+' || value[value.Length - 6] == '-'))
        {
            string zone = value.Substring(value.Length - 5);
            int i = 0;
            if (!TryTwoDigits(zone, ref i, out int hours) || !Expect(zone, ref i, ':') || !TryTwoDigits(zone, ref i, out int minutes) ||
                hours > 14 || minutes > 59 || (hours == 14 && minutes != 0))
            {
                valid = false;
            }

            return value.Substring(0, value.Length - 6);
        }

        return value;
    }

    private static bool Expect(string s, ref int i, char c)
    {
        if (i < s.Length && s[i] == c)
        {
            i++;
            return true;
        }

        return false;
    }

    private static bool TryTwoDigits(string s, ref int i, out int value)
    {
        value = 0;
        if (i + 2 > s.Length || s[i] < '0' || s[i] > '9' || s[i + 1] < '0' || s[i + 1] > '9')
        {
            return false;
        }

        value = ((s[i] - '0') * 10) + (s[i + 1] - '0');
        i += 2;
        return true;
    }

    /// <summary>A year: an optional '-', then at least four digits, without leading zeros beyond four; not 0000.</summary>
    private static bool TryYear(string s, ref int i, out int year)
    {
        year = 0;
        bool negative = Expect(s, ref i, '-');
        int start = i;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9')
        {
            i++;
        }

        int digits = i - start;
        if (digits < 4 || (digits > 4 && s[start] == '0') ||
            !int.TryParse(s.Substring(start, digits), NumberStyles.None, CultureInfo.InvariantCulture, out year) || year == 0)
        {
            return false;
        }

        if (negative)
        {
            year = -year;
        }

        return true;
    }

    public static string FormatYear(int year)
    {
        if (year == 0)
        {
            throw new InvalidOperationException("The year 0 is not a valid xs:gYear value.");
        }

        string digits = Math.Abs((long)year).ToString("0000", CultureInfo.InvariantCulture);
        return year < 0 ? "-" + digits : digits;
    }
}

/// <summary>An <see cref="int"/> member of <c>gYear</c>, <c>gMonth</c> or <c>gDay</c>: the year, the month or the day.</summary>
internal sealed class XsdPartialDateInt32Converter(string dataType) : XsdTextConverter<int>
{
    public override int ReadFromString(string text, XmlSerializerOptions options)
    {
        string? error = PartialDates.TryParse(dataType, XsdDataTypes.Collapse(text), out int year, out int month, out int day);
        if (error is not null)
        {
            throw new XmlException(error);
        }

        return dataType switch { "gYear" => year, "gMonth" => month, _ => day };
    }

    public override string WriteToString(int value, XmlSerializerOptions options) => dataType switch
    {
        "gYear" => PartialDates.FormatYear(value),
        "gMonth" when value is >= 1 and <= 12 => "--" + value.ToString("00", CultureInfo.InvariantCulture),
        "gDay" when value is >= 1 and <= 31 => "---" + value.ToString("00", CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException($"{value} is not a valid xs:{dataType} value."),
    };
}

#if NET
/// <summary>
/// A <see cref="DateOnly"/> member of <c>gYearMonth</c> (read as the first day of the month; the day is not written) or
/// <c>gMonthDay</c> (read in the leap year 2000, so February 29 is valid; the year is not written).
/// </summary>
internal sealed class XsdPartialDateDateOnlyConverter(string dataType) : XsdTextConverter<DateOnly>
{
    public override DateOnly ReadFromString(string text, XmlSerializerOptions options)
    {
        string? error = PartialDates.TryParse(dataType, XsdDataTypes.Collapse(text), out int year, out int month, out int day);
        if (error is not null)
        {
            throw new XmlException(error);
        }

        if (dataType == "gMonthDay")
        {
            return new DateOnly(2000, month, day);
        }

        if (year is < 1 or > 9999)
        {
            throw new XmlException($"The year of '{text}' is out of the range of DateOnly (1 to 9999).");
        }

        return new DateOnly(year, month, 1);
    }

    public override string WriteToString(DateOnly value, XmlSerializerOptions options) =>
        dataType == "gMonthDay"
            ? value.ToString("--MM-dd", CultureInfo.InvariantCulture)
            : PartialDates.FormatYear(value.Year) + value.ToString("-MM", CultureInfo.InvariantCulture);
}
#endif

/// <summary>
/// <see cref="BigInteger"/>, the .NET type of <c>xs:integer</c> (no range limit). Values are limited to
/// <see cref="MaxDigits"/> digits: parsing a BigInteger takes more than linear time in its length, so a value with
/// millions of digits would let a small document use a lot of CPU.
/// </summary>
internal sealed class BigIntegerConverter : XmlStringBasedConverter<BigInteger>
{
    /// <summary>The most digits an <c>xs:integer</c> read as a <see cref="BigInteger"/> may have (leading zeros included).</summary>
    internal const int MaxDigits = 10_000;

    protected override BigInteger Parse(string text)
    {
        string value = XsdDataTypes.TrimXml(text);
        int digits = value.Length > 0 && (value[0] == '-' || value[0] == '+') ? value.Length - 1 : value.Length;
        if (digits > MaxDigits)
        {
            throw new FormatException($"The integer has more than {MaxDigits} digits.");
        }

        if (!XsdDataTypes.TryCheckInteger(value, XsdDataTypes.IntegerKind.Integer, out string? error))
        {
            throw new FormatException(error);
        }

        return BigInteger.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    protected override string Format(BigInteger value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// <see cref="System.Xml.XmlQualifiedName"/>, the .NET type of <c>xs:QName</c> as in System.Xml: the prefix of the text is
/// resolved with the namespace declarations in scope on read, and a prefix is declared for the namespace on write.
/// </summary>
/// <remarks>
/// An unprefixed name is in the default namespace in scope, as XML Schema defines. A name in no namespace is written without
/// a prefix (as XmlSerializer writes it), so it reads back in the default namespace when one is in scope.
/// </remarks>
internal sealed class XmlQualifiedNameConverter : XmlConverter<System.Xml.XmlQualifiedName>
{
    public override bool SupportsSimpleContent => true;

    public override System.Xml.XmlQualifiedName? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        // The element's own frame: its declarations stay in place until the next element starts (simple content has none).
        ElementFrame? frame = reader.TokenFrame;
        string text = reader.ReadContentAsString();
        return Resolve(text, prefix => ElementFrame.ResolvePrefix(frame, Encoding.UTF8.GetBytes(prefix)));
    }

    public override System.Xml.XmlQualifiedName? ReadAsAttribute(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        ElementFrame? frame = reader.TokenFrame;
        return Resolve(reader.GetString(), prefix => ElementFrame.ResolvePrefix(frame, Encoding.UTF8.GetBytes(prefix)));
    }

    public override System.Xml.XmlQualifiedName? ReadFromString(string text, XmlSerializerOptions options) =>
        Resolve(text, prefix => prefix.Length == 0 ? string.Empty : null);

    private static System.Xml.XmlQualifiedName Resolve(string text, Func<string, string?> lookup)
    {
        string value = XsdDataTypes.Collapse(text);
        if (value.Length == 0)
        {
            return System.Xml.XmlQualifiedName.Empty;
        }

        if (!XsdDataTypes.IsQName(value))
        {
            throw new XmlException($"'{text}' is not a valid xs:QName value.");
        }

        int colon = value.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : value.Substring(0, colon);
        string localName = colon < 0 ? value : value.Substring(colon + 1);
        string? ns = lookup(prefix);
        if (ns is null)
        {
            if (prefix.Length == 0)
            {
                ns = string.Empty;
            }
            else
            {
                throw new XmlException($"The prefix '{prefix}' of the QName '{value}' is not declared.");
            }
        }

        return new System.Xml.XmlQualifiedName(localName, ns);
    }

    public override void Write(Utf8XmlWriter writer, System.Xml.XmlQualifiedName value, XmlSerializerOptions options) =>
        writer.WriteStringValue(Format(writer, value));

    public override void WriteAsAttribute(Utf8XmlWriter writer, XmlEncodedName name, System.Xml.XmlQualifiedName value, XmlSerializerOptions options) =>
        writer.WriteAttributeString(name, Format(writer, value)); // the declaration (when needed) goes first, on the same start tag

    public override string WriteToString(System.Xml.XmlQualifiedName value, XmlSerializerOptions options)
    {
        if (value.Namespace.Length != 0)
        {
            throw new InvalidOperationException(
                $"The QName '{value}' has a namespace, so it can only be written as an element or attribute value (where its prefix is declared).");
        }

        return value.Name;
    }

    private static string Format(Utf8XmlWriter writer, System.Xml.XmlQualifiedName value)
    {
        if (value.Namespace.Length == 0)
        {
            return value.Name;
        }

        string? prefix = writer.GetOrDeclarePrefix(value.Namespace);
        return prefix is null ? value.Name : prefix + ":" + value.Name;
    }
}
