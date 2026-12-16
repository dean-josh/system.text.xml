using System.Reflection;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Non-public construction and members: reached through [UnsafeAccessor] by generated code.</summary>
public class AccessorModel
{
    [XmlConstructor]
    private AccessorModel()
    {
    }

    public static AccessorModel Create(string id, int secret, string note) => new() { Id = id, Secret = secret, _note = note };

    public string Id { get; init; } = "";

    [XmlIncludeMember]
    private int Secret { get; set; }

    [XmlIncludeMember]
    private string? _note;

    public int GetSecret() => Secret;

    public string? GetNote() => _note;
}

/// <summary>C# required members: the generated code cannot call <c>new RequiredModel()</c> without setting them.</summary>
public class RequiredModel
{
    public required string Name { get; set; }

    public int Age { get; set; }
}

/// <summary>A struct with a private setter: its accessor takes the owner by reference into the box.</summary>
public struct Coord
{
    public Coord(int x, int y)
    {
        X = x;
        Y = y;
    }

    [XmlIncludeMember]
    public int X { get; private set; }

    public int Y { get; set; }
}

/// <summary>
/// Native AOT readiness: with reflection-based serialization switched off (as the
/// <c>XmlNext.Text.Xml.XmlSerializer.IsReflectionEnabledByDefault</c> feature switch does in trimmed apps), source-generated
/// contexts must still produce exactly the reflection XML. Any converter or contract that still needed MakeGenericType or
/// interface inspection fails these tests.
/// </summary>
[TestClass]
public class AotCompatibilityTests
{
    /// <summary>Serializes with reflection, then serializes and round-trips the value through a fresh context with reflection off.</summary>
    private static void AssertWithoutReflection<T>(T value, Func<TestXmlContext, XmlTypeInfo<T>> select, XmlSerializerOptions? options = null)
    {
        string expected = XmlSerializer.Serialize(value);
        WithoutReflection(() =>
        {
            var context = new TestXmlContext(options ?? new XmlSerializerOptions());
            XmlTypeInfo<T> typeInfo = select(context);

            string generated = XmlSerializer.Serialize(value, typeInfo);
            Assert.AreEqual(expected, generated, $"Serializing {typeof(T).Name}");

            T? back = XmlSerializer.Deserialize(generated, typeInfo);
            Assert.AreEqual(expected, XmlSerializer.Serialize(back!, typeInfo), $"Round-tripping {typeof(T).Name}");
        });
    }

    private static void WithoutReflection(Action action)
    {
        XmlSerializer.t_disableReflectionForTesting = true;
        try
        {
            Assert.IsFalse(XmlSerializer.IsReflectionEnabledByDefault);
            action();
        }
        finally
        {
            XmlSerializer.t_disableReflectionForTesting = false;
        }
    }

    [TestMethod]
    public void ReflectionIsEnabledByDefault() => Assert.IsTrue(XmlSerializer.IsReflectionEnabledByDefault);

    [TestMethod]
    public void ObjectsCollectionsAndValuesNeedNoReflection()
    {
        AssertWithoutReflection(new Person { Name = "Ann", Age = 30 }, c => c.Person);
        AssertWithoutReflection(
            new Order { Id = 7, Customer = "C & co", Lines = [new Line { Sku = "a", Quantity = 2 }], Tags = ["x", "y"] },
            c => c.Order);
        AssertWithoutReflection(new Invoice { Amounts = [1.5m, 2m] }, c => c.Invoice);
        AssertWithoutReflection(new EnumHolder { Permissions = Permissions.Read | Permissions.Execute, Day = DayOfWeek.Friday }, c => c.EnumHolder);
        AssertWithoutReflection(new NullableHolder { A = 5 }, c => c.NullableHolder);
        AssertWithoutReflection(new DictionaryHolder { Counts = new() { ["a"] = 1, ["b"] = 2 } }, c => c.DictionaryHolder);
        AssertWithoutReflection(new List<Person> { new() { Name = "A" }, new() { Name = "B", Age = 2 } }, c => c.People);

        var bag = new Bag();
        bag.Items.AddRange([1, 2]);
        AssertWithoutReflection(bag, c => c.Bag); // get-only collection: appended through the typed collection converter

        AssertWithoutReflection(
            new Primitives
            {
                B = true, U8 = 200, L = long.MinValue, D = 0.1, F = 1.25f, M = 1.5m, C = 'z', G = Guid.NewGuid(),
                Dt = new DateTime(2024, 2, 29, 13, 45, 10, DateTimeKind.Utc), Dto = new DateTimeOffset(2024, 2, 29, 13, 45, 10, TimeSpan.FromHours(-5)),
                Ts = TimeSpan.FromMinutes(90), Bytes = [1, 2, 250], Link = new Uri("https://example.com/a?b=c&d=e"), Date = new DateOnly(2024, 12, 31),
            },
            c => c.Primitives);
    }

