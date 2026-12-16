using System.Collections.Generic;
using System.Globalization;

namespace XmlNext.Text.Xml.XPath;

/// <summary>A node-set: nodes in document order without duplicates.</summary>
internal sealed class NodeSet : List<XPathNode>
{
    public NodeSet()
    {
    }

    public NodeSet(int capacity) : base(capacity)
    {
    }

    /// <summary>
    /// Known to have no node inside another one's subtree (false = unknown). Steps from such a set keep document order,
    /// so they need no sorting.
    /// </summary>
    public bool IsFlat { get; set; }

    /// <summary>A set of one node.</summary>
    public static NodeSet Single(XPathNode node)
    {
        var set = new NodeSet(1) { IsFlat = true };
        set.Add(node);
        return set;
    }
}

/// <summary>The static type of an expression's value, when the parser can tell.</summary>
internal enum XPathResultKind
{
    Any,
    Boolean,
    Number,
    String,
    NodeSet,
}

/// <summary>The evaluation context (XPath 1.0 section 1): context node, position and size.</summary>
internal readonly struct XPathContext
{
    public XPathContext(XPathModel model, XPathNode node, int position, int size, object? environment = null)
    {
        Model = model;
        Node = node;
        Position = position;
        Size = size;
        Environment = environment;
    }

    public XPathModel Model { get; }

    /// <summary>The host's dynamic context (XSLT: variable values, the current node), carried unchanged through the evaluation.</summary>
    public object? Environment { get; }

    public XPathNode Node { get; }

    public int Position { get; }

    public int Size { get; }

    public XPathContext With(XPathNode node, int position, int size) => new(Model, node, position, size, Environment);
}

/// <summary>An expression. Values are <see cref="bool"/>, <see cref="double"/>, <see cref="string"/> or <see cref="NodeSet"/>.</summary>
internal abstract class Expr
{
    public abstract object Evaluate(in XPathContext context);

    /// <summary>
    /// Whether the value may depend on the context position or size (<c>position()</c>, <c>last()</c>). Predicates of
    /// nested location steps have their own context, so they do not count. Conservative: true when unknown.
    /// </summary>
    public virtual bool UsesContextPosition => true;

    /// <summary>The static type of the value (<see cref="XPathResultKind.Any"/> when unknown).</summary>
    public virtual XPathResultKind ResultKind => XPathResultKind.Any;

    /// <summary>
    /// Whether a predicate selects the same nodes whatever the positions of the nodes it filters: it does not use
    /// position() or last(), and its value is never a number (which would mean <c>position() = number</c>).
    /// </summary>
    public bool IsPositionIndependent =>
        !UsesContextPosition && ResultKind is XPathResultKind.Boolean or XPathResultKind.String or XPathResultKind.NodeSet;

    /// <summary>The value converted to a boolean; overridden by boolean expressions to avoid boxing.</summary>
    public virtual bool EvaluateBoolean(in XPathContext context) => ToBoolean(Evaluate(context));

    private static readonly object s_trueValue = true;
    private static readonly object s_falseValue = false;

    /// <summary>A boxed boolean without allocating.</summary>
    protected static object Boxed(bool value) => value ? s_trueValue : s_falseValue;

    public NodeSet EvaluateNodeSet(in XPathContext context) =>
        Evaluate(context) as NodeSet ?? throw new XPathException("The expression does not evaluate to a node-set.");

    // ------------------------------------------------------------------ conversions (section 4)

    public static bool ToBoolean(object value) => value switch
    {
        bool b => b,
        double d => d != 0 && !double.IsNaN(d),
        string s => s.Length > 0,
        NodeSet n => n.Count > 0,
        _ => false,
    };

    public static double ToNumber(object value, XPathModel model) => value switch
    {
        double d => d,
        bool b => b ? 1 : 0,
        string s => ParseNumber(s),
        NodeSet n => ParseNumber(ToString(n, model)),
        _ => double.NaN,
    };

    public static string ToString(object value, XPathModel model) => value switch
    {
        string s => s,
        bool b => b ? "true" : "false",
        double d => NumberToString(d),
        NodeSet n => n.Count == 0 ? string.Empty : model.GetStringValue(n[0]),
        _ => string.Empty,
    };

