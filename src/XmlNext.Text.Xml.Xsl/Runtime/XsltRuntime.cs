using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.Xsl.Compiler;
using XmlNext.Text.Xml.Xsl.Output;
using SortKey = XmlNext.Text.Xml.Xsl.Compiler.SortKey;

namespace XmlNext.Text.Xml.Xsl.Runtime;

/// <summary>
/// The dynamic context of instructions: the current node (with its position and size), the local variables of the
/// template being run, its parameters, and the current template rule and mode. It is also the XPath environment
/// (<see cref="XPathContext.Environment"/>), so <c>current()</c> and variables read it.
/// </summary>
internal sealed class XsltFrame(XsltRuntime runtime, object?[] locals)
{
    public XsltRuntime Runtime => runtime;

    public object?[] Locals => locals;

    public XPathNode Current { get; set; }

    public int Position { get; set; } = 1;

    public int Size { get; set; } = 1;

    public Dictionary<QName, object>? Params { get; set; }

    public TemplateRule? Template { get; set; }

    public QName Mode { get; set; }

    /// <summary>A frame with the same variables for another current node (pattern predicates, sort keys).</summary>
    public XsltFrame WithCurrent(XPathNode node) => new(runtime, locals)
    {
        Current = node,
        Params = Params,
        Template = Template,
        Mode = Mode,
    };

    public XPathContext Context => new(runtime.Model, Current, Position, Size, this);

    public object Evaluate(Expr expr) => expr.Evaluate(Context);

    public string EvaluateString(Expr expr) => Expr.ToString(expr.Evaluate(Context), runtime.Model);

    public bool EvaluateBoolean(Expr expr) => expr.EvaluateBoolean(Context);

    public double EvaluateNumber(Expr expr) => Expr.ToNumber(expr.Evaluate(Context), runtime.Model);

    public NodeSet EvaluateNodeSet(Expr expr) =>
        expr.Evaluate(Context) as NodeSet ?? throw new XsltException("The expression does not select nodes (a node-set is needed here).");
}

/// <summary>One transformation: the stylesheet, the documents, the variables' values, the keys' indexes.</summary>
internal sealed class XsltRuntime
{
    private static readonly object?[] s_noLocals = [];

    private readonly XsltArguments? _arguments;
    private readonly object?[] _globals;
    private readonly byte[] _globalStates; // 0 not evaluated, 1 being evaluated, 2 done
    private readonly Dictionary<(QName Key, XPathNode Root), Dictionary<string, NodeSet>> _keyIndexes = new();
    private readonly Dictionary<string, XPathNode> _documents = new(StringComparer.Ordinal);
    private readonly List<XmlDocument> _ownedDocuments = new();
    private readonly Dictionary<XmlNode, int> _nodeIds = new();
    private int _depth;

    private XsltRuntime(CompiledStylesheet sheet, XsltOptions options, XsltArguments? arguments)
    {
        Sheet = sheet;
        Options = options;
        _arguments = arguments;
        _globals = new object?[sheet.Globals.Count];
        _globalStates = new byte[sheet.Globals.Count];
    }

    public CompiledStylesheet Sheet { get; }

    public XsltOptions Options { get; }

    public XsltModel Model { get; } = new();

    /// <summary>Text nodes written with disable-output-escaping, in the result and in result tree fragments.</summary>
    public HashSet<XmlTextNode> DisabledEscaping { get; } = new();

    public XPathNode InputRoot { get; private set; }

    public static ResultTree Run(CompiledStylesheet sheet, XsltOptions options, XPathNode input, XsltArguments? arguments)
    {
        var runtime = new XsltRuntime(sheet, options, arguments);
        try
        {
            XPathNode root = runtime.Model.GetRoot(input);
            if (sheet.SpaceRules.Count > 0)
            {
                root = runtime.Strip(root);
            }

            runtime.InputRoot = root;
            var builder = new TreeBuilder(runtime.DisabledEscaping);
            var frame = new XsltFrame(runtime, s_noLocals) { Current = root, Mode = QName.None };
            runtime.ApplyTemplates(new List<XPathNode> { root }, QName.None, null, frame, builder);
            return builder.Finish();
        }
        catch (InsufficientExecutionStackException ex)
        {
            throw new XsltException("The templates call each other too deeply (infinite recursion?).", ex);
        }
        catch (XPathException ex)
        {
            throw new XsltException(ex.Message, ex);
        }
        finally
        {
            foreach (XmlDocument document in runtime._ownedDocuments)
            {
                document.Dispose();
            }
        }
    }

