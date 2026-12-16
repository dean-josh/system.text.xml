using System.Collections.Generic;
using System.Globalization;
using System.IO;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.Compiler;

/// <summary>
/// Compiles a stylesheet: loads its modules (imports and includes), registers the top-level declarations by import
/// precedence, then compiles templates, variables, keys and attribute sets into instructions.
/// </summary>
internal sealed partial class XsltCompiler
{
    public const string XslNamespace = "http://www.w3.org/1999/XSL/Transform";

    private readonly XsltOptions _options;
    private readonly CompiledStylesheet _sheet = new();
    private readonly List<Declaration> _declarations = new();
    private readonly List<string> _loading = new();
    private readonly Dictionary<XmlElementNode, Dictionary<string, string>> _namespaces = new();
    private readonly Dictionary<QName, (GlobalVariable Variable, int Index)> _globals = new();
    private readonly Dictionary<string, (string Prefix, string NamespaceUri, int Precedence)> _aliases = new(StringComparer.Ordinal);
    private readonly List<(TemplateRule Template, Declaration Declaration)> _templates = new();
    private readonly List<(KeyDefinition? Key, Declaration Declaration, QName Name)> _keys = new();
    private readonly List<(AttributeSet Set, Declaration Declaration)> _attributeSetDeclarations = new();
    private readonly List<CallTemplateInstruction> _calls = new();
    private readonly List<(QName Name, XmlElementNode Element)> _attributeSetUses = new();
    private int _nextPrecedence;

    private XsltCompiler(XsltOptions options) => _options = options;

    /// <summary>A top-level element, with the module it is in and its import precedence.</summary>
    private sealed class Declaration(XmlElementNode element, StylesheetModule module, int precedence, int minImportPrecedence, bool forwardsCompatible, bool isSimplified = false)
    {
        public XmlElementNode Element => element;

        public StylesheetModule Module => module;

        public int Precedence => precedence;

        public int MinImportPrecedence => minImportPrecedence;

        public bool ForwardsCompatible => forwardsCompatible;

        /// <summary>A simplified stylesheet: the literal result element that is the whole stylesheet.</summary>
        public bool IsSimplified => isSimplified;
    }

    public static CompiledStylesheet Compile(XmlDocumentNode document, XsltOptions options)
    {
        var compiler = new XsltCompiler(options);
        compiler.LoadModule(new StylesheetModule(document, options.BaseUri));
        compiler.Declare();
        compiler.CompileDeclarations();
        compiler.Finish();
        return compiler._sheet;
    }

    // ------------------------------------------------------------------ errors and helpers

    private static XsltException Error(XmlNode? node, string message)
    {
        long? line = node is not null && node.TryGetLineInfo(out XmlLineInfo info) ? info.LineNumber : null;
        return new XsltException(line is null ? message : $"{message} (stylesheet line {line + 1})") { LineNumber = line };
    }

    private static bool IsXsl(XmlElementNode element, string localName) => element.LocalName == localName && element.GetNamespaceUri() == XslNamespace;

