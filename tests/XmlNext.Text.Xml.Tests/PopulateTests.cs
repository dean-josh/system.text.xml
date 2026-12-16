using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class PopInner
{
    public int A { get; set; }

    public int B { get; set; }
}

public class PopSettings
{
    public List<string> Tags { get; set; } = ["default"];

    public PopInner? Inner { get; set; } = new() { A = 1, B = 2 };

    public Dictionary<string, int> Limits { get; set; } = new() { ["x"] = 1, ["y"] = 1 };

    public int[] Numbers { get; set; } = [1];

    public Size Size { get; set; } = new() { Width = 10, Height = 20 };

    public List<int> ReadOnlyItems { get; } = [1];
}

public class PopPerMember
{
    [XmlObjectCreationHandling(XmlObjectCreationHandling.Populate)]
    public List<string> Kept { get; set; } = ["default"];

    public List<string> Replaced { get; set; } = ["default"];
}

[XmlObjectCreationHandling(XmlObjectCreationHandling.Populate)]
public class PopPerType
{
    public List<string> Tags { get; set; } = ["default"];

    [XmlObjectCreationHandling(XmlObjectCreationHandling.Replace)]
    public List<string> Replaced { get; set; } = ["default"];
}

public class PopInvalid
{
    [XmlObjectCreationHandling(XmlObjectCreationHandling.Populate)]
    public string Name { get; set; } = "";
}

public class PopDerived : PopInner
{
    public int C { get; set; }
}

public class PopHolder
{
    public PopInner Inner { get; set; } = new PopDerived { A = 1, B = 2, C = 3 };
}

/// <summary>Covers <see cref="XmlObjectCreationHandling.Populate"/>.</summary>
[TestClass]
public class PopulateTests
{
    private const string Xsi = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    private const string SettingsXml = """
        <PopSettings>
          <Tags><string>a</string></Tags>
          <Inner><A>5</A></Inner>
          <Limits><Item><Key>y</Key><Value>2</Value></Item><Item><Key>z</Key><Value>3</Value></Item></Limits>
          <Numbers><int>2</int></Numbers>
          <Size><Width>99</Width></Size>
          <ReadOnlyItems><int>2</int></ReadOnlyItems>
        </PopSettings>
        """;

    private static readonly XmlSerializerOptions s_populate = new() { PreferredObjectCreationHandling = XmlObjectCreationHandling.Populate };

    [TestMethod]
    public void ReplaceIsTheDefault()
    {
        PopSettings settings = XmlSerializer.Deserialize<PopSettings>(SettingsXml)!;

        Assert.AreSequenceEqual(["a"], settings.Tags);
        Assert.AreEqual(5, settings.Inner!.A);
        Assert.AreEqual(0, settings.Inner.B);
        Assert.HasCount(2, settings.Limits);
        Assert.AreEqual(99, settings.Size.Width);
        Assert.AreEqual(0, settings.Size.Height);

        // Get-only collections have always been filled.
        Assert.AreSequenceEqual([1, 2], settings.ReadOnlyItems);
    }

    [TestMethod]
    public void PopulateKeepsExistingObjectsAndAppendsToCollections()
    {
        PopSettings settings = XmlSerializer.Deserialize<PopSettings>(SettingsXml, s_populate)!;

        Assert.AreSequenceEqual(["default", "a"], settings.Tags);
        Assert.AreEqual(5, settings.Inner!.A);
        Assert.AreEqual(2, settings.Inner.B);

        // Dictionaries: new keys are added, keys read again are replaced.
        Assert.HasCount(3, settings.Limits);
        Assert.AreEqual(1, settings.Limits["x"]);
        Assert.AreEqual(2, settings.Limits["y"]);
        Assert.AreEqual(3, settings.Limits["z"]);

        // An array cannot grow, so it is replaced.
        Assert.AreSequenceEqual([2], settings.Numbers);

        // A struct is populated and stored back.
        Assert.AreEqual(99, settings.Size.Width);
        Assert.AreEqual(20, settings.Size.Height);

        Assert.AreSequenceEqual([1, 2], settings.ReadOnlyItems);
    }

    [TestMethod]
    public void NilStillReplacesWithNull()
    {
        PopSettings settings = XmlSerializer.Deserialize<PopSettings>($"""<PopSettings><Inner xsi:nil="true" {Xsi} /></PopSettings>""", s_populate)!;
        Assert.IsNull(settings.Inner);
    }

    [TestMethod]
    public void AttributeOnMemberOrTypeSelectsPopulate()
    {
        PopPerMember member = XmlSerializer.Deserialize<PopPerMember>("<PopPerMember><Kept><string>a</string></Kept><Replaced><string>b</string></Replaced></PopPerMember>")!;
        Assert.AreSequenceEqual(["default", "a"], member.Kept);
        Assert.AreSequenceEqual(["b"], member.Replaced);

        PopPerType type = XmlSerializer.Deserialize<PopPerType>("<PopPerType><Tags><string>a</string></Tags><Replaced><string>b</string></Replaced></PopPerType>")!;
        Assert.AreSequenceEqual(["default", "a"], type.Tags);
        Assert.AreSequenceEqual(["b"], type.Replaced);
    }

    [TestMethod]
    public void ContractModifierCanSelectPopulate()
    {
        var resolver = new DefaultXmlTypeInfoResolver();
        resolver.Modifiers.Add(typeInfo =>
        {
            foreach (XmlPropertyInfo property in typeInfo.Properties)
            {
                if (property.Name == "Replaced")
                {
                    property.ObjectCreationHandling = XmlObjectCreationHandling.Populate;
                }
            }
        });

        var options = new XmlSerializerOptions { TypeInfoResolver = resolver };
        PopPerMember value = XmlSerializer.Deserialize<PopPerMember>("<PopPerMember><Replaced><string>b</string></Replaced></PopPerMember>", options)!;
        Assert.AreSequenceEqual(["default", "b"], value.Replaced);
    }

    [TestMethod]
    public void TheRuntimeTypeOfTheExistingObjectIsPopulated()
    {
        var options = new XmlSerializerOptions { PreferredObjectCreationHandling = XmlObjectCreationHandling.Populate };
        PopHolder holder = XmlSerializer.Deserialize<PopHolder>("<PopHolder><Inner><A>7</A><C>9</C></Inner></PopHolder>", options)!;

        var derived = AssertEx.IsType<PopDerived>(holder.Inner);
        Assert.AreEqual(7, derived.A);
        Assert.AreEqual(2, derived.B);
        Assert.AreEqual(9, derived.C);
    }

    [TestMethod]
    public void ExplicitPopulateOnAnUnsupportedMemberThrows()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlSerializer.Deserialize<PopInvalid>("<PopInvalid><Name>n</Name></PopInvalid>"));

        var preserve = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve };
        Assert.ThrowsExactly<InvalidOperationException>(() => XmlSerializer.Deserialize<PopPerMember>("<PopPerMember />", preserve));
    }

    [TestMethod]
    public void PreferenceIsCopiedAndIgnoredWhereItCannotApply()
    {
        var copy = new XmlSerializerOptions(s_populate);
        Assert.AreEqual(XmlObjectCreationHandling.Populate, copy.PreferredObjectCreationHandling);

        // Strings, numbers and the like are simply replaced.
        Person person = XmlSerializer.Deserialize<Person>("<Person><Name>n</Name><Age>3</Age></Person>", copy)!;
        Assert.AreEqual("n", person.Name);
        Assert.AreEqual(3, person.Age);
    }
}
