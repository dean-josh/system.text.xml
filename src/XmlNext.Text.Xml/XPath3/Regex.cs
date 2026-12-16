using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>An XPath regular expression (Functions and Operators section 5.6.1), translated to a .NET one.</summary>
internal sealed class XPathRegex
{
    private static readonly ConcurrentDictionary<(string, string), XPathRegex> s_cache = new();

    private XPathRegex(Regex regex, int[] groupParents)
    {
        Regex = regex;
        GroupParents = groupParents;
    }

    public Regex Regex { get; }

    /// <summary>For each capturing group (index 1..n), the group it is nested in (0 for none).</summary>
    public int[] GroupParents { get; }

    public static XPathRegex Get(string pattern, string flags)
    {
        if (s_cache.TryGetValue((pattern, flags), out XPathRegex? cached))
        {
            return cached;
        }

        XPathRegex regex = Compile(pattern, flags);
        if (s_cache.Count < 500)
        {
            s_cache[(pattern, flags)] = regex;
        }

        return regex;
    }

    private static XPathRegex Compile(string pattern, string flags)
    {
        bool dotAll = false, multiline = false, ignoreCase = false, extended = false, literal = false;
        foreach (char flag in flags)
        {
            switch (flag)
            {
                case 's': dotAll = true; break;
                case 'm': multiline = true; break;
                case 'i': ignoreCase = true; break;
                case 'x': extended = true; break;
                case 'q': literal = true; break;
                default: throw XPath3Errors.Error("FORX0001", $"'{flag}' is not a regular expression flag (s, m, i, x, q)");
            }
        }

        var options = RegexOptions.CultureInvariant;
        if (ignoreCase)
        {
            options |= RegexOptions.IgnoreCase;
        }

        if (multiline)
        {
            options |= RegexOptions.Multiline;
        }

        var parents = new List<int> { 0 };
        string translated = literal ? Regex.Escape(pattern) : Translate(pattern, dotAll, multiline, extended, parents);
        try
        {
            return new XPathRegex(new Regex(translated, options, TimeSpan.FromSeconds(10)), parents.ToArray());
        }
        catch (ArgumentException ex)
        {
            throw XPath3Errors.Error("FORX0002", $"'{pattern}' is not a valid regular expression: {ex.Message}");
        }
    }

