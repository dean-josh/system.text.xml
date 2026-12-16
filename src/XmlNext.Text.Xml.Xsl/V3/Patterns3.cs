using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using Expr = XmlNext.Text.Xml.XPath3.Expr;
using FilterExpr = XmlNext.Text.Xml.XPath3.FilterExpr;
using PathExpr = XmlNext.Text.Xml.XPath3.PathExpr;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>
/// An XSLT 3.0 pattern: an XPath 3.1 expression (a union of paths, a predicate pattern .[...], or a function call such
/// as key() or doc()) that is matched backwards. An item matches when it would be selected by the pattern evaluated
/// from some node of its tree (section 5.5.3).
/// </summary>
internal sealed class Pattern3
{
    private readonly Expr _expr;
    private readonly int _frameSize;

    public Pattern3(Expr expr, int frameSize, string text)
    {
        _expr = expr;
        _frameSize = frameSize;
        Text = text;
        if (expr is AxisStepExpr { Test.Test: { IsNameTest: true, LocalName: { } local } test } step &&
            step.Axis is Axis.Child or Axis.Attribute or Axis.Self)
        {
            NameKey = local;
            NameKeyIsAttribute = test.NodeType == XPathNodeType.Attribute;
        }
        else if (expr is PathExpr { Right: AxisStepExpr { Test.Test: { IsNameTest: true, LocalName: { } l } t } last } &&
                 last.Axis is Axis.Child or Axis.Attribute)
        {
            NameKey = l;
            NameKeyIsAttribute = t.NodeType == XPathNodeType.Attribute;
        }
    }

    public string Text { get; }

    /// <summary>The local name every matching element or attribute has (for the mode's index), or null.</summary>
    public string? NameKey { get; }

    public bool NameKeyIsAttribute { get; }

    /// <summary>The alternatives of a union pattern (for default priorities and the rule index).</summary>
    public List<Pattern3> Alternatives()
    {
        var result = new List<Pattern3>();
        Split(_expr, result);
        return result;

        void Split(Expr expr, List<Pattern3> list)
        {
            if (expr is SetExpr { Operator: SetOperator.Union } union)
            {
                Split(union.Left, list);
                Split(union.Right, list);
            }
            else
            {
                list.Add(ReferenceEquals(expr, _expr) ? this : new Pattern3(expr, _frameSize, Text));
            }
        }
    }

    /// <summary>The default priority (XSLT 3.0 section 6.5) of a pattern that is not a union.</summary>
    public double DefaultPriority => Priority(_expr);

    private static double Priority(Expr expr)
    {
        switch (expr)
        {
            case AxisStepExpr step when step.Predicates.Length == 0 && step.Axis is Axis.Child or Axis.Attribute:
                return step.Test.HasExtra ? 0 : step.Test.Test.Priority;
            case AxisStepExpr { Predicates.Length: 0, Axis: Axis.Self } self:
                return self.Test.HasExtra ? 0 : self.Test.Test.Priority;
            case ContextItemExpr:
                return -1;
            case FilterExpr { Primary: ContextItemExpr }:
                return 1;
            case PathExpr { Left: RootExpr, Right: AxisStepExpr { Axis: Axis.Self } }:
            case RootExpr:
                return -0.5;
            default:
                return 0.5;
        }
    }

    public bool Matches(Item item, Runtime3 runtime)
    {
        DynamicContext context = runtime.PatternContext(_frameSize);
        return Origins(_expr, item, context, runtime).Count > 0;
    }

