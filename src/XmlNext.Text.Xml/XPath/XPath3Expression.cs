using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath3;
using Expr3 = XmlNext.Text.Xml.XPath3.Expr;

namespace XmlNext.Text.Xml.XPath;

/// <summary>How an XPath 3.1 expression is compiled: namespace prefixes and the variables it may use.</summary>
public sealed class XPath3CompileOptions
{
    /// <summary>
    /// Gets the namespace prefixes the expression uses (prefix → URI). The "" key sets the default namespace of element
    /// names. xml, xs, xsi, fn, math, map, array and err are predeclared.
    /// </summary>
    public IDictionary<string, string> Namespaces { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets the names of the variables the expression may use (<c>name</c>, <c>prefix:name</c> with a prefix of
    /// <see cref="Namespaces"/>, or <c>Q{uri}name</c>). Their values are given when it is evaluated.
    /// </summary>
    public ICollection<string> Variables { get; } = new List<string>();

    /// <summary>
    /// Gets the functions the expression may call besides the built-in ones (the counterpart of System.Xml's
    /// <c>IXsltContextFunction</c>). Each is called by its name and number of arguments.
    /// </summary>
    public ICollection<XPath3Function> Functions { get; } = new List<XPath3Function>();
}

/// <summary>
/// A function an XPath 3.1 expression can call (<see cref="XPath3CompileOptions.Functions"/>): a .NET delegate that
/// gets the arguments as sequences and returns a value as variables take them (<see cref="string"/>, numbers,
/// <see cref="bool"/>, dates, nodes, <see cref="XPathSequence"/>, dictionaries as maps, other enumerables as sequences;
/// null is the empty sequence).
/// </summary>
/// <remarks>
/// The name needs a namespace (<c>prefix:name</c> with a prefix of <see cref="XPath3CompileOptions.Namespaces"/>, or
/// <c>Q{uri}name</c>) that is not one of the built-in function namespaces. The delegate may be called from several threads
/// when the expression is evaluated concurrently. An <see cref="XPathException"/> it throws keeps its error code; other
/// exceptions are wrapped in one with code FOER0000.
/// </remarks>
public sealed class XPath3Function
{
    /// <summary>Creates a function of <paramref name="arity"/> arguments.</summary>
    public XPath3Function(string name, int arity, Func<IReadOnlyList<XPathSequence>, object?> body)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(body);
        if (arity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(arity), arity, "The number of arguments cannot be negative.");
        }

        Name = name;
        Arity = arity;
        Body = body;
    }

    /// <summary>Gets the name (<c>prefix:name</c> or <c>Q{uri}name</c>).</summary>
    public string Name { get; }

    /// <summary>Gets the number of arguments.</summary>
    public int Arity { get; }

    /// <summary>Gets the delegate that computes the result.</summary>
    public Func<IReadOnlyList<XPathSequence>, object?> Body { get; }
}

/// <summary>
/// A compiled XPath 3.1 expression (an opt-in companion of the XPath 1.0 <see cref="XPathExpression"/>): sequences of
/// nodes and typed atomic values, for/let/if/some/every, maps and arrays, inline and higher-order functions, regular
/// expressions and the function library. Compile once and reuse: it is immutable and thread-safe.
/// </summary>
/// <remarks>
/// <para>The trees are untyped (no schema): nodes atomize to <c>xs:untypedAtomic</c>. Integers and decimals have
/// .NET's <see cref="decimal"/> range (28 digits). Errors are <see cref="XPathException"/> with
/// <see cref="XPathException.ErrorCode"/> set (XPTY0004, FORG0001...).</para>
/// </remarks>
public sealed class XPath3Expression
{
    private readonly Expr3 _expr;
    private readonly int _frameSize;
    private readonly Dictionary<string, XName3> _variables;

    private XPath3Expression(string expression, Expr3 expr, int frameSize, Dictionary<string, XName3> variables)
    {
        Expression = expression;
        _expr = expr;
        _frameSize = frameSize;
        _variables = variables;
    }

    /// <summary>Gets the source text of the expression.</summary>
    public string Expression { get; }

