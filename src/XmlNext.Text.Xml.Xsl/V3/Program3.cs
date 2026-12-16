using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;
using Expr = XmlNext.Text.Xml.XPath3.Expr;
using XPath3DecimalFormat = XmlNext.Text.Xml.XPath3.DecimalFormat;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>A compiled XPath 3.1 expression of a stylesheet, with the size of the frame its own variables need.</summary>
internal sealed class XExpr(Expr expr, int frameSize, string text)
{
    public string Text => text;

    public Expr Expr => expr;

    public Sequence Evaluate(Runtime3 runtime) => runtime.Evaluate(expr, frameSize, text);

    public bool EvaluateBoolean(Runtime3 runtime) => runtime.EvaluateBoolean(expr, frameSize, text);
}

/// <summary>An attribute value template: fixed text and expressions.</summary>
internal sealed class Avt(object[] parts)
{
    public static Avt Constant(string text) => new([text]);

    /// <summary>The text when there are no expressions.</summary>
    public string? Fixed => parts.Length == 1 && parts[0] is string s ? s : parts.Length == 0 ? string.Empty : null;

    public string Evaluate(Runtime3 runtime)
    {
        if (Fixed is { } text)
        {
            return text;
        }

        var builder = new StringBuilder();
        foreach (object part in parts)
        {
            if (part is string s)
            {
                builder.Append(s);
            }
            else
            {
                builder.Append(runtime.JoinStrings(((XExpr)part).Evaluate(runtime), " "));
            }
        }

        return builder.ToString();
    }
}

/// <summary>An xsl:param of a template or function (or a global parameter).</summary>
internal sealed class Param3
{
    public QName Name { get; set; }

    public int Slot { get; set; }

    public XExpr? Select { get; set; }

    public Instr3[]? Body { get; set; }

    public SequenceType? As { get; set; }

    public bool Required { get; set; }

    public bool Tunnel { get; set; }
}

internal sealed class Template3
{
    public QName? Name { get; set; }

    public List<QName> Modes { get; } = new();

    public bool AllModes { get; set; }

    public Pattern3? Match { get; set; }

    public List<Param3> Params { get; } = new();

    public Instr3[] Body { get; set; } = [];

    public SequenceType? As { get; set; }

    public int FrameSize { get; set; }

    public int Precedence { get; set; }

    public int MinImportPrecedence { get; set; }

    public long? Line { get; set; }
}

internal sealed class Rule3(Template3 template, Pattern3 pattern, double priority, int order)
{
    public Template3 Template => template;

    public Pattern3 Pattern => pattern;

    public double Priority => priority;

    public int Order => order;

    public int Rank { get; set; }
}

/// <summary>What a mode does with an item no rule matches (XSLT 3.0 xsl:mode on-no-match).</summary>
internal enum OnNoMatch
{
    TextOnlyCopy,
    ShallowCopy,
    DeepCopy,
    ShallowSkip,
    DeepSkip,
    Fail,
}

/// <summary>The rules of a mode, best first, indexed by the local name of the element or attribute they match.</summary>
internal sealed class Mode3
{
    private readonly Dictionary<string, List<Rule3>> _elements = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Rule3>> _attributes = new(StringComparer.Ordinal);
    private readonly List<Rule3> _others = new();

