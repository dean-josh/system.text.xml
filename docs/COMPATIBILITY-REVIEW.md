# Compatibility review: System.Xml.Serialization and WCF contracts (2026-10-11)

How far an application can move from `System.Xml.Serialization.XmlSerializer` and WCF (ServiceModel) to XmlNext.Text.Xml
without changing its models, contracts or wire format. This is a code review: claims about the originals are marked
**H** (high confidence) or **M** (to be confirmed by the differential tests proposed at the end).

Status words: **Same**, **Different** (works, but the output or behavior differs), **Unsupported** (fails or loses data).

## 1. Summary

| Area | Verdict |
|---|---|
| System.Xml.Serialization attributes on unchanged models (xsd.exe / svcutil) | Mostly same; 6 gaps lose data or break round-trips (§2.1) |
| Default output for plain models (no attributes) | Different by design (STJ-style defaults); 10 visible differences (§2.3) |
| WCF message contracts (XmlSerializer format) | Layout same; member-level `[XmlElement]`/`[XmlArray]` on parts ignored (§3.2) |
| WCF service contracts: names and actions | Same, except `ReplyAction="*"`, sync+async pairs and faults (§3.1) |
| WCF operations with plain parameters (dotnet-svcutil's default shape) | Unsupported (§3.3) |
| WCF without `[XmlSerializerFormat]` (DataContractSerializer) | Unsupported: always XmlSerializer rules (§3.4) |

The source generator and reflection paths agree on everything below, except where noted.

## 2. System.Xml.Serialization

### 2.1 Gaps that lose data or break round-trips (P1)

| # | Item | XmlSerializer | XmlNext.Text.Xml | Fix |
|---|---|---|---|---|
| X1 | Public fields | Always serialized (H) | Only with `IncludeFields` (`DefaultXmlTypeInfoResolver.cs` field loop) | Include public fields on System.Xml models (and with `[XmlElement]` etc. on the field) |
| X2 | Get-only / private-setter properties (not collections) | Ignored (H) | Written | Skip them on System.Xml models |
| X3 | `char` | Written as a number (`65`) (H) | Written as the character; `65` fails to read | Number on System.Xml models (and in a compatible preset) |
| X4 | `int?` with no `[XmlElement(IsNullable)]`, or `IsNullable` not set | `xsi:nil="true"` when null (H) | Omitted (the translation sets `IsNullable = false`) | Treat "not set" as nillable for `Nullable<T>`, as for `XmlArrayItem` |
| X5 | Mixed content `[XmlText][XmlAnyElement] System.Xml.XmlNode[]` (xsd.exe's mixed / `xs:any` shape) | Supported (H) | Throws at contract build | Accept System.Xml node arrays for text + any (convert at the edge, as for `XmlElement[]`) |
| X6 | `object` members (`xs:anyType`) read | `xsi:type` resolved against `[XmlInclude]` types; none gives `XmlNode[]` (H) | Only `xsd:` primitives; else the library's `XmlElement` | Resolve included types; `XmlNode[]` on System.Xml models |

### 2.2 Same as XmlSerializer

Every non-SOAP attribute is translated (`XmlRoot`, `XmlType`, `XmlElement` incl. multiple per member, `XmlAttribute`, `XmlArray`, `XmlArrayItem` incl. `NestingLevel` and multiple, `XmlText`, `XmlEnum`, `XmlIgnore`, `XmlInclude`, `XmlAnyElement`, `XmlAnyAttribute`, `XmlChoiceIdentifier` incl. arrays, `XmlNamespaceDeclarations`, `DefaultValue`); `XmlSerializerAssembly`, `XmlSchemaProvider` and the SOAP-encoding attributes are ignored safely. `XSpecified` / `ShouldSerializeX`, `IXmlSerializable`, System.Xml DOM members (`XmlElement`, `XmlNode`, `XmlAttribute[]`), `XmlSerializerNamespaces`, `ArrayOfString` / `ArrayOfArrayOfInt` names, `TimeSpan` (`xs:duration`), `Guid`, `byte[]`, `bool`, numbers (INF, NaN, -0, round-trip formats), `date`; reading: any element order, first duplicate wins, unknown content skipped, root name/namespace checked, case-sensitive names, `xsi:nil`, CDATA.

### 2.3 Default output differences (P2)

These follow from the STJ-style defaults chosen in step 1 (documented in COMPARISON.md); on System.Xml models some of them should switch (see decision D1).

| # | Item | XmlSerializer (H) | XmlNext.Text.Xml |
|---|---|---|---|
| X7 | XML declaration | Written (`utf-8` streams, `utf-16` strings) | Off |
| X8 | Indentation | On, 2 spaces | Off |
| X9 | `xmlns:xsi` / `xmlns:xsd` on the root | Always | Declared where used |
| X10 | Member order | Fields before properties per class ("Everett order") | Properties before fields |
| X11 | Generic type names | `PairOfInt32String` (CLR names) | `PairOfIntString` |
| X12 | Collection class `Items : List<Item>` as root | `ArrayOfItem` | `Items` |
| X13 | `DateTime` / `DateTimeOffset` text | Fraction trimmed (`…T09:30:00`) | `…T09:30:00.0000000` (reads either) |
| X14 | Null `int?` on plain models | `xsi:nil` | Omitted (decision: optional = nullable) |
| X15 | `XSpecified` on attribute-free classes reached from a System.Xml model | Applied | Not applied (decision: only on System.Xml models) |
| X16 | Empty string | `<X />` | `<X></X>` (same infoset) |

### 2.4 Edge cases (P3)

Undefined enum values (XmlSerializer throws, we write the number); flags enum 0 without a zero member (`""` vs `0`) and flag order; derived instance without `[XmlInclude]` (throws vs written as base); `Form=Qualified` attributes and `XmlArrayItem` namespaces (inherit context / `XmlArray` namespace, M); `XmlText` written in member order (M); `XmlRoot.IsNullable=false` for a null root; mixed `Order` on some members only (XmlSerializer throws); overridden properties keep the base position (M); whitespace-only strings (M); `DataType="time"` UTC suffix `Z` (M); `MakePascal` for 1–2 character names; `object` members holding `Guid` / `char` / `TimeSpan` (`xsi:type` in the `microsoft.com/wsdl/types` namespace).

## 3. WCF (ServiceModel)

### 3.1 Service contracts

| # | Item | WCF (H) | XmlNext.Text.Xml | Verdict |
|---|---|---|---|---|
| W1 | Contract name / namespace, operation name, `Action` / `ReplyAction` defaults, inherited contracts, `IsOneWay`, `Async` / `Begin` stripping, `[XmlSerializerFormat]` operation over contract | | | Same |
| W2 | `ReplyAction = "*"` (every dotnet-svcutil ASMX contract) | No reply action | Kept as `"*"` (as `ContractDescription`); `CreateReply(op)` writes no Action | Done (B) |
| W3 | `X` and `XAsync` both present (`dotnet-svcutil --sync`) | Merged into one operation | Merged; the synchronous method describes the operation (reflection and generator) | Done (B) |
| W4 | `[FaultContract]` (detail type, Action `{ns}/{contract}/{op}{Detail}Fault`, Name, Namespace) | Modelled | `SoapOperation.Faults` / `FindFault` (`SoapFaultContract`), WCF's defaults; differential test | Done (B) |
| W5 | Empty contract namespace | Action `urn:{contract}/{op}` | Same | Done (B) |
| W6 | `[ServiceKnownType]`, `[DataContractFormat]` on an operation | Honored | Ignored | P3 |
| W7 | Encoded use | — | Rejected by both: `FromType` throws, the generator reports error STXGEN007 | Done (B, D7) |
| W8 | Operation order by reflection | Declaration | Declaration (metadata token order) | Done (B) |

### 3.2 Message contracts (XmlSerializer format)

Same: wrapper name/namespace defaults, part and header names and namespaces, `IsWrapped=false`, `Order` then name, duplicate header or part names rejected (WCF throws `InvalidMessageContractException`; the documentation's "base-most member wins" was wrong, found by the differential tests), unmarked members excluded, `[MessageHeaderArray]`, `mustUnderstand` / `actor` / `relay`, complex headers, array part as a container with item-type children, unknown parts and headers ignored, wrong wrapper rejected.

| # | Item | WCF | XmlNext.Text.Xml | Fix |
|---|---|---|---|---|
| W9 | `[XmlElement]` / `[XmlArray]` / `[XmlArrayItem]` / `DataType` / `Form` / `IsNullable` on parts and headers (dotnet-svcutil emits them, e.g. `XmlElement(Form=Unqualified)`, `XmlElement("Item")` for inline arrays) | Honored (H) | Ignored: parts use the type's contract and the member name | Done (B): parts are written and read through the member's own mapping (`XmlMemberElementMapping`), the part's name and namespace as defaults; differential tests with svcutil shapes. Headers too: `DataType`, `IsNullable` and `Nullable<T>` (`xsi:nil`) as WCF; a header whose `[XmlElement]`/`[XmlArray]` names it differently is rejected, as WCF does. A part's `[XmlElement]` name wins over `MessageBodyMember.Name` (confirmed) |
| W10 | Public fields as parts / headers | Yes | Fixed in 3b | Same |
| W11 | Non-public members (private, protected, internal) | Allowed (H) | Included (reflection and generator, `[UnsafeAccessor]`) | Done (B) |
| W12 | Default namespace = the service contract's | Per use (H) | Global registry, first registration wins; reflection must call `FromType` before the first message | Pass the operation/namespace explicitly (P2) |
| W13 | Header order; part order for equal `Order` | Sorted by namespace, then name (M) | Header declaration order; parts by name | Done (B): headers sorted by namespace, then name (ordinal), confirmed against WCF |
| W14 | Unknown `mustUnderstand` header targeting us | Fault (H) | Default (`MustUnderstandHandling` null): faults when reading a message contract; a `SoapEnvelope<T>` keeps the block. WS-Addressing and `KnownHeaders` count as understood | Done (B, D6) |
| W15 | Null part | Omitted (M) | Omitted | Confirm |
| W16 | `MessageHeader<T>`, RPC style (unqualified parts), empty wrapped body, duplicate header | | | P3 |

### 3.3 Operations with plain parameters (P1)

dotnet-svcutil generates message contracts only with `--messageContract`, for headers, or when an operation cannot be unwrapped; most operations take and return plain values. WCF writes them as document/literal wrapped (H):

```xml
<Op xmlns="{contract ns}"><p1>…</p1><p2>…</p2></Op>
<OpResponse xmlns="{contract ns}"><OpResult>…</OpResult><outParam>…</outParam></OpResponse>
```

with `[MessageParameter(Name)]`, `[return: MessageParameter]`, `ref` (both messages) and `out` (reply only), and the parameters' `[XmlElement]` attributes. XmlNext.Text.Xml cannot write or read these messages today. Proposed API:

```csharp
SoapOperation op = context.IService.FindOperation("GetData")!;
string request = SoapSerializer.SerializeRequest(op, [42]);                    // client
SoapOperationReply reply = SoapSerializer.DeserializeReply(op, responseXml);   // ReturnValue, OutValues
object?[] args = SoapSerializer.DeserializeRequest(op, requestXml);            // service
string response = SoapSerializer.SerializeReply(op, result, outValues);
```

Implementation: one synthetic wrapped message contract per message (a property per parameter, with its attributes), reusing the message contract code; the generator emits these contracts so Native AOT works.

### 3.4 DataContractSerializer (P1 decision)

Without `[XmlSerializerFormat]`, WCF uses the DataContractSerializer: types in `http://schemas.datacontract.org/2004/07/{CLR namespace}`, members alphabetical then `Order`, null written as `i:nil`, `[DataContract]` / `[DataMember]` / `[CollectionDataContract]`. dotnet-svcutil also generates `[DataContract]` "RequestBody" classes for ASMX services. XmlNext.Text.Xml always applies XmlSerializer rules, so such contracts produce a different wire format (and `[DataContract]` body classes serialize empty).

### 3.5 Faults, versions, addressing

Same: SOAP 1.1 default (BasicHttpBinding), fault codes and details for XmlSerializer faults, WS-Addressing 1.0 with `mustUnderstand` on Action/To. Different: fault actions and named fault details (W4); one-way requests carry a `MessageID` (M, P3); no helper for the SOAP 1.1 `SOAPAction` / SOAP 1.2 `action=` HTTP values (P3).

### 3.6 Test corrections

`IBankService` and `IMessagingHello` in the tests have no `[XmlSerializerFormat]`, so real WCF would use the DataContractSerializer for them; they should carry `[XmlSerializerFormat]` so the expected envelopes describe what WCF writes.

## 4. Verifying "same results as the original"

The review relies on knowledge of the originals; the differences marked M, and every fix, should be proven by tests that compare with the real implementations, run in the test projects:

* **System.Xml:** golden comparisons with `System.Xml.Serialization.XmlSerializer` (both directions, text and round-trip) over a model matrix: attributed models (xsd.exe / svcutil shapes, fields, mixed content, `object`, `char`, `int?`, enums, generics, collections, inheritance) and plain models (in a compatible mode, see D1).
* **WCF:** `ContractDescription.GetContract(typeof(IService))` (names, actions, wrapper and part names, faults) and `TypedMessageConverter.Create(type, action, ns, new XmlSerializerFormatAttribute()).ToMessage(value, MessageVersion.Soap11)` / `FromMessage` (exact envelopes, both directions), from System.ServiceModel.Primitives, which the SOAP tests already reference. Plain-parameter operations: the client operation formatter of a `ChannelFactory<T>` captured by an endpoint behavior (no network), to be confirmed.
* Comparisons are namespace-aware and ignore prefixes and insignificant whitespace.

## 5. Decisions needed

* **D1 — defaults:** keep STJ-style defaults for plain models and add an XmlSerializer-compatible preset; and/or make System.Xml-attributed models behave exactly like XmlSerializer (X1–X6, X10, X14).
* **D2 — WCF scope now:** plain-parameter operations (§3.3), faults (W4), member attributes on parts (W9), DataContractSerializer (§3.4).
* **D3 — verification:** differential tests against XmlSerializer and WCF as the acceptance criteria.

## 6. Decisions and plan (project owner, 2026-10-11)

* **D1:** System.Xml-attributed models behave exactly like XmlSerializer; plain models keep the STJ-style defaults; a new `XmlSerializerDefaults.SystemXml` preset reproduces XmlSerializer everywhere.
* **D2:** all four WCF items: plain-parameter operations, member attributes on parts, contract fixes and faults, and the DataContractSerializer.
* **D3:** differential tests against XmlSerializer and WCF are the acceptance criteria.
* **D6 (W14):** a message contract faults on a `mustUnderstand` header it does not understand, as WCF; `SoapEnvelope<T>` keeps such blocks; `MustUnderstandHandling` (nullable) overrides both.
* **D7 (W7):** SOAP-encoded operations are rejected by reflection and the generator alike.
* **D8 (Phase D):** DataContractSerializer's rules apply per type to `[DataContract]` / `[CollectionDataContract]` types (as System.Xml-attributed types get XmlSerializer's), and to every type with `XmlSerializerOptions.DataContractRules`; WCF operations without `[XmlSerializerFormat]` will use them.

| Phase | Content | Status |
|---|---|---|
| A | System.Xml: X1–X6, X10 on System.Xml models (`SystemXmlRules`), the `SystemXml` preset (X7–X9, X14), global naming (X11, X12), dates (X13) and `<x />` (X16); differential tests vs XmlSerializer; WCF differential tests (discovery) and `[XmlSerializerFormat]` on the test contracts | Written, awaiting the test run |
| B | WCF: W2–W4, W9, W11–W14 and the findings of the WCF differential tests | Done |
| C | WCF operations with plain parameters (§3.3) | Done: `SoapSerializer.SerializeRequest/DeserializeRequest/SerializeReply/DeserializeReply`, `SoapParameter`; identical to WCF's own operation formatter (`WcfOperationTests`). WCF ignores System.Xml attributes on parameters and return values; so do we |
| D | DataContractSerializer format (§3.4) | In progress (D8: per type by `[DataContract]`, plus `XmlSerializerOptions.DataContractRules`). D1 done (stx52, identical to DataContractSerializer in `DataContractCompatibilityTests`). D2 written (stx53): WCF operations and message contracts without `[XmlSerializerFormat]` use the rules (`WcfDataContractTests` against WCF's DataContractSerializerOperationFormatter). D3 done (stx57): `[KnownType]` polymorphism and `IsReference` (`z:Ref` without `xsi:nil`, as DataContractSerializer) |

### Findings of the first differential run (2026-10-11)

* WCF (`TypedMessageConverter`, XmlSerializer format, SOAP 1.1) and XmlNext.Text.Xml wrote the same headers and bodies for every message contract compared: wrapped and unwrapped bodies, part order, null parts omitted, header arrays, `mustUnderstand`, dates.
* The only difference was WCF's internal `Action` header in the `http://schemas.microsoft.com/ws/2005/05/addressing/none` namespace, which WCF's HTTP transport removes before sending (the action travels as the `SOAPAction` HTTP header without WS-Addressing); the tests now remove it too.
* WCF rejects a header (or part) name declared by both a base and a derived message contract; XmlNext.Text.Xml now does the same.

