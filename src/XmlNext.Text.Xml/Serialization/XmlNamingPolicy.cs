namespace XmlNext.Text.Xml;

/// <summary>Determines the naming policy used to convert a .NET member name to an XML name. Counterpart of <c>JsonNamingPolicy</c>.</summary>
public abstract class XmlNamingPolicy
{
    protected XmlNamingPolicy()
    {
    }

    /// <summary>camelCase, e.g. <c>orderLines</c>.</summary>
    public static XmlNamingPolicy CamelCase { get; } = new CamelCasePolicy();

    /// <summary>PascalCase (the identity for idiomatic .NET names), e.g. <c>OrderLines</c>.</summary>
    public static XmlNamingPolicy PascalCase { get; } = new PascalCasePolicy();

    /// <summary>snake_case, e.g. <c>order_lines</c>.</summary>
    public static XmlNamingPolicy SnakeCaseLower { get; } = new SeparatorPolicy('_', lowercase: true);

    /// <summary>SNAKE_CASE, e.g. <c>ORDER_LINES</c>.</summary>
    public static XmlNamingPolicy SnakeCaseUpper { get; } = new SeparatorPolicy('_', lowercase: false);

    /// <summary>kebab-case, e.g. <c>order-lines</c> (idiomatic for many XML vocabularies).</summary>
    public static XmlNamingPolicy KebabCaseLower { get; } = new SeparatorPolicy('-', lowercase: true);

    /// <summary>KEBAB-CASE, e.g. <c>ORDER-LINES</c>.</summary>
    public static XmlNamingPolicy KebabCaseUpper { get; } = new SeparatorPolicy('-', lowercase: false);

    /// <summary>Converts <paramref name="name"/> according to the policy.</summary>
    public abstract string ConvertName(string name);

    private sealed class CamelCasePolicy : XmlNamingPolicy
    {
        public override string ConvertName(string name)
        {
            if (string.IsNullOrEmpty(name) || !char.IsUpper(name[0]))
            {
                return name;
            }

            char[] chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (i == 1 && !char.IsUpper(chars[i]))
                {
                    break;
                }

                bool hasNext = i + 1 < chars.Length;
                if (i > 0 && hasNext && !char.IsUpper(chars[i + 1]))
                {
                    // Keep the last upper-case letter of an acronym followed by a word: "XMLDocument" -> "xmlDocument".
                    if (chars[i + 1] == ' ')
                    {
                        chars[i] = char.ToLowerInvariant(chars[i]);
                    }

                    break;
                }

                chars[i] = char.ToLowerInvariant(chars[i]);
            }

            return new string(chars);
        }
    }

    private sealed class PascalCasePolicy : XmlNamingPolicy
    {
        public override string ConvertName(string name) =>
            string.IsNullOrEmpty(name) || char.IsUpper(name[0]) ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);
    }

    private sealed class SeparatorPolicy : XmlNamingPolicy
    {
        private readonly char _separator;
        private readonly bool _lowercase;

        public SeparatorPolicy(char separator, bool lowercase)
        {
            _separator = separator;
            _lowercase = lowercase;
        }

        public override string ConvertName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return name;
            }

            var sb = new StringBuilder(name.Length + 8);
            // Categories: 0 = none/start, 1 = lower or digit, 2 = upper, 3 = separator
            int previous = 0;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c is '_' or '-' or ' ')
                {
                    if (previous is not (0 or 3))
                    {
                        sb.Append(_separator);
                        previous = 3;
                    }

                    continue;
                }

                bool isUpper = char.IsUpper(c);
                if (isUpper)
                {
                    bool nextIsLower = i + 1 < name.Length && char.IsLower(name[i + 1]);
                    if (previous == 1 || (previous == 2 && nextIsLower))
                    {
                        sb.Append(_separator);
                    }

                    previous = 2;
                }
                else
                {
                    previous = 1;
                }

                sb.Append(_lowercase ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c));
            }

            if (sb.Length > 0 && sb[sb.Length - 1] == _separator)
            {
                sb.Length--;
            }

            return sb.ToString();
        }
    }
}
