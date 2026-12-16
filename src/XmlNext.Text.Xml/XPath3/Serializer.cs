using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>fn:serialize (Functions and Operators 3.1 section 14.6; XSLT and XQuery Serialization 3.1): xml, text, json, adaptive.</summary>
internal static class Serializer
{
    public sealed class Parameters
    {
        public string Method = "xml";
        public bool Indent;
        public bool OmitXmlDeclaration = true;
        public string? ItemSeparator;
    }

    public static Parameters ReadParameters(MapItem? map)
    {
        var parameters = new Parameters();
        if (map is null)
        {
            return parameters;
        }

        if (FunctionLibrary.Option<AtomicValue>(map, "method", "serialize") is { } method)
        {
            parameters.Method = method is QNameValue q ? q.Name.LocalName : method.Lexical;
        }

        parameters.Indent = Flag(map, "indent") ?? false;
        parameters.OmitXmlDeclaration = Flag(map, "omit-xml-declaration") ?? true;
        if (map.TryGet(new StringValue("item-separator"), out Sequence separator) && separator.Count == 1)
        {
            parameters.ItemSeparator = ((AtomicValue)separator[0]).Lexical;
        }

        if (parameters.Method is not ("xml" or "xhtml" or "html" or "text" or "json" or "adaptive"))
        {
            throw XPath3Errors.Error("SEPM0016", $"serialize(): the method '{parameters.Method}' is not supported");
        }

        return parameters;
    }

    private static bool? Flag(MapItem map, string name) => FunctionLibrary.Option<AtomicValue>(map, name, "serialize") switch
    {
        null => null,
        BooleanValue b => b.Value,
        AtomicValue a => a.Lexical.Trim() is "yes" or "true" or "1",
    };

    public static string Serialize(Sequence value, Parameters parameters, XPathModel model)
    {
        var builder = new StringBuilder();
        switch (parameters.Method)
        {
            case "json":
                if (value.Count > 1)
                {
                    throw XPath3Errors.Error("SERE0023", "serialize(): the JSON method needs at most one item");
                }

                WriteJson(builder, value, model, parameters, 0);
                return builder.ToString();
            case "adaptive":
                for (int i = 0; i < value.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(parameters.ItemSeparator ?? "\n");
                    }

                    WriteAdaptive(builder, value[i], model, 0);
                }

                return builder.ToString();
        }

        // Sequence normalization: arrays are flattened first, so separators between atomic values are kept.
        var flattened = new List<Item>();
        FunctionLibrary.Flatten(value, flattened, 0);
        value = Sequence.From(flattened);

        bool text = parameters.Method == "text";
        if (!text && !parameters.OmitXmlDeclaration)
        {
            builder.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        }

        bool previousAtomic = false;
        for (int i = 0; i < value.Count; i++)
        {
            Item item = value[i];
            if (i > 0 && parameters.ItemSeparator is { } separator)
            {
                builder.Append(separator);
            }

            switch (item)
            {
                case AtomicValue atomic:
                    if (previousAtomic && parameters.ItemSeparator is null)
                    {
                        builder.Append(' ');
                    }

                    string lexical = atomic.Lexical;
                    builder.Append(text ? lexical : EscapeText(lexical));
                    previousAtomic = true;
                    continue;
                case NodeItem node:
                    if (node.Node.Type == XPathNodeType.Attribute)
                    {
                        throw XPath3Errors.Error("SENR0001", "serialize(): an attribute node cannot be serialized on its own");
                    }

                    if (text)
                    {
                        builder.Append(model.GetStringValue(node.Node));
                    }
                    else
                    {
                        new XmlWriter3(builder, model, parameters.Indent).WriteTop(node.Node);
                    }

                    break;
                default:
                    throw XPath3Errors.Error("SENR0001", $"serialize(): a {(item is MapItem ? "map" : "function")} cannot be serialized with the {parameters.Method} method");
            }

            previousAtomic = false;
        }

