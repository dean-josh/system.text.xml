using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;

namespace XmlNext.Text.Xml.Xsl.V3;

internal sealed partial class Compiler3
{
    private readonly List<(Template3 Template, List<WithParam3> Params, XmlElementNode Element)> _calls = new();

    private static readonly HashSet<string> s_skipped = new(StringComparer.Ordinal) { "param", "context-item", "sort", "with-param", "fallback", "catch", "on-completion" };

    /// <summary>A sequence constructor: the instructions, literal result elements and text of an element's content.</summary>
    private Instr3[] CompileBody(XmlElementNode parent)
    {
        var body = new List<Instr3>();
        var kinds = new List<int>();
        int scope = _locals.Count;
        int slots = _nextSlot;
        bool preserve = PreservesSpace(parent);
        bool expand = ExpandText(parent);
        foreach (XmlNode node in parent.ChildNodes)
        {
            switch (node)
            {
                case XmlTextNode text:
                    string value = text.GetText();
                    if (preserve || value.Trim(s_whitespace).Length > 0)
                    {
                        body.Add(expand ? new TvtInstr3(CompileAvt(value, parent)) { Line = LineOf(parent) } : new TextInstr3(value, false) { Line = LineOf(parent) });
                        kinds.Add(ContentGroups.Normal);
                    }

                    break;
                case XmlCDataNode cdata:
                    body.Add(expand ? new TvtInstr3(CompileAvt(cdata.GetText(), parent)) : new TextInstr3(cdata.GetText(), false));
                    kinds.Add(ContentGroups.Normal);
                    break;
                case XmlElementNode element:
                    if (UseWhenFalse(element) || (IsXsl(element) && s_skipped.Contains(element.LocalName)))
                    {
                        break;
                    }

                    if (IsXsl(element, "on-empty") || IsXsl(element, "on-non-empty"))
                    {
                        XExpr? select = OptionalExpr(element, "select");
                        body.Add(select is not null ? new SequenceInstr3(select, []) : new BlockInstr3(CompileBody(element)));
                        kinds.Add(IsXsl(element, "on-empty") ? ContentGroups.OnEmpty : ContentGroups.OnNonEmpty);
                    }
                    else if (CompileInstruction(element) is { } instruction)
                    {
                        instruction.Line ??= LineOf(element);
                        body.Add(instruction);
                        kinds.Add(ContentGroups.Normal);
                    }

                    break;
            }
        }

        // The variables of this sequence constructor go out of scope (their slots can be reused).
        _locals.RemoveRange(scope, _locals.Count - scope);
        _nextSlot = slots;
        if (kinds.Exists(k => k != ContentGroups.Normal))
        {
            var parts = new List<(Instr3, int)>(body.Count);
            for (int i = 0; i < body.Count; i++)
            {
                parts.Add((body[i], kinds[i]));
            }

            return [new ContentGroups(parts)];
        }

        return body.ToArray();
    }

    /// <summary>[xsl:]expand-text: text value templates in the element's text (XSLT 3.0 section 5.6.2).</summary>
    private static bool ExpandText(XmlElementNode element)
    {
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            string? value = IsXsl(current) ? current.GetAttribute("expand-text") : FindXslAttribute(current, "expand-text");
            if (value is not null)
            {
                return value.Trim() is "yes" or "true" or "1";
            }
        }

