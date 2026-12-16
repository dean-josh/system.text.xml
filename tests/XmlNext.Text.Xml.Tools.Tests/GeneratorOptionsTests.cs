using Microsoft.CodeAnalysis;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tools.Tests;

// The source generator's handling of [XmlSourceGenerationOptions(Converters = ..., NamespacePrefixes = ...)]: valid values
// compile without warnings, invalid ones are reported (STXGEN009, STXGEN010) and left out.
[TestClass]
public class GeneratorOptionsTests
{
    private const string Usings = """
        #nullable enable
        using System;
        using XmlNext.Text.Xml;
        using XmlNext.Text.Xml.Serialization;

        """;

    private const string Converters = """
        public sealed class GoodConverter : XmlConverter<string>
        {
            public override string? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) => reader.ReadContentAsString();

            public override void Write(Utf8XmlWriter writer, string value, XmlSerializerOptions options) => writer.WriteStringValue(value);
        }

        public sealed class NoDefaultConstructorConverter : XmlConverter<int>
        {
            public NoDefaultConstructorConverter(int unused)
            {
            }

            public override int Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) => 0;

            public override void Write(Utf8XmlWriter writer, int value, XmlSerializerOptions options)
            {
            }
        }

        public abstract class AbstractConverter : XmlConverter<long>
        {
        }

        public class Model
        {
            public string? Name { get; set; }
        }

        """;

    [TestMethod]
    public void ValidOptionsCompileCleanly()
    {
        string code = Usings + Converters + """
            [XmlSourceGenerationOptions(
                Converters = new[] { typeof(GoodConverter) },
                ReferenceHandler = XmlKnownReferenceHandler.Preserve,
                NamespacePrefixes = new[] { "o", "urn:o", "", "urn:default" },
                MaxDepth = 10, IndentCharacter = '\t', IndentSize = 1, NewLine = "\r\n",
                ReadCommentHandling = XmlCommentHandling.Skip, DocumentTypeHandling = XmlDocumentTypeHandling.Allow)]
            [XmlSerializable(typeof(Model))]
            internal partial class GoodContext : XmlSerializerContext
            {
            }
            """;

        GeneratedCode.Compile(code, sourceGenerator: true); // fails on any generator or compiler warning
    }

    [TestMethod]
    public void InvalidConvertersAndPrefixesAreReported()
    {
        string code = Usings + Converters + """
            [XmlSourceGenerationOptions(
                Converters = new[] { typeof(GoodConverter), typeof(string), typeof(NoDefaultConstructorConverter), typeof(AbstractConverter) },
                NamespacePrefixes = new[] { "o" })]
            [XmlSerializable(typeof(Model))]
            internal partial class BadContext : XmlSerializerContext
            {
            }
            """;

        IReadOnlyList<Diagnostic> diagnostics = GeneratedCode.GeneratorDiagnostics(code);
        string all = string.Join("\n", diagnostics);
        List<Diagnostic> converters = diagnostics.Where(d => d.Id == "STXGEN009").ToList();
        Assert.HasCount(3, converters, all);
        Assert.IsTrue(converters.Any(d => d.GetMessage().Contains("'string'", StringComparison.Ordinal) && d.GetMessage().Contains("does not derive from XmlConverter", StringComparison.Ordinal)), all);
        Assert.IsTrue(converters.Any(d => d.GetMessage().Contains("NoDefaultConstructorConverter", StringComparison.Ordinal) && d.GetMessage().Contains("parameterless", StringComparison.Ordinal)), all);
        Assert.IsTrue(converters.Any(d => d.GetMessage().Contains("AbstractConverter", StringComparison.Ordinal) && d.GetMessage().Contains("concrete", StringComparison.Ordinal)), all);
        Assert.AreEqual(1, diagnostics.Count(d => d.Id == "STXGEN010"), all);
        Assert.IsFalse(diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error), all);
    }
}