        return builder.ToString();
    }

    private static void WriteJson(StringBuilder builder, Sequence value, XPathModel model, Parameters parameters, int depth)
    {
        if (depth > Json.MaxDepth)
        {
            throw XPath3Errors.Error("SERE0023", "serialize(): the value is nested too deeply");
        }

        if (value.Count == 0)
        {
            builder.Append("null");
            return;
        }

        if (value.Count > 1)
        {
            throw XPath3Errors.Error("SERE0023", "serialize(): a sequence of more than one item cannot be written as JSON");
        }

        switch (value[0])
        {
            case MapItem map:
                builder.Append('{');
                var keys = new HashSet<string>(StringComparer.Ordinal);
                bool first = true;
                foreach (var entry in map.Entries)
                {
                    string key = entry.Key.Lexical;
                    if (!keys.Add(key))
                    {
                        throw XPath3Errors.Error("SERE0022", $"serialize(): two keys of the map are both '{key}'");
                    }

                    if (!first)
                    {
                        builder.Append(',');
                    }

                    first = false;
                    Indent(builder, parameters, depth + 1);
                    Json.WriteString(builder, key);
                    builder.Append(':');
                    WriteJson(builder, entry.Value, model, parameters, depth + 1);
                }

                if (!first)
                {
                    Indent(builder, parameters, depth);
                }

                builder.Append('}');
                return;
            case ArrayItem array:
                builder.Append('[');
                for (int i = 0; i < array.Members.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    Indent(builder, parameters, depth + 1);
                    WriteJson(builder, array.Members[i], model, parameters, depth + 1);
                }

                if (array.Members.Count > 0)
                {
                    Indent(builder, parameters, depth);
                }

                builder.Append(']');
                return;
            case BooleanValue b:
                builder.Append(b.Value ? "true" : "false");
                return;
            case DoubleValue d:
                if (double.IsNaN(d.Value) || double.IsInfinity(d.Value))
                {
                    throw XPath3Errors.Error("SERE0020", $"serialize(): {d.Lexical} cannot be written as a JSON number");
                }

                builder.Append(d.Lexical);
                return;
            case DecimalValue m:
                builder.Append(m.Lexical);
                return;
            case AtomicValue a:
                Json.WriteString(builder, a.Lexical);
                return;
            case NodeItem node:
                var xml = new StringBuilder();
                new XmlWriter3(xml, model, indent: false).WriteTop(node.Node);
                Json.WriteString(builder, xml.ToString());
                return;
            default:
                throw XPath3Errors.Error("SERE0021", "serialize(): a function cannot be written as JSON");
        }
    }

    private static void Indent(StringBuilder builder, Parameters parameters, int depth)
    {
        if (parameters.Indent)
        {
            builder.Append('\n').Append(' ', depth * 2);
        }
    }

    private static void WriteAdaptive(StringBuilder builder, Item item, XPathModel model, int depth)
    {
        if (depth > Json.MaxDepth)
        {
            throw XPath3Errors.Error("SERE0023", "serialize(): the value is nested too deeply");
        }

        switch (item)
        {
            case StringValue s when s.Type == XsType.String || s.Type == XsType.UntypedAtomic || s.Type == XsType.AnyURI:
                builder.Append('"').Append(s.Value.Replace("\"", "\"\"")).Append('"');
                return;
            case BooleanValue b:
                builder.Append(b.Value ? "true()" : "false()");
                return;
            case DecimalValue { IsInteger: true } i when i.Type == XsType.Integer:
                builder.Append(i.Lexical);
                return;
            case DecimalValue d when d.Type == XsType.Decimal:
                string decimalText = d.Lexical;
                builder.Append(decimalText.IndexOf('.') >= 0 ? decimalText : decimalText + ".0");
                return;
            case DoubleValue d when d.Type == XsType.Double:
                builder.Append(AdaptiveDouble(d.Value));
                return;
            case QNameValue q:
                builder.Append(q.Name.ToEQName());
                return;
            case AtomicValue a:
                builder.Append(a.Type).Append("(\"").Append(a.Lexical.Replace("\"", "\"\"")).Append("\")");
                return;
            case MapItem map:
                builder.Append("map{");
                bool first = true;
                foreach (var entry in map.Entries)
                {
                    if (!first)
                    {
                        builder.Append(',');
                    }

                    first = false;
                    WriteAdaptive(builder, entry.Key, model, depth + 1);
                    builder.Append(':');
                    WriteAdaptiveSequence(builder, entry.Value, model, depth + 1);
                }

                builder.Append('}');
                return;
            case ArrayItem array:
                builder.Append('[');
                for (int i = 0; i < array.Members.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    WriteAdaptiveSequence(builder, array.Members[i], model, depth + 1);
                }

                builder.Append(']');
                return;
            case FunctionItem function:
                builder.Append(function.Name is { } name ? name.ToEQName() : "(anonymous-function)").Append('#').Append(function.Arity.ToString(CultureInfo.InvariantCulture));
                return;
            case NodeItem node when node.Node.Type == XPathNodeType.Attribute:
                builder.Append(model.GetName(node.Node)).Append("=\"").Append(EscapeAttribute(model.GetStringValue(node.Node))).Append('"');
                return;
            case NodeItem node:
                new XmlWriter3(builder, model, indent: false).WriteTop(node.Node);
                return;
        }
    }

    private static void WriteAdaptiveSequence(StringBuilder builder, Sequence value, XPathModel model, int depth)
    {
        if (value.Count == 1)
        {
            WriteAdaptive(builder, value[0], model, depth);
            return;
        }

        builder.Append('(');
        for (int i = 0; i < value.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            WriteAdaptive(builder, value[i], model, depth);
        }

        builder.Append(')');
    }

    /// <summary>Adaptive doubles are always in exponent form (1.0e0), except NaN and INF.</summary>
    private static string AdaptiveDouble(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0)
        {
            return double.IsNaN(value) ? "NaN" : double.IsInfinity(value) ? (value > 0 ? "INF" : "-INF") : (1 / value < 0 ? "-0.0e0" : "0.0e0");
        }

        string text = DoubleValue.FormatDouble(value, isFloat: false);
        if (text.IndexOf('E') >= 0)
        {
            return text.Replace('E', 'e');
        }

        // Decimal notation (all the shortest round-trip digits): move the point after the first significant digit.
        bool negative = text.StartsWith("-", StringComparison.Ordinal);
        string unsigned = negative ? text.Substring(1) : text;
        int point = unsigned.IndexOf('.');
        string digits = point < 0 ? unsigned : unsigned.Remove(point, 1);
        int exponent = (point < 0 ? unsigned.Length : point) - 1;
        int lead = 0;
        while (lead < digits.Length - 1 && digits[lead] == '0')
        {
            lead++;
        }

        digits = digits.Substring(lead).TrimEnd('0');
        exponent -= lead;
        if (digits.Length == 0)
        {
            digits = "0";
        }

        string mantissa = digits.Substring(0, 1) + "." + (digits.Length > 1 ? digits.Substring(1) : "0");
        return (negative ? "-" : string.Empty) + mantissa + "e" + exponent.ToString(CultureInfo.InvariantCulture);
    }

    public static string EscapeText(string text)
    {
        if (text.IndexOfAny(['&', '<', '>', '\r']) < 0)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 16);
        foreach (char c in text)
        {
            builder.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '\r' => "&#xD;",
                _ => c.ToString(),
            });
        }

        return builder.ToString();
    }

    public static string EscapeAttribute(string text)
    {
        if (text.IndexOfAny(['&', '<', '"', '\t', '\n', '\r']) < 0)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 16);
        foreach (char c in text)
        {
            builder.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '"' => "&quot;",
                '\t' => "&#x9;",
                '\n' => "&#xA;",
                '\r' => "&#xD;",
                _ => c.ToString(),
            });
        }

        return builder.ToString();
    }
}