    /// <summary>Compiles an expression.</summary>
    /// <exception cref="XPathException">The expression is invalid (a syntax error, an unknown function, variable or prefix).</exception>
    public static XPath3Expression Compile(string xpath, XPath3CompileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(xpath);

        var namespaces = new Dictionary<string, string>(StringComparer.Ordinal);
        if (options is not null)
        {
            foreach (KeyValuePair<string, string> pair in options.Namespaces)
            {
                namespaces[pair.Key] = pair.Value;
            }
        }

        var host = new Host();
        var staticContext = new StaticContext(namespaces, host);
        var variables = new Dictionary<string, XName3>(StringComparer.Ordinal);
        if (options is not null)
        {
            foreach (string variable in options.Variables)
            {
                XName3 name = ParseName(variable, staticContext);
                variables[variable] = name;
                host.Variables.Add(name);
            }
        }

        if (options is not null)
        {
            foreach (XPath3Function function in options.Functions)
            {
                ArgumentNullException.ThrowIfNull(function, nameof(options.Functions));
                XName3 name = ParseName(function.Name, staticContext);
                if (name.NamespaceUri.Length == 0 || name.NamespaceUri is StaticContext.FnNamespace or StaticContext.MathNamespace or
                    StaticContext.MapNamespace or StaticContext.ArrayNamespace or XsType.XsNamespace)
                {
                    throw new ArgumentException($"The function '{function.Name}' needs a namespace other than the built-in function namespaces.", nameof(options));
                }

                if (host.Functions.ContainsKey((name, function.Arity)))
                {
                    throw new ArgumentException($"The function '{function.Name}' with {function.Arity} argument(s) is listed twice.", nameof(options));
                }

                host.Functions[(name, function.Arity)] = Define(name, function);
            }
        }

        Expr3 expr = Parser.Parse(xpath, staticContext, out int frameSize);
        return new XPath3Expression(xpath, expr, frameSize, variables);
    }

    private static XName3 ParseName(string text, StaticContext staticContext)
    {
        if (text.StartsWith("Q{", StringComparison.Ordinal) && text.IndexOf('}') is var close and > 0)
        {
            return new XName3(text.Substring(2, close - 2), text.Substring(close + 1));
        }

        int colon = text.IndexOf(':');
        if (colon < 0)
        {
            return new XName3(string.Empty, text);
        }

        string prefix = text.Substring(0, colon);
        return new XName3(staticContext.ResolvePrefix(prefix) ?? throw new ArgumentException($"The prefix '{prefix}' of '{text}' is not declared.", nameof(text)), text.Substring(colon + 1), prefix);
    }

