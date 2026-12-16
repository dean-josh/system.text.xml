namespace XmlNext.Text.Xml;

/// <summary>
/// Presets for <see cref="XmlSerializerOptions"/>. Counterpart of <c>JsonSerializerDefaults</c>, with XML presets: there
/// is no Web preset, because its settings (camel-case names, case-insensitive matching, numbers read from strings) have
/// no XML meaning (names are case-sensitive, and every value is text).
/// </summary>
public enum XmlSerializerDefaults
{
    /// <summary>
    /// The default settings: System.Text.Json's conventions (optional values are nullable types and nulls are omitted,
    /// fields are not members, compact output) with XmlSerializer's mapping. Types that carry System.Xml.Serialization
    /// attributes follow XmlSerializer's rules (see <see cref="XmlSerializerOptions.SystemXmlRules"/>).
    /// </summary>
    General = 0,

    /// <summary>
    /// Strict reading, as <c>JsonSerializerOptions.Strict</c>: <see cref="XmlSerializerOptions.UnmappedMemberHandling"/> is
    /// <see cref="Serialization.XmlUnmappedMemberHandling.Disallow"/>, <see cref="XmlSerializerOptions.AllowDuplicateElements"/>
    /// is false, and <see cref="XmlSerializerOptions.RespectNullableAnnotations"/>,
    /// <see cref="XmlSerializerOptions.RespectRequiredConstructorParameters"/> and
    /// <see cref="XmlSerializerOptions.ValidateDataTypes"/> are true.
    /// </summary>
    Strict = 1,

    /// <summary>
    /// The output and member rules of System.Xml's <c>XmlSerializer</c>, for applications that must produce the same
    /// documents: <see cref="XmlSerializerOptions.SystemXmlRules"/> (public fields, <c>Nullable&lt;T&gt;</c> written as
    /// <c>xsi:nil</c>, <c>char</c> as a number, <c>XSpecified</c>, ...), an XML declaration, indentation by two spaces,
    /// and <c>xmlns:xsi</c> / <c>xmlns:xsd</c> declared on the root element.
    /// </summary>
    SystemXml = 2,
}
