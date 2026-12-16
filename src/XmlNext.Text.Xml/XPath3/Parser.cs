using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>Recursive-descent parser for XPath 3.1 (W3C Recommendation, appendix A), producing <see cref="Expr"/> trees.</summary>
internal sealed class Parser
{
    private static readonly HashSet<string> s_kindTests = new(StringComparer.Ordinal)
    {
        "node", "text", "comment", "processing-instruction", "element", "attribute", "document-node", "schema-element",
        "schema-attribute", "namespace-node",
    };

    private static readonly HashSet<string> s_reservedFunctionNames = new(StringComparer.Ordinal)
    {
        "array", "attribute", "comment", "document-node", "element", "empty-sequence", "function", "if", "item", "map",
        "namespace-node", "node", "processing-instruction", "schema-attribute", "schema-element", "switch", "text", "typeswitch",
    };

    private readonly string _xpath;
    private readonly List<Token> _tokens;
    private readonly StaticContext _static;
    private Scope _scope;
    private int _index;

    private Parser(string xpath, StaticContext staticContext)
    {
        _xpath = xpath;
        _tokens = Lexer.Tokenize(xpath);
        _static = staticContext;
        _scope = new Scope(null);
    }

    /// <summary>Parses an expression; <paramref name="frameSize"/> is the number of variable slots it needs.</summary>
    public static Expr Parse(string xpath, StaticContext staticContext, out int frameSize)
    {
        var parser = new Parser(xpath, staticContext);
        Expr expr = parser.ParseExpr();
        if (parser.Current.Kind != TokenKind.End)
        {
            throw parser.Error($"unexpected {parser.Current} after the end of the expression");
        }

        frameSize = parser._scope.FrameSize;
        return expr;
    }

    /// <summary>Parses a sequence type on its own (XSLT's as attributes).</summary>
    public static SequenceType ParseSequenceType(string text, StaticContext staticContext)
    {
        var parser = new Parser(text, staticContext);
        SequenceType type = parser.ParseSequenceType();
        if (parser.Current.Kind != TokenKind.End)
        {
            throw parser.Error($"unexpected {parser.Current} after the end of the sequence type");
        }

        return type;
    }

    // ------------------------------------------------------------------ tokens

    private Token Current => _tokens[_index];

    private Token Peek(int offset = 1) => _tokens[Math.Min(_index + offset, _tokens.Count - 1)];

    private Token Next() => _tokens[_index++];

    private bool Accept(TokenKind kind)
    {
        if (Current.Kind == kind)
        {
            _index++;
            return true;
        }

        return false;
    }

    private void Expect(TokenKind kind, string what)
    {
        if (!Accept(kind))
        {
            throw Error($"expected {what} but found {Current}");
        }
    }

    private bool IsWord(string word) => IsWord(Current, word);

    private static bool IsWord(Token token, string word) => token.Kind == TokenKind.Name && token.Prefix is null && token.Text == word;

    private bool AcceptWord(string word)
    {
        if (IsWord(word))
        {
            _index++;
            return true;
        }

        return false;
    }

    private void ExpectWord(string word)
    {
        if (!AcceptWord(word))
        {
            throw Error($"expected '{word}' but found {Current}");
        }
    }

    private XPathException Error(string message) => Lexer.Error(_xpath, Current.Position, message);

    // ------------------------------------------------------------------ names

    /// <summary>Resolves a name token: unprefixed names take <paramref name="defaultNamespace"/>.</summary>
    private XName3 Resolve(Token token, string defaultNamespace)
    {
        if (token.Kind == TokenKind.EQName)
        {
            return new XName3(token.Prefix!, token.Text!);
        }

        if (token.Prefix is null)
        {
            return new XName3(defaultNamespace, token.Text!);
        }

        string uri = _static.ResolvePrefix(token.Prefix) ?? throw XPath3Errors.Error("XPST0081", $"the prefix '{token.Prefix}' is not declared");
        return new XName3(uri, token.Text!, token.Prefix);
    }

    private XName3 ParseEQName(string defaultNamespace)
    {
        if (Current.Kind is not (TokenKind.Name or TokenKind.EQName))
        {
            throw Error($"expected a name but found {Current}");
        }

        return Resolve(Next(), defaultNamespace);
    }

    // ------------------------------------------------------------------ expressions

