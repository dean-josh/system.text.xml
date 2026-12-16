using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>
/// An XDM sequence (XPath 3.1 data model): ordered items, never nested. An <see cref="Item"/> is itself a sequence of
/// one, so singletons need no list.
/// </summary>
internal abstract class Sequence : IReadOnlyList<Item>
{
    public static readonly Sequence Empty = new ItemList(Array.Empty<Item>());

    public abstract int Count { get; }

    [System.Runtime.CompilerServices.IndexerName("At")] // "Item" would clash with the Item class
    public abstract Item this[int index] { get; }

    public bool IsEmpty => Count == 0;

    public IEnumerator<Item> GetEnumerator()
    {
        for (int i = 0; i < Count; i++)
        {
            yield return this[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public static Sequence From(List<Item> items) => items.Count switch
    {
        0 => Empty,
        1 => items[0],
        _ => new ItemList(items.ToArray()),
    };

    public static Sequence From(Item[] items) => items.Length switch
    {
        0 => Empty,
        1 => items[0],
        _ => new ItemList(items),
    };

    /// <summary>The single item, or null when empty; more than one is an error (XPTY0004).</summary>
    public Item? ZeroOrOne(string what)
    {
        return Count switch
        {
            0 => null,
            1 => this[0],
            _ => throw XPath3Errors.Type($"{what}: a sequence of more than one item is not allowed here"),
        };
    }

    public Item ExactlyOne(string what) => Count == 1 ? this[0] : throw XPath3Errors.Type($"{what}: exactly one item is required, but the sequence has {Count}");
}

/// <summary>A sequence of several items (or none).</summary>
internal sealed class ItemList(Item[] items) : Sequence
{
    public override int Count => items.Length;

    public override Item this[int index] => items[index];
}

/// <summary>An item: a node, an atomic value or a function (maps and arrays are functions).</summary>
internal abstract class Item : Sequence
{
    public sealed override int Count => 1;

    public sealed override Item this[int index] => index == 0 ? this : throw new ArgumentOutOfRangeException(nameof(index));
}

/// <summary>A node of one of the DOMs (through the XPath 1.0 tree models).</summary>
internal sealed class NodeItem(XPathNode node) : Item
{
    public XPathNode Node => node;

    public override bool Equals(object? obj) => obj is NodeItem other && other.Node.Equals(node);

    public override int GetHashCode() => node.GetHashCode();
}

/// <summary>A function item: a named function reference, an inline function, a partial application, a map or an array.</summary>
internal abstract class FunctionItem : Item
{
    public abstract int Arity { get; }

    /// <summary>The name, or null for an anonymous function.</summary>
    public virtual XName3? Name => null;

    public abstract Sequence Invoke(Sequence[] arguments, DynamicContext context);
}

/// <summary>An expanded QName (with the prefix it was written with).</summary>
internal readonly struct XName3 : IEquatable<XName3>
{
    public XName3(string namespaceUri, string localName, string prefix = "")
    {
        NamespaceUri = namespaceUri ?? string.Empty;
        LocalName = localName;
        Prefix = prefix ?? string.Empty;
    }

    public string NamespaceUri { get; }

    public string LocalName { get; }

    public string Prefix { get; }

    public bool Equals(XName3 other) => NamespaceUri == other.NamespaceUri && LocalName == other.LocalName;

    public override bool Equals(object? obj) => obj is XName3 other && Equals(other);

    public override int GetHashCode() => ((NamespaceUri?.GetHashCode() ?? 0) * 397) ^ (LocalName?.GetHashCode() ?? 0);

    /// <summary>The lexical form: prefix:local (or local).</summary>
    public override string ToString() => Prefix.Length == 0 ? LocalName : Prefix + ":" + LocalName;

    /// <summary>Q{uri}local.</summary>
    public string ToEQName() => "Q{" + NamespaceUri + "}" + LocalName;
}

// ---------------------------------------------------------------------- atomic values

/// <summary>An atomic value: its type and its value.</summary>
internal abstract class AtomicValue : Item
{
    protected AtomicValue(XsType type) => Type = type;

    public XsType Type { get; }

    /// <summary>The canonical lexical form (XPath string()).</summary>
    public abstract string Lexical { get; }

    public bool IsNumeric => Type.IsNumeric;

    public override string ToString() => Lexical;
}

/// <summary>xs:string and the types derived from it, xs:untypedAtomic and xs:anyURI.</summary>
internal sealed class StringValue : AtomicValue
{
    public static readonly StringValue EmptyString = new(string.Empty, XsType.String);

    public StringValue(string value, XsType type) : base(type) => Value = value;

    public StringValue(string value) : this(value, XsType.String)
    {
    }

    public string Value { get; }

    public override string Lexical => Value;

    public static StringValue Untyped(string value) => new(value, XsType.UntypedAtomic);
}

internal sealed class BooleanValue : AtomicValue
{
    public static readonly BooleanValue True = new(true);
    public static readonly BooleanValue False = new(false);

    private BooleanValue(bool value) : base(XsType.Boolean) => Value = value;

    public bool Value { get; }

    public static BooleanValue Of(bool value) => value ? True : False;

    public override string Lexical => Value ? "true" : "false";
}

/// <summary>xs:decimal and xs:integer (and the integer types derived from it); integers are within decimal's range.</summary>
internal sealed class DecimalValue : AtomicValue
{
    private static readonly DecimalValue[] s_small = CreateSmall();

    public DecimalValue(decimal value, XsType type) : base(type) => Value = type.IsInteger ? decimal.Truncate(value) : value;

    public decimal Value { get; }

    public bool IsInteger => Type.IsInteger;

    public static DecimalValue Integer(decimal value) =>
        value >= 0 && value < s_small.Length && value == decimal.Truncate(value) ? s_small[(int)value] : new DecimalValue(value, XsType.Integer);

    public static DecimalValue Decimal(decimal value) => new(value, XsType.Decimal);

    private static DecimalValue[] CreateSmall()
    {
        var values = new DecimalValue[256];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = new DecimalValue(i, XsType.Integer);
        }

        return values;
    }

    public override string Lexical
    {
        get
        {
            if (IsInteger)
            {
                return Value.ToString("0", CultureInfo.InvariantCulture);
            }

            // xs:decimal canonical form: no exponent, no trailing zeros, at least one digit before the point.
            string text = Value.ToString(CultureInfo.InvariantCulture);
            if (text.IndexOf('.') >= 0)
            {
                text = text.TrimEnd('0').TrimEnd('.');
            }

            return text == "-0" ? "0" : text;
        }
    }
}

/// <summary>xs:double and xs:float.</summary>
internal sealed class DoubleValue : AtomicValue
{
    public static readonly DoubleValue NaN = new(double.NaN, XsType.Double);
    public static readonly DoubleValue Zero = new(0, XsType.Double);

    public DoubleValue(double value, XsType type) : base(type) => Value = type == XsType.Float ? (float)value : value;

    public double Value { get; }

    public bool IsFloat => Type == XsType.Float;

    public static DoubleValue Double(double value) => double.IsNaN(value) ? NaN : new DoubleValue(value, XsType.Double);

    public override string Lexical => FormatDouble(Value, IsFloat);

    /// <summary>The XPath 3.1 canonical form of xs:double / xs:float (casting to xs:string, section 19.1.2.2).</summary>
    public static string FormatDouble(double value, bool isFloat)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "INF" : "-INF";
        }

        if (value == 0)
        {
            return 1 / value < 0 ? "-0" : "0";
        }

        double magnitude = Math.Abs(value);
        if (magnitude >= 1e-6 && magnitude < 1e6)
        {
            // Decimal notation, shortest round-trip digits.
            string text = isFloat ? ((float)value).ToString("R", CultureInfo.InvariantCulture) : value.ToString("R", CultureInfo.InvariantCulture);
            if (text.IndexOf('E') >= 0)
            {
                text = ToPlain(text);
            }

            if (text.IndexOf('.') >= 0)
            {
                text = text.TrimEnd('0').TrimEnd('.');
            }

            return text;
        }

        // Scientific: mantissa with at least one digit after the point, exponent without '+' or leading zeros.
        return ToScientific(isFloat
            ? ((float)value).ToString("R", CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture));
    }

