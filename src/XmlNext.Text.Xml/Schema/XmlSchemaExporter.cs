using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.Serialization.Converters;
using XmlPropertyKind = XmlNext.Text.Xml.Serialization.XmlPropertyKind;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Xml.Schema;
using XmlQualifiedName = System.Xml.XmlQualifiedName;
using XmlSchemaForm = System.Xml.Schema.XmlSchemaForm;

namespace XmlNext.Text.Xml.Schema;

/// <summary>
/// Describes the XML that XmlNext.Text.Xml reads and writes for a set of types as XML Schema (one schema per namespace).
/// Counterpart of System.Text.Json's <c>JsonSchemaExporter</c>, and of xsd.exe's schema export for XmlSerializer.
/// </summary>
/// <remarks>
/// <para>The schemas come from the configured contracts (<see cref="XmlTypeInfo"/>), so they describe what the serializer
/// does with the given options, contract modifiers and source-generated contexts included: element and attribute names
/// and namespaces, member order, optional values (<c>minOccurs="0"</c> for members that are null or omitted by default),
/// <c>xsi:nil</c> (<c>nillable</c>), choices, collections, enums, inheritance (<c>xs:extension</c>, with the derived
/// types of <c>[XmlInclude]</c>), simple content and wildcards.</para>
/// <para>Approximations: a type without a namespace of its own (<see cref="XmlTypeInfo.TypeNamespace"/>) is placed in the
/// namespace it is first used in (its members inherit that namespace when written); dictionaries, and values written by a
/// custom converter, are <c>xs:anyType</c> or <c>xs:string</c>; an <c>[XmlAnyElement]</c> member accepts only what keeps
/// the content model deterministic (XSD 1.0 cannot say "all but these"): any element in a type without elements, elements
/// of other namespaces when the type's elements are all in its own, unqualified elements when they are qualified in several
/// namespaces, and is left out when they also include unqualified ones; a derived type whose base class has no contract
/// in the options (not listed in a source-generated context) is exported with all its members, without the base.</para>
/// </remarks>
public static class XmlSchemaExporter
{
    /// <summary>Gets the schemas of <paramref name="types"/> (their root elements and every type they use) with <paramref name="options"/>' contracts.</summary>
    /// <returns>A compiled schema set with one schema per target namespace.</returns>
    public static XmlSchemaSet GetXmlSchemas(XmlSerializerOptions options, params Type[] types)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(types);
        var typeInfos = new XmlTypeInfo[types.Length];
        for (int i = 0; i < types.Length; i++)
        {
            typeInfos[i] = options.GetTypeInfo(types[i] ?? throw new ArgumentNullException(nameof(types)));
        }

