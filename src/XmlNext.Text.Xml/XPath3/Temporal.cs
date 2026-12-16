using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>xs:duration, xs:yearMonthDuration and xs:dayTimeDuration: months and seconds, both with the same sign.</summary>
internal sealed class DurationValue : AtomicValue
{
    public DurationValue(long months, decimal seconds, XsType type) : base(type)
    {
        Months = type == XsType.DayTimeDuration ? 0 : months;
        Seconds = type == XsType.YearMonthDuration ? 0 : seconds;
    }

    public long Months { get; }

    public decimal Seconds { get; }

    public bool IsYearMonth => Type == XsType.YearMonthDuration;

    public bool IsDayTime => Type == XsType.DayTimeDuration;

    public bool IsNegative => Months < 0 || Seconds < 0;

    public static DurationValue DayTime(decimal seconds) => new(0, seconds, XsType.DayTimeDuration);

    public static DurationValue YearMonth(long months) => new(months, 0, XsType.YearMonthDuration);

    public override string Lexical
    {
        get
        {
            if (Months == 0 && Seconds == 0)
            {
                return IsYearMonth ? "P0M" : "PT0S";
            }

            var builder = new StringBuilder();
            if (IsNegative)
            {
                builder.Append('-');
            }

            builder.Append('P');
            long months = Math.Abs(Months);
            if (months / 12 != 0)
            {
                builder.Append((months / 12).ToString(CultureInfo.InvariantCulture)).Append('Y');
            }

            if (months % 12 != 0)
            {
                builder.Append((months % 12).ToString(CultureInfo.InvariantCulture)).Append('M');
            }

            decimal seconds = Math.Abs(Seconds);
            decimal days = decimal.Truncate(seconds / 86400);
            seconds -= days * 86400;
            decimal hours = decimal.Truncate(seconds / 3600);
            seconds -= hours * 3600;
            decimal minutes = decimal.Truncate(seconds / 60);
            seconds -= minutes * 60;
            if (days != 0)
            {
                builder.Append(days.ToString("0", CultureInfo.InvariantCulture)).Append('D');
            }

            if (hours != 0 || minutes != 0 || seconds != 0)
            {
                builder.Append('T');
                if (hours != 0)
                {
                    builder.Append(hours.ToString("0", CultureInfo.InvariantCulture)).Append('H');
                }

                if (minutes != 0)
                {
                    builder.Append(minutes.ToString("0", CultureInfo.InvariantCulture)).Append('M');
                }

                if (seconds != 0)
                {
                    builder.Append(Temporal.FormatDecimal(seconds)).Append('S');
                }
            }

            return builder.ToString();
        }
    }
}

/// <summary>
/// xs:dateTime, xs:dateTimeStamp, xs:date, xs:time and the g* types. Fields a type does not have hold the reference
/// values of Functions and Operators section 10.4 (time: 1972-12-31; gMonthDay: 1972; gDay: 1972-12; first day or month).
/// </summary>
internal sealed class DateTimeValue : AtomicValue
{
    public DateTimeValue(XsType type, int year, int month, int day, int hour, int minute, decimal second, int? timezone) : base(type)
    {
        Year = year;
        Month = month;
        Day = day;
        Hour = hour;
        Minute = minute;
        Second = second;
        Timezone = timezone;
    }

    public int Year { get; }

    public int Month { get; }

    public int Day { get; }

    public int Hour { get; }

    public int Minute { get; }

    /// <summary>Seconds with their fraction.</summary>
    public decimal Second { get; }

    /// <summary>The timezone in minutes (east of UTC), or null.</summary>
    public int? Timezone { get; }

    /// <summary>The primitive type (xs:dateTimeStamp is an xs:dateTime).</summary>
    public XsType Kind => Type == XsType.DateTimeStamp ? XsType.DateTime : Type;

    public bool HasDate => Kind == XsType.DateTime || Kind == XsType.Date;

    public bool HasTime => Kind == XsType.DateTime || Kind == XsType.Time;

