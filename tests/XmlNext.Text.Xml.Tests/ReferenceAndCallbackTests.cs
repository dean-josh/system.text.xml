using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

public class RefNode
{
    public string? Name { get; set; }

    public RefNode? Next { get; set; }
}

public class RefPair
{
    public RefNode? A { get; set; }

    public RefNode? B { get; set; }

    public List<string>? Tags { get; set; }

    public List<string>? SameTags { get; set; }
}

public class CallbackModel : IXmlOnSerializing, IXmlOnSerialized, IXmlOnDeserializing, IXmlOnDeserialized
{
    public string? Name { get; set; }

    [XmlIgnore]
    public List<string> Log { get; } = [];

    public void OnSerializing() => Log.Add("OnSerializing");

    public void OnSerialized() => Log.Add("OnSerialized");

    public void OnDeserializing() => Log.Add($"OnDeserializing:{Name ?? "null"}");

    public void OnDeserialized() => Log.Add($"OnDeserialized:{Name}");
}

public class CtorCallbackModel(string name) : IXmlOnDeserializing, IXmlOnDeserialized
{
    public string Name { get; } = name;

    [XmlText]
    public string? Text { get; set; }

    [XmlIgnore]
    public List<string> Log { get; } = [];

    public void OnDeserializing() => Log.Add($"OnDeserializing:{Name}:{Text ?? "null"}");

    public void OnDeserialized() => Log.Add($"OnDeserialized:{Text}");
}

[TestClass]
public class ReferenceAndCallbackTests
{
    private const string Z = "xmlns:z=\"http://schemas.microsoft.com/2003/10/Serialization/\"";
    private const string Xsi = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    // ------------------------------------------------------------------ callbacks

    [TestMethod]
    public void CallbacksRunAroundSerializationAndDeserialization()
    {
        var value = new CallbackModel { Name = "x" };
        string xml = XmlSerializer.Serialize(value);
        Assert.AreSequenceEqual(["OnSerializing", "OnSerialized"], value.Log.ToList());

        CallbackModel back = XmlSerializer.Deserialize<CallbackModel>(xml)!;
        Assert.AreSequenceEqual(["OnDeserializing:null", "OnDeserialized:x"], back.Log.ToList());
    }

    [TestMethod]
    public void CallbacksRunForTypesWithConstructorParameters()
    {
        CtorCallbackModel back = XmlSerializer.Deserialize<CtorCallbackModel>("<CtorCallbackModel><Name>n</Name>body</CtorCallbackModel>")!;
        Assert.AreSequenceEqual(["OnDeserializing:n:null", "OnDeserialized:body"], back.Log.ToList());
    }

    [TestMethod]
    public void CallbacksCanBeSetThroughContractModifiers()
    {
        var calls = new List<string>();
        var resolver = new DefaultXmlTypeInfoResolver();
        resolver.Modifiers.Add(typeInfo =>
        {
            if (typeInfo.Type == typeof(Person))
            {
                typeInfo.OnSerializing = o => calls.Add("serializing " + ((Person)o).Name);
                typeInfo.OnDeserialized = o => calls.Add("deserialized " + ((Person)o).Name);
            }
        });

        var options = new XmlSerializerOptions { TypeInfoResolver = resolver };
        string xml = XmlSerializer.Serialize(new Person { Name = "Ann" }, options);
        XmlSerializer.Deserialize<Person>(xml, options);
        Assert.AreSequenceEqual(["serializing Ann", "deserialized Ann"], calls.ToList());
    }

    // ------------------------------------------------------------------ references

    [TestMethod]
    public void PreserveWritesSharedObjectsOnceAndRestoresIdentity()
    {
        var shared = new RefNode { Name = "s" };
        var tags = new List<string> { "a" };
        var pair = new RefPair { A = shared, B = shared, Tags = tags, SameTags = tags };
        var options = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve };

        string xml = XmlSerializer.Serialize(pair, options);
        Assert.AreEqual($"""<RefPair z:Id="i1" {Z}><A z:Id="i2"><Name>s</Name></A><B z:Ref="i2" /><Tags z:Id="i3"><string>a</string></Tags><SameTags z:Ref="i3" /></RefPair>""", xml);

