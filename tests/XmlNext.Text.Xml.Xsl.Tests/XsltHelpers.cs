using System.Text.RegularExpressions;
using XmlNext.Text.Xml.Nodes;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StxDocument = XmlNext.Text.Xml.XmlDocument;
using SystemXmlReader = System.Xml.XmlReader;
using SystemXmlReaderSettings = System.Xml.XmlReaderSettings;
using SystemXmlResolver = System.Xml.XmlResolver;
using XslCompiledTransform = System.Xml.Xsl.XslCompiledTransform;
using XsltArgumentList = System.Xml.Xsl.XsltArgumentList;
using XsltSettings = System.Xml.Xsl.XsltSettings;

namespace XmlNext.Text.Xml.Xsl.Tests;

/// <summary>Runs a stylesheet with XmlNext.Text.Xml.Xsl and with System.Xml's XslCompiledTransform, and compares the results.</summary>
internal static class XsltHelpers
{
    public const string BaseUri = "http://example.org/xsl/main.xsl";

    /// <summary>Documents the resolvers serve (absolute URI → text).</summary>
    public sealed class Files : Dictionary<string, string>
    {
        public Stream? Open(Uri uri) => TryGetValue(uri.AbsoluteUri, out string? text) ? new MemoryStream(Encoding.UTF8.GetBytes(text)) : null;
    }

    private sealed class DictionaryResolver(Files files) : SystemXmlResolver
    {
        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn) =>
            files.Open(absoluteUri) ?? throw new FileNotFoundException(absoluteUri.ToString());
    }

    public static string Ours(string xslt, string xml, XsltArguments? arguments = null, Files? files = null, bool documentFunction = false, bool mutableInput = false)
    {
        var options = new XsltOptions { BaseUri = new Uri(BaseUri), EnableDocumentFunction = documentFunction, ResolveDocument = files is null ? null : files.Open };
        XsltStylesheet stylesheet = XsltStylesheet.Load(xslt, options);
        if (mutableInput)
        {
            return stylesheet.TransformToString(XmlDocumentNode.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true }), arguments);
        }

        using StxDocument input = StxDocument.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true });
        return stylesheet.TransformToString(input, arguments);
    }

    public static string Theirs(string xslt, string xml, XsltArgumentList? arguments = null, Files? files = null, bool documentFunction = false)
    {
        var transform = new XslCompiledTransform();
        using (SystemXmlReader reader = SystemXmlReader.Create(new StringReader(xslt), new SystemXmlReaderSettings(), BaseUri))
        {
            transform.Load(reader, new XsltSettings(documentFunction, enableScript: false), files is null ? null : new DictionaryResolver(files));
        }

        // From a reader (XslCompiledTransform cannot strip whitespace from a loaded XmlDocument), through a writer with the
        // stylesheet's settings and a resolver (for document()); newlines kept as they are.
        using SystemXmlReader input = SystemXmlReader.Create(new StringReader(xml));
        using var text = new StringWriter();
        System.Xml.XmlWriterSettings settings = transform.OutputSettings!.Clone();
        settings.NewLineHandling = System.Xml.NewLineHandling.None;
        using (System.Xml.XmlWriter writer = System.Xml.XmlWriter.Create(text, settings))
        {
            transform.Transform(input, arguments, writer, files is null ? null : new DictionaryResolver(files));
        }

        return text.ToString();
    }

    /// <summary>The two results as XML infosets: element and attribute names (expanded) and values, text, comments, PIs; namespace declarations and prefixes ignored.</summary>
    public static void AssertSameXml(string expected, string actual, string? message = null)
    {
        XElement e = Normalize(expected);
        XElement a = Normalize(actual);
        if (!XNode.DeepEquals(e, a))
        {
            Assert.Fail($"{message}{Environment.NewLine}Expected (XslCompiledTransform):{Environment.NewLine}{expected}{Environment.NewLine}Actual:{Environment.NewLine}{actual}");
        }
    }

    private static XElement Normalize(string xml)
    {
        string body = Regex.Replace(xml, @"^\s*<\?xml[^>]*\?>", string.Empty);
        body = Regex.Replace(body, @"<!DOCTYPE[^>]*>", string.Empty);
        XElement wrapper = XElement.Parse("<wrapper>" + body + "</wrapper>", LoadOptions.PreserveWhitespace);
        foreach (XElement element in wrapper.DescendantsAndSelf())
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
            var sorted = element.Attributes().OrderBy(a => a.Name.NamespaceName, StringComparer.Ordinal).ThenBy(a => a.Name.LocalName, StringComparer.Ordinal).ToList();
            element.ReplaceAttributes(sorted);
        }

        return wrapper;
    }

    /// <summary>Runs both and compares as XML.</summary>
    public static void Compare(string xslt, string xml, string? message = null)
    {
        string expected = Theirs(xslt, xml);
        AssertSameXml(expected, Ours(xslt, xml), message);
        AssertSameXml(expected, Ours(xslt, xml, mutableInput: true), (message ?? string.Empty) + " (mutable input)");
    }

    /// <summary>Runs both and compares the text exactly (text and html output).</summary>
    public static void CompareText(string xslt, string xml, string? message = null)
    {
        string expected = Theirs(xslt, xml);
        Assert.AreEqual(expected, Ours(xslt, xml), message);
    }

    public static string Stylesheet(string body, string extraNamespaces = "") =>
        $"<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"{extraNamespaces}>{body}</xsl:stylesheet>";
}
