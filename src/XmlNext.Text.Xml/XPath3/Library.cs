using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>Numeric (xs:numeric): the four numeric types; untypedAtomic arguments become xs:double.</summary>
internal sealed class NumericItemType : ItemType
{
    public static readonly NumericItemType Instance = new();

    public override bool Matches(Item item, XPathModel model) => item is AtomicValue { IsNumeric: true };

    public override string ToString() => "xs:numeric";
}

/// <summary>The built-in functions (fn:, math:, map:, array:) by name and arity.</summary>
internal static partial class FunctionLibrary
{
    public const string CodepointCollation = "http://www.w3.org/2005/xpath-functions/collation/codepoint";

    private static readonly Dictionary<(string, string, int), FunctionDefinition> s_functions = new();

    // Parameter and result types.
    internal static readonly SequenceType Any = SequenceType.AnySequence;
    internal static readonly SequenceType ItemOpt = new(ItemType.AnyItem, Occurrence.ZeroOrOne);
    internal static readonly SequenceType Item1 = new(ItemType.AnyItem, Occurrence.One);
    internal static readonly SequenceType StrOpt = SequenceType.Atomic(XsType.String, Occurrence.ZeroOrOne);
    internal static readonly SequenceType Str1 = SequenceType.Atomic(XsType.String);
    internal static readonly SequenceType StrAny = SequenceType.Atomic(XsType.String, Occurrence.ZeroOrMore);
    internal static readonly SequenceType Int1 = SequenceType.Atomic(XsType.Integer);
    internal static readonly SequenceType IntOpt = SequenceType.Atomic(XsType.Integer, Occurrence.ZeroOrOne);
    internal static readonly SequenceType IntAny = SequenceType.Atomic(XsType.Integer, Occurrence.ZeroOrMore);
    internal static readonly SequenceType Dbl1 = SequenceType.Atomic(XsType.Double);
    internal static readonly SequenceType DblOpt = SequenceType.Atomic(XsType.Double, Occurrence.ZeroOrOne);
    internal static readonly SequenceType NumOpt = new(NumericItemType.Instance, Occurrence.ZeroOrOne);
    internal static readonly SequenceType Bool1 = SequenceType.Atomic(XsType.Boolean);
    internal static readonly SequenceType AtomOpt = SequenceType.Atomic(XsType.AnyAtomicType, Occurrence.ZeroOrOne);
    internal static readonly SequenceType Atom1 = SequenceType.Atomic(XsType.AnyAtomicType);
    internal static readonly SequenceType AtomAny = SequenceType.Atomic(XsType.AnyAtomicType, Occurrence.ZeroOrMore);
    internal static readonly SequenceType QNameOpt = SequenceType.Atomic(XsType.QName, Occurrence.ZeroOrOne);
    internal static readonly SequenceType Function1 = new(new FunctionItemType(null), Occurrence.One);
    internal static readonly SequenceType NodeOpt = new(new NodeItemType(new NodeMatcher(NodeTest.AnyNode), "node()"), Occurrence.ZeroOrOne);
    internal static readonly SequenceType Node1 = new(new NodeItemType(new NodeMatcher(NodeTest.AnyNode), "node()"), Occurrence.One);
    internal static readonly SequenceType NodeAny = new(new NodeItemType(new NodeMatcher(NodeTest.AnyNode), "node()"), Occurrence.ZeroOrMore);
    internal static readonly SequenceType Element1 = new(new NodeItemType(new NodeMatcher(NodeTest.Type(XPathNodeType.Element)), "element()"), Occurrence.One);

    static FunctionLibrary()
    {
        RegisterAccessors();
        RegisterNumbers();
        RegisterStrings();
        RegisterRegex();
        RegisterBooleansAndQNames();
        RegisterNodes();
        RegisterSequences();
        RegisterContextAndErrors();
        RegisterHigherOrder();
        RegisterTemporal();
        RegisterMaps();
        RegisterArrays();
        RegisterJson();
    }

