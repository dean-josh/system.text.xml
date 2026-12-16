using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>A generated context covering the mapping features exercised by the reflection tests.</summary>
[XmlSerializable(typeof(Person))]
[XmlSerializable(typeof(Order))]
[XmlSerializable(typeof(Invoice))]
[XmlSerializable(typeof(EnumHolder))]
[XmlSerializable(typeof(Point))]
[XmlSerializable(typeof(Size))]
[XmlSerializable(typeof(Zoo))]
[XmlSerializable(typeof(Animal))]
[XmlSerializable(typeof(NullableHolder))]
[XmlSerializable(typeof(Bag))]
[XmlSerializable(typeof(Shouty))]
[XmlSerializable(typeof(Primitives))]
[XmlSerializable(typeof(DictionaryHolder))]
[XmlSerializable(typeof(Drawing))]
[XmlSerializable(typeof(Library))]
[XmlSerializable(typeof(NamespacedDoc))]
[XmlSerializable(typeof(Extensible))]
[XmlSerializable(typeof(ChoiceHolder))]
[XmlSerializable(typeof(Defaults))]
[XmlSerializable(typeof(Dates))]
[XmlSerializable(typeof(CtorRecord))]
[XmlSerializable(typeof(PopSettings))]
[XmlSerializable(typeof(List<Person>), TypeInfoPropertyName = "People")]
[XmlSerializable(typeof(AccessorModel))]
[XmlSerializable(typeof(RequiredModel))]
[XmlSerializable(typeof(Coord))]
internal partial class TestXmlContext : XmlSerializerContext
{
}

[XmlSourceGenerationOptions(PropertyNamingPolicy = XmlKnownNamingPolicy.CamelCase, WriteIndented = true)]
[XmlSerializable(typeof(Person))]
internal partial class CamelXmlContext : XmlSerializerContext
{
}

/// <summary>
/// Covers the source generator: every generated contract must produce exactly the XML of the reflection contract and
/// read it back, because both are built from metadata by the same rules.
/// </summary>
[TestClass]
public class SourceGenerationTests
{
    private static void AssertSameAsReflection<T>(T value, XmlTypeInfo<T> typeInfo)
    {
        string reflection = XmlSerializer.Serialize(value);
        string generated = XmlSerializer.Serialize(value, typeInfo);
        Assert.AreEqual(reflection, generated, $"Serializing {typeof(T).Name}");

        T? back = XmlSerializer.Deserialize(generated, typeInfo);
        Assert.AreEqual(reflection, XmlSerializer.Serialize(back), $"Round-tripping {typeof(T).Name}");
    }

    [TestMethod]
    public void ContractsComeFromGeneratedMetadata()
    {
        XmlTypeInfo<Person> person = TestXmlContext.Default.Person;
        Assert.AreSame(TestXmlContext.Default.Options, person.Options);
        Assert.HasCount(2, person.Properties);

        // Reflection contracts expose the MemberInfo; generated ones only carry attribute data.
        Assert.IsFalse(person.Properties[0].AttributeProvider is System.Reflection.MemberInfo);
        Assert.IsTrue(new XmlSerializerOptions().GetTypeInfo(typeof(Person)).Properties[0].AttributeProvider is System.Reflection.MemberInfo);
    }

    [TestMethod]
    public void SimpleObjectsCollectionsAndValues()
    {
        AssertSameAsReflection(new Person { Name = "Ann", Age = 30 }, TestXmlContext.Default.Person);
        AssertSameAsReflection(
            new Order { Id = 7, Customer = "C & co", Lines = [new Line { Sku = "a", Quantity = 2 }], Tags = ["x", "y"] },
            TestXmlContext.Default.Order);
        AssertSameAsReflection(new Invoice { Amounts = [1.5m, 2m] }, TestXmlContext.Default.Invoice);
        AssertSameAsReflection(new EnumHolder { Permissions = Permissions.Read | Permissions.Execute, Day = DayOfWeek.Friday }, TestXmlContext.Default.EnumHolder);
        AssertSameAsReflection(new NullableHolder { A = 5 }, TestXmlContext.Default.NullableHolder);
        AssertSameAsReflection(new DictionaryHolder { Counts = new() { ["a"] = 1, ["b"] = 2 } }, TestXmlContext.Default.DictionaryHolder);
        AssertSameAsReflection(new List<Person> { new() { Name = "A" }, new() { Name = "B", Age = 2 } }, TestXmlContext.Default.People);

        var bag = new Bag();
        bag.Items.AddRange([1, 2]);
        AssertSameAsReflection(bag, TestXmlContext.Default.Bag); // get-only collection is filled

        AssertSameAsReflection(
            new Primitives
            {
                B = true, U8 = 200, L = long.MinValue, D = 0.1, F = 1.25f, M = 1.5m, C = 'z', G = Guid.NewGuid(),
                Dt = new DateTime(2024, 2, 29, 13, 45, 10, DateTimeKind.Utc), Dto = new DateTimeOffset(2024, 2, 29, 13, 45, 10, TimeSpan.FromHours(-5)),
                Ts = TimeSpan.FromMinutes(90), Bytes = [1, 2, 250], Link = new Uri("https://example.com/a?b=c&d=e"), Date = new DateOnly(2024, 12, 31),
            },
            TestXmlContext.Default.Primitives);
    }

