using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Xml;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Http.Tests;

public class Product
{
    [XmlAttribute]
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public decimal Price { get; set; }
}

[XmlSerializable(typeof(Product))]
[XmlSerializable(typeof(List<Product>), TypeInfoPropertyName = "Products")]
internal partial class HttpXmlContext : XmlSerializerContext
{
}

/// <summary>A handler that records the request (and its body) and answers with <see cref="Respond"/>.</summary>
internal sealed class RecordingHandler : HttpMessageHandler
{
    public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

    public HttpRequestMessage? Request { get; private set; }

    public string? RequestBody { get; private set; }

    public static HttpResponseMessage Xml(string xml, string contentType = "application/xml; charset=utf-8") =>
        Bytes(Encoding.UTF8.GetBytes(xml), contentType);

    public static HttpResponseMessage Bytes(byte[] body, string contentType)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Request = request;
        if (request.Content is not null)
        {
            RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
        }

        return Respond(request);
    }
}

[TestClass]
public class HttpXmlTests
{
    private const string ProductXml = "<Product Id=\"7\"><Name>Lamp</Name><Price>19.5</Price></Product>";

    private static (HttpClient Client, RecordingHandler Handler) CreateClient(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new RecordingHandler { Respond = respond };
        return (new HttpClient(handler) { BaseAddress = new Uri("http://shop.example/") }, handler);
    }

    private static void AssertLamp(Product? product)
    {
        Assert.IsNotNull(product);
        Assert.AreEqual(7, product.Id);
        Assert.AreEqual("Lamp", product.Name);
        Assert.AreEqual(19.5m, product.Price);
    }

    // ------------------------------------------------------------------ GET / DELETE

    [TestMethod]
    public async Task GetDeserializesTheBodyAndAsksForXml()
    {
        var (client, handler) = CreateClient(_ => RecordingHandler.Xml(ProductXml));

        AssertLamp(await client.GetFromXmlAsync<Product>("products/7"));

        Assert.AreEqual(HttpMethod.Get, handler.Request!.Method);
        Assert.AreEqual("http://shop.example/products/7", handler.Request.RequestUri!.ToString());
        Assert.AreEqual("application/xml, text/xml; q=0.9", handler.Request.Headers.Accept.ToString());
    }

    [TestMethod]
    public async Task TheClientsOwnAcceptHeaderIsKept()
    {
        var (client, handler) = CreateClient(_ => RecordingHandler.Xml(ProductXml));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.shop+xml");

        await client.GetFromXmlAsync<Product>(new Uri("products/7", UriKind.Relative));

        Assert.AreEqual("application/vnd.shop+xml", handler.Request!.Headers.Accept.ToString());
    }

    [TestMethod]
    public async Task EveryContractOverloadReadsTheSameValue()
    {
        var (client, _) = CreateClient(_ => RecordingHandler.Xml(ProductXml));

        AssertLamp(await client.GetFromXmlAsync("products/7", HttpXmlContext.Default.Product));
        AssertLamp((Product?)await client.GetFromXmlAsync("products/7", typeof(Product)));
        AssertLamp((Product?)await client.GetFromXmlAsync("products/7", typeof(Product), HttpXmlContext.Default));
        AssertLamp((Product?)await client.GetFromXmlAsync("products/7", typeof(Product), new XmlSerializerOptions()));
        AssertLamp(await client.GetFromXmlAsync<Product>("products/7", new XmlSerializerOptions(), CancellationToken.None));
    }

    [TestMethod]
    public async Task DeleteSendsDeleteAndReadsTheBody()
    {
        var (client, handler) = CreateClient(_ => RecordingHandler.Xml(ProductXml));

        AssertLamp(await client.DeleteFromXmlAsync<Product>("products/7"));

        Assert.AreEqual(HttpMethod.Delete, handler.Request!.Method);
    }