    // ------------------------------------------------------------------ templates

    private void Enter()
    {
        if (++_depth > Options.MaxDepth)
        {
            throw new XsltException($"The templates call each other more than {Options.MaxDepth} deep (XsltOptions.MaxDepth; infinite recursion?).");
        }

        RuntimeHelpers.EnsureSufficientExecutionStack();
    }

    public void ApplyTemplates(List<XPathNode> nodes, QName mode, Dictionary<QName, object>? parameters, XsltFrame caller, ResultBuilder output)
    {
        if (nodes.Count == 0)
        {
            return;
        }

        // Template calls count towards MaxDepth (in Invoke); the built-in rules' recursion only needs the stack.
        RuntimeHelpers.EnsureSufficientExecutionStack();
        {
            Sheet.Modes.TryGetValue(mode, out ModeRules? rules);
            XsltFrame match = caller.WithCurrent(caller.Current);
            for (int i = 0; i < nodes.Count; i++)
            {
                XPathNode node = nodes[i];
                match.Current = node;
                Rule? rule = rules?.Find(node, match, int.MinValue, int.MaxValue);
                if (rule is null)
                {
                    BuiltIn(node, mode, i + 1, nodes.Count, caller, output);
                }
                else
                {
                    Invoke(rule.Template, node, i + 1, nodes.Count, parameters, mode, output);
                }
            }
        }
    }

    private void Invoke(TemplateRule template, XPathNode node, int position, int size, Dictionary<QName, object>? parameters, QName mode, ResultBuilder output)
    {
        Enter();
        try
        {
            InvokeCore(template, node, position, size, parameters, mode, output);
        }
        finally
        {
            _depth--;
        }
    }

    private void InvokeCore(TemplateRule template, XPathNode node, int position, int size, Dictionary<QName, object>? parameters, QName mode, ResultBuilder output)
    {
        var frame = new XsltFrame(this, template.FrameSize == 0 ? s_noLocals : new object?[template.FrameSize])
        {
            Current = node,
            Position = position,
            Size = size,
            Params = parameters,
            Template = template,
            Mode = mode,
        };
        Instruction.Run(template.Body, frame, output);
    }

    /// <summary>The built-in template rules (section 5.8): process the children of the root and elements; copy text and attribute values.</summary>
    private void BuiltIn(XPathNode node, QName mode, int position, int size, XsltFrame caller, ResultBuilder output)
    {
        switch (node.Type)
        {
            case XPathNodeType.Root:
            case XPathNodeType.Element:
                var children = new List<XPathNode>();
                Model.AddChildren(node, children);
                var frame = new XsltFrame(this, s_noLocals) { Current = node, Position = position, Size = size, Mode = mode };
                ApplyTemplates(children, mode, null, frame, output);
                break;
            case XPathNodeType.Text:
                output.Text(Model.GetStringValue(node), IsDisabledEscaping(node));
                break;
            case XPathNodeType.Attribute:
                output.Text(Model.GetStringValue(node));
                break;
        }
    }

    public void CallTemplate(TemplateRule template, Dictionary<QName, object>? parameters, XsltFrame caller, ResultBuilder output)
    {
        Enter();
        try
        {
            var frame = new XsltFrame(this, template.FrameSize == 0 ? s_noLocals : new object?[template.FrameSize])
            {
                Current = caller.Current,
                Position = caller.Position,
                Size = caller.Size,
                Params = parameters,
                Template = caller.Template,
                Mode = caller.Mode,
            };
            Instruction.Run(template.Body, frame, output);
        }
        finally
        {
            _depth--;
        }
    }