    [TestMethod]
    public void ConstructorsStructsAndRecords()
    {
        AssertSameAsReflection(new Point(1, 2), TestXmlContext.Default.Point);                  // primary constructor, init-only properties
        AssertSameAsReflection(new Size { Width = 3, Height = 4 }, TestXmlContext.Default.Size); // struct members set in place
        AssertSameAsReflection(new CtorRecord(1, "n"), TestXmlContext.Default.CtorRecord);       // optional constructor parameter

        CtorRecord withDefault = XmlSerializer.Deserialize("<CtorRecord><Id>1</Id><Name>n</Name></CtorRecord>", TestXmlContext.Default.CtorRecord)!;
        Assert.AreEqual(5, withDefault.Count);
    }

    [TestMethod]
    public void PolymorphismAndChoices()
    {
        AssertSameAsReflection(
            new Zoo { Animals = [new Dog { Name = "d", Barks = true }, new Cat { Name = "c", Lives = 9 }, new Animal { Name = "a" }] },
            TestXmlContext.Default.Zoo);
        AssertSameAsReflection<Animal>(new Dog { Name = "root", Barks = true }, TestXmlContext.Default.Animal);
        AssertSameAsReflection(new Drawing { Shapes = [new Circle { Radius = 1 }, new Square { Side = 2 }] }, TestXmlContext.Default.Drawing);
        AssertSameAsReflection(
            new Library { Items = [new Novel { Title = "t", Author = "a" }, new Manual { Title = "m", Version = 2 }] },
            TestXmlContext.Default.Library);
        AssertSameAsReflection(new ChoiceHolder { Value = "5", Kind = ValueKind.number }, TestXmlContext.Default.ChoiceHolder);
    }

    [TestMethod]
    public void AttributesConvertersAndNamespaces()
    {
        AssertSameAsReflection(new NamespacedDoc { Plain = "p", Other = "o", Attr = "a", Local = "l" }, TestXmlContext.Default.NamespacedDoc);
        AssertSameAsReflection(new Shouty { Word = "Hi" }, TestXmlContext.Default.Shouty);
        AssertSameAsReflection(new Defaults(), TestXmlContext.Default.Defaults);
        AssertSameAsReflection(new Defaults { Count = 6, Label = "y" }, TestXmlContext.Default.Defaults);
        AssertSameAsReflection(new Dates { Day = new DateTime(2024, 5, 6), Hash = [0xAB], Span = TimeSpan.FromMinutes(90) }, TestXmlContext.Default.Dates);

        Extensible extensible = XmlSerializer.Deserialize<Extensible>("""<Extensible a="1"><Known>k</Known><X>y</X></Extensible>""")!;
        AssertSameAsReflection(extensible, TestXmlContext.Default.Extensible);
    }

    [TestMethod]
    public void PopulateUsesGeneratedAccessors()
    {
        var options = new XmlSerializerOptions { PreferredObjectCreationHandling = XmlObjectCreationHandling.Populate };
        var context = new TestXmlContext(options);
        PopSettings settings = XmlSerializer.Deserialize("<PopSettings><Tags><string>a</string></Tags><Size><Width>9</Width></Size></PopSettings>", context.PopSettings)!;

        Assert.AreSequenceEqual(["default", "a"], settings.Tags);
        Assert.AreEqual(9, settings.Size.Width);
        Assert.AreEqual(20, settings.Size.Height);
    }

    [TestMethod]
    public void SourceGenerationOptionsAreApplied()
    {
        var person = new Person { Name = "Ann", Age = 3 };
        string expected = XmlSerializer.Serialize(person, new XmlSerializerOptions { PropertyNamingPolicy = XmlNamingPolicy.CamelCase, WriteIndented = true });

        Assert.AreEqual(expected, XmlSerializer.Serialize(person, CamelXmlContext.Default.Person));
        Assert.Contains("<name>Ann</name>", expected);
    }

    [TestMethod]
    public void ContextCanBeBoundToOptions()
    {
        var context = new TestXmlContext(new XmlSerializerOptions { WriteNullAsNil = true });
        string expected = XmlSerializer.Serialize(new NullableHolder(), new XmlSerializerOptions { WriteNullAsNil = true });
        Assert.AreEqual(expected, XmlSerializer.Serialize(new NullableHolder(), context.NullableHolder));

        // Options that were already used are read-only.
        var used = new XmlSerializerOptions();
        _ = XmlSerializer.Serialize(1, used);
        Assert.ThrowsExactly<InvalidOperationException>(() => new TestXmlContext(used));
    }

    [TestMethod]
    public void UnknownTypesAreNotSupportedUnlessCombined()
    {
        Assert.IsNull(TestXmlContext.Default.GetTypeInfo(typeof(RequiredHolder)));
        Assert.ThrowsExactly<NotSupportedException>(() => XmlSerializer.Serialize(new RequiredHolder { A = "a" }, TestXmlContext.Default.Options));

        // Types without member metadata (primitives, collections) are available while reflection is enabled (see AotCompatibilityTests).
        Assert.IsNotNull(TestXmlContext.Default.GetTypeInfo(typeof(int)));
        Assert.IsNotNull(TestXmlContext.Default.GetTypeInfo(typeof(List<string>)));

        // Falling back to reflection for other types.
        var options = new XmlSerializerOptions { TypeInfoResolver = XmlTypeInfoResolver.Combine(TestXmlContext.Default, new DefaultXmlTypeInfoResolver()) };
        Assert.AreEqual("<RequiredHolder><A>a</A></RequiredHolder>", XmlSerializer.Serialize(new RequiredHolder { A = "a" }, options));
        Assert.AreEqual("<Person><Name>x</Name><Age>1</Age></Person>", XmlSerializer.Serialize(new Person { Name = "x", Age = 1 }, options));
    }
}
