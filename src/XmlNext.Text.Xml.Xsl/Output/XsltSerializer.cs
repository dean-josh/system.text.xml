using System.Collections.Generic;
using System.IO;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.Output;

/// <summary>Writes a result tree with the xml, html or text output method (section 16).</summary>
internal static class XsltSerializer
{
    private static readonly HashSet<string> s_voidElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "basefont", "br", "col", "frame", "hr", "img", "input", "isindex", "link", "meta", "param",
    };

    private static readonly HashSet<string> s_inlineElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "acronym", "b", "basefont", "bdo", "big", "br", "button", "cite", "code", "dfn", "em", "font", "i", "img", "input",
        "kbd", "label", "q", "s", "samp", "select", "small", "span", "strike", "strong", "sub", "sup", "textarea", "tt", "u", "var",
    };

    private static readonly HashSet<string> s_booleanAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "checked", "compact", "declare", "defer", "disabled", "ismap", "multiple", "nohref", "noresize", "noshade", "nowrap", "readonly", "selected",
    };

    private static readonly HashSet<string> s_uriAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "action", "archive", "background", "cite", "classid", "codebase", "data", "datasrc", "for", "href", "longdesc", "profile", "src", "usemap",
    };

    /// <summary>The settings with the method decided: html when the first element is <c>html</c> (no namespace) and no text comes before it.</summary>
    public static XsltOutputSettings Effective(XsltOutputSettings settings, ResultTree result)
    {
        if (settings.Method is not null)
        {
            return settings;
        }

        XsltOutputSettings effective = settings.Clone();
        effective.Method = XsltOutputMethod.Xml;
        foreach (XmlNode node in result.Document.ChildNodes)
        {
            if (node is XmlTextNode text && !IsWhitespace(text.GetText()))
            {
                break;
            }

            if (node is XmlElementNode element)
            {
                if (element.Prefix.Length == 0 && element.GetNamespaceUri().Length == 0 && string.Equals(element.LocalName, "html", StringComparison.OrdinalIgnoreCase))
                {
                    effective.Method = XsltOutputMethod.Html;
                }

                break;
            }
        }

        return effective;
    }

    /// <summary>The encoding of <c>xsl:output</c> (UTF-8 by default; characters it cannot encode become character references).</summary>
    public static Encoding GetEncoding(string? name, out string encodingName)
    {
        if (string.IsNullOrEmpty(name) || string.Equals(name, "utf-8", StringComparison.OrdinalIgnoreCase))
        {
            encodingName = "utf-8";
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }

        try
        {
            Encoding encoding = Encoding.GetEncoding(name, new CharacterReferenceFallback(), DecoderFallback.ReplacementFallback);
            encodingName = name!;
            return encoding;
        }
        catch (ArgumentException)
        {
            encodingName = "utf-8";
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
    }

    /// <summary>The text of an xsl:message: the fragment as XML, without a declaration.</summary>
    public static string ToFragmentText(ResultTree result)
    {
        var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        var settings = new XsltOutputSettings { Method = XsltOutputMethod.Xml, OmitXmlDeclaration = true };
        Write(result, settings, writer, "utf-16");
        return writer.ToString();
    }

    public static void Write(ResultTree result, XsltOutputSettings settings, TextWriter writer, string encodingName)
    {
        var state = new State(result, settings, writer, encodingName);
        switch (settings.Method)
        {
            case XsltOutputMethod.Text:
                WriteText(result.Document, writer);
                break;
            case XsltOutputMethod.Html:
                state.WriteHtmlDocument();
                break;
            default:
                state.WriteXmlDocument();
                break;
        }
    }

    /// <summary>Writes the tree to a writer (its settings decide the format; text with disable-output-escaping is written raw).</summary>
    public static void WriteTo(ResultTree result, Utf8XmlWriter writer)
    {
        foreach (XmlNode node in result.Document.ChildNodes)
        {
            WriteNode(node, result, writer);
        }

        writer.Flush();
    }

    private static void WriteNode(XmlNode node, ResultTree result, Utf8XmlWriter writer)
    {
        switch (node)
        {
            case XmlTextNode text when result.DisabledEscaping.Contains(text):
                writer.WriteRawXml(text.GetText());
                break;
            case XmlElementNode element:
                writer.WriteStartElement(element.Name);
                foreach (KeyValuePair<string, string> attribute in element.Attributes)
                {
                    writer.WriteAttributeString(attribute.Key, attribute.Value);
                }

                foreach (XmlNode child in element.ChildNodes)
                {
                    WriteNode(child, result, writer);
                }

                writer.WriteEndElement();
                break;
            default:
                node.WriteTo(writer);
                break;
        }
    }

    private static void WriteText(XmlNode node, TextWriter writer)
    {
        switch (node)
        {
            case XmlTextNode or XmlCDataNode:
                writer.Write(node.GetText());
                break;
            case XmlElementNode element:
                foreach (XmlNode child in element.ChildNodes)
                {
                    WriteText(child, writer);
                }

                break;
            case XmlDocumentNode document:
                foreach (XmlNode child in document.ChildNodes)
                {
                    WriteText(child, writer);
                }

                break;
        }
    }

    private static bool IsWhitespace(string text)
    {
        foreach (char c in text)
        {
            if (c is not (' ' or '\t' or '\r' or '\n'))
            {
                return false;
            }
        }

        return true;
    }

    private sealed class State(ResultTree result, XsltOutputSettings settings, TextWriter writer, string encodingName)
    {
        private HashSet<string>? _cdataElements;
        private bool _wroteSomething;

        private bool Indenting => settings.Indent ?? settings.Method == XsltOutputMethod.Html;

        private HashSet<string> CDataElements => _cdataElements ??= new HashSet<string>(settings.CDataSectionElements, StringComparer.Ordinal);

        // -------------------------------------------------------------- xml

        public void WriteXmlDocument()
        {
            if (!settings.OmitXmlDeclaration)
            {
                writer.Write("<?xml version=\"");
                writer.Write(settings.Version ?? "1.0");
                writer.Write("\" encoding=\"");
                writer.Write(encodingName);
                writer.Write('"');
                if (settings.Standalone is { } standalone)
                {
                    writer.Write(standalone ? " standalone=\"yes\"" : " standalone=\"no\"");
                }

                writer.Write("?>");
                _wroteSomething = true;
            }

            bool doctypeWritten = false;
            bool indentChildren = Indenting && !HasText(result.Document.ChildNodes);
            foreach (XmlNode node in result.Document.ChildNodes)
            {
                if (node is XmlElementNode element && !doctypeWritten && settings.DoctypeSystem is { } system)
                {
                    NewLineIfIndenting(indentChildren, 0);
                    writer.Write("<!DOCTYPE ");
                    writer.Write(element.Name);
                    WriteIds(settings.DoctypePublic, system);
                    writer.Write('>');
                    doctypeWritten = true;
                }

                WriteXml(node, 0, indentChildren);
            }
        }

        private void WriteIds(string? publicId, string? systemId)
        {
            if (publicId is not null)
            {
                writer.Write(" PUBLIC \"");
                writer.Write(publicId);
                writer.Write('"');
                if (systemId is not null)
                {
                    writer.Write(" \"");
                    writer.Write(systemId);
                    writer.Write('"');
                }
            }
            else if (systemId is not null)
            {
                writer.Write(" SYSTEM \"");
                writer.Write(systemId);
                writer.Write('"');
            }
        }

        private void NewLineIfIndenting(bool indent, int depth)
        {
            if (indent && _wroteSomething)
            {
                writer.Write(writer.NewLine);
                for (int i = 0; i < depth; i++)
                {
                    writer.Write("  ");
                }
            }

            _wroteSomething = true;
        }

        private static bool HasText(XmlNodeCollection children)
        {
            foreach (XmlNode child in children)
            {
                if (child is XmlTextNode or XmlCDataNode)
                {
                    return true;
                }
            }

            return false;
        }

        private void WriteXml(XmlNode node, int depth, bool indent)
        {
            switch (node)
            {
                case XmlElementNode element:
                    NewLineIfIndenting(indent, depth);
                    writer.Write('<');
                    writer.Write(element.Name);
                    WriteXmlAttributes(element);
                    XmlNodeCollection children = element.ChildNodes;
                    if (children.Count == 0)
                    {
                        writer.Write(" />");
                        return;
                    }

                    writer.Write('>');
                    bool indentChildren = indent && !HasText(children);
                    bool cdata = settings.CDataSectionElements.Count > 0 && CDataElements.Contains("{" + element.GetNamespaceUri() + "}" + element.LocalName);
                    foreach (XmlNode child in children)
                    {
                        if (cdata && child is XmlTextNode text && !result.DisabledEscaping.Contains(text))
                        {
                            WriteCData(text.GetText());
                        }
                        else
                        {
                            WriteXml(child, depth + 1, indentChildren);
                        }
                    }

                    if (indentChildren)
                    {
                        NewLineIfIndenting(true, depth);
                    }

                    writer.Write("</");
                    writer.Write(element.Name);
                    writer.Write('>');
                    break;
                case XmlTextNode text:
                    if (result.DisabledEscaping.Contains(text))
                    {
                        writer.Write(text.GetText());
                    }
                    else
                    {
                        WriteEscaped(text.GetText(), attribute: false);
                    }

                    _wroteSomething = true;
                    break;
                case XmlCDataNode cdataNode:
                    WriteCData(cdataNode.GetText());
                    break;
                case XmlCommentNode comment:
                    NewLineIfIndenting(indent, depth);
                    WriteComment(comment.GetText());
                    break;
                case XmlProcessingInstructionNode pi:
                    NewLineIfIndenting(indent, depth);
                    writer.Write("<?");
                    writer.Write(pi.Target);
                    if (pi.Data.Length > 0)
                    {
                        writer.Write(' ');
                        writer.Write(pi.Data.Replace("?>", "? >"));
                    }

                    writer.Write("?>");
                    break;
            }
        }

        private void WriteXmlAttributes(XmlElementNode element)
        {
            foreach (KeyValuePair<string, string> attribute in element.Attributes)
            {
                writer.Write(' ');
                writer.Write(attribute.Key);
                writer.Write("=\"");
                WriteEscaped(attribute.Value, attribute: true);
                writer.Write('"');
            }
        }

        private void WriteCData(string text)
        {
            writer.Write("<![CDATA[");
            writer.Write(text.Replace("]]>", "]]]]><![CDATA[>"));
            writer.Write("]]>");
            _wroteSomething = true;
        }

        private void WriteComment(string text)
        {
            text = text.Replace("--", "- -");
            if (text.EndsWith("-", StringComparison.Ordinal))
            {
                text += " ";
            }

            writer.Write("<!--");
            writer.Write(text);
            writer.Write("-->");
        }

        private void WriteEscaped(string text, bool attribute)
        {
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                string? escape = text[i] switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '"' when attribute => "&quot;",
                    '\t' when attribute => "&#x9;",
                    '\n' when attribute => "&#xA;",
                    '\r' => "&#xD;",
                    _ => null,
                };

                if (escape is not null)
                {
                    writer.Write(text.Substring(start, i - start));
                    writer.Write(escape);
                    start = i + 1;
                }
            }

            writer.Write(text.Substring(start));
        }

        // -------------------------------------------------------------- html (section 16.2)

        public void WriteHtmlDocument()
        {
            bool doctypeWritten = false;
            foreach (XmlNode node in result.Document.ChildNodes)
            {
                if (node is XmlElementNode && !doctypeWritten && (settings.DoctypePublic is not null || settings.DoctypeSystem is not null))
                {
                    writer.Write("<!DOCTYPE html");
                    WriteIds(settings.DoctypePublic, settings.DoctypeSystem);
                    writer.Write('>');
                    _wroteSomething = true;
                    doctypeWritten = true;
                }

                WriteHtml(node, 0, Indenting && !HasText(result.Document.ChildNodes), raw: false);
            }
        }

        private static bool IsHtmlElement(XmlElementNode element) => element.Prefix.Length == 0 && element.GetNamespaceUri().Length == 0;

        private void WriteHtml(XmlNode node, int depth, bool indent, bool raw)
        {
            switch (node)
            {
                case XmlElementNode element when !IsHtmlElement(element):
                    WriteXml(element, depth, indent);
                    break;
                case XmlElementNode element:
                    bool inline = s_inlineElements.Contains(element.LocalName);
                    NewLineIfIndenting(indent && !inline, depth);
                    writer.Write('<');
                    writer.Write(element.Name);
                    foreach (KeyValuePair<string, string> attribute in element.Attributes)
                    {
                        WriteHtmlAttribute(attribute.Key, attribute.Value);
                    }

                    writer.Write('>');
                    if (string.Equals(element.LocalName, "head", StringComparison.OrdinalIgnoreCase))
                    {
                        NewLineIfIndenting(indent, depth + 1);
                        writer.Write("<META http-equiv=\"Content-Type\" content=\"");
                        writer.Write(settings.MediaType ?? "text/html");
                        writer.Write("; charset=");
                        writer.Write(encodingName);
                        writer.Write("\">");
                    }

                    if (s_voidElements.Contains(element.LocalName))
                    {
                        return; // no content, no end tag
                    }

                    bool rawContent = string.Equals(element.LocalName, "script", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(element.LocalName, "style", StringComparison.OrdinalIgnoreCase);
                    // Indentation only between block elements: never inside inline or preformatted content.
                    bool indentChildren = indent && !inline && !rawContent && !HasText(element.ChildNodes) &&
                                          !string.Equals(element.LocalName, "pre", StringComparison.OrdinalIgnoreCase) &&
                                          !string.Equals(element.LocalName, "textarea", StringComparison.OrdinalIgnoreCase);
                    foreach (XmlNode child in element.ChildNodes)
                    {
                        WriteHtml(child, depth + 1, indentChildren, rawContent);
                    }

                    if (indentChildren && element.ChildNodes.Count > 0)
                    {
                        NewLineIfIndenting(true, depth);
                    }

                    writer.Write("</");
                    writer.Write(element.Name);
                    writer.Write('>');
                    break;
                case XmlTextNode text:
                    if (raw || result.DisabledEscaping.Contains(text))
                    {
                        writer.Write(text.GetText());
                    }
                    else
                    {
                        WriteHtmlText(text.GetText());
                    }

                    _wroteSomething = true;
                    break;
                case XmlProcessingInstructionNode pi:
                    NewLineIfIndenting(indent, depth);
                    writer.Write("<?");
                    writer.Write(pi.Target);
                    if (pi.Data.Length > 0)
                    {
                        writer.Write(' ');
                        writer.Write(pi.Data);
                    }

                    writer.Write('>');
                    break;
                default:
                    WriteXml(node, depth, indent);
                    break;
            }
        }

        private void WriteHtmlText(string text)
        {
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                string? escape = text[i] switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    _ => null,
                };

                if (escape is not null)
                {
                    writer.Write(text.Substring(start, i - start));
                    writer.Write(escape);
                    start = i + 1;
                }
            }

            writer.Write(text.Substring(start));
        }

        private void WriteHtmlAttribute(string name, string value)
        {
            writer.Write(' ');
            writer.Write(name);
            if (s_booleanAttributes.Contains(name) && string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
            {
                return; // minimized: selected="selected" is written selected
            }

            writer.Write("=\"");
            bool uri = s_uriAttributes.Contains(name);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '&' && !(i + 1 < value.Length && value[i + 1] == '{'))
                {
                    writer.Write("&amp;");
                }
                else if (c == '"')
                {
                    writer.Write("&quot;");
                }
                else if (uri && c > 0x7F)
                {
                    // Non-ASCII characters of URIs are escaped as UTF-8 (section 16.2).
                    int length = char.IsHighSurrogate(c) && i + 1 < value.Length ? 2 : 1;
                    foreach (byte b in Encoding.UTF8.GetBytes(value.Substring(i, length)))
                    {
                        writer.Write('%');
                        writer.Write(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
                    }

                    i += length - 1;
                }
                else
                {
                    writer.Write(c);
                }
            }

            writer.Write('"');
        }
    }

    /// <summary>Characters the output encoding cannot represent are written as character references.</summary>
    private sealed class CharacterReferenceFallback : EncoderFallback
    {
        public override int MaxCharCount => 10;

        public override EncoderFallbackBuffer CreateFallbackBuffer() => new Buffer();

        private sealed class Buffer : EncoderFallbackBuffer
        {
            private string _text = string.Empty;
            private int _index;

            public override int Remaining => _text.Length - _index;

            public override bool Fallback(char charUnknown, int index) => Set(charUnknown);

            public override bool Fallback(char charUnknownHigh, char charUnknownLow, int index) =>
                Set(char.ConvertToUtf32(charUnknownHigh, charUnknownLow));

            private bool Set(int codePoint)
            {
                _text = "&#" + codePoint.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";";
                _index = 0;
                return true;
            }

            public override char GetNextChar() => _index < _text.Length ? _text[_index++] : '\0';

            public override bool MovePrevious()
            {
                if (_index == 0)
                {
                    return false;
                }

                _index--;
                return true;
            }

            public override void Reset()
            {
                _text = string.Empty;
                _index = 0;
            }
        }
    }
}