    public void ApplyImports(XsltFrame frame, ResultBuilder output)
    {
        TemplateRule template = frame.Template
            ?? throw new XsltException("xsl:apply-imports can only be used in a template rule, outside xsl:for-each.");
        {
            Rule? rule = Sheet.Modes.TryGetValue(frame.Mode, out ModeRules? rules)
                ? rules.Find(frame.Current, frame.WithCurrent(frame.Current), template.MinImportPrecedence, template.Precedence - 1)
                : null;
            if (rule is null)
            {
                BuiltIn(frame.Current, frame.Mode, frame.Position, frame.Size, frame, output);
            }
            else
            {
                Invoke(rule.Template, frame.Current, frame.Position, frame.Size, null, frame.Mode, output);
            }
        }
    }

    public void ApplyAttributeSets(QName[] names, XsltFrame frame, ResultBuilder output)
    {
        foreach (QName name in names)
        {
            AttributeSet set = Sheet.AttributeSets[name];
            ApplyAttributeSets(set.UsedSets.ToArray(), frame, output);

            // Only global variables are visible in an attribute set: it runs in a frame of its own.
            var setFrame = new XsltFrame(this, set.FrameSize == 0 ? s_noLocals : new object?[set.FrameSize])
            {
                Current = frame.Current,
                Position = frame.Position,
                Size = frame.Size,
                Mode = frame.Mode,
            };
            foreach (Instruction attribute in set.Attributes)
            {
                attribute.Execute(setFrame, output);
            }
        }
    }

    // ------------------------------------------------------------------ variables

    /// <summary>A variable's value: its select expression, or the result tree fragment of its content, or "".</summary>
    public object EvaluateVariable(Expr? select, Instruction[]? body, XsltFrame frame)
    {
        if (select is not null)
        {
            return frame.Evaluate(select);
        }

        if (body is null || body.Length == 0)
        {
            return string.Empty;
        }

        var builder = new TreeBuilder(DisabledEscaping);
        Instruction.Run(body, frame, builder);
        return NodeSet.Single(MutableXPathModel.FromNode(builder.Document));
    }

    public string EvaluateToString(Instruction[] body, XsltFrame frame)
    {
        if (body.Length == 1 && body[0] is TextInstruction)
        {
            var single = new TextBuilder();
            body[0].Execute(frame, single);
            return single.ToString();
        }

        var builder = new TextBuilder();
        Instruction.Run(body, frame, builder);
        return builder.ToString();
    }

    public object GetGlobal(int index)
    {
        switch (_globalStates[index])
        {
            case 2:
                return _globals[index]!;
            case 1:
                throw new XsltException($"The global variable '{Sheet.Globals[index].Name}' depends on itself.");
        }

        GlobalVariable variable = Sheet.Globals[index];
        _globalStates[index] = 1;
        try
        {
            object value;
            if (variable.IsParameter && _arguments is not null &&
                _arguments.Parameters.TryGetValue((variable.Name.NamespaceUri, variable.Name.LocalName), out object? argument))
            {
                value = ConvertArgument(argument);
            }
            else
            {
                var frame = new XsltFrame(this, variable.FrameSize == 0 ? s_noLocals : new object?[variable.FrameSize]) { Current = InputRoot };
                value = EvaluateVariable(variable.Select, variable.Body, frame);
            }

            _globals[index] = value;
            _globalStates[index] = 2;
            return value;
        }
        catch
        {
            _globalStates[index] = 0;
            throw;
        }
    }

    /// <summary>A parameter value from <see cref="XsltArguments"/> as an XPath value.</summary>
    private object ConvertArgument(object value)
    {
        switch (value)
        {
            case string or bool:
                return value;
            case double or float or decimal or int or long or short or byte or sbyte or uint or ulong or ushort:
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            case XmlDocument document:
                return NodeSet.Single(ReadOnlyXPathModel.RootOf(document));
            case XmlElement element:
                return NodeSet.Single(ReadOnlyXPathModel.FromElement(element));
            case XmlNode node:
                return NodeSet.Single(MutableXPathModel.FromNode(node));
            case IEnumerable<XmlNode> nodes:
                var set = new NodeSet();
                foreach (XmlNode node in nodes)
                {
                    set.Add(MutableXPathModel.FromNode(node));
                }

                Model.SortAndDeduplicate(set);
                return set;
            default:
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }
    }