        return GetXmlSchemas(typeInfos);
    }

    /// <summary>Gets the schemas of the types of <paramref name="typeInfos"/> (for example, a source-generated context's).</summary>
    /// <returns>A compiled schema set with one schema per target namespace.</returns>
    public static XmlSchemaSet GetXmlSchemas(params XmlTypeInfo[] typeInfos)
    {
        ArgumentNullException.ThrowIfNull(typeInfos);
        var exporter = new Exporter();
        foreach (XmlTypeInfo typeInfo in typeInfos)
        {
            exporter.ExportRoot(typeInfo ?? throw new ArgumentNullException(nameof(typeInfos)));
        }

        return exporter.Complete();
    }

    /// <summary>
    /// Builds the schemas of root types and of other global elements (the messages of a WSDL description, which
    /// XmlNext.Text.Xml.Soap's <c>SoapWsdlExporter</c> adds).
    /// </summary>
    internal sealed class Exporter
    {
        private static readonly XmlQualifiedName s_anyType = new("anyType", XmlSchema.Namespace);

        private readonly Dictionary<string, XmlSchema> _schemas = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, XmlQualifiedName> _types = new();
        private readonly Dictionary<XmlSchema, HashSet<string>> _imports = new();
        private readonly HashSet<XmlQualifiedName> _globalElements = new();
        private readonly HashSet<XmlQualifiedName> _globalAttributes = new();

        /// <summary>Adds the root element of <paramref name="typeInfo"/>'s type (and the types it uses); returns its name.</summary>
        public XmlQualifiedName ExportRoot(XmlTypeInfo typeInfo)
        {
            _options ??= typeInfo.Options;
            typeInfo.EnsureConfigured();
            string ns = typeInfo.Namespace ?? typeInfo.TypeNamespace ?? string.Empty;
            XmlQualifiedName type = TypeName(typeInfo.Type, null, ns);
            int colon = typeInfo.ElementName.IndexOf(':');
            var name = new XmlQualifiedName(colon < 0 ? typeInfo.ElementName : typeInfo.ElementName.Substring(colon + 1), ns);
            if (_globalElements.Add(name))
            {
                XmlSchema schema = Schema(ns);
                schema.Items.Add(new XmlSchemaElement { Name = name.Name, SchemaTypeName = Reference(schema, type), IsNillable = !typeInfo.Type.IsValueType });
            }

            return name;
        }

        /// <summary>The options whose contracts describe the types exported from now on (types already exported keep theirs).</summary>
        public void UseOptions(XmlSerializerOptions options) => _options = options;

        /// <summary>
        /// Adds a global element <paramref name="name"/> in <paramref name="ns"/> whose content is the elements of
        /// <paramref name="members"/> (each with the namespace of its elements that do not give one), in order, then optional
        /// elements of any content named <paramref name="anyElements"/> (an operation's wrapper element and its parts);
        /// returns its name. An element of that name already added is kept.
        /// </summary>
        public XmlQualifiedName AddWrapperElement(string name, string ns, IEnumerable<(XmlPropertyInfo Member, string DefaultNamespace)> members, IEnumerable<(string Name, string Namespace)>? anyElements = null)
        {
            var qualified = new XmlQualifiedName(name, ns);
            if (_globalElements.Add(qualified))
            {
                XmlSchema schema = Schema(ns);
                var sequence = new XmlSchemaSequence();
                foreach ((XmlPropertyInfo member, string defaultNamespace) in members)
                {
                    sequence.Items.Add(ElementParticle(schema, member, ns, defaultNamespace));
                }

                if (anyElements is not null)
                {
                    foreach ((string anyName, string anyNamespace) in anyElements)
                    {
                        XmlSchemaElement element = Element(schema, anyName, anyNamespace, ns, nillable: false, _ => s_anyType);
                        element.MinOccurs = 0;
                        sequence.Items.Add(element);
                    }
                }

                schema.Items.Add(new XmlSchemaElement { Name = name, SchemaType = new XmlSchemaComplexType { Particle = sequence } });
            }

            return qualified;
        }

        /// <summary>
        /// Adds a global element for each element <paramref name="member"/> is written as (a message part or header that is
        /// not wrapped; <paramref name="ns"/> is the namespace of the elements that do not give one); returns their names.
        /// </summary>
        public List<XmlQualifiedName> AddMemberElements(XmlPropertyInfo member, string ns)
        {
            var names = new List<XmlQualifiedName>();
            List<XmlElementChoice> choices = member.Choices;
            foreach (XmlElementChoice option in choices)
            {
                string optionNamespace = option.Namespace ?? ns;
                int colon = option.Name.IndexOf(':');
                string localName = colon < 0 ? option.Name : option.Name.Substring(colon + 1);
                var qualified = new XmlQualifiedName(localName, optionNamespace);
                names.Add(qualified);
                if (!_globalElements.Add(qualified))
                {
                    continue;
                }

                XmlSchema schema = Schema(optionNamespace);
                bool single = choices.Count == 1 && !member.IsInlineCollection;
                object type = single
                    ? ValueType(schema, member.PropertyType, member.DataType, member.ArrayItems, optionNamespace)
                    : ValueType(schema, option.Type, option.DataType, option.NestedItems, optionNamespace);
                var element = new XmlSchemaElement { Name = localName, IsNillable = option.IsNullable };
                SetType(element, type);
                schema.Items.Add(element);
            }

            return names;
        }

        /// <summary>
        /// Adds a global element <paramref name="name"/> in <paramref name="ns"/> of <paramref name="type"/>'s values
        /// (<c>xs:anyType</c> for XML nodes); returns its name.
        /// </summary>
        public XmlQualifiedName AddElement(string name, string ns, Type type)
        {
            var qualified = new XmlQualifiedName(name, ns);
            if (_globalElements.Add(qualified))
            {
                XmlSchema schema = Schema(ns);
                var element = new XmlSchemaElement { Name = name, IsNillable = !type.IsValueType || Nullable.GetUnderlyingType(type) is not null };
                SetType(element, ValueType(schema, type, null, null, ns));
                schema.Items.Add(element);
            }

            return qualified;
        }

        public XmlSchemaSet Complete()
        {
            var set = new XmlSchemaSet();
            foreach (XmlSchema schema in _schemas.Values)
            {
                set.Add(schema);
            }

            set.Compile();
            return set;
        }

        // ------------------------------------------------------------------ schemas and references

        private XmlSchema Schema(string ns)
        {
            if (!_schemas.TryGetValue(ns, out XmlSchema? schema))
            {
                schema = new XmlSchema { ElementFormDefault = XmlSchemaForm.Qualified };
                if (ns.Length > 0)
                {
                    schema.TargetNamespace = ns;
                    schema.Namespaces.Add("tns", ns);
                }

                schema.Namespaces.Add("xs", XmlSchema.Namespace);
                _schemas.Add(ns, schema);
                _imports.Add(schema, new HashSet<string>(StringComparer.Ordinal));
            }

            return schema;
        }

        /// <summary>A qualified name used in <paramref name="schema"/>: imports its namespace and declares a prefix for it.</summary>
        private XmlQualifiedName Reference(XmlSchema schema, XmlQualifiedName name)
        {
            string own = schema.TargetNamespace ?? string.Empty;
            if (name.Namespace != XmlSchema.Namespace && name.Namespace != own && _imports[schema].Add(name.Namespace))
            {
                var import = new XmlSchemaImport();
                if (name.Namespace.Length > 0)
                {
                    import.Namespace = name.Namespace;
                }

                schema.Includes.Add(import);
                if (name.Namespace.Length > 0)
                {
                    schema.Namespaces.Add("q" + _imports[schema].Count.ToString(CultureInfo.InvariantCulture), name.Namespace);
                }
            }

            return name;
        }

        // ------------------------------------------------------------------ types

        /// <summary>The XML Schema type of values of <paramref name="type"/> (exported on first use).</summary>
        private XmlQualifiedName TypeName(Type type, string? dataType, string contextNamespace)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (!string.IsNullOrEmpty(dataType))
            {
                return new XmlQualifiedName(dataType, XmlSchema.Namespace);
            }

            if (BuiltIn(type) is { } builtIn)
            {
                return new XmlQualifiedName(builtIn, XmlSchema.Namespace);
            }

            if (_types.TryGetValue(type, out XmlQualifiedName? known))
            {
                return known;
            }

            if (type == typeof(object) || typeof(Nodes.XmlNode).IsAssignableFrom(type) || type == typeof(XmlElement) || SystemXmlNodes.IsNodeType(type))
            {
                return s_anyType;
            }

            XmlTypeInfo typeInfo;
            try
            {
                typeInfo = Options.GetTypeInfoInternal(type);
                typeInfo.EnsureConfigured();
            }
            catch (NotSupportedException)
            {
                return s_anyType;
            }

            if (type.IsEnum)
            {
                return ExportEnum(typeInfo, contextNamespace);
            }

            return typeInfo.Kind switch
            {
                XmlTypeInfoKind.Object => ExportComplex(typeInfo, contextNamespace),
                XmlTypeInfoKind.Enumerable => ExportArray(typeInfo, contextNamespace),
                XmlTypeInfoKind.None when typeInfo.Converter.SupportsSimpleContentInternal => new XmlQualifiedName("string", XmlSchema.Namespace),
                _ => s_anyType, // dictionaries, custom converters
            };
        }

        /// <summary>The options of the contracts being exported (those of the first root).</summary>
        private XmlSerializerOptions Options => _options ?? throw new InvalidOperationException("No root type.");

        private XmlSerializerOptions? _options;

        private static string? BuiltIn(Type type)
        {
            if (type == typeof(string) || type == typeof(char) || type == typeof(Guid))
            {
                return "string";
            }

            if (type == typeof(bool)) return "boolean";
            if (type == typeof(sbyte)) return "byte";
            if (type == typeof(byte)) return "unsignedByte";
            if (type == typeof(short)) return "short";
            if (type == typeof(ushort)) return "unsignedShort";
            if (type == typeof(int)) return "int";
            if (type == typeof(uint)) return "unsignedInt";
            if (type == typeof(long)) return "long";
            if (type == typeof(ulong)) return "unsignedLong";
            if (type == typeof(float)) return "float";
            if (type == typeof(double)) return "double";
            if (type == typeof(decimal)) return "decimal";
            if (type == typeof(DateTime) || type == typeof(DateTimeOffset)) return "dateTime";
            if (type == typeof(TimeSpan)) return "duration";
            if (type == typeof(byte[])) return "base64Binary";
            if (type == typeof(Uri)) return "anyURI";
#if NET
            if (type == typeof(DateOnly)) return "date";
            if (type == typeof(TimeOnly)) return "time";
            if (type == typeof(Int128) || type == typeof(UInt128)) return "integer";
#endif
            return type.FullName switch
            {
                "System.Numerics.BigInteger" => "integer",
                "System.Xml.XmlQualifiedName" => "QName",
                _ => null,
            };
        }

        private XmlQualifiedName ExportEnum(XmlTypeInfo typeInfo, string contextNamespace)
        {
            string ns = typeInfo.TypeNamespace ?? contextNamespace;
            var name = new XmlQualifiedName(typeInfo.TypeName, ns);
            _types[typeInfo.Type] = name;

            var restriction = new XmlSchemaSimpleTypeRestriction { BaseTypeName = new XmlQualifiedName("string", XmlSchema.Namespace) };
            if (typeInfo.Converter is IXmlEnumConverter enumConverter)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, object> value in enumConverter.GetNamedValues())
                {
                    if (seen.Add(value.Key))
                    {
                        restriction.Facets.Add(new XmlSchemaEnumerationFacet { Value = value.Key });
                    }
                }
            }

            XmlSchema schema = Schema(ns);
            var simpleType = new XmlSchemaSimpleType { Name = name.Name };
            if (typeInfo.Type.IsDefined(typeof(FlagsAttribute), inherit: false))
            {
                // [Flags]: space-separated names (xs:list).
                simpleType.Content = new XmlSchemaSimpleTypeList { ItemType = new XmlSchemaSimpleType { Content = restriction } };
            }
            else
            {
                simpleType.Content = restriction;
            }

            schema.Items.Add(simpleType);
            return name;
        }

        /// <summary>A root or member collection type: <c>ArrayOfX</c>, a sequence of its item elements.</summary>
        private XmlQualifiedName ExportArray(XmlTypeInfo typeInfo, string contextNamespace)
        {
            string ns = typeInfo.TypeNamespace ?? contextNamespace;
            var name = new XmlQualifiedName(typeInfo.TypeName, ns);
            _types[typeInfo.Type] = name;

            XmlSchema schema = Schema(ns);
            var complexType = new XmlSchemaComplexType { Name = name.Name };
            schema.Items.Add(complexType);
            Type? itemType = (typeInfo.Converter as IXmlCollectionConverter)?.ElementType;
            if (itemType is null)
            {
                complexType.Particle = new XmlSchemaSequence { Items = { new XmlSchemaAny { MinOccurs = 0, MaxOccursString = "unbounded", ProcessContents = XmlSchemaContentProcessing.Lax } } };
                return name;
            }

            string itemName = ItemElementName(itemType);
            complexType.Particle = new XmlSchemaSequence
            {
                Items = { ItemElement(schema, itemName, itemType, null, !itemType.IsValueType || Nullable.GetUnderlyingType(itemType) is not null, ns) },
            };
            return name;
        }

        /// <summary>The default name of a collection's item elements: the item type's XML type name.</summary>
        private string ItemElementName(Type itemType) =>
            Options.TryGetTypeInfoInternal(Nullable.GetUnderlyingType(itemType) ?? itemType) is { } itemInfo ? itemInfo.TypeName : XmlTypeNames.GetTypeName(itemType);

        private XmlSchemaElement ItemElement(XmlSchema schema, string name, Type type, string? dataType, bool nillable, string ns) =>
            new()
            {
                Name = name,
                SchemaTypeName = Reference(schema, TypeName(type, dataType, ns)),
                MinOccurs = 0,
                MaxOccursString = "unbounded",
                IsNillable = nillable,
            };

        private XmlQualifiedName ExportComplex(XmlTypeInfo typeInfo, string contextNamespace)
        {
            _options ??= typeInfo.Options;
            string ns = typeInfo.TypeNamespace ?? contextNamespace;
            var name = new XmlQualifiedName(typeInfo.TypeName, ns);
            _types[typeInfo.Type] = name; // before the members: recursive types refer to it
            XmlSchema schema = Schema(ns);
            var complexType = new XmlSchemaComplexType { Name = name.Name, IsAbstract = typeInfo.Type.IsAbstract };
            schema.Items.Add(complexType);

            // The base class, when it has an object contract of its own: its members are inherited (xs:extension).
            XmlTypeInfo? baseInfo = BaseContract(typeInfo);
            XmlQualifiedName? baseName = baseInfo is null ? null : Reference(schema, TypeName(baseInfo.Type, null, ns));
            bool own(XmlPropertyInfo p) => baseInfo is null || p.InheritanceLevel == 0;

            // Elements, with the [XmlAnyElement] members in their place among them.
            var sequence = new XmlSchemaSequence();
            bool hasElements = Array.Exists(typeInfo.ElementProperties, p => p.Kind == XmlPropertyKind.Element);
            string? wildcard = WildcardNamespace(typeInfo, ns);
            foreach (XmlPropertyInfo property in typeInfo.ElementProperties)
            {
                if (!own(property))
                {
                    continue;
                }

                if (property.Kind == XmlPropertyKind.AnyElement)
                {
                    if (wildcard is not null)
                    {
                        sequence.Items.Add(new XmlSchemaAny
                        {
                            MinOccurs = 0,
                            MaxOccursString = property.CollectionElementType is not null ? "unbounded" : "1",
                            ProcessContents = XmlSchemaContentProcessing.Lax,
                            Namespace = wildcard,
                        });
                    }
                }
                else
                {
                    sequence.Items.Add(ElementParticle(schema, property, ns));
                }
            }

            var attributes = new List<XmlSchemaObject>();
            foreach (XmlPropertyInfo property in typeInfo.AttributeProperties)
            {
                if (own(property))
                {
                    attributes.Add(AttributeDeclaration(schema, property, ns));
                }
            }

            XmlSchemaAnyAttribute? anyAttribute = typeInfo.AnyAttributeProperty is { } any && own(any)
                ? new XmlSchemaAnyAttribute { ProcessContents = XmlSchemaContentProcessing.Lax }
                : null;

            XmlPropertyInfo? text = typeInfo.TextProperty;
            if (text is not null && !hasElements && text.TextCollectionElementType is null)
            {
                // Simple content: the text's type, extended with the attributes (or the base type's simple content).
                var extension = new XmlSchemaSimpleContentExtension
                {
                    BaseTypeName = baseName ?? Reference(schema, TypeName(text.PropertyType, text.DataType, ns)),
                };
                AddAttributes(extension.Attributes, attributes);
                extension.AnyAttribute = anyAttribute;
                complexType.ContentModel = new XmlSchemaSimpleContent { Content = extension };
                return name;
            }

            complexType.IsMixed = text is not null;
            XmlSchemaParticle? particle = sequence.Items.Count > 0 ? sequence : null;
            if (baseName is not null)
            {
                var extension = new XmlSchemaComplexContentExtension { BaseTypeName = baseName, Particle = particle };
                AddAttributes(extension.Attributes, attributes);
                extension.AnyAttribute = anyAttribute;
                complexType.ContentModel = new XmlSchemaComplexContent { Content = extension, IsMixed = complexType.IsMixed };
                complexType.IsMixed = false;
            }
            else
            {
                complexType.Particle = particle;
                AddAttributes(complexType.Attributes, attributes);
                complexType.AnyAttribute = anyAttribute;
            }

            // The derived types ([XmlInclude]) are part of the schema, so xsi:type values validate.
            if (typeInfo.PolymorphismOptions is { } polymorphism)
            {
                foreach (XmlDerivedType derived in polymorphism.DerivedTypes)
                {
                    TypeName(derived.DerivedType, null, ns);
                }
            }

            return name;
        }

        /// <summary>
        /// The namespaces an <c>xs:any</c> of the type accepts without making the content model ambiguous (XSD 1.0 cannot say
        /// "all but these"): any namespace when the type has no elements; other namespaces when all its elements are in
        /// its own; unqualified elements when its elements are qualified in several namespaces; else none (null: no wildcard).
        /// </summary>
        private static string? WildcardNamespace(XmlTypeInfo typeInfo, string ownNamespace)
        {
            var namespaces = new HashSet<string>(StringComparer.Ordinal);
            foreach (XmlPropertyInfo property in typeInfo.ElementProperties)
            {
                if (property.Kind == XmlPropertyKind.Element)
                {
                    foreach (XmlElementChoice choice in property.Choices)
                    {
                        namespaces.Add(choice.Namespace ?? ownNamespace);
                    }
                }
            }

            if (namespaces.Count == 0)
            {
                return "##any";
            }

            if (namespaces.Count == 1 && namespaces.Contains(ownNamespace))
            {
                return "##other";
            }

            return namespaces.Contains(string.Empty) ? null : "##local";
        }

        private static void AddAttributes(XmlSchemaObjectCollection target, List<XmlSchemaObject> attributes)
        {
            foreach (XmlSchemaObject attribute in attributes)
            {
                target.Add(attribute);
            }
        }

        private XmlTypeInfo? BaseContract(XmlTypeInfo typeInfo)
        {
            Type? baseType = typeInfo.Type.BaseType;
            if (baseType is null || baseType == typeof(object) || baseType == typeof(ValueType))
            {
                return null;
            }

            XmlTypeInfo? baseInfo = Options.TryGetTypeInfoInternal(baseType);
            if (baseInfo is null)
            {
                return null;
            }

            baseInfo.EnsureConfigured();
            return baseInfo.Kind == XmlTypeInfoKind.Object ? baseInfo : null;
        }

        // ------------------------------------------------------------------ members

        /// <summary>
        /// Whether a member may be absent: anything but a non-nullable value type (written always) or a required member; a
        /// member with a condition (<see cref="XmlPropertyInfo.ShouldSerialize"/>, such as XmlSerializer's <c>XSpecified</c>) may be.
        /// </summary>
        private static bool IsOptional(XmlPropertyInfo property) =>
            !property.IsRequired &&
            (property.ShouldSerialize is not null || !(property.PropertyType.IsValueType && Nullable.GetUnderlyingType(property.PropertyType) is null && !property.HasDefaultValue));

        private XmlSchemaParticle ElementParticle(XmlSchema schema, XmlPropertyInfo property, string ns, string? defaultNamespace = null)
        {
            List<XmlElementChoice> choices = property.Choices;
            bool repeated = property.IsInlineCollection;
            if (choices.Count > 1)
            {
                var choice = new XmlSchemaChoice { MinOccurs = IsOptional(property) || repeated ? 0 : 1 };
                if (repeated)
                {
                    choice.MaxOccursString = "unbounded";
                }

                foreach (XmlElementChoice option in choices)
                {
                    XmlSchemaElement element = Element(schema, option.Name, option.Namespace, ns, option.IsNullable, context => ValueType(schema, option.Type, option.DataType, option.NestedItems, context), defaultNamespace);
                    choice.Items.Add(element);
                }

                return choice;
            }

            XmlElementChoice single = choices[0];
            XmlSchemaElement result;
            if (repeated)
            {
                result = Element(schema, single.Name, single.Namespace, ns, single.IsNullable, context => ValueType(schema, single.Type, single.DataType, single.NestedItems, context), defaultNamespace);
                result.MinOccurs = 0;
                result.MaxOccursString = "unbounded";
            }
            else
            {
                result = Element(schema, single.Name, single.Namespace, ns, single.IsNullable, context => ValueType(schema, property.PropertyType, property.DataType, property.ArrayItems, context), defaultNamespace);
                result.MinOccurs = IsOptional(property) ? 0 : 1;
            }

            return result;
        }

        /// <summary>
        /// The type of an element's value: a wrapped collection (its item elements, from <paramref name="items"/> or the item
        /// type's name) is an anonymous sequence; anything else its named type.
        /// </summary>
        private object ValueType(XmlSchema schema, Type type, string? dataType, XmlItemMapping? items, string ns)
        {
            Type valueType = Nullable.GetUnderlyingType(type) ?? type;
            if (BuiltIn(valueType) is null && string.IsNullOrEmpty(dataType) && valueType != typeof(object) &&
                Options.TryGetTypeInfoInternal(valueType) is { } typeInfo && typeInfo.Kind == XmlTypeInfoKind.Enumerable &&
                (items is not null || typeInfo.Converter is IXmlCollectionConverter))
            {
                Type? itemType = (typeInfo.Converter as IXmlCollectionConverter)?.ElementType;
                var sequence = new XmlSchemaSequence();
                if (items is { Choices.Count: > 1 })
                {
                    var choice = new XmlSchemaChoice { MinOccurs = 0, MaxOccursString = "unbounded" };
                    foreach (XmlElementChoice option in items.Choices)
                    {
                        XmlSchemaElement element = Element(schema, option.Name, option.Namespace, ns, option.IsNullable, context => ValueType(schema, option.Type, option.DataType, items.Nested, context));
                        choice.Items.Add(element);
                    }

                    sequence.Items.Add(choice);
                }
                else if (items is { Choices.Count: 1 } || itemType is not null)
                {
                    XmlElementChoice? option = items?.Choices[0];
                    Type item = option?.Type ?? itemType!;
                    XmlSchemaElement element = Element(schema, option?.Name ?? ItemElementName(item), option?.Namespace, ns,
                        option?.IsNullable ?? (!item.IsValueType || Nullable.GetUnderlyingType(item) is not null),
                        context => ValueType(schema, item, option?.DataType, items?.Nested, context));
                    element.MinOccurs = 0;
                    element.MaxOccursString = "unbounded";
                    sequence.Items.Add(element);
                }

                return new XmlSchemaComplexType { Particle = sequence };
            }

            return Reference(schema, TypeName(type, dataType, ns));
        }

        /// <summary>
        /// An element named <paramref name="name"/> in <paramref name="elementNamespace"/> (null: the owner's): a local
        /// element in the owner's namespace or unqualified, else a reference to a global element of the other namespace.
        /// <paramref name="type"/> gets the element's namespace: the one a type without a namespace of its own goes into,
        /// since its members inherit it when written.
        /// </summary>
        private XmlSchemaElement Element(XmlSchema schema, string name, string? elementNamespace, string ownerNamespace, bool nillable, Func<string, object> type, string? defaultNamespace = null)
        {
            string ns = elementNamespace ?? defaultNamespace ?? ownerNamespace;
            if (ns == ownerNamespace || ns.Length == 0)
            {
                var local = new XmlSchemaElement { Name = name, IsNillable = nillable };
                if (ns.Length == 0 && (ownerNamespace.Length > 0 || !string.IsNullOrEmpty(schema.TargetNamespace)))
                {
                    // Unqualified in a schema of a namespace (the owner's, or an anonymous type there whose owner is unqualified).
                    local.Form = XmlSchemaForm.Unqualified;
                }

                SetType(local, type(ns));
                return local;
            }

            // Another namespace: a global element there, referred to.
            var qualified = new XmlQualifiedName(name, ns);
            if (_globalElements.Add(qualified))
            {
                XmlSchema other = Schema(ns);
                var global = new XmlSchemaElement { Name = name, IsNillable = nillable }; // a reference may not say it
                object value = type(ns);
                if (value is XmlQualifiedName typeName)
                {
                    global.SchemaTypeName = Reference(other, typeName);
                }
                else
                {
                    global.SchemaType = (XmlSchemaType)value;
                }

                other.Items.Add(global);
            }

            return new XmlSchemaElement { RefName = Reference(schema, qualified) };
        }

        private static void SetType(XmlSchemaElement element, object type)
        {
            if (type is XmlQualifiedName name)
            {
                element.SchemaTypeName = name;
            }
            else
            {
                element.SchemaType = (XmlSchemaType)type;
            }
        }

        private XmlSchemaObject AttributeDeclaration(XmlSchema schema, XmlPropertyInfo property, string ownerNamespace)
        {
            string ns = property.Namespace ?? string.Empty;
            var attribute = new XmlSchemaAttribute();
            Type? listItem = property.PropertyType != typeof(string) && property.PropertyType != typeof(byte[]) && string.IsNullOrEmpty(property.DataType)
                ? XmlTypeNames.GetEnumerableElementType(property.PropertyType)
                : null;
            if (listItem is not null)
            {
                // A collection attribute is written as a space-separated list (xs:list).
                attribute.SchemaType = new XmlSchemaSimpleType { Content = new XmlSchemaSimpleTypeList { ItemTypeName = Reference(schema, TypeName(listItem, null, ownerNamespace)) } };
            }
            else
            {
                attribute.SchemaTypeName = Reference(schema, TypeName(property.PropertyType, property.DataType, ownerNamespace));
            }

            attribute.Use = property.IsRequired ? XmlSchemaUse.Required : XmlSchemaUse.Optional;
            if (property.HasDefaultValue && property.DefaultValue is { } defaultValue && FormatDefault(property, defaultValue) is { } text)
            {
                attribute.DefaultValue = text;
            }

            if (ns.Length == 0)
            {
                attribute.Name = property.Name;
                return attribute;
            }

            // A qualified attribute: a global attribute of its namespace, referred to.
            var qualified = new XmlQualifiedName(property.Name, ns);
            if (_globalAttributes.Add(qualified) && ns != "http://www.w3.org/XML/1998/namespace")
            {
                XmlSchema other = Schema(ns);
                var global = new XmlSchemaAttribute { Name = property.Name };
                if (attribute.SchemaType is { } simple)
                {
                    global.SchemaType = simple;
                }
                else
                {
                    global.SchemaTypeName = Reference(other, attribute.SchemaTypeName);
                }

                other.Items.Add(global);
            }

            return new XmlSchemaAttribute { RefName = Reference(schema, qualified), Use = attribute.Use, DefaultValue = attribute.DefaultValue };
        }

        /// <summary>A default value as the attribute's text (enums by their XML names), or null when it cannot be written as text.</summary>
        private string? FormatDefault(XmlPropertyInfo property, object value)
        {
            Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (type.IsEnum && Options.TryGetTypeInfoInternal(type)?.Converter is IXmlEnumConverter enumConverter)
            {
                foreach (KeyValuePair<string, object> named in enumConverter.GetNamedValues())
                {
                    if (Equals(named.Value, value))
                    {
                        return named.Key;
                    }
                }

                return null;
            }

            return value switch
            {
                string s => s,
                bool b => b ? "true" : "false",
                double d => System.Xml.XmlConvert.ToString(d),
                float f => System.Xml.XmlConvert.ToString(f),
                IFormattable formattable when type.IsPrimitive || type == typeof(decimal) => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => null,
            };
        }
    }
}
