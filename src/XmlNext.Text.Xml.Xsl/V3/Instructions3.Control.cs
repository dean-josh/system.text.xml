using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;
using Expr = XmlNext.Text.Xml.XPath3.Expr;
using LiteralExpr = XmlNext.Text.Xml.XPath3.LiteralExpr;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>A text value template (expand-text="yes"): text with {expressions}, each joined with spaces.</summary>
internal sealed class TvtInstr3(Avt text, bool disableEscaping = false) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output) => output.Text(text.Evaluate(runtime), disableEscaping);
}

/// <summary>The state of the xsl:iterate being run: the next values of its parameters, or a break.</summary>
internal sealed class IterationState
{
    public Dictionary<QName, Sequence>? Next { get; set; }

    public bool Broken { get; set; }
}

/// <summary>xsl:iterate (XSLT 3.0 section 7.2).</summary>
internal sealed class IterateInstr3(XExpr select, List<Param3> parameters, Instr3[] body, XExpr? completionSelect, Instr3[]? completion) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        var items = new List<Item>(select.Evaluate(runtime));
        foreach (Param3 parameter in parameters)
        {
            runtime.Frame[parameter.Slot] = runtime.BindingValue(parameter.Select, parameter.Body ?? [], parameter.As, $"the parameter ${parameter.Name}", "XTTE0590");
        }

        IterationState? saved = runtime.Iteration;
        var state = new IterationState();
        runtime.Iteration = state;
        try
        {
            runtime.ForEachFocus(items, _ =>
            {
                if (state.Broken)
                {
                    return;
                }

                state.Next = null;
                runtime.Run(body, output);
                if (state.Next is { } next)
                {
                    foreach (Param3 parameter in parameters)
                    {
                        if (next.TryGetValue(parameter.Name, out Sequence? value))
                        {
                            runtime.Frame[parameter.Slot] = parameter.As is null ? value : runtime.Coerce(value, parameter.As, $"the parameter ${parameter.Name}", "XTTE0590");
                        }
                    }
                }
            }, current: true);

            if (!state.Broken && (completionSelect is not null || completion is not null))
            {
                // xsl:on-completion: the focus is absent; the parameters have their last values.
                Item? item = runtime.Item;
                int position = runtime.Position, size = runtime.Size;
                runtime.Item = null;
                runtime.Position = runtime.Size = 0;
                try
                {
                    if (completionSelect is not null)
                    {
                        foreach (Item result in completionSelect.Evaluate(runtime))
                        {
                            output.Append(result);
                        }
                    }
                    else
                    {
                        runtime.Run(completion!, output);
                    }
                }
                finally
                {
                    runtime.Item = item;
                    runtime.Position = position;
                    runtime.Size = size;
                }
            }
        }
        finally
        {
            runtime.Iteration = saved;
        }
    }
}

internal sealed class NextIterationInstr3(List<WithParam3> parameters) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        IterationState state = runtime.Iteration ?? throw Runtime3.Error("XTSE3120", "xsl:next-iteration is outside xsl:iterate");
        var next = new Dictionary<QName, Sequence>();
        foreach (WithParam3 parameter in parameters)
        {
            next[parameter.Name] = parameter.Evaluate(runtime);
        }

        state.Next = next;
    }
}

internal sealed class BreakInstr3(XExpr? select, Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        IterationState state = runtime.Iteration ?? throw Runtime3.Error("XTSE3120", "xsl:break is outside xsl:iterate");
        if (select is not null)
        {
            foreach (Item item in select.Evaluate(runtime))
            {
                output.Append(item);
            }
        }
        else
        {
            runtime.Run(body, output);
        }

        state.Broken = true;
    }
}

/// <summary>An xsl:catch: the error names it catches (null namespace or local name: any) and its content.</summary>
internal sealed class Catch3(List<(string? NamespaceUri, string? LocalName)> errors, XExpr? select, Instr3[] body)
{
    public bool Catches(string namespaceUri, string localName)
    {
        foreach ((string? ns, string? local) in errors)
        {
            if ((ns is null || ns == namespaceUri) && (local is null || local == localName))
            {
                return true;
            }
        }

        return false;
    }

    public XExpr? Select => select;

    public Instr3[] Body => body;
}

