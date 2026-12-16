namespace XmlNext.Text.Xml;

internal static class XmlConstants
{
    // Aliases of the public XmlNamespaces constants (single source of truth).
    public const string XmlNamespace = XmlNamespaces.Xml;
    public const string XmlnsNamespace = XmlNamespaces.Xmlns;
    public const string XsiNamespace = XmlNamespaces.Xsi;
    public const string XsdNamespace = XmlNamespaces.Xsd;

    public const int DefaultMaxDepth = 64;
    public const int DefaultWriterMaxDepth = 1000;
    public const int DefaultMaxBufferSize = 64 * 1024 * 1024;
    public const int StackallocByteThreshold = 256;
    public const int StackallocCharThreshold = StackallocByteThreshold / 2;

    public const byte LessThan = (byte)'<';
    public const byte GreaterThan = (byte)'>';
    public const byte Slash = (byte)'/';
    public const byte Question = (byte)'?';
    public const byte Exclamation = (byte)'!';
    public const byte Equal = (byte)'=';
    public const byte Quote = (byte)'"';
    public const byte Apostrophe = (byte)'\'';
    public const byte Ampersand = (byte)'&';
    public const byte Semicolon = (byte)';';
    public const byte Colon = (byte)':';
    public const byte Space = (byte)' ';
    public const byte Tab = (byte)'\t';
    public const byte LineFeed = (byte)'\n';
    public const byte CarriageReturn = (byte)'\r';
    public const byte Hash = (byte)'#';
    public const byte OpenBracket = (byte)'[';
    public const byte CloseBracket = (byte)']';
    public const byte Dash = (byte)'-';

    public static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];
    public static ReadOnlySpan<byte> CommentStart => "<!--"u8;
    public static ReadOnlySpan<byte> DoubleDash => "--"u8;
    public static ReadOnlySpan<byte> CommentEnd => "-->"u8;
    public static ReadOnlySpan<byte> CDataStart => "<![CDATA["u8;
    public static ReadOnlySpan<byte> CDataEnd => "]]>"u8;
    public static ReadOnlySpan<byte> DocTypeStart => "<!DOCTYPE"u8;
    public static ReadOnlySpan<byte> PIEnd => "?>"u8;
    public static ReadOnlySpan<byte> XmlnsBytes => "xmlns"u8;
    public static ReadOnlySpan<byte> XmlBytes => "xml"u8;
    public static ReadOnlySpan<byte> TrueBytes => "true"u8;
    public static ReadOnlySpan<byte> FalseBytes => "false"u8;
    public static ReadOnlySpan<byte> NaNBytes => "NaN"u8;
    public static ReadOnlySpan<byte> PositiveInfinityBytes => "INF"u8;
    public static ReadOnlySpan<byte> NegativeInfinityBytes => "-INF"u8;
}
