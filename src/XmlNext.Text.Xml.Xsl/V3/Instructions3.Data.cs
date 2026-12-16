using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>xsl:map (XSLT 3.0 section 21.1): the maps of the content merged (a key twice is XTDE3365).</summary>
internal sealed class MapInstr3(Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        var entries = new List<(AtomicValue, Sequence)>();
        foreach (Item item in runtime.ExecuteSequence(body))
        {
            if (item is not MapItem map)
            {
                throw Runtime3.Error("XTTE3375", "the content of xsl:map must be maps (xsl:map-entry)");
            }

            foreach (var entry in map.Entries)
            {
                entries.Add(entry);
            }
        }

        try
        {
            output.Append(MapItem.From(entries, duplicatesAreErrors: true));
        }
        catch (XPathException e)
        {
            throw Runtime3.Error("XTDE3365", e.Message);
        }
    }
}

/// <summary>xsl:map-entry: a map of one entry (the value is the content as a sequence, not a tree).</summary>
internal sealed class MapEntryInstr3(XExpr key, XExpr? select, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        Sequence keys = Values.Atomize(key.Evaluate(runtime), runtime.Model);
        if (keys.Count != 1)
        {
            throw Runtime3.Error("XTTE3375", "the key of xsl:map-entry must be one atomic value");
        }

        Sequence value = select is not null ? select.Evaluate(runtime) : runtime.ExecuteSequence(body);
        output.Append(MapItem.From([((AtomicValue)keys[0], value)], duplicatesAreErrors: false));
    }
}

/// <summary>xsl:source-document (streamable="no"): the content with the document as the context item.</summary>
internal sealed class SourceDocumentInstr3(Avt href, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        Item document = (Item)runtime.Document(href.Evaluate(runtime), null);
        runtime.WithFocus(document, () => runtime.Run(body, output));
    }
}

/// <summary>An xsl:merge-source.</summary>
internal sealed class MergeSource3(string? name, XExpr? forEachItem, XExpr? forEachSource, XExpr select, bool sortBeforeMerge, List<Sort3> keys)
{
    public string? Name => name;

    public XExpr? ForEachItem => forEachItem;

    public XExpr? ForEachSource => forEachSource;

    public XExpr Select => select;

    public bool SortBeforeMerge => sortBeforeMerge;

    public List<Sort3> Keys => keys;
}

/// <summary>The merge group being processed (current-merge-group(), current-merge-key()).</summary>
internal sealed class MergeState(List<(Item Item, string? Source)> group, Sequence key, HashSet<string> sourceNames)
{
    /// <summary>The names of the xsl:merge-source elements (current-merge-group('x') for another name is XTDE3490).</summary>
    public HashSet<string> SourceNames => sourceNames;

    public List<(Item Item, string? Source)> Group => group;

    public Sequence Key => key;
}

/// <summary>xsl:merge (section 15): items of several sources, each in key order, merged and grouped by their keys.</summary>
internal sealed class MergeInstr3(List<MergeSource3> sources, Instr3[] action) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        var entries = new List<(Item Item, string? Source, AtomicValue?[] Keys)>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        List<SortSpec>? specs = null;
        foreach (MergeSource3 source in sources)
        {
            if (source.Name is { } sourceName)
            {
                names.Add(sourceName);
            }

            var population = new List<Item>();
            if (source.ForEachItem is not null || source.ForEachSource is not null)
            {
                var anchors = new List<Item>();
                if (source.ForEachItem is not null)
                {
                    anchors.AddRange(source.ForEachItem.Evaluate(runtime));
                }
                else
                {
                    foreach (Item uri in source.ForEachSource!.Evaluate(runtime))
                    {
                        anchors.Add((Item)runtime.Document(((AtomicValue)Values.Atomize(uri, runtime.Model)[0]).Lexical, null));
                    }
                }

                runtime.ForEachFocus(anchors, _ => population.AddRange(source.Select.Evaluate(runtime)));
            }
            else
            {
                population.AddRange(source.Select.Evaluate(runtime));
            }

            if (source.SortBeforeMerge)
            {
                try
                {
                    population = Sorting.Sort(population, source.Keys, runtime);
                }
                catch (XsltException e) when (e.ErrorCode == "XTTE1020")
                {
                    throw Runtime3.Error("XTTE1020", "xsl:merge-key: a merge key has more than one item");
                }
            }

            var sourceSpecs = new List<SortSpec>();
            foreach (Sort3 key in source.Keys)
            {
                sourceSpecs.Add(key.Prepare(runtime));
            }

            specs ??= sourceSpecs;
            if (sourceSpecs.Count != specs.Count)
            {
                throw Runtime3.Error("XTDE2210", "the merge sources have different numbers of merge keys");
            }

            runtime.ForEachFocus(population, i =>
            {
                var keys = new AtomicValue?[source.Keys.Count];
                for (int k = 0; k < keys.Length; k++)
                {
                    try
                    {
                        keys[k] = source.Keys[k].Key(runtime);
                    }
                    catch (XsltException e) when (e.ErrorCode == "XTTE1020")
                    {
                        // Section 15.5: like a sort key, a merge key is at most one atomic value (composite keys are several xsl:merge-key elements).
                        throw Runtime3.Error("XTTE1020", "xsl:merge-key: a merge key has more than one item");
                    }
                }

                entries.Add((population[i], source.Name, keys));
            });
        }

        if (specs is null || entries.Count == 0)
        {
            return;
        }

        // A stable sort of the concatenation keeps the sources' order within equal keys.
        int Compare(AtomicValue?[] a, AtomicValue?[] b)
        {
            for (int k = 0; k < specs.Count; k++)
            {
                int c = specs[k].Compare(a[k], b[k]);
                if (c != 0)
                {
                    return c;
                }
            }

            return 0;
        }

        var order = new int[entries.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (x, y) =>
        {
            int c = Compare(entries[x].Keys, entries[y].Keys);
            return c != 0 ? c : x.CompareTo(y);
        });

        // The groups first: the action runs with the group's first item as the context item, its position among the
        // groups as position() and the number of groups as last() (section 15.6).
        var states = new List<MergeState>();
        var firsts = new List<Item>();
        int start = 0;
        while (start < order.Length)
        {
            int end = start + 1;
            while (end < order.Length && Compare(entries[order[start]].Keys, entries[order[end]].Keys) == 0)
            {
                end++;
            }

            var group = new List<(Item, string?)>();
            for (int i = start; i < end; i++)
            {
                group.Add((entries[order[i]].Item, entries[order[i]].Source));
            }

            var key = new List<Item>();
            foreach (AtomicValue? k in entries[order[start]].Keys)
            {
                if (k is not null)
                {
                    key.Add(k);
                }
            }

            states.Add(new MergeState(group, Sequence.From(key), names));
            firsts.Add(group[0].Item1);
            start = end;
        }

        MergeState? saved = runtime.Merge;
        try
        {
            runtime.ForEachFocus(firsts, i =>
            {
                runtime.Merge = states[i];
                runtime.Run(action, output);
            }, current: true);
        }
        finally
        {
            runtime.Merge = saved;
        }
    }
}