/// <summary>xsl:try / xsl:catch (section 8.3). The output of the try part is buffered, so a caught error leaves none of it.</summary>
internal sealed class TryInstr3(XExpr? select, Instr3[] body, List<Catch3> catches, int[] errorSlots) : Instr3
{
    public const string ErrNamespace = "http://www.w3.org/2005/xqt-errors";

    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        Sequence? result = null;
        string code = string.Empty, description = string.Empty;
        Exception? failure = null;
        try
        {
            result = select is not null ? select.Evaluate(runtime) : runtime.ExecuteSequence(body);
        }
        catch (XsltException e)
        {
            code = e.ErrorCode ?? "FOER0000";
            description = Description(e.InnerException is XPathException inner ? inner.Message : e.Message, code);
            failure = e;
        }
        catch (XPathException e)
        {
            code = e.ErrorCode ?? "FOER0000";
            description = Description(e.Message, code);
            failure = e;
        }

        if (result is not null)
        {
            foreach (Item item in result)
            {
                output.Append(item);
            }

            return;
        }

        // A code without a namespace of its own is in the err namespace (the specification's codes, fn:error's default).
        string ns = ErrNamespace, local = code;
        if (code.StartsWith("Q{", StringComparison.Ordinal) && code.IndexOf('}') is int close and > 1)
        {
            ns = code.Substring(2, close - 2);
            local = code.Substring(close + 1);
        }

        foreach (Catch3 handler in catches)
        {
            if (!handler.Catches(ns, local))
            {
                continue;
            }

            runtime.Frame[errorSlots[0]] = new QNameValue(new XName3(ns, local, ns == ErrNamespace ? "err" : string.Empty));
            runtime.Frame[errorSlots[1]] = new StringValue(description);
            runtime.Frame[errorSlots[2]] = Sequence.Empty;
            runtime.Frame[errorSlots[3]] = Sequence.Empty;
            runtime.Frame[errorSlots[4]] = Sequence.Empty;
            runtime.Frame[errorSlots[5]] = Sequence.Empty;
            runtime.Frame[errorSlots[6]] = Sequence.Empty;
            if (handler.Select is not null)
            {
                foreach (Item item in handler.Select.Evaluate(runtime))
                {
                    output.Append(item);
                }
            }
            else
            {
                runtime.Run(handler.Body, output);
            }

            return;
        }

        ExceptionDispatchInfo.Capture(failure!).Throw(); // no xsl:catch matches: the original error
        throw failure!;
    }

    /// <summary>The error's description without the "CODE: " the messages start with.</summary>
    private static string Description(string message, string code) =>
        message.StartsWith(code + ": ", StringComparison.Ordinal) ? message.Substring(code.Length + 2) : message;
}

/// <summary>xsl:where-populated (section 8.4): the content without its empty items.</summary>
internal sealed class WherePopulatedInstr3(Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        foreach (Item item in runtime.ExecuteSequence(body))
        {
            if (!ContentGroups.IsEmptyItem(item, runtime.Model))
            {
                output.Append(item);
            }
        }
    }
}

/// <summary>
/// A sequence constructor with xsl:on-empty or xsl:on-non-empty (section 8.5): the other instructions run first;
/// xsl:on-non-empty parts are added (in place) only when they produced something, xsl:on-empty only when they did not.
/// </summary>
internal sealed class ContentGroups(List<(Instr3 Instruction, int Kind)> parts) : Instr3
{
    public const int Normal = 0, OnEmpty = 1, OnNonEmpty = 2;

    public static bool IsEmptyItem(Item item, XPathModel model) => item switch
    {
        NodeItem { Node: var node } when node.Type is XPathNodeType.Element or XPathNodeType.Root => HasNoChildren(node, model),
        NodeItem { Node: var node } => model.GetStringValue(node).Length == 0,
        AtomicValue atomic => atomic.Lexical.Length == 0,
        MapItem map => map.EntryCount == 0,
        ArrayItem array => array.Members.Count == 0,
        _ => false,
    };

    private static bool HasNoChildren(XPathNode node, XPathModel model)
    {
        var children = new List<XPathNode>();
        model.AddChildren(node, children);
        return children.Count == 0; // attributes do not count (section 8.4)
    }

    /// <summary>Vacuous items (section 8.4.2): zero-length text, childless documents, zero-length atomic values, arrays of vacuous members.</summary>
    public static bool IsVacuous(Item item, XPathModel model) => item switch
    {
        NodeItem { Node.Type: XPathNodeType.Root } document => HasNoChildren(document.Node, model),
        NodeItem { Node.Type: XPathNodeType.Text } text => model.GetStringValue(text.Node).Length == 0,
        AtomicValue atomic => atomic.Lexical.Length == 0,
        ArrayItem array => array.Members.All(member => member.All(i => IsVacuous(i, model))),
        _ => false,
    };

    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        var results = new Sequence?[parts.Count];
        bool empty = true;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Kind == Normal)
            {
                results[i] = runtime.ExecuteSequence([parts[i].Instruction]);
                foreach (Item item in results[i]!)
                {
                    empty &= IsVacuous(item, runtime.Model);
                }
            }
        }

        for (int i = 0; i < parts.Count; i++)
        {
            Sequence? result = parts[i].Kind switch
            {
                Normal => results[i],
                OnNonEmpty => empty ? null : runtime.ExecuteSequence([parts[i].Instruction]),
                _ => empty ? runtime.ExecuteSequence([parts[i].Instruction]) : null,
            };

            if (result is not null)
            {
                foreach (Item item in result)
                {
                    output.Append(item);
                }
            }
        }
    }
}

