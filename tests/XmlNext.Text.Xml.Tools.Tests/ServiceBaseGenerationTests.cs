using System.Reflection;
using System.Text.RegularExpressions;
using XmlNext.Text.Xml.Soap;
using XmlNext.Text.Xml.Soap.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

/// <summary>
/// Service bases generated for WSDL service contracts (<see cref="XmlCodeGeneratorOptions.GenerateServiceBases"/>): an
/// abstract class a service derives from, which dispatches its operations without reflection, and a <c>Map…</c> extension.
/// </summary>
[TestClass]
public class ServiceBaseGenerationTests
{
    /// <summary>A service of <see cref="WsdlImportTests.OrdersWsdl"/>, compiled with the generated code.</summary>
    private const string Implementation = """
        namespace Generated.ServiceBases;

        public sealed class Orders : OrderServiceBase
        {
            public static int Pings;

            public override System.Threading.Tasks.Task<GetOrderResponseMessage> GetOrderAsync(GetOrderRequestMessage request, System.Threading.CancellationToken cancellationToken) =>
                System.Threading.Tasks.Task.FromResult(new GetOrderResponseMessage
                {
                    GetOrderResponse = new GetOrderResponse { Order = new Order { Customer = "Ada #" + request.GetOrder.Id, Total = 12.5m } },
                });

            public override System.Threading.Tasks.Task PingAsync(PingRequestMessage request, System.Threading.CancellationToken cancellationToken)
            {
                System.Threading.Interlocked.Increment(ref Pings);
                return System.Threading.Tasks.Task.CompletedTask;
            }
        }
        """;

    private static string WriteWsdl(string wsdl)
    {
        string directory = Path.Combine(Path.GetTempPath(), "xmlgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "orders.wsdl");
        File.WriteAllText(path, wsdl);
        return path;
    }

    private static async Task<object?> ResultOf(object task)
    {
        await (Task)task;
        return task.GetType().GetProperty("Result")?.GetValue(task);
    }

    [TestMethod]
    public async Task AGeneratedServiceBaseRunsTheServiceOnAnEndpoint()
    {
        var options = new XmlCodeGeneratorOptions { Namespace = "Generated.ServiceBases", GenerateServiceBases = true };
        XmlCodeGenerationResult result = XmlCodeGenerator.Generate([WriteWsdl(WsdlImportTests.OrdersWsdl)], options);
        Assert.Contains("public abstract partial class OrderServiceBase : IOrderService, global::XmlNext.Text.Xml.Soap.ISoapService", result.Code);
        Assembly assembly = GeneratedCode.Compile([("Generated.cs", result.Code), ("Orders.cs", Implementation)], sourceGenerator: true);
        Type Named(string name) => assembly.GetType("Generated.ServiceBases." + name, throwOnError: true)!;
        Type orders = Named("Orders");

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddScoped(orders);
        await using WebApplication app = builder.Build();
        Named("OrderServiceEndpointRouteBuilderExtensions").GetMethod("MapOrderService")!.MakeGenericMethod(orders).Invoke(null, [app, "/orders.svc", null]);
        await app.StartAsync();
        HttpClient http = app.GetTestClient();

        // The generated client calls the generated service.
        object client = Activator.CreateInstance(Named("OrderServiceClient"), http, new SoapClientOptions { Endpoint = new Uri("/orders.svc", UriKind.Relative) })!;
        object request = Activator.CreateInstance(Named("GetOrderRequestMessage"))!;
        object body = Activator.CreateInstance(Named("GetOrder"))!;
        GeneratedCode.Set(body, "Id", 7);
        GeneratedCode.Set(request, "GetOrder", body);
        object? reply = await ResultOf(client.GetType().GetMethod("GetOrderAsync")!.Invoke(client, [request, CancellationToken.None])!);
        object order = GeneratedCode.Get(GeneratedCode.Get(reply!, "GetOrderResponse")!, "Order")!;
        Assert.AreEqual("Ada #7", GeneratedCode.Get(order, "Customer"));

        FieldInfo pings = orders.GetField("Pings")!;
        int before = (int)pings.GetValue(null)!;
        await ResultOf(client.GetType().GetMethod("PingAsync")!.Invoke(client, [Activator.CreateInstance(Named("PingRequestMessage")), CancellationToken.None])!);
        Assert.AreEqual(before + 1, (int)pings.GetValue(null)!);

        // The synchronous contract method runs over the task-based one; the endpoint publishes the WSDL.
        object service = Activator.CreateInstance(orders)!;
        object? direct = Named("IOrderService").GetMethod("GetOrder")!.Invoke(service, [request]);
        Assert.AreEqual("Ada #7", GeneratedCode.Get(GeneratedCode.Get(GeneratedCode.Get(direct!, "GetOrderResponse")!, "Order")!, "Customer"));
        StringAssert.Contains(await http.GetStringAsync("/orders.svc?wsdl"), "urn:orders/IOrderService/GetOrder");

        // An operation of another contract is not dispatched.
        SoapServiceContract other = SoapServiceContract.FromType(typeof(IExportedCalc));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => ((ISoapService)service).InvokeAsync(other.FindOperation("Add")!, [1, 2], default).AsTask());
    }

