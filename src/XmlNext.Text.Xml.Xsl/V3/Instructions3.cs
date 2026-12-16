using System.Collections.Generic;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>An instruction of a sequence constructor.</summary>
internal abstract class Instr3
{
    public long? Line { get; set; }

    public abstract void Execute(Runtime3 runtime, Receiver3 output);
}

internal sealed class TextInstr3(string text, bool disableEscaping) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output) => output.Text(text, disableEscaping);
}

/// <summary>xsl:value-of: the string values of the selected items (or of the content) joined by the separator.</summary>
internal sealed class ValueOfInstr3(XExpr? select, Instr3[] body, Avt? separator, bool disableEscaping) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        string text = select is not null
            ? runtime.JoinStrings(select.Evaluate(runtime), separator?.Evaluate(runtime) ?? " ")
            : runtime.JoinStrings(runtime.ExecuteSequence(body), separator?.Evaluate(runtime) ?? string.Empty, mergeText: true);
        output.Text(text, disableEscaping);
    }
}

/// <summary>xsl:sequence: the selected items (or the content) as they are.</summary>
internal sealed class SequenceInstr3(XExpr? select, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        if (select is null)
        {
            runtime.Run(body, output);
            return;
        }

        foreach (Item item in select.Evaluate(runtime))
        {
            output.Append(item);
        }
    }
}

internal sealed class CopyOfInstr3(XExpr select, bool copyNamespaces) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        foreach (Item item in select.Evaluate(runtime))
        {
            if (item is NodeItem node)
            {
                runtime.CopyNode(node.Node, output, copyNamespaces);
            }
            else
            {
                output.Append(item);
            }
        }
    }
}

/// <summary>xsl:copy: a shallow copy of the context item (or of the selected one), with the content inside.</summary>
internal sealed class CopyInstr3(XExpr? select, Instr3[] body, List<QName> attributeSets, bool copyNamespaces) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        Item? item = select is null ? runtime.Item : select.Evaluate(runtime) is { Count: 1 } one ? one[0] : null;
        if (item is null)
        {
            if (select is null)
            {
                throw Runtime3.Error("XTTE0945", "xsl:copy: there is no context item");
            }

            return;
        }

        if (item is not NodeItem { Node: var node })
        {
            output.Append(item);
            return;
        }

        XPathModel model = runtime.Model;
        switch (node.Type)
        {
            case XPathNodeType.Element:
                (string prefix, string local) = Runtime3.SplitName(model.GetName(node));
                output.StartElement(prefix, local, model.GetNamespaceUri(node));
                if (copyNamespaces)
                {
                    runtime.CopyNamespaces(node, output, inherited: true);
                }

                runtime.WithFocus(item, () =>
                {
                    runtime.UseAttributeSets(attributeSets, output);
                    runtime.Run(body, output);
                });
                output.EndElement();
                return;
            case XPathNodeType.Root:
                runtime.WithFocus(item, () => runtime.Run(body, output));
                return;
            default:
                runtime.CopyNode(node, output, copyNamespaces);
                return;
        }
    }
}

/// <summary>A literal result element.</summary>
internal sealed class LiteralElementInstr3(
    string prefix, string localName, string namespaceUri, List<KeyValuePair<string, string>> namespaces,
    List<(string Prefix, string LocalName, string NamespaceUri, Avt Value)> attributes, List<QName> attributeSets, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        output.StartElement(prefix, localName, namespaceUri);
        foreach (KeyValuePair<string, string> ns in namespaces)
        {
            output.Namespace(ns.Key, ns.Value);
        }

        runtime.UseAttributeSets(attributeSets, output);
        foreach (var attribute in attributes)
        {
            output.Attribute(attribute.Prefix, attribute.LocalName, attribute.NamespaceUri, attribute.Value.Evaluate(runtime));
        }

        runtime.Run(body, output);
        output.EndElement();
    }
}

