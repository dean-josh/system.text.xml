using System.Collections.Generic;
using System.Globalization;
using System.IO;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;
using Expr = XmlNext.Text.Xml.XPath3.Expr;
using XPath3DecimalFormat = XmlNext.Text.Xml.XPath3.DecimalFormat;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>
/// Compiles an XSLT 2.0/3.0 stylesheet onto the XPath 3.1 engine: loads its modules, declares the top-level elements by
/// import precedence, then compiles templates, functions, variables, keys and attribute sets.
/// </summary>
internal sealed partial class Compiler3
{
    public const string XslNamespace = XsltCompiler.XslNamespace;

    private static readonly char[] s_whitespace = [' ', '\t', '\r', '\n'];

    private readonly XsltOptions _options;
    private readonly Program3 _program = new();
    private readonly List<Declaration> _declarations = new();
    private readonly List<string> _loading = new();
    private readonly Dictionary<XmlElementNode, Dictionary<string, string>> _namespaces = new();
    private readonly Dictionary<QName, Global3> _globals = new();
    private readonly Dictionary<(QName, int), (Function3 Function, FunctionDefinition Definition, int Precedence)> _functions = new();
    private readonly Dictionary<string, (string Prefix, string NamespaceUri, int Precedence)> _aliases = new(StringComparer.Ordinal);
    private readonly List<(Template3 Template, Declaration Declaration)> _templates = new();
    private readonly Dictionary<QName, (Dictionary<int, string> Map, List<QName> Uses)> _characterMaps = new();
    private readonly HashSet<QName> _modeNames = new();
    private readonly Dictionary<QName, OnNoMatch> _modeSettings = new();
    private readonly List<(QName Name, XmlElementNode Element)> _attributeSetUses = new();
    private int _nextPrecedence;

    // The scope of the body being compiled: its local variables and the frame slots in use.
    private List<KeyValuePair<QName, int>> _locals = new();
    private int _nextSlot;
    private int _frameSize;

    private Compiler3(XsltOptions options) => _options = options;

    private sealed class Declaration(XmlElementNode element, StylesheetModule module, int precedence, int minImportPrecedence)
    {
        public XmlElementNode Element => element;

        public StylesheetModule Module => module;

        public int Precedence => precedence;

        public int MinImportPrecedence => minImportPrecedence;
    }

    /// <summary>Whether a stylesheet document is XSLT 2.0 or later (its version attribute is 2.0 or more).</summary>
    public static bool IsVersion2OrLater(XmlDocumentNode document)
    {
        if (document.DocumentElement is not { } root)
        {
            return false;
        }

        string? version = IsXsl(root, "stylesheet") || IsXsl(root, "transform") || IsXsl(root, "package") ? root.GetAttribute("version") : FindXslAttribute(root, "version");
        return version is not null && decimal.TryParse(version.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal v) && v >= 2;
    }

    public static Program3 Compile(XmlDocumentNode document, XsltOptions options)
    {
        var compiler = new Compiler3(options);
        compiler.LoadModule(new StylesheetModule(document, options.BaseUri));
        compiler.Declare();
        compiler.CompileDeclarations();
        compiler.Finish();
        return compiler._program;
    }

    // ------------------------------------------------------------------ errors and helpers

    public static XsltException Error(XmlNode? node, string code, string message)
    {
        long? line = node is not null && node.TryGetLineInfo(out XmlLineInfo info) ? info.LineNumber : null;
        return new XsltException(line is null ? $"{code}: {message}" : $"{code}: {message} (stylesheet line {line + 1})") { LineNumber = line, ErrorCode = code };
    }

    private static long? LineOf(XmlNode node) => node.TryGetLineInfo(out XmlLineInfo info) ? info.LineNumber : null;

    private static bool IsXsl(XmlElementNode element, string localName) => element.LocalName == localName && element.GetNamespaceUri() == XslNamespace;

    private static bool IsXsl(XmlElementNode element) => element.GetNamespaceUri() == XslNamespace;

    private static string Required(XmlElementNode element, string attribute) =>
        element.GetAttribute(attribute) ?? throw Error(element, "XTSE0010", $"{element.Name} needs the '{attribute}' attribute");

    private static IEnumerable<XmlElementNode> ChildElements(XmlElementNode element)
    {
        foreach (XmlNode node in element.ChildNodes)
        {
            if (node is XmlElementNode child)
            {
                yield return child;
            }
        }
    }

