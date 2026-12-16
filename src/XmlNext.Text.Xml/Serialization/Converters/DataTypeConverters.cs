using System.Collections.Generic;
using System.Globalization;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>
/// Applies the XML Schema <c>DataType</c> of <see cref="XmlElementAttribute"/>, <see cref="XmlAttributeAttribute"/>,
/// <see cref="XmlTextAttribute"/> and <see cref="XmlArrayItemAttribute"/> (the subset XmlSerializer supports).
/// </summary>
internal static class DataTypeConverters
{
    /// <summary>The string-derived types (any of them may be applied to a string member).</summary>
    private static readonly HashSet<string> s_stringTypes = new(StringComparer.Ordinal)
    {
        "string", "normalizedString", "token", "language", "Name", "NCName", "NMTOKEN", "NMTOKENS", "ID", "IDREF",
        "IDREFS", "ENTITY", "ENTITIES", "NOTATION", "anyURI", "QName",
    };

    /// <summary>Types that XmlSerializer applies to string members only, kept as text (see <see cref="XsdStringConverter"/>).</summary>
    private static readonly HashSet<string> s_textTypes = new(StringComparer.Ordinal)
    {
        "anySimpleType", "duration", "integer", "positiveInteger", "nonNegativeInteger", "negativeInteger", "nonPositiveInteger",
        "gYear", "gYearMonth", "gMonth", "gMonthDay", "gDay",
    };

    private static readonly Dictionary<string, Type> s_defaultTypes = new(StringComparer.Ordinal)
    {
        ["boolean"] = typeof(bool),
        ["unsignedByte"] = typeof(byte),
        ["byte"] = typeof(sbyte),
        ["short"] = typeof(short),
        ["unsignedShort"] = typeof(ushort),
        ["int"] = typeof(int),
        ["unsignedInt"] = typeof(uint),
        ["long"] = typeof(long),
        ["unsignedLong"] = typeof(ulong),
        ["float"] = typeof(float),
        ["double"] = typeof(double),
        ["decimal"] = typeof(decimal),
        ["dateTime"] = typeof(DateTime),
        ["base64Binary"] = typeof(byte[]),
    };