/// <summary>A computed name of xsl:element or xsl:attribute: a lexical QName resolved with the instruction's namespaces.</summary>
internal sealed class ComputedName(Avt name, Avt? ns, IReadOnlyDictionary<string, string> namespaces, bool forAttribute)
{
    public (string Prefix, string LocalName, string NamespaceUri) Evaluate(Runtime3 runtime)
    {
        string text = name.Evaluate(runtime).Trim();
        string prefix = string.Empty, local = text, uri;
        if (text.StartsWith("Q{", StringComparison.Ordinal) && text.IndexOf('}') is int close and > 1)
        {
            uri = text.Substring(2, close - 2);
            local = text.Substring(close + 1);
        }
        else
        {
            int colon = text.IndexOf(':');
            if (colon >= 0)
            {
                prefix = text.Substring(0, colon);
                local = text.Substring(colon + 1);
            }

            if (!Names.IsNCName(local) || (colon >= 0 && !Names.IsNCName(prefix)) || (forAttribute && text == "xmlns"))
            {
                throw Runtime3.Error(forAttribute ? "XTDE0850" : "XTDE0820", $"'{text}' is not a valid {(forAttribute ? "attribute" : "element")} name");
            }

            if (ns is not null)
            {
                uri = ns.Evaluate(runtime);
            }
            else if (prefix.Length == 0)
            {
                uri = forAttribute ? string.Empty : namespaces.TryGetValue(string.Empty, out string? d) ? d : string.Empty;
            }
            else if (prefix == "xml")
            {
                uri = XmlConstants.XmlNamespace;
            }
            else if (!namespaces.TryGetValue(prefix, out uri!))
            {
                throw Runtime3.Error(forAttribute ? "XTDE0860" : "XTDE0830", $"the prefix of '{text}' is not declared");
            }
        }

        if (ns is not null && text.IndexOf(':') < 0)
        {
            uri = ns.Evaluate(runtime);
        }

        return (prefix, local, uri);
    }
}

internal sealed class ElementInstr3(ComputedName name, List<QName> attributeSets, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        (string prefix, string local, string uri) = name.Evaluate(runtime);
        output.StartElement(prefix, local, uri);
        runtime.UseAttributeSets(attributeSets, output);
        runtime.Run(body, output);
        output.EndElement();
    }
}

internal sealed class AttributeInstr3(ComputedName name, XExpr? select, Instr3[] body, Avt? separator) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        (string prefix, string local, string uri) = name.Evaluate(runtime);
        string value = select is not null
            ? runtime.JoinStrings(select.Evaluate(runtime), separator?.Evaluate(runtime) ?? " ")
            : runtime.JoinStrings(runtime.ExecuteSequence(body), separator?.Evaluate(runtime) ?? string.Empty, mergeText: true);
        output.Attribute(prefix, local, uri, value);
    }
}

internal sealed class CommentInstr3(XExpr? select, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        string text = select is not null ? runtime.JoinStrings(select.Evaluate(runtime), " ") : runtime.JoinStrings(runtime.ExecuteSequence(body), string.Empty, mergeText: true);
        output.Comment(text.Replace("--", "- -").EndsWith("-", StringComparison.Ordinal) ? text.Replace("--", "- -") + " " : text.Replace("--", "- -"));
    }
}

internal sealed class ProcessingInstructionInstr3(Avt name, XExpr? select, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        string target = name.Evaluate(runtime).Trim();
        if (!Names.IsNCName(target) || string.Equals(target, "xml", StringComparison.OrdinalIgnoreCase))
        {
            throw Runtime3.Error("XTDE0890", $"'{target}' is not a valid processing-instruction name");
        }

        string text = select is not null ? runtime.JoinStrings(select.Evaluate(runtime), " ") : runtime.JoinStrings(runtime.ExecuteSequence(body), string.Empty, mergeText: true);
        output.ProcessingInstruction(target, text.Replace("?>", "? >").TrimStart());
    }
}

internal sealed class NamespaceInstr3(Avt name, XExpr? select, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        string prefix = name.Evaluate(runtime).Trim();
        string uri = select is not null ? runtime.JoinStrings(select.Evaluate(runtime), " ") : runtime.JoinStrings(runtime.ExecuteSequence(body), string.Empty, mergeText: true);
        if (uri.Length == 0)
        {
            throw Runtime3.Error("XTDE0930", $"xsl:namespace: the namespace of '{prefix}' is empty");
        }

        if ((prefix.Length > 0 && !Names.IsNCName(prefix)) || prefix == "xmlns")
        {
            throw Runtime3.Error("XTDE0920", $"xsl:namespace: '{prefix}' is not a valid prefix");
        }

        output.Namespace(prefix, uri);
    }
}

internal sealed class IfInstr3(XExpr test, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        if (test.EvaluateBoolean(runtime))
        {
            runtime.Run(body, output);
        }
    }
}

