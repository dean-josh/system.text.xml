using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>What a host adds to the static context: variables and functions it provides (XSLT, the public API).</summary>
internal interface IXPath3Host
{
    /// <summary>An expression for an external variable (null when the host has none of that name).</summary>
    Expr? Variable(XName3 name);

    /// <summary>A function the host provides (null when it has none of that name and arity).</summary>
    FunctionDefinition? Function(XName3 name, int arity);
}

/// <summary>The static context (XPath 3.1 section 2.1.1) as the parser needs it.</summary>
internal sealed class StaticContext
{
    public const string FnNamespace = "http://www.w3.org/2005/xpath-functions";
    public const string MathNamespace = "http://www.w3.org/2005/xpath-functions/math";
    public const string MapNamespace = "http://www.w3.org/2005/xpath-functions/map";
    public const string ArrayNamespace = "http://www.w3.org/2005/xpath-functions/array";
    public const string ErrNamespace = "http://www.w3.org/2005/xqt-errors";

    public StaticContext(IReadOnlyDictionary<string, string>? namespaces, IXPath3Host? host = null)
    {
        Namespaces = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["xml"] = XmlConstants.XmlNamespace,
            ["xs"] = XsType.XsNamespace,
            ["xsi"] = "http://www.w3.org/2001/XMLSchema-instance",
            ["fn"] = FnNamespace,
            ["math"] = MathNamespace,
            ["map"] = MapNamespace,
            ["array"] = ArrayNamespace,
            ["err"] = ErrNamespace,
        };

        if (namespaces is not null)
        {
            foreach (KeyValuePair<string, string> pair in namespaces)
            {
                if (pair.Key.Length == 0)
                {
                    DefaultElementNamespace = pair.Value;
                }
                else
                {
                    Namespaces[pair.Key] = pair.Value;
                }
            }
        }

        Host = host;
    }

    public Dictionary<string, string> Namespaces { get; }

    /// <summary>The namespace of unprefixed element and type names (XPath 2.0+; "" by default).</summary>
    public string DefaultElementNamespace { get; set; } = string.Empty;

    public IXPath3Host? Host { get; }

    public string? ResolvePrefix(string prefix) => Namespaces.TryGetValue(prefix, out string? uri) ? uri : null;
}

/// <summary>
/// Variables in scope while parsing: each function body (the expression itself, or an inline function) has a frame;
/// variables are slots in it. An inline function that uses an outer variable captures its value when it is created.
/// </summary>
internal sealed class Scope
{
    private readonly List<(XName3 Name, int Slot)> _variables = new();

    public Scope(Scope? outer) => Outer = outer;

    public Scope? Outer { get; }

    public int FrameSize { get; private set; }

    /// <summary>For an inline function's scope: (the outer reference, the slot it is copied to).</summary>
    public List<(Expr Source, int Slot)> Captures { get; } = new();

    public int Count => _variables.Count;

    public int Declare(XName3 name)
    {
        int slot = FrameSize++;
        _variables.Add((name, slot));
        return slot;
    }

    public void Restore(int count) => _variables.RemoveRange(count, _variables.Count - count);

    /// <summary>
    /// For a host variable referred to in an inline function: the slot it is copied to when the outermost enclosing
    /// function item is made (passed down to nested functions), or -1 outside inline functions.
    /// </summary>
    public int CaptureHost(XName3 name, Expr host)
    {
        if (Outer is null)
        {
            return -1;
        }

        int outerSlot = Outer.CaptureHost(name, host);
        int slot = Declare(name);
        Captures.Add((outerSlot < 0 ? host : new VariableRef(name, outerSlot), slot));
        return slot;
    }

    public bool TryResolve(XName3 name, out int slot)
    {
        for (int i = _variables.Count - 1; i >= 0; i--)
        {
            if (_variables[i].Name.Equals(name))
            {
                slot = _variables[i].Slot;
                return true;
            }
        }

        if (Outer is not null && Outer.TryResolve(name, out int outerSlot))
        {
            // Captured: copied into this frame when the function is created.
            slot = Declare(name);
            Captures.Add((new VariableRef(name, outerSlot), slot));
            return true;
        }

        slot = -1;
        return false;
    }
}