    private static string Required(XmlElementNode element, string attribute) =>
        element.GetAttribute(attribute) ?? throw Error(element, $"{element.Name} needs the '{attribute}' attribute.");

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
                else if (attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal))
                {
                    string prefix = attribute.Key.Substring(6);
                    if (!map.ContainsKey(prefix))
                    {
                        map[prefix] = attribute.Value;
                    }
                }
            }
        }

        _namespaces[element] = map;
        return map;
    }

    /// <summary>A QName attribute value (an unprefixed name is in no namespace).</summary>
    private QName ResolveQName(XmlElementNode element, string value, bool useDefaultNamespace = false)
    {
        value = value.Trim();
        int colon = value.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : value.Substring(0, colon);
        string local = colon < 0 ? value : value.Substring(colon + 1);
        if ((colon >= 0 && !XsltRuntime.IsNCName(prefix)) || !XsltRuntime.IsNCName(local))
        {
            throw Error(element, $"'{value}' is not a valid name.");
        }

        if (prefix.Length == 0)
        {
            return new QName(useDefaultNamespace && Namespaces(element).TryGetValue(string.Empty, out string? defaultNs) ? defaultNs : string.Empty, local);
        }

        if (prefix == "xml")
        {
            return new QName(XmlConstants.XmlNamespace, local);
        }

        return Namespaces(element).TryGetValue(prefix, out string? uri) && uri.Length > 0
            ? new QName(uri, local)
            : throw Error(element, $"The prefix '{prefix}' of '{value}' is not declared.");
    }

    private static bool YesNo(XmlElementNode element, string attribute, bool defaultValue = false) => element.GetAttribute(attribute) switch
    {
        null => defaultValue,
        "yes" => true,
        "no" => false,
        { } other => throw Error(element, $"The '{attribute}' attribute of {element.Name} must be 'yes' or 'no', not '{other}'."),
    };

    // ------------------------------------------------------------------ loading modules (section 2.6)

    private void LoadModule(StylesheetModule module)
    {
        _loading.Add(module.BaseUri?.AbsoluteUri ?? string.Empty);
        try
        {
            LoadModuleCore(module);
        }
        finally
        {
            _loading.RemoveAt(_loading.Count - 1);
        }
    }

    private void LoadModuleCore(StylesheetModule module)
    {
        XmlElementNode root = module.Document.DocumentElement ?? throw new XsltException("The stylesheet has no document element.");
        int minPrecedence = _nextPrecedence;
        var imports = new List<(Uri Uri, XmlElementNode Element)>();
        var declarations = new List<(XmlElementNode Element, StylesheetModule Module, bool ForwardsCompatible)>();
        bool simplified = false;
        if (IsXsl(root, "stylesheet") || IsXsl(root, "transform"))
        {
            Collect(root, module, imports, declarations);
        }
        else if (FindXslAttribute(root, "version") is not null)
        {
            simplified = true; // a literal result element as the whole stylesheet (section 2.3)
        }
        else
        {
            throw Error(root, "The document is not a stylesheet: its element must be xsl:stylesheet or xsl:transform (or a literal result element with xsl:version).");
        }

        foreach ((Uri uri, XmlElementNode element) in imports)
        {
            LoadModule(Load(uri, element));
        }

        int precedence = _nextPrecedence++;
        if (simplified)
        {
            _declarations.Add(new Declaration(root, module, precedence, minPrecedence, FindXslAttribute(root, "version")?.Trim() != "1.0", isSimplified: true));
            return;
        }

        foreach (var declaration in declarations)
        {
            _declarations.Add(new Declaration(declaration.Element, declaration.Module, precedence, minPrecedence, declaration.ForwardsCompatible));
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

    /// <summary>The top-level elements of a stylesheet element, with its includes expanded in place (their imports join the module's).</summary>
    private void Collect(XmlElementNode stylesheet, StylesheetModule module, List<(Uri, XmlElementNode)> imports, List<(XmlElementNode, StylesheetModule, bool)> declarations)
    {
        string version = Required(stylesheet, "version").Trim();
        bool forwardsCompatible = version != "1.0";
        foreach (XmlElementNode child in ChildElements(stylesheet))
        {
            if (IsXsl(child, "import"))
            {
                imports.Add((ResolveUri(Required(child, "href"), module, child), child));
            }
            else if (IsXsl(child, "include"))
            {
                StylesheetModule included = Load(ResolveUri(Required(child, "href"), module, child), child);
                XmlElementNode root = included.Document.DocumentElement ?? throw Error(child, "The included document is empty.");
                if (!IsXsl(root, "stylesheet") && !IsXsl(root, "transform"))
                {
                    throw Error(child, "An included document must be an xsl:stylesheet.");
                }

                string key = included.BaseUri?.AbsoluteUri ?? string.Empty;
                _loading.Add(key);
                Collect(root, included, imports, declarations);
                _loading.RemoveAt(_loading.Count - 1);
            }
            else
            {
                declarations.Add((child, module, forwardsCompatible));
            }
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

        throw Error(element, $"'{href}' is a relative URI: set XsltOptions.BaseUri to resolve it.");
    }

    private StylesheetModule Load(Uri uri, XmlElementNode element)
    {
        if (_loading.Contains(uri.AbsoluteUri))
        {
            throw Error(element, $"'{uri}' imports or includes itself.");
        }

        Stream stream = _options.ResolveDocument?.Invoke(uri)
            ?? throw Error(element, $"'{uri}' cannot be read: set XsltOptions.ResolveDocument (nothing is read without it).");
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
