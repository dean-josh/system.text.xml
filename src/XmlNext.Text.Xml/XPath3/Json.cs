using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>A parsed JSON value (RFC 8259), kept close to the text so both parse-json and json-to-xml can use it.</summary>
internal abstract class JsonValue
{
}

internal sealed class JsonObject(List<(string RawKey, JsonValue Value)> members) : JsonValue
{
    public List<(string RawKey, JsonValue Value)> Members => members;
}

internal sealed class JsonArray(List<JsonValue> members) : JsonValue
{
    public List<JsonValue> Members => members;
}

/// <summary>A string as written between the quotes (escapes not yet resolved).</summary>
internal sealed class JsonString(string raw) : JsonValue
{
    public string Raw => raw;
}

internal sealed class JsonNumber(string text) : JsonValue
{
    public string Text => text;
}

internal sealed class JsonLiteral(bool? value) : JsonValue
{
    /// <summary>true, false, or null for JSON null.</summary>
    public bool? Value => value;
}

/// <summary>The JSON functions: parse-json, json-to-xml, xml-to-json (Functions and Operators 3.1 section 17.5).</summary>
internal static class Json
{
    /// <summary>Nesting deeper than this is refused (FOJS0001), so hostile input cannot exhaust the stack.</summary>
    public const int MaxDepth = 1000;

    // ------------------------------------------------------------------ parsing

    public static JsonValue Parse(string text)
    {
        int position = text.Length > 0 && text[0] == '﻿' ? 1 : 0;
        SkipWhitespace(text, ref position);
        JsonValue value = ParseValue(text, ref position, 0);
        SkipWhitespace(text, ref position);
        if (position < text.Length)
        {
            throw Syntax(text, position, "unexpected text after the JSON value");
        }

        return value;
    }

    private static XPathException Syntax(string text, int position, string reason) =>
        XPath3Errors.Error("FOJS0001", $"invalid JSON at offset {position}: {reason}");

    private static void SkipWhitespace(string text, ref int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t' or '\n' or '\r')
        {
            position++;
        }
    }

    private static JsonValue ParseValue(string text, ref int position, int depth)
    {
        if (depth > MaxDepth)
        {
            throw Syntax(text, position, $"nesting is deeper than {MaxDepth} levels");
        }

        if (position >= text.Length)
        {
            throw Syntax(text, position, "a value is missing");
        }

        char c = text[position];
        switch (c)
        {
            case '{':
                return ParseObject(text, ref position, depth);
            case '[':
                return ParseArray(text, ref position, depth);
            case '"':
                return new JsonString(ParseStringRaw(text, ref position));
            case 't':
                return Literal(text, ref position, "true", true);
            case 'f':
                return Literal(text, ref position, "false", false);
            case 'n':
                return Literal(text, ref position, "null", null);
            default:
                if (c == '-' || (c >= '0' && c <= '9'))
                {
                    return ParseNumber(text, ref position);
                }

                throw Syntax(text, position, $"unexpected character '{c}'");
        }
    }

    private static JsonValue Literal(string text, ref int position, string word, bool? value)
    {
        if (string.CompareOrdinal(text, position, word, 0, word.Length) != 0)
        {
            throw Syntax(text, position, $"expected '{word}'");
        }

        position += word.Length;
        return new JsonLiteral(value);
    }

    private static JsonObject ParseObject(string text, ref int position, int depth)
    {
        position++; // {
        var members = new List<(string, JsonValue)>();
        SkipWhitespace(text, ref position);
        if (position < text.Length && text[position] == '}')
        {
            position++;
            return new JsonObject(members);
        }

        while (true)
        {
            SkipWhitespace(text, ref position);
            if (position >= text.Length || text[position] != '"')
            {
                throw Syntax(text, position, "expected a member name in quotes");
            }

            string key = ParseStringRaw(text, ref position);
            SkipWhitespace(text, ref position);
            if (position >= text.Length || text[position] != ':')
            {
                throw Syntax(text, position, "expected ':'");
            }

            position++;
            SkipWhitespace(text, ref position);
            members.Add((key, ParseValue(text, ref position, depth + 1)));
            SkipWhitespace(text, ref position);
            if (position < text.Length && text[position] == ',')
            {
                position++;
                continue;
            }

            if (position < text.Length && text[position] == '}')
            {
                position++;
                return new JsonObject(members);
            }

            throw Syntax(text, position, "expected ',' or '}'");
        }
    }

