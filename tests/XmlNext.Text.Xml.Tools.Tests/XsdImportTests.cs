using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>
/// Code generation from XML Schema: the generated code must compile without warnings, read documents valid against the
/// schema, and write them back as the same documents, still valid.
/// </summary>
[TestClass]
public class XsdImportTests
{
    private const string Xs = "http://www.w3.org/2001/XMLSchema";

    private const string OrdersSchema = $$"""
        <xs:schema xmlns:xs="{{Xs}}" xmlns="urn:orders" targetNamespace="urn:orders" elementFormDefault="qualified">
          <xs:element name="order">
            <xs:annotation><xs:documentation>An order &amp; its lines.</xs:documentation></xs:annotation>
            <xs:complexType>
              <xs:sequence>
                <xs:element name="customer" type="xs:string"/>
                <xs:element name="placed" type="xs:dateTime"/>
                <xs:element name="due" type="xs:date" minOccurs="0"/>
                <xs:element name="status" type="status"/>
                <xs:element name="priority" type="xs:int" minOccurs="0"/>
                <xs:element name="note" type="xs:string" minOccurs="0" maxOccurs="unbounded"/>
                <xs:element name="line" type="line-item" maxOccurs="unbounded"/>
                <xs:element name="shipping">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="method" type="xs:token"/>
                      <xs:element name="cost" type="money"/>
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
                <xs:element name="signature" type="xs:base64Binary" minOccurs="0"/>
                <xs:element name="count" type="xs:integer"/>
              </xs:sequence>
              <xs:attribute name="id" type="xs:int" use="required"/>
              <xs:attribute name="currency" type="xs:string" default="USD"/>
              <xs:attribute name="rush" type="xs:boolean"/>
              <xs:attribute name="tags" type="tagList"/>
            </xs:complexType>
          </xs:element>
          <xs:complexType name="line-item">
            <xs:sequence>
              <xs:element name="sku" type="xs:string"/>
              <xs:element name="quantity" type="xs:positiveInteger"/>
              <xs:element name="price" type="xs:decimal"/>
            </xs:sequence>
            <xs:attribute name="number" type="xs:int" use="required"/>
          </xs:complexType>
          <xs:complexType name="money">
            <xs:simpleContent>
              <xs:extension base="xs:decimal">
                <xs:attribute name="currency" type="xs:string" use="required"/>
              </xs:extension>
            </xs:simpleContent>
          </xs:complexType>
          <xs:simpleType name="status">
            <xs:restriction base="xs:string">
              <xs:enumeration value="new"/>
              <xs:enumeration value="in-progress"/>
              <xs:enumeration value="1st-class"/>
            </xs:restriction>
          </xs:simpleType>
          <xs:simpleType name="tagList">
            <xs:list itemType="xs:string"/>
          </xs:simpleType>
        </xs:schema>
        """;

    private const string OrderDocument = """
        <order xmlns="urn:orders" id="7" rush="true" tags="a b">
          <customer>Contoso &amp; Sons</customer>
          <placed>2026-10-15T09:30:00</placed>
          <due>2026-10-20</due>
          <status>in-progress</status>
          <note>first</note>
          <note>second</note>
          <line number="1"><sku>A-1</sku><quantity>2</quantity><price>9.5</price></line>
          <line number="2"><sku>B-2</sku><quantity>1</quantity><price>20</price></line>
          <shipping><method>ground</method><cost currency="USD">4.25</cost></shipping>
          <count>3</count>
        </order>
        """;

