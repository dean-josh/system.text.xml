namespace XmlNext.Text.Xml.Tools;

/// <summary>The .NET type of the XML Schema integer types without a fixed size (<c>xs:integer</c>, <c>xs:positiveInteger</c>, ...).</summary>
public enum XmlIntegerMapping
{
    /// <summary><see cref="long"/> (values outside its range fail to read).</summary>
    Int64,

    /// <summary><see cref="decimal"/> (29 digits).</summary>
    Decimal,

    /// <summary><see cref="System.Numerics.BigInteger"/> (any value).</summary>
    BigInteger,

    /// <summary><see cref="string"/> (as xsd.exe; the text is kept as written).</summary>
    String,
}

/// <summary>The .NET type of repeated elements (dotnet-svcutil's <c>--collectionType</c>).</summary>
public enum XmlCollectionType
{
    /// <summary><see cref="List{T}"/> (the default).</summary>
    List,

    /// <summary>Arrays (<c>T[]</c>, as xsd.exe and dotnet-svcutil).</summary>
    Array,

    /// <summary><see cref="System.Collections.ObjectModel.Collection{T}"/>.</summary>
    Collection,

    /// <summary><see cref="System.Collections.ObjectModel.ObservableCollection{T}"/> (for data binding).</summary>
    ObservableCollection,
}

/// <summary>Options of <see cref="XmlCodeGenerator"/>.</summary>
public sealed class XmlCodeGeneratorOptions
{
    /// <summary>Gets or sets the C# namespace of the generated types (those <see cref="NamespaceMappings"/> does not place elsewhere).</summary>
    public string Namespace { get; set; } = "Generated";

