using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Compiler;
using XmlNext.Text.Xml.Xsl.Output;
using XmlNext.Text.Xml.Xsl.Runtime;
using Expr = XmlNext.Text.Xml.XPath3.Expr;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>Runs an XSLT 2.0/3.0 stylesheet: the focus, frames, template rules, functions, globals, keys and documents.</summary>
internal sealed class Runtime3
{
    private readonly XsltOptions _options;
    private readonly Sequence?[] _globals;
    private readonly bool[] _evaluating;
    private readonly Dictionary<(QName, XPathNode), Dictionary<object, List<XPathNode>>> _keyIndexes = new();
    private readonly Dictionary<string, Sequence> _documents = new(StringComparer.Ordinal);
    private readonly Dictionary<QName, Mode3> _emptyModes = new();
    private readonly HashSet<string> _resultDocuments = new(StringComparer.Ordinal);
    private int _depth;

    private Runtime3(Program3 program, XsltOptions options, XsltArguments? arguments)
    {
        Program = program;
        _options = options;
        Arguments = arguments;
        Model = new MultiTreeModel();
        Environment = new Environment3(Model) { HostState = this, Trace = arguments?.OnMessage };
        foreach (KeyValuePair<string, XPath3.DecimalFormat> format in program.DecimalFormats)
        {
            Environment.DecimalFormats[format.Key] = format.Value;
        }

        _globals = new Sequence?[program.Globals.Count];
        _evaluating = new bool[program.Globals.Count];
        Frame = [];
    }

    public Program3 Program { get; }

    public XsltArguments? Arguments { get; }

    public MultiTreeModel Model { get; }

    public Environment3 Environment { get; }

    public HashSet<XmlTextNode> DisabledEscaping { get; } = new();

    public Sequence?[] Frame { get; set; }

    public Item? Item { get; set; }

    public int Position { get; set; }

    public int Size { get; set; }

    /// <summary>current(): the item the current template rule or xsl:for-each is processing.</summary>
    public Item? Current { get; set; }

    public Item? GlobalContext { get; private set; }

    public Rule3? CurrentRule { get; set; }

    public Mode3? CurrentMode { get; set; }

    public Dictionary<QName, Sequence>? Tunnel { get; set; }

    public Sequence? CurrentGroup { get; set; }

    /// <summary>The xsl:merge group being processed.</summary>
    public MergeState? Merge { get; set; }

    private readonly Dictionary<(Accumulator3, XPathNode), Dictionary<XPathNode, (Sequence Before, Sequence After)>> _accumulatorValues = new();

    private readonly HashSet<(Accumulator3, XPathNode)> _computingAccumulators = new();

    /// <summary>accumulator-before() / accumulator-after(): the value of an accumulator at a node.</summary>
    public Sequence AccumulatorValue(QName name, XPathNode node, bool after)
    {
        if (!Program.Accumulators.TryGetValue(name, out Accumulator3? accumulator))
        {
            throw Error("XTDE3340", $"there is no accumulator named {name}");
        }

        if (node.Type == XPathNodeType.Attribute)
        {
            throw Error("XTDE3360", "accumulators have no values at attribute nodes");
        }

        XPathNode root = Model.GetRoot(node);
        if (!_accumulatorValues.TryGetValue((accumulator, root), out var values))
        {
            // A rule that asks for the value of its own accumulator on the same tree (directly or not) is XTDE3400.
            if (!_computingAccumulators.Add((accumulator, root)))
            {
                throw Error("XTDE3400", $"the accumulator {name} depends on its own value");
            }

            try
            {
                _accumulatorValues[(accumulator, root)] = values = Accumulators.Compute(accumulator, root, this);
            }
            finally
            {
                _computingAccumulators.Remove((accumulator, root));
            }
        }

        return values.TryGetValue(node, out var value) ? (after ? value.After : value.Before) : throw Error("XTDE3360", "the node is not in the tree the accumulator was computed for");
    }

    /// <summary>The principal result as a sequence (output methods json and adaptive: no tree is built).</summary>
    public static (Sequence Result, XPathModel Model) RunRaw(Program3 program, XsltOptions options, XPathNode input, XsltArguments? arguments)
    {
        var runtime = new Runtime3(program, options, arguments);
        input = runtime.StripSpace(input);
        runtime.GlobalContext = new NodeItem(input);
        var output = new SequenceReceiver3(runtime);
        runtime.Item = runtime.Current = runtime.GlobalContext;
        runtime.Position = runtime.Size = 1;
        try
        {
            if (program.InitialTemplate is { } initial && program.NamedTemplates.TryGetValue(initial, out Template3? template) &&
                program.DefaultMode.Find(runtime.GlobalContext, runtime, int.MinValue, int.MaxValue) is null)
            {
                runtime.InvokeTemplate(template, null, null, output, null, null);
            }
            else
            {
                runtime.ApplyTemplates([runtime.GlobalContext], program.DefaultMode, null, null, output);
            }
        }
        catch (InsufficientExecutionStackException)
        {
            throw Error("XTDE0000", "the transformation recursed too deeply (the stack is nearly full)");
        }

        return (output.ToSequence(), runtime.Model);
    }

    /// <summary>The xsl:iterate being run (for xsl:next-iteration and xsl:break).</summary>
    public IterationState? Iteration { get; set; }

    public Sequence? CurrentGroupingKey { get; set; }

    /// <summary>The captured groups of the current xsl:analyze-string match (null outside xsl:matching-substring).</summary>
    public string[]? RegexGroups { get; set; }

    // ------------------------------------------------------------------ errors

    public static XsltException Error(string code, string message) => new($"{code}: {message}") { ErrorCode = code };

