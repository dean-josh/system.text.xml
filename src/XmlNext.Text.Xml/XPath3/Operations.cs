using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

internal enum ArithmeticOperator
{
    Add,
    Subtract,
    Multiply,
    Divide,
    IntegerDivide,
    Modulo,
}

internal enum ComparisonOperator
{
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

/// <summary>The operators on atomic values (Functions and Operators sections 4, 5 and 6).</summary>
internal static class Operations
{
    /// <summary>The numeric type two operands are promoted to: integer, decimal, float or double.</summary>
    private static int NumericRank(AtomicValue value) => value switch
    {
        DecimalValue d => d.IsInteger ? 0 : 1,
        DoubleValue d => d.IsFloat ? 2 : 3,
        _ => -1,
    };

    public static AtomicValue Arithmetic(ArithmeticOperator op, AtomicValue left, AtomicValue right)
    {
        if (left.Type == XsType.UntypedAtomic)
        {
            left = Casts.Cast(left, XsType.Double);
        }

        if (right.Type == XsType.UntypedAtomic)
        {
            right = Casts.Cast(right, XsType.Double);
        }

        if (left.IsNumeric && right.IsNumeric)
        {
            return Numeric(op, left, right);
        }

        return TemporalArithmetic.Compute(op, left, right)
            ?? throw XPath3Errors.Type($"the operator '{Symbol(op)}' is not defined for {left.Type} and {right.Type}");
    }

    private static string Symbol(ArithmeticOperator op) => op switch
    {
        ArithmeticOperator.Add => "+",
        ArithmeticOperator.Subtract => "-",
        ArithmeticOperator.Multiply => "*",
        ArithmeticOperator.Divide => "div",
        ArithmeticOperator.IntegerDivide => "idiv",
        _ => "mod",
    };

    private static AtomicValue Numeric(ArithmeticOperator op, AtomicValue left, AtomicValue right)
    {
        int rank = Math.Max(NumericRank(left), NumericRank(right));
        if (op == ArithmeticOperator.IntegerDivide)
        {
            return IntegerDivide(left, right, rank);
        }

        if (rank <= 1)
        {
            decimal a = ((DecimalValue)left).Value;
            decimal b = ((DecimalValue)right).Value;
            try
            {
                switch (op)
                {
                    case ArithmeticOperator.Add:
                        return Result(a + b, rank);
                    case ArithmeticOperator.Subtract:
                        return Result(a - b, rank);
                    case ArithmeticOperator.Multiply:
                        return Result(a * b, rank);
                    case ArithmeticOperator.Divide:
                        if (b == 0)
                        {
                            throw XPath3Errors.Error("FOAR0001", "division by zero");
                        }

                        return DecimalValue.Decimal(a / b); // integer div integer is a decimal
                    default:
                        if (b == 0)
                        {
                            throw XPath3Errors.Error("FOAR0001", "modulus by zero");
                        }

                        return Result(a % b, rank);
                }
            }
            catch (OverflowException)
            {
                throw XPath3Errors.Error("FOAR0002", "the result is too large for xs:decimal / xs:integer");
            }
        }

        double x = ToDouble(left);
        double y = ToDouble(right);
        double r = op switch
        {
            ArithmeticOperator.Add => x + y,
            ArithmeticOperator.Subtract => x - y,
            ArithmeticOperator.Multiply => x * y,
            ArithmeticOperator.Divide => x / y,
            _ => x % y, // the sign of the dividend, as XPath's mod
        };

        return new DoubleValue(r, rank == 2 ? XsType.Float : XsType.Double);
    }

    private static AtomicValue Result(decimal value, int rank) => rank == 0 ? DecimalValue.Integer(value) : DecimalValue.Decimal(value);

    private static AtomicValue IntegerDivide(AtomicValue left, AtomicValue right, int rank)
    {
        if (rank <= 1)
        {
            decimal b = ((DecimalValue)right).Value;
            if (b == 0)
            {
                throw XPath3Errors.Error("FOAR0001", "integer division by zero");
            }

            return DecimalValue.Integer(decimal.Truncate(((DecimalValue)left).Value / b));
        }

        double x = ToDouble(left);
        double y = ToDouble(right);
        if (y == 0)
        {
            throw XPath3Errors.Error("FOAR0001", "integer division by zero");
        }

        if (double.IsNaN(x) || double.IsNaN(y) || double.IsInfinity(x))
        {
            throw XPath3Errors.Error("FOAR0002", "integer division of NaN or infinity");
        }

        double quotient = Math.Truncate(x / y);
        try
        {
            return DecimalValue.Integer((decimal)quotient);
        }
        catch (OverflowException)
        {
            throw XPath3Errors.Error("FOAR0002", "the result is too large for xs:integer");
        }
    }

    public static double ToDouble(AtomicValue value) => value switch
    {
        DoubleValue d => d.Value,
        DecimalValue d => (double)d.Value,
        _ => Values.Double(value),
    };

    public static AtomicValue Negate(AtomicValue value)
    {
        if (value.Type == XsType.UntypedAtomic)
        {
            value = Casts.Cast(value, XsType.Double);
        }

        return value switch
        {
            DecimalValue d => d.IsInteger ? DecimalValue.Integer(-d.Value) : DecimalValue.Decimal(-d.Value),
            DoubleValue d => new DoubleValue(-d.Value, d.Type),
            _ => TemporalArithmetic.Negate(value) ?? throw XPath3Errors.Type($"unary minus is not defined for {value.Type}"),
        };
    }

