using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;
using XPath3DecimalFormat = XmlNext.Text.Xml.XPath3.DecimalFormat;

namespace XmlNext.Text.Xml.Xsl.V3;

internal sealed partial class Compiler3
{
    private readonly List<(Global3 Global, Declaration Declaration)> _globalDeclarations = new();
    private readonly List<(Function3 Function, Declaration Declaration)> _functionDeclarations = new();
    private readonly List<(QName Name, Declaration Declaration)> _keyDeclarations = new();
    private readonly List<(AttributeSet3 Set, Declaration Declaration)> _attributeSetDeclarations = new();
    private readonly Dictionary<string, int> _outputPrecedence = new(StringComparer.Ordinal);
    private readonly List<QName> _outputCharacterMaps = new();
    private readonly List<(QName Name, Declaration Declaration)> _accumulatorDeclarations = new();

    /// <summary>Registers every top-level declaration (the highest import precedence wins).</summary>
    private void Declare()
    {
        foreach (Declaration declaration in _declarations)
        {
            XmlElementNode element = declaration.Element;
            if (!IsXsl(element))
            {
                continue; // user data at the top level
            }

            switch (element.LocalName)
            {
                case "template":
                    var template = new Template3 { Precedence = declaration.Precedence, MinImportPrecedence = declaration.MinImportPrecedence, Line = LineOf(element) };
                    if (element.GetAttribute("name") is { } name)
                    {
                        QName q = ResolveQName(element, name);
                        if (_program.NamedTemplates.TryGetValue(q, out Template3? existing) && existing.Precedence == declaration.Precedence)
                        {
                            throw Error(element, "XTSE0660", $"two templates are named {q}");
                        }

                        if (existing is null || existing.Precedence < declaration.Precedence)
                        {
                            _program.NamedTemplates[q] = template;
                        }

                        template.Name = q;
                    }

                    if (element.GetAttribute("match") is null && template.Name is null)
                    {
                        throw Error(element, "XTSE0500", "xsl:template needs a match or a name attribute");
                    }

                    _templates.Add((template, declaration));
                    break;
                case "function":
                    DeclareFunction(element, declaration);
                    break;
                case "variable":
                case "param":
                    QName globalName = ResolveQName(element, Required(element, "name"));
                    if (_globals.TryGetValue(globalName, out Global3? other) && other.Precedence > declaration.Precedence)
                    {
                        break;
                    }

                    if (other is not null && other.Precedence == declaration.Precedence)
                    {
                        throw Error(element, "XTSE0630", $"two global variables are named ${globalName}");
                    }

                    var global = new Global3
                    {
                        Name = globalName,
                        IsParameter = element.LocalName == "param",
                        Required = element.LocalName == "param" && YesNo(element, "required"),
                        Precedence = declaration.Precedence,
                        Line = LineOf(element),
                    };
                    _globals[globalName] = global;
                    _globalDeclarations.Add((global, declaration));
                    break;
                case "key":
                    _keyDeclarations.Add((ResolveQName(element, Required(element, "name")), declaration));
                    break;
                case "output":
                    DeclareOutput(element, declaration.Precedence);
                    break;
                case "strip-space":
                case "preserve-space":
                    foreach (string test in Required(element, "elements").Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
                    {
                        _program.SpaceRules.Add(SpaceTest(element, test, element.LocalName == "strip-space", declaration.Precedence));
                    }

                    break;
                case "decimal-format":
                    DeclareDecimalFormat(element);
                    break;
                case "attribute-set":
                    QName setName = ResolveQName(element, Required(element, "name"));
                    if (!_program.AttributeSets.TryGetValue(setName, out AttributeSet3? set))
                    {
                        _program.AttributeSets[setName] = set = new AttributeSet3();
                    }

                    _attributeSetDeclarations.Add((set, declaration));
                    break;
                case "character-map":
                    DeclareCharacterMap(element);
                    break;
                case "namespace-alias":
                    string stylesheetPrefix = Required(element, "stylesheet-prefix");
                    string resultPrefix = Required(element, "result-prefix");
                    string aliased = AliasUri(element, stylesheetPrefix);
                    if (!_aliases.TryGetValue(aliased, out var alias) || alias.Precedence <= declaration.Precedence)
                    {
                        _aliases[aliased] = (resultPrefix == "#default" ? string.Empty : resultPrefix, AliasUri(element, resultPrefix), declaration.Precedence);
                    }

                    break;
                case "mode":
                    QName modeName = element.GetAttribute("name") is { } mn ? ResolveQName(element, mn) : QName.None;
                    _modeNames.Add(modeName);
                    if (element.GetAttribute("on-no-match") is { } onNoMatch)
                    {
                        _modeSettings[modeName] = onNoMatch.Trim() switch
                        {
                            "text-only-copy" => OnNoMatch.TextOnlyCopy,
                            "shallow-copy" => OnNoMatch.ShallowCopy,
                            "deep-copy" => OnNoMatch.DeepCopy,
                            "shallow-skip" => OnNoMatch.ShallowSkip,
                            "deep-skip" => OnNoMatch.DeepSkip,
                            "fail" => OnNoMatch.Fail,
                            { } bad => throw Error(element, "XTSE0020", $"'{bad}' is not a valid on-no-match value"),
                        };
                    }

                    break;
                case "initial-template":
                case "global-context-item":
                    break;
                case "accumulator":
                    _accumulatorDeclarations.Add((ResolveQName(element, Required(element, "name")), declaration));
                    break;
                case "import-schema":
                    throw Error(element, "XTSE1650", "xsl:import-schema needs a schema-aware processor");
                case "use-package":
                case "expose":
                case "accept":
                case "override":
                    throw Error(element, "XTSE0010", $"xsl:{element.LocalName} is not supported");
                case "include":
                case "import":
                    throw Error(element, "XTSE0170", $"xsl:{element.LocalName} must be at the start of the stylesheet");
                default:
                    if (!ForwardsCompatible(element))
                    {
                        throw Error(element, "XTSE0010", $"xsl:{element.LocalName} is not allowed at the top level");
                    }

                    break;
            }
        }

        if (_program.NamedTemplates.TryGetValue(new QName(XslNamespace, "initial-template"), out _))
        {
            _program.InitialTemplate = new QName(XslNamespace, "initial-template");
        }
    }

    private string AliasUri(XmlElementNode element, string prefix) =>
        prefix == "#default" ? (Namespaces(element).TryGetValue(string.Empty, out string? d) ? d : string.Empty)
        : Namespaces(element).TryGetValue(prefix, out string? uri) ? uri : throw Error(element, "XTSE0812", $"the prefix '{prefix}' is not declared");

    private static bool ForwardsCompatible(XmlElementNode element)
    {
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            string? version = IsXsl(current) ? current.GetAttribute("version") : FindXslAttribute(current, "version");
            if (version is not null)
            {
                return decimal.TryParse(version.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal v) && v > 3;
            }
        }

        return false;
    }

