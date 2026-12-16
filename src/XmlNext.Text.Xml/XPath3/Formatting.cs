using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>The properties of a decimal format (Functions and Operators 4.7.1; XSLT's xsl:decimal-format).</summary>
internal sealed class DecimalFormat
{
    /// <summary>A new instance with the default properties (each call returns a new object).</summary>
    public static DecimalFormat Default => new();

    public char DecimalSeparator { get; set; } = '.';

    public char GroupingSeparator { get; set; } = ',';

    public char ExponentSeparator { get; set; } = 'e';

    public string Infinity { get; set; } = "Infinity";

    public char MinusSign { get; set; } = '-';

    public string NaN { get; set; } = "NaN";

    public char Percent { get; set; } = '%';

    public char PerMille { get; set; } = '‰';

    public char ZeroDigit { get; set; } = '0';

    public char Digit { get; set; } = '#';

    public char PatternSeparator { get; set; } = ';';
}

/// <summary>fn:format-integer and the numbering used by fn:format-dateTime (Functions and Operators 4.6.1).</summary>
internal static class IntegerFormatter
{
    private static readonly Regex s_modifier = new(@"^([co](\(.+\))?)?[at]?$", RegexOptions.CultureInvariant);

    public static string Format(decimal value, string picture)
    {
        if (picture.Length == 0)
        {
            throw XPath3Errors.Error("FODF1310", "the picture string of format-integer() is empty");
        }

        int semicolon = picture.LastIndexOf(';');
        string primary = semicolon < 0 ? picture : picture.Substring(0, semicolon);
        string modifier = semicolon < 0 ? string.Empty : picture.Substring(semicolon + 1);
        if (primary.Length == 0 || !s_modifier.IsMatch(modifier))
        {
            throw XPath3Errors.Error("FODF1310", $"'{picture}' is not a valid format-integer() picture");
        }

        return FormatToken(value, primary, ordinal: modifier.StartsWith("o", StringComparison.Ordinal), "FODF1310");
    }

    /// <summary>Formats with a primary format token (1, 01, #,##0, A, a, I, i, W, w, Ww; anything else as 1).</summary>
    public static string FormatToken(decimal value, string token, bool ordinal, string errorCode)
    {
        value = decimal.Truncate(value);
        if (value < 0)
        {
            return "-" + FormatToken(-value, token, ordinal, errorCode);
        }

        if (HasDigit(token))
        {
            return FormatDigits(value, DigitPattern.Parse(token, errorCode), ordinal);
        }

        switch (token)
        {
            case "A" or "a" when value >= 1:
                return Alphabetic(value, token[0]);
            case "I" or "i" when value >= 1:
                string roman = Roman(value);
                return token == "I" ? roman : roman.ToLowerInvariant();
            case "W":
                return Words(value, ordinal).ToUpperInvariant();
            case "w":
                return Words(value, ordinal);
            case "Ww":
                return TitleCase(Words(value, ordinal));
            default:
                return FormatDigits(value, DigitPattern.Parse("1", errorCode), ordinal);
        }
    }

    public static bool HasDigit(string token)
    {
        foreach (char c in token)
        {
            if (char.GetUnicodeCategory(c) == UnicodeCategory.DecimalDigitNumber)
            {
                return true;
            }
        }

        return false;
    }

    public static string FormatDigits(decimal value, DigitPattern pattern, bool ordinal)
    {
        string digits = decimal.Truncate(value).ToString("0", CultureInfo.InvariantCulture);
        if (digits.Length < pattern.Mandatory)
        {
            digits = new string('0', pattern.Mandatory - digits.Length) + digits;
        }

        var reversed = new StringBuilder(digits.Length * 2);
        int count = 0;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            if (count > 0 && pattern.SeparatorAt(count) is char separator)
            {
                reversed.Append(separator);
            }

            reversed.Append((char)(pattern.Zero + (digits[i] - '0')));
            count++;
        }

        var builder = new StringBuilder(reversed.Length + 2);
        for (int i = reversed.Length - 1; i >= 0; i--)
        {
            builder.Append(reversed[i]);
        }

        if (ordinal)
        {
            builder.Append(OrdinalSuffix(value));
        }

        return builder.ToString();
    }

    public static string OrdinalSuffix(decimal value)
    {
        decimal lastTwo = value % 100;
        if (lastTwo is >= 11 and <= 13)
        {
            return "th";
        }

        return (value % 10) switch
        {
            1 => "st",
            2 => "nd",
            3 => "rd",
            _ => "th",
        };
    }

    private static string Alphabetic(decimal value, char first)
    {
        var builder = new StringBuilder();
        while (value > 0)
        {
            value--;
            builder.Insert(0, (char)(first + (int)(value % 26)));
            value = decimal.Truncate(value / 26);
        }

        return builder.ToString();
    }

    private static readonly (int Value, string Text)[] s_roman =
    [
        (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"),
        (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
    ];

    private static string Roman(decimal value)
    {
        if (value >= 100000)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }

        int n = (int)value;
        var builder = new StringBuilder();
        foreach ((int v, string text) in s_roman)
        {
            while (n >= v)
            {
                builder.Append(text);
                n -= v;
            }
        }

        return builder.ToString();
    }

    private static readonly string[] s_ones =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];

    private static readonly string[] s_tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static readonly string[] s_scales =
    [
        "", "thousand", "million", "billion", "trillion", "quadrillion", "quintillion", "sextillion", "septillion", "octillion",
    ];

    /// <summary>English words: "one thousand two hundred and thirty-four"; ordinals "...thirty-fourth".</summary>
    public static string Words(decimal value, bool ordinal)
    {
        string words = value == 0 ? "zero" : CardinalWords(value);
        return ordinal ? OrdinalWords(words) : words;
    }

    private static string CardinalWords(decimal value)
    {
        var groups = new List<int>();
        while (value > 0)
        {
            groups.Add((int)(value % 1000));
            value = decimal.Truncate(value / 1000);
        }

        var parts = new List<string>();
        for (int i = groups.Count - 1; i >= 0; i--)
        {
            int group = groups[i];
            if (group == 0)
            {
                continue;
            }

            string text = GroupWords(group, andBeforeTens: i == 0 && group < 100 && groups.Count > 1);
            parts.Add(s_scales[i].Length == 0 ? text : text + " " + s_scales[i]);
        }

        return string.Join(" ", parts);
    }

    private static string GroupWords(int group, bool andBeforeTens)
    {
        var builder = new StringBuilder();
        if (group >= 100)
        {
            builder.Append(s_ones[group / 100]).Append(" hundred");
            group %= 100;
            if (group > 0)
            {
                builder.Append(" and ");
            }
        }
        else if (andBeforeTens)
        {
            builder.Append("and ");
        }

        if (group >= 20)
        {
            builder.Append(s_tens[group / 10]);
            if (group % 10 > 0)
            {
                builder.Append('-').Append(s_ones[group % 10]);
            }
        }
        else if (group > 0)
        {
            builder.Append(s_ones[group]);
        }

        return builder.ToString();
    }

    private static string OrdinalWords(string words)
    {
        int start = Math.Max(words.LastIndexOf(' '), words.LastIndexOf('-')) + 1;
        string last = words.Substring(start);
        string ordinal = last switch
        {
            "one" => "first",
            "two" => "second",
            "three" => "third",
            "five" => "fifth",
            "eight" => "eighth",
            "nine" => "ninth",
            "twelve" => "twelfth",
            _ when last.EndsWith("y", StringComparison.Ordinal) => last.Substring(0, last.Length - 1) + "ieth",
            _ => last + "th",
        };

        return words.Substring(0, start) + ordinal;
    }

    public static string TitleCase(string text)
    {
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (i == 0 || chars[i - 1] is ' ' or '-')
            {
                chars[i] = char.ToUpperInvariant(chars[i]);
            }
        }

        return new string(chars);
    }
}