    private static JsonArray ParseArray(string text, ref int position, int depth)
    {
        position++; // [
        var members = new List<JsonValue>();
        SkipWhitespace(text, ref position);
        if (position < text.Length && text[position] == ']')
        {
            position++;
            return new JsonArray(members);
        }

        while (true)
        {
            SkipWhitespace(text, ref position);
            members.Add(ParseValue(text, ref position, depth + 1));
            SkipWhitespace(text, ref position);
            if (position < text.Length && text[position] == ',')
            {
                position++;
                continue;
            }

            if (position < text.Length && text[position] == ']')
            {
                position++;
                return new JsonArray(members);
            }

            throw Syntax(text, position, "expected ',' or ']'");
        }
    }

    /// <summary>A string token, returned as written between the quotes (escapes checked, not resolved).</summary>
    private static string ParseStringRaw(string text, ref int position)
    {
        int start = ++position;
        while (position < text.Length)
        {
            char c = text[position];
            if (c == '"')
            {
                string raw = text.Substring(start, position - start);
                position++;
                return raw;
            }

            if (c < 0x20)
            {
                throw Syntax(text, position, "a control character must be escaped in a string");
            }

            if (c == '\\')
            {
                if (position + 1 >= text.Length)
                {
                    break;
                }

                char e = text[position + 1];
                if (e == 'u')
                {
                    if (position + 6 > text.Length || !IsHex(text, position + 2, 4))
                    {
                        throw Syntax(text, position, "'\\u' needs four hexadecimal digits");
                    }

                    position += 6;
                    continue;
                }

                if (e is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't'))
                {
                    throw Syntax(text, position, $"'\\{e}' is not a JSON escape");
                }

                position += 2;
                continue;
            }

            position++;
        }

