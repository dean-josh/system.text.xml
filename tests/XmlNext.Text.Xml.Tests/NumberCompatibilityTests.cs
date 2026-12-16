using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SX = System.Xml;

namespace XmlNext.Text.Xml.Tests;

/// <summary>
/// Numbers and booleans must be read and written exactly as System.Xml (<c>System.Xml.XmlConvert</c>, which
/// <c>XmlSerializer</c> uses) reads and writes them: the same inputs accepted, with the same values, and the same text written.
/// Each input is checked against System.Xml itself.
/// </summary>
[TestClass]
public class NumberCompatibilityTests
{
    private static readonly string[] s_inputs =
    [
        "0", "-0", "+0", "007", "+5", "-5", " 5 ", "\t5\n", "\r\n 5", "\v5", "5\v", "\f5", " 5", "5 6",
        "1.0", "1.", ".5", "-.5", "+.5", "5.", "1.50", "-0.00", "0.000", "1,000", "1_000", "0x10", "１２", "−5",
        "5-", "--5", "+-5", "-+5", "", " ", "-", "+", ".", "e5",
        "1e3", "1E3", "1E+3", "1e-3", "1.5E2", "-1.5e-2", "1E", "1E+", "1e3.5",
        "INF", "-INF", "+INF", " INF ", "inf", "Inf", "Infinity", "-Infinity", "+Infinity", "infinity", "∞",
        "NaN", "nan", "NAN", "-NaN", "+NaN",
        "127", "128", "-128", "-129", "255", "256", "-1", "32767", "32768", "65535", "65536",
        "2147483647", "2147483648", "-2147483648", "-2147483649", "4294967295", "4294967296",
        "9223372036854775807", "9223372036854775808", "-9223372036854775808", "-9223372036854775809",
        "18446744073709551615", "18446744073709551616", "000000000000000000000000000000001",
        "79228162514264337593543950335", "79228162514264337593543950336", "-79228162514264337593543950335",
        "0.1234567890123456789012345678", "1.23456789012345678901234567890", "1234567890123456789012345678",
        "0.00000000000000000000000000001", "0.000000000000000000000000000001",
        "3.4028235E+38", "3.4028236E+38", "3.5E38", "1E400", "-1E400", "4.9E-324", "5E-324", "1E-400", "-1E-400",
        "1.7976931348623157E+308", "0.1", "0.30000000000000004", "123456789.123456789",
    ];

    private delegate bool Ours<T>(ReadOnlySpan<byte> utf8, out T value);

    private static void Check<T>(Func<string, T> systemXml, Ours<T> ours, Func<T, T, bool> same)
    {
        var failures = new StringBuilder();
        foreach (string input in s_inputs)
        {
            bool expectedOk;
            T expected = default!;
            try
            {
                expected = systemXml(input);
                expectedOk = true;
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                expectedOk = false;
            }

            bool actualOk = ours(Encoding.UTF8.GetBytes(input), out T actual);
            if (actualOk != expectedOk || (expectedOk && !same(expected, actual)))
            {
                failures.AppendLine($"{typeof(T).Name} '{Escape(input)}': System.Xml {(expectedOk ? $"= {expected}" : "rejects")}, ours {(actualOk ? $"= {actual}" : "rejects")}");
            }
        }

        Assert.AreEqual(string.Empty, failures.ToString());
    }

    private static string Escape(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            sb.Append(c is >= ' ' and < '\u007F' ? c.ToString() : $"\\u{(int)c:X4}");
        }

