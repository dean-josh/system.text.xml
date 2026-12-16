using System.Runtime.CompilerServices;

namespace XmlNext.Text.Xml.Schema;

/// <summary>
/// Validation against XML Schema, delegated to System.Xml's validating reader fed by the DOMs' System.Xml readers
/// (<see cref="Nodes.XmlNode.CreateReader"/>): the full XSD 1.0 validator of System.Xml, without a text round trip.
/// The methods are not inlined, so applications that never validate do not load System.Private.Xml.
/// </summary>
internal static class SchemaValidation
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Validate(
        System.Xml.XmlReader source,
        System.Xml.Schema.XmlSchemaSet schemas,
        System.Xml.Schema.ValidationEventHandler? handler,
        System.Xml.Schema.XmlSchemaValidationFlags flags)
    {
        var settings = new System.Xml.XmlReaderSettings
        {
            ValidationType = System.Xml.ValidationType.Schema,
            ValidationFlags = flags,
            DtdProcessing = System.Xml.DtdProcessing.Ignore,
            XmlResolver = null,
        };
        settings.Schemas = schemas;
        if (handler is not null)
        {
            settings.ValidationEventHandler += handler;
        }

        using (source)
        using (System.Xml.XmlReader reader = System.Xml.XmlReader.Create(source, settings))
        {
            while (reader.Read())
            {
            }
        }
    }
}
