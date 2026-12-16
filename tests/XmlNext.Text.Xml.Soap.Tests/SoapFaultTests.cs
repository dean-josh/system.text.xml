using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

[TestClass]
public class SoapFaultTests
{
    private const string Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Soap12 = "http://www.w3.org/2003/05/soap-envelope";

    [TestMethod]
    public void WritesSoap11Faults()
    {
        var fault = new SoapFault(SoapFaultCode.Sender, "Bad symbol") { Actor = "urn:quotes-service" };
        fault.AddDetail(new QuoteError { Code = 42, Message = "unknown" });
        string xml = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(fault));

        Assert.StartsWith(
            $"""<soap:Envelope xmlns:soap="{Soap11}"><soap:Body><soap:Fault><faultcode>soap:Client</faultcode><faultstring>Bad symbol</faultstring><faultactor>urn:quotes-service</faultactor><detail><QuoteError""",
            xml);
        Assert.EndsWith("</QuoteError></detail></soap:Fault></soap:Body></soap:Envelope>", xml);
    }

    [TestMethod]
    public void ReadingAFaultThrowsUnlessTheBodyIsAFault()
    {
        var fault = new SoapFault(SoapFaultCode.Receiver, "Down for maintenance");
        fault.AddDetail(new QuoteError { Code = 7, Message = "later" });
        string xml = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(fault));

        SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.Deserialize<GetQuoteResponse>(xml));
        Assert.AreEqual(SoapVersion.Soap11, ex.Version);
        Assert.IsTrue(ex.Fault.Code.Matches(SoapFaultCode.Receiver)); // "Server" in SOAP 1.1
        Assert.AreEqual("Down for maintenance", ex.Fault.Reason);
        Assert.AreEqual(7, ex.Fault.GetDetail<QuoteError>()!.Code);
        Assert.Contains("Down for maintenance", ex.Message);

        SoapFault body = SoapSerializer.Deserialize<SoapFault>(xml).Body!;
        Assert.AreEqual("later", body.GetDetail<QuoteError>()!.Message);

        // A fault was expected, but the body is not one.
        string ok = SoapSerializer.Serialize(new SoapEnvelope<GetQuoteResponse>(new GetQuoteResponse()));
        Assert.ThrowsExactly<XmlException>(() => SoapSerializer.Deserialize<SoapFault>(ok));
    }

    [TestMethod]
    public void Soap12FaultsKeepSubcodesReasonsNodeAndRole()
    {
        var fault = new SoapFault
        {
            Code = SoapFaultCode.Sender.WithSubcode(new SoapFaultCode("InvalidSymbol", "urn:quotes", new SoapFaultCode("Delisted", "urn:quotes"))),
            Node = "urn:node",
            Actor = SoapNamespaces.Soap12RoleUltimateReceiver,
        };
        fault.Reasons.Add(new SoapFaultReason("Unknown symbol", "en"));
        fault.Reasons.Add(new SoapFaultReason("Symbole inconnu", "fr"));
        string xml = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(fault, SoapVersion.Soap12));

        Assert.Contains("<soap:Code><soap:Value>soap:Sender</soap:Value><soap:Subcode><soap:Value xmlns:c=\"urn:quotes\">c:InvalidSymbol</soap:Value>", xml);
        Assert.Contains("<soap:Reason><soap:Text xml:lang=\"en\">Unknown symbol</soap:Text><soap:Text xml:lang=\"fr\">Symbole inconnu</soap:Text></soap:Reason>", xml);

        SoapFault back = SoapSerializer.Deserialize<SoapFault>(xml).Body!;
        Assert.IsTrue(back.Code.Matches(SoapFaultCode.Sender));
        Assert.AreEqual("InvalidSymbol", back.Code.Subcode!.Name);
        Assert.AreEqual("urn:quotes", back.Code.Subcode.Namespace);
        Assert.AreEqual("Delisted", back.Code.Subcode.Subcode!.Name);
        Assert.HasCount(2, back.Reasons);
        Assert.AreEqual("fr", back.Reasons[1].Language);
        Assert.AreEqual("urn:node", back.Node);
        Assert.AreEqual(SoapNamespaces.Soap12RoleUltimateReceiver, back.Actor);
    }

    [TestMethod]
    public void Soap12RequiresAReasonLanguage()
    {
        string xml = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(new SoapFault(SoapFaultCode.Receiver, "x"), SoapVersion.Soap12));
        Assert.Contains("<soap:Text xml:lang=\"en\">x</soap:Text>", xml);
    }

    [TestMethod]
    public void ReadsFaultsWrittenByOthers()
    {
        string soap11 = $"""
            <s:Envelope xmlns:s="{Soap11}">
              <s:Body>
                <s:Fault>
                  <faultcode xmlns:q="urn:q">q:Throttled</faultcode>
                  <faultstring xml:lang="en">Slow down</faultstring>
                  <detail/>
                </s:Fault>
              </s:Body>
            </s:Envelope>
            """;
        SoapFault fault11 = SoapSerializer.Deserialize<SoapFault>(soap11).Body!;
        Assert.AreEqual("Throttled", fault11.Code.Name);
        Assert.AreEqual("urn:q", fault11.Code.Namespace);
        Assert.AreEqual("en", fault11.Reasons[0].Language);
        Assert.IsEmpty(fault11.Details);

        string soap12 = $"""
            <env:Envelope xmlns:env="{Soap12}">
              <env:Body>
                <env:Fault>
                  <env:Code><env:Value>env:MustUnderstand</env:Value></env:Code>
                  <env:Reason><env:Text xml:lang="en">Header not understood</env:Text></env:Reason>
                </env:Fault>
              </env:Body>
            </env:Envelope>
            """;
        SoapFaultException ex = Assert.ThrowsExactly<SoapFaultException>(() => SoapSerializer.Deserialize<GetQuote>(soap12));
        Assert.IsTrue(ex.Fault.Code.Matches(SoapFaultCode.MustUnderstand));
        Assert.IsTrue(ex.Fault.Code.IsStandard);
        Assert.AreEqual(SoapVersion.Soap12, ex.Version);
    }

    [TestMethod]
    public void StandardCodesTranslateBetweenVersions()
    {
        string soap11 = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(new SoapFault(SoapFaultCode.Receiver, "x")));
        Assert.Contains("<faultcode>soap:Server</faultcode>", soap11);

        SoapFault read = SoapSerializer.Deserialize<SoapFault>(soap11).Body!;
        string soap12 = SoapSerializer.Serialize(new SoapEnvelope<SoapFault>(read, SoapVersion.Soap12));
        Assert.Contains("<soap:Value>soap:Receiver</soap:Value>", soap12);
    }
}
