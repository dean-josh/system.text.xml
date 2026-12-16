using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.Compiler;

/// <summary>An expanded name: namespace URI and local name.</summary>
internal readonly struct QName : IEquatable<QName>
{
    public QName(string namespaceUri, string localName)
    {
        NamespaceUri = namespaceUri;
        LocalName = localName;
    }

    public string NamespaceUri { get; }

    public string LocalName { get; }

    /// <summary>The default mode (no name).</summary>
    public static QName None => new(string.Empty, string.Empty);

    public bool Equals(QName other) => NamespaceUri == other.NamespaceUri && LocalName == other.LocalName;

    public override bool Equals(object? obj) => obj is QName other && Equals(other);

    public override int GetHashCode() => ((NamespaceUri?.GetHashCode() ?? 0) * 397) ^ (LocalName?.GetHashCode() ?? 0);

    public override string ToString() => NamespaceUri.Length == 0 ? LocalName : "{" + NamespaceUri + "}" + LocalName;
}

/// <summary>A stylesheet ready to run: the result of <see cref="XsltCompiler"/>. Immutable.</summary>
internal sealed class CompiledStylesheet
{
    public XsltOutputSettings Output { get; set; } = new();

    public Dictionary<QName, TemplateRule> NamedTemplates { get; } = new();

    public Dictionary<QName, ModeRules> Modes { get; } = new();

    public List<GlobalVariable> Globals { get; } = new();

    public Dictionary<QName, List<KeyDefinition>> Keys { get; } = new();

    public Dictionary<QName, DecimalFormat> DecimalFormats { get; } = new();

    public Dictionary<QName, AttributeSet> AttributeSets { get; } = new();

    /// <summary>xsl:strip-space and xsl:preserve-space, best first.</summary>
    public List<SpaceRule> SpaceRules { get; } = new();
}

/// <summary>A template: a rule (match) and/or a named template.</summary>
internal sealed class TemplateRule
{
    public QName? Name { get; set; }

    public QName Mode { get; set; }

    public Instruction[] Body { get; set; } = [];

    public int FrameSize { get; set; }

    /// <summary>The import precedence of the module it is in (higher wins).</summary>
    public int Precedence { get; set; }

    /// <summary>The lowest precedence of the modules imported into its module (for xsl:apply-imports).</summary>
    public int MinImportPrecedence { get; set; }

    public long? Line { get; set; }
}

/// <summary>One alternative of a template's match pattern, with its priority.</summary>
internal sealed class Rule(TemplateRule template, PatternAlternative pattern, double priority, int order)
{
    public TemplateRule Template => template;

    public PatternAlternative Pattern => pattern;

    public double Priority => priority;

    /// <summary>Position among all rules in stylesheet order (a later rule wins a tie).</summary>
    public int Order => order;

    /// <summary>Position in the mode's best-first order.</summary>
    public int Rank { get; set; }
}

/// <summary>The rules of one mode, best first, indexed by the element or attribute name they match.</summary>
internal sealed class ModeRules
{
    private readonly Dictionary<string, List<Rule>> _elements = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Rule>> _attributes = new(StringComparer.Ordinal);
    private readonly List<Rule> _others = new();

    public ModeRules(List<Rule> rules)
    {
        rules.Sort((a, b) =>
        {
            int c = b.Template.Precedence.CompareTo(a.Template.Precedence);
            if (c == 0)
            {
                c = b.Priority.CompareTo(a.Priority);
            }

            return c != 0 ? c : b.Order.CompareTo(a.Order);
        });

        for (int i = 0; i < rules.Count; i++)
        {
            Rule rule = rules[i];
            rule.Rank = i;
            if (rule.Pattern.NameKey is { } name)
            {
                Dictionary<string, List<Rule>> index = rule.Pattern.NameKeyIsAttribute ? _attributes : _elements;
                if (!index.TryGetValue(name, out List<Rule>? list))
                {
                    index[name] = list = new List<Rule>();
                }

                list.Add(rule);
            }
            else
            {
                _others.Add(rule);
            }
        }
    }

    /// <summary>The best rule for the node with an import precedence in the range, or null.</summary>
    public Rule? Find(XPathNode node, XsltFrame matchFrame, int minPrecedence, int maxPrecedence)
    {
        XsltModel model = matchFrame.Runtime.Model;
        List<Rule>? named = null;
        if (node.Type is XPathNodeType.Element or XPathNodeType.Attribute)
        {
            (node.Type == XPathNodeType.Element ? _elements : _attributes).TryGetValue(model.GetLocalName(node), out named);
        }

        // The two lists are each best first: walk them together in rank order.
        int i = 0;
        int j = 0;
        int namedCount = named?.Count ?? 0;
        while (i < namedCount || j < _others.Count)
        {
            Rule rule = j >= _others.Count || (i < namedCount && named![i].Rank < _others[j].Rank) ? named![i++] : _others[j++];
            int precedence = rule.Template.Precedence;
            if (precedence >= minPrecedence && precedence <= maxPrecedence && rule.Pattern.Matches(node, matchFrame))
            {
                return rule;
            }
        }

        return null;
    }
}

internal sealed class GlobalVariable
{
    public QName Name { get; set; }

    public bool IsParameter { get; set; }

    public int Precedence { get; set; }

    public Expr? Select { get; set; }

    public Instruction[]? Body { get; set; }

    public int FrameSize { get; set; }

    public long? Line { get; set; }
}

internal sealed class KeyDefinition(Pattern match, Expr use)
{
    public Pattern Match => match;

    public Expr Use => use;
}

/// <summary>An xsl:attribute-set: its attributes and the sets it uses (merged over every definition of the name).</summary>
internal sealed class AttributeSet
{
    public List<QName> UsedSets { get; } = new();

    public List<Instruction> Attributes { get; } = new();

    public int FrameSize { get; set; }
}

/// <summary>An xsl:decimal-format (symbols of format-number()).</summary>
internal sealed class DecimalFormat
{
    public char DecimalSeparator { get; set; } = '.';

    public char GroupingSeparator { get; set; } = ',';

    public string Infinity { get; set; } = "Infinity";

    public char MinusSign { get; set; } = '-';

    public string NaN { get; set; } = "NaN";

    public char Percent { get; set; } = '%';

    public char PerMille { get; set; } = '‰';

    public char ZeroDigit { get; set; } = '0';

    public char Digit { get; set; } = '#';

    public char PatternSeparator { get; set; } = ';';
}

/// <summary>An xsl:strip-space or xsl:preserve-space name test.</summary>
internal sealed class SpaceRule(string? namespaceUri, string? localName, bool strip, int precedence)
{
    /// <summary>The namespace (null: any, for '*').</summary>
    public string? NamespaceUri => namespaceUri;

    /// <summary>The local name (null: any).</summary>
    public string? LocalName => localName;

    public bool Strip => strip;

    public int Precedence => precedence;

    /// <summary>The default priority of the name test: 0 for a name, -0.25 for prefix:*, -0.5 for *.</summary>
    public double Priority => localName is not null ? 0 : namespaceUri is not null ? -0.25 : -0.5;

    public bool Matches(string namespaceUri, string localName) =>
        (NamespaceUri is null || NamespaceUri == namespaceUri) && (LocalName is null || LocalName == localName);
}

/// <summary>The stylesheet document an instruction comes from (for document('') and relative URIs).</summary>
internal sealed class StylesheetModule(XmlDocumentNode document, Uri? baseUri)
{
    public XmlDocumentNode Document => document;

    public Uri? BaseUri => baseUri;
}