    /// <summary>An error-code attribute value as an error code: local name for err: codes, else Q{uri}local.</summary>
    public static string ErrorCodeOf(string text, IReadOnlyDictionary<string, string> namespaces)
    {
        text = text.Trim();
        string uri = TryInstr3.ErrNamespace, local = text;
        if (text.StartsWith("Q{", StringComparison.Ordinal) && text.IndexOf('}') is int close and > 1)
        {
            uri = text.Substring(2, close - 2);
            local = text.Substring(close + 1);
        }
        else if (text.IndexOf(':') is int colon and > 0)
        {
            string prefix = text.Substring(0, colon);
            local = text.Substring(colon + 1);
            uri = namespaces.TryGetValue(prefix, out string? declared) ? declared : prefix == "err" ? TryInstr3.ErrNamespace : throw Error("XTDE1390", $"the prefix of the error code '{text}' is not declared");
        }

        return uri == TryInstr3.ErrNamespace ? local : "Q{" + uri + "}" + local;
    }

    private static XsltException Wrap(XPathException error, string expression) =>
        new($"{error.Message} (in '{expression}')", error) { ErrorCode = error.ErrorCode };

    // ------------------------------------------------------------------ the entry point

    public static ResultTree Run(Program3 program, XsltOptions options, XPathNode input, XsltArguments? arguments)
    {
        var runtime = new Runtime3(program, options, arguments);
        input = runtime.StripSpace(input);
        runtime.GlobalContext = new NodeItem(input);
        var builder = new TreeBuilder(runtime.DisabledEscaping);
        var output = new TreeReceiver3(builder, runtime);
        runtime.Item = runtime.Current = runtime.GlobalContext;
        runtime.Position = runtime.Size = 1;
        try
        {
            // xsl:initial-template runs only when no template rule could process the input.
            if (program.InitialTemplate is { } initial && program.NamedTemplates.TryGetValue(initial, out Template3? template) &&
                program.DefaultMode.Find(runtime.GlobalContext, runtime, int.MinValue, int.MaxValue) is null)
            {
                runtime.InvokeTemplate(template, null, null, output, null, null);
            }
            else
            {
                runtime.ApplyTemplates([runtime.GlobalContext], program.DefaultMode, null, null, output);
            }
        }
        catch (InsufficientExecutionStackException)
        {
            throw Error("XTDE0000", "the transformation recursed too deeply (the stack is nearly full)");
        }

        ResultTree tree = builder.Finish();
        if (program.CharacterMap is { } map)
        {
            ApplyCharacterMap(tree.Document, map, runtime.DisabledEscaping);
        }

        return tree;
    }

    // ------------------------------------------------------------------ expressions

    public DynamicContext NewContext(int frameSize) =>
        new(Environment, frameSize == 0 ? [] : new Sequence?[frameSize]) { ContextItem = Item, Position = Position, Size = Size };

    public DynamicContext PatternContext(int frameSize) => new(Environment, frameSize == 0 ? [] : new Sequence?[frameSize]);

    public Sequence Evaluate(Expr expr, int frameSize, string text)
    {
        try
        {
            return expr.Evaluate(NewContext(frameSize));
        }
        catch (XPathException e)
        {
            throw Wrap(e, text);
        }
    }

    public bool EvaluateBoolean(Expr expr, int frameSize, string text)
    {
        try
        {
            return expr.EffectiveBoolean(NewContext(frameSize));
        }
        catch (XPathException e)
        {
            throw Wrap(e, text);
        }
    }

    /// <summary>The string values of items joined by a separator (adjacent text nodes merged first when building simple content).</summary>
    public string JoinStrings(Sequence values, string separator, bool mergeText = false)
    {
        var parts = new List<string>();
        bool previousText = false;
        foreach (Item item in values)
        {
            bool isText = mergeText && item is NodeItem { Node.Type: XPathNodeType.Text };
            string text = item switch
            {
                AtomicValue atomic => atomic.Lexical,
                NodeItem node => Model.GetStringValue(node.Node),
                ArrayItem array => JoinStrings(Values.Atomize(array, Model), " "),
                _ => throw Error("XTDE0450", "a function item has no string value"),
            };

            if (isText && previousText)
            {
                parts[parts.Count - 1] += text;
            }
            else if (!(isText && text.Length == 0))
            {
                parts.Add(text);
            }

            previousText = isText;
        }

        return string.Join(separator, parts);
    }

    /// <summary>Converts a value to a declared type; <paramref name="code"/> is the XSLT error for a mismatch (else the XPath one).</summary>
    public Sequence Coerce(Sequence value, SequenceType type, string what, string? code = null)
    {
        try
        {
            return Values.Coerce(value, type, Model, what);
        }
        catch (XPathException e)
        {
            throw Error(code ?? e.ErrorCode ?? "XPTY0004", e.Message);
        }
    }

    // ------------------------------------------------------------------ sequence constructors

    public void Run(Instr3[] body, Receiver3 output)
    {
        foreach (Instr3 instruction in body)
        {
            try
            {
                instruction.Execute(this, output);
            }
            catch (XsltException e) when (e.LineNumber is null && instruction.Line is not null)
            {
                e.LineNumber = instruction.Line;
                throw;
            }
        }
    }

    public Sequence ExecuteSequence(Instr3[] body)
    {
        var receiver = new SequenceReceiver3(this);
        Run(body, receiver);
        return receiver.ToSequence();
    }

    /// <summary>A temporary tree: a new document node holding the content (section 9.4).</summary>
    public NodeItem TemporaryTree(Instr3[] body)
    {
        var builder = new TreeBuilder(DisabledEscaping);
        Run(body, new TreeReceiver3(builder, this));
        return new NodeItem(MutableXPathModel.FromNode(builder.Document));
    }