    // ------------------------------------------------------------------ copying

    public bool IsDisabledEscaping(XPathNode node) => node.Owner is XmlTextNode text && DisabledEscaping.Contains(text);

    /// <summary>Starts a copy of an element: its name and its namespace nodes (attributes and content follow).</summary>
    public void StartCopy(XPathNode element, ResultBuilder output) => StartElementCopy(element, output, inheritedNamespaces: true);

    private void StartElementCopy(XPathNode element, ResultBuilder output, bool inheritedNamespaces)
    {
        string name = Model.GetName(element);
        int colon = name.IndexOf(':');
        output.StartElement(colon < 0 ? string.Empty : name.Substring(0, colon), colon < 0 ? name : name.Substring(colon + 1), Model.GetNamespaceUri(element));

        // The namespace nodes: every declaration in scope (the nearest of each prefix), or only the element's own when
        // its ancestors' were copied with them.
        var declarations = new List<KeyValuePair<string, string>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (XPathNode current = element; ; )
        {
            declarations.Clear();
            Model.AddNamespaceDeclarations(current, declarations);
            foreach (KeyValuePair<string, string> declaration in declarations)
            {
                if (seen.Add(declaration.Key))
                {
                    output.Namespace(declaration.Key, declaration.Value);
                }
            }

            if (!inheritedNamespaces || !Model.TryGetParent(current, out current) || current.Type != XPathNodeType.Element)
            {
                break;
            }
        }
    }

    /// <summary>Copies a node and (for the root and elements) everything in it (xsl:copy-of).</summary>
    public void CopyNode(XPathNode node, ResultBuilder output, bool inheritedNamespaces)
    {
        switch (node.Type)
        {
            case XPathNodeType.Root:
                CopyChildren(node, output);
                break;
            case XPathNodeType.Element:
                StartElementCopy(node, output, inheritedNamespaces);
                var attributes = new List<XPathNode>();
                Model.AddAttributes(node, attributes);
                foreach (XPathNode attribute in attributes)
                {
                    CopyNode(attribute, output, false);
                }

                CopyChildren(node, output);
                output.EndElement();
                break;
            case XPathNodeType.Attribute:
                string name = Model.GetName(node);
                int colon = name.IndexOf(':');
                output.Attribute(colon < 0 ? string.Empty : name.Substring(0, colon), colon < 0 ? name : name.Substring(colon + 1), Model.GetNamespaceUri(node), Model.GetStringValue(node));
                break;
            case XPathNodeType.Text:
                output.Text(Model.GetStringValue(node), IsDisabledEscaping(node));
                break;
            case XPathNodeType.Comment:
                output.Comment(Model.GetStringValue(node));
                break;
            case XPathNodeType.ProcessingInstruction:
                output.ProcessingInstruction(Model.GetName(node), Model.GetStringValue(node));
                break;
        }
    }