    /// <summary>XPath regex syntax to .NET: '.', '$', \s, \i, \c and the like differ; groups are numbered the same way.</summary>
    private static string Translate(string pattern, bool dotAll, bool multiline, bool extended, List<int> parents)
    {
        var builder = new StringBuilder(pattern.Length + 16);
        var open = new Stack<int>(); // capturing group numbers (0 for non-capturing)
        int classDepth = 0;
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (extended && classDepth == 0 && c is ' ' or '\t' or '\n' or '\r')
            {
                continue;
            }

            if (c == '\\')
            {
                if (i + 1 >= pattern.Length)
                {
                    throw XPath3Errors.Error("FORX0002", "a regular expression cannot end with '\\'");
                }

                char e = pattern[++i];
                string? replacement = e switch
                {
                    's' => classDepth > 0 ? @" \t\n\r" : @"[ \t\n\r]",
                    'S' => classDepth > 0 ? null : @"[^ \t\n\r]",
                    'i' => classDepth > 0 ? @"\p{L}_:" : @"[\p{L}_:]",
                    'I' => classDepth > 0 ? null : @"[^\p{L}_:]",
                    'c' => classDepth > 0 ? @"\p{L}\p{Nd}\p{Mn}\p{Mc}._:\-·" : @"[\p{L}\p{Nd}\p{Mn}\p{Mc}._:\-·]",
                    'C' => classDepth > 0 ? null : @"[^\p{L}\p{Nd}\p{Mn}\p{Mc}._:\-·]",
                    'd' => @"\p{Nd}",
                    'D' => @"\P{Nd}",
                    'w' => classDepth > 0 ? @"\p{L}\p{M}\p{N}\p{S}" : @"[^\p{P}\p{Z}\p{C}]",
                    'W' => classDepth > 0 ? @"\p{P}\p{Z}\p{C}" : @"[\p{P}\p{Z}\p{C}]",
                    'n' or 'r' or 't' or '\\' or '|' or '.' or '?' or '*' or '+' or '(' or ')' or '{' or '}' or '-' or '[' or ']' or '^' or '$' => "\\" + e,
                    'p' or 'P' => null,
                    _ when e is >= '1' and <= '9' && classDepth == 0 => null,
                    _ => throw XPath3Errors.Error("FORX0002", $"'\\{e}' is not a valid escape in a regular expression"),
                };

                if (replacement is null && e is 'p' or 'P')
                {
                    int close = pattern.IndexOf('}', i);
                    if (i + 1 >= pattern.Length || pattern[i + 1] != '{' || close < 0)
                    {
                        throw XPath3Errors.Error("FORX0002", "\\p needs a {category}");
                    }

                    builder.Append('\\').Append(e).Append(pattern, i + 1, close - i);
                    i = close;
                    continue;
                }

                if (replacement is null && e is >= '1' and <= '9')
                {
                    builder.Append('\\').Append(e);
                    continue;
                }

                if (replacement is null)
                {
                    throw XPath3Errors.Error("FORX0002", $"'\\{e}' cannot be used inside a character class here");
                }

                builder.Append(replacement);
                continue;
            }

            if (classDepth > 0)
            {
                if (c == '[')
                {
                    classDepth++;
                }
                else if (c == ']')
                {
                    classDepth--;
                }

                builder.Append(c);
                continue;
            }

            switch (c)
            {
                case '[':
                    classDepth++;
                    builder.Append(c);
                    break;
                case '.':
                    builder.Append(dotAll ? @"[\s\S]" : @"[^\n\r]");
                    break;
                case '$':
                    builder.Append(multiline ? "(?=\\n|\\z)" : "\\z");
                    break;
                case '(':
                    if (i + 1 < pattern.Length && pattern[i + 1] == '?')
                    {
                        if (i + 2 < pattern.Length && pattern[i + 2] == ':')
                        {
                            open.Push(0);
                            builder.Append("(?:");
                            i += 2;
                            break;
                        }

                        throw XPath3Errors.Error("FORX0002", "'(?' is only allowed as '(?:' in an XPath regular expression");
                    }

                    int number = parents.Count;
                    parents.Add(Parent(open));
                    open.Push(number);
                    builder.Append('(');
                    break;
                case ')':
                    if (open.Count == 0)
                    {
                        throw XPath3Errors.Error("FORX0002", "unbalanced ')' in a regular expression");
                    }

                    open.Pop();
                    builder.Append(')');
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    private static int Parent(Stack<int> open)
    {
        foreach (int group in open)
        {
            if (group != 0)
            {
                return group;
            }
        }

        return 0;
    }

    public bool MatchesEmpty => Regex.IsMatch(string.Empty);
}

internal static partial class FunctionLibrary
{
    private static void RegisterRegex()
    {
        Fn("matches", [StrOpt, Str1], Bool1, (a, _) => B(XPathRegex.Get(Str(a[1]), string.Empty).Regex.IsMatch(Str(a[0]))));
        Fn("matches", [StrOpt, Str1, Str1], Bool1, (a, _) => B(XPathRegex.Get(Str(a[1]), Str(a[2])).Regex.IsMatch(Str(a[0]))));
        Fn("replace", [StrOpt, Str1, Str1], Str1, (a, _) => S(Replace(Str(a[0]), Str(a[1]), Str(a[2]), string.Empty)));
        Fn("replace", [StrOpt, Str1, Str1, Str1], Str1, (a, _) => S(Replace(Str(a[0]), Str(a[1]), Str(a[2]), Str(a[3]))));
        Fn("tokenize", [StrOpt], StrAny, (a, _) =>
        {
            var tokens = new List<Item>();
            foreach (string token in Str(a[0]).Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                tokens.Add(new StringValue(token));
            }

            return Sequence.From(tokens);
        });
        Fn("tokenize", [StrOpt, Str1], StrAny, (a, _) => Tokenize(Str(a[0]), Str(a[1]), string.Empty));
        Fn("tokenize", [StrOpt, Str1, Str1], StrAny, (a, _) => Tokenize(Str(a[0]), Str(a[1]), Str(a[2])));
        Fn("analyze-string", [StrOpt, Str1], Element1, (a, c) => AnalyzeString(Str(a[0]), Str(a[1]), string.Empty));
        Fn("analyze-string", [StrOpt, Str1, Str1], Element1, (a, c) => AnalyzeString(Str(a[0]), Str(a[1]), Str(a[2])));
    }

    private static XPathRegex NonEmptyRegex(string pattern, string flags)
    {
        XPathRegex regex = XPathRegex.Get(pattern, flags);
        if (regex.MatchesEmpty)
        {
            throw XPath3Errors.Error("FORX0003", $"the regular expression '{pattern}' matches the empty string");
        }

        return regex;
    }

    private static string Replace(string input, string pattern, string replacement, string flags)
    {
        XPathRegex regex = NonEmptyRegex(pattern, flags);
        bool literal = flags.IndexOf('q') >= 0;
        if (!literal)
        {
            ValidateReplacement(replacement);
        }

        return regex.Regex.Replace(input, match => literal ? replacement : Substitute(match, replacement));
    }

    private static void ValidateReplacement(string replacement)
    {
        for (int i = 0; i < replacement.Length; i++)
        {
            if (replacement[i] == '\\')
            {
                if (i + 1 >= replacement.Length || replacement[i + 1] is not ('\\' or '$'))
                {
                    throw XPath3Errors.Error("FORX0004", "in a replacement string, '\\' must be followed by '\\' or '$'");
                }

                i++;
            }
            else if (replacement[i] == '$' && (i + 1 >= replacement.Length || !char.IsDigit(replacement[i + 1])))
            {
                throw XPath3Errors.Error("FORX0004", "in a replacement string, '$' must be followed by a digit");
            }
        }
    }

    /// <summary>$N is group N (the longest number that is a group; a group that did not match is ""), \$ and \\ are literal.</summary>
    private static string Substitute(Match match, string replacement)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < replacement.Length; i++)
        {
            char c = replacement[i];
            if (c == '\\')
            {
                builder.Append(replacement[++i]);
            }
            else if (c == '$')
            {
                int start = ++i;
                int number = replacement[i] - '0';
                while (i + 1 < replacement.Length && char.IsDigit(replacement[i + 1]) && number * 10 + (replacement[i + 1] - '0') < match.Groups.Count)
                {
                    number = number * 10 + (replacement[++i] - '0');
                }

                if (number < match.Groups.Count && match.Groups[number].Success)
                {
                    builder.Append(match.Groups[number].Value);
                }
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static Sequence Tokenize(string input, string pattern, string flags)
    {
        XPathRegex regex = NonEmptyRegex(pattern, flags);
        if (input.Length == 0)
        {
            return Sequence.Empty;
        }

        var tokens = new List<Item>();
        int start = 0;
        foreach (Match match in regex.Regex.Matches(input))
        {
            tokens.Add(new StringValue(input.Substring(start, match.Index - start)));
            start = match.Index + match.Length;
        }

        tokens.Add(new StringValue(input.Substring(start)));
        return Sequence.From(tokens);
    }

    /// <summary>fn:analyze-string: an fn:analyze-string-result element with fn:match (and nested fn:group) and fn:non-match children.</summary>
    private static Sequence AnalyzeString(string input, string pattern, string flags)
    {
        XPathRegex regex = NonEmptyRegex(pattern, flags);
        var result = new XmlElementNode("fn:analyze-string-result");
        result.SetAttribute("xmlns:fn", StaticContext.FnNamespace);
        int position = 0;
        foreach (Match match in regex.Regex.Matches(input))
        {
            if (match.Index > position)
            {
                result.Add(new XmlElementNode("fn:non-match", input.Substring(position, match.Index - position)));
            }

            var element = new XmlElementNode("fn:match");
            EmitGroup(element, match, regex.GroupParents, 0, match.Index, match.Index + match.Length, input);
            result.Add(element);
            position = match.Index + match.Length;
        }

        if (position < input.Length)
        {
            result.Add(new XmlElementNode("fn:non-match", input.Substring(position)));
        }

        var document = new XmlDocumentNode();
        document.ChildNodes.Add(result);
        return new NodeItem(MutableXPathModel.FromNode(result));
    }

    private static void EmitGroup(XmlElementNode element, Match match, int[] parents, int group, int start, int end, string input)
    {
        int position = start;
        for (int child = 1; child < parents.Length && child < match.Groups.Count; child++)
        {
            Group g = match.Groups[child];
            if (parents[child] != group || !g.Success || g.Index < position || g.Index + g.Length > end)
            {
                continue;
            }

            if (g.Index > position)
            {
                element.Add(new XmlTextNode(input.Substring(position, g.Index - position)));
            }

            var nested = new XmlElementNode("fn:group");
            nested.SetAttribute("nr", child.ToString(CultureInfo.InvariantCulture));
            EmitGroup(nested, match, parents, child, g.Index, g.Index + g.Length, input);
            element.Add(nested);
            position = g.Index + g.Length;
        }

        if (end > position)
        {
            element.Add(new XmlTextNode(input.Substring(position, end - position)));
        }
    }
}
