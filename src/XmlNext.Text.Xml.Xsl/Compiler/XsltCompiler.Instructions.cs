using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.Compiler;

/// <summary>The local variables in scope while a template (or a global variable's content) is compiled: name and frame slot.</summary>
internal sealed class LocalScope
{
    private readonly List<(QName Name, int Slot)> _variables = new();

    public int FrameSize { get; private set; }

    public int Count => _variables.Count;

    public void Restore(int count) => _variables.RemoveRange(count, _variables.Count - count);

    public bool TryFind(QName name, out int slot)
    {
        for (int i = _variables.Count - 1; i >= 0; i--)
        {
            if (_variables[i].Name.Equals(name))
            {
                slot = _variables[i].Slot;
                return true;
            }
        }

        slot = -1;
        return false;
    }

    public int Add(QName name)
    {
        int slot = FrameSize++;
        _variables.Add((name, slot));
        return slot;
    }
}

internal sealed partial class XsltCompiler
{
    /// <summary>What XSLT adds to an expression: its variables and functions (section 12).</summary>
    private sealed class ExpressionContext(XsltCompiler compiler, LocalScope scope, StylesheetModule module, IReadOnlyDictionary<string, string> namespaces, XmlElementNode element)
        : IXPathCompileContext
    {
        public Expr Variable(string namespaceUri, string localName, Func<string, XPathException> error)
        {
            var name = new QName(namespaceUri, localName);
            if (scope.TryFind(name, out int slot))
            {
                return new LocalVariableExpr(slot, name);
            }

            return compiler._globals.TryGetValue(name, out var globalVariable)
                ? new GlobalVariableExpr(globalVariable.Index)
                : throw error($"the variable or parameter '{name}' is not declared");
        }

        public Expr? Function(string namespaceUri, string localName, List<Expr> args, Func<string, XPathException> error)
        {
            if (namespaceUri.Length > 0)
            {
                return namespaceUri == XslNamespace
                    ? throw error($"unknown function 'xsl:{localName}'")
                    : new ExtensionFunctionExpr(namespaceUri, localName, args.ToArray());
            }

            void Count(int min, int max)
            {
                if (args.Count < min || args.Count > max)
                {
                    throw error($"wrong number of arguments for '{localName}()'");
                }
            }

            switch (localName)
            {
                case "current":
                    Count(0, 0);
                    return new CurrentExpr();
                case "key":
                    Count(2, 2);
                    var key = new KeyExpr(args[0], args[1], namespaces);
                    if (key.ConstantName is { } keyName)
                    {
                        compiler._keyNameUses.Add((keyName, element));
                    }

                    return key;
                case "document":
                    Count(1, 2);
                    return new DocumentExpr(args[0], args.Count > 1 ? args[1] : null, module, module.BaseUri ?? compiler._options.BaseUri);
                case "format-number":
                    Count(2, 3);
                    return new FormatNumberExpr(args[0], args[1], args.Count > 2 ? args[2] : null, namespaces);
                case "generate-id":
                    Count(0, 1);
                    return new GenerateIdExpr(args.Count > 0 ? args[0] : null);
                case "system-property":
                    Count(1, 1);
                    return new SystemPropertyExpr(args[0], namespaces);
                case "element-available":
                case "function-available":
                    Count(1, 1);
                    return new AvailableExpr(args[0], namespaces, localName == "function-available");
                case "unparsed-entity-uri":
                    Count(1, 1);
                    return new UnparsedEntityUriExpr(args[0]);
                default:
                    return null; // a core function
            }
        }
    }

    private Expr CompileExpression(string text, XmlElementNode element, LocalScope scope, StylesheetModule module)
    {
        Dictionary<string, string> namespaces = Namespaces(element);
        try
        {
            return XPathParser.Parse(text, namespaces, new ExpressionContext(this, scope, module, namespaces, element));
        }
        catch (XPathException ex)
        {
            throw Error(element, ex.Message);
        }
    }

    private Pattern CompilePattern(string text, XmlElementNode element, StylesheetModule module)
    {
        Expr expr = CompileExpression(text, element, new LocalScope(), module);
        return Pattern.Create(expr, text, message => Error(element, message));
    }