/// <summary>What one evaluation shares: the tree model, the external values, the clock, the host.</summary>
internal sealed class Environment3(XPathModel model)
{
    public XPathModel Model => model;

    /// <summary>The current dateTime (fixed for the evaluation, as XPath requires).</summary>
    public DateTimeOffset Now { get; } = DateTimeOffset.Now;

    /// <summary>The values of external variables by name.</summary>
    public Dictionary<XName3, Sequence> ExternalVariables { get; } = new();

    /// <summary>The host's own state (XSLT: its runtime).</summary>
    public object? HostState { get; set; }

    /// <summary>Named decimal formats for fn:format-number (XSLT's xsl:decimal-format), by the name as written.</summary>
    public Dictionary<string, DecimalFormat> DecimalFormats { get; } = new(StringComparer.Ordinal);

    /// <summary>Messages of fn:trace.</summary>
    public Action<string>? Trace { get; set; }
}

/// <summary>
/// The dynamic context: the focus (context item, position, size), the frame of the function being evaluated, and the
/// environment. The focus is changed in place and restored by the expression that changed it.
/// </summary>
internal sealed class DynamicContext(Environment3 environment, Sequence?[] frame)
{
    public Environment3 Environment => environment;

    public XPathModel Model => environment.Model;

    public Sequence?[] Frame => frame;

    public Item? ContextItem { get; set; }

    public int Position { get; set; }

    public int Size { get; set; }

    public Item RequireContextItem(string what) =>
        ContextItem ?? throw XPath3Errors.Error("XPDY0002", $"{what}: there is no context item");

    public XPathNode RequireContextNode(string what) =>
        RequireContextItem(what) is NodeItem node ? node.Node : throw XPath3Errors.Error("XPTY0020", $"{what}: the context item is not a node");

    /// <summary>A context for a function body: a new frame, no focus.</summary>
    public DynamicContext ForFunction(int frameSize) => new(environment, frameSize == 0 ? Array.Empty<Sequence?>() : new Sequence?[frameSize]);
}

// ---------------------------------------------------------------------- types of sequences

internal enum Occurrence
{
    One,
    ZeroOrOne,
    ZeroOrMore,
    OneOrMore,
}

/// <summary>An item type (section 2.5.5).</summary>
internal abstract class ItemType
{
    public static readonly ItemType AnyItem = new AnyItemType();

    public abstract bool Matches(Item item, XPathModel model);

    private sealed class AnyItemType : ItemType
    {
        public override bool Matches(Item item, XPathModel model) => true;

        public override string ToString() => "item()";
    }
}

internal sealed class AtomicItemType(XsType type) : ItemType
{
    public XsType Type => type;

    public override bool Matches(Item item, XPathModel model) => item is AtomicValue atomic && atomic.Type.DerivesFrom(type);

    public override string ToString() => type.ToString();
}

/// <summary>A kind test: node(), element(name), attribute(), text(), document-node()...</summary>
internal sealed class NodeItemType(NodeMatcher test, string text) : ItemType
{
    public NodeMatcher Test => test;

    public override bool Matches(Item item, XPathModel model) => item is NodeItem node && test.Matches(node.Node, model);

    public override string ToString() => text;
}

/// <summary>function(*), or a typed function test (matched by arity).</summary>
internal sealed class FunctionItemType(int? arity) : ItemType
{
    public override bool Matches(Item item, XPathModel model) => item is FunctionItem function && (arity is null || function.Arity == arity);

    public override string ToString() => "function(*)";
}

internal sealed class MapItemType : ItemType
{
    public override bool Matches(Item item, XPathModel model) => item is MapItem;

    public override string ToString() => "map(*)";
}

internal sealed class ArrayItemType : ItemType
{
    public override bool Matches(Item item, XPathModel model) => item is ArrayItem;

    public override string ToString() => "array(*)";
}

/// <summary>A sequence type: empty-sequence(), or an item type with an occurrence indicator.</summary>
internal sealed class SequenceType(ItemType? itemType, Occurrence occurrence)
{
    public static readonly SequenceType AnySequence = new(ItemType.AnyItem, Occurrence.ZeroOrMore);
    public static readonly SequenceType EmptySequence = new(null, Occurrence.ZeroOrOne);

