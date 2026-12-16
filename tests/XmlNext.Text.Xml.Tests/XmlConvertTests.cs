using XmlNext.Text.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class DurationHolder
{
    public TimeSpan Span { get; set; }
}

/// <summary>Covers the public <see cref="XmlConvert"/> helper.</summary>
[TestClass]
public class XmlConvertTests
{
    [TestMethod]
    public void FormatsLikeTheSerializer()
    {
        Assert.AreEqual("true", XmlConvert.ToString(true));
        Assert.AreEqual("-12", XmlConvert.ToString(-12));
        Assert.AreEqual("1.5", XmlConvert.ToString(1.5m));
        Assert.AreEqual("INF", XmlConvert.ToString(double.PositiveInfinity));
        Assert.AreEqual("-INF", XmlConvert.ToString(float.NegativeInfinity));
        Assert.AreEqual("0.1", XmlConvert.ToString(0.1));
        Assert.AreEqual("PT1H30M", XmlConvert.ToString(TimeSpan.FromMinutes(90)));
        Assert.AreEqual("2024-02-29T13:45:10.0000000Z", XmlConvert.ToString(new DateTime(2024, 2, 29, 13, 45, 10, DateTimeKind.Utc)));
        // The mode overloads behave exactly like System.Xml.XmlConvert (trailing fraction zeros are trimmed).
        Assert.AreEqual("2024-02-29T13:45:10Z", XmlConvert.ToString(new DateTime(2024, 2, 29, 13, 45, 10, DateTimeKind.Utc), XmlDateTimeSerializationMode.RoundtripKind));
    }

    [TestMethod]
    public void ParsesXmlSchemaForms()
    {
        Assert.IsTrue(XmlConvert.ToBoolean(" 1 "));
        Assert.IsFalse(XmlConvert.ToBoolean("false"));
        Assert.AreEqual(42, XmlConvert.ToInt32(" 42 "));
        Assert.AreEqual(double.NegativeInfinity, XmlConvert.ToDouble("-INF"));
        Assert.IsTrue(double.IsNaN(XmlConvert.ToDouble("NaN")));
        Assert.AreEqual(1.25m, XmlConvert.ToDecimal("1.25"));
        Assert.AreEqual(TimeSpan.FromDays(2).Negate(), XmlConvert.ToTimeSpan("-P2D"));
        Assert.AreEqual(DateTimeKind.Utc, XmlConvert.ToDateTime("2024-02-29T13:45:10Z", XmlDateTimeSerializationMode.Utc).Kind);
        Assert.AreEqual(TimeSpan.FromHours(-5), XmlConvert.ToDateTimeOffset("2024-02-29T13:45:10-05:00").Offset);

        Assert.ThrowsExactly<FormatException>(() => XmlConvert.ToBoolean("yes"));
        Assert.ThrowsExactly<FormatException>(() => XmlConvert.ToInt32("1.5"));
    }

    [TestMethod]
    public void Utf8OverloadsRoundTrip()
    {
        Span<byte> buffer = stackalloc byte[64];
        Assert.IsTrue(XmlConvert.TryFormat(123.5, buffer, out int written));
        Assert.IsTrue(XmlConvert.TryParse(buffer.Slice(0, written), out double value));
        Assert.AreEqual(123.5, value);

        Assert.IsFalse(XmlConvert.TryFormat(123456789L, buffer.Slice(0, 3), out written));
        Assert.AreEqual(0, written);

        Assert.IsTrue(XmlConvert.TryParse("true"u8, out bool flag));
        Assert.IsTrue(flag);
        Assert.IsFalse(XmlConvert.TryParse("x"u8, out int _));
    }

    [TestMethod]
    public void EncodesAndVerifiesNames()
    {
        Assert.AreEqual("Order_x0020_Id", XmlConvert.EncodeName("Order Id"));
        Assert.AreEqual("Order Id", XmlConvert.DecodeName("Order_x0020_Id"));
        Assert.AreEqual("a_x003A_b", XmlConvert.EncodeLocalName("a:b"));

        Assert.AreEqual("p:name", XmlConvert.VerifyName("p:name"));
        Assert.ThrowsExactly<XmlException>(() => XmlConvert.VerifyName("1abc"));
        Assert.ThrowsExactly<XmlException>(() => XmlConvert.VerifyNCName("p:name"));

        Assert.IsTrue(XmlConvert.IsValidQualifiedName("p:name"));
        Assert.IsFalse(XmlConvert.IsValidQualifiedName("a:b:c"));
        Assert.IsFalse(XmlConvert.IsXmlChar('\u0001'));
        Assert.IsTrue(XmlConvert.IsWhitespaceChar('\t'));
    }

    [TestMethod]
    public void TimeSpanIsWrittenAsXsDurationLikeSystemXml()
    {
        Assert.AreEqual("<DurationHolder><Span>PT1H30M</Span></DurationHolder>", XmlSerializer.Serialize(new DurationHolder { Span = TimeSpan.FromMinutes(90) }));
        Assert.AreEqual(TimeSpan.FromMinutes(90), XmlSerializer.Deserialize<DurationHolder>("<DurationHolder><Span>PT1H30M</Span></DurationHolder>")!.Span);

        // The earlier .NET constant format is still read.
        Assert.AreEqual(TimeSpan.FromMinutes(90), XmlSerializer.Deserialize<DurationHolder>("<DurationHolder><Span>01:30:00</Span></DurationHolder>")!.Span);
    }
}