    public static FunctionDefinition? Find(XName3 name, int arity)
    {
        if (s_functions.TryGetValue((name.NamespaceUri, name.LocalName, arity), out FunctionDefinition? definition))
        {
            return definition;
        }

        // Constructor functions as function items (xs:integer#1).
        if (name.NamespaceUri == XsType.XsNamespace && arity == 1 && XsType.Find(name) is { } type &&
            type != XsType.AnyAtomicType && type != XsType.Notation)
        {
            return new FunctionDefinition(name, [AtomOpt], SequenceType.Atomic(type, Occurrence.ZeroOrOne), (args, _) =>
                args[0].Count == 0 ? Sequence.Empty : Casts.Cast((AtomicValue)args[0][0], type));
        }

        if (name.NamespaceUri == StaticContext.FnNamespace && name.LocalName == "concat" && arity >= 2)
        {
            var parameters = new SequenceType[arity];
            for (int i = 0; i < arity; i++)
            {
                parameters[i] = AtomOpt;
            }

            return new FunctionDefinition(name, parameters, Str1, (args, _) =>
            {
                var builder = new StringBuilder();
                foreach (Sequence arg in args)
                {
                    if (arg.Count > 0)
                    {
                        builder.Append(((AtomicValue)arg[0]).Lexical);
                    }
                }

                return new StringValue(builder.ToString());
            });
        }

        return null;
    }

    private static void Register(string ns, string local, SequenceType[] parameters, SequenceType result, FunctionBody body, bool usesFocus = false) =>
        s_functions[(ns, local, parameters.Length)] = new FunctionDefinition(new XName3(ns, local, ns == StaticContext.FnNamespace ? "fn" : ns == StaticContext.MathNamespace ? "math" : ns == StaticContext.MapNamespace ? "map" : ns == StaticContext.ArrayNamespace ? "array" : string.Empty), parameters, result, body, usesFocus);

    private static void Fn(string local, SequenceType[] parameters, SequenceType result, FunctionBody body, bool usesFocus = false) =>
        Register(StaticContext.FnNamespace, local, parameters, result, body, usesFocus);

    // ------------------------------------------------------------------ argument helpers

    internal static string Str(Sequence value) => value.Count == 0 ? string.Empty : ((AtomicValue)value[0]).Lexical;

    internal static string? OptStr(Sequence value) => value.Count == 0 ? null : ((AtomicValue)value[0]).Lexical;

    internal static double Dbl(Sequence value) => Operations.ToDouble((AtomicValue)value[0]);

    /// <summary>An xs:integer argument; values outside long's range are clamped (positions then fail their bounds checks).</summary>
    internal static long Int(Sequence value)
    {
        decimal d = ((DecimalValue)value[0]).Value;
        return d > long.MaxValue ? long.MaxValue : d < long.MinValue ? long.MinValue : (long)d;
    }

    internal static bool Bool(Sequence value) => ((BooleanValue)value[0]).Value;

    internal static XPathNode? OptNode(Sequence value) => value.Count == 0 ? null : ((NodeItem)value[0]).Node;

    internal static Sequence S(string value) => new StringValue(value);

    internal static Sequence B(bool value) => BooleanValue.Of(value);

    internal static Sequence I(long value) => DecimalValue.Integer(value);

    internal static void CheckCollation(Sequence collation)
    {
        string uri = Str(collation);
        if (uri != CodepointCollation)
        {
            throw XPath3Errors.Error("FOCH0002", $"the collation '{uri}' is not supported (only the Unicode code point collation is)");
        }
    }

    /// <summary>The node argument, or the context node when the function has no argument.</summary>
    internal static XPathNode? NodeOrContext(Sequence[] args, DynamicContext context, string function) =>
        args.Length == 0 ? context.RequireContextNode(function) : OptNode(args[0]);

    // ------------------------------------------------------------------ accessors (section 2)