    /// <summary>Rewrites a round-trip string with E (1.2345E-05) in plain decimal notation, keeping every digit.</summary>
    private static string ToPlain(string roundTrip)
    {
        bool negative = roundTrip.StartsWith("-", StringComparison.Ordinal);
        if (negative)
        {
            roundTrip = roundTrip.Substring(1);
        }

        int e = roundTrip.IndexOfAny(['E', 'e']);
        int exponent = int.Parse(roundTrip.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        string mantissa = roundTrip.Substring(0, e);
        int point = mantissa.IndexOf('.');
        string integer = point < 0 ? mantissa : mantissa.Substring(0, point);
        string all = integer + (point < 0 ? string.Empty : mantissa.Substring(point + 1));
        int position = integer.Length + exponent;
        string plain = position <= 0
            ? "0." + new string('0', -position) + all
            : position >= all.Length
                ? all + new string('0', position - all.Length)
                : all.Substring(0, position) + "." + all.Substring(position);
        if (position > 0)
        {
            plain = plain.TrimStart('0');
            if (plain.Length == 0 || plain[0] == '.')
            {
                plain = "0" + plain;
            }
        }

        return (negative ? "-" : string.Empty) + plain;
    }

    /// <summary>Rewrites a round-trip string (plain or with E) as d.dddE±n in XPath's form.</summary>
    private static string ToScientific(string roundTrip)
    {
        bool negative = roundTrip.StartsWith("-", StringComparison.Ordinal);
        if (negative)
        {
            roundTrip = roundTrip.Substring(1);
        }

        int exponent = 0;
        int e = roundTrip.IndexOfAny(['E', 'e']);
        string digits = roundTrip;
        if (e >= 0)
        {
            exponent = int.Parse(roundTrip.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            digits = roundTrip.Substring(0, e);
        }

        int point = digits.IndexOf('.');
        string integer = point < 0 ? digits : digits.Substring(0, point);
        string fraction = point < 0 ? string.Empty : digits.Substring(point + 1);
        string all = (integer + fraction).TrimStart('0');
        int leadingZeros = (integer + fraction).Length - all.Length;
        exponent += integer.Length - 1 - leadingZeros;
        all = all.TrimEnd('0');
        if (all.Length == 0)
        {
            all = "0";
        }

        string mantissa = all.Substring(0, 1) + "." + (all.Length > 1 ? all.Substring(1) : "0");
        return (negative ? "-" : string.Empty) + mantissa + "E" + exponent.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>xs:QName.</summary>
internal sealed class QNameValue(XName3 name) : AtomicValue(XsType.QName)
{
    public XName3 Name => name;

    public override string Lexical => name.ToString();
}
