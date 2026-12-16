using System.Collections.Generic;
using System.IO;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sxml = System.Xml;
using Sxs = System.Xml.Schema;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Validate() on both DOMs (System.Xml's validator), compared with System.Xml's XmlDocument.Validate.</summary>
[TestClass]
public class SchemaValidationTests
{
    private const string Xsd = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:orders" xmlns="urn:orders" elementFormDefault="qualified">
          <xs:element name="Order">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Line" maxOccurs="unbounded">
                  <xs:complexType>
                    <xs:attribute name="sku" type="xs:string" use="required"/>
                    <xs:attribute name="qty" type="xs:positiveInteger" use="required"/>
                  </xs:complexType>
                </xs:element>
              </xs:sequence>
              <xs:attribute name="id" type="xs:ID" use="required"/>
            </xs:complexType>
            <xs:unique name="sku"><xs:selector xpath="Line"/><xs:field xpath="@sku"/></xs:unique>
          </xs:element>
        </xs:schema>
        """;

    private const string Valid = "<Order xmlns=\"urn:orders\" id=\"o1\">\n  <Line sku=\"A\" qty=\"2\"/>\n  <Line sku=\"B\" qty=\"1\"/>\n</Order>";

    // Errors: a bad number, a missing attribute (and a duplicate key, which System.Xml may not report after them).
    private const string Invalid = "<Order xmlns=\"urn:orders\" id=\"o1\">\n  <Line sku=\"A\" qty=\"0\"/>\n  <Line qty=\"1\"/>\n  <Line sku=\"A\" qty=\"3\"/>\n</Order>";

    private static Sxs.XmlSchemaSet Schemas()
    {
        var set = new Sxs.XmlSchemaSet();
        set.Add(null, Sxml.XmlReader.Create(new StringReader(Xsd)));
        return set;
    }

    private static List<(Sxs.XmlSeverityType Severity, string Message, int Line)> Theirs(string xml)
    {
        // A validating reader over the text (System.Xml's XmlDocument.Validate has no line numbers).
        var events = new List<(Sxs.XmlSeverityType, string, int)>();
        var settings = new Sxml.XmlReaderSettings { ValidationType = Sxml.ValidationType.Schema, Schemas = Schemas() };
        settings.ValidationEventHandler += (_, e) => events.Add((e.Severity, e.Message, e.Exception.LineNumber));
        using (Sxml.XmlReader reader = Sxml.XmlReader.Create(new StringReader(xml), settings))
        {
            while (reader.Read())
            {
            }
        }

        return events;
    }

    private static string WithoutPosition(string message) => System.Text.RegularExpressions.Regex.Replace(message, @" ?Line \d+, position \d+\.$", string.Empty);

    private static void AssertSameEvents(List<(Sxs.XmlSeverityType Severity, string Message, int Line)> expected, List<(Sxs.XmlSeverityType Severity, string Message, int Line)> actual, string what)
    {
        Assert.HasCount(expected.Count, actual, what);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.AreEqual(expected[i].Severity, actual[i].Severity, what);
            Assert.AreEqual(WithoutPosition(expected[i].Message), WithoutPosition(actual[i].Message), what);
        }

        // Attribute errors: System.Xml reports the attribute's line, ours the element's (the same line here).
        Assert.AreEqual(expected[0].Line, actual[0].Line, what);
        Assert.AreEqual(expected[1].Line, actual[1].Line, what);
    }

    [TestMethod]
    public void ValidDocumentsPass()
    {
        using XmlDocument readOnly = XmlDocument.Parse(Valid);
        readOnly.Validate(Schemas());
        XmlDocumentNode.Parse(Valid).Validate(Schemas());
        Assert.IsEmpty(Theirs(Valid));
    }

    [TestMethod]
    public void ErrorsAreThoseOfSystemXml()
    {
        List<(Sxs.XmlSeverityType Severity, string Message, int Line)> expected = Theirs(Invalid);
        Assert.IsTrue(expected.Count >= 2, $"System.Xml reported {expected.Count} error(s)"); // the bad number and the missing attribute at least

        var events = new List<(Sxs.XmlSeverityType Severity, string Message, int Line)>();
        using (XmlDocument readOnly = XmlDocument.Parse(Invalid))
        {
            readOnly.Validate(Schemas(), (_, e) => events.Add((e.Severity, e.Message, e.Exception.LineNumber)));
        }

        AssertSameEvents(expected, events, "read-only document");

        events.Clear();
        XmlDocumentNode.Parse(Invalid, new XmlDocumentOptions { PreserveLineInfo = true }).Validate(Schemas(), (_, e) => events.Add((e.Severity, e.Message, e.Exception.LineNumber)));
        AssertSameEvents(expected, events, "mutable document with line information");
    }

    [TestMethod]
    public void WithoutAHandlerTheFirstErrorThrows()
    {
        using XmlDocument document = XmlDocument.Parse(Invalid);
        var error = Assert.ThrowsExactly<Sxs.XmlSchemaValidationException>(() => document.Validate(Schemas()));
        Assert.AreEqual(2, error.LineNumber);
    }

    [TestMethod]
    public void WarningsOnlyWhenAsked()
    {
        const string unknown = "<Other xmlns=\"urn:other\"/>";
        var events = new List<Sxs.XmlSeverityType>();
        XmlDocumentNode.Parse(unknown).Validate(Schemas(), (_, e) => events.Add(e.Severity));
        Assert.IsEmpty(events);

        XmlDocumentNode.Parse(unknown).Validate(Schemas(), (_, e) => events.Add(e.Severity),
            Sxs.XmlSchemaValidationFlags.ReportValidationWarnings);
        CollectionAssert.AreEqual(new[] { Sxs.XmlSeverityType.Warning }, events);
    }

    [TestMethod]
    public void DeserializingThroughAValidatingReader()
    {
        var settings = new Sxml.XmlReaderSettings { ValidationType = Sxml.ValidationType.Schema, Schemas = Schemas() };
        using (Sxml.XmlReader reader = Sxml.XmlReader.Create(new StringReader(Valid), settings))
        {
            ValidatedOrder? order = XmlSerializer.Deserialize<ValidatedOrder>(reader);
            Assert.IsNotNull(order);
            Assert.HasCount(2, order.Lines);
        }

        using (Sxml.XmlReader reader = Sxml.XmlReader.Create(new StringReader(Invalid), settings))
        {
            Assert.Throws<Exception>(() => XmlSerializer.Deserialize<ValidatedOrder>(reader));
        }
    }
}

[Serialization.XmlRoot("Order", Namespace = "urn:orders")]
public class ValidatedOrder
{
    [Serialization.XmlAttribute("id")]
    public string? Id { get; set; }

    [Serialization.XmlElement("Line")]
    public List<ValidatedLine> Lines { get; set; } = new();
}

public class ValidatedLine
{
    [Serialization.XmlAttribute("sku")]
    public string? Sku { get; set; }

    [Serialization.XmlAttribute("qty")]
    public int Qty { get; set; }
}
