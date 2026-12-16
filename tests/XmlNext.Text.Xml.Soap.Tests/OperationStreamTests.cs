using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

/// <summary>
/// Operation messages over streams with the caller's header blocks (as a SOAP client and service send them), and faults an
/// operation declares read as <see cref="SoapFaultException{TDetail}"/>.
/// </summary>
[TestClass]
public class OperationStreamTests
{
#pragma warning disable IL2026, IL3050 // reflection on test contracts
    private static SoapServiceContract Reflected => SoapServiceContract.FromType(typeof(INativeFaultingService));
#pragma warning restore IL2026, IL3050

    private static SoapServiceContract Generated => NativeContractContext.Default.INativeFaultingService;

    public static IEnumerable<object[]> Contracts() => [["reflection"], ["generated"]];

    private static SoapOperation Withdraw(string source) =>
        (source == "generated" ? Generated : Reflected).FindOperation("Withdraw")!;

    private static SoapSerializerOptions KnownAuth()
    {
        var options = new SoapSerializerOptions();
        options.KnownHeaders.Add<AuthHeader>();
        return options;
    }

    [TestMethod]
    [DynamicData(nameof(Contracts))]
    public async Task RequestHeadersAreWrittenAndReadBack(string source)
    {
        SoapOperation withdraw = Withdraw(source);
        var headers = new SoapHeaderCollection();
        headers.Add(new AuthHeader { User = "ada", Token = "t1" }, mustUnderstand: true);
        headers.Add(XmlNode.Parse("<Trace xmlns=\"urn:trace\">42</Trace>"));

        using var stream = new MemoryStream();
        await SoapSerializer.SerializeRequestAsync(stream, withdraw, ["ACC-1"], headers);
        string xml = Encoding.UTF8.GetString(stream.ToArray());
        StringAssert.Contains(xml, "<soap:Header>");
        StringAssert.Contains(xml, "<Trace xmlns=\"urn:trace\">42</Trace>");

        stream.Position = 0;
        var received = new SoapHeaderCollection();
        object?[] values = await SoapSerializer.DeserializeRequestAsync(stream, withdraw, received, KnownAuth());

        Assert.AreEqual("ACC-1", values[0]);
        Assert.HasCount(2, received);
        Assert.IsTrue(received.TryGetBlock(out SoapHeaderBlock<AuthHeader>? auth));
        Assert.AreEqual("ada", auth.Value.User);
        Assert.IsTrue(auth.MustUnderstand);
        Assert.AreEqual("42", received.FindRaw("Trace", "urn:trace")!.Element.GetValue<string>());
    }

    [TestMethod]
    public async Task WithoutHeadersTheStreamHasWhatTheStringHas()
    {
        SoapOperation withdraw = Withdraw("generated");

        using var request = new MemoryStream();
        await SoapSerializer.SerializeRequestAsync(request, withdraw, ["ACC-1"]);
        Assert.AreEqual(SoapSerializer.SerializeRequest(withdraw, ["ACC-1"]).Replace("utf-16", "utf-8"), Encoding.UTF8.GetString(request.ToArray()));

        using var reply = new MemoryStream();
        await SoapSerializer.SerializeReplyAsync(reply, withdraw, "done");
        Assert.AreEqual(SoapSerializer.SerializeReply(withdraw, "done").Replace("utf-16", "utf-8"), Encoding.UTF8.GetString(reply.ToArray()));
    }

    [TestMethod]
    [DynamicData(nameof(Contracts))]
    public async Task ReplyHeadersAreCaptured(string source)
    {
        SoapOperation withdraw = Withdraw(source);
        var headers = new SoapHeaderCollection();
        headers.Add(XmlNode.Parse("<Session xmlns=\"urn:s\">abc</Session>"));

        using var stream = new MemoryStream();
        await SoapSerializer.SerializeReplyAsync(stream, withdraw, "done", headers: headers);
        stream.Position = 0;

        var received = new SoapHeaderCollection();
        object? result = await SoapSerializer.DeserializeReplyAsync(stream, withdraw, headers: received);

        Assert.AreEqual("done", result);
        Assert.AreEqual("abc", received.FindRaw("Session", "urn:s")!.Element.GetValue<string>());
    }

    [TestMethod]
    public async Task AnUnknownMustUnderstandHeaderStillFaults()
    {
        SoapOperation withdraw = Withdraw("generated");
        var headers = new SoapHeaderCollection();
        headers.Add(new AuthHeader { User = "ada" }, mustUnderstand: true);

        using var stream = new MemoryStream();
        await SoapSerializer.SerializeRequestAsync(stream, withdraw, ["ACC-1"], headers);
        stream.Position = 0;

        // AuthHeader is not a known header of these options: received, but not understood.
        SoapFaultException fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(
            async () => await SoapSerializer.DeserializeRequestAsync(stream, withdraw, new SoapHeaderCollection()));
        Assert.AreEqual("MustUnderstand", fault.Fault.Code.Name);
    }

    // ------------------------------------------------------------------ declared faults

    private static string FaultReply(object? detail)
    {
        var fault = new SoapFault(SoapFaultCode.Receiver, "Withdrawal refused");
        if (detail is BankFault bank)
        {
            fault.AddDetail(bank);
        }
        else if (detail is QuoteError other)
        {
            fault.AddDetail(other);
        }

        return SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(fault));
    }

    [TestMethod]
    [DynamicData(nameof(Contracts))]
    public async Task ADeclaredFaultThrowsTheTypedException(string source)
    {
        SoapOperation withdraw = Withdraw(source);
        Assert.IsInstanceOfType<SoapFaultContract<BankFault>>(withdraw.Faults[0]);
        string xml = FaultReply(new BankFault { Reason = "No funds" });

        var typed = Assert.ThrowsExactly<SoapFaultException<BankFault>>(() => SoapSerializer.DeserializeReply(withdraw, xml));
        Assert.AreEqual("No funds", typed.Detail.Reason);
        Assert.AreEqual("Withdrawal refused", typed.Fault.Reason);

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        typed = await Assert.ThrowsExactlyAsync<SoapFaultException<BankFault>>(async () => await SoapSerializer.DeserializeReplyAsync(stream, withdraw));
        Assert.AreEqual("No funds", typed.Detail.Reason);
    }

    [TestMethod]
    public void AnUndeclaredFaultThrowsThePlainException()
    {
        SoapOperation withdraw = Withdraw("generated");

        Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.DeserializeReply(withdraw, FaultReply(new QuoteError { Code = 1 })));
        Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.DeserializeReply(withdraw, FaultReply(null)));
    }
}