/// <summary>A decimal-digit pattern of format-integer (and of the numeric date/time components).</summary>
internal sealed class DigitPattern
{
    private readonly Dictionary<int, char> _separators = new();

    private DigitPattern(char zero, int mandatory, int optional)
    {
        Zero = zero;
        Mandatory = mandatory;
        Optional = optional;
    }

    /// <summary>The zero digit of the pattern's digit family.</summary>
    public char Zero { get; }

    public int Mandatory { get; }

    public int Optional { get; }

    /// <summary>The interval of regular grouping, or 0.</summary>
    public int Regular { get; private set; }

    public char RegularSeparator { get; private set; }

    public char? SeparatorAt(int position) =>
        Regular > 0 ? (position % Regular == 0 ? RegularSeparator : null)
        : _separators.TryGetValue(position, out char c) ? c : null;

    public static char ZeroOf(char digit) => (char)(digit - (int)char.GetNumericValue(digit));

    public static DigitPattern Parse(string token, string errorCode)
    {
        char? zero = null;
        int mandatory = 0, optional = 0;
        for (int i = 0; i < token.Length; i++)
        {
            char c = token[i];
            if (c == '#')
            {
                if (mandatory > 0)
                {
                    throw Invalid(token, errorCode, "'#' cannot follow a digit");
                }

                optional++;
            }
            else if (char.GetUnicodeCategory(c) == UnicodeCategory.DecimalDigitNumber)
            {
                char family = ZeroOf(c);
                if (zero is { } z && z != family)
                {
                    throw Invalid(token, errorCode, "it mixes digits of different families");
                }

                zero = family;
                mandatory++;
            }
            else if (char.IsLetterOrDigit(c) || char.IsSurrogate(c))
            {
                throw Invalid(token, errorCode, $"'{c}' cannot be a grouping separator");
            }
            else if (i == 0 || i == token.Length - 1 || !IsDigitOrOptional(token[i - 1]))
            {
                throw Invalid(token, errorCode, "a grouping separator must be between digits");
            }
        }

        if (mandatory == 0)
        {
            throw Invalid(token, errorCode, "it has no mandatory digit");
        }

        var pattern = new DigitPattern(zero!.Value, mandatory, optional);
        var positions = new List<(int Position, char Separator)>();
        int count = 0;
        for (int i = token.Length - 1; i >= 0; i--)
        {
            if (IsDigitOrOptional(token[i]))
            {
                count++;
            }
            else
            {
                positions.Add((count, token[i]));
                pattern._separators[count] = token[i];
            }
        }

        if (positions.Count > 0)
        {
            int interval = positions[0].Position;
            bool regular = true;
            for (int i = 0; i < positions.Count; i++)
            {
                regular &= positions[i].Separator == positions[0].Separator && positions[i].Position == interval * (i + 1);
            }

            // Every multiple of the interval below the number of digit positions must be a separator.
            regular &= interval * (positions.Count + 1) >= mandatory + optional;
            if (regular)
            {
                pattern.Regular = interval;
                pattern.RegularSeparator = positions[0].Separator;
            }
        }

        return pattern;

        static bool IsDigitOrOptional(char c) => c == '#' || char.GetUnicodeCategory(c) == UnicodeCategory.DecimalDigitNumber;
    }

