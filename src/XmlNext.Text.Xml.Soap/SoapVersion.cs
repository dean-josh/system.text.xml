namespace XmlNext.Text.Xml.Soap;

/// <summary>The SOAP version of an envelope.</summary>
public enum SoapVersion
{
    /// <summary>SOAP 1.1 (<c>http://schemas.xmlsoap.org/soap/envelope/</c>).</summary>
    Soap11 = 0,

    /// <summary>SOAP 1.2 (<c>http://www.w3.org/2003/05/soap-envelope</c>).</summary>
    Soap12 = 1,
}