    private Expr ParseExpr()
    {
        Expr first = ParseExprSingle();
        if (Current.Kind != TokenKind.Comma)
        {
            return first;
        }

        var items = new List<Expr> { first };
        while (Accept(TokenKind.Comma))
        {
            items.Add(ParseExprSingle());
        }

        return new SequenceExpr(items.ToArray());
    }

    private Expr ParseExprSingle()
    {
        if (Peek().Kind == TokenKind.Dollar)
        {
            if (IsWord("for"))
            {
                return ParseBindings("for", "return", (slot, input, body) => new ForExpr(slot, input, body), isLet: false);
            }

            if (IsWord("let"))
            {
                return ParseBindings("let", "return", (slot, input, body) => new LetExpr(slot, input, body), isLet: true);
            }

            if (IsWord("some") || IsWord("every"))
            {
                bool every = IsWord("every");
                return ParseBindings(Current.Text!, "satisfies", (slot, input, body) => new QuantifiedExpr(every, slot, input, body), isLet: false);
            }
        }

        if (IsWord("if") && Peek().Kind == TokenKind.LParen)
        {
            _index++;
            Expect(TokenKind.LParen, "'('");
            Expr test = ParseExpr();
            Expect(TokenKind.RParen, "')'");
            ExpectWord("then");
            Expr then = ParseExprSingle();
            ExpectWord("else");
            return new IfExpr(test, then, ParseExprSingle());
        }

        return ParseOr();
    }

    /// <summary>for / let / some / every: bindings in scope for the following ones and the body.</summary>
    private Expr ParseBindings(string keyword, string bodyKeyword, Func<int, Expr, Expr, Expr> build, bool isLet)
    {
        ExpectWord(keyword);
        int mark = _scope.Count;
        var bindings = new List<(int Slot, Expr Input)>();
        do
        {
            Expect(TokenKind.Dollar, "'$'");
            XName3 name = ParseEQName(string.Empty);
            if (isLet)
            {
                Expect(TokenKind.Assign, "':='");
            }
            else
            {
                ExpectWord("in");
            }

            Expr input = ParseExprSingle();
            bindings.Add((_scope.Declare(name), input));
        }
        while (Accept(TokenKind.Comma));

        ExpectWord(bodyKeyword);
        Expr body = ParseExprSingle();
        _scope.Restore(mark);
        for (int i = bindings.Count - 1; i >= 0; i--)
        {
            body = build(bindings[i].Slot, bindings[i].Input, body);
        }

        return body;
    }

    private Expr ParseOr()
    {
        Expr left = ParseAnd();
        while (AcceptWord("or"))
        {
            left = new OrExpr(left, ParseAnd());
        }

        return left;
    }

    private Expr ParseAnd()
    {
        Expr left = ParseComparison();
        while (AcceptWord("and"))
        {
            left = new AndExpr(left, ParseComparison());
        }

        return left;
    }

    private Expr ParseComparison()
    {
        Expr left = ParseConcat();
        Token token = Current;
        ComparisonOperator? general = token.Kind switch
        {
            TokenKind.Equal => ComparisonOperator.Equal,
            TokenKind.NotEqual => ComparisonOperator.NotEqual,
            TokenKind.Less => ComparisonOperator.Less,
            TokenKind.LessEqual => ComparisonOperator.LessOrEqual,
            TokenKind.Greater => ComparisonOperator.Greater,
            TokenKind.GreaterEqual => ComparisonOperator.GreaterOrEqual,
            _ => null,
        };

        if (general is { } op)
        {
            _index++;
            return new GeneralComparisonExpr(op, left, ParseConcat());
        }

        if (token.Kind is TokenKind.Precedes or TokenKind.Follows)
        {
            _index++;
            return new NodeComparisonExpr(token.Kind == TokenKind.Precedes ? NodeComparison.Precedes : NodeComparison.Follows, left, ParseConcat());
        }

        if (token.Kind == TokenKind.Name && token.Prefix is null)
        {
            ComparisonOperator? value = token.Text switch
            {
                "eq" => ComparisonOperator.Equal,
                "ne" => ComparisonOperator.NotEqual,
                "lt" => ComparisonOperator.Less,
                "le" => ComparisonOperator.LessOrEqual,
                "gt" => ComparisonOperator.Greater,
                "ge" => ComparisonOperator.GreaterOrEqual,
                _ => null,
            };

            if (value is { } v)
            {
                _index++;
                return new ValueComparisonExpr(v, left, ParseConcat());
            }

            if (token.Text == "is")
            {
                _index++;
                return new NodeComparisonExpr(NodeComparison.Is, left, ParseConcat());
            }
        }

        return left;
    }

