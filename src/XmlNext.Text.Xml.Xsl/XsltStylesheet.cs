using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Compiler;
using XmlNext.Text.Xml.Xsl.Output;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl;

/// <summary>
/// A compiled XSLT 1.0 stylesheet: the counterpart of System.Xml's <c>XslCompiledTransform</c>, for XmlNext.Text.Xml's
/// documents. Load it once and reuse it: a stylesheet is immutable and can run transformations on several threads at once.
/// </summary>
/// <remarks>
/// <para><b>Language:</b> all of XSLT 1.0 (templates, modes, imports and includes, keys, numbering, sorting,
/// format-number, attribute sets, namespace aliases, whitespace stripping, the xml, html and text output methods).
/// A stylesheet with a version above 1.0 runs in forwards-compatible mode, as XslCompiledTransform runs it.</para>
/// <para><b>Differences from XslCompiledTransform:</b> there is no <c>msxsl:script</c> and no <c>msxsl:</c> functions;
/// a result tree fragment can be used as a node-set (as in XSLT 1.1 and later); the namespace axis is not supported;
/// text sorts compare with the invariant culture unless <c>lang</c> names one.</para>
/// <para><b>Security:</b> nothing is read from outside the stylesheet unless you say so: <c>xsl:import</c>,
/// <c>xsl:include</c> and <c>document()</c> load only through <see cref="XsltOptions.ResolveDocument"/>, and
/// <c>document()</c> also needs <see cref="XsltOptions.EnableDocumentFunction"/>. Extension functions call only the
/// objects you add to <see cref="XsltArguments"/>.</para>
/// </remarks>
public sealed class XsltStylesheet
{
    private readonly CompiledStylesheet? _compiled;
    private readonly V3.Program3? _program;
    private readonly XsltOptions _options;

    private XsltStylesheet(CompiledStylesheet? compiled, V3.Program3? program, XsltOptions options)
    {
        _compiled = compiled;
        _program = program;
        _options = options;
    }

    /// <summary>Gets the stylesheet's <c>xsl:output</c> settings (merged over its imports).</summary>
    public XsltOutputSettings OutputSettings => _program?.Output ?? _compiled!.Output;

