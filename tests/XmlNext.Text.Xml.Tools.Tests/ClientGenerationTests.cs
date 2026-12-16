using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.RegularExpressions;
using XmlNext.Text.Xml.Soap;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Http;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>
/// Client classes generated for WSDL service contracts: a <see cref="SoapClient"/> that implements the contract, with the
/// binding's SOAP version, WS-Addressing and address as its defaults; regenerated from the final code on updates.
/// </summary>
[TestClass]
public class ClientGenerationTests
{
    private const string OrderReply = """
        <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body>
          <GetOrderResponse xmlns="urn:orders"><order><customer>Ada</customer><total>12.5</total></order></GetOrderResponse>
        </soap:Body></soap:Envelope>
        """;

    private static GeneratedCode Generate(string wsdl, XmlCodeGeneratorOptions? options = null) =>
        GeneratedCode.From(options ?? new XmlCodeGeneratorOptions { Namespace = "Generated.Clients" + Guid.NewGuid().ToString("N") }, sourceGenerator: true, ("service.wsdl", wsdl, true));

    private sealed class ReplyHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        /// <summary>The request bodies (read here: the client disposes a request after its call).</summary>
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            Requests.Add(request);
            return reply(request);
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            SendAsync(request, cancellationToken).GetAwaiter().GetResult();
    }

    private static HttpResponseMessage Xml(string envelope, string mediaType = "text/xml")
    {
        var content = new StringContent(envelope, Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType) { CharSet = "utf-8" };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static object CreateClient(GeneratedCode code, string name, HttpMessageHandler handler) =>
        Activator.CreateInstance(code.TypeNamed(name), new HttpClient(handler), null)!;

    private static SoapClientOptions DefaultOptions(GeneratedCode code, string client) =>
        (SoapClientOptions)code.TypeNamed(client).GetMethod("CreateDefaultOptions", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;

    private static object PropertyOfType(object value, string typeName) =>
        value.GetType().GetProperties().Single(p => p.PropertyType.Name == typeName).GetValue(value)!;

    private static object NewRequest(GeneratedCode code, int id)
    {
        object request = code.Create("GetOrderRequestMessage");
        object body = code.Create("GetOrder");
        GeneratedCode.Set(body, "Id", id);
        request.GetType().GetProperties().Single(p => p.PropertyType.Name == "GetOrder").SetValue(request, body);
        return request;
    }

    [TestMethod]
    public async Task TheClientCallsTheServiceWithTheBindingsDefaults()
    {
        GeneratedCode code = Generate(WsdlImportTests.OrdersWsdl);
        Type clientType = code.TypeNamed("OrderServiceClient");
        Assert.IsTrue(code.TypeNamed("IOrderService").IsAssignableFrom(clientType));
        Assert.AreEqual(typeof(SoapClient), clientType.BaseType);
        Assert.AreEqual("http://localhost/orders.svc", clientType.GetField("DefaultEndpoint")!.GetValue(null));

        SoapClientOptions defaults = DefaultOptions(code, "OrderServiceClient");
        Assert.AreEqual("http://localhost/orders.svc", defaults.Endpoint!.ToString());
        var withBase = (SoapClient)Activator.CreateInstance(clientType, new HttpClient { BaseAddress = new Uri("https://orders.example/svc") }, null)!;
        Assert.IsNull(withBase.Options.Endpoint, "the HTTP client's base address is used");
        Assert.IsNull(defaults.SerializerOptions, "SOAP 1.1: the default options");
        Assert.IsNull(defaults.Addressing);

        var handler = new ReplyHandler(_ => Xml(OrderReply));
        object client = CreateClient(code, "OrderServiceClient", handler);
        object request = NewRequest(code, 7);
        MethodInfo getOrderAsync = clientType.GetMethod("GetOrderAsync", [request.GetType(), typeof(CancellationToken)])!;
        var task = (Task)getOrderAsync.Invoke(client, [request, CancellationToken.None])!;
        await task;
        object reply = task.GetType().GetProperty("Result")!.GetValue(task)!;

        object order = GeneratedCode.Get(PropertyOfType(reply, "GetOrderResponse"), "Order")!;
        Assert.AreEqual("Ada", GeneratedCode.Get(order, "Customer"));
        HttpRequestMessage sent = handler.Requests.Single();
        Assert.AreEqual("http://localhost/orders.svc", sent.RequestUri!.ToString());
        Assert.AreEqual("\"urn:orders/IOrderService/GetOrder\"", sent.Headers.GetValues("SOAPAction").Single());
        StringAssert.Contains(handler.Bodies.Single(), "<id>7</id>");
    }

    [TestMethod]
    public void TheContractsMethodsWorkThroughTheInterface()
    {
        GeneratedCode code = Generate(WsdlImportTests.OrdersWsdl);
        var handler = new ReplyHandler(request => request.Headers.GetValues("SOAPAction").Single() == "\"\""
            ? new HttpResponseMessage(HttpStatusCode.Accepted)
            : Xml(OrderReply));
        object client = CreateClient(code, "OrderServiceClient", handler);
        Type contract = code.TypeNamed("IOrderService");
        object request = NewRequest(code, 3);

        object reply = contract.GetMethod("GetOrder")!.Invoke(client, [request])!; // the synchronous method
        Assert.AreEqual("Ada", GeneratedCode.Get(GeneratedCode.Get(PropertyOfType(reply, "GetOrderResponse"), "Order")!, "Customer"));

        object ping = code.Create("PingRequestMessage");
        ((Task)contract.GetMethod("PingAsync")!.Invoke(client, [ping])!).GetAwaiter().GetResult(); // one-way: accepted
        Assert.HasCount(2, handler.Requests);
    }

    [TestMethod]
    public void Soap12AndWsAddressingComeFromTheBinding()
    {
        GeneratedCode calculator = Generate(WsdlImportTests.CalculatorWsdl);
        SoapClientOptions soap12 = DefaultOptions(calculator, "CalculatorClient");
        Assert.AreEqual(SoapVersion.Soap12, soap12.SerializerOptions!.Version);
        Assert.AreEqual("http://localhost/calc", soap12.Endpoint!.ToString());

        string addressed = WsdlImportTests.OrdersWsdl.Replace(
            """<soap:binding transport="http://schemas.xmlsoap.org/soap/http"/>""",
            """<soap:binding transport="http://schemas.xmlsoap.org/soap/http"/><wsaw:UsingAddressing xmlns:wsaw="http://www.w3.org/2006/05/addressing/wsdl"/>""");
        Assert.AreEqual(WsAddressingVersion.WsAddressing10, DefaultOptions(Generate(addressed), "OrderServiceClient").Addressing);
    }

    [TestMethod]
    public void WcfRpcOperationsGetParametersAndOutValues()
    {
        var options = new XmlCodeGeneratorOptions { Namespace = "Generated.WcfClient", Wcf = true };
        GeneratedCode code = Generate(WsdlImportTests.CalculatorWsdl, options);

        Type client = code.TypeNamed("CalculatorClient");
        Assert.IsNotNull(client.GetMethod("AddAsync", [typeof(int), typeof(int), typeof(CancellationToken)]));
        Assert.IsTrue(code.TypeNamed("ICalculator").IsAssignableFrom(client));
    }

    [TestMethod]
    public void NoClientsWithoutTheOptionOrTheContext()
    {
        string withoutClients = Generate(WsdlImportTests.OrdersWsdl, new XmlCodeGeneratorOptions { Namespace = "Generated.NoClients", GenerateClients = false }).Code;
        Assert.DoesNotContain("OrderServiceClient", withoutClients);

        string withoutContext = GeneratedCode.From(new XmlCodeGeneratorOptions { Namespace = "Generated.NoContext" }, sourceGenerator: false, ("service.wsdl", WsdlImportTests.OrdersWsdl, true)).Code;
        Assert.DoesNotContain("OrderServiceClient", withoutContext);
    }

    [TestMethod]
    public void AnOperationRemovedFromTheWsdlIsNotSupportedByTheClient()
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string wsdl = Path.Combine(directory, "orders.wsdl");
        string output = Path.Combine(directory, "Orders.cs");
        var options = new XmlCodeGeneratorOptions { Namespace = "Generated.ClientRemoved" };
        File.WriteAllText(wsdl, WsdlImportTests.OrdersWsdl);
        XmlCodeGenerator.GenerateFiles([wsdl], output, XmlCodeLayout.SingleFile, options).Write();

        string withoutPing = Regex.Replace(WsdlImportTests.OrdersWsdl, @"<wsdl:operation name=""Ping"">.*?</wsdl:operation>", string.Empty, RegexOptions.Singleline);
        File.WriteAllText(wsdl, withoutPing);
        XmlCodeGenerator.GenerateFiles([wsdl], output, XmlCodeLayout.SingleFile, options).Write();

        string code = File.ReadAllText(output);
        Assert.Contains("'PingAsync' is not an operation of the service.", code);
        GeneratedCode compiled = GeneratedCode.FromFiles([wsdl], [output], sourceGenerator: true);
        Assert.IsTrue(compiled.TypeNamed("IOrderService").IsAssignableFrom(compiled.TypeNamed("OrderServiceClient")));
    }

    [TestMethod]
    [DataRow(XmlCodeLayout.SingleFile)]
    [DataRow(XmlCodeLayout.FilePerType)]
    public void UpdatesRegenerateTheClientFromTheEditedContract(XmlCodeLayout layout)
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string wsdl = Path.Combine(directory, "orders.wsdl");
        File.WriteAllText(wsdl, WsdlImportTests.OrdersWsdl);
        string output = layout == XmlCodeLayout.SingleFile ? Path.Combine(directory, "Orders.cs") : Path.Combine(directory, "Orders");
        var options = new XmlCodeGeneratorOptions { Namespace = "Generated.ClientUpdate" + layout };

        XmlCodeGenerator.GenerateFiles([wsdl], output, layout, options).Write();
        string[] Files() => layout == XmlCodeLayout.SingleFile ? [output] : Directory.GetFiles(output, "*.cs");
        Assert.IsTrue(Files().Any(f => File.ReadAllText(f).Contains("partial class OrderServiceClient", StringComparison.Ordinal)));
        Assert.IsEmpty(XmlCodeGenerator.GenerateFiles([wsdl], output, layout, options).Files, "regenerating changes nothing");

        // An IDE rename of the request message, and of the contract.
        foreach (string file in Files())
        {
            string text = File.ReadAllText(file);
            text = Regex.Replace(text, @"(?<![""\w])GetOrderRequestMessage(?![""\w])", "OrderQuery");
            text = Regex.Replace(text, @"(?<![""\w])IOrderService(?![""\w])", "IOrders");
            File.WriteAllText(file, text);
        }

        XmlCodeUpdateResult update = XmlCodeGenerator.GenerateFiles([wsdl], output, layout, options);
        update.Write();
        string all = string.Join("\n", Files().Select(File.ReadAllText));
        Assert.Contains("partial class OrdersClient : global::XmlNext.Text.Xml.Soap.Http.SoapClient, IOrders", all);
        Assert.Contains("GetOrderAsync(OrderQuery request, global::System.Threading.CancellationToken cancellationToken = default)", all);
        Assert.DoesNotContain("OrderServiceClient", all);

        GeneratedCode code = GeneratedCode.FromFiles([wsdl], Files(), sourceGenerator: true);
        Assert.IsTrue(code.TypeNamed("IOrders").IsAssignableFrom(code.TypeNamed("OrdersClient")));
        Assert.IsEmpty(XmlCodeGenerator.GenerateFiles([wsdl], output, layout, options).Files, "stable after the update");
    }
}