    private static Exception Invalid(string token, string errorCode, string reason) =>
        XPath3Errors.Error(errorCode, $"'{token}' is not a valid decimal digit pattern: {reason}");
}

/// <summary>fn:format-number (Functions and Operators 4.7).</summary>
internal static class NumberFormatter
{
    private sealed class SubPicture
    {
        public string Prefix = string.Empty;
        public string Suffix = string.Empty;
        public int MinInt;
        public int Scaling;
        public List<int> IntGroups = new();
        public int IntRegular;
        public int MinFrac;
        public int MaxFrac;
        public List<int> FracGroups = new();
        public bool HasExponent;
        public int MinExp;
        public bool Percent;
        public bool PerMille;
    }

    private static Exception Picture(string picture, string reason) =>
        XPath3Errors.Error("FODF1310", $"'{picture}' is not a valid format-number() picture: {reason}");

    public static string Format(AtomicValue? value, string picture, DecimalFormat format)
    {
        string[] subPictures = picture.Split(format.PatternSeparator);
        if (subPictures.Length > 2)
        {
            throw Picture(picture, "it has more than two sub-pictures");
        }

        SubPicture positive = Analyze(subPictures[0], format);
        SubPicture? negativePicture = subPictures.Length == 2 ? Analyze(subPictures[1], format) : null;

        bool negative;
        string digits;
        int point;
        switch (value)
        {
            case null:
                return format.NaN;
            case DoubleValue d:
                if (double.IsNaN(d.Value))
                {
                    return format.NaN;
                }

                negative = d.Value < 0 || (d.Value == 0 && 1 / d.Value < 0);
                if (double.IsInfinity(d.Value))
                {
                    SubPicture p = negative ? negativePicture ?? positive : positive;
                    return Prefix(p, negative, negativePicture, format) + format.Infinity + p.Suffix;
                }

                (digits, point) = Decompose(d.IsFloat
                    ? Math.Abs((float)d.Value).ToString("R", CultureInfo.InvariantCulture)
                    : Math.Abs(d.Value).ToString("R", CultureInfo.InvariantCulture));
                break;
            default:
                decimal m = ((DecimalValue)value).Value;
                negative = m < 0;
                (digits, point) = Decompose(Math.Abs(m).ToString(CultureInfo.InvariantCulture));
                break;
        }

        SubPicture pic = negative ? negativePicture ?? positive : positive;
        if (digits.Length > 0)
        {
            point += pic.Percent ? 2 : pic.PerMille ? 3 : 0;
        }

        int exponent = 0;
        if (pic.HasExponent && digits.Length > 0)
        {
            exponent = point - pic.Scaling;
            point = pic.Scaling;
            (digits, point) = RoundHalfEven(digits, point, pic.MaxFrac);
            if (point > pic.Scaling)
            {
                // Rounding carried into a new digit (9.99 -> 10.0): renormalize.
                exponent += point - pic.Scaling;
                point = pic.Scaling;
            }
        }
        else
        {
            (digits, point) = RoundHalfEven(digits, point, pic.MaxFrac);
        }

        string integer = point > 0 ? (digits.Length >= point ? digits.Substring(0, point) : digits + new string('0', point - digits.Length)) : string.Empty;
        string fraction = point >= digits.Length ? string.Empty : point >= 0 ? digits.Substring(point) : new string('0', -point) + digits;
        if (integer.Length < pic.MinInt)
        {
            integer = new string('0', pic.MinInt - integer.Length) + integer;
        }

        if (fraction.Length < pic.MinFrac)
        {
            fraction += new string('0', pic.MinFrac - fraction.Length);
        }

        if (integer.Length == 0 && fraction.Length == 0)
        {
            integer = "0";
        }

        var builder = new StringBuilder();
        builder.Append(Prefix(pic, negative, negativePicture, format));

        // Integer part with its grouping separators.
        var reversed = new StringBuilder();
        for (int i = integer.Length - 1, count = 0; i >= 0; i--, count++)
        {
            if (count > 0 && (pic.IntRegular > 0 ? count % pic.IntRegular == 0 : pic.IntGroups.Contains(count)))
            {
                reversed.Append(format.GroupingSeparator);
            }

            reversed.Append(Digit(integer[i], format));
        }

        for (int i = reversed.Length - 1; i >= 0; i--)
        {
            builder.Append(reversed[i]);
        }

        if (fraction.Length > 0)
        {
            builder.Append(format.DecimalSeparator);
            for (int i = 0; i < fraction.Length; i++)
            {
                if (i > 0 && pic.FracGroups.Contains(i))
                {
                    builder.Append(format.GroupingSeparator);
                }

                builder.Append(Digit(fraction[i], format));
            }
        }

        if (pic.HasExponent)
        {
            builder.Append(format.ExponentSeparator);
            if (exponent < 0)
            {
                builder.Append(format.MinusSign);
            }

            string exponentDigits = Math.Abs(exponent).ToString(CultureInfo.InvariantCulture);
            if (exponentDigits.Length < pic.MinExp)
            {
                exponentDigits = new string('0', pic.MinExp - exponentDigits.Length) + exponentDigits;
            }

            foreach (char c in exponentDigits)
            {
                builder.Append(Digit(c, format));
            }
        }

        builder.Append(pic.Suffix);
        return builder.ToString();
    }

