using System.Collections.Generic;
using System.Globalization;

namespace XmlNext.Text.Xml.XPath;

/// <summary>The exception thrown when an XPath expression is invalid or cannot be evaluated. Counterpart of <c>System.Xml.XPath.XPathException</c>.</summary>
public class XPathException : Exception
{
    public XPathException()
    {
    }

    public XPathException(string? message) : base(message)
    {
    }

    public XPathException(string? message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>Gets the XPath error code (such as <c>XPTY0004</c> or <c>FORG0001</c>) for errors of XPath 3.1 expressions, or null.</summary>
    public string? ErrorCode { get; internal set; }
}

internal enum TokenKind
{
    End,
    Number,
    Literal,
    Name,            // NCName or QName; Text holds the name, Prefix the prefix (or null)
    NameWildcard,    // prefix:*
    Star,            // * as a name test
    Slash,
    DoubleSlash,
    Dot,
    DoubleDot,
    At,
    Comma,
    LeftParen,
    RightParen,
    LeftBracket,
    RightBracket,
    Pipe,
    Plus,
    Minus,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    DoubleColon,
    Dollar,
    // Operators recognised from context (XPath 1.0 section 3.7)
    Multiply,
    And,
    Or,
    Mod,
    Div,
}

internal readonly struct Token
{
    public Token(TokenKind kind, int position, string? text = null, string? prefix = null, double number = 0, bool followedByParen = false, bool followedByDoubleColon = false)
    {
        Kind = kind;
        Position = position;
        Text = text;
        Prefix = prefix;
        Number = number;
        FollowedByParen = followedByParen;
        FollowedByDoubleColon = followedByDoubleColon;
    }

    public TokenKind Kind { get; }

    public int Position { get; }

    public string? Text { get; }

    public string? Prefix { get; }

    public double Number { get; }

    public bool FollowedByParen { get; }

    public bool FollowedByDoubleColon { get; }
}

/// <summary>Tokenizes an XPath 1.0 expression, applying the operator disambiguation rules of section 3.7.</summary>
internal static class XPathLexer
{
    public static List<Token> Tokenize(string xpath)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (true)
        {
            while (i < xpath.Length && XmlCharacters.IsWhitespace(xpath[i]))
            {
                i++;
            }

            if (i >= xpath.Length)
            {
                tokens.Add(new Token(TokenKind.End, i));
                return tokens;
            }

            int start = i;
            char c = xpath[i];
            bool operatorContext = IsOperatorContext(tokens);
            switch (c)
            {
                case '(': tokens.Add(new Token(TokenKind.LeftParen, start)); i++; continue;
                case ')': tokens.Add(new Token(TokenKind.RightParen, start)); i++; continue;
                case '[': tokens.Add(new Token(TokenKind.LeftBracket, start)); i++; continue;
                case ']': tokens.Add(new Token(TokenKind.RightBracket, start)); i++; continue;
                case '@': tokens.Add(new Token(TokenKind.At, start)); i++; continue;
                case ',': tokens.Add(new Token(TokenKind.Comma, start)); i++; continue;
                case '|': tokens.Add(new Token(TokenKind.Pipe, start)); i++; continue;
                case '+': tokens.Add(new Token(TokenKind.Plus, start)); i++; continue;
                case '-': tokens.Add(new Token(TokenKind.Minus, start)); i++; continue;
                case '=': tokens.Add(new Token(TokenKind.Equal, start)); i++; continue;
                case '$': tokens.Add(new Token(TokenKind.Dollar, start)); i++; continue;
                case '*':
                    tokens.Add(new Token(operatorContext ? TokenKind.Multiply : TokenKind.Star, start));
                    i++;
                    continue;
                case '!':
                    if (i + 1 < xpath.Length && xpath[i + 1] == '=')
                    {
                        tokens.Add(new Token(TokenKind.NotEqual, start));
                        i += 2;
                        continue;
                    }

                    throw Error(xpath, start, "'!' must be followed by '='");
                case '<':
                case '>':
                    bool orEqual = i + 1 < xpath.Length && xpath[i + 1] == '=';
                    tokens.Add(new Token(c == '<' ? (orEqual ? TokenKind.LessOrEqual : TokenKind.Less) : (orEqual ? TokenKind.GreaterOrEqual : TokenKind.Greater), start));
                    i += orEqual ? 2 : 1;
                    continue;
                case '/':
                    bool doubleSlash = i + 1 < xpath.Length && xpath[i + 1] == '/';
                    tokens.Add(new Token(doubleSlash ? TokenKind.DoubleSlash : TokenKind.Slash, start));
                    i += doubleSlash ? 2 : 1;
                    continue;
                case ':':
                    if (i + 1 < xpath.Length && xpath[i + 1] == ':')
                    {
                        tokens.Add(new Token(TokenKind.DoubleColon, start));
                        i += 2;
                        continue;
                    }

                    throw Error(xpath, start, "unexpected ':'");
                case '"':
                case '\'':
                    int close = xpath.IndexOf(c, i + 1);
                    if (close < 0)
                    {
                        throw Error(xpath, start, "unterminated string literal");
                    }

                    tokens.Add(new Token(TokenKind.Literal, start, xpath.Substring(i + 1, close - i - 1)));
                    i = close + 1;
                    continue;
                case '.':
                    if (i + 1 < xpath.Length && xpath[i + 1] == '.')
                    {
                        tokens.Add(new Token(TokenKind.DoubleDot, start));
                        i += 2;
                        continue;
                    }

                    if (i + 1 < xpath.Length && char.IsDigit(xpath[i + 1]))
                    {
                        tokens.Add(ReadNumber(xpath, ref i));
                        continue;
                    }

                    tokens.Add(new Token(TokenKind.Dot, start));
                    i++;
                    continue;
            }

            if (c >= '0' && c <= '9')
            {
                tokens.Add(ReadNumber(xpath, ref i));
                continue;
            }

            if (!IsNameStart(c))
            {
                throw Error(xpath, start, $"unexpected character '{c}'");
            }

            string name = ReadNCName(xpath, ref i);
            if (operatorContext)
            {
                TokenKind? op = name switch
                {
                    "and" => TokenKind.And,
                    "or" => TokenKind.Or,
                    "mod" => TokenKind.Mod,
                    "div" => TokenKind.Div,
                    _ => null,
                };

                if (op is null)
                {
                    throw Error(xpath, start, $"expected an operator but found '{name}'");
                }

                tokens.Add(new Token(op.Value, start));
                continue;
            }

            string? prefix = null;
            if (i + 1 < xpath.Length && xpath[i] == ':' && xpath[i + 1] != ':')
            {
                // QName or prefix:*
                if (xpath[i + 1] == '*')
                {
                    tokens.Add(new Token(TokenKind.NameWildcard, start, prefix: name));
                    i += 2;
                    continue;
                }

                i++;
                if (i >= xpath.Length || !IsNameStart(xpath[i]))
                {
                    throw Error(xpath, start, "invalid qualified name");
                }

                prefix = name;
                name = ReadNCName(xpath, ref i);
            }

            int next = i;
            while (next < xpath.Length && XmlCharacters.IsWhitespace(xpath[next]))
            {
                next++;
            }

            bool paren = next < xpath.Length && xpath[next] == '(';
            bool axis = next + 1 < xpath.Length && xpath[next] == ':' && xpath[next + 1] == ':';
            tokens.Add(new Token(TokenKind.Name, start, name, prefix, followedByParen: paren, followedByDoubleColon: axis));
        }
    }

