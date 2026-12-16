using System.Net;
using System.Net.Http.Headers;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Soap.Addressing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Http.Tests;

[XmlRoot(Namespace = "urn:shop")]
public class OutOfStock
{
    public string Sku { get; set; } = "";

    public int Available { get; set; }
}

[XmlRoot(Namespace = "urn:shop")]
public class PriceQuote
{
    public string Sku { get; set; } = "";

    public decimal Price { get; set; }
}

[SoapMessageContract]
public class PriceRequest
{
    [SoapHeader(Namespace = "urn:shop")]
    public string? Customer { get; set; }

    [SoapBody]
    public string? Sku { get; set; }
}

[SoapMessageContract]
public class PriceReply
{
    [SoapBody]
    public PriceQuote? Quote { get; set; }
}

[SoapServiceContract(Namespace = "urn:shop")]
public interface IShop
{
    [SoapOperationContract]
    [SoapFaultContract(typeof(OutOfStock))]
    Task<int> GetStockAsync(string sku);

    [SoapOperationContract]
    int Split(string text, out string rest);

    [SoapOperationContract(IsOneWay = true)]
    Task LogAsync(string entry);

    [SoapOperationContract]
    Task<PriceReply> GetPriceAsync(PriceRequest request);
}

[XmlSerializable(typeof(IShop))]
internal partial class ShopContext : XmlSerializerContext
{
}

/// <summary>
/// A service for <see cref="IShop"/> in a message handler: reads requests and writes replies with
/// <see cref="SoapSerializer"/>'s operation methods, as a SOAP endpoint does.
/// </summary>
internal sealed class ShopService : HttpMessageHandler
{
    public SoapSerializerOptions Options { get; set; } = new();

    public HttpRequestMessage? Request { get; private set; }

    public string? RequestBody { get; private set; }

    public SoapHeaderCollection Received { get; private set; } = new();

    public SoapHeaderCollection ReplyHeaders { get; } = new();

    public Func<HttpResponseMessage>? Respond { get; set; }

    public static SoapServiceContract Contract => ShopContext.Default.IShop;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Request = request;
        byte[] body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
        RequestBody = Encoding.UTF8.GetString(body);
        if (Respond is not null)
        {
            return Respond();
        }

        string? action = Options.Version == SoapVersion.Soap12
            ? request.Content.Headers.ContentType!.Parameters.Single(p => p.Name == "action").Value
            : request.Headers.GetValues("SOAPAction").Single();
        SoapOperation operation = Contract.FindOperationByAction(action!.Trim('"'))!;

        Received = new SoapHeaderCollection();
        object?[] values = await SoapSerializer.DeserializeRequestAsync(new MemoryStream(body), operation, Received, Options, cancellationToken);
        if (operation.IsOneWay)
        {
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }

        object? result;
        try
        {
            result = Invoke(operation.Name, values);
        }
        catch (SoapFaultException fault)
        {
            return Reply(SoapSerializer.SerializeToUtf8Bytes(new SoapEnvelope<SoapFault>(fault.Fault), Options), HttpStatusCode.InternalServerError);
        }

        using var reply = new MemoryStream();
        await SoapSerializer.SerializeReplyAsync(reply, operation, result, values, ReplyHeaders, Options, cancellationToken);
        return Reply(reply.ToArray(), HttpStatusCode.OK);
    }

    private HttpResponseMessage Reply(byte[] envelope, HttpStatusCode status)
    {
        var content = new ByteArrayContent(envelope);
        content.Headers.ContentType = new MediaTypeHeaderValue(Options.Version == SoapVersion.Soap12 ? "application/soap+xml" : "text/xml") { CharSet = "utf-8" };
        return new HttpResponseMessage(status) { Content = content };
    }

    private static object? Invoke(string operation, object?[] values)
    {
        switch (operation)
        {
            case "GetStock" when (string?)values[0] == "none":
                var fault = new SoapFault(SoapFaultCode.Sender, "Out of stock");
                fault.AddDetail(new OutOfStock { Sku = "none", Available = 0 });
                throw new SoapFaultException(fault, SoapVersion.Soap11);
            case "GetStock":
                return 7;
            case "Split":
                string text = (string)values[0]!;
                int space = text.IndexOf(' ');
                values[1] = text[(space + 1)..];
                return space;
            case "GetPrice":
                var request = (PriceRequest)values[0]!;
                return new PriceReply { Quote = new PriceQuote { Sku = request.Sku!, Price = request.Customer == "vip" ? 9m : 10m } };
            default:
                throw new InvalidOperationException(operation);
        }
    }
}