    [TestMethod]
    public void SequencesAttributesEnumsListsAndSimpleContent()
    {
        GeneratedCode generated = GeneratedCode.From(OrdersSchema);
        object order = generated.RoundTrip("Order", OrderDocument);

        Assert.AreEqual(7, GeneratedCode.Get(order, "Id"));
        Assert.AreEqual("USD", GeneratedCode.Get(order, "Currency"), "the default value");
        Assert.AreEqual(true, GeneratedCode.Get(order, "Rush"));
        Assert.IsNull(GeneratedCode.Get(order, "Priority"), "an optional int is int?");
        Assert.AreEqual("InProgress", GeneratedCode.Get(order, "Status")!.ToString());
        Assert.AreEqual(new DateOnly(2026, 10, 20), GeneratedCode.Get(order, "Due"));
        Assert.AreEqual(2, GeneratedCode.Count(order, "Note"));
        Assert.AreEqual(2, GeneratedCode.Count(order, "Line"));
        Assert.AreEqual(2, GeneratedCode.Count(order, "Tags"));
        Assert.AreEqual(3L, GeneratedCode.Get(order, "Count"));
        object shipping = GeneratedCode.Get(order, "Shipping")!;
        Assert.AreEqual(4.25m, GeneratedCode.Get(GeneratedCode.Get(shipping, "Cost")!, "Value"));

        string code = generated.Code;
        Assert.Contains("[XmlRoot(\"order\", Namespace = \"urn:orders\")]", code);
        Assert.Contains("[XmlType(\"line-item\", Namespace = \"urn:orders\")]", code);
        Assert.Contains("public partial class LineItem", code);
        Assert.Contains("[XmlEnum(\"1st-class\")]", code);
        Assert.Contains("_1stClass,", code);
        Assert.Contains("[DefaultValue(\"USD\")]", code);
        Assert.Contains("public string Currency { get; set; } = \"USD\";", code);
        Assert.Contains("[XmlElement(\"quantity\", DataType = \"positiveInteger\")]", code);
        Assert.Contains("public List<string> Tags { get; set; } = [];", code);
        Assert.Contains("/// An order &amp; its lines.", code);
    }

    [TestMethod]
    public void UnqualifiedLocalElements()
    {
        GeneratedCode generated = GeneratedCode.From($$"""
            <xs:schema xmlns:xs="{{Xs}}" xmlns:u="urn:u" targetNamespace="urn:u">
              <xs:element name="person" type="u:person"/>
              <xs:complexType name="person">
                <xs:sequence>
                  <xs:element name="name" type="xs:string"/>
                  <xs:element name="address" type="u:address" minOccurs="0"/>
                </xs:sequence>
                <xs:attribute name="age" type="xs:int"/>
              </xs:complexType>
              <xs:complexType name="address">
                <xs:sequence><xs:element name="city" type="xs:string"/></xs:sequence>
              </xs:complexType>
            </xs:schema>
            """);

        object person = generated.RoundTrip("Person", """<u:person xmlns:u="urn:u" age="40"><name>Ann</name><address><city>Oslo</city></address></u:person>""");
        Assert.AreEqual("Ann", GeneratedCode.Get(person, "Name"));
        Assert.Contains("[XmlElement(\"name\", Form = XmlSchemaForm.Unqualified)]", generated.Code);
        Assert.Contains("[XmlRoot(\"person\", Namespace = \"urn:u\")]", generated.Code);
        generated.RoundTrip("Person", """<u:person xmlns:u="urn:u"><name>Bo</name></u:person>""");
    }

