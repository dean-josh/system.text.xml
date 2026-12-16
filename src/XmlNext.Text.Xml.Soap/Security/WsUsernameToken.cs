using System.Security.Cryptography;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Security;

/// <summary>How the password of a <see cref="WsUsernameToken"/> is sent.</summary>
public enum WsPasswordType
{
    /// <summary>The password itself (<c>#PasswordText</c>); use it only over a secure transport (HTTPS).</summary>
    Text = 0,

    /// <summary><c>Base64(SHA-1(nonce + created + password))</c> (<c>#PasswordDigest</c>); the password is not sent.</summary>
    Digest = 1,
}

/// <summary>
/// A <c>wsse:UsernameToken</c> (UsernameToken Profile 1.0): user name, password (text or digest), nonce and creation time.
/// </summary>
/// <remarks>
/// When writing, a missing <see cref="Nonce"/> is generated (16 random bytes) and a missing <see cref="Created"/> is the
/// current time, unless <see cref="IncludeNonce"/> / <see cref="IncludeCreated"/> are off; a digest always includes both.
/// When a token is read, <see cref="Password"/> holds the value that was sent (the digest for <see cref="WsPasswordType.Digest"/>),
/// so check it with <see cref="VerifyPassword"/>. Written and read by <see cref="WsUsernameTokenConverter"/>.
/// </remarks>
[XmlRoot("wsse:UsernameToken", Namespace = WsSecurityNamespaces.Wsse)]
[XmlConverter(typeof(WsUsernameTokenConverter))]
public sealed class WsUsernameToken
{
    // When a token was read: the Created text exactly as sent (the digest covers it), and whether Password is a digest.
    private string? _createdText;
    private bool _passwordIsDigest;

    /// <summary>Creates a token.</summary>
    public WsUsernameToken(string username, string? password, WsPasswordType passwordType = WsPasswordType.Text)
    {
        Username = username ?? throw new ArgumentNullException(nameof(username));
        Password = password;
        PasswordType = passwordType;
    }

    /// <summary>Gets or sets the user name.</summary>
    public string Username { get; set; }

    /// <summary>Gets or sets the password (when read: the value sent, i.e. the digest for <see cref="WsPasswordType.Digest"/>); null sends no password.</summary>
    public string? Password
    {
        get;
        set
        {
            field = value;
            _passwordIsDigest = false;
        }
    }

    /// <summary>Gets or sets how the password is sent.</summary>
    public WsPasswordType PasswordType
    {
        get;
        set
        {
            field = value;
            _passwordIsDigest = false;
        }
    }

    /// <summary>Gets or sets the nonce; null generates 16 random bytes when writing.</summary>
    public byte[]? Nonce { get; set; }

    /// <summary>Gets or sets the creation time (written as UTC); null writes the current time.</summary>
    public DateTime? Created
    {
        get;
        set
        {
            field = value;
            _createdText = null;
        }
    }

    /// <summary>Gets or sets whether a nonce is written with a text password (always written with a digest). Default true.</summary>
    public bool IncludeNonce { get; set; } = true;

    /// <summary>Gets or sets whether <c>wsu:Created</c> is written with a text password (always written with a digest). Default true.</summary>
    public bool IncludeCreated { get; set; } = true;

    /// <summary>Gets or sets the <c>wsu:Id</c>, or null.</summary>
    public string? Id { get; set; }

    /// <summary>
    /// Checks <paramref name="password"/> against the token: equal to the text password, or producing the same digest from the
    /// token's nonce and creation time. The comparison does not stop at the first difference.
    /// </summary>
    public bool VerifyPassword(string password)
    {
        if (password is null)
        {
            throw new ArgumentNullException(nameof(password));
        }

        if (Password is null)
        {
            return false;
        }

        if (PasswordType == WsPasswordType.Text)
        {
            return WsXml.FixedTimeEquals(Password, password);
        }

        if (Nonce is null || (_createdText is null && Created is null))
        {
            return false; // a digest cannot be checked without both
        }

        string expected = ComputeDigest(Nonce, _createdText ?? WsTime.Format(Created!.Value), password);
        return WsXml.FixedTimeEquals(Password, expected);
    }

