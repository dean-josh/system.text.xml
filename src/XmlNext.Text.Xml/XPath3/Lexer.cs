using System.Collections.Generic;

namespace XmlNext.Text.Xml.XPath3;

internal enum TokenKind
{
    End,
    Integer,
    Decimal,
    Double,
    String,
    Name,          // QName or NCName: Prefix (or null) and Text
    EQName,        // Q{uri}local: Prefix holds the URI
    NameWildcard,  // prefix:*
    LocalWildcard, // *:local
    UriWildcard,   // Q{uri}*
    Star,
    LParen,
    RParen,
    LBracket,
    RBracket,
    LBrace,
    RBrace,
    Comma,
    Colon,
    Assign,        // :=
    DoubleColon,
    Dot,
    DotDot,
    Slash,
    DoubleSlash,
    At,
    Dollar,
    Hash,
    Question,
    Bang,
    Pipe,
    Concat,        // ||
    Plus,
    Minus,
    Equal,
    NotEqual,
    Less,
    LessEqual,
    Greater,
    GreaterEqual,
    Precedes,      // <<
    Follows,       // >>
    Arrow,         // =>
}

internal readonly struct Token(TokenKind kind, int position, string? text = null, string? prefix = null)
{
    public TokenKind Kind => kind;

    public int Position => position;

    public string? Text => text;

    public string? Prefix => prefix;

    public override string ToString() => kind switch
    {
        TokenKind.Name => prefix is null ? text! : prefix + ":" + text,
        TokenKind.String => "'" + text + "'",
        TokenKind.End => "end of expression",
        _ => text ?? kind.ToString(),
    };
}

/// <summary>Splits an XPath 3.1 expression into tokens (comments skipped). Keywords are names: the parser decides by position.</summary>
internal static class Lexer
{
    public static List<Token> Tokenize(string xpath)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (true)
        {
            SkipSpaceAndComments(xpath, ref i);
            if (i >= xpath.Length)
            {
                tokens.Add(new Token(TokenKind.End, i));
                return tokens;
            }

            int start = i;
            char c = xpath[i];
            char next = i + 1 < xpath.Length ? xpath[i + 1] : '\0';
            switch (c)
            {
                case '(': tokens.Add(new Token(TokenKind.LParen, start, "(")); i++; continue;
                case ')': tokens.Add(new Token(TokenKind.RParen, start, ")")); i++; continue;
                case '[': tokens.Add(new Token(TokenKind.LBracket, start, "[")); i++; continue;
                case ']': tokens.Add(new Token(TokenKind.RBracket, start, "]")); i++; continue;
                case '{': tokens.Add(new Token(TokenKind.LBrace, start, "{")); i++; continue;
                case '}': tokens.Add(new Token(TokenKind.RBrace, start, "}")); i++; continue;
                case ',': tokens.Add(new Token(TokenKind.Comma, start, ",")); i++; continue;
                case '@': tokens.Add(new Token(TokenKind.At, start, "@")); i++; continue;
                case '$': tokens.Add(new Token(TokenKind.Dollar, start, "$")); i++; continue;
                case '#': tokens.Add(new Token(TokenKind.Hash, start, "#")); i++; continue;
                case '?': tokens.Add(new Token(TokenKind.Question, start, "?")); i++; continue;
                case '+': tokens.Add(new Token(TokenKind.Plus, start, "+")); i++; continue;
                case '-': tokens.Add(new Token(TokenKind.Minus, start, "-")); i++; continue;
                case '*':
                    if (next == ':' && i + 2 < xpath.Length && IsNameStart(xpath[i + 2]))
                    {
                        i += 2;
                        tokens.Add(new Token(TokenKind.LocalWildcard, start, ReadNCName(xpath, ref i)));
                        continue;
                    }

                    tokens.Add(new Token(TokenKind.Star, start, "*"));
                    i++;
                    continue;
                case '|':
                    if (next == '|')
                    {
                        tokens.Add(new Token(TokenKind.Concat, start, "||"));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Pipe, start, "|"));
                        i++;
                    }