    private Expr ParseConcat()
    {
        Expr left = ParseRange();
        while (Accept(TokenKind.Concat))
        {
            left = new ConcatExpr(left, ParseRange());
        }

        return left;
    }

    private Expr ParseRange()
    {
        Expr left = ParseAdditive();
        return AcceptWord("to") ? new RangeExpr(left, ParseAdditive()) : left;
    }

    private Expr ParseAdditive()
    {
        Expr left = ParseMultiplicative();
        while (Current.Kind is TokenKind.Plus or TokenKind.Minus)
        {
            ArithmeticOperator op = Next().Kind == TokenKind.Plus ? ArithmeticOperator.Add : ArithmeticOperator.Subtract;
            left = new ArithmeticExpr(op, left, ParseMultiplicative());
        }

        return left;
    }

    private Expr ParseMultiplicative()
    {
        Expr left = ParseUnion();
        while (true)
        {
            ArithmeticOperator op;
            if (Current.Kind == TokenKind.Star)
            {
                op = ArithmeticOperator.Multiply;
            }
            else if (IsWord("div"))
            {
                op = ArithmeticOperator.Divide;
            }
            else if (IsWord("idiv"))
            {
                op = ArithmeticOperator.IntegerDivide;
            }
            else if (IsWord("mod"))
            {
                op = ArithmeticOperator.Modulo;
            }
            else
            {
                return left;
            }

            _index++;
            left = new ArithmeticExpr(op, left, ParseUnion());
        }
    }

    private Expr ParseUnion()
    {
        Expr left = ParseIntersect();
        while (Current.Kind == TokenKind.Pipe || IsWord("union"))
        {
            _index++;
            left = new SetExpr(SetOperator.Union, left, ParseIntersect());
        }

        return left;
    }

    private Expr ParseIntersect()
    {
        Expr left = ParseInstanceOf();
        while (IsWord("intersect") || IsWord("except"))
        {
            SetOperator op = Next().Text == "intersect" ? SetOperator.Intersect : SetOperator.Except;
            left = new SetExpr(op, left, ParseInstanceOf());
        }

        return left;
    }

    private Expr ParseInstanceOf()
    {
        Expr left = ParseTreat();
        if (IsWord("instance") && IsWord(Peek(), "of"))
        {
            _index += 2;
            return new InstanceOfExpr(left, ParseSequenceType());
        }

        return left;
    }

    private Expr ParseTreat()
    {
        Expr left = ParseCastable();
        if (IsWord("treat") && IsWord(Peek(), "as"))
        {
            _index += 2;
            return new TreatExpr(left, ParseSequenceType());
        }

        return left;
    }

    private Expr ParseCastable()
    {
        Expr left = ParseCast();
        if (IsWord("castable") && IsWord(Peek(), "as"))
        {
            _index += 2;
            (XsType type, bool optional) = ParseSingleType();
            return new CastableExpr(left, type, optional, _static.ResolvePrefix);
        }

        return left;
    }

    private Expr ParseCast()
    {
        Expr left = ParseArrow();
        if (IsWord("cast") && IsWord(Peek(), "as"))
        {
            _index += 2;
            (XsType type, bool optional) = ParseSingleType();
            return new CastExpr(left, type, optional, _static.ResolvePrefix);
        }

        return left;
    }

    private Expr ParseArrow()
    {
        Expr left = ParseUnary();
        while (Accept(TokenKind.Arrow))
        {
            if (Current.Kind is TokenKind.Name or TokenKind.EQName)
            {
                Token name = Next();
                List<Expr?> args = ParseArguments();
                args.Insert(0, left);
                left = StaticCall(name, args);
            }
            else
            {
                Expr function = Current.Kind == TokenKind.Dollar ? ParseVariableRef() : ParseParenthesized();
                List<Expr?> args = ParseArguments();
                args.Insert(0, left);
                left = new DynamicCallExpr(function, args.ToArray());
            }
        }

        return left;
    }

    private Expr ParseUnary()
    {
        int minus = 0;
        bool any = false;
        while (Current.Kind is TokenKind.Minus or TokenKind.Plus)
        {
            any = true;
            if (Next().Kind == TokenKind.Minus)
            {
                minus++;
            }
        }

        Expr operand = ParseSimpleMap();
        if (!any)
        {
            return operand;
        }

        return minus % 2 == 1 ? new NegateExpr(operand) : new UnaryPlusExpr(operand);
    }