    /// <summary>The item type (null for empty-sequence()).</summary>
    public ItemType? ItemType => itemType;

    public Occurrence Occurrence => occurrence;

    public static SequenceType Atomic(XsType type, Occurrence occurrence = Occurrence.One) => new(new AtomicItemType(type), occurrence);

    public bool Matches(Sequence value, XPathModel model)
    {
        if (itemType is null)
        {
            return value.Count == 0;
        }

        if (!CardinalityMatches(value.Count))
        {
            return false;
        }

        foreach (Item item in value)
        {
            if (!itemType.Matches(item, model))
            {
                return false;
            }
        }

        return true;
    }

    public bool CardinalityMatches(int count) => occurrence switch
    {
        Occurrence.One => count == 1,
        Occurrence.ZeroOrOne => count <= 1,
        Occurrence.OneOrMore => count >= 1,
        _ => true,
    };

    public override string ToString() => itemType is null
        ? "empty-sequence()"
        : itemType + occurrence switch { Occurrence.ZeroOrOne => "?", Occurrence.ZeroOrMore => "*", Occurrence.OneOrMore => "+", _ => string.Empty };
}

/// <summary>Atomization, effective boolean values and the function conversion rules.</summary>
internal static class Values
{
    public static Sequence Atomize(Sequence value, XPathModel model)
    {
        if (value.Count == 1 && value[0] is AtomicValue)
        {
            return value;
        }

        var result = new List<Item>(value.Count);
        foreach (Item item in value)
        {
            AtomizeItem(item, model, result);
        }

        return Sequence.From(result);
    }

    public static void AtomizeItem(Item item, XPathModel model, List<Item> result)
    {
        switch (item)
        {
            case AtomicValue atomic:
                result.Add(atomic);
                break;
            case NodeItem node:
                result.Add(TypedValue(node.Node, model));
                break;
            case ArrayItem array:
                foreach (Sequence member in array.Members)
                {
                    foreach (Item inner in member)
                    {
                        AtomizeItem(inner, model, result);
                    }
                }

                break;
            default:
                throw XPath3Errors.Error("FOTY0013", "a function item cannot be atomized");
        }
    }

    /// <summary>A node's typed value: without a schema, xs:untypedAtomic (xs:string for comments and PIs).</summary>
    public static AtomicValue TypedValue(XPathNode node, XPathModel model)
    {
        string text = model.GetStringValue(node);
        return node.Type is XPathNodeType.Comment or XPathNodeType.ProcessingInstruction ? new StringValue(text) : StringValue.Untyped(text);
    }

    public static AtomicValue? AtomizeOptional(Sequence value, XPathModel model, string what)
    {
        Sequence atomized = Atomize(value, model);
        return (AtomicValue?)atomized.ZeroOrOne(what);
    }

    /// <summary>The effective boolean value (section 2.4.3).</summary>
    public static bool EffectiveBoolean(Sequence value)
    {
        if (value.Count == 0)
        {
            return false;
        }

        Item first = value[0];
        if (first is NodeItem)
        {
            return true;
        }

        if (value.Count > 1)
        {
            throw XPath3Errors.Error("FORG0006", "the effective boolean value of a sequence of more than one atomic value is not defined");
        }

        return first switch
        {
            BooleanValue b => b.Value,
            StringValue s => s.Value.Length > 0,
            DecimalValue d => d.Value != 0,
            DoubleValue d => d.Value != 0 && !double.IsNaN(d.Value),
            _ => throw XPath3Errors.Error("FORG0006", $"a value of type {(first is AtomicValue a ? a.Type.ToString() : "function")} has no effective boolean value"),
        };
    }

    /// <summary>The string value of an item (fn:string).</summary>
    public static string StringOf(Item item, XPathModel model) => item switch
    {
        AtomicValue atomic => atomic.Lexical,
        NodeItem node => model.GetStringValue(node.Node),
        _ => throw XPath3Errors.Error("FOTY0014", "a function item has no string value"),
    };