/// <summary>Writes nodes of any tree as XML text, declaring the namespaces the names need.</summary>
internal sealed class XmlWriter3(StringBuilder builder, XPathModel model, bool indent)
{
    private readonly List<KeyValuePair<string, string>> _scope = [new("xml", "http://www.w3.org/XML/1998/namespace")];

    /// <summary>Writes a node; an element also gets the declarations in scope from its ancestors.</summary>
    public void WriteTop(XPathNode node)
    {
        if (node.Type == XPathNodeType.Element)
        {
            var inherited = new List<KeyValuePair<string, string>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (XPathNode current = node; model.TryGetParent(current, out XPathNode parent) && parent.Type == XPathNodeType.Element; current = parent)
            {
                var declarations = new List<KeyValuePair<string, string>>();
                model.AddNamespaceDeclarations(parent, declarations);
                foreach (var declaration in declarations)
                {
                    if (seen.Add(declaration.Key))
                    {
                        inherited.Add(declaration);
                    }
                }
            }

            Write(node, 0, inherited);
            return;
        }

        Write(node, 0, null);
    }

    private string? Lookup(string prefix)
    {
        for (int i = _scope.Count - 1; i >= 0; i--)
        {
            if (_scope[i].Key == prefix)
            {
                return _scope[i].Value;
            }
        }

        return prefix.Length == 0 ? string.Empty : null;
    }

