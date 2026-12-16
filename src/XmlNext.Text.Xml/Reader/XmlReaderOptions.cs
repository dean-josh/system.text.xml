namespace XmlNext.Text.Xml;

/// <summary>
/// Provides the ability for the user to define custom behavior when reading XML using <see cref="Utf8XmlReader"/>.
/// Counterpart of <c>JsonReaderOptions</c>. The default value is safe and suitable for data documents.
/// </summary>
public struct XmlReaderOptions
{
    private int _maxDepth;

    /// <summary>Gets or sets the maximum element nesting depth. 0 means the default of 64.</summary>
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

    internal readonly int EffectiveMaxDepth => _maxDepth == 0 ? XmlConstants.DefaultMaxDepth : _maxDepth;

    /// <summary>Defines how comments are handled. Default: <see cref="XmlCommentHandling.Skip"/>.</summary>
    public XmlCommentHandling CommentHandling { readonly get; set; }

    /// <summary>Defines how a DOCTYPE is handled. Default: <see cref="XmlDocumentTypeHandling.Disallow"/>.</summary>
    public XmlDocumentTypeHandling DocumentTypeHandling { readonly get; set; }

    /// <summary>When true, the XML declaration and processing instructions are reported as tokens. Default: false.</summary>
    public bool ReadProcessingInstructions { readonly get; set; }

    /// <summary>When true, the XML declaration is reported as an <see cref="XmlTokenType.XmlDeclaration"/> token even if processing instructions are not. Default: false.</summary>
    public bool ReadXmlDeclaration { readonly get; set; }

    /// <summary>When true, whitespace-only text inside elements is reported as <see cref="XmlTokenType.Whitespace"/>. Default: false.</summary>
    public bool PreserveWhitespace { readonly get; set; }

    /// <summary>
    /// Gets or sets whether the input may be a fragment rather than a document: several top-level elements one after
    /// another (a log file, a stream of messages), text and CDATA sections between them, or nothing at all. Counterpart of
    /// <c>JsonReaderOptions.AllowMultipleValues</c> and of System.Xml's <c>ConformanceLevel.Fragment</c>. An XML
    /// declaration is still allowed only at the start, and a DOCTYPE only before the first element. Default false.
    /// </summary>
    public bool AllowMultipleValues { readonly get; set; }
}
