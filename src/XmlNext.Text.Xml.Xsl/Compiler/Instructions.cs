using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.Compiler;

/// <summary>An instruction of a sequence constructor (a template body).</summary>
internal abstract class Instruction
{
    public abstract void Execute(XsltFrame frame, ResultBuilder output);

    public static void Run(Instruction[] body, XsltFrame frame, ResultBuilder output)
    {
        foreach (Instruction instruction in body)
        {
            instruction.Execute(frame, output);
        }
    }
}

/// <summary>An attribute value template (section 7.6.2): text with <c>{expression}</c> parts.</summary>
internal sealed class Avt
{
    private readonly object[] _parts; // string or Expr
    private readonly string? _constant;

    public Avt(List<object> parts)
    {
        _parts = parts.ToArray();
        if (parts.TrueForAll(p => p is string))
        {
            _constant = string.Concat(parts.ConvertAll(p => (string)p));
        }
    }

    public static Avt Constant(string value) => new([value]);

    /// <summary>The value when it has no expression, else null.</summary>
    public string? ConstantValue => _constant;

    public string Evaluate(XsltFrame frame)
    {
        if (_constant is not null)
        {
            return _constant;
        }

        var builder = new StringBuilder();
        foreach (object part in _parts)
        {
            builder.Append(part is string text ? text : frame.EvaluateString((Expr)part));
        }

        return builder.ToString();
    }
}

/// <summary>An xsl:sort key.</summary>
internal sealed class SortKey(Expr select, Avt? dataType, Avt? order, Avt? caseOrder, Avt? lang)
{
    public Expr Select => select;

    public Avt? DataType => dataType;

    public Avt? Order => order;

    public Avt? CaseOrder => caseOrder;

    public Avt? Lang => lang;
}

/// <summary>An xsl:with-param.</summary>
internal sealed class WithParam(QName name, Expr? select, Instruction[]? body)
{
    public QName Name => name;

    public object Evaluate(XsltFrame frame) => frame.Runtime.EvaluateVariable(select, body, frame);

    public static Dictionary<QName, object>? EvaluateAll(WithParam[] parameters, XsltFrame frame)
    {
        if (parameters.Length == 0)
        {
            return null;
        }

        var values = new Dictionary<QName, object>();
        foreach (WithParam parameter in parameters)
        {
            values[parameter.Name] = parameter.Evaluate(frame);
        }

        return values;
    }
}

internal sealed class LiteralElementInstruction(
    string prefix, string localName, string namespaceUri, KeyValuePair<string, string>[] namespaces,
    (string Prefix, string LocalName, string NamespaceUri, Avt Value)[] attributes, QName[] attributeSets, Instruction[] body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        output.StartElement(prefix, localName, namespaceUri);
        foreach (KeyValuePair<string, string> ns in namespaces)
        {
            output.Namespace(ns.Key, ns.Value);
        }

        frame.Runtime.ApplyAttributeSets(attributeSets, frame, output);
        foreach (var attribute in attributes)
        {
            output.Attribute(attribute.Prefix, attribute.LocalName, attribute.NamespaceUri, attribute.Value.Evaluate(frame));
        }

        Run(body, frame, output);
        output.EndElement();
    }
}

internal sealed class TextInstruction(string text, bool disableEscaping) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output) => output.Text(text, disableEscaping);
}

internal sealed class ValueOfInstruction(Expr select, bool disableEscaping) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output) => output.Text(frame.EvaluateString(select), disableEscaping);
}

internal sealed class ApplyTemplatesInstruction(Expr? select, QName mode, SortKey[] sorts, WithParam[] parameters) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        XsltRuntime runtime = frame.Runtime;
        List<XPathNode> nodes;
        if (select is null)
        {
            nodes = new List<XPathNode>();
            runtime.Model.AddChildren(frame.Current, nodes);
        }
        else
        {
            nodes = frame.EvaluateNodeSet(select);
        }

        if (sorts.Length > 0)
        {
            nodes = runtime.Sort(nodes, sorts, frame);
        }

        runtime.ApplyTemplates(nodes, mode, WithParam.EvaluateAll(parameters, frame), frame, output);
    }
}

