using XmlNext.Text.Xml.Serialization.Metadata;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

/// <summary>WCF message contracts and service contracts (System.ServiceModel attributes), by reflection and from a generated context.</summary>
[TestClass]
public class WcfContractTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Start = $"""<soap:Envelope xmlns:soap="{Soap11}">""";

    [ClassInitialize]
    public static void Initialize(TestContext context)
    {
        // As in WCF, a message contract's parts default to the namespace of the service contract that uses it: the
        // contracts are described before their messages are first serialized (a generated context does it when created).
#pragma warning disable IL2026 // reflection is the point of the reflection tests
        SoapServiceContract.FromType(typeof(IMessagingHello));
        SoapServiceContract.FromType(typeof(IBankService));
#pragma warning restore IL2026
        _ = WcfTestContext.Default;
    }

    /// <summary>Serializes with reflection, then with the generated contract.</summary>
    private static string[] SerializeBoth<T>(T message, XmlTypeInfo<T> generated) =>
        [SoapSerializer.SerializeMessage(message), SoapSerializer.SerializeMessage(message, generated)];

    private static T[] DeserializeBoth<T>(string xml, XmlTypeInfo<T> generated) =>
        [SoapSerializer.DeserializeMessage<T>(xml), SoapSerializer.DeserializeMessage(xml, generated)];

    // ------------------------------------------------------------------ message contracts

    [TestMethod]
    public void WrappedBodyIsInTheServiceNamespace()
    {
        // The request of the WCF documentation's MessageContractAttribute example.
        var request = new HelloGreetingMessage { Greeting = "Hello." };
        foreach (string xml in SerializeBoth(request, WcfTestContext.Default.HelloGreetingMessage))
        {
            Assert.AreEqual(
                Start + """<soap:Body><HelloGreetingMessage xmlns="Microsoft.WCF.Documentation"><Salutations xmlns="http://www.examples.com">Hello.</Salutations></HelloGreetingMessage></soap:Body></soap:Envelope>""",
                xml);

            foreach (HelloGreetingMessage back in DeserializeBoth(xml, WcfTestContext.Default.HelloGreetingMessage))
            {
                Assert.AreEqual("Hello.", back.Greeting);
            }
        }
    }

    [TestMethod]
    public void HeadersHaveTheirSoapAttributes()
    {
        var response = new HelloResponseMessage { Response = "Service received: Hello.", ExtraValues = "Served" };
        foreach (string xml in SerializeBoth(response, WcfTestContext.Default.HelloResponseMessage))
        {
            Assert.AreEqual(
                Start + """<soap:Header><OutOfBandData xmlns="http://www.examples.com" soap:mustUnderstand="1">Served</OutOfBandData></soap:Header>""" +
                """<soap:Body><HelloResponseMessage xmlns="Microsoft.WCF.Documentation"><ResponseToGreeting xmlns="http://www.examples.com">Service received: Hello.</ResponseToGreeting></HelloResponseMessage></soap:Body></soap:Envelope>""",
                xml);

            foreach (HelloResponseMessage back in DeserializeBoth(xml, WcfTestContext.Default.HelloResponseMessage))
            {
                Assert.AreEqual("Served", back.ExtraValues);
                Assert.AreEqual("Service received: Hello.", back.Response);
            }
        }
    }

    [TestMethod]
    public void MembersAreNamedAfterThemselvesAndPartsSortedByName()
    {
        var transaction = new BankingTransaction
        {
            operation = "Deposit",
            transactionDate = new DateTime(2026, 10, 11, 9, 30, 0),
            sourceAccount = new Account { Number = "A1" },
            amount = 25,
            Note = "not sent",
        };

        foreach (string xml in SerializeBoth(transaction, WcfTestContext.Default.BankingTransaction))
        {
            Assert.Contains("""<soap:Header><operation xmlns="http://tempuri.org/">Deposit</operation><transactionDate xmlns="http://tempuri.org/">""", xml);

            // amount, sourceAccount, targetAccount (null: not written); Note is not part of the message.
            Assert.Contains("""<soap:Body><BankingTransaction xmlns="http://tempuri.org/"><amount>25</amount><sourceAccount>""", xml);
            Assert.DoesNotContain("targetAccount", xml);
            Assert.DoesNotContain("Note", xml);

            foreach (BankingTransaction back in DeserializeBoth(xml, WcfTestContext.Default.BankingTransaction))
            {
                Assert.AreEqual("Deposit", back.operation);
                Assert.AreEqual(transaction.transactionDate, back.transactionDate);
                Assert.AreEqual("A1", back.sourceAccount!.Number);
                Assert.IsNull(back.targetAccount);
                Assert.AreEqual(25, back.amount);
                Assert.IsNull(back.Note);
            }
        }
    }

    [TestMethod]
    public void UnwrappedPartsFollowTheirOrderAndHeaderArraysRepeat()
    {
        var transfer = new OrderedTransfer
        {
            sourceAccount = new Account { Number = "S" },
            targetAccount = new Account { Number = "T" },
            amount = 7,
            Audit = ["first", null!, "second"],
        };

        foreach (string xml in SerializeBoth(transfer, WcfTestContext.Default.OrderedTransfer))
        {
            Assert.Contains("""<soap:Header><Audit xmlns="urn:audit">first</Audit><Audit xmlns="urn:audit">second</Audit></soap:Header>""", xml);
            int source = xml.IndexOf("<sourceAccount", StringComparison.Ordinal);
            int target = xml.IndexOf("<targetAccount", StringComparison.Ordinal);
            int amount = xml.IndexOf("""<amount xmlns="http://tempuri.org/">7</amount>""", StringComparison.Ordinal);
            Assert.IsTrue(source > 0 && source < target && target < amount, xml);
            Assert.Contains("<soap:Body><sourceAccount", xml); // no wrapper

            foreach (OrderedTransfer back in DeserializeBoth(xml, WcfTestContext.Default.OrderedTransfer))
            {
                Assert.AreEqual("S", back.sourceAccount!.Number);
                Assert.AreEqual("T", back.targetAccount!.Number);
                Assert.AreEqual(7, back.amount);
                CollectionAssert.AreEqual(new[] { "first", "second" }, back.Audit);
            }
        }
    }

    [TestMethod]
    public void BaseAndDerivedPartsAreSortedTogether()
    {
        var record = new PatientRecord { personID = 1, patientID = 2, patientName = "Ann", diagnosis = "ok" };
        foreach (string xml in SerializeBoth(record, WcfTestContext.Default.PatientRecord))
        {
            // diagnosis before patientName (alphabetical), wherever they are declared.
            Assert.Contains("""<PatientRecord xmlns="http://tempuri.org/"><diagnosis>ok</diagnosis><patientName>Ann</patientName></PatientRecord>""", xml);

            foreach (PatientRecord back in DeserializeBoth(xml, WcfTestContext.Default.PatientRecord))
            {
                Assert.AreEqual(1, back.personID);
                Assert.AreEqual(2, back.patientID);
                Assert.AreEqual("Ann", back.patientName);
                Assert.AreEqual("ok", back.diagnosis);
            }
        }
    }

    [TestMethod]
    public void DuplicateHeaderNamesAreRejectedAsInWcf()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => SoapSerializer.SerializeMessage(new DuplicateHeaderRecord()));
    }

    [TestMethod]
    public void OwnAttributesGiveTheSameLayout()
    {
        var message = new OwnOrderMessage { Session = "s1", Quantity = 3, Note = "n", Tags = ["a", "b"], NotPart = "x" };
        foreach (string xml in SerializeBoth(message, WcfTestContext.Default.OwnOrderMessage))
        {
            Assert.AreEqual(
                Start + """<soap:Header><Session xmlns="urn:h">s1</Session><Tag xmlns="urn:h">a</Tag><Tag xmlns="urn:h">b</Tag></soap:Header>""" +
                """<soap:Body><Order xmlns="urn:orders"><Quantity xmlns="http://tempuri.org/">3</Quantity><Note>n</Note></Order></soap:Body></soap:Envelope>""",
                xml);

            foreach (OwnOrderMessage back in DeserializeBoth(xml, WcfTestContext.Default.OwnOrderMessage))
            {
                Assert.AreEqual("s1", back.Session);
                Assert.AreEqual(3, back.Quantity);
                Assert.AreEqual("n", back.Note);
                CollectionAssert.AreEqual(new[] { "a", "b" }, back.Tags);
                Assert.IsNull(back.NotPart);
            }
        }
    }

    [TestMethod]
    public void UnknownPartsAreIgnoredAndTheWrapperIsChecked()
    {
        string xml = Start + """<soap:Body><HelloGreetingMessage xmlns="Microsoft.WCF.Documentation"><Extra>1</Extra><Salutations xmlns="http://www.examples.com">Hi</Salutations></HelloGreetingMessage></soap:Body></soap:Envelope>""";
        foreach (HelloGreetingMessage back in DeserializeBoth(xml, WcfTestContext.Default.HelloGreetingMessage))
        {
            Assert.AreEqual("Hi", back.Greeting);
        }

        string wrongWrapper = xml.Replace("HelloGreetingMessage", "Other");
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.DeserializeMessage<HelloGreetingMessage>(wrongWrapper));
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.DeserializeMessage(wrongWrapper, WcfTestContext.Default.HelloGreetingMessage));
    }

    // ------------------------------------------------------------------ service contracts

    [TestMethod]
    public void ServiceContractsListTheirOperationsAndActions()
    {
#pragma warning disable IL2026
        SoapServiceContract reflected = SoapServiceContract.FromType(typeof(IBankService));
#pragma warning restore IL2026
        foreach (SoapServiceContract contract in new[] { reflected, WcfTestContext.Default.IBankService })
        {
            Assert.AreEqual("IBankService", contract.Name);
            Assert.AreEqual("http://tempuri.org/", contract.Namespace);
            CollectionAssert.AreEqual(new[] { "Transfer", "Audit", "GetBalance", "Ping", "Admit" }, contract.Operations.Select(o => o.Name).ToArray());

            SoapOperation transfer = contract.FindOperation("Transfer")!;
            Assert.AreEqual("http://tempuri.org/IBankService/Transfer", transfer.Action);
            Assert.AreEqual("http://tempuri.org/IBankService/TransferResponse", transfer.ReplyAction);
            Assert.AreEqual(typeof(BankingTransaction), transfer.RequestType);
            Assert.AreEqual(typeof(BankingReceipt), transfer.ResponseType);
            Assert.AreSame(contract, transfer.Contract);
            Assert.AreSame(transfer, contract.FindOperationByAction("http://tempuri.org/IBankService/Transfer"));

            SoapOperation audit = contract.FindOperation("Audit")!;
            Assert.IsTrue(audit.IsOneWay);
            Assert.IsNull(audit.ReplyAction);
            Assert.AreEqual(SoapOperationStyle.Rpc, audit.Style);
            Assert.IsTrue(audit.IsXmlSerializerFormat);
            CollectionAssert.AreEqual(new[] { typeof(string) }, audit.ParameterTypes.ToArray());
            Assert.IsNull(audit.RequestType);

            SoapOperation balance = contract.FindOperation("GetBalance")!;
            Assert.AreEqual("GetBalanceAsync", balance.MethodName);
            Assert.AreEqual(typeof(decimal), balance.ReturnType);
            Assert.IsNull(balance.ResponseType);
            Assert.AreEqual("http://tempuri.org/IBankService/GetBalanceResponse", balance.ReplyAction);

            SoapOperation ping = contract.FindOperation("Ping")!;
            Assert.IsNull(ping.ReturnType);
            Assert.IsFalse(ping.IsOneWay);

            Assert.IsNull(contract.FindOperation("Helper"));
        }

        SoapServiceContract hello = WcfTestContext.Default.IMessagingHello;
        Assert.AreEqual("Microsoft.WCF.Documentation", hello.Namespace);
        Assert.AreEqual("http://GreetingMessage/Action", hello.Operations[0].Action);
        Assert.AreEqual("http://HelloResponseMessage/Action", hello.Operations[0].ReplyAction);
    }

    [TestMethod]
    public void TheActionsGoIntoTheAddressingHeaders()
    {
        SoapOperation hello = WcfTestContext.Default.IMessagingHello.Operations[0];
        var envelope = new SoapEnvelope<GetQuote> { Body = new GetQuote { Symbol = "x" } };
        Addressing.WsAddressingHeaders request = Addressing.WsAddressingHeaders.CreateRequest(hello);
        request.ApplyTo(envelope.Headers);
        Assert.Contains(">http://GreetingMessage/Action</", SoapSerializer.Serialize(envelope));
        Assert.IsNotNull(request.ReplyTo);
        Assert.AreEqual("http://HelloResponseMessage/Action", request.CreateReply(hello).Action);

        SoapOperation audit = WcfTestContext.Default.IBankService.FindOperation("Audit")!;
        Assert.IsNull(Addressing.WsAddressingHeaders.CreateRequest(audit).ReplyTo);
        Assert.ThrowsExactly<InvalidOperationException>(() => request.CreateReply(audit));
    }

    [TestMethod]
    public void SvcutilPartsAreTheSameFromAGeneratedContext()
    {
        // System.Xml.Serialization attributes on parts (see WcfDifferentialTests for WCF's own output).
        string[] request = SerializeBoth(WcfSampleCaptureTests.FullRequest(), WcfTestContext.Default.SvcutilRequest);
        Assert.AreEqual(request[0], request[1]);
        Assert.Contains("<item-id>I1</item-id><Codes><code>c1</code><code>c2</code></Codes>", request[0]);
        Assert.Contains("<day>2026-10-12</day>", request[0]);
        Assert.Contains("<tag>t1</tag><tag>t2</tag>", request[0]);
        Assert.DoesNotContain("absent", request[0]);
        foreach (SvcutilRequest back in DeserializeBoth(request[0], WcfTestContext.Default.SvcutilRequest))
        {
            Assert.AreEqual("I1", back.id);
            CollectionAssert.AreEqual(new[] { "c1", "c2" }, back.codes);
            CollectionAssert.AreEqual(new[] { "t1", "t2" }, back.tags);
            Assert.AreEqual(new DateTime(2026, 10, 12), back.day);
            Assert.AreEqual(2, back.count);
            Assert.IsNull(back.missing);
            Assert.AreEqual("a", back.Alpha);
        }

        var unwrapped = new SvcutilUnwrapped { session = "s", lines = [1, 2], optional = null };
        string[] both = SerializeBoth(unwrapped, WcfTestContext.Default.SvcutilUnwrapped);
        Assert.AreEqual(both[0], both[1]);
        Assert.Contains("nil=\"true\"", both[0]);
        foreach (SvcutilUnwrapped back in DeserializeBoth(both[0], WcfTestContext.Default.SvcutilUnwrapped))
        {
            CollectionAssert.AreEqual(new[] { 1, 2 }, back.lines);
            Assert.IsNull(back.optional);
            Assert.AreEqual("s", back.session);
        }
    }

    [TestMethod]
    public void HeaderElementNameMustMatch()
    {
        // WCF: "Header name mismatch in member header of type ... The header name found in the description is H1. The
        // element name deduced by the formatter is HeaderElement."
        InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => SoapSerializer.SerializeMessage(new MismatchedHeaderName()));
        Assert.Contains("Header name mismatch", error.Message);
    }

    [TestMethod]
    public void HeadersAreSortedByNamespaceThenName()
    {
        string[] both = SerializeBoth(new HeaderOrderMessage { A = "1", b = "2", C = "3" }, WcfTestContext.Default.HeaderOrderMessage);
        Assert.AreEqual(both[0], both[1]);
        Assert.Contains("<soap:Header><C xmlns=\"urn:a\">3</C><b xmlns=\"urn:a\">2</b><A xmlns=\"urn:z\">1</A></soap:Header>", both[0]);
    }

    [TestMethod]
    public void AWildcardReplyActionWritesNoAction()
    {
        SoapOperation legacy = WcfTestContext.Default.IFaultingService.FindOperation("Legacy")!;
        Assert.AreEqual("*", legacy.ReplyAction);
        Addressing.WsAddressingHeaders reply = Addressing.WsAddressingHeaders.CreateRequest(legacy).CreateReply(legacy);
        Assert.IsNull(reply.Action);

        var envelope = new SoapEnvelope<GetQuote> { Body = new GetQuote { Symbol = "x" } };
        reply.ApplyTo(envelope.Headers);
        string xml = SoapSerializer.Serialize(envelope);
        Assert.DoesNotContain(":Action", xml);
        Assert.Contains("RelatesTo", xml);
    }

    [TestMethod]
    public void ASynchronousMethodAndItsTaskTwinAreOneOperation()
    {
#pragma warning disable IL2026
        foreach (SoapServiceContract contract in new[] { SoapServiceContract.FromType(typeof(IFaultingService)), WcfTestContext.Default.IFaultingService })
#pragma warning restore IL2026
        {
            CollectionAssert.AreEqual(new[] { "Withdraw", "Legacy", "Notify" }, contract.Operations.Select(o => o.Name).ToArray());
            SoapOperation withdraw = contract.FindOperation("Withdraw")!;
            Assert.AreEqual("Withdraw", withdraw.MethodName);
            Assert.AreEqual("urn:IFaultingService/Withdraw", withdraw.Action);
            Assert.AreEqual(typeof(string), withdraw.ReturnType);
        }
    }

    [TestMethod]
    public void NonContractsAreRejected()
    {
#pragma warning disable IL2026
        Assert.ThrowsExactly<ArgumentException>(() => SoapServiceContract.FromType(typeof(IDisposable)));
#pragma warning restore IL2026
    }
}