    /// <summary>Compiles a stylesheet from its text.</summary>
    /// <exception cref="XsltException">The stylesheet is not valid XSLT.</exception>
    /// <exception cref="XmlException">The stylesheet is not well-formed XML.</exception>
    public static XsltStylesheet Load(string stylesheet, XsltOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stylesheet);
        return Compile(XmlDocumentNode.Parse(stylesheet, StylesheetParseOptions), options);
    }

    /// <summary>Compiles a stylesheet from UTF-8 (or encoded, with a BOM or declaration) bytes.</summary>
    public static XsltStylesheet Load(ReadOnlySpan<byte> stylesheet, XsltOptions? options = null) =>
        Compile(XmlDocumentNode.Parse(stylesheet, StylesheetParseOptions), options);

    /// <summary>Compiles a stylesheet read from a stream.</summary>
    public static XsltStylesheet Load(Stream stylesheet, XsltOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stylesheet);
        return Compile(XmlDocumentNode.Parse(stylesheet, StylesheetParseOptions), options);
    }

    /// <summary>
    /// Compiles a stylesheet document. Parse it with <see cref="XmlDocumentOptions.PreserveWhitespace"/>, or the
    /// whitespace inside <c>xsl:text</c> is already gone. The document is read, not kept or changed.
    /// </summary>
    public static XsltStylesheet Load(XmlDocumentNode stylesheet, XsltOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stylesheet);
        return Compile(stylesheet, options);
    }

    internal static XmlDocumentOptions StylesheetParseOptions => new() { PreserveWhitespace = true, PreserveLineInfo = true };

    private static XsltStylesheet Compile(XmlDocumentNode document, XsltOptions? options)
    {
        options ??= new XsltOptions();

        // XSLT 1.0 runs on the XPath 1.0 engine (as XslCompiledTransform does); 2.0 and later on XPath 3.1.
        return V3.Compiler3.IsVersion2OrLater(document)
            ? new XsltStylesheet(null, V3.Compiler3.Compile(document, options), options)
            : new XsltStylesheet(XsltCompiler.Compile(document, options), null, options);
    }

    // ------------------------------------------------------------------ transformations

    /// <summary>Transforms <paramref name="input"/> and writes the result to <paramref name="output"/>, encoded as <c>xsl:output</c> says (UTF-8 by default).</summary>
    /// <exception cref="XsltException">The transformation failed (<c>xsl:message terminate="yes"</c>, an error in the stylesheet found while running).</exception>
    public void Transform(XmlDocument input, Stream output, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        WriteTo(ReadOnlyXPathModel.RootOf(input), arguments, output);
    }

    /// <summary>Transforms <paramref name="input"/> and writes the result to <paramref name="output"/>.</summary>
    public void Transform(XmlDocumentNode input, Stream output, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        WriteTo(MutableXPathModel.FromNode(input), arguments, output);
    }

    /// <summary>Transforms <paramref name="input"/> and writes the result as text (the declaration names the writer's encoding).</summary>
    public void Transform(XmlDocument input, TextWriter output, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        WriteTo(ReadOnlyXPathModel.RootOf(input), arguments, output);
    }

    /// <summary>Transforms <paramref name="input"/> and writes the result as text (the declaration names the writer's encoding).</summary>
    public void Transform(XmlDocumentNode input, TextWriter output, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        WriteTo(MutableXPathModel.FromNode(input), arguments, output);
    }

    /// <summary>
    /// Transforms <paramref name="input"/> into <paramref name="writer"/>: the writer's own settings decide the format
    /// (<c>xsl:output</c> does not apply), and <c>disable-output-escaping</c> text is written raw.
    /// </summary>
    public void Transform(XmlDocument input, Utf8XmlWriter writer, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(writer);
        XsltSerializer.WriteTo(Run(ReadOnlyXPathModel.RootOf(input), arguments), writer);
    }

    /// <summary>Transforms <paramref name="input"/> into <paramref name="writer"/> (see the <see cref="XmlDocument"/> overload).</summary>
    public void Transform(XmlDocumentNode input, Utf8XmlWriter writer, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(writer);
        XsltSerializer.WriteTo(Run(MutableXPathModel.FromNode(input), arguments), writer);
    }

    /// <summary>Transforms <paramref name="input"/> and returns the result text (an XML declaration, if written, says utf-16, as for a <see cref="StringWriter"/>).</summary>
    public string TransformToString(XmlDocument input, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        WriteTo(ReadOnlyXPathModel.RootOf(input), arguments, writer);
        return writer.ToString();
    }

    /// <summary>Transforms <paramref name="input"/> and returns the result text.</summary>
    public string TransformToString(XmlDocumentNode input, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        WriteTo(MutableXPathModel.FromNode(input), arguments, writer);
        return writer.ToString();
    }

    /// <summary>
    /// Transforms <paramref name="input"/> into a new document (the result tree). Output settings and
    /// <c>disable-output-escaping</c> do not apply.
    /// </summary>
    /// <exception cref="XsltException">The result is a fragment (several top-level elements, or text, at the top), which a document cannot hold.</exception>
    public XmlDocumentNode TransformToDocument(XmlDocument input, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Run(ReadOnlyXPathModel.RootOf(input), arguments).ToDocument();
    }

    /// <summary>Transforms <paramref name="input"/> into a new document (see the <see cref="XmlDocument"/> overload).</summary>
    public XmlDocumentNode TransformToDocument(XmlDocumentNode input, XsltArguments? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Run(MutableXPathModel.FromNode(input), arguments).ToDocument();
    }

    private bool IsRaw => OutputSettings.Method is XsltOutputMethod.Json or XsltOutputMethod.Adaptive;

    private ResultTree Run(XPathNode input, XsltArguments? arguments)
    {
        if (IsRaw)
        {
            throw new XsltException($"The output method {OutputSettings.Method} makes no tree: transform to a string, a stream or a text writer.") { ErrorCode = "SENR0001" };
        }

        return _program is not null ? V3.Runtime3.Run(_program, _options, input, arguments) : XsltRuntime.Run(_compiled!, _options, input, arguments);
    }

    /// <summary>The json and adaptive methods: the principal result is a sequence, serialized as the method says.</summary>
    private string RunRaw(XPathNode input, XsltArguments? arguments)
    {
        (XPath3.Sequence result, XPathModel model) = V3.Runtime3.RunRaw(_program!, _options, input, arguments);
        var parameters = new XPath3.Serializer.Parameters
        {
            Method = OutputSettings.Method == XsltOutputMethod.Json ? "json" : "adaptive",
            Indent = OutputSettings.Indent ?? false,
        };

        try
        {
            return XPath3.Serializer.Serialize(result, parameters, model);
        }
        catch (XPathException e)
        {
            throw new XsltException(e.Message, e) { ErrorCode = e.ErrorCode };
        }
    }

    private void WriteTo(XPathNode input, XsltArguments? arguments, Stream output)
    {
        if (IsRaw)
        {
            Encoding encoding = XsltSerializer.GetEncoding(OutputSettings.Encoding, out _);
            using var writer = new StreamWriter(output, encoding, 16 * 1024, leaveOpen: true);
            writer.Write(RunRaw(input, arguments));
            return;
        }

        WriteTo(Run(input, arguments), output);
    }

    private void WriteTo(XPathNode input, XsltArguments? arguments, TextWriter output)
    {
        if (IsRaw)
        {
            output.Write(RunRaw(input, arguments));
            output.Flush();
            return;
        }

        WriteTo(Run(input, arguments), output);
    }

    private void WriteTo(ResultTree result, Stream output)
    {
        XsltOutputSettings settings = XsltSerializer.Effective(OutputSettings, result);
        Encoding encoding = XsltSerializer.GetEncoding(settings.Encoding, out string encodingName);
        using var writer = new StreamWriter(output, encoding, 16 * 1024, leaveOpen: true);
        XsltSerializer.Write(result, settings, writer, encodingName);
    }

    private void WriteTo(ResultTree result, TextWriter output)
    {
        XsltOutputSettings settings = XsltSerializer.Effective(OutputSettings, result);
        XsltSerializer.Write(result, settings, output, output.Encoding?.WebName ?? "utf-16");
        output.Flush();
    }
}