    private Expr ParseSimpleMap()
    {
        Expr left = ParsePath();
        while (Accept(TokenKind.Bang))
        {
            left = new SimpleMapExpr(left, ParsePath());
        }

        return left;
    }

    // ------------------------------------------------------------------ paths

    private static readonly NodeMatcher s_anyNode = new(NodeTest.AnyNode);

    private Expr ParsePath()
    {
        if (Accept(TokenKind.Slash))
        {
            return StartsStep() ? ParseRelativePath(new RootExpr()) : new RootExpr();
        }

        if (Accept(TokenKind.DoubleSlash))
        {
            return ParseRelativePath(new PathExpr(new RootExpr(), new AxisStepExpr(Axis.DescendantOrSelf, s_anyNode, [])));
        }

        return ParseRelativePath(null);
    }

    private bool StartsStep()
    {
        Token token = Current;
        return token.Kind switch
        {
            TokenKind.Name or TokenKind.EQName or TokenKind.Star or TokenKind.NameWildcard or TokenKind.LocalWildcard or TokenKind.UriWildcard or
                TokenKind.At or TokenKind.Dot or TokenKind.DotDot or TokenKind.Dollar or TokenKind.LParen or TokenKind.String or
                TokenKind.Integer or TokenKind.Decimal or TokenKind.Double or TokenKind.Question or TokenKind.LBracket => true,
            _ => false,
        };
    }

    /// <summary>StepExpr (('/' | '//') StepExpr)*, after <paramref name="start"/> (the root) when there is one.</summary>
    private Expr ParseRelativePath(Expr? start)
    {
        Expr path = start is null ? ParseStep() : new PathExpr(start, ParseStep());
        while (true)
        {
            if (Accept(TokenKind.Slash))
            {
                path = new PathExpr(path, ParseStep());
            }
            else if (Accept(TokenKind.DoubleSlash))
            {
                path = new PathExpr(new PathExpr(path, new AxisStepExpr(Axis.DescendantOrSelf, s_anyNode, [])), ParseStep());
            }
            else
            {
                return path;
            }
        }
    }

    private Expr ParseStep()
    {
        if (IsPrimaryStart())
        {
            return ParsePostfix();
        }

        return ParseAxisStep();
    }

    private bool IsPrimaryStart()
    {
        Token token = Current;
        switch (token.Kind)
        {
            case TokenKind.Dollar or TokenKind.LParen or TokenKind.String or TokenKind.Integer or TokenKind.Decimal or TokenKind.Double or
                TokenKind.Dot or TokenKind.Question or TokenKind.LBracket:
                return true;
            case TokenKind.Name or TokenKind.EQName:
                Token next = Peek();
                if (next.Kind == TokenKind.Hash)
                {
                    return true; // name#arity
                }

                if (token.Kind == TokenKind.Name && token.Prefix is null && next.Kind == TokenKind.LBrace && token.Text is "map" or "array")
                {
                    return true;
                }

                if (next.Kind != TokenKind.LParen)
                {
                    return false;
                }

                return !(token.Kind == TokenKind.Name && token.Prefix is null && s_kindTests.Contains(token.Text!));
            default:
                return false;
        }
    }

    private Expr ParseAxisStep()
    {
        Axis axis;
        if (Accept(TokenKind.DotDot))
        {
            return new AxisStepExpr(Axis.Parent, s_anyNode, ParsePredicates());
        }

        if (Accept(TokenKind.At))
        {
            axis = Axis.Attribute;
        }
        else if (Current.Kind == TokenKind.Name && Current.Prefix is null && Peek().Kind == TokenKind.DoubleColon)
        {
            string name = Next().Text!;
            _index++;
            axis = name switch
            {
                "child" => Axis.Child,
                "descendant" => Axis.Descendant,
                "descendant-or-self" => Axis.DescendantOrSelf,
                "parent" => Axis.Parent,
                "ancestor" => Axis.Ancestor,
                "ancestor-or-self" => Axis.AncestorOrSelf,
                "following-sibling" => Axis.FollowingSibling,
                "preceding-sibling" => Axis.PrecedingSibling,
                "following" => Axis.Following,
                "preceding" => Axis.Preceding,
                "attribute" => Axis.Attribute,
                "self" => Axis.Self,
                "namespace" => throw XPath3Errors.Error("XPST0010", "the namespace axis is not supported"),
                _ => throw Error($"unknown axis '{name}'"),
            };
        }
        else
        {
            axis = Axis.Child;
        }

        NodeMatcher test = ParseNodeTest(axis == Axis.Attribute ? XPathNodeType.Attribute : XPathNodeType.Element);
        return new AxisStepExpr(axis, test, ParsePredicates());
    }

