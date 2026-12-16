namespace XmlNext.Text.Xml;

/// <summary>
/// Allows the user to define custom behavior when writing XML using <see cref="Utf8XmlWriter"/>.
/// Counterpart of <c>JsonWriterOptions</c>.
/// </summary>
public struct XmlWriterOptions
{
    private int? _indentSize;
    private char? _indentCharacter;
    private string? _newLine;
    private int _maxDepth;

    /// <summary>Gets or sets whether the output is indented (pretty printed). Default: false.</summary>
    public bool Indented { readonly get; set; }

    /// <summary>Gets or sets the indentation character: space (default) or tab.</summary>
    public char IndentCharacter
    {
        readonly get => _indentCharacter ?? ' ';
        set
        {
            if (value is not (' ' or '\t'))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Supported indent characters are space and horizontal tab.");
            }

            _indentCharacter = value;
        }
    }

    /// <summary>Gets or sets the number of indent characters per level (0-127). Default: 2.</summary>
    public int IndentSize
    {
        readonly get => _indentSize ?? 2;
        set
        {
            if (value < 0 || value > 127)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Indent size must be between 0 and 127.");
            }

            _indentSize = value;
        }
    }

    /// <summary>Gets or sets the new line string ("\n" or "\r\n"). Default: <see cref="Environment.NewLine"/>.</summary>
    public string NewLine
    {
        readonly get => _newLine ?? Environment.NewLine;
        set
        {
            if (value != "\n" && value != "\r\n")
            {
                throw new ArgumentOutOfRangeException(nameof(value), "New line must be \"\\n\" or \"\\r\\n\".");
            }

            _newLine = value;
        }
    }

    /// <summary>
    /// Gets or sets whether structural validation (single root, no text outside the root, valid names) is skipped.
    /// Default: false (validate).
    /// </summary>
    public bool SkipValidation { readonly get; set; }

    /// <summary>Gets or sets the maximum element depth. 0 means the default of 1000.</summary>
    public int MaxDepth
    {
        readonly get => _maxDepth;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Max depth must be non-negative.");
            }

            _maxDepth = value;
        }
    }

    /// <summary>
    /// Gets or sets how namespaces are written. <see cref="XmlNamespaceHandling.Omit"/> produces XML with no namespaces
    /// at all (except <c>xsi</c>, which is still declared where <c>xsi:nil</c> / <c>xsi:type</c> is needed).
    /// Default: <see cref="XmlNamespaceHandling.Default"/>.
    /// </summary>
    public XmlNamespaceHandling NamespaceHandling { readonly get; set; }

    /// <summary>
    /// Gets or sets namespace prefixes to use. The bindings are declared on the root element in list order, and elements,
    /// attributes and <c>xsi:type</c> values in these namespaces use exactly these prefixes. The list is copied when the
    /// writer is created. Ignored with <see cref="XmlNamespaceHandling.Omit"/>. Default: null.
    /// </summary>
    public XmlNamespaceList? Namespaces { readonly get; set; }

    internal readonly int EffectiveMaxDepth => _maxDepth == 0 ? XmlConstants.DefaultWriterMaxDepth : _maxDepth;
}
