using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public enum Shade
{
    Red,
    Green,
}

public struct Coordinates
{
    public int X { get; set; }
    public int Y { get; set; }
}

/// <summary>Optional values are expressed with nullable types (no XmlSerializer-style "XSpecified" booleans).</summary>
public class Optional
{
    public int? Count { get; set; }

    [XmlAttribute]
    public int? Rank { get; set; }

    public Shade? Shade { get; set; }

    [XmlElement(DataType = "date")]
    public DateTime? Due { get; set; }

    public Coordinates? Where { get; set; }

    [XmlElement(IsNullable = true)]
    public decimal? Price { get; set; }

    public List<int?> Scores { get; set; } = [];
}

public class OptionalText
{
    [XmlAttribute]
    public string? Unit { get; set; }

    [XmlText]
    public double? Value { get; set; }
}

public class NilOptions
{
    public string? Name { get; set; }

    [XmlIgnore(Condition = XmlIgnoreCondition.WhenWritingNull)]
    public int? NeverNil { get; set; }

    [XmlArray(IsNullable = true)]
    public List<string>? Tags { get; set; }

    [XmlElement("circle", typeof(Circle), IsNullable = true)]
    [XmlElement("square", typeof(Square))]
    public ShapeBase? Shape { get; set; }
}

public class NilWithDefaults
{
    public int Count { get; set; }

    public string? Name { get; set; }

    public int? Age { get; set; }

    [XmlAttribute]
    public string? Code { get; set; }
}

[TestClass]
public class NullableTests
{
    private const string Xsi = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    [TestMethod]
    public void NullValuesAreOmittedUnlessIsNullable()
    {
        string xml = XmlSerializer.Serialize(new Optional());
        Assert.AreEqual($"""<Optional><Price xsi:nil="true" {Xsi} /><Scores /></Optional>""", xml);

        Optional back = XmlSerializer.Deserialize<Optional>(xml)!;
        Assert.IsNull(back.Count);
        Assert.IsNull(back.Rank);
        Assert.IsNull(back.Shade);
        Assert.IsNull(back.Due);
        Assert.IsNull(back.Where);
        Assert.IsNull(back.Price);
        Assert.IsEmpty(back.Scores);
    }

    [TestMethod]
    public void SetValuesIncludingZeroAreWrittenAndRoundTrip()
    {
        var value = new Optional
        {
            Count = 0,
            Rank = 3,
            Shade = Tests.Shade.Green,
            Due = new DateTime(2024, 1, 2),
            Where = new Coordinates { X = 1, Y = 2 },
            Price = 1.5m,
            Scores = { 1, null, 3 },
        };

        string xml = XmlSerializer.Serialize(value);
        Assert.AreEqual($"""<Optional Rank="3"><Count>0</Count><Shade>Green</Shade><Due>2024-01-02</Due><Where><X>1</X><Y>2</Y></Where><Price>1.5</Price><Scores><int>1</int><int xsi:nil="true" {Xsi} /><int>3</int></Scores></Optional>""", xml);

        Optional back = XmlSerializer.Deserialize<Optional>(xml)!;
        Assert.AreEqual(0, back.Count);
        Assert.AreEqual(3, back.Rank);
        Assert.AreEqual(Tests.Shade.Green, back.Shade);
        Assert.AreEqual(new DateTime(2024, 1, 2), back.Due);
        Assert.AreEqual(2, back.Where!.Value.Y);
        Assert.AreEqual(1.5m, back.Price);
        Assert.AreSequenceEqual([1, null, 3], back.Scores.ToList());
    }

    [TestMethod]
    public void MissingEmptyAndNilAllReadAsNull()
    {
        Optional value = XmlSerializer.Deserialize<Optional>(
            $"<Optional Rank=''><Count></Count><Shade xsi:nil='true' {Xsi}/></Optional>")!;
        Assert.IsNull(value.Rank);   // empty attribute
        Assert.IsNull(value.Count);  // empty element
        Assert.IsNull(value.Shade);  // xsi:nil
        Assert.IsNull(value.Due);    // missing
    }