    /// <summary>Seconds since 0000-01-01T00:00:00 in its own timezone.</summary>
    public decimal LocalSeconds => Temporal.DaysFromCivil(Year, Month, Day) * 86400m + Hour * 3600 + Minute * 60 + Second;

    /// <summary>Seconds since 0000-01-01T00:00:00Z, with the implicit timezone when it has none.</summary>
    public decimal UtcSeconds(int implicitTimezone) => LocalSeconds - (Timezone ?? implicitTimezone) * 60m;

    public DateTimeValue WithTimezone(int? timezone) => new(Type, Year, Month, Day, Hour, Minute, Second, timezone);

    public override string Lexical
    {
        get
        {
            var builder = new StringBuilder(32);
            XsType kind = Kind;
            if (kind == XsType.DateTime || kind == XsType.Date || kind == XsType.GYearMonth || kind == XsType.GYear)
            {
                builder.Append(Temporal.FormatYear(Year));
                if (kind != XsType.GYear)
                {
                    builder.Append('-').Append(Two(Month));
                    if (kind != XsType.GYearMonth)
                    {
                        builder.Append('-').Append(Two(Day));
                    }
                }

                if (kind == XsType.DateTime)
                {
                    builder.Append('T');
                }
            }
            else if (kind == XsType.GMonthDay)
            {
                builder.Append("--").Append(Two(Month)).Append('-').Append(Two(Day));
            }
            else if (kind == XsType.GMonth)
            {
                builder.Append("--").Append(Two(Month));
            }
            else if (kind == XsType.GDay)
            {
                builder.Append("---").Append(Two(Day));
            }

            if (HasTime)
            {
                builder.Append(Two(Hour)).Append(':').Append(Two(Minute)).Append(':').Append(Temporal.FormatSeconds(Second));
            }

            if (Timezone is { } tz)
            {
                builder.Append(Temporal.FormatTimezone(tz));
            }

            return builder.ToString();
        }
    }

    private static string Two(int value) => value.ToString("00", CultureInfo.InvariantCulture);
}

/// <summary>xs:hexBinary and xs:base64Binary.</summary>
internal sealed class BinaryValue(byte[] bytes, XsType type) : AtomicValue(type)
{
    public byte[] Bytes => bytes;

    public override string Lexical => Type == XsType.HexBinary ? Temporal.ToHex(bytes) : Convert.ToBase64String(bytes);
}

/// <summary>Parsing, calendar arithmetic and formatting helpers for the date, time, duration and binary types.</summary>
internal static class Temporal
{
    private const string Tz = @"(Z|[+-][0-9]{2}:[0-9]{2})?";
    private const string YearPattern = @"(-?[0-9]{4,})";
    private const string SecondsPattern = @"([0-9]{2}(?:\.[0-9]+)?)";

    private static readonly Regex s_dateTime = Create($"^{YearPattern}-([0-9]{{2}})-([0-9]{{2}})T([0-9]{{2}}):([0-9]{{2}}):{SecondsPattern}{Tz}$");
    private static readonly Regex s_date = Create($"^{YearPattern}-([0-9]{{2}})-([0-9]{{2}}){Tz}$");
    private static readonly Regex s_time = Create($"^([0-9]{{2}}):([0-9]{{2}}):{SecondsPattern}{Tz}$");
    private static readonly Regex s_gYearMonth = Create($"^{YearPattern}-([0-9]{{2}}){Tz}$");
    private static readonly Regex s_gYear = Create($"^{YearPattern}{Tz}$");
    private static readonly Regex s_gMonthDay = Create($"^--([0-9]{{2}})-([0-9]{{2}}){Tz}$");
    private static readonly Regex s_gDay = Create($"^---([0-9]{{2}}){Tz}$");
    private static readonly Regex s_gMonth = Create($"^--([0-9]{{2}}){Tz}$");
    private static readonly Regex s_duration = Create(
        @"^(-)?P(?:([0-9]+)Y)?(?:([0-9]+)M)?(?:([0-9]+)D)?(T(?:([0-9]+)H)?(?:([0-9]+)M)?(?:([0-9]+(?:\.[0-9]*)?|\.[0-9]+)S)?)?$");

