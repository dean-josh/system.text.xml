using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace XmlNext.Text.Xml.SourceGeneration;

// WCF's service and message contracts (System.ServiceModel). System.ServiceModel's attributes are recognized by name:
// - [ServiceContract] interfaces listed on the context become SoapServiceContract properties (XmlNext.Text.Xml.Soap), and
//   the types of their operations are generated like the context's other types.
// - [MessageHeader], [MessageHeaderArray] and [MessageBodyMember] on members are written into the metadata as
//   XmlNext.Text.Xml.Soap's [SoapHeader], [SoapHeaderArray] and [SoapBody] (no reflection on WCF's attributes at run time).
//   [MessageContract] on the type is read from the Type at run time.
internal sealed partial class ContextEmitter
{
    private const string ServiceModelNamespace = "System.ServiceModel";
    private const string DefaultContractNamespace = "http://tempuri.org/";
    private const string Soap = "global::XmlNext.Text.Xml.Soap";

    private readonly List<ServiceRoot> _services = new();

    // Message contract type -> the namespace of the first service contract that uses it (registered in __Register).
    private readonly Dictionary<ITypeSymbol, string> _messageNamespaces = new(SymbolEqualityComparer.Default);
    private readonly List<ITypeSymbol> _messageNamespaceOrder = new();
    private bool _reportedMissingSoap;

    private sealed class ServiceRoot(INamedTypeSymbol type, string propertyName, string name, string ns, List<OperationInfo> operations)
    {
        public INamedTypeSymbol Type { get; } = type;
        public string PropertyName { get; } = propertyName;
        public string Name { get; } = name;
        public string Namespace { get; } = ns;
        public List<OperationInfo> Operations { get; } = operations;
    }

    private sealed class OperationInfo
    {
        public string Name { get; set; } = "";
        public string MethodName { get; set; } = "";
        public string ContractName { get; set; } = "";
        public string ContractNamespace { get; set; } = "";
        public string? Action { get; set; }
        public string? ReplyAction { get; set; }
        public bool IsOneWay { get; set; }
        public List<ITypeSymbol> ParameterTypes { get; } = new();
        public ITypeSymbol? ReturnType { get; set; }
        public ITypeSymbol? RequestType { get; set; }
        public ITypeSymbol? ResponseType { get; set; }
        public bool IsRpc { get; set; }
        public bool IsXmlSerializerFormat { get; set; }
        public bool IsAsync { get; set; }
        public List<FaultInfo> Faults { get; } = new();
        public List<ITypeSymbol> KnownTypes { get; } = new();
        public List<SoapParameterInfo> Parameters { get; } = new();
        public string? ReturnName { get; set; }
    }

    private sealed class SoapParameterInfo(string name, ITypeSymbol type, string direction)
    {
        public string Name { get; } = name;
        public ITypeSymbol Type { get; } = type;
        public string Direction { get; } = direction;
    }

    /// <summary>WCF's [MessageParameter(Name = ...)] or [SoapMessageParameter(Name = ...)], or null.</summary>
    private static string? MessageParameterName(ImmutableArray<AttributeData> attributes) =>
        attributes.FirstOrDefault(a => IsServiceModelAttribute(a, "MessageParameterAttribute")) is { } data
            ? Named<string>(data, "Name")
            : null;

    /// <summary>
    /// Whether the attribute is WCF's <c>System.ServiceModel.{name}</c> or its XmlNext.Text.Xml.Soap counterpart
    /// <c>XmlNext.Text.Xml.Soap.Soap{name}</c> ([SoapServiceContract], [SoapOperationContract], [SoapFaultContract], [SoapMessageParameter]).
    /// </summary>
    private static bool IsServiceModelAttribute(AttributeData attribute, string name) =>
        attribute.AttributeClass?.ToDisplayString() is { } full &&
        (full == ServiceModelNamespace + "." + name || full == SoapAttributeNamespace + ".Soap" + name);

    private static bool IsNativeAttribute(AttributeData attribute) =>
        attribute.AttributeClass?.ContainingNamespace?.ToDisplayString() == SoapAttributeNamespace;

    private sealed class FaultInfo(ITypeSymbol detailType, string? action, string? name, string? ns)
    {
        public ITypeSymbol DetailType { get; } = detailType;
        public string? Action { get; } = action;
        public string? Name { get; } = name;
        public string? Namespace { get; } = ns;
    }

    private bool HasSoapLibrary => _compilation.GetTypeByMetadataName("XmlNext.Text.Xml.Soap.SoapServiceContract") is not null;