    private static void RegisterAccessors()
    {
        Fn("string", [], Str1, (_, c) => S(Values.StringOf(c.RequireContextItem("string()"), c.Model)), usesFocus: true);
        Fn("string", [ItemOpt], Str1, (a, c) => S(a[0].Count == 0 ? string.Empty : Values.StringOf(a[0][0], c.Model)));
        Fn("data", [], AtomAny, (_, c) => Values.Atomize(c.RequireContextItem("data()"), c.Model), usesFocus: true);
        Fn("data", [Any], AtomAny, (a, c) => Values.Atomize(a[0], c.Model));
        Fn("node-name", [], QNameOpt, (a, c) => NodeName(c.RequireContextNode("node-name()"), c.Model), usesFocus: true);
        Fn("node-name", [NodeOpt], QNameOpt, (a, c) => OptNode(a[0]) is { } n ? NodeName(n, c.Model) : Sequence.Empty);
        Fn("nilled", [NodeOpt], SequenceType.Atomic(XsType.Boolean, Occurrence.ZeroOrOne), (a, _) => OptNode(a[0]) is { Type: XPathNodeType.Element } ? BooleanValue.False : Sequence.Empty);
        Fn("base-uri", [], SequenceType.Atomic(XsType.AnyURI, Occurrence.ZeroOrOne), (_, _) => Sequence.Empty, usesFocus: true);
        Fn("base-uri", [NodeOpt], SequenceType.Atomic(XsType.AnyURI, Occurrence.ZeroOrOne), (_, _) => Sequence.Empty);
        Fn("document-uri", [NodeOpt], SequenceType.Atomic(XsType.AnyURI, Occurrence.ZeroOrOne), (_, _) => Sequence.Empty);
    }

    private static Sequence NodeName(XPathNode node, XPathModel model)
    {
        if (node.Type is not (XPathNodeType.Element or XPathNodeType.Attribute or XPathNodeType.ProcessingInstruction))
        {
            return Sequence.Empty;
        }

        string name = model.GetName(node);
        int colon = name.IndexOf(':');
        string prefix = node.Type == XPathNodeType.ProcessingInstruction || colon < 0 ? string.Empty : name.Substring(0, colon);
        return new QNameValue(new XName3(model.GetNamespaceUri(node), model.GetLocalName(node), prefix));
    }

    // ------------------------------------------------------------------ numbers (section 4)

    private static void RegisterNumbers()
    {
        Fn("number", [], Dbl1, (_, c) => ToNumber(c.RequireContextItem("number()"), c.Model), usesFocus: true);
        Fn("number", [AtomOpt], Dbl1, (a, c) => a[0].Count == 0 ? DoubleValue.NaN : ToNumber(a[0][0], c.Model));
        Fn("abs", [NumOpt], NumOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : Unary((AtomicValue)a[0][0], Math.Abs, Math.Abs));
        Fn("ceiling", [NumOpt], NumOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : Unary((AtomicValue)a[0][0], Math.Ceiling, Math.Ceiling));
        Fn("floor", [NumOpt], NumOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : Unary((AtomicValue)a[0][0], Math.Floor, Math.Floor));
        Fn("round", [NumOpt], NumOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : Round((AtomicValue)a[0][0], 0, halfToEven: false));
        Fn("round", [NumOpt, Int1], NumOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : Round((AtomicValue)a[0][0], Int(a[1]), halfToEven: false));
        Fn("round-half-to-even", [NumOpt], NumOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : Round((AtomicValue)a[0][0], 0, halfToEven: true));
        Fn("round-half-to-even", [NumOpt, Int1], NumOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : Round((AtomicValue)a[0][0], Int(a[1]), halfToEven: true));

        string m = StaticContext.MathNamespace;
        Register(m, "pi", [], Dbl1, (_, _) => DoubleValue.Double(Math.PI));
        void Math1(string name, Func<double, double> f) =>
            Register(m, name, [DblOpt], DblOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : DoubleValue.Double(f(Dbl(a[0]))));
        Math1("exp", Math.Exp);
        Math1("exp10", x => Math.Pow(10, x));
        Math1("log", Math.Log);
        Math1("log10", Math.Log10);
        Math1("sqrt", Math.Sqrt);
        Math1("sin", Math.Sin);
        Math1("cos", Math.Cos);
        Math1("tan", Math.Tan);
        Math1("asin", Math.Asin);
        Math1("acos", Math.Acos);
        Math1("atan", Math.Atan);
        Register(m, "pow", [DblOpt, SequenceType.Atomic(XsType.Double)], DblOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : DoubleValue.Double(Pow(Dbl(a[0]), Dbl(a[1]))));
        Register(m, "atan2", [Dbl1, Dbl1], Dbl1, (a, _) => DoubleValue.Double(Math.Atan2(Dbl(a[0]), Dbl(a[1]))));
    }

    /// <summary>math:pow follows IEEE pow, except pow(-1, ±INF) and pow(1, NaN) are 1.</summary>
    private static double Pow(double x, double y) => (x == 1 || (x == -1 && double.IsInfinity(y))) ? 1 : Math.Pow(x, y);