    private static FunctionDefinition Define(XName3 name, XPath3Function function)
    {
        var parameters = new SequenceType[function.Arity];
        for (int i = 0; i < parameters.Length; i++)
        {
            parameters[i] = SequenceType.AnySequence;
        }

        Func<IReadOnlyList<XPathSequence>, object?> body = function.Body;
        string display = function.Name;
        return new FunctionDefinition(name, parameters, SequenceType.AnySequence, (arguments, context) =>
        {
            var values = new XPathSequence[arguments.Length];
            for (int i = 0; i < arguments.Length; i++)
            {
                values[i] = new XPathSequence(arguments[i], context.Model);
            }

            object? result;
            try
            {
                result = body(values);
            }
            catch (XPathException)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new XPathException($"FOER0000: the function {display}#{values.Length} failed: {e.Message}", e) { ErrorCode = "FOER0000" };
            }

            try
            {
                return XPathItem.FromClr(result, context.Model);
            }
            catch (Exception e) when (e is ArgumentException or InvalidCastException)
            {
                throw new XPathException($"XPTY0004: the result of {display}#{values.Length} cannot be an XPath value: {e.Message}", e) { ErrorCode = "XPTY0004" };
            }
        });
    }

    private sealed class Host : IXPath3Host
    {
        public HashSet<XName3> Variables { get; } = new();

        public Dictionary<(XName3 Name, int Arity), FunctionDefinition> Functions { get; } = new();

        public Expr3? Variable(XName3 name) => Variables.Contains(name) ? new ExternalVariableRef(name) : null;

        public FunctionDefinition? Function(XName3 name, int arity) => Functions.TryGetValue((name, arity), out FunctionDefinition? definition) ? definition : null;
    }

    /// <summary>Evaluates with no context item.</summary>
    public XPathSequence Evaluate(IReadOnlyDictionary<string, object?>? variables = null) => Run(null, variables);

    /// <summary>Evaluates with the document node as the context item.</summary>
    public XPathSequence Evaluate(XmlDocument document, IReadOnlyDictionary<string, object?>? variables = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Run(ReadOnlyXPathModel.RootOf(document), variables);
    }

    /// <summary>Evaluates with an element (or other node) of a read-only document as the context item.</summary>
    public XPathSequence Evaluate(XmlElement element, IReadOnlyDictionary<string, object?>? variables = null) =>
        Run(ReadOnlyXPathModel.FromElement(element), variables);

    /// <summary>Evaluates with a mutable node (a document, an element...) as the context item.</summary>
    public XPathSequence Evaluate(XmlNode node, IReadOnlyDictionary<string, object?>? variables = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Run(MutableXPathModel.FromNode(node), variables);
    }

    private XPathSequence Run(XPathNode? contextNode, IReadOnlyDictionary<string, object?>? variables)
    {
        var model = new MultiTreeModel();
        var environment = new Environment3(model);
        if (variables is not null)
        {
            foreach (KeyValuePair<string, object?> pair in variables)
            {
                if (!_variables.TryGetValue(pair.Key, out XName3 name))
                {
                    throw new ArgumentException($"The variable '{pair.Key}' was not declared when the expression was compiled (XPath3CompileOptions.Variables).", nameof(variables));
                }

                environment.ExternalVariables[name] = XPathItem.FromClr(pair.Value, model);
            }
        }

        var context = new DynamicContext(environment, _frameSize == 0 ? Array.Empty<Sequence?>() : new Sequence?[_frameSize]);
        if (contextNode is { } node)
        {
            context.ContextItem = new NodeItem(node);
            context.Position = 1;
            context.Size = 1;
        }

        int? previous = Temporal.EnterEvaluation((int)environment.Now.Offset.TotalMinutes);
        try
        {
            return new XPathSequence(_expr.Evaluate(context), model);
        }
        finally
        {
            Temporal.ExitEvaluation(previous);
        }
    }

    public override string ToString() => Expression;
}

/// <summary>The kind of an item of an XPath 3.1 result.</summary>
public enum XPathItemKind
{
    /// <summary>A node.</summary>
    Node,

    /// <summary>An atomic value (a string, a number, a boolean...).</summary>
    Atomic,

    /// <summary>A map.</summary>
    Map,

    /// <summary>An array.</summary>
    Array,

    /// <summary>A function.</summary>
    Function,
}

/// <summary>The result of an XPath 3.1 expression: a sequence of items.</summary>
public sealed class XPathSequence : IReadOnlyList<XPathItem>
{
    private readonly Sequence _sequence;
    private readonly XPathModel _model;

    internal XPathSequence(Sequence sequence, XPathModel model)
    {
        _sequence = sequence;
        _model = model;
    }

    internal Sequence Sequence => _sequence;

    public int Count => _sequence.Count;

    public XPathItem this[int index] => new(_sequence[index], _model);

