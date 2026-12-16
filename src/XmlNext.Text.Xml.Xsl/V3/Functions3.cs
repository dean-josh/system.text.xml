using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;
using Expr = XmlNext.Text.Xml.XPath3.Expr;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>A local variable or parameter of a template or function (a slot of the XSLT frame).</summary>
internal sealed class LocalVarRef(QName name, int slot) : Expr
{
    public override Sequence Evaluate(DynamicContext context) =>
        Functions3.Runtime(context).Frame[slot] ?? throw Runtime3.Error("XTDE0640", $"the variable ${name} is used before it has a value");
}

internal sealed class GlobalVarRef(Global3 global) : Expr
{
    public override Sequence Evaluate(DynamicContext context) => Functions3.Runtime(context).GetGlobal(global);
}

/// <summary>What the XPath parser asks a stylesheet for: its variables in scope, its functions, and the XSLT functions.</summary>
internal sealed class Host3(Compiler3 compiler, KeyValuePair<QName, int>[] locals, IReadOnlyDictionary<string, string> namespaces) : IXPath3Host
{
    public Expr? Variable(XName3 name)
    {
        var key = new QName(name.NamespaceUri, name.LocalName);
        for (int i = locals.Length - 1; i >= 0; i--)
        {
            if (locals[i].Key.Equals(key))
            {
                return new LocalVarRef(key, locals[i].Value);
            }
        }

        return compiler.FindGlobal(key) is { } global ? new GlobalVarRef(global) : null;
    }

    public FunctionDefinition? Function(XName3 name, int arity) =>
        compiler.FindFunction(new QName(name.NamespaceUri, name.LocalName), arity) ??
        (name.NamespaceUri == StaticContext.FnNamespace ? Functions3.Find(name, arity, namespaces, compiler.Program) : Extensions3.Find(name, arity));
}

/// <summary>The functions XSLT adds to XPath (XSLT 3.0 section 20 and others).</summary>
internal static class Functions3
{
    /// <summary>The instructions and declarations this processor implements (element-available()).</summary>
    private static readonly HashSet<string> s_instructions = new(StringComparer.Ordinal)
    {
        "analyze-string", "apply-imports", "apply-templates", "attribute", "call-template", "choose", "comment", "copy",
        "copy-of", "document", "element", "fallback", "for-each", "for-each-group", "if", "message", "namespace", "next-match",
        "number", "perform-sort", "processing-instruction", "result-document", "sequence", "text", "value-of", "variable",
        "attribute-set", "character-map", "decimal-format", "function", "import", "include", "key", "mode", "namespace-alias",
        "output", "param", "preserve-space", "strip-space", "template", "iterate", "next-iteration", "break", "try", "where-populated",
        "on-empty", "on-non-empty", "assert", "evaluate", "map", "map-entry", "merge", "source-document", "accumulator",
    };

    public static Runtime3 Runtime(DynamicContext context) => (Runtime3)context.Environment.HostState!;

    private static QName ResolveName(string text, IReadOnlyDictionary<string, string> namespaces, string code, bool useDefault = false)
    {
        text = text.Trim();
        if (text.StartsWith("Q{", StringComparison.Ordinal) && text.IndexOf('}') is int close and > 1)
        {
            return new QName(text.Substring(2, close - 2), text.Substring(close + 1));
        }

        int colon = text.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : text.Substring(0, colon);
        string local = colon < 0 ? text : text.Substring(colon + 1);
        if (!Names.IsNCName(local) || (colon >= 0 && !Names.IsNCName(prefix)))
        {
            throw Runtime3.Error(code, $"'{text}' is not a valid QName");
        }

        if (prefix.Length == 0)
        {
            return new QName(useDefault && namespaces.TryGetValue(string.Empty, out string? d) ? d : string.Empty, local);
        }

        if (prefix == "xml")
        {
            return new QName(XmlConstants.XmlNamespace, local);
        }

        return namespaces.TryGetValue(prefix, out string? uri)
            ? new QName(uri, local)
            : throw Runtime3.Error(code, $"the prefix of '{text}' is not declared");
    }