    /// <summary>XPath number syntax: optional '-', digits with an optional fraction; anything else is NaN.</summary>
    public static double ParseNumber(string s)
    {
        if (TryParseInteger(s.AsSpan(), out double integer))
        {
            return integer;
        }

        string trimmed = s.Trim(' ', '\t', '\r', '\n');
        if (trimmed.Length == 0)
        {
            return double.NaN;
        }

        int i = trimmed[0] == '-' ? 1 : 0;
        bool digits = false;
        bool dot = false;
        for (; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c >= '0' && c <= '9')
            {
                digits = true;
            }
            else if (c == '.' && !dot)
            {
                dot = true;
            }
            else
            {
                return double.NaN;
            }
        }

        return digits ? double.Parse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) : double.NaN;
    }

    /// <summary>
    /// An optional '-' and 1 to 15 digits, between XPath whitespace: exactly the value <see cref="ParseNumber"/> gives
    /// (anything else, including '-0', is left to it).
    /// </summary>
    private static bool TryParseInteger(ReadOnlySpan<char> text, out double value)
    {
        value = 0;
        int start = 0;
        int end = text.Length;
        while (start < end && text[start] is ' ' or '\t' or '\r' or '\n')
        {
            start++;
        }

        while (end > start && text[end - 1] is ' ' or '\t' or '\r' or '\n')
        {
            end--;
        }

        bool negative = start < end && text[start] == '-';
        int digits = start + (negative ? 1 : 0);
        if (digits == end || end - digits > 15)
        {
            return false;
        }

        long number = 0;
        for (int i = digits; i < end; i++)
        {
            int digit = text[i] - '0';
            if ((uint)digit > 9)
            {
                return false;
            }

            number = (number * 10) + digit;
        }

        if (negative && number == 0)
        {
            return false;
        }

        value = negative ? -number : number;
        return true;
    }

    /// <summary>Section 4.2: integers without a decimal point, no exponent notation.</summary>
    public static string NumberToString(double d)
    {
        if (double.IsNaN(d))
        {
            return "NaN";
        }

        if (double.IsInfinity(d))
        {
            return d > 0 ? "Infinity" : "-Infinity";
        }

        if (d == 0)
        {
            return "0";
        }

        if (d == Math.Floor(d) && Math.Abs(d) < 1e15)
        {
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        }

        string text = d.ToString("R", CultureInfo.InvariantCulture);
        int e = text.IndexOf('E');
        if (e < 0)
        {
            return text;
        }

        // Expand the exponent by moving the decimal point (custom formats would round to 15 digits).
        string mantissa = text.Substring(0, e);
        int exponent = int.Parse(text.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        bool negative = mantissa[0] == '-';
        if (negative)
        {
            mantissa = mantissa.Substring(1);
        }

        int dot = mantissa.IndexOf('.');
        string digits = dot < 0 ? mantissa : mantissa.Remove(dot, 1);
        int integerDigits = (dot < 0 ? mantissa.Length : dot) + exponent;
        string result = integerDigits <= 0
            ? "0." + new string('0', -integerDigits) + digits
            : integerDigits >= digits.Length
                ? digits + new string('0', integerDigits - digits.Length)
                : digits.Substring(0, integerDigits) + "." + digits.Substring(integerDigits);
        return negative ? "-" + result : result;
    }
}

internal sealed class LiteralExpr(string value) : Expr
{
    public string Value => value;

    public override object Evaluate(in XPathContext context) => value;

    public override bool UsesContextPosition => false;

    public override XPathResultKind ResultKind => XPathResultKind.String;
}

internal sealed class NumberExpr(double value) : Expr
{
    private readonly object _boxed = value;

    public double Value => value;

    public override object Evaluate(in XPathContext context) => _boxed;

    public override bool UsesContextPosition => false;

    public override XPathResultKind ResultKind => XPathResultKind.Number;
}

internal sealed class LogicalExpr(Expr left, Expr right, bool isAnd) : Expr
{
    public override bool UsesContextPosition => left.UsesContextPosition || right.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.Boolean;

    public override object Evaluate(in XPathContext context) => Boxed(EvaluateBoolean(context));

    public override bool EvaluateBoolean(in XPathContext context)
    {
        bool l = left.EvaluateBoolean(context);
        if (isAnd ? !l : l)
        {
            return l; // short-circuit
        }

        return right.EvaluateBoolean(context);
    }
}