    private void Write(XPathNode node, int depth, List<KeyValuePair<string, string>>? inherited)
    {
        switch (node.Type)
        {
            case XPathNodeType.Root:
                var children = new List<XPathNode>();
                model.AddChildren(node, children);
                foreach (XPathNode child in children)
                {
                    Write(child, depth, null);
                }

                return;
            case XPathNodeType.Text:
                builder.Append(Serializer.EscapeText(model.GetStringValue(node)));
                return;
            case XPathNodeType.Comment:
                builder.Append("<!--").Append(model.GetStringValue(node)).Append("-->");
                return;
            case XPathNodeType.ProcessingInstruction:
                string data = model.GetStringValue(node);
                builder.Append("<?").Append(model.GetName(node)).Append(data.Length == 0 ? string.Empty : " " + data).Append("?>");
                return;
            case XPathNodeType.Attribute:
                return;
        }

        WriteElement(node, depth, inherited);
    }

    private void WriteElement(XPathNode element, int depth, List<KeyValuePair<string, string>>? inherited)
    {
        int mark = _scope.Count;
        var declared = new List<KeyValuePair<string, string>>();

        void Declare(string prefix, string uri)
        {
            if (Lookup(prefix) != uri)
            {
                _scope.Add(new(prefix, uri));
                declared.Add(new(prefix, uri));
            }
        }

        var own = new List<KeyValuePair<string, string>>();
        model.AddNamespaceDeclarations(element, own);
        var ownPrefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declaration in own)
        {
            ownPrefixes.Add(declaration.Key);
        }

        if (inherited is not null)
        {
            foreach (var declaration in inherited)
            {
                if (!ownPrefixes.Contains(declaration.Key) && !(declaration.Key.Length == 0 && declaration.Value.Length == 0))
                {
                    Declare(declaration.Key, declaration.Value);
                }
            }
        }

        foreach (var declaration in own)
        {
            Declare(declaration.Key, declaration.Value);
        }

        string name = model.GetName(element);
        int colon = name.IndexOf(':');
        Declare(colon < 0 ? string.Empty : name.Substring(0, colon), model.GetNamespaceUri(element));

        var attributes = new List<XPathNode>();
        model.AddAttributes(element, attributes);
        foreach (XPathNode attribute in attributes)
        {
            string attributeName = model.GetName(attribute);
            int c = attributeName.IndexOf(':');
            if (c > 0)
            {
                Declare(attributeName.Substring(0, c), model.GetNamespaceUri(attribute));
            }
        }

        builder.Append('<').Append(name);
        foreach (var declaration in declared)
        {
            builder.Append(declaration.Key.Length == 0 ? " xmlns" : " xmlns:" + declaration.Key)
                .Append("=\"").Append(Serializer.EscapeAttribute(declaration.Value)).Append('"');
        }

        foreach (XPathNode attribute in attributes)
        {
            builder.Append(' ').Append(model.GetName(attribute)).Append("=\"").Append(Serializer.EscapeAttribute(model.GetStringValue(attribute))).Append('"');
        }

        var children = new List<XPathNode>();
        model.AddChildren(element, children);
        if (children.Count == 0)
        {
            builder.Append("/>");
        }
        else
        {
            builder.Append('>');
            bool elementOnly = indent && children.TrueForAll(n => n.Type != XPathNodeType.Text || model.GetStringValue(n).Trim().Length == 0);
            foreach (XPathNode child in children)
            {
                if (elementOnly)
                {
                    if (child.Type == XPathNodeType.Text)
                    {
                        continue;
                    }

                    builder.Append('\n').Append(' ', (depth + 1) * 2);
                }

                Write(child, depth + 1, null);
            }

            if (elementOnly)
            {
                builder.Append('\n').Append(' ', depth * 2);
            }

            builder.Append("</").Append(name).Append('>');
        }

        _scope.RemoveRange(mark, _scope.Count - mark);
    }
}