        return false;
    }

    private static bool PreservesSpace(XmlElementNode element)
    {
        if (IsXsl(element, "text"))
        {
            return true;
        }

        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            if (current.GetAttribute("xml:space") is { } space)
            {
                return space == "preserve";
            }
        }

        return false;
    }

    private Instr3? CompileInstruction(XmlElementNode element)
    {
        if (!IsXsl(element))
        {
            return IsExtensionElement(element) ? CompileFallback(element, element.Name) : CompileLiteralElement(element);
        }

        switch (element.LocalName)
        {
            case "text":
                var text = new StringBuilder();
                foreach (XmlNode child in element.ChildNodes)
                {
                    if (child is XmlElementNode)
                    {
                        throw Error(element, "XTSE0010", "xsl:text can only contain text");
                    }

                    text.Append(child.GetText());
                }

                return ExpandText(element) && text.ToString() is var tvt && (tvt.IndexOf('{') >= 0 || tvt.IndexOf('}') >= 0)
                    ? new TvtInstr3(CompileAvt(tvt, element), YesNo(element, "disable-output-escaping"))
                    : new TextInstr3(text.ToString(), YesNo(element, "disable-output-escaping"));
            case "value-of":
                XExpr? valueSelect = OptionalExpr(element, "select");
                return new ValueOfInstr3(valueSelect, valueSelect is null ? CompileBody(element) : CheckEmpty(element), OptionalAvt(element, "separator"), YesNo(element, "disable-output-escaping"));
            case "sequence":
                XExpr? sequenceSelect = OptionalExpr(element, "select");
                return new SequenceInstr3(sequenceSelect, sequenceSelect is null ? CompileBody(element) : CheckEmpty(element));
            case "copy-of":
                CheckValidation(element);
                return new CopyOfInstr3(CompileExpr(Required(element, "select"), element), YesNo(element, "copy-namespaces", defaultValue: true));
            case "copy":
                CheckValidation(element);
                return new CopyInstr3(OptionalExpr(element, "select"), CompileBody(element), AttributeSets(element, "use-attribute-sets"), YesNo(element, "copy-namespaces", defaultValue: true));
            case "element":
                CheckValidation(element);
                return new ElementInstr3(
                    new ComputedName(CompileAvt(Required(element, "name"), element), OptionalAvt(element, "namespace"), XPathElementNamespaces(element), forAttribute: false),
                    AttributeSets(element, "use-attribute-sets"),
                    CompileBody(element));
            case "attribute":
                CheckValidation(element);
                XExpr? attributeSelect = OptionalExpr(element, "select");
                return new AttributeInstr3(
                    new ComputedName(CompileAvt(Required(element, "name"), element), OptionalAvt(element, "namespace"), Namespaces(element), forAttribute: true),
                    attributeSelect,
                    attributeSelect is null ? CompileBody(element) : CheckEmpty(element),
                    OptionalAvt(element, "separator"));
            case "comment":
                XExpr? commentSelect = OptionalExpr(element, "select");
                return new CommentInstr3(commentSelect, commentSelect is null ? CompileBody(element) : CheckEmpty(element));
            case "processing-instruction":
                XExpr? piSelect = OptionalExpr(element, "select");
                return new ProcessingInstructionInstr3(CompileAvt(Required(element, "name"), element), piSelect, piSelect is null ? CompileBody(element) : CheckEmpty(element));
            case "namespace":
                XExpr? nsSelect = OptionalExpr(element, "select");
                return new NamespaceInstr3(CompileAvt(Required(element, "name"), element), nsSelect, nsSelect is null ? CompileBody(element) : CheckEmpty(element));
            case "if":
                return new IfInstr3(CompileExpr(Required(element, "test"), element), CompileBody(element));
            case "choose":
                return CompileChoose(element);
            case "variable":
                QName variableName = ResolveQName(element, Required(element, "name"));
                SequenceType? variableType = CompileType(element);
                XExpr? variableSelect = OptionalExpr(element, "select");
                Instr3[] variableBody = variableSelect is null ? CompileBody(element) : CheckEmpty(element);
                int slot = Declare(variableName); // in scope for the following siblings only
                return new VariableInstr3(slot, variableSelect, variableBody, variableType, variableName.ToString());
            case "apply-templates":
                return CompileApplyTemplates(element);
            case "call-template":
                QName templateName = ResolveQName(element, Required(element, "name"));
                Template3 template = _program.NamedTemplates.TryGetValue(templateName, out Template3? t)
                    ? t
                    : throw Error(element, "XTSE0650", $"there is no template named {templateName}");
                List<WithParam3> callParams = CompileWithParams(element);
                _calls.Add((template, callParams, element));
                return new CallTemplateInstr3(template, callParams);
            case "apply-imports":
                return new NextMatchInstr3(imports: true, CompileWithParams(element));
            case "next-match":
                return new NextMatchInstr3(imports: false, CompileWithParams(element));
            case "for-each":
                return new ForEachInstr3(CompileExpr(Required(element, "select"), element), CompileSorts(element), CompileBody(element));
            case "for-each-group":
                return CompileForEachGroup(element);
            case "perform-sort":
                XExpr? sortSelect = OptionalExpr(element, "select");
                return new PerformSortInstr3(sortSelect, CompileSorts(element), CompileBody(element));
            case "message":
                XExpr? messageSelect = OptionalExpr(element, "select");
                return new MessageInstr3(messageSelect, CompileBody(element), OptionalAvt(element, "terminate"), OptionalAvt(element, "error-code"), Namespaces(element));
            case "analyze-string":
                return CompileAnalyzeString(element);
            case "document":
                CheckValidation(element);
                return new DocumentInstr3(CompileBody(element));
            case "result-document":
                CheckValidation(element);
                var overrides = new Dictionary<string, Avt>(StringComparer.Ordinal);
                foreach (string attribute in new[] { "method", "indent", "omit-xml-declaration", "encoding", "media-type", "doctype-public", "doctype-system", "standalone" })
                {
                    if (OptionalAvt(element, attribute) is { } avt)
                    {
                        overrides[attribute] = avt;
                    }
                }

                return new ResultDocumentInstr3(OptionalAvt(element, "href"), element.GetAttribute("format") is { } format ? ResolveQName(element, format) : null, overrides, CompileBody(element));
            case "number":
                return CompileNumber(element);
            case "fallback":
                return null;
            case "iterate":
                return CompileIterate(element);
            case "map":
                return new MapInstr3(CompileBody(element));
            case "map-entry":
                XExpr? entrySelect = OptionalExpr(element, "select");
                return new MapEntryInstr3(CompileExpr(Required(element, "key"), element), entrySelect, entrySelect is null ? CompileBody(element) : CheckEmpty(element));
            case "source-document":
                if (YesNo(element, "streamable"))
                {
                    throw Error(element, "XTSE3430", "streaming is not supported (use streamable=\"no\")");
                }

                return new SourceDocumentInstr3(CompileAvt(Required(element, "href"), element), CompileBody(element));
            case "merge":
                return CompileMerge(element);
            case "next-iteration":
                return new NextIterationInstr3(CompileWithParams(element));
            case "break":
                XExpr? breakSelect = OptionalExpr(element, "select");
                return new BreakInstr3(breakSelect, breakSelect is null ? CompileBody(element) : CheckEmpty(element));
            case "try":
                return CompileTry(element);
            case "where-populated":
                return new WherePopulatedInstr3(CompileBody(element));
            case "assert":
                XExpr? assertSelect = OptionalExpr(element, "select");
                return new AssertInstr3(CompileExpr(Required(element, "test"), element), assertSelect, assertSelect is null ? CompileBody(element) : CheckEmpty(element), OptionalAvt(element, "error-code"), Namespaces(element));
            case "evaluate":
                XPathNamespaces(element).TryGetValue(string.Empty, out string? evaluateDefault);
                return new EvaluateInstr3(CompileExpr(Required(element, "xpath"), element), OptionalExpr(element, "context-item"), CompileWithParams(element), Namespaces(element), evaluateDefault);
            default:
                return CompileFallback(element, element.Name);
        }
    }

    private void CheckValidation(XmlElementNode element)
    {
        string? validation = element.GetAttribute("validation");
        if (validation is "strict" or "lax" || element.GetAttribute("type") is not null)
        {
            throw Error(element, "XTSE1660", $"{element.Name}: validation needs a schema-aware processor");
        }
    }

    /// <summary>An instruction this processor does not know: its xsl:fallback children (an error only when it runs).</summary>
    private Instr3 CompileFallback(XmlElementNode element, string name)
    {
        List<Instr3>? fallback = null;
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (IsXsl(child, "fallback"))
            {
                (fallback ??= new List<Instr3>()).AddRange(CompileBody(child));
            }
        }

        if (fallback is null && IsXsl(element) && !ForwardsCompatible(element))
        {
            throw Error(element, "XTSE0010", $"{name} is not a supported XSLT instruction");
        }

        return new UnknownInstr3(name, fallback?.ToArray());
    }

    private bool IsExtensionElement(XmlElementNode element)
    {
        string uri = element.GetNamespaceUri();
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            string? prefixes = IsXsl(current) ? current.GetAttribute("extension-element-prefixes") : FindXslAttribute(current, "extension-element-prefixes");
            if (prefixes is null)
            {
                continue;
            }

            foreach (string prefix in prefixes.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                string? declared = prefix == "#default" ? (Namespaces(current).TryGetValue(string.Empty, out string? d) ? d : null) : Namespaces(current).TryGetValue(prefix, out string? u) ? u : null;
                if (declared == uri)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The namespaces xsl:element resolves an unprefixed name with: the default namespace of the element.</summary>
    private IReadOnlyDictionary<string, string> XPathElementNamespaces(XmlElementNode element) => Namespaces(element);

    private List<QName> AttributeSets(XmlElementNode element, string attribute)
    {
        var sets = new List<QName>();
        string? value = IsXsl(element) ? element.GetAttribute(attribute) : FindXslAttribute(element, attribute);
        if (value is not null)
        {
            foreach (string name in value.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                QName q = ResolveQName(element, name);
                sets.Add(q);
                _attributeSetUses.Add((q, element));
            }
        }

        return sets;
    }

    private ChooseInstr3 CompileChoose(XmlElementNode element)
    {
        var whens = new List<(XExpr, Instr3[])>();
        Instr3[]? otherwise = null;
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (IsXsl(child, "when"))
            {
                if (otherwise is not null)
                {
                    throw Error(child, "XTSE0010", "xsl:when cannot follow xsl:otherwise");
                }

                whens.Add((CompileExpr(Required(child, "test"), child), CompileBody(child)));
            }
            else if (IsXsl(child, "otherwise"))
            {
                otherwise = CompileBody(child);
            }
            else if (!IsXsl(child, "fallback"))
            {
                throw Error(child, "XTSE0010", "xsl:choose can only contain xsl:when and xsl:otherwise");
            }
        }

        if (whens.Count == 0)
        {
            throw Error(element, "XTSE0010", "xsl:choose needs at least one xsl:when");
        }

        return new ChooseInstr3(whens, otherwise);
    }

    private List<Sort3> CompileSorts(XmlElementNode element)
    {
        var sorts = new List<Sort3>();
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (!IsXsl(child, "sort"))
            {
                continue;
            }

            XExpr? select = OptionalExpr(child, "select");
            sorts.Add(new Sort3(
                select is null && !HasContent(child) ? CompileExpr(".", child) : select,
                select is null ? CompileBody(child) : CheckEmpty(child),
                OptionalAvt(child, "order"),
                OptionalAvt(child, "data-type"),
                OptionalAvt(child, "lang"),
                OptionalAvt(child, "case-order"),
                OptionalAvt(child, "collation")));
        }

        return sorts;
    }

    private List<WithParam3> CompileWithParams(XmlElementNode element)
    {
        var parameters = new List<WithParam3>();
        var names = new HashSet<QName>();
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (!IsXsl(child, "with-param"))
            {
                continue;
            }

            QName name = ResolveQName(child, Required(child, "name"));
            if (!names.Add(name))
            {
                throw Error(child, "XTSE0670", $"the parameter {name} is passed twice");
            }

            XExpr? select = OptionalExpr(child, "select");
            parameters.Add(new WithParam3(name, select, select is null ? CompileBody(child) : CheckEmpty(child), CompileType(child), YesNo(child, "tunnel")));
        }

        return parameters;
    }

    private ApplyTemplatesInstr3 CompileApplyTemplates(XmlElementNode element)
    {
        QName? mode = null;
        bool current = false;
        if (element.GetAttribute("mode") is { } text)
        {
            text = text.Trim();
            if (text == "#current")
            {
                current = true;
            }
            else
            {
                mode = text is "#default" or "#unnamed" ? QName.None : ResolveQName(element, text);
                _modeNames.Add(mode.Value);
            }
        }

        return new ApplyTemplatesInstr3(OptionalExpr(element, "select"), mode, current, CompileSorts(element), CompileWithParams(element));
    }

    private ForEachGroupInstr3 CompileForEachGroup(XmlElementNode element)
    {
        XExpr select = CompileExpr(Required(element, "select"), element);
        XExpr? groupBy = OptionalExpr(element, "group-by");
        XExpr? groupAdjacent = OptionalExpr(element, "group-adjacent");
        Pattern3? startingWith = element.GetAttribute("group-starting-with") is { } s ? CompilePattern(s, element) : null;
        Pattern3? endingWith = element.GetAttribute("group-ending-with") is { } e ? CompilePattern(e, element) : null;
        int count = (groupBy is null ? 0 : 1) + (groupAdjacent is null ? 0 : 1) + (startingWith is null ? 0 : 1) + (endingWith is null ? 0 : 1);
        if (count != 1)
        {
            throw Error(element, "XTSE1080", "xsl:for-each-group needs exactly one of group-by, group-adjacent, group-starting-with and group-ending-with");
        }

        if (element.GetAttribute("collation") is { } collation && collation != FunctionLibrary.CodepointCollation)
        {
            throw Error(element, "XTDE1110", $"the collation '{collation}' is not supported");
        }

        return new ForEachGroupInstr3(select, groupBy, groupAdjacent, startingWith, endingWith, YesNo(element, "composite"), CompileSorts(element), CompileBody(element));
    }

    private AnalyzeStringInstr3 CompileAnalyzeString(XmlElementNode element)
    {
        Instr3[]? matching = null, nonMatching = null;
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (IsXsl(child, "matching-substring"))
            {
                matching = CompileBody(child);
            }
            else if (IsXsl(child, "non-matching-substring"))
            {
                nonMatching = CompileBody(child);
            }
            else if (!IsXsl(child, "fallback"))
            {
                throw Error(child, "XTSE0010", "xsl:analyze-string can only contain xsl:matching-substring, xsl:non-matching-substring and xsl:fallback");
            }
        }

        if (matching is null && nonMatching is null)
        {
            throw Error(element, "XTSE1130", "xsl:analyze-string needs xsl:matching-substring or xsl:non-matching-substring");
        }

        return new AnalyzeStringInstr3(CompileExpr(Required(element, "select"), element), CompileAvt(Required(element, "regex"), element), OptionalAvt(element, "flags"), matching, nonMatching);
    }

    private NumberInstr3 CompileNumber(XmlElementNode element)
    {
        string level = element.GetAttribute("level")?.Trim() ?? "single";
        if (level is not ("single" or "multiple" or "any"))
        {
            throw Error(element, "XTSE0020", $"'{level}' is not a valid level of xsl:number");
        }

        return new NumberInstr3(
            OptionalExpr(element, "value"),
            OptionalExpr(element, "select"),
            level,
            element.GetAttribute("count") is { } count ? CompilePattern(count, element) : null,
            element.GetAttribute("from") is { } from ? CompilePattern(from, element) : null,
            OptionalAvt(element, "format") ?? Avt.Constant("1"),
            OptionalAvt(element, "grouping-separator"),
            OptionalAvt(element, "grouping-size"),
            OptionalAvt(element, "start-at"));
    }

    // ------------------------------------------------------------------ literal result elements

    private Instr3 CompileLiteralElement(XmlElementNode element)
    {
        string uri = element.GetNamespaceUri();
        string prefix = element.Prefix;
        if (_aliases.TryGetValue(uri, out var alias))
        {
            prefix = alias.Prefix;
            uri = alias.NamespaceUri;
        }

        var excluded = ExcludedNamespaces(element);
        var namespaces = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, string> ns in Namespaces(element))
        {
            if (ns.Value == XslNamespace || excluded.Contains(ns.Value) || ns.Key == "xml")
            {
                continue;
            }

            if (_aliases.TryGetValue(ns.Value, out var a))
            {
                namespaces.Add(new KeyValuePair<string, string>(a.Prefix, a.NamespaceUri));
            }
            else
            {
                namespaces.Add(ns);
            }
        }

        var attributes = new List<(string, string, string, Avt)>();
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            string name = attribute.Key;
            if (name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal))
            {
                continue;
            }

            int colon = name.IndexOf(':');
            string attributePrefix = colon < 0 ? string.Empty : name.Substring(0, colon);
            string local = colon < 0 ? name : name.Substring(colon + 1);
            string attributeUri = colon < 0 ? string.Empty : attributePrefix == "xml" ? XmlConstants.XmlNamespace : element.LookupNamespace(attributePrefix) ?? string.Empty;
            if (attributeUri == XslNamespace)
            {
                continue; // xsl:use-attribute-sets, xsl:version and the other standard attributes
            }

            if (_aliases.TryGetValue(attributeUri, out var attributeAlias))
            {
                attributePrefix = attributeAlias.Prefix;
                attributeUri = attributeAlias.NamespaceUri;
            }

            attributes.Add((attributePrefix, local, attributeUri, CompileAvt(attribute.Value, element)));
        }

        List<QName> sets = AttributeSets(element, "use-attribute-sets");
        return new LiteralElementInstr3(prefix, element.LocalName, uri, namespaces, attributes, sets, CompileBody(element)) { Line = LineOf(element) };
    }

    /// <summary>The namespace URIs [xsl:]exclude-result-prefixes and [xsl:]extension-element-prefixes remove from literal result elements.</summary>
    private HashSet<string> ExcludedNamespaces(XmlElementNode element)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal) { XslNamespace };
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            foreach (string attribute in new[] { "exclude-result-prefixes", "extension-element-prefixes" })
            {
                string? value = IsXsl(current) ? current.GetAttribute(attribute) : FindXslAttribute(current, attribute);
                if (value is null)
                {
                    continue;
                }

                foreach (string prefix in value.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (prefix == "#all")
                    {
                        foreach (string uri in Namespaces(current).Values)
                        {
                            excluded.Add(uri);
                        }
                    }
                    else if (prefix == "#default")
                    {
                        if (Namespaces(current).TryGetValue(string.Empty, out string? d))
                        {
                            excluded.Add(d);
                        }
                    }
                    else if (Namespaces(current).TryGetValue(prefix, out string? uri))
                    {
                        excluded.Add(uri);
                    }
                    else
                    {
                        throw Error(current, "XTSE0808", $"the excluded prefix '{prefix}' is not declared");
                    }
                }
            }
        }

        return excluded;
    }
}

