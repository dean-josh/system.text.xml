using System.Collections.Generic;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>Dates, times and durations (Functions and Operators sections 8 and 9) and the formatting functions (4.6, 4.7, 9.8).</summary>
internal static partial class FunctionLibrary
{
    internal static readonly SequenceType DurationOpt = SequenceType.Atomic(XsType.Duration, Occurrence.ZeroOrOne);
    internal static readonly SequenceType DayTimeOpt = SequenceType.Atomic(XsType.DayTimeDuration, Occurrence.ZeroOrOne);
    internal static readonly SequenceType DateTimeOpt = SequenceType.Atomic(XsType.DateTime, Occurrence.ZeroOrOne);
    internal static readonly SequenceType DateTime1 = SequenceType.Atomic(XsType.DateTime);
    internal static readonly SequenceType DateTimeStamp1 = SequenceType.Atomic(XsType.DateTimeStamp);
    internal static readonly SequenceType DateOpt = SequenceType.Atomic(XsType.Date, Occurrence.ZeroOrOne);
    internal static readonly SequenceType Date1 = SequenceType.Atomic(XsType.Date);
    internal static readonly SequenceType TimeOpt = SequenceType.Atomic(XsType.Time, Occurrence.ZeroOrOne);
    internal static readonly SequenceType Time1 = SequenceType.Atomic(XsType.Time);
    internal static readonly SequenceType DayTime1 = SequenceType.Atomic(XsType.DayTimeDuration);
    internal static readonly SequenceType DecOpt = SequenceType.Atomic(XsType.Decimal, Occurrence.ZeroOrOne);

    private static DurationValue Dur(Sequence value) => (DurationValue)value[0];

    private static DateTimeValue Dt(Sequence value) => (DateTimeValue)value[0];

    private static Sequence Timezone(DateTimeValue value) =>
        value.Timezone is { } tz ? DurationValue.DayTime(tz * 60m) : Sequence.Empty;

