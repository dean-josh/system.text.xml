using System.Diagnostics;
using System.IO;
using System.Numerics;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

// Hostile input: documents built so that reading them would take quadratic time or unbounded memory. Each attack below
// took tens of seconds (or ran out of memory) before the hardening; the time limits are far above what linear reading
// needs, so they only fail when the quadratic behavior is back.

public class SecurityCapture
{
    [XmlAnyElement]
    public List<XmlNode> Extras { get; set; } = [];
}

public class SecurityNumber
{
    public BigInteger Value { get; set; }
}

public class SecurityText
{
    public string? Text { get; set; }
}

[TestClass]
public class SecurityTests
{
    private static readonly TimeSpan Linear = TimeSpan.FromSeconds(5);

    private static int ReadAll(byte[] xml, XmlReaderOptions options = default)
    {
        var reader = new Utf8XmlReader(xml, options);
        int tokens = 0;
        while (reader.Read())
        {
            tokens++;
        }

        return tokens;
    }

    private static void AssertFast(Action action)
    {
        var stopwatch = Stopwatch.StartNew();
        action();
        stopwatch.Stop();
        Assert.IsTrue(stopwatch.Elapsed < Linear, $"Took {stopwatch.Elapsed}: quadratic behavior?");
    }

    [TestMethod]
    public void ManyAttributesAreCheckedInLinearTime()
    {
        var xml = new StringBuilder("<r");
        for (int i = 0; i < 100_000; i++)
        {
            xml.Append(" a").Append(i).Append("=\"1\"");
        }

        byte[] bytes = Encoding.UTF8.GetBytes(xml.Append("/>").ToString());
        AssertFast(() => ReadAll(bytes));
        AssertFast(() => XmlDocument.Parse(bytes).Dispose());
        AssertFast(() => XmlDocumentNode.Parse(bytes));
    }

    [TestMethod]
    public void DuplicateAttributesAreFoundAmongMany()
    {
        foreach (int count in new[] { 15, 16, 17, 40, 1000 })
        {
            foreach (int duplicate in new[] { 0, count / 2, count - 1 })
            {
                var xml = new StringBuilder("<r");
                for (int i = 0; i < count; i++)
                {
                    xml.Append(" a").Append(i).Append("=\"1\"");
                }

                xml.Append(" a").Append(duplicate).Append("=\"2\"/>");
                byte[] bytes = Encoding.UTF8.GetBytes(xml.ToString());
                XmlException error = Assert.ThrowsExactly<XmlException>(() => ReadAll(bytes), $"{count}/{duplicate}");
                Assert.Contains($"'a{duplicate}'", error.Message);
            }

            var unique = new StringBuilder("<r");
            for (int i = 0; i < count; i++)
            {
                unique.Append(" a").Append(i).Append("=\"1\"");
            }

            Assert.IsGreaterThan(0, ReadAll(Encoding.UTF8.GetBytes(unique.Append("/>").ToString())));
        }
    }

    [TestMethod]
    public void AttributeNamesAndValuesAreStillChecked()
    {
        // The start tag scan checks attributes once (vectorized values, colon rules after the name scan); the attribute
        // tokens do not check them again. Every malformed case is still an error, wherever the bad byte is.
        string padding = new('v', 40);
        string[] malformed =
        [
            "<r xmlns:a=\"u\" a:=\"1\"/>",
            "<r :a=\"1\"/>",
            "<r xmlns:a=\"u\" a:b:c=\"1\"/>",
            "<r xmlns:a=\"u\" a:1=\"1\"/>",
            "<r a=\"<\"/>",
            $"<r a=\"{padding}<{padding}\"/>",
            "<r a=\"&x\"/>",
            $"<r a=\"{padding}&x{padding}\"/>",
            "<r a=\"\u0001\"/>",
            $"<r a=\"{padding}\u001F{padding}\"/>",
            $"<r b=\"1\" a=\"{padding}&amp;{padding}\u0008\"/>",
        ];

        for (int n = 0; n < malformed.Length; n++)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(malformed[n]);
            XmlException error = Assert.ThrowsExactly<XmlException>(() => ReadAll(bytes), malformed[n]);
            if (n < 4)
            {
                Assert.IsTrue(error.Message.Contains("is not a valid attribute name", StringComparison.Ordinal), malformed[n]); // the colon rules
            }
        }