internal sealed partial class Compiler3
{
    private IterateInstr3 CompileIterate(XmlElementNode element)
    {
        XExpr select = CompileExpr(Required(element, "select"), element);
        int scope = _locals.Count;
        int slots = _nextSlot;
        var parameters = new List<Param3>();
        XExpr? completionSelect = null;
        Instr3[]? completion = null;
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (IsXsl(child, "param"))
            {
                parameters.Add(CompileParam(child));
            }
        }

        Instr3[] body = CompileBody(element);
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (IsXsl(child, "on-completion"))
            {
                completionSelect = OptionalExpr(child, "select");
                completion = completionSelect is null ? CompileBody(child) : CheckEmpty(child);
            }
        }

        _locals.RemoveRange(scope, _locals.Count - scope);
        _nextSlot = slots;
        return new IterateInstr3(select, parameters, body, completionSelect, completion);
    }

    private TryInstr3 CompileTry(XmlElementNode element)
    {
        XExpr? select = OptionalExpr(element, "select");
        Instr3[] body = select is null ? CompileBody(element) : [];
        if (select is not null && CompileBody(element).Length > 0)
        {
            throw Error(element, "XTSE3140", "xsl:try has both a select attribute and content");
        }

        int scope = _locals.Count;
        int slots = _nextSlot;
        string[] names = ["code", "description", "value", "module", "line-number", "column-number", "additional"];
        var errorSlots = new int[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            errorSlots[i] = Declare(new QName(TryInstr3.ErrNamespace, names[i]));
        }

        var catches = new List<Catch3>();
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (!IsXsl(child, "catch"))
            {
                continue;
            }

            var tests = new List<(string?, string?)>();
            foreach (string test in (child.GetAttribute("errors") ?? "*").Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                if (test == "*")
                {
                    tests.Add((null, null));
                }
                else if (test.StartsWith("*:", StringComparison.Ordinal))
                {
                    tests.Add((null, test.Substring(2)));
                }
                else if (test.EndsWith(":*", StringComparison.Ordinal))
                {
                    string prefix = test.Substring(0, test.Length - 2);
                    tests.Add((prefix == "err" && !Namespaces(child).ContainsKey("err") ? TryInstr3.ErrNamespace : ResolveQName(child, prefix + ":x").NamespaceUri, null));
                }
                else if (test.StartsWith("Q{", StringComparison.Ordinal) && test.EndsWith("}*", StringComparison.Ordinal))
                {
                    tests.Add((test.Substring(2, test.Length - 4), null));
                }
                else
                {
                    QName name = test.StartsWith("err:", StringComparison.Ordinal) && !Namespaces(child).ContainsKey("err")
                        ? new QName(TryInstr3.ErrNamespace, test.Substring(4))
                        : ResolveQName(child, test);
                    tests.Add((name.NamespaceUri, name.LocalName));
                }
            }

            XExpr? catchSelect = OptionalExpr(child, "select");
            catches.Add(new Catch3(tests, catchSelect, catchSelect is null ? CompileBody(child) : CheckEmpty(child)));
        }

        _locals.RemoveRange(scope, _locals.Count - scope);
        _nextSlot = slots;
        if (catches.Count == 0)
        {
            throw Error(element, "XTSE0010", "xsl:try needs at least one xsl:catch");
        }

        return new TryInstr3(select, body, catches, errorSlots);
    }
}