    private static FunctionDefinition Def(string local, SequenceType[] parameters, SequenceType result, FunctionBody body, bool usesFocus = false) =>
        new(new XName3(StaticContext.FnNamespace, local, "fn"), parameters, result, body, usesFocus);

    private static string Str(Sequence value) => FunctionLibrary.Str(value);

    public static FunctionDefinition? Find(XName3 name, int arity, IReadOnlyDictionary<string, string> namespaces, Program3 program)
    {
        SequenceType any = FunctionLibrary.Any, str1 = FunctionLibrary.Str1, strOpt = FunctionLibrary.StrOpt;
        SequenceType bool1 = FunctionLibrary.Bool1, int1 = FunctionLibrary.Int1, node1 = FunctionLibrary.Node1;
        switch ((name.LocalName, arity))
        {
            case ("current", 0):
                return Def("current", [], FunctionLibrary.Item1, (_, c) =>
                    Runtime(c).Current ?? throw Runtime3.Error("XTDE1360", "current() has no value here (in a function, or a global variable without an input)"));
            case ("key", 2):
            case ("key", 3):
                return Def("key", arity == 2 ? [str1, FunctionLibrary.AtomAny] : [str1, FunctionLibrary.AtomAny, node1], FunctionLibrary.NodeAny, (a, c) =>
                {
                    XPathNode top = a.Length == 3 ? ((NodeItem)a[2][0]).Node : c.RequireContextNode("key()");
                    return Runtime(c).Key(ResolveName(Str(a[0]), namespaces, "XTDE1260"), a[1], top);
                }, usesFocus: arity == 2);
            case ("document", 1):
            case ("document", 2):
                return Def("document", arity == 1 ? [any] : [any, node1], FunctionLibrary.NodeAny, (a, c) =>
                {
                    Runtime3 runtime = Runtime(c);
                    var documents = new List<Item>();
                    var seen = new HashSet<XPathNode>();
                    foreach (Item item in a[0])
                    {
                        string href = item is NodeItem n ? c.Model.GetStringValue(n.Node) : ((AtomicValue)item).Lexical;
                        if (runtime.Document(href, null) is NodeItem document && seen.Add(document.Node))
                        {
                            documents.Add(document);
                        }
                    }

                    return Sequence.From(documents);
                });
            case ("doc", 1):
                return Def("doc", [strOpt], FunctionLibrary.NodeOpt, (a, c) => a[0].Count == 0 ? Sequence.Empty : Runtime(c).Document(Str(a[0]), null));
            case ("doc-available", 1):
                return Def("doc-available", [strOpt], bool1, (a, c) => FunctionLibrary.B(a[0].Count > 0 && Runtime(c).DocumentAvailable(Str(a[0]), null)));
            case ("unparsed-text", 1):
            case ("unparsed-text", 2):
                return Def("unparsed-text", arity == 1 ? [strOpt] : [strOpt, str1], strOpt, (a, c) =>
                    a[0].Count == 0 ? Sequence.Empty : FunctionLibrary.S(Runtime(c).UnparsedText(Str(a[0]), a.Length > 1 ? Str(a[1]) : null)));
            case ("unparsed-text-lines", 1):
            case ("unparsed-text-lines", 2):
                return Def("unparsed-text-lines", arity == 1 ? [strOpt] : [strOpt, str1], FunctionLibrary.StrAny, (a, c) =>
                {
                    if (a[0].Count == 0)
                    {
                        return Sequence.Empty;
                    }

                    string text = Runtime(c).UnparsedText(Str(a[0]), a.Length > 1 ? Str(a[1]) : null).Replace("\r\n", "\n").Replace('\r', '\n');
                    string[] lines = text.Split('\n');
                    int count = text.EndsWith("\n", StringComparison.Ordinal) ? lines.Length - 1 : lines.Length;
                    var items = new List<Item>(count);
                    for (int i = 0; i < count; i++)
                    {
                        items.Add(new StringValue(lines[i]));
                    }

                    return Sequence.From(items);
                });
            case ("unparsed-text-available", 1):
            case ("unparsed-text-available", 2):
                return Def("unparsed-text-available", arity == 1 ? [strOpt] : [strOpt, str1], bool1, (a, c) =>
                {
                    try
                    {
                        return FunctionLibrary.B(a[0].Count > 0 && Runtime(c).UnparsedText(Str(a[0]), a.Length > 1 ? Str(a[1]) : null) is not null);
                    }
                    catch (XsltException)
                    {
                        return BooleanValue.False;
                    }
                });
            case ("system-property", 1):
                return Def("system-property", [str1], str1, (a, _) =>
                {
                    QName property = ResolveName(Str(a[0]), namespaces, "XTDE1390");
                    if (property.NamespaceUri != XsltCompiler.XslNamespace)
                    {
                        return FunctionLibrary.S(string.Empty);
                    }

                    return FunctionLibrary.S(property.LocalName switch
                    {
                        "version" => "3.0",
                        "vendor" => "XmlNext.Text.Xml",
                        "vendor-url" => "https://github.com/",
                        "product-name" => "XmlNext.Text.Xml.Xsl",
                        "product-version" => typeof(Functions3).Assembly.GetName().Version?.ToString() ?? string.Empty,
                        "xpath-version" => "3.1",
                        "xsd-version" => "1.1",
                        "is-schema-aware" or "supports-streaming" or "supports-dynamic-evaluation" or "supports-namespace-axis" => "no",
                        "supports-serialization" or "supports-backwards-compatibility" or "supports-higher-order-functions" => "yes",
                        _ => string.Empty,
                    });
                });
            case ("element-available", 1):
                return Def("element-available", [str1], bool1, (a, _) =>
                {
                    QName element = ResolveName(Str(a[0]), namespaces, "XTDE1440");
                    return FunctionLibrary.B(element.NamespaceUri == XsltCompiler.XslNamespace && s_instructions.Contains(element.LocalName));
                });
            case ("function-available", 1):
            case ("function-available", 2):
                return Def("function-available", arity == 1 ? [str1] : [str1, int1], bool1, (a, c) =>
                {
                    QName function = ResolveName(Str(a[0]), namespaces, "XTDE1400", useDefault: false);
                    var x = new XName3(function.NamespaceUri.Length == 0 && Str(a[0]).IndexOf(':') < 0 ? StaticContext.FnNamespace : function.NamespaceUri, function.LocalName);
                    for (int n = a.Length == 2 ? (int)FunctionLibrary.Int(a[1]) : 0; n <= (a.Length == 2 ? (int)FunctionLibrary.Int(a[1]) : 20); n++)
                    {
                        if (FunctionLibrary.Find(x, n) is not null || program.FunctionDefinitions.ContainsKey((new QName(x.NamespaceUri, x.LocalName), n)) ||
                            (x.NamespaceUri == StaticContext.FnNamespace && Find(x, n, namespaces, program) is not null) ||
                            (c.Environment.HostState is Runtime3 host && Extensions3.Find(x, n) is not null && Extensions3.IsAvailable(host, x.NamespaceUri, x.LocalName, n)))
                        {
                            return BooleanValue.True;
                        }
                    }

                    return BooleanValue.False;
                });
            case ("type-available", 1):
                return Def("type-available", [str1], bool1, (a, _) =>
                {
                    QName type = ResolveName(Str(a[0]), namespaces, "XTDE1428");
                    return FunctionLibrary.B(XsType.Find(new XName3(type.NamespaceUri, type.LocalName)) is not null);
                });
            case ("unparsed-entity-uri", 1):
            case ("unparsed-entity-uri", 2):
            case ("unparsed-entity-public-id", 1):
            case ("unparsed-entity-public-id", 2):
                // DOCTYPEs are not read, so there are no unparsed entities.
                return Def(name.LocalName, arity == 1 ? [str1] : [str1, node1], str1, (_, _) => FunctionLibrary.S(string.Empty));
            case ("current-group", 0):
                return Def("current-group", [], any, (_, c) =>
                    Runtime(c).CurrentGroup ?? throw Runtime3.Error("XTDE1061", "current-group() is only available inside xsl:for-each-group"));
            case ("current-grouping-key", 0):
                return Def("current-grouping-key", [], FunctionLibrary.AtomAny, (_, c) =>
                    Runtime(c).CurrentGroupingKey ?? throw Runtime3.Error("XTDE1071", "current-grouping-key() is only available with group-by or group-adjacent"));
            case ("regex-group", 1):
                return Def("regex-group", [int1], str1, (a, c) =>
                {
                    string[]? groups = Runtime(c).RegexGroups;
                    long n = FunctionLibrary.Int(a[0]);
                    return FunctionLibrary.S(groups is not null && n >= 0 && n < groups.Length ? groups[n] : string.Empty);
                });
            case ("current-merge-group", 0):
            case ("current-merge-group", 1):
                return Def("current-merge-group", arity == 0 ? [] : [str1], any, (a, c) =>
                {
                    MergeState state = Runtime(c).Merge ?? throw Runtime3.Error("XTDE3480", "current-merge-group() is only available in xsl:merge-action");
                    string? source = a.Length == 1 ? Str(a[0]) : null;
                    if (source is not null && !state.SourceNames.Contains(source))
                    {
                        throw Runtime3.Error("XTDE3490", $"there is no xsl:merge-source named '{source}'");
                    }

                    var items = new List<Item>();
                    foreach ((Item item, string? name) in state.Group)
                    {
                        if (source is null || name == source)
                        {
                            items.Add(item);
                        }
                    }

                    return Sequence.From(items);
                });
            case ("current-merge-key", 0):
                return Def("current-merge-key", [], FunctionLibrary.AtomAny, (_, c) =>
                    (Runtime(c).Merge ?? throw Runtime3.Error("XTDE3510", "current-merge-key() is only available in xsl:merge-action")).Key);
            case ("accumulator-before", 1):
            case ("accumulator-after", 1):
                bool after = name.LocalName == "accumulator-after";
                return Def(name.LocalName, [str1], any, (a, c) =>
                    Runtime(c).AccumulatorValue(ResolveName(Str(a[0]), namespaces, "XTDE3340"), c.RequireContextNode(name.LocalName + "()"), after), usesFocus: true);
            case ("current-output-uri", 0):
                return Def("current-output-uri", [], FunctionLibrary.StrOpt, (_, _) => FunctionLibrary.S(string.Empty));
            case ("format-number", 3):
                return Def("format-number", [FunctionLibrary.NumOpt, str1, strOpt], str1, (a, c) =>
                {
                    string? formatName = FunctionLibrary.OptStr(a[2]);
                    string key = string.Empty;
                    if (!string.IsNullOrEmpty(formatName))
                    {
                        QName q = ResolveName(formatName!, namespaces, "FODF1280");
                        key = "Q{" + q.NamespaceUri + "}" + q.LocalName;
                    }

                    if (!c.Environment.DecimalFormats.TryGetValue(key, out XPath3.DecimalFormat? format))
                    {
                        if (key.Length != 0)
                        {
                            throw Runtime3.Error("FODF1280", $"there is no decimal format named '{formatName}'");
                        }

                        format = XPath3.DecimalFormat.Default;
                    }

                    return FunctionLibrary.S(NumberFormatter.Format(a[0].Count == 0 ? null : (AtomicValue)a[0][0], Str(a[1]), format));
                });
            case ("format-number", 2):
                return Def("format-number", [FunctionLibrary.NumOpt, str1], str1, (a, c) =>
                {
                    XPath3.DecimalFormat format = c.Environment.DecimalFormats.TryGetValue(string.Empty, out XPath3.DecimalFormat? d) ? d : XPath3.DecimalFormat.Default;
                    return FunctionLibrary.S(NumberFormatter.Format(a[0].Count == 0 ? null : (AtomicValue)a[0][0], Str(a[1]), format));
                });
            default:
                return null;
        }
    }
}