    private static Regex Create(string pattern) => new(pattern, RegexOptions.CultureInvariant);

    [ThreadStatic]
    private static int? t_implicitTimezone;

    /// <summary>
    /// The implicit timezone (minutes): the offset of the evaluation's current dateTime while an expression runs
    /// (<see cref="EnterEvaluation"/>), else the machine's current offset from UTC.
    /// </summary>
    public static int ImplicitTimezone => t_implicitTimezone ?? (int)Math.Round(TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes);

    /// <summary>Fixes the implicit timezone for an evaluation on this thread; returns the previous value to restore.</summary>
    public static int? EnterEvaluation(int timezone)
    {
        int? previous = t_implicitTimezone;
        t_implicitTimezone = timezone;
        return previous;
    }

    public static void ExitEvaluation(int? previous) => t_implicitTimezone = previous;

    // ------------------------------------------------------------------ calendar

    public static long FloorDiv(long a, long b) => a / b - ((a % b != 0) && ((a < 0) != (b < 0)) ? 1 : 0);

    public static long FloorMod(long a, long b) => a - FloorDiv(a, b) * b;

    public static bool IsLeapYear(long year) => FloorMod(year, 4) == 0 && (FloorMod(year, 100) != 0 || FloorMod(year, 400) == 0);

    public static int DaysInMonth(long year, int month) => month switch
    {
        2 => IsLeapYear(year) ? 29 : 28,
        4 or 6 or 9 or 11 => 30,
        _ => 31,
    };

    /// <summary>Days from 0000-01-01 (proleptic Gregorian; year 0 is 1 BCE, as in XML Schema 1.1).</summary>
    public static long DaysFromCivil(long year, int month, int day)
    {
        long y = month <= 2 ? year - 1 : year;
        long era = FloorDiv(y, 400);
        long yoe = y - era * 400;
        long doy = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1;
        long doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
        return era * 146097 + doe + 60; // 0000-03-01 is day 60
    }

    public static (long Year, int Month, int Day) CivilFromDays(long days)
    {
        long z = days - 60;
        long era = FloorDiv(z, 146097);
        long doe = z - era * 146097;
        long yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
        long doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
        long mp = (5 * doy + 2) / 153;
        int day = (int)(doy - (153 * mp + 2) / 5 + 1);
        int month = (int)(mp < 10 ? mp + 3 : mp - 9);
        long year = yoe + era * 400 + (month <= 2 ? 1 : 0);
        return (year, month, day);
    }

    /// <summary>ISO 8601 day of the week: Monday is 1, Sunday 7.</summary>
    public static int DayOfWeek(long days) => (int)FloorMod(days + 5, 7) + 1; // 0000-01-01 was a Saturday

    /// <summary>A value of a date/time type from seconds in its own timezone (time: the time of day).</summary>
    public static DateTimeValue FromLocalSeconds(XsType type, decimal local, int? timezone)
    {
        decimal dayCount = Math.Floor(local / 86400);
        decimal rest = local - dayCount * 86400;
        if (type == XsType.Time)
        {
            return new DateTimeValue(type, 1972, 12, 31, (int)(rest / 3600), (int)(rest % 3600 / 60), rest % 60, timezone);
        }

        (long year, int month, int day) = CivilFromDays((long)dayCount);
        int y = CheckYear(year);
        return type == XsType.Date
            ? new DateTimeValue(type, y, month, day, 0, 0, 0, timezone)
            : new DateTimeValue(type, y, month, day, (int)(rest / 3600), (int)(rest % 3600 / 60), rest % 60, timezone);
    }

    public static int CheckYear(long year) =>
        year is >= int.MinValue and <= int.MaxValue ? (int)year : throw XPath3Errors.Error("FODT0001", $"the year {year} is out of range");

