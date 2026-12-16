using System.IO;
using System.Numerics;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SXS = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Tests;

/// <summary>String members with the data types System.Xml's XmlSerializer keeps as text (both attribute sets, to compare).</summary>
public class XsdText
{
    [XmlElement(DataType = "integer")]
    [SXS.XmlElement(DataType = "integer")]
    public string? Count { get; set; }

    [XmlElement(DataType = "gYear")]
    [SXS.XmlElement(DataType = "gYear")]
    public string? Year { get; set; }

    [XmlElement(DataType = "gMonthDay")]
    [SXS.XmlElement(DataType = "gMonthDay")]
    public string? Birthday { get; set; }

    [XmlElement(DataType = "duration")]
    [SXS.XmlElement(DataType = "duration")]
    public string? Span { get; set; }

    [XmlElement(DataType = "anySimpleType")]
    public string? Any { get; set; }

    [XmlAttribute(DataType = "nonNegativeInteger")]
    [SXS.XmlAttribute(DataType = "nonNegativeInteger")]
    public string? Level { get; set; }
}

/// <summary>String members of the string-derived types, checked with <see cref="XmlSerializerOptions.ValidateDataTypes"/>.</summary>
public class XsdStrings
{
    [XmlElement(DataType = "token")]
    public string? Token { get; set; }

    [XmlElement(DataType = "normalizedString")]
    public string? Normalized { get; set; }

    [XmlElement(DataType = "language")]
    public string? Language { get; set; }

    [XmlElement(DataType = "NCName")]
    public string? Id { get; set; }

    [XmlElement(DataType = "NMTOKENS")]
    public string? Tokens { get; set; }

    [XmlElement(DataType = "integer")]
    public string? Count { get; set; }

    [XmlElement(DataType = "gYear")]
    public string? Year { get; set; }

    [XmlElement(DataType = "duration")]
    public string? Span { get; set; }
}

public class XsdNumbers
{
    public BigInteger Huge { get; set; }

    [XmlElement(DataType = "integer")]
    public BigInteger Integer { get; set; }

    [XmlElement(DataType = "nonNegativeInteger")]
    public ulong Count { get; set; }

    [XmlElement(DataType = "negativeInteger")]
    public int Debt { get; set; } = -1;

    [XmlElement(DataType = "positiveInteger")]
    public decimal Amount { get; set; } = 1;

    [XmlElement(DataType = "integer")]
    public long? Optional { get; set; }

    [XmlAttribute(DataType = "positiveInteger")]
    public int Level { get; set; } = 1;
}

public class XsdPartialDates
{
    [XmlElement(DataType = "gYear")]
    public int Year { get; set; } = 1;

    [XmlElement(DataType = "gMonth")]
    public int Month { get; set; } = 1;

    [XmlElement(DataType = "gDay")]
    public int Day { get; set; } = 1;

    [XmlElement(DataType = "gYearMonth")]
    public DateOnly YearMonth { get; set; }

    [XmlElement(DataType = "gMonthDay")]
    public DateOnly MonthDay { get; set; }

    [XmlAttribute(DataType = "gYear")]
    public int Since { get; set; } = 2000;

    [XmlElement(DataType = "gYear")]
    public int? OptionalYear { get; set; }
}

public class QNames
{
    public System.Xml.XmlQualifiedName? Type { get; set; }

    [XmlAttribute]
    [SXS.XmlAttribute]
    public System.Xml.XmlQualifiedName? Kind { get; set; }

    public System.Xml.XmlQualifiedName? Plain { get; set; }
}

[XmlSerializable(typeof(XsdNumbers))]
[XmlSerializable(typeof(QNames))]
internal partial class XsdXmlContext : XmlSerializerContext
{
}

[TestClass]
public class XsdDataTypeTests
{
    private static readonly XmlSerializerOptions s_validating = new() { ValidateDataTypes = true };

    // ------------------------------------------------------------------ string members: as XmlSerializer

    [TestMethod]
    public void TextDataTypesAreAcceptedOnStringsAsInSystemXml()
    {
        // Kept as written, even when not valid, as XmlSerializer does (no checks without ValidateDataTypes).
        var value = new XsdText { Count = "+0012", Year = "2024Z", Birthday = "--02-29", Span = "P1Y2M", Any = " any ", Level = "x" };
        string ours = XmlSerializer.Serialize(value);
        Assert.AreEqual("""<XsdText Level="x"><Count>+0012</Count><Year>2024Z</Year><Birthday>--02-29</Birthday><Span>P1Y2M</Span><Any> any </Any></XsdText>""", ours);

        var systemXml = new SXS.XmlSerializer(typeof(XsdText));
        var fromOurs = (XsdText)systemXml.Deserialize(new StringReader(ours))!;
        AssertSame(value, fromOurs);

        var writer = new StringWriter();
        systemXml.Serialize(writer, value);
        AssertSame(value, XmlSerializer.Deserialize<XsdText>(writer.ToString())!);
    }