    private static string Prefix(SubPicture picture, bool negative, SubPicture? negativePicture, DecimalFormat format) =>
        negative && negativePicture is null ? format.MinusSign + picture.Prefix : picture.Prefix;

    private static char Digit(char asciiDigit, DecimalFormat format) => (char)(format.ZeroDigit + (asciiDigit - '0'));

    /// <summary>A non-negative number as significant digits D and a point position P: the value is 0.D × 10^P.</summary>
    private static (string Digits, int Point) Decompose(string text)
    {
        int exponent = 0;
        int e = text.IndexOfAny(['E', 'e']);
        if (e >= 0)
        {
            exponent = int.Parse(text.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            text = text.Substring(0, e);
        }

        int dot = text.IndexOf('.');
        string integer = dot < 0 ? text : text.Substring(0, dot);
        string fraction = dot < 0 ? string.Empty : text.Substring(dot + 1);
        string all = integer + fraction;
        int point = integer.Length + exponent;
        int lead = 0;
        while (lead < all.Length && all[lead] == '0')
        {
            lead++;
        }

        all = all.Substring(lead).TrimEnd('0');
        return all.Length == 0 ? (string.Empty, 0) : (all, point - lead);
    }

    private static (string Digits, int Point) RoundHalfEven(string digits, int point, int fractionDigits)
    {
        int keep = point + fractionDigits;
        if (keep >= digits.Length)
        {
            return (digits, point);
        }

        if (keep < 0)
        {
            return (string.Empty, 0);
        }

        char next = digits[keep];
        bool up = next > '5' || (next == '5' && (keep + 1 < digits.Length || (keep > 0 && (digits[keep - 1] - '0') % 2 == 1)));
        char[] kept = digits.Substring(0, keep).ToCharArray();
        string result;
        if (up)
        {
            int i = kept.Length - 1;
            while (i >= 0 && kept[i] == '9')
            {
                kept[i] = '0';
                i--;
            }

            if (i < 0)
            {
                result = "1" + new string(kept);
                point++;
            }
            else
            {
                kept[i]++;
                result = new string(kept);
            }
        }
        else
        {
            result = new string(kept);
        }

        int lead = 0;
        while (lead < result.Length && result[lead] == '0')
        {
            lead++;
        }

        result = result.Substring(lead).TrimEnd('0');
        return result.Length == 0 ? (string.Empty, 0) : (result, point - lead);
    }

    private static SubPicture Analyze(string sub, DecimalFormat f)
    {
        bool IsDigitChar(char c) => c >= f.ZeroDigit && c <= f.ZeroDigit + 9;
        bool IsActive(char c) => c == f.DecimalSeparator || c == f.GroupingSeparator || c == f.Digit || IsDigitChar(c);

        int first = -1, last = -1;
        for (int i = 0; i < sub.Length; i++)
        {
            if (IsActive(sub[i]))
            {
                first = first < 0 ? i : first;
                last = i;
            }
        }

        bool hasDigit = false;
        for (int i = Math.Max(first, 0); i <= last; i++)
        {
            hasDigit |= sub[i] == f.Digit || IsDigitChar(sub[i]);
        }

        if (!hasDigit)
        {
            throw Picture(sub, "a sub-picture needs at least one digit or '#'");
        }

        int exponentAt = -1;
        for (int i = first; i <= last; i++)
        {
            if (IsActive(sub[i]))
            {
                continue;
            }

            bool digitsFollow = exponentAt < 0 && i > first && i < last;
            for (int j = i + 1; digitsFollow && j <= last; j++)
            {
                digitsFollow = IsDigitChar(sub[j]);
            }

            if (sub[i] == f.ExponentSeparator && digitsFollow)
            {
                exponentAt = i;
                break;
            }

            throw Picture(sub, $"the passive character '{sub[i]}' is between active characters");
        }

        var result = new SubPicture
        {
            Prefix = sub.Substring(0, first),
            Suffix = sub.Substring(last + 1),
            HasExponent = exponentAt >= 0,
            MinExp = exponentAt >= 0 ? last - exponentAt : 0,
        };

        int percents = 0, perMilles = 0;
        foreach (char c in result.Prefix + result.Suffix)
        {
            percents += c == f.Percent ? 1 : 0;
            perMilles += c == f.PerMille ? 1 : 0;
        }

        if (percents + perMilles > 1)
        {
            throw Picture(sub, "it has more than one percent or per-mille sign");
        }

        if (result.HasExponent && percents + perMilles > 0)
        {
            throw Picture(sub, "it has both an exponent and a percent or per-mille sign");
        }

        result.Percent = percents > 0;
        result.PerMille = perMilles > 0;

        string mantissa = sub.Substring(first, (exponentAt >= 0 ? exponentAt : last + 1) - first);
        int point = mantissa.IndexOf(f.DecimalSeparator);
        if (point >= 0 && mantissa.IndexOf(f.DecimalSeparator, point + 1) >= 0)
        {
            throw Picture(sub, "it has more than one decimal separator");
        }

        for (int i = 0; i < mantissa.Length; i++)
        {
            if (mantissa[i] != f.GroupingSeparator)
            {
                continue;
            }

            bool nextToPoint = (i > 0 && mantissa[i - 1] == f.DecimalSeparator) || (i + 1 < mantissa.Length && mantissa[i + 1] == f.DecimalSeparator);
            bool doubled = i > 0 && mantissa[i - 1] == f.GroupingSeparator;
            bool atEnd = point < 0 && i == mantissa.Length - 1;
            if (nextToPoint || doubled || atEnd)
            {
                throw Picture(sub, "a grouping separator is misplaced");
            }
        }

        string integer = point < 0 ? mantissa : mantissa.Substring(0, point);
        string fraction = point < 0 ? string.Empty : mantissa.Substring(point + 1);

        bool seenMandatory = false;
        int count = 0;
        foreach (char c in integer)
        {
            if (IsDigitChar(c))
            {
                seenMandatory = true;
                result.MinInt++;
            }
            else if (c == f.Digit && seenMandatory)
            {
                throw Picture(sub, "'#' cannot follow a digit in the integer part");
            }
        }

        for (int i = integer.Length - 1; i >= 0; i--)
        {
            if (integer[i] == f.GroupingSeparator)
            {
                result.IntGroups.Add(count);
            }
            else
            {
                count++;
            }
        }

        if (result.IntGroups.Count > 0)
        {
            bool regular = true;
            for (int i = 0; i < result.IntGroups.Count; i++)
            {
                regular &= result.IntGroups[i] == result.IntGroups[0] * (i + 1);
            }

            // Every multiple of the interval within the integer part's digit positions must hold a separator.
            regular &= result.IntGroups[0] * (result.IntGroups.Count + 1) >= count;
            result.IntRegular = regular && result.IntGroups[0] > 0 ? result.IntGroups[0] : 0;
        }

        bool seenOptional = false;
        count = 0;
        foreach (char c in fraction)
        {
            if (IsDigitChar(c))
            {
                if (seenOptional)
                {
                    throw Picture(sub, "a digit cannot follow '#' in the fractional part");
                }

                result.MinFrac++;
                result.MaxFrac++;
                count++;
            }
            else if (c == f.Digit)
            {
                seenOptional = true;
                result.MaxFrac++;
                count++;
            }
            else if (c == f.GroupingSeparator)
            {
                result.FracGroups.Add(count);
            }
        }

        // Functions and Operators 4.7.4: the adjustments, in this order.
        result.Scaling = result.MinInt;
        if (result.MinInt == 0 && result.MaxFrac == 0)
        {
            if (result.HasExponent)
            {
                result.MinFrac = 1;
                result.MaxFrac = 1;
            }
            else
            {
                result.MinInt = 1;
            }
        }

        if (result.HasExponent && result.MinInt == 0 && integer.IndexOf(f.Digit) >= 0)
        {
            result.MinInt = 1;
        }

        if (result.MinInt == 0 && result.MinFrac == 0)
        {
            result.MinFrac = 1;
        }

        return result;
    }
}

/// <summary>fn:format-dateTime, fn:format-date and fn:format-time (Functions and Operators 9.8).</summary>
internal static class DateTimeFormatter
{
    private static readonly string[] s_months =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private static readonly string[] s_days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    private static Exception Picture(string reason) => XPath3Errors.Error("FOFD1340", reason);