    // ------------------------------------------------------------------ lexical forms

    public static string FormatDecimal(decimal value)
    {
        string text = value.ToString(CultureInfo.InvariantCulture);
        if (text.IndexOf('.') >= 0)
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        return text;
    }

    public static string FormatSeconds(decimal seconds)
    {
        string text = FormatDecimal(seconds);
        int point = text.IndexOf('.');
        return (point < 0 ? text.Length : point) < 2 ? "0" + text : text;
    }

    public static string FormatYear(int year)
    {
        string digits = Math.Abs((long)year).ToString("0000", CultureInfo.InvariantCulture);
        return year < 0 ? "-" + digits : digits;
    }

    public static string FormatTimezone(int minutes)
    {
        if (minutes == 0)
        {
            return "Z";
        }

        int abs = Math.Abs(minutes);
        return (minutes < 0 ? "-" : "+") + (abs / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (abs % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string ToHex(byte[] bytes)
    {
        const string digits = "0123456789ABCDEF";
        var chars = new char[bytes.Length * 2];
        for (int i = 0; i < bytes.Length; i++)
        {
            chars[2 * i] = digits[bytes[i] >> 4];
            chars[2 * i + 1] = digits[bytes[i] & 15];
        }

        return new string(chars);
    }

    // ------------------------------------------------------------------ parsing

    private static XPathException Invalid(string text, XsType type) => XPath3Errors.Cast($"'{text}' is not a valid {type}");

    /// <summary>Parses a date/time type (whitespace already collapsed).</summary>
    public static DateTimeValue ParseDateTime(string text, XsType type)
    {
        XsType kind = type == XsType.DateTimeStamp ? XsType.DateTime : type;
        Regex regex = kind == XsType.DateTime ? s_dateTime
            : kind == XsType.Date ? s_date
            : kind == XsType.Time ? s_time
            : kind == XsType.GYearMonth ? s_gYearMonth
            : kind == XsType.GYear ? s_gYear
            : kind == XsType.GMonthDay ? s_gMonthDay
            : kind == XsType.GDay ? s_gDay
            : s_gMonth;
        Match match = regex.Match(text);
        if (!match.Success)
        {
            throw Invalid(text, type);
        }

        int group = 1;
        int year = 1972, month = 12, day = 31, hour = 0, minute = 0;
        decimal second = 0;
        if (kind == XsType.DateTime || kind == XsType.Date || kind == XsType.GYearMonth || kind == XsType.GYear)
        {
            year = ParseYear(match.Groups[group++].Value, text, type);
            month = 1;
            day = 1;
        }
        else if (kind == XsType.GMonthDay || kind == XsType.GMonth)
        {
            day = 1;
        }

        if (kind == XsType.DateTime || kind == XsType.Date || kind == XsType.GYearMonth || kind == XsType.GMonthDay || kind == XsType.GMonth)
        {
            month = int.Parse(match.Groups[group++].Value, CultureInfo.InvariantCulture);
        }

        if (kind == XsType.DateTime || kind == XsType.Date || kind == XsType.GMonthDay || kind == XsType.GDay)
        {
            day = int.Parse(match.Groups[group++].Value, CultureInfo.InvariantCulture);
        }

        bool endOfDay = false;
        if (kind == XsType.DateTime || kind == XsType.Time)
        {
            hour = int.Parse(match.Groups[group++].Value, CultureInfo.InvariantCulture);
            minute = int.Parse(match.Groups[group++].Value, CultureInfo.InvariantCulture);
            second = decimal.Parse(match.Groups[group++].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            if (hour == 24 && minute == 0 && second == 0)
            {
                endOfDay = true;
                hour = 0;
            }

            if (hour > 23 || minute > 59 || second >= 60)
            {
                throw Invalid(text, type);
            }
        }

        int maxDay = kind == XsType.GDay ? 31 : kind == XsType.GMonthDay ? DaysInMonth(2000, month) : DaysInMonth(year, month);
        if (month is < 1 or > 12 || day < 1 || day > maxDay)
        {
            throw Invalid(text, type);
        }

        int? timezone = ParseTimezone(match.Groups[group].Value, text, type);
        if (type == XsType.DateTimeStamp && timezone is null)
        {
            throw XPath3Errors.Cast($"'{text}' is not a valid xs:dateTimeStamp (it has no timezone)");
        }

        var value = new DateTimeValue(type, year, month, day, hour, minute, second, timezone);
        if (endOfDay && kind == XsType.DateTime)
        {
            // 24:00:00 is the first instant of the next day.
            value = FromLocalSeconds(type, value.LocalSeconds + 86400, timezone);
        }

        return value;
    }

    private static int ParseYear(string digits, string text, XsType type)
    {
        string unsigned = digits.TrimStart('-');
        if (unsigned.Length > 4 && unsigned[0] == '0')
        {
            throw Invalid(text, type);
        }

        return int.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int year)
            ? year
            : throw XPath3Errors.Error("FODT0001", $"the year in '{text}' is out of range");
    }

    private static int? ParseTimezone(string value, string text, XsType type)
    {
        if (value.Length == 0)
        {
            return null;
        }

        if (value == "Z")
        {
            return 0;
        }

        int hours = int.Parse(value.Substring(1, 2), CultureInfo.InvariantCulture);
        int minutes = int.Parse(value.Substring(4, 2), CultureInfo.InvariantCulture);
        if (minutes > 59 || hours > 14 || (hours == 14 && minutes != 0))
        {
            throw Invalid(text, type);
        }

        int total = hours * 60 + minutes;
        return value[0] == '-' ? -total : total;
    }

    /// <summary>Parses xs:duration, xs:yearMonthDuration or xs:dayTimeDuration.</summary>
    public static DurationValue ParseDuration(string text, XsType type)
    {
        Match match = s_duration.Match(text);
        if (!match.Success || text.EndsWith("P", StringComparison.Ordinal) || text.EndsWith("T", StringComparison.Ordinal))
        {
            throw Invalid(text, type);
        }

        bool hasYearMonth = match.Groups[2].Success || match.Groups[3].Success;
        bool hasDayTime = match.Groups[4].Success || match.Groups[5].Success;
        if ((type == XsType.YearMonthDuration && hasDayTime) || (type == XsType.DayTimeDuration && hasYearMonth))
        {
            throw Invalid(text, type);
        }

        try
        {
            long months = checked(Long(match.Groups[2]) * 12 + Long(match.Groups[3]));
            decimal seconds = Dec(match.Groups[4]) * 86400 + Dec(match.Groups[6]) * 3600 + Dec(match.Groups[7]) * 60 + Dec(match.Groups[8]);
            bool negative = match.Groups[1].Success;
            return new DurationValue(negative ? -months : months, negative ? -seconds : seconds, type);
        }
        catch (OverflowException)
        {
            throw XPath3Errors.Error("FODT0002", $"the duration '{text}' is too large");
        }

        static long Long(Group group) => group.Success ? long.Parse(group.Value, CultureInfo.InvariantCulture) : 0;

        static decimal Dec(Group group) => group.Success ? decimal.Parse(group.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) : 0;
    }

    public static BinaryValue ParseBinary(string text, XsType type)
    {
        if (type == XsType.HexBinary)
        {
            if (text.Length % 2 != 0)
            {
                throw Invalid(text, type);
            }

            var bytes = new byte[text.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)((Hex(text[2 * i], text) << 4) | Hex(text[2 * i + 1], text));
            }

            return new BinaryValue(bytes, type);
        }

        string compact = text.Replace(" ", string.Empty);
        if (compact.Length % 4 != 0)
        {
            throw Invalid(text, type);
        }

        foreach (char c in compact)
        {
            if (!(c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '+' or '/' or '='))
            {
                throw Invalid(text, type);
            }
        }

        try
        {
            return new BinaryValue(Convert.FromBase64String(compact), type);
        }
        catch (FormatException)
        {
            throw Invalid(text, type);
        }

        int Hex(char c, string s) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'A' and <= 'F' => c - 'A' + 10,
            >= 'a' and <= 'f' => c - 'a' + 10,
            _ => throw Invalid(s, type),
        };
    }

    public static bool IsDuration(XsType type) => type.DerivesFrom(XsType.Duration);

    public static bool IsDateOrTime(XsType type) =>
        type.Primitive == XsType.DateTime || type == XsType.Date || type == XsType.Time || type == XsType.GYearMonth ||
        type == XsType.GYear || type == XsType.GMonthDay || type == XsType.GDay || type == XsType.GMonth;

    /// <summary>The timezone of a dayTimeDuration in minutes (FODT0003 unless whole minutes within ±14:00).</summary>
    public static int TimezoneMinutes(DurationValue duration)
    {
        decimal seconds = duration.Seconds;
        if (seconds % 60 != 0 || Math.Abs(seconds) > 14 * 3600)
        {
            throw XPath3Errors.Error("FODT0003", $"{duration.Lexical} is not a valid timezone");
        }

        return (int)(seconds / 60);
    }

    /// <summary>fn:adjust-dateTime-to-timezone and its date and time twins.</summary>
    public static DateTimeValue Adjust(DateTimeValue value, int? timezone)
    {
        if (timezone is null || value.Timezone is null)
        {
            return value.WithTimezone(timezone);
        }

        decimal local = value.LocalSeconds + (timezone.Value - value.Timezone.Value) * 60m;
        return FromLocalSeconds(value.Type, local, timezone);
    }
}

/// <summary>Casts among the date, time, duration and binary types (Functions and Operators 19.1.6 to 19.1.8).</summary>
internal static class CastsExtended
{
    public static AtomicValue? Cast(AtomicValue value, XsType target)
    {
        switch (value)
        {
            case DurationValue d when Temporal.IsDuration(target):
                return new DurationValue(d.Months, d.Seconds, target);
            case DateTimeValue dt when Temporal.IsDateOrTime(target):
                return CastDateTime(dt, target);
            case BinaryValue b when target == XsType.HexBinary || target == XsType.Base64Binary:
                return new BinaryValue(b.Bytes, target);
            default:
                return null;
        }
    }