    // ------------------------------------------------------------------ comparisons

    /// <summary>A value comparison (eq, lt...) of two atomic values (untypedAtomic already cast to string).</summary>
    public static bool ValueCompare(ComparisonOperator op, AtomicValue left, AtomicValue right)
    {
        int? c = Compare(left, right, op is ComparisonOperator.Equal or ComparisonOperator.NotEqual);
        if (c is null)
        {
            // NaN: every comparison is false except !=.
            return op == ComparisonOperator.NotEqual;
        }

        return op switch
        {
            ComparisonOperator.Equal => c == 0,
            ComparisonOperator.NotEqual => c != 0,
            ComparisonOperator.Less => c < 0,
            ComparisonOperator.LessOrEqual => c <= 0,
            ComparisonOperator.Greater => c > 0,
            _ => c >= 0,
        };
    }

    /// <summary>
    /// Compares two atomic values of comparable types (null when one is NaN). <paramref name="equalityOnly"/> allows the
    /// types that only have eq/ne (booleans have both; QNames, binary and durations only equality).
    /// </summary>
    public static int? Compare(AtomicValue left, AtomicValue right, bool equalityOnly)
    {
        if (left.IsNumeric && right.IsNumeric)
        {
            if (left is DecimalValue a && right is DecimalValue b)
            {
                return a.Value.CompareTo(b.Value);
            }

            double x = ToDouble(left);
            double y = ToDouble(right);
            if (double.IsNaN(x) || double.IsNaN(y))
            {
                return null;
            }

            return x.CompareTo(y);
        }

        if (IsStringLike(left) && IsStringLike(right))
        {
            return Math.Sign(string.CompareOrdinal(CodepointKey(left.Lexical), CodepointKey(right.Lexical)));
        }

        if (left is BooleanValue lb && right is BooleanValue rb)
        {
            return lb.Value.CompareTo(rb.Value);
        }

        if (left is QNameValue lq && right is QNameValue rq)
        {
            if (!equalityOnly)
            {
                throw XPath3Errors.Type("xs:QName values can only be compared for equality");
            }

            return lq.Name.Equals(rq.Name) ? 0 : 1;
        }

        return TemporalArithmetic.Compare(left, right, equalityOnly)
            ?? throw XPath3Errors.Type($"{left.Type} and {right.Type} cannot be compared");
    }

    private static bool IsStringLike(AtomicValue value) =>
        value.Type.IsStringLike || value.Type == XsType.UntypedAtomic || value.Type == XsType.AnyURI;

    /// <summary>Code point order (the default collation) differs from UTF-16 order only for supplementary characters.</summary>
    public static string CodepointKey(string text)
    {
        foreach (char c in text)
        {
            if (c >= 0xD800)
            {
                return ToCodepointOrder(text);
            }
        }

        return text;
    }

    private static string ToCodepointOrder(string text)
    {
        // Surrogate pairs sort after U+E000..U+FFFF in code point order: shift them above.
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            builder.Append(c >= 0xE000 ? (char)(c - 0x800) : c >= 0xD800 && c < 0xE000 ? (char)(c + 0x2000) : c);
        }

        return builder.ToString();
    }

    /// <summary>The general comparison (=, &lt;...): true when some pair of atomized items compares true.</summary>
    public static bool GeneralCompare(ComparisonOperator op, Sequence left, Sequence right, XPathModel model)
    {
        Sequence a = Values.Atomize(left, model);
        Sequence b = Values.Atomize(right, model);
        foreach (Item x in a)
        {
            foreach (Item y in b)
            {
                var (p, q) = GeneralOperands((AtomicValue)x, (AtomicValue)y);
                if (ValueCompare(op, p, q))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Section 3.7.2: untypedAtomic becomes double next to a number, string next to a string or untypedAtomic, else the other type.</summary>
    private static (AtomicValue, AtomicValue) GeneralOperands(AtomicValue x, AtomicValue y)
    {
        bool ux = x.Type == XsType.UntypedAtomic;
        bool uy = y.Type == XsType.UntypedAtomic;
        if (ux && uy)
        {
            return (x, y);
        }

        if (ux)
        {
            return (y.IsNumeric ? Casts.Cast(x, XsType.Double) : IsStringLike(y) ? x : Casts.Cast(x, GeneralTarget(y.Type)), y);
        }

        if (uy)
        {
            return (x, x.IsNumeric ? Casts.Cast(y, XsType.Double) : IsStringLike(x) ? y : Casts.Cast(y, GeneralTarget(x.Type)));
        }

        return (x, y);
    }

    /// <summary>The type untypedAtomic is cast to next to a value of <paramref name="other"/>: the two duration subtypes, else the primitive type.</summary>
    private static XsType GeneralTarget(XsType other) =>
        other.DerivesFrom(XsType.DayTimeDuration) ? XsType.DayTimeDuration
        : other.DerivesFrom(XsType.YearMonthDuration) ? XsType.YearMonthDuration
        : other.Primitive;

    /// <summary>op:same-key / fn:deep-equal equality of atomic values: NaN equals NaN; incomparable types are not equal.</summary>
    public static bool SameKey(AtomicValue a, AtomicValue b)
    {
        if (a is DoubleValue da && db(b) is { } y && double.IsNaN(da.Value) && double.IsNaN(y))
        {
            return true;
        }

        try
        {
            return Compare(a, b, equalityOnly: true) == 0;
        }
        catch (XPathException)
        {
            return false;
        }

        static double? db(AtomicValue v) => v is DoubleValue d ? d.Value : null;
    }
}
