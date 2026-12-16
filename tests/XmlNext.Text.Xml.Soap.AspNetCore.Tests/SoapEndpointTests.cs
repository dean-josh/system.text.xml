using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Http;
using XmlNext.Text.Xml.Soap.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.AspNetCore.Tests;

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

    [SoapOperationContract]
    Task<byte[]> ReverseAsync(byte[] data);
}

[XmlSerializable(typeof(IShop))]
internal partial class ShopContext : XmlSerializerContext
{
}

/// <summary>The service: a plain implementation of the contract (called through reflection).</summary>
public sealed class Shop : IShop
{
    public static List<string> Log { get; } = [];

    public Task<int> GetStockAsync(string sku) => sku switch
    {
        "none" => throw new SoapFaultException<OutOfStock>(new SoapFault(SoapFaultCode.Sender, "Out of stock"), SoapVersion.Soap11, new OutOfStock { Sku = sku }),
        "crash" => throw new InvalidOperationException("The stock database is down."),
        _ => Task.FromResult(7),
    };

    public int Split(string text, out string rest)
    {
        int space = text.IndexOf(' ');
        rest = text[(space + 1)..];
        return space;
    }

    public Task LogAsync(string entry)
    {
        lock (Log)
        {
            Log.Add(entry);
        }

        return Task.CompletedTask;
    }

    public Task<byte[]> ReverseAsync(byte[] data) => Task.FromResult(Enumerable.Reverse(data).ToArray());

    public Task<PriceReply> GetPriceAsync(PriceRequest request) =>
        Task.FromResult(new PriceReply { Quote = new PriceQuote { Sku = request.Sku!, Price = request.Customer == "vip" ? 9m : 10m } });
}

/// <summary>A service that dispatches its own operations (no reflection).</summary>
public sealed class DispatchingShop : ISoapService
{
    public ValueTask<object?> InvokeAsync(SoapOperation operation, object?[] parameters, CancellationToken cancellationToken) =>
        operation.Name switch
        {
            "GetStock" => new ValueTask<object?>(42),
            _ => throw new SoapFaultException(new SoapFault(SoapFaultCode.Receiver, "Not here."), SoapVersion.Soap11),
        };
}

[TestClass]
public sealed class SoapEndpointTests
{
    private static SoapServiceContract Contract => ShopContext.Default.IShop;

    private static SoapOperation Operation(string name) => Contract.FindOperation(name)!;

    private static async Task<(WebApplication App, SoapClient Client, HttpClient Http)> StartAsync(
        Action<SoapServiceOptions>? service = null, Action<SoapClientOptions>? client = null, SoapVersion version = SoapVersion.Soap11, bool dispatching = false)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddScoped<IShop, Shop>();
        WebApplication app = builder.Build();
#pragma warning disable IL2026 // reflection on the test service
        if (dispatching)
        {
            app.MapSoapService("/shop.svc", Contract, _ => new DispatchingShop(), service);
        }
        else
        {
            app.MapSoapService<IShop>("/shop.svc", Contract, service);
        }
#pragma warning restore IL2026
        await app.StartAsync();