    private static AtomicValue? CastDateTime(DateTimeValue value, XsType target)
    {
        if (!value.HasDate)
        {
            return null; // xs:time and the g* types only cast to themselves (and to strings)
        }

        int? tz = value.Timezone;
        if (target == XsType.DateTime || target == XsType.DateTimeStamp)
        {
            if (target == XsType.DateTimeStamp && tz is null)
            {
                throw XPath3Errors.Cast($"{value.Lexical} has no timezone, so it is not an xs:dateTimeStamp");
            }

            return new DateTimeValue(target, value.Year, value.Month, value.Day, value.Hour, value.Minute, value.Second, tz);
        }

        if (target == XsType.Time)
        {
            return value.Kind == XsType.DateTime ? new DateTimeValue(target, 1972, 12, 31, value.Hour, value.Minute, value.Second, tz) : null;
        }

        return target.LocalName switch
        {
            "date" => new DateTimeValue(target, value.Year, value.Month, value.Day, 0, 0, 0, tz),
            "gYearMonth" => new DateTimeValue(target, value.Year, value.Month, 1, 0, 0, 0, tz),
            "gYear" => new DateTimeValue(target, value.Year, 1, 1, 0, 0, 0, tz),
            "gMonthDay" => new DateTimeValue(target, 1972, value.Month, value.Day, 0, 0, 0, tz),
            "gDay" => new DateTimeValue(target, 1972, 12, value.Day, 0, 0, 0, tz),
            "gMonth" => new DateTimeValue(target, 1972, value.Month, 1, 0, 0, 0, tz),
            _ => null,
        };
    }