    [TestMethod]
    public void NonNullableValueTypesKeepDefaultOnNilAndRejectEmptyContent()
    {
        Assert.AreEqual(0, XmlSerializer.Deserialize<Person>($"<Person><Age xsi:nil='true' {Xsi}/></Person>")!.Age);
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<Person>("<Person><Age></Age></Person>"));
    }

    [TestMethod]
    public void WhenWritingDefaultStillWritesZeroForNullables()
    {
        var options = new XmlSerializerOptions { DefaultIgnoreCondition = XmlIgnoreCondition.WhenWritingDefault };
        string xml = XmlSerializer.Serialize(new Optional { Count = 0 }, options);
        Assert.Contains("<Count>0</Count>", xml);
        Assert.DoesNotContain("<Shade", xml);
    }

    [TestMethod]
    public void NullableTextAndAttributes()
    {
        Assert.AreEqual("""<OptionalText Unit="kg">2.5</OptionalText>""", XmlSerializer.Serialize(new OptionalText { Unit = "kg", Value = 2.5 }));
        Assert.AreEqual("<OptionalText />", XmlSerializer.Serialize(new OptionalText()));

        OptionalText back = XmlSerializer.Deserialize<OptionalText>("<OptionalText/>")!;
        Assert.IsNull(back.Unit);
        Assert.IsNull(back.Value);
        Assert.AreEqual(7, XmlSerializer.Deserialize<OptionalText>("<OptionalText> 7 </OptionalText>")!.Value);
    }

    [TestMethod]
    public void NullableRootValues()
    {
        string xml = XmlSerializer.Serialize<int?>(null);
        Assert.AreEqual($"""<int xsi:nil="true" {Xsi} />""", xml);
        Assert.IsNull(XmlSerializer.Deserialize<int?>(xml));
        Assert.AreEqual(5, XmlSerializer.Deserialize<int?>("<int>5</int>"));
    }

    [TestMethod]
    public void XsiNilCanBeEnabledGloballyPerMemberAndOptedOut()
    {
        // Per member: IsNullable on [XmlElement] / [XmlArray] (also on one of several typed [XmlElement]s).
        string perMember = XmlSerializer.Serialize(new NilOptions());
        Assert.AreEqual($"""<NilOptions><Tags xsi:nil="true" {Xsi} /><circle xsi:nil="true" {Xsi} /></NilOptions>""", perMember);

        // Globally: every null member is written as xsi:nil, except members that opt out with [XmlIgnore(Condition = WhenWritingNull)].
        var options = new XmlSerializerOptions { DefaultIgnoreCondition = XmlIgnoreCondition.Never };
        string global = XmlSerializer.Serialize(new NilOptions(), options);
        Assert.AreEqual($"""<NilOptions><Name xsi:nil="true" {Xsi} /><Tags xsi:nil="true" {Xsi} /><circle xsi:nil="true" {Xsi} /></NilOptions>""", global);

        NilOptions back = XmlSerializer.Deserialize<NilOptions>(global)!;
        Assert.IsNull(back.Name);
        Assert.IsNull(back.Tags);
        Assert.IsNull(back.Shape);
    }

    [TestMethod]
    public void WriteNullAsNilWritesNilForNullElementsAndHonoursOptOut()
    {
        var options = new XmlSerializerOptions { WriteNullAsNil = true };
        Assert.AreEqual(XmlIgnoreCondition.WhenWritingNull, options.DefaultIgnoreCondition);

        string xml = XmlSerializer.Serialize(new NilOptions(), options);
        Assert.AreEqual($"""<NilOptions><Name xsi:nil="true" {Xsi} /><Tags xsi:nil="true" {Xsi} /><circle xsi:nil="true" {Xsi} /></NilOptions>""", xml);

        // Non-null values are unaffected.
        string withValue = XmlSerializer.Serialize(new NilOptions { Name = "a", NeverNil = 1 }, options);
        Assert.StartsWith("<NilOptions><Name>a</Name><NeverNil>1</NeverNil>", withValue);
    }

    [TestMethod]
    public void WriteNullAsNilCombinesWithWhenWritingDefault()
    {
        var options = new XmlSerializerOptions
        {
            DefaultIgnoreCondition = XmlIgnoreCondition.WhenWritingDefault,
            WriteNullAsNil = true,
        };

        // Count = 0 is skipped (default value), null elements become nil, the null attribute is omitted.
        string xml = XmlSerializer.Serialize(new NilWithDefaults(), options);
        Assert.AreEqual($"""<NilWithDefaults><Name xsi:nil="true" {Xsi} /><Age xsi:nil="true" {Xsi} /></NilWithDefaults>""", xml);

        string withCount = XmlSerializer.Serialize(new NilWithDefaults { Count = 3, Age = 0 }, options);
        Assert.AreEqual($"""<NilWithDefaults><Count>3</Count><Name xsi:nil="true" {Xsi} /><Age>0</Age></NilWithDefaults>""", withCount);

        NilWithDefaults back = XmlSerializer.Deserialize<NilWithDefaults>(withCount)!;
        Assert.AreEqual(3, back.Count);
        Assert.IsNull(back.Name);
        Assert.AreEqual(0, back.Age);
    }

    [TestMethod]
    public void WriteNullAsNilIsCopiedAndFrozen()
    {
        var options = new XmlSerializerOptions { WriteNullAsNil = true };
        Assert.IsTrue(new XmlSerializerOptions(options).WriteNullAsNil);

        XmlSerializer.Serialize(new NilOptions(), options);
        Assert.ThrowsExactly<InvalidOperationException>(() => options.WriteNullAsNil = false);
    }
}
