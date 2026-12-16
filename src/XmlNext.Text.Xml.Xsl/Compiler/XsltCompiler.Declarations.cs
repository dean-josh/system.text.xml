using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Xsl.Compiler;

internal sealed partial class XsltCompiler
{
    // ------------------------------------------------------------------ phase 2: declarations by name

    private void Declare()
    {
        // Lowest precedence first, so a later (higher) declaration replaces an earlier one.
        var ordered = new List<Declaration>(_declarations.Count);
        var indexed = new List<(Declaration Declaration, int Index)>();
        for (int i = 0; i < _declarations.Count; i++)
        {
            indexed.Add((_declarations[i], i));
        }

        indexed.Sort((a, b) => a.Declaration.Precedence != b.Declaration.Precedence ? a.Declaration.Precedence.CompareTo(b.Declaration.Precedence) : a.Index.CompareTo(b.Index));
        foreach (var item in indexed)
        {
            ordered.Add(item.Declaration);
        }
        var globalPrecedence = new Dictionary<QName, Declaration>();
        var namedPrecedence = new Dictionary<QName, Declaration>();
        var outputPrecedence = new Dictionary<string, int>(StringComparer.Ordinal);
        int spaceOrder = 0;
        var spaceRules = new List<(SpaceRule Rule, int Order)>();

        foreach (Declaration declaration in ordered)
        {
            XmlElementNode element = declaration.Element;
            if (declaration.IsSimplified)
            {
                var template = new TemplateRule { Mode = QName.None, Precedence = declaration.Precedence, MinImportPrecedence = declaration.MinImportPrecedence, Line = LineOf(element) };
                _templates.Add((template, declaration));
                continue;
            }

            string ns = element.GetNamespaceUri();
            if (ns != XslNamespace)
            {
                if (ns.Length == 0)
                {
                    throw Error(element, $"The top-level element '{element.Name}' is in no namespace: top-level elements must be XSLT declarations or in a namespace of their own.");
                }

                continue; // user-defined data elements are ignored
            }

            switch (element.LocalName)
            {
                case "template":
                    DeclareTemplate(declaration, namedPrecedence);
                    break;
                case "variable":
                case "param":
                    QName name = ResolveQName(element, Required(element, "name"));
                    if (globalPrecedence.TryGetValue(name, out Declaration? existing) && existing.Precedence == declaration.Precedence)
                    {
                        throw Error(element, $"The global variable or parameter '{name}' is declared twice.");
                    }

                    globalPrecedence[name] = declaration;
                    break;
                case "key":
                    _keys.Add((null, declaration, ResolveQName(element, Required(element, "name"))));
                    break;
                case "attribute-set":
                    DeclareAttributeSet(declaration);
                    break;
                case "decimal-format":
                    DeclareDecimalFormat(element);
                    break;
                case "output":
                    DeclareOutput(element, declaration.Precedence, outputPrecedence);
                    break;
                case "strip-space":
                case "preserve-space":
                    foreach (string test in Required(element, "elements").Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
                    {
                        spaceRules.Add((NameTest(element, test, element.LocalName == "strip-space", declaration.Precedence), spaceOrder++));
                    }

                    break;
                case "namespace-alias":
                    DeclareAlias(element, declaration.Precedence);
                    break;
                case "import":
                case "include":
                    throw Error(element, $"xsl:{element.LocalName} must come before the other top-level elements.");
                default:
                    if (!declaration.ForwardsCompatible)
                    {
                        throw Error(element, $"'{element.Name}' is not an XSLT 1.0 declaration.");
                    }

                    break; // forwards-compatible: unknown top-level elements are ignored
            }
        }

        foreach (Declaration declaration in globalPrecedence.Values)
        {
            XmlElementNode element = declaration.Element;
            var variable = new GlobalVariable
            {
                Name = ResolveQName(element, Required(element, "name")),
                IsParameter = element.LocalName == "param",
                Precedence = declaration.Precedence,
                Line = LineOf(element),
            };
            _globals[variable.Name] = (variable, _sheet.Globals.Count);
            _sheet.Globals.Add(variable);
        }

        spaceRules.Sort((a, b) =>
        {
            int c = b.Rule.Precedence.CompareTo(a.Rule.Precedence);
            if (c == 0)
            {
                c = b.Rule.Priority.CompareTo(a.Rule.Priority);
            }

            return c != 0 ? c : b.Order.CompareTo(a.Order);
        });
        foreach (var rule in spaceRules)
        {
            _sheet.SpaceRules.Add(rule.Rule);
        }
    }

    private static long? LineOf(XmlNode node) => node.TryGetLineInfo(out XmlLineInfo info) ? info.LineNumber : null;

    private void DeclareTemplate(Declaration declaration, Dictionary<QName, Declaration> namedPrecedence)
    {
        XmlElementNode element = declaration.Element;
        string? match = element.GetAttribute("match");
        string? nameText = element.GetAttribute("name");
        if (match is null && nameText is null)
        {
            throw Error(element, "xsl:template needs a 'match' or a 'name' attribute.");
        }

        if (match is null && (element.GetAttribute("mode") is not null || element.GetAttribute("priority") is not null))
        {
            throw Error(element, "An xsl:template without 'match' cannot have 'mode' or 'priority'.");
        }

        var template = new TemplateRule
        {
            Mode = element.GetAttribute("mode") is { } mode ? ResolveQName(element, mode) : QName.None,
            Precedence = declaration.Precedence,
            MinImportPrecedence = declaration.MinImportPrecedence,
            Line = LineOf(element),
        };

        if (nameText is not null)
        {
            QName name = ResolveQName(element, nameText);
            if (namedPrecedence.TryGetValue(name, out Declaration? existing) && existing.Precedence == declaration.Precedence)
            {
                throw Error(element, $"The template '{name}' is declared twice.");
            }

            namedPrecedence[name] = declaration;
            template.Name = name;
            _sheet.NamedTemplates[name] = template; // a higher precedence replaces it
        }

        _templates.Add((template, declaration));
    }

    private void DeclareAttributeSet(Declaration declaration)
    {
        XmlElementNode element = declaration.Element;
        QName name = ResolveQName(element, Required(element, "name"));
        if (!_sheet.AttributeSets.TryGetValue(name, out AttributeSet? set))
        {
            _sheet.AttributeSets[name] = set = new AttributeSet();
        }

        _attributeSetDeclarations.Add((set, declaration));
    }

    private void DeclareDecimalFormat(XmlElementNode element)
    {
        QName name = element.GetAttribute("name") is { } text ? ResolveQName(element, text) : QName.None;
        var format = new DecimalFormat();
        char Char(string attribute, char value)
        {
            string? text = element.GetAttribute(attribute);
            if (text is null)
            {
                return value;
            }

            return text.Length == 1 ? text[0] : throw Error(element, $"The '{attribute}' attribute of xsl:decimal-format must be one character.");
        }

        format.DecimalSeparator = Char("decimal-separator", format.DecimalSeparator);
        format.GroupingSeparator = Char("grouping-separator", format.GroupingSeparator);
        format.Infinity = element.GetAttribute("infinity") ?? format.Infinity;
        format.MinusSign = Char("minus-sign", format.MinusSign);
        format.NaN = element.GetAttribute("NaN") ?? format.NaN;
        format.Percent = Char("percent", format.Percent);
        format.PerMille = Char("per-mille", format.PerMille);
        format.ZeroDigit = Char("zero-digit", format.ZeroDigit);
        format.Digit = Char("digit", format.Digit);
        format.PatternSeparator = Char("pattern-separator", format.PatternSeparator);
        _sheet.DecimalFormats[name] = format;
    }

    /// <summary>Merges an xsl:output: each attribute of the highest import precedence wins; cdata-section-elements add up.</summary>
    private void DeclareOutput(XmlElementNode element, int precedence, Dictionary<string, int> set)
    {
        XsltOutputSettings output = _sheet.Output;
        bool Take(string attribute, out string value)
        {
            value = element.GetAttribute(attribute)!;
            if (value is null || (set.TryGetValue(attribute, out int existing) && existing > precedence))
            {
                return false;
            }

            set[attribute] = precedence;
            return true;
        }

        if (Take("method", out string method))
        {
            output.Method = method.Trim() switch
            {
                "xml" => XsltOutputMethod.Xml,
                "html" => XsltOutputMethod.Html,
                "text" => XsltOutputMethod.Text,
                { } other when other.IndexOf(':') > 0 => XsltOutputMethod.Xml, // a vendor method (QName): written as xml
                { } other => throw Error(element, $"'{other}' is not an output method."),
            };
        }

        if (Take("version", out string version))
        {
            output.Version = version;
        }

        if (Take("encoding", out string encoding))
        {
            output.Encoding = encoding;
        }

        if (Take("omit-xml-declaration", out _))
        {
            output.OmitXmlDeclaration = YesNo(element, "omit-xml-declaration");
        }

        if (Take("standalone", out _))
        {
            output.Standalone = YesNo(element, "standalone");
        }

        if (Take("doctype-public", out string publicId))
        {
            output.DoctypePublic = publicId;
        }

        if (Take("doctype-system", out string systemId))
        {
            output.DoctypeSystem = systemId;
        }

        if (Take("indent", out _))
        {
            output.Indent = YesNo(element, "indent");
        }

        if (Take("media-type", out string mediaType))
        {
            output.MediaType = mediaType;
        }

        if (element.GetAttribute("cdata-section-elements") is { } cdata)
        {
            var names = new List<string>(output.CDataSectionElements);
            foreach (string qname in cdata.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                QName name = ResolveQName(element, qname, useDefaultNamespace: true);
                names.Add("{" + name.NamespaceUri + "}" + name.LocalName);
            }

            output.CDataSectionElements = names;
        }
    }

    private SpaceRule NameTest(XmlElementNode element, string test, bool strip, int precedence)
    {
        if (test == "*")
        {
            return new SpaceRule(null, null, strip, precedence);
        }

        if (test.EndsWith(":*", StringComparison.Ordinal))
        {
            string prefix = test.Substring(0, test.Length - 2);
            return Namespaces(element).TryGetValue(prefix, out string? uri) && prefix.Length > 0
                ? new SpaceRule(uri, null, strip, precedence)
                : throw Error(element, $"The prefix '{prefix}' is not declared.");
        }

        QName name = ResolveQName(element, test);
        return new SpaceRule(name.NamespaceUri, name.LocalName, strip, precedence);
    }

    private void DeclareAlias(XmlElementNode element, int precedence)
    {
        string Uri(string prefix) => prefix == "#default"
            ? (Namespaces(element).TryGetValue(string.Empty, out string? defaultNs) ? defaultNs : string.Empty)
            : Namespaces(element).TryGetValue(prefix, out string? uri) ? uri : throw Error(element, $"The prefix '{prefix}' is not declared.");

        string stylesheetPrefix = Required(element, "stylesheet-prefix");
        string resultPrefix = Required(element, "result-prefix");
        string stylesheetUri = Uri(stylesheetPrefix);
        if (_aliases.TryGetValue(stylesheetUri, out var existing) && existing.Precedence > precedence)
        {
            return;
        }

        _aliases[stylesheetUri] = (resultPrefix == "#default" ? string.Empty : resultPrefix, Uri(resultPrefix), precedence);
    }

    // ------------------------------------------------------------------ phase 3: compiling

    private void CompileDeclarations()
    {
        foreach ((GlobalVariable variable, _) in _globals.Values)
        {
            Declaration declaration = FindGlobalDeclaration(variable);
            var scope = new LocalScope();
            XmlElementNode element = declaration.Element;
            if (element.GetAttribute("select") is { } select)
            {
                variable.Select = CompileExpression(select, element, scope, declaration.Module);
            }
            else
            {
                variable.Body = CompileBody(element, scope, declaration.Module, declaration.ForwardsCompatible);
            }

            variable.FrameSize = scope.FrameSize;
        }

        foreach ((TemplateRule template, Declaration declaration) in _templates)
        {
            CompileTemplate(template, declaration);
        }

        foreach (var key in _keys)
        {
            XmlElementNode element = key.Declaration.Element;
            var scope = new LocalScope();
            var definition = new KeyDefinition(
                CompilePattern(Required(element, "match"), element, key.Declaration.Module),
                CompileExpression(Required(element, "use"), element, scope, key.Declaration.Module));
            if (!_sheet.Keys.TryGetValue(key.Name, out List<KeyDefinition>? definitions))
            {
                _sheet.Keys[key.Name] = definitions = new List<KeyDefinition>();
            }

            definitions.Add(definition);
        }

        // Attribute sets were declared in precedence order: a later attribute of the same name replaces an earlier one when applied.
        foreach ((AttributeSet set, Declaration declaration) in _attributeSetDeclarations)
        {
            XmlElementNode element = declaration.Element;
            if (element.GetAttribute("use-attribute-sets") is { } uses)
            {
                set.UsedSets.AddRange(AttributeSetNames(element, uses));
            }

            var scope = new LocalScope();
            foreach (XmlNode node in element.ChildNodes)
            {
                if (node is XmlElementNode child)
                {
                    if (!IsXsl(child, "attribute"))
                    {
                        throw Error(child, "An xsl:attribute-set can only contain xsl:attribute.");
                    }

                    var instructions = new List<Instruction>();
                    CompileInstruction(child, scope, declaration.Module, instructions, declaration.ForwardsCompatible);
                    set.Attributes.AddRange(instructions);
                }
                else if (node is XmlTextNode text && !IsWhitespace(text.GetText()))
                {
                    throw Error(element, "An xsl:attribute-set can only contain xsl:attribute.");
                }
            }

            set.FrameSize = Math.Max(set.FrameSize, scope.FrameSize);
        }
    }

    private Declaration FindGlobalDeclaration(GlobalVariable variable)
    {
        foreach (Declaration declaration in _declarations)
        {
            XmlElementNode element = declaration.Element;
            if (!declaration.IsSimplified && declaration.Precedence == variable.Precedence &&
                (IsXsl(element, "variable") || IsXsl(element, "param")) &&
                ResolveQName(element, Required(element, "name")).Equals(variable.Name))
            {
                return declaration;
            }
        }

        throw new XsltException($"Internal error: the declaration of '{variable.Name}' is missing.");
    }

    private void CompileTemplate(TemplateRule template, Declaration declaration)
    {
        XmlElementNode element = declaration.Element;
        var scope = new LocalScope();
        if (declaration.IsSimplified)
        {
            var body = new List<Instruction>();
            CompileLiteralElement(element, scope, declaration.Module, body, declaration.ForwardsCompatible);
            template.Body = body.ToArray();
            template.FrameSize = scope.FrameSize;
            AddRules(template, CompilePattern("/", element, declaration.Module), null);
            return;
        }

        template.Body = CompileBody(element, scope, declaration.Module, declaration.ForwardsCompatible, allowParameters: true);
        template.FrameSize = scope.FrameSize;
        if (element.GetAttribute("match") is { } match)
        {
            double? priority = null;
            if (element.GetAttribute("priority") is { } priorityText)
            {
                if (!double.TryParse(priorityText.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value))
                {
                    throw Error(element, $"'{priorityText}' is not a priority (a number).");
                }

                priority = value;
            }

            AddRules(template, CompilePattern(match, element, declaration.Module), priority);
        }
    }

    private int _ruleOrder;
    private readonly Dictionary<QName, List<Rule>> _rules = new();

    private void AddRules(TemplateRule template, Pattern pattern, double? priority)
    {
        if (!_rules.TryGetValue(template.Mode, out List<Rule>? rules))
        {
            _rules[template.Mode] = rules = new List<Rule>();
        }

        foreach (PatternAlternative alternative in pattern.Alternatives)
        {
            rules.Add(new Rule(template, alternative, priority ?? alternative.DefaultPriority, _ruleOrder++));
        }
    }

    private void Finish()
    {
        foreach (KeyValuePair<QName, List<Rule>> mode in _rules)
        {
            _sheet.Modes[mode.Key] = new ModeRules(mode.Value);
        }

        foreach (CallTemplateInstruction call in _calls)
        {
            call.Template = _sheet.NamedTemplates.TryGetValue(call.Name, out TemplateRule? template)
                ? template
                : throw new XsltException($"xsl:call-template: there is no template named '{call.Name}'.");
        }

        foreach ((QName name, XmlElementNode element) in _attributeSetUses)
        {
            if (!_sheet.AttributeSets.ContainsKey(name))
            {
                throw Error(element, $"There is no attribute set named '{name}'.");
            }
        }

        // An attribute set must not use itself, directly or through others.
        var state = new Dictionary<AttributeSet, int>();
        foreach (KeyValuePair<QName, AttributeSet> set in _sheet.AttributeSets)
        {
            CheckCycles(set.Key, set.Value, state);
        }

        foreach ((QName name, XmlElementNode element) in _keyNameUses)
        {
            if (!_sheet.Keys.ContainsKey(name))
            {
                throw Error(element, $"key(): there is no key named '{name}'.");
            }
        }
    }

    private void CheckCycles(QName name, AttributeSet set, Dictionary<AttributeSet, int> state)
    {
        if (state.TryGetValue(set, out int s))
        {
            if (s == 1)
            {
                throw new XsltException($"The attribute set '{name}' uses itself.");
            }

            return;
        }

        state[set] = 1;
        foreach (QName used in set.UsedSets)
        {
            if (_sheet.AttributeSets.TryGetValue(used, out AttributeSet? usedSet))
            {
                CheckCycles(used, usedSet, state);
            }
            else
            {
                throw new XsltException($"There is no attribute set named '{used}'.");
            }
        }

        state[set] = 2;
    }

    private readonly List<(QName Name, XmlElementNode Element)> _keyNameUses = new();

    private static readonly char[] s_whitespace = [' ', '\t', '\r', '\n'];

    private QName[] AttributeSetNames(XmlElementNode element, string names)
    {
        var result = new List<QName>();
        foreach (string name in names.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
        {
            QName qname = ResolveQName(element, name);
            result.Add(qname);
            _attributeSetUses.Add((qname, element));
        }

        return result.ToArray();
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
}