internal sealed class ChooseInstr3(List<(XExpr Test, Instr3[] Body)> whens, Instr3[]? otherwise) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        foreach ((XExpr test, Instr3[] body) in whens)
        {
            if (test.EvaluateBoolean(runtime))
            {
                runtime.Run(body, output);
                return;
            }
        }

        if (otherwise is not null)
        {
            runtime.Run(otherwise, output);
        }
    }
}

/// <summary>A local xsl:variable (its value goes into a frame slot).</summary>
internal sealed class VariableInstr3(int slot, XExpr? select, Instr3[] body, SequenceType? type, string name) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output) =>
        runtime.Frame[slot] = runtime.BindingValue(select, body, type, $"the variable ${name}", "XTTE0570");
}

/// <summary>An xsl:with-param, evaluated in the caller.</summary>
internal sealed class WithParam3(QName name, XExpr? select, Instr3[] body, SequenceType? type, bool tunnel)
{
    public QName Name => name;

    public bool Tunnel => tunnel;

    public Sequence Evaluate(Runtime3 runtime) => runtime.BindingValue(select, body, type, $"the parameter ${name}", "XTTE0590");
}

/// <summary>An xsl:sort key.</summary>
internal sealed class Sort3(XExpr? select, Instr3[] body, Avt? order, Avt? dataType, Avt? lang, Avt? caseOrder, Avt? collation)
{
    public SortSpec Prepare(Runtime3 runtime)
    {
        string? collationUri = collation?.Evaluate(runtime);
        if (collationUri is not null && collationUri != FunctionLibrary.CodepointCollation)
        {
            throw Runtime3.Error("XTDE1035", $"xsl:sort: the collation '{collationUri}' is not supported");
        }

        string? language = lang?.Evaluate(runtime);
        return new SortSpec(
            this,
            (order?.Evaluate(runtime) ?? "ascending") == "descending",
            dataType?.Evaluate(runtime),
            string.IsNullOrEmpty(language) ? null : CultureInfo.GetCultureInfo(language!).CompareInfo,
            caseOrder?.Evaluate(runtime));
    }

    public AtomicValue? Key(Runtime3 runtime)
    {
        Sequence value = select is not null ? select.Evaluate(runtime) : runtime.ExecuteSequence(body);
        Sequence atomized = Values.Atomize(value, runtime.Model);
        if (atomized.Count > 1 && select is not null)
        {
            throw Runtime3.Error("XTTE1020", "xsl:sort: a sort key has more than one item");
        }

        return atomized.Count == 0 ? null : (AtomicValue)atomized[0];
    }
}

internal sealed class SortSpec(Sort3 sort, bool descending, string? dataType, CompareInfo? compare, string? caseOrder)
{
    public Sort3 Sort => sort;

    public int Compare(AtomicValue? a, AtomicValue? b)
    {
        int c = CompareCore(a, b);
        return descending ? -c : c;
    }

    private int CompareCore(AtomicValue? a, AtomicValue? b)
    {
        if (dataType == "number")
        {
            double x = ToNumber(a), y = ToNumber(b);
            return double.IsNaN(x) ? (double.IsNaN(y) ? 0 : -1) : double.IsNaN(y) ? 1 : x.CompareTo(y);
        }

        if (a is null || b is null)
        {
            return a is null ? (b is null ? 0 : -1) : 1; // the empty key sorts first
        }

        if (dataType == "text" || a.Type == XsType.UntypedAtomic || b.Type == XsType.UntypedAtomic || compare is not null || caseOrder is not null)
        {
            string x = a.Lexical, y = b.Lexical;
            if (compare is not null || caseOrder is not null)
            {
                CompareInfo info = compare ?? CultureInfo.InvariantCulture.CompareInfo;
                int c = info.Compare(x, y, CompareOptions.IgnoreCase);
                if (c != 0 || caseOrder is null)
                {
                    return c != 0 ? c : info.Compare(x, y, CompareOptions.None);
                }

                for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
                {
                    if (x[i] != y[i])
                    {
                        bool upperFirst = caseOrder == "upper-first";
                        return char.IsUpper(x[i]) == upperFirst ? -1 : 1;
                    }
                }

                return x.Length.CompareTo(y.Length);
            }

            return Math.Sign(string.CompareOrdinal(Operations.CodepointKey(x), Operations.CodepointKey(y)));
        }

        if (a is DoubleValue { Value: double.NaN } || b is DoubleValue { Value: double.NaN })
        {
            bool nanA = a is DoubleValue { Value: double.NaN }, nanB = b is DoubleValue { Value: double.NaN };
            return nanA == nanB ? 0 : nanA ? -1 : 1;
        }

        return Operations.Compare(a, b, equalityOnly: false)
            ?? throw Runtime3.Error("XTDE1030", $"xsl:sort: {a.Type} and {b.Type} cannot be compared");
    }

