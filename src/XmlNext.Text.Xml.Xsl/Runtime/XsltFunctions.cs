using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Compiler;

namespace XmlNext.Text.Xml.Xsl.Runtime;

/// <summary>Base of the expressions XSLT adds: they read the frame from the evaluation environment.</summary>
internal abstract class XsltExpr : Expr
{
    public override bool UsesContextPosition => false;

    protected static XsltFrame Frame(in XPathContext context) => (XsltFrame)context.Environment!;

    protected static bool ArgumentsUsePosition(Expr[] args)
    {
        foreach (Expr arg in args)
        {
            if (arg.UsesContextPosition)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Resolves a QName string with the namespaces in scope of the expression (an unprefixed name is in no namespace).</summary>
    protected static QName ResolveQName(string name, IReadOnlyDictionary<string, string> namespaces, string function)
    {
        name = name.Trim();
        (string prefix, string local) = XsltRuntime.SplitQName(name, function);
        if (prefix.Length == 0)
        {
            return new QName(string.Empty, local);
        }

        return namespaces.TryGetValue(prefix, out string? uri)
            ? new QName(uri, local)
            : throw new XsltException($"{function}: the prefix '{prefix}' of '{name}' is not declared.");
    }
}

internal sealed class LocalVariableExpr(int slot, QName name) : XsltExpr
{
    public override object Evaluate(in XPathContext context) =>
        Frame(context).Locals[slot] ?? throw new XsltException($"The variable '{name}' is used before it has a value.");
}

internal sealed class GlobalVariableExpr(int index) : XsltExpr
{
    public override object Evaluate(in XPathContext context) => Frame(context).Runtime.GetGlobal(index);
}

/// <summary>current(): the current node (section 12.4).</summary>
internal sealed class CurrentExpr : XsltExpr
{
    public override XPathResultKind ResultKind => XPathResultKind.NodeSet;

    public override object Evaluate(in XPathContext context) => NodeSet.Single(Frame(context).Current);
}

/// <summary>key(name, value) (section 12.2).</summary>
internal sealed class KeyExpr : XsltExpr
{
    private readonly Expr _name;
    private readonly Expr _value;
    private readonly IReadOnlyDictionary<string, string> _namespaces;
    private readonly QName? _constantName;

    public KeyExpr(Expr name, Expr value, IReadOnlyDictionary<string, string> namespaces)
    {
        _name = name;
        _value = value;
        _namespaces = namespaces;
        _constantName = name is LiteralExpr literal ? ResolveQName(literal.Value, namespaces, "key()") : null;
    }

    public override bool UsesContextPosition => _name.UsesContextPosition || _value.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.NodeSet;

    /// <summary>The key's name when it is a literal (checked against the declared keys when compiling).</summary>
    public QName? ConstantName => _constantName;

    public override object Evaluate(in XPathContext context)
    {
        QName key = _constantName ?? ResolveQName(ToString(_name.Evaluate(context), context.Model), _namespaces, "key()");
        return Frame(context).Runtime.Key(key, _value.Evaluate(context), context.Node);
    }
}

/// <summary>document(uri, base?) (section 12.1).</summary>
internal sealed class DocumentExpr(Expr uri, Expr? baseNodes, StylesheetModule module, Uri? baseUri) : XsltExpr
{
    public override bool UsesContextPosition => uri.UsesContextPosition || (baseNodes?.UsesContextPosition ?? false);

    public override XPathResultKind ResultKind => XPathResultKind.NodeSet;

    public override object Evaluate(in XPathContext context)
    {
        object value = uri.Evaluate(context);
        baseNodes?.Evaluate(context); // the base URI of nodes is not known: the stylesheet's is used
        return Frame(context).Runtime.Document(value, baseUri, module);
    }
}

/// <summary>format-number(number, pattern, name?) (section 12.3).</summary>
internal sealed class FormatNumberExpr(Expr number, Expr pattern, Expr? name, IReadOnlyDictionary<string, string> namespaces) : XsltExpr
{
    public override bool UsesContextPosition => number.UsesContextPosition || pattern.UsesContextPosition || (name?.UsesContextPosition ?? false);

    public override XPathResultKind ResultKind => XPathResultKind.String;

    public override object Evaluate(in XPathContext context)
    {
        XsltFrame frame = Frame(context);
        QName format = name is null ? QName.None : ResolveQName(ToString(name.Evaluate(context), context.Model), namespaces, "format-number()");
        if (!frame.Runtime.Sheet.DecimalFormats.TryGetValue(format, out DecimalFormat? symbols))
        {
            if (name is not null)
            {
                throw new XsltException($"format-number(): the decimal format '{format}' is not declared.");
            }

            symbols = new DecimalFormat();
        }

        return Numbering.FormatNumber(ToNumber(number.Evaluate(context), context.Model), ToString(pattern.Evaluate(context), context.Model), symbols);
    }
}

/// <summary>generate-id(node-set?) (section 12.4).</summary>
internal sealed class GenerateIdExpr(Expr? nodes) : XsltExpr
{
    public override bool UsesContextPosition => nodes?.UsesContextPosition ?? false;

    public override XPathResultKind ResultKind => XPathResultKind.String;

    public override object Evaluate(in XPathContext context)
    {
        XPathNode node = context.Node;
        if (nodes is not null)
        {
            NodeSet set = nodes.EvaluateNodeSet(context);
            if (set.Count == 0)
            {
                return string.Empty;
            }

            node = set[0];
        }

        return Frame(context).Runtime.GenerateId(node);
    }
}

/// <summary>system-property(name) (section 12.4).</summary>
internal sealed class SystemPropertyExpr(Expr name, IReadOnlyDictionary<string, string> namespaces) : XsltExpr
{
    public override bool UsesContextPosition => name.UsesContextPosition;

    public override object Evaluate(in XPathContext context)
    {
        QName property = ResolveQName(ToString(name.Evaluate(context), context.Model), namespaces, "system-property()");
        if (property.NamespaceUri != XsltCompiler.XslNamespace)
        {
            return string.Empty;
        }

        return property.LocalName switch
        {
            "version" => 1.0,
            "vendor" => "XmlNext.Text.Xml",
            "vendor-url" => "https://www.nuget.org/packages/XmlNext.Text.Xml.Xsl",
            _ => string.Empty,
        };
    }
}

/// <summary>element-available(name) and function-available(name) (section 15).</summary>
internal sealed class AvailableExpr(Expr name, IReadOnlyDictionary<string, string> namespaces, bool function) : XsltExpr
{
    private static readonly HashSet<string> s_instructions = new(StringComparer.Ordinal)
    {
        "apply-imports", "apply-templates", "attribute", "call-template", "choose", "comment", "copy", "copy-of", "element",
        "fallback", "for-each", "if", "message", "number", "processing-instruction", "text", "value-of", "variable",
    };

    private static readonly HashSet<string> s_functions = new(StringComparer.Ordinal)
    {
        "last", "position", "count", "id", "local-name", "namespace-uri", "name", "string", "concat", "starts-with", "contains",
        "substring-before", "substring-after", "substring", "string-length", "normalize-space", "translate", "boolean", "not",
        "true", "false", "lang", "number", "sum", "floor", "ceiling", "round",
        "document", "key", "format-number", "current", "unparsed-entity-uri", "generate-id", "system-property",
        "element-available", "function-available",
    };

    public override bool UsesContextPosition => name.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.Boolean;

    public override object Evaluate(in XPathContext context) => EvaluateBoolean(context);

    public override bool EvaluateBoolean(in XPathContext context)
    {
        string text = ToString(name.Evaluate(context), context.Model).Trim();
        if (function)
        {
            // function-available: an unprefixed name is a core or XSLT function; a prefixed one an extension function.
            if (text.IndexOf(':') < 0)
            {
                return s_functions.Contains(text);
            }

            QName qualified = ResolveQName(text, namespaces, "function-available()");
            return Frame(context).Runtime.HasExtensionFunction(qualified.NamespaceUri, qualified.LocalName);
        }

        QName element = ResolveQName(text, namespaces, "element-available()");
        return element.NamespaceUri == XsltCompiler.XslNamespace && s_instructions.Contains(element.LocalName);
    }
}

/// <summary>unparsed-entity-uri(name): documents are not read with their DTD's entities, so always "".</summary>
internal sealed class UnparsedEntityUriExpr(Expr name) : XsltExpr
{
    public override bool UsesContextPosition => name.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.String;

    public override object Evaluate(in XPathContext context)
    {
        name.Evaluate(context);
        return string.Empty;
    }
}

/// <summary>A call of a method of an extension object (<see cref="XsltArguments.AddExtensionObject"/>).</summary>
internal sealed class ExtensionFunctionExpr(string namespaceUri, string name, Expr[] args) : XsltExpr
{
    public override bool UsesContextPosition => ArgumentsUsePosition(args);

    public override object Evaluate(in XPathContext context)
    {
        var values = new object[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            values[i] = args[i].Evaluate(context);
        }

        return Frame(context).Runtime.CallExtension(namespaceUri, name, values);
    }
}