    /// <summary>The value of a variable or parameter: select, or the content as a temporary tree (no 'as') or a sequence.</summary>
    public Sequence BindingValue(XExpr? select, Instr3[] body, SequenceType? type, string what, string code)
    {
        Sequence value;
        if (select is not null)
        {
            value = select.Evaluate(this);
        }
        else if (body.Length == 0)
        {
            value = type is null ? StringValue.EmptyString : Sequence.Empty;
        }
        else
        {
            value = type is null ? TemporaryTree(body) : ExecuteSequence(body);
        }

        return type is null ? value : Coerce(value, type, what, code);
    }

    // ------------------------------------------------------------------ focus

    public void WithFocus(Item item, Action action)
    {
        Item? savedItem = Item;
        int savedPosition = Position, savedSize = Size;
        Item = item;
        Position = Size = 1;
        try
        {
            action();
        }
        finally
        {
            Item = savedItem;
            Position = savedPosition;
            Size = savedSize;
        }
    }

    public void ForEachFocus(List<Item> items, Action<int> action, bool current = false)
    {
        Item? savedItem = Item, savedCurrent = Current;
        int savedPosition = Position, savedSize = Size;
        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                Item = items[i];
                Position = i + 1;
                Size = items.Count;
                if (current)
                {
                    Current = items[i];
                }

                action(i);
            }
        }
        finally
        {
            Item = savedItem;
            Current = savedCurrent;
            Position = savedPosition;
            Size = savedSize;
        }
    }

    /// <summary>xsl:matching-substring / xsl:non-matching-substring: the substring is the context item.</summary>
    public void WithText(string text, string[]? groups, Action action)
    {
        string[]? savedGroups = RegexGroups;
        RegexGroups = groups;
        try
        {
            WithFocus(new StringValue(text), action);
        }
        finally
        {
            RegexGroups = savedGroups;
        }
    }

    public void RunGroups(List<(List<Item> Items, Sequence? Key)> groups, Instr3[] body, Receiver3 output)
    {
        Sequence? savedGroup = CurrentGroup, savedKey = CurrentGroupingKey;
        var leaders = new List<Item>(groups.Count);
        foreach (var group in groups)
        {
            leaders.Add(group.Items[0]);
        }

        try
        {
            ForEachFocus(leaders, i =>
            {
                CurrentGroup = Sequence.From(groups[i].Items);
                CurrentGroupingKey = groups[i].Key;
                Run(body, output);
            }, current: true);
        }
        finally
        {
            CurrentGroup = savedGroup;
            CurrentGroupingKey = savedKey;
        }
    }

    public Sequence ChildNodes()
    {
        if (Item is not NodeItem { Node: var node })
        {
            throw Error("XTTE0510", "xsl:apply-templates without select needs a node as the context item");
        }

        var children = new List<XPathNode>();
        Model.AddChildren(node, children);
        var items = new List<Item>(children.Count);
        foreach (XPathNode child in children)
        {
            items.Add(new NodeItem(child));
        }

        return Sequence.From(items);
    }

    // ------------------------------------------------------------------ templates

    private void Enter()
    {
        if (++_depth > _options.MaxDepth)
        {
            _depth = 0;
            throw Error("XTDE0000", $"templates or functions are nested more than {_options.MaxDepth} levels deep (XsltOptions.MaxDepth)");
        }

        RuntimeHelpers.EnsureSufficientExecutionStack();
    }

    public Mode3 FindMode(QName name)
    {
        if (name.Equals(QName.None))
        {
            return Program.DefaultMode;
        }

        if (Program.Modes.TryGetValue(name, out Mode3? mode))
        {
            return mode;
        }

        if (!_emptyModes.TryGetValue(name, out mode))
        {
            _emptyModes[name] = mode = new Mode3(name, new List<Rule3>());
        }

        return mode;
    }

    public (Dictionary<QName, Sequence>? Normal, Dictionary<QName, Sequence>? Tunnel) EvaluateParams(List<WithParam3> parameters)
    {
        Dictionary<QName, Sequence>? normal = null;
        Dictionary<QName, Sequence>? tunnel = Tunnel;
        foreach (WithParam3 parameter in parameters)
        {
            Sequence value = parameter.Evaluate(this);
            if (parameter.Tunnel)
            {
                tunnel = tunnel is null ? new Dictionary<QName, Sequence>() : ReferenceEquals(tunnel, Tunnel) ? new Dictionary<QName, Sequence>(tunnel) : tunnel;
                tunnel[parameter.Name] = value;
            }
            else
            {
                (normal ??= new Dictionary<QName, Sequence>())[parameter.Name] = value;
            }
        }

        return (normal, tunnel);
    }

    public void ApplyTemplates(List<Item> items, Mode3 mode, Dictionary<QName, Sequence>? normal, Dictionary<QName, Sequence>? tunnel, Receiver3 output)
    {
        ForEachFocus(items, i =>
        {
            Item item = items[i];
            Rule3? rule = mode.Find(item, this, int.MinValue, int.MaxValue);
            if (rule is not null)
            {
                InvokeTemplate(rule.Template, normal, tunnel, output, rule, mode);
            }
            else
            {
                BuiltIn(item, mode, normal, tunnel, output);
            }
        }, current: true);
    }

    private void BuiltIn(Item item, Mode3 mode, Dictionary<QName, Sequence>? normal, Dictionary<QName, Sequence>? tunnel, Receiver3 output)
    {
        if (item is not NodeItem { Node: var node })
        {
            switch (mode.OnNoMatch)
            {
                case OnNoMatch.Fail:
                    throw Error("XTDE0555", $"no template rule of the mode matches the {((AtomicValue?)(item as AtomicValue))?.Type.ToString() ?? "item"}");
                case OnNoMatch.TextOnlyCopy:
                    if (item is AtomicValue atomic)
                    {
                        output.Text(atomic.Lexical);
                    }

                    return;
                case OnNoMatch.DeepCopy or OnNoMatch.ShallowCopy:
                    output.Append(item);
                    return;
                default:
                    return;
            }
        }

        bool container = node.Type is XPathNodeType.Root or XPathNodeType.Element;
        switch (mode.OnNoMatch)
        {
            case OnNoMatch.TextOnlyCopy:
                if (container)
                {
                    ApplyTemplates(new List<Item>(ChildrenOf(node)), mode, normal, tunnel, output);
                }
                else if (node.Type is XPathNodeType.Text or XPathNodeType.Attribute)
                {
                    output.Text(Model.GetStringValue(node));
                }

                return;
            case OnNoMatch.DeepCopy:
                CopyNode(node, output, copyNamespaces: true);
                return;
            case OnNoMatch.ShallowCopy:
                if (node.Type == XPathNodeType.Element)
                {
                    (string prefix, string local) = SplitName(Model.GetName(node));
                    output.StartElement(prefix, local, Model.GetNamespaceUri(node));
                    CopyNamespaces(node, output, inherited: true);
                    var content = new List<Item>(AttributesOf(node));
                    content.AddRange(ChildrenOf(node));
                    ApplyTemplates(content, mode, normal, tunnel, output);
                    output.EndElement();
                }
                else if (node.Type == XPathNodeType.Root)
                {
                    ApplyTemplates(new List<Item>(ChildrenOf(node)), mode, normal, tunnel, output);
                }
                else
                {
                    CopyNode(node, output, copyNamespaces: true);
                }

                return;
            case OnNoMatch.ShallowSkip:
                if (container)
                {
                    var content = new List<Item>(node.Type == XPathNodeType.Element ? AttributesOf(node) : []);
                    content.AddRange(ChildrenOf(node));
                    ApplyTemplates(content, mode, normal, tunnel, output);
                }

                return;
            case OnNoMatch.DeepSkip:
                if (node.Type == XPathNodeType.Root)
                {
                    ApplyTemplates(new List<Item>(ChildrenOf(node)), mode, normal, tunnel, output);
                }

                return;
            default:
                throw Error("XTDE0555", $"no template rule of the mode matches the node {Model.GetName(node)}");
        }
    }

    private List<Item> ChildrenOf(XPathNode node)
    {
        var children = new List<XPathNode>();
        Model.AddChildren(node, children);
        return children.ConvertAll<Item>(n => new NodeItem(n));
    }

    private List<Item> AttributesOf(XPathNode node)
    {
        var attributes = new List<XPathNode>();
        Model.AddAttributes(node, attributes);
        return attributes.ConvertAll<Item>(n => new NodeItem(n));
    }

    public void InvokeTemplate(Template3 template, Dictionary<QName, Sequence>? normal, Dictionary<QName, Sequence>? tunnel, Receiver3 output, Rule3? rule, Mode3? mode)
    {
        Enter();
        Sequence?[] savedFrame = Frame;
        Rule3? savedRule = CurrentRule;
        Mode3? savedMode = CurrentMode;
        Dictionary<QName, Sequence>? savedTunnel = Tunnel;
        try
        {
            Frame = template.FrameSize == 0 ? [] : new Sequence?[template.FrameSize];
            Tunnel = tunnel;
            BindParams(template.Params, normal, tunnel, $"the template {template.Name?.ToString() ?? template.Match?.Text}");
            CurrentRule = rule;
            CurrentMode = mode;
            if (template.As is { } type)
            {
                foreach (Item item in Coerce(ExecuteSequence(template.Body), type, "the result of the template", "XTTE0505"))
                {
                    output.Append(item);
                }
            }
            else
            {
                Run(template.Body, output);
            }
        }
        finally
        {
            Frame = savedFrame;
            CurrentRule = savedRule;
            CurrentMode = savedMode;
            Tunnel = savedTunnel;
            _depth--;
        }
    }

    private void BindParams(List<Param3> parameters, Dictionary<QName, Sequence>? normal, Dictionary<QName, Sequence>? tunnel, string owner)
    {
        foreach (Param3 parameter in parameters)
        {
            Dictionary<QName, Sequence>? supplied = parameter.Tunnel ? tunnel : normal;
            if (supplied is not null && supplied.TryGetValue(parameter.Name, out Sequence? value))
            {
                Frame[parameter.Slot] = parameter.As is null ? value : Coerce(value, parameter.As, $"the parameter ${parameter.Name} of {owner}", "XTTE0590");
            }
            else if (parameter.Required)
            {
                throw Error("XTDE0700", $"the required parameter ${parameter.Name} of {owner} has no value");
            }
            else
            {
                Frame[parameter.Slot] = BindingValue(parameter.Select, parameter.Body ?? [], parameter.As, $"the parameter ${parameter.Name}", "XTTE0590");
            }
        }
    }

    public void NextMatch(bool imports, Dictionary<QName, Sequence>? normal, Dictionary<QName, Sequence>? tunnel, Receiver3 output)
    {
        Rule3 rule = CurrentRule ?? throw Error("XTDE0560", $"{(imports ? "xsl:apply-imports" : "xsl:next-match")} needs a current template rule");
        Item item = Current ?? throw Error("XTDE0560", "there is no current item");
        Mode3 mode = CurrentMode ?? Program.DefaultMode;
        Rule3? next = imports
            ? mode.Find(item, this, rule.Template.MinImportPrecedence, rule.Template.Precedence - 1)
            : mode.Find(item, this, int.MinValue, int.MaxValue, after: rule);
        if (next is not null)
        {
            InvokeTemplate(next.Template, normal, tunnel, output, next, mode);
        }
        else
        {
            BuiltIn(item, mode, normal, tunnel, output);
        }
    }

    // ------------------------------------------------------------------ functions and globals

    public Sequence CallFunction(Function3 function, Sequence[] arguments)
    {
        Enter();
        Sequence?[] savedFrame = Frame;
        Item? savedItem = Item, savedCurrent = Current;
        int savedPosition = Position, savedSize = Size;
        Dictionary<QName, Sequence>? savedTunnel = Tunnel;
        Sequence? savedGroup = CurrentGroup, savedKey = CurrentGroupingKey;
        Rule3? savedRule = CurrentRule;
        try
        {
            Frame = function.FrameSize == 0 ? [] : new Sequence?[function.FrameSize];
            for (int i = 0; i < function.Params.Count; i++)
            {
                Frame[function.Params[i].Slot] = arguments[i];
            }

            // The focus is absent in a function body (section 10.3.4).
            Item = Current = null;
            Position = Size = 0;
            Tunnel = null;
            CurrentGroup = CurrentGroupingKey = null;
            CurrentRule = null;
            Sequence result = ExecuteSequence(function.Body);
            return function.As is null ? result : Coerce(result, function.As, $"the result of the function {function.Name}");
        }
        finally
        {
            Frame = savedFrame;
            Item = savedItem;
            Current = savedCurrent;
            Position = savedPosition;
            Size = savedSize;
            Tunnel = savedTunnel;
            CurrentGroup = savedGroup;
            CurrentGroupingKey = savedKey;
            CurrentRule = savedRule;
            _depth--;
        }
    }

    public Sequence GetGlobal(Global3 global)
    {
        if (_globals[global.Index] is { } value)
        {
            return value;
        }

        if (_evaluating[global.Index])
        {
            throw Error("XTDE0640", $"the global variable ${global.Name} depends on itself");
        }

        _evaluating[global.Index] = true;
        Sequence?[] savedFrame = Frame;
        Item? savedItem = Item, savedCurrent = Current;
        int savedPosition = Position, savedSize = Size;
        try
        {
            Frame = global.FrameSize == 0 ? [] : new Sequence?[global.FrameSize];
            Item = Current = GlobalContext;
            Position = Size = GlobalContext is null ? 0 : 1;
            if (global.IsParameter && Arguments is not null && Arguments.Parameters.TryGetValue((global.Name.NamespaceUri, global.Name.LocalName), out object? supplied))
            {
                value = XPathItem.FromClr(supplied, Model);
                if (global.As is { } type)
                {
                    value = Coerce(value, type, $"the parameter ${global.Name}", "XTTE0590");
                }
            }
            else if (global.IsParameter && global.Required)
            {
                throw Error("XTDE0050", $"the required stylesheet parameter ${global.Name} has no value");
            }
            else
            {
                value = BindingValue(global.Select, global.Body ?? [], global.As, $"the variable ${global.Name}", global.IsParameter ? "XTTE0590" : "XTTE0570");
            }

            _globals[global.Index] = value;
            return value;
        }
        finally
        {
            _evaluating[global.Index] = false;
            Frame = savedFrame;
            Item = savedItem;
            Current = savedCurrent;
            Position = savedPosition;
            Size = savedSize;
        }
    }

    // ------------------------------------------------------------------ attribute sets, messages

    public void UseAttributeSets(List<QName> names, Receiver3 output)
    {
        foreach (QName name in names)
        {
            AttributeSet3 set = Program.AttributeSets[name];
            UseAttributeSets(set.UsedSets, output);
            Sequence?[] saved = Frame;
            Frame = set.FrameSize == 0 ? [] : new Sequence?[set.FrameSize];
            try
            {
                foreach (Instr3 attribute in set.Attributes)
                {
                    attribute.Execute(this, output);
                }
            }
            finally
            {
                Frame = saved;
            }
        }
    }

    public void Message(string text) => Arguments?.OnMessage?.Invoke(text);

    // ------------------------------------------------------------------ copying

    public static (string Prefix, string LocalName) SplitName(string name)
    {
        int colon = name.IndexOf(':');
        return colon < 0 ? (string.Empty, name) : (name.Substring(0, colon), name.Substring(colon + 1));
    }

    /// <summary>Copies a node of any tree (xsl:copy-of, nodes added to a tree).</summary>
    public void CopyNode(XPathNode node, Receiver3 output, bool copyNamespaces, bool top = true)
    {
        switch (node.Type)
        {
            case XPathNodeType.Root:
                foreach (Item child in ChildrenOf(node))
                {
                    CopyNode(((NodeItem)child).Node, output, copyNamespaces, top);
                }

                return;
            case XPathNodeType.Element:
                (string prefix, string local) = SplitName(Model.GetName(node));
                output.StartElement(prefix, local, Model.GetNamespaceUri(node));
                if (copyNamespaces)
                {
                    CopyNamespaces(node, output, inherited: top);
                }

                foreach (Item attribute in AttributesOf(node))
                {
                    CopyNode(((NodeItem)attribute).Node, output, copyNamespaces, top: false);
                }

                foreach (Item child in ChildrenOf(node))
                {
                    CopyNode(((NodeItem)child).Node, output, copyNamespaces, top: false);
                }

                output.EndElement();
                return;
            case XPathNodeType.Attribute:
                (string attributePrefix, string attributeLocal) = SplitName(Model.GetName(node));
                output.Attribute(attributePrefix, attributeLocal, Model.GetNamespaceUri(node), Model.GetStringValue(node));
                return;
            case XPathNodeType.Text:
                output.Text(Model.GetStringValue(node), node.Owner is XmlTextNode text && DisabledEscaping.Contains(text));
                return;
            case XPathNodeType.Comment:
                output.Comment(Model.GetStringValue(node));
                return;
            default:
                output.ProcessingInstruction(Model.GetName(node), Model.GetStringValue(node));
                return;
        }
    }

    /// <summary>The namespace declarations of an element (and, for the top of a copy, those it inherits).</summary>
    public void CopyNamespaces(XPathNode element, Receiver3 output, bool inherited)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (XPathNode current = element; ; )
        {
            var declarations = new List<KeyValuePair<string, string>>();
            Model.AddNamespaceDeclarations(current, declarations);
            foreach (KeyValuePair<string, string> declaration in declarations)
            {
                if (seen.Add(declaration.Key) && declaration.Value.Length > 0)
                {
                    output.Namespace(declaration.Key, declaration.Value);
                }
            }

            if (!inherited || !Model.TryGetParent(current, out XPathNode parent) || parent.Type != XPathNodeType.Element)
            {
                return;
            }

            current = parent;
        }
    }

    /// <summary>The nodes before <paramref name="node"/> in reverse document order, ancestors included (xsl:number level="any").</summary>
    public static void Preceding(XPathNode node, XPathModel model, List<XPathNode> result)
    {
        XPathNode current = node;
        while (model.TryGetParent(current, out XPathNode parent))
        {
            if (current.Type != XPathNodeType.Attribute)
            {
                var siblings = new List<XPathNode>();
                model.AddChildren(parent, siblings);
                int index = siblings.IndexOf(current);
                for (int i = index - 1; i >= 0; i--)
                {
                    AddSubtreeReversed(siblings[i], model, result);
                }
            }

            result.Add(parent);
            current = parent;
        }
    }

    private static void AddSubtreeReversed(XPathNode node, XPathModel model, List<XPathNode> result)
    {
        var children = new List<XPathNode>();
        model.AddChildren(node, children);
        for (int i = children.Count - 1; i >= 0; i--)
        {
            AddSubtreeReversed(children[i], model, result);
        }

        result.Add(node);
    }

    // ------------------------------------------------------------------ keys

    public Sequence Key(QName name, Sequence values, XPathNode top)
    {
        if (!Program.Keys.TryGetValue(name, out List<Key3>? definitions))
        {
            throw Error("XTDE1260", $"there is no key named {name}");
        }

        XPathNode root = Model.GetRoot(top);
        if (!_keyIndexes.TryGetValue((name, root), out Dictionary<object, List<XPathNode>>? index))
        {
            _keyIndexes[(name, root)] = index = BuildKeyIndex(definitions, root);
        }

        var found = new HashSet<XPathNode>();
        var nodes = new List<XPathNode>();
        foreach (Item value in Values.Atomize(values, Model))
        {
            if (index.TryGetValue(KeyOf((AtomicValue)value), out List<XPathNode>? list))
            {
                foreach (XPathNode node in list)
                {
                    if (found.Add(node) && (top.Type == XPathNodeType.Root || node.Equals(top) || Model.Contains(top, node)))
                    {
                        nodes.Add(node);
                    }
                }
            }
        }

        nodes.Sort(Model.Compare);
        return Sequence.From(nodes.ConvertAll<Item>(n => new NodeItem(n)));
    }

    private static object KeyOf(AtomicValue value) =>
        MapItem.KeyOf(value.Type == XsType.UntypedAtomic || value.Type == XsType.AnyURI ? new StringValue(value.Lexical) : value);

    private Dictionary<object, List<XPathNode>> BuildKeyIndex(List<Key3> definitions, XPathNode root)
    {
        var index = new Dictionary<object, List<XPathNode>>();
        var all = new List<XPathNode>();
        Collect(root, all);
        Sequence?[] savedFrame = Frame;
        Item? savedItem = Item, savedCurrent = Current;
        int savedPosition = Position, savedSize = Size;
        try
        {
            foreach (XPathNode node in all)
            {
                var item = new NodeItem(node);
                foreach (Key3 key in definitions)
                {
                    if (!key.Match.Matches(item, this))
                    {
                        continue;
                    }

                    Frame = key.FrameSize == 0 ? [] : new Sequence?[key.FrameSize];
                    Item = Current = item;
                    Position = Size = 1;
                    Sequence used = key.Use is not null ? key.Use.Evaluate(this) : ExecuteSequence(key.UseBody!);
                    foreach (Item value in Values.Atomize(used, Model))
                    {
                        object k = KeyOf((AtomicValue)value);
                        if (!index.TryGetValue(k, out List<XPathNode>? list))
                        {
                            index[k] = list = new List<XPathNode>();
                        }

                        if (list.Count == 0 || !list[list.Count - 1].Equals(node))
                        {
                            list.Add(node);
                        }
                    }
                }
            }
        }
        finally
        {
            Frame = savedFrame;
            Item = savedItem;
            Current = savedCurrent;
            Position = savedPosition;
            Size = savedSize;
        }

        return index;

        void Collect(XPathNode node, List<XPathNode> result)
        {
            var stack = new Stack<XPathNode>();
            stack.Push(node);
            var buffer = new List<XPathNode>();
            while (stack.Count > 0)
            {
                XPathNode current = stack.Pop();
                result.Add(current);
                buffer.Clear();
                Model.AddAttributes(current, buffer);
                result.AddRange(buffer);
                buffer.Clear();
                Model.AddChildren(current, buffer);
                for (int i = buffer.Count - 1; i >= 0; i--)
                {
                    stack.Push(buffer[i]);
                }
            }
        }
    }

    // ------------------------------------------------------------------ documents

    public Uri ResolveUri(string href, string? baseUri)
    {
        if (Uri.TryCreate(href, UriKind.Absolute, out Uri? absolute))
        {
            return absolute!;
        }

        Uri? b = baseUri is not null && Uri.TryCreate(baseUri, UriKind.Absolute, out Uri? given) ? given : _options.BaseUri;
        if (b is { IsAbsoluteUri: true })
        {
            return new Uri(b, href);
        }

        throw Error("FODC0005", $"'{href}' is a relative URI: set XsltOptions.BaseUri to resolve it");
    }

    private Stream OpenResource(Uri uri, string code)
    {
        if (!_options.EnableDocumentFunction)
        {
            throw Error(code, $"'{uri}' cannot be read: XsltOptions.EnableDocumentFunction is off");
        }

        return _options.ResolveDocument?.Invoke(uri) ?? throw Error(code, $"'{uri}' cannot be read: XsltOptions.ResolveDocument returned nothing");
    }

    /// <summary>fn:doc and document(): the document at a URI (read once per transformation).</summary>
    public Sequence Document(string href, string? baseUri)
    {
        Uri uri = ResolveUri(href, baseUri);
        string key = uri.AbsoluteUri;
        if (_documents.TryGetValue(key, out Sequence? cached))
        {
            return cached;
        }

        XmlDocumentNode document;
        using (Stream stream = OpenResource(uri, "FODC0002"))
        {
            try
            {
                document = XmlDocumentNode.Parse(stream, new XmlDocumentOptions { PreserveWhitespace = true, MaxDocumentSize = _options.MaxDocumentSize });
            }
            catch (XmlException e)
            {
                throw Error("FODC0002", $"'{uri}' is not a well-formed XML document: {e.Message}");
            }
        }

        var item = new NodeItem(StripSpace(MutableXPathModel.FromNode(document)));
        _documents[key] = item;
        return item;
    }

    public bool DocumentAvailable(string href, string? baseUri)
    {
        try
        {
            Document(href, baseUri);
            return true;
        }
        catch (XsltException)
        {
            return false;
        }
    }

    /// <summary>fn:unparsed-text: the text of a resource (UTF-8 unless an encoding is given).</summary>
    public string UnparsedText(string href, string? encoding)
    {
        Uri uri = ResolveUri(href, null);
        using Stream stream = OpenResource(uri, "FOUT1170");
        Encoding enc;
        try
        {
            enc = string.IsNullOrEmpty(encoding) ? new UTF8Encoding(false) : Encoding.GetEncoding(encoding!);
        }
        catch (ArgumentException)
        {
            throw Error("FOUT1190", $"the encoding '{encoding}' is not supported");
        }

        using var reader = new StreamReader(stream, enc, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[8192];
        var builder = new StringBuilder();
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            builder.Append(buffer, 0, read);
            if (_options.MaxDocumentSize > 0 && builder.Length > _options.MaxDocumentSize)
            {
                throw Error("FOUT1170", $"'{uri}' is larger than XsltOptions.MaxDocumentSize");
            }
        }

        return builder.ToString();
    }

    // ------------------------------------------------------------------ xsl:result-document

    public void ResultDocument(string href, QName? format, Dictionary<string, Avt> overrides, Instr3[] body)
    {
        if (!_resultDocuments.Add(href))
        {
            throw Error("XTDE1490", $"xsl:result-document: '{href}' is written twice");
        }

        XsltOutputSettings settings = (format is { } name
            ? Program.NamedOutputs.TryGetValue(name, out XsltOutputSettings? named) ? named : throw Error("XTDE1460", $"there is no output definition named {name}")
            : Program.Output).Clone();
        foreach (KeyValuePair<string, Avt> pair in overrides)
        {
            string value = pair.Value.Evaluate(this).Trim();
            switch (pair.Key)
            {
                case "method":
                    settings.Method = value switch
                    {
                        "xml" or "xhtml" => XsltOutputMethod.Xml,
                        "html" => XsltOutputMethod.Html,
                        "text" => XsltOutputMethod.Text,
                        "json" => XsltOutputMethod.Json,
                        "adaptive" => XsltOutputMethod.Adaptive,
                        _ => throw Error("XTDE0030", $"xsl:result-document: '{value}' is not a supported method"),
                    };
                    break;
                case "indent":
                    settings.Indent = value is "yes" or "true" or "1";
                    break;
                case "omit-xml-declaration":
                    settings.OmitXmlDeclaration = value is "yes" or "true" or "1";
                    break;
                case "encoding":
                    settings.Encoding = value;
                    break;
                case "media-type":
                    settings.MediaType = value;
                    break;
                case "doctype-public":
                    settings.DoctypePublic = value;
                    break;
                case "doctype-system":
                    settings.DoctypeSystem = value;
                    break;
                case "standalone":
                    settings.Standalone = value is "yes" or "true" or "1";
                    break;
            }
        }

        Func<string, Stream?> open = Arguments?.OpenResultDocument
            ?? throw Error("XTDE1490", $"xsl:result-document '{href}': set XsltArguments.OpenResultDocument to receive secondary results");
        if (settings.Method is XsltOutputMethod.Json or XsltOutputMethod.Adaptive)
        {
            // The raw methods serialize the content as a sequence (no tree is built).
            string text = Serialize(ExecuteSequence(body), settings);
            using Stream raw = open(href) ?? throw Error("XTDE1490", $"xsl:result-document: no stream for '{href}'");
            using var rawWriter = new StreamWriter(raw, XsltSerializer.GetEncoding(settings.Encoding, out _), 16 * 1024, leaveOpen: true);
            rawWriter.Write(text);
            return;
        }

        var builder = new TreeBuilder(DisabledEscaping);
        Run(body, new TreeReceiver3(builder, this));
        ResultTree tree = builder.Finish();
        if (Program.CharacterMap is { } map)
        {
            ApplyCharacterMap(tree.Document, map, DisabledEscaping);
        }

        using Stream stream = open(href) ?? throw Error("XTDE1490", $"xsl:result-document: no stream for '{href}'");
        XsltOutputSettings effective = XsltSerializer.Effective(settings, tree);
        Encoding encoding = XsltSerializer.GetEncoding(effective.Encoding, out string encodingName);
        using var writer = new StreamWriter(stream, encoding, 16 * 1024, leaveOpen: true);
        XsltSerializer.Write(tree, effective, writer, encodingName);
    }

    /// <summary>Serializes a sequence with the json or adaptive method.</summary>
    public string Serialize(Sequence value, XsltOutputSettings settings)
    {
        var parameters = new Serializer.Parameters
        {
            Method = settings.Method == XsltOutputMethod.Json ? "json" : "adaptive",
            Indent = settings.Indent ?? false,
        };

        try
        {
            return Serializer.Serialize(value, parameters, Model);
        }
        catch (XPathException e)
        {
            throw new XsltException(e.Message, e) { ErrorCode = e.ErrorCode };
        }
    }

    // ------------------------------------------------------------------ whitespace stripping

    private bool Strips(XPathNode element)
    {
        SpaceRule? best = null;
        string ns = Model.GetNamespaceUri(element), local = Model.GetLocalName(element);
        foreach (SpaceRule rule in Program.SpaceRules)
        {
            if (rule.Matches(ns, local) && (best is null || rule.Precedence > best.Precedence || (rule.Precedence == best.Precedence && rule.Priority > best.Priority)))
            {
                best = rule;
            }
        }

        return best?.Strip ?? false;
    }

    /// <summary>A copy of the tree without the whitespace text nodes xsl:strip-space removes (the tree itself when nothing is stripped).</summary>
    private XPathNode StripSpace(XPathNode root)
    {
        bool any = false;
        foreach (SpaceRule rule in Program.SpaceRules)
        {
            any |= rule.Strip;
        }

        if (!any)
        {
            return root;
        }

        var builder = new TreeBuilder(DisabledEscaping);
        var output = new TreeReceiver3(builder, this);
        CopyStripped(root, output, preserve: false, top: true);
        return MutableXPathModel.FromNode(builder.Document);
    }

    private void CopyStripped(XPathNode node, Receiver3 output, bool preserve, bool top)
    {
        if (node.Type == XPathNodeType.Root)
        {
            foreach (Item child in ChildrenOf(node))
            {
                CopyStripped(((NodeItem)child).Node, output, preserve, top);
            }

            return;
        }

        if (node.Type != XPathNodeType.Element)
        {
            CopyNode(node, output, copyNamespaces: true, top: false);
            return;
        }

        (string prefix, string local) = SplitName(Model.GetName(node));
        output.StartElement(prefix, local, Model.GetNamespaceUri(node));
        CopyNamespaces(node, output, inherited: top);
        bool keep = preserve;
        foreach (Item attribute in AttributesOf(node))
        {
            XPathNode a = ((NodeItem)attribute).Node;
            if (Model.GetLocalName(a) == "space" && Model.GetNamespaceUri(a) == XmlConstants.XmlNamespace)
            {
                keep = Model.GetStringValue(a) == "preserve";
            }

            CopyNode(a, output, copyNamespaces: true, top: false);
        }

        bool strip = !keep && Strips(node);
        foreach (Item child in ChildrenOf(node))
        {
            XPathNode c = ((NodeItem)child).Node;
            if (strip && c.Type == XPathNodeType.Text && Model.GetStringValue(c).Trim(' ', '\t', '\r', '\n').Length == 0)
            {
                continue;
            }

            CopyStripped(c, output, keep, top: false);
        }

        output.EndElement();
    }

    // ------------------------------------------------------------------ character maps

    private static void ApplyCharacterMap(XmlNode node, Dictionary<int, string> map, HashSet<XmlTextNode> disabledEscaping)
    {
        XmlNodeCollection? children = node switch
        {
            XmlDocumentNode document => document.ChildNodes,
            XmlElementNode element => element.ChildNodes,
            _ => null,
        };

        if (children is null)
        {
            return;
        }

        for (int i = 0; i < children.Count; i++)
        {
            if (node is XmlElementNode && children[i] is XmlTextNode text && !disabledEscaping.Contains(text))
            {
                List<XmlTextNode>? parts = MapText(text.GetText(), map, disabledEscaping);
                if (parts is not null)
                {
                    children.RemoveAt(i);
                    foreach (XmlTextNode part in parts)
                    {
                        children.Insert(i++, part);
                    }

                    i--;
                }
            }
            else
            {
                ApplyCharacterMap(children[i], map, disabledEscaping);
            }
        }
    }

    /// <summary>Text split into ordinary runs and mapped strings (written unescaped), or null when nothing is mapped.</summary>
    private static List<XmlTextNode>? MapText(string text, Dictionary<int, string> map, HashSet<XmlTextNode> disabledEscaping)
    {
        List<XmlTextNode>? parts = null;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int c = char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            int width = c > 0xFFFF ? 2 : 1;
            if (map.TryGetValue(c, out string? replacement))
            {
                parts ??= new List<XmlTextNode>();
                if (i > start)
                {
                    parts.Add(new XmlTextNode(text.Substring(start, i - start)));
                }

                var mapped = new XmlTextNode(replacement);
                disabledEscaping.Add(mapped);
                parts.Add(mapped);
                start = i + width;
            }

            i += width - 1;
        }

        if (parts is not null && start < text.Length)
        {
            parts.Add(new XmlTextNode(text.Substring(start)));
        }

        return parts;
    }
}