/// <summary>The output method of <c>xsl:output</c>.</summary>
public enum XsltOutputMethod
{
    /// <summary>XML.</summary>
    Xml,

    /// <summary>HTML 4: void elements without end tags, script and style unescaped, boolean attributes minimized.</summary>
    Html,

    /// <summary>The text of the result only.</summary>
    Text,

    /// <summary>JSON (XSLT 3.0 and later): the result is a sequence (maps, arrays, atomic values) written as JSON; no tree is built.</summary>
    Json,

    /// <summary>The adaptive method (XSLT 3.0 and later): any sequence, written in a readable form.</summary>
    Adaptive,
}

/// <summary>The settings of <c>xsl:output</c>.</summary>
public sealed class XsltOutputSettings
{
    internal XsltOutputSettings Clone() => (XsltOutputSettings)MemberwiseClone();

    /// <summary>Gets the method, or null when the stylesheet does not say (html when the result's first element is <c>html</c>, else xml).</summary>
    public XsltOutputMethod? Method { get; internal set; }

    /// <summary>Gets the version written in the declaration (default 1.0).</summary>
    public string? Version { get; internal set; }

    /// <summary>Gets the encoding (default UTF-8).</summary>
    public string? Encoding { get; internal set; }

    /// <summary>Gets whether the XML declaration is left out.</summary>
    public bool OmitXmlDeclaration { get; internal set; }

    /// <summary>Gets the standalone declaration, or null for none.</summary>
    public bool? Standalone { get; internal set; }

    /// <summary>Gets the public identifier of the DOCTYPE, or null.</summary>
    public string? DoctypePublic { get; internal set; }

    /// <summary>Gets the system identifier of the DOCTYPE, or null.</summary>
    public string? DoctypeSystem { get; internal set; }

    /// <summary>Gets whether the output is indented (null: the method's default; yes for html).</summary>
    public bool? Indent { get; internal set; }

    /// <summary>Gets the media type, or null.</summary>
    public string? MediaType { get; internal set; }

    /// <summary>Gets the elements whose text is written as CDATA sections, as <c>{namespace}local-name</c>.</summary>
    public IReadOnlyList<string> CDataSectionElements { get; internal set; } = [];
}

/// <summary>How stylesheets are compiled and run.</summary>
public sealed class XsltOptions
{
    /// <summary>
    /// Gets or sets how other documents are read: the stylesheets of <c>xsl:import</c> and <c>xsl:include</c>, and the
    /// documents of <c>document()</c>. It gets an absolute URI and returns the document's bytes (or null when there is no
    /// such document). Without it, nothing is read from outside the stylesheet.
    /// </summary>
    public Func<Uri, Stream?>? ResolveDocument { get; set; }

    /// <summary>Gets or sets the stylesheet's own URI: relative URIs in it are resolved against it.</summary>
    public Uri? BaseUri { get; set; }

    /// <summary>Gets or sets whether <c>document()</c> is allowed (default false, as <c>XsltSettings.EnableDocumentFunction</c>).</summary>
    public bool EnableDocumentFunction { get; set; }