internal sealed partial class Compiler3
{
    private MergeInstr3 CompileMerge(XmlElementNode element)
    {
        var sources = new List<MergeSource3>();
        Instr3[]? action = null;
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (IsXsl(child, "merge-source"))
            {
                if (YesNo(child, "streamable"))
                {
                    throw Error(child, "XTSE3430", "streaming is not supported (use streamable=\"no\")");
                }

                var keys = new List<Sort3>();
                foreach (XmlElementNode key in ChildElements(child))
                {
                    if (!IsXsl(key, "merge-key"))
                    {
                        continue;
                    }

                    XExpr? select = OptionalExpr(key, "select");
                    keys.Add(new Sort3(
                        select is null && !HasContent(key) ? CompileExpr(".", key) : select,
                        select is null ? CompileBody(key) : CheckEmpty(key),
                        OptionalAvt(key, "order"),
                        OptionalAvt(key, "data-type"),
                        OptionalAvt(key, "lang"),
                        OptionalAvt(key, "case-order"),
                        OptionalAvt(key, "collation")));
                }

                if (keys.Count == 0)
                {
                    throw Error(child, "XTSE0010", "xsl:merge-source needs at least one xsl:merge-key");
                }

                sources.Add(new MergeSource3(
                    child.GetAttribute("name"),
                    OptionalExpr(child, "for-each-item"),
                    OptionalExpr(child, "for-each-source"),
                    CompileExpr(Required(child, "select"), child),
                    YesNo(child, "sort-before-merge"),
                    keys));
            }
            else if (IsXsl(child, "merge-action"))
            {
                action = CompileBody(child);
            }
            else if (!IsXsl(child, "fallback"))
            {
                throw Error(child, "XTSE0010", "xsl:merge can only contain xsl:merge-source, xsl:merge-action and xsl:fallback");
            }
        }

        if (sources.Count == 0 || action is null)
        {
            throw Error(element, "XTSE0010", "xsl:merge needs xsl:merge-source and xsl:merge-action");
        }

        return new MergeInstr3(sources, action);
    }
}
