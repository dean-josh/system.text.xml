using System.Collections.Generic;
using System.Text;

namespace XmlNext.Text.Xml.XPath;

/// <summary>The XPath 1.0 core function library (section 4).</summary>
internal sealed class FunctionExpr : Expr
{
    private enum Function
    {
        Last, Position, Count, Id, LocalName, NamespaceUri, Name,
        String, Concat, StartsWith, Contains, SubstringBefore, SubstringAfter, Substring, StringLength, NormalizeSpace, Translate,
        Boolean, Not, True, False, Lang,
        Number, Sum, Floor, Ceiling, Round,
    }

    private static readonly Dictionary<string, (Function Function, int Min, int Max)> s_functions = new()
    {
        ["last"] = (Function.Last, 0, 0),
        ["position"] = (Function.Position, 0, 0),
        ["count"] = (Function.Count, 1, 1),
        ["id"] = (Function.Id, 1, 1),
        ["local-name"] = (Function.LocalName, 0, 1),
        ["namespace-uri"] = (Function.NamespaceUri, 0, 1),
        ["name"] = (Function.Name, 0, 1),
        ["string"] = (Function.String, 0, 1),
        ["concat"] = (Function.Concat, 2, int.MaxValue),
        ["starts-with"] = (Function.StartsWith, 2, 2),
        ["contains"] = (Function.Contains, 2, 2),
        ["substring-before"] = (Function.SubstringBefore, 2, 2),
        ["substring-after"] = (Function.SubstringAfter, 2, 2),
        ["substring"] = (Function.Substring, 2, 3),
        ["string-length"] = (Function.StringLength, 0, 1),
        ["normalize-space"] = (Function.NormalizeSpace, 0, 1),
        ["translate"] = (Function.Translate, 3, 3),
        ["boolean"] = (Function.Boolean, 1, 1),
        ["not"] = (Function.Not, 1, 1),
        ["true"] = (Function.True, 0, 0),
        ["false"] = (Function.False, 0, 0),
        ["lang"] = (Function.Lang, 1, 1),
        ["number"] = (Function.Number, 0, 1),
        ["sum"] = (Function.Sum, 1, 1),
        ["floor"] = (Function.Floor, 1, 1),
        ["ceiling"] = (Function.Ceiling, 1, 1),
        ["round"] = (Function.Round, 1, 1),
    };

    private static readonly object s_true = true;
    private static readonly object s_false = false;

    private readonly Function _function;
    private readonly Expr[] _args;

    private FunctionExpr(Function function, Expr[] args)
    {
        _function = function;
        _args = args;
    }

    public static Expr Create(string name, List<Expr> args, Func<string, XPathException> error)
    {
        if (!s_functions.TryGetValue(name, out var entry))
        {
            throw error($"unknown function '{name}'");
        }

        if (args.Count < entry.Min || args.Count > entry.Max)
        {
            throw error($"wrong number of arguments for '{name}()'");
        }

        return new FunctionExpr(entry.Function, args.ToArray());
    }

    private static object Box(bool value) => value ? s_true : s_false;

    /// <summary>A call of <c>last()</c>.</summary>
    public bool IsLast => _function == Function.Last;