        string valid = $"<r xmlns:a=\"urn:a\" a:b=\"x&amp;y\" c=\"{padding}\t{padding}&#x41;\" d=''/>";
        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(valid));
        var values = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.Attribute && !reader.GetName().StartsWith("xmlns", StringComparison.Ordinal))
            {
                values.Add(reader.GetString());
            }
        }

        Assert.AreSequenceEqual(new[] { "x&y", padding + " " + padding + "A", "" }, values);
    }

    [TestMethod]
    public void CollidingNamesAreReadInLinearTime()
    {
        // 20-byte names that differ only in bytes 4-7: the old name hash looked at the length and bytes 0-3, 8-11 and
        // 16-19, so all of these fell into one bucket.
        var xml = new StringBuilder("<r>");
        Span<char> letters = stackalloc char[4];
        for (int i = 0; i < 100_000; i++)
        {
            int n = i;
            for (int j = 0; j < 4; j++)
            {
                letters[j] = (char)('a' + (n % 26));
                n /= 26;
            }

            xml.Append("<abcd").Append(letters).Append("efghmnopijkl/>");
        }

        byte[] bytes = Encoding.UTF8.GetBytes(xml.Append("</r>").ToString());
        AssertFast(() => ReadAll(bytes));
        AssertFast(() => XmlDocument.Parse(bytes).Dispose());
    }

    [TestMethod]
    public void ManyNamespaceDeclarationsResolveInLinearTime()
    {
        var xml = new StringBuilder("<r");
        for (int i = 0; i < 50_000; i++)
        {
            xml.Append(" xmlns:p").Append(i).Append("=\"urn:").Append(i).Append('"');
        }

        for (int i = 0; i < 50_000; i++)
        {
            xml.Append(" p").Append(i).Append(":a=\"1\"");
        }

        byte[] bytes = Encoding.UTF8.GetBytes(xml.Append("><p49999:c/></r>").ToString());
        AssertFast(() => ReadAll(bytes));
        AssertFast(() => XmlDocumentNode.Parse(bytes));
    }

    [TestMethod]
    public void PrefixesResolveAmongManyDeclarations()
    {
        var xml = new StringBuilder("<r xmlns=\"urn:default\"");
        for (int i = 0; i < 40; i++)
        {
            xml.Append(" xmlns:p").Append(i).Append("=\"urn:").Append(i).Append('"');
        }

        xml.Append(" p37:a=\"1\"><p3:c/><d/></r>");
        XmlDocumentNode document = XmlDocumentNode.Parse(xml.ToString());
        XmlElementNode root = document.DocumentElement!;
        Assert.AreEqual("urn:default", root.GetNamespaceUri());
        XmlElementNode[] children = [.. root.Elements()];
        Assert.AreEqual("urn:3", children[0].GetNamespaceUri());
        Assert.AreEqual("urn:default", children[1].GetNamespaceUri());

        var reader = new Utf8XmlReader(Encoding.UTF8.GetBytes(xml.ToString()));
        string? attributeNamespace = null;
        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.Attribute && reader.GetLocalName() == "a")
            {
                attributeNamespace = reader.GetNamespaceUri();
            }
        }

        Assert.AreEqual("urn:37", attributeNamespace);

        string undeclared = xml.ToString().Replace("p37:a", "q:a");
        Assert.ThrowsExactly<XmlException>(() => ReadAll(Encoding.UTF8.GetBytes(undeclared)));
    }

    [TestMethod]
    public void CopiedNamespaceDeclarationsCannotAmplifyTheDocument()
    {
        // A root with 1,000 long namespace declarations, then many small elements each captured as a DOM node, which
        // gets copies of every declaration in scope.
        string uri = "urn:" + new string('x', 500);
        var xml = new StringBuilder("<SecurityCapture");
        for (int i = 0; i < 1000; i++)
        {
            xml.Append(" xmlns:p").Append(i).Append("=\"").Append(uri).Append(i).Append('"');
        }

        xml.Append('>');
        for (int i = 0; i < 20_000; i++)
        {
            xml.Append("<e/>");
        }

        string attack = xml.Append("</SecurityCapture>").ToString();
        XmlException error = Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<SecurityCapture>(attack));
        Assert.Contains("namespace declarations copied", error.Message);
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<SecurityCapture>(new MemoryStream(Encoding.UTF8.GetBytes(attack))));
    }

    [TestMethod]
    public void OrdinaryDocumentsKeepTheirInheritedDeclarations()
    {
        var xml = new StringBuilder("<SecurityCapture");
        for (int i = 0; i < 20; i++)
        {
            xml.Append(" xmlns:p").Append(i).Append("=\"urn:example:namespace:").Append(i).Append('"');
        }

        xml.Append('>');
        for (int i = 0; i < 10_000; i++)
        {
            xml.Append("<p7:e/>");
        }

        string document = xml.Append("</SecurityCapture>").ToString();
        SecurityCapture value = XmlSerializer.Deserialize<SecurityCapture>(document)!;
        Assert.HasCount(10_000, value.Extras);
        Assert.AreEqual("urn:example:namespace:7", ((XmlElementNode)value.Extras[0]).GetNamespaceUri());

        SecurityCapture streamed = XmlSerializer.Deserialize<SecurityCapture>(new MemoryStream(Encoding.UTF8.GetBytes(document)))!;
        Assert.HasCount(10_000, streamed.Extras);
    }

    [TestMethod]
    public void HugeIntegersAreRejected()
    {
        string digits = new('7', BigIntegerDigits);
        SecurityNumber value = XmlSerializer.Deserialize<SecurityNumber>($"<SecurityNumber><Value>-{digits}</Value></SecurityNumber>")!;
        Assert.AreEqual(BigInteger.Parse("-" + digits), value.Value);

        Assert.ThrowsExactly<XmlException>(
            () => XmlSerializer.Deserialize<SecurityNumber>($"<SecurityNumber><Value>{digits}7</Value></SecurityNumber>"));
    }

    private const int BigIntegerDigits = 10_000;

    [TestMethod]
    public void TheLimitsHaveSafeDefaults()
    {
        var options = new XmlSerializerOptions();
        Assert.AreEqual(64 * 1024 * 1024, options.MaxBufferSize);
        Assert.AreEqual(0L, options.MaxDocumentSize);
        Assert.AreEqual(0L, default(XmlDocumentOptions).MaxDocumentSize);

        options.MaxBufferSize = 0;
        options.MaxDocumentSize = 1234;
        var copy = new XmlSerializerOptions(options);
        Assert.AreEqual(0, copy.MaxBufferSize);
        Assert.AreEqual(1234L, copy.MaxDocumentSize);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => options.MaxBufferSize = -1);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => options.MaxDocumentSize = -1);
        var documentOptions = new XmlDocumentOptions();
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => documentOptions.MaxDocumentSize = -1);
    }

    private static byte[] LongText(int length) =>
        Encoding.UTF8.GetBytes("<SecurityText><Text>" + new string('t', length) + "</Text></SecurityText>");

    [TestMethod]
    public async Task OneTokenCannotExceedTheMaximumBufferSize()
    {
        byte[] xml = LongText(1024 * 1024);
        var limited = new XmlSerializerOptions { MaxBufferSize = 64 * 1024 };

        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<SecurityText>(new TrickleStream(xml, 4096), limited));
        await Assert.ThrowsExactlyAsync<XmlException>(
            async () => await XmlSerializer.DeserializeAsync<SecurityText>(new TrickleStream(xml, 4096), limited));

        // The default (64 MB) and no limit (0) read it.
        Assert.HasCount(1024 * 1024, XmlSerializer.Deserialize<SecurityText>(new TrickleStream(xml, 4096))!.Text!);
        var unlimited = new XmlSerializerOptions { MaxBufferSize = 0 };
        Assert.HasCount(1024 * 1024, (await XmlSerializer.DeserializeAsync<SecurityText>(new TrickleStream(xml, 4096), unlimited))!.Text!);

        // A token just under the limit is read (the parser asks for at most the limit, not twice what it has).
        byte[] justUnder = LongText(60 * 1024);
        Assert.HasCount(60 * 1024, XmlSerializer.Deserialize<SecurityText>(new TrickleStream(justUnder, 4096), limited)!.Text!);
        Assert.HasCount(60 * 1024, (await XmlSerializer.DeserializeAsync<SecurityText>(new TrickleStream(justUnder, 4096), limited))!.Text!);

        // In-memory input is not limited.
        Assert.HasCount(1024 * 1024, XmlSerializer.Deserialize<SecurityText>(xml, limited)!.Text!);
    }

    [TestMethod]
    public async Task DocumentsCanBeLimited()
    {
        byte[] xml = LongText(10_000);
        var limited = new XmlSerializerOptions { MaxDocumentSize = 5000 };
        Assert.ThrowsExactly<XmlException>(() => XmlSerializer.Deserialize<SecurityText>(new TrickleStream(xml, 1000), limited));
        await Assert.ThrowsExactlyAsync<XmlException>(
            async () => await XmlSerializer.DeserializeAsync<SecurityText>(new TrickleStream(xml, 1000), limited));

        var exact = new XmlSerializerOptions { MaxDocumentSize = xml.Length };
        Assert.HasCount(10_000, XmlSerializer.Deserialize<SecurityText>(new TrickleStream(xml, 1000), exact)!.Text!);

        var domLimited = new XmlDocumentOptions { MaxDocumentSize = 5000 };
        Assert.ThrowsExactly<XmlException>(() => XmlDocument.Parse(new MemoryStream(xml), domLimited));
        await Assert.ThrowsExactlyAsync<XmlException>(async () => await XmlDocument.ParseAsync(new MemoryStream(xml), domLimited));
        Assert.ThrowsExactly<XmlException>(() => XmlDocumentNode.Parse(new MemoryStream(xml), domLimited));
        Assert.ThrowsExactly<XmlException>(() => XmlNode.Parse(new MemoryStream(xml), domLimited));

        var domExact = new XmlDocumentOptions { MaxDocumentSize = xml.Length };
        using XmlDocument document = XmlDocument.Parse(new MemoryStream(xml), domExact);
        Assert.AreEqual("SecurityText", document.RootElement.LocalName);
    }

    /// <summary>A stream that returns at most <paramref name="chunk"/> bytes per read, as a network stream does.</summary>
    private sealed class TrickleStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, chunk));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, System.Threading.CancellationToken cancellationToken) =>
            base.ReadAsync(buffer, offset, Math.Min(count, chunk), cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, System.Threading.CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer.Slice(0, Math.Min(buffer.Length, chunk)), cancellationToken);

        public override bool CanSeek => false;
    }
}
