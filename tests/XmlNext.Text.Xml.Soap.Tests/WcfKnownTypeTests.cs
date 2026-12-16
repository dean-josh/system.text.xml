using System.Runtime.Serialization;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Dispatcher;
using XmlNext.Text.Xml.Serialization;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SX = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Tests;

// [ServiceKnownType]: derived types in place of the declared base classes, against WCF's own operation formatters.

[DataContract(Namespace = "urn:shapes")]
public class KtShape
{
    [DataMember]
    public string? Name { get; set; }
}

[DataContract(Namespace = "urn:shapes")]
public class KtCircle : KtShape
{
    [DataMember]
    public double Radius { get; set; }
}

[DataContract(Namespace = "urn:shapes")]
public class KtSquare : KtShape
{
    [DataMember]
    public double Side { get; set; }
}

[DataContract(Namespace = "urn:shapes")]
public class KtDrawing
{
    [DataMember]
    public List<KtShape>? Shapes { get; set; }
}

[ServiceContract(Namespace = "urn:kt")]
[ServiceKnownType(typeof(KtCircle))]
public interface IShapeService
{
    [OperationContract]
    KtShape? Echo(KtShape? shape);

    [OperationContract]
    [ServiceKnownType(typeof(KtSquare))]
    KtDrawing? Draw(KtDrawing? drawing);
}

[SoapServiceContract(Name = "IShapeService", Namespace = "urn:kt")]
[SoapDataContractFormat]
[SoapServiceKnownType(typeof(KtCircle))]
public interface INativeShapeService
{
    [SoapOperationContract]
    KtShape? Echo(KtShape? shape);

    [SoapOperationContract]
    [SoapServiceKnownType(typeof(KtSquare))]
    KtDrawing? Draw(KtDrawing? drawing);
}

[SX.XmlType(Namespace = "urn:ktx")]
public class XkShape
{
    public string? Name { get; set; }
}

[SX.XmlType(Namespace = "urn:ktx")]
public class XkCircle : XkShape
{
    public double Radius { get; set; }
}

[ServiceContract(Namespace = "urn:ktx")]
[XmlSerializerFormat]
[ServiceKnownType(typeof(XkCircle))]
public interface IXmlShapeService
{
    [OperationContract]
    XkShape? Echo(XkShape? shape);
}

[XmlSerializable(typeof(IShapeService))]
[XmlSerializable(typeof(INativeShapeService))]
[XmlSerializable(typeof(IXmlShapeService))]
internal partial class KnownTypeContext : XmlSerializerContext
{
}

[TestClass]
public class WcfKnownTypeTests
{
#pragma warning disable IL2026, IL3050
    private static SoapOperation Reflected(Type contract, string name) => SoapServiceContract.FromType(contract).FindOperation(name)!;
#pragma warning restore IL2026, IL3050

    private static KtDrawing Drawing() => new()
    {
        Shapes = [new KtCircle { Name = "c", Radius = 2 }, new KtSquare { Name = "s", Side = 3 }, new KtShape { Name = "plain" }],
    };

    [TestMethod]
    public void KnownTypesComeFromTheContractAndTheOperation()
    {
        SoapServiceContract[] contracts =
        [
#pragma warning disable IL2026, IL3050
            SoapServiceContract.FromType(typeof(IShapeService)),
            SoapServiceContract.FromType(typeof(INativeShapeService)),
#pragma warning restore IL2026, IL3050
            KnownTypeContext.Default.IShapeService,
            KnownTypeContext.Default.INativeShapeService,
        ];
        foreach (SoapServiceContract contract in contracts)
        {
            Assert.AreSequenceEqual(new[] { typeof(KtCircle) }, contract.FindOperation("Echo")!.KnownTypes.ToArray(), contract.Name);
            Assert.AreSequenceEqual(new[] { typeof(KtCircle), typeof(KtSquare) }, contract.FindOperation("Draw")!.KnownTypes.ToArray(), contract.Name);
        }

        // Each operation's own: Echo does not know squares.
        var shape = SoapSerializer.GetContentOptions(Reflected(typeof(IShapeService), "Echo")).GetTypeInfo(typeof(KtShape));
        Assert.AreSequenceEqual(new[] { typeof(KtCircle) }, shape.PolymorphismOptions!.DerivedTypes.Select(d => d.DerivedType).ToArray());
        var drawShape = SoapSerializer.GetContentOptions(Reflected(typeof(IShapeService), "Draw")).GetTypeInfo(typeof(KtShape));
        Assert.HasCount(2, drawShape.PolymorphismOptions!.DerivedTypes);
    }

    public static IEnumerable<object?[]> Calls()
    {
        yield return ["Echo", new KtCircle { Name = "c", Radius = 1.5 }];
        yield return ["Echo", new KtShape { Name = "base" }];
        yield return ["Draw", Drawing()];
    }

