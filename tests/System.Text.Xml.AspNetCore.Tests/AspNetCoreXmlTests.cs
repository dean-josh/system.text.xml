using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Xml;
using System.Text.Xml.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace System.Text.Xml.AspNetCore.Tests;

public class Order
{
    [XmlAttribute]
    public int Id { get; set; }

    public string Customer { get; set; } = "";

    public decimal Total { get; set; }
}

public class ValidatedOrder
{
    [Required]
    public string? Customer { get; set; }
}

[XmlSerializable(typeof(Order))]
internal partial class WebXmlContext : XmlSerializerContext
{
}

[ApiController]
[Route("mvc/orders")]
public class OrdersController : ControllerBase
{
    [HttpGet("{id:int}")]
    public ActionResult<Order> Get(int id) => id == 0 ? NotFound() : new Order { Id = id, Customer = "Ada", Total = 12.5m };

    [HttpPost]
    public Order Post(Order order) => new() { Id = order.Id + 1, Customer = order.Customer, Total = order.Total };

    [HttpPost("validated")]
    public IActionResult Validated(ValidatedOrder order) => Ok(order);
}

[TestClass]
public sealed class AspNetCoreXmlTests
{
    private static readonly Order s_lamp = new() { Id = 7, Customer = "Ada", Total = 12.5m };