    private static void AssertSame(XsdText expected, XsdText actual)
    {
        Assert.AreEqual(expected.Count, actual.Count);
        Assert.AreEqual(expected.Year, actual.Year);
        Assert.AreEqual(expected.Birthday, actual.Birthday);
        Assert.AreEqual(expected.Span, actual.Span);
        Assert.AreEqual(expected.Any, actual.Any);
        Assert.AreEqual(expected.Level, actual.Level);
    }

    [TestMethod]
    public void ValidateDataTypesNormalizesAndChecksStrings()
    {
        Assert.IsTrue(XmlSerializerOptions.Strict.ValidateDataTypes);
        Assert.IsFalse(new XmlSerializerOptions().ValidateDataTypes);

        const string Xml = "<XsdStrings><Token>  a \n b  </Token><Normalized>a\tb</Normalized><Language> en-US </Language>" +
                           "<Id>item1</Id><Tokens> a  b </Tokens><Count> +12 </Count><Year>-0044</Year><Span>PT1.5S</Span></XsdStrings>";
        XsdStrings lax = XmlSerializer.Deserialize<XsdStrings>(Xml)!;
        Assert.AreEqual("  a \n b  ", lax.Token);

        XsdStrings strict = XmlSerializer.Deserialize<XsdStrings>(Xml, s_validating)!;
        Assert.AreEqual("a b", strict.Token);
        Assert.AreEqual("a b", strict.Normalized);
        Assert.AreEqual("en-US", strict.Language);
        Assert.AreEqual("a b", strict.Tokens);
        Assert.AreEqual("+12", strict.Count);
        Assert.AreEqual("-0044", strict.Year);
        Assert.AreEqual("PT1.5S", strict.Span);

        string[] invalid =
        [
            "<XsdStrings><Language>en-toolongtag</Language></XsdStrings>",
            "<XsdStrings><Id>a:b</Id></XsdStrings>",
            "<XsdStrings><Id>1st</Id></XsdStrings>",
            "<XsdStrings><Tokens>a,b</Tokens></XsdStrings>",
            "<XsdStrings><Count>1.0</Count></XsdStrings>",
            "<XsdStrings><Count>12a</Count></XsdStrings>",
            "<XsdStrings><Year>99</Year></XsdStrings>",
            "<XsdStrings><Year>0000</Year></XsdStrings>",
            "<XsdStrings><Span>P</Span></XsdStrings>",
            "<XsdStrings><Span>PT</Span></XsdStrings>",
            "<XsdStrings><Span>1D</Span></XsdStrings>",
        ];
        foreach (string xml in invalid)
        {
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<XsdStrings>(xml, s_validating), xml);
            XmlSerializer.Deserialize<XsdStrings>(xml); // accepted without the option
        }

