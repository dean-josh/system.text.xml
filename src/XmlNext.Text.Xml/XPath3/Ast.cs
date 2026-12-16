using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>An XPath 3.1 expression. Values are sequences; evaluation reads (and restores) the dynamic context's focus.</summary>
internal abstract class Expr
{
    public abstract Sequence Evaluate(DynamicContext context);

    public virtual bool EffectiveBoolean(DynamicContext context) => Values.EffectiveBoolean(Evaluate(context));
}

internal sealed class LiteralExpr(Sequence value) : Expr
{
    public Sequence Value => value;

    public override Sequence Evaluate(DynamicContext context) => value;
}

/// <summary>E1, E2, ...</summary>
internal sealed class SequenceExpr(Expr[] items) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        var result = new List<Item>();
        foreach (Expr item in items)
        {
            result.AddRange(item.Evaluate(context));
        }

        return Sequence.From(result);
    }
}

internal sealed class VariableRef(XName3 name, int slot) : Expr
{
    public override Sequence Evaluate(DynamicContext context) =>
        context.Frame[slot] ?? throw XPath3Errors.Error("XPDY0002", $"the variable ${name} has no value yet");
}

/// <summary>A variable whose value the caller supplies (the public API's variables).</summary>
internal sealed class ExternalVariableRef(XName3 name) : Expr
{
    public override Sequence Evaluate(DynamicContext context) =>
        context.Environment.ExternalVariables.TryGetValue(name, out Sequence? value)
            ? value
            : throw XPath3Errors.Error("XPDY0002", $"no value was given for the variable ${name}");
}

internal sealed class ContextItemExpr : Expr
{
    public override Sequence Evaluate(DynamicContext context) => context.RequireContextItem("'.'");
}

/// <summary>The leading '/': the root of the context node's tree.</summary>
internal sealed class RootExpr : Expr
{
    public override Sequence Evaluate(DynamicContext context) =>
        new NodeItem(context.Model.GetRoot(context.RequireContextNode("'/'")));
}

/// <summary>Node tests for steps and kind tests: a 1.0 node test plus an optional extra condition.</summary>
internal sealed class NodeMatcher(NodeTest test, Func<XPathNode, XPathModel, bool>? extra = null)
{
    public NodeTest Test => test;

    public bool Matches(XPathNode node, XPathModel model) => test.Matches(node, model) && (extra is null || extra(node, model));

    public bool HasExtra => extra is not null;
}

/// <summary>An axis step with its predicates; the result is in document order.</summary>
internal sealed class AxisStepExpr(Axis axis, NodeMatcher test, Expr[] predicates) : Expr
{
    public Axis Axis => axis;

    public NodeMatcher Test => test;

    public Expr[] Predicates => predicates;

    public override Sequence Evaluate(DynamicContext context)
    {
        XPathNode node = context.RequireContextNode("an axis step");
        var nodes = new List<XPathNode>();
        Axes.Collect(context.Model, node, axis, test, nodes);
        var items = new List<Item>(nodes.Count);
        foreach (XPathNode n in nodes)
        {
            items.Add(new NodeItem(n));
        }

        if (predicates.Length > 0)
        {
            items = XmlNext.Text.Xml.XPath3.Predicates.Apply(items, predicates, context);
        }

        if (Axes.IsReverse(axis))
        {
            items.Reverse();
        }

        return Sequence.From(items);
    }
}

internal static class Predicates
{
    public static List<Item> Apply(List<Item> items, Expr[] predicates, DynamicContext context)
    {
        foreach (Expr predicate in predicates)
        {
            if (items.Count == 0)
            {
                break;
            }

            // [n]: one item, without evaluating the predicate for each.
            if (predicate is LiteralExpr { Value: DecimalValue { IsInteger: true } index })
            {
                decimal position = index.Value;
                items = position >= 1 && position <= items.Count ? new List<Item> { items[(int)position - 1] } : new List<Item>();
                continue;
            }

            var kept = new List<Item>();
            Item? item = context.ContextItem;
            int savedPosition = context.Position;
            int savedSize = context.Size;
            try
            {
                for (int i = 0; i < items.Count; i++)
                {
                    context.ContextItem = items[i];
                    context.Position = i + 1;
                    context.Size = items.Count;
                    Sequence value = predicate.Evaluate(context);
                    bool keep = value.Count == 1 && value[0] is AtomicValue { IsNumeric: true } number
                        ? Operations.ToDouble(number) == i + 1
                        : Values.EffectiveBoolean(value);
                    if (keep)
                    {
                        kept.Add(items[i]);
                    }
                }
            }
            finally
            {
                context.ContextItem = item;
                context.Position = savedPosition;
                context.Size = savedSize;
            }

            items = kept;
        }

        return items;
    }
}

