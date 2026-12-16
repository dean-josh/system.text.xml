using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace XmlNext.Text.Xml.SourceGeneration;

/// <summary>
/// Analyzes one serializer context and emits its source. Member discovery mirrors the reflection metadata collected by
/// <c>DefaultXmlTypeInfoResolver</c> (candidates per inheritance level, properties before fields, accessibility flags,
/// attributes including inherited ones); the runtime then applies the same contract rules to both.
/// </summary>
internal sealed partial class ContextEmitter
{
    private const string MetadataNamespace = "global::XmlNext.Text.Xml.Serialization.Metadata";
    private const string OurAttributeNamespace = "XmlNext.Text.Xml.Serialization";

    // XmlNext.Text.Xml.Soap's [SoapHeader] / [SoapBody] describe message contracts; they are read from the generated
    // attribute data at run time, like the serialization attributes.
    private const string SoapAttributeNamespace = "XmlNext.Text.Xml.Soap";
    private const string DefaultValueAttributeName = "System.ComponentModel.DefaultValueAttribute";

    // System.Xml.Serialization's attributes (xsd.exe / dotnet-svcutil models) are copied into the generated metadata like
    // ours; the run time reads them as the XmlNext.Text.Xml attributes of the same names.
    private const string SystemXmlAttributeNamespace = "System.Xml.Serialization";
    private const string DataMemberAttributeName = "System.Runtime.Serialization.DataMemberAttribute";
    private const string IgnoreDataMemberAttributeName = "System.Runtime.Serialization.IgnoreDataMemberAttribute";

    /// <summary>Whether the attribute is <c>{name}</c> of XmlNext.Text.Xml.Serialization or of System.Xml.Serialization.</summary>
    private static bool IsXmlAttribute(AttributeData attribute, string name) =>
        attribute.AttributeClass?.ToDisplayString() is { } full &&
        (full == OurAttributeNamespace + "." + name || full == SystemXmlAttributeNamespace + "." + name);

    private readonly Compilation _compilation;
    private readonly INamedTypeSymbol _context;
    private readonly CancellationToken _cancellationToken;
    private readonly INamedTypeSymbol? _contextBase;
    private readonly INamedTypeSymbol? _xmlSerializable;
    private readonly INamedTypeSymbol? _converterAttribute;
    private readonly INamedTypeSymbol? _enumerableOfT;
    private readonly INamedTypeSymbol? _dictionaryOfT;
    private readonly INamedTypeSymbol? _readOnlyDictionaryOfT;
    private readonly INamedTypeSymbol? _keyValuePairOfT;
    private readonly INamedTypeSymbol? _nonGenericDictionary;
    private readonly INamedTypeSymbol? _asyncEnumerableOfT;
    private readonly bool _hasUnsafe;
    private readonly bool _hasUnsafeAccessor;

    // Object types to generate, in discovery order.
    private readonly List<INamedTypeSymbol> _objectTypes = new();

    // Other reachable types (collections, enums, nullable values, primitives, ...), in discovery order.
    private readonly List<ITypeSymbol> _valueTypes = new();

    // [UnsafeAccessor] extern methods for members and constructors the generated code cannot access directly.
    private readonly List<string> _accessorDeclarations = new();
    private readonly HashSet<ITypeSymbol> _visited = new(SymbolEqualityComparer.Default);
    private readonly Queue<ITypeSymbol> _queue = new();
    private readonly HashSet<ITypeSymbol> _reportedConstructors = new(SymbolEqualityComparer.Default);

    // XmlSourceGenerationMode (Default = 0, Metadata = 1, Serialization = 2): the context's, and roots' own.
    private readonly Dictionary<ITypeSymbol, int> _rootGenerationModes = new(SymbolEqualityComparer.Default);
    private int? _contextGenerationMode;

    public ContextEmitter(Compilation compilation, INamedTypeSymbol context, CancellationToken cancellationToken)
    {
        _compilation = compilation;
        _context = context;
        _cancellationToken = cancellationToken;
        _contextBase = compilation.GetTypeByMetadataName("XmlNext.Text.Xml.Serialization.XmlSerializerContext");
        _xmlSerializable = compilation.GetTypeByMetadataName("System.Xml.Serialization.IXmlSerializable");
        _converterAttribute = compilation.GetTypeByMetadataName("XmlNext.Text.Xml.Serialization.XmlConverterAttribute");
        _enumerableOfT = compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1");
        _dictionaryOfT = compilation.GetTypeByMetadataName("System.Collections.Generic.IDictionary`2");
        _readOnlyDictionaryOfT = compilation.GetTypeByMetadataName("System.Collections.Generic.IReadOnlyDictionary`2");
        _keyValuePairOfT = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        _nonGenericDictionary = compilation.GetTypeByMetadataName("System.Collections.IDictionary");
        _asyncEnumerableOfT = compilation.GetTypeByMetadataName("System.Collections.Generic.IAsyncEnumerable`1");
        _hasUnsafe = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.Unsafe") is { } unsafeType &&
                     compilation.IsSymbolAccessibleWithin(unsafeType, context);

        // [UnsafeAccessor] (.NET 8+) reaches non-public and init-only members without reflection. Only the runtime's own
        // attribute counts (a polyfill on an older target would compile but do nothing).
        _hasUnsafeAccessor = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.UnsafeAccessorAttribute") is { } accessorType &&
                             SymbolEqualityComparer.Default.Equals(accessorType.ContainingAssembly, compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly);
    }

    public List<Diagnostic> Diagnostics { get; } = new();

    private Location ContextLocation => _context.Locations.FirstOrDefault() ?? Location.None;

    public string? Emit()
    {
        if (!Validate())
        {
            return null;
        }

        // Roots: [XmlSerializable(typeof(T), TypeInfoPropertyName = "...")]
        var roots = new List<(ITypeSymbol Type, string PropertyName)>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal)
        {
            _context.Name, "Default", "Options", "GetTypeInfo", "GeneratedSerializerOptions", "GetTypeInfoCore",
            "Equals", "GetHashCode", "ToString", "GetType", "MemberwiseClone",
        };
        foreach (AttributeData attribute in _context.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != XmlSourceGenerator.XmlSerializableAttributeName ||
                attribute.ConstructorArguments.Length != 1 ||
                attribute.ConstructorArguments[0].Value is not ITypeSymbol rootType)
            {
                continue;
            }