    [TestMethod]
    [DynamicData(nameof(Calls))]
    public void DataContractMessagesMatchWcf(string name, object value)
    {
        object formatter = WcfDataContractTests.WcfFormatter(name, typeof(IShapeService));
        SoapOperation operation = Reflected(typeof(IShapeService), name);
        object?[] parameters = [value];

        string wcfRequest = WcfOperationTests.Write(((IClientMessageFormatter)formatter).SerializeRequest(MessageVersion.Soap11, parameters));
        string ourRequest = SoapSerializer.SerializeRequest(operation, parameters);
        Assert.AreEqual(Normalize(wcfRequest), Normalize(ourRequest), $"\nWCF: {wcfRequest}\nXmlNext.Text.Xml: {ourRequest}");
        Assert.AreEqual(ourRequest, SoapSerializer.SerializeRequest(KnownTypeContext.Default.IShapeService.FindOperation(name)!, parameters), "generated");
        Assert.AreEqual(ourRequest, SoapSerializer.SerializeRequest(Reflected(typeof(INativeShapeService), name), parameters), "native");
        Assert.AreEqual(ourRequest, SoapSerializer.SerializeRequest(KnownTypeContext.Default.INativeShapeService.FindOperation(name)!, parameters), "native generated");

        // Each reads the other's, with the derived types: written again, the same envelope.
        object?[] wcfRead = new object?[1];
        WcfOperationTests.InvokeDispatch(formatter, "DeserializeRequest", WcfOperationTests.Read(ourRequest), wcfRead);
        Assert.AreEqual(value.GetType(), wcfRead[0]!.GetType());
        Assert.AreEqual(ourRequest, SoapSerializer.SerializeRequest(operation, wcfRead), "WCF reading XmlNext.Text.Xml's request");
        object?[] ourRead = SoapSerializer.DeserializeRequest(operation, wcfRequest);
        Assert.AreEqual(value.GetType(), ourRead[0]!.GetType());
        Assert.AreEqual(ourRequest, SoapSerializer.SerializeRequest(operation, ourRead), "XmlNext.Text.Xml reading WCF's request");

        string wcfReply = WcfOperationTests.Write((Message)WcfOperationTests.InvokeDispatch(formatter, "SerializeReply", MessageVersion.Soap11, Array.Empty<object>(), value)!);
        string ourReply = SoapSerializer.SerializeReply(operation, value, parameters);
        Assert.AreEqual(Normalize(wcfReply), Normalize(ourReply), $"\nWCF: {wcfReply}\nXmlNext.Text.Xml: {ourReply}");
        object? replyRead = SoapSerializer.DeserializeReply(operation, wcfReply, new object?[1]);
        Assert.AreEqual(ourReply, SoapSerializer.SerializeReply(operation, replyRead, parameters), "XmlNext.Text.Xml reading WCF's reply");
        object? wcfReplyRead = ((IClientMessageFormatter)formatter).DeserializeReply(WcfOperationTests.Read(ourReply), Array.Empty<object>());
        Assert.AreEqual(ourReply, SoapSerializer.SerializeReply(operation, wcfReplyRead, parameters), "WCF reading XmlNext.Text.Xml's reply");
    }

    [TestMethod]
    public void XmlSerializerMessagesMatchWcf()
    {
        object formatter = WcfOperationTests.WcfFormatter(typeof(IXmlShapeService), "Echo");
        foreach (SoapOperation operation in new[] { Reflected(typeof(IXmlShapeService), "Echo"), KnownTypeContext.Default.IXmlShapeService.FindOperation("Echo")! })
        {
            object?[] parameters = [new XkCircle { Name = "c", Radius = 1.5 }];
            string wcf = WcfOperationTests.Write(((IClientMessageFormatter)formatter).SerializeRequest(MessageVersion.Soap11, parameters));
            string ours = SoapSerializer.SerializeRequest(operation, parameters);
            Assert.AreEqual(Normalize(wcf), Normalize(ours), $"\nWCF: {wcf}\nXmlNext.Text.Xml: {ours}");

            object?[] read = SoapSerializer.DeserializeRequest(operation, wcf);
            Assert.IsInstanceOfType<XkCircle>(read[0]);
            object?[] wcfRead = new object?[1];
            WcfOperationTests.InvokeDispatch(formatter, "DeserializeRequest", WcfOperationTests.Read(ours), wcfRead);
            Assert.IsInstanceOfType<XkCircle>(wcfRead[0]);
        }
    }

    /// <summary>The infoset as text: namespace declarations and prefixes do not matter (xsi:type values are resolved).</summary>
    private static string Normalize(string xml)
    {
        XDocument document = XDocument.Parse(xml);
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        List<XElement> elements = document.Descendants().ToList();
        foreach (XElement element in elements)
        {
            if (element.Attribute(xsi + "type") is { } type)
            {
                string value = type.Value;
                int colon = value.IndexOf(':');
                XNamespace ns = colon < 0 ? element.GetDefaultNamespace() : element.GetNamespaceOfPrefix(value.Substring(0, colon)) ?? XNamespace.None;
                type.Value = "{" + ns.NamespaceName + "}" + value.Substring(colon + 1);
            }
        }

        foreach (XElement element in elements)
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        }

        return document.Root!.ToString(SaveOptions.DisableFormatting);
    }
}