    public Mode3(QName name, List<Rule3> rules)
    {
        Name = name;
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
            Rule3 rule = rules[i];
            rule.Rank = i;
            if (rule.Pattern.NameKey is { } key)
            {
                Dictionary<string, List<Rule3>> index = rule.Pattern.NameKeyIsAttribute ? _attributes : _elements;
                if (!index.TryGetValue(key, out List<Rule3>? list))
                {
                    index[key] = list = new List<Rule3>();
                }

                list.Add(rule);
            }
            else
            {
                _others.Add(rule);
            }
        }
    }

    public QName Name { get; }

    public OnNoMatch OnNoMatch { get; set; } = OnNoMatch.TextOnlyCopy;

    /// <summary>The best rule for the item with an import precedence in the range (and ranked after <paramref name="after"/>), or null.</summary>
    public Rule3? Find(Item item, Runtime3 runtime, int minPrecedence, int maxPrecedence, Rule3? after = null)
    {
        List<Rule3>? named = null;
        if (item is NodeItem { Node: var node } && node.Type is XPathNodeType.Element or XPathNodeType.Attribute)
        {
            (node.Type == XPathNodeType.Element ? _elements : _attributes).TryGetValue(runtime.Model.GetLocalName(node), out named);
        }

        int i = 0;
        int j = 0;
        int namedCount = named?.Count ?? 0;
        int minRank = after is null ? -1 : after.Rank;
        while (i < namedCount || j < _others.Count)
        {
            Rule3 rule = j >= _others.Count || (i < namedCount && named![i].Rank < _others[j].Rank) ? named![i++] : _others[j++];
            int precedence = rule.Template.Precedence;
            if (rule.Rank > minRank && precedence >= minPrecedence && precedence <= maxPrecedence && rule.Pattern.Matches(item, runtime))
            {
                return rule;
            }
        }

        return null;
    }
}

internal sealed class Function3
{
    public QName Name { get; set; }

    public List<Param3> Params { get; } = new();

    public SequenceType? As { get; set; }

    public Instr3[] Body { get; set; } = [];

    public int FrameSize { get; set; }

    public long? Line { get; set; }
}

internal sealed class Global3
{
    public QName Name { get; set; }

    public int Index { get; set; }

    public bool IsParameter { get; set; }

    public bool Required { get; set; }

    public int Precedence { get; set; }

    public XExpr? Select { get; set; }

    public Instr3[]? Body { get; set; }

    public SequenceType? As { get; set; }

    public int FrameSize { get; set; }

    public long? Line { get; set; }
}

internal sealed class Key3(Pattern3 match, XExpr? use, Instr3[]? useBody, int frameSize)
{
    public Pattern3 Match => match;

    public XExpr? Use => use;

    public Instr3[]? UseBody => useBody;

    public int FrameSize => frameSize;
}

internal sealed class AttributeSet3
{
    public List<QName> UsedSets { get; } = new();

    public List<Instr3> Attributes { get; } = new();

    public int FrameSize { get; set; }
}

/// <summary>A compiled XSLT 2.0/3.0 stylesheet (on the XPath 3.1 engine).</summary>
internal sealed class Program3
{
    public XsltOutputSettings Output { get; set; } = new();

    public Dictionary<QName, XsltOutputSettings> NamedOutputs { get; } = new();

    public Dictionary<QName, Template3> NamedTemplates { get; } = new();

    public Dictionary<QName, Mode3> Modes { get; } = new();

    public Dictionary<(QName Name, int Arity), Function3> Functions { get; } = new();

    /// <summary>The stylesheet functions as XPath sees them (also for xsl:evaluate).</summary>
    public Dictionary<(QName Name, int Arity), FunctionDefinition> FunctionDefinitions { get; } = new();

    public List<Global3> Globals { get; } = new();

    public Dictionary<QName, List<Key3>> Keys { get; } = new();

    /// <summary>Decimal formats by their EQName text (Q{uri}local; "" is the default format).</summary>
    public Dictionary<string, XPath3DecimalFormat> DecimalFormats { get; } = new(StringComparer.Ordinal);

    public Dictionary<QName, AttributeSet3> AttributeSets { get; } = new();

    /// <summary>The character map the output uses (merged from use-character-maps), or null.</summary>
    public Dictionary<int, string>? CharacterMap { get; set; }

    public List<SpaceRule> SpaceRules { get; } = new();

    /// <summary>The named template to start with when the input has no rule (xsl:initial-template, XSLT 3.0).</summary>
    public QName? InitialTemplate { get; set; }

    public Mode3 DefaultMode { get; set; } = new(QName.None, new List<Rule3>());

    public Dictionary<QName, Accumulator3> Accumulators { get; } = new();
}