    private void DeclareFunction(XmlElementNode element, Declaration declaration)
    {
        QName name = ResolveQName(element, Required(element, "name"));
        if (name.NamespaceUri.Length == 0)
        {
            throw Error(element, "XTSE0740", $"the function {name.LocalName} must be in a namespace");
        }

        if (name.NamespaceUri is XslNamespace or StaticContext.FnNamespace or XsType.XsNamespace or StaticContext.MathNamespace or StaticContext.MapNamespace or StaticContext.ArrayNamespace)
        {
            throw Error(element, "XTSE0080", $"the function {name} is in a reserved namespace");
        }

        var function = new Function3 { Name = name, As = CompileType(element), Line = LineOf(element) };
        var types = new List<SequenceType>();
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (!IsXsl(child, "param"))
            {
                break;
            }

            var parameter = new Param3 { Name = ResolveQName(child, Required(child, "name")), Slot = function.Params.Count, As = CompileType(child) };
            if (child.GetAttribute("select") is not null || HasContent(child))
            {
                throw Error(child, "XTSE0760", "a parameter of xsl:function cannot have a default value");
            }

            function.Params.Add(parameter);
            types.Add(parameter.As ?? SequenceType.AnySequence);
        }

        var key = (name, function.Params.Count);
        if (_functions.TryGetValue(key, out var existing))
        {
            if (existing.Precedence == declaration.Precedence)
            {
                throw Error(element, "XTSE0770", $"two functions are named {name} with {function.Params.Count} parameter(s)");
            }

            if (existing.Precedence > declaration.Precedence)
            {
                return;
            }
        }

