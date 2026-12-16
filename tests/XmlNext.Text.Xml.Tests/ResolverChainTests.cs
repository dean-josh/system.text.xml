using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Covers <see cref="XmlTypeInfoResolver"/> and <see cref="XmlSerializerOptions.TypeInfoResolverChain"/>.</summary>
[TestClass]
public class ResolverChainTests
{
    /// <summary>Handles only <typeparamref name="T"/>, renaming its root element.</summary>
    private sealed class RenamingResolver<T>(string elementName) : IXmlTypeInfoResolver
    {
        public XmlTypeInfo? GetTypeInfo(Type type, XmlSerializerOptions options)
        {
            if (type != typeof(T))
            {
                return null;
            }

            XmlTypeInfo typeInfo = new DefaultXmlTypeInfoResolver().GetTypeInfo(type, options);
            typeInfo.ElementName = elementName;
            return typeInfo;
        }
    }

    [TestMethod]
    public void CombineUsesTheFirstResolverThatReturnsAContract()
    {
        var options = new XmlSerializerOptions
        {
            TypeInfoResolver = XmlTypeInfoResolver.Combine(
                new RenamingResolver<Person>("Human"),
                null,
                new RenamingResolver<Person>("Ignored"),
                new DefaultXmlTypeInfoResolver()),
        };

        Assert.AreEqual("<Human><Name>a</Name><Age>1</Age></Human>", XmlSerializer.Serialize(new Person { Name = "a", Age = 1 }, options));
        Assert.StartsWith("<Order", XmlSerializer.Serialize(new Order(), options));
    }

    [TestMethod]
    public void ACombinedResolverWithoutAContractFails()
    {
        var options = new XmlSerializerOptions { TypeInfoResolver = XmlTypeInfoResolver.Combine(new RenamingResolver<Person>("Human")) };
        Assert.ThrowsExactly<NotSupportedException>(() => XmlSerializer.Serialize(new Order(), options));
    }

    [TestMethod]
    public void WithAddedModifierRunsModifiersInOrder()
    {
        IXmlTypeInfoResolver resolver = new DefaultXmlTypeInfoResolver()
            .WithAddedModifier(t => t.ElementName = t.Type == typeof(Person) ? "First" : t.ElementName)
            .WithAddedModifier(t => t.ElementName = t.Type == typeof(Person) ? t.ElementName + "Second" : t.ElementName);

        string xml = XmlSerializer.Serialize(new Person { Name = "a" }, new XmlSerializerOptions { TypeInfoResolver = resolver });
        Assert.StartsWith("<FirstSecond>", xml);
    }

    [TestMethod]
    public void ChainAndResolverStayInSync()
    {
        var options = new XmlSerializerOptions();
        Assert.IsEmpty(options.TypeInfoResolverChain);

        var renaming = new RenamingResolver<Person>("Human");
        var fallback = new DefaultXmlTypeInfoResolver();
        options.TypeInfoResolver = XmlTypeInfoResolver.Combine(renaming, fallback);
        Assert.AreSequenceEqual<IXmlTypeInfoResolver>([renaming, fallback], [.. options.TypeInfoResolverChain]);

        options.TypeInfoResolverChain.RemoveAt(0);
        Assert.IsNotNull(options.TypeInfoResolver);
        options.TypeInfoResolverChain.Insert(0, new RenamingResolver<Person>("Mensch"));
        Assert.StartsWith("<Mensch>", XmlSerializer.Serialize(new Person(), options));

        // Used options are read-only, including the chain.
        Assert.ThrowsExactly<InvalidOperationException>(() => options.TypeInfoResolverChain.Clear());
    }

    [TestMethod]
    public void ClearingTheChainRestoresTheDefaultResolver()
    {
        var options = new XmlSerializerOptions();
        options.TypeInfoResolverChain.Add(new RenamingResolver<Person>("Human"));
        options.TypeInfoResolverChain.Clear();

        Assert.IsNull(options.TypeInfoResolver);
        Assert.StartsWith("<Person>", XmlSerializer.Serialize(new Person(), options));
    }

    [TestMethod]
    public void CopiedOptionsDoNotShareTheChain()
    {
        var options = new XmlSerializerOptions();
        options.TypeInfoResolverChain.Add(new RenamingResolver<Person>("Human"));
        options.TypeInfoResolverChain.Add(new DefaultXmlTypeInfoResolver());

        var copy = new XmlSerializerOptions(options);
        options.TypeInfoResolverChain.RemoveAt(0);

        Assert.HasCount(2, copy.TypeInfoResolverChain);
        Assert.StartsWith("<Human>", XmlSerializer.Serialize(new Person(), copy));
    }
}
