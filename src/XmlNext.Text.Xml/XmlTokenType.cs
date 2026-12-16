namespace XmlNext.Text.Xml;

/// <summary>Defines the various XML tokens that make up an XML text. Counterpart of <c>JsonTokenType</c>.</summary>
public enum XmlTokenType : byte
{
    /// <summary>No token has been read yet.</summary>
    None = 0,
    /// <summary>The <c>&lt;?xml ... ?&gt;</c> declaration (only reported when processing instructions are read).</summary>
    XmlDeclaration,
    /// <summary>A <c>&lt;!DOCTYPE ...&gt;</c> declaration (only reported when <see cref="XmlDocumentTypeHandling.Allow"/> is set).</summary>
    DocumentType,
    /// <summary>The start tag of an element: <c>&lt;name</c>. Attribute tokens follow.</summary>
    StartElement,
    /// <summary>An attribute of the most recent start element. <see cref="Utf8XmlReader.ValueSpan"/> holds the raw value.</summary>
    Attribute,
    /// <summary>The end of an element: either <c>&lt;/name&gt;</c> or the end of a self-closing <c>&lt;name/&gt;</c> tag.</summary>
    EndElement,
    /// <summary>Character data. The raw value may contain entity references (see <see cref="Utf8XmlReader.ValueIsEscaped"/>).</summary>
    Text,
    /// <summary>A <c>&lt;![CDATA[ ... ]]&gt;</c> section.</summary>
    CData,
    /// <summary>A <c>&lt;!-- ... --&gt;</c> comment (only reported when <see cref="XmlCommentHandling.Allow"/> is set).</summary>
    Comment,
    /// <summary>A processing instruction <c>&lt;?target data?&gt;</c> (only reported when enabled).</summary>
    ProcessingInstruction,
    /// <summary>Whitespace-only character data (only reported when whitespace is preserved).</summary>
    Whitespace,
}