        Assert.Throws<InvalidOperationException>(() => XmlSerializer.Serialize(new XsdStrings { Id = "a b" }, s_validating));
        Assert.AreEqual("<XsdStrings><Id>a b</Id></XsdStrings>", XmlSerializer.Serialize(new XsdStrings { Id = "a b" }));
    }

    // ------------------------------------------------------------------ the integer family

    [TestMethod]
    public void IntegerFamilyMapsToNumbers()
    {
        var value = new XsdNumbers
        {
            Huge = BigInteger.Pow(10, 40),
            Integer = -BigInteger.Pow(2, 100),
            Count = ulong.MaxValue,
            Debt = -5,
            Amount = 5.00m,
            Optional = 7,
            Level = 3,
        };
        string xml = XmlSerializer.Serialize(value);
        Assert.AreEqual(
            "<XsdNumbers Level=\"3\"><Huge>10000000000000000000000000000000000000000</Huge><Integer>-1267650600228229401496703205376</Integer>" +
            "<Count>18446744073709551615</Count><Debt>-5</Debt><Amount>5</Amount><Optional>7</Optional></XsdNumbers>",
            xml);

        foreach (XsdNumbers back in new[] { XmlSerializer.Deserialize<XsdNumbers>(xml)!, XmlSerializer.Deserialize(xml, XsdXmlContext.Default.XsdNumbers)! })
        {
            Assert.AreEqual(value.Huge, back.Huge);
            Assert.AreEqual(value.Integer, back.Integer);
            Assert.AreEqual(value.Count, back.Count);
            Assert.AreEqual(value.Debt, back.Debt);
            Assert.AreEqual(5m, back.Amount);
            Assert.AreEqual(7L, back.Optional);
            Assert.AreEqual(3, back.Level);
        }

        Assert.AreEqual(xml, XmlSerializer.Serialize(value, XsdXmlContext.Default.XsdNumbers));

        // Integer forms the System.Xml rules of the .NET type would reject, but xs:integer allows.
        XsdNumbers forms = XmlSerializer.Deserialize<XsdNumbers>("<XsdNumbers Level=\" +7 \"><Count>+5</Count><Amount>007</Amount><Optional>-0</Optional></XsdNumbers>")!;
        Assert.AreEqual(5UL, forms.Count);
        Assert.AreEqual(7m, forms.Amount);
        Assert.AreEqual(0L, forms.Optional);
        Assert.AreEqual(7, forms.Level);
        Assert.AreEqual(0UL, XmlSerializer.Deserialize<XsdNumbers>("<XsdNumbers><Count>-0</Count></XsdNumbers>")!.Count);
    }

    [TestMethod]
    public void IntegerFamilyChecksTheRange()
    {
        string[] invalid =
        [
            "<XsdNumbers><Count>-1</Count></XsdNumbers>",       // nonNegativeInteger
            "<XsdNumbers><Debt>0</Debt></XsdNumbers>",          // negativeInteger
            "<XsdNumbers><Amount>0</Amount></XsdNumbers>",      // positiveInteger
            "<XsdNumbers><Amount>1.0</Amount></XsdNumbers>",    // not an integer
            "<XsdNumbers><Amount>1E3</Amount></XsdNumbers>",
            "<XsdNumbers Level=\"-3\" />",
            "<XsdNumbers><Integer>1.5</Integer></XsdNumbers>",
            "<XsdNumbers><Huge>INF</Huge></XsdNumbers>",
            "<XsdNumbers><Count>18446744073709551616</Count></XsdNumbers>", // beyond ulong
        ];
        foreach (string xml in invalid)
        {
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<XsdNumbers>(xml), xml);
        }

        Assert.Throws<InvalidOperationException>(() => XmlSerializer.Serialize(new XsdNumbers { Debt = 0 }));
        Assert.Throws<InvalidOperationException>(() => XmlSerializer.Serialize(new XsdNumbers { Amount = 1.5m }));
        Assert.Throws<InvalidOperationException>(() => XmlSerializer.Serialize(new XsdNumbers { Level = 0 }));
    }

    [TestMethod]
    public void UnsupportedCombinationsAreRejected()
    {
        Assert.Throws<InvalidOperationException>(() => XmlSerializer.Serialize(new WrongDataType()));
    }

    public class WrongDataType
    {
        [XmlElement(DataType = "positiveInteger")]
        public double Value { get; set; }
    }

    // ------------------------------------------------------------------ partial dates

    [TestMethod]
    public void PartialDatesMapToNumbersAndDates()
    {
        var value = new XsdPartialDates
        {
            Year = -44,
            Month = 5,
            Day = 7,
            YearMonth = new DateOnly(2024, 3, 15),
            MonthDay = new DateOnly(2023, 12, 25),
            Since = 2024,
            OptionalYear = 1999,
        };
        string xml = XmlSerializer.Serialize(value);
        Assert.AreEqual(
            "<XsdPartialDates Since=\"2024\"><Year>-0044</Year><Month>--05</Month><Day>---07</Day><YearMonth>2024-03</YearMonth>" +
            "<MonthDay>--12-25</MonthDay><OptionalYear>1999</OptionalYear></XsdPartialDates>",
            xml);

        XsdPartialDates back = XmlSerializer.Deserialize<XsdPartialDates>(xml)!;
        Assert.AreEqual(-44, back.Year);
        Assert.AreEqual(5, back.Month);
        Assert.AreEqual(7, back.Day);
        Assert.AreEqual(new DateOnly(2024, 3, 1), back.YearMonth); // the first day of the month
        Assert.AreEqual(new DateOnly(2000, 12, 25), back.MonthDay); // in the leap year 2000
        Assert.AreEqual(2024, back.Since);
        Assert.AreEqual(1999, back.OptionalYear);

        // Time zones are accepted (and dropped); the first edition's "--MM--" too; February 29 is a valid gMonthDay.
        XsdPartialDates zones = XmlSerializer.Deserialize<XsdPartialDates>(
            "<XsdPartialDates Since=\"2024Z\"><Year>12345+05:00</Year><Month>--05--</Month><Day>---31-14:00</Day><MonthDay>--02-29</MonthDay></XsdPartialDates>")!;
        Assert.AreEqual(2024, zones.Since);
        Assert.AreEqual(12345, zones.Year);
        Assert.AreEqual(5, zones.Month);
        Assert.AreEqual(31, zones.Day);
        Assert.AreEqual(new DateOnly(2000, 2, 29), zones.MonthDay);

        string[] invalid =
        [
            "<XsdPartialDates><Year>0000</Year></XsdPartialDates>",
            "<XsdPartialDates><Year>024</Year></XsdPartialDates>",
            "<XsdPartialDates><Year>02024</Year></XsdPartialDates>",
            "<XsdPartialDates><Month>--13</Month></XsdPartialDates>",
            "<XsdPartialDates><Month>05</Month></XsdPartialDates>",
            "<XsdPartialDates><Day>---32</Day></XsdPartialDates>",
            "<XsdPartialDates><MonthDay>--04-31</MonthDay></XsdPartialDates>",
            "<XsdPartialDates><YearMonth>2024-3</YearMonth></XsdPartialDates>",
            "<XsdPartialDates><YearMonth>2024-03-01</YearMonth></XsdPartialDates>",
            "<XsdPartialDates><Year>2024+15:00</Year></XsdPartialDates>",
        ];
        foreach (string bad in invalid)
        {
            Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<XsdPartialDates>(bad), bad);
        }

        Assert.Throws<InvalidOperationException>(() => XmlSerializer.Serialize(new XsdPartialDates { Year = 0 }));
        Assert.Throws<InvalidOperationException>(() => XmlSerializer.Serialize(new XsdPartialDates { Month = 13 }));
    }

    // ------------------------------------------------------------------ QName

    [TestMethod]
    public void QualifiedNamesResolveTheirPrefixes()
    {
        QNames read = XmlSerializer.Deserialize<QNames>(
            "<QNames xmlns:a=\"urn:a\" Kind=\"a:k\"><Type xmlns:b=\"urn:b\"> b:t </Type><Plain>local</Plain></QNames>")!;
        Assert.AreEqual(new System.Xml.XmlQualifiedName("k", "urn:a"), read.Kind);
        Assert.AreEqual(new System.Xml.XmlQualifiedName("t", "urn:b"), read.Type);
        Assert.AreEqual(new System.Xml.XmlQualifiedName("local", ""), read.Plain);

        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<QNames>("<QNames><Type>c:t</Type></QNames>"));
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<QNames>("<QNames><Type>a:b:c</Type></QNames>"));

        var value = new QNames
        {
            Type = new System.Xml.XmlQualifiedName("t", "urn:t"),
            Kind = new System.Xml.XmlQualifiedName("k", "urn:k"),
            Plain = new System.Xml.XmlQualifiedName("p"),
        };

        foreach (string xml in new[] { XmlSerializer.Serialize(value), XmlSerializer.Serialize(value, XsdXmlContext.Default.QNames) })
        {
            QNames back = XmlSerializer.Deserialize<QNames>(xml)!;
            Assert.AreEqual(value.Type, back.Type, xml);
            Assert.AreEqual(value.Kind, back.Kind, xml);
            Assert.AreEqual(value.Plain, back.Plain, xml);

            // System.Xml reads them the same.
            var fromOurs = (QNames)new SXS.XmlSerializer(typeof(QNames)).Deserialize(new StringReader(xml))!;
            Assert.AreEqual(value.Type, fromOurs.Type, xml);
            Assert.AreEqual(value.Kind, fromOurs.Kind, xml);
            Assert.AreEqual(value.Plain, fromOurs.Plain, xml);
        }

        var writer = new StringWriter();
        new SXS.XmlSerializer(typeof(QNames)).Serialize(writer, value);
        QNames fromSystemXml = XmlSerializer.Deserialize<QNames>(writer.ToString())!;
        Assert.AreEqual(value.Type, fromSystemXml.Type);
        Assert.AreEqual(value.Kind, fromSystemXml.Kind);
        Assert.AreEqual(value.Plain, fromSystemXml.Plain);
    }
}