/// <summary>An xsl:accumulator (section 18): a value computed along the document, before and after each node.</summary>
internal sealed class Accumulator3
{
    public QName Name { get; set; }

    public int Precedence { get; set; }

    /// <summary>Evaluated with the root of the tree as the singleton focus.</summary>
    public XExpr Initial { get; set; } = null!;

    public SequenceType? As { get; set; }

    public List<AccumulatorRule3> Rules { get; } = new();
}

internal sealed class AccumulatorRule3(Pattern3 match, bool end, XExpr? select, Instr3[] body, int frameSize)
{
    public Pattern3 Match => match;

    public bool End => end;

    public XExpr? Select => select;

    public Instr3[] Body => body;

    /// <summary>The frame: slot 0 is $value.</summary>
    public int FrameSize => frameSize;
}

/// <summary>Computes the values of an accumulator over one tree (in document order; attributes are not visited).</summary>
internal static class Accumulators
{
    public static Dictionary<XPathNode, (Sequence Before, Sequence After)> Compute(Accumulator3 accumulator, XPathNode root, Runtime3 runtime)
    {
        var values = new Dictionary<XPathNode, (Sequence, Sequence)>();
        Sequence value = Sequence.Empty;
        runtime.WithFocus(new NodeItem(root), () => value = accumulator.Initial.Evaluate(runtime));
        if (accumulator.As is { } type)
        {
            value = runtime.Coerce(value, type, $"the accumulator {accumulator.Name}", "XTTE3060");
        }

        var stack = new Stack<(XPathNode Node, bool After)>();
        stack.Push((root, false));
        var children = new List<XPathNode>();
        while (stack.Count > 0)
        {
            (XPathNode node, bool after) = stack.Pop();
            if (!after)
            {
                value = Apply(accumulator, node, end: false, value, runtime);
                values[node] = (value, value);
                stack.Push((node, true));
                children.Clear();
                runtime.Model.AddChildren(node, children);
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push((children[i], false));
                }
            }
            else
            {
                value = Apply(accumulator, node, end: true, value, runtime);
                values[node] = (values[node].Item1, value);
            }
        }

        return values;
    }

    private static Sequence Apply(Accumulator3 accumulator, XPathNode node, bool end, Sequence value, Runtime3 runtime)
    {
        var item = new NodeItem(node);
        // Section 18.2.3: of several matching rules, the last in document order is used (priorities play no part).
        AccumulatorRule3? rule = null;
        for (int i = accumulator.Rules.Count - 1; i >= 0 && rule is null; i--)
        {
            AccumulatorRule3 candidate = accumulator.Rules[i];
            if (candidate.End == end && candidate.Match.Matches(item, runtime))
            {
                rule = candidate;
            }
        }

        if (rule is null)
        {
            return value;
        }

        Sequence?[] savedFrame = runtime.Frame;
        try
        {
            runtime.Frame = new Sequence?[Math.Max(1, rule.FrameSize)];
            runtime.Frame[0] = value;
            Sequence result = Sequence.Empty;
            runtime.WithFocus(item, () => result = rule.Select is not null ? rule.Select.Evaluate(runtime) : runtime.ExecuteSequence(rule.Body));
            return accumulator.As is { } type ? runtime.Coerce(result, type, $"the accumulator {accumulator.Name}", "XTTE3060") : result;
        }
        finally
        {
            runtime.Frame = savedFrame;
        }
    }
}
