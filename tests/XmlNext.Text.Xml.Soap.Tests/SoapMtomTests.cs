using System.IO;
using System.Linq;
using XmlNext.Text.Xml.Serialization;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

[XmlRoot("Document", Namespace = "urn:mtom")]
public class MtomDocument
{
    public string? Name { get; set; }

    public byte[]? Data { get; set; }

    public byte[]? Small { get; set; }
}

/// <summary>MTOM packages (SoapMtom): writing with XOP parts, reading them back, and WCF's package layout.</summary>
[TestClass]
public class SoapMtomTests
{
    private static byte[] Bytes(int length) => Enumerable.Range(0, length).Select(i => (byte)(i * 7)).ToArray();

    private static MtomDocument Document() => new() { Name = "scan", Data = Bytes(5000), Small = Bytes(10) };

    [TestMethod]
    [DataRow(SoapVersion.Soap11)]
    [DataRow(SoapVersion.Soap12)]
    public async Task PackagesRoundTrip(SoapVersion version)
    {
        var options = new SoapSerializerOptions { Version = version };
        SoapMtomMessage message = await SoapMtom.CreateAsync((stream, token) => SoapSerializer.SerializeAsync(stream, new SoapEnvelope<MtomDocument>(Document()), options, token));

        // The large value is a part; the small one stays base64 in the envelope.
        Assert.HasCount(1, message.Parts);
        CollectionAssert.AreEqual(Bytes(5000), message.Parts[0].Data.ToArray());
        string root = Encoding.UTF8.GetString(message.Envelope.ToArray());
        StringAssert.Contains(root, "<xop:Include xmlns:xop=\"http://www.w3.org/2004/08/xop/include\" href=\"cid:");
        StringAssert.Contains(root, Convert.ToBase64String(Bytes(10)));
        Assert.DoesNotContain(Convert.ToBase64String(Bytes(5000)), root);

        string contentType = message.GetContentType(version, "urn:act");
        Assert.IsTrue(SoapMtom.IsMtomContentType(contentType), contentType);
        Assert.IsTrue(SoapMtom.TryGetSoapVersion(contentType, out SoapVersion read, out string? action));
        Assert.AreEqual(version, read);
        Assert.AreEqual(version == SoapVersion.Soap12 ? "urn:act" : null, action);

        using var package = new MemoryStream();
        await message.WriteToAsync(package, version);
        package.Position = 0;
        byte[] envelope = await SoapMtom.ReadAsync(package, contentType);
        SoapEnvelope<MtomDocument> back = await SoapSerializer.DeserializeAsync<MtomDocument>(new MemoryStream(envelope), options);
        Assert.AreEqual("scan", back.Body!.Name);
        CollectionAssert.AreEqual(Bytes(5000), back.Body.Data);
        CollectionAssert.AreEqual(Bytes(10), back.Body.Small);
    }

    [TestMethod]
    public async Task WithoutTheSinkNothingChanges()
    {
        using var plain = new MemoryStream();
        await SoapSerializer.SerializeAsync(plain, new SoapEnvelope<MtomDocument>(Document()));
        StringAssert.Contains(Encoding.UTF8.GetString(plain.ToArray()), Convert.ToBase64String(Bytes(5000)));

        SoapMtomMessage message = await SoapMtom.CreateAsync((stream, token) => SoapSerializer.SerializeAsync(stream, new SoapEnvelope<MtomDocument>(Document()), cancellationToken: token), threshold: 1);
        Assert.HasCount(2, message.Parts, "a threshold of 1 byte sends every binary value as a part");
    }

    [TestMethod]
    public async Task ReadsWcfStylePackages()
    {
        // As WCF writes them: quoted boundary, start parameter, the root part last here, a percent-encoded cid,
        // and a part in base64 transfer encoding.
        byte[] data = Bytes(3000);
        const string boundary = "uuid:6b1c1d9e-0d7a-4f7e-9b0d-3b7a1f2c4d5e+id=1";
        string envelope =
            "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><Document xmlns=\"urn:mtom\"><Name>wcf</Name>" +
            "<Data><xop:Include href=\"cid:http%3A%2F%2Ftempuri.org%2F1%2F638\" xmlns:xop=\"http://www.w3.org/2004/08/xop/include\"/></Data>" +
            "<Small><inc:Include xmlns:inc=\"http://www.w3.org/2004/08/xop/include\" href=\"cid:small@x\"></inc:Include></Small>" +
            "</Document></s:Body></s:Envelope>";
        string text =
            "preamble\r\n" +
            $"--{boundary}\r\nContent-ID: <http://tempuri.org/1/638>\r\nContent-Transfer-Encoding: binary\r\nContent-Type: application/octet-stream\r\n\r\n";
        using var package = new MemoryStream();
        Write(package, text);
        package.Write(data);
        Write(package, $"\r\n--{boundary}\r\nContent-ID: <small@x>\r\nContent-Transfer-Encoding: base64\r\nContent-Type: application/octet-stream\r\n\r\n{Convert.ToBase64String(Bytes(10))}\r\n");
        Write(package, $"--{boundary}\r\nContent-ID: <http://tempuri.org/0>\r\nContent-Transfer-Encoding: 8bit\r\nContent-Type: application/xop+xml;charset=utf-8;type=\"text/xml\"\r\n\r\n{envelope}\r\n--{boundary}--\r\n");
        package.Position = 0;

        string contentType = $"multipart/related; type=\"application/xop+xml\";start=\"<http://tempuri.org/0>\";boundary=\"{boundary}\";start-info=\"text/xml\"";
        byte[] read = await SoapMtom.ReadAsync(package, contentType);
        SoapEnvelope<MtomDocument> back = await SoapSerializer.DeserializeAsync<MtomDocument>(new MemoryStream(read));
        Assert.AreEqual("wcf", back.Body!.Name);
        CollectionAssert.AreEqual(data, back.Body.Data);
        CollectionAssert.AreEqual(Bytes(10), back.Body.Small);
    }

    [TestMethod]
    public async Task BadPackagesAreRejected()
    {
        const string contentType = "multipart/related; type=\"application/xop+xml\"; boundary=b";
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => SoapMtom.ReadAsync(new MemoryStream(), "multipart/related; type=\"application/xop+xml\""));
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => SoapMtom.ReadAsync(Input("no boundary here"), contentType));
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => SoapMtom.ReadAsync(
            Input("--b\r\nContent-ID: <r>\r\n\r\n<a xmlns:x=\"http://www.w3.org/2004/08/xop/include\"><x:Include href=\"cid:missing\"/></a>\r\n--b--\r\n"), contentType));
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => SoapMtom.ReadAsync(Input("--b\r\n\r\n<a/>\r\n--b--\r\n"), contentType, maxLength: 5));
        Assert.IsFalse(SoapMtom.IsMtomContentType("text/xml; charset=utf-8"));
        Assert.IsFalse(SoapMtom.IsMtomContentType("multipart/related; type=\"text/xml\""));
    }

    private static MemoryStream Input(string text) => new(Encoding.UTF8.GetBytes(text));

    private static void Write(Stream stream, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