    /// <summary>The items from which <paramref name="expr"/> selects <paramref name="item"/>.</summary>
    private static List<Item> Origins(Expr expr, Item item, DynamicContext context, Runtime3 runtime)
    {
        var result = new List<Item>();
        XPathModel model = runtime.Model;
        switch (expr)
        {
            case SetExpr set:
                List<Item> left = Origins(set.Left, item, context, runtime);
                if (set.Operator == SetOperator.Union)
                {
                    left.AddRange(Origins(set.Right, item, context, runtime));
                    return left;
                }

                bool inRight = Origins(set.Right, item, context, runtime).Count > 0;
                return set.Operator == SetOperator.Intersect ? (inRight ? left : result) : (inRight ? result : left);
            case AxisStepExpr step:
                if (item is not NodeItem { Node: var node } || !step.Test.Matches(node, model))
                {
                    return result;
                }

                foreach (XPathNode origin in StepOrigins(step.Axis, node, model))
                {
                    if (step.Predicates.Length == 0 || Selects(step, origin, node, context))
                    {
                        result.Add(new NodeItem(origin));
                    }
                }

                return result;
            case PathExpr path:
                foreach (Item middle in Origins(path.Right, item, context, runtime))
                {
                    result.AddRange(Origins(path.Left, middle, context, runtime));
                    if (result.Count > 0)
                    {
                        break; // one origin is enough
                    }
                }

                return result;
            case RootExpr:
                if (item is NodeItem { Node.Type: XPathNodeType.Root })
                {
                    result.Add(item);
                }

                return result;
            case ContextItemExpr:
                result.Add(item);
                return result;
            case FilterExpr { Primary: ContextItemExpr } filter:
                // .[predicate]: the item itself, as the context item (position 1 of 1).
                if (PredicatesHold(filter.Predicates, item, context))
                {
                    result.Add(item);
                }

                return result;
            default:
                // key(), id(), doc(), $variable and other primary expressions: the item is among the values,
                // evaluated with the item (a node of the same tree) as the context.
                Sequence values = EvaluateAt(expr, item, context);
                foreach (Item value in values)
                {
                    if (SameItem(value, item))
                    {
                        result.Add(item);
                        break;
                    }
                }

                return result;
        }
    }

    private static IEnumerable<XPathNode> StepOrigins(Axis axis, XPathNode node, XPathModel model)
    {
        switch (axis)
        {
            case Axis.Child:
                if (node.Type is not (XPathNodeType.Attribute or XPathNodeType.Root) && model.TryGetParent(node, out XPathNode parent))
                {
                    yield return parent;
                }

                break;
            case Axis.Attribute:
                if (node.Type == XPathNodeType.Attribute && model.TryGetParent(node, out XPathNode owner))
                {
                    yield return owner;
                }

                break;
            case Axis.Self:
                yield return node;
                break;
            case Axis.DescendantOrSelf:
                yield return node;
                goto case Axis.Descendant;
            case Axis.Descendant:
                if (node.Type == XPathNodeType.Attribute)
                {
                    break;
                }

                for (XPathNode current = node; model.TryGetParent(current, out XPathNode ancestor); current = ancestor)
                {
                    yield return ancestor;
                }

                break;
        }
    }

    /// <summary>Whether the step evaluated from <paramref name="origin"/> selects <paramref name="node"/> (for predicates).</summary>
    private static bool Selects(AxisStepExpr step, XPathNode origin, XPathNode node, DynamicContext context)
    {
        Sequence selected = EvaluateAt(step, new NodeItem(origin), context);
        foreach (Item item in selected)
        {
            if (item is NodeItem n && n.Node.Equals(node))
            {
                return true;
            }
        }

        return false;
    }

    private static Sequence EvaluateAt(Expr expr, Item item, DynamicContext context)
    {
        Item? savedItem = context.ContextItem;
        int savedPosition = context.Position, savedSize = context.Size;
        context.ContextItem = item;
        context.Position = 1;
        context.Size = 1;
        try
        {
            return expr.Evaluate(context);
        }
        finally
        {
            context.ContextItem = savedItem;
            context.Position = savedPosition;
            context.Size = savedSize;
        }
    }

    private static bool PredicatesHold(Expr[] predicates, Item item, DynamicContext context)
    {
        Item? savedItem = context.ContextItem;
        int savedPosition = context.Position, savedSize = context.Size;
        context.ContextItem = item;
        context.Position = 1;
        context.Size = 1;
        try
        {
            foreach (Expr predicate in predicates)
            {
                Sequence value = predicate.Evaluate(context);
                bool holds = value.Count == 1 && value[0] is AtomicValue { IsNumeric: true } number
                    ? Operations.ToDouble(number) == 1
                    : Values.EffectiveBoolean(value);
                if (!holds)
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            context.ContextItem = savedItem;
            context.Position = savedPosition;
            context.Size = savedSize;
        }
    }

    private static bool SameItem(Item a, Item b) =>
        a is NodeItem x && b is NodeItem y ? x.Node.Equals(y.Node) : ReferenceEquals(a, b);
}
