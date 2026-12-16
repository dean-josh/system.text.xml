using System.Security.Cryptography;

namespace XmlNext.Text.Xml.Security;

/// <summary>The algorithm URIs of XML signatures (signature, digest and transform algorithms).</summary>
public static class XmlSignatureAlgorithms
{
    /// <summary>The XML-DSig namespace (<c>ds:</c>).</summary>
    public const string Namespace = "http://www.w3.org/2000/09/xmldsig#";

    public const string RsaSha1 = "http://www.w3.org/2000/09/xmldsig#rsa-sha1";
    public const string RsaSha256 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256";
    public const string RsaSha384 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha384";
    public const string RsaSha512 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha512";
    public const string EcdsaSha1 = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha1";
    public const string EcdsaSha256 = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256";
    public const string EcdsaSha384 = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha384";
    public const string EcdsaSha512 = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha512";
    public const string HmacSha1 = "http://www.w3.org/2000/09/xmldsig#hmac-sha1";
    public const string HmacSha256 = "http://www.w3.org/2001/04/xmldsig-more#hmac-sha256";
    public const string HmacSha384 = "http://www.w3.org/2001/04/xmldsig-more#hmac-sha384";
    public const string HmacSha512 = "http://www.w3.org/2001/04/xmldsig-more#hmac-sha512";

    public const string Sha1 = "http://www.w3.org/2000/09/xmldsig#sha1";
    public const string Sha256 = "http://www.w3.org/2001/04/xmlenc#sha256";
    public const string Sha384 = "http://www.w3.org/2001/04/xmldsig-more#sha384";
    public const string Sha512 = "http://www.w3.org/2001/04/xmlenc#sha512";

    /// <summary>The enveloped-signature transform: the signature is left out of what it signs.</summary>
    public const string EnvelopedSignatureTransform = "http://www.w3.org/2000/09/xmldsig#enveloped-signature";

    internal enum KeyKind
    {
        Rsa,
        Ecdsa,
        Hmac,
    }

    /// <summary>The key kind and hash of a signature algorithm, or false for one that is not supported.</summary>
    internal static bool TryGetSignature(string algorithm, out KeyKind kind, out HashAlgorithmName hash)
    {
        (kind, hash) = algorithm switch
        {
            RsaSha1 => (KeyKind.Rsa, HashAlgorithmName.SHA1),
            RsaSha256 => (KeyKind.Rsa, HashAlgorithmName.SHA256),
            RsaSha384 => (KeyKind.Rsa, HashAlgorithmName.SHA384),
            RsaSha512 => (KeyKind.Rsa, HashAlgorithmName.SHA512),
            EcdsaSha1 => (KeyKind.Ecdsa, HashAlgorithmName.SHA1),
            EcdsaSha256 => (KeyKind.Ecdsa, HashAlgorithmName.SHA256),
            EcdsaSha384 => (KeyKind.Ecdsa, HashAlgorithmName.SHA384),
            EcdsaSha512 => (KeyKind.Ecdsa, HashAlgorithmName.SHA512),
            HmacSha1 => (KeyKind.Hmac, HashAlgorithmName.SHA1),
            HmacSha256 => (KeyKind.Hmac, HashAlgorithmName.SHA256),
            HmacSha384 => (KeyKind.Hmac, HashAlgorithmName.SHA384),
            HmacSha512 => (KeyKind.Hmac, HashAlgorithmName.SHA512),
            _ => (KeyKind.Rsa, default),
        };

        return hash.Name is not null;
    }

    /// <summary>The hash of a digest algorithm, or false for one that is not supported.</summary>
    internal static bool TryGetDigest(string algorithm, out HashAlgorithmName hash)
    {
        hash = algorithm switch
        {
            Sha1 => HashAlgorithmName.SHA1,
            Sha256 => HashAlgorithmName.SHA256,
            Sha384 => HashAlgorithmName.SHA384,
            Sha512 => HashAlgorithmName.SHA512,
            _ => default,
        };

        return hash.Name is not null;
    }

    internal static string DigestOf(HashAlgorithmName hash) =>
        hash == HashAlgorithmName.SHA1 ? Sha1 : hash == HashAlgorithmName.SHA384 ? Sha384 : hash == HashAlgorithmName.SHA512 ? Sha512 : Sha256;

    internal static byte[] Hash(HashAlgorithmName hash, byte[] data, int count)
    {
        using HashAlgorithm algorithm = hash == HashAlgorithmName.SHA1 ? SHA1.Create()
            : hash == HashAlgorithmName.SHA384 ? SHA384.Create()
            : hash == HashAlgorithmName.SHA512 ? SHA512.Create()
            : SHA256.Create();
        return algorithm.ComputeHash(data, 0, count);
    }

    internal static KeyedHashAlgorithm Hmac(HashAlgorithmName hash, byte[] key) =>
        hash == HashAlgorithmName.SHA1 ? new HMACSHA1(key)
        : hash == HashAlgorithmName.SHA384 ? new HMACSHA384(key)
        : hash == HashAlgorithmName.SHA512 ? new HMACSHA512(key)
        : new HMACSHA256(key);

    /// <summary>Compares two byte arrays in time that does not depend on where they differ.</summary>
    internal static bool FixedTimeEquals(byte[] left, byte[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        int difference = 0;
        for (int i = 0; i < left.Length; i++)
        {
            difference |= left[i] ^ right[i];
        }

        return difference == 0;
    }
}