/// <summary>A primary expression with predicates (positions in sequence order).</summary>
internal sealed class FilterExpr(Expr primary, Expr[] predicates) : Expr
{
    public Expr Primary => primary;

    public Expr[] Predicates => predicates;

    public override Sequence Evaluate(DynamicContext context)
    {
        Sequence value = primary.Evaluate(context);
        return Sequence.From(XmlNext.Text.Xml.XPath3.Predicates.Apply(new List<Item>(value), predicates, context));
    }
}

/// <summary>E1/E2: E2 for each node of E1; nodes come out in document order without duplicates.</summary>
internal sealed class PathExpr(Expr left, Expr right) : Expr
{
    public Expr Left => left;

    public Expr Right => right;

    public override Sequence Evaluate(DynamicContext context)
    {
        Sequence input = left.Evaluate(context);
        if (input.Count == 0)
        {
            return Sequence.Empty;
        }

        var results = new List<Item>();
        Item? item = context.ContextItem;
        int savedPosition = context.Position;
        int savedSize = context.Size;
        try
        {
            for (int i = 0; i < input.Count; i++)
            {
                if (input[i] is not NodeItem)
                {
                    throw XPath3Errors.Error("XPTY0019", "the left side of '/' must be nodes");
                }

                context.ContextItem = input[i];
                context.Position = i + 1;
                context.Size = input.Count;
                results.AddRange(right.Evaluate(context));
            }
        }
        finally
        {
            context.ContextItem = item;
            context.Position = savedPosition;
            context.Size = savedSize;
        }

        return Order(results, context.Model, input.Count > 1);
    }

    /// <summary>Nodes in document order without duplicates; atomic values as they are; never both.</summary>
    public static Sequence Order(List<Item> results, XPathModel model, bool mayBeUnordered)
    {
        if (results.Count == 0)
        {
            return Sequence.Empty;
        }

        bool nodes = results[0] is NodeItem;
        foreach (Item result in results)
        {
            if ((result is NodeItem) != nodes)
            {
                throw XPath3Errors.Error("XPTY0018", "the result of '/' mixes nodes and other values");
            }
        }

        if (!nodes || (!mayBeUnordered && results.Count < 2))
        {
            return Sequence.From(results);
        }

        return SortNodes(results, model);
    }

    public static Sequence SortNodes(List<Item> items, XPathModel model)
    {
        var nodes = new List<XPathNode>(items.Count);
        foreach (Item item in items)
        {
            nodes.Add(((NodeItem)item).Node);
        }

        model.SortAndDeduplicate(nodes);
        var sorted = new Item[nodes.Count];
        for (int i = 0; i < sorted.Length; i++)
        {
            sorted[i] = new NodeItem(nodes[i]);
        }

        return Sequence.From(sorted);
    }
}

/// <summary>E1 ! E2: E2 for each item of E1, concatenated.</summary>
internal sealed class SimpleMapExpr(Expr left, Expr right) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        Sequence input = left.Evaluate(context);
        var results = new List<Item>();
        Item? item = context.ContextItem;
        int savedPosition = context.Position;
        int savedSize = context.Size;
        try
        {
            for (int i = 0; i < input.Count; i++)
            {
                context.ContextItem = input[i];
                context.Position = i + 1;
                context.Size = input.Count;
                results.AddRange(right.Evaluate(context));
            }
        }
        finally
        {
            context.ContextItem = item;
            context.Position = savedPosition;
            context.Size = savedSize;
        }

        return Sequence.From(results);
    }
}