    /// <summary>
    /// Section 3.7: if there is a preceding token that is not <c>@</c>, <c>::</c>, <c>(</c>, <c>[</c>, <c>,</c> or an
    /// operator, then <c>*</c> is the multiply operator and an NCName is an operator name.
    /// </summary>
    private static bool IsOperatorContext(List<Token> tokens)
    {
        if (tokens.Count == 0)
        {
            return false;
        }

        return tokens[tokens.Count - 1].Kind switch
        {
            TokenKind.At or TokenKind.DoubleColon or TokenKind.LeftParen or TokenKind.LeftBracket or TokenKind.Comma => false,
            TokenKind.And or TokenKind.Or or TokenKind.Mod or TokenKind.Div or TokenKind.Multiply => false,
            TokenKind.Slash or TokenKind.DoubleSlash or TokenKind.Pipe or TokenKind.Plus or TokenKind.Minus => false,
            TokenKind.Equal or TokenKind.NotEqual or TokenKind.Less or TokenKind.LessOrEqual or TokenKind.Greater or TokenKind.GreaterOrEqual => false,
            TokenKind.Dollar => false,
            _ => true,
        };
    }

    private static Token ReadNumber(string xpath, ref int i)
    {
        int start = i;
        while (i < xpath.Length && char.IsDigit(xpath[i]))
        {
            i++;
        }

        if (i < xpath.Length && xpath[i] == '.')
        {
            i++;
            while (i < xpath.Length && char.IsDigit(xpath[i]))
            {
                i++;
            }
        }

        double value = double.Parse(xpath.Substring(start, i - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return new Token(TokenKind.Number, start, number: value);
    }

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_' || c > 0x7F;

    private static bool IsNameChar(char c) => IsNameStart(c) || char.IsDigit(c) || c == '-' || c == '.' || c == '·';

    private static string ReadNCName(string xpath, ref int i)
    {
        int start = i;
        i++;
        while (i < xpath.Length && IsNameChar(xpath[i]))
        {
            i++;
        }

        return xpath.Substring(start, i - start);
    }

    internal static XPathException Error(string xpath, int position, string message) =>
        new($"'{xpath}' is not a valid XPath expression: {message} (at position {position}).");
}

/// <summary>
/// What a host language (XSLT) adds to an expression's static context: variables and functions beyond the core library.
/// </summary>
internal interface IXPathCompileContext
{
    /// <summary>The expression for <c>$prefix:localName</c> (<paramref name="namespaceUri"/> resolved); throws through <paramref name="error"/> when it is unknown.</summary>
    Expr Variable(string namespaceUri, string localName, Func<string, XPathException> error);

    /// <summary>
    /// The expression for a function call, or null for a core function (<paramref name="namespaceUri"/> is empty for an
    /// unprefixed name). Called before the core library, so a host can add unprefixed functions (XSLT's key(), current()...).
    /// </summary>
    Expr? Function(string namespaceUri, string localName, List<Expr> args, Func<string, XPathException> error);
}

/// <summary>Recursive-descent parser for XPath 1.0 (W3C recommendation, section 3).</summary>
internal sealed class XPathParser
{
    private readonly string _xpath;
    private readonly List<Token> _tokens;
    private readonly IReadOnlyDictionary<string, string> _namespaces;
    private readonly IXPathCompileContext? _context;
    private int _index;

    private XPathParser(string xpath, IReadOnlyDictionary<string, string> namespaces, IXPathCompileContext? context)
    {
        _xpath = xpath;
        _tokens = XPathLexer.Tokenize(xpath);
        _namespaces = namespaces;
        _context = context;
    }

    public static Expr Parse(string xpath, IReadOnlyDictionary<string, string> namespaces, IXPathCompileContext? context = null)
    {
        var parser = new XPathParser(xpath, namespaces, context);
        Expr expr = parser.ParseOr();
        if (parser.Current.Kind != TokenKind.End)
        {
            throw parser.Error("unexpected token after the end of the expression");
        }

        return expr;
    }

    private Token Current => _tokens[_index];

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
            throw Error($"expected {what}");
        }
    }