    private static string? FindXslAttribute(XmlElementNode element, string localName)
    {
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            int colon = attribute.Key.IndexOf(':');
            if (colon > 0 && attribute.Key.Substring(colon + 1) == localName && attribute.Key.Substring(0, colon) != "xmlns" &&
                element.LookupNamespace(attribute.Key.Substring(0, colon)) == XslNamespace)
            {
                return attribute.Value;
            }
        }

        return null;
    }

    /// <summary>The namespaces in scope of a stylesheet element ("" is the default namespace).</summary>
    private Dictionary<string, string> Namespaces(XmlElementNode element)
    {
        if (_namespaces.TryGetValue(element, out Dictionary<string, string>? map))
        {
            return map;
        }

        map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            foreach (KeyValuePair<string, string> attribute in current.Attributes)
            {
                if (attribute.Key == "xmlns")
                {
                    if (!map.ContainsKey(string.Empty))
                    {
                        map[string.Empty] = attribute.Value;
                    }
                }
                else if (attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal) && !map.ContainsKey(attribute.Key.Substring(6)))
                {
                    map[attribute.Key.Substring(6)] = attribute.Value;
                }
            }
        }

        _namespaces[element] = map;
        return map;
    }

    /// <summary>A QName attribute value (unprefixed: no namespace, unless <paramref name="useDefaultNamespace"/>); EQNames Q{uri}local too.</summary>
    private QName ResolveQName(XmlElementNode element, string value, bool useDefaultNamespace = false)
    {
        value = value.Trim();
        if (value.StartsWith("Q{", StringComparison.Ordinal) && value.IndexOf('}') is int close and > 1)
        {
            return new QName(value.Substring(2, close - 2), value.Substring(close + 1));
        }

        int colon = value.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : value.Substring(0, colon);
        string local = colon < 0 ? value : value.Substring(colon + 1);
        if ((colon >= 0 && !Names.IsNCName(prefix)) || !Names.IsNCName(local))
        {
            throw Error(element, "XTSE0020", $"'{value}' is not a valid name");
        }

        if (prefix.Length == 0)
        {
            return new QName(useDefaultNamespace && Namespaces(element).TryGetValue(string.Empty, out string? d) ? d : string.Empty, local);
        }

        if (prefix == "xml")
        {
            return new QName(XmlConstants.XmlNamespace, local);
        }

        return Namespaces(element).TryGetValue(prefix, out string? uri) && uri.Length > 0
            ? new QName(uri, local)
            : throw Error(element, "XTSE0280", $"the prefix '{prefix}' of '{value}' is not declared");
    }

    private static bool YesNo(XmlElementNode element, string attribute, bool defaultValue = false) => element.GetAttribute(attribute)?.Trim() switch
    {
        null => defaultValue,
        "yes" or "true" or "1" => true,
        "no" or "false" or "0" => false,
        { } other => throw Error(element, "XTSE0020", $"the '{attribute}' attribute of {element.Name} must be 'yes' or 'no', not '{other}'"),
    };

    // ------------------------------------------------------------------ expressions

    /// <summary>The namespaces for XPath: the element's prefixes, with xpath-default-namespace as the default element namespace.</summary>
    private Dictionary<string, string> XPathNamespaces(XmlElementNode element)
    {
        var namespaces = new Dictionary<string, string>(Namespaces(element), StringComparer.Ordinal);
        namespaces.Remove(string.Empty);
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            string? value = IsXsl(current) ? current.GetAttribute("xpath-default-namespace") : FindXslAttribute(current, "xpath-default-namespace");
            if (value is not null)
            {
                if (value.Length > 0)
                {
                    namespaces[string.Empty] = value;
                }

                break;
            }
        }

        return namespaces;
    }

    private StaticContext NewStaticContext(XmlElementNode element)
    {
        Dictionary<string, string> namespaces = XPathNamespaces(element);
        return new StaticContext(namespaces, new Host3(this, _locals.ToArray(), Namespaces(element)));
    }

    public XExpr CompileExpr(string text, XmlElementNode element)
    {
        try
        {
            Expr expr = Parser.Parse(text, NewStaticContext(element), out int frameSize);
            return new XExpr(expr, frameSize, text);
        }
        catch (XPathException e)
        {
            throw Error(element, e.ErrorCode ?? "XPST0003", $"'{text}': {e.Message}");
        }
    }

    public Pattern3 CompilePattern(string text, XmlElementNode element)
    {
        try
        {
            Expr expr = Parser.Parse(text, NewStaticContext(element), out int frameSize);
            return new Pattern3(expr, frameSize, text);
        }
        catch (XPathException e)
        {
            throw Error(element, "XTSE0340", $"'{text}' is not a valid pattern: {e.Message}");
        }
    }

    private SequenceType? CompileType(XmlElementNode element)
    {
        if (element.GetAttribute("as") is not { } text)
        {
            return null;
        }

        try
        {
            return Parser.ParseSequenceType(text, NewStaticContext(element));
        }
        catch (XPathException e)
        {
            throw Error(element, "XTSE0020", $"'{text}' is not a valid sequence type: {e.Message}");
        }
    }

    /// <summary>An attribute value template: text with {expressions}; '{{' and '}}' are literal braces.</summary>
    public Avt CompileAvt(string value, XmlElementNode element)
    {
        if (value.IndexOf('{') < 0 && value.IndexOf('}') < 0)
        {
            return Avt.Constant(value);
        }

        var parts = new List<object>();
        var text = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '{' && i + 1 < value.Length && value[i + 1] == '{')
            {
                text.Append('{');
                i++;
            }
            else if (c == '}' && i + 1 < value.Length && value[i + 1] == '}')
            {
                text.Append('}');
                i++;
            }
            else if (c == '{')
            {
                int end = FindAvtEnd(value, i + 1) ?? throw Error(element, "XTSE0350", $"'{value}': a '{{' has no matching '}}'");
                if (text.Length > 0)
                {
                    parts.Add(text.ToString());
                    text.Clear();
                }

                parts.Add(CompileExpr(value.Substring(i + 1, end - i - 1), element));
                i = end;
            }
            else if (c == '}')
            {
                throw Error(element, "XTSE0370", $"'{value}': a '}}' must be doubled");
            }
            else
            {
                text.Append(c);
            }
        }

        if (text.Length > 0)
        {
            parts.Add(text.ToString());
        }

        return new Avt(parts.ToArray());
    }

    /// <summary>The closing brace of an expression in an AVT, skipping string literals and nested braces.</summary>
    private static int? FindAvtEnd(string value, int start)
    {
        int depth = 0;
        for (int i = start; i < value.Length; i++)
        {
            char c = value[i];
            if (c is '"' or '\'')
            {
                int close = value.IndexOf(c, i + 1);
                if (close < 0)
                {
                    return null;
                }

                i = close;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                if (depth-- == 0)
                {
                    return i;
                }
            }
        }

        return null;
    }

    private Avt? OptionalAvt(XmlElementNode element, string attribute) =>
        element.GetAttribute(attribute) is { } value ? CompileAvt(value, element) : null;

    private XExpr? OptionalExpr(XmlElementNode element, string attribute) =>
        element.GetAttribute(attribute) is { } value ? CompileExpr(value, element) : null;

    public Global3? FindGlobal(QName name) => _globals.TryGetValue(name, out Global3? global) ? global : null;

    public Program3 Program => _program;

    public FunctionDefinition? FindFunction(QName name, int arity) =>
        _functions.TryGetValue((name, arity), out var entry) ? entry.Definition : null;

    // ------------------------------------------------------------------ scopes

    /// <summary>Starts a new frame (a template, function, global variable, key or attribute set).</summary>
    private (List<KeyValuePair<QName, int>> Locals, int Next, int Size) NewFrame()
    {
        var saved = (_locals, _nextSlot, _frameSize);
        _locals = new List<KeyValuePair<QName, int>>();
        _nextSlot = 0;
        _frameSize = 0;
        return saved;
    }

    private int EndFrame((List<KeyValuePair<QName, int>> Locals, int Next, int Size) saved)
    {
        int size = _frameSize;
        (_locals, _nextSlot, _frameSize) = saved;
        return size;
    }

    private int Declare(QName name)
    {
        int slot = _nextSlot++;
        _frameSize = Math.Max(_frameSize, _nextSlot);
        _locals.Add(new KeyValuePair<QName, int>(name, slot));
        return slot;
    }

    // ------------------------------------------------------------------ loading modules

    private void LoadModule(StylesheetModule module)
    {
        _loading.Add(module.BaseUri?.AbsoluteUri ?? string.Empty);
        try
        {
            XmlElementNode root = module.Document.DocumentElement ?? throw new XsltException("The stylesheet has no document element.");
            int minPrecedence = _nextPrecedence;
            var imports = new List<(Uri Uri, XmlElementNode Element)>();
            var declarations = new List<(XmlElementNode Element, StylesheetModule Module)>();
            if (IsXsl(root, "stylesheet") || IsXsl(root, "transform") || IsXsl(root, "package"))
            {
                Collect(root, module, imports, declarations);
            }
            else if (FindXslAttribute(root, "version") is not null)
            {
                // A simplified stylesheet: the literal result element is the template for '/'.
                int p = _nextPrecedence++;
                var template = new Template3 { Precedence = p, MinImportPrecedence = minPrecedence, Line = LineOf(root) };
                template.Modes.Add(QName.None);
                _templates.Add((template, new Declaration(root, module, p, minPrecedence)));
                return;
            }
            else
            {
                throw Error(root, "XTSE0150", "the document is not a stylesheet: its element must be xsl:stylesheet or xsl:transform (or a literal result element with xsl:version)");
            }

            foreach ((Uri uri, XmlElementNode element) in imports)
            {
                LoadModule(Load(uri, element));
            }

            int precedence = _nextPrecedence++;
            foreach ((XmlElementNode element, StylesheetModule m) in declarations)
            {
                _declarations.Add(new Declaration(element, m, precedence, minPrecedence));
            }
        }
        finally
        {
            _loading.RemoveAt(_loading.Count - 1);
        }
    }

    private void Collect(XmlElementNode stylesheet, StylesheetModule module, List<(Uri, XmlElementNode)> imports, List<(XmlElementNode, StylesheetModule)> declarations)
    {
        Required(stylesheet, "version");
        foreach (XmlElementNode child in ChildElements(stylesheet))
        {
            if (UseWhenFalse(child))
            {
                continue;
            }

            if (IsXsl(child, "import"))
            {
                imports.Add((ResolveUri(Required(child, "href"), module, child), child));
            }
            else if (IsXsl(child, "include"))
            {
                StylesheetModule included = Load(ResolveUri(Required(child, "href"), module, child), child);
                XmlElementNode root = included.Document.DocumentElement ?? throw Error(child, "XTSE0165", "the included document is empty");
                if (!IsXsl(root, "stylesheet") && !IsXsl(root, "transform"))
                {
                    throw Error(child, "XTSE0165", "an included document must be an xsl:stylesheet");
                }

                _loading.Add(included.BaseUri?.AbsoluteUri ?? string.Empty);
                Collect(root, included, imports, declarations);
                _loading.RemoveAt(_loading.Count - 1);
            }
            else
            {
                declarations.Add((child, module));
            }
        }
    }

    /// <summary>[xsl:]use-when (static: only system-property(), element-available(), function-available() and constants make sense).</summary>
    private bool UseWhenFalse(XmlElementNode element)
    {
        string? text = IsXsl(element) ? element.GetAttribute("use-when") : FindXslAttribute(element, "use-when");
        if (text is null)
        {
            return false;
        }

        try
        {
            Expr expr = Parser.Parse(text, new StaticContext(XPathNamespaces(element), new Host3(this, [], Namespaces(element))), out int frameSize);
            var environment = new Environment3(new MultiTreeModel());
            return !expr.EffectiveBoolean(new DynamicContext(environment, frameSize == 0 ? [] : new Sequence?[frameSize]));
        }
        catch (XPathException e)
        {
            throw Error(element, "XTSE0020", $"use-when '{text}': {e.Message}");
        }
    }

    private Uri ResolveUri(string href, StylesheetModule module, XmlElementNode element)
    {
        if (Uri.TryCreate(href, UriKind.Absolute, out Uri? absolute))
        {
            return absolute!;
        }

        if (module.BaseUri is { IsAbsoluteUri: true } baseUri)
        {
            return new Uri(baseUri, href);
        }

        throw Error(element, "XTSE0165", $"'{href}' is a relative URI: set XsltOptions.BaseUri to resolve it");
    }

    private StylesheetModule Load(Uri uri, XmlElementNode element)
    {
        if (_loading.Contains(uri.AbsoluteUri))
        {
            throw Error(element, "XTSE0180", $"'{uri}' imports or includes itself");
        }

        Stream stream = _options.ResolveDocument?.Invoke(uri)
            ?? throw Error(element, "XTSE0165", $"'{uri}' cannot be read: set XsltOptions.ResolveDocument (nothing is read without it)");
        XmlDocumentNode document;
        using (stream)
        {
            XmlDocumentOptions parse = XsltStylesheet.StylesheetParseOptions;
            parse.MaxDocumentSize = _options.MaxDocumentSize;
            document = XmlDocumentNode.Parse(stream, parse);
        }

        return new StylesheetModule(document, uri);
    }
}