internal sealed class AndExpr(Expr left, Expr right) : Expr
{
    public override Sequence Evaluate(DynamicContext context) => BooleanValue.Of(EffectiveBoolean(context));

    public override bool EffectiveBoolean(DynamicContext context) => left.EffectiveBoolean(context) && right.EffectiveBoolean(context);
}

internal sealed class OrExpr(Expr left, Expr right) : Expr
{
    public override Sequence Evaluate(DynamicContext context) => BooleanValue.Of(EffectiveBoolean(context));

    public override bool EffectiveBoolean(DynamicContext context) => left.EffectiveBoolean(context) || right.EffectiveBoolean(context);
}

/// <summary>eq, ne, lt, le, gt, ge.</summary>
internal sealed class ValueComparisonExpr(ComparisonOperator op, Expr left, Expr right) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        AtomicValue? a = Values.AtomizeOptional(left.Evaluate(context), context.Model, "a value comparison");
        AtomicValue? b = Values.AtomizeOptional(right.Evaluate(context), context.Model, "a value comparison");
        if (a is null || b is null)
        {
            return Sequence.Empty;
        }

        if (a.Type == XsType.UntypedAtomic)
        {
            a = new StringValue(a.Lexical);
        }

        if (b.Type == XsType.UntypedAtomic)
        {
            b = new StringValue(b.Lexical);
        }

        return BooleanValue.Of(Operations.ValueCompare(op, a, b));
    }
}

/// <summary>=, !=, &lt;, &lt;=, &gt;, &gt;=.</summary>
internal sealed class GeneralComparisonExpr(ComparisonOperator op, Expr left, Expr right) : Expr
{
    public override Sequence Evaluate(DynamicContext context) => BooleanValue.Of(EffectiveBoolean(context));

    public override bool EffectiveBoolean(DynamicContext context) =>
        Operations.GeneralCompare(op, left.Evaluate(context), right.Evaluate(context), context.Model);
}

internal enum NodeComparison
{
    Is,
    Precedes,
    Follows,
}

internal sealed class NodeComparisonExpr(NodeComparison op, Expr left, Expr right) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        Item? a = left.Evaluate(context).ZeroOrOne("a node comparison");
        Item? b = right.Evaluate(context).ZeroOrOne("a node comparison");
        if (a is null || b is null)
        {
            return Sequence.Empty;
        }

        if (a is not NodeItem x || b is not NodeItem y)
        {
            throw XPath3Errors.Type("the operands of is, << and >> must be nodes");
        }

        int c = x.Node.Equals(y.Node) ? 0 : context.Model.Compare(x.Node, y.Node);
        return BooleanValue.Of(op switch
        {
            NodeComparison.Is => c == 0,
            NodeComparison.Precedes => c < 0,
            _ => c > 0,
        });
    }
}

internal sealed class ArithmeticExpr(ArithmeticOperator op, Expr left, Expr right) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        AtomicValue? a = Values.AtomizeOptional(left.Evaluate(context), context.Model, "an arithmetic operand");
        AtomicValue? b = Values.AtomizeOptional(right.Evaluate(context), context.Model, "an arithmetic operand");
        return a is null || b is null ? Sequence.Empty : Operations.Arithmetic(op, a, b);
    }
}

internal sealed class NegateExpr(Expr operand) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        AtomicValue? a = Values.AtomizeOptional(operand.Evaluate(context), context.Model, "a unary minus");
        return a is null ? Sequence.Empty : Operations.Negate(a);
    }
}

/// <summary>Unary plus: atomizes and checks the value is numeric (untypedAtomic becomes double).</summary>
internal sealed class UnaryPlusExpr(Expr operand) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        AtomicValue? a = Values.AtomizeOptional(operand.Evaluate(context), context.Model, "a unary plus");
        if (a is null)
        {
            return Sequence.Empty;
        }

        return a.Type == XsType.UntypedAtomic ? Casts.Cast(a, XsType.Double) : a.IsNumeric ? a : throw XPath3Errors.Type($"unary plus is not defined for {a.Type}");
    }
}