    /// <summary>Computes <c>Base64(SHA-1(nonce + created + password))</c>, with <paramref name="created"/> exactly as written.</summary>
    public static string ComputeDigest(byte[] nonce, string created, string password)
    {
        if (nonce is null)
        {
            throw new ArgumentNullException(nameof(nonce));
        }

        if (created is null)
        {
            throw new ArgumentNullException(nameof(created));
        }

        if (password is null)
        {
            throw new ArgumentNullException(nameof(password));
        }

        byte[] createdBytes = Encoding.UTF8.GetBytes(created);
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        byte[] input = new byte[nonce.Length + createdBytes.Length + passwordBytes.Length];
        Buffer.BlockCopy(nonce, 0, input, 0, nonce.Length);
        Buffer.BlockCopy(createdBytes, 0, input, nonce.Length, createdBytes.Length);
        Buffer.BlockCopy(passwordBytes, 0, input, nonce.Length + createdBytes.Length, passwordBytes.Length);

        using SHA1 sha1 = SHA1.Create();
        return Convert.ToBase64String(sha1.ComputeHash(input));
    }

    /// <summary>Writes the content of the <c>UsernameToken</c> element (its start tag is open).</summary>
    internal void WriteContent(Utf8XmlWriter writer)
    {
        bool digest = PasswordType == WsPasswordType.Digest;
        byte[]? nonce = digest || IncludeNonce ? Nonce ?? CreateNonce() : null;

        // A token that was read is written back as it was: the same Created text, and its digest as is.
        string? created = _createdText ?? (digest || IncludeCreated ? WsTime.Format(Created ?? DateTime.UtcNow) : null);

        if (!string.IsNullOrEmpty(Id))
        {
            writer.WriteAttributeString("wsu:Id", Id);
        }

        writer.WriteStartElement("wsse", "Username", WsSecurityNamespaces.Wsse);
        writer.WriteStringValue(Username);
        writer.WriteEndElement();

        if (Password is not null)
        {
            writer.WriteStartElement("wsse", "Password", WsSecurityNamespaces.Wsse);
            writer.WriteAttributeString("Type", digest ? WsSecurityNamespaces.PasswordDigest : WsSecurityNamespaces.PasswordText);
            writer.WriteStringValue(digest && !_passwordIsDigest ? ComputeDigest(nonce!, created!, Password) : Password);
            writer.WriteEndElement();
        }

        if (nonce is not null)
        {
            writer.WriteStartElement("wsse", "Nonce", WsSecurityNamespaces.Wsse);
            writer.WriteAttributeString("EncodingType", WsSecurityNamespaces.Base64Binary);
            writer.WriteStringValue(Convert.ToBase64String(nonce));
            writer.WriteEndElement();
        }

        if (created is not null)
        {
            writer.WriteStartElement("wsu", "Created", WsSecurityNamespaces.Wsu);
            writer.WriteStringValue(created);
            writer.WriteEndElement();
        }
    }

    internal static WsUsernameToken Parse(XmlElementNode element)
    {
        XmlElementNode username = element.Element("Username", WsSecurityNamespaces.Wsse)
            ?? throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurityToken, "The UsernameToken has no Username element.");
        var token = new WsUsernameToken(username.Text.Trim(), password: null)
        {
            Id = WsXml.GetAttribute(element, "Id", WsSecurityNamespaces.Wsu),
        };

        if (element.Element("Password", WsSecurityNamespaces.Wsse) is { } password)
        {
            // Type is unqualified in the profile; a wsse:Type written by some implementations is accepted too.
            string type = WsXml.GetAttribute(password, "Type", string.Empty)
                ?? WsXml.GetAttribute(password, "Type", WsSecurityNamespaces.Wsse)
                ?? WsSecurityNamespaces.PasswordText;
            token.PasswordType = type switch
            {
                WsSecurityNamespaces.PasswordText => WsPasswordType.Text,
                WsSecurityNamespaces.PasswordDigest => WsPasswordType.Digest,
                _ => throw new WsSecurityException(WsSecurityFaultCodes.UnsupportedSecurityToken, $"The password type '{type}' is not supported."),
            };
            token.Password = token.PasswordType == WsPasswordType.Digest ? password.Text.Trim() : password.Text;
            token._passwordIsDigest = token.PasswordType == WsPasswordType.Digest;
        }

        if (element.Element("Nonce", WsSecurityNamespaces.Wsse) is { } nonce)
        {
            try
            {
                token.Nonce = Convert.FromBase64String(nonce.Text.Trim());
            }
            catch (FormatException ex)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurityToken, "The Nonce is not valid base64.", ex);
            }
        }

        if (element.Element("Created", WsSecurityNamespaces.Wsu) is { } created)
        {
            string text = created.Text.Trim();
            token.Created = WsTime.Parse(text, "Created");
            token._createdText = text; // after Created, whose setter clears it
        }

        return token;
    }

    private static byte[] CreateNonce()
    {
        byte[] nonce = new byte[16];
        using RandomNumberGenerator random = RandomNumberGenerator.Create();
        random.GetBytes(nonce);
        return nonce;
    }
}