    public static string Format(DateTimeValue value, string picture)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < picture.Length; i++)
        {
            char c = picture[i];
            if (c == '[')
            {
                if (i + 1 < picture.Length && picture[i + 1] == '[')
                {
                    builder.Append('[');
                    i++;
                    continue;
                }

                int close = picture.IndexOf(']', i + 1);
                if (close < 0)
                {
                    throw Picture($"'{picture}': a '[' has no matching ']'");
                }

                var marker = new StringBuilder();
                for (int j = i + 1; j < close; j++)
                {
                    if (!char.IsWhiteSpace(picture[j]))
                    {
                        marker.Append(picture[j]);
                    }
                }

                builder.Append(FormatComponent(value, marker.ToString()));
                i = close;
            }
            else if (c == ']')
            {
                if (i + 1 < picture.Length && picture[i + 1] == ']')
                {
                    builder.Append(']');
                    i++;
                    continue;
                }

                throw Picture($"'{picture}': a ']' outside a variable marker must be doubled");
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static string FormatComponent(DateTimeValue value, string marker)
    {
        if (marker.Length == 0)
        {
            throw Picture("an empty variable marker []");
        }

        char component = marker[0];
        string rest = marker.Substring(1);
        int comma = rest.LastIndexOf(',');
        string presentation = comma < 0 ? rest : rest.Substring(0, comma);
        (int? min, int? max) = comma < 0 ? (null, null) : ParseWidth(rest.Substring(comma + 1));

        bool dateComponent = "YMDdFWwE".IndexOf(component) >= 0;
        bool timeComponent = "HhPmsf".IndexOf(component) >= 0;
        if (!dateComponent && !timeComponent && "ZzC".IndexOf(component) < 0)
        {
            throw Picture($"[{marker}]: '{component}' is not a date or time component");
        }

        if ((dateComponent && !value.HasDate) || (timeComponent && !value.HasTime))
        {
            throw XPath3Errors.Error("FOFD1350", $"[{marker}]: a {value.Kind} has no '{component}' component");
        }

        char? second = null;
        if (presentation.Length > 1 && presentation[presentation.Length - 1] is 'o' or 't' or 'c')
        {
            second = presentation[presentation.Length - 1];
            presentation = presentation.Substring(0, presentation.Length - 1);
        }

        string defaultPresentation = component switch
        {
            'F' or 'P' or 'C' or 'E' => "n",
            'm' or 's' => "01",
            'Z' or 'z' => "01:01",
            _ => "1",
        };

        if (presentation.Length == 0)
        {
            presentation = defaultPresentation;
        }

        bool ordinal = second == 'o';
        bool names = presentation is "N" or "n" or "Nn";
        long days = Temporal.DaysFromCivil(value.Year, value.Month, value.Day);
        switch (component)
        {
            case 'Z' or 'z':
                return FormatTimezone(value.Timezone, presentation, second, gmt: component == 'z');
            case 'f':
                return FractionalSeconds(value.Second, names ? "1" : presentation, min, max);
            case 'M' when names:
                return Name(s_months[value.Month - 1], presentation, min, max);
            case 'F' when names:
                return Name(s_days[Temporal.DayOfWeek(days) - 1], presentation, min, max);
            case 'P':
                return Name(value.Hour < 12 ? "am" : "pm", names ? presentation : "n", min, max);
            case 'E':
                return Name(value.Year > 0 ? "AD" : "BC", names ? presentation : "n", min, max);
            case 'C':
                return Name("ISO", names ? presentation : "n", min, max);
        }

        decimal number = component switch
        {
            'Y' => value.Year,
            'M' => value.Month,
            'D' => value.Day,
            'd' => days - Temporal.DaysFromCivil(value.Year, 1, 1) + 1,
            'F' => Temporal.DayOfWeek(days),
            'W' => Week(days, yearly: true),
            'w' => Week(days, yearly: false),
            'H' => value.Hour,
            'h' => value.Hour % 12 == 0 ? 12 : value.Hour % 12,
            'm' => value.Minute,
            _ => decimal.Truncate(value.Second),
        };

        if (names)
        {
            presentation = defaultPresentation; // names are not defined for this component
        }

        if (!IntegerFormatter.HasDigit(presentation))
        {
            return IntegerFormatter.FormatToken(number, presentation, ordinal, "FOFD1340");
        }

        DigitPattern pattern = DigitPattern.Parse(presentation, "FOFD1340");
        if (component == 'Y' && max is null && pattern.Mandatory + pattern.Optional == 2)
        {
            max = 2; // [Y01]: the last two digits of the year
        }

        if (component == 'Y' && max is { } maxDigits)
        {
            decimal limit = 1;
            for (int i = 0; i < maxDigits && limit < 1e27m; i++)
            {
                limit *= 10;
            }

            number %= limit;
        }

        string text = IntegerFormatter.FormatDigits(Math.Abs(number), pattern, ordinal: false);
        if (min is { } minDigits && text.Length < minDigits)
        {
            text = new string(pattern.Zero, minDigits - text.Length) + text;
        }

        if (ordinal)
        {
            text += IntegerFormatter.OrdinalSuffix(Math.Abs(number));
        }

        return number < 0 ? "-" + text : text;
    }

    private static (int? Min, int? Max) ParseWidth(string width)
    {
        int dash = width.IndexOf('-');
        string minText = dash < 0 ? width : width.Substring(0, dash);
        string? maxText = dash < 0 ? null : width.Substring(dash + 1);
        return (Parse(minText), maxText is null ? null : Parse(maxText));

        int? Parse(string text)
        {
            if (text == "*")
            {
                return null;
            }

            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0
                ? n
                : throw Picture($"'{width}' is not a valid width modifier");
        }
    }

    private static string Name(string name, string presentation, int? min, int? max)
    {
        if (max is { } m && name.Length > m)
        {
            name = name.Substring(0, m);
        }

        name = presentation switch
        {
            "N" => name.ToUpperInvariant(),
            "n" => name.ToLowerInvariant(),
            _ => name.Substring(0, 1).ToUpperInvariant() + name.Substring(1).ToLowerInvariant(),
        };

        return min is { } n && name.Length < n ? name.PadRight(n) : name;
    }

    /// <summary>ISO week of the year, or the week of the month by the same rule (the week of its Thursday).</summary>
    private static long Week(long days, bool yearly)
    {
        long thursday = days - Temporal.DayOfWeek(days) + 4;
        (long year, int month, _) = Temporal.CivilFromDays(thursday);
        long start = Temporal.DaysFromCivil(year, yearly ? 1 : month, 1);
        return (thursday - start) / 7 + 1;
    }

    private static string FractionalSeconds(decimal seconds, string presentation, int? min, int? max)
    {
        string text = Temporal.FormatDecimal(seconds - decimal.Truncate(seconds));
        string fraction = text.IndexOf('.') is int dot and >= 0 ? text.Substring(dot + 1) : string.Empty;
        if (!IntegerFormatter.HasDigit(presentation))
        {
            presentation = "1";
        }

        DigitPattern pattern = DigitPattern.Parse(presentation, "FOFD1340");
        int minDigits = min ?? pattern.Mandatory;
        int? maxDigits = max;
        if (maxDigits is null && (pattern.Optional > 0 || pattern.Mandatory > 1))
        {
            maxDigits = pattern.Mandatory + pattern.Optional;
        }
        if (maxDigits is { } m && fraction.Length > m)
        {
            fraction = fraction.Substring(0, m);
        }

        if (fraction.Length < minDigits)
        {
            fraction += new string('0', minDigits - fraction.Length);
        }

        var builder = new StringBuilder(fraction.Length);
        foreach (char c in fraction)
        {
            builder.Append((char)(pattern.Zero + (c - '0')));
        }

        return builder.ToString();
    }

    private static string FormatTimezone(int? timezone, string presentation, char? second, bool gmt)
    {
        if (presentation == "Z")
        {
            // Military timezones: Z, A to M (without J) east, N to Y west; J is local time.
            if (timezone is null)
            {
                return "J";
            }

            if (timezone.Value % 60 == 0 && Math.Abs(timezone.Value) <= 12 * 60)
            {
                int hours = timezone.Value / 60;
                return hours == 0 ? "Z" : hours > 0 ? "ABCDEFGHIKLM"[hours - 1].ToString() : "NOPQRSTUVWXY"[-hours - 1].ToString();
            }

            presentation = "01:01";
        }

        if (timezone is null)
        {
            return string.Empty;
        }

        if (second == 't' && timezone == 0)
        {
            return "Z";
        }

        if (!IntegerFormatter.HasDigit(presentation))
        {
            presentation = "01:01";
        }

        int separatorAt = -1;
        for (int i = 0; i < presentation.Length; i++)
        {
            if (char.GetUnicodeCategory(presentation[i]) != UnicodeCategory.DecimalDigitNumber)
            {
                separatorAt = i;
                break;
            }
        }

        string hourDigits;
        string? minuteDigits;
        string separator = string.Empty;
        if (separatorAt >= 0)
        {
            hourDigits = presentation.Substring(0, separatorAt);
            separator = presentation[separatorAt].ToString();
            minuteDigits = presentation.Substring(separatorAt + 1);
        }
        else if (presentation.Length >= 3)
        {
            hourDigits = presentation.Substring(0, presentation.Length - 2);
            minuteDigits = presentation.Substring(presentation.Length - 2);
        }
        else
        {
            hourDigits = presentation;
            minuteDigits = null;
        }

        int abs = Math.Abs(timezone.Value);
        string text = (timezone.Value < 0 ? "-" : "+") + (abs / 60).ToString(CultureInfo.InvariantCulture).PadLeft(Math.Max(hourDigits.Length, 1), '0');
        if (minuteDigits is not null && minuteDigits.Length > 0)
        {
            text += separator + (abs % 60).ToString("00", CultureInfo.InvariantCulture);
        }
        else if (abs % 60 != 0)
        {
            text += ":" + (abs % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        return gmt ? "GMT" + text : text;
    }
}