    [TestMethod]
    public void ExtensionBecomesInheritanceWithPolymorphism()
    {
        GeneratedCode generated = GeneratedCode.From($$"""
            <xs:schema xmlns:xs="{{Xs}}" xmlns="urn:shapes" targetNamespace="urn:shapes" elementFormDefault="qualified">
              <xs:element name="drawing">
                <xs:complexType>
                  <xs:sequence><xs:element name="shape" type="shape" maxOccurs="unbounded"/></xs:sequence>
                </xs:complexType>
              </xs:element>
              <xs:complexType name="shape" abstract="true">
                <xs:sequence><xs:element name="color" type="xs:string"/></xs:sequence>
                <xs:attribute name="id" type="xs:ID" use="required"/>
              </xs:complexType>
              <xs:complexType name="circle">
                <xs:complexContent>
                  <xs:extension base="shape">
                    <xs:sequence><xs:element name="radius" type="xs:double"/></xs:sequence>
                  </xs:extension>
                </xs:complexContent>
              </xs:complexType>
              <xs:complexType name="square">
                <xs:complexContent>
                  <xs:extension base="shape">
                    <xs:sequence><xs:element name="side" type="xs:double"/></xs:sequence>
                    <xs:attribute name="rounded" type="xs:boolean" default="false"/>
                  </xs:extension>
                </xs:complexContent>
              </xs:complexType>
            </xs:schema>
            """);

        object drawing = generated.RoundTrip("Drawing", """
            <drawing xmlns="urn:shapes" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <shape xsi:type="circle" id="c1"><color>red</color><radius>2.5</radius></shape>
              <shape xsi:type="square" id="s1" rounded="true"><color>blue</color><side>3</side></shape>
            </drawing>
            """);

        var shapes = (System.Collections.IList)GeneratedCode.Get(drawing, "Shape")!;
        Assert.AreEqual("Circle", shapes[0]!.GetType().Name);
        Assert.AreEqual("Square", shapes[1]!.GetType().Name);
        Assert.IsTrue(generated.TypeNamed("Shape").IsAbstract);
        Assert.AreEqual(generated.TypeNamed("Shape"), generated.TypeNamed("Circle").BaseType);
        Assert.Contains("[XmlInclude(typeof(Circle))]", generated.Code);
    }

    [TestMethod]
    public void SubstitutionGroupsAreChoicesOfTheirElements()
    {
        GeneratedCode generated = GeneratedCode.From($$"""
            <xs:schema xmlns:xs="{{Xs}}" xmlns="urn:draw" targetNamespace="urn:draw" elementFormDefault="qualified">
              <xs:element name="drawing">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element ref="shape" maxOccurs="unbounded"/>
                    <xs:element ref="label" minOccurs="0"/>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
              <xs:element name="frame">
                <xs:complexType>
                  <xs:choice><xs:element ref="shape"/><xs:element name="empty" type="xs:string"/></xs:choice>
                </xs:complexType>
              </xs:element>
              <xs:element name="shape" type="Shape" abstract="true"/>
              <xs:element name="circle" type="Circle" substitutionGroup="shape"/>
              <xs:element name="square" type="Square" substitutionGroup="shape"/>
              <xs:element name="roundSquare" type="Square" substitutionGroup="square"/>
              <xs:element name="label" type="xs:string"/>
              <xs:element name="title" type="xs:string" substitutionGroup="label"/>
              <xs:complexType name="Shape" abstract="true">
                <xs:attribute name="id" type="xs:string"/>
              </xs:complexType>
              <xs:complexType name="Circle">
                <xs:complexContent><xs:extension base="Shape"><xs:attribute name="r" type="xs:double"/></xs:extension></xs:complexContent>
              </xs:complexType>
              <xs:complexType name="Square">
                <xs:complexContent><xs:extension base="Shape"><xs:attribute name="side" type="xs:double"/></xs:extension></xs:complexContent>
              </xs:complexType>
            </xs:schema>
            """);

        // The members of the group (transitively; not the abstract head), typed as the head's type.
        Assert.Contains("[XmlElement(\"circle\", typeof(Circle))]", generated.Code);
        Assert.Contains("[XmlElement(\"roundSquare\", typeof(Square))]", generated.Code);
        Assert.DoesNotContain("[XmlElement(\"shape\"", generated.Code);
        Assert.Contains("public List<Shape> Shape { get; set; } = [];", generated.Code);
        Assert.IsFalse(generated.Result.Warnings.Any(w => w.Contains("abstract", StringComparison.Ordinal)), string.Join("\n", generated.Result.Warnings));

        object drawing = generated.RoundTrip("Drawing", """
            <drawing xmlns="urn:draw">
              <circle id="c" r="2"/><square side="3"/><roundSquare id="r" side="1"/>
              <title>Plan</title>
            </drawing>
            """);
        var shapes = (System.Collections.IList)GeneratedCode.Get(drawing, "Shape")!;
        CollectionAssert.AreEqual(new[] { "Circle", "Square", "Square" }, shapes.Cast<object>().Select(s => s.GetType().Name).ToArray());
        var names = (System.Collections.IList)GeneratedCode.Get(drawing, "ShapeElementName")!;
        CollectionAssert.AreEqual(new[] { "Circle", "Square", "RoundSquare" }, names.Cast<object>().Select(n => n.ToString()).ToArray(), "same type: a choice identifier");
        Assert.AreEqual("Plan", GeneratedCode.Get(drawing, "Label"));
        Assert.AreEqual("Title", GeneratedCode.Get(drawing, "LabelElementName")!.ToString(), "a non-abstract head is one of the elements");

        // A reference to the head inside a choice: its elements are options of the choice.
        object frame = generated.RoundTrip("Frame", """<frame xmlns="urn:draw"><roundSquare side="2"/></frame>""");
        Assert.AreEqual("Square", GeneratedCode.Get(frame, "Item")!.GetType().Name);
        generated.RoundTrip("Frame", """<frame xmlns="urn:draw"><empty>-</empty></frame>""");
    }