/// <summary>E1 to E2.</summary>
internal sealed class RangeExpr(Expr from, Expr to) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        Sequence a = from.Evaluate(context);
        Sequence b = to.Evaluate(context);
        if (a.Count == 0 || b.Count == 0)
        {
            return Sequence.Empty;
        }

        long first = Values.Integer(a, context.Model, "the start of a range");
        long last = Values.Integer(b, context.Model, "the end of a range");
        if (first > last)
        {
            return Sequence.Empty;
        }

        if (last - first >= 100_000_000)
        {
            throw XPath3Errors.Error("XPDY0130", "the range has more than 100,000,000 items");
        }

        var items = new Item[last - first + 1];
        for (long i = first; i <= last; i++)
        {
            items[i - first] = DecimalValue.Integer(i);
        }

        return Sequence.From(items);
    }
}

/// <summary>E1 || E2.</summary>
internal sealed class ConcatExpr(Expr left, Expr right) : Expr
{
    public override Sequence Evaluate(DynamicContext context) =>
        new StringValue(Values.String(left.Evaluate(context), context.Model, "'||'") + Values.String(right.Evaluate(context), context.Model, "'||'"));
}

internal enum SetOperator
{
    Union,
    Intersect,
    Except,
}

internal sealed class SetExpr(SetOperator op, Expr left, Expr right) : Expr
{
    public SetOperator Operator => op;

    public Expr Left => left;

    public Expr Right => right;

    public override Sequence Evaluate(DynamicContext context)
    {
        List<Item> a = Nodes(left.Evaluate(context));
        List<Item> b = Nodes(right.Evaluate(context));
        if (op == SetOperator.Union)
        {
            a.AddRange(b);
            return PathExpr.SortNodes(a, context.Model);
        }

        var other = new HashSet<XPathNode>();
        foreach (Item item in b)
        {
            other.Add(((NodeItem)item).Node);
        }

        var result = new List<Item>();
        foreach (Item item in a)
        {
            if (other.Contains(((NodeItem)item).Node) == (op == SetOperator.Intersect))
            {
                result.Add(item);
            }
        }

        return PathExpr.SortNodes(result, context.Model);
    }

    private static List<Item> Nodes(Sequence value)
    {
        var list = new List<Item>(value.Count);
        foreach (Item item in value)
        {
            list.Add(item is NodeItem ? item : throw XPath3Errors.Type("union, intersect and except need nodes"));
        }

        return list;
    }
}

internal sealed class InstanceOfExpr(Expr operand, SequenceType type) : Expr
{
    public override Sequence Evaluate(DynamicContext context) => BooleanValue.Of(type.Matches(operand.Evaluate(context), context.Model));
}

internal sealed class TreatExpr(Expr operand, SequenceType type) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        Sequence value = operand.Evaluate(context);
        return type.Matches(value, context.Model) ? value : throw XPath3Errors.Error("XPDY0050", $"the value does not match the type {type} of 'treat as'");
    }
}

/// <summary>cast as (and constructor functions such as xs:integer(...)).</summary>
internal sealed class CastExpr(Expr operand, XsType type, bool allowEmpty, Func<string, string?> resolvePrefix) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        AtomicValue? value = Values.AtomizeOptional(operand.Evaluate(context), context.Model, "cast as");
        if (value is null)
        {
            return allowEmpty ? Sequence.Empty : throw XPath3Errors.Type($"an empty sequence cannot be cast to {type}");
        }

        return Casts.Cast(value, type, resolvePrefix);
    }
}

internal sealed class CastableExpr(Expr operand, XsType type, bool allowEmpty, Func<string, string?> resolvePrefix) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        // Errors evaluating the operand are raised; only the cast's own errors mean "not castable".
        Sequence atomized = Values.Atomize(operand.Evaluate(context), context.Model);
        if (atomized.Count == 0)
        {
            return BooleanValue.Of(allowEmpty);
        }

        if (atomized.Count > 1)
        {
            return BooleanValue.False;
        }

        try
        {
            Casts.Cast((AtomicValue)atomized[0], type, resolvePrefix);
            return BooleanValue.True;
        }
        catch (XPathException)
        {
            return BooleanValue.False;
        }
    }
}

