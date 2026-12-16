using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>Errors with their XPath error codes (XPath 3.1 appendix F; Functions and Operators appendix C).</summary>
internal static class XPath3Errors
{
    public static XPathException Error(string code, string message) => new($"{code}: {message}") { ErrorCode = code };

    /// <summary>XPTY0004: a value of the wrong type.</summary>
    public static XPathException Type(string message) => Error("XPTY0004", message);

    /// <summary>XPST0003: a syntax error.</summary>
    public static XPathException Syntax(string message) => Error("XPST0003", message);

    /// <summary>FORG0001: a value that cannot be cast.</summary>
    public static XPathException Cast(string message) => Error("FORG0001", message);
}

/// <summary>The atomic types of XML Schema that XPath 3.1 knows without a schema (the built-in hierarchy).</summary>
internal sealed class XsType
{
    public const string XsNamespace = "http://www.w3.org/2001/XMLSchema";

    private static readonly Dictionary<string, XsType> s_byLocalName = new(StringComparer.Ordinal);

    private XsType(string localName, XsType? baseType, bool primitive = false, decimal? min = null, decimal? max = null)
    {
        LocalName = localName;
        Base = baseType;
        Primitive = primitive || baseType is null ? this : baseType.Primitive;
        Min = min ?? baseType?.Min;
        Max = max ?? baseType?.Max;
        s_byLocalName[localName] = this;
    }

    public string LocalName { get; }

    public XsType? Base { get; }

    /// <summary>The primitive type it derives from (itself for primitives; xs:integer counts as xs:decimal).</summary>
    public XsType Primitive { get; }

    public decimal? Min { get; }

    public decimal? Max { get; }

    public XName3 Name => new(XsNamespace, LocalName, "xs");

    public bool IsNumeric => Primitive == Decimal || this == Double || this == Float;

    public bool IsInteger => DerivesFrom(Integer);

    public bool IsStringLike => Primitive == String;

    public static readonly XsType AnyAtomicType = new("anyAtomicType", null);
    public static readonly XsType UntypedAtomic = new("untypedAtomic", AnyAtomicType, primitive: true);
    public static readonly XsType String = new("string", AnyAtomicType, primitive: true);
    public static readonly XsType NormalizedString = new("normalizedString", String);
    public static readonly XsType Token = new("token", NormalizedString);
    public static readonly XsType Language = new("language", Token);
    public static readonly XsType NMTOKEN = new("NMTOKEN", Token);
    public static readonly XsType Name_ = new("Name", Token);
    public static readonly XsType NCName = new("NCName", Name_);
    public static readonly XsType ID = new("ID", NCName);
    public static readonly XsType IDREF = new("IDREF", NCName);
    public static readonly XsType ENTITY = new("ENTITY", NCName);
    public static readonly XsType AnyURI = new("anyURI", AnyAtomicType, primitive: true);
    public static readonly XsType Boolean = new("boolean", AnyAtomicType, primitive: true);
    public static readonly XsType Decimal = new("decimal", AnyAtomicType, primitive: true);
    public static readonly XsType Integer = new("integer", Decimal);
    public static readonly XsType NonPositiveInteger = new("nonPositiveInteger", Integer, max: 0);
    public static readonly XsType NegativeInteger = new("negativeInteger", NonPositiveInteger, max: -1);
    public static readonly XsType Long = new("long", Integer, min: long.MinValue, max: long.MaxValue);
    public static readonly XsType Int = new("int", Long, min: int.MinValue, max: int.MaxValue);
    public static readonly XsType Short = new("short", Int, min: short.MinValue, max: short.MaxValue);
    public static readonly XsType Byte = new("byte", Short, min: sbyte.MinValue, max: sbyte.MaxValue);
    public static readonly XsType NonNegativeInteger = new("nonNegativeInteger", Integer, min: 0);
    public static readonly XsType UnsignedLong = new("unsignedLong", NonNegativeInteger, max: ulong.MaxValue);
    public static readonly XsType UnsignedInt = new("unsignedInt", UnsignedLong, max: uint.MaxValue);
    public static readonly XsType UnsignedShort = new("unsignedShort", UnsignedInt, max: ushort.MaxValue);
    public static readonly XsType UnsignedByte = new("unsignedByte", UnsignedShort, max: byte.MaxValue);
    public static readonly XsType PositiveInteger = new("positiveInteger", NonNegativeInteger, min: 1);
    public static readonly XsType Double = new("double", AnyAtomicType, primitive: true);
    public static readonly XsType Float = new("float", AnyAtomicType, primitive: true);
    public static readonly XsType QName = new("QName", AnyAtomicType, primitive: true);
    public static readonly XsType Notation = new("NOTATION", AnyAtomicType, primitive: true);
    public static readonly XsType Duration = new("duration", AnyAtomicType, primitive: true);
    public static readonly XsType YearMonthDuration = new("yearMonthDuration", Duration);
    public static readonly XsType DayTimeDuration = new("dayTimeDuration", Duration);
    public static readonly XsType DateTime = new("dateTime", AnyAtomicType, primitive: true);
    public static readonly XsType DateTimeStamp = new("dateTimeStamp", DateTime);
    public static readonly XsType Date = new("date", AnyAtomicType, primitive: true);
    public static readonly XsType Time = new("time", AnyAtomicType, primitive: true);
    public static readonly XsType GYearMonth = new("gYearMonth", AnyAtomicType, primitive: true);
    public static readonly XsType GYear = new("gYear", AnyAtomicType, primitive: true);
    public static readonly XsType GMonthDay = new("gMonthDay", AnyAtomicType, primitive: true);
    public static readonly XsType GDay = new("gDay", AnyAtomicType, primitive: true);
    public static readonly XsType GMonth = new("gMonth", AnyAtomicType, primitive: true);
    public static readonly XsType HexBinary = new("hexBinary", AnyAtomicType, primitive: true);
    public static readonly XsType Base64Binary = new("base64Binary", AnyAtomicType, primitive: true);