    private static AttributeData? FindServiceModelAttribute(ISymbol symbol, string name) =>
        symbol.GetAttributes().FirstOrDefault(a => IsServiceModelAttribute(a, name));

    private static T? Named<T>(AttributeData attribute, string name, T? defaultValue = default)
    {
        foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
        {
            if (argument.Key == name && argument.Value.Value is T value)
            {
                return value;
            }
        }

        return defaultValue;
    }

    /// <summary>Whether the root listed on the context is a service contract interface.</summary>
    private static bool IsServiceContract(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Interface } named && FindServiceModelAttribute(named, "ServiceContractAttribute") is not null;

    /// <summary>Whether the type (or a base type) is a message contract: WCF's [MessageContract] or [SoapMessageContract].</summary>
    private static bool IsMessageContract(ITypeSymbol? type)
    {
        for (INamedTypeSymbol? current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
        {
            if (current.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is ServiceModelNamespace + ".MessageContractAttribute" or SoapAttributeNamespace + ".SoapMessageContractAttribute"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>WCF's message contract member attributes, which are written as XmlNext.Text.Xml.Soap's.</summary>
    private static bool IsServiceModelMemberAttribute(INamedTypeSymbol attributeClass) =>
        attributeClass.ToDisplayString() is ServiceModelNamespace + ".MessageHeaderAttribute"
            or ServiceModelNamespace + ".MessageHeaderArrayAttribute"
            or ServiceModelNamespace + ".MessageBodyMemberAttribute";

    /// <summary>An attribute as generated code: WCF's message contract attributes become XmlNext.Text.Xml.Soap's.</summary>
    private string? FormatMemberAttribute(AttributeData attribute)
    {
        if (attribute.AttributeClass is not { } attributeClass || !IsServiceModelMemberAttribute(attributeClass))
        {
            return FormatAttribute(attribute);
        }

        if (!HasSoapLibrary)
        {
            ReportMissingSoap(attributeClass.ToDisplayString());
            return null;
        }

        var properties = new List<string>();
        void Add(string property, object? value, string text)
        {
            if (value is not null)
            {
                properties.Add($"{property} = {text}");
            }
        }

        string? name = Named<string>(attribute, "Name");
        string? ns = Named<string>(attribute, "Namespace");
        Add("Name", name, name is null ? "" : Literal(name));
        Add("Namespace", ns, ns is null ? "" : Literal(ns));
        string type;
        if (attributeClass.Name == "MessageBodyMemberAttribute")
        {
            type = "SoapBodyAttribute";
            int order = Named(attribute, "Order", -1);
            if (order != -1)
            {
                properties.Add("Order = " + order.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        else
        {
            type = attributeClass.Name == "MessageHeaderArrayAttribute" ? "SoapHeaderArrayAttribute" : "SoapHeaderAttribute";
            if (Named(attribute, "MustUnderstand", false))
            {
                properties.Add("MustUnderstand = true");
            }

            string? actor = Named<string>(attribute, "Actor");
            Add("Actor", actor, actor is null ? "" : Literal(actor));
            if (Named(attribute, "Relay", false))
            {
                properties.Add("Relay = true");
            }
        }

        return $"new {Soap}.{type}()" + (properties.Count > 0 ? " { " + string.Join(", ", properties) + " }" : string.Empty);
    }

    private void ReportMissingSoap(string what)
    {
        if (!_reportedMissingSoap)
        {
            _reportedMissingSoap = true;
            Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.ServiceModelNeedsSoap, ContextLocation, what));
        }
    }

    // ------------------------------------------------------------------ service contracts

    /// <summary>Reads a [ServiceContract] interface listed on the context and enqueues the types of its operations.</summary>
    private void AddServiceRoot(INamedTypeSymbol type, string propertyName)
    {
        if (!HasSoapLibrary)
        {
            ReportMissingSoap(type.ToDisplayString());
            return;
        }

        (string name, string ns) = ContractName(type, FindServiceModelAttribute(type, "ServiceContractAttribute")!);
        var operations = new List<OperationInfo>();
        AddOperations(type, name, ns, operations);
        foreach (INamedTypeSymbol inherited in type.AllInterfaces)
        {
            if (FindServiceModelAttribute(inherited, "ServiceContractAttribute") is { } inheritedService)
            {
                (string inheritedName, string inheritedNamespace) = ContractName(inherited, inheritedService);
                AddOperations(inherited, inheritedName, inheritedNamespace, operations);
            }
        }

        operations = MergeAsyncVariants(operations);

        foreach (OperationInfo operation in operations)
        {
            IEnumerable<ITypeSymbol> types = (operation.ReturnType is null ? operation.ParameterTypes : operation.ParameterTypes.Concat(new[] { operation.ReturnType }))
                .Concat(operation.Faults.Select(f => f.DetailType))
                .Concat(operation.KnownTypes);
            if (types.FirstOrDefault(t => !_compilation.IsSymbolAccessibleWithin(t, _context)) is { } inaccessible)
            {
                Diagnostics.Add(Diagnostic.Create(
                    DiagnosticDescriptors.TypeNotSupported, ContextLocation, type.ToDisplayString(),
                    $"the type '{inaccessible.ToDisplayString()}' of operation '{operation.MethodName}' is not accessible from the context"));
                return;
            }
        }

        _services.Add(new ServiceRoot(type, propertyName, name, ns, operations));
        foreach (OperationInfo operation in operations)
        {
            foreach (ITypeSymbol parameter in operation.ParameterTypes)
            {
                Enqueue(parameter);
            }

            Enqueue(operation.ReturnType);
            foreach (ITypeSymbol known in operation.KnownTypes)
            {
                Enqueue(known);
            }

            RegisterMessageNamespace(operation.RequestType, operation.ContractNamespace);
            RegisterMessageNamespace(operation.ResponseType, operation.ContractNamespace);
        }
    }

    // As WCF (and SoapServiceContract.FromType): a synchronous method and its task-based or Begin/End variant with the same
    // operation name are one operation, described by the synchronous method.
    private static List<OperationInfo> MergeAsyncVariants(List<OperationInfo> operations)
    {
        var result = new List<OperationInfo>();
        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (OperationInfo operation in operations)
        {
            if (!byName.TryGetValue(operation.Name, out int index))
            {
                byName[operation.Name] = result.Count;
                result.Add(operation);
            }
            else if (result[index].IsAsync && !operation.IsAsync)
            {
                result[index] = operation;
            }
            else if (result[index].IsAsync == operation.IsAsync)
            {
                result.Add(operation); // a real duplicate: SoapServiceContract's constructor reports it
            }
        }

        return result;
    }

    private static (string Name, string Namespace) ContractName(INamedTypeSymbol type, AttributeData service) =>
        (Named<string>(service, "Name") ?? type.Name, Named<string>(service, "Namespace") ?? DefaultContractNamespace);

    private void AddOperations(INamedTypeSymbol type, string contractName, string contractNamespace, List<OperationInfo> operations)
    {
        AttributeData? typeFormat = FindServiceModelAttribute(type, "XmlSerializerFormatAttribute");
        AttributeData? typeDataContractFormat = FindServiceModelAttribute(type, "DataContractFormatAttribute");
        List<ITypeSymbol> typeKnownTypes = KnownTypesOf(type);
        List<IMethodSymbol> methods = type.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary && !m.IsStatic).ToList();
        foreach (IMethodSymbol method in methods)
        {
            if (FindServiceModelAttribute(method, "OperationContractAttribute") is not { } contract)
            {
                continue;
            }

            // [SoapOperationContract] means XmlSerializer rules (DataContractSerializer ones with [SoapDataContractFormat]), with its
            // own Style; WCF's attribute takes them from [XmlSerializerFormat] (else data contracts, Style from [DataContractFormat]).
            bool native = IsNativeAttribute(contract);
            // The operation's own format attribute, either kind, wins over the contract's.
            AttributeData? methodFormat = FindServiceModelAttribute(method, "XmlSerializerFormatAttribute");
            AttributeData? methodDataContractFormat = FindServiceModelAttribute(method, "DataContractFormatAttribute");
            bool ownFormat = methodFormat is not null || methodDataContractFormat is not null;
            AttributeData? format = native ? null : ownFormat ? methodFormat : typeFormat;
            AttributeData? dataContractFormat = ownFormat ? methodDataContractFormat : typeDataContractFormat;
            if (format is not null && Named(format, "Use", 0) == 1)
            {
                Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.EncodedNotSupported, method.Locations.FirstOrDefault() ?? ContextLocation, type.ToDisplayString(), method.Name));
                continue;
            }

            bool asyncPattern = Named(contract, "AsyncPattern", false);
            var operation = new OperationInfo
            {
                MethodName = method.Name,
                ContractName = contractName,
                ContractNamespace = contractNamespace,
                Action = Named<string>(contract, "Action"),
                ReplyAction = Named<string>(contract, "ReplyAction"),
                IsOneWay = Named(contract, "IsOneWay", false),
                IsRpc = native
                    ? Named(contract, "Style", 0) == 1
                    : format is not null ? Named(format, "Style", 0) == 1 : dataContractFormat is not null && Named(dataContractFormat, "Style", 0) == 1,
                IsXmlSerializerFormat = native ? dataContractFormat is null : format is not null,
            };

            int count = method.Parameters.Length - (asyncPattern ? 2 : 0);
            for (int i = 0; i < count; i++)
            {
                IParameterSymbol parameter = method.Parameters[i];
                operation.ParameterTypes.Add(parameter.Type);
                string direction = parameter.RefKind switch
                {
                    RefKind.Out => "Out",
                    RefKind.Ref => "InOut",
                    _ => "In",
                };
                operation.Parameters.Add(new SoapParameterInfo(
                    MessageParameterName(parameter.GetAttributes()) ?? parameter.Name, parameter.Type, direction));
            }

            operation.ReturnName = MessageParameterName(method.GetReturnTypeAttributes());

            ITypeSymbol returnType = method.ReturnType;
            string defaultName = method.Name;
            if (asyncPattern)
            {
                // BeginX / EndX: the reply is what EndX returns.
                defaultName = TrimAffix(method.Name, "Begin", prefix: true);
                operation.IsAsync = true;
                returnType = methods.FirstOrDefault(m => m.Name == "End" + defaultName)?.ReturnType ?? method.ReturnType;
                if (returnType.ToDisplayString() == "System.IAsyncResult")
                {
                    returnType = _compilation.GetSpecialType(SpecialType.System_Void);
                }
            }
            else if (returnType is INamedTypeSymbol named && MetadataName(named) is "System.Threading.Tasks.Task" or "System.Threading.Tasks.Task`1")
            {
                defaultName = TrimAffix(method.Name, "Async", prefix: false);
                operation.IsAsync = true;
                returnType = named.IsGenericType ? named.TypeArguments[0] : _compilation.GetSpecialType(SpecialType.System_Void);
            }

            operation.Name = Named<string>(contract, "Name") ?? defaultName;
            operation.ReturnType = returnType.SpecialType == SpecialType.System_Void ? null : returnType;
            operation.RequestType = operation.ParameterTypes.Count == 1 && IsMessageContract(operation.ParameterTypes[0]) ? operation.ParameterTypes[0] : null;
            operation.ResponseType = IsMessageContract(operation.ReturnType) ? operation.ReturnType : null;

            // [FaultContract(typeof(TDetail))]: the detail types are serialized too.
            foreach (AttributeData fault in method.GetAttributes().Where(a => IsServiceModelAttribute(a, "FaultContractAttribute")))
            {
                if (fault.ConstructorArguments.Length == 1 && fault.ConstructorArguments[0].Value is ITypeSymbol detail)
                {
                    Enqueue(detail);
                    operation.Faults.Add(new FaultInfo(detail, Named<string>(fault, "Action"), Named<string>(fault, "Name"), Named<string>(fault, "Namespace")));
                }
            }

            // [ServiceKnownType(typeof(T))]: the contract's, then the operation's own.
            foreach (ITypeSymbol known in typeKnownTypes.Concat(KnownTypesOf(method)))
            {
                if (!operation.KnownTypes.Contains(known, SymbolEqualityComparer.Default))
                {
                    operation.KnownTypes.Add(known);
                }
            }

            operations.Add(operation);
        }
    }

    /// <summary>The types of WCF's [ServiceKnownType(typeof(T))] or [SoapServiceKnownType(typeof(T))] on the symbol.</summary>
    private static List<ITypeSymbol> KnownTypesOf(ISymbol symbol) =>
        symbol.GetAttributes()
            .Where(a => IsServiceModelAttribute(a, "ServiceKnownTypeAttribute") && a.ConstructorArguments.Length == 1 && a.ConstructorArguments[0].Value is ITypeSymbol)
            .Select(a => (ITypeSymbol)a.ConstructorArguments[0].Value!)
            .ToList();

    private static string TrimAffix(string name, string affix, bool prefix)
    {
        if (name.Length <= affix.Length)
        {
            return name;
        }

        return prefix
            ? name.StartsWith(affix, StringComparison.Ordinal) ? name.Substring(affix.Length) : name
            : name.EndsWith(affix, StringComparison.Ordinal) ? name.Substring(0, name.Length - affix.Length) : name;
    }

    private void RegisterMessageNamespace(ITypeSymbol? messageType, string ns)
    {
        if (messageType is null)
        {
            return;
        }

        if (_messageNamespaces.TryGetValue(messageType, out string? existing))
        {
            if (existing != ns)
            {
                Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.MessageNamespaceConflict, ContextLocation, messageType.ToDisplayString(), existing, ns));
            }

            return;
        }

        _messageNamespaces.Add(messageType, ns);
        _messageNamespaceOrder.Add(messageType);
    }

