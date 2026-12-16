using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.Xsl.Compiler;

internal sealed partial class XsltCompiler
{
    /// <summary>Compiles one XSLT instruction (section 7 onwards) and appends it.</summary>
    private void CompileInstruction(XmlElementNode element, LocalScope scope, StylesheetModule module, List<Instruction> instructions, bool forwardsCompatible)
    {
        switch (element.LocalName)
        {
            case "apply-templates":
            {
                Expr? select = element.GetAttribute("select") is { } text ? CompileExpression(text, element, scope, module) : null;
                QName mode = element.GetAttribute("mode") is { } modeName ? ResolveQName(element, modeName) : QName.None;
                (SortKey[] sorts, WithParam[] parameters) = SortsAndParameters(element, scope, module, forwardsCompatible, allowSorts: true, allowContent: false);
                instructions.Add(new ApplyTemplatesInstruction(select, mode, sorts, parameters));
                break;
            }

            case "call-template":
            {
                (_, WithParam[] parameters) = SortsAndParameters(element, scope, module, forwardsCompatible, allowSorts: false, allowContent: false);
                var call = new CallTemplateInstruction(ResolveQName(element, Required(element, "name")), parameters);
                _calls.Add(call);
                instructions.Add(call);
                break;
            }

            case "apply-imports":
                instructions.Add(new ApplyImportsInstruction());
                break;
            case "for-each":
            {
                Expr select = CompileExpression(Required(element, "select"), element, scope, module);
                SortKey[] sorts = Sorts(element, scope, module, out XmlElementNode? _);
                instructions.Add(new ForEachInstruction(select, sorts, CompileBodyAfterSorts(element, scope, module, forwardsCompatible)));
                break;
            }

            case "value-of":
                instructions.Add(new ValueOfInstruction(CompileExpression(Required(element, "select"), element, scope, module), YesNo(element, "disable-output-escaping")));
                break;
            case "text":
            {
                var text = new StringBuilder();
                foreach (XmlNode child in element.ChildNodes)
                {
                    if (child is XmlTextNode or XmlCDataNode)
                    {
                        text.Append(child.GetText());
                    }
                    else if (child is XmlElementNode)
                    {
                        throw Error(element, "xsl:text can only contain text.");
                    }
                }

                if (text.Length > 0)
                {
                    instructions.Add(new TextInstruction(text.ToString(), YesNo(element, "disable-output-escaping")));
                }

                break;
            }

            case "if":
                instructions.Add(new IfInstruction(
                    CompileExpression(Required(element, "test"), element, scope, module), CompileBody(element, scope, module, forwardsCompatible)));
                break;
            case "choose":
            {
                var whens = new List<(Expr, Instruction[])>();
                Instruction[]? otherwise = null;
                foreach (XmlNode node in element.ChildNodes)
                {
                    if (node is XmlTextNode text && IsWhitespace(text.GetText()))
                    {
                        continue;
                    }

                    if (node is XmlElementNode child && IsXsl(child, "when") && otherwise is null)
                    {
                        whens.Add((CompileExpression(Required(child, "test"), child, scope, module), CompileBody(child, scope, module, forwardsCompatible)));
                    }
                    else if (node is XmlElementNode last && IsXsl(last, "otherwise") && otherwise is null)
                    {
                        otherwise = CompileBody(last, scope, module, forwardsCompatible);
                    }
                    else if (node is XmlElementNode or XmlTextNode or XmlCDataNode)
                    {
                        throw Error(element, "xsl:choose can only contain xsl:when elements and then one xsl:otherwise.");
                    }
                }

                if (whens.Count == 0)
                {
                    throw Error(element, "xsl:choose needs at least one xsl:when.");
                }

                instructions.Add(new ChooseInstruction(whens.ToArray(), otherwise));
                break;
            }

            case "copy":
                instructions.Add(new CopyInstruction(UsedAttributeSets(element), CompileBody(element, scope, module, forwardsCompatible)));
                break;
            case "copy-of":
                instructions.Add(new CopyOfInstruction(CompileExpression(Required(element, "select"), element, scope, module)));
                break;
            case "element":
                instructions.Add(new ElementInstruction(
                    CompileAvt(Required(element, "name"), element, scope, module),
                    OptionalAvt(element, "namespace", scope, module),
                    Namespaces(element),
                    UsedAttributeSets(element),
                    CompileBody(element, scope, module, forwardsCompatible)));
                break;
            case "attribute":
                instructions.Add(new AttributeInstruction(
                    CompileAvt(Required(element, "name"), element, scope, module),
                    OptionalAvt(element, "namespace", scope, module),
                    Namespaces(element),
                    CompileBody(element, scope, module, forwardsCompatible)));
                break;
            case "comment":
                instructions.Add(new CommentInstruction(CompileBody(element, scope, module, forwardsCompatible)));
                break;
            case "processing-instruction":
                instructions.Add(new ProcessingInstructionInstruction(
                    CompileAvt(Required(element, "name"), element, scope, module), CompileBody(element, scope, module, forwardsCompatible)));
                break;
            case "variable":
            {
                QName name = ResolveQName(element, Required(element, "name"));
                CheckNotDeclared(scope, name, element);
                (Expr? select, Instruction[]? body) = CompileValue(element, scope, module, forwardsCompatible);
                instructions.Add(new VariableInstruction(scope.Add(name), select, body)); // in scope after its own content
                break;
            }

            case "message":
                instructions.Add(new MessageInstruction(CompileBody(element, scope, module, forwardsCompatible), YesNo(element, "terminate")));
                break;
            case "number":
                instructions.Add(CompileNumber(element, scope, module));
                break;
            case "fallback":
                break; // xsl:fallback in a known instruction is not run
            case "param":
                throw Error(element, "xsl:param can only come first in a template (or at the top level).");
            case "sort":
            case "with-param":
            case "when":
            case "otherwise":
                throw Error(element, $"{element.Name} is not allowed here.");
            default:
                if (!forwardsCompatible)
                {
                    throw Error(element, $"'{element.Name}' is not an XSLT 1.0 instruction.");
                }

                instructions.Add(Fallback(element, scope, module, forwardsCompatible, $"The instruction '{element.Name}' is not supported (it is from a later XSLT version, and has no xsl:fallback)."));
                break;
        }
    }