    public static XsType? Find(XName3 name) =>
        name.NamespaceUri == XsNamespace && s_byLocalName.TryGetValue(name.LocalName, out XsType? type) ? type : null;

    public bool DerivesFrom(XsType other)
    {
        for (XsType? t = this; t is not null; t = t.Base)
        {
            if (ReferenceEquals(t, other))
            {
                return true;
            }
        }

        return false;
    }

    public override string ToString() => "xs:" + LocalName;
}

/// <summary>Casting between atomic types (Functions and Operators section 19).</summary>
internal static class Casts
{
    /// <summary>Casts a value to a type (cast as). QNames from strings need <paramref name="resolvePrefix"/>.</summary>
    public static AtomicValue Cast(AtomicValue value, XsType target, Func<string, string?>? resolvePrefix = null)
    {
        if (ReferenceEquals(value.Type, target))
        {
            return value;
        }

        if (target == XsType.AnyAtomicType || target == XsType.Notation)
        {
            throw XPath3Errors.Error("XPST0080", $"cannot cast to the abstract type {target}");
        }

        XsType source = value.Type;

        // To strings and untypedAtomic: the canonical lexical form.
        if (target == XsType.String || target == XsType.UntypedAtomic)
        {
            return new StringValue(value.Lexical, target);
        }

        if (source.IsStringLike || source == XsType.UntypedAtomic)
        {
            return FromString(value.Lexical, target, resolvePrefix);
        }

        if (target.IsStringLike)
        {
            return FromString(value.Lexical, target, resolvePrefix);
        }

        if (target == XsType.AnyURI)
        {
            throw Unsupported(source, target);
        }

        if (target == XsType.Boolean)
        {
            return value switch
            {
                BooleanValue b => b,
                DecimalValue d => BooleanValue.Of(d.Value != 0),
                DoubleValue d => BooleanValue.Of(d.Value != 0 && !double.IsNaN(d.Value)),
                _ => throw Unsupported(source, target),
            };
        }

        if (target.IsNumeric)
        {
            return ToNumeric(value, target);
        }

        if (target == XsType.QName && value is QNameValue)
        {
            return value;
        }

        return CastsExtended.Cast(value, target) ?? throw Unsupported(source, target);
    }

    private static XPathException Unsupported(XsType source, XsType target) =>
        XPath3Errors.Type($"a value of type {source} cannot be cast to {target}");