    [TestMethod]
    public void ConstructorsPolymorphismAndMappingsNeedNoReflection()
    {
        AssertWithoutReflection(new Point(1, 2), c => c.Point);
        AssertWithoutReflection(new Size { Width = 3, Height = 4 }, c => c.Size);
        AssertWithoutReflection(new CtorRecord(1, "n"), c => c.CtorRecord);
        AssertWithoutReflection(
            new Zoo { Animals = [new Dog { Name = "d", Barks = true }, new Cat { Name = "c", Lives = 9 }, new Animal { Name = "a" }] },
            c => c.Zoo);
        AssertWithoutReflection<Animal>(new Dog { Name = "root", Barks = true }, c => c.Animal);
        AssertWithoutReflection(new Drawing { Shapes = [new Circle { Radius = 1 }, new Square { Side = 2 }] }, c => c.Drawing);
        AssertWithoutReflection(new Library { Items = [new Novel { Title = "t", Author = "a" }, new Manual { Title = "m", Version = 2 }] }, c => c.Library);
        AssertWithoutReflection(new ChoiceHolder { Value = "5", Kind = ValueKind.number }, c => c.ChoiceHolder); // enum names from the typed converter
        AssertWithoutReflection(new NamespacedDoc { Plain = "p", Other = "o", Attr = "a", Local = "l" }, c => c.NamespacedDoc);
        AssertWithoutReflection(new Shouty { Word = "Hi" }, c => c.Shouty);
        AssertWithoutReflection(new Defaults { Count = 6, Label = "y" }, c => c.Defaults);
        AssertWithoutReflection(new Dates { Day = new DateTime(2024, 5, 6), Hash = [0xAB], Span = TimeSpan.FromMinutes(90) }, c => c.Dates);

        Extensible extensible = XmlSerializer.Deserialize<Extensible>("""<Extensible a="1"><Known>k</Known><X>y</X></Extensible>""")!;
        AssertWithoutReflection(extensible, c => c.Extensible); // captured elements and attributes
    }

    [TestMethod]
    public void NonPublicMembersUseUnsafeAccessors()
    {
        AssertWithoutReflection(AccessorModel.Create("a", 42, "n"), c => c.AccessorModel);
        AssertWithoutReflection(new RequiredModel { Name = "r", Age = 3 }, c => c.RequiredModel);
        AssertWithoutReflection(new Coord(4, 5), c => c.Coord);

        WithoutReflection(() =>
        {
            AccessorModel model = XmlSerializer.Deserialize(
                "<AccessorModel><Id>i</Id><Secret>7</Secret><_note>x</_note></AccessorModel>", new TestXmlContext(new XmlSerializerOptions()).AccessorModel)!;
            Assert.AreEqual("i", model.Id);
            Assert.AreEqual(7, model.GetSecret());
            Assert.AreEqual("x", model.GetNote());

            Coord coord = XmlSerializer.Deserialize("<Coord><X>1</X><Y>2</Y></Coord>", new TestXmlContext(new XmlSerializerOptions()).Coord);
            Assert.AreEqual(1, coord.X);
            Assert.AreEqual(2, coord.Y);
        });

        // The generator emitted [UnsafeAccessor] externs instead of reflection-based accessors.
        MethodInfo[] accessors = typeof(TestXmlContext).GetMethods(BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsTrue(Array.Exists(accessors, m => m.Name.StartsWith("__Accessor", StringComparison.Ordinal) &&
                                                   m.IsDefined(typeof(System.Runtime.CompilerServices.UnsafeAccessorAttribute))));
    }

    [TestMethod]
    public void PopulateNeedsNoReflection()
    {
        WithoutReflection(() =>
        {
            var context = new TestXmlContext(new XmlSerializerOptions { PreferredObjectCreationHandling = XmlObjectCreationHandling.Populate });
            PopSettings settings = XmlSerializer.Deserialize(
                "<PopSettings><Tags><string>a</string></Tags><Limits><Item><Key>y</Key><Value>5</Value></Item></Limits><Size><Width>9</Width></Size></PopSettings>",
                context.PopSettings)!;

            Assert.AreSequenceEqual(["default", "a"], settings.Tags);
            Assert.AreEqual(1, settings.Limits["x"]);
            Assert.AreEqual(5, settings.Limits["y"]); // a key read again replaces the value
            Assert.AreEqual(9, settings.Size.Width);
            Assert.AreEqual(20, settings.Size.Height);
        });
    }

    [TestMethod]
    public void UnknownTypesAreRejectedWithoutReflection()
    {
        WithoutReflection(() =>
        {
            var context = new TestXmlContext(new XmlSerializerOptions());
            Assert.IsNull(context.GetTypeInfo(typeof(RequiredHolder)));
            Assert.IsNull(context.GetTypeInfo(typeof(List<Guid>))); // not reachable from the context's types

            Assert.ThrowsExactly<NotSupportedException>(() => XmlSerializer.Serialize(new RequiredHolder { A = "a" }, context.Options));

            // Options without a resolver would need the reflection-based default resolver.
            Assert.ThrowsExactly<InvalidOperationException>(() => XmlSerializer.Serialize(new Person { Name = "x" }, new XmlSerializerOptions()));
        });
    }
}