    private NodeMatcher ParseNodeTest(XPathNodeType principal)
    {
        Token token = Current;
        string defaultNs = principal == XPathNodeType.Element ? _static.DefaultElementNamespace : string.Empty;
        switch (token.Kind)
        {
            case TokenKind.Star:
                _index++;
                return new NodeMatcher(NodeTest.Name(principal, null, null));
            case TokenKind.NameWildcard:
                _index++;
                return new NodeMatcher(NodeTest.Name(principal, null, Resolve(new Token(TokenKind.Name, token.Position, "x", token.Prefix), string.Empty).NamespaceUri));
            case TokenKind.LocalWildcard:
                _index++;
                return new NodeMatcher(NodeTest.Name(principal, token.Text, null));
            case TokenKind.UriWildcard:
                _index++;
                return new NodeMatcher(NodeTest.Name(principal, null, token.Prefix));
            case TokenKind.Name when token.Prefix is null && Peek().Kind == TokenKind.LParen && s_kindTests.Contains(token.Text!):
                return ParseKindTest().Matcher;
            case TokenKind.Name or TokenKind.EQName:
                _index++;
                XName3 name = Resolve(token, defaultNs);
                return new NodeMatcher(NodeTest.Name(principal, name.LocalName, name.NamespaceUri));
            default:
                throw Error($"expected a node test but found {token}");
        }
    }

    /// <summary>node(), text(), comment(), processing-instruction(), element(), attribute(), document-node(), namespace-node().</summary>
    private (NodeMatcher Matcher, string Text) ParseKindTest()
    {
        string kind = Next().Text!;
        Expect(TokenKind.LParen, "'('");
        NodeMatcher matcher;
        switch (kind)
        {
            case "node":
                matcher = s_anyNode;
                break;
            case "text":
                matcher = new NodeMatcher(NodeTest.Type(XPathNodeType.Text));
                break;
            case "comment":
                matcher = new NodeMatcher(NodeTest.Type(XPathNodeType.Comment));
                break;
            case "namespace-node":
                matcher = new NodeMatcher(NodeTest.AnyNode, static (_, _) => false); // no namespace nodes in these trees
                break;
            case "processing-instruction":
                string? target = null;
                if (Current.Kind == TokenKind.String || (Current.Kind == TokenKind.Name && Current.Prefix is null))
                {
                    target = Casts.Collapse(Next().Text!);
                }

                matcher = new NodeMatcher(NodeTest.ProcessingInstruction(target));
                break;
            case "element":
            case "attribute":
                XPathNodeType type = kind == "element" ? XPathNodeType.Element : XPathNodeType.Attribute;
                if (Current.Kind == TokenKind.RParen || Accept(TokenKind.Star))
                {
                    matcher = new NodeMatcher(NodeTest.Name(type, null, null));
                }
                else
                {
                    XName3 name = ParseEQName(type == XPathNodeType.Element ? _static.DefaultElementNamespace : string.Empty);
                    matcher = new NodeMatcher(NodeTest.Name(type, name.LocalName, name.NamespaceUri));
                }

                if (Accept(TokenKind.Comma))
                {
                    ParseEQName(_static.DefaultElementNamespace); // the type annotation: untyped trees only
                    Accept(TokenKind.Question);
                }

                break;
            case "document-node":
                if (Current.Kind == TokenKind.Name && Current.Prefix is null && Current.Text is "element" or "schema-element")
                {
                    NodeMatcher element = ParseKindTest().Matcher;
                    matcher = new NodeMatcher(NodeTest.Type(XPathNodeType.Root), (node, model) => HasDocumentElement(node, model, element));
                }
                else
                {
                    matcher = new NodeMatcher(NodeTest.Type(XPathNodeType.Root));
                }

                break;
            default:
                throw XPath3Errors.Error("XPST0008", $"{kind}() needs a schema; XmlNext.Text.Xml's trees are untyped");
        }

        Expect(TokenKind.RParen, "')'");
        return (matcher, kind + "()");
    }