    public IEnumerator<XPathItem> GetEnumerator()
    {
        for (int i = 0; i < _sequence.Count; i++)
        {
            yield return this[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>The string values of the items, separated by spaces.</summary>
    public override string ToString()
    {
        var parts = new List<string>(_sequence.Count);
        foreach (XPathItem item in this)
        {
            parts.Add(item.ToString());
        }

        return string.Join(" ", parts);
    }
}

/// <summary>An item of an XPath 3.1 result: a node, an atomic value, a map, an array or a function.</summary>
public sealed class XPathItem
{
    private readonly XPathModel _model;

    internal XPathItem(Item item, XPathModel model)
    {
        Item = item;
        _model = model;
    }

    internal Item Item { get; }

    public XPathItemKind Kind => Item switch
    {
        NodeItem => XPathItemKind.Node,
        AtomicValue => XPathItemKind.Atomic,
        MapItem => XPathItemKind.Map,
        ArrayItem => XPathItemKind.Array,
        _ => XPathItemKind.Function,
    };

    /// <summary>Gets the type: <c>xs:integer</c>, <c>element()</c>, <c>map(*)</c>...</summary>
    public string TypeName => Item switch
    {
        AtomicValue atomic => atomic.Type.ToString(),
        NodeItem node => node.Node.Type switch
        {
            XPathNodeType.Root => "document-node()",
            XPathNodeType.Element => "element()",
            XPathNodeType.Attribute => "attribute()",
            XPathNodeType.Text => "text()",
            XPathNodeType.Comment => "comment()",
            _ => "processing-instruction()",
        },
        MapItem => "map(*)",
        ArrayItem => "array(*)",
        _ => "function(*)",
    };

    /// <summary>
    /// Gets an atomic value as a .NET value: <see cref="string"/>, <see cref="bool"/>, <see cref="long"/> (integers in
    /// its range) or <see cref="decimal"/>, <see cref="double"/> (xs:double and xs:float), <see cref="DateTimeOffset"/>
    /// (xs:dateTime with a timezone), <see cref="DateTime"/> (xs:dateTime without one, xs:date), <see cref="TimeSpan"/>
    /// (xs:time as the time of day, xs:dayTimeDuration), <see cref="byte"/>[] (binary types), a QName as its
    /// <c>Q{uri}local</c> text, and the lexical form of other atomic values (or of values outside the .NET type's range);
    /// null for other items.
    /// </summary>
    public object? Value => Item switch
    {
        BooleanValue b => b.Value,
        DecimalValue d when d.IsInteger && d.Value >= long.MinValue && d.Value <= long.MaxValue => (long)d.Value,
        DecimalValue d => d.Value,
        DoubleValue d => d.Value,
        QNameValue q => q.Name.ToEQName(),
        DateTimeValue t => ToClr(t) ?? t.Lexical,
        DurationValue { IsDayTime: true } d when Math.Abs(d.Seconds) <= (decimal)TimeSpan.MaxValue.TotalSeconds - 1 => TimeSpan.FromTicks((long)(d.Seconds * TimeSpan.TicksPerSecond)),
        BinaryValue b => b.Bytes.Clone(),
        AtomicValue a => a.Lexical,
        _ => null,
    };

    private static object? ToClr(DateTimeValue value)
    {
        long ticks = (long)decimal.Round(value.Second * TimeSpan.TicksPerSecond);
        if (value.Kind == XsType.Time)
        {
            return new TimeSpan(value.Hour, value.Minute, 0) + TimeSpan.FromTicks(ticks);
        }

        if (!value.HasDate || value.Year is < 1 or > 9999)
        {
            return null;
        }

        try
        {
            DateTime local = new DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, DateTimeKind.Unspecified).AddTicks(ticks);
            // Boxed separately: a conditional would convert the DateTime to DateTimeOffset (with the local offset).
            if (value.Kind == XsType.DateTime && value.Timezone is { } tz)
            {
                return new DateTimeOffset(local, TimeSpan.FromMinutes(tz));
            }

            return local;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // past .NET's range after rounding: the lexical form is used
        }
    }

    /// <summary>Gets the string value (fn:string), or the text of a function item's kind for functions.</summary>
    public string StringValue => Item is FunctionItem ? TypeName : Values.StringOf(Item, _model);

    /// <summary>Gets the node's name (prefix:local), or "" for unnamed nodes and other items.</summary>
    public string NodeName => Item is NodeItem node && node.Node.Type is XPathNodeType.Element or XPathNodeType.Attribute or XPathNodeType.ProcessingInstruction
        ? _model.GetName(node.Node)
        : string.Empty;

    /// <summary>A node of a mutable tree (an attribute gives its element, with <paramref name="attributeName"/>).</summary>
    public bool TryGetNode([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out XmlNode? node, out string? attributeName)
    {
        attributeName = null;
        if (Item is NodeItem { Node: { Owner: XmlNode owner } n })
        {
            node = owner;
            if (n.Type == XPathNodeType.Attribute)
            {
                attributeName = _model.GetName(n);
            }

            return true;
        }

        node = null;
        return false;
    }

    /// <summary>An element (or text, comment, processing instruction) of a read-only document.</summary>
    public bool TryGetElement(out XmlElement element)
    {
        if (Item is NodeItem { Node: { Owner: XmlDocument } n } && n.Type is not (XPathNodeType.Attribute or XPathNodeType.Root))
        {
            element = ReadOnlyXPathModel.ToElement(n);
            return true;
        }

        element = default;
        return false;
    }

    /// <summary>An attribute of a read-only document.</summary>
    public bool TryGetAttribute(out XmlAttribute attribute)
    {
        if (Item is NodeItem { Node: { Owner: XmlDocument, Type: XPathNodeType.Attribute } n })
        {
            attribute = ReadOnlyXPathModel.ToAttribute(n);
            return true;
        }

        attribute = default;
        return false;
    }

    /// <summary>A map's entries (keys are atomic items), or null for other items.</summary>
    public IReadOnlyList<KeyValuePair<XPathItem, XPathSequence>>? AsMap()
    {
        if (Item is not MapItem map)
        {
            return null;
        }

        var entries = new List<KeyValuePair<XPathItem, XPathSequence>>(map.EntryCount);
        foreach (var entry in map.Entries)
        {
            entries.Add(new KeyValuePair<XPathItem, XPathSequence>(new XPathItem(entry.Key, _model), new XPathSequence(entry.Value, _model)));
        }

        return entries;
    }

    /// <summary>An array's members, or null for other items.</summary>
    public IReadOnlyList<XPathSequence>? AsArray()
    {
        if (Item is not ArrayItem array)
        {
            return null;
        }

        var members = new List<XPathSequence>(array.Members.Count);
        foreach (Sequence member in array.Members)
        {
            members.Add(new XPathSequence(member, _model));
        }

        return members;
    }

    public override string ToString() => StringValue;

    private static DateTimeValue FromDateTime(DateTime value, int? timezone)
    {
        decimal second = value.Second + (decimal)(value.Ticks % TimeSpan.TicksPerSecond) / TimeSpan.TicksPerSecond;
        return new DateTimeValue(XsType.DateTime, value.Year, value.Month, value.Day, value.Hour, value.Minute, second, timezone);
    }

    /// <summary>A .NET value as an XPath sequence (for variables).</summary>
    internal static Sequence FromClr(object? value, XPathModel model)
    {
        switch (value)
        {
            case null:
                return Sequence.Empty;
            case string s:
                return new StringValue(s);
            case bool b:
                return BooleanValue.Of(b);
            case int or long or short or byte or sbyte or uint or ushort:
                return DecimalValue.Integer(Convert.ToDecimal(value, CultureInfo.InvariantCulture));
            case ulong u:
                return DecimalValue.Integer(u);
            case decimal d:
                return DecimalValue.Decimal(d);
            case double d:
                return DoubleValue.Double(d);
            case float f:
                return new DoubleValue(f, XsType.Float);
            case DateTimeOffset offset:
                return FromDateTime(offset.DateTime, (int)offset.Offset.TotalMinutes);
            case DateTime dateTime:
                return FromDateTime(dateTime, dateTime.Kind switch
                {
                    DateTimeKind.Utc => 0,
                    DateTimeKind.Local => (int)TimeZoneInfo.Local.GetUtcOffset(dateTime).TotalMinutes,
                    _ => null,
                });
            case TimeSpan span:
                return DurationValue.DayTime((decimal)span.Ticks / TimeSpan.TicksPerSecond);
            case byte[] bytes:
                return new BinaryValue((byte[])bytes.Clone(), XsType.Base64Binary);
            case XmlDocument document:
                return new NodeItem(ReadOnlyXPathModel.RootOf(document));
            case XmlElement element:
                return new NodeItem(ReadOnlyXPathModel.FromElement(element));
            case XmlNode node:
                return new NodeItem(MutableXPathModel.FromNode(node));
            case XPathSequence sequence:
                return sequence.Sequence;
            case XPathItem item:
                return item.Item;
            case IDictionary dictionary:
                var entries = new List<(AtomicValue, Sequence)>();
                foreach (DictionaryEntry entry in dictionary)
                {
                    Sequence key = FromClr(entry.Key, model);
                    entries.Add(((AtomicValue)key.ExactlyOne("a map key"), FromClr(entry.Value, model)));
                }

                return MapItem.From(entries, duplicatesAreErrors: false);
            case IEnumerable enumerable:
                var items = new List<Item>();
                foreach (object? element in enumerable)
                {
                    items.AddRange(FromClr(element, model));
                }

                return Sequence.From(items);
            default:
                throw new ArgumentException($"A value of type {value.GetType()} cannot be an XPath variable.", nameof(value));
        }
    }
}