            if (!_compilation.IsSymbolAccessibleWithin(rootType, _context))
            {
                Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.TypeNotSupported, ContextLocation, rootType.ToDisplayString(), "it is not accessible from the context"));
                continue;
            }

            string? requested = attribute.NamedArguments.FirstOrDefault(n => n.Key == "TypeInfoPropertyName").Value.Value as string;
            string name = MakeUnique(requested ?? PropertyNameFor(rootType), usedNames);
            if (IsServiceContract(rootType))
            {
                AddServiceRoot((INamedTypeSymbol)rootType, name); // a SoapServiceContract property; its operations' types are generated
                continue;
            }

            if (attribute.NamedArguments.FirstOrDefault(n => n.Key == "GenerationMode").Value.Value is int rootMode && rootMode != 0)
            {
                _rootGenerationModes[rootType] = rootMode;
            }

            roots.Add((rootType, name));
            Enqueue(rootType);
        }

        while (_queue.Count > 0)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            Visit(_queue.Dequeue());
        }

        return Write(roots);
    }

    private bool Validate()
    {
        foreach (INamedTypeSymbol type in new[] { _context }.Concat(_context.ContainingTypesOutward()))
        {
            if (type.IsGenericType)
            {
                Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.GenericContextNotSupported, ContextLocation, _context.Name));
                return false;
            }

            foreach (SyntaxReference reference in type.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax(_cancellationToken) is TypeDeclarationSyntax declaration &&
                    !declaration.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                {
                    Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.ContextMustBePartial, ContextLocation, type.Name));
                    return false;
                }
            }
        }

        for (INamedTypeSymbol? baseType = _context.BaseType; ; baseType = baseType.BaseType)
        {
            if (baseType is null)
            {
                Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.ContextMustDeriveFromXmlSerializerContext, ContextLocation, _context.Name));
                return false;
            }

            if (SymbolEqualityComparer.Default.Equals(baseType, _contextBase))
            {
                return true;
            }
        }
    }

    // ------------------------------------------------------------------ type discovery

    private void Enqueue(ITypeSymbol? type)
    {
        if (type is not null && type.TypeKind is not (TypeKind.Error or TypeKind.TypeParameter or TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Dynamic) &&
            _visited.Add(type))
        {
            _queue.Enqueue(type);
        }
    }

    private void Visit(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array)
        {
            _valueTypes.Add(array);
            Enqueue(array.ElementType);
            return;
        }

        if (type is not INamedTypeSymbol named)
        {
            return;
        }

        string? reason = GetObjectSkipReason(named, out bool isObject);
        if (!isObject)
        {
            _valueTypes.Add(named);

            // Not an object contract (primitive, enum, collection, ...): reach its item and argument types.
            foreach (ITypeSymbol argument in named.TypeArguments)
            {
                Enqueue(argument);
            }

            INamedTypeSymbol? enumerable = named.AllInterfaces.FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
                ?? FindGenericInterface(named, _asyncEnumerableOfT);
            if (enumerable is not null)
            {
                Enqueue(enumerable.TypeArguments[0]);
            }

            return;
        }

        if (reason is not null)
        {
            Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.TypeNotSupported, ContextLocation, named.ToDisplayString(), reason));
            return;
        }

        _objectTypes.Add(named);
        foreach (MemberCandidate member in GetCandidates(named))
        {
            if (IsSoapHandledMember(member))
            {
                continue; // written and read by XmlNext.Text.Xml.Soap itself: no contract for its type
            }

            if (member.Attributes.Any(a => IsXmlAttribute(a, "XmlAnyAttributeAttribute") || IsXmlAttribute(a, "XmlNamespaceDeclarationsAttribute")))
            {
                continue; // captured attributes / declarations: no converter for the member type
            }

            Enqueue(member.Type);
            foreach (AttributeData attribute in member.Attributes)
            {
                // Only element/item mappings name data types; [XmlConverter(typeof(...))] names a converter.
                if (!IsXmlAttribute(attribute, "XmlElementAttribute") && !IsXmlAttribute(attribute, "XmlArrayItemAttribute"))
                {
                    continue;
                }

                foreach (TypedConstant argument in attribute.ConstructorArguments.Concat(attribute.NamedArguments.Select(n => n.Value)))
                {
                    if (argument.Kind == TypedConstantKind.Type && argument.Value is ITypeSymbol referenced)
                    {
                        Enqueue(referenced); // [XmlElement(Type = ...)], [XmlArrayItem(typeof(...))]
                    }
                }
            }
        }

        foreach (INamedTypeSymbol derived in GetDerivedTypes(named))
        {
            Enqueue(derived);
        }

        // [XmlChoiceIdentifier] targets may be non-public members that are not candidates; their enum types need converters.
        foreach (string target in GetChoiceTargets(named))
        {
            Enqueue(FindChoiceTarget(named, target)?.Type);
        }

        if (GetConstruction(named).Parameters is { } parameters)
        {
            foreach (IParameterSymbol parameter in parameters)
            {
                Enqueue(parameter.Type);
            }
        }
    }

    /// <summary>
    /// A message contract member ([SoapHeader] / [SoapBody]) whose type XmlNext.Text.Xml.Soap writes and reads itself:
    /// <c>WsAddressingHeaders</c> (several header blocks, written by the converters of their values) or a <c>SoapFault</c>.
    /// The SOAP library never asks the context for their contracts, so none are generated. Other header types (for example
    /// <c>WsSecurityHeader</c>) are written by their converters and get contracts like any member type.
    /// </summary>
    private static bool IsSoapHandledMember(MemberCandidate member)
    {
        if (member.Type is not INamedTypeSymbol type ||
            !member.Attributes.Any(a => a.AttributeClass?.ToDisplayString() is SoapAttributeNamespace + ".SoapHeaderAttribute" or SoapAttributeNamespace + ".SoapBodyAttribute"
                or ServiceModelNamespace + ".MessageHeaderAttribute" or ServiceModelNamespace + ".MessageBodyMemberAttribute"))
        {
            return false;
        }

        return MetadataName(type) is SoapAttributeNamespace + ".SoapFault" or SoapAttributeNamespace + ".Addressing.WsAddressingHeaders";
    }

    /// <summary>Types with a built-in converter (the run-time DefaultConverters table), by metadata name.</summary>
    private static readonly HashSet<string> s_builtInValueTypes = new(StringComparer.Ordinal)
    {
        "System.Guid", "System.DateTimeOffset", "System.TimeSpan", "System.Uri", "System.Version",
        "System.Numerics.BigInteger", "System.Xml.XmlQualifiedName",
        "System.Xml.XmlElement", "System.Xml.XmlNode",
        "System.DateOnly", "System.TimeOnly", "System.Half", "System.Int128", "System.UInt128",
        "XmlNext.Text.Xml.XmlElement", "XmlNext.Text.Xml.Nodes.XmlElementNode", "XmlNext.Text.Xml.Nodes.XmlNode",
        "System.Collections.Generic.KeyValuePair`2",
    };

    /// <summary>
    /// Decides, as the run-time converter resolution does, whether <paramref name="type"/> gets an object contract
    /// (<paramref name="isObject"/>); for object types returns null when it can be generated, or the reason why not.
    /// </summary>
    private string? GetObjectSkipReason(INamedTypeSymbol type, out bool isObject)
    {
        isObject = false;
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct or TypeKind.Interface) ||
            type.SpecialType != SpecialType.None ||
            type.IsNullableValueType() ||
            type.IsRefLikeType ||
            type.IsUnboundGenericType ||
            type.TypeArguments.Any(t => t.TypeKind == TypeKind.TypeParameter) ||
            s_builtInValueTypes.Contains(MetadataName(type)) ||
            IsMemory(type, out _, out _) ||
            IsReflectionType(type) ||
            type.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable) ||
            FindGenericInterface(type, _asyncEnumerableOfT) is not null ||
            (!type.IsAbstract && _xmlSerializable is not null && type.AllInterfaces.Contains(_xmlSerializable, SymbolEqualityComparer.Default)) ||
            HasConverterAttribute(type))
        {
            return null; // handled by a built-in or custom converter at run time
        }

        isObject = true;
        if (!_compilation.IsSymbolAccessibleWithin(type, _context))
        {
            return "it is not accessible from the context";
        }

        if (IsObsoleteError(type))
        {
            return "it is marked [Obsolete] as an error";
        }

        foreach (MemberCandidate member in GetCandidates(type))
        {
            if (!_compilation.IsSymbolAccessibleWithin(member.Type, _context))
            {
                return $"the type of member '{member.Symbol.Name}' is not accessible from the context";
            }

            foreach (AttributeData attribute in member.Attributes)
            {
                if (!IsEmittable(attribute))
                {
                    return $"an attribute on member '{member.Symbol.Name}' refers to a type that is not accessible from the context";
                }
            }
        }

        return null;
    }

    private static string MetadataName(INamedTypeSymbol type)
    {
        INamedTypeSymbol definition = type.OriginalDefinition;
        string ns = definition.ContainingNamespace is { IsGlobalNamespace: false } containing ? containing.ToDisplayString() + "." : string.Empty;
        return ns + definition.MetadataName;
    }

    /// <summary>System.Type, MemberInfo and their subclasses (not serializable at run time).</summary>
    private static bool IsReflectionType(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (MetadataName(current) is "System.Type" or "System.Reflection.MemberInfo")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsObsoleteError(ISymbol symbol) =>
        symbol.GetAttributes().Any(a =>
            a.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute" &&
            a.ConstructorArguments.Length == 2 &&
            a.ConstructorArguments[1].Value is true);

    /// <summary>Whether the attribute can be re-created in generated code (its class and every typeof argument are accessible).</summary>
    private bool IsEmittable(AttributeData attribute)
    {
        if (attribute.AttributeClass is null || !_compilation.IsSymbolAccessibleWithin(attribute.AttributeClass, _context))
        {
            return false;
        }

        return attribute.ConstructorArguments.Concat(attribute.NamedArguments.Select(n => n.Value)).All(IsEmittable);
    }

    private bool IsEmittable(TypedConstant constant) => constant.Kind switch
    {
        TypedConstantKind.Type => constant.Value is not ITypeSymbol t || _compilation.IsSymbolAccessibleWithin(t, _context),
        TypedConstantKind.Enum => constant.Type is null || _compilation.IsSymbolAccessibleWithin(constant.Type, _context),
        TypedConstantKind.Array => constant.IsNull || constant.Values.All(IsEmittable),
        _ => true,
    };

    private bool HasConverterAttribute(INamedTypeSymbol type)
    {
        if (_converterAttribute is null)
        {
            return false;
        }

        foreach (AttributeData attribute in type.GetAttributes())
        {
            for (INamedTypeSymbol? c = attribute.AttributeClass; c is not null; c = c.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(c, _converterAttribute))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // ------------------------------------------------------------------ converters (mirrors DefaultConverters)

    private const string Services = MetadataNamespace + ".XmlMetadataServices";

    /// <summary>Types with a converter in the run-time table of simple converters (no generic instantiation needed).</summary>
    private static bool IsSimple(ITypeSymbol type)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
            case SpecialType.System_Byte:
            case SpecialType.System_SByte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Decimal:
            case SpecialType.System_Char:
            case SpecialType.System_String:
            case SpecialType.System_Object:
            case SpecialType.System_DateTime:
                return true;
        }

        if (type is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Byte })
        {
            return true; // byte[] is base64Binary
        }

        return type is INamedTypeSymbol named && MetadataName(named) is var name && name != "System.Collections.Generic.KeyValuePair`2" &&
               s_builtInValueTypes.Contains(name);
    }

    /// <summary>
    /// The expression that creates the converter of <paramref name="type"/> statically, or null when the run time resolves it
    /// without generic instantiation (simple types, [XmlConverter] types) or does not support it.
    /// </summary>
    private string? GetConverterExpression(ITypeSymbol type)
    {
        if (IsSimple(type) || !CanBeTypeArgument(type))
        {
            return null;
        }

        if (type is IArrayTypeSymbol array)
        {
            return array.Rank == 1 ? $"{Services}.GetEnumerableConverter<{array.FullyQualified()}, {array.ElementType.FullyQualified()}>()" : null;
        }

        if (type is not INamedTypeSymbol named)
        {
            return null;
        }

        if (named.IsNullableValueType())
        {
            return CanBeTypeArgument(named.TypeArguments[0]) ? $"{Services}.GetNullableConverter<{named.TypeArguments[0].FullyQualified()}>(options)" : null;
        }

        if (named.TypeKind == TypeKind.Enum)
        {
            return $"{Services}.GetEnumConverter<{named.FullyQualified()}>()";
        }

        if (HasConverterAttribute(named) || named.TypeKind == TypeKind.Delegate || IsReflectionType(named) ||
            named.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr)
        {
            return null; // [XmlConverter] is applied before the context is asked; the others are not supported
        }

        string fq = named.FullyQualified();
        if (!named.IsAbstract && named.TypeKind != TypeKind.Interface && _xmlSerializable is not null &&
            named.AllInterfaces.Contains(_xmlSerializable, SymbolEqualityComparer.Default))
        {
            return $"{Services}.GetXmlSerializableConverter<{fq}>()";
        }

        if (_keyValuePairOfT is not null && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _keyValuePairOfT))
        {
            return $"{Services}.GetKeyValuePairConverter<{named.TypeArguments[0].FullyQualified()}, {named.TypeArguments[1].FullyQualified()}>()";
        }

        if (IsMemory(named, out ITypeSymbol? memoryElement, out bool readOnly))
        {
            // Memory<byte> is base64, resolved at run time without generic instantiation.
            return memoryElement!.SpecialType == SpecialType.System_Byte || !CanBeTypeArgument(memoryElement)
                ? null
                : $"{Services}.{(readOnly ? "GetReadOnlyMemoryConverter" : "GetMemoryConverter")}<{memoryElement.FullyQualified()}>()";
        }

        if ((FindGenericInterface(named, _dictionaryOfT) ?? FindGenericInterface(named, _readOnlyDictionaryOfT)) is { } dictionary)
        {
            return dictionary.TypeArguments.All(CanBeTypeArgument)
                ? $"{Services}.GetDictionaryConverter<{fq}, {dictionary.TypeArguments[0].FullyQualified()}, {dictionary.TypeArguments[1].FullyQualified()}>()"
                : null;
        }

        if (FindGenericInterface(named, _enumerableOfT) is { } enumerable)
        {
            return CanBeTypeArgument(enumerable.TypeArguments[0])
                ? $"{Services}.GetEnumerableConverter<{fq}, {enumerable.TypeArguments[0].FullyQualified()}>()"
                : null;
        }

        if (FindGenericInterface(named, _asyncEnumerableOfT) is { } asyncEnumerable)
        {
            return CanBeTypeArgument(asyncEnumerable.TypeArguments[0])
                ? $"{Services}.GetAsyncEnumerableConverter<{fq}, {asyncEnumerable.TypeArguments[0].FullyQualified()}>()"
                : null;
        }

        // Non-generic collections (ArrayList, Hashtable, ...): items, keys and values are objects.
        if (IsNonGenericDictionary(named))
        {
            return $"{Services}.GetNonGenericDictionaryConverter<{fq}>()";
        }

        if (IsNonGenericEnumerable(named))
        {
            return $"{Services}.GetNonGenericCollectionConverter<{fq}>()";
        }

        return _objectTypes.Contains(named, SymbolEqualityComparer.Default) ? $"{Services}.GetObjectConverter<{fq}>()" : null;
    }

    private bool IsNonGenericDictionary(INamedTypeSymbol type) =>
        _nonGenericDictionary is not null &&
        (SymbolEqualityComparer.Default.Equals(type, _nonGenericDictionary) || type.AllInterfaces.Contains(_nonGenericDictionary, SymbolEqualityComparer.Default));

    private static bool IsNonGenericEnumerable(INamedTypeSymbol type) =>
        type.SpecialType == SpecialType.System_Collections_IEnumerable || type.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable);

    /// <summary>The type itself when it is a construction of <paramref name="definition"/>, else the first such interface.</summary>
    private static INamedTypeSymbol? FindGenericInterface(INamedTypeSymbol type, INamedTypeSymbol? definition)
    {
        if (definition is null)
        {
            return null;
        }

        if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, definition))
        {
            return type;
        }

        return type.AllInterfaces.FirstOrDefault(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, definition));
    }

    /// <summary><c>Memory&lt;T&gt;</c> or <c>ReadOnlyMemory&lt;T&gt;</c>: serialized as an array of the element type.</summary>
    private static bool IsMemory(INamedTypeSymbol type, out ITypeSymbol? element, out bool readOnly)
    {
        string name = type.IsGenericType ? MetadataName(type.OriginalDefinition) : string.Empty;
        readOnly = name == "System.ReadOnlyMemory`1";
        element = readOnly || name == "System.Memory`1" ? type.TypeArguments[0] : null;
        return element is not null;
    }

    /// <summary>Whether generated code can use the type as a generic argument and in typeof.</summary>
    private bool CanBeTypeArgument(ITypeSymbol type) =>
        type.TypeKind is not (TypeKind.Error or TypeKind.TypeParameter or TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Dynamic) &&
        !type.IsRefLikeType && !type.IsStatic && type.SpecialType != SpecialType.System_Void &&
        (type is not IArrayTypeSymbol array || CanBeTypeArgument(array.ElementType)) &&
        !(type is INamedTypeSymbol named && (named.IsUnboundGenericType || !named.TypeArguments.All(CanBeTypeArgument))) &&
        _compilation.IsSymbolAccessibleWithin(type, _context);

    /// <summary>
    /// The item type registered for a collection type (the T of its first <c>IEnumerable&lt;T&gt;</c>), so the run time does not
    /// inspect its interfaces; null for arrays, strings and <c>IEnumerable&lt;T&gt;</c> itself, which need no registration.
    /// </summary>
    private ITypeSymbol? GetRegisteredElementType(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol named || named.SpecialType == SpecialType.System_String || !CanBeTypeArgument(named) ||
            SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _enumerableOfT))
        {
            return null;
        }

        ITypeSymbol? element = FindGenericInterface(named, _enumerableOfT)?.TypeArguments[0]
            ?? FindGenericInterface(named, _asyncEnumerableOfT)?.TypeArguments[0];
        if (element is null && IsNonGenericEnumerable(named))
        {
            // Non-generic collections hold objects; non-generic dictionaries, object key/value pairs.
            ITypeSymbol objectType = _compilation.GetSpecialType(SpecialType.System_Object);
            element = IsNonGenericDictionary(named) && _keyValuePairOfT is not null ? _keyValuePairOfT.Construct(objectType, objectType) : objectType;
        }

        return element is not null && CanBeTypeArgument(element) ? element : null;
    }

    // ------------------------------------------------------------------ members

    private sealed class MemberCandidate
    {
        public MemberCandidate(ISymbol symbol, ITypeSymbol type, int level, List<AttributeData> attributes)
        {
            Symbol = symbol;
            Type = type;
            Level = level;
            Attributes = attributes;
        }

        public ISymbol Symbol { get; }
        public ITypeSymbol Type { get; }
        public int Level { get; }
        public List<AttributeData> Attributes { get; }
        public bool IsField => Symbol is IFieldSymbol;
    }

    /// <summary>
    /// Instance properties then fields per inheritance level (0 = the type itself), as reflection lists them. Members that
    /// can never be selected (no public accessor and no [XmlIncludeMember]) are left out.
    /// </summary>
    private List<MemberCandidate> GetCandidates(INamedTypeSymbol type)
    {
        var result = new List<MemberCandidate>();
        int level = 0;
        for (INamedTypeSymbol? current = type;
             current is not null && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType);
             current = current.BaseType, level++)
        {
            foreach (ISymbol member in current.GetMembers())
            {
                if (member is IPropertySymbol { IsStatic: false, IsIndexer: false } property && property.Parameters.Length == 0 &&
                    property.ExplicitInterfaceImplementations.Length == 0)
                {
                    List<AttributeData> attributes = GetMemberAttributes(property);
                    bool include = IsInclude(attributes);
                    bool anyPublic = property.GetMethod?.DeclaredAccessibility == Accessibility.Public ||
                                     property.SetMethod?.DeclaredAccessibility == Accessibility.Public;
                    if ((anyPublic || include) && IsUsableMemberType(property.Type))
                    {
                        result.Add(new MemberCandidate(property, property.Type, level, attributes));
                    }
                }
            }

            foreach (ISymbol member in current.GetMembers())
            {
                if (member is IFieldSymbol { IsStatic: false, IsConst: false, IsImplicitlyDeclared: false, AssociatedSymbol: null } field)
                {
                    List<AttributeData> attributes = GetMemberAttributes(field);
                    if ((field.DeclaredAccessibility == Accessibility.Public || IsInclude(attributes)) && IsUsableMemberType(field.Type))
                    {
                        result.Add(new MemberCandidate(field, field.Type, level, attributes));
                    }
                }
            }
        }

        return result;
    }

    private static bool IsUsableMemberType(ITypeSymbol type) =>
        type.TypeKind is not (TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Error) && !type.IsRefLikeType;

    // [XmlIncludeMember], or a message contract member (WCF serializes non-public headers and body parts too).
    /// <summary>
    /// The attribute kinds (the type's own attributes, as XmlMetadataServices.RegisterTypeAttributes takes them) of every
    /// type the context reaches and of the base types of its object types.
    /// </summary>
    private List<(ITypeSymbol Type, int Kinds)> TypeAttributeKinds()
    {
        var result = new List<(ITypeSymbol Type, int Kinds)>();
        var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);

        void Add(ITypeSymbol? type)
        {
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            {
                type = nullable.TypeArguments[0];
            }

            if (type is null || type.TypeKind is TypeKind.Error or TypeKind.TypeParameter or TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Dynamic ||
                type.IsRefLikeType || type.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType ||
                !_compilation.IsSymbolAccessibleWithin(type, _context) || !seen.Add(type))
            {
                return;
            }

            int kinds = 0;
            foreach (AttributeData attribute in type.GetAttributes())
            {
                string? name = attribute.AttributeClass?.ToDisplayString();
                string? ns = attribute.AttributeClass?.ContainingNamespace?.ToDisplayString();
                kinds |= name is OurAttributeNamespace + ".XmlTypeAttribute" or OurAttributeNamespace + ".XmlRootAttribute" ? 4
                    : ns == SystemXmlAttributeNamespace ? 1
                    : ns == "System.Runtime.Serialization" ? 2
                    : 0;
            }

            result.Add((type, kinds));
        }

        foreach (INamedTypeSymbol type in _objectTypes)
        {
            for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
            {
                Add(current);
            }
        }

        foreach (ITypeSymbol type in _valueTypes)
        {
            Add(type);
        }

        return result;
    }

    private static bool IsInclude(List<AttributeData> attributes) =>
        attributes.Any(a => a.AttributeClass is { } c &&
            (c.ToDisplayString() is "XmlNext.Text.Xml.Serialization.XmlIncludeMemberAttribute"
                or SoapAttributeNamespace + ".SoapHeaderAttribute" or SoapAttributeNamespace + ".SoapHeaderArrayAttribute" or SoapAttributeNamespace + ".SoapBodyAttribute" ||
             IsServiceModelMemberAttribute(c) ||
             c.ToDisplayString() == DataMemberAttributeName)); // a data contract's [DataMember]s may be non-public

    /// <summary>
    /// The member's serialization attributes plus those inherited from overridden properties, following
    /// Attribute.GetCustomAttributes(inherit: true): inheritable attributes are added unless the attribute does not allow
    /// multiple instances and a more derived declaration already has one.
    /// </summary>
    private static List<AttributeData> GetMemberAttributes(ISymbol member)
    {
        var result = member.GetAttributes().Where(IsRelevantAttribute).ToList();
        if (member is IPropertySymbol property)
        {
            var present = new HashSet<INamedTypeSymbol>(result.Select(a => a.AttributeClass!), SymbolEqualityComparer.Default);
            for (IPropertySymbol? overridden = property.OverriddenProperty; overridden is not null; overridden = overridden.OverriddenProperty)
            {
                var added = new List<AttributeData>();
                foreach (AttributeData attribute in overridden.GetAttributes().Where(IsRelevantAttribute))
                {
                    (bool allowMultiple, bool inherited) = GetUsage(attribute.AttributeClass!);
                    if (inherited && (allowMultiple || !present.Contains(attribute.AttributeClass!)))
                    {
                        added.Add(attribute);
                    }
                }

                result.AddRange(added);
                foreach (AttributeData attribute in added)
                {
                    present.Add(attribute.AttributeClass!);
                }
            }
        }

        return result;
    }

    /// <summary>AttributeUsage.AllowMultiple and Inherited of an attribute class (defaults: false, true).</summary>
    private static (bool AllowMultiple, bool Inherited) GetUsage(INamedTypeSymbol attributeClass)
    {
        for (INamedTypeSymbol? current = attributeClass; current is not null; current = current.BaseType)
        {
            AttributeData? usage = current.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "System.AttributeUsageAttribute");
            if (usage is not null)
            {
                bool allowMultiple = usage.NamedArguments.FirstOrDefault(n => n.Key == "AllowMultiple").Value.Value is true;
                bool inherited = usage.NamedArguments.FirstOrDefault(n => n.Key == "Inherited").Value.Value is not false;
                return (allowMultiple, inherited);
            }
        }

        return (false, true);
    }

    private static bool IsRelevantAttribute(AttributeData attribute)
    {
        if (attribute.AttributeClass is null || attribute.AttributeConstructor is null)
        {
            return false;
        }

        for (INamedTypeSymbol? c = attribute.AttributeClass; c is not null; c = c.BaseType)
        {
            string name = c.ToDisplayString();
            if (name == DefaultValueAttributeName || c.ContainingNamespace?.ToDisplayString() is OurAttributeNamespace or SoapAttributeNamespace or SystemXmlAttributeNamespace ||
                IsServiceModelMemberAttribute(c) || name is DataMemberAttributeName or IgnoreDataMemberAttributeName)
            {
                return true;
            }
        }

        return false;
    }

    // ------------------------------------------------------------------ construction

    private sealed class Construction
    {
        public bool IsParameterless { get; set; }
        public IMethodSymbol? Constructor { get; set; }
        public IReadOnlyList<IParameterSymbol>? Parameters { get; set; }
    }

    /// <summary>Same choice as reflection: [XmlConstructor], a struct, a public parameterless constructor, or the single public constructor.</summary>
    private Construction GetConstruction(INamedTypeSymbol type)
    {
        var construction = new Construction();
        if (type.IsAbstract || type.TypeKind == TypeKind.Interface)
        {
            return construction;
        }

        IMethodSymbol? marked = null;
        foreach (IMethodSymbol ctor in type.InstanceConstructors)
        {
            if (ctor.HasAttribute("XmlNext.Text.Xml.Serialization.XmlConstructorAttribute"))
            {
                if (marked is not null)
                {
                    if (_reportedConstructors.Add(type))
                    {
                        Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.MultipleXmlConstructors, ContextLocation, type.ToDisplayString()));
                    }

                    return construction;
                }

                marked = ctor;
            }
        }

        if (marked is not null)
        {
            construction.Constructor = marked;
            construction.IsParameterless = marked.Parameters.Length == 0;
            construction.Parameters = construction.IsParameterless ? null : marked.Parameters;
            return construction;
        }

        if (type.TypeKind == TypeKind.Struct)
        {
            // An explicitly declared parameterless constructor (possibly not accessible) is called through reflection.
            construction.Constructor = type.InstanceConstructors.FirstOrDefault(c => c.Parameters.Length == 0 && !c.IsImplicitlyDeclared);
            construction.IsParameterless = true;
            return construction;
        }

        IMethodSymbol? parameterless = type.InstanceConstructors.FirstOrDefault(c => c.Parameters.Length == 0);
        if (parameterless is not null && parameterless.DeclaredAccessibility == Accessibility.Public)
        {
            construction.Constructor = parameterless;
            construction.IsParameterless = true;
            return construction;
        }

        IMethodSymbol[] publicConstructors = type.InstanceConstructors.Where(c => c.DeclaredAccessibility == Accessibility.Public).ToArray();
        if (publicConstructors.Length == 1)
        {
            construction.Constructor = publicConstructors[0];
            construction.Parameters = publicConstructors[0].Parameters;
        }

        return construction;
    }

    private static bool HasRequiredMembers(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (ISymbol member in current.GetMembers())
            {
                if (member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true })
                {
                    return true;
                }
            }
        }

        return false;
    }

    // ------------------------------------------------------------------ polymorphism

    /// <summary>
    /// [XmlInclude] (and DataContractSerializer's [KnownType(typeof(...))]) types, transitively (includes on included types,
    /// base types and interfaces), as reflection collects them.
    /// </summary>
    private List<INamedTypeSymbol> GetDerivedTypes(INamedTypeSymbol type)
    {
        var included = new List<INamedTypeSymbol>();
        var queue = new Queue<INamedTypeSymbol>();
        var visited = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        for (INamedTypeSymbol? t = type; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
        {
            queue.Enqueue(t);
        }

        foreach (INamedTypeSymbol i in type.AllInterfaces)
        {
            queue.Enqueue(i);
        }

        while (queue.Count > 0)
        {
            INamedTypeSymbol current = queue.Dequeue();
            if (!visited.Add(current))
            {
                continue;
            }

            foreach (AttributeData attribute in current.GetAttributes())
            {
                if ((!IsXmlAttribute(attribute, "XmlIncludeAttribute") && attribute.AttributeClass?.ToDisplayString() != "System.Runtime.Serialization.KnownTypeAttribute") ||
                    attribute.ConstructorArguments.Length != 1 ||
                    attribute.ConstructorArguments[0].Value is not INamedTypeSymbol derived)
                {
                    continue;
                }

                if (!SymbolEqualityComparer.Default.Equals(derived, type) &&
                    _compilation.ClassifyCommonConversion(derived, type) is { Exists: true, IsImplicit: true, IsUserDefined: false } &&
                    !included.Contains(derived, SymbolEqualityComparer.Default))
                {
                    included.Add(derived);
                }

                queue.Enqueue(derived);
            }
        }

        return included;
    }

    // ------------------------------------------------------------------ emission

    private string Write(List<(ITypeSymbol Type, string PropertyName)> roots)
    {
        var w = new SourceWriter();
        w.Line("// <auto-generated/>");
        w.Line("#nullable disable");
        w.Line("#pragma warning disable CS0612, CS0618 // members may be obsolete");
        w.Line();

        bool hasNamespace = !_context.ContainingNamespace.IsGlobalNamespace;
        if (hasNamespace)
        {
            w.Line($"namespace {_context.ContainingNamespace.ToDisplayString()}");
            w.Open();
        }

        var containing = _context.ContainingTypesOutward().Reverse().ToList();
        foreach (INamedTypeSymbol type in containing)
        {
            w.Line($"partial {TypeKeyword(type)} {type.Name}");
            w.Open();
        }

        string name = _context.Name;
        const string Options = "global::XmlNext.Text.Xml.XmlSerializerOptions";
        w.Line($"partial class {name}");
        w.Open();

        // Collection item types, registered once so contract creation does not inspect interfaces through reflection.
        var registrations = new List<(ITypeSymbol Collection, ITypeSymbol Element)>();
        foreach (ITypeSymbol type in _valueTypes)
        {
            if (GetRegisteredElementType(type) is { } element)
            {
                registrations.Add((type, element));
            }
        }

        // Options and constructors
        w.Line($"private static readonly {Options} s_generatedOptions = {OptionsInitializer()};");
        w.Line($"private static {name} s_default;");
        w.Line("private static bool s_registered;");
        w.Line();
        w.Line("/// <summary>Gets the default instance, bound to options created from [XmlSourceGenerationOptions].</summary>");
        w.Line($"public static {name} Default => s_default ?? global::System.Threading.Interlocked.CompareExchange(ref s_default, new {name}(new {Options}(s_generatedOptions)), null) ?? s_default;");
        w.Line();
        w.Line($"/// <summary>Creates a context whose options are created on first use from [XmlSourceGenerationOptions].</summary>");
        w.Line($"public {name}() : base(null)");
        w.Open();
        w.Line("__Register();");
        w.Close();
        w.Line();
        w.Line("/// <summary>Creates a context bound to <paramref name=\"options\"/>.</summary>");
        w.Line($"public {name}({Options} options) : base(options)");
        w.Open();
        w.Line("__Register();");
        w.Close();
        w.Line();
        w.Line("/// <summary>Registers the item types of the context's collection types and the namespaces of its service contracts' messages (idempotent; races are harmless).</summary>");
        w.Line("private static void __Register()");
        w.Open();
        w.Line("if (s_registered)");
        w.Open();
        w.Line("return;");
        w.Close();
        w.Line();
        foreach ((ITypeSymbol collection, ITypeSymbol element) in registrations)
        {
            w.Line($"{Services}.RegisterCollectionElementType(typeof({collection.FullyQualified()}), typeof({element.FullyQualified()}));");
        }

        foreach (string registration in MessageNamespaceRegistrations())
        {
            w.Line(registration);
        }

        // The kinds of attributes of the context's types (and their bases), found here so they are not read at run time.
        List<(ITypeSymbol Type, int Kinds)> attributeKinds = TypeAttributeKinds();
        if (attributeKinds.Count > 0)
        {
            w.Line($"{Services}.RegisterTypeAttributes(");
            w.Line("    new global::System.Type[] { " + string.Join(", ", attributeKinds.Select(k => $"typeof({k.Type.FullyQualified()})")) + " },");
            w.Line("    new byte[] { " + string.Join(", ", attributeKinds.Select(k => k.Kinds.ToString(System.Globalization.CultureInfo.InvariantCulture))) + " });");
        }

        w.Line("s_registered = true;");
        w.Close();
        w.Line();
        w.Line($"/// <inheritdoc />");
        w.Line($"protected override {Options} GeneratedSerializerOptions => s_generatedOptions;");

        // Typed properties for the roots
        foreach ((ITypeSymbol type, string propertyName) in roots)
        {
            string typeInfo = $"{MetadataNamespace}.XmlTypeInfo<{type.FullyQualified()}>";
            w.Line();
            w.Line($"private {typeInfo} _{propertyName};");
            w.Line($"/// <summary>Gets the contract for <see cref=\"{EscapeXml(type.ToDisplayString())}\"/>.</summary>");
            w.Line($"public {typeInfo} {propertyName} => _{propertyName} ??= ({typeInfo})Options.GetTypeInfo(typeof({type.FullyQualified()}));");
        }

        // Service contracts listed on the context ([ServiceContract] interfaces)
        WriteServiceContracts(w);

        // GetTypeInfoCore: object contracts from metadata, other types through the typed (no MakeGenericType) path.
        w.Line();
        w.Line("/// <inheritdoc />");
        w.Line($"protected override {MetadataNamespace}.XmlTypeInfo GetTypeInfoCore(global::System.Type type, {Options} options)");
        w.Open();
        for (int i = 0; i < _objectTypes.Count; i++)
        {
            string fq = _objectTypes[i].FullyQualified();
            w.Line($"if (type == typeof({fq}))");
            w.Open();
            w.Line($"return {Services}.CreateObjectInfo<{fq}>(options, __Metadata{i}());");
            w.Close();
            w.Line();
        }

        foreach (ITypeSymbol type in _valueTypes)
        {
            if (CanBeTypeArgument(type) && !(type is IArrayTypeSymbol { Rank: > 1 }))
            {
                string fq = type.FullyQualified();
                w.Line($"if (type == typeof({fq}))");
                w.Open();
                w.Line($"return {Services}.CreateValueInfo<{fq}>(options);");
                w.Close();
                w.Line();
            }
        }

        w.Line("// Other types: only while reflection-based serialization is enabled (null otherwise).");
        w.Line($"return {Services}.CreateValueInfo(type, options);");
        w.Close();

        // GetConverterCore: converters created statically, so none needs MakeGenericType.
        w.Line();
        w.Line("/// <inheritdoc />");
        w.Line($"protected override global::XmlNext.Text.Xml.Serialization.XmlConverter GetConverterCore(global::System.Type type, {Options} options)");
        w.Open();
        foreach (ITypeSymbol type in _valueTypes.Concat(_objectTypes))
        {
            if (GetConverterExpression(type) is { } expression)
            {
                w.Line($"if (type == typeof({type.FullyQualified()}))");
                w.Open();
                w.Line($"return {expression};");
                w.Close();
                w.Line();
            }
        }

        w.Line("return null;");
        w.Close();

        for (int i = 0; i < _objectTypes.Count; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            w.Line();
            WriteObjectMetadata(w, i, _objectTypes[i]);
        }

        foreach (string declaration in _accessorDeclarations)
        {
            w.Line();
            foreach (string line in declaration.Split('\n'))
            {
                w.Line(line);
            }
        }

        w.Close(); // context
        foreach (INamedTypeSymbol _ in containing)
        {
            w.Close();
        }

        if (hasNamespace)
        {
            w.Close();
        }

        return w.ToString();
    }

    /// <summary>
    /// Whether the serialization fast path is generated for <paramref name="type"/>: its <c>[XmlSerializable]</c>
    /// GenerationMode when set, otherwise the context's (<c>[XmlSourceGenerationOptions]</c>); Default and Serialization
    /// generate it, Metadata alone does not (as STJ's JsonSourceGenerationMode).
    /// </summary>
    private bool GeneratesSerialization(INamedTypeSymbol type)
    {
        if (_contextGenerationMode is null)
        {
            AttributeData? options = _context.GetAttributes().FirstOrDefault(
                a => a.AttributeClass?.ToDisplayString() == "XmlNext.Text.Xml.Serialization.XmlSourceGenerationOptionsAttribute");
            _contextGenerationMode = options?.NamedArguments.FirstOrDefault(n => n.Key == "GenerationMode").Value.Value as int? ?? 0;
        }

        int mode = _rootGenerationModes.TryGetValue(type, out int rootMode) ? rootMode : _contextGenerationMode.Value;
        return mode == 0 || (mode & 2) != 0;
    }

    private static string TypeKeyword(INamedTypeSymbol type) => (type.TypeKind, type.IsRecord) switch
    {
        (TypeKind.Struct, true) => "record struct",
        (TypeKind.Struct, false) => "struct",
        (TypeKind.Interface, _) => "interface",
        (_, true) => "record",
        _ => "class",
    };

    private string OptionsInitializer()
    {
        AttributeData? attribute = _context.GetAttributes().FirstOrDefault(
            a => a.AttributeClass?.ToDisplayString() == "XmlNext.Text.Xml.Serialization.XmlSourceGenerationOptionsAttribute");
        var assignments = new List<string>();
        if (attribute is not null)
        {
            foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
            {
                if (argument.Key == "GenerationMode")
                {
                    continue; // what is generated, not an option
                }

                if (argument.Key == "NewLine" && argument.Value.IsNull)
                {
                    continue; // not set: the options' default (Environment.NewLine)
                }

                if (argument.Key == "Converters")
                {
                    if (ConverterInitializers(argument.Value) is { Count: > 0 } converters)
                    {
                        assignments.Add("Converters = { " + string.Join(", ", converters) + " }");
                    }

                    continue;
                }

                if (argument.Key == "ReferenceHandler")
                {
                    string? handler = argument.Value.Value switch
                    {
                        1 => "Preserve",
                        2 => "IgnoreCycles",
                        _ => null,
                    };

                    if (handler is not null)
                    {
                        assignments.Add($"ReferenceHandler = global::XmlNext.Text.Xml.Serialization.XmlReferenceHandler.{handler}");
                    }

                    continue;
                }

                if (argument.Key == "NamespacePrefixes")
                {
                    if (!argument.Value.IsNull)
                    {
                        var values = argument.Value.Values;
                        if (values.Length % 2 != 0)
                        {
                            Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.InvalidNamespacePrefixes, ContextLocation, values.Length));
                        }
                        else
                        {
                            var pairs = new List<string>();
                            for (int i = 0; i < values.Length; i += 2)
                            {
                                pairs.Add("{ " + Primitive(values[i].Value) + ", " + Primitive(values[i + 1].Value) + " }");
                            }

                            assignments.Add("Namespaces = new global::XmlNext.Text.Xml.Serialization.XmlSerializerNamespaces { " + string.Join(", ", pairs) + " }");
                        }
                    }

                    continue;
                }

                if (argument.Key == "PropertyNamingPolicy")
                {
                    string? policy = argument.Value.Value switch
                    {
                        1 => "CamelCase",
                        2 => "PascalCase",
                        3 => "SnakeCaseLower",
                        4 => "SnakeCaseUpper",
                        5 => "KebabCaseLower",
                        6 => "KebabCaseUpper",
                        _ => null,
                    };

                    if (policy is not null)
                    {
                        assignments.Add($"PropertyNamingPolicy = global::XmlNext.Text.Xml.XmlNamingPolicy.{policy}");
                    }

                    continue;
                }

                assignments.Add($"{argument.Key} = {FormatConstant(argument.Value)}");
            }
        }

        // [XmlSourceGenerationOptions(XmlSerializerDefaults.Strict)]: the preset, then the properties set on the attribute.
        string arguments = attribute is { ConstructorArguments.Length: 1 } ? FormatConstant(attribute.ConstructorArguments[0]) : string.Empty;
        return assignments.Count == 0
            ? $"new global::XmlNext.Text.Xml.XmlSerializerOptions({arguments})"
            : $"new global::XmlNext.Text.Xml.XmlSerializerOptions({arguments}) {{ " + string.Join(", ", assignments) + " }";
    }

    /// <summary>
    /// <c>new T()</c> for each converter type of <c>[XmlSourceGenerationOptions(Converters = ...)]</c> that the generated
    /// code can create: a non-abstract, non-generic class deriving from XmlConverter with an accessible parameterless
    /// constructor. The others are reported (STXGEN009).
    /// </summary>
    private List<string> ConverterInitializers(TypedConstant converters)
    {
        var result = new List<string>();
        if (converters.IsNull)
        {
            return result;
        }

        foreach (TypedConstant item in converters.Values)
        {
            if (item.Value is not INamedTypeSymbol converter)
            {
                // null, typeof(T[]) and the like: not a converter class
                string name = item.Value is ITypeSymbol type ? type.ToDisplayString() : "null";
                Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.InvalidConverterType, ContextLocation, name, "it is not a converter class"));
                continue;
            }

            string? problem = null;
            if (!DerivesFrom(converter, "XmlNext.Text.Xml.Serialization.XmlConverter"))
            {
                problem = "it does not derive from XmlConverter";
            }
            else if (converter.IsAbstract || converter.TypeKind != TypeKind.Class)
            {
                problem = "it is not a concrete class";
            }
            else if (converter.IsUnboundGenericType || converter.TypeArguments.Any(a => a.TypeKind == TypeKind.TypeParameter))
            {
                problem = "it is an open generic type";
            }
            else if (!_compilation.IsSymbolAccessibleWithin(converter, _context) ||
                     !converter.InstanceConstructors.Any(c => c.Parameters.Length == 0 && _compilation.IsSymbolAccessibleWithin(c, _context)))
            {
                problem = "the context cannot create it (it needs an accessible parameterless constructor)";
            }

            if (problem is not null)
            {
                Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.InvalidConverterType, ContextLocation, converter.ToDisplayString(), problem));
                continue;
            }

            result.Add($"new {converter.FullyQualified()}()");
        }

        return result;
    }

    private static bool DerivesFrom(INamedTypeSymbol type, string baseTypeName)
    {
        for (INamedTypeSymbol? t = type.BaseType; t is not null; t = t.BaseType)
        {
            if (t.ToDisplayString() == baseTypeName)
            {
                return true;
            }
        }

        return false;
    }

    private void WriteObjectMetadata(SourceWriter w, int index, INamedTypeSymbol type)
    {
        string fq = type.FullyQualified();
        w.Line($"private static {MetadataNamespace}.XmlObjectMetadata __Metadata{index}()");
        w.Open();
        w.Line($"return new {MetadataNamespace}.XmlObjectMetadata");
        w.Open();

        // Construction
        Construction construction = GetConstruction(type);
        bool needsReflectionForRequired = HasRequiredMembers(type) &&
            (construction.Constructor is null || !construction.Constructor.HasAttribute("System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute"));
        if (construction.IsParameterless)
        {
            bool direct = !needsReflectionForRequired &&
                          (construction.Constructor is null ||
                           (_compilation.IsSymbolAccessibleWithin(construction.Constructor, _context) && !IsObsoleteError(construction.Constructor)));
            if (direct)
            {
                w.Line($"CreateObject = static () => new {fq}(),");
            }
            else if (construction.Constructor is { } parameterless && CanUseConstructorAccessor(type, parameterless))
            {
                // A non-public constructor, or one that does not set the required members: [UnsafeAccessor], no reflection.
                w.Line($"CreateObject = static () => {AddConstructorAccessor(type, parameterless)}(),");
            }
            else
            {
                w.Line($"CreateObject = {MetadataNamespace}.XmlMetadataServices.CreateReflectionConstructor(typeof({fq})),");
            }
        }
        else if (construction.Constructor is { } ctor && construction.Parameters is { } parameters)
        {
            bool direct = !needsReflectionForRequired &&
                          _compilation.IsSymbolAccessibleWithin(ctor, _context) && !IsObsoleteError(ctor) &&
                          parameters.All(p => p.RefKind == RefKind.None && _compilation.IsSymbolAccessibleWithin(p.Type, _context));
            string arguments = string.Join(", ", parameters.Select((p, i) => $"({p.Type.FullyQualified()})args[{i}]"));
            if (direct)
            {
                w.Line($"ConstructorInvoker = static args => new {fq}({arguments}),");
            }
            else if (CanUseConstructorAccessor(type, ctor))
            {
                w.Line($"ConstructorInvoker = static args => {AddConstructorAccessor(type, ctor)}({arguments}),");
            }
            else
            {
                string types = string.Join(", ", parameters.Select(p => $"typeof({p.Type.FullyQualified()})"));
                w.Line($"ConstructorInvoker = {MetadataNamespace}.XmlMetadataServices.CreateReflectionConstructor(typeof({fq}), new global::System.Type[] {{ {types} }}),");
            }

            w.Line($"ConstructorParameters = new {MetadataNamespace}.XmlConstructorParameterMetadata[]");
            w.Open();
            foreach (IParameterSymbol parameter in parameters)
            {
                w.Line($"new {MetadataNamespace}.XmlConstructorParameterMetadata {{ " +
                       $"Name = {Literal(parameter.Name)}, " +
                       $"ParameterType = typeof({parameter.Type.FullyQualified()}), " +
                       $"IsOptional = {Bool(parameter.IsOptional || parameter.HasExplicitDefaultValue)}, " +
                       $"DefaultValue = {ParameterDefault(parameter)}, " +
                       $"IsNullable = {Bool(IsParameterNullable(parameter))} }},");
            }

            w.Close("},");
        }

        // Members
        List<MemberCandidate> candidates = GetCandidates(type);
        HashSet<string> choiceTargets = GetChoiceTargets(type);

        w.Line($"Members = new {MetadataNamespace}.XmlMemberMetadata[]");
        w.Open();
        var fastMembers = new List<(int Case, string MemberType, string Access)>();
        int emitted = 0;
        foreach (MemberCandidate candidate in candidates)
        {
            if (WriteMember(w, type, candidate, choiceTargets.Contains(candidate.Symbol.Name), out string? access))
            {
                if (access is not null)
                {
                    fastMembers.Add((emitted, candidate.Type.FullyQualified(), access));
                }

                emitted++;
            }
        }

        w.Close("},");

        // Public bool ShouldSerialize{Member}() methods (honored at run time on types with System.Xml.Serialization attributes)
        var memberNames = new HashSet<string>(candidates.Select(c => c.Symbol.Name), StringComparer.Ordinal);
        var shouldSerialize = new List<string>();
        for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
        {
            foreach (IMethodSymbol method in t.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.Name.StartsWith("ShouldSerialize", StringComparison.Ordinal) && method.Name.Length > "ShouldSerialize".Length &&
                    !method.IsStatic && method.Parameters.Length == 0 && method.TypeParameters.Length == 0 &&
                    method.ReturnType.SpecialType == SpecialType.System_Boolean && method.DeclaredAccessibility == Accessibility.Public &&
                    _compilation.IsSymbolAccessibleWithin(method, _context) && !IsObsoleteError(method) &&
                    memberNames.Contains(method.Name.Substring("ShouldSerialize".Length)) &&
                    !shouldSerialize.Contains(method.Name.Substring("ShouldSerialize".Length)))
                {
                    shouldSerialize.Add(method.Name.Substring("ShouldSerialize".Length));
                }
            }
        }

        if (shouldSerialize.Count > 0)
        {
            w.Line("ShouldSerializeMethods = new global::System.Collections.Generic.KeyValuePair<string, global::System.Func<object, bool>>[]");
            w.Open();
            foreach (string member in shouldSerialize)
            {
                w.Line($"new global::System.Collections.Generic.KeyValuePair<string, global::System.Func<object, bool>>({Literal(member)}, static obj => (({fq})obj).ShouldSerialize{member}()),");
            }

            w.Close("},");
        }

        // [XmlChoiceIdentifier] targets (typically [XmlIgnore] members, looked up by name like XmlSerializer does)
        var additional = new List<MemberCandidate>();
        foreach (string target in choiceTargets)
        {
            if (FindChoiceTarget(type, target) is { } member)
            {
                additional.Add(member);
            }
        }

        if (additional.Count > 0)
        {
            w.Line($"AdditionalMembers = new {MetadataNamespace}.XmlMemberMetadata[]");
            w.Open();
            foreach (MemberCandidate member in additional)
            {
                WriteMember(w, type, member, forceAccessors: true, out _);
            }

            w.Close("},");
        }

        // Type attributes ([XmlObjectCreationHandling], [XmlUnmappedMemberHandling]: the nearest of each, as reflection
        // finds them) and [XmlInclude] types
        List<AttributeData> typeAttributes = new();
        foreach (string kind in new[] { "XmlNext.Text.Xml.Serialization.XmlObjectCreationHandlingAttribute", "XmlNext.Text.Xml.Serialization.XmlUnmappedMemberHandlingAttribute" })
        {
            for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
            {
                AttributeData? found = t.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == kind);
                if (found is not null)
                {
                    typeAttributes.Add(found);
                    break;
                }
            }
        }

        if (typeAttributes.Count > 0)
        {
            w.Line($"TypeAttributes = new global::System.Attribute[] {{ {string.Join(", ", typeAttributes.Select(FormatAttribute))} }},");
        }

        List<INamedTypeSymbol> derived = GetDerivedTypes(type).Where(d => _compilation.IsSymbolAccessibleWithin(d, _context)).ToList();
        if (derived.Count > 0)
        {
            w.Line($"DerivedTypes = new global::System.Type[] {{ {string.Join(", ", derived.Select(d => $"typeof({d.FullyQualified()})"))} }},");
        }

        bool serializeHandler = !type.IsValueType && fastMembers.Count > 0 && GeneratesSerialization(type);
        if (serializeHandler)
        {
            w.Line($"SerializeHandler = __Write{index},");
        }

        w.Close("};");
        w.Close();

        if (serializeHandler)
        {
            w.Line();
            WriteSerializeHandler(w, index, type, fastMembers);
        }
    }

    /// <summary>
    /// The serialization fast path (STJ's <c>SerializeHandler</c>): writes the object's members through an
    /// <c>XmlObjectWriter</c>, which binds the run-time contract's members (attributes, then elements, in the contract's
    /// order) to these cases. A member read here is written with the contract's name, converter and value rules; any other
    /// member goes to the general path (the default case).
    /// </summary>
    private static void WriteSerializeHandler(SourceWriter w, int index, INamedTypeSymbol type, List<(int Case, string MemberType, string Access)> members)
    {
        string fq = type.FullyQualified();
        const string Writer = "global::XmlNext.Text.Xml.Utf8XmlWriter";
        string state = $"{MetadataNamespace}.XmlObjectWriter";
        string i = index.ToString(CultureInfo.InvariantCulture);

        w.Line($"private static void __Write{i}({Writer} writer, object value, {state} state)");
        w.Open();
        w.Line($"{fq} obj = ({fq})value;");
        w.Line("state.WriteNamespaceDeclarations(writer, value);");
        w.Line("int count = state.AttributeCount;");
        w.Line("for (int i = 0; i < count; i++)");
        w.Open();
        w.Line($"__WriteMember{i}(writer, obj, value, state, i);");
        w.Close();
        w.Line();
        w.Line("state.WriteAnyAttributesAndText(writer, value);");
        w.Line("count = state.MemberCount;");
        w.Line("for (int i = state.AttributeCount; i < count; i++)");
        w.Open();
        w.Line($"__WriteMember{i}(writer, obj, value, state, i);");
        w.Close();
        w.Close();
        w.Line();
        w.Line($"private static void __WriteMember{i}({Writer} writer, {fq} obj, object value, {state} state, int i)");
        w.Open();
        w.Line("try");
        w.Open();
        w.Line("switch (state.GetCase(i))");
        w.Open();
        foreach ((int @case, string memberType, string access) in members)
        {
            w.Line($"case {@case.ToString(CultureInfo.InvariantCulture)}:");
            w.Line($"    state.WriteMember<{memberType}>(writer, i, {access});");
            w.Line("    return;");
        }

        w.Line("default:");
        w.Line("    state.WriteMember(writer, value, i);");
        w.Line("    return;");
        w.Close();
        w.Close();
        w.Line("catch (global::System.Exception ex) when (state.ShouldWrap(ex, i))");
        w.Open();
        w.Line("throw state.Wrap(ex, i);");
        w.Close();
        w.Close();
    }

    /// <summary>The member names referenced by [XmlChoiceIdentifier] on the type's candidate members.</summary>
    private HashSet<string> GetChoiceTargets(INamedTypeSymbol type)
    {
        var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (MemberCandidate candidate in GetCandidates(type))
        {
            AttributeData? choice = candidate.Attributes.FirstOrDefault(a => IsXmlAttribute(a, "XmlChoiceIdentifierAttribute"));
            string? target = choice?.ConstructorArguments.FirstOrDefault().Value as string
                ?? choice?.NamedArguments.FirstOrDefault(n => n.Key == "MemberName").Value.Value as string;
            if (!string.IsNullOrEmpty(target))
            {
                targets.Add(target!);
            }
        }

        return targets;
    }

    /// <summary>A member found by name on the type (any accessibility) or its bases (non-private), as Type.GetProperty/GetField do.</summary>
    private MemberCandidate? FindChoiceTarget(INamedTypeSymbol type, string name)
    {
        int level = 0;
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType, level++)
        {
            foreach (ISymbol member in current.GetMembers(name))
            {
                if (member.IsStatic || (level > 0 && member.DeclaredAccessibility == Accessibility.Private))
                {
                    continue;
                }

                if (member is IPropertySymbol property && !property.IsIndexer)
                {
                    return new MemberCandidate(property, property.Type, level, GetMemberAttributes(property));
                }

                if (member is IFieldSymbol field && !field.IsConst)
                {
                    return new MemberCandidate(field, field.Type, level, GetMemberAttributes(field));
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Writes the member's metadata entry. Returns false when no entry is written; <paramref name="directAccess"/> is the
    /// expression the serialization fast path reads the member with (on a local <c>obj</c> of the object's type), or null.
    /// </summary>
    private bool WriteMember(SourceWriter w, INamedTypeSymbol type, MemberCandidate candidate, bool forceAccessors, out string? directAccess)
    {
        directAccess = null;
        ISymbol symbol = candidate.Symbol;
        string memberType = candidate.Type.FullyQualified();
        string declaring = symbol.ContainingType.FullyQualified();
        string memberName = EscapeIdentifier(symbol.Name);
        bool include = IsInclude(candidate.Attributes);
        bool isValueTypeOwner = symbol.ContainingType.IsValueType;

        bool hasGetter;
        bool getterPublic;
        bool hasSetter;
        bool setterPublic;
        bool getterAccessible;
        bool setterAccessible;
        bool initOnly = false;
        bool isRequired;
        if (symbol is IPropertySymbol property)
        {
            hasGetter = property.GetMethod is not null;
            getterPublic = property.GetMethod?.DeclaredAccessibility == Accessibility.Public;
            hasSetter = property.SetMethod is not null;
            setterPublic = property.SetMethod?.DeclaredAccessibility == Accessibility.Public;
            getterAccessible = property.GetMethod is not null && _compilation.IsSymbolAccessibleWithin(property.GetMethod, _context);
            setterAccessible = property.SetMethod is not null && _compilation.IsSymbolAccessibleWithin(property.SetMethod, _context);
            initOnly = property.SetMethod?.IsInitOnly == true;
            isRequired = property.IsRequired;
        }
        else
        {
            var field = (IFieldSymbol)symbol;
            hasGetter = true;
            getterPublic = field.DeclaredAccessibility == Accessibility.Public;
            hasSetter = !field.IsReadOnly;
            setterPublic = getterPublic && hasSetter;
            getterAccessible = _compilation.IsSymbolAccessibleWithin(field, _context);
            setterAccessible = getterAccessible && hasSetter;
            isRequired = field.IsRequired;
        }

        if (!_compilation.IsSymbolAccessibleWithin(candidate.Type, _context) ||
            !_compilation.IsSymbolAccessibleWithin(symbol.ContainingType, _context))
        {
            return false; // only reachable for choice identifier targets; object types with such members are not generated
        }

        if (IsObsoleteError(symbol))
        {
            getterAccessible = setterAccessible = false; // referencing it would not compile: use reflection
        }

        // An accessor is only emitted when the contract can use it (as ObjectContractBuilder decides canRead/canWrite):
        // a public accessor, [XmlIncludeMember], or a choice identifier target. Members the generated code cannot reach
        // (non-public, init-only, [Obsolete] as an error) use [UnsafeAccessor] on .NET 8+, and reflection otherwise.
        string? get = null;
        if (hasGetter && (getterPublic || include || forceAccessors))
        {
            if (getterAccessible)
            {
                get = $"static obj => (({declaring})obj).{memberName}";
                if (!isValueTypeOwner && !(symbol is IPropertySymbol { RefKind: not RefKind.None }))
                {
                    directAccess = $"(({declaring})obj).{memberName}";
                }
            }
            else if (CanUseMemberAccessor(symbol))
            {
                get = symbol is IPropertySymbol { GetMethod: { } getMethod }
                    ? $"static obj => {AddMethodAccessor(getMethod, memberType, isSetter: false)}({OwnerArgument(getMethod.ContainingType)})"
                    : $"static obj => {AddFieldAccessor((IFieldSymbol)symbol, memberType)}({OwnerArgument(symbol.ContainingType)})";
            }
            else
            {
                get = $"{MetadataNamespace}.XmlMetadataServices.CreateReflectionGetter<{memberType}>(typeof({declaring}), {Literal(symbol.Name)})";
            }
        }

        string? set = null;
        if (hasSetter && (setterPublic || include || forceAccessors))
        {
            if (setterAccessible && !initOnly && (!isValueTypeOwner || _hasUnsafe))
            {
                set = isValueTypeOwner
                    ? $"static (obj, value) => global::System.Runtime.CompilerServices.Unsafe.Unbox<{declaring}>(obj).{memberName} = value"
                    : $"static (obj, value) => (({declaring})obj).{memberName} = value";
            }
            else if (CanUseMemberAccessor(symbol))
            {
                set = symbol is IPropertySymbol { SetMethod: { } setMethod }
                    ? $"static (obj, value) => {AddMethodAccessor(setMethod, memberType, isSetter: true)}({OwnerArgument(setMethod.ContainingType)}, value)"
                    : $"static (obj, value) => {AddFieldAccessor((IFieldSymbol)symbol, memberType)}({OwnerArgument(symbol.ContainingType)}) = value";
            }
            else
            {
                set = $"{MetadataNamespace}.XmlMetadataServices.CreateReflectionSetter<{memberType}>(typeof({declaring}), {Literal(symbol.Name)})";
            }
        }

        GetNullability(symbol, candidate.Type, out bool getNullable, out bool setNullable);

        w.Line($"new {MetadataNamespace}.XmlMemberMetadata<{memberType}>");
        w.Open();
        w.Line($"Name = {Literal(symbol.Name)},");
        if (candidate.IsField)
        {
            w.Line("IsField = true,");
        }

        if (candidate.Level != 0)
        {
            w.Line($"Level = {candidate.Level.ToString(CultureInfo.InvariantCulture)},");
        }

        w.Line($"HasGetter = {Bool(hasGetter)}, IsGetterPublic = {Bool(getterPublic)}, HasSetter = {Bool(hasSetter)}, IsSetterPublic = {Bool(setterPublic)},");
        if (isRequired)
        {
            w.Line("IsRequired = true,");
        }

        if (!getNullable || !setNullable)
        {
            w.Line($"IsGetNullable = {Bool(getNullable)}, IsSetNullable = {Bool(setNullable)},");
        }

        if (candidate.Attributes.Count > 0)
        {
            w.Line("Attributes = new global::System.Attribute[]");
            w.Open();
            foreach (AttributeData attribute in candidate.Attributes)
            {
                if (FormatMemberAttribute(attribute) is { } text)
                {
                    w.Line(text + ",");
                }
            }

            w.Close("},");
        }

        if (get is not null)
        {
            w.Line($"Get = {get},");
        }

        if (set is not null)
        {
            w.Line($"Set = {set},");
        }

        w.Close("},");
        return true;
    }

    // ------------------------------------------------------------------ [UnsafeAccessor]

    private const string UnsafeAccessor = "global::System.Runtime.CompilerServices.UnsafeAccessor";
    private const string UnsafeAccessorKind = "global::System.Runtime.CompilerServices.UnsafeAccessorKind";

    /// <summary>
    /// [UnsafeAccessor] binds to the member on the exact declaring type, which must not be generic (supported from .NET 9 only
    /// with a different shape); struct owners are passed by reference, which needs <c>Unsafe.Unbox</c>.
    /// </summary>
    private bool CanUseAccessorOn(INamedTypeSymbol declaringType) =>
        _hasUnsafeAccessor &&
        !declaringType.IsGenericType && !declaringType.ContainingTypesOutward().Any(t => t.IsGenericType) &&
        (!declaringType.IsValueType || _hasUnsafe) &&
        _compilation.IsSymbolAccessibleWithin(declaringType, _context);

    private bool CanUseMemberAccessor(ISymbol member) => member switch
    {
        IPropertySymbol property => CanUseAccessorOn(property.ContainingType) && property.RefKind == RefKind.None,
        IFieldSymbol field => CanUseAccessorOn(field.ContainingType) && !field.IsFixedSizeBuffer,
        _ => false,
    };

    private bool CanUseConstructorAccessor(INamedTypeSymbol type, IMethodSymbol ctor) =>
        CanUseAccessorOn(type) &&
        !(type.IsValueType && ctor.IsImplicitlyDeclared) && // a struct's implicit constructor does not exist in metadata
        ctor.Parameters.All(p => p.RefKind == RefKind.None && _compilation.IsSymbolAccessibleWithin(p.Type, _context));

    /// <summary>The first argument of an accessor: the owner by value (class) or by reference into the box (struct).</summary>
    private static string OwnerArgument(INamedTypeSymbol owner) => owner.IsValueType
        ? $"ref global::System.Runtime.CompilerServices.Unsafe.Unbox<{owner.FullyQualified()}>(obj)"
        : $"({owner.FullyQualified()})obj";

    private static string OwnerParameter(INamedTypeSymbol owner) => (owner.IsValueType ? "ref " : string.Empty) + owner.FullyQualified() + " obj";

    private string NextAccessorName() => "__Accessor" + _accessorDeclarations.Count.ToString(CultureInfo.InvariantCulture);

    private string AddMethodAccessor(IMethodSymbol accessor, string memberType, bool isSetter)
    {
        string name = NextAccessorName();
        string owner = OwnerParameter(accessor.ContainingType);
        _accessorDeclarations.Add(
            $"[{UnsafeAccessor}({UnsafeAccessorKind}.Method, Name = {Literal(accessor.MetadataName)})]\n" +
            (isSetter
                ? $"private static extern void {name}({owner}, {memberType} value);"
                : $"private static extern {memberType} {name}({owner});"));
        return name;
    }

    private string AddFieldAccessor(IFieldSymbol field, string memberType)
    {
        string name = NextAccessorName();
        _accessorDeclarations.Add(
            $"[{UnsafeAccessor}({UnsafeAccessorKind}.Field, Name = {Literal(field.MetadataName)})]\n" +
            $"private static extern ref {memberType} {name}({OwnerParameter(field.ContainingType)});");
        return name;
    }

    private string AddConstructorAccessor(INamedTypeSymbol type, IMethodSymbol ctor)
    {
        string name = NextAccessorName();
        string parameters = string.Join(", ", ctor.Parameters.Select((p, i) => $"{p.Type.FullyQualified()} p{i.ToString(CultureInfo.InvariantCulture)}"));
        _accessorDeclarations.Add(
            $"[{UnsafeAccessor}({UnsafeAccessorKind}.Constructor)]\n" +
            $"private static extern {type.FullyQualified()} {name}({parameters});");
        return name;
    }

    // ------------------------------------------------------------------ nullability

    private static void GetNullability(ISymbol member, ITypeSymbol type, out bool getNullable, out bool setNullable)
    {
        if (type.IsValueType)
        {
            getNullable = setNullable = type.IsNullableValueType();
            return;
        }

        if (type.TypeKind == TypeKind.TypeParameter || IsGenericParameterMember(member))
        {
            getNullable = setNullable = true;
            return;
        }

        NullableAnnotation annotation = member is IPropertySymbol p ? p.NullableAnnotation : ((IFieldSymbol)member).NullableAnnotation;
        bool annotatedNotNull = annotation == NullableAnnotation.NotAnnotated;
        getNullable = !annotatedNotNull;
        setNullable = !annotatedNotNull;

        // Flow attributes on the member or its accessors, as NullabilityInfoContext reads them.
        IEnumerable<AttributeData> getterAttributes = member.GetAttributes();
        IEnumerable<AttributeData> setterAttributes = member.GetAttributes();
        if (member is IPropertySymbol property)
        {
            if (property.GetMethod is { } getter)
            {
                getterAttributes = getterAttributes.Concat(getter.GetReturnTypeAttributes());
            }

            if (property.SetMethod is { Parameters.Length: > 0 } setter)
            {
                setterAttributes = setterAttributes.Concat(setter.Parameters[setter.Parameters.Length - 1].GetAttributes());
            }
        }

        if (Has(getterAttributes, "System.Diagnostics.CodeAnalysis.MaybeNullAttribute"))
        {
            getNullable = true;
        }
        else if (Has(getterAttributes, "System.Diagnostics.CodeAnalysis.NotNullAttribute"))
        {
            getNullable = false;
        }

        if (Has(setterAttributes, "System.Diagnostics.CodeAnalysis.AllowNullAttribute"))
        {
            setNullable = true;
        }
        else if (Has(setterAttributes, "System.Diagnostics.CodeAnalysis.DisallowNullAttribute"))
        {
            setNullable = false;
        }
    }

    /// <summary>A member of a constructed generic type whose declared type is a type parameter (nullability is not tracked).</summary>
    private static bool IsGenericParameterMember(ISymbol member)
    {
        ISymbol definition = member.OriginalDefinition;
        ITypeSymbol? declared = definition switch
        {
            IPropertySymbol p => p.Type,
            IFieldSymbol f => f.Type,
            _ => null,
        };

        return declared?.TypeKind == TypeKind.TypeParameter;
    }

    private static bool IsParameterNullable(IParameterSymbol parameter)
    {
        ITypeSymbol type = parameter.Type;
        if (type.IsValueType)
        {
            return type.IsNullableValueType();
        }

        if (type.TypeKind == TypeKind.TypeParameter || parameter.OriginalDefinition.Type.TypeKind == TypeKind.TypeParameter ||
            parameter.ContainingType?.IsGenericType == true)
        {
            return true; // as at run time: nullability is not tracked through generic instantiation
        }

        IEnumerable<AttributeData> attributes = parameter.GetAttributes();
        if (Has(attributes, "System.Diagnostics.CodeAnalysis.AllowNullAttribute"))
        {
            return true;
        }

        if (Has(attributes, "System.Diagnostics.CodeAnalysis.DisallowNullAttribute"))
        {
            return false;
        }

        return parameter.NullableAnnotation != NullableAnnotation.NotAnnotated;
    }

    private static bool Has(IEnumerable<AttributeData> attributes, string fullName) =>
        attributes.Any(a => a.AttributeClass?.ToDisplayString() == fullName);

    // ------------------------------------------------------------------ literals

    private static string ParameterDefault(IParameterSymbol parameter)
    {
        string type = parameter.Type.FullyQualified();
        if (!parameter.HasExplicitDefaultValue || parameter.ExplicitDefaultValue is null)
        {
            return $"default({type})";
        }

        ITypeSymbol underlying = parameter.Type is INamedTypeSymbol { IsGenericType: true } named && parameter.Type.IsNullableValueType()
            ? named.TypeArguments[0]
            : parameter.Type;
        return $"({underlying.FullyQualified()})({Primitive(parameter.ExplicitDefaultValue)})";
    }

    /// <summary>Re-creates an attribute instance: <c>new global::Attr((ParamType)arg, ...) { Named = value }</c>.</summary>
    private static string FormatAttribute(AttributeData attribute)
    {
        IMethodSymbol ctor = attribute.AttributeConstructor!;
        var arguments = new List<string>();
        for (int i = 0; i < attribute.ConstructorArguments.Length; i++)
        {
            // Casting each argument to its parameter type picks the same constructor overload.
            string parameterType = i < ctor.Parameters.Length ? ctor.Parameters[i].Type.FullyQualified() : "object";
            arguments.Add($"({parameterType})({FormatConstant(attribute.ConstructorArguments[i])})");
        }

        string text = $"new {attribute.AttributeClass!.FullyQualified()}({string.Join(", ", arguments)})";
        if (attribute.NamedArguments.Length > 0)
        {
            text += " { " + string.Join(", ", attribute.NamedArguments.Select(n => $"{EscapeIdentifier(n.Key)} = {FormatConstant(n.Value)}")) + " }";
        }

        return text;
    }

    private static string FormatConstant(TypedConstant constant)
    {
        if (constant.IsNull)
        {
            return constant.Type is null ? "null" : $"({constant.Type.FullyQualified()})null";
        }

        switch (constant.Kind)
        {
            case TypedConstantKind.Array:
                return $"new {constant.Type!.FullyQualified()} {{ {string.Join(", ", constant.Values.Select(FormatConstant))} }}";
            case TypedConstantKind.Type:
                return $"typeof({((ITypeSymbol)constant.Value!).FullyQualified()})";
            case TypedConstantKind.Enum:
                return $"(({constant.Type!.FullyQualified()})({Primitive(constant.Value)}))";
            default:
                return Primitive(constant.Value);
        }
    }

    private static string Primitive(object? value) => value switch
    {
        null => "null",
        string s => SymbolDisplay.FormatLiteral(s, quote: true),
        char c => SymbolDisplay.FormatLiteral(c, quote: true),
        bool b => b ? "true" : "false",
        float f when float.IsNaN(f) => "float.NaN",
        float f when float.IsPositiveInfinity(f) => "float.PositiveInfinity",
        float f when float.IsNegativeInfinity(f) => "float.NegativeInfinity",
        float f => f.ToString("R", CultureInfo.InvariantCulture) + "F",
        double d when double.IsNaN(d) => "double.NaN",
        double d when double.IsPositiveInfinity(d) => "double.PositiveInfinity",
        double d when double.IsNegativeInfinity(d) => "double.NegativeInfinity",
        double d => d.ToString("R", CultureInfo.InvariantCulture) + "D",
        decimal m => m.ToString(CultureInfo.InvariantCulture) + "M",
        long l => l.ToString(CultureInfo.InvariantCulture) + "L",
        ulong ul => ul.ToString(CultureInfo.InvariantCulture) + "UL",
        uint ui => ui.ToString(CultureInfo.InvariantCulture) + "U",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "null",
    };

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    private static string Bool(bool value) => value ? "true" : "false";

    private static string EscapeIdentifier(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private static string EscapeXml(string text) => text.Replace("&", "&amp;").Replace("<", "{").Replace(">", "}");

    private static string PropertyNameFor(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => PropertyNameFor(array.ElementType) + "Array",
        INamedTypeSymbol { IsGenericType: true } named when named.IsNullableValueType() => "Nullable" + PropertyNameFor(named.TypeArguments[0]),
        INamedTypeSymbol { IsGenericType: true } named => named.Name + string.Concat(named.TypeArguments.Select(PropertyNameFor)),
        _ => type.Name,
    };

    private static string MakeUnique(string name, HashSet<string> used)
    {
        string candidate = name;
        for (int i = 2; !used.Add(candidate); i++)
        {
            candidate = name + i.ToString(CultureInfo.InvariantCulture);
        }

        return candidate;
    }
}

/// <summary>A minimal indented text writer.</summary>
internal sealed class SourceWriter
{
    private readonly StringBuilder _builder = new();
    private int _indent;

    public void Line(string text = "")
    {
        if (text.Length > 0)
        {
            _builder.Append(' ', _indent * 4);
        }

        _builder.Append(text).Append('\n');
    }

    public void Open()
    {
        Line("{");
        _indent++;
    }

    public void Close(string closing = "}")
    {
        _indent--;
        Line(closing);
    }

    public override string ToString() => _builder.ToString();
}