    /// <summary>The function conversion rules (section 3.1.5.2) for an argument or a declared type.</summary>
    public static Sequence Coerce(Sequence value, SequenceType type, XPathModel model, string what)
    {
        if (ReferenceEquals(type, SequenceType.AnySequence))
        {
            return value;
        }

        if (type.ItemType is AtomicItemType atomic)
        {
            Sequence atomized = Atomize(value, model);
            var converted = new List<Item>(atomized.Count);
            foreach (Item item in atomized)
            {
                converted.Add(Convert((AtomicValue)item, atomic.Type, what));
            }

            value = Sequence.From(converted);
        }
        else if (type.ItemType is NumericItemType)
        {
            // Atomize; xs:untypedAtomic becomes xs:double (abs(@price), round(//x)).
            Sequence atomized = Atomize(value, model);
            var converted = new List<Item>(atomized.Count);
            foreach (Item item in atomized)
            {
                converted.Add(item is AtomicValue untyped && untyped.Type == XsType.UntypedAtomic ? Convert(untyped, XsType.Double, what) : item);
            }

            value = Sequence.From(converted);
        }
        else if (type.ItemType is FunctionItemType or MapItemType or ArrayItemType)
        {
            // Maps and arrays are functions; nothing to convert.
        }

        if (!type.CardinalityMatches(value.Count))
        {
            throw XPath3Errors.Type($"{what}: expected {type}, got a sequence of {value.Count} item(s)");
        }

        if (type.ItemType is { } itemType)
        {
            foreach (Item item in value)
            {
                if (!itemType.Matches(item, model))
                {
                    throw XPath3Errors.Type($"{what}: expected {type}, got {Describe(item)}");
                }
            }
        }

        return value;
    }

    /// <summary>untypedAtomic to the expected type, numeric promotion, anyURI to string.</summary>
    private static AtomicValue Convert(AtomicValue value, XsType expected, string what)
    {
        if (value.Type.DerivesFrom(expected) || expected == XsType.AnyAtomicType)
        {
            return value;
        }

        if (value.Type == XsType.UntypedAtomic)
        {
            return Casts.Cast(value, expected == XsType.AnyAtomicType ? XsType.String : expected);
        }

        if (expected == XsType.Double && value.IsNumeric)
        {
            return value is DoubleValue d ? new DoubleValue(d.Value, XsType.Double) : new DoubleValue((double)((DecimalValue)value).Value, XsType.Double);
        }

        if (expected == XsType.Float && value is DecimalValue dec)
        {
            return new DoubleValue((double)dec.Value, XsType.Float);
        }

        if (expected == XsType.String && value.Type == XsType.AnyURI)
        {
            return new StringValue(value.Lexical);
        }

        return value; // the item type check that follows reports the mismatch
    }

    public static string Describe(Item item) => item switch
    {
        AtomicValue atomic => $"{atomic.Type} '{atomic.Lexical}'",
        NodeItem => "a node",
        MapItem => "a map",
        ArrayItem => "an array",
        _ => "a function",
    };

    public static string? OptionalString(Sequence value, XPathModel model, string what) => AtomizeOptional(value, model, what)?.Lexical;

    /// <summary>A string argument where the empty sequence means "".</summary>
    public static string String(Sequence value, XPathModel model, string what) => OptionalString(value, model, what) ?? string.Empty;

    public static double Double(AtomicValue value) => value switch
    {
        DoubleValue d => d.Value,
        DecimalValue d => (double)d.Value,
        BooleanValue b => b.Value ? 1 : 0,
        _ => Casts.TryParseDouble(Casts.Collapse(value.Lexical), out double parsed) ? parsed : double.NaN,
    };

    public static long Integer(Sequence value, XPathModel model, string what)
    {
        AtomicValue atomic = (AtomicValue)Atomize(value, model).ExactlyOne(what);
        return atomic switch
        {
            DecimalValue d => (long)decimal.Truncate(d.Value),
            DoubleValue d => (long)Math.Truncate(d.Value),
            _ when atomic.Type == XsType.UntypedAtomic => (long)((DecimalValue)Casts.Cast(atomic, XsType.Integer)).Value,
            _ => throw XPath3Errors.Type($"{what}: expected xs:integer, got {Describe(atomic)}"),
        };
    }

    public static string Format(double value) => DoubleValue.FormatDouble(value, false);

    public static IFormatProvider Invariant => CultureInfo.InvariantCulture;
}