    private static bool HasDocumentElement(XPathNode root, XPathModel model, NodeMatcher element)
    {
        var children = new List<XPathNode>();
        model.AddChildren(root, NodeTest.Type(XPathNodeType.Element), children);
        return children.Count == 1 && element.Matches(children[0], model);
    }

    private Expr[] ParsePredicates()
    {
        if (Current.Kind != TokenKind.LBracket)
        {
            return [];
        }

        var predicates = new List<Expr>();
        while (Accept(TokenKind.LBracket))
        {
            predicates.Add(ParseExpr());
            Expect(TokenKind.RBracket, "']'");
        }

        return predicates.ToArray();
    }

    // ------------------------------------------------------------------ postfix and primary expressions

    private Expr ParsePostfix()
    {
        Expr expr = ParsePrimary();
        while (true)
        {
            if (Current.Kind == TokenKind.LBracket)
            {
                expr = new FilterExpr(expr, ParsePredicates());
            }
            else if (Current.Kind == TokenKind.LParen)
            {
                expr = new DynamicCallExpr(expr, ParseArguments().ToArray());
            }
            else if (Current.Kind == TokenKind.Question)
            {
                _index++;
                expr = ParseLookup(expr);
            }
            else
            {
                return expr;
            }
        }
    }

    private LookupExpr ParseLookup(Expr? target)
    {
        Token token = Current;
        switch (token.Kind)
        {
            case TokenKind.Star:
                _index++;
                return new LookupExpr(target, null, wildcard: true);
            case TokenKind.Integer:
                _index++;
                return new LookupExpr(target, new LiteralExpr(DecimalValue.Integer(decimal.Parse(token.Text!, CultureInfo.InvariantCulture))), wildcard: false);
            case TokenKind.Name when token.Prefix is null:
                _index++;
                return new LookupExpr(target, new LiteralExpr(new StringValue(token.Text!)), wildcard: false);
            case TokenKind.LParen:
                return new LookupExpr(target, ParseParenthesized(), wildcard: false);
            default:
                throw Error($"expected a key after '?' but found {token}");
        }
    }