                    continue;
                case '!':
                    if (next == '=')
                    {
                        tokens.Add(new Token(TokenKind.NotEqual, start, "!="));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Bang, start, "!"));
                        i++;
                    }

                    continue;
                case '=':
                    if (next == '>')
                    {
                        tokens.Add(new Token(TokenKind.Arrow, start, "=>"));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Equal, start, "="));
                        i++;
                    }

                    continue;
                case '<':
                    if (next == '=')
                    {
                        tokens.Add(new Token(TokenKind.LessEqual, start, "<="));
                        i += 2;
                    }
                    else if (next == '<')
                    {
                        tokens.Add(new Token(TokenKind.Precedes, start, "<<"));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Less, start, "<"));
                        i++;
                    }

                    continue;
                case '>':
                    if (next == '=')
                    {
                        tokens.Add(new Token(TokenKind.GreaterEqual, start, ">="));
                        i += 2;
                    }
                    else if (next == '>')
                    {
                        tokens.Add(new Token(TokenKind.Follows, start, ">>"));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Greater, start, ">"));
                        i++;
                    }

                    continue;
                case '/':
                    if (next == '/')
                    {
                        tokens.Add(new Token(TokenKind.DoubleSlash, start, "//"));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Slash, start, "/"));
                        i++;
                    }

                    continue;
                case ':':
                    if (next == ':')
                    {
                        tokens.Add(new Token(TokenKind.DoubleColon, start, "::"));
                        i += 2;
                    }
                    else if (next == '=')
                    {
                        tokens.Add(new Token(TokenKind.Assign, start, ":="));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenKind.Colon, start, ":"));
                        i++;
                    }

                    continue;
                case '"':
                case '\'':
                    tokens.Add(new Token(TokenKind.String, start, ReadString(xpath, ref i)));
                    continue;
                case '.':
                    if (next == '.')
                    {
                        tokens.Add(new Token(TokenKind.DotDot, start, ".."));
                        i += 2;
                        continue;
                    }

                    if (next is >= '0' and <= '9')
                    {
                        tokens.Add(ReadNumber(xpath, ref i));
                        continue;
                    }

                    tokens.Add(new Token(TokenKind.Dot, start, "."));
                    i++;
                    continue;
            }

            if (c is >= '0' and <= '9')
            {
                tokens.Add(ReadNumber(xpath, ref i));
                continue;
            }

            if (c == 'Q' && next == '{')
            {
                int close = xpath.IndexOf('}', i + 2);
                if (close < 0)
                {
                    throw Error(xpath, start, "Q{ without }");
                }

                string uri = Cast(xpath.Substring(i + 2, close - i - 2));
                i = close + 1;
                if (i < xpath.Length && xpath[i] == '*')
                {
                    i++;
                    tokens.Add(new Token(TokenKind.UriWildcard, start, null, uri));
                    continue;
                }

                if (i >= xpath.Length || !IsNameStart(xpath[i]))
                {
                    throw Error(xpath, start, "Q{uri} must be followed by a local name");
                }

                tokens.Add(new Token(TokenKind.EQName, start, ReadNCName(xpath, ref i), uri));
                continue;
            }

            if (!IsNameStart(c))
            {
                throw Error(xpath, start, $"unexpected character '{c}'");
            }

            string name = ReadNCName(xpath, ref i);
            if (i + 1 < xpath.Length && xpath[i] == ':' && xpath[i + 1] == '*')
            {
                i += 2;
                tokens.Add(new Token(TokenKind.NameWildcard, start, null, name));
                continue;
            }

            if (i + 1 < xpath.Length && xpath[i] == ':' && IsNameStart(xpath[i + 1]))
            {
                i++;
                tokens.Add(new Token(TokenKind.Name, start, ReadNCName(xpath, ref i), name));
                continue;
            }

            tokens.Add(new Token(TokenKind.Name, start, name));
        }
    }

    private static string Cast(string uri) => Casts.Collapse(uri);

    private static void SkipSpaceAndComments(string xpath, ref int i)
    {
        while (i < xpath.Length)
        {
            char c = xpath[i];
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                i++;
                continue;
            }

            if (c == '(' && i + 1 < xpath.Length && xpath[i + 1] == ':')
            {
                // (: comments :), which nest.
                int depth = 0;
                int start = i;
                while (i < xpath.Length)
                {
                    if (xpath[i] == '(' && i + 1 < xpath.Length && xpath[i + 1] == ':')
                    {
                        depth++;
                        i += 2;
                    }
                    else if (xpath[i] == ':' && i + 1 < xpath.Length && xpath[i + 1] == ')')
                    {
                        depth--;
                        i += 2;
                        if (depth == 0)
                        {
                            break;
                        }
                    }
                    else
                    {
                        i++;
                    }
                }

                if (depth != 0)
                {
                    throw Error(xpath, start, "unterminated comment");
                }

                continue;
            }

            return;
        }
    }

    private static string ReadString(string xpath, ref int i)
    {
        char quote = xpath[i];
        int start = i;
        i++;
        var builder = new StringBuilder();
        while (true)
        {
            if (i >= xpath.Length)
            {
                throw Error(xpath, start, "unterminated string literal");
            }

            if (xpath[i] == quote)
            {
                if (i + 1 < xpath.Length && xpath[i + 1] == quote)
                {
                    builder.Append(quote);
                    i += 2;
                    continue;
                }

                i++;
                return builder.ToString();
            }

            builder.Append(xpath[i++]);
        }
    }

    private static Token ReadNumber(string xpath, ref int i)
    {
        int start = i;
        TokenKind kind = TokenKind.Integer;
        while (i < xpath.Length && xpath[i] is >= '0' and <= '9')
        {
            i++;
        }

        if (i < xpath.Length && xpath[i] == '.' && !(i + 1 < xpath.Length && xpath[i + 1] == '.'))
        {
            kind = TokenKind.Decimal;
            i++;
            while (i < xpath.Length && xpath[i] is >= '0' and <= '9')
            {
                i++;
            }
        }

        if (i < xpath.Length && xpath[i] is 'e' or 'E')
        {
            int mark = i;
            i++;
            if (i < xpath.Length && xpath[i] is '+' or '-')
            {
                i++;
            }

            if (i < xpath.Length && xpath[i] is >= '0' and <= '9')
            {
                kind = TokenKind.Double;
                while (i < xpath.Length && xpath[i] is >= '0' and <= '9')
                {
                    i++;
                }
            }
            else
            {
                i = mark;
            }
        }

        if (i < xpath.Length && IsNameStart(xpath[i]))
        {
            throw Error(xpath, start, "a number must not be followed directly by a name (add a space)");
        }

        return new Token(kind, start, xpath.Substring(start, i - start));
    }

    public static bool IsNameStart(char c) => char.IsLetter(c) || c == '_' || c > 0x7F && Names.IsNameStartChar(c);

    private static bool IsNameChar(char c) => IsNameStart(c) || c is >= '0' and <= '9' || c is '-' or '.' || (c > 0x7F && Names.IsNameChar(c) && c != ':');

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

    public static XmlNext.Text.Xml.XPath.XPathException Error(string xpath, int position, string message) =>
        XPath3Errors.Syntax($"'{xpath}' is not a valid XPath 3.1 expression: {message} (at position {position}).");
}