    private QName[] UsedAttributeSets(XmlElementNode element) =>
        element.GetAttribute("use-attribute-sets") is { } names ? AttributeSetNames(element, names) : [];

    /// <summary>The xsl:sort and xsl:with-param children of xsl:apply-templates and xsl:call-template.</summary>
    private (SortKey[] Sorts, WithParam[] Parameters) SortsAndParameters(XmlElementNode element, LocalScope scope, StylesheetModule module, bool forwardsCompatible, bool allowSorts, bool allowContent)
    {
        var sorts = new List<SortKey>();
        var parameters = new List<WithParam>();
        var names = new HashSet<QName>();
        foreach (XmlNode node in element.ChildNodes)
        {
            switch (node)
            {
                case XmlElementNode child when IsXsl(child, "sort") && allowSorts:
                    sorts.Add(Sort(child, scope, module));
                    break;
                case XmlElementNode child when IsXsl(child, "with-param"):
                    QName name = ResolveQName(child, Required(child, "name"));
                    if (!names.Add(name))
                    {
                        throw Error(child, $"The parameter '{name}' is passed twice.");
                    }

                    (Expr? select, Instruction[]? body) = CompileValue(child, scope, module, forwardsCompatible);
                    parameters.Add(new WithParam(name, select, body));
                    break;
                case XmlElementNode child when IsXsl(child, "fallback"):
                    break;
                case XmlElementNode child:
                    throw Error(child, $"{child.Name} is not allowed in {element.Name}.");
                case XmlTextNode text when !IsWhitespace(text.GetText()):
                    throw Error(element, $"{element.Name} cannot contain text.");
            }
        }

        return (sorts.ToArray(), parameters.ToArray());
    }