        throw Syntax(text, start, "the string is not closed");
    }

    private static bool IsHex(string text, int start, int count)
    {
        for (int i = start; i < start + count; i++)
        {
            if (!Uri.IsHexDigit(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static JsonNumber ParseNumber(string text, ref int position)
    {
        int start = position;
        if (text[position] == '-')
        {
            position++;
        }

        if (position < text.Length && text[position] == '0')
        {
            position++;
        }
        else if (!Digits(text, ref position))
        {
            throw Syntax(text, start, "a number needs digits");
        }

        if (position < text.Length && text[position] == '.')
        {
            position++;
            if (!Digits(text, ref position))
            {
                throw Syntax(text, start, "a number needs digits after '.'");
            }
        }

        if (position < text.Length && text[position] is 'e' or 'E')
        {
            position++;
            if (position < text.Length && text[position] is '+' or '-')
            {
                position++;
            }

            if (!Digits(text, ref position))
            {
                throw Syntax(text, start, "a number needs digits in its exponent");
            }
        }

        return new JsonNumber(text.Substring(start, position - start));

        static bool Digits(string text, ref int position)
        {
            int start = position;
            while (position < text.Length && text[position] >= '0' && text[position] <= '9')
            {
                position++;
            }

            return position > start;
        }
    }

    public static double ToDouble(string number)
    {
        try
        {
            return double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        catch (OverflowException)
        {
            return number.StartsWith("-", StringComparison.Ordinal) ? double.NegativeInfinity : double.PositiveInfinity;
        }
    }

    // ------------------------------------------------------------------ string escapes

    /// <summary>
    /// Resolves the escapes of a raw JSON string. With <paramref name="escape"/>, the backslash, control characters and
    /// characters not allowed in XML stay (or become) JSON escapes; otherwise characters not allowed in XML become
    /// U+FFFD or the result of <paramref name="fallback"/> (called with the escape sequence as written).
    /// </summary>
    public static string Unescape(string raw, bool escape, Func<string, string>? fallback)
    {
        if (raw.IndexOf('\\') < 0 && !NeedsEscape(raw))
        {
            return raw;
        }

        var builder = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            string written = c.ToString();
            if (c == '\\')
            {
                char e = raw[i + 1];
                if (e == 'u')
                {
                    written = raw.Substring(i, 6);
                    c = (char)int.Parse(raw.Substring(i + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    i += 5;

                    // A surrogate pair written as two escapes.
                    if (char.IsHighSurrogate(c) && i + 6 < raw.Length && raw[i + 1] == '\\' && raw[i + 2] == 'u' &&
                        char.IsLowSurrogate((char)int.Parse(raw.Substring(i + 3, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)))
                    {
                        builder.Append(c).Append((char)int.Parse(raw.Substring(i + 3, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 6;
                        continue;
                    }
                }
                else
                {
                    written = raw.Substring(i, 2);
                    c = e switch
                    {
                        'b' => '\b',
                        'f' => '\f',
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        _ => e, // " \ /
                    };
                    i++;
                }
            }
            else if (char.IsHighSurrogate(c) && i + 1 < raw.Length && char.IsLowSurrogate(raw[i + 1]))
            {
                builder.Append(c).Append(raw[i + 1]);
                i++;
                continue;
            }

            if (escape)
            {
                AppendEscaped(builder, c);
            }
            else if (IsXmlChar(c))
            {
                builder.Append(c);
            }
            else
            {
                builder.Append(fallback is null ? "�" : fallback(written));
            }
        }

        return builder.ToString();
    }

    private static bool NeedsEscape(string text)
    {
        foreach (char c in text)
        {
            if (c < 0x20 || c == '\\' || (c >= 0x7F && c <= 0x9F) || !IsXmlChar(c))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A character allowed in XML 1.0 (surrogates count as allowed only in pairs, checked by the caller).</summary>
    public static bool IsXmlChar(char c) =>
        c is '\t' or '\n' or '\r' || (c >= 0x20 && c <= 0xD7FF) || (c >= 0xE000 && c <= 0xFFFD);

    private static void AppendEscaped(StringBuilder builder, char c)
    {
        switch (c)
        {
            case '\\': builder.Append("\\\\"); break;
            case '\b': builder.Append("\\b"); break;
            case '\f': builder.Append("\\f"); break;
            case '\n': builder.Append("\\n"); break;
            case '\r': builder.Append("\\r"); break;
            case '\t': builder.Append("\\t"); break;
            default:
                if (c < 0x20 || (c >= 0x7F && c <= 0x9F) || !IsXmlChar(c))
                {
                    builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                }
                else
                {
                    builder.Append(c);
                }

                break;
        }
    }

    /// <summary>A string as a JSON string literal (with quotes): quote, backslash, solidus and control characters escaped.</summary>
    public static void WriteString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '/': builder.Append("\\/"); break;
                default: AppendEscaped(builder, c); break;
            }
        }

        builder.Append('"');
    }

    // ------------------------------------------------------------------ parse-json

    public sealed class Options
    {
        public bool Escape;
        public string Duplicates = "use-first";
        public Func<string, string>? Fallback;
    }

    public static Sequence ToXdm(JsonValue value, Options options)
    {
        switch (value)
        {
            case JsonObject o:
                var entries = new Dictionary<object, (AtomicValue Key, Sequence Value)>();
                foreach ((string rawKey, JsonValue member) in o.Members)
                {
                    var key = new StringValue(Unescape(rawKey, options.Escape, options.Fallback));
                    object k = MapItem.KeyOf(key);
                    if (entries.ContainsKey(k))
                    {
                        if (options.Duplicates == "reject")
                        {
                            throw XPath3Errors.Error("FOJS0003", $"the key '{key.Value}' appears twice in a JSON object");
                        }

                        if (options.Duplicates == "use-first")
                        {
                            continue;
                        }
                    }

                    entries[k] = (key, ToXdm(member, options));
                }

                return new MapItem(entries);
            case JsonArray a:
                var members = new List<Sequence>(a.Members.Count);
                foreach (JsonValue member in a.Members)
                {
                    members.Add(ToXdm(member, options));
                }

                return new ArrayItem(members);
            case JsonString s:
                return new StringValue(Unescape(s.Raw, options.Escape, options.Fallback));
            case JsonNumber n:
                return DoubleValue.Double(ToDouble(n.Text));
            default:
                return ((JsonLiteral)value).Value is { } b ? BooleanValue.Of(b) : Sequence.Empty;
        }
    }

    // ------------------------------------------------------------------ json-to-xml

    public static XmlDocumentNode ToXml(JsonValue value, Options options)
    {
        XmlElementNode root = ToElement(value, null, options);
        root.SetAttribute("xmlns", StaticContext.FnNamespace);
        var document = new XmlDocumentNode();
        document.ChildNodes.Add(root);
        return document;
    }

    private static XmlElementNode ToElement(JsonValue value, string? rawKey, Options options)
    {
        XmlElementNode element;
        switch (value)
        {
            case JsonObject o:
                element = new XmlElementNode("map");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach ((string key, JsonValue member) in o.Members)
                {
                    string unescaped = Unescape(key, escape: false, fallback: null);
                    if (!seen.Add(unescaped))
                    {
                        if (options.Duplicates == "reject")
                        {
                            throw XPath3Errors.Error("FOJS0003", $"the key '{unescaped}' appears twice in a JSON object");
                        }

                        if (options.Duplicates == "use-first")
                        {
                            continue;
                        }
                    }

                    element.Add(ToElement(member, key, options));
                }

                break;
            case JsonArray a:
                element = new XmlElementNode("array");
                foreach (JsonValue member in a.Members)
                {
                    element.Add(ToElement(member, null, options));
                }

                break;
            case JsonString s:
                string text = Unescape(s.Raw, options.Escape, options.Fallback);
                element = new XmlElementNode("string", text.Length == 0 ? null : text);
                if (options.Escape && text.IndexOf('\\') >= 0)
                {
                    element.SetAttribute("escaped", "true");
                }

                break;
            case JsonNumber n:
                element = new XmlElementNode("number", n.Text);
                break;
            default:
                bool? literal = ((JsonLiteral)value).Value;
                element = literal is { } b ? new XmlElementNode("boolean", b ? "true" : "false") : new XmlElementNode("null");
                break;
        }

        if (rawKey is not null)
        {
            string key = Unescape(rawKey, options.Escape, options.Fallback);
            element.SetAttribute("key", key);
            if (options.Escape && key.IndexOf('\\') >= 0)
            {
                element.SetAttribute("escaped-key", "true");
            }
        }

        return element;
    }

    // ------------------------------------------------------------------ xml-to-json

    private static XPathException Invalid(string reason) => XPath3Errors.Error("FOJS0006", $"xml-to-json(): {reason}");

    public static string FromXml(XPathNode node, XPathModel model, bool indent)
    {
        if (node.Type == XPathNodeType.Root)
        {
            XPathNode? element = null;
            foreach (XPathNode child in Children(node, model))
            {
                if (child.Type == XPathNodeType.Element)
                {
                    if (element is not null)
                    {
                        throw Invalid("the document has more than one element");
                    }

                    element = child;
                }
            }

            node = element ?? throw Invalid("the document has no element");
        }

        if (node.Type != XPathNodeType.Element)
        {
            throw Invalid("the input must be an element or a document node");
        }

        var builder = new StringBuilder();
        Write(builder, node, model, indent, 0, inMap: false);
        return builder.ToString();
    }

    private static List<XPathNode> Children(XPathNode node, XPathModel model)
    {
        var children = new List<XPathNode>();
        model.AddChildren(node, children);
        return children;
    }

    private static void Write(StringBuilder builder, XPathNode element, XPathModel model, bool indent, int depth, bool inMap)
    {
        if (depth > MaxDepth)
        {
            throw Invalid($"nesting is deeper than {MaxDepth} levels");
        }

        if (model.GetNamespaceUri(element) != StaticContext.FnNamespace)
        {
            throw Invalid($"the element '{model.GetName(element)}' is not in the namespace {StaticContext.FnNamespace}");
        }

        string kind = model.GetLocalName(element);
        string? key = null, escaped = null, escapedKey = null;
        var attributes = new List<XPathNode>();
        model.AddAttributes(element, attributes);
        foreach (XPathNode attribute in attributes)
        {
            if (model.GetNamespaceUri(attribute).Length != 0)
            {
                continue; // attributes in a namespace are ignored
            }

            string value = model.GetStringValue(attribute);
            switch (model.GetLocalName(attribute))
            {
                case "key": key = value; break;
                case "escaped" when kind == "string": escaped = value; break;
                case "escaped-key": escapedKey = value; break;
                default: throw Invalid($"the attribute '{model.GetName(attribute)}' is not allowed on {kind}");
            }
        }

        if (inMap != (key is not null))
        {
            throw Invalid(inMap ? $"a {kind} in a map needs a key attribute" : $"a {kind} outside a map cannot have a key attribute");
        }

        if (escapedKey is not null && key is null)
        {
            throw Invalid("escaped-key needs a key attribute");
        }

        if (key is not null)
        {
            WriteJsonText(builder, key, IsTrue(escapedKey));
            builder.Append(':');
        }

        switch (kind)
        {
            case "map":
            case "array":
                bool map = kind == "map";
                builder.Append(map ? '{' : '[');
                var keys = new HashSet<string>(StringComparer.Ordinal);
                bool first = true;
                foreach (XPathNode child in Children(element, model))
                {
                    if (child.Type is XPathNodeType.Comment or XPathNodeType.ProcessingInstruction)
                    {
                        continue;
                    }

                    if (child.Type == XPathNodeType.Text)
                    {
                        if (model.GetStringValue(child).Trim().Length != 0)
                        {
                            throw Invalid($"a {kind} cannot contain text");
                        }

                        continue;
                    }

                    if (map)
                    {
                        var childAttributes = new List<XPathNode>();
                        model.AddAttributes(child, childAttributes);
                        string? childKey = null;
                        bool childKeyEscaped = false;
                        foreach (XPathNode attribute in childAttributes)
                        {
                            if (model.GetNamespaceUri(attribute).Length == 0 && model.GetLocalName(attribute) == "key")
                            {
                                childKey = model.GetStringValue(attribute);
                            }
                            else if (model.GetNamespaceUri(attribute).Length == 0 && model.GetLocalName(attribute) == "escaped-key")
                            {
                                childKeyEscaped = IsTrue(model.GetStringValue(attribute));
                            }
                        }

                        if (childKey is not null && !keys.Add(childKeyEscaped ? Unescape(childKey, escape: false, fallback: null) : childKey))
                        {
                            throw Invalid($"the key '{childKey}' appears twice in a map");
                        }
                    }

                    if (!first)
                    {
                        builder.Append(',');
                    }

                    first = false;
                    if (indent)
                    {
                        builder.Append('\n').Append(' ', (depth + 1) * 2);
                    }

                    Write(builder, child, model, indent, depth + 1, inMap: map);
                }

                if (indent && !first)
                {
                    builder.Append('\n').Append(' ', depth * 2);
                }

                builder.Append(map ? '}' : ']');
                return;
            case "string":
                WriteJsonText(builder, LeafText(element, model, kind), IsTrue(escaped));
                return;
            case "number":
                string number = LeafText(element, model, kind);
                if (!Casts.TryParseDouble(number.Trim(), out double d) || double.IsNaN(d) || double.IsInfinity(d))
                {
                    throw Invalid($"'{number}' is not a valid JSON number");
                }

                builder.Append(DoubleValue.FormatDouble(d, isFloat: false));
                return;
            case "boolean":
                string text = LeafText(element, model, kind).Trim();
                builder.Append(text switch
                {
                    "true" or "1" => "true",
                    "false" or "0" => "false",
                    _ => throw Invalid($"'{text}' is not a valid boolean"),
                });
                return;
            case "null":
                if (LeafText(element, model, kind).Length != 0)
                {
                    throw Invalid("null must be empty");
                }

                builder.Append("null");
                return;
            default:
                throw Invalid($"'{kind}' is not a JSON element");
        }
    }

    private static bool IsTrue(string? value) => value is not null && value.Trim() is "true" or "1";

    private static string LeafText(XPathNode element, XPathModel model, string kind)
    {
        foreach (XPathNode child in Children(element, model))
        {
            if (child.Type == XPathNodeType.Element)
            {
                throw Invalid($"a {kind} cannot contain elements");
            }
        }

        return model.GetStringValue(element);
    }

    /// <summary>Writes a key or string; escaped text is checked (FOJS0007) and kept, other text is escaped.</summary>
    private static void WriteJsonText(StringBuilder builder, string text, bool escaped)
    {
        if (!escaped)
        {
            WriteString(builder, text);
            return;
        }

        builder.Append('"');
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\')
            {
                char e = i + 1 < text.Length ? text[i + 1] : '\0';
                if (e == 'u' && i + 6 <= text.Length && IsHex(text, i + 2, 4))
                {
                    builder.Append(text, i, 6);
                    i += 5;
                    continue;
                }

                if (e is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't'))
                {
                    throw XPath3Errors.Error("FOJS0007", $"xml-to-json(): '{text}' has an invalid JSON escape");
                }

                builder.Append(c).Append(e);
                i++;
                continue;
            }

            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '/': builder.Append("\\/"); break;
                default: AppendEscaped(builder, c); break;
            }
        }

        builder.Append('"');
    }
}