    public override bool UsesContextPosition
    {
        get
        {
            if (_function is Function.Last or Function.Position)
            {
                return true;
            }

            foreach (Expr arg in _args)
            {
                if (arg.UsesContextPosition)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public override XPathResultKind ResultKind => _function switch
    {
        Function.Last or Function.Position or Function.Count or Function.StringLength or Function.Number or Function.Sum or
            Function.Floor or Function.Ceiling or Function.Round => XPathResultKind.Number,
        Function.Id => XPathResultKind.NodeSet,
        Function.Boolean or Function.Not or Function.True or Function.False or Function.Lang or Function.StartsWith or
            Function.Contains => XPathResultKind.Boolean,
        _ => XPathResultKind.String,
    };

    public override object Evaluate(in XPathContext context)
    {
        XPathModel model = context.Model;
        switch (_function)
        {
            case Function.Last:
                return (double)context.Size;
            case Function.Position:
                return (double)context.Position;
            case Function.Count:
                return (double)_args[0].EvaluateNodeSet(context).Count;
            case Function.Id:
                _args[0].Evaluate(context);
                return new NodeSet(); // no DTD, so no ID attributes
            case Function.LocalName:
            case Function.NamespaceUri:
            case Function.Name:
                XPathNode? node = NodeArgument(context);
                if (node is null)
                {
                    return string.Empty;
                }

                return _function switch
                {
                    Function.LocalName => model.GetLocalName(node.Value),
                    Function.NamespaceUri => model.GetNamespaceUri(node.Value),
                    _ => model.GetName(node.Value),
                };
            case Function.String:
                return _args.Length == 0 ? model.GetStringValue(context.Node) : ToString(_args[0].Evaluate(context), model);
            case Function.Concat:
                var builder = new StringBuilder();
                foreach (Expr arg in _args)
                {
                    builder.Append(ToString(arg.Evaluate(context), model));
                }

                return builder.ToString();
            case Function.StartsWith:
                return Box(Str(0, context).StartsWith(Str(1, context), StringComparison.Ordinal));
            case Function.Contains:
                return Box(Str(0, context).IndexOf(Str(1, context), StringComparison.Ordinal) >= 0);
            case Function.SubstringBefore:
            {
                string s = Str(0, context);
                int index = s.IndexOf(Str(1, context), StringComparison.Ordinal);
                return index < 0 ? string.Empty : s.Substring(0, index);
            }

            case Function.SubstringAfter:
            {
                string s = Str(0, context);
                string search = Str(1, context);
                int index = s.IndexOf(search, StringComparison.Ordinal);
                return index < 0 ? string.Empty : s.Substring(index + search.Length);
            }

            case Function.Substring:
                return Substring(Str(0, context), Num(1, context), _args.Length > 2 ? Num(2, context) : double.PositiveInfinity);
            case Function.StringLength:
                return (double)CodePointCount(_args.Length == 0 ? model.GetStringValue(context.Node) : Str(0, context));
            case Function.NormalizeSpace:
                return NormalizeSpace(_args.Length == 0 ? model.GetStringValue(context.Node) : Str(0, context));
            case Function.Translate:
                return Translate(Str(0, context), Str(1, context), Str(2, context));
            case Function.Boolean:
                return Box(ToBoolean(_args[0].Evaluate(context)));
            case Function.Not:
                return Box(!ToBoolean(_args[0].Evaluate(context)));
            case Function.True:
                return s_true;
            case Function.False:
                return s_false;
            case Function.Lang:
                return Box(Lang(Str(0, context), context));
            case Function.Number:
                return _args.Length == 0 ? ParseNumber(model.GetStringValue(context.Node)) : Num(0, context);
            case Function.Sum:
                double sum = 0;
                foreach (XPathNode n in _args[0].EvaluateNodeSet(context))
                {
                    sum += model.GetNumberValue(n);
                }

                return sum;
            case Function.Floor:
                return Math.Floor(Num(0, context));
            case Function.Ceiling:
                return Math.Ceiling(Num(0, context));
            default:
                return Round(Num(0, context));
        }
    }

    private string Str(int index, in XPathContext context) => ToString(_args[index].Evaluate(context), context.Model);

    private double Num(int index, in XPathContext context) => ToNumber(_args[index].Evaluate(context), context.Model);

    /// <summary>The first node of the argument (in document order), or the context node when there is no argument.</summary>
    private XPathNode? NodeArgument(in XPathContext context)
    {
        if (_args.Length == 0)
        {
            return context.Node;
        }

        NodeSet nodes = _args[0].EvaluateNodeSet(context);
        return nodes.Count == 0 ? null : nodes[0];
    }

    /// <summary>XPath round: half-way values round towards positive infinity.</summary>
    private static double Round(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0)
        {
            return value; // keeps -0
        }

        if (value >= -0.5 && value < 0)
        {
            return -0.0;
        }

        // Not Math.Floor(value + 0.5): the addition itself can round (0.49999999999999994, values above 2^52).
        double floor = Math.Floor(value);
        return value - floor >= 0.5 ? floor + 1 : floor;
    }

    /// <summary>Section 4.2: characters at positions p with round(start) &lt;= p &lt; round(start) + round(length).</summary>
    private static string Substring(string s, double start, double length)
    {
        double first = Round(start);
        double end = first + Round(length);
        if (double.IsNaN(first) || double.IsNaN(end))
        {
            return string.Empty;
        }

        // Positions count characters (code points), so a surrogate pair is one position.
        var builder = new StringBuilder();
        double position = 0;
        for (int i = 0; i < s.Length; i++)
        {
            bool pair = char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]);
            position++;
            if (position >= first && position < end)
            {
                builder.Append(s[i]);
                if (pair)
                {
                    builder.Append(s[i + 1]);
                }
            }

            if (pair)
            {
                i++;
            }
        }

        return builder.ToString();
    }

