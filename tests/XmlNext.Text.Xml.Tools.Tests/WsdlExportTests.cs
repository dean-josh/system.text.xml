using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Soap;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

[XmlRoot(Namespace = "urn:calc")]
public class ExportedDivision
{
    public int Dividend { get; set; }

    public int Divisor { get; set; }
}

public class ExportedQuotient
{
    public int Value { get; set; }

    public int Remainder { get; set; }
}

[XmlRoot(Namespace = "urn:calc")]
public class ExportedDivideByZero
{
    public int Dividend { get; set; }
}

[SoapMessageContract]
public class ExportedTaggedRequest
{
    [SoapHeader(Namespace = "urn:calc")]
    public string? Tag { get; set; }

    [SoapBody]
    public int[]? Values { get; set; }
}

[SoapMessageContract]
public class ExportedTaggedReply
{
    [SoapBody]
    public int Sum { get; set; }
}

[SoapServiceContract(Name = "ICalc", Namespace = "urn:calc")]
public interface IExportedCalc
{
    [SoapOperationContract]
    int Add(int a, int b);

    [SoapOperationContract]
    [SoapFaultContract(typeof(ExportedDivideByZero))]
    ExportedQuotient Divide(ExportedDivision division);

    [SoapOperationContract(Style = SoapOperationStyle.Rpc)]
    string Echo(string text, int times);

    [SoapOperationContract]
    ExportedTaggedReply Sum(ExportedTaggedRequest request);

    [SoapOperationContract(IsOneWay = true)]
    void Ping(string from);
}

/// <summary>
/// WSDL exported from a service contract (<see cref="SoapWsdlExporter"/>, what <c>?wsdl</c> publishes) and imported back by
/// dotnet xmlgen: the generated contract has the same operations and actions, and its messages are the same on the wire.
/// </summary>
[TestClass]
public class WsdlExportTests
{
    [TestMethod]
    public void AnExportedWsdlImportsBackToTheSameMessages()
    {
        SoapServiceContract original = SoapServiceContract.FromType(typeof(IExportedCalc));
        string wsdl = SoapWsdlExporter.GetWsdl(original, new SoapWsdlExportOptions { Address = "http://localhost/calc.svc" }).OuterXml;

        GeneratedCode code = GeneratedCode.From(null, sourceGenerator: false, ("calc.wsdl", wsdl, true));
        Type contractType = code.Assembly.GetTypes().Single(t => t.IsInterface);
        Assert.AreEqual("ICalc", contractType.Name);
        SoapServiceContract generated = SoapServiceContract.FromType(contractType);
        Assert.AreEqual(original.Namespace, generated.Namespace);

        var calls = new Dictionary<string, (object?[] Parameters, object? Result)>
        {
            ["Add"] = (new object?[] { 2, 3 }, 5),
            ["Divide"] = (new object?[] { new ExportedDivision { Dividend = 7, Divisor = 2 } }, new ExportedQuotient { Value = 3, Remainder = 1 }),
            ["Echo"] = (new object?[] { "hi", 2 }, "hihi"),
            ["Sum"] = (new object?[] { new ExportedTaggedRequest { Tag = "t1", Values = [1, 2] } }, new ExportedTaggedReply { Sum = 3 }),
            ["Ping"] = (new object?[] { "me" }, null),
        };
        CollectionAssert.AreEquivalent(calls.Keys.ToArray(), generated.Operations.Select(o => o.Name).ToArray(), code.Code);
        foreach (SoapOperation operation in original.Operations)
        {
            SoapOperation imported = generated.FindOperation(operation.Name)!;
            string what = $"{operation.Name}\n{wsdl}\n{code.Code}";
            Assert.AreEqual(operation.Action, imported.Action, what);
            Assert.AreEqual(operation.IsOneWay, imported.IsOneWay, what);
            Assert.HasCount(operation.Faults.Count, imported.Faults, what);
            for (int i = 0; i < operation.Faults.Count; i++)
            {
                Assert.AreEqual(operation.Faults[i].Action, imported.Faults[i].Action, what);
            }

            (object?[] parameters, object? result) = calls[operation.Name];
            string request = SoapSerializer.SerializeRequest(operation, parameters);
            object?[] read = SoapSerializer.DeserializeRequest(imported, request);
            GeneratedCode.AssertEquivalent(request, SoapSerializer.SerializeRequest(imported, read));
            if (!operation.IsOneWay)
            {
                Assert.AreEqual(operation.ReplyAction, imported.ReplyAction, what);
                string reply = SoapSerializer.SerializeReply(operation, result, parameters);
                object? replyMessage = SoapSerializer.DeserializeReply(imported, reply);
                GeneratedCode.AssertEquivalent(reply, SoapSerializer.SerializeReply(imported, replyMessage));
            }
        }
    }

    [TestMethod]
    public void TheWsdlDescribesTheChosenBindings()
    {
        SoapServiceContract contract = SoapServiceContract.FromType(typeof(IExportedCalc));
        System.Xml.XmlDocument wsdl = SoapWsdlExporter.GetWsdl(contract, new SoapWsdlExportOptions { Versions = [SoapVersion.Soap12], UsingAddressing = true });

        var names = new System.Xml.XmlNamespaceManager(wsdl.NameTable);
        names.AddNamespace("wsdl", "http://schemas.xmlsoap.org/wsdl/");
        names.AddNamespace("soap12", "http://schemas.xmlsoap.org/wsdl/soap12/");
        names.AddNamespace("wsaw", "http://www.w3.org/2006/05/addressing/wsdl");
        Assert.AreEqual(1, wsdl.SelectNodes("/wsdl:definitions/wsdl:binding", names)!.Count);
        Assert.IsNotNull(wsdl.SelectSingleNode("/wsdl:definitions/wsdl:binding/soap12:binding", names));
        Assert.IsNotNull(wsdl.SelectSingleNode("/wsdl:definitions/wsdl:binding/wsaw:UsingAddressing", names));
        Assert.IsNull(wsdl.SelectSingleNode("/wsdl:definitions/wsdl:service", names), "no address: no service");

        // The header of a message contract is a soap:header part of its message.
        var header = (System.Xml.XmlElement?)wsdl.SelectSingleNode("//wsdl:binding/wsdl:operation[@name='Sum']/wsdl:input/soap12:header", names);
        Assert.IsNotNull(header);
        Assert.AreEqual("Tag", header.GetAttribute("part"));
    }
}