    private static void RegisterTemporal()
    {
        // Components of durations (section 8.2).
        Fn("years-from-duration", [DurationOpt], IntOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : I(Dur(a[0]).Months / 12));
        Fn("months-from-duration", [DurationOpt], IntOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : I(Dur(a[0]).Months % 12));
        Fn("days-from-duration", [DurationOpt], IntOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : DecimalValue.Integer(decimal.Truncate(Dur(a[0]).Seconds / 86400)));
        Fn("hours-from-duration", [DurationOpt], IntOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : DecimalValue.Integer(decimal.Truncate(Dur(a[0]).Seconds % 86400 / 3600)));
        Fn("minutes-from-duration", [DurationOpt], IntOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : DecimalValue.Integer(decimal.Truncate(Dur(a[0]).Seconds % 3600 / 60)));
        Fn("seconds-from-duration", [DurationOpt], DecOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : DecimalValue.Decimal(Dur(a[0]).Seconds % 60));

        // Components of dates and times (section 9.5).
        Component("dateTime", DateTimeOpt, "year", v => I(v.Year));
        Component("dateTime", DateTimeOpt, "month", v => I(v.Month));
        Component("dateTime", DateTimeOpt, "day", v => I(v.Day));
        Component("dateTime", DateTimeOpt, "hours", v => I(v.Hour));
        Component("dateTime", DateTimeOpt, "minutes", v => I(v.Minute));
        Component("dateTime", DateTimeOpt, "seconds", v => DecimalValue.Decimal(v.Second), DecOpt);
        Component("dateTime", DateTimeOpt, "timezone", Timezone, DayTimeOpt);
        Component("date", DateOpt, "year", v => I(v.Year));
        Component("date", DateOpt, "month", v => I(v.Month));
        Component("date", DateOpt, "day", v => I(v.Day));
        Component("date", DateOpt, "timezone", Timezone, DayTimeOpt);
        Component("time", TimeOpt, "hours", v => I(v.Hour));
        Component("time", TimeOpt, "minutes", v => I(v.Minute));
        Component("time", TimeOpt, "seconds", v => DecimalValue.Decimal(v.Second), DecOpt);
        Component("time", TimeOpt, "timezone", Timezone, DayTimeOpt);

        // Timezone adjustment (section 9.7).
        foreach ((string name, SequenceType type) in new[] { ("dateTime", DateTimeOpt), ("date", DateOpt), ("time", TimeOpt) })
        {
            Fn($"adjust-{name}-to-timezone", [type], type, (a, _) =>
                a[0].Count == 0 ? Sequence.Empty : Temporal.Adjust(Dt(a[0]), Temporal.ImplicitTimezone));
            Fn($"adjust-{name}-to-timezone", [type, DayTimeOpt], type, (a, _) =>
                a[0].Count == 0 ? Sequence.Empty : Temporal.Adjust(Dt(a[0]), a[1].Count == 0 ? null : Temporal.TimezoneMinutes(Dur(a[1]))));
        }

        // The dynamic context (section 15.3).
        Fn("current-dateTime", [], DateTimeStamp1, (_, c) => Current(c, XsType.DateTimeStamp));
        Fn("current-date", [], Date1, (_, c) => Current(c, XsType.Date));
        Fn("current-time", [], Time1, (_, c) => Current(c, XsType.Time));
        Fn("implicit-timezone", [], DayTime1, (_, c) => DurationValue.DayTime((decimal)c.Environment.Now.Offset.TotalMinutes * 60));

        // fn:dateTime (section 9.3.1).
        Fn("dateTime", [DateOpt, TimeOpt], DateTimeOpt, (a, _) =>
        {
            if (a[0].Count == 0 || a[1].Count == 0)
            {
                return Sequence.Empty;
            }

            DateTimeValue date = Dt(a[0]), time = Dt(a[1]);
            if (date.Timezone is { } x && time.Timezone is { } y && x != y)
            {
                throw XPath3Errors.Error("FORG0008", "fn:dateTime(): the date and the time have different timezones");
            }

            return new DateTimeValue(XsType.DateTime, date.Year, date.Month, date.Day, time.Hour, time.Minute, time.Second, date.Timezone ?? time.Timezone);
        });

        // Formatting (sections 4.6, 4.7 and 9.8).
        Fn("format-integer", [IntOpt, Str1], Str1, (a, _) => S(a[0].Count == 0 ? string.Empty : IntegerFormatter.Format(((DecimalValue)a[0][0]).Value, Str(a[1]))));
        Fn("format-integer", [IntOpt, Str1, StrOpt], Str1, (a, _) => S(a[0].Count == 0 ? string.Empty : IntegerFormatter.Format(((DecimalValue)a[0][0]).Value, Str(a[1]))));
        Fn("format-number", [NumOpt, Str1], Str1, (a, _) => S(NumberFormatter.Format(a[0].Count == 0 ? null : (AtomicValue)a[0][0], Str(a[1]), DecimalFormat.Default)));
        Fn("format-number", [NumOpt, Str1, StrOpt], Str1, (a, c) => S(NumberFormatter.Format(a[0].Count == 0 ? null : (AtomicValue)a[0][0], Str(a[1]), FindDecimalFormat(OptStr(a[2]), c))));
        foreach ((string name, SequenceType type) in new[] { ("dateTime", DateTimeOpt), ("date", DateOpt), ("time", TimeOpt) })
        {
            Fn($"format-{name}", [type, Str1], StrOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : S(DateTimeFormatter.Format(Dt(a[0]), Str(a[1]))));
            Fn($"format-{name}", [type, Str1, StrOpt, StrOpt, StrOpt], StrOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : S(DateTimeFormatter.Format(Dt(a[0]), Str(a[1]))));
        }
    }

    private static void Component(string type, SequenceType parameter, string part, Func<DateTimeValue, Sequence> get, SequenceType? result = null) =>
        Fn($"{part}-from-{type}", [parameter], result ?? IntOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : get(Dt(a[0])));

    private static DateTimeValue Current(DynamicContext context, XsType type)
    {
        DateTimeOffset now = context.Environment.Now;
        decimal second = now.Second + (now.Ticks % TimeSpan.TicksPerSecond) / (decimal)TimeSpan.TicksPerSecond;
        int timezone = (int)now.Offset.TotalMinutes;
        return type == XsType.Time
            ? new DateTimeValue(type, 1972, 12, 31, now.Hour, now.Minute, second, timezone)
            : type == XsType.Date
                ? new DateTimeValue(type, now.Year, now.Month, now.Day, 0, 0, 0, timezone)
                : new DateTimeValue(type, now.Year, now.Month, now.Day, now.Hour, now.Minute, second, timezone);
    }

    private static DecimalFormat FindDecimalFormat(string? name, DynamicContext context)
    {
        if (string.IsNullOrEmpty(name))
        {
            return DecimalFormat.Default;
        }

        return context.Environment.DecimalFormats.TryGetValue(name!, out DecimalFormat? format)
            ? format
            : throw XPath3Errors.Error("FODF1280", $"there is no decimal format named '{name}'");
    }
}