    private XPathException Error(string message) => XPathLexer.Error(_xpath, Current.Position, message);

    // ------------------------------------------------------------------ expressions

    private Expr ParseOr()
    {
        Expr left = ParseAnd();
        while (Accept(TokenKind.Or))
        {
            left = new LogicalExpr(left, ParseAnd(), isAnd: false);
        }

        return left;
    }

    private Expr ParseAnd()
    {
        Expr left = ParseEquality();
        while (Accept(TokenKind.And))
        {
            left = new LogicalExpr(left, ParseEquality(), isAnd: true);
        }

        return left;
    }

    private Expr ParseEquality()
    {
        Expr left = ParseRelational();
        while (Current.Kind is TokenKind.Equal or TokenKind.NotEqual)
        {
            CompareOp op = Next().Kind == TokenKind.Equal ? CompareOp.Equal : CompareOp.NotEqual;
            left = new CompareExpr(left, ParseRelational(), op);
        }

        return left;
    }

    private Expr ParseRelational()
    {
        Expr left = ParseAdditive();
        while (Current.Kind is TokenKind.Less or TokenKind.LessOrEqual or TokenKind.Greater or TokenKind.GreaterOrEqual)
        {
            CompareOp op = Next().Kind switch
            {
                TokenKind.Less => CompareOp.Less,
                TokenKind.LessOrEqual => CompareOp.LessOrEqual,
                TokenKind.Greater => CompareOp.Greater,
                _ => CompareOp.GreaterOrEqual,
            };
            left = new CompareExpr(left, ParseAdditive(), op);
        }

        return left;
    }

    private Expr ParseAdditive()
    {
        Expr left = ParseMultiplicative();
        while (Current.Kind is TokenKind.Plus or TokenKind.Minus)
        {
            ArithmeticOp op = Next().Kind == TokenKind.Plus ? ArithmeticOp.Add : ArithmeticOp.Subtract;
            left = new ArithmeticExpr(left, ParseMultiplicative(), op);
        }

        return left;
    }

