# XmlNext.Text.Xml

A UTF-8 XML library for .NET designed the same way as **System.Text.Json**: a forward-only `ref struct` reader, a low-allocation writer, a pooled read-only DOM, a mutable DOM, and a contract-based serializer with converters, options and attributes.

Targets **netstandard2.0**, **net10.0** and **net11.0** (the ASP.NET Core and HTTP packages net10.0 and net11.0). Open `XmlNext.Text.Xml.slnx` in Visual Studio 2026 (or run `dotnet build` / `dotnet test`, which runs the tests on both .NET 10 and .NET 11). The code uses the latest C# (`LangVersion` `latest`, C# 15 with the .NET 11 SDK) on every target, so the .NET 11 SDK is required to build, and the .NET 10 runtime to run the net10.0 tests.

On nuget.org the packages are `XmlNext.Text.Xml`, `XmlNext.Text.Xml.Soap`, ... and the tool `XmlNext.dotnet-xmlgen` (see [Packages and CI](#packages-and-ci)): `dotnet add package XmlNext.Text.Xml`.

## How it maps to System.Text.Json

| System.Text.Json | XmlNext.Text.Xml | Notes |
|---|---|---|
| `Utf8JsonReader` | `Utf8XmlReader` | `ref struct`, UTF-8, resumable with `isFinalBlock`/`XmlReaderState` |
| `Utf8JsonWriter` | `Utf8XmlWriter` | `IBufferWriter<byte>` or `Stream`, validation, indentation |
| `JsonTokenType` | `XmlTokenType` | `StartElement`, `Attribute`, `Text`, `CData`, `EndElement`, ... |
| `JsonReaderOptions` / `JsonWriterOptions` | `XmlReaderOptions` / `XmlWriterOptions` | |
| `JsonEncodedText` | `XmlEncodedName` | XML names need validation, not escaping |
| `JsonDocument` / `JsonElement` / `JsonProperty` | `XmlDocument` / `XmlElement` / `XmlAttribute` | Pooled, read-only, rows over the original bytes; keeps the declaration, DOCTYPE, comments and PIs |
| `JsonNode` / `JsonObject` / `JsonValue` | `XmlNode` / `XmlDocumentNode` / `XmlElementNode` / `XmlTextNode` | Mutable DOM (`XmlNext.Text.Xml.Nodes`); `XmlDocumentNode` replaces `System.Xml.XmlDocument` |
| `JsonSerializer` | `XmlSerializer` | Same overload set (string, bytes, Stream, async, reader/writer, DOM) |
| `JsonSerializerOptions` | `XmlSerializerOptions` | Becomes read-only after first use; caches contracts |
| `JsonConverter<T>` / `JsonConverterFactory` | `XmlConverter<T>` / `XmlConverterFactory` | See the converter contract below |
| `JsonTypeInfo` / `JsonPropertyInfo` / `DefaultJsonTypeInfoResolver` | `XmlTypeInfo` / `XmlPropertyInfo` / `DefaultXmlTypeInfoResolver` | Contract customization via `Modifiers`; compose resolvers with `XmlTypeInfoResolver.Combine`, `WithAddedModifier` or `options.TypeInfoResolverChain` |
| `JsonNamingPolicy` | `XmlNamingPolicy` | CamelCase, PascalCase, snake/kebab |
| `[JsonPropertyName]` / `[JsonIgnore]` | `[XmlElement]`, `[XmlAttribute]`, `[XmlArray]` / `[XmlIgnore]` | Attribute set mirrors **System.Xml.Serialization** (see below) |
| `[JsonPolymorphic]` / `[JsonDerivedType]` | `[XmlInclude]` | Written as `xsi:type`, like XmlSerializer |
| `[JsonInclude]`, `[JsonRequired]`, `[JsonConstructor]`, `[JsonConverter]` | `[XmlIncludeMember]`, `[XmlRequired]`, `[XmlConstructor]`, `[XmlConverter]` | Extensions with no XmlSerializer equivalent |

> Several names (`XmlDocument`, `XmlElement`, `XmlSerializer`, `XmlException`, `XmlNode`, `XmlQualifiedName` and all the serialization attributes) intentionally mirror .NET names and therefore also exist in `System.Xml` / `System.Xml.Serialization`. They live in `XmlNext.Text.Xml*` namespaces; if a file imports both, use an alias.

## Documents, encodings and comments

**UTF-8 first.** Everything is processed as UTF-8, which is what nearly all XML on disk and on the wire uses; UTF-8 input is read in place without copying. Other encodings are handled at the boundary by `XmlEncoding`, which detects the encoding from the byte order mark, the first bytes (UTF-16/32 without BOM) and the `encoding` declaration (XML 1.0 Appendix F) and transcodes once. All byte/`Stream` entry points of `XmlSerializer`, `XmlDocument`, `XmlNode` and `XmlDocumentNode` do this automatically; `string`/`TextReader` input is already decoded, so its declared encoding is ignored (as in System.Xml). `Utf8XmlReader` itself reads UTF-8 only and reports a clear error for UTF-16/32 data. Legacy code pages (windows-1252, ...) need `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` on .NET.

**Whole documents.**

```csharp
XmlDocumentNode doc = XmlDocumentNode.Parse(File.OpenRead("app.config"));   // encoding detected
doc.Declaration;        // <?xml version="1.0" encoding="utf-8"?>
doc.DocumentType;       // <!DOCTYPE ...> when DocumentTypeHandling = Allow (never processed)
doc.DocumentElement!.AddElement("setting", "on");
doc.ChildNodes;         // declaration, DOCTYPE, comments/PIs before and after the root, the root
doc.Save(writer);       // TextWriter: the declaration names the writer's encoding
```

`XmlDocument` (read-only) exposes the same through `Declaration`, `DocumentType` and `EnumerateChildren()`, and `WriteTo` writes the whole document. Both DOMs keep comments and processing instructions by default (`XmlDocumentOptions.CommentHandling = Skip` drops them), so a read-modify-write round-trips.

**Reader/writer.** `Utf8XmlReader` reports the declaration (`ReadXmlDeclaration`) and DOCTYPE (`DocumentTypeHandling = Allow`) and parses them with `GetXmlDeclaration()` / `GetDocumentType()`; it honors `xml:space="preserve"`. `Utf8XmlWriter` has `WriteXmlDeclaration(encoding, standalone)`, `WriteDocumentType(...)`, `WriteComment`, `WriteProcessingInstruction`, `WriteCData`, and never indents inside `xml:space="preserve"`. Values too large to hold at once are written in parts with `WriteStringValueSegment` (UTF-16 or UTF-8; a surrogate pair or a multi-byte character may be split) and `WriteBase64StringSegment`, as with `Utf8JsonWriter`: the parts until `isFinalSegment: true` are one value, and nothing else may be written in between.

**Serializer.**

| Feature | How |
|---|---|
| Comments | `ReadCommentHandling = Allow` captures them into `[XmlAnyElement] XmlNode` members (`Disallow` rejects them) |
| Mixed content | `[XmlAnyElement, XmlText] XmlNode[]` keeps text and elements in document order; `[XmlText] string[]` collects text runs |
| List attributes | `[XmlAttribute] int[]` / `List<string>` are written as `Ids="1 2 3"` (xs:list) |
| Declaration | `WriteXmlDeclaration`, `XmlDeclarationStandalone`; `string`/`TextWriter` output declares UTF-16 / the writer's encoding, byte output `utf-8` |
| Text I/O | `Serialize(TextWriter, ...)`, `Deserialize<T>(TextReader)` |

## Serialization attributes

The attributes have the same names, constructors and properties as `System.Xml.Serialization`, so most annotated types move over by changing the `using`:

| Attribute | Supported |
|---|---|
| `[XmlRoot(ElementName, Namespace)]` | Root element name and namespace (`IsNullable`, `DataType` accepted) |
| `[XmlType(TypeName, Namespace)]` | Type name used for `xsi:type` and collection item names; namespace for child elements (`IncludeInSchema`, `AnonymousType` accepted, schema-only) |
| `[XmlElement(ElementName, Type, Namespace, Form, DataType, IsNullable, Order)]` | Element name/namespace; several with different `Type`s form a choice; on a collection it removes the wrapper element |
| `[XmlAttribute(AttributeName, Namespace, Form, DataType)]` | Attribute members (namespaced attributes get a prefix) |
| `[XmlText(DataType)]` | Text content member |
| `[XmlArray(ElementName, Namespace, Form, IsNullable, Order)]` | Wrapper element of a collection |
| `[XmlArrayItem(ElementName, Type, Namespace, Form, DataType, IsNullable, NestingLevel)]` | Item elements, choices of item types, jagged collections |
| `[XmlEnum(Name)]` | Enum member text |
| `[XmlInclude(Type)]` | Polymorphism via `xsi:type` |
| `[XmlIgnore]` | Excluded (`Condition` adds STJ-style conditional ignoring) |
| `[XmlAnyElement(Name, Namespace)]` | Captures unmapped elements into `XmlElement`/`XmlElementNode`/`XmlNode` (single, array or `List<T>`) |
| `[XmlAnyAttribute]` | Captures unmapped attributes into `Dictionary<string,string>` or `List<KeyValuePair<string,string>>` (XmlSerializer uses `System.Xml.XmlAttribute[]`) |
| `[XmlNamespaceDeclarations]` | `XmlSerializerNamespaces` member declared on/read from the element |
| `[XmlChoiceIdentifier(MemberName)]` | Enum (or enum array) member that selects/records the chosen element |
| `[DefaultValue]` (System.ComponentModel) | Members equal to their default value are not written |

`XmlSerializerOptions.Namespaces` plays the role of the `XmlSerializerNamespaces` argument of `XmlSerializer.Serialize` (see [Controlling namespaces on output](#controlling-namespaces-on-output)). The System.Xml.Serialization SOAP-encoding attributes (`SoapElement`, `SoapType`, ... for rpc/encoded) and schema infrastructure attributes (`XmlSchemaProvider`, `XmlSerializerAssembly`, ...) are not supported. DTDs are never processed, so entities other than the five predefined ones are rejected.

### Unchanged System.Xml.Serialization models (xsd.exe, dotnet-svcutil)

Types annotated with the **System.Xml.Serialization** attributes themselves are serialized too, without changes, by reflection and by a source-generated context alike:

- **The attributes** are read as the XmlNext.Text.Xml attributes of the same names when a contract is built (serialization speed is unaffected). On a member or type with both, the XmlNext.Text.Xml attribute of a kind wins.
- **`XSpecified` and `ShouldSerializeX()`** are honored on these types, exactly as XmlSerializer does: a public `bool {Member}Specified` field or property and a public `bool ShouldSerialize{Member}()` method decide whether the member is written, and reading the member sets `{Member}Specified`. Types that use the XmlNext.Text.Xml attributes keep the nullable-only rule (see [Optional values](#optional-values-nullable-types-not-xspecified)).
- **System.Xml DOM types** in `[XmlAnyElement]` (`System.Xml.XmlElement`, `System.Xml.XmlNode`, single, array or list) and `[XmlAnyAttribute]` (`System.Xml.XmlAttribute[]`) members, and `System.Xml.XmlElement` / `XmlNode` members, are supported.
- **Source generation:** list the types with `[XmlSerializable(typeof(...))]` as usual; the generator copies the System.Xml.Serialization attributes into the metadata and emits the `ShouldSerialize` methods, so no reflection is needed.
- **Element order** follows XmlSerializer: each class's members by `Order`, base class first.
- `[XmlNamespaceDeclarations]` members may use System.Xml's `XmlSerializerNamespaces`.
- **XmlSerializer's member and value rules** apply to these types (`XmlSerializerOptions.SystemXmlRules`, always on for them):
  - public fields are members (read-only fields are not), and properties need a public getter and setter, except collections, which are filled in place; per class, fields come before properties;
  - a null `Nullable<T>` element is written as `xsi:nil` unless `IsNullable = false`;
  - `char` is written as its number;
  - an `object` member reads an `xsi:type` of an XML Schema type or of an `[XmlInclude]`d type as that type, and anything else as `System.Xml.XmlNode[]`;
  - `[XmlText][XmlAnyElement] System.Xml.XmlNode[]` (xsd.exe's mixed content) keeps text and elements in document order.

  Types without System.Xml.Serialization attributes follow the options, even when a System.Xml model refers to them; set `SystemXmlRules` (or use the preset below) for models that mix both.

### Producing exactly what XmlSerializer produces

`new XmlSerializerOptions(XmlSerializerDefaults.SystemXml)` (or `[XmlSourceGenerationOptions(XmlSerializerDefaults.SystemXml)]`) applies XmlSerializer's rules to every type and its output settings: an XML declaration (`utf-16` for strings, `utf-8` otherwise), indentation by two spaces, and `xmlns:xsi` / `xmlns:xsd` on the root element. The differential tests in `SystemXmlCompatibilityTests` compare the result with System.Xml's XmlSerializer itself.

Without the preset, plain models keep System.Text.Json's conventions: nullable types for optional values with nulls omitted, no fields unless `IncludeFields`, compact output without a declaration. In every mode, type names follow XmlSerializer (`PairOfInt32String`, `ArrayOfItem` for any collection, `ArrayOfArrayOfInt`), dates are written in `XmlConvert`'s round-trip form (`2026-10-11T09:30:00`, the fraction without trailing zeros; a `DateTimeOffset` with a zero offset ends in `Z`), and an empty string is written `<Name />`.

### Unmapped elements and attributes

By default, elements and attributes that map to no member are skipped (`XmlUnmappedMemberHandling.Skip`); `UnmappedMemberHandling = XmlUnmappedMemberHandling.Disallow` on the options makes them errors. A type can decide for itself, whatever the options say, with `[XmlUnmappedMemberHandling(XmlUnmappedMemberHandling.Disallow)]` (as STJ's `[JsonUnmappedMemberHandling]`); derived types inherit it and can override it. It works by reflection and in generated contexts, and `XmlTypeInfo.UnmappedMemberHandling` shows (and lets a contract modifier change) the result.

An `object` member whose element has no `xsi:type` of a known primitive is read as a read-only `XmlElement`; `UnknownTypeHandling = XmlUnknownTypeHandling.XmlNode` reads it as a mutable `XmlElementNode` instead (as STJ's `JsonUnknownTypeHandling`). Contract modifiers see the constructor a type is created with (`XmlTypeInfo.ConstructorAttributeProvider`) and the parameter each member is bound to (`XmlPropertyInfo.AssociatedParameter`: name, position, type, default value, nullability, attributes), as STJ's `JsonParameterInfo`. `XmlMarshal.GetRawUtf8Xml(element)` and `GetRawUtf8Name(element)` give the parsed UTF-8 of a read-only `XmlElement` without copying (as `JsonMarshal`).

To log or react to what was skipped (as with the `UnknownElement` / `UnknownAttribute` / `UnknownNode` events of System.Xml's XmlSerializer), set `OnUnmappedNode`:

```csharp
var options = new XmlSerializerOptions
{
    OnUnmappedNode = node => logger.LogWarning("Skipped {Kind} {Name} in {Type} at line {Line}", node.NodeType, node.Name, node.DeclaringType, node.LineNumber + 1),
};
```

Each skipped element (with its content), attribute and non-whitespace text of objects and collections is reported once, in document order, also when reading from streams in pieces; content captured by `[XmlAnyElement]` / `[XmlAnyAttribute]`, namespace declarations and `xsi:` / `xml:` attributes are not. An exception from the handler stops deserialization.

### Data contracts (DataContractSerializer, WCF's default format)

Types marked `[DataContract]` / `[CollectionDataContract]` (System.Runtime.Serialization) are written and read as DataContractSerializer does, with no change to the model; `XmlSerializerOptions.DataContractRules = true` applies the same rules to every type (DataContractSerializer's POCO rules for types without attributes).

* Members: a data contract's `[DataMember]` fields and properties, of any visibility; otherwise the public fields and read/write properties, without `[IgnoreDataMember]`.
* Names and namespaces: `[DataContract(Name, Namespace)]`, `[DataMember(Name)]`; by default the type and member names in `http://schemas.datacontract.org/2004/07/{CLR namespace}` (or the assembly's `[ContractNamespace]`). Each class's members are in its own namespace; nested types are named `Outer.Inner`.
* Order: base class members first; then by `[DataMember(Order)]` (members without one first), then by name (ordinal).
* Null is `xsi:nil`, unless `EmitDefaultValue = false` (a default value is then not written); `IsRequired` members must be present.
* Collections are `ArrayOf{item}` with items named after their type; primitive items are in `http://schemas.microsoft.com/2003/10/Serialization/Arrays`, and dictionaries are `KeyValueOf{key}{value}` entries. Primitives at the root are in `http://schemas.microsoft.com/2003/10/Serialization/`.
* `char` is a number, `DateTimeOffset` its UTC `DateTime` and `OffsetMinutes`, enums names (`[EnumMember(Value)]` in a `[DataContract]` enum).
* `[KnownType(typeof(Derived))]` on a type (or its bases) lets members and roots of that type hold the derived types, written with `xsi:type` of the derived data contract (`i:type="d2p1:Circle"`). Known types declared on another type (a container, or with a method name) are not looked up.
* `[DataContract(IsReference = true)]`: every instance is written once with `z:Id`, and again as an empty element with `z:Ref`, as DataContractSerializer does; cycles and shared instances round-trip. No `ReferenceHandler` is needed.
* `IExtensibleDataObject`: elements a data contract does not know (a newer version's members) are kept with the object and written again after its members, so they survive a read and a write, as with DataContractSerializer. They are held beside the object (its `ExtensionData` property is not used).
* `[Serializable]` types without `[DataContract]` (with `DataContractRules = true`): their fields, public or not (auto-property backing fields as `_x003C_Name_x003E_k__BackingField`), except `[NonSerialized]` ones, in name order, as DataContractSerializer writes them. Read-only fields are left out (DataContractSerializer writes them, and needs them back). Reflection only: generated contexts cannot reach non-public fields, and use the type's properties.
* Not supported: `ISerializable` types, `[DataContract(Name = "...{0}")]` generic name formats, and the hash DataContractSerializer appends to some generic names.

### Working alongside System.Xml (gradual migration)

The serializer reads from System.Xml's `XmlReader` and writes to its `XmlWriter`, so one component can move to XmlNext.Text.Xml while the code around it keeps its System.Xml pipeline:

```csharp
// Write an element into a document another component is writing.
using (var writer = System.Xml.XmlWriter.Create(stream, new System.Xml.XmlWriterSettings { Indent = true }))
{
    writer.WriteStartElement("Batch");
    foreach (Order order in orders)
    {
        XmlSerializer.Serialize(writer, order, options);
    }

    writer.WriteEndElement();
}

// Read the elements of a document another component is reading.
using var reader = System.Xml.XmlReader.Create(stream);
reader.ReadStartElement("Batch");
while (reader.MoveToContent() == System.Xml.XmlNodeType.Element)
{
    Order? order = XmlSerializer.Deserialize<Order>(reader, options);
}
```

- **Same behavior as System.Xml's XmlSerializer on the same reader or writer:** a writer that has written nothing yet gets `WriteStartDocument` first (its settings decide whether a declaration appears), the value is written at the writer's position and the writer is flushed; reading starts at the element the reader is on (or the next one) and leaves the reader on the node after its end tag. The differential tests (`SystemXmlInteropTests`) compare both serializers on the same writers (`XmlWriter.Create`, `XDocument.CreateWriter`, an `XmlDocument` navigator) and readers (`XmlReader.Create`, `XmlNodeReader`, `XNode.CreateReader`).
- **The writer's settings decide the layout**: indentation, new lines and namespace handling come from `XmlWriterSettings`; the options' `WriteIndented` and `WriteXmlDeclaration` do not apply. The reader's settings decide DTD processing and entity expansion.
- **Namespaces declared on ancestors** of the element read still apply (`xsi:type="p:T"` with `p` declared higher up). With LINQ to XML's reader, which cannot list the declarations in scope, this holds for prefixes in names and attribute values, not for a QName in element text.
- **Streaming in both directions:** the value goes through the serializer's UTF-8 core in pieces of `DefaultBufferSize`, so memory use does not grow with the document. All overloads have async versions (`SerializeAsync`, `DeserializeAsync`, `DeserializeAsyncEnumerable`), which use the reader's or writer's async methods when it was created with `Async = true`.
- **Overloads** as for streams: options, `XmlTypeInfo<T>`, a non-generic `XmlTypeInfo`, or `Type` with an `XmlSerializerContext`.
- **Errors** carry the `Path` of the failing value but no line number (it would count lines of the internal UTF-8 copy); errors of System.Xml's reader are wrapped, with its line information in the inner exception.
- Applications that never call these overloads do not load System.Private.Xml.

The DOMs convert to and from System.Xml's, and read from and write to its readers and writers:

```csharp
XmlDocumentNode document = XmlDocumentNode.FromSystemXml(legacyXmlDocument);   // or FromXDocument(xdocument)
System.Xml.XmlDocument legacy = document.ToSystemXmlDocument();                // or ToXDocument()
XElement element = node.ToXElement();                                           // XmlElementNode.FromXElement(...)

XmlElementNode item = XmlNode.Parse(xmlReader);       // the reader's element; the reader moves past it
XmlDocumentNode rest = XmlDocumentNode.Parse(xmlReader);
node.WriteTo(xmlWriter);                              // at the writer's position
```

- **Both DOMs:** the mutable `XmlDocumentNode` / `XmlElementNode` convert both ways (`To…` / `From…`); the read-only `XmlDocument` / `XmlElement` convert to System.Xml (`ToSystemXmlDocument`, `ToXDocument`, `ToSystemXmlElement`, `ToXElement`) and write to an `XmlWriter`. The mutable nodes and the read-only `XmlDocument` parse from an `XmlReader` (`XmlNode.Parse`, `XmlDocumentNode.Parse`, `XmlDocument.Parse`).
- **The nodes are walked, not serialized as text:** prefixes and namespace declarations are kept; an element converted on its own also gets the declarations it inherits, so prefixes in attribute values (`xsi:type="p:T"`) still resolve; trees built in code with names in namespaces but no `xmlns` attributes get declarations where they are needed.
- **Whitespace** becomes System.Xml's `XmlWhitespace` nodes (`XmlSignificantWhitespace` under `xml:space="preserve"`), as `XmlDocument.Load` makes them with `PreserveWhitespace`, which the converted document has set.
- **A DOCTYPE is copied as data.** The library never processes it. System.Xml's `XmlDocument` parses the internal subset of a document type node it creates (resolving nothing external), but no entity reference is created, since the library's DOMs hold none. From System.Xml, entity references become their content.
- **System.Xml readers and writers over the DOMs:** `CreateReader()` (on any mutable node, the read-only `XmlDocument` and `XmlElement`) gives an `XmlReader` that reads the tree's nodes as they are, so the DOMs feed `XmlDocument.Load`, `XDocument.Load`, `XslCompiledTransform`, validating readers and System.Xml's `XmlSerializer` (`byte[]` members included) without XML text in between (all tested); `XmlElementNode.CreateWriter()` / `XmlDocumentNode.CreateWriter()` give an `XmlWriter` that builds nodes, as LINQ to XML's `CreateWriter` does (it also accepts base64, so System.Xml's `XmlSerializer` can write `byte[]` members into it).
- **Not kept:** whitespace outside the document element (as when parsing), and the original encoding name in a read-only `XmlDocument` parsed from an `XmlReader` (it is held as UTF-8). The mutable document keeps the declaration's encoding name.

## Quick start

```csharp
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;

[XmlRoot("order")]
public class Order
{
    [XmlAttribute("id")] public int Id { get; set; }
    public string? Customer { get; set; }
    [XmlArrayItem("Line")] public List<OrderLine> Lines { get; set; } = new();
    [XmlElement("Note")] public List<string> Notes { get; set; } = new();   // no wrapper element
}

public class OrderLine
{
    [XmlAttribute("sku")] public string Sku { get; set; } = "";
    [XmlText] public int Quantity { get; set; }
}

string xml = XmlSerializer.Serialize(order, new XmlSerializerOptions { WriteIndented = true });
Order? back = XmlSerializer.Deserialize<Order>(xml);
```

```xml
<order id="42">
  <Customer>Contoso</Customer>
  <Lines>
    <Line sku="A-100">2</Line>
  </Lines>
  <Note>fragile</Note>
  <Note>gift</Note>
</order>
```

### Reader

```csharp
var reader = new Utf8XmlReader("<doc><item id='1'>one</item></doc>"u8);
while (reader.Read())
{
    if (reader.TokenType == XmlTokenType.StartElement && reader.LocalNameEquals("item"u8))
    {
        reader.TryGetAttribute("id", out string? id);   // look-up without moving
        string text = reader.ReadContentAsString();      // leaves the reader on </item>
    }
}
```

Data held in segments, such as a `PipeReader` buffer, is read without first copying it into one array with `new Utf8XmlReader(ReadOnlySequence<byte>)` (as with `Utf8JsonReader`); `Position` gives where reading stopped. `XmlDocument.Parse` also accepts a `ReadOnlySequence<byte>`.

### DOM

```csharp
using XmlDocument doc = XmlDocument.Parse(xml);
foreach (XmlElement line in doc.RootElement.GetElement("Lines").EnumerateElements("Line"))
    Console.WriteLine($"{line.GetAttribute("sku")}: {line.GetInt32()}");

XmlElementNode root = XmlNode.Parse("<config/>");
root.AddElement("setting", "on").SetAttribute("name", "logging");
string text = root.ToXmlString();
```

Streams parse asynchronously too (`XmlDocument.ParseAsync`, `XmlNode.ParseAsync`, `XmlDocumentNode.ParseAsync`, as `JsonNode.ParseAsync`), `XmlElement.GetElementCount()` / `GetChildCount()` count children without allocating (as `GetArrayLength`), and `XmlSerializer.Deserialize` also takes a `ReadOnlySpan<char>`.

Both DOMs have LINQ to XML style navigation, XPath-style paths and deep equality:

```csharp
foreach (XmlElementNode line in order.Descendants("Line")) { ... }    // also Ancestors, ElementsAfterSelf, NextSibling, ...
XmlElementNode? note = order.Element("Note", "urn:notes");             // namespace-aware lookups
string path = line.GetPath();                                           // "/Orders/Order[2]/Line[1]"
bool same = XmlNode.DeepEquals(a, b);                                   // attribute order ignored
line.ReplaceWith(new XmlElementNode("Line", "replacement"));

foreach (XmlElement e in doc.RootElement.EnumerateDescendants("Line")) { ... }   // read-only DOM, no allocations
bool equal = XmlElement.DeepEquals(doc1.RootElement, doc2.RootElement);
```

XPath 1.0 works on both DOMs, as in `System.Xml.XmlNode`:

```csharp
var ns = new Dictionary<string, string> { ["o"] = "urn:orders" };
IReadOnlyList<XmlNode> lines = root.SelectNodes("//o:Order[@id='2']/o:Line", ns);
XmlNode? first = root.SelectSingleNode("//o:Line[1]", ns);
IReadOnlyList<XmlNodeAttribute> skus = root.SelectAttributes("//o:Line/@sku", ns);
double total = (double)root.Evaluate("sum(//o:Line/@qty)", ns);

XPathExpression compiled = XPathExpression.Compile("//o:Line", ns);   // compile once, reuse (thread-safe)
IReadOnlyList<XmlElement> rows = document.SelectNodes(compiled);     // read-only DOM
```

All of XPath 1.0 is supported (every axis except `namespace`, all operators, the core function library) except variables. As in XPath 1.0 an unprefixed name means "no namespace", so bind a prefix for default-namespace documents. Attributes are returned by `SelectAttributes`/`Evaluate`, because they are not nodes in either DOM.

XPath 3.1 is opt-in, through `XPath3Expression`:

```csharp
var options = new XPath3CompileOptions();
options.Namespaces[""] = "urn:orders";          // the default element namespace
options.Variables.Add("min");
XPath3Expression query = XPath3Expression.Compile("//line[@qty >= $min] ! (@qty * 2)", options);

XPathSequence result = query.Evaluate(document, new Dictionary<string, object?> { ["min"] = 3 });
foreach (XPathItem item in result)
{
    Console.WriteLine($"{item.TypeName} {item.Value}");   // xs:double 6 ...
}
```

It has the XDM: sequences, typed atomic values (`xs:integer`, `xs:decimal`, `xs:double`...), casts, `for` / `let` / `some` / `every`, `if`, inline functions and closures, partial application (`concat('a', ?)`), `name#arity`, the arrow and `!` operators, maps, arrays and lookups, and the core function library (strings, regular expressions with `analyze-string`, numbers and `math:`, sequences, nodes, higher-order functions, dates, times and durations with their arithmetic and timezone functions, binary types, `format-integer` / `format-number` / `format-dateTime` / `format-date` / `format-time` in English, the `map:` and `array:` functions, JSON (`parse-json`, `json-to-xml`, `xml-to-json`), `serialize` (xml, text, json and adaptive methods) and `parse-xml` / `parse-xml-fragment`). Dates, times, durations and binary values come out of `XPathItem.Value` as `DateTimeOffset` / `DateTime` / `TimeSpan` / `byte[]`, and those .NET types can be given as variables. The implicit timezone is the machine's. Errors are `XPathException`s with the specification's `ErrorCode` (`XPTY0004`, `FORG0001`...).

Your own functions are added to the options, in a namespace of your own (the counterpart of System.Xml's `IXsltContextFunction`):

```csharp
options.Namespaces["my"] = "urn:my";
options.Functions.Add(new XPath3Function("my:upper", 1, args => args[0].ToString().ToUpperInvariant()));
XPath3Expression upper = XPath3Expression.Compile("//name ! my:upper(.)", options);
```

The delegate gets each argument as an `XPathSequence` and returns what a variable takes (strings, numbers, booleans, dates, nodes, dictionaries as maps, enumerables as sequences; null is the empty sequence). It is called by name and number of arguments, also as a function item (`my:upper#1`). An `XPathException` it throws keeps its code; other exceptions become FOER0000 with the original as the inner exception.

### Schema validation

Both DOMs validate against an `XmlSchemaSet` with System.Xml's validator, which reads them through their System.Xml readers (no text round trip). It is the counterpart of `System.Xml.XmlDocument.Validate`:

```csharp
var schemas = new System.Xml.Schema.XmlSchemaSet();
schemas.Add("urn:orders", "orders.xsd");

using XmlDocument document = XmlDocument.Parse(utf8);
document.Validate(schemas, (sender, e) => Console.WriteLine($"{e.Severity} line {e.Exception.LineNumber}: {e.Message}"));
```

- Without a handler the first error throws System.Xml's `XmlSchemaValidationException`. Warnings (for example elements no schema declares) are reported only with `XmlSchemaValidationFlags.ReportValidationWarnings`; the default flags are those of `XmlReaderSettings` (identity constraints, `xml:*` attributes allowed).
- Line numbers are those of the document: always for a read-only document, and for a mutable one parsed with `XmlDocumentOptions.PreserveLineInfo`. Errors in attributes give the line of their element.
- The document is not changed: no default attributes are added and there is no type information afterwards.
- To validate while deserializing, give the serializer a validating `System.Xml.XmlReader` (`XmlReaderSettings` with `ValidationType.Schema`); a validation error stops it with an `XmlException` wrapping System.Xml's.
- Applications that never validate do not load System.Private.Xml.

### Line information

Positions are zero-based, as System.Text.Json's: `LineNumber` (lines end with a line feed), `BytePositionInLine` (UTF-8 bytes) and `CharPositionInLine` (UTF-16 characters: the column an editor shows, minus one). They are counted from the text when asked for, so they cost nothing unless used.

```csharp
var reader = new Utf8XmlReader(utf8);
while (reader.Read())
{
    Console.WriteLine($"{reader.TokenType} at {reader.LineNumber}:{reader.CharPositionInLine}"); // where the token starts
}

using XmlDocument document = XmlDocument.Parse(xml);
if (document.RootElement.TryGetLineInfo(out XmlLineInfo where)) { ... }      // read-only DOM: always available

var options = new XmlDocumentOptions { PreserveLineInfo = true };              // mutable DOM: opt-in (an object per node)
XmlDocumentNode nodes = XmlDocumentNode.Parse(xml, options);
nodes.DocumentElement!.TryGetLineInfo(out where);
```

- **Errors:** `XmlException` has `LineNumber`, `BytePositionInLine` and `CharPositionInLine`. Conversion errors point at the value that could not be converted (or its end tag). The same positions come out whether the document is read at once, in chunks, as segments or streamed.
- **Through System.Xml:** deserializing from a System.Xml `XmlReader` reports the lines of that reader's document (from its `IXmlLineInfo`); the byte position is not known there, since the original encoding may differ.
- **DOM nodes:** elements start at their `<`, attributes at their name, text at its first character. Clones (`XmlElement.Clone`) and elements parsed from a reader inside a document (`XmlDocument.ParseValue`, `XmlElement` members of deserialized types) keep the lines of the original; mutable `XmlNode` members of deserialized types have none. Documents parsed from a System.Xml reader have none. In the mutable DOM, elements, CDATA sections, comments and processing instructions record their position (text nodes do not: they are merged).
- **System.Xml readers over the DOMs:** the readers from `CreateReader()` implement `IXmlLineInfo` (one-based, as System.Xml: an element's position is its name's) when the nodes have line information.

`XmlConvert` is a drop-in for `System.Xml.XmlConvert` (`ToString`/`ToInt32`/`ToDateTime`/`ToTimeSpan`, `EncodeName`, `VerifyName`, ...) using the serializer's formats, with extra UTF-8 `TryParse`/`TryFormat` overloads.

## XML mapping conventions

- **Root element**: `[XmlRoot]`, else the XML type name: `[XmlType]` or the class name; primitives use XML Schema names (`int`, `string`, `dateTime`, ...) and collections `ArrayOfX` — the same conventions as `System.Xml.Serialization`.
- **Members** become child elements in declaration order (base-class members first) unless `[XmlElement(Order)]` says otherwise.
- **Collections** are a wrapper element (`[XmlArray]`) containing one element per item (`[XmlArrayItem]`, default: the item's XML type name). `[XmlElement]` on a collection removes the wrapper.
  Arrays, generic, immutable (`ImmutableList<T>`, `ImmutableArray<T>`, ...), concurrent and read-only collections, non-generic ones (`ArrayList`, `Hashtable`, as XmlSerializer: items are objects typed by `[XmlArrayItem(typeof(T))]`) and `IAsyncEnumerable<T>` (written by `SerializeAsync` / `SerializeAsyncEnumerable` as items are produced) are supported.
- **Dictionaries** (an extension; XmlSerializer cannot serialize them): `<Item><Key>…</Key><Value>…</Value></Item>` entries.
- **Polymorphism**: types registered with `[XmlInclude]` are written with `xsi:type`; `[XmlElement]`/`[XmlArrayItem]` with a `Type` choose the element name per type instead. `object` members carry `xsi:type` (`xsd:int`, ... for primitives).
- **Null**: omitted by default (`DefaultIgnoreCondition = WhenWritingNull`); `WriteNullAsNil = true`, `IsNullable = true` or `XmlIgnoreCondition.Never` writes `xsi:nil="true"`. Null collection items are written as nil.
- **Duplicate elements** for a member that takes one value (anything but an `[XmlElement]` inline collection) behave as in System.Xml's XmlSerializer: the first is read, the later ones are unmapped (ignored, captured by `[XmlAnyElement]`, or rejected with `UnmappedMemberHandling.Disallow`). `AllowDuplicateElements = false` makes them an error.
- **Presets:** `new XmlSerializerOptions(XmlSerializerDefaults.Strict)`, or the read-only `XmlSerializerOptions.Strict`, rejects unmapped and duplicate elements, null in non-nullable members, missing required constructor parameters and string values that do not match their `DataType` (as `JsonSerializerOptions.Strict`). `[XmlSourceGenerationOptions(XmlSerializerDefaults.Strict)]` does the same for a generated context.
- **Collections:** everything System.Text.Json supports, including `Memory<T>`/`ReadOnlyMemory<T>` (written as arrays; `Memory<byte>` as base64), plus `FrozenSet`/`FrozenDictionary`.
- **Numbers and booleans** are read and written exactly as System.Xml (`XmlConvert`, which XmlSerializer uses) reads and writes them, so existing documents keep working: surrounding whitespace is ignored; signed integers may have a sign, unsigned ones may not; `decimal` takes no exponent; `float`/`double` take exponents, `INF`/`-INF`/`NaN`; booleans are `true`/`false`/`1`/`0` only. There is no counterpart of `JsonNumberHandling`: XML has no quoted-versus-unquoted numbers, every value is text.
- **Values** use XML Schema lexical forms: `true`/`false`, invariant numbers, `INF`/`-INF`/`NaN`, ISO 8601 dates, `xs:duration` for `TimeSpan` (as XmlSerializer; the .NET `01:30:00` form is still read), base64 for `byte[]`, enum names (space-separated for `[Flags]`). `DataType` supports every XML Schema type XmlSerializer accepts (see [XML Schema data types](#xml-schema-data-types)).
- **Namespaces**: elements and attributes are matched on namespace + local name. Members without an explicit namespace inherit the namespace of their parent element (or `[XmlType(Namespace)]`), so namespace-free documents need no configuration. Names are case-sensitive, and the root element must match the type's root name and namespace (`<x xmlns=''> was not expected` otherwise), as in XmlSerializer. `XmlNode.GetValue<T>()` converts content without checking the element name.
- **Security**: DTDs are rejected by default and never processed (no entity expansion).

## XML Schema data types

`DataType` on `[XmlElement]`, `[XmlAttribute]`, `[XmlText]` and `[XmlArrayItem]` accepts every type System.Xml's XmlSerializer accepts, with the same results, and maps more of them to .NET types:

| `DataType` | .NET types |
|---|---|
| `string`, `normalizedString`, `token`, `language`, `Name`, `NCName`, `NMTOKEN(S)`, `ID`, `IDREF(S)`, `ENTITY`, `ENTITIES`, `NOTATION`, `anyURI`, `anySimpleType` | `string` (as XmlSerializer; enums and `Uri` for the string types) |
| `integer`, `positiveInteger`, `nonNegativeInteger`, `negativeInteger`, `nonPositiveInteger` | `string` (as XmlSerializer), and `BigInteger`, `long`, `int`, `short`, `sbyte`, the unsigned types, `decimal`, `Int128`: the value must be an integer of the type's sign |
| `gYear`, `gMonth`, `gDay` | `string`, `int` (the year, month or day) |
| `gYearMonth`, `gMonthDay` | `string`, `DateOnly` (read as the first of the month, or in the leap year 2000; the other part is not written) |
| `QName` | `System.Xml.XmlQualifiedName` (as XmlSerializer: the prefix is resolved with the declarations in scope, and declared when writing), `string` |
| `duration` | `TimeSpan`, `string` |
| `date`, `time`, `dateTime`, `boolean`, the number types, `base64Binary`, `hexBinary` | their .NET types, as before |

- **Without a `DataType`:** `BigInteger` is `xs:integer` and `XmlQualifiedName` is `xs:QName`.
- **Lexical checks:** as XmlSerializer, a string member keeps its text as written. With `XmlSerializerOptions.ValidateDataTypes` (set by `XmlSerializerDefaults.Strict`) the schema's whitespace rule is applied on read (`token` collapses spaces) and the text must match the type (`NCName`, `language`, `integer`, `gYear`, `duration`, ...): an `XmlException` on read, an `InvalidOperationException` on write. Number and date members are always checked by their parsers.

## Controlling namespaces on output

Real-world partners often need namespaces written in a particular way. Three options, all on `XmlWriterOptions` (the serializer forwards them from `XmlSerializerOptions`), cover the usual cases:

```csharp
// 1. No namespaces at all, even for types with [XmlRoot(Namespace = ...)]
var plain = new XmlSerializerOptions { NamespaceHandling = XmlNamespaceHandling.Omit };
// <Order code="c"><Name>n</Name><Qty>2</Qty></Order>

// 2 + 3. Exact prefixes, declared on the root in this order
var exact = new XmlSerializerOptions
{
    Namespaces = new XmlSerializerNamespaces
    {
        { "xsi", "http://www.w3.org/2001/XMLSchema-instance" },
        { "o",   "urn:orders" },
        { "e",   "urn:ext" },
    },
};
// <o:Order xmlns:xsi="..." xmlns:o="urn:orders" xmlns:e="urn:ext" e:code="c"><o:Qty>2</o:Qty></o:Order>

// The same on the writer directly
var writerOptions = new XmlWriterOptions
{
    NamespaceHandling = XmlNamespaceHandling.Default,
    Namespaces = new XmlNamespaceList { { "o", "urn:orders" } },
};
writer.WriteStartElement("Order", "urn:orders");   // <o:Order xmlns:o="urn:orders">
```

- **`Omit`**: drops all `xmlns` declarations and prefixes (`xml:` attributes are kept). As in System.Xml, `xsi` (and `xsd` for built-in `xsi:type` values) is still declared on the elements that need `xsi:nil` or `xsi:type`, so nothing is lost. With `WriteNullAsNil` off (the default) xsi normally never appears.
- **Preset prefixes**: elements, attributes and `xsi:type` values in a listed namespace always use its prefix: no `xmlns="..."` redeclarations, no generated `q1`. Binding the xsi namespace to another prefix (e.g. `i`) renames `xsi:nil` / `xsi:type` too. An empty prefix places the default namespace in the order. Namespaces not in the list fall back to a default namespace declaration.
- **Order**: the list is declared on the root element exactly in the order given. `Add` on an existing prefix replaces its namespace in place.
- **Reading the other way**: `XmlSerializerOptions.IgnoreNamespacesOnRead = true` matches the root, elements and attributes by local name only, for partners that send no (or different) namespaces. Strict matching stays the default.

A caller-supplied `Utf8XmlWriter` uses its own `XmlWriterOptions`; if it has no preset prefixes, `XmlSerializerOptions.Namespaces` is applied to the serialized root.

### Well-known namespaces

`XmlNamespaces` has the common URIs as constants (`Xml`, `Xmlns`, `Xsi`, `Xsd`) and as UTF-8 bytes (`XsiUtf8`, ...). The reader and `XmlDocument` return these exact string instances when they read one of these URIs. That means no allocation, and `ns == XmlNamespaces.Xsi` succeeds on reference equality. For allocation-free lookups use the UTF-8 forms, e.g. `reader.TryGetAttribute("type"u8, XmlNamespaces.XsiUtf8, out string? type)`.

## Optional values: nullable types, not `XSpecified`

Optional members are expressed with nullable types. XmlSerializer's `XSpecified` / `ShouldSerializeX()` conventions are deliberately **not** supported on types that use the XmlNext.Text.Xml attributes: a `bool AgeSpecified` property is just another member. (Unchanged models that use the System.Xml.Serialization attributes, such as svcutil output, keep them; see [above](#unchanged-systemxmlserialization-models-xsdexe-dotnet-svcutil).)

```csharp
// System.Xml.Serialization                       // XmlNext.Text.Xml
public int Age { get; set; }                       public int? Age { get; set; }
[XmlIgnore] public bool AgeSpecified { get; set; }
```

| | `int?`, `DateTime?`, `MyEnum?`, `MyStruct?`, `string?` |
|---|---|
| Write `null` | omitted (`WriteNullAsNil = true`, `[XmlElement(IsNullable = true)]` or `XmlIgnoreCondition.Never` → `xsi:nil="true"`; attributes are always omitted) |
| Write `0` / `default` | written — a set value is always distinguishable from "absent" (`WhenWritingDefault` too, since the default of `int?` is `null`) |
| Read missing element/attribute | `null` |
| Read `<X/>`, `X=""` or `xsi:nil="true"` | `null` |
| Non-nullable `int` | `xsi:nil` keeps the default; empty content is an error |
| `List<int?>` | null items are written and read as `xsi:nil` items |

Nullables work everywhere a value can appear: elements, `[XmlAttribute]`, `[XmlText]`, `DataType` (e.g. `DateTime?` as `date`), constructor parameters and the root (`Serialize<int?>(null)`).

### Writing `xsi:nil` for null

By default null members are omitted. To send `xsi:nil="true"` instead:

```csharp
// Globally: every null element member is written as nil
var options = new XmlSerializerOptions { WriteNullAsNil = true };

// Combine with other conditions: skip default values (0, false, ...) but still send nil for nulls
var compact = new XmlSerializerOptions
{
    DefaultIgnoreCondition = XmlIgnoreCondition.WhenWritingDefault,
    WriteNullAsNil = true,
};
// (DefaultIgnoreCondition = XmlIgnoreCondition.Never also writes nil, and writes every default value)

// Per member (XmlSerializer-compatible)
[XmlElement(IsNullable = true)] public int? Age { get; set; }
[XmlArray(IsNullable = true)]   public List<string>? Tags { get; set; }

// Opt a member out when nil is enabled globally
[XmlIgnore(Condition = XmlIgnoreCondition.WhenWritingNull)] public string? Note { get; set; }
```

Null collection items are written as nil unless `[XmlArrayItem(IsNullable = false)]`; null roots are always nil. Attributes and text have no nil form and are omitted. Reading always maps `xsi:nil` back to `null`.

## Object references and cycles

By default every reference is written in full, and a cycle fails with "possible object cycle". `XmlSerializerOptions.ReferenceHandler` changes that (counterpart of `JsonSerializerOptions.ReferenceHandler`):

```csharp
// Shared objects/collections are written once and referenced afterwards; cycles round-trip.
var options = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.Preserve };
// <RefPair z:Id="i1" xmlns:z="http://schemas.microsoft.com/2003/10/Serialization/">
//   <A z:Id="i2"><Name>s</Name></A><B z:Ref="i2" />
// </RefPair>

// Cycles are written as null (xsi:nil) instead of failing; shared references are still written in full.
var lenient = new XmlSerializerOptions { ReferenceHandler = XmlReferenceHandler.IgnoreCycles };
```

- **Same convention as DataContractSerializer:** `Preserve` uses `z:Id` / `z:Ref` in the namespace `DataContractSerializer` uses, with ids `i1`, `i2`, …
- **What gets ids:** objects and collections (reference types). Strings and value types never do.
- **Custom ids:** derive from `XmlReferenceResolver` and use `new XmlReferenceHandler<MyResolver>()`.
- **Back-references:** an object with a parameterless constructor can be referenced from inside its own content (that is how cycles work). An object built through constructor parameters, or a collection, only exists once its content is read, so it cannot be.

## Populating existing objects

By default every object or collection member gets a new instance on deserialization. `XmlObjectCreationHandling.Populate` (counterpart of `JsonObjectCreationHandling.Populate`) reads into the instance the member already holds instead:

```csharp
var options = new XmlSerializerOptions { PreferredObjectCreationHandling = XmlObjectCreationHandling.Populate };

// or per type / member
[XmlObjectCreationHandling(XmlObjectCreationHandling.Populate)]
public List<string> Tags { get; set; } = ["default"];
```

- **Objects** keep the members the XML does not mention. The runtime type of the existing instance is used.
- **Collections** get the items appended. **Dictionaries** get new keys added, and a key read again replaces the old value.
- **Arrays and read-only collections** cannot grow, so they are replaced.
- **Structs** with a setter are populated and stored back.
- `xsi:nil` still sets the member to null.
- Populate cannot be combined with a constructor-bound declaring type or with `XmlReferenceHandler.Preserve`. A member that asks for it explicitly then throws `InvalidOperationException`; with the options- or type-level preference the member is simply replaced.

## Nullable annotations and required constructor parameters

Both are off by default, as in System.Text.Json.

- `RespectNullableAnnotations = true` enforces C# nullable reference annotations. Serializing null from a non-nullable member, or reading `xsi:nil` into one (constructor parameters included), throws `XmlException`. `[AllowNull]`, `[DisallowNull]`, `[MaybeNull]` and `[NotNull]` are honoured. Contract modifiers can set `XmlPropertyInfo.IsGetNullable` / `IsSetNullable` directly.
- `RespectRequiredConstructorParameters = true` makes constructor parameters without a default value required. Missing elements throw `XmlException`; without the option they get their default value.

## Streaming large documents

`XmlSerializer.DeserializeAsyncEnumerable<T>` (counterpart of `JsonSerializer.DeserializeAsyncEnumerable`) returns the children of the root element one at a time, as soon as each one has been read:

```csharp
await using FileStream file = File.OpenRead("orders.xml");   // <Orders><Order>…</Order><Order>…</Order>…</Orders>
await foreach (Order? order in XmlSerializer.DeserializeAsyncEnumerable<Order>(file, options, cancellationToken))
{
    Process(order);
}
```

- **Memory** is bounded by the largest single item, not by the document.
- **The root element** may have any name. Children named after `T` (its root element name or XML type name, in the matching namespace) are items; other children are skipped, or rejected with `UnmappedMemberHandling.Disallow`.
- **References** (`XmlReferenceHandler.Preserve`) are resolved across items.
- **Encodings:** UTF-8 input is streamed. UTF-16/UTF-32 or a declared code page is converted chunk by chunk, so it streams too.
- **Pipes:** `DeserializeAsyncEnumerable(PipeReader, …)` streams from System.IO.Pipelines, for example an ASP.NET Core request body (`HttpRequest.BodyReader`).
- **A single large object:** `Deserialize(Stream)`, `DeserializeAsync(Stream)` and `DeserializeAsync(PipeReader)` also stream (see below).

### Fragments: several top-level elements

A log file or a stream of messages is not one document: it has one element after another. `XmlReaderOptions.AllowMultipleValues` (STJ's name; System.Xml's `ConformanceLevel.Fragment`) lets the reader read several top-level elements, text and CDATA between them, and empty input. An XML declaration is still allowed only at the start.

```csharp
// One item per top-level element, as STJ reads JSON Lines; each must be named as the type's root element.
await foreach (Order? order in XmlSerializer.DeserializeAsyncEnumerable<Order>(stream, topLevelValues: true))
{
    ...
}

// Or with the reader: one value (or DOM node) per element.
var reader = new Utf8XmlReader(utf8, new XmlReaderOptions { AllowMultipleValues = true });
while (reader.Read())
{
    if (reader.TokenType == XmlTokenType.StartElement)
    {
        Order? order = XmlSerializer.Deserialize<Order>(ref reader); // or XmlNode.Parse(ref reader)
    }
}
```

Writing a fragment needs no option: write the elements one after another with `XmlWriterOptions.SkipValidation`.

### Streaming deserialization of a single value

`Deserialize(Stream)`, `DeserializeAsync(Stream)` and `DeserializeAsync(PipeReader)` parse the document as it arrives, in chunks of `DefaultBufferSize`, as System.Text.Json does:

- **Small documents:** a document that fits in one buffer is parsed in one go.
- **Larger documents:** objects and collections stop at the end of the buffered input and continue when more arrives. A child element that is already complete is read by the normal (faster) code.
- **Values read whole:** strings and other simple values, objects with only simple members, custom converters, `IXmlSerializable`, captured `XmlNode`/`XmlElement` content and members populated in place are read once their element is complete.
- **Memory:** use is bounded by the nesting depth and the largest such value, not by the document. A list of a million items is read without holding the XML in memory, although the items themselves are kept, of course.

### Streaming serialization

`Serialize(Stream)`, `SerializeAsync(Stream)` and `SerializeAsync(PipeWriter)` write the document as it is produced. They flush whenever the pending output reaches 90% of `XmlSerializerOptions.DefaultBufferSize` (16 KB by default), so memory does not grow with the document. As in System.Text.Json:

- **Where it can pause:** object and collection contracts pause between child elements while the data is written, then continue.
- **Written whole:** custom converters, `IXmlSerializable` and simple values are written in one go.
- **Exceptions:** an exception part-way leaves the part already flushed in the output.

### Pipes (System.IO.Pipelines)

As in System.Text.Json:

- **Serializing:** `SerializeAsync(PipeWriter, …)` writes to the pipe and flushes it.
- **Deserializing:** `DeserializeAsync(PipeReader, …)` reads the pipe to completion, parsing as data arrives.
- **Items one at a time:** `DeserializeAsyncEnumerable(PipeReader, …)` returns items as they arrive.
- **Ownership:** the caller owns the pipes; they are neither completed nor disposed.

```csharp
await XmlSerializer.SerializeAsync(context.Response.BodyWriter, order, cancellationToken: ct);
Order? received = await XmlSerializer.DeserializeAsync<Order>(context.Request.BodyReader, cancellationToken: ct);
```

## Untrusted input

The reader, DOMs and serializer are built to read documents from sources you don't trust:

- **No DTD processing.** A DOCTYPE is rejected by default (`DocumentTypeHandling.Disallow`) and never processed when allowed, so there is no entity expansion ("billion laughs") and nothing external is fetched (XXE). Only the five predefined entities and character references are accepted. Where the library itself uses System.Xml, DTDs are prohibited and no resolver is set.
- **No type names from the input.** `xsi:type` only chooses among types the contract knows (`[XmlInclude]`, `[KnownType]`, built-in XSD types).
- **Linear time.** Inputs built to be slow stay linear: start tags with thousands of attributes or namespace declarations are checked with hash sets, and names are hashed with a key chosen at random per process, so colliding names can't be computed in advance. `xs:integer` values read as `BigInteger` may have up to 10,000 digits (parsing them takes more than linear time).
- **Bounded memory.**
  - Nesting depth: `MaxDepth` (default 64).
  - Streaming from a stream or pipe: `XmlSerializerOptions.MaxBufferSize` (default 64 MB) caps the unread input held at once, that is the largest single token, or an element a converter reads whole (DOM members, any elements, `IXmlSerializable`). Set it to 0 for no limit. The buffer itself can reach about twice the limit, and the limit is never below `DefaultBufferSize`.
  - Whole documents: `XmlSerializerOptions.MaxDocumentSize` and `XmlDocumentOptions.MaxDocumentSize` (for the DOMs' `Stream` overloads) are off by default (0). On ASP.NET Core, the server's request size limit also applies.
  - Copies of inherited namespace declarations: an element captured as a DOM node (an `[XmlAnyElement]` or `XmlNode` member, `XmlNode.Parse` on a reader inside a document) gets a copy of every namespace declaration in scope, so it stands alone and QName values in it (`xsi:type="p:T"`) still resolve. A document with many long declarations and many small captured elements could then need far more memory than its size. The copies may not exceed 100 times the document read so far, after a 64 MB allowance, as Expat limits entity amplification. Ordinary documents stay far below it (20 declarations copied into each of 10,000 elements use about 8 MB). Past the limit, reading fails with an `XmlException` that says the namespace declarations copied into extracted elements are too large. The limit has no option.
- **Limits raise `XmlException`.**

```csharp
var options = new XmlSerializerOptions
{
    MaxBufferSize = 4 * 1024 * 1024,      // no single value over 4 MB
    MaxDocumentSize = 16 * 1024 * 1024,   // and no document over 16 MB
};
```

For SOAP services, also see the endpoint's `IncludeExceptionDetailInFaults` (off by default) and `PublishWsdl` (on by default) options, and set `WsSecurityValidationOptions.NonceCache` (a shared `WsNonceCache`) so a captured UsernameToken message cannot be replayed while its timestamp is valid.

## Serialization callbacks

Implement `IXmlOnSerializing`, `IXmlOnSerialized`, `IXmlOnDeserializing` or `IXmlOnDeserialized`, or set `XmlTypeInfo.OnSerializing` / `OnSerialized` / `OnDeserializing` / `OnDeserialized` in a contract modifier (as in System.Text.Json). `OnDeserializing` runs on the new instance before any member is assigned. For types with constructor parameters it runs right after construction.

## Source generation

As with `JsonSerializerContext`, a partial class lists the root types and the generator emits their contracts at compile time:

```csharp
[XmlSerializable(typeof(Order))]
[XmlSerializable(typeof(List<Order>), TypeInfoPropertyName = "Orders")]
[XmlSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = XmlKnownNamingPolicy.CamelCase)]
internal partial class AppXmlContext : XmlSerializerContext { }

string xml = XmlSerializer.Serialize(order, AppXmlContext.Default.Order);
Order? back = XmlSerializer.Deserialize(xml, AppXmlContext.Default.Order);

// or bind the context to your own options, or combine it with reflection for other types
var options = new XmlSerializerOptions { TypeInfoResolver = XmlTypeInfoResolver.Combine(AppXmlContext.Default, new DefaultXmlTypeInfoResolver()) };
```

- **Options:** `[XmlSourceGenerationOptions]` sets the options the context creates for itself (`AppXmlContext.Default`, or a context created without options): a preset (`XmlSerializerDefaults.Strict`, `SystemXml`) and the options' settings, including `MaxDepth`, `IndentCharacter` / `IndentSize` / `NewLine`, `ReadCommentHandling`, `DocumentTypeHandling`, `ReferenceHandler = XmlKnownReferenceHandler.Preserve` (or `IgnoreCycles`), `NamespacePrefixes = new[] { "o", "urn:orders" }` (prefix/namespace pairs, declared on the root in that order) and `Converters = new[] { typeof(MyConverter) }` (created with their parameterless constructors; invalid types are reported as STXGEN009, odd prefix lists as STXGEN010). So Native AOT applications need not build options by hand.
- **Setup:** reference the generator as an analyzer: `<ProjectReference Include="...XmlNext.Text.Xml.SourceGeneration.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`.
- **What is generated:** contracts for the listed types and every object type they reach (members, `[XmlInclude]` types, constructor parameters). Primitives and collections need no metadata.
- **Same XML as reflection:** the generator emits metadata (members, attributes, typed accessors, constructors), and the same builder turns metadata into contracts for both paths. So a generated contract produces exactly the XML of the reflection contract; the tests check this type by type.
- **Serialization fast path:** as STJ's `SerializeHandler`, the generator also emits code that writes each object's members, reading them directly. The element names, namespaces, converters and value rules still come from the contract built at run time (so options and contract modifiers apply), and members it does not handle (choices, inline collections, any-elements, default values, `ShouldSerialize`, members a modifier changed) go through the general path, so the output is unchanged. `GenerationMode = XmlSourceGenerationMode.Metadata` on `[XmlSourceGenerationOptions]` or on one `[XmlSerializable]` turns it off.
- **No member reflection:** members are read and written through generated typed delegates. Members the generated code cannot reference (non-public `[XmlIncludeMember]` members, `init` setters, non-public constructors, constructors that leave `required` members unset) use `[UnsafeAccessor]` on .NET 8+, and reflection only on older targets or for members of generic types.
- **Native AOT and trimming:** the context also creates every converter it needs (collections, dictionaries, enums, nullable values, object types) through generic methods, so nothing is built with `MakeGenericType`, and the library is annotated for the trim/AOT analyzers (`IsAotCompatible`).
  - `XmlSerializer.IsReflectionEnabledByDefault` (the `XmlNext.Text.Xml.XmlSerializer.IsReflectionEnabledByDefault` switch, as in STJ) is off under Native AOT and, through the package's build targets, for `PublishTrimmed`/`PublishAot`. The trimmer then removes the reflection-based code. Types the context does not describe throw `NotSupportedException`.
  - With a project reference instead of the package, set `<RuntimeHostConfigurationOption Include="XmlNext.Text.Xml.XmlSerializer.IsReflectionEnabledByDefault" Value="false" Trim="true" />`.
  - `samples/XmlNext.Text.Xml.AotSample` is a Native AOT round-trip check: `dotnet publish -c Release -r win-x64`, then run the executable.
  - The context must be the options' resolver (directly, or through `Combine`, `WithAddedModifier` or `TypeInfoResolverChain`): a custom resolver that wraps a context does not pass on its converters.

## SOAP envelopes (XmlNext.Text.Xml.Soap)

`XmlNext.Text.Xml.Soap` is a separate library for SOAP 1.1 and 1.2 envelopes (document/literal). It handles the envelope XML only, not HTTP. Header and body content is serialized by XmlNext.Text.Xml with the usual attributes.

```csharp
// Envelope with typed and raw header blocks
var envelope = new SoapEnvelope<GetQuote>(new GetQuote { Symbol = "MSFT" }, SoapVersion.Soap12);
envelope.Headers.Add(new AuthHeader { User = "u" }, mustUnderstand: true);
string xml = SoapSerializer.Serialize(envelope);

var options = new SoapSerializerOptions();
options.KnownHeaders.Add<AuthHeader>();            // read as SoapHeaderBlock<AuthHeader>; others stay XML
SoapEnvelope<GetQuoteResponse> response = SoapSerializer.Deserialize<GetQuoteResponse>(responseXml, options);
// a fault in the body throws SoapFaultException (read SoapEnvelope<SoapFault> to get it as the body)

// Message contracts: one class describes the whole envelope
public class QuoteRequest
{
    [SoapHeader(MustUnderstand = true)] public AuthHeader? Auth { get; set; }
    [SoapHeader(Name = "TraceId", Namespace = "urn:trace")] public string? TraceId { get; set; }
    [SoapBody] public GetQuote? Request { get; set; }
}

string request = SoapSerializer.SerializeMessage(new QuoteRequest { ... });
QuoteRequest back = SoapSerializer.DeserializeMessage<QuoteRequest>(request);
```

- **Versions:** SOAP 1.1 and 1.2. Reading detects the version from the envelope namespace; writing uses `SoapEnvelope.Version` or `SoapSerializerOptions.Version`. The envelope prefix is `soap` by default (`EnvelopePrefix`).
- **Header blocks:** every header is a value written and read by its converter, like any other value: `SoapHeaderBlock<T>` holds the value and the SOAP attributes (`mustUnderstand`, `actor`/`role`, `relay`), which the SOAP library writes on the element; the converter of `T` writes the content. `SoapRawHeaderBlock` keeps a block as XML (written back as it is).
  - **Your own converter:** put `[XmlConverter]` on the header type, or add the converter to `SoapSerializerOptions.SerializerOptions.Converters`; it is used for envelope blocks and message contract members alike (WS-Security and WS-Addressing included).
  - **Element name:** the root of the type's contract (`[XmlRoot]`), or a name given to the block: `new SoapHeaderBlock<string>("abc", "TraceId", "urn:trace", prefix: "t")`, which needs only the converter.
  - **Reading:** `KnownHeaders.Add<T>()` (matched by the contract's root name) or `KnownHeaders.Add<T>(localName, namespace)` (blocks keep the element's name and prefix, so they are written back the same). Other blocks are kept as XML.
  - **Repeated headers:** as System.Xml reads repeated elements, a message contract member takes the first one and skips the others (an `XmlException` with `AllowDuplicateElements = false`, as in `XmlSerializerDefaults.Strict`); an envelope keeps every block, and `Headers.GetValue<T>()` returns the first.
  - Blocks marked `mustUnderstand` that the reader does not know and that target this node: by default, reading a message contract faults (as WCF does; its own headers, `KnownHeaders` and WS-Addressing headers are understood) and a `SoapEnvelope<T>` keeps them as raw blocks. `MustUnderstandHandling = Throw` or `Ignore` sets one behavior for both.
- **Faults:** `SoapFault` covers both versions: code with subcodes, reasons with `xml:lang`, node, actor/role, and details.
  - Details are typed through `GetDetail<T>` / `AddDetail<T>`.
  - The standard codes are version neutral: `Sender` is written as `Client` in SOAP 1.1, and `Receiver` as `Server`.
- **Constants:** `SoapNamespaces` has the SOAP namespaces as strings and as UTF-8 (`u8`) properties, like `XmlNamespaces`.
- **Streaming:** the `Stream` and `PipeWriter` / `PipeReader` overloads flush as they write and read as input arrives, so a large body is never held in memory as text.
- **Converters:** envelopes, faults and message contracts are written by `XmlConverter`s. `SoapEnvelope<TBody>` and `SoapFault` can be members of your own types (the version comes from the member's namespace, or `Version`); add `new SoapConverterFactory(soapOptions)` to `XmlSerializerOptions.Converters` for other SOAP options, or a `SoapEnvelopeConverter<TBody>` per body type for Native AOT. A converter for `SoapFault` in `Converters` replaces the built-in one.
- **Native AOT:** pass the context's contracts (`XmlTypeInfo<T>` overloads, `KnownHeaders.Add(context.AuthHeader)`, or `SerializerOptions = context.Options`).
  - `[SoapHeader]`/`[SoapBody]` are part of the generated metadata, so message contracts listed in the context need no reflection.
  - Overloads without a contract use `SerializerOptions`, falling back to the reflection-based defaults.

### WCF contracts: message contracts, service contracts, actions

Message and service contracts written for WCF, or generated by dotnet-svcutil, are used unchanged. System.ServiceModel is not referenced: its attributes are read by name (reflection) or translated by the source generator.

```csharp
[ServiceContract(Namespace = "urn:bank")]
public interface IBankService
{
    [OperationContract] TransferResponse Transfer(TransferRequest request);
    [OperationContract(IsOneWay = true)] void Audit(string entry);
}

[MessageContract(WrapperName = "Transfer", WrapperNamespace = "urn:bank")]
public class TransferRequest
{
    [MessageHeader(MustUnderstand = true)] public string? Session;
    [MessageHeaderArray] public string[]? Tags;          // one header block per item
    [MessageBodyMember(Order = 1)] public Account? From;
    [MessageBodyMember(Order = 2)] public decimal Amount;
}

[XmlSerializable(typeof(IBankService))]                  // the operations' types are generated too
internal partial class BankContext : XmlSerializerContext { }

SoapOperation transfer = BankContext.Default.IBankService.FindOperation("Transfer")!;
// transfer.Action == "urn:bank/IBankService/Transfer", transfer.ReplyAction == ".../TransferResponse"
var addressing = WsAddressingHeaders.CreateRequest(transfer, new Uri("https://bank.example/svc"));
string xml = SoapSerializer.SerializeMessage(request);  // headers, then <Transfer xmlns="urn:bank"><From>…</From><Amount>…</Amount></Transfer>
```

- **Message contracts** (`[MessageContract]`, or `[SoapMessageContract]` with `[SoapHeader]`, `[SoapHeaderArray]` and `[SoapBody]`) have WCF's layout:
  - The body parts are wrapped in one element (the type name, or `WrapperName` / `WrapperNamespace`) unless `IsWrapped = false`. They are sorted by `Order`, then by name.
  - Headers and parts are named after their members unless they set `Name`. Their namespace, and the wrapper's, default to the namespace of the service contract that uses the message (`http://tempuri.org/` otherwise).
  - Members that are not marked are not part of the message. Two headers, or two parts, with the same name are rejected (as WCF does), also across base and derived classes.
  - Headers are written in WCF's order: by namespace, then name. Parts by `Order`, then name.
  - With WCF's `[XmlSerializerFormat]` rules, a part's System.Xml.Serialization attributes apply (as dotnet-svcutil generates them): `[XmlElement]` (name, namespace, `Form`, `DataType`, `IsNullable`; on an array, repeated elements without a wrapper), `[XmlArray]` / `[XmlArrayItem]`; on headers, `DataType` and `IsNullable` (a header's `[XmlElement]` may not rename it, as in WCF). A null part or header is written as `xsi:nil` when it is nillable (`IsNullable`, or a `Nullable<T>`), and left out otherwise. Unknown parts and headers are ignored when reading.
- **Service contracts:** list a `[ServiceContract]` interface on a context (`[XmlSerializable(typeof(IBankService))]`) to get a `SoapServiceContract` property named after it; or call `SoapServiceContract.FromType(typeof(IBankService))` (reflection).
  - Each `SoapOperation` has its `Action` and `ReplyAction` (WCF's defaults: `{namespace}/{contract}/{operation}` and that plus `Response`), `IsOneWay`, the request and reply message contract types, the parameter and return types, and `[XmlSerializerFormat]`'s style. A contract without a namespace gets `urn:{contract}/{operation}`; `ReplyAction = "*"` (as dotnet-svcutil writes for ASMX services) means the reply carries no action.
  - `Faults` lists the operation's `[FaultContract]`s as `SoapFaultContract` (detail type, `Action`, `Name`, `Namespace`, with WCF's defaults: `{operation action}{Name}`, `{DetailType}Fault`, the contract namespace); `FindFault(typeof(TDetail))` finds one.
  - A method and its `…Async` (or `Begin…`/`End…`) twin with the same operation name are one operation, as in WCF; operations are in declaration order.
  - Message contract members marked `[MessageHeader]` / `[MessageBodyMember]` (or the Soap attributes) are parts even when non-public.
  - Operation names follow WCF: `Name`, or the method name without the `Async` suffix of a task-returning method (or the `Begin` prefix of an asynchronous pattern pair).
  - `WsAddressingHeaders.CreateRequest(operation)` and `CreateReply(operation)` set the actions. Find the operation of an incoming request with `FindOperationByAction`.
- **Operations without message contracts:** `SoapSerializer.SerializeRequest(operation, parameters)` / `DeserializeRequest` and `SerializeReply(operation, result, parameters)` / `DeserializeReply` write and read an operation's messages as WCF's XmlSerializer format does (an operation with a message contract uses it instead). Parameter values are given in method order.
  - The request is `<{Name} xmlns="{contract namespace}">` with the In and `ref` parameters; the reply is `<{Name}Response>` with the return value (`{Name}Result`), then the `ref` and `out` parameters. `[MessageParameter(Name = ...)]` renames a part. As in WCF, System.Xml.Serialization attributes on parameters and return values are not used (use a message contract for those). Document style puts the parts in the contract namespace; RPC style in none.
  - `SoapOperation.Parameters` / `ReturnParameter` describe them (`SoapParameter`: name, type, direction, attributes). A generated context's operations carry its options (`SoapOperation.SerializerOptions`), so no reflection is used.
  ```csharp
  SoapOperation add = MyContext.Default.ICalculator.FindOperation("Add")!;
  string request = SoapSerializer.SerializeRequest(add, [2, 3]);   // <Add xmlns="urn:calc"><a>2</a><b>3</b></Add>
  object?[] values = SoapSerializer.DeserializeRequest(add, request);
  string reply = SoapSerializer.SerializeReply(add, 5);            // <AddResponse xmlns="urn:calc"><AddResult>5</AddResult></AddResponse>
  ```
- **Without System.ServiceModel:** `[SoapServiceContract]`, `[SoapOperationContract]` (with `Style` for RPC), `[SoapFaultContract]` and `[SoapMessageParameter]` are XmlNext.Text.Xml.Soap's counterparts of WCF's `[ServiceContract]`, `[OperationContract]`, `[FaultContract]` and `[MessageParameter]`, with the same properties and defaults; their operations use the XmlSerializer rules (as with `[XmlSerializerFormat]`), or DataContractSerializer's with `[SoapDataContractFormat]` on the interface or the operation (WCF's `[DataContractFormat]`; `Style` stays on `[SoapOperationContract]`). dotnet-xmlgen generates contracts with them (see below).
- **Known types:** WCF's `[ServiceKnownType(typeof(Circle))]` or `[SoapServiceKnownType(typeof(Circle))]` on the interface (every operation) or an operation lets its parameters, return value, message contract members and fault details declared as a base class hold that type, written with `xsi:type` (DataContractSerializer's name under its rules). `SoapOperation.KnownTypes` lists them, and the source generator emits and registers them. Only the `typeof` form: WCF's method-name form (`[ServiceKnownType("GetKnownTypes")]`) is not supported, and members typed `object` do not use them.
- **WCF's default format:** operations of a contract without `[XmlSerializerFormat]` (WCF uses DataContractSerializer for them) are written and read with DataContractSerializer's rules: their parameters, return values, and message contracts' headers and parts (null as `xsi:nil`, `[DataContract]` names and namespaces, `ArrayOf…` collections). `SerializeMessage` / `DeserializeMessage` on their own keep XmlSerializer's rules.
- **Not included:** sending messages (no client or HTTP), and SOAP encoding (`OperationFormatUse.Encoded`).

### WS-Security (XmlNext.Text.Xml.Soap.Security namespace)

The `wsse:Security` header of OASIS Web Services Security 1.0: a `UsernameToken` (UsernameToken Profile 1.0, text or digest password, nonce, created) and a `wsu:Timestamp`. Signatures and encryption are not included.

```csharp
envelope.Headers.AddWsSecurity(WsSecurityHeader.Create("user", "secret"));        // mustUnderstand, 5-minute timestamp
envelope.Headers.AddWsSecurity(WsSecurityHeader.Create("user", "secret", WsPasswordType.Digest));

// Receiving
var options = new SoapSerializerOptions();
options.KnownHeaders.AddWsSecurity();                                              // read as SoapHeaderBlock<WsSecurityHeader>
SoapEnvelope<GetQuote> request = SoapSerializer.Deserialize<GetQuote>(xml, options);
if (WsSecurityHeader.TryGet(request.Headers, out WsSecurityHeader? security))
{
    security.Validate();                                                           // timestamp / token age, clock skew
    bool ok = security.UsernameToken!.VerifyPassword(LookUpPassword(security.UsernameToken.Username));
}
// WsSecurityException.ToFault(version) builds the wsse:FailedAuthentication / MessageExpired / ... fault
```

- **Converters:** `WsSecurityHeaderConverter` writes the header's content; the timestamp and the token are written by the converters of `WsTimestamp` and `WsUsernameToken` in the options (`WsTimestampConverter`, `WsUsernameTokenConverter`). Add your own converter for any of the three to `SerializerOptions.Converters` to change its layout, for example a token without a password.
- **Message contracts:** a `[SoapHeader(MustUnderstand = true)] public WsSecurityHeader? Security { get; set; }` member works too, and is read without registration.
- **Replays:** with `NonceCache = new WsNonceCache()` (one instance for the service, or your own `IWsNonceCache` over a shared store for a farm), `Validate` requires a nonce and a Created time, and refuses a nonce seen before (user name and nonce) within the token's lifetime plus twice the clock skew. Entries expire on their own; a full cache (`MaxEntries`, 100,000) refuses new tokens rather than forgetting live ones.

### WS-Addressing (XmlNext.Text.Xml.Soap.Addressing)

`WsAddressingHeaders` holds the message addressing properties: `Action`, `To`, `MessageID`, `RelatesTo`, `From`, `ReplyTo` and `FaultTo`, plus reference parameters. It supports WS-Addressing 1.0 (`http://www.w3.org/2005/08/addressing`) and the August 2004 submission, chosen per message. It lives in XmlNext.Text.Xml.Soap; no extra package is needed.

```csharp
// Sending: Action and To are mustUnderstand, a new MessageID, an anonymous ReplyTo (as WCF writes them)
var addressing = WsAddressingHeaders.CreateRequest("urn:GetQuote", new Uri("https://example.com/quotes"));
// var addressing = WsAddressingHeaders.CreateRequest(action, to, WsAddressingVersion.WsAddressingAugust2004);
addressing.ApplyTo(envelope.Headers);                                   // one header block per property
envelope.Headers.AddWsSecurity(WsSecurityHeader.Create("user", "secret"));

// Receiving
var options = new SoapSerializerOptions();
options.KnownHeaders.AddWsAddressing();                                  // typed blocks: mustUnderstand Action/To do not fault
SoapEnvelope<GetQuote> request = SoapSerializer.Deserialize<GetQuote>(xml, options);
WsAddressingHeaders? received = WsAddressingHeaders.Read(request.Headers); // version detected from the namespace

// Replying: To = ReplyTo (with its reference parameters), RelatesTo = the request's MessageID
var response = new SoapEnvelope<GetQuoteResponse>(result);
received!.CreateReply("urn:GetQuoteResponse").ApplyTo(response.Headers);
// Faults: received.CreateFaultReply() (FaultTo, the fault action); WsAddressingException.ToFault(version)
```

- **Migrating from the ServiceModel `MessageAddressingHeaders`:**
  - `EndpointAddress` is `WsEndpointReference`, and `UniqueId` is a string. `CreateMessageId(Guid)` gives WCF's `urn:uuid:` form.
  - `MapToMessageHeaders(message)` is `ApplyTo(headers)`.
  - `MessageVersion` / `Namespace` are `Version`.
  - The Security header is added next to the addressing headers, so a combined class is not needed.
- **Message contracts:** a `[SoapHeader] public WsAddressingHeaders? Addressing { get; set; }` member is written as the separate header blocks, and is read without registration.
- **Converters:** the headers are typed blocks named `wsa:…`: `Action`, `MessageID` and `To` as `string`, `RelatesTo` as `WsRelatesTo` (`WsRelatesToConverter`), `From`, `ReplyTo` and `FaultTo` as `WsEndpointReference` (`WsEndpointReferenceConverter`, which takes the version from the element's namespace). A converter for either type in `SerializerOptions.Converters` replaces the built-in one, also for `WsAddressingHeaders` message contract members.
- **Source generation:** message contracts with `WsSecurityHeader` / `WsAddressingHeaders` members can be listed in an `XmlSerializerContext` (Native AOT). `WsSecurityHeader` gets a contract that uses its converter; `WsAddressingHeaders` gets none, since the SOAP library expands it into blocks written by the converters of their values.
- **Anonymous:** `WsEndpointReference.CreateAnonymous()` is written as the anonymous address of the version being written.
- **Not included:** checking a `DuplicateMessageID` (a cache). The HTTP `SOAPAction` / `action` parameter is set by `SoapClient` (XmlNext.Text.Xml.Soap.Http).

### WS-Security signatures (X.509)

`WsSecuritySignature` signs and checks envelopes as WSS 1.0/1.1 and the X.509 Token Profile describe them (as WCF's certificate message security does), with XmlNext.Text.Xml.Security's native signatures:

```csharp
var sign = new WsSignatureOptions(clientCertificate) { TokenReference = WsTokenReference.BinarySecurityToken };
byte[] signedEnvelope = WsSecuritySignature.Sign(envelopeBytes, sign);

var verify = new WsSignatureVerificationOptions();
verify.TrustedCertificates.Add(partnerCertificate);
WsSignatureVerificationResult result = WsSecuritySignature.Verify(signedEnvelope, verify);
if (!result.IsValid) { /* result.Error */ }
```

- **What is signed:** the Body, the `wsu:Timestamp` (added, with a 5-minute lifetime, when the Security header has none) and every other header block (`SignAllHeaders`, as WCF does; or only those in `SignedHeaders`). The verifier requires every header present to be signed (`RequireSignedHeaders`, default true; turn it off for partners that sign only the Body and Timestamp, as WSS4J does by default, and list the headers you need in `RequiredSignedHeaders`). Signed headers carry a `wsu:Id` attribute: a header type read with `UnmappedMemberHandling.Disallow` must allow it, and one with an `[XmlAnyAttribute]` member receives it. Each gets a `wsu:Id`. Exclusive C14N and SHA-256 (rsa-sha256 or ecdsa-sha256).
- **Token references:** `BinarySecurityToken` (the certificate is in the message), `IssuerSerial`, `Thumbprint` (ThumbprintSHA1, WSS 1.1) and `SubjectKeyIdentifier`; the last three name a certificate the receiver already has.
- **Trust:** a certificate is used only if it is one of `TrustedCertificates`, or `ValidateCertificate` accepts it (your chain, issuer and usage check for certificates sent in the message). Issuer/serial, thumbprint and SKI references are looked up in `TrustedCertificates` only.
- **Checks:** the signature, then that the envelope's own Body and Timestamp (and `RequiredSignedHeaders`) are among the signed elements, which defeats signature wrapping (a signed Body moved elsewhere, a new one in its place); duplicated parts are refused; then the timestamp (`ClockSkew`, 5 minutes; xsd:dateTime only). SHA-1 needs `AllowSha1`. Malformed or hostile messages give an invalid result, not an exception.
- **Not included:** encryption, SAML tokens, WS-SecureConversation, signature confirmation, and replay detection: a signed message can be replayed until its timestamp expires (keep lifetimes short, or record the signature values you have seen), and a client does not tie a signed reply to its request.

## Canonicalization (XmlNext.Text.Xml.Security)

`XmlCanonicalizer` writes the canonical form (UTF-8) of a document or of an element's subtree, natively on XmlNext.Text.Xml's DOMs: no System.Xml DOM and no System.Security.Cryptography.Xml.

```csharp
byte[] canonical = XmlCanonicalizer.Canonicalize(xml, XmlCanonicalizationMethod.Exclusive10);

using XmlDocument document = XmlDocument.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true });
XmlElement body = document.RootElement.EnumerateDescendants().First(e => e.LocalName == "Body");
byte[] subset = XmlCanonicalizer.Canonicalize(body, XmlCanonicalizationMethod.Exclusive10, inclusiveNamespacePrefixes: ["soap"]);
```

- **Methods:** Canonical XML 1.0 and 1.1 and Exclusive XML Canonicalization 1.0, each with or without comments (`XmlCanonicalizationMethod`); `GetAlgorithm` / `TryGetMethod` map them to the W3C algorithm URIs. Exclusive canonicalization takes an InclusiveNamespaces PrefixList (`#default` for the default namespace).
- **Inputs:** text or bytes (parsed with whitespace, comments and processing instructions), a read-only `XmlDocument` or `XmlElement`, or a mutable `XmlDocumentNode` or `XmlElementNode`. A read-only document must have been parsed with `PreserveWhitespace = true` (and its comments, for the methods with comments): canonicalization refuses one that lost them, since its canonical form would differ from the text's.
- **Element subsets:** an element is canonicalized as a document subset. The inclusive methods render its ancestors' namespaces on it, and it inherits their xml:* attributes: all of them in 1.0; xml:lang, xml:space and a joined xml:base in 1.1. Exclusive canonicalization renders only the namespaces an element uses.
- **Not processed:** DOCTYPEs (the parser refuses them by default), so DTD default attributes and entity declarations are not part of the canonical form. XPath-selected node sets other than an element's subtree are not supported.
- **Checked against .NET:** documents and every element subset of them, on both DOMs and from text, give the same bytes as System.Security.Cryptography.Xml's transforms; Canonical XML 1.1 (which .NET does not implement) is checked against the W3C rules.

## XML signatures (XmlNext.Text.Xml.Security)

`XmlSigner` signs a mutable document (`XmlDocumentNode`); `XmlSignatureVerifier` checks signatures in a read-only `XmlDocument`. Both are native (XmlNext.Text.Xml's DOMs and canonicalizer), and interoperate with .NET's `SignedXml` both ways.

```csharp
// Sign: an enveloped signature over the whole document, with the certificate in KeyInfo.
XmlDocumentNode document = XmlDocumentNode.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true });
XmlSigner.SignDocument(document, XmlSignatureKey.FromCertificate(signingCertificate));

// Or elements by Id (Id, ID, id or wsu:Id attributes).
XmlSigner.Sign(document.DocumentElement!, [XmlSignatureReference.Element("body"), XmlSignatureReference.Element("ts")], key);

// Verify with a key you trust, then check that what you use is what was signed.
using XmlDocument received = XmlDocument.Parse(bytes, new XmlDocumentOptions { PreserveWhitespace = true });
XmlSignatureVerifier.TryFindSignature(received, out XmlElement signature);
X509Certificate2 sent = XmlSignatureVerifier.GetCertificates(signature)[0]; // validate it (chain, issuer) first
XmlSignatureVerificationResult result = XmlSignatureVerifier.Verify(signature, XmlSignatureKey.FromCertificate(sent));
bool bodySigned = result.IsValid && result.SignedElements.Any(e => e.LocalName == "Body");
```

- **Algorithms:** RSA (PKCS#1 v1.5), ECDSA and HMAC with SHA-256, SHA-384 and SHA-512; digests SHA-256, SHA-384, SHA-512. SHA-1 (rsa-sha1, hmac-sha1, sha1 digests, as WCF's Basic256 suite uses) is refused when verifying unless `XmlSignatureVerificationOptions.AllowSha1` is set; signing uses SHA-256 unless asked otherwise.
- **References:** the document (`URI=""`) or elements by Id (`URI="#id"`), with the enveloped-signature transform and one canonicalization (any of the six; Exclusive C14N by default, with its PrefixList). Same-document references never include comments, as the specification says.
- **Safe by default:** the key is the caller's (a certificate in KeyInfo is returned by `GetCertificates`, not trusted); SignedInfo is checked before any reference is digested; XPath, XSLT and other transforms, external references, duplicate Ids, HMAC output truncation and more than `MaxReferences` references make a signature invalid. `SignedElements` lists what the signature covers: check that the elements you use are among them (signature wrapping).
- **Signing in place:** the Signature element is added before the digests are computed, so what is signed is canonicalized in its final context; a failure (an unknown Id) leaves the document as it was. `XmlSignatureOptions` sets the prefix (`ds` by default), the SignedInfo canonicalization, an Id, and the KeyInfo content (the certificate by default, or your own, such as a WS-Security SecurityTokenReference).
- **Interop with .NET's SignedXml:** use Exclusive XML Canonicalization (the default). With the inclusive methods, SignedXml differs from the specification in two places that this library follows: it does not carry xml:* attributes (xml:lang, xml:space) of ancestors into what is signed, and for SignedInfo it only adds the namespaces in scope at the document element, so a signature under a nested element whose ancestors declare namespaces does not match.

## XSLT (XmlNext.Text.Xml.Xsl)

`XsltStylesheet` runs XSLT 1.0 stylesheets on XmlNext.Text.Xml's documents, natively (no System.Xml.Xsl): the counterpart of `XslCompiledTransform`. Load a stylesheet once; it is immutable and can transform on several threads at once.

```csharp
XsltStylesheet stylesheet = XsltStylesheet.Load(File.ReadAllText("report.xsl"));

using XmlDocument input = XmlDocument.Parse(xml, new XmlDocumentOptions { PreserveWhitespace = true });
string html = stylesheet.TransformToString(input, new XsltArguments().AddParameter("title", "Orders"));
stylesheet.Transform(input, outputStream);                       // encoded as xsl:output says (UTF-8 by default)
XmlDocumentNode result = stylesheet.TransformToDocument(input);  // the result tree, to change or query
```

- **Language:** all of XSLT 1.0: template rules with modes, priorities and import precedence, named templates and parameters, variables and result tree fragments, `xsl:import` / `xsl:include` / `xsl:apply-imports`, keys, `xsl:number`, sorting, `format-number` with decimal formats, attribute sets, namespace aliases, `xsl:strip-space` / `xsl:preserve-space`, `xsl:message`, simplified stylesheets, and forwards-compatible processing with `xsl:fallback`. Compiled to instructions on XmlNext.Text.Xml's XPath engine.
- **Input and output:** the read-only `XmlDocument` or the mutable `XmlDocumentNode`; output to a `Stream`, a `TextWriter`, a string, a `Utf8XmlWriter` (whose settings then decide the format) or a new `XmlDocumentNode`. The xml, html and text methods, with `indent`, `omit-xml-declaration`, `standalone`, `doctype-public` / `doctype-system`, `cdata-section-elements`, `encoding` (characters it cannot encode become character references) and `disable-output-escaping`.
- **Arguments:** `XsltArguments.AddParameter` (strings, numbers, booleans, documents and nodes), `AddExtensionObject` (your methods called as `prefix:Method(...)`, matched by name and number of arguments; reflection, so not for trimmed or AOT apps), and `OnMessage` for `xsl:message`.
- **Nothing outside the stylesheet is read unless you say so:** `xsl:import`, `xsl:include` and `document()` load only through `XsltOptions.ResolveDocument` (your function from an absolute URI to a stream, resolved against `XsltOptions.BaseUri`), and `document()` also needs `EnableDocumentFunction` (off by default, as in `XsltSettings`). Documents are limited to `MaxDocumentSize` (64 MB), and recursion to `MaxDepth` (3,000 template calls) or the thread's stack, whichever comes first, with an `XsltException` rather than a crash.
- **Differences from XslCompiledTransform:** no `msxsl:script` and no `msxsl:` functions; a result tree fragment can be used as a node-set (as in XSLT 1.1 and later); no `namespace::` axis; text sorts use the invariant culture unless `lang` names one; `generate-id()` values differ (they are unique within a transformation, as the recommendation asks).
- **Tests:** `XsltCompatibilityTests` runs about 20 stylesheets covering the language with both processors and compares the results; `XsltFeatureTests` covers imports, `document()`, parameters, extension objects, messages, the output methods and errors against XslCompiledTransform where it applies.
- **XSLT 2.0 and 3.0 (in progress):** a stylesheet whose version is 2.0 or more runs on the XPath 3.1 engine (`XPath3Expression`'s), so all of XPath 3.1 is available (typed values, regular expressions, dates, maps, arrays, JSON, higher-order functions); 1.0 stylesheets keep the XPath 1.0 engine and XslCompiledTransform's results. Done so far: `xsl:function` (typed parameters and results), `xsl:for-each-group` (group-by, group-adjacent, group-starting-with, group-ending-with, composite keys, sorted groups), `xsl:analyze-string` with `regex-group()`, `xsl:sequence`, `as` types on variables, parameters, templates and functions, temporary trees, `xsl:next-match`, tunnel parameters, `xsl:perform-sort`, `xsl:document`, `xsl:namespace`, `xsl:result-document` (secondary results go to `XsltArguments.OpenResultDocument`), character maps, `xsl:mode on-no-match`, `[xsl:]xpath-default-namespace`, `use-when`, `doc()` / `unparsed-text()` (through the resolver), `system-property()` and friends. Errors carry the specification's code in `XsltException.ErrorCode`. XSLT 3.0 control: text value templates (`expand-text`), `xsl:iterate` with `xsl:next-iteration` / `xsl:break` / `xsl:on-completion`, `xsl:try` / `xsl:catch` (with the `$err:*` variables; the failed part's output is discarded), `xsl:where-populated`, `xsl:on-empty` / `xsl:on-non-empty`, `xsl:assert` and `xsl:evaluate`. XSLT 3.0 data: `xsl:map` / `xsl:map-entry`, the `json` and `adaptive` output methods (the principal result is serialized as a sequence; transform to a string, stream or text writer, since there is no tree), `xsl:accumulator` with `accumulator-before()` / `accumulator-after()`, `xsl:merge` (several sources, `sort-before-merge`, `current-merge-group()` / `current-merge-key()`) and `xsl:source-document` (streamable="no"); `xsl:result-document` takes the json and adaptive methods too, and `xsl:evaluate` can call stylesheet functions. Extension objects work in 2.0+ stylesheets as well: a function in a namespace that is not reserved and has no stylesheet function of that name and arity calls the object added for the namespace, with XPath 3.1 values converted to .NET types (and `XPathSequence` / `XPathItem` for anything else); a missing one is XPST0017 when it is called, so `function-available()` can guard it. Not supported: schema awareness, streaming, packages.

## HTTP (XmlNext.Text.Xml.Http)

`XmlNext.Text.Xml.Http` (net10.0, net11.0) is the counterpart of System.Net.Http.Json: the same methods, with `Xml` in place of `Json`.

```csharp
using System.Net.Http.Xml;

Order? order = await client.GetFromXmlAsync<Order>("orders/7");
Order? fast = await client.GetFromXmlAsync("orders/7", AppXmlContext.Default.Order); // source-generated contract

using HttpResponseMessage response = await client.PostAsXmlAsync("orders", order);
Receipt? receipt = await response.Content.ReadFromXmlAsync<Receipt>();

await foreach (Order? item in client.GetFromXmlAsAsyncEnumerable<Order>("orders"))  // items as they arrive
{
}

var content = XmlContent.Create(order, MediaTypeHeaderValue.Parse("text/xml"));    // application/xml; charset=utf-8 by default
```

- **Methods:** `GetFromXmlAsync`, `DeleteFromXmlAsync`, `PostAsXmlAsync`, `PutAsXmlAsync`, `PatchAsXmlAsync`, `GetFromXmlAsAsyncEnumerable` on `HttpClient`; `ReadFromXmlAsync` and `ReadFromXmlAsAsyncEnumerable` on `HttpContent`; `XmlContent`. Each takes options, an `XmlTypeInfo<T>`, or (for reading) a `Type` with options or with a source-generated context.
- **Streaming:** request bodies are written as they are serialized, and response bodies are read as they arrive (see "Streaming large documents").
- **Asks for XML:** unlike System.Net.Http.Json, requests carry `Accept: application/xml, text/xml;q=0.9` unless `DefaultRequestHeaders.Accept` is set. Servers that negotiate (ASP.NET Core among them) otherwise answer with their default format, usually JSON.
- **Encodings:** the XML's own encoding (byte order mark or declaration) wins, as with System.Xml's readers. A body that declares none is read in the charset of the `Content-Type`. Request bodies are always UTF-8; `XmlContent` rejects a media type with another charset.
- **As in System.Net.Http.Json:** an error status throws `HttpRequestException`; `HttpClient.Timeout` covers reading the body (the async enumerable methods: the headers only); bodies over `MaxResponseContentBufferSize` are rejected; the content type of a response is not checked.
- **Non-generic serializer overloads:** the core library gained `XmlSerializer` overloads with a non-generic `XmlTypeInfo`, and with a `Type` and an `XmlSerializerContext`, as System.Text.Json has; frameworks that know the type only at run time use them.

## ASP.NET Core (XmlNext.Text.Xml.AspNetCore)

`XmlNext.Text.Xml.AspNetCore` (net10.0, net11.0) is the counterpart of ASP.NET Core's System.Text.Json support, for minimal APIs and MVC.

```csharp
builder.Services.ConfigureHttpXmlOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppXmlContext.Default));

app.MapGet("/orders/{id}", (int id) => XmlResults.Xml(orders.Find(id)));                    // application/xml
app.MapPost("/orders", (XmlBody<Order> order) => XmlResults.Xml(orders.Add(order.Value!), statusCode: 201));
app.MapPost("/raw", async (HttpContext context) =>
{
    Order? order = await context.Request.ReadFromXmlAsync<Order>();
    await context.Response.WriteAsXmlAsync(order);
});

builder.Services.AddControllers().AddXmlNextFormatters();                            // MVC: XML when asked (Accept)
```

- **Minimal APIs:** `XmlResults.Xml(value)` (options, an `XmlTypeInfo<T>`, content type and status code optional) and `XmlResults.Problem(problemDetails)`. Minimal APIs bind `[FromBody]` as JSON only, so an XML body is an `XmlBody<T>` parameter: a content type that is not XML gets 415, a body that does not deserialize 400 (a `BadHttpRequestException`, which Kestrel and IIS answer with its status code). Both describe themselves for OpenAPI (accepts and produces `application/xml`).
- **Request and response:** `HttpRequest.ReadFromXmlAsync` (checks the content type; `HasXmlContentType()`), `HttpResponse.WriteAsXmlAsync` (`application/xml; charset=utf-8` unless given). Bodies stream; the encoding rules are XmlNext.Text.Xml.Http's.
- **MVC:** `AddXmlNextFormatters()` adds `XmlNextInputFormatter` (`application/xml`, `text/xml`, `application/*+xml`) and `XmlNextOutputFormatter` (`application/xml`, `text/xml`, `application/problem+xml`) after the JSON ones, so JSON stays the default, and maps the `xml` format (`[FormatFilter]`). Malformed XML is a model state error (400 with `[ApiController]`), as with JSON.
- **Problem details** (`ProblemDetails`, `ValidationProblemDetails`) are written as RFC 7807 XML, as ASP.NET Core's own XML formatters write them: `<problem xmlns="urn:ietf:rfc:7807">`, the extensions as elements, validation errors in `<MVC-Errors>`.
- **Options:** `XmlOptions.SerializerOptions`, configured with `ConfigureHttpXmlOptions` (or `AddXmlNextFormatters(o => ...)`), for every part. For Native AOT, put a source-generated context in its resolver chain.
- **Compared with ASP.NET Core's `AddXmlSerializerFormatters`:** no System.Xml, streaming both ways (System.Xml's formatters buffer the body), AOT through source generation, and the same attributes on the models.

## SOAP over HTTP (XmlNext.Text.Xml.Soap.Http)

`SoapClient` (net10.0, net11.0) calls a service contract's operations with an `HttpClient`, as WCF's `ClientBase<T>` does over `BasicHttpBinding` / `WSHttpBinding`:

```csharp
var client = new SoapClient(httpClient, ShopContext.Default.IShop, new SoapClientOptions
{
    Endpoint = new Uri("https://shop.example/soap/shop.svc"),
    SerializerOptions = new SoapSerializerOptions { Version = SoapVersion.Soap12 },
    Addressing = WsAddressingVersion.WsAddressing10,               // optional: Action, To, MessageID, ReplyTo
});

int stock = await client.InvokeAsync<int>(ShopContext.Default.IShop.FindOperation("GetStock")!, ["lamp"]);

object?[] parameters = ["hello world", null];                         // out and ref parameters come back in the array
await client.InvokeAsync("Split", parameters);

try { await client.InvokeAsync("GetStock", ["none"]); }
catch (SoapFaultException<OutOfStock> fault) { Console.WriteLine(fault.Detail.Available); }  // a declared fault
```

- **Messages:** what `SoapSerializer` writes and reads for the operation (message contracts, or the parameters in the operation's wrapper, as WCF's formatters do), streamed both ways.
- **HTTP binding:** POST; SOAP 1.1 sends `text/xml; charset=utf-8` and a quoted `SOAPAction` header, SOAP 1.2 sends `application/soap+xml; charset=utf-8; action="…"`.
- **Faults:** a fault reply throws `SoapFaultException`, or `SoapFaultException<TDetail>` (WCF's `FaultException<TDetail>`) when the operation declares the detail (`[SoapFaultContract]` / `[FaultContract]`). An error status without a SOAP envelope (an error page) throws `HttpRequestException`.
- **One-way operations** complete when the service accepts the request (any success status, usually 202).
- **Signatures (X.509):** `Options.Signature` (`WsSignatureOptions`) signs every request: the Body, a Timestamp and every header block (WS-Addressing and message contract headers included). A UsernameToken goes in the same Security header; add it per request in `OnRequest` (`request.Headers.AddWsSecurity(...)`), since its Timestamp expires. `Options.ReplySignatureVerification` requires signed replies (else `WsSecurityException` with `wsse:FailedCheck`; faults are not checked), and `SoapClientResponse.Signature` says who signed.
- **Header blocks:** `Options.Headers` go on every request (after the WS-Addressing blocks, before a message contract's own headers). `OnRequest` can change a request's blocks and its `HttpRequestMessage` (per-request WS-Security tokens, logging, HTTP headers); `OnResponse` sees the reply's blocks and the HTTP response, and is called for faults before the exception is thrown.
- **MTOM:** `Options.UseMtom = true` sends requests as MTOM packages (`multipart/related`, XOP): `byte[]` and `Memory<byte>` values of at least `MtomThreshold` bytes (1024, as WCF) travel as raw MIME parts instead of base64; MTOM replies are read whatever the setting. MTOM requests cannot be signed (`Signature`). `SoapMtom.CreateAsync` / `ReadAsync` do the same with the envelope API.
- **Message inspectors:** `Options.InspectMessage` gets every whole envelope (a `SoapMessageInspection`: direction, operation, version, `IsFault`, the UTF-8 `Envelope`, and `Properties` shared by a request and its reply), the counterpart of WCF's `IClientMessageInspector`. It may log the message or replace it (`inspection.Envelope = ...`). Requests are inspected after they are written and before they are signed; replies after their signature is checked and before they are read. With an inspector, messages are buffered instead of streamed.
- **As XmlNext.Text.Xml.Http:** `HttpClient.Timeout` covers the reply body, and replies over `MaxResponseContentBufferSize` are rejected.
- **The SOAP library underneath** gained the operation methods over streams with header blocks: `SerializeRequestAsync`, `DeserializeRequestAsync`, `SerializeReplyAsync` and `DeserializeReplyAsync` (header blocks that are not members of the message are added to the given collection). Replies of operations with declared faults throw `SoapFaultException<TDetail>` from every `DeserializeReply` overload.
- **Generated clients:** dotnet-xmlgen writes a client class per WSDL service contract (see "Generated clients" under dotnet-xmlgen).

## SOAP services on ASP.NET Core (XmlNext.Text.Xml.Soap.AspNetCore)

`MapSoapService` (net10.0, net11.0) runs an implementation of a service contract, as CoreWCF's `BasicHttpBinding` / `WSHttpBinding` endpoints do (without message security):

```csharp
builder.Services.AddScoped<IShop, Shop>();                         // class Shop : IShop

app.MapSoapService<IShop>("/shop.svc", ShopXmlContext.Default.IShop, o =>
{
    o.ValidateUsernameToken = (token, http) => ValueTask.FromResult(users.Check(token.Username, token));
});
```

- **Requests:** POST; SOAP 1.1 (`text/xml`, the `SOAPAction` header) or SOAP 1.2 (`application/soap+xml`, its `action` parameter). The operation is the one of the HTTP action (a `wsa:Action` header alone is not used); another content type gets 415. Replies use the request's version.
- **Running the operation:** the `TContract` service from the container (scoped, transient or singleton). Its methods are called through reflection (task-based ones awaited, `ref` / `out` values written back), unless it implements `ISoapService` (XmlNext.Text.Xml.Soap): then the endpoint calls `InvokeAsync(operation, parameters)`, with no reflection. For trimmed and Native AOT applications, use `MapSoapService(pattern, contract, context => service)` with an `ISoapService`.
- **Faults:** a `SoapFaultException` is sent as its fault; a `SoapFaultException<TDetail>` gets its detail added (and the declared fault's action with WS-Addressing). Any other exception is logged and becomes a receiver fault saying the server could not process the request (`IncludeExceptionDetailInFaults` sends its message). An unknown action (unless an operation has `Action = "*"`) and an unreadable request are sender faults; an unknown `mustUnderstand` header is a MustUnderstand fault. HTTP status: 500 for SOAP 1.1; for SOAP 1.2, 400 for sender faults and 500 otherwise. One-way operations answer 202 once the operation has run (WCF answers before), and a failure is a fault.
- **WS-Addressing:** when the request has addressing headers, the reply (or fault) gets `RelatesTo` and the reply action, as WCF does.
- **WS-Security:** `Security` (`WsSecurityValidationOptions`: timestamp and token age, what is required) and `ValidateUsernameToken` (your password check; false gives `wsse:FailedAuthentication`) check the `wsse:Security` header before the operation runs.
- **Signatures (X.509):** `SignatureVerification` (`WsSignatureVerificationOptions`: trusted certificates or your check) makes every request prove its signature before the operation runs (else a `wsse:FailedCheck` fault; requests are read whole, up to `MaxBufferedRequestSize`, 4 MB); `SoapServiceRequest.Signature` says who signed. `ReplySignature` (`WsSignatureOptions`) signs replies and faults. A service that only signs replies does not read signed requests' Security header: set `SignatureVerification` (or `Security`) to accept them.
- **Hooks:** `OnRequest` sees the operation, the parameters and the header blocks, can add reply header blocks, and can fail the request with a `SoapFaultException`.
- **MTOM:** MTOM requests are accepted (read whole, up to `MaxBufferedRequestSize`) and answered with MTOM replies (binary values of at least `MtomThreshold` bytes as parts), except when replies are signed: those, and faults, are plain XML.
- **Message inspectors:** `InspectMessage` (`SoapMessageInspection` plus the `HttpContext`, like WCF's `IDispatchMessageInspector`) sees and may replace each whole request (after its signature check, before it is read; requests are then buffered, up to `MaxBufferedRequestSize`, 4 MB) and each reply or fault (after it is written, before it is signed).
- **WSDL:** `GET /shop.svc?wsdl` (or `?singleWsdl`) answers the service's WSDL 1.1 description, with the request's URL as the address, as WCF's `HttpGetEnabled` does. `PublishWsdl = false` turns it off, and `ConfigureWsdl` changes its settings (SOAP versions, service name, `UsingAddressing`). Another GET gets 405.
- **Generated service bases:** with `--service-bases`, dotnet-xmlgen writes a base class for each WSDL service contract and a `Map…Service<TService>()` extension (see "Generated service bases" under dotnet-xmlgen): the operations are dispatched without reflection.

### WSDL from a service contract

`SoapWsdlExporter` (XmlNext.Text.Xml.Soap) describes a contract as WSDL 1.1 in one document; the endpoint's `?wsdl` uses it, and it works without ASP.NET Core:

```csharp
System.Xml.XmlDocument wsdl = SoapWsdlExporter.GetWsdl(ShopXmlContext.Default.IShop, new SoapWsdlExportOptions { Address = "https://shop.example/shop.svc" });
```

- The types are `XmlSchemaExporter`'s schemas of the messages, with each operation's content options. A port type has the operations, their actions (`wsam:Action`) and declared faults; a binding per SOAP version (1.1 and 1.2 by default) has `soapAction` and the header blocks; the service is written when an address is given.
- Every operation is document/literal. An operation made of parameters is its wrapper elements (`{Name}`, `{Name}Response`); RPC-style parameters are unqualified children, which is the same on the wire. A message contract is its headers (`soap:header`, except the WS-Addressing member) and its wrapper element, its unwrapped parts, or its body member's root element. A fault message is its detail type's root element.
- dotnet xmlgen imports the description back to a contract whose messages are the same on the wire.
- The schemas are written by System.Xml's `XmlSchema.Write`, which uses XmlSerializer, so `GetWsdl` is `[RequiresUnreferencedCode]` / `[RequiresDynamicCode]`. In a trimmed or Native AOT service, check the published description, or set `PublishWsdl = false` and serve a WSDL file.

## Generating models from XML Schema and WSDL (dotnet-xmlgen)

`dotnet-xmlgen` generates XmlNext.Text.Xml models (C#) from XML Schema and WSDL 1.1, like xsd.exe and dotnet-svcutil do for System.Xml and WCF, and exports XML Schema from model types (see below):

```
dotnet tool install -g XmlNext.dotnet-xmlgen
dotnet xmlgen orders.xsd -o Models/Orders.cs -n Contoso.Orders
dotnet xmlgen https://example.com/orders?wsdl -o Services/Orders.cs -n Contoso.Services
```

Or at build time, with the `XmlNext.Text.Xml.Build` package (the generated files go to `obj/` and are compiled with the project; see `samples/XmlNext.Text.Xml.CodeGenSample`):

```xml
<ItemGroup>
  <PackageReference Include="XmlNext.Text.Xml.Build" Version="0.1.0-preview" PrivateAssets="all" />
  <XmlSchema Include="Schemas\orders.xsd" Namespace="Contoso.Orders" />
  <XmlSchema Include="Services\orders.wsdl" Namespace="Contoso.Services" />
</ItemGroup>
```

The metadata (`Namespace`, `ContextName`, `GenerateContext`, `Internal`, `IntegerType`, `DateType`, `DateTimeType`, `OutputFile`) are the command line's options; items with the same `OutputFile` are generated together (schemas that share types). Warnings appear as build warnings. The build is incremental. A file is regenerated when one of its items changes, or any schema or WSDL document they import or include (or that a settings file lists), or the project or the tool. The tool records those files next to the output for the next build (`--dependency-file`).

The generated code:

- **Classes and enums** with XmlNext.Text.Xml's attributes (the XML names stay in the attributes, the C# names are PascalCase), `partial` so they can be extended, with the schema's documentation as `///` comments:
  - optional elements and attributes are nullable (`int?`, `string?`), repeated elements `List<T>`, attributes with a default value are initialized to it (`[DefaultValue]`);
  - complex type extension is inheritance (with `[XmlInclude]` on the base class, so `xsi:type` works), simple content an `[XmlText] Value`, string enumerations enums (`[XmlEnum]` when the C# name differs);
  - a choice is one member with an `[XmlElement(name, typeof(T))]` per option (and a choice identifier enum when options have the same type), `xs:any` a `List<XmlElementNode>`, `xs:anyAttribute` a `System.Xml.XmlAttribute[]`;
  - a type used by exactly one global element gets its `[XmlRoot]`; elements in other namespaces or unqualified ones get `Namespace` / `Form`;
  - a reference to the head of a substitution group is a choice of the group's elements (transitively; not abstract ones, and none when the head blocks substitution), typed as the head's type, with a choice identifier when elements share a type.
- **An `XmlSerializerContext`** listing the root types (and the service contracts), for source generation and Native AOT (`--context Name`, `--no-context`).
- **From a WSDL:** a message contract per message (`GetOrderRequestMessage`: the body is the schema element, headers are `[SoapHeader]` members; RPC style wraps the parts in the operation's element), a service contract interface per port type (`IOrderService`, with XmlNext.Text.Xml.Soap's attributes: actions, reply actions, one-way operations, faults; a synchronous and a task-based method per operation) and the endpoint addresses (`OrderServiceEndpoints`). The generated code needs XmlNext.Text.Xml.Soap, not System.ServiceModel.
- **Options:** `--integer-type long|decimal|BigInteger|string` (xs:integer), `--date-type DateOnly|DateTime` (xs:date), `--date-time-type DateTime|DateTimeOffset` (xs:dateTime), `--internal`, `--wcf` and `--data-contract` (below).
- **Collections, namespaces and existing types** (dotnet-svcutil's `-ct`, `-n` and `-r`):
  - `--collection-type List|Array|Collection|ObservableCollection` sets the type of repeated elements (default `List<T>`; with `--wcf`, choices with an identifier stay arrays unless it is set).
  - `--namespace-map urn:orders=Shop.Orders` (repeatable; `*=Shop.Other` for every other XML namespace, `=Shop.Plain` for none) puts the types of an XML namespace in a C# namespace of their own; the rest, service contracts, clients and the context stay in `--namespace`. Type names stay unique across namespaces, and every file imports every generated namespace. One file holds a block per namespace; with one file per type each file has its type's namespace. Updates keep types where they are: a new type of a newly mapped namespace gets a new block, but types generated before do not move (regenerate with `--overwrite` to move them).
  - `--reference Shared.Models.dll` (repeatable) uses the classes and enums of an assembly that carry `[XmlType(name, Namespace = ...)]` (XmlNext.Text.Xml's or System.Xml's attributes) instead of generating the schema types of that name and namespace; the generated code refers to them by their full names. The assembly is read as metadata (the assemblies next to it are its dependencies); it is not loaded. Not used with `--data-contract`. A generated class that derives from a referenced one gets a warning: the referenced base needs `[XmlInclude]` for `xsi:type`.
  - In settings files: `"collectionType": "Array"`, `"namespaceMappings": { "urn:orders": "Shop.Orders" }`, `"references": ["lib/Shared.Models.dll"]` (relative to the file). MSBuild: `CollectionType` metadata; namespace mappings and references through a settings file as the `XmlSchema` item.
- **`--wcf`:** code that also works with WCF and System.Xml's `XmlSerializer`, like dotnet-svcutil's output, so models can be shared with WCF code during a migration. It uses System.Xml.Serialization attributes on the types, and System.ServiceModel's `[ServiceContract]`, `[OperationContract]`, `[MessageContract]`, `[FaultContract]` and `[XmlSerializerFormat]` on the contracts. WCF does not allow message contracts in RPC style, so RPC operations take the parts as parameters, as dotnet-svcutil writes them (`int Add(int x, int y)`, with `[MessageParameter]` where a name differs). The shapes are ones XmlSerializer supports:
  - optional value types are a value plus an `XSpecified` member;
  - `xs:date` is a `DateTime`;
  - choices with an identifier and list attributes are arrays;
  - `xs:any` is a `System.Xml.XmlElement[]`;
  - `xs:integer` has no `DataType` (BigInteger is not available).

  XmlNext.Text.Xml reads the same attributes and shapes (and the source generator generates them), so both serializers produce the same XML. The contracts need the System.ServiceModel.Primitives package.
- **`--data-contract`:** `[DataContract]` / `[DataMember]` types, as dotnet-svcutil generates them by default, when the schemas are data contracts (schemas DataContractSerializer exported, or written to its rules). The schemas are mapped by .NET's own `XsdDataContractImporter`, so what is a data contract and what it becomes are WCF's decisions; dotnet-xmlgen writes the result in its style: auto-properties, nullable reference types, explicit names (`[DataMember(Name = "Id")]`, `[DataContract(Name, Namespace)]`, `[EnumMember(Value)]`), so renames in the code keep the mapping. Collections are `List<T>` and `Dictionary<TKey, TValue>` where the schema uses the default names, else `[CollectionDataContract]` classes that derive from them; derived types are `[KnownType]`s of their base. `ExtensionData` (`IExtensibleDataObject`) is left out. The types work with XmlNext.Text.Xml (DataContractSerializer's rules, from the attributes) and with DataContractSerializer itself. Schemas that are not data contracts (attributes, choices, ...), or whose data contracts XmlNext.Text.Xml cannot read (`ISerializable`, `IXmlSerializable`), give the usual types, with a warning. Settings files: `"dataContract": true`; MSBuild: `DataContract="true"`. From WSDL, the service contracts use DataContractSerializer's rules too (`[SoapDataContractFormat]`, or no `[XmlSerializerFormat]` with `--wcf`), and WCF's wrapped operations take parameters, as dotnet-svcutil generates them: an `Add` element of `a` and `b` and an `AddResponse` of `AddResult` give `int Add(int a, int b)`. Other operations (headers, bare or RPC messages, wrappers outside the contract's namespace) keep message contracts. Dictionaries need dotnet-xmlgen on .NET 11 (the tool and the MSBuild package use it when it is installed): .NET 10's importer rejects dictionary schemas, and the schemas then fall back, with a warning.
- **Approximations** are reported as warnings: sequences inside choices, repeated sequences of several elements (one list per element), SOAP encoding.

### Generated clients

For each service contract of a WSDL document, dotnet-xmlgen also writes a client: `IOrderService` gets `OrderServiceClient`, a `SoapClient` that implements the contract.

```csharp
builder.Services.AddHttpClient<OrderServiceClient>();               // a typed client: (HttpClient, SoapClientOptions? options = null)

GetOrderResponseMessage reply = await orders.GetOrderAsync(request, cancellationToken);

SoapClientOptions options = OrderServiceClient.CreateDefaultOptions(); // the WSDL's address, SOAP version, WS-Addressing
options.Headers.Add(securityHeader);
var client = new OrderServiceClient(httpClient, options);
```

- **Defaults from the WSDL:** `DefaultEndpoint` (the address of a port that uses the binding), and `CreateDefaultOptions()` with that address, the binding's SOAP version (1.2 for a SOAP 1.2 binding) and WS-Addressing 1.0 when the binding uses it (`wsaw:UsingAddressing`, or WCF's policy assertion). Options passed to the constructor replace them; without an `Endpoint` the requests go to the `HttpClient`'s base address.
- **Methods:** each task-based operation is a public method with a `CancellationToken`. The contract's synchronous methods are implemented explicitly, over the task-based call (they block the calling thread). An operation without a task-based method (WCF RPC operations with `out` parameters) is a public synchronous method.
- **Always regenerated:** the client follows the contract as the code has it (renamed methods and message types included), so it is not updated in place like the models; add members in another `partial` declaration. With one file per type it has its own file.
- **Needs** the XmlNext.Text.Xml.Soap.Http package and the context (none is written with `--no-context`). `--no-clients` (settings `"generateClients": false`, MSBuild `GenerateClients="false"`) leaves them out.

### Generated service bases

With `--service-bases` (settings `"generateServiceBases": true`, MSBuild `GenerateServiceBases="true"`), dotnet-xmlgen also writes the server side of each WSDL service contract: `IOrderService` gets `OrderServiceBase`, an abstract class to derive the service from, and `MapOrderService<TService>()`.

```csharp
public sealed class Orders(OrderStore store) : OrderServiceBase
{
    public override async Task<GetOrderResponseMessage> GetOrderAsync(GetOrderRequestMessage request, CancellationToken cancellationToken) =>
        new() { GetOrderResponse = new() { Order = await store.FindAsync(request.GetOrder.Id, cancellationToken) } };

    public override Task PingAsync(PingRequestMessage request, CancellationToken cancellationToken) => Task.CompletedTask;
}

builder.Services.AddScoped<Orders>();
app.MapOrderService<Orders>("/orders.svc");                         // POST: the operations; GET ?wsdl: the WSDL
```

- **Methods:** each task-based operation is an abstract method with a `CancellationToken` (cancelled when the request is aborted); the contract's methods are implemented over it (the synchronous ones block). An operation without a task-based method (WCF RPC operations with `out` parameters) is an abstract synchronous method.
- **No reflection:** the base implements `ISoapService`, so the endpoint calls the operations directly (trimming and Native AOT); `MapOrderService` uses the context's contract and the `MapSoapService` overload for an `ISoapService`.
- **Always regenerated**, like clients. Off by default: the code then needs the XmlNext.Text.Xml.Soap.AspNetCore package (ASP.NET Core).

### Settings files

`dotnet xmlgen init` takes the same arguments as a generation and saves them as a settings file instead of generating, with every option written out (paths relative to the file, so it can be committed with the schemas):

```
dotnet xmlgen init Schemas/orders.wsdl -o Services -n Contoso.Services     # writes orders.xmlgen.json
dotnet xmlgen orders.xmlgen.json                                          # generates, and later updates, Services/
dotnet xmlgen                                                             # runs every *.xmlgen.json in the directory
```

```json
{
  "inputs": [ "Schemas/orders.wsdl" ],
  "output": "Services",
  "layout": "per-type",
  "namespace": "Contoso.Services",
  "contextName": "ServicesXmlContext",
  "generateContext": true,
  "internal": false,
  "integerType": "long",
  "dateType": "DateOnly",
  "dateTimeType": "DateTime"
}
```

- Inputs can be files, directories (their `.xsd` and `.wsdl` files, so new schemas are picked up) and URLs. `-s` names the file (`init -s config/orders.xmlgen.json`), and `--force` replaces one.
- Options given on the command line override the file's (`dotnet xmlgen orders.xmlgen.json --date-time-type DateTimeOffset`). A missing property takes the default.
- Comments and trailing commas are allowed. Unknown properties and values are errors.
- In MSBuild, an `<XmlSchema Include="orders.xmlgen.json" />` item uses the file's schemas and options, with its output in `obj/`.
- In code: `XmlCodeGenerationSettings.Load(path)`, `Save(path)` and `XmlCodeGenerator.GenerateFiles(settings)`.

### Updating generated models

Running `dotnet xmlgen` again on models it generated before updates them in place rather than recreating them, so the code can be edited like any other:

```
dotnet xmlgen orders.xsd -o Models/Orders.cs -n Contoso.Orders     # one file
dotnet xmlgen orders.xsd -o Models -n Contoso.Orders                # one file per type (--layout single|per-type)
```

```
Updated Models (5 changes):
  Updated Order.ShipTo.
  Added Order.Discount.
  Marked Order.Note [Obsolete] (removed from the schema).
  Added class Discount.
  Updated OrderLine.Price.
```

- **Matched by XML, not by name:** types are matched by their XML type (or root element, service contract, or the member that uses an anonymous type), and members by the element, attribute or SOAP part they map to. Renamed classes, properties and enum types therefore stay renamed; new code refers to them by the new names.
- **Kept:** added members, methods and attributes, `///` comments, member order, formatting, accessors, interfaces, and hand-written files in the directory.
- **Updated:** the mapping attributes (`[XmlElement]`, `[XmlAttribute]`, `[XmlType]`, `[XmlRoot]`, `[XmlInclude]`, `[DefaultValue]`, the SOAP attributes), the base class, `abstract`, operation signatures, and endpoint addresses.
- **.NET types:** a type changed in the code is kept unless the schema changed it too. `Orders.xmlgen.state.json` (`xmlgen.state.json` in a directory) records what was generated, so keep it with the code. Without it, the code's type is kept and a warning is given.
- **New** types and members are inserted after the ones that precede them in the schema. In a directory, a new type gets a file of its own.
- **Removed** types and members get `[Obsolete]`, and members also lose their mapping and get `[XmlIgnore]`, so code that uses them still compiles while you remove them. An enum value is matched by its XML value, so give a renamed enum member its `[XmlEnum("value")]`.
- A generated member you delete comes back on the next run (the schema still has it). The endpoints class is matched by its name.
- `--overwrite` regenerates from scratch. The MSBuild package does this for its files in `obj/`, which are marked `<auto-generated>`.

### Adopting xsd.exe and dotnet-svcutil code

Models generated by xsd.exe or dotnet-svcutil can be taken over once with `--adopt`, and are then updated like dotnet-xmlgen's own:

```
dotnet xmlgen orders.wsdl -o Services/Reference.cs --adopt     # once
dotnet xmlgen orders.wsdl -o Services/Reference.cs --wcf       # every later update (or: dotnet xmlgen init ... --adopt)
```

- **The data types are adopted**: classes with [GeneratedCode] from another tool and [XmlType] or [XmlRoot], and that tool's enums. They are matched to the schema by XML name, so they keep their names (`order`, `customer`), members, and .NET types (arrays, `XSpecified`). They stay compatible with XmlSerializer and WCF (adoption implies `--wcf`).
- **The style is normalized:**
  - properties that only wrap a private field become auto-properties, and the constructor's defaults become initializers;
  - `[Serializable]`, `[DebuggerStepThrough]`, `[DesignerCategory]` and empty `<remarks/>` go;
  - attribute names are shortened, with the usings added;
  - a member without an attribute gets the `[XmlElement("name")]` XmlSerializer gives it.

  Properties with logic (such as `INotifyPropertyChanged`) are left alone.
- **Service contracts, message contracts and clients** (`ClientBase<T>`) are left untouched, because they map operations in dotnet-svcutil's way. The generator then leaves out its own versions, and the types only they use. The same holds for any hand-written type that maps to the same XML as a generated one.
- **Files without nullable annotations** (`#nullable disable`, as such code usually has) get new members without `?` on reference types.

### XML Schema from sample documents (infer)

For documents that come without a schema, `dotnet xmlgen infer` writes one from samples (System.Xml's `XmlSchemaInference`; each sample refines the others), to generate the models from:

```
dotnet xmlgen infer samples/*.xml -o schemas
dotnet xmlgen schemas -o Models.cs
```

- **Files:** one .xsd per namespace, named after it (the one without a namespace after the first sample), with schemaLocation on the imports; `-o file.xsd` for a single namespace.
- **Types:** inferred from the values, then widened to what models usually need (`xs:unsignedByte` for "42" becomes `xs:int`; `xs:unsignedInt` and `xs:long` become `xs:long`, `xs:unsignedLong` `xs:integer`, `xs:float` `xs:double`). `--exact-types` keeps the narrow ones, `--strings` gives `xs:string` everywhere.
- **Occurrence:** an element or attribute missing from a sample is optional, a repeated element unbounded; `--relaxed` makes every element and attribute optional.
- **Check the result:** a sample shows only what it has. A field that held only `0` and `1` may be inferred as `xs:boolean`, and a value that was always a number as one. More, and more varied, samples give better schemas.
- Samples are read without DTD processing or external resources. In code: `XmlSchemaInferrer.Infer(paths, new XmlSchemaInferrerOptions { ... })` (XmlNext.Text.Xml.Tools).

### XML Schema from model types (export)

`XmlSchemaExporter` (namespace `XmlNext.Text.Xml.Schema`, like System.Text.Json's `JsonSchemaExporter`) describes what XmlNext.Text.Xml reads and writes for a set of types, as XML Schema (one schema per namespace). It works from the configured contracts, so options, contract modifiers and source-generated contexts are reflected:

```csharp
XmlSchemaSet schemas = XmlSchemaExporter.GetXmlSchemas(new XmlSerializerOptions(), typeof(Order));
XmlSchemaSet fromContext = XmlSchemaExporter.GetXmlSchemas(OrdersContext.Default.Order); // no reflection
```

Or from the command line, for the types of a compiled assembly (the named types, else every public `[XmlRoot]` type):

```
dotnet xmlgen export bin/Release/net10.0/MyApp.dll --type Contoso.Order -o schemas/
```

- Members become elements (in member order) and attributes with their names and namespaces. Members that may be null or are omitted by default get `minOccurs="0"`, `xsi:nil` members `nillable`, `[XmlRequired]` attributes `use="required"`, and attribute defaults `default`.
- Choices are `xs:choice`, inline collections repeated elements, and wrapped collections a sequence of their item elements. Collection attributes are `xs:list`, and enums `xs:enumeration`s (flags enums a list of them).
- `[XmlText]` gives simple content (or `mixed`). Inheritance is `xs:extension`, and the `[XmlInclude]` types are exported too, so `xsi:type` values validate. Wildcards become `xs:any` / `xs:anyAttribute`.
- A type without a namespace of its own (`[XmlType(Namespace)]`) is placed in the namespace it is used in, as its members inherit that namespace when written.
- XSD 1.0 cannot say "any namespace but these". An `[XmlAnyElement]` member therefore accepts what keeps the content model deterministic: other namespaces when the type's elements are all in its own, unqualified elements when they are in several namespaces, and nothing otherwise.
- With a source-generated context, list the base classes of derived types too; a derived type whose base has no contract is exported with all its members, without the base.

## Writing a converter

Types that already implement `System.Xml.Serialization.IXmlSerializable` keep working: their `ReadXml`/`WriteXml` are called through System.Xml readers and writers, so the wire format stays identical. That bridge goes through strings, so port hot types to an `XmlConverter<T>`.


The element name belongs to the caller, so converters only deal with *attributes and content*:

```csharp
public sealed class PointConverter : XmlConverter<Point>
{
    // Reader is on <Point ...>; consume through </Point>.
    public override Point Read(ref Utf8XmlReader reader, Type type, XmlSerializerOptions options)
    {
        reader.TryGetAttribute("x", out string? x);
        reader.TryGetAttribute("y", out string? y);
        reader.Skip();
        return new Point(int.Parse(x!), int.Parse(y!));
    }

    // Start tag is open: write attributes, then content. Don't write the end tag.
    public override void Write(Utf8XmlWriter writer, Point value, XmlSerializerOptions options)
    {
        writer.WriteAttribute("x", value.X);
        writer.WriteAttribute("y", value.Y);
    }
}
```

Override `SupportsSimpleContent`, `ReadFromString` and `WriteToString` to allow the type to be used with `[XmlAttribute]`/`[XmlText]`.

## Packages and CI

The packages are published on nuget.org under their assembly names, `XmlNext.Text.Xml.*`, and the tool as `XmlNext.dotnet-xmlgen`.

| Package | Contents |
| --- | --- |
| `XmlNext.Text.Xml` | The reader, writer, DOM, XPath and serializer (netstandard2.0, net10.0, net11.0), with the source generator (`analyzers/dotnet/cs`) and the trimming/AOT build settings. |
| `XmlNext.Text.Xml.Soap` | SOAP envelopes, message and service contracts, WS-Addressing and WS-Security. |
| `XmlNext.Text.Xml.Security` | XML canonicalization (Canonical XML 1.0 and 1.1, Exclusive C14N) and XML signatures (XML-DSig). |
| `XmlNext.Text.Xml.Xsl` | XSLT 1.0, 2.0 and 3.0 transformations of the DOMs. |
| `XmlNext.Text.Xml.Http` | `HttpClient` / `HttpContent` extensions and `XmlContent` (net10.0, net11.0). |
| `XmlNext.Text.Xml.Soap.Http` | `SoapClient`: SOAP 1.1 and 1.2 over `HttpClient` (net10.0, net11.0). |
| `XmlNext.Text.Xml.AspNetCore` | Minimal API results and `XmlBody<T>`, request/response extensions, MVC formatters (net10.0, net11.0). |
| `XmlNext.Text.Xml.Soap.AspNetCore` | `MapSoapService`: SOAP services on ASP.NET Core (net10.0, net11.0). |
| `XmlNext.Text.Xml.Tools` | The code generation engine (`XmlCodeGenerator`, `XmlCodeGenerationSettings`, `XmlSchemaInferrer`), for using it from code. |
| `XmlNext.dotnet-xmlgen` | The command-line tool (`dotnet tool install XmlNext.dotnet-xmlgen`; the command is `dotnet xmlgen`). |
| `XmlNext.Text.Xml.Build` | Build-time generation from `<XmlSchema>` items (a development dependency that carries the tool). |

Building the packages locally needs PowerShell 7 (`pwsh`):

```
pwsh ./build/pack.ps1                       # artifacts/packages, version 0.1.0-preview
pwsh ./build/pack.ps1 -Version 0.2.0        # a release version
pwsh ./build/smoke-test.ps1                 # a new project consumes the packages: build-time generation, the source generator, XmlContent, the tool
```

- **Versions:** `VersionPrefix` is set in `src/Directory.Build.props`. A build sets `VersionSuffix` or `Version`. The packages include symbols (`.snupkg`), Source Link, the README and the MIT license. The ids come from `XmlPackageIdBase` and `XmlToolPackageId` in the same file.
- **GitHub Actions** (`.github/workflows/ci.yml`):
  - **Build and test:** on Windows and Linux, for every push to `main` and every pull request; the test results are uploaded as artifacts.
  - **Pack:** packs `0.1.0-ci.<run number>`, runs the smoke test, and uploads the packages as the `packages` artifact.
  - **Publish:** a tag `v1.2.3` (or `v1.2.3-preview.1`) packs that version, pushes the packages and symbols to nuget.org, and creates a GitHub release with them attached (a pre-release for versions with a suffix).
- **Setting up a release:** create the repository secret `NUGET_API_KEY` (a nuget.org API key scoped to push `XmlNext.*`), and optionally an environment named `nuget` with a required reviewer. Then `git tag v0.1.0` and `git push origin v0.1.0`.

## Benchmarks

`benchmarks/XmlNext.Text.Xml.Benchmarks` compares serialization, deserialization (including the UTF-16 transcoding cost), the reader and the DOMs with System.Xml using BenchmarkDotNet:

```
dotnet run -c Release -f net10.0 --project benchmarks/XmlNext.Text.Xml.Benchmarks -- --filter *   # or -f net11.0
```

## Startup: publish with ReadyToRun

`System.Xml.dll` is part of the shared framework, so it is already precompiled (ReadyToRun). XmlNext.Text.Xml is compiled by the JIT the first time it is used, which accounts for about 60% of its cold-start cost. Publishing the application with ReadyToRun precompiles XmlNext.Text.Xml as well:

```xml
<PropertyGroup>
  <PublishReadyToRun>true</PublishReadyToRun>
  <RuntimeIdentifier>win-x64</RuntimeIdentifier> <!-- ReadyToRun code is per platform -->
</PropertyGroup>
```

**First serialization in a new process** (contract creation plus one 10-line Order, median of 20 processes, measured with `benchmarks/XmlNext.Text.Xml.StartupProbe`):

| Build | System.Xml `XmlSerializer` | XmlNext.Text.Xml, reflection | XmlNext.Text.Xml, source-generated |
|---|---|---|---|
| JIT | 22.1 ms | 32.9 ms | 21.8 ms |
| ReadyToRun | 22.2 ms | 19.0 ms | **8.5 ms** |

- **For the fastest startup,** use a source-generated `XmlSerializerContext` and publish with ReadyToRun. Native AOT (`PublishAot`) precompiles everything as well.
- **Why the package does not ship ReadyToRun code:** that code is specific to one platform (for example x64 or Arm64). Precompiling at publish time covers whichever platform the application targets.
- **The probe:** `benchmarks/XmlNext.Text.Xml.StartupProbe/run-startup-probe.ps1` publishes the probe with and without ReadyToRun, measures each scenario in fresh processes, and lists the methods the JIT compiles.
  - BenchmarkDotNet's `StartupBenchmarks` reports a lower time for System.Xml (about 16 ms), because it runs inside BenchmarkDotNet's own process.

## Status

Version 0.1 (preview). See [docs/COMPARISON.md](docs/COMPARISON.md) for a feature comparison with System.Text.Json, System.Xml and WCF (with the gaps that remain), and [docs/DESIGN.md](docs/DESIGN.md) for architecture decisions, deviations from STJ and the roadmap.