    private static double ToNumber(AtomicValue? value)
    {
        if (value is null)
        {
            return double.NaN;
        }

        if (value.IsNumeric)
        {
            return Operations.ToDouble(value);
        }

        return Casts.TryParseDouble(value.Lexical.Trim(), out double d) ? d : double.NaN;
    }
}

/// <summary>Sorting for xsl:apply-templates, xsl:for-each, xsl:for-each-group and xsl:perform-sort (stable).</summary>
internal static class Sorting
{
    public static List<Item> Sort(List<Item> items, List<Sort3> sorts, Runtime3 runtime, Action<int>? beforeKeys = null)
    {
        if (sorts.Count == 0 || items.Count < 2)
        {
            return items;
        }

        var specs = new List<SortSpec>(sorts.Count);
        foreach (Sort3 sort in sorts)
        {
            specs.Add(sort.Prepare(runtime));
        }

        var keys = new AtomicValue?[items.Count, sorts.Count];
        runtime.ForEachFocus(items, i =>
        {
            beforeKeys?.Invoke(i);
            for (int k = 0; k < specs.Count; k++)
            {
                keys[i, k] = specs[k].Sort.Key(runtime);
            }
        });

        var order = new int[items.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        try
        {
            Array.Sort(order, (x, y) =>
            {
                for (int k = 0; k < specs.Count; k++)
                {
                    int c = specs[k].Compare(keys[x, k], keys[y, k]);
                    if (c != 0)
                    {
                        return c;
                    }
                }

                return x.CompareTo(y);
            });
        }
        catch (InvalidOperationException e) when (e.InnerException is XsltException or XPathException)
        {
            ExceptionDispatchInfo.Capture(e.InnerException!).Throw();
            throw;
        }

        var sorted = new List<Item>(items.Count);
        foreach (int i in order)
        {
            sorted.Add(items[i]);
        }

        return sorted;
    }
}

internal sealed class ForEachInstr3(XExpr select, List<Sort3> sorts, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        List<Item> items = Sorting.Sort(new List<Item>(select.Evaluate(runtime)), sorts, runtime);
        runtime.ForEachFocus(items, _ => runtime.Run(body, output), current: true);
    }
}

internal sealed class PerformSortInstr3(XExpr? select, List<Sort3> sorts, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        Sequence input = select is not null ? select.Evaluate(runtime) : runtime.ExecuteSequence(body);
        foreach (Item item in Sorting.Sort(new List<Item>(input), sorts, runtime))
        {
            output.Append(item);
        }
    }
}

internal sealed class ApplyTemplatesInstr3(XExpr? select, QName? mode, bool currentMode, List<Sort3> sorts, List<WithParam3> parameters) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        Sequence items = select is not null ? select.Evaluate(runtime) : runtime.ChildNodes();
        List<Item> sorted = Sorting.Sort(new List<Item>(items), sorts, runtime);
        (Dictionary<QName, Sequence>? normal, Dictionary<QName, Sequence>? tunnel) = runtime.EvaluateParams(parameters);
        Mode3 target = currentMode ? runtime.CurrentMode ?? runtime.Program.DefaultMode : runtime.FindMode(mode ?? QName.None);
        runtime.ApplyTemplates(sorted, target, normal, tunnel, output);
    }
}

internal sealed class CallTemplateInstr3(Template3 template, List<WithParam3> parameters) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        (Dictionary<QName, Sequence>? normal, Dictionary<QName, Sequence>? tunnel) = runtime.EvaluateParams(parameters);
        runtime.InvokeTemplate(template, normal, tunnel, output, runtime.CurrentRule, runtime.CurrentMode);
    }
}

/// <summary>xsl:next-match and xsl:apply-imports.</summary>
internal sealed class NextMatchInstr3(bool imports, List<WithParam3> parameters) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        (Dictionary<QName, Sequence>? normal, Dictionary<QName, Sequence>? tunnel) = runtime.EvaluateParams(parameters);
        runtime.NextMatch(imports, normal, tunnel, output);
    }
}