    [TestMethod]
    public void ChoicesByTypeAndByElementName()
    {
        GeneratedCode generated = GeneratedCode.From($$"""
            <xs:schema xmlns:xs="{{Xs}}">
              <xs:element name="payment">
                <xs:complexType>
                  <xs:sequence>
                    <xs:choice>
                      <xs:element name="card" type="xs:string"/>
                      <xs:element name="amount" type="xs:decimal"/>
                    </xs:choice>
                    <xs:choice>
                      <xs:element name="email" type="xs:string"/>
                      <xs:element name="phone" type="xs:string"/>
                    </xs:choice>
                    <xs:choice maxOccurs="unbounded">
                      <xs:element name="a" type="xs:int"/>
                      <xs:element name="b" type="xs:string"/>
                    </xs:choice>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """);

        object payment = generated.RoundTrip("Payment", "<payment><card>visa</card><phone>555</phone><a>1</a><b>x</b><a>2</a></payment>");
        Assert.AreEqual("visa", GeneratedCode.Get(payment, "Item"));
        Assert.AreEqual("555", GeneratedCode.Get(payment, "Item1"));
        Assert.AreEqual("Phone", GeneratedCode.Get(payment, "Item1ElementName")!.ToString());
        Assert.AreEqual(3, GeneratedCode.Count(payment, "Items"));

        generated.RoundTrip("Payment", "<payment><amount>12.5</amount><email>a@b</email><b>y</b></payment>"); // the repeated choice needs one item
    }

    [TestMethod]
    public void WildcardsNillableAndMixedNamespaces()
    {
        GeneratedCode generated = GeneratedCode.From($$"""
            <xs:schema xmlns:xs="{{Xs}}">
              <xs:element name="envelope">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="value" type="xs:int" nillable="true"/>
                    <xs:element name="label" type="xs:string" nillable="true" minOccurs="0"/>
                    <xs:any namespace="##other" processContents="lax" minOccurs="0" maxOccurs="unbounded"/>
                  </xs:sequence>
                  <xs:anyAttribute namespace="##other" processContents="lax"/>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """);

        object envelope = generated.RoundTrip("Envelope", """
            <envelope xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:x="urn:x" x:extra="1">
              <value xsi:nil="true"/>
              <x:custom>hi</x:custom>
              <x:other a="b"/>
            </envelope>
            """);

        Assert.IsNull(GeneratedCode.Get(envelope, "Value"));
        Assert.AreEqual(2, GeneratedCode.Count(envelope, "Any"));
        Assert.Contains("[XmlElement(\"value\", IsNullable = true)]", generated.Code);
        Assert.Contains("public int? Value { get; set; }", generated.Code);
    }

