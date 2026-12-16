using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

internal static partial class FunctionLibrary
{
    // ------------------------------------------------------------------ nodes (section 13)

    private static void RegisterNodes()
    {
        Fn("name", [], Str1, (a, c) => S(NodeOrContext(a, c, "name()") is { } n ? NameOf(n, c.Model) : string.Empty), usesFocus: true);
        Fn("name", [NodeOpt], Str1, (a, c) => S(OptNode(a[0]) is { } n ? NameOf(n, c.Model) : string.Empty));
        Fn("local-name", [], Str1, (a, c) => S(NodeOrContext(a, c, "local-name()") is { } n ? LocalNameOf(n, c.Model) : string.Empty), usesFocus: true);
        Fn("local-name", [NodeOpt], Str1, (a, c) => S(OptNode(a[0]) is { } n ? LocalNameOf(n, c.Model) : string.Empty));
        Fn("namespace-uri", [], SequenceType.Atomic(XsType.AnyURI), (a, c) => new StringValue(NodeOrContext(a, c, "namespace-uri()") is { } n ? c.Model.GetNamespaceUri(n) : string.Empty, XsType.AnyURI), usesFocus: true);
        Fn("namespace-uri", [NodeOpt], SequenceType.Atomic(XsType.AnyURI), (a, c) => new StringValue(OptNode(a[0]) is { } n ? c.Model.GetNamespaceUri(n) : string.Empty, XsType.AnyURI));
        Fn("root", [], NodeOpt, (a, c) => new NodeItem(c.Model.GetRoot(c.RequireContextNode("root()"))), usesFocus: true);
        Fn("root", [NodeOpt], NodeOpt, (a, c) => OptNode(a[0]) is { } n ? new NodeItem(c.Model.GetRoot(n)) : Sequence.Empty);
        Fn("has-children", [], Bool1, (a, c) => B(HasChildren(c.RequireContextNode("has-children()"), c.Model)), usesFocus: true);
        Fn("has-children", [NodeOpt], Bool1, (a, c) => B(OptNode(a[0]) is { } n && HasChildren(n, c.Model)));
        Fn("path", [], StrOpt, (a, c) => S(PathOf(c.RequireContextNode("path()"), c.Model)), usesFocus: true);
        Fn("path", [NodeOpt], StrOpt, (a, c) => OptNode(a[0]) is { } n ? S(PathOf(n, c.Model)) : Sequence.Empty);
        Fn("lang", [StrOpt], Bool1, (a, c) => B(Lang(Str(a[0]), c.RequireContextNode("lang()"), c.Model)), usesFocus: true);
        Fn("lang", [StrOpt, Node1], Bool1, (a, c) => B(Lang(Str(a[0]), ((NodeItem)a[1][0]).Node, c.Model)));
        Fn("innermost", [NodeAny], NodeAny, (a, c) => KeepNodes(a[0], c.Model, innermost: true));
        Fn("outermost", [NodeAny], NodeAny, (a, c) => KeepNodes(a[0], c.Model, innermost: false));
        Fn("generate-id", [], Str1, (a, c) => S(GenerateId(c.RequireContextNode("generate-id()"), c)), usesFocus: true);
        Fn("generate-id", [NodeOpt], Str1, (a, c) => S(OptNode(a[0]) is { } n ? GenerateId(n, c) : string.Empty));
        foreach (string idFunction in new[] { "id", "idref", "element-with-id" })
        {
            // Without DTDs or schemas there are no ID attributes.
            Fn(idFunction, [StrAny], NodeAny, (a, c) => Sequence.Empty, usesFocus: true);
            Fn(idFunction, [StrAny, Node1], NodeAny, (a, c) => Sequence.Empty);
        }
    }

    private static string NameOf(XPathNode node, XPathModel model) =>
        node.Type is XPathNodeType.Element or XPathNodeType.Attribute or XPathNodeType.ProcessingInstruction ? model.GetName(node) : string.Empty;

    private static string LocalNameOf(XPathNode node, XPathModel model) =>
        node.Type is XPathNodeType.Element or XPathNodeType.Attribute or XPathNodeType.ProcessingInstruction ? model.GetLocalName(node) : string.Empty;

