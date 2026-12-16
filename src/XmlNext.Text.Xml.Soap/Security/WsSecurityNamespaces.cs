using XmlNext.Text.Xml.Soap;

namespace XmlNext.Text.Xml.Soap.Security;

/// <summary>Namespace and URI constants of OASIS Web Services Security 1.0, as strings and as UTF-8 bytes.</summary>
public static class WsSecurityNamespaces
{
    /// <summary>The <c>wsse</c> namespace (Security, UsernameToken, ...).</summary>
    public const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    /// <summary>The <c>wsu</c> namespace (Timestamp, Created, Expires, Id).</summary>
    public const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

    /// <summary>The <c>Type</c> of a plain-text password (UsernameToken Profile 1.0).</summary>
    public const string PasswordText = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordText";

    /// <summary>The <c>Type</c> of a password digest (UsernameToken Profile 1.0).</summary>
    public const string PasswordDigest = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordDigest";

    /// <summary>The <c>EncodingType</c> of a base64 nonce (SOAP Message Security 1.0).</summary>
    public const string Base64Binary = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary";

    /// <summary>UTF-8 bytes of <see cref="Wsse"/>.</summary>
    public static ReadOnlySpan<byte> WsseUtf8 => "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd"u8;

    /// <summary>UTF-8 bytes of <see cref="Wsu"/>.</summary>
    public static ReadOnlySpan<byte> WsuUtf8 => "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd"u8;
}

/// <summary>The fault codes of SOAP Message Security 1.0 (in the <c>wsse</c> namespace).</summary>
public static class WsSecurityFaultCodes
{
    /// <summary>An unsupported token was provided.</summary>
    public static SoapFaultCode UnsupportedSecurityToken { get; } = new SoapFaultCode("UnsupportedSecurityToken", WsSecurityNamespaces.Wsse);

    /// <summary>An error was discovered processing the Security header.</summary>
    public static SoapFaultCode InvalidSecurity { get; } = new SoapFaultCode("InvalidSecurity", WsSecurityNamespaces.Wsse);

    /// <summary>An invalid security token was provided.</summary>
    public static SoapFaultCode InvalidSecurityToken { get; } = new SoapFaultCode("InvalidSecurityToken", WsSecurityNamespaces.Wsse);

    /// <summary>The security token could not be authenticated or authorized.</summary>
    public static SoapFaultCode FailedAuthentication { get; } = new SoapFaultCode("FailedAuthentication", WsSecurityNamespaces.Wsse);

    /// <summary>The signature or decryption was invalid.</summary>
    public static SoapFaultCode FailedCheck { get; } = new SoapFaultCode("FailedCheck", WsSecurityNamespaces.Wsse);

    /// <summary>The message has expired.</summary>
    public static SoapFaultCode MessageExpired { get; } = new SoapFaultCode("MessageExpired", WsSecurityNamespaces.Wsse);
}
