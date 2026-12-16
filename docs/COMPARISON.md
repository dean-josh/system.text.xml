# Feature comparison

How XmlNext.Text.Xml (with XmlNext.Text.Xml.Soap and dotnet-xmlgen) compares with:

1. **System.Text.Json**, the library it is modelled on.
2. **System.Xml**, the library it replaces: the readers and writers, the DOMs, XPath, XSLT and schemas, XmlSerializer, and DataContractSerializer.
3. **WCF** (System.ServiceModel, and CoreWCF on the server), the SOAP stack its SOAP library and code generator work with.

Status as of 2026-10-19 (v0.1 preview, 634 tests). Each part ends with the gaps worth closing, by priority, and what is new compared with that library. The [overall priorities](#overall-priorities) come last.

**Status words** describe XmlNext.Text.Xml:

| Word | Meaning |
|---|---|
| **Yes** | Supported, with the same behavior or an equivalent API |
| **Partial** | Supported with limits (see the notes) |
| **No** | Missing |
| **N/A** | The feature has no meaning for XML, or for this library's design |
| **By design** | Left out on purpose (security or design decision) |
| **New** | Not in the compared library |

Where a claim about System.Xml or WCF behavior is backed by a differential test (the same input through both libraries), the test class is named.

---

## Part 1: System.Text.Json

The public API follows System.Text.Json type by type (`Utf8JsonReader` → `Utf8XmlReader`, `JsonSerializerOptions` → `XmlSerializerOptions`, ...). The attributes instead follow System.Xml.Serialization, so that existing XML models move over unchanged.

### 1.1 Reader (`Utf8JsonReader` → `Utf8XmlReader`)

| System.Text.Json | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `ref struct` over UTF-8 bytes | `ref struct` over UTF-8 bytes | Yes | Nearly allocation-free; XML names are compared as UTF-8 (`LocalNameEquals("item"u8)`) |
| `ReadOnlySequence<byte>` input, `Position` | Same | Yes | |
| `ValueSequence` / `HasValueSequence` | — | By design | A token that crosses segments is joined, so `ValueSpan` is always contiguous |
| Resumable reading (`isFinalBlock`, `JsonReaderState`) | `isFinalBlock`, `XmlReaderState` | Yes | |
| `TokenType`, `CurrentDepth`, `BytesConsumed`, `TokenStartIndex`, `ValueIsEscaped`, `CurrentState` | Same | Yes | |
| `ValueSpan`, `GetString`, `CopyString` | Same | Yes | |
| `GetInt32` / `TryGetInt32` … `GetGuid`, `GetDateTime(Offset)`, `GetBytesFromBase64` | Same, plus `GetTimeSpan` | Yes | Values parse as System.Xml's `XmlConvert` does (`INF`, `1`/`0` booleans, whitespace trimmed) |
| `Skip`, `TrySkip` | Same | Yes | |
| Comments (`JsonCommentHandling`) | `XmlCommentHandling` | Yes | Comments are tokens, as in JSON's `Allow` mode |
| `JsonReaderOptions.AllowMultipleValues` (.NET 9) | `XmlReaderOptions.AllowMultipleValues` | Yes | XML's fragment mode: several top-level elements, text and CDATA between them, empty input |
| `MaxDepth` | Same | Yes | |
| `AllowTrailingCommas` | — | N/A | |
| — | Attributes as tokens and by lookup (`TryGetAttribute` by name, namespace, or UTF-8) | New | |
| — | Namespace resolution (`GetNamespaceUri`, `LookupNamespace`, `NamespaceUriEquals`) | New | |
| — | Declaration, DOCTYPE (`GetXmlDeclaration`, `GetDocumentType`), processing instructions, CDATA, `xml:space` | New | DOCTYPE is reported, never processed |
| — | `ReadContentAsString` (text of an element, nested CDATA included) | New | |

### 1.2 Writer (`Utf8JsonWriter` → `Utf8XmlWriter`)

| System.Text.Json | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `IBufferWriter<byte>` / `Stream`, `Flush`, `FlushAsync`, `Reset`, `BytesPending`, `BytesCommitted`, `Dispose(Async)` | Same | Yes | |
| `Indented`, `IndentCharacter`, `IndentSize`, `NewLine`, `MaxDepth`, `SkipValidation` | Same | Yes | Never indents inside `xml:space="preserve"` |
| `WriteStringValue`, `WriteNumberValue`, `WriteBooleanValue`, `WriteBase64StringValue` | Same | Yes | |
| `WriteRawValue` | `WriteRawXml` | Yes | |
| `WriteCommentValue` | `WriteComment` | Yes | |
| `WriteStringValueSegment` / `WriteBase64StringSegment` (.NET 10) | Same (UTF-16, UTF-8, base64) | Yes | Segmented base64 is never an MTOM attachment |
| `JavaScriptEncoder` (`Encoder`) | — | N/A | XML escaping is fixed by the spec. There is no option to escape non-ASCII characters as `&#x…;` either, since output is always UTF-8 |
| — | Elements, attributes, namespace declarations, `LookupPrefix` / `LookupNamespace` | New | |
| — | `WriteXmlDeclaration`, `WriteDocumentType`, `WriteCData`, `WriteProcessingInstruction`, `WriteElementString` | New | |
| — | Namespace output control: preset prefixes in a fixed order (`XmlNamespaceList`), or no namespaces (`XmlNamespaceHandling.Omit`) | New | |

### 1.3 Read-only DOM (`JsonDocument` / `JsonElement` → `XmlDocument` / `XmlElement`)

| System.Text.Json | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| Pooled, read-only, rows over the original bytes, `IDisposable` | Same | Yes | |
| `Parse` (bytes, string, `Stream`, `ReadOnlySequence<byte>`), `ParseAsync`, `ParseValue(ref reader)` | Same | Yes | Encoding detected for byte and stream input |
| `JsonDocumentOptions` | `XmlDocumentOptions` (`MaxDepth`, comments, DOCTYPE, PIs, whitespace) | Yes | |
| `RootElement`, `WriteTo` | Same | Yes | Plus `Declaration`, `DocumentType`, `EnumerateChildren` (top-level comments and PIs) |
| `ValueKind`, `GetProperty` / `TryGetProperty`, `EnumerateObject` / `EnumerateArray` | `NodeKind`, `GetElement` / `TryGetElement`, `GetAttribute` / `TryGetAttribute`, `EnumerateElements`, `EnumerateAttributes`, `EnumerateChildren` | Yes | |
| `GetRawText`, `Clone`, `ValueEquals`, `DeepEquals` | `GetRawXml`, `Clone`, `ValueEquals`, `DeepEquals` | Yes | `DeepEquals` ignores attribute order |
| `GetInt32` … `GetBytesFromBase64` | Same, on an element's text | Yes | |
| `GetPropertyCount`, `GetArrayLength` (.NET 9) | `GetAttributeCount`, `GetElementCount`, `GetChildCount` | Yes | Child counts skip subtrees (no allocation), not stored |
| — | `EnumerateDescendants`, `TryGetParent`, `GetPath` (an XPath location) | New | Allocation-free navigation |
| — | XPath 1.0: `SelectNodes`, `SelectSingleNode`, `SelectAttributes`, `Evaluate` | New | Faster than System.Xml's `XmlDocument.SelectNodes` on the benchmarked queries (§2.3) |

### 1.4 Mutable DOM (`JsonNode` → `XmlNode`)

| System.Text.Json | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `JsonNode`, `JsonObject`, `JsonArray`, `JsonValue` | `XmlNode`, `XmlElementNode` (attributes and children), `XmlTextNode`, `XmlCDataNode`, `XmlCommentNode`, `XmlProcessingInstructionNode`, `XmlDocumentNode` | Yes | `XmlDocumentNode` holds the declaration, DOCTYPE and top-level nodes |
| `Parse` (string, bytes, `Stream`, reader) | Same | Yes | |
| `JsonNode.ParseAsync` | `XmlNode.ParseAsync`, `XmlDocumentNode.ParseAsync` | Yes | The stream is read asynchronously, then parsed |
| `DeepClone`, `DeepEquals`, `GetPath`, `ReplaceWith`, `Parent`, `Root` | Same | Yes | |
| `GetValue<T>`, `JsonValue.Create` | `GetValue<T>()` (through the serializer's converters), `new XmlTextNode(...)` | Yes | |
| `ToJsonString`, `WriteTo` | `ToXmlString`, `WriteTo`, `XmlDocumentNode.Save` | Yes | |
| Ordered-dictionary operations on `JsonObject` (.NET 9: `IndexOf`, `Insert`) | `Insert`, `IndexOf`, `RemoveAt` on children and attributes | Yes | |
| — | LINQ to XML style axes: `Element(s)`, `Descendants`, `Ancestors`, `…AndSelf`, `ElementsAfterSelf`, `NextSibling`, namespace-aware lookups | New | |
| — | XPath 1.0 (`SelectNodes`, ...) | New | |

### 1.5 Serializer entry points (`JsonSerializer` → `XmlSerializer`)

| System.Text.Json | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `Serialize` / `Deserialize` with string, UTF-8 bytes, `Stream`, reader/writer | Same, plus `TextReader` / `TextWriter` | Yes | |
| `SerializeAsync` / `DeserializeAsync` (`Stream`, `PipeWriter`/`PipeReader` .NET 10) | Same | Yes | Both stream, see §1.10 |
| `DeserializeAsyncEnumerable` | Same, the children of the root element; with `topLevelValues: true`, the top-level elements of a fragment | Yes | Top-level elements must be named as the type's root element |
| `IAsyncEnumerable<T>` values | Same, plus `SerializeAsyncEnumerable` | Yes | |
| `SerializeToDocument` / `SerializeToNode` / `SerializeToElement`; `Deserialize(JsonDocument / JsonElement / JsonNode)` | `SerializeToDocument`, `SerializeToNode`; `Deserialize(XmlDocument / XmlElement / XmlNode)` | Yes | No `SerializeToElement` (use `SerializeToDocument().RootElement`) |
| `Deserialize(ReadOnlySpan<char>)` | Same (options, `XmlTypeInfo<T>`, `Type`, context) | Yes | |
| Overloads with `JsonTypeInfo<T>` | Same with `XmlTypeInfo<T>` | Yes | |
| Overloads with a non-generic `JsonTypeInfo`, or `(Type, JsonSerializerContext)` | Same | Yes | Used by XmlNext.Text.Xml.Http and, later, the ASP.NET Core formatters |
| `JsonSerializer.IsReflectionEnabledByDefault` | `XmlSerializer.IsReflectionEnabledByDefault` | Yes | Same feature switch, set for trimmed and AOT publishing |

### 1.6 Options (`JsonSerializerOptions` → `XmlSerializerOptions`)

| `JsonSerializerOptions` | `XmlSerializerOptions` | Status |
|---|---|---|
| `Converters`, `TypeInfoResolver`, `TypeInfoResolverChain`, `GetTypeInfo`, `GetConverter`, `MakeReadOnly`, `IsReadOnly` | Same | Yes |
| `PropertyNamingPolicy` | Same (`XmlNamingPolicy`: camel, Pascal, snake and kebab case) | Yes |
| `DefaultIgnoreCondition`, `IgnoreReadOnlyProperties`, `IgnoreReadOnlyFields`, `IncludeFields` | Same | Yes |
| `UnmappedMemberHandling`, `AllowDuplicateProperties` (.NET 10) | `UnmappedMemberHandling`, `AllowDuplicateElements` | Yes |
| `PreferredObjectCreationHandling` | Same | Yes |
| `RespectNullableAnnotations`, `RespectRequiredConstructorParameters` | Same | Yes |
| `ReferenceHandler` (`Preserve`, `IgnoreCycles`, custom) | Same, with `z:Id` / `z:Ref` (DataContractSerializer's convention) | Yes |
| `MaxDepth`, `DefaultBufferSize` | Same | Yes |
| `WriteIndented`, `IndentCharacter`, `IndentSize`, `NewLine` | Same | Yes |
| `ReadCommentHandling` | Same | Yes |
| Presets `JsonSerializerDefaults.General` / `Web`, `JsonSerializerOptions.Default` / `Web` / `Strict` | `XmlSerializerDefaults.General` / `Strict` / `SystemXml`, `XmlSerializerOptions.Default` / `Strict` | Yes (no Web preset, N/A) |
| `PropertyNameCaseInsensitive` | — | By design: XML names are case-sensitive. `IgnoreNamespacesOnRead` covers the common interop need |
| `NumberHandling` | — | N/A: XML values are text. Numbers are read and written as System.Xml's `XmlConvert` does |
| `DictionaryKeyPolicy` | — | N/A: dictionary keys are element content (`<Item><Key>…</Key><Value>…</Value></Item>`) |
| `UnknownTypeHandling` (`JsonElement` or `JsonNode` for `object`) | `UnknownTypeHandling`: `XmlElement` (default) or `XmlNode` (an `XmlElementNode`) | Yes: also on `[XmlSourceGenerationOptions]`; under XmlSerializer's rules `object` members are `System.Xml.XmlNode[]` |
| `AllowTrailingCommas`, `Encoder`, `AllowOutOfOrderMetadataProperties` | — | N/A (XML attributes are unordered, so metadata order never matters) |
| — | `Namespaces`, `NamespaceHandling`, `IgnoreNamespacesOnRead` | New |
| — | `WriteNullAsNil`, `WriteXmlDeclaration`, `XmlDeclarationStandalone`, `DocumentTypeHandling` | New |
| — | `ValidateDataTypes` (lexical checks for `DataType`) | New |
| — | `SystemXmlRules`, `DataContractRules` (XmlSerializer's and DataContractSerializer's member and value rules) | New |

### 1.7 Attributes

| System.Text.Json | XmlNext.Text.Xml | Status |
|---|---|---|
| `[JsonPropertyName]` | `[XmlElement]`, `[XmlAttribute]`, `[XmlText]`, `[XmlArray]` / `[XmlArrayItem]` | Yes (the XML attributes also choose the XML construct) |
| `[JsonPropertyOrder]` | `Order` on `[XmlElement]` / `[XmlArray]` | Yes |
| `[JsonIgnore(Condition)]` | `[XmlIgnore(Condition)]` | Yes |
| `[JsonInclude]`, `[JsonRequired]`, `[JsonConstructor]`, `[JsonConverter]` | `[XmlIncludeMember]`, `[XmlRequired]`, `[XmlConstructor]`, `[XmlConverter]` | Yes |
| `[JsonExtensionData]` | `[XmlAnyElement]`, `[XmlAnyAttribute]` | Yes |
| `[JsonPolymorphic]`, `[JsonDerivedType]` | `[XmlInclude]` (written as `xsi:type`); `XmlTypeInfo.PolymorphismOptions` (`XmlDerivedType`, `UnknownDerivedTypeHandling`) in contracts | Yes |
| `[JsonObjectCreationHandling]` | `[XmlObjectCreationHandling]` | Yes |
| `[JsonStringEnumMemberName]` (.NET 9) | `[XmlEnum]` | Yes (enums are always names in XML) |
| `[JsonUnmappedMemberHandling]` (per type) | `[XmlUnmappedMemberHandling]` | **Yes** (inherited by derived types; reflection and source generation; also `XmlTypeInfo.UnmappedMemberHandling`) |
| `[JsonNumberHandling]` | — | N/A |
| — | `[XmlRoot]`, `[XmlType]` (names and namespaces), `[XmlNamespaceDeclarations]`, `[XmlChoiceIdentifier]`, `DataType` (XML Schema types), `IsNullable` (`xsi:nil`), `Form`, `[DefaultValue]` | New (System.Xml.Serialization's) |
| — | The System.Xml.Serialization attributes themselves, and `[DataContract]` / `[DataMember]` / `[CollectionDataContract]` / `[KnownType]` | New (read as they are) |

### 1.8 Contracts and converters

| System.Text.Json | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `JsonTypeInfo`, `JsonPropertyInfo`, `DefaultJsonTypeInfoResolver.Modifiers` | `XmlTypeInfo`, `XmlPropertyInfo`, `DefaultXmlTypeInfoResolver.Modifiers` | Yes | |
| `JsonTypeInfo.CreateObject`, `OnSerializing` …, `PolymorphismOptions`, `UnmappedMemberHandling`, `PreferredPropertyObjectCreationHandling` | Same | Yes | |
| `JsonPropertyInfo.Get` / `Set`, `ShouldSerialize`, `CustomConverter`, `IsRequired`, `IsGetNullable` / `IsSetNullable`, `Order`, `AttributeProvider` | Same | Yes | Plus `Kind` (element, attribute, text, ...), `Namespace`, `DataType`, `IsNullable`, `CollectionItemName`, `IsInlineCollection`, `DefaultValue` |
| `JsonTypeInfoResolver.Combine`, `WithAddedModifier` | Same | Yes | |
| `JsonConverter<T>`, `JsonConverterFactory`, `HandleNull` | `XmlConverter<T>`, `XmlConverterFactory`, `HandleNull` | Yes | A converter reads and writes an element's attributes and content; the element's name belongs to the caller |
| `ReadAsPropertyName` / `WriteAsPropertyName` | `ReadAsAttribute` / `WriteAsAttribute`, `ReadFromString` / `WriteToString` (`SupportsSimpleContent`) | Yes | A type with simple content can be an attribute, list item or text |
| `JsonTypeInfo.ConstructorAttributeProvider`, parameter metadata (.NET 9) | `XmlTypeInfo.ConstructorAttributeProvider`, `XmlPropertyInfo.AssociatedParameter` (`XmlParameterInfo`) | Yes | Attribute providers by reflection only (null from generated code) |
| Built-in types: primitives, `Half`, `Int128`, `DateOnly`, `TimeOnly`, `Guid`, `Uri`, `Version`, `Memory<T>`, collections (immutable, concurrent, read-only), `IAsyncEnumerable<T>` | Same | Yes | Plus `BigInteger`, `XmlQualifiedName`, `System.Xml` nodes, non-generic collections (`ArrayList`, `Hashtable`) |
| Frozen collections (written only) | Written and read | New | Read-only collections and `ReadOnlyDictionary` are deserialized too |
| Dictionaries | Yes | Yes | XmlSerializer cannot serialize them |
| `JsonSerializer` reading `JsonDocument` / `JsonNode` members | `XmlElement`, `XmlElementNode`, `XmlNode` members | Yes | |
| `JsonMarshal` (raw UTF-8 access to an element) | `XmlMarshal.GetRawUtf8Xml`, `GetRawUtf8Name` | Yes | Spans into the document's UTF-8 buffer |

### 1.9 Polymorphism, references, population, nullability, callbacks

All present and equivalent: `xsi:type` polymorphism (`[XmlInclude]`, or contract `PolymorphismOptions`, `UnknownDerivedTypeHandling`), `ReferenceHandler.Preserve` / `IgnoreCycles` / custom resolvers, `Populate` (options, type, member, contract), `RespectNullableAnnotations` with `[AllowNull]` / `[DisallowNull]` / `[MaybeNull]` / `[NotNull]`, `RespectRequiredConstructorParameters`, and the four `IXmlOn…` callback interfaces plus the contract callbacks. Difference: a back-reference to an object built through constructor parameters cannot appear inside that object (the same limit as STJ).

### 1.10 Streaming

| System.Text.Json | XmlNext.Text.Xml | Status |
|---|---|---|
| Resumable converters: `DeserializeAsync(Stream)` reads as data arrives, `SerializeAsync` flushes at `DefaultBufferSize` | Same: object and collection converters pause between child elements; simple values, custom converters, `IXmlSerializable` and captured XML are read once complete | Yes |
| `DeserializeAsyncEnumerable` memory bound by the largest item | Same | Yes |
| `PipeReader` / `PipeWriter` (.NET 10) | Same | Yes |
| Async `Utf8JsonReader` | — | N/A in both (the reader is resumable instead) |
| — | Non-UTF-8 input (UTF-16, UTF-32, declared code pages) converted chunk by chunk while streaming | New |

### 1.11 Source generation and Native AOT

| System.Text.Json | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `JsonSerializerContext`, `[JsonSerializable(TypeInfoPropertyName, GenerationMode)]` | `XmlSerializerContext`, `[XmlSerializable]` | Yes | |
| `JsonSourceGenerationMode` (Metadata / Serialization fast path) | `XmlSourceGenerationMode` | Yes | The fast path binds to the run-time contract, so options and modifiers still apply |
| `[JsonSourceGenerationOptions]`: defaults, ignore conditions, naming, fields, indentation, nullable annotations, unmapped members, buffer size | Same set | Yes | |
| `[JsonSourceGenerationOptions]`: `Converters`, `MaxDepth`, `IndentCharacter` / `IndentSize` / `NewLine`, `ReadCommentHandling`, `UnknownTypeHandling`, `AllowTrailingCommas`, `NumberHandling`, `UseStringEnumConverter` | `[XmlSourceGenerationOptions]` | **Yes** | `Converters` (STXGEN009 for invalid types), `MaxDepth`, `IndentCharacter` / `IndentSize` / `NewLine`, `ReadCommentHandling`; also `DocumentTypeHandling`, `ReferenceHandler` (`XmlKnownReferenceHandler`) and `NamespacePrefixes` (STXGEN010). The rest are N/A |
| AOT- and trim-safe (`IsAotCompatible`, no `MakeGenericType`, `[UnsafeAccessor]` for non-public members) | Same | Yes | `samples/XmlNext.Text.Xml.AotSample` |
| Generator diagnostics | `STXGEN…` diagnostics | Yes | |
| — | Generated metadata for WCF service and message contracts (`[ServiceContract]`, `[MessageContract]`), and for System.Xml.Serialization and data contract models | New | |
| — | The generator ships inside the XmlNext.Text.Xml package (as STJ's does) | Yes | |

Startup: a source-generated context with ReadyToRun publishing does the first serialization in 8.5 ms, against 22.2 ms for System.Xml's XmlSerializer (StartupProbe, median of 20 processes).

### 1.12 Schemas and tooling

| System.Text.Json | XmlNext.Text.Xml | Status |
|---|---|---|
| `JsonSchemaExporter` (.NET 9) | `XmlSchemaExporter` (XSD from the contracts, so options, modifiers and generated contexts apply) | Yes. It returns System.Xml's `XmlSchemaSet` |
| — (no code generation from JSON Schema in the BCL) | `dotnet-xmlgen`: C# from XSD and WSDL, in-place updates, settings files, MSBuild integration, `--wcf`, adoption of xsd.exe / svcutil code, XSD export from assemblies | New |

### 1.13 Ecosystem

| System.Text.Json | XmlNext.Text.Xml | Status |
|---|---|---|
| `System.Net.Http.Json` (`GetFromJsonAsync`, `PostAsJsonAsync`, `JsonContent`, `ReadFromJsonAsync`, `GetFromJsonAsAsyncEnumerable`) | XmlNext.Text.Xml.Http (`GetFromXmlAsync`, `PostAsXmlAsync`, `XmlContent`, `ReadFromXmlAsync`, `GetFromXmlAsAsyncEnumerable`) | Yes. Requests also send `Accept: application/xml` |
| ASP.NET Core: input/output formatters, minimal APIs (`Results.Json`, `ReadFromJsonAsync`, `WriteAsJsonAsync`), `JsonOptions` | XmlNext.Text.Xml.AspNetCore: `XmlNext…Formatter`, `XmlResults.Xml`, `XmlBody<T>`, `ReadFromXmlAsync`, `WriteAsXmlAsync`, `XmlOptions` | Yes. Minimal APIs need `XmlBody<T>` for bodies (`[FromBody]` is JSON only) |
| SignalR / gRPC JSON transcoding, configuration binding | — | N/A |

### 1.14 Gaps against System.Text.Json

| Priority | Gap | Why |
|---|---|---|
| — | `XmlNode.ParseAsync`, `Deserialize(ReadOnlySpan<char>)`, child element counts | Done (2026-11-27) |
| — | Segmented writes (`WriteStringValueSegment`, `WriteBase64StringSegment`) | Done (2026-11-27) |
| — | `UnknownTypeHandling`, constructor metadata for modifiers, `XmlMarshal` | Done (2026-11-27) |

**New compared with System.Text.Json:** XML's own constructs (attributes, namespaces, mixed content, choices, `xsi:type` / `xsi:nil`, XML Schema data types, CDATA, PIs, declarations), XPath 1.0 on both DOMs, LINQ to XML style axes, encoding detection and transcoding, namespace output control, XmlSerializer- and DataContractSerializer-compatible rules and presets, deserialization of frozen and read-only collections, dictionaries, XSD export, the SOAP library and the code generator.

---

## Part 2: System.Xml

System.Xml covers much more than serialization. The table groups it by component; the serializer comparison (§2.6) is the one that matters most for migration.

### 2.1 Reading and writing

| System.Xml | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `XmlReader` (UTF-16, class, pulls from a `Stream`) | `Utf8XmlReader` (UTF-8, `ref struct`, resumable over buffers) | Yes | Different model (STJ's), same information |
| `ReadElementContentAsInt` etc. | `GetInt32` / `TryGetInt32` etc. | Yes | |
| `GetAttribute`, `MoveToAttribute` | `TryGetAttribute` (by name, namespace or UTF-8) | Yes | |
| Comments, PIs, CDATA, whitespace, `xml:space`, declaration | Same | Yes | |
| `ReadSubtree`, `ReadOuterXml` / `ReadInnerXml` | `Skip`, `ReadContentAsString`, `XmlElement.ParseValue(ref reader)` + `GetRawXml` | Partial | No sub-reader object |
| `IXmlLineInfo` (line and position while reading) | `Utf8XmlReader.LineNumber` / `BytePositionInLine` / `CharPositionInLine`; `XmlException` the same; `TryGetLineInfo` on DOM nodes (mutable DOM: `XmlDocumentOptions.PreserveLineInfo`); `IXmlLineInfo` on `CreateReader()` | Yes | Zero-based on the library's API (System.Text.Json's convention), one-based on `IXmlLineInfo` |
| `ConformanceLevel.Fragment` (several roots, text at top level) | `XmlReaderOptions.AllowMultipleValues` | Yes | The writer can skip the single-root check (`SkipValidation`) |
| `XmlReaderSettings.IgnoreWhitespace`, `IgnoreComments`, `IgnoreProcessingInstructions` | `PreserveWhitespace`, `CommentHandling`, `ReadProcessingInstructions` | Yes | |
| `CheckCharacters` | Always checked | Yes | |
| `XmlNameTable` (atomized strings) | — | N/A | Names are compared as UTF-8 bytes; well-known namespaces are returned as shared string instances |
| `ReadAsync` and other async methods | — | **No** | The serializer and DOM stream asynchronously instead |
| DTD processing, entity expansion, `DtdProcessing.Parse` | — | By design | Only the five predefined entities and character references; DOCTYPE is reported or skipped. This blocks entity-expansion and XXE attacks |
| `XmlResolver`, external entities, `XmlUrlResolver` | — | By design | Nothing external is ever fetched |
| `MaxCharactersInDocument`, `MaxCharactersFromEntities` (off by default) | `XmlSerializerOptions.MaxDocumentSize`, `XmlDocumentOptions.MaxDocumentSize` (off by default); `XmlSerializerOptions.MaxBufferSize` (64 MB by default) | Yes | No entities to limit. Hash-based checks keep attribute-heavy and colliding-name documents linear; copies of inherited namespace declarations are limited to 100× the document (README "Untrusted input") |
| Validating reader (`ValidationType.Schema`, `XmlSchemaSet`) | — | **No** | See §2.5 |
| `XmlWriter` / `XmlWriterSettings` | `Utf8XmlWriter` / `XmlWriterOptions` | Yes | |
| Output encodings (`XmlWriterSettings.Encoding`) | UTF-8; `TextWriter` overloads write through the writer's encoding (the declaration says it) | Partial | Input in any encoding is detected and converted (`XmlEncoding`) |
| `NewLineHandling`, `NewLineOnAttributes`, `OmitXmlDeclaration`, `Indent`, `IndentChars` | `NewLine`, `Indented`, `IndentCharacter`, `IndentSize`, `WriteXmlDeclaration` | Partial | No `NewLineOnAttributes`; new lines in text are written as given |
| `NamespaceHandling.OmitDuplicates` | Duplicates are never written; plus preset prefixes, fixed declaration order, `Omit` | Yes, and more | |
| `WriteRaw`, `WriteCData`, `WriteComment`, `WriteProcessingInstruction`, `WriteDocType` | Same | Yes | |
| `WriteStartElementAsync` etc. | `FlushAsync` / `DisposeAsync` | Partial | Buffered writes with async flushes, as in STJ |
| `XmlDictionaryReader` / `XmlDictionaryWriter`: binary XML, MTOM | `SoapMtom` (MTOM/XOP packages) | **Partial** | MTOM done (2026-11-27, for SOAP); WCF's binary encoding (`net.tcp`) is not |

### 2.2 DOMs

| System.Xml | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `XPathDocument` (read-only, XPath) | `XmlDocument` (pooled, read-only, almost allocation-free) | Yes | |
| `XmlDocument` (W3C DOM) | `XmlDocumentNode` / `XmlElementNode` | Partial | Same content model, simpler API: no `CreateElement` factories or `ImportNode` (nodes are created with `new`), no `Normalize`, no `XmlNamedNodeMap` |
| `XDocument` / `XElement` (LINQ to XML) | `XmlElementNode` axes: `Element(s)`, `Descendants`, `Ancestors`, siblings, `ReplaceWith`, `Remove` | Partial | No `XName` / `XNamespace` types (names are strings), no `XStreamingElement`, no annotations (`XmlNode.Parse(XmlReader)` is the counterpart of `XNode.ReadFrom`) |
| `NodeChanged` / `NodeInserted` events | — | **No** | |
| Moving between the two libraries' DOMs; `XNode.ReadFrom(XmlReader)`, `XNode.WriteTo(XmlWriter)`, `XNode.CreateReader()`, `XContainer.CreateWriter()` | `ToSystemXmlDocument` / `ToXDocument` / `ToSystemXmlElement` / `ToXElement`, `FromSystemXml` / `FromXDocument` / `FromXElement`; `Parse(XmlReader)`, `WriteTo(XmlWriter)` and `CreateReader()` on both DOMs, `CreateWriter()` on the mutable one | New | Node walks that keep prefixes and declarations (`SystemXmlDomInteropTests` compares with what System.Xml loads and writes) |
| `(int)element` casts, `XmlConvert` | `GetValue<T>()`, `GetInt32()` | Yes | |
| Declaration, DOCTYPE, top-level comments and PIs kept | Same, in both DOMs | Yes | Round-trips a read-modify-write |
| `XmlDocument.Validate(schemas)` | — | **No** | |
| `XmlNode.OuterXml` / `InnerXml` setters | `ToXmlString`; build from `XmlNode.Parse` | Partial | No `InnerXml` setter |

### 2.3 XPath and XSLT

| System.Xml | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| XPath 1.0: axes, operators, core functions | Same, on both DOMs; compiled `XPathExpression` (thread-safe, reusable) | Yes | `XPathCompatibilityTests` compares about 75 queries with System.Xml |
| `namespace::` axis | — | **No** | Namespace declarations are not nodes in these DOMs |
| Variables (`$x`) and custom functions (`XsltContext`) | Variables in `XPath3Expression` (`XPath3CompileOptions.Variables`) | Partial | No custom functions yet; XPath 1.0 still has no variables |
| — (System.Xml has XPath 1.0 only) | XPath 3.1: `XPath3Expression`, `XPathSequence`, `XPathItem` | New | Sequences, typed values, inline functions, maps and arrays (`map:`, `array:`), regular expressions, dates/times/durations, `format-*`, JSON, `serialize`, `parse-xml` |
| `XPathNavigator` API (cursor model, editable navigator) | — | **No** | `SelectNodes` / `Evaluate` cover queries |
| Attributes as nodes in results | `SelectAttributes`, or `Evaluate` | Partial | Attributes are not nodes in either DOM |
| Performance (1,000-line order, against System.Xml's `XmlDocument.SelectNodes`) | `/Order/Lines/Line` 0.89× / 1.00×; `//Line[Quantity > 3]/Sku` 0.64× / 0.86×; `//Line[last()]` 0.25× / 0.31× (read-only / mutable DOM) | New | Lower is faster |
| XSLT 1.0 (`XslCompiledTransform`), extension objects | `XsltStylesheet`, `XsltArguments` (XmlNext.Text.Xml.Xsl) | Yes | Native, on both DOMs; differential tests against XslCompiledTransform. No `msxsl:script` / `msxsl:` functions or `namespace::` axis; result tree fragments are node-sets |
| — (System.Xml has XSLT 1.0 only) | XSLT 2.0/3.0 on the XPath 3.1 engine (`version` 2.0 or more) | New, in progress | Functions, grouping, analyze-string, typed sequences, next-match, tunnel parameters, modes, character maps, result documents, iterate, try/catch, text value templates, where-populated / on-empty, assert, evaluate, xsl:map, json / adaptive output, accumulators, xsl:merge, source-document, extension objects |
| XQuery | — | N/A (not in System.Xml either) | |

### 2.4 Encodings, names and security

| System.Xml | XmlNext.Text.Xml | Status |
|---|---|---|
| Encoding detection (BOM, declaration) | `XmlEncoding`: BOM, first bytes, declaration (XML 1.0 Appendix F); code pages with `CodePagesEncodingProvider` | Yes |
| `XmlConvert` (names, values) | `XmlConvert`, same members, plus UTF-8 `TryParse` / `TryFormat` | Yes |
| Secure defaults | No DTDs, no external resources, depth limits on reader and writer | Yes, stricter |
| Canonicalization (C14N): `XmlDsigC14NTransform`, `XmlDsigExcC14NTransform` (System.Security.Cryptography.Xml) | `XmlCanonicalizer` (XmlNext.Text.Xml.Security): C14N 1.0, 1.1, Exclusive, with or without comments | Yes (and 1.1, which .NET lacks) |
| `SignedXml` (System.Security.Cryptography.Xml) | `XmlSigner`, `XmlSignatureVerifier` (XmlNext.Text.Xml.Security) | Partial | Same-document references (`""`, `#id`) with enveloped and canonicalization transforms; RSA, ECDSA, HMAC. No XPath/XSLT transforms, external or Object references, DSA |
| `EncryptedXml` (System.Security.Cryptography.Xml) | — | **No** |
| XInclude, XML 1.1 | — | N/A (not in System.Xml either) |

### 2.5 XML Schema

| System.Xml | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `XmlSchemaSet` (load, compile) | — | **No** at run time | dotnet-xmlgen and `XmlSchemaExporter` use System.Xml's `XmlSchemaSet` |
| Validation of readers and DOMs | `XmlDocument.Validate`, `XmlDocumentNode.Validate`; the serializer over a validating `XmlReader` | Yes | Delegated to System.Xml's validator, read through the DOMs' System.Xml readers (2026-11-26); `ValidateDataTypes` still checks the lexical forms of `DataType` members |
| `XmlSchemaInference` (XSD from XML instances; `xsd.exe file.xml`) | `dotnet xmlgen infer`, `XmlSchemaInferrer` (XmlNext.Text.Xml.Tools) | Yes | System.Xml's inference, numeric types widened |
| `XmlSchemaExporter` / `XsdDataContractExporter` (XSD from types) | `XmlSchemaExporter.GetXmlSchemas` (from the contracts), `dotnet xmlgen export` | Yes | Validated against what the serializer writes, in every import test |
| `xsd.exe /classes` (C# from XSD) | `dotnet xmlgen` | Yes, and more | Nullable types instead of `XSpecified`, `List<T>`, PascalCase names, a context for AOT; `--wcf` gives xsd.exe-compatible shapes; in-place updates keep edits; substitution groups become choices |
| `xsd.exe /dataset` (typed `DataSet`s) | — | N/A | |
| `xsd.exe /element`, `/order`, `/fields`, per-namespace C# namespaces | `--namespace-map` | **Partial** | C# namespaces per XML namespace; every type of the schemas is generated (or taken from `--reference` assemblies) |

### 2.6 XmlSerializer

| `System.Xml.Serialization.XmlSerializer` | XmlNext.Text.Xml `XmlSerializer` | Status | Notes |
|---|---|---|---|
| The attribute model (`XmlRoot` … `XmlChoiceIdentifier`, `[DefaultValue]`) | Same names, constructors and properties; and System.Xml's attributes themselves are read | Yes | |
| Unchanged xsd.exe / svcutil models: public fields, `XSpecified` / `ShouldSerializeX()`, `char` as a number, `Nullable<T>` as `xsi:nil`, mixed content as `XmlNode[]`, `object` as `XmlNode[]`, field-before-property order | Same (`SystemXmlRules`, on automatically for System.Xml-attributed types) | Yes | `SystemXmlCompatibilityTests` against XmlSerializer itself |
| Exact output (declaration, two-space indentation, `xmlns:xsi`/`xmlns:xsd` on the root) | `XmlSerializerDefaults.SystemXml` | Yes | Identical text in the differential tests |
| `DataType` (XML Schema types) | Every type XmlSerializer accepts, with its results, and more .NET types (`BigInteger`, `int` for `gYear`, `DateOnly` for partial dates) | Yes, and more | |
| `[XmlInclude]` + `xsi:type`; `XmlElement(Type)` per type | Same | Yes | |
| `IXmlSerializable` | Supported through a bridge (System.Xml reader/writer on a copy) | Partial | Slower; port hot types to `XmlConverter<T>` |
| `XmlAttributeOverrides` | Contract modifiers | Yes (different API) | |
| `new XmlSerializer(type, root)` / default namespace arguments | `XmlTypeInfo.ElementName` / `Namespace` in a modifier, `XmlSerializerNamespaces` in options | Yes (different API) | |
| `UnknownElement` / `UnknownAttribute` / `UnknownNode` / `UnreferencedObject` events | `XmlSerializerOptions.OnUnmappedNode`; `[XmlAnyElement]` / `[XmlAnyAttribute]` capture, or `UnmappedMemberHandling.Disallow` | Yes | One callback for elements, attributes and text (2026-11-26), with name, namespace, value, type and position; no `UnreferencedObject` (SOAP encoding only) |
| `Serialize(XmlWriter)` / `Deserialize(XmlReader)` with System.Xml's reader and writer | Same, plus async versions and `DeserializeAsyncEnumerable(XmlReader)` | Yes | Streamed through the UTF-8 core; same position and declaration rules as XmlSerializer (`SystemXmlInteropTests`) |
| `sgen` / `XmlSerializerAssembly` (pre-generated serializers) | Roslyn source generator | Yes, and more | Native AOT and trimming |
| Encoded SOAP (`SoapElement`, `SoapType`, `SoapReflectionImporter`, rpc/encoded) | — | By design | |
| `XmlSchemaProvider`, `XmlSerializerAssembly`, `XmlReflectionImporter`, `XmlMapping` | Ignored safely | N/A | |
| Dictionaries | Yes | New | XmlSerializer throws |
| Constructors with parameters, `required` members, get-only collections filled in place | Yes | New | |
| Object references and cycles | `ReferenceHandler.Preserve` | New | XmlSerializer cannot |
| Async, `Stream` streaming, pipes, `IAsyncEnumerable<T>` | Yes | New | |
| Ignore namespaces on read, exact namespace prefixes on write | Yes | New | |
| Nullable reference annotations, required constructor parameters, `Strict` preset | Yes | New | |
| Performance (an order of 10 / 1,000 lines, reflection-based contracts) | Serialize: 0.68× / 0.74× of System.Xml's time, 0.14× / 0.03× of its allocations. Deserialize: 0.53× / 0.50× of the time, 0.43× / 0.54× of the allocations (string input; a `Stream` 0.57× / 0.55×) | New | BenchmarkDotNet, 2026-10-15 |

### 2.7 DataContractSerializer

| `DataContractSerializer` | XmlNext.Text.Xml | Status | Notes |
|---|---|---|---|
| `[DataContract]` / `[DataMember]` / `[CollectionDataContract]` / `[EnumMember]` | Same rules for those types (`DataContractRules`, automatic) | Yes | `DataContractCompatibilityTests` against DataContractSerializer |
| POCO rules (types without attributes) | `DataContractRules = true` | Yes | |
| Names, namespaces (`http://schemas.datacontract.org/2004/07/…`), order, `ArrayOf…`, `KeyValueOf…` | Same | Yes | |
| `[KnownType(typeof(...))]` on the type or its bases | Same | Partial | Known types from methods, from containers and `DataContractResolver` are not used |
| `IsReference = true` (`z:Id` / `z:Ref`) | Same | Yes | |
| `IExtensibleDataObject` (round-tripping unknown members) | Same | Yes | Unknown elements are written after the known members |
| `[Serializable]` (fields) | Same, with `DataContractRules = true` | Partial | Reflection only; `ISerializable` is not supported |
| Generic name formats (`Name = "…{0}"`) and the generated hash suffix | — | **No** | |
| `NetDataContractSerializer`, `DataContractJsonSerializer` | — | N/A | |
| Binary XML / MTOM encodings | MTOM through XmlNext.Text.Xml.Soap | **Partial** | See §2.1 |

### 2.8 Gaps against System.Xml

| Priority | Gap | Why |
|---|---|---|
| — | Schema validation (reader or DOM against an `XmlSchemaSet`) | Done (2026-11-26): `Validate` on both DOMs, delegated to System.Xml |
| — | XPath variables and custom functions | Done in the XPath 3.1 engine: variables (2026-11-24), `XPath3CompileOptions.Functions` (2026-11-26) |
| — | Unknown-node callbacks on the serializer | Done (2026-11-26): `XmlSerializerOptions.OnUnmappedNode` |
| P3 | XSLT | XSLT 1.0 done (2026-11-24); XPath 3.1 engine done (2026-11-26); XSLT 2.0/3.0 core in progress |
| — | `IExtensibleDataObject`, `[Serializable]` for data contracts | Done (2026-11-27); `ISerializable` is not supported |
| P3 | WS-Security X.509 signatures in XmlNext.Text.Xml.Soap | Done (2026-11-24): envelopes, SoapClient and MapSoapService |
| P3 | Binary XML | Needed for WCF's `net.tcp` (MTOM done 2026-11-27) |
| P3 | DOM change events, `XName` / `XNamespace`, `XPathNavigator` | Low demand (schema inference done 2026-11-27: `dotnet xmlgen infer`) |
| — | DTD processing, external entities and resources | By design (security) |

**New compared with System.Xml:** the UTF-8, low-allocation design (about half of the time and allocations for deserialization), a pooled read-only DOM, async and streaming serialization over streams and pipes, Native AOT through source generation, dictionaries, constructors, references, nullable annotations, contract modifiers instead of `XmlAttributeOverrides`, exact control of namespace prefixes, and a code generator that updates models in place.

---

## Part 3: WCF

WCF is a whole communication stack: service model, serialization, encoders, transports, security, reliability and hosting. XmlNext.Text.Xml.Soap covers the **message** layer: what goes inside the envelope, and the contracts that describe it. Sending and receiving messages (HTTP) is the next roadmap item. This part compares WCF on .NET Framework, the WCF client on .NET (System.ServiceModel.* packages) and CoreWCF (WCF services on ASP.NET Core).

### 3.1 Contracts

| WCF | XmlNext.Text.Xml.Soap | Status | Notes |
|---|---|---|---|
| `[ServiceContract]` (name, namespace, inheritance) | Read as it is, or `[SoapServiceContract]`; `SoapServiceContract.FromType`, or a generated context | Yes | `ContractDescription` comparisons in the tests |
| `[OperationContract]`: name, `Action`, `ReplyAction` (defaults, `"*"`), `IsOneWay`, sync/`Async`/`Begin…End` pairs | Same | Yes | |
| `[XmlSerializerFormat]` (document / RPC style) | Same | Yes | |
| `[DataContractFormat]` (WCF's default: DataContractSerializer) | Operations without `[XmlSerializerFormat]` use DataContractSerializer's rules (`Style` from `[DataContractFormat]`); with the native attributes, `[SoapDataContractFormat]` | Yes | `WcfDataContractTests` against WCF's formatter, native twin compared |
| `[MessageContract]`, `[MessageHeader]`, `[MessageHeaderArray]`, `[MessageBodyMember]` (wrapping, order, namespaces, `mustUnderstand`, `actor`, `relay`) | Same, also non-public members | Yes | Identical envelopes to `TypedMessageConverter` |
| Plain parameters, `ref` / `out`, `[MessageParameter]`, `[return: MessageParameter]` | `SerializeRequest` / `DeserializeRequest` / `SerializeReply` / `DeserializeReply` | Yes | `WcfOperationTests` against WCF's operation formatter |
| `[FaultContract]` (detail type, action, name, namespace) | `SoapOperation.Faults`, `FindFault` | Yes | |
| `MessageHeader<T>`, untyped `Message` | `SoapHeaderBlock<T>`, `SoapRawHeaderBlock`, `SoapEnvelope<T>` | Partial | Different API; no `Message` class with headers and body reader |
| `[ServiceKnownType]` | Same, or `[SoapServiceKnownType]`; `SoapOperation.KnownTypes` | Partial | `typeof` form only (no method-name form); not for `object` members |
| SOAP encoding (`OperationFormatUse.Encoded`) | Rejected | By design | |
| Duplex contracts (`CallbackContract`), sessions (`SessionMode`), `[TransactionFlow]` | — | **No** | |

### 3.2 Messages and encodings

| WCF | XmlNext.Text.Xml.Soap | Status | Notes |
|---|---|---|---|
| SOAP 1.1 and 1.2 envelopes | Same; the version is detected on read | Yes | |
| `FaultException`, `FaultException<T>`, `MessageFault` (codes, subcodes, reasons, details, node, actor/role) | `SoapFault` (version neutral), `SoapFaultException`, `SoapFaultException<TDetail>` for declared faults | Yes | |
| `mustUnderstand` processing | Same default (a fault for unknown targeted headers), `MustUnderstandHandling` to change it | Yes | |
| Text encoder | The SOAP serializer (UTF-8; other encodings read) | Yes | |
| Streamed transfer mode (`TransferMode.Streamed`) | Envelopes stream from and to `Stream`, `PipeReader` and `PipeWriter`; large bodies are never held as text | Yes | |
| Binary encoder (`net.tcp`, `BinaryMessageEncodingBindingElement`) | — | **No** | |
| MTOM (`MtomMessageEncodingBindingElement`) | `SoapClientOptions.UseMtom`; the endpoint reads MTOM requests and answers them with MTOM; `SoapMtom` for the envelope API | Yes | SOAP 1.1 and 1.2, binary values of 1024 bytes or more as parts (as WCF); signed MTOM is not written (signed MTOM is read) |
| `IClientMessageInspector`, `IDispatchMessageInspector`, message filters | `InspectMessage` on `SoapClientOptions` / `SoapServiceOptions` (whole envelopes, replaceable); `OnRequest` / `OnResponse` for typed values and header blocks | Yes | Buffered copies, no `Message` object model; no message filters |

### 3.3 WS-* protocols

| WCF | XmlNext.Text.Xml.Soap | Status | Notes |
|---|---|---|---|
| WS-Addressing 1.0 and August 2004 (`MessageHeaders`, `EndpointAddress`, reference parameters, `ReplyTo`/`FaultTo`, `RelatesTo`) | `WsAddressingHeaders`, `WsEndpointReference` | Yes | Request, reply and fault replies |
| WS-Security UsernameToken (text, digest), Timestamp | `WsSecurityHeader`, `WsUsernameToken`, `WsTimestamp` | Yes | Validation of timestamps and passwords |
| Nonce cache (replay detection) | `WsSecurityValidationOptions.NonceCache`, `WsNonceCache` | Yes | UsernameToken nonces; signed messages without a UsernameToken are not covered |
| X.509 signatures (message security: `SecurityBindingElement` with certificates) | `WsSecuritySignature`; `SoapClientOptions.Signature` / `ReplySignatureVerification`, `SoapServiceOptions.SignatureVerification` / `ReplySignature` | Partial | Body, Timestamp and chosen headers; BinarySecurityToken, issuer/serial, thumbprint and SKI references. No signature confirmation or derived keys |
| Encryption, SAML, WS-Trust, WS-SecureConversation, WS-Federation | — | **No** | |
| WS-ReliableMessaging, WS-AtomicTransaction, WS-Discovery, WS-Policy | — | **No** | |

### 3.4 Clients, services, transports and hosting

| WCF | XmlNext.Text.Xml.Soap | Status | Notes |
|---|---|---|---|
| Client: `ClientBase<T>`, `ChannelFactory<T>`, generated `…Client` classes | `SoapClient` (XmlNext.Text.Xml.Soap.Http) over `HttpClient`; dotnet-xmlgen generates `…Client : SoapClient, IContract` | Yes | Typed clients for `IHttpClientFactory`; no channel factory over an interface at run time |
| `SOAPAction` (SOAP 1.1 header) and `action=` (SOAP 1.2 content type) | Set by `SoapClient` | Yes | |
| Bindings: `BasicHttpBinding`, `WSHttpBinding`, `NetTcpBinding`, `NetNamedPipeBinding`, `WebHttpBinding`, custom bindings | — | **No** | The HTTP work targets the `BasicHttpBinding` and WS-Addressing cases |
| Transport security (HTTPS, Windows authentication, client certificates) | — | **No** | Comes from `HttpClient` / ASP.NET Core once the HTTP layer exists |
| Service hosting: `ServiceHost`, CoreWCF on ASP.NET Core | `MapSoapService` (XmlNext.Text.Xml.Soap.AspNetCore): dispatch by action, faults, WS-Addressing replies, WS-Security checks | Yes | HTTP only; implementations through reflection or `ISoapService` (AOT) |
| Instancing, concurrency, throttling, sessions | — | **No** | ASP.NET Core's own model would apply |
| Behaviors (`IServiceBehavior`, `IOperationBehavior`, `IErrorHandler`), configuration (`system.serviceModel`) | — | **No** | |
| Metadata: WSDL export, MEX, `?wsdl` | `SoapWsdlExporter`; `MapSoapService` answers `?wsdl` / `?singleWsdl` | Partly | WSDL 1.1 in one document, document/literal; no MEX or WS-Policy |

### 3.5 Tooling

| WCF tooling | dotnet-xmlgen | Status | Notes |
|---|---|---|---|
| `dotnet-svcutil` / `svcutil.exe`: data types and contracts from WSDL (files or URLs) | Same, with XmlNext.Text.Xml.Soap's attributes, or WCF's (`--wcf`) | Yes | |
| Client classes (`…Client : ClientBase<T>`) and configuration | `…Client : SoapClient`, with the WSDL's address, SOAP version and WS-Addressing as defaults | Yes | No configuration file; options in code |
| `[DataContract]` types (svcutil's default when the schema allows) | `--data-contract` (.NET's `XsdDataContractImporter`) | Yes | From XSD and WSDL; wrapped operations take parameters. Falls back to XmlSerializer-style types, with a warning, as svcutil does. Dictionaries need the tool on .NET 11 |
| Plain-parameter operations (svcutil's default) | Message contracts for document style; parameters for RPC style with `--wcf`, and for wrapped operations with `--data-contract` | Partial | Both describe the same messages; XmlSerializer-style document operations stay message contracts |
| Reusing types from referenced assemblies (`--reference`), collection type choice (`--collectionType`), per-namespace C# namespaces (`--namespace *,X`) | `--reference`, `--collection-type`, `--namespace-map` | Yes | Referenced types matched by `[XmlType]` name and namespace (not for `--data-contract`); type names stay unique across namespaces (2026-11-27) |
| `--sync`, `--internal`, `--wrapped` | Sync and task methods always; `--internal` | Partial | |
| MEX / WS-Policy import | — | **No** | WSDL 1.1 only |
| — | In-place updates (renames, edits kept, `[Obsolete]` for removed items), settings files, MSBuild generation, incremental builds that track imports, substitution groups, adoption of existing svcutil code (`--adopt`) | New | |
| — | Generated code works without System.ServiceModel, and with Native AOT | New | |

### 3.6 Gaps against WCF

| Priority | Gap | Why |
|---|---|---|
| — | Generated service bases | Done (2026-10-20): `--service-bases` |
| — | MTOM | Done (2026-11-27) |
| — | Reuse of referenced types, per-namespace mapping | Done (2026-11-27): `--reference`, `--namespace-map`, `--collection-type` |
| — | Message inspectors on the service side, and body access in the client hooks | Done (2026-11-27): `InspectMessage` on `SoapClientOptions` and `SoapServiceOptions` (whole envelopes, replaceable) |
| P3 | X.509 message security, SAML, WS-Trust | Large; depends on canonicalization and XML signatures |
| P3 | Binary encoding and `net.tcp` | Mostly WCF-to-WCF traffic; a different transport |
| P3 | Duplex, sessions, reliable messaging, transactions | Low demand outside WCF-to-WCF systems |
| — | Nonce cache for UsernameToken replay detection | Done (2026-11-27) |
| — | `[ServiceKnownType]` | Done (2026-11-27) |

**New compared with WCF:** no dependency on System.ServiceModel, Native AOT and trimming, source-generated contracts, streaming envelopes over pipes, envelopes and faults usable as members of other types, replaceable converters for every header (WS-Security and WS-Addressing included), version-neutral faults, and a code generator that updates contracts in place.

---

## Overall priorities

The gaps above, ordered for the next steps:

1. **HTTP integration (done, 2026-10-28):** `HttpClient` extensions and `XmlContent` (XmlNext.Text.Xml.Http), non-generic `XmlTypeInfo` overloads, `SoapClient` (XmlNext.Text.Xml.Soap.Http) and generated clients, ASP.NET Core formatters and minimal API helpers, and the ASP.NET Core SOAP endpoint (`MapSoapService`) with WSDL publishing, and generated service bases (`--service-bases`).
2. **System.Xml interop for gradual migration (done, 2026-11-22).** The serializer over System.Xml's `XmlReader` / `XmlWriter` (sync and async), conversions between the DOMs with `Parse(XmlReader)` / `WriteTo(XmlWriter)`, and System.Xml readers and writers over the library's DOMs (`CreateReader()`, `CreateWriter()`).
3. **Source-generation option parity (done, 2026-11-22).** `Converters`, `MaxDepth`, indentation, comments, `DocumentTypeHandling`, `ReferenceHandler` and namespace prefixes on `[XmlSourceGenerationOptions]`, and an `[XmlUnmappedMemberHandling]` attribute.
4. **Validation and querying.** Schema validation (delegating to System.Xml), XPath variables and functions, reader fragments and line information.
5. **SOAP breadth.** MTOM, message inspectors, `[DataContract]` generation in dotnet-xmlgen.
6. **Large items, on demand.** XSLT, canonicalization and XML signatures (for WS-Security signatures and SAML), binary XML and `net.tcp`.

Background: the 2026-10-11 [compatibility review](COMPATIBILITY-REVIEW.md) lists the System.Xml.Serialization and WCF differences that were fixed, with their differential tests.