[TestClass]
public class SoapClientTests
{
    private static (SoapClient Client, ShopService Service) Create(SoapVersion version = SoapVersion.Soap11, Action<SoapClientOptions>? configure = null)
    {
        var soap = new SoapSerializerOptions { Version = version };
        var service = new ShopService { Options = soap };
        var options = new SoapClientOptions { Endpoint = new Uri("soap/shop.svc", UriKind.Relative), SerializerOptions = soap };
        configure?.Invoke(options);
        var http = new HttpClient(service) { BaseAddress = new Uri("http://shop.example/") };
        return (new SoapClient(http, ShopService.Contract, options), service);
    }

    private static SoapOperation Operation(string name) => ShopService.Contract.FindOperation(name)!;

    [TestMethod]
    public async Task Soap11SendsSoapActionAndReadsTheResult()
    {
        var (client, service) = Create();

        object? stock = await client.InvokeAsync(Operation("GetStock"), ["lamp"]);

        Assert.AreEqual(7, stock);
        HttpRequestMessage request = service.Request!;
        Assert.AreEqual(HttpMethod.Post, request.Method);
        Assert.AreEqual("http://shop.example/soap/shop.svc", request.RequestUri!.ToString());
        Assert.AreEqual("\"urn:shop/IShop/GetStock\"", request.Headers.GetValues("SOAPAction").Single());
        Assert.AreEqual("text/xml; charset=utf-8", request.Content!.Headers.ContentType!.ToString());
        Assert.AreEqual("text/xml", request.Headers.Accept.ToString());
        StringAssert.Contains(service.RequestBody!, "<sku>lamp</sku>");
    }

    [TestMethod]
    public async Task Soap12PutsTheActionInTheContentType()
    {
        var (client, service) = Create(SoapVersion.Soap12);

        Assert.AreEqual(7, await client.InvokeAsync<int>(Operation("GetStock"), ["lamp"]));

        HttpRequestMessage request = service.Request!;
        Assert.IsFalse(request.Headers.Contains("SOAPAction"));
        Assert.AreEqual("application/soap+xml; charset=utf-8; action=\"urn:shop/IShop/GetStock\"", request.Content!.Headers.ContentType!.ToString());
        StringAssert.Contains(service.RequestBody!, SoapNamespaces.Soap12Envelope);
    }

    [TestMethod]
    public async Task OutParametersAreSetInTheArray()
    {
        var (client, _) = Create();
        object?[] parameters = ["hello world", null];

        object? result = await client.InvokeAsync("Split", parameters);

        Assert.AreEqual(5, result);
        Assert.AreEqual("world", parameters[1]);
    }

    [TestMethod]
    public async Task MessageContractsCarryTheirHeaders()
    {
        var (client, _) = Create();

        var reply = await client.InvokeAsync<PriceReply>(Operation("GetPrice"), [new PriceRequest { Customer = "vip", Sku = "lamp" }]);

        Assert.AreEqual("lamp", reply.Quote!.Sku);
        Assert.AreEqual(9m, reply.Quote.Price);
    }

    [TestMethod]
    public async Task ADeclaredFaultThrowsItsTypedException()
    {
        SoapFaultException? seen = null;
        var (client, _) = Create(configure: o => o.OnResponse = (response, _) =>
        {
            seen = response.Fault;
            Assert.AreEqual(HttpStatusCode.InternalServerError, response.HttpResponse.StatusCode);
            return default;
        });

        var fault = await Assert.ThrowsExactlyAsync<SoapFaultException<OutOfStock>>(() => client.InvokeAsync(Operation("GetStock"), ["none"]));

        Assert.AreEqual("none", fault.Detail.Sku);
        Assert.AreEqual("Out of stock", fault.Fault.Reason);
        Assert.AreSame(fault, seen);
    }