internal enum CompareOp
{
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

/// <summary>Comparisons with the node-set rules of section 3.4 (existential comparison).</summary>
internal sealed class CompareExpr : Expr
{
    [ThreadStatic]
    private static List<XPathNode>? t_children;

    private readonly Expr _left;
    private readonly Expr _right;
    private readonly CompareOp _op;

    // 'name op constant' (a child step without predicates compared with a number or string literal, as in
    // //Line[Quantity > 3]): the children are compared as they are found, without a node-set.
    private readonly NodeTest? _childTest;
    private readonly object? _constant;

    public CompareExpr(Expr left, Expr right, CompareOp op)
    {
        _left = left;
        _right = right;
        _op = op;
        if (left is PathExpr path && path.TryGetChildStep(out NodeTest? test) && right is NumberExpr or LiteralExpr)
        {
            _childTest = test;
            _constant = right is NumberExpr number ? number.Value : ((LiteralExpr)right).Value;
        }
    }

    public override bool UsesContextPosition => _left.UsesContextPosition || _right.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.Boolean;

    public override object Evaluate(in XPathContext context) => Boxed(EvaluateBoolean(context));

    public override bool EvaluateBoolean(in XPathContext context)
    {
        if (_childTest is null)
        {
            return Compare(_left.Evaluate(context), _right.Evaluate(context), _op, context.Model);
        }

        // Nested evaluations (none today: the step has no predicates) would append after this one's range.
        List<XPathNode> children = t_children ??= new List<XPathNode>();
        int start = children.Count;
        XPathModel model = context.Model;
        try
        {
            model.AddChildren(context.Node, _childTest, children);
            for (int i = start; i < children.Count; i++)
            {
                if (CompareNode(children[i], _constant!, _op, model, reversed: false))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            children.RemoveRange(start, children.Count - start);
        }
    }

    private static bool Compare(object a, object b, CompareOp cmp, XPathModel model)
    {
        if (a is NodeSet na && b is NodeSet nb)
        {
            foreach (XPathNode x in na)
            {
                string sx = model.GetStringValue(x);
                foreach (XPathNode y in nb)
                {
                    if (CompareAtomic(sx, model.GetStringValue(y), cmp, model))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        if (a is NodeSet setA)
        {
            return CompareSet(setA, b, cmp, model, reversed: false);
        }

        if (b is NodeSet setB)
        {
            return CompareSet(setB, a, cmp, model, reversed: true);
        }

        return CompareAtomic(a, b, cmp, model);
    }

    private static bool CompareSet(NodeSet set, object other, CompareOp cmp, XPathModel model, bool reversed)
    {
        if (other is bool)
        {
            object setValue = ToBoolean(set);
            return reversed ? CompareAtomic(other, setValue, cmp, model) : CompareAtomic(setValue, other, cmp, model);
        }

        foreach (XPathNode node in set)
        {
            if (CompareNode(node, other, cmp, model, reversed))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Compares a node with a number or string (section 3.4), without boxing numbers.</summary>
    private static bool CompareNode(XPathNode node, object other, CompareOp cmp, XPathModel model, bool reversed)
    {
        if (other is double number)
        {
            double value = model.GetNumberValue(node);
            return reversed ? CompareNumbers(number, value, cmp) : CompareNumbers(value, number, cmp);
        }

        string text = model.GetStringValue(node);
        return reversed ? CompareAtomic(other, text, cmp, model) : CompareAtomic(text, other, cmp, model);
    }

    private static bool CompareNumbers(double x, double y, CompareOp cmp) => cmp switch
    {
        CompareOp.Equal => x == y,
        CompareOp.NotEqual => x != y,
        CompareOp.Less => x < y,
        CompareOp.LessOrEqual => x <= y,
        CompareOp.Greater => x > y,
        _ => x >= y,
    };

    private static bool CompareAtomic(object a, object b, CompareOp cmp, XPathModel model)
    {
        if (cmp is CompareOp.Equal or CompareOp.NotEqual)
        {
            bool equal;
            if (a is bool || b is bool)
            {
                equal = ToBoolean(a) == ToBoolean(b);
            }
            else if (a is double || b is double)
            {
                equal = ToNumber(a, model) == ToNumber(b, model);
            }
            else
            {
                equal = string.Equals(ToString(a, model), ToString(b, model), StringComparison.Ordinal);
            }

            return cmp == CompareOp.Equal ? equal : !equal;
        }

        double x = ToNumber(a, model);
        double y = ToNumber(b, model);
        return cmp switch
        {
            CompareOp.Less => x < y,
            CompareOp.LessOrEqual => x <= y,
            CompareOp.Greater => x > y,
            _ => x >= y,
        };
    }
}

internal enum ArithmeticOp
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Modulo,
}

internal sealed class ArithmeticExpr(Expr left, Expr right, ArithmeticOp op) : Expr
{
    public override bool UsesContextPosition => left.UsesContextPosition || right.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.Number;

    public override object Evaluate(in XPathContext context)
    {
        double x = ToNumber(left.Evaluate(context), context.Model);
        double y = ToNumber(right.Evaluate(context), context.Model);
        return op switch
        {
            ArithmeticOp.Add => x + y,
            ArithmeticOp.Subtract => x - y,
            ArithmeticOp.Multiply => x * y,
            ArithmeticOp.Divide => x / y,
            _ => x % y, // XPath 'mod' truncates, like C# %
        };
    }
}

internal sealed class NegateExpr(Expr operand) : Expr
{
    public override bool UsesContextPosition => operand.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.Number;

    public override object Evaluate(in XPathContext context) => -ToNumber(operand.Evaluate(context), context.Model);
}

internal sealed class UnionExpr(Expr left, Expr right) : Expr
{
    public Expr Left => left;

    public Expr Right => right;

    public override bool UsesContextPosition => left.UsesContextPosition || right.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.NodeSet;

    public override object Evaluate(in XPathContext context)
    {
        NodeSet a = left.EvaluateNodeSet(context);
        NodeSet b = right.EvaluateNodeSet(context);
        var result = new NodeSet(a.Count + b.Count);
        result.AddRange(a);
        result.AddRange(b);
        context.Model.SortAndDeduplicate(result);
        return result;
    }
}

/// <summary>A primary expression with predicates (positions in document order).</summary>
internal sealed class FilterExpr(Expr primary, List<Expr> predicates) : Expr
{
    public Expr Primary => primary;

    public List<Expr> Predicates => predicates;

    public override bool UsesContextPosition => primary.UsesContextPosition;

    public override XPathResultKind ResultKind => XPathResultKind.NodeSet;

    public override object Evaluate(in XPathContext context)
    {
        NodeSet nodes = primary.EvaluateNodeSet(context);
        var result = new NodeSet(nodes.Count) { IsFlat = nodes.IsFlat };
        result.AddRange(nodes);
        foreach (Expr predicate in predicates)
        {
            Step.ApplyPredicate(result, 0, predicate, context);
        }

        return result;
    }
}

internal enum PathStart
{
    Context,
    Root,
    Filter,
}

internal sealed class PathExpr : Expr
{
    private readonly PathStart _start;
    private readonly Expr? _filter;
    private readonly Step[] _steps;

    public PathExpr(PathStart start, Expr? filter, List<Step> steps)
    {
        _start = start;
        _filter = filter;

        // descendant-or-self::node() before a child, attribute or descendant step (the '//' of '//a/@b' or '//a[1]')
        // only needs the nodes that can have those: elements and the root. The set is never the path's result.
        for (int i = 0; i + 1 < steps.Count; i++)
        {
            if (steps[i].IsDescendantOrSelfNode && steps[i + 1].Axis is Axis.Child or Axis.Attribute or Axis.Descendant)
            {
                steps[i] = new Step(Axis.DescendantOrSelf, NodeTest.Container, null);
            }
        }

        _steps = steps.ToArray();
    }

    public override bool UsesContextPosition => _filter?.UsesContextPosition ?? false;

    public override XPathResultKind ResultKind => XPathResultKind.NodeSet;

    /// <summary>Where the path starts (XSLT patterns are matched from the last step back).</summary>
    public PathStart Start => _start;

    /// <summary>The primary expression a <see cref="PathStart.Filter"/> path starts from.</summary>
    public Expr? Filter => _filter;

    /// <summary>The steps, after the '//' rewrites.</summary>
    public IReadOnlyList<Step> Steps => _steps;

    /// <summary>Whether the path is a single child step from the context node, without predicates (<c>name</c>, <c>text()</c>).</summary>
    public bool TryGetChildStep([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NodeTest? test)
    {
        if (_start == PathStart.Context && _steps.Length == 1 && _steps[0].Axis == Axis.Child && _steps[0].Predicates is null)
        {
            test = _steps[0].Test;
            return true;
        }

        test = null;
        return false;
    }

    public override object Evaluate(in XPathContext context)
    {
        if (_start != PathStart.Filter)
        {
            XPathNode first = _start == PathStart.Root ? context.Model.GetRoot(context.Node) : context.Node;
            if (_steps.Length == 0)
            {
                return NodeSet.Single(first);
            }

            // The first step from a single node, without a set for it.
            NodeSet current = _steps[0].ApplyToSingle(first, context);
            for (int i = 1; i < _steps.Length; i++)
            {
                current = _steps[i].Apply(current, context);
            }

            return current;
        }

        NodeSet nodes = _filter!.EvaluateNodeSet(context);
        foreach (Step step in _steps)
        {
            nodes = step.Apply(nodes, context);
        }

        return nodes;
    }
}

internal enum Axis
{
    Child,
    Descendant,
    DescendantOrSelf,
    Parent,
    Ancestor,
    AncestorOrSelf,
    FollowingSibling,
    PrecedingSibling,
    Following,
    Preceding,
    Attribute,
    Self,
}

/// <summary>A node test: a name test (with the axis' principal node type) or a node type test.</summary>
internal sealed class NodeTest
{
    private readonly XPathNodeType? _type;     // null = any node
    private readonly bool _isNameTest;
    private readonly string? _localName;      // null = '*'
    private readonly string? _namespaceUri;   // null = any namespace ('*')
    private readonly string? _piTarget;
    private readonly bool _container;         // the root or an element (internal: '//' before a child step)

    private NodeTest(XPathNodeType? type, bool isNameTest, string? localName, string? namespaceUri, string? piTarget, bool container = false)
    {
        _type = type;
        _isNameTest = isNameTest;
        _localName = localName;
        _namespaceUri = namespaceUri;
        _piTarget = piTarget;
        _container = container;
        LocalNameUtf8 = localName is null ? null : Encoding.UTF8.GetBytes(localName);
    }

    public static readonly NodeTest AnyNode = new(null, false, null, null, null);

    /// <summary>The root and elements: the nodes that can have children or attributes.</summary>
    public static readonly NodeTest Container = new(null, false, null, null, null, container: true);

    /// <summary>The local name of a name test as UTF-8 (null for '*' and type tests), for the read-only DOM.</summary>
    public byte[]? LocalNameUtf8 { get; }

    /// <summary>The local name of a name test (null for '*' and type tests).</summary>
    public string? LocalName => _localName;

    /// <summary>The namespace of a name test (null for any namespace and type tests).</summary>
    public string? NamespaceUri => _namespaceUri;

    /// <summary>The node type tested (null for any node).</summary>
    public XPathNodeType? NodeType => _type;

    public bool IsNameTest => _isNameTest;

    /// <summary>
    /// The default priority of an XSLT pattern that is this test alone (XSLT 1.0 section 5.5): 0 for a name or
    /// processing-instruction('target'), -0.25 for prefix:*, -0.5 for * and the other type tests.
    /// </summary>
    public double Priority => _isNameTest
        ? (_localName is not null ? 0 : _namespaceUri is not null ? -0.25 : -0.5)
        : (_piTarget is not null ? 0 : -0.5);

    public static NodeTest Type(XPathNodeType type) => new(type, false, null, null, null);

    public static NodeTest ProcessingInstruction(string? target) => new(XPathNodeType.ProcessingInstruction, false, null, null, target);

    public static NodeTest Name(XPathNodeType principal, string? localName, string? namespaceUri) => new(principal, true, localName, namespaceUri, null);

    public bool Matches(XPathNode node, XPathModel model)
    {
        if (_container)
        {
            return node.Type is XPathNodeType.Root or XPathNodeType.Element;
        }

        if (_type is not null && node.Type != _type.Value)
        {
            return false;
        }

        if (_isNameTest)
        {
            // The local name first: compared without allocating, and it rejects most nodes.
            return (_localName is null || model.LocalNameEquals(node, this)) &&
                   (_namespaceUri is null || model.GetNamespaceUri(node) == _namespaceUri);
        }

        return _piTarget is null || model.GetName(node) == _piTarget;
    }
}

/// <summary>A location step: axis, node test and predicates (section 2.1).</summary>
internal sealed class Step(Axis axis, NodeTest test, List<Expr>? predicates)
{
    public Axis Axis => axis;

    public NodeTest Test => test;

    public List<Expr>? Predicates => predicates;

    /// <summary>The <c>descendant-or-self::node()</c> step of '//'.</summary>
    public bool IsDescendantOrSelfNode => axis == Axis.DescendantOrSelf && ReferenceEquals(test, NodeTest.AnyNode) && predicates is null;

    /// <summary>Whether every predicate selects independently of position (see <see cref="Expr.IsPositionIndependent"/>).</summary>
    public bool HasOnlyPositionIndependentPredicates
    {
        get
        {
            if (predicates is not null)
            {
                foreach (Expr predicate in predicates)
                {
                    if (!predicate.IsPositionIndependent)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    public NodeSet Apply(NodeSet input, in XPathContext context)
    {
        if (input.Count == 1)
        {
            return ApplyToSingle(input[0], context);
        }

        XPathModel model = context.Model;
        var result = new NodeSet();
        foreach (XPathNode node in input)
        {
            ApplyTo(model, node, result, context);
        }

        // Each node's selection is in axis order (reverse axes: nearest first). The concatenation is already in document
        // order, without duplicates, when the axis moves forward from nodes that are not inside one another (ordered input).
        bool ordered = input.Count == 0 || axis switch
        {
            Axis.Self or Axis.Attribute => true,
            Axis.Child or Axis.Descendant or Axis.DescendantOrSelf => IsFlat(input, model),
            _ => false,
        };

        if (!ordered)
        {
            model.SortAndDeduplicate(result);
        }

        result.IsFlat = axis switch
        {
            Axis.Self => input.IsFlat,
            Axis.Attribute => true,
            Axis.Child => ordered && input.IsFlat,
            _ => false,
        };

        return result;
    }

    /// <summary>The step from a single context node.</summary>
    public NodeSet ApplyToSingle(XPathNode node, in XPathContext context)
    {
        var result = new NodeSet();
        ApplyTo(context.Model, node, result, context);
        if (IsReverse(axis) && result.Count > 1)
        {
            result.Reverse(); // nearest first -> document order
        }

        result.IsFlat = axis is Axis.Self or Axis.Attribute or Axis.Child or Axis.Parent or Axis.FollowingSibling or Axis.PrecedingSibling;
        return result;
    }

    /// <summary>Whether the nodes (in document order) are not inside one another: checked on neighbours only, since a subtree is contiguous.</summary>
    private static bool IsFlat(NodeSet nodes, XPathModel model)
    {
        if (nodes.IsFlat)
        {
            return true;
        }

        for (int i = 1; i < nodes.Count; i++)
        {
            if (model.Contains(nodes[i - 1], nodes[i]))
            {
                return false;
            }
        }

        nodes.IsFlat = true;
        return true;
    }

    /// <summary>Adds the nodes the step selects from <paramref name="node"/>, in axis order, to the end of <paramref name="result"/>.</summary>
    private void ApplyTo(XPathModel model, XPathNode node, List<XPathNode> result, in XPathContext context)
    {
        int start = result.Count;
        switch (axis)
        {
            case Axis.Child:
                model.AddChildren(node, test, result);
                break;
            case Axis.Descendant:
                model.AddDescendants(node, test, result);
                break;
            case Axis.DescendantOrSelf:
                if (test.Matches(node, model))
                {
                    result.Add(node);
                }

                model.AddDescendants(node, test, result);
                break;
            default:
                CollectAxis(model, node, result);
                if (!ReferenceEquals(test, NodeTest.AnyNode))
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

                break;
        }

        if (predicates is not null)
        {
            foreach (Expr predicate in predicates)
            {
                ApplyPredicate(result, start, predicate, context);
            }
        }
    }

    private static bool IsReverse(Axis a) => a is Axis.Ancestor or Axis.AncestorOrSelf or Axis.Preceding or Axis.PrecedingSibling or Axis.Parent;

    /// <summary>
    /// Keeps the nodes from <paramref name="start"/> on for which the predicate holds (positions count from
    /// <paramref name="start"/>); a number means "position() = number".
    /// </summary>
    public static void ApplyPredicate(List<XPathNode> nodes, int start, Expr predicate, in XPathContext context)
    {
        int size = nodes.Count - start;
        if (size == 0)
        {
            return;
        }

        // [n] and [last()]: one node, found without evaluating the predicate for each.
        if (predicate is NumberExpr or FunctionExpr { IsLast: true })
        {
            double position = predicate is NumberExpr n ? n.Value : size;
            int index = position >= 1 && position <= size && position == Math.Floor(position) ? start + (int)position - 1 : -1;
            if (index < 0)
            {
                nodes.RemoveRange(start, size);
                return;
            }

            nodes[start] = nodes[index];
            nodes.RemoveRange(start + 1, size - 1);
            return;
        }

        int write = start;
        for (int i = 0; i < size; i++)
        {
            XPathNode node = nodes[start + i];
            bool keep;
            if (predicate.ResultKind == XPathResultKind.Boolean)
            {
                keep = predicate.EvaluateBoolean(context.With(node, i + 1, size));
            }
            else
            {
                object value = predicate.Evaluate(context.With(node, i + 1, size));
                keep = value is double d ? d == i + 1 : Expr.ToBoolean(value);
            }

            if (keep)
            {
                nodes[write++] = node;
            }
        }

        nodes.RemoveRange(write, nodes.Count - write);
    }

    private void CollectAxis(XPathModel model, XPathNode node, List<XPathNode> result)
    {
        switch (axis)
        {
            case Axis.Self:
                result.Add(node);
                break;
            case Axis.Child:
                model.AddChildren(node, result);
                break;
            case Axis.Attribute:
                model.AddAttributes(node, result);
                break;
            case Axis.Descendant:
                AddDescendants(model, node, result);
                break;
            case Axis.DescendantOrSelf:
                result.Add(node);
                AddDescendants(model, node, result);
                break;
            case Axis.Parent:
                if (model.TryGetParent(node, out XPathNode parent))
                {
                    result.Add(parent);
                }

                break;
            case Axis.Ancestor:
            case Axis.AncestorOrSelf:
                if (axis == Axis.AncestorOrSelf)
                {
                    result.Add(node);
                }

                for (XPathNode current = node; model.TryGetParent(current, out XPathNode ancestor); current = ancestor)
                {
                    result.Add(ancestor);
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

                break;
            case Axis.Following:
                AddFollowing(model, node, result);
                break;
            case Axis.Preceding:
                AddPreceding(model, node, result);
                break;
        }
    }

    private static void AddDescendants(XPathModel model, XPathNode node, List<XPathNode> result)
    {
        if (node.Type is not (XPathNodeType.Root or XPathNodeType.Element))
        {
            return;
        }

        // Iterative pre-order walk.
        var stack = new Stack<XPathNode>();
        var children = new List<XPathNode>();
        model.AddChildren(node, children);
        for (int i = children.Count - 1; i >= 0; i--)
        {
            stack.Push(children[i]);
        }

        while (stack.Count > 0)
        {
            XPathNode current = stack.Pop();
            result.Add(current);
            if (current.Type == XPathNodeType.Element)
            {
                children.Clear();
                model.AddChildren(current, children);
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }
    }

    /// <summary>Every node after <paramref name="node"/> in document order, excluding its descendants and attributes.</summary>
    private static void AddFollowing(XPathModel model, XPathNode node, List<XPathNode> result)
    {
        XPathNode current = node;
        if (node.Type == XPathNodeType.Attribute)
        {
            // The owner's descendants follow its attributes.
            model.TryGetParent(node, out current);
            AddDescendants(model, current, result);
        }

        while (model.TryGetParent(current, out XPathNode parent))
        {
            var siblings = new List<XPathNode>();
            model.AddChildren(parent, siblings);
            for (int i = siblings.IndexOf(current) + 1; i < siblings.Count; i++)
            {
                result.Add(siblings[i]);
                AddDescendants(model, siblings[i], result);
            }

            current = parent;
        }
    }

    /// <summary>Every node before <paramref name="node"/> in document order, excluding ancestors; nearest first.</summary>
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
                AddDescendants(model, siblings[i], block);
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