    private static AtomicValue ToNumeric(AtomicValue value, XsType target)
    {
        switch (value)
        {
            case BooleanValue b:
                return target.Primitive == XsType.Decimal ? CheckInteger(b.Value ? 1 : 0, target) : new DoubleValue(b.Value ? 1 : 0, target);
            case DecimalValue d:
                if (target == XsType.Double || target == XsType.Float)
                {
                    return new DoubleValue((double)d.Value, target);
                }

                return target.IsInteger ? CheckInteger(decimal.Truncate(d.Value), target) : new DecimalValue(d.Value, target);
            case DoubleValue d:
                if (target == XsType.Double || target == XsType.Float)
                {
                    return new DoubleValue(d.Value, target);
                }

                if (double.IsNaN(d.Value) || double.IsInfinity(d.Value))
                {
                    throw XPath3Errors.Error("FOCA0002", $"{d.Lexical} cannot be cast to {target}");
                }

                decimal converted;
                try
                {
                    converted = target.IsInteger ? decimal.Truncate((decimal)Math.Truncate(d.Value)) : (decimal)d.Value;
                }
                catch (OverflowException)
                {
                    throw XPath3Errors.Error("FOCA0001", $"{d.Lexical} is too large for {target}");
                }

                return target.IsInteger ? CheckInteger(converted, target) : new DecimalValue(converted, target);
            default:
                throw Unsupported(value.Type, target);
        }
    }

    private static DecimalValue CheckInteger(decimal value, XsType target)
    {
        if ((target.Min is { } min && value < min) || (target.Max is { } max && value > max))
        {
            throw XPath3Errors.Cast($"{value.ToString(CultureInfo.InvariantCulture)} is outside the range of {target}");
        }

        return target == XsType.Integer ? DecimalValue.Integer(value) : new DecimalValue(value, target);
    }

    /// <summary>A value from its lexical form (whitespace is collapsed first, except for strings).</summary>
    public static AtomicValue FromString(string text, XsType target, Func<string, string?>? resolvePrefix = null)
    {
        if (target == XsType.String || target == XsType.UntypedAtomic)
        {
            return new StringValue(text, target);
        }

        if (target.IsStringLike)
        {
            return DerivedString(text, target);
        }

        string collapsed = Collapse(text);
        if (target == XsType.AnyURI)
        {
            return new StringValue(collapsed, XsType.AnyURI);
        }

        if (target == XsType.Boolean)
        {
            return collapsed switch
            {
                "true" or "1" => BooleanValue.True,
                "false" or "0" => BooleanValue.False,
                _ => throw XPath3Errors.Cast($"'{text}' is not an xs:boolean"),
            };
        }

        if (target == XsType.Double || target == XsType.Float)
        {
            return TryParseDouble(collapsed, out double d)
                ? new DoubleValue(d, target)
                : throw XPath3Errors.Cast($"'{text}' is not an {target}");
        }

        if (target.Primitive == XsType.Decimal)
        {
            bool integer = target.IsInteger;
            if (!TryParseDecimal(collapsed, integer, out decimal value))
            {
                throw XPath3Errors.Cast($"'{text}' is not an {target}");
            }

            return integer ? CheckInteger(value, target) : new DecimalValue(value, target);
        }

        if (target == XsType.QName)
        {
            if (resolvePrefix is null)
            {
                throw XPath3Errors.Type("a string can only be cast to xs:QName when it is a literal");
            }

            int colon = collapsed.IndexOf(':');
            string prefix = colon < 0 ? string.Empty : collapsed.Substring(0, colon);
            string local = colon < 0 ? collapsed : collapsed.Substring(colon + 1);
            if (!Names.IsNCName(local) || (colon >= 0 && !Names.IsNCName(prefix)))
            {
                throw XPath3Errors.Cast($"'{text}' is not a QName");
            }

            string? uri = resolvePrefix(prefix);
            if (uri is null)
            {
                throw XPath3Errors.Error("FONS0004", $"the prefix '{prefix}' is not declared");
            }

            return new QNameValue(new XName3(uri, local, prefix));
        }

        return CastsExtended.FromString(collapsed, target) ?? throw XPath3Errors.Type($"a string cannot be cast to {target}");
    }