    [TestMethod]
    public async Task AnErrorStatusThrows()
    {
        var (client, _) = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => client.GetFromXmlAsync<Product>("products/8"));
        Assert.AreEqual(HttpStatusCode.NotFound, error.StatusCode);
    }

    // ------------------------------------------------------------------ POST / PUT / PATCH

    [TestMethod]
    public async Task PostSendsTheValueAsUtf8Xml()
    {
        var (client, handler) = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.Created));
        var lamp = new Product { Id = 7, Name = "Lamp", Price = 19.5m };

        using HttpResponseMessage response = await client.PostAsXmlAsync("products", lamp);

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        Assert.AreEqual(HttpMethod.Post, handler.Request!.Method);
        Assert.AreEqual("application/xml; charset=utf-8", handler.Request.Content!.Headers.ContentType!.ToString());
        Assert.AreEqual(XmlSerializer.Serialize(lamp), handler.RequestBody);
        Assert.AreEqual("application/xml, text/xml; q=0.9", handler.Request.Headers.Accept.ToString());
    }

    [TestMethod]
    public async Task PutAndPatchSendTheirMethods()
    {
        var (client, handler) = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        var lamp = new Product { Id = 7, Name = "Lamp" };

        await client.PutAsXmlAsync("products/7", lamp, HttpXmlContext.Default.Product);
        Assert.AreEqual(HttpMethod.Put, handler.Request!.Method);
        Assert.AreEqual(XmlSerializer.Serialize(lamp, HttpXmlContext.Default.Product), handler.RequestBody);

        await client.PatchAsXmlAsync(new Uri("http://shop.example/products/7"), lamp, CancellationToken.None);
        Assert.AreEqual(HttpMethod.Patch, handler.Request!.Method);
    }

    [TestMethod]
    public async Task PostThenReadTheXmlResponse()
    {
        var (client, _) = CreateClient(_ => RecordingHandler.Xml(ProductXml));

        using HttpResponseMessage response = await client.PostAsXmlAsync("products", new Product { Name = "Lamp" });

        AssertLamp(await response.Content.ReadFromXmlAsync<Product>());
    }

    // ------------------------------------------------------------------ XmlContent

    [TestMethod]
    public async Task XmlContentWritesWhatTheSerializerWrites()
    {
        var lamp = new Product { Id = 7, Name = "Lamp", Price = 19.5m };
        var options = new XmlSerializerOptions { WriteXmlDeclaration = true };

        XmlContent content = XmlContent.Create(lamp, MediaTypeHeaderValue.Parse("text/xml"), options);

        Assert.AreSame(lamp, content.Value);
        Assert.AreEqual(typeof(Product), content.ObjectType);
        Assert.AreEqual("text/xml", content.Headers.ContentType!.ToString());
        CollectionAssert.AreEqual(XmlSerializer.SerializeToUtf8Bytes(lamp, options), await content.ReadAsByteArrayAsync());
    }

    [TestMethod]
    public void XmlContentAlsoWritesSynchronously()
    {
        var lamp = new Product { Id = 7, Name = "Lamp" };

        using Stream stream = XmlContent.Create((object)lamp, HttpXmlContext.Default.Product).ReadAsStream();
        using var reader = new StreamReader(stream);

        Assert.AreEqual(XmlSerializer.Serialize(lamp), reader.ReadToEnd());
    }

    [TestMethod]
    public async Task XmlContentOfObjectWritesTheValuesType()
    {
        var lamp = new Product { Id = 7, Name = "Lamp" };

        string body = await XmlContent.Create<object>(lamp).ReadAsStringAsync();

        Assert.AreEqual(XmlSerializer.Serialize(lamp), body);
    }

    [TestMethod]
    public void XmlContentRejectsOtherCharsetsAndMismatchedValues()
    {
        Assert.ThrowsExactly<ArgumentException>(() => XmlContent.Create(new Product(), MediaTypeHeaderValue.Parse("application/xml; charset=utf-16")));
        Assert.ThrowsExactly<ArgumentException>(() => XmlContent.Create("text", typeof(Product)));
        XmlContent.Create(new Product(), MediaTypeHeaderValue.Parse("application/soap+xml; charset=\"UTF-8\""));
    }

    // ------------------------------------------------------------------ encodings

    [TestMethod]
    public async Task ACharsetAppliesToABodyWithoutADeclaredEncoding()
    {
        byte[] latin1 = Encoding.Latin1.GetBytes("<Product Id=\"1\"><Name>Café</Name><Price>1</Price></Product>");
        var (client, _) = CreateClient(_ => RecordingHandler.Bytes(latin1, "application/xml; charset=iso-8859-1"));

        Product? product = await client.GetFromXmlAsync<Product>("products/1");

        Assert.AreEqual("Café", product!.Name);
    }

    [TestMethod]
    public async Task TheDeclaredEncodingWinsOverTheCharset()
    {
        // Declared and sent as ISO-8859-1: converted once, not twice.
        byte[] declared = Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?><Product Id=\"1\"><Name>Café</Name><Price>1</Price></Product>");
        var (client, _) = CreateClient(_ => RecordingHandler.Bytes(declared, "text/xml; charset=iso-8859-1"));
        Assert.AreEqual("Café", (await client.GetFromXmlAsync<Product>("p"))!.Name);

        // UTF-16 with a byte order mark, whatever the header says.
        byte[] utf16 = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("<Product Id=\"1\"><Name>Café</Name><Price>1</Price></Product>")];
        (client, _) = CreateClient(_ => RecordingHandler.Bytes(utf16, "text/xml; charset=iso-8859-1"));
        Assert.AreEqual("Café", (await client.GetFromXmlAsync<Product>("p"))!.Name);
    }

    [TestMethod]
    public async Task AnUnknownCharsetThrows()
    {
        var (client, _) = CreateClient(_ => RecordingHandler.Xml(ProductXml, "application/xml; charset=no-such-charset"));

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => client.GetFromXmlAsync<Product>("products/7"));
    }

    [TestMethod]
    public void OnlyBodiesWithoutAnEncodingOfTheirOwnAreConverted()
    {
        Assert.IsFalse(XmlHttpHelpers.DescribesOwnEncoding("<Product/>"u8));
        Assert.IsFalse(XmlHttpHelpers.DescribesOwnEncoding("<?xml version=\"1.0\"?><Product/>"u8));
        Assert.IsTrue(XmlHttpHelpers.DescribesOwnEncoding("<?xml version=\"1.0\" encoding=\"utf-8\"?><Product/>"u8));
        Assert.IsTrue(XmlHttpHelpers.DescribesOwnEncoding([0xEF, 0xBB, 0xBF, (byte)'<']));
        Assert.IsTrue(XmlHttpHelpers.DescribesOwnEncoding(Encoding.Unicode.GetBytes("<?xml version=\"1.0\"?>")));
        Assert.IsNull(XmlHttpHelpers.GetCharsetEncoding("\"utf-8\""));
        Assert.IsNull(XmlHttpHelpers.GetCharsetEncoding("US-ASCII"));
        Assert.AreEqual(28591, XmlHttpHelpers.GetCharsetEncoding("ISO-8859-1")!.CodePage);
    }

    // ------------------------------------------------------------------ streaming, limits, timeouts

    [TestMethod]
    public async Task ItemsAreReadOneAtATime()
    {
        var products = Enumerable.Range(1, 50).Select(i => new Product { Id = i, Name = $"P{i}" }).ToList();
        string xml = XmlSerializer.Serialize(products, HttpXmlContext.Default.Products);
        var (client, _) = CreateClient(_ => RecordingHandler.Xml(xml));

        var ids = new List<int>();
        await foreach (Product? product in client.GetFromXmlAsAsyncEnumerable("products", HttpXmlContext.Default.Product))
        {
            ids.Add(product!.Id);
        }

        Assert.AreSequenceEqual(Enumerable.Range(1, 50), ids);

        int count = 0;
        await foreach (Product? product in client.GetFromXmlAsAsyncEnumerable<Product>("products"))
        {
            count++;
        }

        Assert.AreEqual(50, count);
    }

    [TestMethod]
    public async Task ABodyOverTheBufferLimitIsRejected()
    {
        var (client, _) = CreateClient(_ =>
        {
            var content = new StreamContent(new NonSeekableStream(Encoding.UTF8.GetBytes(ProductXml)));
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/xml");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content }; // no Content-Length known up front
        });
        client.MaxResponseContentBufferSize = 20;

        await Assert.ThrowsExactlyAsync<HttpRequestException>(() => client.GetFromXmlAsync<Product>("products/7"));

        var (sized, _) = CreateClient(_ => RecordingHandler.Xml(ProductXml)); // Content-Length known: rejected before reading
        sized.MaxResponseContentBufferSize = 20;
        await Assert.ThrowsExactlyAsync<HttpRequestException>(() => sized.GetFromXmlAsync<Product>("products/7"));
    }

    [TestMethod]
    public async Task TheTimeoutCoversReadingTheBody()
    {
        var (client, _) = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallingStream()) });
        client.Timeout = TimeSpan.FromMilliseconds(200);

        var error = await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => client.GetFromXmlAsync<Product>("products/7"));
        Assert.IsInstanceOfType<TimeoutException>(error.InnerException);
    }

    [TestMethod]
    public async Task ContentReadsWithEveryOverload()
    {
        HttpContent content = RecordingHandler.Xml(ProductXml).Content;
        AssertLamp(await content.ReadFromXmlAsync(HttpXmlContext.Default.Product));
        AssertLamp((Product?)await RecordingHandler.Xml(ProductXml).Content.ReadFromXmlAsync(typeof(Product), HttpXmlContext.Default));
        AssertLamp((Product?)await RecordingHandler.Xml(ProductXml).Content.ReadFromXmlAsync(typeof(Product)));
        AssertLamp(await RecordingHandler.Xml(ProductXml).Content.ReadFromXmlAsync<Product>(new XmlSerializerOptions()));
    }

    /// <summary>A body whose length is not known up front.</summary>
    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    /// <summary>A body that sends nothing until it is canceled.</summary>
    private sealed class StallingStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }
}