    /// <summary>The registrations of message contract namespaces, for __Register.</summary>
    private IEnumerable<string> MessageNamespaceRegistrations() =>
        _messageNamespaceOrder
            .Where(t => _compilation.IsSymbolAccessibleWithin(t, _context))
            .Select(t => $"{Soap}.SoapServiceContract.RegisterMessageNamespace(typeof({t.FullyQualified()}), {Literal(_messageNamespaces[t])});");

    /// <summary>Writes the SoapServiceContract property of each service contract.</summary>
    private void WriteServiceContracts(SourceWriter w)
    {
        foreach (ServiceRoot service in _services)
        {
            string field = "_" + service.PropertyName;
            w.Line();
            w.Line($"private {Soap}.SoapServiceContract {field};");
            w.Line($"/// <summary>Gets the service contract <see cref=\"{EscapeXml(service.Type.ToDisplayString())}\"/>: its operations and their actions.</summary>");
            w.Line($"public {Soap}.SoapServiceContract {service.PropertyName} => {field} ??= new {Soap}.SoapServiceContract(");
            w.Line($"    typeof({service.Type.FullyQualified()}), {Literal(service.Name)}, {Literal(service.Namespace)},");
            w.Line($"    new {Soap}.SoapOperation[]");
            w.Line("    {");
            foreach (OperationInfo operation in service.Operations)
            {
                var arguments = new List<string>
                {
                    Literal(operation.Name),
                    Literal(operation.ContractName),
                    Literal(operation.ContractNamespace),
                    "action: " + (operation.Action is null ? "null" : Literal(operation.Action)),
                    "replyAction: " + (operation.ReplyAction is null ? "null" : Literal(operation.ReplyAction)),
                    "isOneWay: " + Bool(operation.IsOneWay),
                    "parameterTypes: new global::System.Type[] { " + string.Join(", ", operation.ParameterTypes.Select(t => $"typeof({t.FullyQualified()})")) + " }",
                    "returnType: " + TypeOf(operation.ReturnType),
                    "requestType: " + TypeOf(operation.RequestType),
                    "responseType: " + TypeOf(operation.ResponseType),
                    $"style: {Soap}.SoapOperationStyle." + (operation.IsRpc ? "Rpc" : "Document"),
                    "isXmlSerializerFormat: " + Bool(operation.IsXmlSerializerFormat),
                    "methodName: " + Literal(operation.MethodName),
                };
                arguments.Add($"parameters: new {Soap}.SoapParameter[] {{ " + string.Join(", ", operation.Parameters.Select(p =>
                    $"new {Soap}.SoapParameter({Literal(p.Name)}, typeof({p.Type.FullyQualified()}), {Soap}.SoapParameterDirection.{p.Direction})")) + " }");
                if (operation.ReturnType is { } returnType)
                {
                    arguments.Add($"returnParameter: new {Soap}.SoapParameter({Literal(operation.ReturnName ?? operation.Name + "Result")}, typeof({returnType.FullyQualified()}), {Soap}.SoapParameterDirection.Out)");
                }

                arguments.Add("serializerOptions: Options");
                if (operation.Faults.Count > 0)
                {
                    arguments.Add($"faults: new {Soap}.SoapFaultContract[] {{ " + string.Join(", ", operation.Faults.Select(f =>
                        $"new {Soap}.SoapFaultContract<{f.DetailType.FullyQualified()}>({NullableLiteral(f.Action)}, {NullableLiteral(f.Name)}, {NullableLiteral(f.Namespace)})")) + " }");
                }

                if (operation.KnownTypes.Count > 0)
                {
                    arguments.Add("knownTypes: new global::System.Type[] { " + string.Join(", ", operation.KnownTypes.Select(t => $"typeof({t.FullyQualified()})")) + " }");
                }

                w.Line($"        new {Soap}.SoapOperation({string.Join(", ", arguments)}),");
            }

            w.Line("    });");
        }
    }

    private static string NullableLiteral(string? value) => value is null ? "null" : Literal(value);

    private static string TypeOf(ITypeSymbol? type) => type is null ? "null" : $"typeof({type.FullyQualified()})";
}