    private Expr ParseMultiplicative()
    {
        Expr left = ParseUnary();
        while (Current.Kind is TokenKind.Multiply or TokenKind.Div or TokenKind.Mod)
        {
            ArithmeticOp op = Next().Kind switch
            {
                TokenKind.Multiply => ArithmeticOp.Multiply,
                TokenKind.Div => ArithmeticOp.Divide,
                _ => ArithmeticOp.Modulo,
            };
            left = new ArithmeticExpr(left, ParseUnary(), op);
        }

        return left;
    }

    private Expr ParseUnary()
    {
        if (Accept(TokenKind.Minus))
        {
            return new NegateExpr(ParseUnary());
        }

        return ParseUnion();
    }

    private Expr ParseUnion()
    {
        Expr left = ParsePath();
        while (Accept(TokenKind.Pipe))
        {
            left = new UnionExpr(left, ParsePath());
        }

        return left;
    }

    // ------------------------------------------------------------------ paths

    private Expr ParsePath()
    {
        Token token = Current;
        bool isPrimary = token.Kind is TokenKind.Dollar or TokenKind.LeftParen or TokenKind.Literal or TokenKind.Number ||
                         (token.Kind == TokenKind.Name && token.FollowedByParen && !token.FollowedByDoubleColon && !IsNodeType(token));
        if (!isPrimary)
        {
            return ParseLocationPath();
        }

        Expr primary = ParsePrimary();
        List<Expr>? predicates = ParsePredicates();
        if (predicates is not null)
        {
            primary = new FilterExpr(primary, predicates);
        }

        if (Current.Kind is TokenKind.Slash or TokenKind.DoubleSlash)
        {
            var steps = new List<Step>();
            ParseRelativeSteps(steps, initialSeparator: true);
            return new PathExpr(PathStart.Filter, primary, steps);
        }

        return primary;
    }

    private static bool IsNodeType(Token token) =>
        token.Prefix is null && token.Text is "comment" or "text" or "node" or "processing-instruction";

    private Expr ParseLocationPath()
    {
        var steps = new List<Step>();
        if (Accept(TokenKind.Slash))
        {
            // '/' alone selects the root; otherwise a relative path follows.
            if (StartsStep())
            {
                ParseRelativeSteps(steps, initialSeparator: false);
            }

            return new PathExpr(PathStart.Root, null, steps);
        }

        if (Current.Kind == TokenKind.DoubleSlash)
        {
            ParseRelativeSteps(steps, initialSeparator: true);
            return new PathExpr(PathStart.Root, null, steps);
        }

        if (!StartsStep())
        {
            throw Error("expected a location path or expression");
        }

        ParseRelativeSteps(steps, initialSeparator: false);
        return new PathExpr(PathStart.Context, null, steps);
    }

    private bool StartsStep() => Current.Kind is TokenKind.Name or TokenKind.NameWildcard or TokenKind.Star or TokenKind.At or TokenKind.Dot or TokenKind.DoubleDot;

    /// <summary>Parses <c>Step (('/' | '//') Step)*</c>, optionally starting with a separator.</summary>
    private void ParseRelativeSteps(List<Step> steps, bool initialSeparator)
    {
        if (!initialSeparator)
        {
            steps.Add(ParseStep());
        }

        while (true)
        {
            if (Accept(TokenKind.Slash))
            {
                steps.Add(ParseStep());
            }
            else if (Accept(TokenKind.DoubleSlash))
            {
                // '//' is /descendant-or-self::node()/. Before a child step whose predicates do not depend on position,
                // that is the descendant axis: '//a[b]' = descendant::a[b], without the set of every node in between.
                // ('//a[1]' is not: it selects each parent's first a.)
                Step step = ParseStep();
                if (step.Axis == Axis.Child && step.HasOnlyPositionIndependentPredicates)
                {
                    steps.Add(new Step(Axis.Descendant, step.Test, step.Predicates));
                }
                else
                {
                    steps.Add(new Step(Axis.DescendantOrSelf, NodeTest.AnyNode, null));
                    steps.Add(step);
                }
            }
            else
            {
                return;
            }
        }
    }

    private Step ParseStep()
    {
        if (Accept(TokenKind.Dot))
        {
            return new Step(Axis.Self, NodeTest.AnyNode, null);
        }

        if (Accept(TokenKind.DoubleDot))
        {
            return new Step(Axis.Parent, NodeTest.AnyNode, null);
        }

        Axis axis = Axis.Child;
        if (Accept(TokenKind.At))
        {
            axis = Axis.Attribute;
        }
        else if (Current.Kind == TokenKind.Name && Current.FollowedByDoubleColon)
        {
            Token axisToken = Next();
            axis = ParseAxisName(axisToken.Prefix is null ? axisToken.Text! : axisToken.Prefix + ":" + axisToken.Text);
            Expect(TokenKind.DoubleColon, "'::'");
        }

        NodeTest test = ParseNodeTest(axis);
        return new Step(axis, test, ParsePredicates());
    }