        RefPair back = XmlSerializer.Deserialize<RefPair>(xml, options)!;
        Assert.AreSame(back.A, back.B);
        Assert.AreEqual("s", back.A!.Name);
        Assert.AreSame(back.Tags, back.SameTags);
        Assert.AreSequenceEqual(["a"], back.Tags!.ToList());
    }

    [TestMethod]
    public void PreserveRoundTripsCycles()
    {
        var node = new RefNode { Name = "loop" };
        node.Next = node;
        var options = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve };

        string xml = XmlSerializer.Serialize(node, options);
        Assert.AreEqual($"""<RefNode z:Id="i1" {Z}><Name>loop</Name><Next z:Ref="i1" /></RefNode>""", xml);

        RefNode back = XmlSerializer.Deserialize<RefNode>(xml, options)!;
        Assert.AreSame(back, back.Next);

        // Without a reference handler a cycle is still reported.
        Assert.Throws<XmlException>(() => XmlSerializer.Serialize(node));
    }

    [TestMethod]
    public void IgnoreCyclesWritesTheCycleAsNil()
    {
        var a = new RefNode { Name = "a" };
        var b = new RefNode { Name = "b", Next = a };
        a.Next = b;
        var options = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.IgnoreCycles };

        string xml = XmlSerializer.Serialize(a, options);
        Assert.AreEqual($"""<RefNode><Name>a</Name><Next><Name>b</Name><Next xsi:nil="true" {Xsi} /></Next></RefNode>""", xml);

        RefNode back = XmlSerializer.Deserialize<RefNode>(xml, options)!;
        Assert.AreEqual("b", back.Next!.Name);
        Assert.IsNull(back.Next.Next);

        // Shared (non-cyclic) references are written in full each time.
        var shared = new RefNode { Name = "s" };
        string pair = XmlSerializer.Serialize(new RefPair { A = shared, B = shared }, options);
        Assert.AreEqual("<RefPair><A><Name>s</Name></A><B><Name>s</Name></B></RefPair>", pair);
    }

    [TestMethod]
    public void UnknownOrDuplicateReferencesAreErrors()
    {
        var options = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve };
        Assert.Throws<XmlException>(() => XmlSerializer.Deserialize<RefPair>($"""<RefPair {Z}><A z:Ref="i9" /></RefPair>""", options));
        Assert.Throws<XmlException>(() => XmlSerializer.Deserialize<RefPair>($"""<RefPair {Z}><A z:Id="i1" /><B z:Id="i1" /></RefPair>""", options));

        // Without Preserve the z: attributes are unknown attributes (ignored by default).
        RefPair plain = XmlSerializer.Deserialize<RefPair>($"""<RefPair {Z}><A z:Id="i1"><Name>x</Name></A></RefPair>""")!;
        Assert.AreEqual("x", plain.A!.Name);
    }

    [TestMethod]
    public void CustomResolverCanBePluggedIn()
    {
        var options = new XmlSerializerOptions { ReferenceHandler = new XmlReferenceHandler<CountingResolver>() };
        var shared = new RefNode { Name = "s" };
        string xml = XmlSerializer.Serialize(new RefPair { A = shared, B = shared }, options);
        Assert.Contains("""<A z:Id="obj-2">""", xml);
        Assert.Contains("""<B z:Ref="obj-2" />""", xml);

        RefPair back = XmlSerializer.Deserialize<RefPair>(xml, options)!;
        Assert.AreSame(back.A, back.B);
        Assert.AreSame(XmlReferenceHandler.Preserve, new XmlSerializerOptions(new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve }).ReferenceHandler);
    }

    public sealed class CountingResolver : XmlReferenceResolver
    {
        private readonly Dictionary<object, string> _ids = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, object> _objects = [];

        public override string GetReference(object value, out bool alreadyExists)
        {
            alreadyExists = _ids.TryGetValue(value, out string? id);
            if (!alreadyExists)
            {
                id = "obj-" + (_ids.Count + 1);
                _ids.Add(value, id);
            }

            return id!;
        }

        public override void AddReference(string referenceId, object value) => _objects.Add(referenceId, value);

        public override object ResolveReference(string referenceId) => _objects[referenceId];
    }
}