internal sealed class MessageInstr3(XExpr? select, Instr3[] body, Avt? terminate, Avt? errorCode, IReadOnlyDictionary<string, string> namespaces) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        Sequence content = select is not null ? select.Evaluate(runtime) : runtime.ExecuteSequence(body);
        string text = runtime.JoinStrings(content, select is not null ? " " : string.Empty, mergeText: true);
        string? stop = terminate?.Evaluate(runtime).Trim();
        if (stop is "yes" or "true" or "1")
        {
            string code = errorCode is null ? "XTMM9000" : Runtime3.ErrorCodeOf(errorCode.Evaluate(runtime), namespaces);
            throw Runtime3.Error(code, $"xsl:message terminated the transformation: {text}");
        }

        runtime.Message(text);
    }
}

/// <summary>xsl:for-each-group (section 14).</summary>
internal sealed class ForEachGroupInstr3(XExpr select, XExpr? groupBy, XExpr? groupAdjacent, Pattern3? startingWith, Pattern3? endingWith, bool composite, List<Sort3> sorts, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        var population = new List<Item>(select.Evaluate(runtime));
        var groups = new List<(List<Item> Items, Sequence? Key)>();
        if (groupBy is not null || groupAdjacent is not null)
        {
            var index = new Dictionary<object, int>();
            object? previous = null;
            runtime.ForEachFocus(population, i =>
            {
                Sequence keys = Values.Atomize((groupBy ?? groupAdjacent)!.Evaluate(runtime), runtime.Model);
                if (groupAdjacent is not null || composite)
                {
                    if (groupAdjacent is not null && !composite && keys.Count != 1)
                    {
                        throw Runtime3.Error("XTTE1100", "xsl:for-each-group: group-adjacent needs exactly one key value");
                    }

                    object k = CompositeKey(keys);
                    if (groupAdjacent is not null)
                    {
                        if (previous is not null && k.Equals(previous))
                        {
                            groups[groups.Count - 1].Items.Add(population[i]);
                        }
                        else
                        {
                            groups.Add((new List<Item> { population[i] }, keys));
                            previous = k;
                        }

                        return;
                    }

                    AddTo(index, k, keys, population[i]);
                    return;
                }

                // group-by: an item joins one group per distinct key value.
                var seen = new HashSet<object>();
                foreach (Item key in keys)
                {
                    object k = MapItem.KeyOf(Normalize((AtomicValue)key));
                    if (seen.Add(k))
                    {
                        AddTo(index, k, key, population[i]);
                    }
                }
            }, current: true);
        }
        else
        {
            Pattern3 pattern = (startingWith ?? endingWith)!;
            List<Item>? group = null;
            bool startNext = false;
            foreach (Item item in population)
            {
                bool matches = item is NodeItem && pattern.Matches(item, runtime);
                if (group is null || startNext || (startingWith is not null && matches))
                {
                    group = new List<Item>();
                    groups.Add((group, null));
                }

                group.Add(item);
                startNext = endingWith is not null && matches;
            }
        }

        // Sorting groups: the sort keys are evaluated with the group's first item as context and the group current.
        if (sorts.Count > 0)
        {
            var leaders = new List<Item>();
            foreach (var g in groups)
            {
                leaders.Add(g.Items[0]);
            }

            // Sort the group numbers (as integers) by the keys of each group: current-group() is that group.
            var numbers = new List<Item>(groups.Count);
            for (int i = 0; i < groups.Count; i++)
            {
                numbers.Add(new GroupIndex(i, leaders[i]));
            }

            Sequence? savedGroup = runtime.CurrentGroup, savedKey = runtime.CurrentGroupingKey;
            List<Item> sortedNumbers;
            try
            {
                sortedNumbers = Sorting.Sort(numbers, sorts, runtime, i =>
                {
                    runtime.Item = groups[i].Items[0];
                    runtime.CurrentGroup = Sequence.From(groups[i].Items);
                    runtime.CurrentGroupingKey = groups[i].Key;
                });
            }
            finally
            {
                runtime.CurrentGroup = savedGroup;
                runtime.CurrentGroupingKey = savedKey;
            }

            var ordered = new List<(List<Item> Items, Sequence? Key)>(groups.Count);
            foreach (Item number in sortedNumbers)
            {
                ordered.Add(groups[((GroupIndex)number).Index]);
            }

            groups = ordered;
        }

        runtime.RunGroups(groups, body, output);

        void AddTo(Dictionary<object, int> index, object k, Sequence key, Item item)
        {
            if (!index.TryGetValue(k, out int at))
            {
                index[k] = at = groups.Count;
                groups.Add((new List<Item>(), key));
            }

            groups[at].Items.Add(item);
        }
    }

    private static AtomicValue Normalize(AtomicValue value) =>
        value.Type == XsType.UntypedAtomic || value.Type == XsType.AnyURI ? new StringValue(value.Lexical) : value;

    private static object CompositeKey(Sequence keys)
    {
        var builder = new StringBuilder();
        foreach (Item key in keys)
        {
            object k = MapItem.KeyOf(Normalize((AtomicValue)key));
            if (k is decimal d)
            {
                k = d / 1.0000000000000000000000000000m; // drop the scale: 1 and 1.0 are one key
            }

            if (k is XName3 q)
            {
                k = q.ToEQName();
            }
            builder.Append(k.GetType().Name).Append(':').Append(Convert.ToString(k, CultureInfo.InvariantCulture)).Append('\u0001');
        }

        return builder.ToString();
    }
}