    private static int CodePointCount(string s)
    {
        int count = s.Length;
        for (int i = 0; i + 1 < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && char.IsLowSurrogate(s[i + 1]))
            {
                count--;
                i++;
            }
        }

        return count;
    }

    private static string NormalizeSpace(string s)
    {
        var builder = new StringBuilder(s.Length);
        bool pendingSpace = false;
        foreach (char c in s)
        {
            if (XmlCharacters.IsWhitespace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static string Translate(string s, string from, string to)
    {
        var builder = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            int index = from.IndexOf(c);
            if (index < 0)
            {
                builder.Append(c);
            }
            else if (index < to.Length)
            {
                builder.Append(to[index]);
            }
        }

        return builder.ToString();
    }

    /// <summary>Whether the nearest <c>xml:lang</c> matches the language, ignoring case and any sub-tag.</summary>
    private static bool Lang(string language, in XPathContext context)
    {
        XPathModel model = context.Model;
        var attributes = new List<XPathNode>();
        XPathNode current = context.Node;
        while (true)
        {
            attributes.Clear();
            model.AddAttributes(current, attributes);
            foreach (XPathNode attribute in attributes)
            {
                if (model.GetLocalName(attribute) == "lang" && model.GetNamespaceUri(attribute) == XmlConstants.XmlNamespace)
                {
                    string value = model.GetStringValue(attribute);
                    return value.Equals(language, StringComparison.OrdinalIgnoreCase) ||
                           (value.Length > language.Length && value[language.Length] == '-' &&
                            value.StartsWith(language, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (!model.TryGetParent(current, out current))
            {
                return false;
            }
        }
    }
}

/// <summary>
/// A compiled XPath 1.0 expression. Compile once and reuse it: instances are immutable and thread-safe.
/// Counterpart of <c>System.Xml.XPath.XPathExpression</c>.
/// </summary>
/// <remarks>
/// <para>All of XPath 1.0 is supported (every axis except <c>namespace</c>, all operators and the core function
/// library) except variables. <c>id()</c> always returns an empty node-set, as documents are never validated against a DTD.</para>
/// <para>As in XPath 1.0, an unprefixed name means "no namespace": to select elements in a default namespace, bind a
/// prefix to it in <c>namespaces</c> and use that prefix in the expression.</para>
/// <para>Text and CDATA nodes are separate text nodes (System.Xml merges adjacent ones).</para>
/// <para>Evaluation only reads the document, so several threads can query the same tree concurrently.</para>
/// </remarks>
public sealed class XPathExpression
{
    private static readonly IReadOnlyDictionary<string, string> s_noNamespaces = new Dictionary<string, string>();

    private readonly Expr _root;

    private XPathExpression(string expression, Expr root)
    {
        Expression = expression;
        _root = root;
    }

    /// <summary>Gets the source text of the expression.</summary>
    public string Expression { get; }

    /// <summary>
    /// Compiles <paramref name="xpath"/>. <paramref name="namespaces"/> maps the prefixes used in the expression to
    /// namespace URIs (an <see cref="XmlNamespaceList"/>, a dictionary, ...).
    /// </summary>
    /// <exception cref="XPathException">The expression is invalid or uses an unknown prefix.</exception>
    public static XPathExpression Compile(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null)
    {
        ArgumentNullException.ThrowIfNull(xpath);

        IReadOnlyDictionary<string, string> map = s_noNamespaces;
        if (namespaces is not null)
        {
            var dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in namespaces)
            {
                dictionary[pair.Key] = pair.Value;
            }

            map = dictionary;
        }

        return new XPathExpression(xpath, XPathParser.Parse(xpath, map));
    }

    /// <summary>Evaluates to a <see cref="bool"/>, <see cref="double"/>, <see cref="string"/> or <see cref="NodeSet"/>.</summary>
    internal object Evaluate(XPathModel model, XPathNode contextNode) => _root.Evaluate(new XPathContext(model, contextNode, 1, 1));

    internal NodeSet SelectNodes(XPathModel model, XPathNode contextNode) =>
        Evaluate(model, contextNode) as NodeSet
        ?? throw new XPathException($"The expression '{Expression}' does not select nodes; use Evaluate for numbers, strings and booleans.");

    public override string ToString() => Expression;
}