    [TestMethod]
    public async Task AnErrorPageThrowsHttpRequestException()
    {
        var (client, service) = Create();
        service.Respond = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("<html>down</html>", Encoding.UTF8, "text/html") };

        var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, error.StatusCode);
    }

    [TestMethod]
    public async Task OneWayCompletesWhenAccepted()
    {
        var (client, service) = Create();

        Assert.IsNull(await client.InvokeAsync(Operation("Log"), ["started"]));

        StringAssert.Contains(service.RequestBody!, "<entry>started</entry>");
    }

    [TestMethod]
    public async Task OneWayFaultThrows()
    {
        var (client, service) = Create();
        service.Respond = () =>
        {
            byte[] envelope = SoapSerializer.SerializeToUtf8Bytes(new SoapEnvelope<SoapFault>(new SoapFault(SoapFaultCode.Receiver, "Log is full")));
            var content = new ByteArrayContent(envelope);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/xml; charset=utf-8");
            return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = content };
        };

        var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("Log"), ["started"]));
        Assert.AreEqual("Log is full", fault.Fault.Reason);
    }

    [TestMethod]
    public async Task WsAddressingHeadersAreWrittenWhenAsked()
    {
        var (client, service) = Create(configure: o => o.Addressing = WsAddressingVersion.WsAddressing10);

        await client.InvokeAsync(Operation("GetStock"), ["lamp"]);

        WsAddressingHeaders addressing = WsAddressingHeaders.Read(service.Received)!;
        Assert.AreEqual("urn:shop/IShop/GetStock", addressing.Action);
        Assert.AreEqual("http://shop.example/soap/shop.svc", addressing.To!.ToString());
        Assert.IsNotNull(addressing.MessageId);
    }

    [TestMethod]
    public async Task HeadersAndHooksReachTheMessages()
    {
        SoapHeaderCollection? replyHeaders = null;
        var (client, service) = Create(configure: o =>
        {
            o.Headers.Add(XmlNode.Parse("<Tenant xmlns=\"urn:t\">contoso</Tenant>"));
            o.OnRequest = (request, _) =>
            {
                request.Headers.Add(XmlNode.Parse("<Trace xmlns=\"urn:t\">7</Trace>"));
                request.HttpRequest.Headers.Add("X-Trace", "7");
                return default;
            };
            o.OnResponse = (response, _) =>
            {
                replyHeaders = response.Headers;
                return default;
            };
        });
        service.ReplyHeaders.Add(XmlNode.Parse("<Session xmlns=\"urn:t\">s1</Session>"));

        await client.InvokeAsync(Operation("GetStock"), ["lamp"]);

        Assert.AreEqual("contoso", service.Received.FindRaw("Tenant", "urn:t")!.Element.GetValue<string>());
        Assert.AreEqual("7", service.Received.FindRaw("Trace", "urn:t")!.Element.GetValue<string>());
        Assert.AreEqual("7", service.Request!.Headers.GetValues("X-Trace").Single());
        Assert.AreEqual("s1", replyHeaders!.FindRaw("Session", "urn:t")!.Element.GetValue<string>());
    }

    [TestMethod]
    public async Task OperationsAreCheckedAgainstTheContract()
    {
        var (client, _) = Create();

        await Assert.ThrowsExactlyAsync<ArgumentException>(() => client.InvokeAsync("NoSuchOperation", []));

#pragma warning disable IL2026, IL3050 // reflection on a test contract
        SoapOperation reflected = SoapServiceContract.FromType(typeof(IShop)).FindOperation("GetStock")!;
#pragma warning restore IL2026, IL3050
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => client.InvokeAsync(reflected, ["lamp"]));
    }
}