    [TestMethod]
    public void WcfRpcOperationsWithOutValuesAreSynchronousOverrides()
    {
        var options = new XmlCodeGeneratorOptions { Namespace = "Generated.WcfServiceBase", Wcf = true, GenerateServiceBases = true };
        GeneratedCode code = GeneratedCode.From(options, sourceGenerator: true, ("calc.wsdl", WsdlImportTests.CalculatorWsdl, true));

        Type serviceBase = code.TypeNamed("CalculatorServiceBase");
        Assert.IsTrue(serviceBase.IsAbstract);
        Assert.IsTrue(code.TypeNamed("ICalculator").IsAssignableFrom(serviceBase));
        Assert.IsTrue(typeof(ISoapService).IsAssignableFrom(serviceBase));
        MethodInfo add = serviceBase.GetMethod("AddAsync", [typeof(int), typeof(int), typeof(CancellationToken)])!;
        Assert.IsTrue(add.IsAbstract);

        // Replies with several parts: out parameters and no task-based methods, so only synchronous abstract methods (and
        // a dispatcher that is not async).
        string withOutValues = WsdlImportTests.CalculatorWsdl
            .Replace("""<part name="sum" type="xs:int"/>""", """<part name="sum" type="xs:int"/><part name="carry" type="xs:int"/>""")
            .Replace("""<part name="result" type="tns:pair"/>""", """<part name="result" type="tns:pair"/><part name="count" type="xs:int"/>""");
        var outOptions = new XmlCodeGeneratorOptions { Namespace = "Generated.WcfServiceBaseOut", Wcf = true, GenerateServiceBases = true };
        GeneratedCode outCode = GeneratedCode.From(outOptions, sourceGenerator: true, ("calc.wsdl", withOutValues, true));
        Assert.DoesNotContain("AddAsync", outCode.Code);
        MethodInfo addOut = outCode.TypeNamed("CalculatorServiceBase").GetMethod("Add", [typeof(int), typeof(int), typeof(int).MakeByRefType()])!;
        Assert.IsTrue(addOut.IsAbstract);
        Assert.IsTrue(addOut.GetParameters()[2].IsOut);
    }

    [TestMethod]
    public void ServiceBasesAreOptInAndRegeneratedOnUpdates()
    {
        string wsdl = WriteWsdl(WsdlImportTests.OrdersWsdl);
        string output = Path.Combine(Path.GetDirectoryName(wsdl)!, "Orders.cs");
        string withoutOption = GeneratedCode.From(new XmlCodeGeneratorOptions { Namespace = "Generated.NoServiceBase" }, sourceGenerator: false, ("orders.wsdl", WsdlImportTests.OrdersWsdl, true)).Code;
        Assert.DoesNotContain("OrderServiceBase", withoutOption);
        Assert.DoesNotContain("ISoapService", withoutOption);

        var options = new XmlCodeGeneratorOptions { Namespace = "Generated.ServiceBaseUpdate", GenerateServiceBases = true };
        XmlCodeGenerator.GenerateFiles([wsdl], output, XmlCodeLayout.SingleFile, options).Write();
        Assert.IsEmpty(XmlCodeGenerator.GenerateFiles([wsdl], output, XmlCodeLayout.SingleFile, options).Files, "regenerating changes nothing");

        // A rename of the request message is followed; the base and its extensions are written once.
        File.WriteAllText(output, Regex.Replace(File.ReadAllText(output), @"(?<![""\w])GetOrderRequestMessage(?![""\w])", "OrderQuery"));
        XmlCodeGenerator.GenerateFiles([wsdl], output, XmlCodeLayout.SingleFile, options).Write();
        string code = File.ReadAllText(output);
        Assert.Contains("GetOrderAsync(OrderQuery request, global::System.Threading.CancellationToken cancellationToken);", code);
        Assert.AreEqual(1, Regex.Matches(code, "abstract partial class OrderServiceBase").Count);
        Assert.AreEqual(1, Regex.Matches(code, "static partial class OrderServiceEndpointRouteBuilderExtensions").Count);
        GeneratedCode.FromFiles([wsdl], [output], sourceGenerator: true);

        // Turned off, they are removed.
        options.GenerateServiceBases = false;
        XmlCodeGenerator.GenerateFiles([wsdl], output, XmlCodeLayout.SingleFile, options).Write();
        Assert.DoesNotContain("OrderServiceBase", File.ReadAllText(output));
    }
}