    private static Sequence ToNumber(Item item, XPathModel model)
    {
        AtomicValue value = item switch
        {
            AtomicValue atomic => atomic,
            NodeItem node => Values.TypedValue(node.Node, model),
            _ => throw XPath3Errors.Type("number() of a function item"),
        };

        if (value.IsNumeric)
        {
            return DoubleValue.Double(Operations.ToDouble(value));
        }

        if (value is BooleanValue b)
        {
            return DoubleValue.Double(b.Value ? 1 : 0);
        }

        return Casts.TryParseDouble(Casts.Collapse(value.Lexical), out double d) ? DoubleValue.Double(d) : DoubleValue.NaN;
    }

    private static AtomicValue Unary(AtomicValue value, Func<decimal, decimal> onDecimal, Func<double, double> onDouble) => value switch
    {
        DecimalValue d => d.IsInteger ? DecimalValue.Integer(onDecimal(d.Value)) : DecimalValue.Decimal(onDecimal(d.Value)),
        DoubleValue d => new DoubleValue(onDouble(d.Value), d.Type),
        _ => throw XPath3Errors.Type("a number is required"),
    };

    /// <summary>fn:round (half up, towards +INF) and fn:round-half-to-even, with a precision (digits after the point; negative rounds to tens...).</summary>
    private static AtomicValue Round(AtomicValue value, long precision, bool halfToEven)
    {
        precision = Math.Max(-28, Math.Min(28, precision));
        if (value is DecimalValue d)
        {
            try
            {
                decimal scale = Pow10(Math.Abs(precision));
                decimal scaled = precision >= 0 ? d.Value * scale : d.Value / scale;
                decimal rounded = halfToEven ? Math.Round(scaled, MidpointRounding.ToEven) : Math.Floor(scaled + 0.5m);
                decimal result = precision >= 0 ? rounded / scale : rounded * scale;
                return d.IsInteger ? DecimalValue.Integer(result) : DecimalValue.Decimal(result);
            }
            catch (OverflowException)
            {
                // Scaling overflowed: the value has fewer than 'precision' fractional digits, so rounding changes nothing.
                return value;
            }
        }

        var dv = (DoubleValue)value;
        double x = dv.Value;
        if (double.IsNaN(x) || double.IsInfinity(x) || x == 0)
        {
            return dv;
        }

        double factor = Math.Pow(10, precision);
        double s = x * factor;
        double r = halfToEven ? Math.Round(s, MidpointRounding.ToEven) : Math.Floor(s + 0.5);

        double resultDouble = r / factor;
        if (resultDouble == 0 && x < 0)
        {
            resultDouble = -0.0;
        }

        return new DoubleValue(resultDouble, dv.Type);
    }

    private static decimal Pow10(long n)
    {
        decimal result = 1;
        for (long i = 0; i < n; i++)
        {
            result *= 10;
        }

        return result;
    }

    // ------------------------------------------------------------------ strings (section 5)