/// <summary>xsl:analyze-string (section 15).</summary>
internal sealed class AnalyzeStringInstr3(XExpr select, Avt regex, Avt? flags, Instr3[]? matching, Instr3[]? nonMatching) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        Sequence value = Values.Atomize(select.Evaluate(runtime), runtime.Model);
        string input = value.Count == 0 ? string.Empty : ((AtomicValue)value.ExactlyOne("xsl:analyze-string select")).Lexical;
        XPathRegex compiled;
        try
        {
            compiled = XPathRegex.Get(regex.Evaluate(runtime), flags?.Evaluate(runtime) ?? string.Empty);
        }
        catch (XPathException e)
        {
            throw Runtime3.Error(e.ErrorCode == "FORX0001" ? "XTDE1145" : "XTDE1140", e.Message);
        }

        if (compiled.Regex.IsMatch(string.Empty))
        {
            throw Runtime3.Error("XTDE1150", "xsl:analyze-string: the regular expression matches a zero-length string");
        }

        int position = 0;
        foreach (Match match in compiled.Regex.Matches(input))
        {
            if (match.Index > position && nonMatching is not null)
            {
                runtime.WithText(input.Substring(position, match.Index - position), null, () => runtime.Run(nonMatching, output));
            }

            if (matching is not null)
            {
                var groups = new string[match.Groups.Count];
                for (int g = 0; g < groups.Length; g++)
                {
                    groups[g] = match.Groups[g].Success ? match.Groups[g].Value : string.Empty;
                }

                runtime.WithText(match.Value, groups, () => runtime.Run(matching, output));
            }

            position = match.Index + match.Length;
        }

        if (position < input.Length && nonMatching is not null)
        {
            runtime.WithText(input.Substring(position), null, () => runtime.Run(nonMatching, output));
        }
    }
}

/// <summary>xsl:document: a new document node with the content.</summary>
internal sealed class DocumentInstr3(Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output) => output.Append(runtime.TemporaryTree(body));
}

/// <summary>xsl:result-document: a secondary result (or the principal one, without href).</summary>
internal sealed class ResultDocumentInstr3(Avt? href, QName? format, Dictionary<string, Avt> overrides, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        string uri = href?.Evaluate(runtime) ?? string.Empty;
        if (uri.Length == 0)
        {
            runtime.Run(body, output);
            return;
        }

        runtime.ResultDocument(uri, format, overrides, body);
    }
}