    /// <summary>An attribute value template.</summary>
    private Avt CompileAvt(string value, XmlElementNode element, LocalScope scope, StylesheetModule module)
    {
        var parts = new List<object>();
        var literal = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '{')
            {
                if (i + 1 < value.Length && value[i + 1] == '{')
                {
                    literal.Append('{');
                    i++;
                    continue;
                }

                int end = i + 1;
                while (end < value.Length && value[end] != '}')
                {
                    if (value[end] is '\'' or '"')
                    {
                        int close = value.IndexOf(value[end], end + 1);
                        end = close < 0 ? value.Length : close;
                    }

                    end++;
                }

                if (end >= value.Length)
                {
                    throw Error(element, $"The attribute value template '{value}' has a '{{' without its '}}'.");
                }

                if (literal.Length > 0)
                {
                    parts.Add(literal.ToString());
                    literal.Clear();
                }

                parts.Add(CompileExpression(value.Substring(i + 1, end - i - 1), element, scope, module));
                i = end;
            }
            else if (c == '}')
            {
                if (i + 1 < value.Length && value[i + 1] == '}')
                {
                    i++;
                }
                else
                {
                    throw Error(element, $"The attribute value template '{value}' has a '}}' that must be doubled ('}}}}').");
                }

                literal.Append('}');
            }
            else
            {
                literal.Append(c);
            }
        }

        if (literal.Length > 0 || parts.Count == 0)
        {
            parts.Add(literal.ToString());
        }

        return new Avt(parts);
    }

    private Avt? OptionalAvt(XmlElementNode element, string attribute, LocalScope scope, StylesheetModule module) =>
        element.GetAttribute(attribute) is { } value ? CompileAvt(value, element, scope, module) : null;

    // ------------------------------------------------------------------ bodies

    /// <summary>Compiles the children of <paramref name="parent"/> (a sequence constructor); its variables go out of scope at the end.</summary>
    private Instruction[] CompileBody(XmlElementNode parent, LocalScope scope, StylesheetModule module, bool forwardsCompatible, bool allowParameters = false)
    {
        var instructions = new List<Instruction>();
        int mark = scope.Count;
        bool parametersAllowed = allowParameters;
        bool preserveSpace = PreservesSpace(parent);
        foreach (XmlNode node in parent.ChildNodes)
        {
            switch (node)
            {
                case XmlTextNode or XmlCDataNode:
                    string text = node.GetText();
                    if (preserveSpace || !IsWhitespace(text))
                    {
                        instructions.Add(new TextInstruction(text, disableEscaping: false));
                        parametersAllowed = false;
                    }

                    break;
                case XmlElementNode element when IsXsl(element, "param"):
                    if (!parametersAllowed)
                    {
                        throw Error(element, "xsl:param can only come first in a template (or at the top level).");
                    }

                    QName name = ResolveQName(element, Required(element, "name"));
                    CheckNotDeclared(scope, name, element);
                    (Expr? select, Instruction[]? content) = CompileValue(element, scope, module, forwardsCompatible);
                    instructions.Add(new ParamInstruction(scope.Add(name), name, select, content));
                    break;
                case XmlElementNode element:
                    parametersAllowed = false;
                    if (element.GetNamespaceUri() == XslNamespace)
                    {
                        CompileInstruction(element, scope, module, instructions, forwardsCompatible);
                    }
                    else if (IsExtensionElement(element))
                    {
                        instructions.Add(Fallback(element, scope, module, forwardsCompatible, $"The extension element '{element.Name}' is not supported."));
                    }
                    else
                    {
                        CompileLiteralElement(element, scope, module, instructions, forwardsCompatible);
                    }

                    break;
            }
        }

        scope.Restore(mark);
        return instructions.ToArray();
    }

    /// <summary>Whether whitespace-only text in the element is kept (xml:space="preserve" on it or an ancestor in the stylesheet).</summary>
    private static bool PreservesSpace(XmlElementNode element)
    {
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            if (current.GetAttribute("xml:space") is { } space)
            {
                return space == "preserve";
            }
        }

        return false;
    }

    private static void CheckNotDeclared(LocalScope scope, QName name, XmlElementNode element)
    {
        if (scope.TryFind(name, out _))
        {
            throw Error(element, $"The variable or parameter '{name}' is already declared in this template.");
        }
    }

    /// <summary>The value of a variable, parameter or with-param: its select attribute or its content.</summary>
    private (Expr? Select, Instruction[]? Body) CompileValue(XmlElementNode element, LocalScope scope, StylesheetModule module, bool forwardsCompatible)
    {
        if (element.GetAttribute("select") is { } select)
        {
            foreach (XmlNode child in element.ChildNodes)
            {
                if (child is XmlElementNode || (child is XmlTextNode text && !IsWhitespace(text.GetText())))
                {
                    throw Error(element, $"{element.Name} cannot have both a 'select' attribute and content.");
                }
            }

            return (CompileExpression(select, element, scope, module), null);
        }

        return (null, CompileBody(element, scope, module, forwardsCompatible));
    }

    private FallbackInstruction Fallback(XmlElementNode element, LocalScope scope, StylesheetModule module, bool forwardsCompatible, string error)
    {
        var body = new List<Instruction>();
        bool any = false;
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (IsXsl(child, "fallback"))
            {
                any = true;
                body.AddRange(CompileBody(child, scope, module, forwardsCompatible));
            }
        }

        return new FallbackInstruction(body.ToArray(), any ? null : error);
    }

    // ------------------------------------------------------------------ literal result elements (section 7.1.1)

    private void CompileLiteralElement(XmlElementNode element, LocalScope scope, StylesheetModule module, List<Instruction> instructions, bool forwardsCompatible)
    {
        string prefix = element.Prefix;
        string ns = element.GetNamespaceUri();
        if (_aliases.TryGetValue(ns, out var alias))
        {
            prefix = alias.Prefix;
            ns = alias.NamespaceUri;
        }

        // Namespace nodes: those in scope, except the XSLT namespace and the excluded and extension namespaces.
        HashSet<string> excluded = ExcludedNamespaces(element);
        var namespaces = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, string> declaration in Namespaces(element))
        {
            string uri = declaration.Value;
            if (uri == XslNamespace || excluded.Contains(uri))
            {
                continue;
            }

            string namespacePrefix = declaration.Key;
            if (_aliases.TryGetValue(uri, out var namespaceAlias))
            {
                namespacePrefix = namespaceAlias.Prefix;
                uri = namespaceAlias.NamespaceUri;
            }

            namespaces.Add(new KeyValuePair<string, string>(namespacePrefix, uri));
        }

        var attributes = new List<(string, string, string, Avt)>();
        QName[] attributeSets = [];
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            string key = attribute.Key;
            if (key == "xmlns" || key.StartsWith("xmlns:", StringComparison.Ordinal))
            {
                continue;
            }

            int colon = key.IndexOf(':');
            string attributePrefix = colon < 0 ? string.Empty : key.Substring(0, colon);
            string localName = colon < 0 ? key : key.Substring(colon + 1);
            string attributeNs = colon < 0 ? string.Empty : attributePrefix == "xml" ? XmlConstants.XmlNamespace : element.LookupNamespace(attributePrefix) ?? string.Empty;
            if (attributeNs == XslNamespace)
            {
                if (localName == "use-attribute-sets")
                {
                    attributeSets = AttributeSetNames(element, attribute.Value);
                }

                continue; // xsl:version, xsl:exclude-result-prefixes, xsl:extension-element-prefixes, xsl:use-attribute-sets
            }

            if (_aliases.TryGetValue(attributeNs, out var attributeAlias))
            {
                attributePrefix = attributeAlias.Prefix;
                attributeNs = attributeAlias.NamespaceUri;
            }

            attributes.Add((attributePrefix, localName, attributeNs, CompileAvt(attribute.Value, element, scope, module)));
        }

        instructions.Add(new LiteralElementInstruction(
            prefix, element.LocalName, ns, namespaces.ToArray(), attributes.ToArray(), attributeSets, CompileBody(element, scope, module, forwardsCompatible)));
    }

    /// <summary>The namespaces excluded from literal result elements: exclude-result-prefixes and extension-element-prefixes on the element's ancestors.</summary>
    private HashSet<string> ExcludedNamespaces(XmlElementNode element)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            bool isStylesheet = IsXsl(current, "stylesheet") || IsXsl(current, "transform");
            foreach (string attribute in new[] { "exclude-result-prefixes", "extension-element-prefixes" })
            {
                string? value = isStylesheet ? current.GetAttribute(attribute) : current.GetNamespaceUri() != XslNamespace ? FindXslAttribute(current, attribute) : null;
                if (value is null)
                {
                    continue;
                }

                foreach (string prefix in value.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
                {
                    string key = prefix == "#default" ? string.Empty : prefix;
                    excluded.Add(Namespaces(current).TryGetValue(key, out string? uri) ? uri : throw Error(current, $"The prefix '{prefix}' is not declared."));
                }
            }
        }

        return excluded;
    }

    private bool IsExtensionElement(XmlElementNode element)
    {
        string ns = element.GetNamespaceUri();
        if (ns.Length == 0)
        {
            return false;
        }

        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            bool isStylesheet = IsXsl(current, "stylesheet") || IsXsl(current, "transform");
            string? value = isStylesheet ? current.GetAttribute("extension-element-prefixes") : FindXslAttribute(current, "extension-element-prefixes");
            if (value is null)
            {
                continue;
            }

            foreach (string prefix in value.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Namespaces(current).TryGetValue(prefix == "#default" ? string.Empty : prefix, out string? uri) && uri == ns)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
