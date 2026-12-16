using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Compiler;

namespace XmlNext.Text.Xml.Xsl.Runtime;

/// <summary>xsl:number (section 7.7) and format-number() (section 12.3).</summary>
internal static class Numbering
{
    /// <summary>XPath round(): half-way values go up.</summary>
    public static double RoundValue(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0)
        {
            return value;
        }

        double floor = Math.Floor(value);
        return value - floor >= 0.5 ? floor + 1 : floor;
    }

    // ------------------------------------------------------------------ counting

    public static List<double> Count(XsltFrame frame, string level, Pattern? count, Pattern? from)
    {
        XsltModel model = frame.Runtime.Model;
        XPathNode node = frame.Current;
        bool Counts(XPathNode n) => count is not null ? count.Matches(n, frame) : SameKind(n, node, model);
        bool From(XPathNode n) => from is not null && from.Matches(n, frame);

        var numbers = new List<double>();
        switch (level)
        {
            case "multiple":
                for (XPathNode current = node; ; )
                {
                    if (From(current) && !current.Equals(node))
                    {
                        break;
                    }

                    if (Counts(current))
                    {
                        numbers.Add(SiblingNumber(current, Counts, model));
                    }

                    if (!model.TryGetParent(current, out current))
                    {
                        break;
                    }
                }

                numbers.Reverse();
                return numbers;
            case "any":
                int counter = 0;

                // Counts a node; true once it is the current node (the last one counted).
                bool Visit(XPathNode current)
                {
                    if (From(current))
                    {
                        counter = 0;
                    }

                    if (Counts(current))
                    {
                        counter++;
                    }

                    return current.Equals(node);
                }

                var nodes = new List<XPathNode> { model.GetRoot(node) };
                model.AddDescendants(nodes[0], NodeTest.AnyNode, nodes);
                var attributes = new List<XPathNode>();
                foreach (XPathNode current in nodes)
                {
                    if (Visit(current))
                    {
                        break;
                    }

                    if (current.Type == XPathNodeType.Element)
                    {
                        attributes.Clear();
                        model.AddAttributes(current, attributes);
                        bool done = false;
                        foreach (XPathNode attribute in attributes)
                        {
                            if (Visit(attribute))
                            {
                                done = true;
                                break;
                            }
                        }

                        if (done)
                        {
                            break;
                        }
                    }
                }

                if (counter > 0)
                {
                    numbers.Add(counter);
                }

                return numbers;
            default: // single
                for (XPathNode current = node; ; )
                {
                    if (!current.Equals(node) && From(current))
                    {
                        break; // only the descendants of the nearest 'from' ancestor
                    }

                    if (Counts(current))
                    {
                        numbers.Add(SiblingNumber(current, Counts, model));
                        break;
                    }

                    if (!model.TryGetParent(current, out current))
                    {
                        break;
                    }
                }

                return numbers;
        }
    }

    /// <summary>1 + the preceding siblings that are counted.</summary>
    private static double SiblingNumber(XPathNode node, Func<XPathNode, bool> counts, XsltModel model)
    {
        if (node.Type is XPathNodeType.Attribute or XPathNodeType.Root || !model.TryGetParent(node, out XPathNode parent))
        {
            return 1;
        }

        var siblings = new List<XPathNode>();
        model.AddChildren(parent, siblings);
        int number = 1;
        foreach (XPathNode sibling in siblings)
        {
            if (sibling.Equals(node))
            {
                break;
            }

            if (counts(sibling))
            {
                number++;
            }
        }

        return number;
    }

    /// <summary>The default count pattern: nodes of the same type (and, for named nodes, the same expanded name).</summary>
    private static bool SameKind(XPathNode candidate, XPathNode node, XsltModel model)
    {
        if (candidate.Type != node.Type)
        {
            return false;
        }

        return node.Type switch
        {
            XPathNodeType.Element or XPathNodeType.Attribute =>
                model.GetLocalName(candidate) == model.GetLocalName(node) && model.GetNamespaceUri(candidate) == model.GetNamespaceUri(node),
            XPathNodeType.ProcessingInstruction => model.GetName(candidate) == model.GetName(node),
            _ => true,
        };
    }

    // ------------------------------------------------------------------ formatting (section 7.7.1)

    public static string Format(List<double> numbers, string format, string? groupingSeparator, int groupingSize)
    {
        if (numbers.Count == 0)
        {
            return string.Empty;
        }

        // Split the format into: prefix, tokens with the separators between them, suffix.
        var tokens = new List<string>();
        var separators = new List<string>();
        int i = 0;
        int start = 0;
        while (i < format.Length && !char.IsLetterOrDigit(format[i]))
        {
            i++;
        }

        string prefix = format.Substring(0, i);
        string suffix = string.Empty;
        while (i < format.Length)
        {
            start = i;
            while (i < format.Length && char.IsLetterOrDigit(format[i]))
            {
                i++;
            }

            tokens.Add(format.Substring(start, i - start));
            start = i;
            while (i < format.Length && !char.IsLetterOrDigit(format[i]))
            {
                i++;
            }

            if (i < format.Length)
            {
                separators.Add(format.Substring(start, i - start));
            }
            else
            {
                suffix = format.Substring(start);
            }
        }

        if (tokens.Count == 0)
        {
            tokens.Add("1");
        }

        var builder = new StringBuilder(prefix);
        for (int n = 0; n < numbers.Count; n++)
        {
            if (n > 0)
            {
                builder.Append(n - 1 < separators.Count ? separators[n - 1] : separators.Count > 0 ? separators[separators.Count - 1] : ".");
            }

            builder.Append(FormatOne(numbers[n], n < tokens.Count ? tokens[n] : tokens[tokens.Count - 1], groupingSeparator, groupingSize));
        }

        builder.Append(suffix);
        return builder.ToString();
    }

    private static string FormatOne(double value, string token, string? groupingSeparator, int groupingSize)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
        {
            return Expr.NumberToString(value);
        }

        switch (token)
        {
            case "A" or "a" when value >= 1:
                return Alphabetic(value, token == "A" ? 'A' : 'a');
            case "I" or "i" when value >= 1 && value < 4000:
                string roman = Roman((int)value);
                return token == "I" ? roman : roman.ToLowerInvariant();
        }

        // Decimal: a token of digits ending in 1 sets the minimum width ("001"); other tokens mean "1".
        int width = 1;
        if (token.Length > 1 && token[token.Length - 1] == '1' && IsZeros(token, token.Length - 1))
        {
            width = token.Length;
        }

        string digits = value < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("F0", CultureInfo.InvariantCulture);
        if (digits.Length < width)
        {
            digits = new string('0', width - digits.Length) + digits;
        }

        if (!string.IsNullOrEmpty(groupingSeparator) && groupingSize > 0 && digits.Length > groupingSize)
        {
            var grouped = new StringBuilder();
            int first = digits.Length % groupingSize;
            if (first > 0)
            {
                grouped.Append(digits, 0, first);
            }

            for (int i = first; i < digits.Length; i += groupingSize)
            {
                if (grouped.Length > 0)
                {
                    grouped.Append(groupingSeparator);
                }

                grouped.Append(digits, i, groupingSize);
            }

            digits = grouped.ToString();
        }

        return digits;
    }

    private static bool IsZeros(string token, int length)
    {
        for (int i = 0; i < length; i++)
        {
            if (token[i] != '0')
            {
                return false;
            }
        }

        return true;
    }

    private static string Alphabetic(double value, char first)
    {
        var letters = new StringBuilder();
        long n = (long)value;
        while (n > 0)
        {
            n--;
            letters.Insert(0, (char)(first + (n % 26)));
            n /= 26;
        }

        return letters.ToString();
    }

    private static string Roman(int value)
    {
        int[] values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] symbols = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        var builder = new StringBuilder();
        for (int i = 0; i < values.Length; i++)
        {
            while (value >= values[i])
            {
                builder.Append(symbols[i]);
                value -= values[i];
            }
        }

        return builder.ToString();
    }

    // ------------------------------------------------------------------ format-number

    /// <summary>
    /// format-number(): the pattern (JDK 1.1 DecimalFormat syntax, with the decimal format's symbols) is turned into a .NET
    /// custom numeric format, as XslCompiledTransform does, so the digits and rounding are the same.
    /// </summary>
    public static string FormatNumber(double value, string pattern, DecimalFormat symbols)
    {
        if (double.IsNaN(value))
        {
            return symbols.NaN;
        }

        string positive = pattern;
        string? negative = null;
        int separator = IndexOutsideQuotes(pattern, symbols.PatternSeparator);
        if (separator >= 0)
        {
            positive = pattern.Substring(0, separator);
            negative = pattern.Substring(separator + 1);
        }

        (string positivePrefix, string number, string positiveSuffix) = Split(positive, symbols);
        if (number.Length == 0)
        {
            throw new XsltException($"format-number(): the pattern '{pattern}' has no digits.");
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? symbols.Infinity : symbols.MinusSign + symbols.Infinity;
        }

        var format = new StringBuilder();
        AppendLiteral(format, positivePrefix, symbols);
        AppendNumber(format, number, symbols, out int groupingSize);
        AppendLiteral(format, positiveSuffix, symbols);
        if (negative is not null)
        {
            (string negativePrefix, _, string negativeSuffix) = Split(negative, symbols);
            format.Append(';');
            AppendLiteral(format, negativePrefix, symbols);
            AppendNumber(format, number, symbols, out _);
            AppendLiteral(format, negativeSuffix, symbols);
        }

        var info = new NumberFormatInfo
        {
            NumberDecimalSeparator = symbols.DecimalSeparator.ToString(),
            NumberGroupSeparator = symbols.GroupingSeparator.ToString(),
            NumberGroupSizes = [groupingSize > 0 ? groupingSize : 3],
            NegativeSign = symbols.MinusSign.ToString(),
            PercentSymbol = symbols.Percent.ToString(),
            PerMilleSymbol = symbols.PerMille.ToString(),
            NaNSymbol = symbols.NaN,
            PositiveInfinitySymbol = symbols.Infinity,
            NegativeInfinitySymbol = symbols.MinusSign + symbols.Infinity,
        };

        string result = value.ToString(format.ToString(), info);
        if (symbols.ZeroDigit != '0')
        {
            var shifted = new StringBuilder(result.Length);
            foreach (char c in result)
            {
                shifted.Append(c is >= '0' and <= '9' ? (char)(symbols.ZeroDigit + (c - '0')) : c);
            }

            result = shifted.ToString();
        }

        return result;
    }

    private static int IndexOutsideQuotes(string pattern, char c)
    {
        bool quoted = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '\'')
            {
                quoted = !quoted;
            }
            else if (!quoted && pattern[i] == c)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsNumberChar(char c, DecimalFormat symbols) =>
        c == symbols.Digit || c == symbols.ZeroDigit || c == symbols.GroupingSeparator || c == symbols.DecimalSeparator;

    /// <summary>Prefix, number part and suffix of a subpattern.</summary>
    private static (string Prefix, string Number, string Suffix) Split(string subpattern, DecimalFormat symbols)
    {
        int start = 0;
        bool quoted = false;
        while (start < subpattern.Length && (quoted || !IsNumberChar(subpattern[start], symbols)))
        {
            if (subpattern[start] == '\'')
            {
                quoted = !quoted;
            }

            start++;
        }

        int end = start;
        while (end < subpattern.Length && IsNumberChar(subpattern[end], symbols))
        {
            end++;
        }

        return (subpattern.Substring(0, start), subpattern.Substring(start, end - start), subpattern.Substring(end));
    }

    /// <summary>Prefix or suffix text: the percent and per-mille signs keep their meaning; everything else is literal.</summary>
    private static void AppendLiteral(StringBuilder format, string text, DecimalFormat symbols)
    {
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '\'')
            {
                quoted = !quoted;
                continue;
            }

            if (!quoted && c == symbols.Percent)
            {
                format.Append('%');
            }
            else if (!quoted && c == symbols.PerMille)
            {
                format.Append('‰');
            }
            else
            {
                format.Append('\\').Append(c);
            }
        }
    }

    private static void AppendNumber(StringBuilder format, string number, DecimalFormat symbols, out int groupingSize)
    {
        groupingSize = 0;
        int lastGrouping = -1;
        bool fraction = false;
        for (int i = 0; i < number.Length; i++)
        {
            char c = number[i];
            if (c == symbols.DecimalSeparator)
            {
                if (!fraction && lastGrouping >= 0)
                {
                    groupingSize = i - lastGrouping - 1;
                }

                fraction = true;
                format.Append('.');
            }
            else if (c == symbols.GroupingSeparator)
            {
                if (!fraction)
                {
                    lastGrouping = i;
                    format.Append(',');
                }
            }
            else
            {
                format.Append(c == symbols.ZeroDigit ? '0' : '#');
            }
        }

        if (!fraction && lastGrouping >= 0)
        {
            groupingSize = number.Length - lastGrouping - 1;
        }
    }
}