    private SortKey Sort(XmlElementNode element, LocalScope scope, StylesheetModule module) => new(
        CompileExpression(element.GetAttribute("select") ?? ".", element, scope, module),
        OptionalAvt(element, "data-type", scope, module),
        OptionalAvt(element, "order", scope, module),
        OptionalAvt(element, "case-order", scope, module),
        OptionalAvt(element, "lang", scope, module));

    /// <summary>The leading xsl:sort children of xsl:for-each.</summary>
    private SortKey[] Sorts(XmlElementNode element, LocalScope scope, StylesheetModule module, out XmlElementNode? lastSort)
    {
        var sorts = new List<SortKey>();
        lastSort = null;
        foreach (XmlNode node in element.ChildNodes)
        {
            if (node is XmlElementNode child && IsXsl(child, "sort"))
            {
                sorts.Add(Sort(child, scope, module));
                lastSort = child;
            }
            else if (node is XmlElementNode || (node is XmlTextNode text && !IsWhitespace(text.GetText())))
            {
                break;
            }
        }

        return sorts.ToArray();
    }

    /// <summary>The body of xsl:for-each: its children after the xsl:sort elements.</summary>
    private Instruction[] CompileBodyAfterSorts(XmlElementNode element, LocalScope scope, StylesheetModule module, bool forwardsCompatible)
    {
        bool inSorts = true;
        var moved = new List<XmlNode>();
        foreach (XmlNode node in element.ChildNodes)
        {
            if (inSorts && ((node is XmlElementNode child && IsXsl(child, "sort")) || (node is XmlTextNode text && IsWhitespace(text.GetText()))))
            {
                continue;
            }

            inSorts = false;
            if (node is XmlElementNode misplaced && IsXsl(misplaced, "sort"))
            {
                throw Error(misplaced, "xsl:sort must come first in xsl:for-each.");
            }

            moved.Add(node);
        }

        // The remaining children, compiled as a body.
        var instructions = new List<Instruction>();
        int mark = scope.Count;
        bool preserveSpace = PreservesSpace(element);
        foreach (XmlNode node in moved)
        {
            switch (node)
            {
                case XmlTextNode or XmlCDataNode:
                    string text = node.GetText();
                    if (preserveSpace || !IsWhitespace(text))
                    {
                        instructions.Add(new TextInstruction(text, disableEscaping: false));
                    }

                    break;
                case XmlElementNode child when child.GetNamespaceUri() == XslNamespace:
                    CompileInstruction(child, scope, module, instructions, forwardsCompatible);
                    break;
                case XmlElementNode child when IsExtensionElement(child):
                    instructions.Add(Fallback(child, scope, module, forwardsCompatible, $"The extension element '{child.Name}' is not supported."));
                    break;
                case XmlElementNode child:
                    CompileLiteralElement(child, scope, module, instructions, forwardsCompatible);
                    break;
            }
        }

        scope.Restore(mark);
        return instructions.ToArray();
    }

    private NumberInstruction CompileNumber(XmlElementNode element, LocalScope scope, StylesheetModule module)
    {
        string level = element.GetAttribute("level") ?? "single";
        if (level is not ("single" or "multiple" or "any"))
        {
            throw Error(element, $"'{level}' is not a level of xsl:number (single, multiple or any).");
        }

        Pattern? OptionalPattern(string attribute) => element.GetAttribute(attribute) is { } text ? CompilePattern(text, element, module) : null;
        return new NumberInstruction(
            element.GetAttribute("value") is { } value ? CompileExpression(value, element, scope, module) : null,
            level,
            OptionalPattern("count"),
            OptionalPattern("from"),
            OptionalAvt(element, "format", scope, module) ?? Avt.Constant("1"),
            OptionalAvt(element, "grouping-separator", scope, module),
            OptionalAvt(element, "grouping-size", scope, module));
    }
}