    private static void RegisterStrings()
    {
        Fn("codepoints-to-string", [IntAny], Str1, (a, _) =>
        {
            var builder = new StringBuilder();
            foreach (Item item in a[0])
            {
                long cp = (long)((DecimalValue)item).Value;
                if (cp is < 1 or > 0x10FFFF || (cp is >= 0xD800 and <= 0xDFFF) || cp is 0xFFFE or 0xFFFF || (cp < 0x20 && cp is not (0x9 or 0xA or 0xD)))
                {
                    throw XPath3Errors.Error("FOCH0001", $"{cp} is not a valid XML character");
                }

                builder.Append(char.ConvertFromUtf32((int)cp));
            }

            return S(builder.ToString());
        });
        Fn("string-to-codepoints", [StrOpt], IntAny, (a, _) =>
        {
            string s = Str(a[0]);
            var items = new List<Item>(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                int cp = char.ConvertToUtf32(s, i);
                if (cp > 0xFFFF)
                {
                    i++;
                }

                items.Add(DecimalValue.Integer(cp));
            }

            return Sequence.From(items);
        });
        Fn("compare", [StrOpt, StrOpt], IntOpt, (a, _) => Compare(a[0], a[1]));
        Fn("compare", [StrOpt, StrOpt, Str1], IntOpt, (a, _) =>
        {
            CheckCollation(a[2]);
            return Compare(a[0], a[1]);
        });
        Fn("codepoint-equal", [StrOpt, StrOpt], SequenceType.Atomic(XsType.Boolean, Occurrence.ZeroOrOne), (a, _) =>
            a[0].Count == 0 || a[1].Count == 0 ? Sequence.Empty : B(Str(a[0]) == Str(a[1])));
        Fn("string-join", [AtomAny], Str1, (a, _) => S(Join(a[0], string.Empty)));
        Fn("string-join", [AtomAny, Str1], Str1, (a, _) => S(Join(a[0], Str(a[1]))));
        Fn("substring", [StrOpt, Dbl1], Str1, (a, _) => S(Substring(Str(a[0]), Dbl(a[1]), double.PositiveInfinity)));
        Fn("substring", [StrOpt, Dbl1, Dbl1], Str1, (a, _) => S(Substring(Str(a[0]), Dbl(a[1]), Dbl(a[2]))));
        Fn("string-length", [], Int1, (_, c) => I(CodepointLength(Values.StringOf(c.RequireContextItem("string-length()"), c.Model))), usesFocus: true);
        Fn("string-length", [StrOpt], Int1, (a, _) => I(CodepointLength(Str(a[0]))));
        Fn("normalize-space", [], Str1, (_, c) => S(Casts.Collapse(Values.StringOf(c.RequireContextItem("normalize-space()"), c.Model))), usesFocus: true);
        Fn("normalize-space", [StrOpt], Str1, (a, _) => S(Casts.Collapse(Str(a[0]))));
        Fn("normalize-unicode", [StrOpt], Str1, (a, _) => S(Str(a[0]).Normalize(NormalizationForm.FormC)));
        Fn("normalize-unicode", [StrOpt, Str1], Str1, (a, _) => S(NormalizeUnicode(Str(a[0]), Str(a[1]))));
        Fn("upper-case", [StrOpt], Str1, (a, _) => S(Str(a[0]).ToUpperInvariant()));
        Fn("lower-case", [StrOpt], Str1, (a, _) => S(Str(a[0]).ToLowerInvariant()));
        Fn("translate", [StrOpt, Str1, Str1], Str1, (a, _) => S(Translate(Str(a[0]), Str(a[1]), Str(a[2]))));
        foreach (int arity in new[] { 2, 3 })
        {
            SequenceType[] parameters = arity == 2 ? [StrOpt, StrOpt] : [StrOpt, StrOpt, Str1];
            Fn("contains", parameters, Bool1, (a, _) => { Collation(a); return B(Str(a[0]).IndexOf(Str(a[1]), StringComparison.Ordinal) >= 0); });
            Fn("starts-with", parameters, Bool1, (a, _) => { Collation(a); return B(Str(a[0]).StartsWith(Str(a[1]), StringComparison.Ordinal)); });
            Fn("ends-with", parameters, Bool1, (a, _) => { Collation(a); return B(Str(a[0]).EndsWith(Str(a[1]), StringComparison.Ordinal)); });
            Fn("substring-before", parameters, Str1, (a, _) =>
            {
                Collation(a);
                string s = Str(a[0]);
                int index = s.IndexOf(Str(a[1]), StringComparison.Ordinal);
                return S(index < 0 ? string.Empty : s.Substring(0, index));
            });
            Fn("substring-after", parameters, Str1, (a, _) =>
            {
                Collation(a);
                string s = Str(a[0]);
                string search = Str(a[1]);
                int index = s.IndexOf(search, StringComparison.Ordinal);
                return S(index < 0 ? string.Empty : s.Substring(index + search.Length));
            });
        }

        Fn("contains-token", [StrAny, Str1], Bool1, (a, _) => B(ContainsToken(a[0], Str(a[1]))));
        Fn("contains-token", [StrAny, Str1, Str1], Bool1, (a, _) =>
        {
            CheckCollation(a[2]);
            return B(ContainsToken(a[0], Str(a[1])));
        });
        Fn("encode-for-uri", [StrOpt], Str1, (a, _) => S(EscapeUri(Str(a[0]), c => IsUnreserved(c))));
        Fn("iri-to-uri", [StrOpt], Str1, (a, _) => S(EscapeUri(Str(a[0]), c => c > 0x20 && c < 0x7F && c is not ('<' or '>' or '"' or '{' or '}' or '|' or '\\' or '^' or '`'))));
        Fn("escape-html-uri", [StrOpt], Str1, (a, _) => S(EscapeUri(Str(a[0]), c => c >= 0x20 && c < 0x7F)));
    }