    private static StringValue DerivedString(string text, XsType target)
    {
        string value = target == XsType.NormalizedString ? text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ') : Collapse(text);
        bool valid = target.LocalName switch
        {
            "normalizedString" or "token" => true,
            "language" => IsLanguage(value),
            "NMTOKEN" => value.Length > 0 && value.ToCharArray().AllNameChars(),
            "Name" => Names.IsName(value),
            _ => Names.IsNCName(value), // NCName, ID, IDREF, ENTITY
        };

        return valid ? new StringValue(value, target) : throw XPath3Errors.Cast($"'{text}' is not a valid {target}");
    }

    private static bool AllNameChars(this char[] chars)
    {
        foreach (char c in chars)
        {
            if (!Names.IsNameChar(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsLanguage(string value)
    {
        // [a-zA-Z]{1,8}(-[a-zA-Z0-9]{1,8})*
        string[] parts = value.Split('-');
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part.Length is 0 or > 8)
            {
                return false;
            }

            foreach (char c in part)
            {
                bool letter = c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
                if (!letter && !(i > 0 && c is >= '0' and <= '9'))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static string Collapse(string text)
    {
        var builder = new StringBuilder(text.Length);
        bool space = false;
        foreach (char c in text)
        {
            if (c is ' ' or '\t' or '\n' or '\r')
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    public static bool TryParseDouble(string text, out double value)
    {
        switch (text)
        {
            case "INF" or "+INF":
                value = double.PositiveInfinity;
                return true;
            case "-INF":
                value = double.NegativeInfinity;
                return true;
            case "NaN":
                value = double.NaN;
                return true;
        }

        // (+|-)? digits (. digits?)? or . digits, then an optional exponent.
        int i = 0;
        if (i < text.Length && text[i] is '+' or '-')
        {
            i++;
        }

        int digits = 0;
        while (i < text.Length && char.IsDigit(text[i]) && text[i] < 128)
        {
            i++;
            digits++;
        }

        if (i < text.Length && text[i] == '.')
        {
            i++;
            while (i < text.Length && text[i] is >= '0' and <= '9')
            {
                i++;
                digits++;
            }
        }

        if (digits == 0)
        {
            value = 0;
            return false;
        }

        if (i < text.Length && text[i] is 'e' or 'E')
        {
            i++;
            if (i < text.Length && text[i] is '+' or '-')
            {
                i++;
            }

            int expDigits = 0;
            while (i < text.Length && text[i] is >= '0' and <= '9')
            {
                i++;
                expDigits++;
            }

            if (expDigits == 0)
            {
                value = 0;
                return false;
            }
        }

        if (i != text.Length)
        {
            value = 0;
            return false;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryParseDecimal(string text, bool integer, out decimal value)
    {
        value = 0;
        int i = 0;
        if (i < text.Length && text[i] is '+' or '-')
        {
            i++;
        }

        int digits = 0;
        while (i < text.Length && text[i] is >= '0' and <= '9')
        {
            i++;
            digits++;
        }

        if (!integer && i < text.Length && text[i] == '.')
        {
            i++;
            while (i < text.Length && text[i] is >= '0' and <= '9')
            {
                i++;
                digits++;
            }
        }

        if (digits == 0 || i != text.Length)
        {
            return false;
        }

        try
        {
            value = decimal.Parse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            return true;
        }
        catch (OverflowException)
        {
            throw XPath3Errors.Error("FOAR0002", $"'{text}' is too large (XmlNext.Text.Xml's xs:decimal and xs:integer have 28 digits)");
        }
    }
}

/// <summary>XML name rules (XML 1.0 fifth edition, simplified to the BMP classes).</summary>
internal static class Names
{
    public static bool IsNameStartChar(char c) =>
        char.IsLetter(c) || c == '_' || c == ':' || (c >= 0x2070 && c <= 0x218F) || (c >= 0x3001 && c <= 0xD7FF) || (c >= 0xF900 && c <= 0xFDCF);

    public static bool IsNameChar(char c) =>
        IsNameStartChar(c) || char.IsDigit(c) || c is '-' or '.' or '·' ||
        char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    public static bool IsName(string text)
    {
        if (text.Length == 0 || !IsNameStartChar(text[0]))
        {
            return false;
        }

        for (int i = 1; i < text.Length; i++)
        {
            if (!IsNameChar(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsNCName(string text) => IsName(text) && text.IndexOf(':') < 0;
}