    /// <summary>Returns the converter to use for <paramref name="type"/> with the given schema data type.</summary>
    /// <exception cref="InvalidOperationException">The data type is unknown or not valid for the type.</exception>
    public static XmlConverter Apply(XmlConverter converter, Type type, string dataType)
    {
        Type valueType = Nullable.GetUnderlyingType(type) ?? type;
        bool nullable = valueType != type;

        if (valueType == typeof(string) && (s_stringTypes.Contains(dataType) || s_textTypes.Contains(dataType)))
        {
            // As XmlSerializer: the text is kept; checked when XmlSerializerOptions.ValidateDataTypes is set. A converter of
            // the user's (on the member or in the options) is kept as it is.
            return dataType == "string" || converter is not StringConverter ? converter : new XsdStringConverter(dataType);
        }

        if (s_stringTypes.Contains(dataType))
        {
            if (valueType.IsEnum || OptionalTypes.IsUri(valueType) || valueType == typeof(string[]) ||
                (dataType == "QName" && valueType.Namespace == "System.Xml" && IsQualifiedName(valueType)))
            {
                return converter;
            }
        }
        else if (s_defaultTypes.TryGetValue(dataType, out Type? expected))
        {
            if (expected == valueType || (dataType == "dateTime" && valueType == typeof(DateTimeOffset)))
            {
                return converter;
            }
        }
        else if (XsdDataTypes.TryGetIntegerKind(dataType, out XsdDataTypes.IntegerKind kind))
        {
            if (IntegerFor(converter, valueType, kind, nullable) is { } integer)
            {
                return integer;
            }
        }
        else if (XsdDataTypes.IsPartialDate(dataType))
        {
            if (valueType == typeof(int) && dataType is "gYear" or "gMonth" or "gDay")
            {
                return Wrap(new XsdPartialDateInt32Converter(dataType), nullable);
            }
#if NET
            if (valueType == typeof(DateOnly) && dataType is "gYearMonth" or "gMonthDay")
            {
                return Wrap(new XsdPartialDateDateOnlyConverter(dataType), nullable);
            }
#endif
        }
        else
        {
            switch (dataType)
            {
                case "date" when valueType == typeof(DateTime):
                    return Wrap(new DateTimeFormatConverter("yyyy-MM-dd", new[] { "yyyy-MM-dd", "yyyy-MM-ddzzz", "yyyy-MM-ddZ" }), nullable);
#if NET
                case "date" when valueType == typeof(DateOnly):
                    return converter;
#endif
                case "time" when valueType == typeof(DateTime):
                    return Wrap(new DateTimeFormatConverter("HH:mm:ss.fffffffzzz", new[] { "HH:mm:ss.FFFFFFFzzz", "HH:mm:ss.FFFFFFFZ", "HH:mm:ss.FFFFFFF", "HH:mm:ss" }), nullable);
                case "hexBinary" when valueType == typeof(byte[]):
                    return new HexBinaryConverter();
                case "duration" when valueType == typeof(TimeSpan):
                    return Wrap(new DurationConverter(), nullable);
            }
        }

        throw new InvalidOperationException($"The XML Schema data type '{dataType}' is not supported for members of type '{type}'.");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool IsQualifiedName(Type type) => type == typeof(System.Xml.XmlQualifiedName);

    // A method of its own: System.Runtime.Numerics (BigInteger) is only loaded for members of the integer family.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static XmlConverter? IntegerFor(XmlConverter converter, Type valueType, XsdDataTypes.IntegerKind kind, bool nullable) =>
        valueType == typeof(System.Numerics.BigInteger) ? Integer<System.Numerics.BigInteger>(converter, kind, nullable) :
        valueType == typeof(long) ? Integer<long>(converter, kind, nullable) :
        valueType == typeof(int) ? Integer<int>(converter, kind, nullable) :
        valueType == typeof(short) ? Integer<short>(converter, kind, nullable) :
        valueType == typeof(sbyte) ? Integer<sbyte>(converter, kind, nullable) :
        valueType == typeof(ulong) ? Integer<ulong>(converter, kind, nullable) :
        valueType == typeof(uint) ? Integer<uint>(converter, kind, nullable) :
        valueType == typeof(ushort) ? Integer<ushort>(converter, kind, nullable) :
        valueType == typeof(byte) ? Integer<byte>(converter, kind, nullable) :
        valueType == typeof(decimal) ? Integer<decimal>(converter, kind, nullable) :
#if NET
        valueType == typeof(Int128) ? Integer<Int128>(converter, kind, nullable) :
        valueType == typeof(UInt128) ? Integer<UInt128>(converter, kind, nullable) :
#endif
        null;

    private static XmlConverter Integer<T>(XmlConverter converter, XsdDataTypes.IntegerKind kind, bool nullable) where T : struct
    {
        // The member's converter (a user's one included) parses the checked text; a nullable member's is the built-in one.
        XmlConverter<T> inner = (!nullable ? converter as XmlConverter<T> : null) ?? (XmlConverter<T>)DefaultConverters.TryGetSimple(typeof(T))!;
        return Wrap(new XsdIntegerConverter<T>(inner, kind, isDecimal: typeof(T) == typeof(decimal)), nullable);
    }

    private static XmlConverter Wrap<T>(XmlConverter<T> converter, bool nullable) where T : struct =>
        nullable ? new NullableConverter<T>(converter) : converter;

    private sealed class DateTimeFormatConverter : XmlStringBasedConverter<DateTime>
    {
        private readonly string _format;
        private readonly string[] _parseFormats;

        public DateTimeFormatConverter(string format, string[] parseFormats)
        {
            _format = format;
            _parseFormats = parseFormats;
        }

        protected override DateTime Parse(string text) =>
            DateTime.ParseExact(text.Trim(), _parseFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind);

        protected override string Format(DateTime value) => value.ToString(_format, CultureInfo.InvariantCulture);
    }

    private sealed class HexBinaryConverter : XmlStringBasedConverter<byte[]>
    {
        protected override byte[] Parse(string text)
        {
            text = text.Trim();
            if (text.Length % 2 != 0)
            {
                throw new FormatException("A hexBinary value must have an even number of digits.");
            }

            byte[] result = new byte[text.Length / 2];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = (byte)((HexValue(text[2 * i]) << 4) | HexValue(text[2 * i + 1]));
            }

            return result;
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            throw new FormatException($"'{c}' is not a hexadecimal digit.");
        }

        protected override string Format(byte[] value)
        {
            const string Digits = "0123456789ABCDEF";
            char[] chars = new char[value.Length * 2];
            for (int i = 0; i < value.Length; i++)
            {
                chars[2 * i] = Digits[value[i] >> 4];
                chars[2 * i + 1] = Digits[value[i] & 0xF];
            }

            return new string(chars);
        }
    }

    private sealed class DurationConverter : XmlStringBasedConverter<TimeSpan>
    {
        protected override TimeSpan Parse(string text) => System.Xml.XmlConvert.ToTimeSpan(text.Trim());

        protected override string Format(TimeSpan value) => System.Xml.XmlConvert.ToString(value);
    }
}