    private static void Collation(Sequence[] args)
    {
        if (args.Length == 3)
        {
            CheckCollation(args[2]);
        }
    }

    private static Sequence Compare(Sequence a, Sequence b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return Sequence.Empty;
        }

        return I(Math.Sign(string.CompareOrdinal(Operations.CodepointKey(Str(a)), Operations.CodepointKey(Str(b)))));
    }

    private static string Join(Sequence values, string separator)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < values.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(separator);
            }

            builder.Append(((AtomicValue)values[i]).Lexical);
        }

        return builder.ToString();
    }

    internal static int CodepointLength(string s)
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

    /// <summary>fn:substring: the characters at positions p with round(start) &lt;= p &lt; round(start) + round(length).</summary>
    private static string Substring(string s, double start, double length)
    {
        double first = RoundHalfUp(start);
        double end = first + RoundHalfUp(length);
        if (double.IsNaN(first) || double.IsNaN(end))
        {
            return string.Empty;
        }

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

    private static double RoundHalfUp(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return value;
        }

        double floor = Math.Floor(value);
        return value - floor >= 0.5 ? floor + 1 : floor;
    }

    private static string NormalizeUnicode(string s, string form)
    {
        form = form.Trim().ToUpperInvariant();
        return form switch
        {
            "" => s,
            "NFC" => s.Normalize(NormalizationForm.FormC),
            "NFD" => s.Normalize(NormalizationForm.FormD),
            "NFKC" => s.Normalize(NormalizationForm.FormKC),
            "NFKD" => s.Normalize(NormalizationForm.FormKD),
            _ => throw XPath3Errors.Error("FOCH0003", $"the normalization form '{form}' is not supported"),
        };
    }

    private static string Translate(string s, string from, string to)
    {
        int[] source = Codepoints(from);
        int[] target = Codepoints(to);
        var builder = new StringBuilder(s.Length);
        foreach (int cp in Codepoints(s))
        {
            int index = Array.IndexOf(source, cp);
            if (index < 0)
            {
                builder.Append(char.ConvertFromUtf32(cp));
            }
            else if (index < target.Length)
            {
                builder.Append(char.ConvertFromUtf32(target[index]));
            }
        }

        return builder.ToString();
    }

    internal static int[] Codepoints(string s)
    {
        var list = new List<int>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            int cp = char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i];
            if (cp > 0xFFFF)
            {
                i++;
            }

            list.Add(cp);
        }

        return list.ToArray();
    }

    private static bool ContainsToken(Sequence values, string token)
    {
        token = token.Trim(' ', '\t', '\r', '\n');
        if (token.Length == 0)
        {
            return false;
        }

        foreach (Item item in values)
        {
            foreach (string part in ((AtomicValue)item).Lexical.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == token)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsUnreserved(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_' or '.' or '~';

    private static string EscapeUri(string s, Func<char, bool> keep)
    {
        var builder = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (keep(c))
            {
                builder.Append(c);
                continue;
            }

            int length = char.IsHighSurrogate(c) && i + 1 < s.Length ? 2 : 1;
            foreach (byte b in Encoding.UTF8.GetBytes(s.Substring(i, length)))
            {
                builder.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }

            i += length - 1;
        }

        return builder.ToString();
    }

    // ------------------------------------------------------------------ booleans and QNames (sections 7 and 10)

    private static void RegisterBooleansAndQNames()
    {
        Fn("true", [], Bool1, (_, _) => BooleanValue.True);
        Fn("false", [], Bool1, (_, _) => BooleanValue.False);
        Fn("boolean", [Any], Bool1, (a, _) => B(Values.EffectiveBoolean(a[0])));
        Fn("not", [Any], Bool1, (a, _) => B(!Values.EffectiveBoolean(a[0])));

        Fn("QName", [StrOpt, Str1], SequenceType.Atomic(XsType.QName), (a, _) =>
        {
            string uri = Str(a[0]);
            string qname = Str(a[1]);
            int colon = qname.IndexOf(':');
            string prefix = colon < 0 ? string.Empty : qname.Substring(0, colon);
            string local = colon < 0 ? qname : qname.Substring(colon + 1);
            if (!Names.IsNCName(local) || (colon >= 0 && !Names.IsNCName(prefix)))
            {
                throw XPath3Errors.Error("FOCA0002", $"'{qname}' is not a valid QName");
            }

            if (uri.Length == 0 && prefix.Length > 0)
            {
                throw XPath3Errors.Error("FOCA0002", "a QName with a prefix needs a namespace");
            }

            return new QNameValue(new XName3(uri, local, prefix));
        });
        Fn("prefix-from-QName", [QNameOpt], SequenceType.Atomic(XsType.NCName, Occurrence.ZeroOrOne), (a, _) =>
            a[0].Count == 0 || ((QNameValue)a[0][0]).Name.Prefix.Length == 0 ? Sequence.Empty : new StringValue(((QNameValue)a[0][0]).Name.Prefix, XsType.NCName));
        Fn("local-name-from-QName", [QNameOpt], SequenceType.Atomic(XsType.NCName, Occurrence.ZeroOrOne), (a, _) =>
            a[0].Count == 0 ? Sequence.Empty : new StringValue(((QNameValue)a[0][0]).Name.LocalName, XsType.NCName));
        Fn("namespace-uri-from-QName", [QNameOpt], SequenceType.Atomic(XsType.AnyURI, Occurrence.ZeroOrOne), (a, _) =>
            a[0].Count == 0 ? Sequence.Empty : new StringValue(((QNameValue)a[0][0]).Name.NamespaceUri, XsType.AnyURI));
        Fn("resolve-QName", [StrOpt, Element1], QNameOpt, (a, c) =>
        {
            if (a[0].Count == 0)
            {
                return Sequence.Empty;
            }

            Dictionary<string, string> scope = InScopeNamespaces(((NodeItem)a[1][0]).Node, c.Model);
            return Casts.FromString(Str(a[0]), XsType.QName, prefix => scope.TryGetValue(prefix, out string? uri) ? uri : prefix.Length == 0 ? string.Empty : null);
        });
        Fn("namespace-uri-for-prefix", [StrOpt, Element1], SequenceType.Atomic(XsType.AnyURI, Occurrence.ZeroOrOne), (a, c) =>
            InScopeNamespaces(((NodeItem)a[1][0]).Node, c.Model).TryGetValue(Str(a[0]), out string? uri) && uri.Length > 0
                ? new StringValue(uri, XsType.AnyURI)
                : Sequence.Empty);
        Fn("in-scope-prefixes", [Element1], StrAny, (a, c) =>
        {
            var prefixes = new List<Item>();
            foreach (KeyValuePair<string, string> pair in InScopeNamespaces(((NodeItem)a[0][0]).Node, c.Model))
            {
                if (pair.Value.Length > 0 || pair.Key == "xml")
                {
                    prefixes.Add(new StringValue(pair.Key));
                }
            }

            return Sequence.From(prefixes);
        });
    }

    /// <summary>The namespaces in scope of an element: its declarations and its ancestors', nearest first, plus xml.</summary>
    internal static Dictionary<string, string> InScopeNamespaces(XPathNode element, XPathModel model)
    {
        var scope = new Dictionary<string, string>(StringComparer.Ordinal) { ["xml"] = XmlConstants.XmlNamespace };
        var declarations = new List<KeyValuePair<string, string>>();
        for (XPathNode current = element; ; )
        {
            declarations.Clear();
            model.AddNamespaceDeclarations(current, declarations);
            foreach (KeyValuePair<string, string> declaration in declarations)
            {
                if (!scope.ContainsKey(declaration.Key))
                {
                    scope[declaration.Key] = declaration.Value;
                }
            }

            if (!model.TryGetParent(current, out current) || current.Type != XPathNodeType.Element)
            {
                break;
            }
        }

        // The element's own name may use a namespace without a declaration (built in code): it is in scope too.
        string name = model.GetName(element);
        int colon = name.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : name.Substring(0, colon);
        if (!scope.ContainsKey(prefix))
        {
            scope[prefix] = model.GetNamespaceUri(element);
        }

        return scope;
    }
}