    public static AtomicValue? FromString(string collapsed, XsType target)
    {
        if (Temporal.IsDuration(target))
        {
            return Temporal.ParseDuration(collapsed, target);
        }

        if (Temporal.IsDateOrTime(target))
        {
            return Temporal.ParseDateTime(collapsed, target);
        }

        if (target == XsType.HexBinary || target == XsType.Base64Binary)
        {
            return Temporal.ParseBinary(collapsed, target);
        }

        return null;
    }
}

/// <summary>Arithmetic and comparisons of dates, times and durations (Functions and Operators sections 8 and 9).</summary>
internal static class TemporalArithmetic
{
    public static AtomicValue? Compute(ArithmeticOperator op, AtomicValue left, AtomicValue right)
    {
        try
        {
            return (left, right) switch
            {
                (DurationValue a, DurationValue b) => Durations(op, a, b),
                (DurationValue a, _) when right.IsNumeric && op is ArithmeticOperator.Multiply or ArithmeticOperator.Divide => Scale(a, right, op == ArithmeticOperator.Divide),
                (_, DurationValue b) when left.IsNumeric && op == ArithmeticOperator.Multiply => Scale(b, left, divide: false),
                (DateTimeValue a, DateTimeValue b) when op == ArithmeticOperator.Subtract => Difference(a, b),
                (DateTimeValue a, DurationValue b) when op is ArithmeticOperator.Add or ArithmeticOperator.Subtract => AddDuration(a, b, op == ArithmeticOperator.Subtract),
                (DurationValue a, DateTimeValue b) when op == ArithmeticOperator.Add => AddDuration(b, a, subtract: false),
                _ => null,
            };
        }
        catch (OverflowException)
        {
            throw XPath3Errors.Error("FODT0002", "the result of a date, time or duration operation is out of range");
        }
    }

