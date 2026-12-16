using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

/// <summary>
/// Differential tests against WCF itself (System.ServiceModel.Primitives): the contract descriptions of
/// <c>ContractDescription.GetContract</c> and the envelopes of <c>TypedMessageConverter</c> (XmlSerializer format) are the
/// expected results, never hand-written XML.
/// </summary>
[TestClass]
public class WcfDifferentialTests
{
    [ClassInitialize]
    public static void Initialize(TestContext context)
    {
#pragma warning disable IL2026
        SoapServiceContract.FromType(typeof(IMessagingHello));
        SoapServiceContract.FromType(typeof(IBankService));
        SoapServiceContract.FromType(typeof(IFaultingService));
#pragma warning restore IL2026
        _ = WcfTestContext.Default;
    }

    // ------------------------------------------------------------------ service contracts

    [TestMethod]
    [DataRow(typeof(IBankService))]
    [DataRow(typeof(IMessagingHello))]
    [DataRow(typeof(IFaultingService))]
    public void OperationsAndActionsMatchWcf(Type contractType)
    {
        ContractDescription wcf = ContractDescription.GetContract(contractType);
#pragma warning disable IL2026
        SoapServiceContract reflected = SoapServiceContract.FromType(contractType);
#pragma warning restore IL2026
        SoapServiceContract generated = contractType == typeof(IBankService) ? WcfTestContext.Default.IBankService
            : contractType == typeof(IFaultingService) ? WcfTestContext.Default.IFaultingService
            : WcfTestContext.Default.IMessagingHello;

        foreach (SoapServiceContract ours in new[] { reflected, generated })
        {
            Assert.AreEqual(wcf.Name, ours.Name);
            Assert.AreEqual(wcf.Namespace, ours.Namespace);
            CollectionAssert.AreEquivalent(wcf.Operations.Select(o => o.Name).ToArray(), ours.Operations.Select(o => o.Name).ToArray());
            foreach (OperationDescription operation in wcf.Operations)
            {
                SoapOperation mine = ours.FindOperation(operation.Name)!;
                Assert.IsNotNull(mine, operation.Name);
                Assert.AreEqual(operation.Messages[0].Action, mine.Action, $"{operation.Name}: Action");
                Assert.AreEqual(operation.IsOneWay, mine.IsOneWay, $"{operation.Name}: IsOneWay");
                string? replyAction = operation.Messages.Count > 1 ? operation.Messages[1].Action : null;
                Assert.AreEqual(replyAction, mine.ReplyAction, $"{operation.Name}: ReplyAction");

                Assert.HasCount(operation.Faults.Count, mine.Faults, $"{operation.Name}: Faults");
                foreach (FaultDescription fault in operation.Faults)
                {
                    SoapFaultContract? ourFault = mine.FindFault(fault.DetailType);
                    Assert.IsNotNull(ourFault, $"{operation.Name}: fault {fault.DetailType}");
                    Assert.AreEqual(fault.Action, ourFault.Action, $"{operation.Name}: fault {fault.DetailType} Action");
                    Assert.AreEqual(fault.Name, ourFault.Name, $"{operation.Name}: fault {fault.DetailType} Name");
                    Assert.AreEqual(fault.Namespace, ourFault.Namespace, $"{operation.Name}: fault {fault.DetailType} Namespace");
                }
            }
        }
    }

    // ------------------------------------------------------------------ message contracts (XmlSerializer format)

