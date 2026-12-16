namespace XmlNext.Text.Xml;

/// <summary>Defines how the <see cref="Utf8XmlReader"/> handles comments. Unlike JSON, comments are legal XML, so the default is to skip them.</summary>
public enum XmlCommentHandling : byte
{
    /// <summary>Comments are read but not reported as tokens (default).</summary>
    Skip = 0,
    /// <summary>Comments are reported as <see cref="XmlTokenType.Comment"/> tokens.</summary>
    Allow = 1,
    /// <summary>Comments cause an <see cref="XmlException"/>.</summary>
    Disallow = 2,
}

/// <summary>Defines how the <see cref="Utf8XmlReader"/> handles a <c>&lt;!DOCTYPE&gt;</c> declaration.</summary>
/// <remarks>DTDs are never processed: custom entities are not expanded. This prevents entity-expansion attacks.</remarks>
public enum XmlDocumentTypeHandling : byte
{
    /// <summary>A DOCTYPE causes an <see cref="XmlException"/> (default, safest).</summary>
    Disallow = 0,
    /// <summary>The DOCTYPE is skipped.</summary>
    Skip = 1,
    /// <summary>The DOCTYPE is reported as a <see cref="XmlTokenType.DocumentType"/> token (not processed).</summary>
    Allow = 2,
}