        HttpClient http = app.GetTestClient();
        var options = new SoapClientOptions
        {
            Endpoint = new Uri("/shop.svc", UriKind.Relative),
            SerializerOptions = new SoapSerializerOptions { Version = version },
        };
        client?.Invoke(options);
        return (app, new SoapClient(http, Contract, options), http);
    }

    [TestMethod]
    [DataRow(SoapVersion.Soap11)]
    [DataRow(SoapVersion.Soap12)]
    public async Task OperationsRunOverBothVersions(SoapVersion version)
    {
        var (app, client, _) = await StartAsync(version: version);
        await using (app)
        {
            Assert.AreEqual(7, await client.InvokeAsync<int>(Operation("GetStock"), ["lamp"]));

            object?[] parameters = ["hello world", null];
            Assert.AreEqual(5, await client.InvokeAsync("Split", parameters));
            Assert.AreEqual("world", parameters[1]);

            var reply = await client.InvokeAsync<PriceReply>(Operation("GetPrice"), [new PriceRequest { Customer = "vip", Sku = "lamp" }]);
            Assert.AreEqual(9m, reply.Quote!.Price);
        }
    }

    [TestMethod]
    public async Task OneWayOperationsAreAccepted()
    {
        var (app, client, _) = await StartAsync();
        await using (app)
        {
            string entry = "started " + Guid.NewGuid();
            Assert.IsNull(await client.InvokeAsync(Operation("Log"), [entry]));
            lock (Shop.Log)
            {
                Assert.Contains(entry, Shop.Log);
            }
        }
    }

    [TestMethod]
    [DataRow(SoapVersion.Soap11, HttpStatusCode.InternalServerError)]
    [DataRow(SoapVersion.Soap12, HttpStatusCode.BadRequest)]
    public async Task DeclaredFaultsReachTheClientWithTheirDetail(SoapVersion version, HttpStatusCode status)
    {
        HttpStatusCode? seen = null;
        var (app, client, _) = await StartAsync(version: version, client: o => o.OnResponse = (response, _) =>
        {
            seen = response.HttpResponse.StatusCode;
            return default;
        });
        await using (app)
        {
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException<OutOfStock>>(() => client.InvokeAsync(Operation("GetStock"), ["none"]));

            Assert.AreEqual("none", fault.Detail.Sku);
            Assert.AreEqual("Out of stock", fault.Fault.Reason);
            Assert.AreEqual(status, seen);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task UnexpectedExceptionsAreReceiverFaults(bool includeDetail)
    {
        var (app, client, _) = await StartAsync(service: o => o.IncludeExceptionDetailInFaults = includeDetail);
        await using (app)
        {
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetStock"), ["crash"]));

            Assert.AreEqual("Receiver", fault.Fault.Code.Name);
            Assert.AreEqual(includeDetail ? "The stock database is down." : "The server was unable to process the request due to an internal error.", fault.Fault.Reason);
        }
    }

    [TestMethod]
    public async Task AnUnknownActionIsASenderFault()
    {
        var (app, _, http) = await StartAsync();
        await using (app)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/shop.svc")
            {
                Content = new StringContent(SoapSerializer.SerializeRequest(Operation("GetStock"), ["lamp"]), Encoding.UTF8, "text/xml"),
            };
            request.Headers.TryAddWithoutValidation("SOAPAction", "\"urn:shop/IShop/NoSuchOperation\"");
            using HttpResponseMessage response = await http.SendAsync(request);

            Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
            SoapEnvelope<SoapFault> envelope = SoapSerializer.Deserialize<SoapFault>(await response.Content.ReadAsStringAsync());
            StringAssert.Contains(envelope.Body!.Reason, "ActionNotSupported");

            using HttpResponseMessage json = await http.PostAsync("/shop.svc", new StringContent("{}", Encoding.UTF8, "application/json"));
            Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, json.StatusCode);
        }
    }

    [TestMethod]
    public async Task WsAddressingRequestsGetAddressedReplies()
    {
        string? messageId = null;
        WsAddressingHeaders? reply = null;
        var (app, client, _) = await StartAsync(client: o =>
        {
            o.Addressing = WsAddressingVersion.WsAddressing10;
            o.OnRequest = (request, _) =>
            {
                messageId = request.Addressing!.MessageId;
                return default;
            };
            o.OnResponse = (response, _) =>
            {
                reply = WsAddressingHeaders.Read(response.Headers);
                return default;
            };
        });
        await using (app)
        {
            await client.InvokeAsync(Operation("GetStock"), ["lamp"]);

            Assert.IsNotNull(reply);
            Assert.AreEqual(messageId, reply.RelatesTo);
            Assert.AreEqual(Operation("GetStock").ReplyAction, reply.Action);
        }
    }

    [TestMethod]
    public async Task UsernameTokensAreValidated()
    {
        static void Secure(SoapServiceOptions o) =>
            o.ValidateUsernameToken = (token, _) => new ValueTask<bool>(token.Username == "ada" && token.VerifyPassword("secret"));

        var (app, client, _) = await StartAsync(service: Secure, client: o => o.Headers.AddWsSecurity(WsSecurityHeader.Create("ada", "secret")));
        await using (app)
        {
            Assert.AreEqual(7, await client.InvokeAsync<int>(Operation("GetStock"), ["lamp"]));
        }

        (app, client, _) = await StartAsync(service: Secure, client: o => o.Headers.AddWsSecurity(WsSecurityHeader.Create("ada", "wrong")));
        await using (app)
        {
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
            Assert.AreEqual("FailedAuthentication", fault.Fault.Code.Name);
        }

        (app, client, _) = await StartAsync(service: Secure);
        await using (app)
        {
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
            Assert.AreEqual("InvalidSecurity", fault.Fault.Code.Name);
        }
    }

    private static readonly X509Certificate2 s_clientCertificate = CreateCertificate("CN=shop-client");
    private static readonly X509Certificate2 s_serviceCertificate = CreateCertificate("CN=shop-service");
    private static readonly X509Certificate2 s_strangerCertificate = CreateCertificate("CN=stranger");

    private static X509Certificate2 CreateCertificate(string subject)
    {
        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static WsSignatureVerificationOptions Trusting(X509Certificate2 certificate)
    {
        var options = new WsSignatureVerificationOptions();
        options.TrustedCertificates.Add(certificate);
        return options;
    }

    [TestMethod]
    [DataRow(SoapVersion.Soap11, false)]
    [DataRow(SoapVersion.Soap12, false)]
    [DataRow(SoapVersion.Soap11, true)]
    public async Task SignedRequestsAndRepliesRoundTrip(SoapVersion version, bool withUsernameToken)
    {
        var signers = new List<string>();
        var replySigners = new List<string>();
        var (app, client, _) = await StartAsync(
            service: o =>
            {
                o.SignatureVerification = Trusting(s_clientCertificate);
                o.ReplySignature = new WsSignatureOptions(s_serviceCertificate);
                o.OnRequest = (request, _) =>
                {
                    lock (signers)
                    {
                        signers.Add(request.Signature!.Certificate!.Subject);
                    }

                    return default;
                };
                if (withUsernameToken)
                {
                    o.ValidateUsernameToken = (token, _) => new ValueTask<bool>(token.Username == "ada" && token.VerifyPassword("secret"));
                }
            },
            client: o =>
            {
                o.Signature = new WsSignatureOptions(s_clientCertificate);
                o.ReplySignatureVerification = Trusting(s_serviceCertificate);
                o.OnResponse = (response, _) =>
                {
                    if (response.Signature is { } signature)
                    {
                        replySigners.Add(signature.Certificate!.Subject);
                    }

                    return default;
                };
                if (withUsernameToken)
                {
                    // Signed with the Body, the Timestamp and the WS-Addressing headers.
                    o.Headers.AddWsSecurity(WsSecurityHeader.Create("ada", "secret"));
                    o.Addressing = WsAddressingVersion.WsAddressing10;
                }
            },
            version: version);
        await using (app)
        {
            Assert.AreEqual(7, await client.InvokeAsync<int>(Operation("GetStock"), ["lamp"]));
            object?[] parameters = ["hello world", null];
            Assert.AreEqual(5, await client.InvokeAsync("Split", parameters));
            var reply = await client.InvokeAsync<PriceReply>(Operation("GetPrice"), [new PriceRequest { Customer = "vip", Sku = "lamp" }]);
            Assert.AreEqual(9m, reply.Quote!.Price);

            // Faults are signed too, and reach the client as faults (their signature is not checked).
            await Assert.ThrowsExactlyAsync<SoapFaultException<OutOfStock>>(() => client.InvokeAsync(Operation("GetStock"), ["none"]));
        }

        Assert.HasCount(4, signers);
        Assert.IsTrue(signers.All(s => s == "CN=shop-client"));
        CollectionAssert.AreEqual(new[] { "CN=shop-service", "CN=shop-service", "CN=shop-service" }, replySigners);
    }

    [TestMethod]
    public async Task UnsignedOrUntrustedRequestsFailTheCheck()
    {
        static void Verify(SoapServiceOptions o) => o.SignatureVerification = Trusting(s_clientCertificate);

        var (app, client, _) = await StartAsync(service: Verify);
        await using (app)
        {
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
            Assert.AreEqual("FailedCheck", fault.Fault.Code.Name);
        }

        (app, client, _) = await StartAsync(service: Verify, client: o => o.Signature = new WsSignatureOptions(s_strangerCertificate));
        await using (app)
        {
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
            Assert.AreEqual("FailedCheck", fault.Fault.Code.Name);
            Assert.AreEqual("The signature or decryption was invalid.", fault.Fault.Reason);
        }

        (app, client, _) = await StartAsync(service: o => { Verify(o); o.MaxBufferedRequestSize = 100; }, client: o => o.Signature = new WsSignatureOptions(s_clientCertificate));
        await using (app)
        {
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
            Assert.Contains("larger than the 100 bytes", fault.Fault.Reason);
        }
    }

    [TestMethod]
    [DataRow(SoapVersion.Soap11)]
    [DataRow(SoapVersion.Soap12)]
    public async Task InspectorsSeeAndReplaceWholeMessages(SoapVersion version)
    {
        var seen = new List<(string Who, SoapMessageDirection Direction, bool IsFault, bool Correlated)>();
        bool tamper = false;
        var (app, client, _) = await StartAsync(
            version: version,
            service: o => o.InspectMessage = (m, context, _) =>
            {
                Assert.IsNotNull(context);
                Assert.AreEqual("GetStock", m.Operation?.Name);
                Assert.AreEqual(version, m.Version);
                if (m.Direction == SoapMessageDirection.Request)
                {
                    m.Properties["service"] = true;
                }

                seen.Add(("service", m.Direction, m.IsFault, m.Properties.ContainsKey("service")));
                if (m.Direction == SoapMessageDirection.Reply && !m.IsFault)
                {
                    m.Envelope = Encoding.UTF8.GetBytes(m.ToString().Replace(">7<", ">8<"));
                }

                return default;
            },
            client: o => o.InspectMessage = (m, _) =>
            {
                if (m.Direction == SoapMessageDirection.Request)
                {
                    m.Properties["client"] = true;
                    StringAssert.Contains(m.ToString(), ">lamp<");
                    if (tamper)
                    {
                        m.Envelope = Encoding.UTF8.GetBytes(m.ToString().Replace(">lamp<", ">none<"));
                    }
                }

                seen.Add(("client", m.Direction, m.IsFault, m.Properties.ContainsKey("client")));
                return default;
            });
        await using (app)
        {
            Assert.AreEqual(8, await client.InvokeAsync<int>(Operation("GetStock"), ["lamp"]), "the service's reply inspector changed the reply");
            CollectionAssert.AreEqual(new[]
            {
                ("client", SoapMessageDirection.Request, false, true), ("service", SoapMessageDirection.Request, false, true),
                ("service", SoapMessageDirection.Reply, false, true), ("client", SoapMessageDirection.Reply, false, true),
            }, seen);

            seen.Clear();
            tamper = true;
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException<OutOfStock>>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
            Assert.AreEqual("none", fault.Detail.Sku, "the client's request inspector changed the request");
            CollectionAssert.AreEqual(new[]
            {
                ("client", SoapMessageDirection.Request, false, true), ("service", SoapMessageDirection.Request, false, true),
                ("service", SoapMessageDirection.Reply, true, true), ("client", SoapMessageDirection.Reply, true, true),
            }, seen);
        }
    }

    [TestMethod]
    [DataRow(SoapVersion.Soap11)]
    [DataRow(SoapVersion.Soap12)]
    public async Task MtomRequestsGetMtomReplies(SoapVersion version)
    {
        byte[] data = Enumerable.Range(0, 4000).Select(i => (byte)i).ToArray();
        string? requestRoot = null, replyRoot = null, replyType = null;
        var (app, client, _) = await StartAsync(
            version: version,
            service: o => o.InspectMessage = (m, _, _) =>
            {
                if (m.Direction == SoapMessageDirection.Reply)
                {
                    replyRoot = m.ToString();
                }

                return default;
            },
            client: o =>
            {
                o.UseMtom = true;
                o.InspectMessage = (m, _) =>
                {
                    if (m.Direction == SoapMessageDirection.Request)
                    {
                        requestRoot = m.ToString();
                    }

                    return default;
                };
                o.OnResponse = (r, _) =>
                {
                    replyType = r.HttpResponse.Content.Headers.ContentType?.MediaType;
                    return default;
                };
            });
        await using (app)
        {
            byte[] reversed = await client.InvokeAsync<byte[]>(Operation("Reverse"), [data]);
            CollectionAssert.AreEqual(Enumerable.Reverse(data).ToArray(), reversed);
            StringAssert.Contains(requestRoot, "xop:Include", "the request's binary value is a part");
            StringAssert.Contains(replyRoot, "xop:Include", "the reply's binary value is a part");
            Assert.AreEqual("multipart/related", replyType);

            // Small values stay base64 inside the package; other operations work over MTOM too.
            CollectionAssert.AreEqual(new byte[] { 3, 2, 1 }, await client.InvokeAsync<byte[]>(Operation("Reverse"), [new byte[] { 1, 2, 3 }]));
            Assert.AreEqual(7, await client.InvokeAsync<int>(Operation("GetStock"), ["lamp"]));
        }

        // A plain client gets plain replies from the same service.
        (app, client, _) = await StartAsync(version: version, client: o => o.OnResponse = (r, _) =>
        {
            replyType = r.HttpResponse.Content.Headers.ContentType?.MediaType;
            return default;
        });
        await using (app)
        {
            CollectionAssert.AreEqual(Enumerable.Reverse(data).ToArray(), await client.InvokeAsync<byte[]>(Operation("Reverse"), [data]));
            Assert.AreEqual(version == SoapVersion.Soap12 ? "application/soap+xml" : "text/xml", replyType);
        }
    }

    [TestMethod]
    public async Task MtomRequestsCannotBeSigned()
    {
        var (app, client, _) = await StartAsync(client: o => { o.UseMtom = true; o.Signature = new WsSignatureOptions(s_clientCertificate); });
        await using (app)
        {
            await Assert.ThrowsExactlyAsync<NotSupportedException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
        }
    }

    [TestMethod]
    public async Task InspectedRequestsAreLimited()
    {
        var (app, client, _) = await StartAsync(service: o => { o.InspectMessage = (_, _, _) => default; o.MaxBufferedRequestSize = 100; });
        await using (app)
        {
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
            Assert.Contains("larger than the 100 bytes", fault.Fault.Reason);
        }
    }

    /// <summary>Changes the Customer header of a request on its way to the service.</summary>
    private sealed class TamperingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string xml = await request.Content!.ReadAsStringAsync(cancellationToken);
            Assert.Contains(">regular</", xml);
            var content = new StringContent(xml.Replace(">regular</", ">vip</"));
            content.Headers.ContentType = request.Content.Headers.ContentType;
            request.Content = content;
            return await base.SendAsync(request, cancellationToken);
        }
    }

    [TestMethod]
    public async Task ChangedHeadersFailTheCheck()
    {
        var (app, _, _) = await StartAsync(service: o => o.SignatureVerification = Trusting(s_clientCertificate));
        await using (app)
        {
            var http = new HttpClient(new TamperingHandler(app.GetTestServer().CreateHandler())) { BaseAddress = new Uri("http://localhost/") };
            var client = new SoapClient(http, Contract, new SoapClientOptions
            {
                Endpoint = new Uri("/shop.svc", UriKind.Relative),
                Signature = new WsSignatureOptions(s_clientCertificate),
            });
            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetPrice"), [new PriceRequest { Customer = "regular", Sku = "lamp" }]));
            Assert.AreEqual("FailedCheck", fault.Fault.Code.Name);
        }
    }

    [TestMethod]
    public async Task UnsignedRepliesAreRefusedByTheClient()
    {
        var (app, client, _) = await StartAsync(client: o => o.ReplySignatureVerification = Trusting(s_serviceCertificate));
        await using (app)
        {
            var error = await Assert.ThrowsExactlyAsync<WsSecurityException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
            Assert.AreEqual("FailedCheck", error.FaultCode.Name);
        }

        (app, client, _) = await StartAsync(
            service: o => o.ReplySignature = new WsSignatureOptions(s_strangerCertificate),
            client: o => o.ReplySignatureVerification = Trusting(s_serviceCertificate));
        await using (app)
        {
            await Assert.ThrowsExactlyAsync<WsSecurityException>(() => client.InvokeAsync(Operation("GetStock"), ["lamp"]));
        }
    }

    [TestMethod]
    public async Task OnRequestCanFailTheRequestAndAddReplyHeaders()
    {
        SoapHeaderCollection? replyHeaders = null;
        var (app, client, _) = await StartAsync(
            service: o => o.OnRequest = (request, _) =>
            {
                if ((string?)request.Parameters[0] == "forbidden")
                {
                    throw new SoapFaultException(new SoapFault(SoapFaultCode.Sender, "Not for you."), SoapVersion.Soap11);
                }

                request.ReplyHeaders.Add(Nodes.XmlNode.Parse("<Served xmlns=\"urn:t\">yes</Served>"));
                return default;
            },
            client: o => o.OnResponse = (response, _) =>
            {
                replyHeaders = response.Headers;
                return default;
            });
        await using (app)
        {
            await client.InvokeAsync(Operation("GetStock"), ["lamp"]);
            Assert.AreEqual("yes", replyHeaders!.FindRaw("Served", "urn:t")!.Element.GetValue<string>());

            var fault = await Assert.ThrowsExactlyAsync<SoapFaultException>(() => client.InvokeAsync(Operation("GetStock"), ["forbidden"]));
            Assert.AreEqual("Not for you.", fault.Fault.Reason);
        }
    }

    [TestMethod]
    public async Task AServiceThatDispatchesItselfNeedsNoReflection()
    {
        var (app, client, _) = await StartAsync(dispatching: true);
        await using (app)
        {
            Assert.AreEqual(42, await client.InvokeAsync<int>(Operation("GetStock"), ["lamp"]));
        }
    }

    // ------------------------------------------------------------------ WSDL

    private static readonly XNamespace s_wsdl = "http://schemas.xmlsoap.org/wsdl/";

    /// <summary>The schemas of a WSDL document's types.</summary>
    private static XmlSchemaSet Schemas(XDocument wsdl)
    {
        var set = new XmlSchemaSet();
        foreach (XElement schema in wsdl.Root!.Element(s_wsdl + "types")!.Elements(XNamespace.Get(XmlSchema.Namespace) + "schema"))
        {
            using XmlReader reader = schema.CreateReader();
            set.Add(XmlSchema.Read(reader, null)!);
        }

        set.Compile();
        return set;
    }

    /// <summary>Validates each child of the envelope's header and body against the WSDL's schemas (each must be declared).</summary>
    private static void ValidateEnvelope(XmlSchemaSet schemas, string envelope, string what)
    {
        XElement root = XElement.Parse(envelope);
        var blocks = root.Elements().Where(e => e.Name.LocalName is "Header" or "Body").SelectMany(e => e.Elements()).ToList();
        Assert.IsNotEmpty(blocks, what);
        foreach (XElement block in blocks)
        {
            var errors = new List<string>();
            var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = schemas };
            settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
            settings.ValidationEventHandler += (_, e) => errors.Add($"{e.Severity}: {e.Message}");
            using (XmlReader reader = XmlReader.Create(new StringReader(block.ToString()), settings))
            {
                while (reader.Read())
                {
                }
            }

            Assert.IsEmpty(errors, $"{what}: {block.Name} is not valid:\n{string.Join("\n", errors)}\n{block}");
        }
    }

    [TestMethod]
    public async Task TheWsdlDescribesTheMessagesOnTheWire()
    {
        var (app, _, http) = await StartAsync();
        await using (app)
        {
            using HttpResponseMessage response = await http.GetAsync("/shop.svc?wsdl");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual("text/xml", response.Content.Headers.ContentType!.MediaType);
            XDocument wsdl = XDocument.Parse(await response.Content.ReadAsStringAsync());

            // The port type, a binding per SOAP version and the service at the request's address.
            XElement portType = wsdl.Root!.Element(s_wsdl + "portType")!;
            Assert.AreEqual("IShop", (string?)portType.Attribute("name"));
            CollectionAssert.AreEquivalent(new[] { "GetStock", "Split", "Log", "GetPrice", "Reverse" }, portType.Elements(s_wsdl + "operation").Select(o => (string)o.Attribute("name")!).ToArray());
            XElement log = portType.Elements(s_wsdl + "operation").Single(o => (string?)o.Attribute("name") == "Log");
            Assert.IsNull(log.Element(s_wsdl + "output"), "one-way");
            XElement getStock = portType.Elements(s_wsdl + "operation").Single(o => (string?)o.Attribute("name") == "GetStock");
            XNamespace wsam = "http://www.w3.org/2007/05/addressing/metadata";
            Assert.AreEqual(Operation("GetStock").Action, (string?)getStock.Element(s_wsdl + "input")!.Attribute(wsam + "Action"));
            Assert.AreEqual("OutOfStockFault", (string?)getStock.Element(s_wsdl + "fault")!.Attribute("name"));
            Assert.HasCount(2, wsdl.Root.Elements(s_wsdl + "binding"));
            var addresses = wsdl.Root.Element(s_wsdl + "service")!.Elements(s_wsdl + "port").SelectMany(p => p.Elements()).Select(a => (string?)a.Attribute("location")).ToList();
            CollectionAssert.AreEqual(new[] { "http://localhost/shop.svc", "http://localhost/shop.svc" }, addresses);

            // Every message part is a declared element, and what the client and the service write is valid.
            XmlSchemaSet schemas = Schemas(wsdl);
            foreach (XElement part in wsdl.Root.Elements(s_wsdl + "message").Elements(s_wsdl + "part"))
            {
                string[] name = ((string)part.Attribute("element")!).Split(':');
                XNamespace ns = name.Length == 1 ? XNamespace.None : part.GetNamespaceOfPrefix(name[0])!;
                Assert.IsTrue(schemas.GlobalElements.Contains(new System.Xml.XmlQualifiedName(name[^1], ns.NamespaceName)), $"{part} is declared");
            }

            ValidateEnvelope(schemas, SoapSerializer.SerializeRequest(Operation("GetStock"), ["lamp"]), "GetStock request");
            ValidateEnvelope(schemas, SoapSerializer.SerializeReply(Operation("GetStock"), 7), "GetStock reply");
            ValidateEnvelope(schemas, SoapSerializer.SerializeRequest(Operation("Split"), ["a b", null]), "Split request");
            ValidateEnvelope(schemas, SoapSerializer.SerializeReply(Operation("Split"), 1, ["a b", "b"]), "Split reply");
            ValidateEnvelope(schemas, SoapSerializer.SerializeRequest(Operation("Log"), ["entry"]), "Log request");
            ValidateEnvelope(schemas, SoapSerializer.SerializeRequest(Operation("GetPrice"), [new PriceRequest { Customer = "vip", Sku = "lamp" }]), "GetPrice request");
            ValidateEnvelope(schemas, SoapSerializer.SerializeReply(Operation("GetPrice"), new PriceReply { Quote = new PriceQuote { Sku = "lamp", Price = 9m } }), "GetPrice reply");

            // The fault's detail, as the service writes it.
            var request = new HttpRequestMessage(HttpMethod.Post, "/shop.svc")
            {
                Content = new StringContent(SoapSerializer.SerializeRequest(Operation("GetStock"), ["none"]), Encoding.UTF8, "text/xml"),
            };
            request.Headers.TryAddWithoutValidation("SOAPAction", "\"" + Operation("GetStock").Action + "\"");
            using HttpResponseMessage fault = await http.SendAsync(request);
            XElement detail = XElement.Parse(await fault.Content.ReadAsStringAsync()).Descendants("detail").Single().Elements().Single();
            ValidateEnvelope(schemas, $"<e><Body>{detail}</Body></e>", "fault detail");
        }
    }

    [TestMethod]
    public async Task TheWsdlIsPublishedOnRequest()
    {
        var (app, _, http) = await StartAsync(service: o => o.ConfigureWsdl = w =>
        {
            w.Versions = [SoapVersion.Soap12];
            w.ServiceName = "Shop";
            w.UsingAddressing = true;
        });
        await using (app)
        {
            XDocument single = XDocument.Parse(await http.GetStringAsync("/shop.svc?singleWsdl"));
            XElement binding = single.Root!.Elements(s_wsdl + "binding").Single();
            Assert.AreEqual("IShopSoap12", (string?)binding.Attribute("name"));
            Assert.IsNotNull(binding.Element(XNamespace.Get("http://www.w3.org/2006/05/addressing/wsdl") + "UsingAddressing"));
            Assert.AreEqual("Shop", (string?)single.Root.Element(s_wsdl + "service")!.Attribute("name"));

            using HttpResponseMessage plain = await http.GetAsync("/shop.svc");
            Assert.AreEqual(HttpStatusCode.MethodNotAllowed, plain.StatusCode);
        }

        (app, _, http) = await StartAsync(service: o => o.PublishWsdl = false);
        await using (app)
        {
            using HttpResponseMessage response = await http.GetAsync("/shop.svc?wsdl");
            Assert.AreEqual(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }
    }
}