internal sealed class IfExpr(Expr test, Expr then, Expr otherwise) : Expr
{
    public override Sequence Evaluate(DynamicContext context) => test.EffectiveBoolean(context) ? then.Evaluate(context) : otherwise.Evaluate(context);
}

/// <summary>for $v in E return R (one binding; several bindings nest).</summary>
internal sealed class ForExpr(int slot, Expr input, Expr body) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        var results = new List<Item>();
        foreach (Item item in input.Evaluate(context))
        {
            context.Frame[slot] = item;
            results.AddRange(body.Evaluate(context));
        }

        return Sequence.From(results);
    }
}

internal sealed class LetExpr(int slot, Expr value, Expr body) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        context.Frame[slot] = value.Evaluate(context);
        return body.Evaluate(context);
    }
}

/// <summary>some/every $v in E satisfies T (one binding; several nest).</summary>
internal sealed class QuantifiedExpr(bool every, int slot, Expr input, Expr test) : Expr
{
    public override Sequence Evaluate(DynamicContext context) => BooleanValue.Of(EffectiveBoolean(context));

    public override bool EffectiveBoolean(DynamicContext context)
    {
        foreach (Item item in input.Evaluate(context))
        {
            context.Frame[slot] = item;
            if (test.EffectiveBoolean(context) != every)
            {
                return !every;
            }
        }

        return every;
    }
}

/// <summary>A static function call (arguments may contain '?' placeholders: a partial application).</summary>
internal sealed class FunctionCallExpr(FunctionDefinition definition, Expr?[] arguments) : Expr
{
    public FunctionDefinition Definition => definition;

    public Expr?[] Arguments => arguments;

    public override Sequence Evaluate(DynamicContext context)
    {
        bool partial = Array.IndexOf(arguments, null) >= 0;
        var values = new Sequence?[arguments.Length];
        for (int i = 0; i < arguments.Length; i++)
        {
            values[i] = arguments[i]?.Evaluate(context);
        }

        if (partial)
        {
            return new PartialFunctionItem(new DefinitionFunctionItem(definition, Snapshot(context)), values);
        }

        return definition.Call(values!, context);
    }

    /// <summary>A copy of the focus, for functions that read it later (name#0 references, partial applications).</summary>
    public static DynamicContext Snapshot(DynamicContext context)
    {
        var copy = new DynamicContext(context.Environment, context.Frame)
        {
            ContextItem = context.ContextItem,
            Position = context.Position,
            Size = context.Size,
        };
        return copy;
    }
}

/// <summary>A dynamic function call: $f(args), or a call through '=>' on an expression.</summary>
internal sealed class DynamicCallExpr(Expr function, Expr?[] arguments) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        Item target = function.Evaluate(context).ExactlyOne("a dynamic function call");
        if (target is not FunctionItem item)
        {
            throw XPath3Errors.Type("a dynamic function call needs a function item");
        }

        if (item.Arity != arguments.Length)
        {
            throw XPath3Errors.Type($"the function has {item.Arity} parameter(s), but {arguments.Length} argument(s) were given");
        }

        var values = new Sequence?[arguments.Length];
        for (int i = 0; i < arguments.Length; i++)
        {
            values[i] = arguments[i]?.Evaluate(context);
        }

        return Array.IndexOf(arguments, null) >= 0 ? new PartialFunctionItem(item, values) : item.Invoke(values!, context);
    }
}

/// <summary>name#arity.</summary>
internal sealed class NamedFunctionRefExpr(FunctionDefinition definition) : Expr
{
    public override Sequence Evaluate(DynamicContext context) => new DefinitionFunctionItem(definition, FunctionCallExpr.Snapshot(context));
}

/// <summary>function($a as T, ...) as R { body }.</summary>
internal sealed class InlineFunctionExpr : Expr
{
    public InlineFunctionExpr((int Slot, SequenceType? Type)[] parameters, SequenceType? returnType, Expr body, int frameSize, List<(Expr Source, int Slot)> captures)
    {
        Parameters = parameters;
        ReturnType = returnType;
        Body = body;
        FrameSize = frameSize;
        CaptureSources = captures.ConvertAll(c => c.Source).ToArray();
        CaptureSlots = captures.ConvertAll(c => c.Slot).ToArray();
    }