    private static bool HasChildren(XPathNode node, XPathModel model)
    {
        var children = new List<XPathNode>();
        model.AddChildren(node, children);
        return children.Count > 0;
    }

    /// <summary>fn:path: /Q{uri}local[n]/@name/text()[n]...</summary>
    private static string PathOf(XPathNode node, XPathModel model)
    {
        var steps = new List<string>();
        for (XPathNode current = node; ; )
        {
            if (current.Type == XPathNodeType.Root)
            {
                break;
            }

            if (!model.TryGetParent(current, out XPathNode parent))
            {
                break;
            }

            switch (current.Type)
            {
                case XPathNodeType.Attribute:
                    string ns = model.GetNamespaceUri(current);
                    steps.Add("@" + (ns.Length == 0 ? model.GetLocalName(current) : "Q{" + ns + "}" + model.GetLocalName(current)));
                    break;
                case XPathNodeType.Element:
                    steps.Add("Q{" + model.GetNamespaceUri(current) + "}" + model.GetLocalName(current) + "[" + Position(current, parent, model) + "]");
                    break;
                case XPathNodeType.Text:
                    steps.Add("text()[" + Position(current, parent, model) + "]");
                    break;
                case XPathNodeType.Comment:
                    steps.Add("comment()[" + Position(current, parent, model) + "]");
                    break;
                case XPathNodeType.ProcessingInstruction:
                    steps.Add("processing-instruction(" + model.GetName(current) + ")[" + Position(current, parent, model) + "]");
                    break;
            }

            current = parent;
        }

        steps.Reverse();
        return "/" + string.Join("/", steps);
    }

    private static string Position(XPathNode node, XPathNode parent, XPathModel model)
    {
        var siblings = new List<XPathNode>();
        model.AddChildren(parent, siblings);
        int position = 0;
        foreach (XPathNode sibling in siblings)
        {
            bool same = sibling.Type == node.Type &&
                        (node.Type != XPathNodeType.Element || (model.GetLocalName(sibling) == model.GetLocalName(node) && model.GetNamespaceUri(sibling) == model.GetNamespaceUri(node))) &&
                        (node.Type != XPathNodeType.ProcessingInstruction || model.GetName(sibling) == model.GetName(node));
            if (same)
            {
                position++;
            }

            if (sibling.Equals(node))
            {
                break;
            }
        }

        return position.ToString(CultureInfo.InvariantCulture);
    }