    private static async Task<(WebApplication App, HttpClient Client)> StartAsync(Action<WebApplicationBuilder>? configure, Action<WebApplication> map)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        map(app);
        await app.StartAsync();
        return (app, app.GetTestClient());
    }

    private static StringContent XmlText(string xml, string mediaType = "application/xml") => new(xml, Encoding.UTF8, mediaType);

    // ------------------------------------------------------------------ minimal APIs

    [TestMethod]
    public async Task XmlResultWritesTheValue()
    {
        var (app, client) = await StartAsync(null, a => a.MapGet("/orders/7", () => XmlResults.Xml(s_lamp)));
        await using (app)
        {
            using HttpResponseMessage response = await client.GetAsync("/orders/7");

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual("application/xml; charset=utf-8", response.Content.Headers.ContentType!.ToString());
            Assert.AreEqual(XmlSerializer.Serialize(s_lamp), await response.Content.ReadAsStringAsync());
        }
    }

    [TestMethod]
    public async Task XmlBodyBindsTheRequest()
    {
        var (app, client) = await StartAsync(null, a => a.MapPost("/orders", (XmlBody<Order> body) =>
        {
            Order order = body.Value!;
            return XmlResults.Xml(new Order { Id = order.Id + 1, Customer = order.Customer, Total = order.Total }, statusCode: StatusCodes.Status201Created);
        }));
        await using (app)
        {
            using HttpResponseMessage response = await client.PostAsXmlAsync("/orders", s_lamp);

            Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
            Order? created = await response.Content.ReadFromXmlAsync<Order>();
            Assert.AreEqual(8, created!.Id);
            Assert.AreEqual("Ada", created.Customer);
        }
    }

    [TestMethod]
    public async Task XmlBodyRejectsOtherContentTypesAndBadXml()
    {
        var (app, client) = await StartAsync(null, a =>
        {
            // What Kestrel and IIS do with a BadHttpRequestException (the test server lets it through).
            a.Use(async (context, next) =>
            {
                try
                {
                    await next(context);
                }
                catch (BadHttpRequestException ex)
                {
                    context.Response.StatusCode = ex.StatusCode;
                }
            });
            a.MapPost("/orders", (XmlBody<Order> body) => XmlResults.Xml(body.Value));
        });
        await using (app)
        {
            using HttpResponseMessage json = await client.PostAsync("/orders", new StringContent("{}", Encoding.UTF8, "application/json"));
            Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, json.StatusCode);

            using HttpResponseMessage bad = await client.PostAsync("/orders", XmlText("<Order Id=\"x\"/>"));
            Assert.AreEqual(HttpStatusCode.BadRequest, bad.StatusCode);
        }
    }

    [TestMethod]
    public async Task RequestAndResponseExtensionsUseGeneratedContracts()
    {
        var (app, client) = await StartAsync(null, a => a.MapPost("/echo", async (HttpContext context) =>
        {
            Order? order = await context.Request.ReadFromXmlAsync(WebXmlContext.Default.Order);
            order!.Total *= 2;
            await context.Response.WriteAsXmlAsync(order, WebXmlContext.Default.Order, "text/xml; charset=utf-8");
        }));
        await using (app)
        {
            using HttpResponseMessage response = await client.PostAsync("/echo", XmlText(XmlSerializer.Serialize(s_lamp), "text/xml"));

            Assert.AreEqual("text/xml; charset=utf-8", response.Content.Headers.ContentType!.ToString());
            Order? doubled = await response.Content.ReadFromXmlAsync(WebXmlContext.Default.Order);
            Assert.AreEqual(25m, doubled!.Total);
        }
    }

    [TestMethod]
    public async Task TheApplicationsOptionsAreUsed()
    {
        var (app, client) = await StartAsync(
            b => b.Services.ConfigureHttpXmlOptions(o => o.SerializerOptions.WriteXmlDeclaration = true),
            a => a.MapGet("/orders/7", () => XmlResults.Xml(s_lamp)));
        await using (app)
        {
            StringAssert.StartsWith(await client.GetStringAsync("/orders/7"), "<?xml");
        }
    }

    [TestMethod]
    public async Task ProblemDetailsAreWrittenAsRfc7807Xml()
    {
        var (app, client) = await StartAsync(null, a => a.MapGet("/conflict", () =>
            XmlResults.Problem(new ProblemDetails { Status = 409, Title = "Out of stock", Extensions = { ["sku"] = "lamp" } })));
        await using (app)
        {
            using HttpResponseMessage response = await client.GetAsync("/conflict");

            Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
            Assert.AreEqual("application/problem+xml; charset=utf-8", response.Content.Headers.ContentType!.ToString());
            Assert.AreEqual(
                "<problem xmlns=\"urn:ietf:rfc:7807\"><status>409</status><title>Out of stock</title><sku>lamp</sku></problem>",
                await response.Content.ReadAsStringAsync());
        }
    }

    [TestMethod]
    public async Task EndpointsDescribeTheirXmlBodies()
    {
        var (app, _) = await StartAsync(null, a => a.MapPost("/orders", (XmlBody<Order> body) => XmlResults.Xml(body.Value)));
        await using (app)
        {
            Endpoint endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).Single(e => e.DisplayName?.Contains("/orders") == true);

            IAcceptsMetadata accepts = endpoint.Metadata.GetMetadata<IAcceptsMetadata>()!;
            Assert.Contains("application/xml", accepts.ContentTypes);
            Assert.AreEqual(typeof(Order), accepts.RequestType);

            IProducesResponseTypeMetadata produces = endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Single(p => p.Type == typeof(Order));
            Assert.AreEqual(200, produces.StatusCode);
            Assert.Contains("application/xml", produces.ContentTypes);
        }
    }

    // ------------------------------------------------------------------ MVC

    private static Task<(WebApplication App, HttpClient Client)> StartMvcAsync() => StartAsync(
        b => b.Services.AddControllers().AddApplicationPart(typeof(OrdersController).Assembly).AddSystemTextXmlFormatters(),
        a => a.MapControllers());

    [TestMethod]
    public async Task MvcAnswersXmlWhenAskedAndJsonOtherwise()
    {
        var (app, client) = await StartMvcAsync();
        await using (app)
        {
            Order? order = await client.GetFromXmlAsync<Order>("/mvc/orders/7"); // Accept: application/xml
            Assert.AreEqual("Ada", order!.Customer);

            using HttpResponseMessage json = await client.GetAsync("/mvc/orders/7");
            Assert.AreEqual("application/json", json.Content.Headers.ContentType!.MediaType);
        }
    }

    [TestMethod]
    public async Task MvcReadsXmlBodies()
    {
        var (app, client) = await StartMvcAsync();
        await using (app)
        {
            using HttpResponseMessage response = await client.PostAsXmlAsync("/mvc/orders", s_lamp);

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual("application/xml", response.Content.Headers.ContentType!.MediaType);
            Assert.AreEqual(8, (await response.Content.ReadFromXmlAsync<Order>())!.Id);
        }
    }

    [TestMethod]
    public async Task MvcReportsMalformedXmlAndValidationErrorsAsProblems()
    {
        var (app, client) = await StartMvcAsync();
        await using (app)
        {
            using var malformed = new HttpRequestMessage(HttpMethod.Post, "/mvc/orders") { Content = XmlText("<Order Id=\"x\"/>") };
            malformed.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/problem+xml"));
            using HttpResponseMessage bad = await client.SendAsync(malformed);
            Assert.AreEqual(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.AreEqual("application/problem+xml", bad.Content.Headers.ContentType!.MediaType);
            StringAssert.Contains(await bad.Content.ReadAsStringAsync(), "<MVC-Errors>");

            using var invalid = new HttpRequestMessage(HttpMethod.Post, "/mvc/orders/validated") { Content = XmlText("<ValidatedOrder/>") };
            invalid.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/problem+xml"));
            using HttpResponseMessage problem = await client.SendAsync(invalid);
            Assert.AreEqual(HttpStatusCode.BadRequest, problem.StatusCode);
            string xml = await problem.Content.ReadAsStringAsync();
            StringAssert.Contains(xml, "<problem xmlns=\"urn:ietf:rfc:7807\">");
            StringAssert.Contains(xml, "<Customer>");
        }
    }
}
