using System.Text;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class FastPathModel
{
    [XmlAttribute]
    public int Id { get; set; }

    public int Count { get; set; } = 5;

    public decimal Price { get; set; }

    public int? Optional { get; set; }

    public string? Name { get; set; }
}

/// <summary>Covers the reusable reader element stack and the typed (non-boxing) serializer paths.</summary>
[TestClass]
public class FastPathTests
{
    private const string Xsi = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    [TestMethod]
    public void ReaderReusesFramesAcrossSiblingsAndStillValidatesEndTags()
    {
        byte[] data = Encoding.UTF8.GetBytes("<a><b><c/></b><d xmlns:p='urn:p'><p:e/></d><f/></a>");
        var reader = new Utf8XmlReader(data);
        var seen = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                seen.Add($"{reader.GetName()}@{reader.CurrentDepth}:{reader.GetNamespaceUri()}");
            }
            else if (reader.TokenType == XmlTokenType.EndElement)
            {
                seen.Add("/" + reader.GetName());
            }
        }

        Assert.AreSequenceEqual(["a@0:", "b@1:", "c@2:", "/c", "/b", "d@1:", "p:e@2:urn:p", "/p:e", "/d", "f@1:", "/f", "/a"], seen.ToList());

        // A sibling reuses the frame of the previous element at that depth; a mismatched end tag is still detected.
        Assert.ThrowsExactly<XmlException>(() =>
        {
            var bad = new Utf8XmlReader(Encoding.UTF8.GetBytes("<a><b></b><c></b></a>"));
            while (bad.Read())
            {
            }
        });

        // A namespace declared on a previous sibling is no longer in scope.
        Assert.ThrowsExactly<XmlException>(() =>
        {
            var bad = new Utf8XmlReader(Encoding.UTF8.GetBytes("<a><b xmlns:p='urn:p'/><p:c/></a>"));
            while (bad.Read())
            {
            }
        });
    }

    [TestMethod]
    public void EndTagsWithWhitespaceOrPrefixesStillMatch()
    {
        byte[] data = Encoding.UTF8.GetBytes("<a><bb ></bb ><p:c xmlns:p='urn:p'></p:c\n></a>");
        var reader = new Utf8XmlReader(data);
        int ends = 0;
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.EndElement)
            {
                ends++;
            }
        }

        Assert.AreEqual(3, ends);

        // "</b>" must not be accepted as the end of "<bb>" (and vice versa).
        foreach (string bad in new[] { "<a><bb></b></a>", "<a><b></bb></a>", "<a><b></b" })
        {
            Assert.ThrowsExactly<XmlException>(() =>
            {
                var r = new Utf8XmlReader(Encoding.UTF8.GetBytes(bad));
                while (r.Read())
                {
                }
            });
        }
    }

    [TestMethod]
    public void NamePredictionNeverChangesWhatIsRead()
    {
        // Repeated sequences (hits), changed sequences (misses) and names that extend a predicted name.
        const string xml = "<r><line><a>1</a><b>2</b></line><line><a>3</a><b>4</b></line><line><ab>5</ab><b>6</b><a>7</a></line><lines/><line><a/></line></r>";
        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(xml));
        var names = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                names.Add(reader.GetName());
            }
        }

        Assert.AreEqual("r line a b line a b line ab b a lines line a", string.Join(" ", names));

        // Split across buffers: the predicted name may be cut off at the end of a non-final block.
        byte[] data = Encoding.UTF8.GetBytes(xml);
        for (int split = 1; split < data.Length; split += 7)
        {
            var collected = new List<string>();
            var first = new Utf8XmlReader(data.AsSpan(0, split), isFinalBlock: false, default);
            while (first.Read())
            {
                if (first.TokenType == XmlTokenType.StartElement)
                {
                    collected.Add(first.GetName());
                }
            }

            var second = new Utf8XmlReader(data.AsSpan((int)first.BytesConsumed), isFinalBlock: true, first.CurrentState);
            while (second.Read())
            {
                if (second.TokenType == XmlTokenType.StartElement)
                {
                    collected.Add(second.GetName());
                }
            }

            Assert.AreSequenceEqual(names, [.. collected]);
        }
    }

    [TestMethod]
    public void ManyDistinctNamesAreInternedCorrectly()
    {
        // Names that share length, prefix and suffix exercise hash collisions in the name table.
        var sb = new StringBuilder("<root>");
        for (int i = 0; i < 200; i++)
        {
            sb.Append($"<item{i:D3}x>{i}</item{i:D3}x>");
        }

        sb.Append("</root>");
        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(sb.ToString()));
        var names = new HashSet<string>();
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                names.Add(reader.GetName());
            }
        }

        Assert.HasCount(201, names);
        Assert.Contains("item199x", names);
    }

    [TestMethod]
    public void Utf16InputUsesPooledBuffersWithoutLeakingData()
    {
        byte[] first =
        [
            .. Encoding.Unicode.GetPreamble(),
            .. Encoding.Unicode.GetBytes("""<Person><Name>A long first name</Name><Age>40</Age></Person>"""),
        ];
        byte[] second = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("""<Person><Name>Bo</Name><Age>2</Age></Person>""")];

        Assert.AreEqual("A long first name", XmlSerializer.Deserialize<Person>(first)!.Name);
        Person p = XmlSerializer.Deserialize<Person>(second)!;
        Assert.AreEqual("Bo", p.Name);
        Assert.AreEqual(2, p.Age);
        Assert.AreEqual("Bo", Nodes.XmlNode.Parse(second).Element("Name")!.GetValue<string>());
    }

    [TestMethod]
    public void TypedPathsRoundTripAndHonourIgnoreConditions()
    {
        var value = new FastPathModel { Id = 7, Count = 0, Price = 1.5m, Name = "n" };
        string xml = XmlSerializer.Serialize(value);
        Assert.AreEqual("""<FastPathModel Id="7"><Count>0</Count><Price>1.5</Price><Name>n</Name></FastPathModel>""", xml);

        FastPathModel back = XmlSerializer.Deserialize<FastPathModel>(xml)!;
        Assert.AreEqual(7, back.Id);
        Assert.AreEqual(0, back.Count);
        Assert.AreEqual(1.5m, back.Price);
        Assert.IsNull(back.Optional);
        Assert.AreEqual("n", back.Name);

        var options = new XmlSerializerOptions { DefaultIgnoreCondition = XmlIgnoreCondition.WhenWritingDefault, WriteNullAsNil = true };
        string compact = XmlSerializer.Serialize(new FastPathModel { Count = 0, Price = 2m }, options);
        Assert.AreEqual($"""<FastPathModel><Price>2</Price><Optional xsi:nil="true" {Xsi} /><Name xsi:nil="true" {Xsi} /></FastPathModel>""", compact);
    }

    [TestMethod]
    public void NilOnNonNullableValueTypeKeepsTheInitialValue()
    {
        FastPathModel back = XmlSerializer.Deserialize<FastPathModel>($"""<FastPathModel><Count xsi:nil="true" {Xsi} /><Optional xsi:nil="true" {Xsi} /></FastPathModel>""")!;
        Assert.AreEqual(5, back.Count);
        Assert.IsNull(back.Optional);
    }

    [TestMethod]
    public void ReplacedGetterAndSetterAreStillUsed()
    {
        var resolver = new DefaultXmlTypeInfoResolver();
        resolver.Modifiers.Add(typeInfo =>
        {
            if (typeInfo.Type != typeof(FastPathModel))
            {
                return;
            }

            foreach (XmlPropertyInfo property in typeInfo.Properties)
            {
                if (property.Name == "Name")
                {
                    Func<object, object?> get = property.Get!;
                    Action<object, object?> set = property.Set!;
                    property.Get = o => ((string?)get(o))?.ToUpperInvariant();
                    property.Set = (o, v) => set(o, ((string?)v)?.ToLowerInvariant());
                }
            }
        });

        var options = new XmlSerializerOptions { TypeInfoResolver = resolver };
        string xml = XmlSerializer.Serialize(new FastPathModel { Name = "Mixed" }, options);
        Assert.Contains("<Name>MIXED</Name>", xml);
        Assert.AreEqual("mixed", XmlSerializer.Deserialize<FastPathModel>(xml, options)!.Name);
    }

    [TestMethod]
    public void UnmappedMembersAreSkippedOrRejectedOnTheFastPath()
    {
        const string xml = """<FastPathModel Id="1" extra="x"><Unknown><Deep/></Unknown><Price>3</Price></FastPathModel>""";
        FastPathModel back = XmlSerializer.Deserialize<FastPathModel>(xml)!;
        Assert.AreEqual(1, back.Id);
        Assert.AreEqual(3m, back.Price);

        var strict = new XmlSerializerOptions { UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow };
        Assert.Throws<XmlException>(() => XmlSerializer.Deserialize<FastPathModel>(xml, strict));
    }
}