    [TestMethod]
    public void ImportedSchemasInOtherNamespaces()
    {
        GeneratedCode generated = GeneratedCode.From(null, false,
            ("a.xsd", $$"""
                <xs:schema xmlns:xs="{{Xs}}" xmlns:b="urn:b" targetNamespace="urn:a" elementFormDefault="qualified">
                  <xs:import namespace="urn:b" schemaLocation="b.xsd"/>
                  <xs:element name="invoice">
                    <xs:complexType>
                      <xs:sequence>
                        <xs:element name="number" type="xs:string"/>
                        <xs:element name="party" type="b:party"/>
                        <xs:element ref="b:stamp"/>
                      </xs:sequence>
                      <xs:attribute ref="b:version"/>
                    </xs:complexType>
                  </xs:element>
                </xs:schema>
                """, true),
            ("b.xsd", $$"""
                <xs:schema xmlns:xs="{{Xs}}" targetNamespace="urn:b" elementFormDefault="qualified">
                  <xs:complexType name="party">
                    <xs:sequence><xs:element name="name" type="xs:string"/></xs:sequence>
                  </xs:complexType>
                  <xs:element name="stamp" type="xs:dateTime"/>
                  <xs:attribute name="version" type="xs:string"/>
                </xs:schema>
                """, false));

        object invoice = generated.RoundTrip("Invoice", """
            <a:invoice xmlns:a="urn:a" xmlns:b="urn:b" b:version="2">
              <a:number>N1</a:number>
              <a:party><b:name>Bo</b:name></a:party>
              <b:stamp>2026-01-01T00:00:00</b:stamp>
            </a:invoice>
            """);

        Assert.AreEqual("2", GeneratedCode.Get(invoice, "Version"));
        Assert.AreEqual("Bo", GeneratedCode.Get(GeneratedCode.Get(invoice, "Party")!, "Name"));
        Assert.Contains("[XmlType(\"party\", Namespace = \"urn:b\")]", generated.Code);
        Assert.Contains("[XmlElement(\"stamp\", Namespace = \"urn:b\")]", generated.Code);
        Assert.Contains("[XmlAttribute(\"version\", Namespace = \"urn:b\")]", generated.Code);
    }

    [TestMethod]
    public void GroupsAttributeGroupsRestrictionOfAnyTypeAndSimpleContentInheritance()
    {
        GeneratedCode generated = GeneratedCode.From($$"""
            <xs:schema xmlns:xs="{{Xs}}">
              <xs:group name="contact">
                <xs:sequence>
                  <xs:element name="email" type="xs:string"/>
                  <xs:element name="phone" type="xs:string" minOccurs="0"/>
                </xs:sequence>
              </xs:group>
              <xs:attributeGroup name="audit">
                <xs:attribute name="created" type="xs:date"/>
                <xs:attribute name="by" type="xs:NCName"/>
              </xs:attributeGroup>
              <xs:element name="customer">
                <xs:complexType>
                  <xs:complexContent>
                    <xs:restriction base="xs:anyType">
                      <xs:sequence>
                        <xs:element name="name" type="xs:string"/>
                        <xs:group ref="contact"/>
                        <xs:element name="weight" type="measure"/>
                      </xs:sequence>
                      <xs:attributeGroup ref="audit"/>
                    </xs:restriction>
                  </xs:complexContent>
                </xs:complexType>
              </xs:element>
              <xs:complexType name="quantity">
                <xs:simpleContent>
                  <xs:extension base="xs:decimal">
                    <xs:attribute name="unit" type="xs:string" use="required"/>
                  </xs:extension>
                </xs:simpleContent>
              </xs:complexType>
              <xs:complexType name="measure">
                <xs:simpleContent>
                  <xs:extension base="quantity">
                    <xs:attribute name="precision" type="xs:int"/>
                  </xs:extension>
                </xs:simpleContent>
              </xs:complexType>
            </xs:schema>
            """);

        object customer = generated.RoundTrip("Customer",
            """<customer created="2026-10-15" by="ann"><name>X</name><email>x@y</email><weight unit="kg" precision="2">1.5</weight></customer>""");
        Assert.AreEqual(new DateOnly(2026, 10, 15), GeneratedCode.Get(customer, "Created"));
        Assert.IsNull(GeneratedCode.Get(customer, "Phone"));
        Assert.AreEqual(generated.TypeNamed("Quantity"), generated.TypeNamed("Measure").BaseType);
        Assert.AreEqual(1.5m, GeneratedCode.Get(GeneratedCode.Get(customer, "Weight")!, "Value"));
    }

