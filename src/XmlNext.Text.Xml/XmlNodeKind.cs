namespace XmlNext.Text.Xml;

/// <summary>Specifies the kind of an XML node in the DOM types. Counterpart of <c>JsonValueKind</c>.</summary>
public enum XmlNodeKind : byte
{
    Undefined = 0,
    Element,
    Attribute,
    Text,
    CData,
    Comment,
    ProcessingInstruction,
    /// <summary>The document itself (<see cref="Nodes.XmlDocumentNode"/>).</summary>
    Document,
    /// <summary>The <c>&lt;?xml version="1.0" ...?&gt;</c> declaration.</summary>
    XmlDeclaration,
    /// <summary>A <c>&lt;!DOCTYPE ...&gt;</c> declaration (never processed).</summary>
    DocumentType,
}
