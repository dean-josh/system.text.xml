using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Security;

/// <summary>
/// The <c>wsu:Timestamp</c> of a Security header: when the message was created and when it expires. Written and read by
/// <see cref="WsTimestampConverter"/>.
/// </summary>
[XmlRoot("wsu:Timestamp", Namespace = WsSecurityNamespaces.Wsu)]
[XmlConverter(typeof(WsTimestampConverter))]
public sealed class WsTimestamp
{
    /// <summary>Creates a timestamp created now (UTC), without expiry.</summary>
    public WsTimestamp()
    {
        Created = DateTime.UtcNow;
    }

    /// <summary>Creates a timestamp created now (UTC) that expires after <paramref name="lifetime"/>.</summary>
    public WsTimestamp(TimeSpan lifetime)
        : this()
    {
        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "The lifetime must be positive.");
        }

        Expires = Created + lifetime;
    }

    /// <summary>Gets or sets the creation time (written as UTC).</summary>
    public DateTime Created { get; set; }

    /// <summary>Gets or sets the expiry time (written as UTC), or null for none.</summary>
    public DateTime? Expires { get; set; }

    /// <summary>Gets or sets the <c>wsu:Id</c> (for references, e.g. from a signature), or null.</summary>
    public string? Id { get; set; }

    /// <summary>Writes the content of the <c>Timestamp</c> element (its start tag is open).</summary>
    internal void WriteContent(Utf8XmlWriter writer)
    {
        if (!string.IsNullOrEmpty(Id))
        {
            writer.WriteAttributeString("wsu:Id", Id);
        }

        writer.WriteStartElement("wsu", "Created", WsSecurityNamespaces.Wsu);
        writer.WriteStringValue(WsTime.Format(Created));
        writer.WriteEndElement();

        if (Expires is { } expires)
        {
            writer.WriteStartElement("wsu", "Expires", WsSecurityNamespaces.Wsu);
            writer.WriteStringValue(WsTime.Format(expires));
            writer.WriteEndElement();
        }
    }

    internal static WsTimestamp Parse(XmlElementNode element)
    {
        XmlElementNode created = element.Element("Created", WsSecurityNamespaces.Wsu)
            ?? throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The Timestamp has no Created element.");
        var timestamp = new WsTimestamp
        {
            Created = WsTime.Parse(created.Text, "Created"),
            Id = WsXml.GetAttribute(element, "Id", WsSecurityNamespaces.Wsu),
        };

        if (element.Element("Expires", WsSecurityNamespaces.Wsu) is { } expires)
        {
            timestamp.Expires = WsTime.Parse(expires.Text, "Expires");
        }

        return timestamp;
    }
}