/// <summary>xsl:number (section 12).</summary>
internal sealed class NumberInstr3(XExpr? value, XExpr? select, string level, Pattern3? count, Pattern3? from, Avt format, Avt? groupingSeparator, Avt? groupingSize, Avt? startAt) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        var numbers = new List<double>();
        if (value is not null)
        {
            foreach (Item item in Values.Atomize(value.Evaluate(runtime), runtime.Model))
            {
                double d = item is AtomicValue { IsNumeric: true } n ? Operations.ToDouble(n)
                    : Casts.TryParseDouble(((AtomicValue)item).Lexical.Trim(), out double parsed) ? parsed : double.NaN;
                if (double.IsNaN(d) || double.IsInfinity(d) || d < 0)
                {
                    output.Text(DoubleValue.FormatDouble(d, isFloat: false));
                    return;
                }

                numbers.Add(Numbering.RoundValue(d));
            }
        }
        else
        {
            Item? target = select is not null ? select.Evaluate(runtime).ExactlyOne("xsl:number select") : runtime.Item;
            if (target is not NodeItem { Node: var node })
            {
                throw Runtime3.Error("XTTE0990", "xsl:number: the item to number is not a node");
            }

            numbers.AddRange(Count(node, runtime));
        }

        if (startAt is not null)
        {
            string[] starts = startAt.Evaluate(runtime).Split([' '], StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < numbers.Count && starts.Length > 0; i++)
            {
                numbers[i] += double.Parse(starts[Math.Min(i, starts.Length - 1)], CultureInfo.InvariantCulture) - 1;
            }
        }

        string? separator = groupingSeparator?.Evaluate(runtime);
        int size = groupingSize is not null && int.TryParse(groupingSize.Evaluate(runtime), out int s) ? s : 0;
        output.Text(Numbering.Format(numbers, format.Evaluate(runtime), separator, size));
    }

    private List<double> Count(XPathNode node, Runtime3 runtime)
    {
        XPathModel model = runtime.Model;
        bool Counted(XPathNode n) => count is not null
            ? count.Matches(new NodeItem(n), runtime)
            : n.Type == node.Type && (n.Type is not (XPathNodeType.Element or XPathNodeType.Attribute or XPathNodeType.ProcessingInstruction) ||
                                      (model.GetLocalName(n) == model.GetLocalName(node) && model.GetNamespaceUri(n) == model.GetNamespaceUri(node)));
        bool IsFrom(XPathNode n) => from is not null && from.Matches(new NodeItem(n), runtime);

        var result = new List<double>();
        switch (level)
        {
            case "any":
                int total = 0;
                var all = new List<XPathNode>();
                Runtime3.Preceding(node, model, all); // in reverse document order, ancestors included
                if (Counted(node))
                {
                    total++;
                }

                foreach (XPathNode n in all)
                {
                    if (IsFrom(n))
                    {
                        break;
                    }

                    if (Counted(n))
                    {
                        total++;
                    }
                }

                if (total > 0)
                {
                    result.Add(total);
                }

                return result;
            case "multiple":
                for (XPathNode current = node; ; )
                {
                    if (IsFrom(current))
                    {
                        break;
                    }

                    if (Counted(current))
                    {
                        result.Insert(0, SiblingNumber(current, model, Counted));
                    }

                    if (!model.TryGetParent(current, out XPathNode parent))
                    {
                        break;
                    }

                    current = parent;
                }

                return result;
            default:
                for (XPathNode current = node; ; )
                {
                    if (Counted(current))
                    {
                        result.Add(SiblingNumber(current, model, Counted));
                        return result;
                    }

                    if (IsFrom(current) || !model.TryGetParent(current, out XPathNode parent))
                    {
                        return result;
                    }

                    current = parent;
                }
        }
    }

    private static double SiblingNumber(XPathNode node, XPathModel model, Func<XPathNode, bool> counted)
    {
        if (!model.TryGetParent(node, out XPathNode parent))
        {
            return 1;
        }

        var siblings = new List<XPathNode>();
        if (node.Type == XPathNodeType.Attribute)
        {
            return 1;
        }

        model.AddChildren(parent, siblings);
        int number = 0;
        foreach (XPathNode sibling in siblings)
        {
            if (counted(sibling))
            {
                number++;
            }

            if (sibling.Equals(node))
            {
                break;
            }
        }

        return number;
    }
}

/// <summary>A group's number while groups are sorted (never seen by expressions: the focus is the group's first item).</summary>
internal sealed class GroupIndex(int index, Item leader) : Item
{
    public int Index => index;

    public Item Leader => leader;
}

/// <summary>An XSLT element this processor does not know, in forwards-compatible mode: its xsl:fallback children, or an error when run.</summary>
internal sealed class UnknownInstr3(string name, Instr3[]? fallback) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        if (fallback is null)
        {
            throw Runtime3.Error("XTDE1450", $"the instruction {name} is not supported, and it has no xsl:fallback");
        }

        runtime.Run(fallback, output);
    }
}