    [TestMethod]
    public void NamesAreValidAndUnique()
    {
        GeneratedCode generated = GeneratedCode.From($$"""
            <xs:schema xmlns:xs="{{Xs}}">
              <xs:element name="List">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="class" type="xs:string"/>
                    <xs:element name="event-date" type="xs:date"/>
                    <xs:element name="List" type="xs:string"/>
                    <xs:element name="kind" type="kind"/>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
              <xs:simpleType name="kind">
                <xs:restriction base="xs:token">
                  <xs:enumeration value="a b"/>
                  <xs:enumeration value="a-b"/>
                  <xs:enumeration value=""/>
                  <xs:enumeration value="Item"/>
                </xs:restriction>
              </xs:simpleType>
            </xs:schema>
            """);

        object list = generated.RoundTrip("List1", """<List><class>c</class><event-date>2026-01-02</event-date><List>l</List><kind>a-b</kind></List>""");
        Assert.AreEqual("c", GeneratedCode.Get(list, "Class"));
        Assert.AreEqual("l", GeneratedCode.Get(list, "List"));
        Assert.AreEqual("AB1", GeneratedCode.Get(list, "Kind")!.ToString());
        generated.RoundTrip("List1", """<List><class>c</class><event-date>2026-01-02</event-date><List>l</List><kind></kind></List>""");
    }

    [TestMethod]
    public void SourceGeneratedContext()
    {
        GeneratedCode generated = GeneratedCode.From(new XmlCodeGeneratorOptions { Namespace = "Contoso.Orders" }, true, ("orders.xsd", OrdersSchema, true));
        Assert.Contains("[XmlSerializable(typeof(Order))]", generated.Code);
        Assert.Contains("public partial class OrdersXmlContext : XmlSerializerContext", generated.Code);

        Type contextType = generated.TypeNamed("OrdersXmlContext");
        var context = (XmlSerializerContext)contextType.GetProperty("Default")!.GetValue(null)!;
        object order = generated.RoundTrip("Order", OrderDocument, context.Options);
        Assert.AreEqual("USD", GeneratedCode.Get(order, "Currency"));
    }

    [TestMethod]
    public void OptionsChangeTheMappedTypes()
    {
        var options = new XmlCodeGeneratorOptions
        {
            Namespace = "Options.Test",
            GenerateContext = false,
            IntegerType = XmlIntegerMapping.Decimal,
            UseDateOnly = false,
            UseDateTimeOffset = true,
            Internal = true,
        };

        GeneratedCode generated = GeneratedCode.From(options, false, ("orders.xsd", OrdersSchema, true));
        Assert.Contains("internal partial class Order", generated.Code);
        Assert.Contains("public decimal Count { get; set; }", generated.Code);
        Assert.Contains("public DateTime? Due { get; set; }", generated.Code);
        Assert.Contains("public DateTimeOffset Placed { get; set; }", generated.Code);
    }

    [TestMethod]
    public void InvalidSchemasAreReportedWithTheirLocation()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "bad.xsd");
        File.WriteAllText(path, $$"""
            <xs:schema xmlns:xs="{{Xs}}">
              <xs:element name="a" type="missing"/>
            </xs:schema>
            """);

        XmlCodeGenerationException error = Assert.ThrowsExactly<XmlCodeGenerationException>(() => XmlCodeGenerator.Generate([path]));
        Assert.Contains("bad.xsd(2,", error.Message);
    }
}