/// <summary>A group of instructions run as one (the content of xsl:on-empty and xsl:on-non-empty).</summary>
internal sealed class BlockInstr3(Instr3[] body) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output) => runtime.Run(body, output);
}

/// <summary>xsl:assert (section 23.2): an error when the test is false.</summary>
internal sealed class AssertInstr3(XExpr test, XExpr? select, Instr3[] body, Avt? errorCode, IReadOnlyDictionary<string, string> namespaces) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        if (test.EvaluateBoolean(runtime))
        {
            return;
        }

        string message = select is not null ? runtime.JoinStrings(select.Evaluate(runtime), " ") : runtime.JoinStrings(runtime.ExecuteSequence(body), string.Empty, mergeText: true);
        throw Runtime3.Error(errorCode is null ? "XTMM9001" : Runtime3.ErrorCodeOf(errorCode.Evaluate(runtime), namespaces), $"xsl:assert failed: {message}");
    }
}

/// <summary>xsl:evaluate (section 10.4): an XPath expression made at run time.</summary>
internal sealed class EvaluateInstr3(XExpr xpath, XExpr? contextItem, List<WithParam3> parameters, IReadOnlyDictionary<string, string> namespaces, string? defaultNamespace) : Instr3
{
    public override void Execute(Runtime3 runtime, Receiver3 output)
    {
        string text = runtime.JoinStrings(xpath.Evaluate(runtime), " ");
        var values = new Dictionary<XName3, Sequence>();
        foreach (WithParam3 parameter in parameters)
        {
            values[new XName3(parameter.Name.NamespaceUri, parameter.Name.LocalName)] = parameter.Evaluate(runtime);
        }

        var prefixes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> pair in namespaces)
        {
            if (pair.Key.Length > 0)
            {
                prefixes[pair.Key] = pair.Value;
            }
        }

        if (defaultNamespace is not null)
        {
            prefixes[string.Empty] = defaultNamespace;
        }

        Expr expr;
        int frameSize;
        try
        {
            expr = Parser.Parse(text, new StaticContext(prefixes, new EvaluateHost(values, runtime.Program, namespaces)), out frameSize);
        }
        catch (XPathException e)
        {
            throw Runtime3.Error("XTDE3160", $"xsl:evaluate: '{text}' is not a valid expression: {e.Message}");
        }

        Item? item = contextItem is not null ? contextItem.Evaluate(runtime) switch
        {
            { Count: 0 } => null,
            { Count: 1 } one => one[0],
            _ => throw Runtime3.Error("XTTE3210", "xsl:evaluate: the context item is more than one item"),
        } : null; // without context-item the focus is absent (section 10.4.1)

        DynamicContext context = runtime.PatternContext(frameSize);
        context.ContextItem = item;
        context.Position = context.Size = item is null ? 0 : 1;
        Sequence result;
        try
        {
            result = expr.Evaluate(context);
        }
        catch (XPathException e)
        {
            throw Runtime3.Error(e.ErrorCode ?? "XTDE3160", $"xsl:evaluate '{text}': {e.Message}");
        }

        foreach (Item value in result)
        {
            output.Append(value);
        }
    }

    /// <summary>The with-param values as variables; stylesheet, XSLT and extension functions (section 10.4.2: no stylesheet variables).</summary>
    private sealed class EvaluateHost(Dictionary<XName3, Sequence> values, Program3 program, IReadOnlyDictionary<string, string> namespaces) : IXPath3Host
    {
        public Expr? Variable(XName3 name) => values.TryGetValue(new XName3(name.NamespaceUri, name.LocalName), out Sequence? value) ? new LiteralExpr(value) : null;

        public FunctionDefinition? Function(XName3 name, int arity) =>
            program.FunctionDefinitions.TryGetValue((new QName(name.NamespaceUri, name.LocalName), arity), out FunctionDefinition? definition) ? definition :
            name.NamespaceUri == StaticContext.FnNamespace ? Functions3.Find(name, arity, namespaces, program) : Extensions3.Find(name, arity);
    }
}
