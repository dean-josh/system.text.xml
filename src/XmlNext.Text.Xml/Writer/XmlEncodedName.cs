namespace XmlNext.Text.Xml;

/// <summary>
/// Provides a way to transform an XML element or attribute name into its validated UTF-8 form, so it can be
/// cached and written repeatedly without re-validation or transcoding. Counterpart of <c>JsonEncodedText</c>
/// (XML names never need escaping, only validation, hence the different name).
/// </summary>
public readonly struct XmlEncodedName : IEquatable<XmlEncodedName>
{
    private readonly byte[]? _utf8Value;
    private readonly string? _value;
    private readonly bool _hasPrefix;

    private XmlEncodedName(byte[] utf8Value, string value)
    {
        _utf8Value = utf8Value;
        _value = value;
        _hasPrefix = Array.IndexOf(utf8Value, (byte)':') >= 0;
    }

    /// <summary>Whether the name is qualified (<c>prefix:local</c>).</summary>
    internal bool HasPrefix => _hasPrefix;

    /// <summary>Gets the UTF-8 encoded name.</summary>
    public ReadOnlySpan<byte> EncodedUtf8Bytes => _utf8Value;

    /// <summary>Gets the name as a string.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>Validates <paramref name="name"/> as an XML qualified name and encodes it as UTF-8.</summary>
    /// <exception cref="ArgumentException">The name is not a valid XML name.</exception>
    public static XmlEncodedName Create(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        byte[] utf8 = Utf8Util.GetBytes(name);
        if (!XmlCharacters.IsValidQualifiedName(utf8))
        {
            throw new ArgumentException($"'{name}' is not a valid XML name.", nameof(name));
        }

        return new XmlEncodedName(utf8, name);
    }

    /// <summary>Validates a UTF-8 encoded XML qualified name.</summary>
    public static XmlEncodedName Create(ReadOnlySpan<byte> utf8Name)
    {
        if (!XmlCharacters.IsValidQualifiedName(utf8Name))
        {
            throw new ArgumentException("The value is not a valid XML name.", nameof(utf8Name));
        }

        byte[] bytes = utf8Name.ToArray();
        return new XmlEncodedName(bytes, Utf8Util.GetString(bytes));
    }

    internal bool IsDefault => _utf8Value is null;

    public bool Equals(XmlEncodedName other) => string.Equals(_value, other._value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is XmlEncodedName other && Equals(other);

    public override int GetHashCode() => _value is null ? 0 : _value.GetHashCode();

    public override string ToString() => Value;
}
