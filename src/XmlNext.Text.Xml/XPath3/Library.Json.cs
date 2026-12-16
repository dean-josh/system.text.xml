using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>JSON (Functions and Operators 3.1 section 17.5), fn:serialize (14.6), fn:parse-xml and fn:parse-xml-fragment (14.4, 14.5).</summary>
internal static partial class FunctionLibrary
{
    private static readonly XmlDocumentOptions s_parseXmlOptions = new() { PreserveWhitespace = true, MaxDepth = Json.MaxDepth };

    private static void RegisterJson()
    {
        Fn("parse-json", [StrOpt], Any, (a, c) => a[0].Count == 0 ? Sequence.Empty : Json.ToXdm(Json.Parse(Str(a[0])), JsonOptions(null, c, "parse-json")));
        Fn("parse-json", [StrOpt, Map1], Any, (a, c) => a[0].Count == 0 ? Sequence.Empty : Json.ToXdm(Json.Parse(Str(a[0])), JsonOptions(MapArg(a[1]), c, "parse-json")));
        Fn("json-to-xml", [StrOpt], NodeOpt, (a, c) => a[0].Count == 0 ? Sequence.Empty : JsonToXml(Str(a[0]), null, c));
        Fn("json-to-xml", [StrOpt, Map1], NodeOpt, (a, c) => a[0].Count == 0 ? Sequence.Empty : JsonToXml(Str(a[0]), MapArg(a[1]), c));
        Fn("xml-to-json", [NodeOpt], StrOpt, (a, c) => a[0].Count == 0 ? Sequence.Empty : S(Json.FromXml(((NodeItem)a[0][0]).Node, c.Model, indent: false)));
        Fn("xml-to-json", [NodeOpt, Map1], StrOpt, (a, c) =>
        {
            bool indent = Option<BooleanValue>(MapArg(a[1]), "indent", "xml-to-json")?.Value ?? false;
            return a[0].Count == 0 ? Sequence.Empty : S(Json.FromXml(((NodeItem)a[0][0]).Node, c.Model, indent));
        });

        Fn("serialize", [Any], Str1, (a, c) => S(Serializer.Serialize(a[0], Serializer.ReadParameters(null), c.Model)));
        Fn("serialize", [Any, ItemOpt], Str1, (a, c) =>
        {
            MapItem? parameters = a[1].Count == 0 ? null : a[1][0] as MapItem
                ?? throw XPath3Errors.Type("serialize(): the parameters must be a map (output:serialization-parameters elements are not supported)");
            return S(Serializer.Serialize(a[0], Serializer.ReadParameters(parameters), c.Model));
        });

        Fn("parse-xml", [StrOpt], NodeOpt, (a, _) =>
        {
            if (a[0].Count == 0)
            {
                return Sequence.Empty;
            }

            try
            {
                return new NodeItem(MutableXPathModel.FromNode(XmlDocumentNode.Parse(Str(a[0]), s_parseXmlOptions)));
            }
            catch (Exception e) when (e is XmlException or InvalidOperationException or ArgumentException)
            {
                throw XPath3Errors.Error("FODC0006", $"parse-xml(): the string is not a well-formed XML document: {e.Message}");
            }
        });
        Fn("parse-xml-fragment", [StrOpt], NodeOpt, (a, _) => a[0].Count == 0 ? Sequence.Empty : ParseFragment(Str(a[0])));
    }

    private static Json.Options JsonOptions(MapItem? map, DynamicContext context, string function, bool toXml = false)
    {
        var options = new Json.Options { Duplicates = toXml ? "retain" : "use-first" };
        if (map is null)
        {
            return options;
        }

        Option<BooleanValue>(map, "liberal", function);
        if (Option<StringValue>(map, "duplicates", function) is { } duplicates)
        {
            bool valid = toXml ? duplicates.Value is "reject" or "use-first" or "retain" : duplicates.Value is "reject" or "use-first" or "use-last";
            options.Duplicates = valid
                ? duplicates.Value
                : throw XPath3Errors.Error("FOJS0005", $"{function}(): '{duplicates.Value}' is not a valid value of the option 'duplicates'");
        }

        options.Escape = Option<BooleanValue>(map, "escape", function)?.Value ?? false;
        if (Option<FunctionItem>(map, "fallback", function) is { } fallback)
        {
            if (options.Escape)
            {
                throw XPath3Errors.Error("FOJS0005", $"{function}(): the options 'escape' and 'fallback' cannot be used together");
            }

            options.Fallback = text => Str(CallFunction(fallback, context, function, new StringValue(text)).ExactlyOne("the result of the fallback function"));
        }

        if (toXml && (Option<BooleanValue>(map, "validate", function)?.Value ?? false))
        {
            throw XPath3Errors.Error("FOJS0004", "json-to-xml(): validation needs a schema-aware processor");
        }

        return options;
    }

    private static Sequence JsonToXml(string json, MapItem? map, DynamicContext context)
    {
        Json.Options options = JsonOptions(map, context, "json-to-xml", toXml: true);
        return new NodeItem(MutableXPathModel.FromNode(Json.ToXml(Json.Parse(json), options)));
    }

    private static Sequence ParseFragment(string text)
    {
        // A text declaration (<?xml version? encoding?>) may start an external entity.
        if (text.StartsWith("<?xml", StringComparison.Ordinal) && text.Length > 5 && char.IsWhiteSpace(text[5]))
        {
            int end = text.IndexOf("?>", StringComparison.Ordinal);
            if (end < 0)
            {
                throw XPath3Errors.Error("FODC0006", "parse-xml-fragment(): the text declaration is not closed");
            }

            text = text.Substring(end + 2);
        }

        XmlElementNode wrapper;
        try
        {
            // A document parse reads to the end, so text after a premature </fragment> is an error.
            wrapper = XmlDocumentNode.Parse("<fragment>" + text + "</fragment>", s_parseXmlOptions).DocumentElement
                ?? throw XPath3Errors.Error("FODC0006", "parse-xml-fragment(): the string is not a well-formed external entity");
        }
        catch (Exception e) when (e is XmlException or InvalidOperationException or ArgumentException)
        {
            throw XPath3Errors.Error("FODC0006", $"parse-xml-fragment(): the string is not a well-formed external entity: {e.Message}");
        }

        var children = new List<XmlNode>(wrapper.ChildNodes);
        wrapper.ChildNodes.Clear();
        var document = new XmlDocumentNode();
        foreach (XmlNode child in children)
        {
            document.ChildNodes.AddParsed(child);
        }

        return new NodeItem(MutableXPathModel.FromNode(document));
    }
}