        var definition = new FunctionDefinition(new XName3(name.NamespaceUri, name.LocalName), types.ToArray(), function.As ?? SequenceType.AnySequence,
            (arguments, context) => Functions3.Runtime(context).CallFunction(function, arguments));
        _functions[key] = (function, definition, declaration.Precedence);
        _program.FunctionDefinitions[key] = definition;
        _functionDeclarations.Add((function, declaration));
    }

    private static bool HasContent(XmlElementNode element)
    {
        foreach (XmlNode child in element.ChildNodes)
        {
            if (child is XmlElementNode || (child is XmlTextNode text && text.GetText().Trim(s_whitespace).Length > 0))
            {
                return true;
            }
        }

        return false;
    }

    private SpaceRule SpaceTest(XmlElementNode element, string test, bool strip, int precedence)
    {
        if (test == "*")
        {
            return new SpaceRule(null, null, strip, precedence);
        }

        if (test.StartsWith("*:", StringComparison.Ordinal))
        {
            return new SpaceRule(null, test.Substring(2), strip, precedence);
        }

        if (test.EndsWith(":*", StringComparison.Ordinal))
        {
            string prefix = test.Substring(0, test.Length - 2);
            return new SpaceRule(Namespaces(element).TryGetValue(prefix, out string? uri) ? uri : throw Error(element, "XTSE0280", $"the prefix '{prefix}' is not declared"), null, strip, precedence);
        }

        string? defaultNs = XPathNamespaces(element).TryGetValue(string.Empty, out string? d) ? d : null;
        QName name = test.IndexOf(':') < 0 && defaultNs is not null ? new QName(defaultNs, test) : ResolveQName(element, test);
        return new SpaceRule(name.NamespaceUri, name.LocalName, strip, precedence);
    }

    private void DeclareOutput(XmlElementNode element, int precedence)
    {
        XsltOutputSettings output;
        string prefix = string.Empty;
        if (element.GetAttribute("name") is { } name)
        {
            QName q = ResolveQName(element, name);
            if (!_program.NamedOutputs.TryGetValue(q, out output!))
            {
                _program.NamedOutputs[q] = output = new XsltOutputSettings();
            }

            prefix = q + "|";
        }
        else
        {
            output = _program.Output;
        }

        bool Take(string attribute, out string value)
        {
            value = element.GetAttribute(attribute)!;
            if (value is null || (_outputPrecedence.TryGetValue(prefix + attribute, out int existing) && existing > precedence))
            {
                return false;
            }

            _outputPrecedence[prefix + attribute] = precedence;
            return true;
        }

        if (Take("method", out string method))
        {
            output.Method = method.Trim() switch
            {
                "xml" or "xhtml" => XsltOutputMethod.Xml,
                "html" => XsltOutputMethod.Html,
                "text" => XsltOutputMethod.Text,
                "json" => XsltOutputMethod.Json,
                "adaptive" => XsltOutputMethod.Adaptive,
                { } other when other.IndexOf(':') > 0 => XsltOutputMethod.Xml,
                { } other => throw Error(element, "XTSE1570", $"'{other}' is not a supported output method"),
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

        if (Take("standalone", out string standalone))
        {
            output.Standalone = standalone.Trim() == "omit" ? null : YesNo(element, "standalone");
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
                QName q = ResolveQName(element, qname, useDefaultNamespace: true);
                names.Add("{" + q.NamespaceUri + "}" + q.LocalName);
            }

            output.CDataSectionElements = names;
        }

        if (prefix.Length == 0 && element.GetAttribute("use-character-maps") is { } maps)
        {
            foreach (string map in maps.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                _outputCharacterMaps.Add(ResolveQName(element, map));
            }
        }
    }

    private void DeclareDecimalFormat(XmlElementNode element)
    {
        var format = new XPath3DecimalFormat();
        char Char(string attribute, char current)
        {
            string? value = element.GetAttribute(attribute);
            if (value is null)
            {
                return current;
            }

            return value.Length == 1 ? value[0] : throw Error(element, "XTSE0020", $"the '{attribute}' of xsl:decimal-format must be one character");
        }

        format.DecimalSeparator = Char("decimal-separator", format.DecimalSeparator);
        format.GroupingSeparator = Char("grouping-separator", format.GroupingSeparator);
        format.ExponentSeparator = Char("exponent-separator", format.ExponentSeparator);
        format.MinusSign = Char("minus-sign", format.MinusSign);
        format.Percent = Char("percent", format.Percent);
        format.PerMille = Char("per-mille", format.PerMille);
        format.ZeroDigit = Char("zero-digit", format.ZeroDigit);
        format.Digit = Char("digit", format.Digit);
        format.PatternSeparator = Char("pattern-separator", format.PatternSeparator);
        format.Infinity = element.GetAttribute("infinity") ?? format.Infinity;
        format.NaN = element.GetAttribute("NaN") ?? format.NaN;
        string key = element.GetAttribute("name") is { } name ? "Q{" + ResolveQName(element, name).NamespaceUri + "}" + ResolveQName(element, name).LocalName : string.Empty;
        _program.DecimalFormats[key] = format;
    }

    private void DeclareCharacterMap(XmlElementNode element)
    {
        QName name = ResolveQName(element, Required(element, "name"));
        var map = new Dictionary<int, string>();
        var uses = new List<QName>();
        if (element.GetAttribute("use-character-maps") is { } used)
        {
            foreach (string q in used.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                uses.Add(ResolveQName(element, q));
            }
        }

        foreach (XmlElementNode child in ChildElements(element))
        {
            if (!IsXsl(child, "output-character"))
            {
                throw Error(child, "XTSE0010", "xsl:character-map can only contain xsl:output-character");
            }

            string character = Required(child, "character");
            if (character.Length == 0 || (character.Length == 2 ? !char.IsSurrogatePair(character, 0) : character.Length > 1))
            {
                throw Error(child, "XTSE0020", "the character of xsl:output-character must be one character");
            }

            map[char.ConvertToUtf32(character, 0)] = Required(child, "string");
        }

        _characterMaps[name] = (map, uses);
    }

    // ------------------------------------------------------------------ compiling declarations

    private void CompileDeclarations()
    {
        // Globals are numbered first, so references from bodies can be bound.
        for (int i = 0; i < _globalDeclarations.Count; i++)
        {
            (Global3 global, Declaration declaration) = _globalDeclarations[i];
            if (!ReferenceEquals(_globals[global.Name], global))
            {
                continue; // overridden by a higher import precedence
            }

            global.Index = _program.Globals.Count;
            _program.Globals.Add(global);
        }

        foreach ((Global3 global, Declaration declaration) in _globalDeclarations)
        {
            if (!ReferenceEquals(_globals[global.Name], global))
            {
                continue;
            }

            XmlElementNode element = declaration.Element;
            var saved = NewFrame();
            global.As = CompileType(element);
            global.Select = OptionalExpr(element, "select");
            global.Body = global.Select is null ? CompileBody(element) : CheckEmpty(element);
            global.FrameSize = EndFrame(saved);
        }

        foreach ((Function3 function, Declaration declaration) in _functionDeclarations)
        {
            XmlElementNode element = declaration.Element;
            var saved = NewFrame();
            foreach (Param3 parameter in function.Params)
            {
                Declare(parameter.Name);
            }

            function.Body = CompileBody(element);
            function.FrameSize = EndFrame(saved);
        }

        foreach ((Template3 template, Declaration declaration) in _templates)
        {
            CompileTemplate(template, declaration);
        }

        foreach ((QName name, Declaration declaration) in _keyDeclarations)
        {
            XmlElementNode element = declaration.Element;
            var saved = NewFrame();
            Pattern3 match = CompilePattern(Required(element, "match"), element);
            XExpr? use = OptionalExpr(element, "use");
            Instr3[]? useBody = use is null ? CompileBody(element) : null;
            if (use is null && useBody!.Length == 0)
            {
                throw Error(element, "XTSE1205", "xsl:key needs a use attribute or content");
            }

            int frameSize = EndFrame(saved);
            if (!_program.Keys.TryGetValue(name, out List<Key3>? keys))
            {
                _program.Keys[name] = keys = new List<Key3>();
            }

            keys.Add(new Key3(match, use, useBody, frameSize));
        }

        foreach ((QName name, Declaration declaration) in _accumulatorDeclarations)
        {
            XmlElementNode element = declaration.Element;
            // Section 18.2.8: the declaration of highest import precedence wins; two at the same precedence are an error.
            if (_program.Accumulators.TryGetValue(name, out Accumulator3? existing))
            {
                if (existing.Precedence == declaration.Precedence)
                {
                    throw Error(element, "XTSE3350", $"two accumulators are named {name}");
                }

                if (existing.Precedence > declaration.Precedence)
                {
                    continue;
                }
            }

            var accumulator = new Accumulator3 { Name = name, Precedence = declaration.Precedence, As = CompileType(element) };
            var saved = NewFrame();
            accumulator.Initial = CompileExpr(Required(element, "initial-value"), element);
            EndFrame(saved);
            foreach (XmlElementNode rule in ChildElements(element))
            {
                if (!IsXsl(rule, "accumulator-rule"))
                {
                    throw Error(rule, "XTSE0010", "xsl:accumulator can only contain xsl:accumulator-rule");
                }

                var ruleFrame = NewFrame();
                Declare(new QName(string.Empty, "value")); // slot 0
                Pattern3 match = CompilePattern(Required(rule, "match"), rule);
                XExpr? select = OptionalExpr(rule, "select");
                Instr3[] body = select is null ? CompileBody(rule) : CheckEmpty(rule);
                accumulator.Rules.Add(new AccumulatorRule3(match, rule.GetAttribute("phase")?.Trim() == "end", select, body, EndFrame(ruleFrame)));
            }

            _program.Accumulators[name] = accumulator;
        }

        foreach ((AttributeSet3 set, Declaration declaration) in _attributeSetDeclarations)
        {
            XmlElementNode element = declaration.Element;
            var saved = NewFrame();
            if (element.GetAttribute("use-attribute-sets") is { } used)
            {
                foreach (string q in used.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
                {
                    QName usedName = ResolveQName(element, q);
                    set.UsedSets.Add(usedName);
                    _attributeSetUses.Add((usedName, element));
                }
            }

            foreach (XmlElementNode child in ChildElements(element))
            {
                if (!IsXsl(child, "attribute"))
                {
                    throw Error(child, "XTSE0010", "xsl:attribute-set can only contain xsl:attribute");
                }

                set.Attributes.Add(CompileInstruction(child)!);
            }

            set.FrameSize = Math.Max(set.FrameSize, EndFrame(saved));
        }
    }

    private Instr3[] CheckEmpty(XmlElementNode element) =>
        HasContent(element) ? throw Error(element, "XTSE0620", $"{element.Name} has both a select attribute and content") : [];

    private void CompileTemplate(Template3 template, Declaration declaration)
    {
        XmlElementNode element = declaration.Element;
        var saved = NewFrame();
        if (!IsXsl(element))
        {
            // Simplified stylesheet: the literal result element matches '/'.
            template.Match = CompilePattern("/", element);
            template.Body = [CompileLiteralElement(element)];
            template.FrameSize = EndFrame(saved);
            return;
        }

        if (element.GetAttribute("match") is { } match)
        {
            template.Match = CompilePattern(match, element);
            string modes = element.GetAttribute("mode") ?? "#default";
            foreach (string token in modes.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                if (token == "#all")
                {
                    template.AllModes = true;
                }
                else
                {
                    QName mode = token is "#default" or "#unnamed" ? QName.None : ResolveQName(element, token);
                    template.Modes.Add(mode);
                    _modeNames.Add(mode);
                }
            }
        }
        else if (element.GetAttribute("mode") is not null || element.GetAttribute("priority") is not null)
        {
            throw Error(element, "XTSE0500", "xsl:template without match cannot have mode or priority");
        }

        template.As = CompileType(element);
        foreach (XmlElementNode child in ChildElements(element))
        {
            if (IsXsl(child, "context-item"))
            {
                continue;
            }

            if (!IsXsl(child, "param"))
            {
                break;
            }

            template.Params.Add(CompileParam(child));
        }

        template.Body = CompileBody(element);
        template.FrameSize = EndFrame(saved);
    }

    private Param3 CompileParam(XmlElementNode element)
    {
        var parameter = new Param3
        {
            Name = ResolveQName(element, Required(element, "name")),
            As = CompileType(element),
            Required = YesNo(element, "required"),
            Tunnel = YesNo(element, "tunnel"),
        };
        parameter.Select = OptionalExpr(element, "select");
        parameter.Body = parameter.Select is null ? CompileBody(element) : CheckEmpty(element);
        parameter.Slot = Declare(parameter.Name); // visible to the parameters after it and the body
        return parameter;
    }

    // ------------------------------------------------------------------ finishing

    private void Finish()
    {
        // A call to a named template must pass its required non-tunnel parameters (static error XTSE0690).
        foreach ((Template3 template, List<WithParam3> parameters, XmlElementNode element) in _calls)
        {
            foreach (Param3 parameter in template.Params)
            {
                if (parameter.Required && !parameter.Tunnel && !parameters.Exists(p => p.Name.Equals(parameter.Name) && !p.Tunnel))
                {
                    throw Error(element, "XTSE0690", $"xsl:call-template does not pass the required parameter ${parameter.Name} of {template.Name}");
                }
            }
        }

        foreach ((QName name, XmlElementNode element) in _attributeSetUses)
        {
            if (!_program.AttributeSets.ContainsKey(name))
            {
                throw Error(element, "XTSE0710", $"there is no attribute set named {name}");
            }
        }

        // Rules, per mode: each alternative of a union pattern is a rule of its own.
        var rules = new Dictionary<QName, List<Rule3>>();
        foreach (QName mode in _modeNames)
        {
            rules[mode] = new List<Rule3>();
        }

        rules[QName.None] = rules.TryGetValue(QName.None, out List<Rule3>? d) ? d : new List<Rule3>();
        int order = 0;
        foreach ((Template3 template, Declaration declaration) in _templates)
        {
            if (template.Match is not { } pattern)
            {
                continue;
            }

            double? priority = null;
            if (declaration.Element.GetAttribute("priority") is { } p)
            {
                priority = double.TryParse(p.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                    ? value
                    : throw Error(declaration.Element, "XTSE0530", $"'{p}' is not a valid priority");
            }

            foreach (Pattern3 alternative in pattern.Alternatives())
            {
                var rule = new Rule3(template, alternative, priority ?? alternative.DefaultPriority, order++);
                IEnumerable<QName> modes = template.AllModes ? new List<QName>(rules.Keys) : template.Modes;
                foreach (QName mode in modes)
                {
                    if (!rules.TryGetValue(mode, out List<Rule3>? list))
                    {
                        rules[mode] = list = new List<Rule3>();
                    }

                    list.Add(rule);
                }
            }
        }

        foreach (KeyValuePair<QName, List<Rule3>> pair in rules)
        {
            var mode = new Mode3(pair.Key, pair.Value);
            if (_modeSettings.TryGetValue(pair.Key, out OnNoMatch onNoMatch))
            {
                mode.OnNoMatch = onNoMatch;
            }

            if (pair.Key.Equals(QName.None))
            {
                _program.DefaultMode = mode;
            }
            else
            {
                _program.Modes[pair.Key] = mode;
            }
        }

        if (_outputCharacterMaps.Count > 0)
        {
            var merged = new Dictionary<int, string>();
            var visiting = new HashSet<QName>();
            foreach (QName name in _outputCharacterMaps)
            {
                AddCharacterMap(name, merged, visiting);
            }

            _program.CharacterMap = merged;
        }
    }

    private void AddCharacterMap(QName name, Dictionary<int, string> merged, HashSet<QName> visiting)
    {
        if (!_characterMaps.TryGetValue(name, out var map))
        {
            throw new XsltException($"XTSE1590: there is no character map named {name}") { ErrorCode = "XTSE1590" };
        }

        if (!visiting.Add(name))
        {
            throw new XsltException($"XTSE1600: the character map {name} uses itself") { ErrorCode = "XTSE1600" };
        }

        foreach (QName used in map.Uses)
        {
            AddCharacterMap(used, merged, visiting);
        }

        foreach (KeyValuePair<int, string> pair in map.Map)
        {
            merged[pair.Key] = pair.Value;
        }

        visiting.Remove(name);
    }
}
