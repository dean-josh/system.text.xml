using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace XmlNext.Text.Xml.Security;

/// <summary>
/// The key of an XML signature: an RSA or ECDSA key (private to sign, public to verify), a certificate's key, or an HMAC
/// secret; with the signature algorithm used to sign.
/// </summary>
public sealed class XmlSignatureKey
{
    private readonly RSA? _rsa;
    private readonly ECDsa? _ecdsa;
    private readonly byte[]? _secret;

    private XmlSignatureKey(RSA? rsa, ECDsa? ecdsa, byte[]? secret, X509Certificate2? certificate, string signatureAlgorithm)
    {
        _rsa = rsa;
        _ecdsa = ecdsa;
        _secret = secret;
        Certificate = certificate;
        SignatureAlgorithm = signatureAlgorithm;
    }

    /// <summary>Gets the signature algorithm used to sign (<see cref="XmlSignatureAlgorithms"/>).</summary>
    public string SignatureAlgorithm { get; }

    /// <summary>Gets the certificate the key comes from, or null (when signing, written in the signature's KeyInfo by default).</summary>
    public X509Certificate2? Certificate { get; }

    /// <summary>An RSA key (RSA PKCS#1 v1.5, as XML-DSig's rsa-sha* algorithms).</summary>
    public static XmlSignatureKey FromRsa(RSA key, string signatureAlgorithm = XmlSignatureAlgorithms.RsaSha256) =>
        new(key ?? throw new ArgumentNullException(nameof(key)), null, null, null, Check(signatureAlgorithm, XmlSignatureAlgorithms.KeyKind.Rsa));

    /// <summary>An ECDSA key.</summary>
    public static XmlSignatureKey FromECDsa(ECDsa key, string signatureAlgorithm = XmlSignatureAlgorithms.EcdsaSha256) =>
        new(null, key ?? throw new ArgumentNullException(nameof(key)), null, null, Check(signatureAlgorithm, XmlSignatureAlgorithms.KeyKind.Ecdsa));

    /// <summary>An HMAC secret.</summary>
    public static XmlSignatureKey FromHmac(byte[] secret, string signatureAlgorithm = XmlSignatureAlgorithms.HmacSha256) =>
        new(null, null, (byte[])(secret ?? throw new ArgumentNullException(nameof(secret))).Clone(), null, Check(signatureAlgorithm, XmlSignatureAlgorithms.KeyKind.Hmac));

    /// <summary>
    /// A certificate's RSA or ECDSA key: its private key to sign (the certificate goes in the signature's KeyInfo), its
    /// public key to verify. The algorithm defaults to rsa-sha256 or ecdsa-sha256.
    /// </summary>
    public static XmlSignatureKey FromCertificate(X509Certificate2 certificate, string? signatureAlgorithm = null)
    {
        if (certificate is null)
        {
            throw new ArgumentNullException(nameof(certificate));
        }

        RSA? rsa = certificate.HasPrivateKey ? certificate.GetRSAPrivateKey() ?? certificate.GetRSAPublicKey() : certificate.GetRSAPublicKey();
        if (rsa is not null)
        {
            return new XmlSignatureKey(rsa, null, null, certificate, Check(signatureAlgorithm ?? XmlSignatureAlgorithms.RsaSha256, XmlSignatureAlgorithms.KeyKind.Rsa));
        }

        ECDsa? ecdsa = certificate.HasPrivateKey ? certificate.GetECDsaPrivateKey() ?? certificate.GetECDsaPublicKey() : certificate.GetECDsaPublicKey();
        if (ecdsa is not null)
        {
            return new XmlSignatureKey(null, ecdsa, null, certificate, Check(signatureAlgorithm ?? XmlSignatureAlgorithms.EcdsaSha256, XmlSignatureAlgorithms.KeyKind.Ecdsa));
        }

        throw new ArgumentException("The certificate has neither an RSA nor an ECDSA key.", nameof(certificate));
    }

    private static string Check(string algorithm, XmlSignatureAlgorithms.KeyKind expected)
    {
        if (!XmlSignatureAlgorithms.TryGetSignature(algorithm, out XmlSignatureAlgorithms.KeyKind kind, out _) || kind != expected)
        {
            throw new ArgumentException($"'{algorithm}' is not a supported {expected} signature algorithm.", "signatureAlgorithm");
        }

        return algorithm;
    }

    internal byte[] Sign(byte[] data, int count)
    {
        XmlSignatureAlgorithms.TryGetSignature(SignatureAlgorithm, out _, out HashAlgorithmName hash);
        if (_secret is not null)
        {
            using KeyedHashAlgorithm hmac = XmlSignatureAlgorithms.Hmac(hash, _secret);
            return hmac.ComputeHash(data, 0, count);
        }

        if (_rsa is not null)
        {
            return _rsa.SignData(data, 0, count, hash, RSASignaturePadding.Pkcs1);
        }

        return _ecdsa!.SignData(data, 0, count, hash);
    }

    /// <summary>Checks a signature made with <paramref name="algorithm"/> (whose key kind must be this key's).</summary>
    internal bool Verify(string algorithm, byte[] data, int count, byte[] signature, out string? error)
    {
        error = null;
        XmlSignatureAlgorithms.TryGetSignature(algorithm, out XmlSignatureAlgorithms.KeyKind kind, out HashAlgorithmName hash);
        XmlSignatureAlgorithms.KeyKind own = _secret is not null ? XmlSignatureAlgorithms.KeyKind.Hmac : _rsa is not null ? XmlSignatureAlgorithms.KeyKind.Rsa : XmlSignatureAlgorithms.KeyKind.Ecdsa;
        if (kind != own)
        {
            error = $"The signature algorithm '{algorithm}' needs a {kind} key; the key is {own}.";
            return false;
        }

        try
        {
            switch (own)
            {
                case XmlSignatureAlgorithms.KeyKind.Hmac:
                    using (KeyedHashAlgorithm hmac = XmlSignatureAlgorithms.Hmac(hash, _secret!))
                    {
                        return XmlSignatureAlgorithms.FixedTimeEquals(hmac.ComputeHash(data, 0, count), signature);
                    }

                case XmlSignatureAlgorithms.KeyKind.Rsa:
                    return _rsa!.VerifyData(data, 0, count, signature, hash, RSASignaturePadding.Pkcs1);
                default:
                    return _ecdsa!.VerifyData(data, 0, count, signature, hash);
            }
        }
        catch (CryptographicException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