    private Expr ParsePrimary()
    {
        Token token = Current;
        switch (token.Kind)
        {
            case TokenKind.String:
                _index++;
                return new LiteralExpr(new StringValue(token.Text!));
            case TokenKind.Integer:
                _index++;
                if (!decimal.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out decimal integer))
                {
                    throw XPath3Errors.Error("FOAR0002", $"the integer {token.Text} is too large");
                }

                return new LiteralExpr(DecimalValue.Integer(integer));
            case TokenKind.Decimal:
                _index++;
                return new LiteralExpr(DecimalValue.Decimal(decimal.Parse(token.Text!, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)));
            case TokenKind.Double:
                _index++;
                return new LiteralExpr(DoubleValue.Double(double.Parse(token.Text!, NumberStyles.Float, CultureInfo.InvariantCulture)));
            case TokenKind.Dollar:
                return ParseVariableRef();
            case TokenKind.LParen:
                return ParseParenthesized();
            case TokenKind.Dot:
                _index++;
                return new ContextItemExpr();
            case TokenKind.Question:
                _index++;
                return ParseLookup(null);
            case TokenKind.LBracket:
                _index++;
                var members = new List<Expr>();
                if (!Accept(TokenKind.RBracket))
                {
                    do
                    {
                        members.Add(ParseExprSingle());
                    }
                    while (Accept(TokenKind.Comma));

                    Expect(TokenKind.RBracket, "']'");
                }

                return new ArrayConstructorExpr(members.ToArray(), curly: false);
            case TokenKind.Name when token.Prefix is null && token.Text is "map" && Peek().Kind == TokenKind.LBrace:
                return ParseMapConstructor();
            case TokenKind.Name when token.Prefix is null && token.Text is "array" && Peek().Kind == TokenKind.LBrace:
                _index += 2;
                Expr? content = Current.Kind == TokenKind.RBrace ? null : ParseExpr();
                Expect(TokenKind.RBrace, "'}'");
                return new ArrayConstructorExpr(content is null ? [] : [content], curly: true);
            case TokenKind.Name when token.Prefix is null && token.Text is "function" && Peek().Kind == TokenKind.LParen:
                return ParseInlineFunction();
            case TokenKind.Name or TokenKind.EQName when Peek().Kind == TokenKind.Hash:
                _index += 2;
                Token arity = Next();
                if (arity.Kind != TokenKind.Integer)
                {
                    throw Error("expected the arity after '#'");
                }

                int count = int.Parse(arity.Text!, CultureInfo.InvariantCulture);
                return new NamedFunctionRefExpr(FindFunction(token, count) ?? throw XPath3Errors.Error("XPST0017", $"there is no function {token}#{count}"));
            case TokenKind.Name or TokenKind.EQName when Peek().Kind == TokenKind.LParen:
                if (token.Kind == TokenKind.Name && token.Prefix is null && s_reservedFunctionNames.Contains(token.Text!))
                {
                    throw Error($"'{token.Text}' cannot be the name of a function");
                }

                _index++;
                return StaticCall(token, ParseArguments());
            default:
                throw Error($"expected an expression but found {token}");
        }
    }

    private Expr ParseParenthesized()
    {
        Expect(TokenKind.LParen, "'('");
        if (Accept(TokenKind.RParen))
        {
            return new LiteralExpr(Sequence.Empty);
        }

        Expr inner = ParseExpr();
        Expect(TokenKind.RParen, "')'");
        return inner;
    }

    private Expr ParseVariableRef()
    {
        Expect(TokenKind.Dollar, "'$'");
        XName3 name = ParseEQName(string.Empty);
        if (_scope.TryResolve(name, out int slot))
        {
            return new VariableRef(name, slot);
        }

        Expr host = _static.Host?.Variable(name) ?? throw XPath3Errors.Error("XPST0008", $"the variable ${name} is not declared");

        // Inside an inline function, a host variable is captured when the function item is made (it may outlive the host's frame).
        int captured = _scope.CaptureHost(name, host);
        return captured < 0 ? host : new VariableRef(name, captured);
    }

    /// <summary>( arguments ), where an argument may be '?' (a placeholder of a partial application).</summary>
    private List<Expr?> ParseArguments()
    {
        Expect(TokenKind.LParen, "'('");
        var args = new List<Expr?>();
        if (Accept(TokenKind.RParen))
        {
            return args;
        }

        do
        {
            if (Current.Kind == TokenKind.Question && Peek().Kind is TokenKind.Comma or TokenKind.RParen)
            {
                _index++;
                args.Add(null);
            }
            else
            {
                args.Add(ParseExprSingle());
            }
        }
        while (Accept(TokenKind.Comma));

        Expect(TokenKind.RParen, "')'");
        return args;
    }

    private FunctionDefinition? FindFunction(Token nameToken, int arity)
    {
        XName3 name = Resolve(nameToken, StaticContext.FnNamespace);
        return _static.Host?.Function(name, arity) ?? FunctionLibrary.Find(name, arity);
    }

    private Expr StaticCall(Token nameToken, List<Expr?> args)
    {
        XName3 name = Resolve(nameToken, StaticContext.FnNamespace);

        // Constructor functions: xs:integer("5") is "5" cast as xs:integer?.
        if (name.NamespaceUri == XsType.XsNamespace && args.Count == 1 && args[0] is { } operand)
        {
            XsType type = XsType.Find(name) ?? throw XPath3Errors.Error("XPST0017", $"there is no constructor function {name}");
            return new CastExpr(operand, type, allowEmpty: true, _static.ResolvePrefix);
        }

        FunctionDefinition definition = _static.Host?.Function(name, args.Count) ?? FunctionLibrary.Find(name, args.Count)
            ?? throw XPath3Errors.Error("XPST0017", $"there is no function {name}() with {args.Count} argument(s)");
        return new FunctionCallExpr(definition, args.ToArray());
    }

    private Expr ParseMapConstructor()
    {
        _index += 2; // map {
        var entries = new List<(Expr, Expr)>();
        if (!Accept(TokenKind.RBrace))
        {
            do
            {
                Expr key = ParseExprSingle();
                Expect(TokenKind.Colon, "':'");
                entries.Add((key, ParseExprSingle()));
            }
            while (Accept(TokenKind.Comma));

            Expect(TokenKind.RBrace, "'}'");
        }

        return new MapConstructorExpr(entries.ToArray());
    }

    private Expr ParseInlineFunction()
    {
        _index++; // function
        Expect(TokenKind.LParen, "'('");
        Scope outer = _scope;
        _scope = new Scope(outer);
        try
        {
            var parameters = new List<(int, SequenceType?)>();
            var names = new HashSet<XName3>();
            if (!Accept(TokenKind.RParen))
            {
                do
                {
                    Expect(TokenKind.Dollar, "'$'");
                    XName3 name = ParseEQName(string.Empty);
                    if (!names.Add(name))
                    {
                        throw XPath3Errors.Error("XQST0039", $"the parameter ${name} is declared twice");
                    }

                    SequenceType? type = AcceptWord("as") ? ParseSequenceType() : null;
                    parameters.Add((_scope.Declare(name), type));
                }
                while (Accept(TokenKind.Comma));

                Expect(TokenKind.RParen, "')'");
            }

            SequenceType? returnType = AcceptWord("as") ? ParseSequenceType() : null;
            Expect(TokenKind.LBrace, "'{'");
            Expr body = Current.Kind == TokenKind.RBrace ? new LiteralExpr(Sequence.Empty) : ParseExpr();
            Expect(TokenKind.RBrace, "'}'");
            return new InlineFunctionExpr(parameters.ToArray(), returnType, body, _scope.FrameSize, _scope.Captures);
        }
        finally
        {
            _scope = outer;
        }
    }

    // ------------------------------------------------------------------ types

    private (XsType Type, bool Optional) ParseSingleType()
    {
        XName3 name = ParseEQName(_static.DefaultElementNamespace.Length == 0 ? XsType.XsNamespace : _static.DefaultElementNamespace);
        XsType type = XsType.Find(name) ?? throw XPath3Errors.Error("XPST0051", $"{name} is not a known atomic type");
        return (type, Accept(TokenKind.Question));
    }

    private SequenceType ParseSequenceType()
    {
        if (IsWord("empty-sequence") && Peek().Kind == TokenKind.LParen)
        {
            _index++;
            Expect(TokenKind.LParen, "'('");
            Expect(TokenKind.RParen, "')'");
            return SequenceType.EmptySequence;
        }

        ItemType itemType = ParseItemType();
        Occurrence occurrence = Current.Kind switch
        {
            TokenKind.Question => Occurrence.ZeroOrOne,
            TokenKind.Star => Occurrence.ZeroOrMore,
            TokenKind.Plus => Occurrence.OneOrMore,
            _ => Occurrence.One,
        };

        if (occurrence != Occurrence.One)
        {
            _index++;
        }

        return new SequenceType(itemType, occurrence);
    }

    private ItemType ParseItemType()
    {
        Token token = Current;
        if (token.Kind == TokenKind.LParen)
        {
            _index++;
            ItemType inner = ParseItemType();
            Expect(TokenKind.RParen, "')'");
            return inner;
        }

        if (token.Kind == TokenKind.Name && token.Prefix is null && Peek().Kind == TokenKind.LParen)
        {
            switch (token.Text)
            {
                case "item":
                    _index += 2;
                    Expect(TokenKind.RParen, "')'");
                    return ItemType.AnyItem;
                case "function":
                    _index += 2;
                    if (Accept(TokenKind.Star))
                    {
                        Expect(TokenKind.RParen, "')'");
                        return new FunctionItemType(null);
                    }

                    int arity = 0;
                    if (!Accept(TokenKind.RParen))
                    {
                        do
                        {
                            ParseSequenceType();
                            arity++;
                        }
                        while (Accept(TokenKind.Comma));

                        Expect(TokenKind.RParen, "')'");
                    }

                    ExpectWord("as");
                    ParseSequenceType();
                    return new FunctionItemType(arity);
                case "map":
                    _index += 2;
                    if (!Accept(TokenKind.Star))
                    {
                        ParseItemType();
                        Expect(TokenKind.Comma, "','");
                        ParseSequenceType();
                    }

                    Expect(TokenKind.RParen, "')'");
                    return new MapItemType();
                case "array":
                    _index += 2;
                    if (!Accept(TokenKind.Star))
                    {
                        ParseSequenceType();
                    }

                    Expect(TokenKind.RParen, "')'");
                    return new ArrayItemType();
            }

            if (s_kindTests.Contains(token.Text!))
            {
                (NodeMatcher matcher, string text) = ParseKindTest();
                return new NodeItemType(matcher, text);
            }
        }

        XName3 name = ParseEQName(_static.DefaultElementNamespace.Length == 0 ? XsType.XsNamespace : _static.DefaultElementNamespace);
        if (name.NamespaceUri == XsType.XsNamespace && name.LocalName == "numeric")
        {
            return NumericItemType.Instance; // the union of xs:double, xs:float and xs:decimal
        }

        XsType type = XsType.Find(name) ?? throw XPath3Errors.Error("XPST0051", $"{name} is not a known type");
        return new AtomicItemType(type);
    }
}