    public static AtomicValue? Negate(AtomicValue value) =>
        value is DurationValue d ? new DurationValue(-d.Months, -d.Seconds, d.Type) : null;

    private static AtomicValue? Durations(ArithmeticOperator op, DurationValue a, DurationValue b)
    {
        if (a.IsYearMonth && b.IsYearMonth)
        {
            return op switch
            {
                ArithmeticOperator.Add => DurationValue.YearMonth(checked(a.Months + b.Months)),
                ArithmeticOperator.Subtract => DurationValue.YearMonth(checked(a.Months - b.Months)),
                ArithmeticOperator.Divide => b.Months == 0
                    ? throw XPath3Errors.Error("FOAR0001", "division of a duration by a zero duration")
                    : DecimalValue.Decimal((decimal)a.Months / b.Months),
                _ => null,
            };
        }

        if (a.IsDayTime && b.IsDayTime)
        {
            return op switch
            {
                ArithmeticOperator.Add => DurationValue.DayTime(a.Seconds + b.Seconds),
                ArithmeticOperator.Subtract => DurationValue.DayTime(a.Seconds - b.Seconds),
                ArithmeticOperator.Divide => b.Seconds == 0
                    ? throw XPath3Errors.Error("FOAR0001", "division of a duration by a zero duration")
                    : DecimalValue.Decimal(a.Seconds / b.Seconds),
                _ => null,
            };
        }

        return null;
    }

    private static AtomicValue? Scale(DurationValue duration, AtomicValue number, bool divide)
    {
        if (!duration.IsYearMonth && !duration.IsDayTime)
        {
            return null;
        }

        decimal factor;
        if (number is DoubleValue d)
        {
            if (double.IsNaN(d.Value))
            {
                throw XPath3Errors.Error("FOCA0005", "a duration cannot be multiplied or divided by NaN");
            }

            if (divide && double.IsInfinity(d.Value))
            {
                return new DurationValue(0, 0, duration.Type);
            }

            if (double.IsInfinity(d.Value) || (divide && d.Value == 0))
            {
                throw XPath3Errors.Error("FODT0002", "the duration would be infinite");
            }

            if (divide)
            {
                return duration.IsYearMonth
                    ? DurationValue.YearMonth(RoundMonths((decimal)(duration.Months / d.Value)))
                    : DurationValue.DayTime((decimal)((double)duration.Seconds / d.Value));
            }

            factor = (decimal)d.Value;
        }
        else
        {
            factor = ((DecimalValue)number).Value;
            if (divide && factor == 0)
            {
                throw XPath3Errors.Error("FODT0002", "division of a duration by zero");
            }
        }

        if (duration.IsYearMonth)
        {
            return DurationValue.YearMonth(RoundMonths(divide ? duration.Months / factor : duration.Months * factor));
        }

        return DurationValue.DayTime(divide ? duration.Seconds / factor : duration.Seconds * factor);
    }

