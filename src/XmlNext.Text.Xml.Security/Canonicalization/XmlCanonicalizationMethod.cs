namespace XmlNext.Text.Xml.Security;

/// <summary>A W3C canonicalization algorithm.</summary>
public enum XmlCanonicalizationMethod
{
    /// <summary>Canonical XML 1.0 (<c>http://www.w3.org/TR/2001/REC-xml-c14n-20010315</c>), without comments.</summary>
    Canonical10,

    /// <summary>Canonical XML 1.0 with comments (<c>...REC-xml-c14n-20010315#WithComments</c>).</summary>
    Canonical10WithComments,

    /// <summary>Canonical XML 1.1 (<c>http://www.w3.org/2006/12/xml-c14n11</c>), without comments.</summary>
    Canonical11,

    /// <summary>Canonical XML 1.1 with comments (<c>http://www.w3.org/2006/12/xml-c14n11#WithComments</c>).</summary>
    Canonical11WithComments,

    /// <summary>Exclusive XML Canonicalization 1.0 (<c>http://www.w3.org/2001/10/xml-exc-c14n#</c>), without comments.</summary>
    Exclusive10,

    /// <summary>Exclusive XML Canonicalization 1.0 with comments (<c>http://www.w3.org/2001/10/xml-exc-c14n#WithComments</c>).</summary>
    Exclusive10WithComments,
}
