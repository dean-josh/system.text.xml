using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.Compiler;

/// <summary>An XSLT pattern (section 5.2): a union of location path patterns, matched from the node back to its ancestors.</summary>
internal sealed class Pattern(PatternAlternative[] alternatives)
{
    public PatternAlternative[] Alternatives => alternatives;

    public bool Matches(XPathNode node, XsltFrame frame)
    {
        foreach (PatternAlternative alternative in alternatives)
        {
            if (alternative.Matches(node, frame))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Splits a parsed pattern into its alternatives, checking it is a pattern (not any expression).</summary>
    public static Pattern Create(Expr expr, string text, Func<string, XsltException> error)
    {
        var alternatives = new List<PatternAlternative>();
        Collect(expr, alternatives, text, error);
        return new Pattern(alternatives.ToArray());
    }

    private static void Collect(Expr expr, List<PatternAlternative> alternatives, string text, Func<string, XsltException> error)
    {
        switch (expr)
        {
            case UnionExpr union:
                Collect(union.Left, alternatives, text, error);
                Collect(union.Right, alternatives, text, error);
                break;
            case PathExpr path:
                if (path.Start == PathStart.Filter && !IsIdOrKey(path.Filter!))
                {
                    throw error($"'{text}' is not a pattern: a pattern starts with '/', a step, id() or key()");
                }

                foreach (Step step in path.Steps)
                {
                    if (step.Axis is not (Axis.Child or Axis.Attribute or Axis.Descendant or Axis.DescendantOrSelf))
                    {
                        throw error($"'{text}' is not a pattern: only the child and attribute axes (and '//') are allowed");
                    }

                    if (step.Axis == Axis.DescendantOrSelf && step.Predicates is not null)
                    {
                        throw error($"'{text}' is not a pattern");
                    }
                }

                alternatives.Add(new PatternAlternative(path, null));
                break;
            default:
                if (!IsIdOrKey(expr))
                {
                    throw error($"'{text}' is not a pattern");
                }

                alternatives.Add(new PatternAlternative(null, expr));
                break;
        }
    }

    private static bool IsIdOrKey(Expr expr) => expr is KeyExpr || (expr is FunctionExpr && expr.ResultKind == XPathResultKind.NodeSet);
}

/// <summary>One location path pattern.</summary>
internal sealed class PatternAlternative
{
    private readonly PathExpr? _path;
    private readonly Expr? _set;      // id(...) or key(...) without steps
    private readonly IReadOnlyList<Step> _steps;

    public PatternAlternative(PathExpr? path, Expr? set)
    {
        _path = path;
        _set = set;
        _steps = path?.Steps ?? Array.Empty<Step>();
        DefaultPriority = ComputeDefaultPriority();
        if (_steps.Count > 0 && _steps[_steps.Count - 1] is { Axis: Axis.Child or Axis.Attribute or Axis.Descendant } last && last.Test.LocalName is { } name)
        {
            NameKey = name;
            NameKeyIsAttribute = last.Axis == Axis.Attribute;
        }
    }

    /// <summary>The local name every matched element or attribute has (for indexing rules), or null.</summary>
    public string? NameKey { get; }

    public bool NameKeyIsAttribute { get; }

    /// <summary>Section 5.5: 0 for a QName or PI-literal test alone, -0.25 for prefix:*, -0.5 for other tests alone, else 0.5.</summary>
    public double DefaultPriority { get; }

    private double ComputeDefaultPriority()
    {
        if (_path is null || _path.Start != PathStart.Context || _steps.Count != 1)
        {
            return 0.5;
        }

        Step step = _steps[0];
        if (step.Axis is not (Axis.Child or Axis.Attribute) || step.Predicates is not null)
        {
            return 0.5;
        }

        return step.Test.Priority;
    }

    public bool Matches(XPathNode node, XsltFrame frame)
    {
        if (_set is not null)
        {
            return InSet(_set, node, frame);
        }

        return _steps.Count == 0
            ? node.Type == XPathNodeType.Root // the pattern '/'
            : MatchStep(_steps.Count - 1, node, frame);
    }

    private static bool InSet(Expr set, XPathNode node, XsltFrame frame)
    {
        XsltModel model = frame.Runtime.Model;
        var context = new XPathContext(model, node, 1, 1, frame.WithCurrent(node));
        foreach (XPathNode member in set.EvaluateNodeSet(context))
        {
            if (member.Equals(node))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="node"/> is selected by step <paramref name="index"/> from a context that matches the steps before it.</summary>
    private bool MatchStep(int index, XPathNode node, XsltFrame frame)
    {
        Step step = _steps[index];
        XsltModel model = frame.Runtime.Model;
        switch (step.Axis)
        {
            case Axis.Child:
            case Axis.Descendant:
                if (node.Type is XPathNodeType.Attribute or XPathNodeType.Root)
                {
                    return false;
                }

                break;
            case Axis.Attribute:
                if (node.Type != XPathNodeType.Attribute)
                {
                    return false;
                }

                break;
        }

        if (!step.Test.Matches(node, model) || (step.Predicates is not null && !PredicatesHold(step, node, frame)))
        {
            return false;
        }

        switch (step.Axis)
        {
            case Axis.Child:
            case Axis.Attribute:
                return model.TryGetParent(node, out XPathNode parent) && MatchContext(index, parent, frame);
            case Axis.Descendant:
                for (XPathNode current = node; model.TryGetParent(current, out XPathNode ancestor); current = ancestor)
                {
                    if (MatchContext(index, ancestor, frame))
                    {
                        return true;
                    }
                }

                return false;
            default: // descendant-or-self::node() of '//'
                for (XPathNode current = node; ; )
                {
                    if (MatchContext(index, current, frame))
                    {
                        return true;
                    }

                    if (!model.TryGetParent(current, out current))
                    {
                        return false;
                    }
                }
        }
    }

    /// <summary>Whether <paramref name="context"/> can be the context node of step <paramref name="index"/>.</summary>
    private bool MatchContext(int index, XPathNode context, XsltFrame frame)
    {
        if (index > 0)
        {
            return MatchStep(index - 1, context, frame);
        }

        return _path!.Start switch
        {
            PathStart.Root => context.Type == XPathNodeType.Root,
            PathStart.Context => true,
            _ => InSet(_path.Filter!, context, frame),
        };
    }

    /// <summary>The step's predicates, with positions among the nodes the step selects from the node's parent.</summary>
    private static bool PredicatesHold(Step step, XPathNode node, XsltFrame frame)
    {
        XsltModel model = frame.Runtime.Model;
        XsltFrame matching = frame.WithCurrent(node);
        bool positional = false;
        foreach (Expr predicate in step.Predicates!)
        {
            positional |= !predicate.IsPositionIndependent;
        }

        if (!positional || step.Axis == Axis.Descendant || !model.TryGetParent(node, out XPathNode parent))
        {
            var single = new XPathContext(model, node, 1, 1, matching);
            foreach (Expr predicate in step.Predicates!)
            {
                object value = predicate.Evaluate(single);
                if (!(value is double d ? d == 1 : Expr.ToBoolean(value)))
                {
                    return false;
                }
            }

            return true;
        }

        var candidates = new List<XPathNode>();
        if (step.Axis == Axis.Attribute)
        {
            model.AddAttributes(parent, candidates);
            candidates.RemoveAll(c => !step.Test.Matches(c, model));
        }
        else
        {
            model.AddChildren(parent, step.Test, candidates);
        }

        var context = new XPathContext(model, node, 1, 1, matching);
        foreach (Expr predicate in step.Predicates!)
        {
            Step.ApplyPredicate(candidates, 0, predicate, context);
            if (!candidates.Contains(node))
            {
                return false;
            }
        }

        return true;
    }
}