internal sealed class CallTemplateInstruction(QName name, WithParam[] parameters) : Instruction
{
    public QName Name => name;

    /// <summary>Set when every named template is known.</summary>
    public TemplateRule? Template { get; set; }

    public override void Execute(XsltFrame frame, ResultBuilder output) =>
        frame.Runtime.CallTemplate(Template!, WithParam.EvaluateAll(parameters, frame), frame, output);
}

internal sealed class ApplyImportsInstruction : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output) => frame.Runtime.ApplyImports(frame, output);
}

internal sealed class ForEachInstruction(Expr select, SortKey[] sorts, Instruction[] body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        List<XPathNode> nodes = frame.EvaluateNodeSet(select);
        if (sorts.Length > 0)
        {
            nodes = frame.Runtime.Sort(nodes, sorts, frame);
        }

        XPathNode current = frame.Current;
        int position = frame.Position;
        int size = frame.Size;
        TemplateRule? template = frame.Template;
        frame.Template = null; // no current template rule inside xsl:for-each
        try
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                frame.Current = nodes[i];
                frame.Position = i + 1;
                frame.Size = nodes.Count;
                Run(body, frame, output);
            }
        }
        finally
        {
            frame.Current = current;
            frame.Position = position;
            frame.Size = size;
            frame.Template = template;
        }
    }
}

internal sealed class IfInstruction(Expr test, Instruction[] body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        if (frame.EvaluateBoolean(test))
        {
            Run(body, frame, output);
        }
    }
}

internal sealed class ChooseInstruction((Expr Test, Instruction[] Body)[] whens, Instruction[]? otherwise) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        foreach (var when in whens)
        {
            if (frame.EvaluateBoolean(when.Test))
            {
                Run(when.Body, frame, output);
                return;
            }
        }

        if (otherwise is not null)
        {
            Run(otherwise, frame, output);
        }
    }
}

internal sealed class CopyInstruction(QName[] attributeSets, Instruction[] body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        XsltRuntime runtime = frame.Runtime;
        XPathNode node = frame.Current;
        switch (node.Type)
        {
            case XPathNodeType.Root:
                Run(body, frame, output);
                break;
            case XPathNodeType.Element:
                runtime.StartCopy(node, output);
                runtime.ApplyAttributeSets(attributeSets, frame, output);
                Run(body, frame, output);
                output.EndElement();
                break;
            default:
                runtime.CopyNode(node, output, inheritedNamespaces: true); // attribute, text, comment, PI: the node itself
                break;
        }
    }
}

internal sealed class CopyOfInstruction(Expr select) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        object value = frame.Evaluate(select);
        if (value is NodeSet nodes)
        {
            foreach (XPathNode node in nodes)
            {
                frame.Runtime.CopyNode(node, output, inheritedNamespaces: true);
            }
        }
        else
        {
            output.Text(Expr.ToString(value, frame.Runtime.Model));
        }
    }
}

/// <summary>xsl:element. Without a namespace attribute, the name's prefix is resolved with the instruction's namespaces.</summary>
internal sealed class ElementInstruction(Avt name, Avt? namespaceUri, IReadOnlyDictionary<string, string> namespaces, QName[] attributeSets, Instruction[] body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        (string prefix, string localName) = XsltRuntime.SplitQName(name.Evaluate(frame), "xsl:element");
        string ns;
        if (namespaceUri is not null)
        {
            ns = namespaceUri.Evaluate(frame);
        }
        else if (namespaces.TryGetValue(prefix, out string? declared))
        {
            ns = declared;
        }
        else if (prefix.Length != 0)
        {
            throw new XsltException($"The prefix '{prefix}' of the element name '{prefix}:{localName}' is not declared.");
        }
        else
        {
            ns = string.Empty;
        }

        output.StartElement(prefix, localName, ns);
        frame.Runtime.ApplyAttributeSets(attributeSets, frame, output);
        Run(body, frame, output);
        output.EndElement();
    }
}