    private Axis ParseAxisName(string name) => name switch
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
        "namespace" => throw Error("the namespace axis is not supported"),
        _ => throw Error($"unknown axis '{name}'"),
    };

    private NodeTest ParseNodeTest(Axis axis)
    {
        XPathNodeType principal = axis == Axis.Attribute ? XPathNodeType.Attribute : XPathNodeType.Element;
        Token token = Current;
        switch (token.Kind)
        {
            case TokenKind.Star:
                _index++;
                return NodeTest.Name(principal, localName: null, namespaceUri: null);
            case TokenKind.NameWildcard:
                _index++;
                return NodeTest.Name(principal, localName: null, ResolvePrefix(token.Prefix!));
            case TokenKind.Name when IsNodeType(token) && token.FollowedByParen:
                _index++;
                Expect(TokenKind.LeftParen, "'('");
                string? target = null;
                if (token.Text == "processing-instruction" && Current.Kind == TokenKind.Literal)
                {
                    target = Next().Text;
                }

                Expect(TokenKind.RightParen, "')'");
                return token.Text switch
                {
                    "node" => NodeTest.AnyNode,
                    "text" => NodeTest.Type(XPathNodeType.Text),
                    "comment" => NodeTest.Type(XPathNodeType.Comment),
                    _ => NodeTest.ProcessingInstruction(target),
                };
            case TokenKind.Name:
                _index++;
                // Unprefixed names in XPath 1.0 always mean "no namespace" (the default namespace does not apply).
                return NodeTest.Name(principal, token.Text, token.Prefix is null ? string.Empty : ResolvePrefix(token.Prefix));
            default:
                throw Error("expected a node test");
        }
    }

    private string ResolvePrefix(string prefix)
    {
        if (prefix == "xml")
        {
            return XmlConstants.XmlNamespace;
        }

        return _namespaces.TryGetValue(prefix, out string? uri)
            ? uri
            : throw Error($"the namespace prefix '{prefix}' is not defined; pass it in the namespaces argument");
    }

    private List<Expr>? ParsePredicates()
    {
        List<Expr>? predicates = null;
        while (Accept(TokenKind.LeftBracket))
        {
            (predicates ??= new List<Expr>()).Add(ParseOr());
            Expect(TokenKind.RightBracket, "']'");
        }

        return predicates;
    }

    private Expr ParsePrimary()
    {
        Token token = Next();
        switch (token.Kind)
        {
            case TokenKind.Literal:
                return new LiteralExpr(token.Text!);
            case TokenKind.Number:
                return new NumberExpr(token.Number);
            case TokenKind.LeftParen:
                Expr inner = ParseOr();
                Expect(TokenKind.RightParen, "')'");
                return inner;
            case TokenKind.Dollar:
                if (_context is null)
                {
                    throw Error("variables are not supported");
                }

                if (Current.Kind != TokenKind.Name)
                {
                    throw Error("expected a variable name after '$'");
                }

                Token variable = Next();
                return _context.Variable(
                    variable.Prefix is null ? string.Empty : ResolvePrefix(variable.Prefix),
                    variable.Text!,
                    message => XPathLexer.Error(_xpath, variable.Position, message));
            case TokenKind.Name:
                if (token.Prefix is not null && _context is null)
                {
                    throw Error($"unknown function '{token.Prefix}:{token.Text}'");
                }

                Expect(TokenKind.LeftParen, "'('");
                var args = new List<Expr>();
                if (!Accept(TokenKind.RightParen))
                {
                    do
                    {
                        args.Add(ParseOr());
                    }
                    while (Accept(TokenKind.Comma));

                    Expect(TokenKind.RightParen, "')'");
                }

                Func<string, XPathException> error = message => XPathLexer.Error(_xpath, token.Position, message);
                if (_context is not null)
                {
                    string namespaceUri = token.Prefix is null ? string.Empty : ResolvePrefix(token.Prefix);
                    if (_context.Function(namespaceUri, token.Text!, args, error) is { } hosted)
                    {
                        return hosted;
                    }

                    if (token.Prefix is not null)
                    {
                        throw error($"unknown function '{token.Prefix}:{token.Text}'");
                    }
                }

                return FunctionExpr.Create(token.Text!, args, error);
            default:
                _index--;
                throw Error("expected an expression");
        }
    }
}