    private void CopyChildren(XPathNode node, ResultBuilder output)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        var children = new List<XPathNode>();
        Model.AddChildren(node, children);
        foreach (XPathNode child in children)
        {
            CopyNode(child, output, false);
        }
    }

    // ------------------------------------------------------------------ whitespace stripping (section 3.4)

    /// <summary>A copy of a document without the whitespace-only text that xsl:strip-space removes.</summary>
    private XPathNode Strip(XPathNode root)
    {
        var builder = new TreeBuilder(new HashSet<XmlTextNode>());
        StripCopy(root, builder, preserve: false);
        return MutableXPathModel.FromNode(builder.Document);
    }

    private void StripCopy(XPathNode node, ResultBuilder output, bool preserve)
    {
        if (node.Type != XPathNodeType.Element && node.Type != XPathNodeType.Root)
        {
            CopyNode(node, output, false);
            return;
        }

        bool strip = false;
        if (node.Type == XPathNodeType.Element)
        {
            StartElementCopy(node, output, inheritedNamespaces: false);
            var attributes = new List<XPathNode>();
            Model.AddAttributes(node, attributes);
            foreach (XPathNode attribute in attributes)
            {
                if (Model.GetLocalName(attribute) == "space" && Model.GetNamespaceUri(attribute) == XmlConstants.XmlNamespace)
                {
                    string value = Model.GetStringValue(attribute);
                    preserve = value == "preserve" || (value != "default" && preserve);
                }

                CopyNode(attribute, output, false);
            }

            strip = !preserve && Strips(Model.GetNamespaceUri(node), Model.GetLocalName(node));
        }

        RuntimeHelpers.EnsureSufficientExecutionStack();
        var children = new List<XPathNode>();
        Model.AddChildren(node, children);
        foreach (XPathNode child in children)
        {
            if (strip && child.Type == XPathNodeType.Text && IsWhitespace(Model.GetStringValue(child)))
            {
                continue;
            }

            StripCopy(child, output, preserve);
        }

        if (node.Type == XPathNodeType.Element)
        {
            output.EndElement();
        }
    }

    private bool Strips(string namespaceUri, string localName)
    {
        foreach (SpaceRule rule in Sheet.SpaceRules)
        {
            if (rule.Matches(namespaceUri, localName))
            {
                return rule.Strip;
            }
        }

        return false;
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

    // ------------------------------------------------------------------ sorting (section 10)

    public List<XPathNode> Sort(List<XPathNode> nodes, SortKey[] sorts, XsltFrame frame)
    {
        int count = nodes.Count;
        if (count < 2)
        {
            return nodes;
        }

        var keys = new object[sorts.Length][];
        var comparers = new Comparison<object>[sorts.Length];
        XsltFrame sortFrame = frame.WithCurrent(frame.Current);
        sortFrame.Size = count;
        for (int k = 0; k < sorts.Length; k++)
        {
            SortKey sort = sorts[k];
            bool number = (sort.DataType?.Evaluate(frame) ?? "text") == "number";
            bool descending = (sort.Order?.Evaluate(frame) ?? "ascending") == "descending";
            string? caseOrder = sort.CaseOrder?.Evaluate(frame);
            CompareInfo compare = CultureFor(sort.Lang?.Evaluate(frame)).CompareInfo;
            keys[k] = new object[count];
            for (int i = 0; i < count; i++)
            {
                sortFrame.Current = nodes[i];
                sortFrame.Position = i + 1;
                object value = sortFrame.Evaluate(sort.Select);
                keys[k][i] = number ? Expr.ToNumber(value, Model) : Expr.ToString(value, Model);
            }

            Comparison<object> comparison = number
                ? (a, b) => CompareNumbers((double)a, (double)b)
                : (a, b) => CompareText((string)a, (string)b, compare, caseOrder);
            comparers[k] = descending ? (a, b) => comparison(b, a) : comparison;
        }

        var order = new int[count];
        for (int i = 0; i < count; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (x, y) =>
        {
            for (int k = 0; k < sorts.Length; k++)
            {
                int c = comparers[k](keys[k][x], keys[k][y]);
                if (c != 0)
                {
                    return c;
                }
            }

            return x.CompareTo(y); // stable
        });

        var sorted = new List<XPathNode>(count);
        foreach (int i in order)
        {
            sorted.Add(nodes[i]);
        }

        return sorted;
    }

    private static CultureInfo CultureFor(string? lang)
    {
        if (!string.IsNullOrEmpty(lang))
        {
            try
            {
                return CultureInfo.GetCultureInfo(lang!);
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return CultureInfo.InvariantCulture;
    }

    /// <summary>NaN first, then the numbers in order.</summary>
    private static int CompareNumbers(double a, double b)
    {
        if (double.IsNaN(a))
        {
            return double.IsNaN(b) ? 0 : -1;
        }

        return double.IsNaN(b) ? 1 : a.CompareTo(b);
    }

    private static int CompareText(string a, string b, CompareInfo compare, string? caseOrder)
    {
        if (caseOrder is "upper-first" or "lower-first")
        {
            int c = compare.Compare(a, b, CompareOptions.IgnoreCase);
            if (c != 0)
            {
                return c;
            }

            // Equal but for case: the first character that differs decides.
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                if (a[i] != b[i])
                {
                    bool upperA = char.IsUpper(a[i]);
                    if (upperA == char.IsUpper(b[i]))
                    {
                        continue;
                    }

                    return upperA == (caseOrder == "upper-first") ? -1 : 1;
                }
            }

            return a.Length.CompareTo(b.Length);
        }

        return compare.Compare(a, b, CompareOptions.None);
    }

    // ------------------------------------------------------------------ xsl:message

    public void Message(Instruction[] body, bool terminate, XsltFrame frame)
    {
        var builder = new TreeBuilder(DisabledEscaping);
        Instruction.Run(body, frame, builder);
        string text = XsltSerializer.ToFragmentText(builder.Finish());
        _arguments?.OnMessage?.Invoke(text);
        if (terminate)
        {
            throw new XsltException("The transformation was stopped by xsl:message terminate=\"yes\": " + text);
        }
    }

    // ------------------------------------------------------------------ keys (section 12.2)

    public NodeSet Key(QName name, object value, XPathNode contextNode)
    {
        if (!Sheet.Keys.TryGetValue(name, out List<KeyDefinition>? definitions))
        {
            throw new XsltException($"The key '{name}' is not declared.");
        }

        XPathNode root = Model.GetRoot(contextNode);
        if (!_keyIndexes.TryGetValue((name, root), out Dictionary<string, NodeSet>? index))
        {
            index = BuildIndex(definitions, root);
            _keyIndexes[(name, root)] = index;
        }

        var result = new NodeSet();
        if (value is NodeSet nodes)
        {
            foreach (XPathNode node in nodes)
            {
                if (index.TryGetValue(Model.GetStringValue(node), out NodeSet? found))
                {
                    result.AddRange(found);
                }
            }

            Model.SortAndDeduplicate(result);
        }
        else if (index.TryGetValue(Expr.ToString(value, Model), out NodeSet? found))
        {
            result.AddRange(found);
        }

        return result;
    }

    private Dictionary<string, NodeSet> BuildIndex(List<KeyDefinition> definitions, XPathNode root)
    {
        var index = new Dictionary<string, NodeSet>(StringComparer.Ordinal);
        var nodes = new List<XPathNode> { root };
        Model.AddDescendants(root, NodeTest.AnyNode, nodes);
        var attributes = new List<XPathNode>();
        var frame = new XsltFrame(this, s_noLocals) { Current = root };
        foreach (XPathNode node in nodes)
        {
            Index(node);
            if (node.Type == XPathNodeType.Element)
            {
                attributes.Clear();
                Model.AddAttributes(node, attributes);
                foreach (XPathNode attribute in attributes)
                {
                    Index(attribute);
                }
            }
        }

        foreach (NodeSet set in index.Values)
        {
            Model.SortAndDeduplicate(set);
        }

        return index;

        void Index(XPathNode node)
        {
            foreach (KeyDefinition definition in definitions)
            {
                frame.Current = node;
                if (!definition.Match.Matches(node, frame))
                {
                    continue;
                }

                object value = definition.Use.Evaluate(new XPathContext(Model, node, 1, 1, frame));
                if (value is NodeSet values)
                {
                    foreach (XPathNode v in values)
                    {
                        Add(Model.GetStringValue(v), node);
                    }
                }
                else
                {
                    Add(Expr.ToString(value, Model), node);
                }
            }
        }

        void Add(string key, XPathNode node)
        {
            if (!index.TryGetValue(key, out NodeSet? set))
            {
                index[key] = set = new NodeSet();
            }

            set.Add(node);
        }
    }

    // ------------------------------------------------------------------ generate-id

    public string GenerateId(XPathNode node)
    {
        if (node.Owner is XmlDocument)
        {
            string document = "r" + Model.DocumentNumber(node).ToString(CultureInfo.InvariantCulture);
            return node.Type == XPathNodeType.Root ? document : document + "n" + node.Index.ToString(CultureInfo.InvariantCulture);
        }

        var owner = (XmlNode)node.Owner;
        if (!_nodeIds.TryGetValue(owner, out int id))
        {
            id = _nodeIds.Count;
            _nodeIds[owner] = id;
        }

        string text = "m" + id.ToString(CultureInfo.InvariantCulture);
        return node.Type switch
        {
            XPathNodeType.Attribute => text + "a" + node.Index.ToString(CultureInfo.InvariantCulture),
            XPathNodeType.Text when node.Index == MutableXPathModel.PendingTextIndex => text + "t",
            XPathNodeType.Root when owner is not XmlDocumentNode => text + "r",
            _ => text,
        };
    }

    // ------------------------------------------------------------------ document() (section 12.1)

    public NodeSet Document(object value, Uri? baseUri, StylesheetModule module)
    {
        if (!Options.EnableDocumentFunction)
        {
            throw new XsltException("document() is not allowed: set XsltOptions.EnableDocumentFunction.");
        }

        var result = new NodeSet();
        if (value is NodeSet nodes)
        {
            foreach (XPathNode node in nodes)
            {
                result.Add(LoadDocument(Model.GetStringValue(node), baseUri, module));
            }

            Model.SortAndDeduplicate(result);
        }
        else
        {
            result.Add(LoadDocument(Expr.ToString(value, Model), baseUri, module));
        }

        return result;
    }

    private XPathNode LoadDocument(string reference, Uri? baseUri, StylesheetModule module)
    {
        int hash = reference.IndexOf('#');
        if (hash >= 0)
        {
            reference = reference.Substring(0, hash); // fragment identifiers are not supported: the whole document
        }

        if (reference.Length == 0)
        {
            return MutableXPathModel.FromNode(module.Document); // the stylesheet itself
        }

        Uri uri;
        if (Uri.TryCreate(reference, UriKind.Absolute, out Uri? absolute))
        {
            uri = absolute!;
        }
        else if (baseUri is not null && baseUri.IsAbsoluteUri)
        {
            uri = new Uri(baseUri, reference);
        }
        else
        {
            throw new XsltException($"document('{reference}'): a relative URI needs a base URI (XsltOptions.BaseUri).");
        }

        if (_documents.TryGetValue(uri.AbsoluteUri, out XPathNode loaded))
        {
            return loaded;
        }

        Stream stream = Options.ResolveDocument?.Invoke(uri)
            ?? throw new XsltException($"document(): '{uri}' cannot be read (no XsltOptions.ResolveDocument, or it returned null).");
        XmlDocument document;
        using (stream)
        {
            document = XmlDocument.Parse(stream, new XmlDocumentOptions { PreserveWhitespace = true, MaxDocumentSize = Options.MaxDocumentSize });
        }

        _ownedDocuments.Add(document);
        XPathNode root = ReadOnlyXPathModel.RootOf(document);
        if (Sheet.SpaceRules.Count > 0)
        {
            root = Strip(root);
        }

        _documents[uri.AbsoluteUri] = root;
        return root;
    }

    // ------------------------------------------------------------------ extension functions

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Extension objects are added with XsltArguments.AddExtensionObject, which requires unreferenced code.")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Extension objects are added with XsltArguments.AddExtensionObject, which requires unreferenced code.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Extension objects are added with XsltArguments.AddExtensionObject, which requires unreferenced code.")]
    public object CallExtension(string namespaceUri, string name, object[] arguments)
    {
        if (_arguments is null || !_arguments.ExtensionObjects.TryGetValue(namespaceUri, out object? extension))
        {
            throw new XsltException($"The function '{{{namespaceUri}}}{name}' is not known: no extension object was added for its namespace.");
        }

        MethodInfo? method = null;
        foreach (MethodInfo candidate in extension.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (candidate.Name == name && candidate.GetParameters().Length == arguments.Length && !candidate.ContainsGenericParameters)
            {
                if (method is not null)
                {
                    throw new XsltException($"The extension object for '{namespaceUri}' has several methods '{name}' with {arguments.Length} parameters.");
                }

                method = candidate;
            }
        }

        if (method is null)
        {
            throw new XsltException($"The extension object for '{namespaceUri}' has no public method '{name}' with {arguments.Length} parameters.");
        }

        ParameterInfo[] parameters = method.GetParameters();
        var values = new object?[arguments.Length];
        for (int i = 0; i < arguments.Length; i++)
        {
            values[i] = ToClr(arguments[i], parameters[i].ParameterType);
        }

        object? result;
        try
        {
            result = method.Invoke(method.IsStatic ? null : extension, values);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new XsltException($"The extension function '{name}' failed: {ex.InnerException.Message}", ex.InnerException);
        }

        return FromClr(result);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Extension objects are added with XsltArguments.AddExtensionObject, which requires unreferenced code.")]
    public bool HasExtensionFunction(string namespaceUri, string name)
    {
        if (_arguments is null || !_arguments.ExtensionObjects.TryGetValue(namespaceUri, out object? extension))
        {
            return false;
        }

        foreach (MethodInfo method in extension.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (method.Name == name)
            {
                return true;
            }
        }

        return false;
    }

    private object? ToClr(object value, Type type)
    {
        if (type == typeof(string))
        {
            return Expr.ToString(value, Model);
        }

        if (type == typeof(bool))
        {
            return Expr.ToBoolean(value);
        }

        if (type == typeof(double) || type == typeof(float) || type == typeof(decimal) || type == typeof(int) || type == typeof(long) ||
            type == typeof(short) || type == typeof(byte) || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte))
        {
            return Convert.ChangeType(Expr.ToNumber(value, Model), type, CultureInfo.InvariantCulture);
        }

        if (value is NodeSet nodes)
        {
            if (typeof(XmlNode).IsAssignableFrom(type))
            {
                XmlNode? first = nodes.Count == 0 ? null : CopyToMutable(nodes[0]);
                return first is null || type.IsInstanceOfType(first)
                    ? first
                    : throw new XsltException($"A node-set cannot be passed as a {type.Name} parameter.");
            }

            var copies = new List<XmlNode>(nodes.Count);
            foreach (XPathNode node in nodes)
            {
                copies.Add(CopyToMutable(node));
            }

            if (type.IsAssignableFrom(typeof(List<XmlNode>)))
            {
                return copies;
            }

            if (type == typeof(XmlNode[]))
            {
                return copies.ToArray();
            }
        }

        if (type == typeof(object))
        {
            return value;
        }

        throw new XsltException($"An argument cannot be passed as a {type.Name} parameter of an extension function.");
    }

    /// <summary>A mutable copy of a node (an element or the root with everything in it).</summary>
    private XmlNode CopyToMutable(XPathNode node)
    {
        var builder = new TreeBuilder(new HashSet<XmlTextNode>());
        CopyNode(node, builder, inheritedNamespaces: true);
        XmlDocumentNode document = builder.Document;
        return node.Type == XPathNodeType.Root || document.ChildNodes.Count != 1 ? document : document.ChildNodes[0];
    }

    private object FromClr(object? result)
    {
        switch (result)
        {
            case null:
                return string.Empty;
            case string or bool or double:
                return result;
            case float or decimal or int or long or short or byte or sbyte or uint or ulong or ushort:
                return Convert.ToDouble(result, CultureInfo.InvariantCulture);
            case XmlNode node:
                return NodeSet.Single(MutableXPathModel.FromNode(node));
            case IEnumerable<XmlNode> nodes:
                var set = new NodeSet();
                foreach (XmlNode node in nodes)
                {
                    set.Add(MutableXPathModel.FromNode(node));
                }

                Model.SortAndDeduplicate(set);
                return set;
            default:
                return Convert.ToString(result, CultureInfo.InvariantCulture) ?? string.Empty;
        }
    }

    // ------------------------------------------------------------------ names

    /// <summary>Splits a QName into prefix and local name.</summary>
    public static (string Prefix, string LocalName) SplitQName(string name, string instruction)
    {
        int colon = name.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : name.Substring(0, colon);
        string local = colon < 0 ? name : name.Substring(colon + 1);
        if ((colon >= 0 && !IsNCName(prefix)) || !IsNCName(local))
        {
            throw new XsltException($"{instruction}: '{name}' is not a valid name.");
        }

        return (prefix, local);
    }

    public static bool IsNCName(string name)
    {
        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        for (int i = 1; i < name.Length; i++)
        {
            char c = name[i];
            if (!(char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or '·' || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark))
            {
                return false;
            }
        }

        return true;
    }
}