    public (int Slot, SequenceType? Type)[] Parameters { get; }

    public SequenceType? ReturnType { get; }

    public Expr Body { get; }

    public int FrameSize { get; }

    public Expr[] CaptureSources { get; }

    public int[] CaptureSlots { get; }

    public override Sequence Evaluate(DynamicContext context)
    {
        var captured = new Sequence[CaptureSources.Length];
        for (int i = 0; i < captured.Length; i++)
        {
            captured[i] = CaptureSources[i].Evaluate(context);
        }

        return new InlineFunctionItem(this, captured);
    }
}

/// <summary>map { k: v, ... }.</summary>
internal sealed class MapConstructorExpr((Expr Key, Expr Value)[] entries) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        var list = new List<(AtomicValue, Sequence)>(entries.Length);
        foreach ((Expr key, Expr value) in entries)
        {
            AtomicValue k = (AtomicValue)Values.Atomize(key.Evaluate(context), context.Model).ExactlyOne("a map key");
            list.Add((k, value.Evaluate(context)));
        }

        return MapItem.From(list, duplicatesAreErrors: true);
    }
}

/// <summary>[a, b] (one member per expression) or array { E } (one member per item).</summary>
internal sealed class ArrayConstructorExpr(Expr[] members, bool curly) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        var result = new List<Sequence>();
        if (curly)
        {
            foreach (Expr member in members)
            {
                foreach (Item item in member.Evaluate(context))
                {
                    result.Add(item);
                }
            }
        }
        else
        {
            foreach (Expr member in members)
            {
                result.Add(member.Evaluate(context));
            }
        }

        return new ArrayItem(result);
    }
}

/// <summary>E?key (or ?key on the context item when <paramref name="target"/> is null): map and array lookups.</summary>
internal sealed class LookupExpr(Expr? target, Expr? key, bool wildcard) : Expr
{
    public override Sequence Evaluate(DynamicContext context)
    {
        Sequence targets = target is null ? context.RequireContextItem("'?'") : target.Evaluate(context);
        var results = new List<Item>();
        foreach (Item item in targets)
        {
            switch (item)
            {
                case MapItem map:
                    if (wildcard)
                    {
                        foreach (var entry in map.Entries)
                        {
                            results.AddRange(entry.Value);
                        }
                    }
                    else
                    {
                        foreach (Item k in Values.Atomize(key!.Evaluate(context), context.Model))
                        {
                            if (map.TryGet((AtomicValue)k, out Sequence value))
                            {
                                results.AddRange(value);
                            }
                        }
                    }

                    break;
                case ArrayItem array:
                    if (wildcard)
                    {
                        foreach (Sequence member in array.Members)
                        {
                            results.AddRange(member);
                        }
                    }
                    else
                    {
                        foreach (Item k in Values.Atomize(key!.Evaluate(context), context.Model))
                        {
                            if (k is not DecimalValue { IsInteger: true } index)
                            {
                                throw XPath3Errors.Type("an array lookup needs integer keys");
                            }

                            results.AddRange(array.Get((long)index.Value));
                        }
                    }

                    break;
                default:
                    throw XPath3Errors.Type("'?' needs a map or an array");
            }
        }

        return Sequence.From(results);
    }
}

/// <summary>The axes, in axis order (reverse axes nearest first).</summary>
internal static class Axes
{
    public static bool IsReverse(Axis axis) => axis is Axis.Parent or Axis.Ancestor or Axis.AncestorOrSelf or Axis.PrecedingSibling or Axis.Preceding;