    /// <summary>Months are rounded half up (fn:round).</summary>
    private static long RoundMonths(decimal months) => (long)Math.Floor(months + 0.5m);

    private static AtomicValue? Difference(DateTimeValue a, DateTimeValue b)
    {
        if (a.Kind != b.Kind || !(a.Kind == XsType.DateTime || a.Kind == XsType.Date || a.Kind == XsType.Time))
        {
            return null;
        }

        int tz = Temporal.ImplicitTimezone;
        return DurationValue.DayTime(a.UtcSeconds(tz) - b.UtcSeconds(tz));
    }

    private static AtomicValue? AddDuration(DateTimeValue value, DurationValue duration, bool subtract)
    {
        XsType kind = value.Kind;
        if (duration.IsYearMonth && value.HasDate)
        {
            long total = checked((long)value.Year * 12 + (value.Month - 1) + (subtract ? -duration.Months : duration.Months));
            long year = Temporal.FloorDiv(total, 12);
            int month = (int)Temporal.FloorMod(total, 12) + 1;
            int day = Math.Min(value.Day, Temporal.DaysInMonth(year, month));
            return new DateTimeValue(value.Type, Temporal.CheckYear(year), month, day, value.Hour, value.Minute, value.Second, value.Timezone);
        }

        if (duration.IsDayTime && (kind == XsType.DateTime || kind == XsType.Date || kind == XsType.Time))
        {
            decimal seconds = subtract ? -duration.Seconds : duration.Seconds;
            return Temporal.FromLocalSeconds(value.Type, value.LocalSeconds + seconds, value.Timezone);
        }

        return null;
    }

    public static int? Compare(AtomicValue left, AtomicValue right, bool equalityOnly)
    {
        switch (left, right)
        {
            case (DurationValue a, DurationValue b):
                if (a.IsYearMonth && b.IsYearMonth)
                {
                    return a.Months.CompareTo(b.Months);
                }

                if (a.IsDayTime && b.IsDayTime)
                {
                    return a.Seconds.CompareTo(b.Seconds);
                }

                if (!equalityOnly)
                {
                    throw XPath3Errors.Type($"{a.Type} and {b.Type} values can only be compared for equality");
                }

                return a.Months == b.Months && a.Seconds == b.Seconds ? 0 : 1;
            case (DateTimeValue a, DateTimeValue b) when a.Kind == b.Kind:
                if (!equalityOnly && !(a.Kind == XsType.DateTime || a.Kind == XsType.Date || a.Kind == XsType.Time))
                {
                    throw XPath3Errors.Type($"{a.Kind} values can only be compared for equality");
                }

                int tz = Temporal.ImplicitTimezone;
                return a.UtcSeconds(tz).CompareTo(b.UtcSeconds(tz));
            case (BinaryValue a, BinaryValue b) when a.Type == b.Type:
                int length = Math.Min(a.Bytes.Length, b.Bytes.Length);
                for (int i = 0; i < length; i++)
                {
                    if (a.Bytes[i] != b.Bytes[i])
                    {
                        return a.Bytes[i].CompareTo(b.Bytes[i]);
                    }
                }

                return a.Bytes.Length.CompareTo(b.Bytes.Length);
            default:
                return null;
        }
    }
}
