using System.Collections.Generic;
using System.Threading;

namespace XmlNext.Text.Xml;

/// <summary>
/// Collects binary values written while an MTOM message is produced (XOP, <c>http://www.w3.org/2004/08/xop/include</c>):
/// while one is <see cref="Current"/>, <see cref="Utf8XmlWriter.WriteBase64StringValue"/> writes values of at least
/// <see cref="Threshold"/> bytes as <c>xop:Include</c> elements that refer to a part kept here, instead of base64 text.
/// It flows with the asynchronous call that set it (an <see cref="AsyncLocal{T}"/>), so only that message is affected.
/// </summary>
internal sealed class XopSink(int threshold)
{
    private static readonly AsyncLocal<XopSink?> s_current = new();

    private readonly string _suffix = Guid.NewGuid().ToString("N") + "@system.text.xml";

    public static XopSink? Current
    {
        get => s_current.Value;
        set => s_current.Value = value;
    }

    public int Threshold => threshold;

    /// <summary>The parts, in the order they were written: the Content-ID (without angle brackets) and the bytes.</summary>
    public List<(string ContentId, byte[] Data)> Parts { get; } = new();

    /// <summary>Keeps the bytes as a part and returns the <c>xop:Include</c> element that refers to it.</summary>
    public byte[] Add(ReadOnlySpan<byte> bytes)
    {
        string id = $"part{Parts.Count + 1}.{_suffix}";
        Parts.Add((id, bytes.ToArray()));
        return Encoding.UTF8.GetBytes($"<xop:Include xmlns:xop=\"http://www.w3.org/2004/08/xop/include\" href=\"cid:{Uri.EscapeDataString(id)}\"/>");
    }
}