/// <summary>xsl:attribute. An unprefixed name without a namespace attribute is in no namespace.</summary>
internal sealed class AttributeInstruction(Avt name, Avt? namespaceUri, IReadOnlyDictionary<string, string> namespaces, Instruction[] body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        string qualifiedName = name.Evaluate(frame);
        (string prefix, string localName) = XsltRuntime.SplitQName(qualifiedName, "xsl:attribute");
        if (qualifiedName == "xmlns")
        {
            throw new XsltException("xsl:attribute cannot create an attribute named 'xmlns'.");
        }

        string ns;
        if (namespaceUri is not null)
        {
            ns = namespaceUri.Evaluate(frame);
        }
        else if (prefix.Length == 0)
        {
            ns = string.Empty;
        }
        else if (prefix == "xml")
        {
            ns = XmlConstants.XmlNamespace;
        }
        else if (namespaces.TryGetValue(prefix, out string? declared))
        {
            ns = declared;
        }
        else
        {
            throw new XsltException($"The prefix '{prefix}' of the attribute name '{qualifiedName}' is not declared.");
        }

        output.Attribute(prefix, localName, ns, frame.Runtime.EvaluateToString(body, frame));
    }
}

internal sealed class CommentInstruction(Instruction[] body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output) => output.Comment(frame.Runtime.EvaluateToString(body, frame));
}

internal sealed class ProcessingInstructionInstruction(Avt name, Instruction[] body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        string target = name.Evaluate(frame);
        if (target.Length == 0 || target.IndexOf(':') >= 0 || string.Equals(target, "xml", StringComparison.OrdinalIgnoreCase) || !XsltRuntime.IsNCName(target))
        {
            throw new XsltException($"'{target}' is not a valid processing instruction name.");
        }

        output.ProcessingInstruction(target, frame.Runtime.EvaluateToString(body, frame));
    }
}

/// <summary>xsl:variable (local): the value goes in the frame's slot.</summary>
internal sealed class VariableInstruction(int slot, Expr? select, Instruction[]? body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output) =>
        frame.Locals[slot] = frame.Runtime.EvaluateVariable(select, body, frame);
}

/// <summary>xsl:param of a template: the value passed, or the default.</summary>
internal sealed class ParamInstruction(int slot, QName name, Expr? select, Instruction[]? body) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output) =>
        frame.Locals[slot] = frame.Params is { } passed && passed.TryGetValue(name, out object? value)
            ? value
            : frame.Runtime.EvaluateVariable(select, body, frame);
}

internal sealed class MessageInstruction(Instruction[] body, bool terminate) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output) => frame.Runtime.Message(body, terminate, frame);
}

internal sealed class NumberInstruction(
    Expr? value, string level, Pattern? count, Pattern? from, Avt format, Avt? groupingSeparator, Avt? groupingSize) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        List<double> numbers;
        if (value is not null)
        {
            numbers = new List<double> { Numbering.RoundValue(frame.EvaluateNumber(value)) };
        }
        else
        {
            numbers = Numbering.Count(frame, level, count, from);
        }

        string? separator = groupingSeparator?.Evaluate(frame);
        int size = 0;
        if (groupingSize?.Evaluate(frame) is { } sizeText && int.TryParse(sizeText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int parsed))
        {
            size = parsed;
        }

        output.Text(Numbering.Format(numbers, format.Evaluate(frame), separator, size));
    }
}

/// <summary>Instructions run instead of an element the processor does not know (xsl:fallback children; else an error when run).</summary>
internal sealed class FallbackInstruction(Instruction[] body, string? error) : Instruction
{
    public override void Execute(XsltFrame frame, ResultBuilder output)
    {
        if (error is not null)
        {
            throw new XsltException(error);
        }

        Run(body, frame, output);
    }
}