    /// <summary>Gets or sets the deepest nesting of template calls (default 3000): deeper recursion fails with an <see cref="XsltException"/>.</summary>
    public int MaxDepth { get; set; } = 3000;

    /// <summary>Gets or sets the largest document read by <c>document()</c>, <c>xsl:import</c> or <c>xsl:include</c>, in bytes (default 64 MB; 0 for no limit).</summary>
    public long MaxDocumentSize { get; set; } = 64L * 1024 * 1024;
}

/// <summary>The parameters and extension objects of one transformation (the counterpart of <c>XsltArgumentList</c>).</summary>
public sealed class XsltArguments
{
    internal Dictionary<(string Namespace, string Name), object> Parameters { get; } = new();

    internal Dictionary<string, object> ExtensionObjects { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Sets the value of a top-level <c>xsl:param</c>: a string, a boolean, a number, a read-only <see cref="XmlDocument"/>
    /// or <see cref="XmlElement"/>, a mutable <see cref="XmlNode"/>, or a sequence of mutable nodes.
    /// </summary>
    public XsltArguments AddParameter(string name, string namespaceUri, object value)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(namespaceUri);
        ArgumentNullException.ThrowIfNull(value);
        Parameters[(namespaceUri, name)] = value;
        return this;
    }

    /// <summary>Sets the value of a top-level <c>xsl:param</c> in no namespace.</summary>
    public XsltArguments AddParameter(string name, object value) => AddParameter(name, string.Empty, value);

    /// <summary>
    /// Makes the public methods of <paramref name="extension"/> callable from the stylesheet as functions in
    /// <paramref name="namespaceUri"/> (<c>prefix:Method(...)</c>, matched by name and number of arguments).
    /// Arguments arrive as <see cref="string"/>, <see cref="double"/> (or another number type), <see cref="bool"/>, or for
    /// node-sets as copies of the nodes (<see cref="XmlNode"/> or a list of them); results may be the same types.
    /// In 2.0+ stylesheets a function is looked for here when its namespace is not reserved and no stylesheet function has
    /// its name and arity; parameters may also be <see cref="XPathSequence"/> / <see cref="XPathItem"/> / <see cref="object"/>
    /// (the value as it is), other atomic .NET types (<see cref="long"/>, <see cref="decimal"/>, <see cref="DateTimeOffset"/>,
    /// <see cref="DateTime"/>, <see cref="TimeSpan"/>, <see cref="byte"/>[], nullable ones for optional values), and results
    /// anything an XPath 3.1 variable accepts (maps from dictionaries, sequences from enumerables). A missing object or
    /// method is XPST0017 when the call is evaluated, so <c>function-available()</c> can guard it.
    /// </summary>
    [RequiresUnreferencedCode("Extension functions are found and called through reflection.")]
    public XsltArguments AddExtensionObject(string namespaceUri, object extension)
    {
        ArgumentNullException.ThrowIfNull(namespaceUri);
        ArgumentNullException.ThrowIfNull(extension);
        if (namespaceUri.Length == 0)
        {
            throw new ArgumentException("Extension objects need a namespace.", nameof(namespaceUri));
        }

        ExtensionObjects[namespaceUri] = extension;
        return this;
    }

    /// <summary>Gets or sets what receives the text of <c>xsl:message</c> (the counterpart of <c>XsltMessageEncountered</c>).</summary>
    public Action<string>? OnMessage { get; set; }

    /// <summary>
    /// Gets or sets where xsl:result-document writes a secondary result (XSLT 2.0 and later): called with the href, it
    /// returns a new stream, which the transformation writes, serialized, and disposes. Without it xsl:result-document
    /// with an href fails.
    /// </summary>
    public Func<string, Stream?>? OpenResultDocument { get; set; }
}

/// <summary>An error in a stylesheet, found when it is compiled or while it runs (the counterpart of <c>XsltException</c>).</summary>
public class XsltException : Exception
{
    public XsltException()
    {
    }

    public XsltException(string? message) : base(message)
    {
    }

    public XsltException(string? message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>Gets the line of the stylesheet the error is on (zero-based, as the library's other line numbers), when known.</summary>
    public long? LineNumber { get; internal set; }

    /// <summary>Gets the error code of the XSLT or XPath specification (such as <c>XTDE0700</c> or <c>XPTY0004</c>), when the stylesheet is XSLT 2.0 or later.</summary>
    public string? ErrorCode { get; internal set; }
}