        return sb.ToString();
    }

    private static bool SameDecimal(decimal a, decimal b) => decimal.GetBits(a).AsSpan().SequenceEqual(decimal.GetBits(b));

    private static bool SameDouble(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

    private static bool SameSingle(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    [TestMethod]
    public void IntegersAreReadAsSystemXmlReadsThem()
    {
        Check(SX.XmlConvert.ToSByte, XmlValueConverter.TryParse, (a, b) => a == b);
        Check(SX.XmlConvert.ToByte, XmlValueConverter.TryParse, (a, b) => a == b);
        Check(SX.XmlConvert.ToInt16, XmlValueConverter.TryParse, (a, b) => a == b);
        Check(SX.XmlConvert.ToUInt16, XmlValueConverter.TryParse, (a, b) => a == b);
        Check(SX.XmlConvert.ToInt32, XmlValueConverter.TryParse, (a, b) => a == b);
        Check(SX.XmlConvert.ToUInt32, XmlValueConverter.TryParse, (a, b) => a == b);
        Check(SX.XmlConvert.ToInt64, XmlValueConverter.TryParse, (a, b) => a == b);
        Check(SX.XmlConvert.ToUInt64, XmlValueConverter.TryParse, (a, b) => a == b);
    }

    [TestMethod]
    public void DecimalsAreReadAsSystemXmlReadsThem() =>
        Check(SX.XmlConvert.ToDecimal, XmlValueConverter.TryParse, SameDecimal); // including the scale (1.50) and sign

    [TestMethod]
    public void FloatingPointIsReadAsSystemXmlReadsIt()
    {
        Check(SX.XmlConvert.ToDouble, XmlValueConverter.TryParse, SameDouble); // bit for bit: -0, NaN, rounding
        Check(SX.XmlConvert.ToSingle, XmlValueConverter.TryParse, SameSingle);
    }

    [TestMethod]
    public void BooleansAreReadAsSystemXmlReadsThem()
    {
        string[] inputs = ["true", "false", "1", "0", " true ", "\ttrue\n", "True", "TRUE", "False", "yes", "no", "", " ", "2", "01", "\vtrue", "t"];
        foreach (string input in inputs)
        {
            bool expectedOk;
            bool expected = false;
            try
            {
                expected = SX.XmlConvert.ToBoolean(input);
                expectedOk = true;
            }
            catch (FormatException)
            {
                expectedOk = false;
            }

            bool actualOk = XmlValueConverter.TryParse(Encoding.UTF8.GetBytes(input), out bool actual);
            Assert.AreEqual(expectedOk, actualOk, $"'{Escape(input)}'");
            Assert.AreEqual(expected, actual, $"'{Escape(input)}'");
        }
    }

    [TestMethod]
    public void PublicXmlConvertMatchesSystemXml()
    {
        foreach (string input in s_inputs)
        {
            AssertSame(() => SX.XmlConvert.ToInt32(input), () => XmlConvert.ToInt32(input), input);
            AssertSame(() => SX.XmlConvert.ToUInt32(input), () => XmlConvert.ToUInt32(input), input);
            AssertSame(() => SX.XmlConvert.ToByte(input), () => XmlConvert.ToByte(input), input);
            AssertSame(() => SX.XmlConvert.ToDecimal(input), () => XmlConvert.ToDecimal(input), input);
            AssertSame(() => BitConverter.DoubleToInt64Bits(SX.XmlConvert.ToDouble(input)), () => BitConverter.DoubleToInt64Bits(XmlConvert.ToDouble(input)), input);
            AssertSame(() => BitConverter.SingleToInt32Bits(SX.XmlConvert.ToSingle(input)), () => BitConverter.SingleToInt32Bits(XmlConvert.ToSingle(input)), input);
        }
    }

    private static void AssertSame<T>(Func<T> systemXml, Func<T> ours, string input)
    {
        string expected;
        try
        {
            expected = "= " + systemXml();
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            expected = "rejects";
        }

        string actual;
        try
        {
            actual = "= " + ours();
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            actual = "rejects";
        }

        Assert.AreEqual(expected, actual, $"{typeof(T).Name} '{Escape(input)}'");
    }

    [TestMethod]
    public void NumbersAreWrittenAsSystemXmlWritesThem()
    {
        double[] doubles =
        [
            0, -0d, 1, -1, 0.1, 0.30000000000000004, 1.5, 123.456, 1e20, 1e21, 1e-5, 1e-7, 123456789012345680000d,
            double.MaxValue, double.MinValue, double.Epsilon, -double.Epsilon, double.NaN, double.PositiveInfinity, double.NegativeInfinity,
            Math.PI, -Math.E, 9007199254740993d,
        ];
        foreach (double d in doubles)
        {
            Assert.AreEqual(SX.XmlConvert.ToString(d), XmlConvert.ToString(d), $"double {d:R}");
            Assert.AreEqual(SX.XmlConvert.ToString((float)d), XmlConvert.ToString((float)d), $"float {(float)d:R}");
        }

        decimal[] decimals = [0m, 1.50m, -1.50m, 0.000m, decimal.MaxValue, decimal.MinValue, 0.0000000000000000000000000001m, 123456789.123456789m];
        foreach (decimal m in decimals)
        {
            Assert.AreEqual(SX.XmlConvert.ToString(m), XmlConvert.ToString(m), $"decimal {m}");
        }

        long[] longs = [0, -1, long.MaxValue, long.MinValue];
        foreach (long l in longs)
        {
            Assert.AreEqual(SX.XmlConvert.ToString(l), XmlConvert.ToString(l));
        }

        Assert.AreEqual(SX.XmlConvert.ToString(true), XmlConvert.ToString(true));
        Assert.AreEqual(SX.XmlConvert.ToString(false), XmlConvert.ToString(false));
    }

    public class Numbers
    {
        public int I { get; set; }

        public uint U { get; set; }

        public decimal M { get; set; }

        public double D { get; set; }

        public bool B { get; set; }
    }

    [TestMethod]
    public void SerializerFollowsTheSameRules()
    {
        Numbers n = XmlSerializer.Deserialize<Numbers>("<Numbers><I> +7 </I><U>7</U><M>1.50</M><D>-INF</D><B> 1 </B></Numbers>")!;
        Assert.AreEqual(7, n.I);
        Assert.AreEqual(1.50m, n.M);
        Assert.AreEqual("1.50", n.M.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.AreEqual(double.NegativeInfinity, n.D);
        Assert.IsTrue(n.B);

        // Forms System.Xml rejects are rejected here too.
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Numbers>("<Numbers><U>+7</U></Numbers>"));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Numbers>("<Numbers><M>1E3</M></Numbers>"));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Numbers>("<Numbers><B>True</B></Numbers>"));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Numbers>("<Numbers><I>1.0</I></Numbers>"));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Numbers>("<Numbers><I></I></Numbers>"));

        Assert.AreEqual("<Numbers><I>0</I><U>0</U><M>0</M><D>-0</D><B>false</B></Numbers>", XmlSerializer.Serialize(new Numbers { D = -0d }));
    }
}
