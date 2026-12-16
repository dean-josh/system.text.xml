using XmlNext.Text.Xml.XPath;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>XPath 3.1 dates, times, durations, binary types and the formatting functions (Functions and Operators 3.1).</summary>
[TestClass]
public class XPath3TemporalTests
{
    private static string Eval(string xpath) => XPath3Expression.Compile(xpath).Evaluate().ToString();

    [TestMethod]
    [DataRow("xs:date('2024-02-29')", "2024-02-29")]
    [DataRow("xs:dateTime('2024-01-31T24:00:00Z')", "2024-02-01T00:00:00Z")]
    [DataRow("xs:dateTime('2024-01-31T10:20:30.500+05:30')", "2024-01-31T10:20:30.5+05:30")]
    [DataRow("xs:time('23:59:59.99-14:00')", "23:59:59.99-14:00")]
    [DataRow("xs:time('24:00:00')", "00:00:00")]
    [DataRow("xs:gYearMonth('2024-07')", "2024-07")]
    [DataRow("xs:gMonthDay('--02-29')", "--02-29")]
    [DataRow("xs:gDay('---31Z')", "---31Z")]
    [DataRow("xs:gMonth('--12')", "--12")]
    [DataRow("xs:gYear('-0044')", "-0044")]
    [DataRow("xs:duration('P1Y14M3DT25H61M')", "P2Y2M4DT2H1M")]
    [DataRow("xs:dayTimeDuration('PT36H')", "P1DT12H")]
    [DataRow("xs:yearMonthDuration('P18M')", "P1Y6M")]
    [DataRow("xs:dayTimeDuration('-PT0.5S')", "-PT0.5S")]
    [DataRow("xs:dayTimeDuration('PT0S')", "PT0S")]
    [DataRow("xs:yearMonthDuration('P0Y')", "P0M")]
    [DataRow("xs:duration('P1Y2M3DT4H') cast as xs:yearMonthDuration", "P1Y2M")]
    [DataRow("xs:duration('P1Y2M3DT4H') cast as xs:dayTimeDuration", "P3DT4H")]
    [DataRow("xs:dateTime('2024-03-15T08:30:00Z') cast as xs:date", "2024-03-15Z")]
    [DataRow("xs:dateTime('2024-03-15T08:30:00') cast as xs:time", "08:30:00")]
    [DataRow("xs:date('2024-03-15') cast as xs:dateTime", "2024-03-15T00:00:00")]
    [DataRow("xs:date('2024-03-15') cast as xs:gMonthDay", "--03-15")]
    [DataRow("xs:hexBinary('0fA0')", "0FA0")]
    [DataRow("xs:base64Binary(xs:hexBinary('48656C6C6F'))", "SGVsbG8=")]
    [DataRow("xs:hexBinary(xs:base64Binary('SGVsbG8='))", "48656C6C6F")]
    [DataRow("'2024-13-01' castable as xs:date", "false")]
    [DataRow("'2023-02-29' castable as xs:date", "false")]
    [DataRow("'P1Y' castable as xs:dayTimeDuration", "false")]
    [DataRow("'PT' castable as xs:duration", "false")]
    [DataRow("'P' castable as xs:duration", "false")]
    [DataRow("xs:dateTimeStamp('2024-01-01T00:00:00Z') instance of xs:dateTime", "true")]
    [DataRow("'2024-01-01T00:00:00' castable as xs:dateTimeStamp", "false")]
    [DataRow("xs:untypedAtomic('2024-01-01') cast as xs:date", "2024-01-01")]
    public void LexicalFormsAndCasts(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("xs:date('2024-03-01') - xs:date('2024-02-01')", "P29D")]
    [DataRow("xs:dateTime('2024-01-01T12:00:00Z') - xs:dateTime('2024-01-01T10:30:00-01:00')", "PT30M")]
    [DataRow("xs:dateTime('2024-01-01T12:00:00') - xs:dateTime('2024-01-01T10:30:00')", "PT1H30M")]
    [DataRow("xs:date('2024-01-31') + xs:yearMonthDuration('P1M')", "2024-02-29")]
    [DataRow("xs:date('2023-01-31') + xs:yearMonthDuration('P1M')", "2023-02-28")]
    [DataRow("xs:yearMonthDuration('P1Y') + xs:date('2023-05-01')", "2024-05-01")]
    [DataRow("xs:dateTime('2024-12-31T23:00:00Z') + xs:dayTimeDuration('PT2H')", "2025-01-01T01:00:00Z")]
    [DataRow("xs:dateTime('2024-01-01T00:00:00Z') + xs:dayTimeDuration('PT0.001S')", "2024-01-01T00:00:00.001Z")]
    [DataRow("xs:time('23:30:00') + xs:dayTimeDuration('PT1H')", "00:30:00")]
    [DataRow("xs:time('01:00:00') - xs:dayTimeDuration('PT2H')", "23:00:00")]
    [DataRow("xs:date('2024-03-10') - xs:dayTimeDuration('P10D')", "2024-02-29")]
    [DataRow("xs:yearMonthDuration('P1Y') + xs:yearMonthDuration('P6M')", "P1Y6M")]
    [DataRow("xs:yearMonthDuration('P2Y') * 1.5", "P3Y")]
    [DataRow("xs:yearMonthDuration('P1M') div 2", "P1M")]
    [DataRow("xs:dayTimeDuration('PT1H') * 2.5", "PT2H30M")]
    [DataRow("xs:dayTimeDuration('P1D') div xs:dayTimeDuration('PT6H')", "4")]
    [DataRow("xs:yearMonthDuration('P3Y') div xs:yearMonthDuration('P1Y6M')", "2")]
    [DataRow("-xs:dayTimeDuration('PT1M')", "-PT1M")]
    [DataRow("2 * xs:dayTimeDuration('PT1S')", "PT2S")]
    [DataRow("sum((xs:dayTimeDuration('PT1H'), xs:dayTimeDuration('PT30M')))", "PT1H30M")]
    [DataRow("avg((xs:yearMonthDuration('P1Y'), xs:yearMonthDuration('P2Y')))", "P1Y6M")]
    public void Arithmetic(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("xs:dateTime('2024-01-01T12:00:00+01:00') eq xs:dateTime('2024-01-01T11:00:00Z')", "true")]
    [DataRow("xs:date('2024-01-01Z') lt xs:date('2024-01-02Z')", "true")]
    [DataRow("xs:duration('P1Y') eq xs:yearMonthDuration('P12M')", "true")]
    [DataRow("xs:duration('P0D') eq xs:yearMonthDuration('P0M')", "true")]
    [DataRow("xs:yearMonthDuration('P1Y') lt xs:yearMonthDuration('P13M')", "true")]
    [DataRow("xs:dayTimeDuration('P1D') gt xs:dayTimeDuration('PT23H')", "true")]
    [DataRow("xs:gYear('2024') eq xs:gYear('2024')", "true")]
    [DataRow("xs:hexBinary('00FF') lt xs:hexBinary('0100')", "true")]
    [DataRow("max((xs:date('2024-05-01Z'), xs:date('2023-12-31Z')))", "2024-05-01Z")]
    [DataRow("sort((xs:time('12:00:00Z'), xs:time('08:00:00Z')))", "08:00:00Z 12:00:00Z")]
    [DataRow("distinct-values((xs:dayTimeDuration('PT60M'), xs:dayTimeDuration('PT1H')))", "PT1H")]
    [DataRow("xs:untypedAtomic('PT1H') = xs:dayTimeDuration('PT60M')", "true")]
    public void Comparisons(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("years-from-duration(xs:duration('-P2Y3M'))", "-2")]
    [DataRow("months-from-duration(xs:yearMonthDuration('P20M'))", "8")]
    [DataRow("days-from-duration(xs:dayTimeDuration('PT49H'))", "2")]
    [DataRow("hours-from-duration(xs:dayTimeDuration('PT49H'))", "1")]
    [DataRow("minutes-from-duration(xs:dayTimeDuration('-PT90M'))", "-30")]
    [DataRow("seconds-from-duration(xs:dayTimeDuration('PT1M2.5S'))", "2.5")]
    [DataRow("year-from-dateTime(xs:dateTime('1999-12-31T23:59:59Z'))", "1999")]
    [DataRow("month-from-dateTime(xs:dateTime('2024-07-04T00:00:00'))", "7")]
    [DataRow("hours-from-dateTime(xs:dateTime('2024-01-01T13:45:00'))", "13")]
    [DataRow("seconds-from-time(xs:time('10:00:07.25'))", "7.25")]
    [DataRow("timezone-from-date(xs:date('2024-01-01-05:00'))", "-PT5H")]
    [DataRow("timezone-from-time(xs:time('10:00:00'))", "")]
    [DataRow("day-from-date(xs:date('2024-02-29'))", "29")]
    [DataRow("adjust-dateTime-to-timezone(xs:dateTime('2024-01-01T10:00:00+05:00'), xs:dayTimeDuration('-PT5H'))", "2024-01-01T00:00:00-05:00")]
    [DataRow("adjust-dateTime-to-timezone(xs:dateTime('2024-01-01T10:00:00+05:00'), ())", "2024-01-01T10:00:00")]
    [DataRow("adjust-dateTime-to-timezone(xs:dateTime('2024-01-01T10:00:00'), xs:dayTimeDuration('PT2H'))", "2024-01-01T10:00:00+02:00")]
    [DataRow("adjust-date-to-timezone(xs:date('2024-01-01+10:00'), xs:dayTimeDuration('-PT10H'))", "2023-12-31-10:00")]
    [DataRow("adjust-time-to-timezone(xs:time('01:00:00+01:00'), xs:dayTimeDuration('PT0S'))", "00:00:00Z")]
    [DataRow("dateTime(xs:date('2024-06-01Z'), xs:time('12:30:00'))", "2024-06-01T12:30:00Z")]
    [DataRow("current-dateTime() instance of xs:dateTimeStamp", "true")]
    [DataRow("current-date() = xs:date(current-dateTime())", "true")]
    [DataRow("implicit-timezone() instance of xs:dayTimeDuration", "true")]
    [DataRow("current-dateTime() eq current-dateTime()", "true")]
    public void ComponentsAndTimezones(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("format-integer(123, '0000')", "0123")]
    [DataRow("format-integer(1234567, '#,##0')", "1,234,567")]
    [DataRow("format-integer(1234567, '0,000')", "1,234,567")]
    [DataRow("format-integer(123456789, '#,##,##0')", "1234,56,789")]
    [DataRow("format-integer(15, '0001')", "0015")]
    [DataRow("format-integer(-42, '1')", "-42")]
    [DataRow("format-integer(3, '1;o')", "3rd")]
    [DataRow("format-integer(11, '1;o')", "11th")]
    [DataRow("format-integer(22, '1;o')", "22nd")]
    [DataRow("format-integer(28, 'A')", "AB")]
    [DataRow("format-integer(26, 'a')", "z")]
    [DataRow("format-integer(1999, 'I')", "MCMXCIX")]
    [DataRow("format-integer(14, 'i')", "xiv")]
    [DataRow("format-integer(0, 'I')", "0")]
    [DataRow("format-integer(1234, 'w')", "one thousand two hundred and thirty-four")]
    [DataRow("format-integer(1005, 'w')", "one thousand and five")]
    [DataRow("format-integer(101, 'W')", "ONE HUNDRED AND ONE")]
    [DataRow("format-integer(21, 'Ww')", "Twenty-One")]
    [DataRow("format-integer(12, 'w;o')", "twelfth")]
    [DataRow("format-integer(40, 'w;o')", "fortieth")]
    [DataRow("format-integer(7, '١')", "٧")]
    [DataRow("format-integer((), '1')", "")]
    [DataRow("format-integer(5, 'x')", "5")]
    public void FormatInteger(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("format-number(1234.5678, '#,##0.00')", "1,234.57")]
    [DataRow("format-number(0.25, '#%')", "25%")]
    [DataRow("format-number(0.5, '0.0‰')", "500.0‰")]
    [DataRow("format-number(-6, '0.0')", "-6.0")]
    [DataRow("format-number(-6, '0.0;(0.0)')", "(6.0)")]
    [DataRow("format-number(12345, '0.0e0')", "1.2e4")]
    [DataRow("format-number(0.000123, '0.00e00')", "1.23e-04")]
    [DataRow("format-number(1 div 0e0, '0')", "Infinity")]
    [DataRow("format-number(-1 div 0e0, '0')", "-Infinity")]
    [DataRow("format-number(xs:double('NaN'), '0')", "NaN")]
    [DataRow("format-number((), '0')", "NaN")]
    [DataRow("format-number(2.5, '0')", "2")]
    [DataRow("format-number(3.5, '0')", "4")]
    [DataRow("format-number(1e20, '#,##0')", "100,000,000,000,000,000,000")]
    [DataRow("format-number(0.001, '0.##')", "0")]
    [DataRow("format-number(0, '#')", "0")]
    [DataRow("format-number(0.5, '#.#')", ".5")]
    [DataRow("format-number(123.456, '000.0000')", "123.4560")]
    [DataRow("format-number(-0e0, '0')", "-0")]
    [DataRow("format-number(9.99, '0.0e0')", "1.0e1")]
    [DataRow("format-number(12, '$#,##0.00 USD')", "$12.00 USD")]
    [DataRow("format-number(12345, '#.00e0')", "0.12e5")]
    [DataRow("format-number(0, '#.##')", ".0")]
    [DataRow("format-number(1234567, '####,##0')", "1234,567")]
    [DataRow("format-number(xs:float('0.1'), '0.0000000000')", "0.1000000000")]
    public void FormatNumber(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    private const string Moment = "xs:dateTime('2024-03-05T14:07:09.123+05:30')";

    [TestMethod]
    [DataRow("[Y0001]-[M01]-[D01]", "2024-03-05")]
    [DataRow("[D1o] [MNn] [Y]", "5th March 2024")]
    [DataRow("[FNn], [D] [MNn,*-3] [Y01]", "Tuesday, 5 Mar 24")]
    [DataRow("[H01]:[m01]:[s01].[f001]", "14:07:09.123")]
    [DataRow("[h].[m] [PN]", "2.07 PM")]
    [DataRow("[Z]", "+05:30")]
    [DataRow("[Z0101]", "+0530")]
    [DataRow("[z]", "GMT+05:30")]
    [DataRow("[d]", "65")]
    [DataRow("[W]", "10")]
    [DataRow("[F1]", "2")]
    [DataRow("[MI]", "III")]
    [DataRow("[Y,2-2]", "24")]
    [DataRow("[[[Y]]]", "[2024]")]
    [DataRow("[Mn] [MN]", "march MARCH")]
    [DataRow("[Dwo]", "fifth")]
    [DataRow("[f1] [f01]", "123 12")]
    [DataRow("[E]", "ad")]
    [DataRow("[ Y ]", "2024")]
    public void FormatDateTime(string picture, string expected) =>
        Assert.AreEqual(expected, Eval($"format-dateTime({Moment}, '{picture}')"), picture);

    [TestMethod]
    [DataRow("format-time(xs:time('00:05:00Z'), '[h]:[m01] [P] [Z01:01t]')", "12:05 am Z")]
    [DataRow("format-date(xs:date('2024-01-01'), '[Z]')", "")]
    [DataRow("format-dateTime(xs:dateTime('2024-03-05T14:07:09Z'), '[ZZ]')", "Z")]
    [DataRow("format-dateTime(xs:dateTime('2024-03-05T14:07:09-05:00'), '[ZZ]')", "R")]
    [DataRow("format-date(xs:date('2024-12-30'), '[W]')", "1")]
    [DataRow("format-date(xs:date('2024-03-31'), '[w]')", "4")]
    [DataRow("format-date((), '[Y]')", "")]
    [DataRow("format-date(xs:date('2024-01-01'), '[D]/[M]', 'en', (), ())", "1/1")]
    public void FormatDateAndTime(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("3 instance of xs:numeric", "true")]
    [DataRow("'a' instance of xs:numeric", "false")]
    [DataRow("xs:integer#1('42') + 1", "43")]
    [DataRow("for-each(('1', '2'), xs:double#1)", "1 2")]
    [DataRow("round(12345678901234567890.5, 30)", "12345678901234567890.5")]
    public void StageAFollowUps(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("xs:date('2024-02-30')", "FORG0001")]
    [DataRow("xs:hexBinary('ABC')", "FORG0001")]
    [DataRow("xs:dateTime('2024-01-01T00:00:00') + xs:dateTime('2024-01-01T00:00:00')", "XPTY0004")]
    [DataRow("xs:yearMonthDuration('P1Y') lt xs:dayTimeDuration('P1D')", "XPTY0004")]
    [DataRow("xs:duration('P1Y') lt xs:duration('P2Y')", "XPTY0004")]
    [DataRow("xs:gYear('2024') lt xs:gYear('2025')", "XPTY0004")]
    [DataRow("xs:time('12:00:00') cast as xs:date", "XPTY0004")]
    [DataRow("xs:dayTimeDuration('P1D') div 0", "FODT0002")]
    [DataRow("xs:dayTimeDuration('P1D') div xs:dayTimeDuration('PT0S')", "FOAR0001")]
    [DataRow("xs:yearMonthDuration('P1Y') * xs:double('NaN')", "FOCA0005")]
    [DataRow("adjust-dateTime-to-timezone(xs:dateTime('2024-01-01T00:00:00'), xs:dayTimeDuration('PT15H'))", "FODT0003")]
    [DataRow("dateTime(xs:date('2024-01-01Z'), xs:time('00:00:00+01:00'))", "FORG0008")]
    [DataRow("format-date(xs:date('2024-01-01'), '[H]')", "FOFD1350")]
    [DataRow("format-date(xs:date('2024-01-01'), '[Q]')", "FOFD1340")]
    [DataRow("format-date(xs:date('2024-01-01'), '[Y')", "FOFD1340")]
    [DataRow("format-integer(1, '')", "FODF1310")]
    [DataRow("format-integer(1, '#0#')", "FODF1310")]
    [DataRow("format-number(1, '#.#.#')", "FODF1310")]
    [DataRow("format-number(1, '0;0;0')", "FODF1310")]
    [DataRow("format-number(1, '0', 'nope')", "FODF1280")]
    [DataRow("codepoints-to-string(7)", "FOCH0001")]
    public void Errors(string xpath, string code)
    {
        var error = Assert.ThrowsExactly<XPathException>(() => Eval(xpath));
        Assert.AreEqual(code, error.ErrorCode, error.Message);
    }

    [TestMethod]
    public void DotNetValues()
    {
        XPathSequence result = XPath3Expression.Compile(
            "xs:dateTime('2024-03-05T14:07:09.5+01:00'), xs:dateTime('2024-03-05T14:07:09'), xs:date('2024-03-05'), xs:time('10:20:30'), " +
            "xs:dayTimeDuration('PT1H30M'), xs:yearMonthDuration('P1Y'), xs:hexBinary('0102')").Evaluate();
        Assert.AreEqual(new DateTimeOffset(2024, 3, 5, 14, 7, 9, 500, TimeSpan.FromHours(1)), result[0].Value);
        Assert.AreEqual(new DateTime(2024, 3, 5, 14, 7, 9), result[1].Value);
        Assert.AreEqual(new DateTime(2024, 3, 5), result[2].Value);
        Assert.AreEqual(new TimeSpan(10, 20, 30), result[3].Value);
        Assert.AreEqual(new TimeSpan(1, 30, 0), result[4].Value);
        Assert.AreEqual("P1Y", result[5].Value);
        Assert.AreEqual("xs:yearMonthDuration", result[5].TypeName);
        CollectionAssert.AreEqual(new byte[] { 1, 2 }, (byte[])result[6].Value!);

        var options = new XPath3CompileOptions();
        foreach (string name in new[] { "d", "u", "t", "b" })
        {
            options.Variables.Add(name);
        }

        XPathSequence values = XPath3Expression.Compile("$d + xs:dayTimeDuration('PT1H'), $u, $t * 2, string($b)", options).Evaluate(new Dictionary<string, object?>
        {
            ["d"] = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)),
            ["u"] = new DateTime(2024, 1, 1, 8, 0, 0, DateTimeKind.Utc),
            ["t"] = TimeSpan.FromMinutes(90),
            ["b"] = new byte[] { 1, 2, 3 },
        });
        Assert.AreEqual("2024-01-01T01:00:00+02:00 2024-01-01T08:00:00Z PT3H AQID", values.ToString());
    }
}