    public static IEnumerable<object[]> Messages()
    {
        yield return [new HelloGreetingMessage { Greeting = "Hello." }, "Microsoft.WCF.Documentation"];
        yield return [new HelloResponseMessage { Response = "Service received: Hello.", ExtraValues = "Served" }, "Microsoft.WCF.Documentation"];
        yield return [new BankingTransaction
        {
            operation = "Deposit",
            transactionDate = new DateTime(2026, 10, 11, 9, 30, 0),
            sourceAccount = new Account { Number = "A1" },
            amount = 25,
        }, "http://tempuri.org/"];
        yield return [new OrderedTransfer
        {
            sourceAccount = new Account { Number = "S" },
            targetAccount = new Account { Number = "T" },
            amount = 7,
            Audit = ["first", "second"],
        }, "http://tempuri.org/"];
        yield return [new PatientRecord { personID = 1, patientID = 2, patientName = "Ann", diagnosis = "ok" }, "http://tempuri.org/"];
        yield return [new BankingReceipt { Reference = "R1" }, "http://tempuri.org/"];
        yield return [new PrivatePartsMessage("t1", 3, "L"), "http://tempuri.org/"];
        yield return [new HeaderOrderMessage { A = "1", b = "2", C = "3", Body = "x" }, "http://tempuri.org/"];

        // dotnet-svcutil shapes: System.Xml.Serialization attributes on the parts.
        yield return [WcfSampleCaptureTests.FullRequest(), "http://tempuri.org/"];
        yield return [new SvcutilRequest(), "http://tempuri.org/"];
        yield return [new SvcutilUnwrapped { session = "s", lines = [1, 2], optional = null }, "http://tempuri.org/"];
        yield return [new SvcutilUnwrapped { lines = [], optional = 5 }, "http://tempuri.org/"];
        yield return [new PrecedenceSample { header = "h", day = new DateTime(2026, 10, 12), part = "p", other = "o" }, "http://tempuri.org/"];
        yield return [new PrecedenceSample { nilHeader = "n", optionalHeader = 4 }, "http://tempuri.org/"];
    }

    [TestMethod]
    [DynamicData(nameof(Messages))]
    public void MessageContractsMatchWcf(object message, string defaultNamespace)
    {
        Type type = message.GetType();
        TypedMessageConverter converter = TypedMessageConverter.Create(type, "urn:test", defaultNamespace, new XmlSerializerFormatAttribute());
        string wcf = WriteWcf(converter.ToMessage(message, MessageVersion.Soap11));
        string ours = SerializeMessage(message, type);

        Assert.AreEqual(Normalize(wcf), Normalize(ours), $"\nWCF: {wcf}\nXmlNext.Text.Xml: {ours}");

        // Each reads the other's envelope without loss.
        object fromOurs = converter.FromMessage(ReadWcf(ours));
        Assert.AreEqual(Normalize(wcf), Normalize(WriteWcf(converter.ToMessage(fromOurs, MessageVersion.Soap11))), "WCF reading XmlNext.Text.Xml's envelope");
        object fromWcf = DeserializeMessage(wcf, type);
        Assert.AreEqual(Normalize(ours), Normalize(SerializeMessage(fromWcf, type)), "XmlNext.Text.Xml reading WCF's envelope");
    }

    // SoapSerializer's message contract methods for a type known at run time (through the generic methods).
    private static string SerializeMessage(object message, Type type) =>
        (string)typeof(SoapSerializer).GetMethods()
            .Single(m => m.Name == nameof(SoapSerializer.SerializeMessage) && m.GetParameters() is [{ Name: "message" }, { ParameterType.Name: nameof(SoapSerializerOptions) }])
            .MakeGenericMethod(type).Invoke(null, [message, null])!;

    private static object DeserializeMessage(string xml, Type type) =>
        typeof(SoapSerializer).GetMethods()
            .Single(m => m.Name == nameof(SoapSerializer.DeserializeMessage) && m.GetParameters() is [{ ParameterType.Name: nameof(String) }, { ParameterType.Name: nameof(SoapSerializerOptions) }])
            .MakeGenericMethod(type).Invoke(null, [xml, null])!;

    private static string WriteWcf(Message message)
    {
        // Without WS-Addressing (MessageVersion.Soap11) WCF keeps the action in an internal header, which its HTTP transport
        // removes before sending (the action goes into the SOAPAction HTTP header): what is sent has no Action header.
        message.Headers.Action = null;

        var text = new StringBuilder();
        using (XmlWriter writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            message.WriteMessage(writer);
        }

        return text.ToString();
    }

    private static Message ReadWcf(string envelope) =>
        Message.CreateMessage(XmlReader.Create(new StringReader(envelope)), int.MaxValue, MessageVersion.Soap11);

    /// <summary>The infoset as text: prefixes, namespace declarations and insignificant whitespace do not matter.</summary>
    private static string Normalize(string xml)
    {
        XDocument document = XDocument.Parse(xml);
        foreach (XElement element in document.Descendants().ToList())
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        }

        return document.Root!.ToString(SaveOptions.DisableFormatting);
    }
}
