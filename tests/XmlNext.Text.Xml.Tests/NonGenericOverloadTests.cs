using System.IO.Pipelines;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>The overloads with a non-generic <see cref="XmlTypeInfo"/> and with a <see cref="Type"/> and a context.</summary>
[TestClass]
public class NonGenericOverloadTests
{
    private static readonly Person s_person = new() { Name = "Ada", Age = 36 };

    [TestMethod]
    public void NonGenericContractGivesTheGenericResult()
    {
        XmlTypeInfo typeInfo = TestXmlContext.Default.Person;
        string expected = XmlSerializer.Serialize(s_person, TestXmlContext.Default.Person);

        Assert.AreEqual(expected, XmlSerializer.Serialize((object)s_person, typeInfo));
        Assert.AreEqual(expected, Encoding.UTF8.GetString(XmlSerializer.SerializeToUtf8Bytes(s_person, typeInfo)));

        var read = (Person?)XmlSerializer.Deserialize(expected, typeInfo);
        Assert.AreEqual("Ada", read!.Name);
        Assert.AreEqual(36, read.Age);

        read = (Person?)XmlSerializer.Deserialize(Encoding.UTF8.GetBytes(expected), typeInfo);
        Assert.AreEqual(36, read!.Age);
    }

    [TestMethod]
    public async Task NonGenericContractStreams()
    {
        XmlTypeInfo typeInfo = TestXmlContext.Default.Person;

        using var stream = new MemoryStream();
        await XmlSerializer.SerializeAsync(stream, s_person, typeInfo);
        stream.Position = 0;
        var read = (Person?)await XmlSerializer.DeserializeAsync(stream, typeInfo);
        Assert.AreEqual("Ada", read!.Name);

        var pipe = new Pipe();
        await XmlSerializer.SerializeAsync(pipe.Writer, s_person, typeInfo);
        await pipe.Writer.CompleteAsync();
        read = (Person?)await XmlSerializer.DeserializeAsync(pipe.Reader, typeInfo);
        Assert.AreEqual(36, read!.Age);
    }

    [TestMethod]
    public void TypeAndContextUseTheContextsContract()
    {
        string xml = XmlSerializer.Serialize(s_person, typeof(Person), TestXmlContext.Default);
        Assert.AreEqual(XmlSerializer.Serialize(s_person, TestXmlContext.Default.Person), xml);

        var read = (Person?)XmlSerializer.Deserialize(xml, typeof(Person), TestXmlContext.Default);
        Assert.AreEqual("Ada", read!.Name);

        using var stream = new MemoryStream();
        XmlSerializer.Serialize(stream, s_person, typeof(Person), TestXmlContext.Default);
        stream.Position = 0;
        read = (Person?)XmlSerializer.Deserialize(stream, typeof(Person), TestXmlContext.Default);
        Assert.AreEqual(36, read!.Age);
    }

    [TestMethod]
    public void TypeTheContextDoesNotListThrows()
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => XmlSerializer.Serialize(new Order(), typeof(Order), CamelXmlContext.Default));
        Assert.Contains("Order", error.Message);
    }

    [TestMethod]
    public void ValueOfAnotherTypeThanTheContractThrows()
    {
        Assert.ThrowsExactly<ArgumentException>(() => XmlSerializer.Serialize("text", (XmlTypeInfo)TestXmlContext.Default.Person));
    }
}