    private static bool Lang(string language, XPathNode node, XPathModel model)
    {
        var attributes = new List<XPathNode>();
        for (XPathNode current = node; ; )
        {
            attributes.Clear();
            model.AddAttributes(current, attributes);
            foreach (XPathNode attribute in attributes)
            {
                if (model.GetLocalName(attribute) == "lang" && model.GetNamespaceUri(attribute) == XmlConstants.XmlNamespace)
                {
                    string value = model.GetStringValue(attribute);
                    return value.Equals(language, StringComparison.OrdinalIgnoreCase) ||
                           (value.Length > language.Length && value[language.Length] == '-' && value.StartsWith(language, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (!model.TryGetParent(current, out current))
            {
                return false;
            }
        }
    }

    private static Sequence KeepNodes(Sequence nodes, XPathModel model, bool innermost)
    {
        var all = new List<XPathNode>();
        foreach (Item item in nodes)
        {
            all.Add(((NodeItem)item).Node);
        }

        model.SortAndDeduplicate(all);
        var kept = new List<Item>();
        foreach (XPathNode node in all)
        {
            bool keep = true;
            foreach (XPathNode other in all)
            {
                if (!other.Equals(node) && (innermost ? model.Contains(node, other) : model.Contains(other, node)))
                {
                    keep = false;
                    break;
                }
            }

            if (keep)
            {
                kept.Add(new NodeItem(node));
            }
        }

        return Sequence.From(kept);
    }

    /// <summary>A stable id for the node: from the host when it has its own scheme (XSLT), else from the node's identity.</summary>
    private static string GenerateId(XPathNode node, DynamicContext context)
    {
        if (context.Environment.HostState is IGenerateId host)
        {
            return host.GenerateId(node);
        }

        int hash = node.GetHashCode() & 0x7FFFFFFF;
        return "N" + hash.ToString("x", CultureInfo.InvariantCulture) + "x" + ((int)node.Type).ToString(CultureInfo.InvariantCulture) + (node.Index + 2).ToString(CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ sequences (section 14)

    private static void RegisterSequences()
    {
        Fn("empty", [Any], Bool1, (a, _) => B(a[0].Count == 0));
        Fn("exists", [Any], Bool1, (a, _) => B(a[0].Count > 0));
        Fn("head", [Any], ItemOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : a[0][0]);
        Fn("tail", [Any], Any, (a, _) => Slice(a[0], 1, a[0].Count));
        Fn("insert-before", [Any, Int1, Any], Any, (a, _) =>
        {
            var items = new List<Item>(a[0]);
            long position = Math.Max(1, Math.Min(Int(a[1]), items.Count + 1));
            items.InsertRange((int)position - 1, a[2]);
            return Sequence.From(items);
        });
        Fn("remove", [Any, Int1], Any, (a, _) =>
        {
            long position = Int(a[1]);
            if (position < 1 || position > a[0].Count)
            {
                return a[0];
            }

            var items = new List<Item>(a[0]);
            items.RemoveAt((int)position - 1);
            return Sequence.From(items);
        });
        Fn("reverse", [Any], Any, (a, _) =>
        {
            var items = new List<Item>(a[0]);
            items.Reverse();
            return Sequence.From(items);
        });
        Fn("subsequence", [Any, Dbl1], Any, (a, _) => Subsequence(a[0], Dbl(a[1]), double.PositiveInfinity));
        Fn("subsequence", [Any, Dbl1, Dbl1], Any, (a, _) => Subsequence(a[0], Dbl(a[1]), Dbl(a[2])));
        Fn("unordered", [Any], Any, (a, _) => a[0]);
        Fn("distinct-values", [AtomAny], AtomAny, (a, _) => Distinct(a[0]));
        Fn("distinct-values", [AtomAny, Str1], AtomAny, (a, _) =>
        {
            CheckCollation(a[1]);
            return Distinct(a[0]);
        });
        Fn("index-of", [AtomAny, Atom1], IntAny, (a, _) => IndexOf(a[0], (AtomicValue)a[1][0]));
        Fn("index-of", [AtomAny, Atom1, Str1], IntAny, (a, _) =>
        {
            CheckCollation(a[2]);
            return IndexOf(a[0], (AtomicValue)a[1][0]);
        });
        Fn("deep-equal", [Any, Any], Bool1, (a, c) => B(DeepEqual(a[0], a[1], c)));
        Fn("deep-equal", [Any, Any, Str1], Bool1, (a, c) =>
        {
            CheckCollation(a[2]);
            return B(DeepEqual(a[0], a[1], c));
        });
        Fn("zero-or-one", [Any], ItemOpt, (a, _) => a[0].Count <= 1 ? a[0] : throw XPath3Errors.Error("FORG0003", "zero-or-one() got more than one item"));
        Fn("one-or-more", [Any], Any, (a, _) => a[0].Count >= 1 ? a[0] : throw XPath3Errors.Error("FORG0004", "one-or-more() got an empty sequence"));
        Fn("exactly-one", [Any], Item1, (a, _) => a[0].Count == 1 ? a[0] : throw XPath3Errors.Error("FORG0005", $"exactly-one() got {a[0].Count} items"));
        Fn("count", [Any], Int1, (a, _) => I(a[0].Count));
        Fn("sum", [AtomAny], Atom1, (a, _) => Sum(a[0], DecimalValue.Integer(0)));
        Fn("sum", [AtomAny, AtomOpt], AtomOpt, (a, _) => a[0].Count == 0 ? a[1] : Sum(a[0], DecimalValue.Integer(0)));
        Fn("avg", [AtomAny], AtomOpt, (a, _) =>
        {
            if (a[0].Count == 0)
            {
                return Sequence.Empty;
            }

            AtomicValue total = (AtomicValue)Sum(a[0], DecimalValue.Integer(0));
            return Operations.Arithmetic(ArithmeticOperator.Divide, total, DecimalValue.Integer(a[0].Count));
        });
        Fn("max", [AtomAny], AtomOpt, (a, _) => MinMax(a[0], max: true));
        Fn("max", [AtomAny, Str1], AtomOpt, (a, _) =>
        {
            CheckCollation(a[1]);
            return MinMax(a[0], max: true);
        });
        Fn("min", [AtomAny], AtomOpt, (a, _) => MinMax(a[0], max: false));
        Fn("min", [AtomAny, Str1], AtomOpt, (a, _) =>
        {
            CheckCollation(a[1]);
            return MinMax(a[0], max: false);
        });
    }

    private static Sequence Slice(Sequence value, int start, int end)
    {
        var items = new List<Item>(Math.Max(0, end - start));
        for (int i = start; i < end; i++)
        {
            items.Add(value[i]);
        }

        return Sequence.From(items);
    }

    private static Sequence Subsequence(Sequence value, double start, double length)
    {
        double first = RoundHalfUp(start);
        double end = first + RoundHalfUp(length);
        if (double.IsNaN(first) || double.IsNaN(end))
        {
            return Sequence.Empty;
        }

        var items = new List<Item>();
        for (int i = 0; i < value.Count; i++)
        {
            int position = i + 1;
            if (position >= first && position < end)
            {
                items.Add(value[i]);
            }
        }

        return Sequence.From(items);
    }

    /// <summary>Values compared as with eq (untypedAtomic as a string); NaN equals NaN; incomparable values are distinct.</summary>
    private static AtomicValue Normalized(AtomicValue value) => value.Type == XsType.UntypedAtomic ? new StringValue(value.Lexical) : value;

    private static Sequence Distinct(Sequence values)
    {
        var result = new List<Item>();
        foreach (Item item in values)
        {
            AtomicValue value = Normalized((AtomicValue)item);
            bool seen = false;
            foreach (Item kept in result)
            {
                if (Operations.SameKey(Normalized((AtomicValue)kept), value))
                {
                    seen = true;
                    break;
                }
            }

            if (!seen)
            {
                result.Add(item);
            }
        }

        return Sequence.From(result);
    }

    private static Sequence IndexOf(Sequence values, AtomicValue search)
    {
        search = Normalized(search);
        var positions = new List<Item>();
        for (int i = 0; i < values.Count; i++)
        {
            AtomicValue value = Normalized((AtomicValue)values[i]);
            bool equal;
            try
            {
                equal = Operations.Compare(value, search, equalityOnly: true) == 0;
            }
            catch (XPathException)
            {
                equal = false;
            }

            if (equal)
            {
                positions.Add(DecimalValue.Integer(i + 1));
            }
        }

        return Sequence.From(positions);
    }

    private static Sequence Sum(Sequence values, AtomicValue zero)
    {
        if (values.Count == 0)
        {
            return zero;
        }

        AtomicValue total = NumericOrSelf((AtomicValue)values[0]);
        for (int i = 1; i < values.Count; i++)
        {
            total = Operations.Arithmetic(ArithmeticOperator.Add, total, NumericOrSelf((AtomicValue)values[i]));
        }

        if (!total.IsNumeric && TemporalArithmetic.Compute(ArithmeticOperator.Add, total, total) is null)
        {
            throw XPath3Errors.Error("FORG0006", $"sum() of {total.Type} values is not defined");
        }

        return total;
    }

    private static AtomicValue NumericOrSelf(AtomicValue value) => value.Type == XsType.UntypedAtomic ? Casts.Cast(value, XsType.Double) : value;

    private static Sequence MinMax(Sequence values, bool max)
    {
        if (values.Count == 0)
        {
            return Sequence.Empty;
        }

        // untypedAtomic compares as a double; mixed numbers are promoted; NaN wins.
        var normalized = new List<AtomicValue>(values.Count);
        bool anyDouble = false, anyFloat = false, anyDecimal = false;
        foreach (Item item in values)
        {
            AtomicValue value = NumericOrSelf((AtomicValue)item);
            if (value.Type == XsType.AnyURI)
            {
                value = new StringValue(value.Lexical);
            }

            anyDouble |= value.Type == XsType.Double;
            anyFloat |= value.Type == XsType.Float;
            anyDecimal |= value is DecimalValue { IsInteger: false };
            normalized.Add(value);
        }

        AtomicValue best = normalized[0];
        foreach (AtomicValue value in normalized)
        {
            if (value is DoubleValue d && double.IsNaN(d.Value))
            {
                best = value;
                break;
            }

            int? c = Operations.Compare(value, best, equalityOnly: false);
            if (c is null)
            {
                best = value;
                break;
            }

            if (max ? c > 0 : c < 0)
            {
                best = value;
            }
        }

        if (best.IsNumeric)
        {
            XsType type = anyDouble ? XsType.Double : anyFloat ? XsType.Float : anyDecimal ? XsType.Decimal : best.Type;
            if (!ReferenceEquals(type, best.Type) && !(best.Type.IsInteger && type == XsType.Integer))
            {
                best = Casts.Cast(best, type);
            }
        }

        return best;
    }

    /// <summary>fn:deep-equal (section 14.2.1).</summary>
    internal static bool DeepEqual(Sequence a, Sequence b, DynamicContext context)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            if (!DeepEqualItems(a[i], b[i], context))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DeepEqualItems(Item x, Item y, DynamicContext context)
    {
        switch (x)
        {
            case AtomicValue ax when y is AtomicValue ay:
                return Operations.SameKey(Normalized(ax), Normalized(ay));
            case NodeItem nx when y is NodeItem ny:
                return DeepEqualNodes(nx.Node, ny.Node, context.Model);
            case MapItem mx when y is MapItem my:
                if (mx.EntryCount != my.EntryCount)
                {
                    return false;
                }

                foreach (var entry in mx.Entries)
                {
                    if (!my.TryGet(entry.Key, out Sequence other) || !DeepEqual(entry.Value, other, context))
                    {
                        return false;
                    }
                }

                return true;
            case ArrayItem rx when y is ArrayItem ry:
                if (rx.Members.Count != ry.Members.Count)
                {
                    return false;
                }

                for (int i = 0; i < rx.Members.Count; i++)
                {
                    if (!DeepEqual(rx.Members[i], ry.Members[i], context))
                    {
                        return false;
                    }
                }

                return true;
            case FunctionItem when y is FunctionItem:
                throw XPath3Errors.Error("FOTY0015", "deep-equal() cannot compare function items");
            default:
                return false;
        }
    }

    private static bool DeepEqualNodes(XPathNode x, XPathNode y, XPathModel model)
    {
        if (x.Type != y.Type)
        {
            return false;
        }

        switch (x.Type)
        {
            case XPathNodeType.Root:
                return DeepEqualChildren(x, y, model);
            case XPathNodeType.Element:
                if (model.GetLocalName(x) != model.GetLocalName(y) || model.GetNamespaceUri(x) != model.GetNamespaceUri(y))
                {
                    return false;
                }

                var ax = new List<XPathNode>();
                var ay = new List<XPathNode>();
                model.AddAttributes(x, ax);
                model.AddAttributes(y, ay);
                if (ax.Count != ay.Count)
                {
                    return false;
                }

                foreach (XPathNode attribute in ax)
                {
                    if (!ay.Exists(other => DeepEqualNodes(attribute, other, model)))
                    {
                        return false;
                    }
                }

                return DeepEqualChildren(x, y, model);
            case XPathNodeType.Attribute:
                return model.GetLocalName(x) == model.GetLocalName(y) && model.GetNamespaceUri(x) == model.GetNamespaceUri(y) &&
                       model.GetStringValue(x) == model.GetStringValue(y);
            case XPathNodeType.ProcessingInstruction:
                return model.GetName(x) == model.GetName(y) && model.GetStringValue(x) == model.GetStringValue(y);
            default:
                return model.GetStringValue(x) == model.GetStringValue(y);
        }
    }

    /// <summary>Children compared in order, ignoring comments and processing instructions (text is merged first).</summary>
    private static bool DeepEqualChildren(XPathNode x, XPathNode y, XPathModel model)
    {
        List<object> cx = SignificantChildren(x, model);
        List<object> cy = SignificantChildren(y, model);
        if (cx.Count != cy.Count)
        {
            return false;
        }

        for (int i = 0; i < cx.Count; i++)
        {
            if (cx[i] is string sx ? !(cy[i] is string sy && sx == sy) : cy[i] is string || !DeepEqualNodes((XPathNode)cx[i], (XPathNode)cy[i], model))
            {
                return false;
            }
        }

        return true;
    }

    private static List<object> SignificantChildren(XPathNode node, XPathModel model)
    {
        var children = new List<XPathNode>();
        model.AddChildren(node, children);
        var result = new List<object>();
        StringBuilder? text = null;
        foreach (XPathNode child in children)
        {
            if (child.Type == XPathNodeType.Text)
            {
                (text ??= new StringBuilder()).Append(model.GetStringValue(child));
            }
            else if (child.Type == XPathNodeType.Element)
            {
                if (text is not null)
                {
                    result.Add(text.ToString());
                    text = null;
                }

                result.Add(child);
            }
        }

        if (text is not null)
        {
            result.Add(text.ToString());
        }

        return result;
    }

    // ------------------------------------------------------------------ context and errors (sections 3 and 15)

    private static void RegisterContextAndErrors()
    {
        Fn("position", [], Int1, (_, c) => c.ContextItem is null ? throw XPath3Errors.Error("XPDY0002", "position(): there is no context item") : I(c.Position), usesFocus: true);
        Fn("last", [], Int1, (_, c) => c.ContextItem is null ? throw XPath3Errors.Error("XPDY0002", "last(): there is no context item") : I(c.Size), usesFocus: true);
        Fn("static-base-uri", [], SequenceType.Atomic(XsType.AnyURI, Occurrence.ZeroOrOne), (_, _) => Sequence.Empty);
        Fn("default-collation", [], Str1, (_, _) => S(CodepointCollation));
        Fn("default-language", [], SequenceType.Atomic(XsType.Language), (_, _) => new StringValue("en", XsType.Language));
        Fn("error", [], new SequenceType(null, Occurrence.ZeroOrOne), (_, _) => throw XPath3Errors.Error("FOER0000", "fn:error() was called"));
        Fn("error", [QNameOpt], new SequenceType(null, Occurrence.ZeroOrOne), (a, _) => throw UserError(a[0], null));
        Fn("error", [QNameOpt, Str1], new SequenceType(null, Occurrence.ZeroOrOne), (a, _) => throw UserError(a[0], Str(a[1])));
        Fn("error", [QNameOpt, Str1, Any], new SequenceType(null, Occurrence.ZeroOrOne), (a, _) => throw UserError(a[0], Str(a[1])));
        Fn("trace", [Any], Any, (a, c) =>
        {
            c.Environment.Trace?.Invoke(Describe(a[0], c.Model));
            return a[0];
        });
        Fn("trace", [Any, Str1], Any, (a, c) =>
        {
            c.Environment.Trace?.Invoke(Str(a[1]) + ": " + Describe(a[0], c.Model));
            return a[0];
        });
    }

    private static XPathException UserError(Sequence code, string? description)
    {
        // The specification's codes (err namespace) by local name; others as Q{uri}local, so hosts can tell them apart.
        XName3? q = code.Count == 0 ? null : ((QNameValue)code[0]).Name;
        string name = q is not { } n ? "FOER0000" : n.NamespaceUri == StaticContext.ErrNamespace ? n.LocalName : "Q{" + n.NamespaceUri + "}" + n.LocalName;
        return XPath3Errors.Error(name, description ?? "fn:error() was called");
    }

    private static string Describe(Sequence value, XPathModel model)
    {
        var parts = new List<string>();
        foreach (Item item in value)
        {
            parts.Add(item is FunctionItem ? "function" : Values.StringOf(item, model));
        }

        return string.Join(" ", parts);
    }
}

/// <summary>A host with its own generate-id() values (XSLT keeps them stable for a transformation).</summary>
internal interface IGenerateId
{
    string GenerateId(XPathNode node);
}