    public static void Collect(XPathModel model, XPathNode node, Axis axis, NodeMatcher test, List<XPathNode> result)
    {
        int start = result.Count;
        switch (axis)
        {
            case Axis.Child:
                model.AddChildren(node, test.Test, result);
                break;
            case Axis.Descendant:
                model.AddDescendants(node, test.Test, result);
                break;
            case Axis.DescendantOrSelf:
                if (test.Test.Matches(node, model))
                {
                    result.Add(node);
                }

                model.AddDescendants(node, test.Test, result);
                break;
            case Axis.Attribute:
                model.AddAttributes(node, result);
                Filter(result, start, test.Test, model);
                break;
            case Axis.Self:
                if (test.Test.Matches(node, model))
                {
                    result.Add(node);
                }

                break;
            case Axis.Parent:
                if (model.TryGetParent(node, out XPathNode parent) && test.Test.Matches(parent, model))
                {
                    result.Add(parent);
                }

                break;
            case Axis.Ancestor:
            case Axis.AncestorOrSelf:
                if (axis == Axis.AncestorOrSelf && test.Test.Matches(node, model))
                {
                    result.Add(node);
                }

                for (XPathNode current = node; model.TryGetParent(current, out XPathNode ancestor); current = ancestor)
                {
                    if (test.Test.Matches(ancestor, model))
                    {
                        result.Add(ancestor);
                    }
                }

                break;
            case Axis.FollowingSibling:
            case Axis.PrecedingSibling:
                if (node.Type is XPathNodeType.Attribute or XPathNodeType.Root || !model.TryGetParent(node, out XPathNode owner))
                {
                    break;
                }

                var siblings = new List<XPathNode>();
                model.AddChildren(owner, siblings);
                int index = siblings.IndexOf(node);
                if (axis == Axis.FollowingSibling)
                {
                    for (int i = index + 1; i < siblings.Count; i++)
                    {
                        result.Add(siblings[i]);
                    }
                }
                else
                {
                    for (int i = index - 1; i >= 0; i--)
                    {
                        result.Add(siblings[i]);
                    }
                }

                Filter(result, start, test.Test, model);
                break;
            case Axis.Following:
                AddFollowing(model, node, result);
                Filter(result, start, test.Test, model);
                break;
            case Axis.Preceding:
                AddPreceding(model, node, result);
                Filter(result, start, test.Test, model);
                break;
        }

        if (test.HasExtra)
        {
            int write = start;
            for (int read = start; read < result.Count; read++)
            {
                if (test.Matches(result[read], model))
                {
                    result[write++] = result[read];
                }
            }

            result.RemoveRange(write, result.Count - write);
        }
    }

    private static void Filter(List<XPathNode> nodes, int start, NodeTest test, XPathModel model)
    {
        int write = start;
        for (int read = start; read < nodes.Count; read++)
        {
            if (test.Matches(nodes[read], model))
            {
                nodes[write++] = nodes[read];
            }
        }

        nodes.RemoveRange(write, nodes.Count - write);
    }

    private static void AddFollowing(XPathModel model, XPathNode node, List<XPathNode> result)
    {
        XPathNode current = node;
        if (node.Type == XPathNodeType.Attribute && model.TryGetParent(node, out current))
        {
            model.AddDescendants(current, NodeTest.AnyNode, result);
        }

        while (model.TryGetParent(current, out XPathNode parent))
        {
            var siblings = new List<XPathNode>();
            model.AddChildren(parent, siblings);
            for (int i = siblings.IndexOf(current) + 1; i < siblings.Count; i++)
            {
                result.Add(siblings[i]);
                model.AddDescendants(siblings[i], NodeTest.AnyNode, result);
            }

            current = parent;
        }
    }

    private static void AddPreceding(XPathModel model, XPathNode node, List<XPathNode> result)
    {
        XPathNode current = node;
        if (node.Type == XPathNodeType.Attribute)
        {
            model.TryGetParent(node, out current);
        }

        var collected = new List<XPathNode>();
        while (model.TryGetParent(current, out XPathNode parent))
        {
            var siblings = new List<XPathNode>();
            model.AddChildren(parent, siblings);
            int index = siblings.IndexOf(current);
            var block = new List<XPathNode>();
            for (int i = 0; i < index; i++)
            {
                block.Add(siblings[i]);
                model.AddDescendants(siblings[i], NodeTest.AnyNode, block);
            }

            collected.InsertRange(0, block);
            current = parent;
        }

        for (int i = collected.Count - 1; i >= 0; i--)
        {
            result.Add(collected[i]);
        }
    }
}