    /// <summary>
    /// Gets the C# namespace of the types of each XML namespace (dotnet-svcutil's <c>--namespace</c> pairs): the key is the
    /// XML namespace (<c>""</c> for none, <c>"*"</c> for every other one), the value the C# namespace. Types of unmapped
    /// namespaces, service contracts, the context and the clients are in <see cref="Namespace"/>. Type names stay unique
    /// across namespaces, and every generated file imports every generated namespace.
    /// </summary>
    public IDictionary<string, string> NamespaceMappings { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets the assemblies whose XML types are used instead of generating them (dotnet-svcutil's <c>--reference</c>):
    /// public classes and enums with <c>[XmlType(name, Namespace = ...)]</c> (XmlNext.Text.Xml's or System.Xml's attributes)
    /// whose XML name and namespace match a schema type. The assemblies are read as metadata only; the assemblies next to
    /// them are their dependencies. Not used with <see cref="DataContract"/> types.
    /// </summary>
    public IList<string> References { get; } = new List<string>();

    /// <summary>
    /// Gets or sets the .NET type of repeated elements (null: <see cref="List{T}"/>, and arrays where <see cref="Wcf"/>
    /// needs them).
    /// </summary>
    public XmlCollectionType? CollectionType { get; set; }

    /// <summary>
    /// Gets or sets the name of the generated <c>XmlSerializerContext</c> (source generation, Native AOT), or null for
    /// none. The default is the last part of <see cref="Namespace"/> followed by <c>XmlContext</c>.
    /// </summary>
    public string? ContextName { get; set; } = string.Empty;

    /// <summary>Gets or sets whether a context is generated at all.</summary>
    public bool GenerateContext { get; set; } = true;

    /// <summary>
    /// Gets or sets whether a client class is generated for each service contract of a WSDL document (default: true):
    /// <c>{Name}Client</c>, a <c>XmlNext.Text.Xml.Soap.Http.SoapClient</c> that implements the contract over an
    /// <c>HttpClient</c>, with the binding's SOAP version, WS-Addressing and address as its defaults. The code then needs
    /// the XmlNext.Text.Xml.Soap.Http package. Clients are always regenerated (they are not updated in place), and need the
    /// context (<see cref="GenerateContext"/>).
    /// </summary>
    public bool GenerateClients { get; set; } = true;

    /// <summary>
    /// Gets or sets whether a service base is generated for each service contract of a WSDL document (default: false):
    /// <c>{Name}ServiceBase</c>, an abstract class that implements the contract and <c>ISoapService</c> (the operations are
    /// dispatched without reflection), and a <c>Map{Name}Service&lt;TService&gt;</c> extension that maps a SOAP endpoint for
    /// it. The code then needs the XmlNext.Text.Xml.Soap.AspNetCore package (ASP.NET Core). Like clients, service bases are
    /// always regenerated and need the context.
    /// </summary>
    public bool GenerateServiceBases { get; set; }

    /// <summary>Gets or sets whether the types are <c>internal</c> rather than <c>public</c>.</summary>
    public bool Internal { get; set; }

    /// <summary>Gets or sets the .NET type of the unbounded integer types.</summary>
    public XmlIntegerMapping IntegerType { get; set; } = XmlIntegerMapping.Int64;

    /// <summary>Gets or sets whether <c>xs:date</c> is <see cref="DateOnly"/> (true) or <see cref="DateTime"/>.</summary>
    public bool UseDateOnly { get; set; } = true;

    /// <summary>Gets or sets whether <c>xs:dateTime</c> is <see cref="DateTimeOffset"/> (true) or <see cref="DateTime"/>.</summary>
    public bool UseDateTimeOffset { get; set; }

    /// <summary>
    /// Gets or sets whether the code is also usable with WCF and System.Xml's XmlSerializer, as dotnet-svcutil's: System.Xml.Serialization
    /// attributes on the types, System.ServiceModel attributes on the contracts, and shapes XmlSerializer supports
    /// (<c>XSpecified</c> members for optional value types, <see cref="DateTime"/> for <c>xs:date</c>, arrays for choices
    /// with an identifier and for list attributes, <c>System.Xml.XmlElement</c> for <c>xs:any</c>). XmlNext.Text.Xml reads
    /// those attributes and shapes too.
    /// </summary>
    public bool Wcf { get; set; }

    /// <summary>
    /// Gets or sets whether the types are data contracts (<c>[DataContract]</c> / <c>[DataMember]</c>, DataContractSerializer's
    /// rules) when the schemas allow it, as dotnet-svcutil generates them: the schemas are mapped by .NET's
    /// <c>XsdDataContractImporter</c>. Schemas that are not data contracts (attributes, choices, optional elements out of
    /// order...) give XmlSerializer-style types, with a warning. Collections are <c>List&lt;T&gt;</c> and
    /// <c>Dictionary&lt;TKey, TValue&gt;</c>. The code works with WCF's DataContractSerializer too, whatever <see cref="Wcf"/> is.
    /// </summary>
    public bool DataContract { get; set; }

    /// <summary>
    /// Gets or sets whether an update first takes over the data types of xsd.exe and dotnet-svcutil code in the output (once,
    /// on existing code): they become dotnet-xmlgen's, keep their names, members and .NET types, and their style is
    /// normalized (auto-properties, short attribute names); service contracts and clients stay as they are. Implies
    /// <see cref="Wcf"/>.
    /// </summary>
    public bool AdoptExistingCode { get; set; }

    /// <summary>
    /// Gets or sets whether the code is marked <c>&lt;auto-generated&gt;</c> (not meant to be edited, such as MSBuild's files
    /// in obj). Otherwise the header says that regenerating updates the file in place.
    /// </summary>
    public bool AutoGenerated { get; set; }

    /// <summary>Gets or sets the tool name and version written in the generated code's header and <c>[GeneratedCode]</c>.</summary>
    public string ToolVersion { get; set; } = "0.1.0";

    internal string ResolveContextName()
    {
        if (!string.IsNullOrEmpty(ContextName))
        {
            return ContextName!;
        }

        string last = Namespace.Substring(Namespace.LastIndexOf('.') + 1);
        return Naming.ToIdentifier(last) + "XmlContext";
    }

    /// <summary>The C# namespace of the types of an XML namespace, or null for <see cref="Namespace"/>.</summary>
    internal string? CSharpNamespaceFor(string? xmlNamespace)
    {
        string? mapped = NamespaceMappings.TryGetValue(xmlNamespace ?? string.Empty, out string? exact) ? exact
            : NamespaceMappings.TryGetValue("*", out string? all) ? all
            : null;
        return mapped is null || mapped == Namespace ? null : mapped;
    }

    /// <summary>
    /// The C# namespaces of the generated code when there are several (each file imports them all), set by the generation;
    /// empty when everything is in <see cref="Namespace"/>.
    /// </summary>
    internal IReadOnlyList<string> ActiveNamespaces { get; set; } = [];

    /// <summary>The collection type of repeated <paramref name="item"/> values.</summary>
    internal string Collection(string item, bool arrayByDefault = false) => CollectionType switch
    {
        XmlCollectionType.Array => item + "[]",
        XmlCollectionType.Collection => $"Collection<{item}>",
        XmlCollectionType.ObservableCollection => $"ObservableCollection<{item}>",
        XmlCollectionType.List => $"List<{item}>",
        _ => arrayByDefault ? item + "[]" : $"List<{item}>",
    };

    /// <summary>Whether the code needs <c>System.Collections.ObjectModel</c>.</summary>
    internal bool UsesObjectModel => CollectionType is XmlCollectionType.Collection or XmlCollectionType.ObservableCollection;
}
