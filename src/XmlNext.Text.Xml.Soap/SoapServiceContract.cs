using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// A WCF service contract (an interface marked <c>System.ServiceModel.ServiceContractAttribute</c>): its name, namespace and
/// operations, each with the WS-Addressing <see cref="SoapOperation.Action"/> and <see cref="SoapOperation.ReplyAction"/>
/// of its messages.
/// </summary>
/// <remarks>
/// <para>Get one from a source-generated context that lists the interface
/// (<c>[XmlSerializable(typeof(IMyService))]</c>: the context gets a property of this type named after the interface), or
/// with <see cref="FromType(Type)"/> (reflection). System.ServiceModel is not referenced: its attributes are read by name.</para>
/// <para>The defaults are WCF's: the contract is named after the interface, in <c>http://tempuri.org/</c>; an operation
/// is named after its method (without the <c>Async</c> suffix of a task-returning method, or the <c>Begin</c> prefix of an
/// asynchronous pattern pair); its action is <c>{namespace}/{contract}/{operation}</c> and its reply action that action
/// followed by <c>Response</c>.</para>
/// <para>Creating a contract also makes its namespace the default namespace of the message contracts its operations use
/// (as in WCF, the headers, body parts and wrapper of a message contract that do not set a namespace are in the namespace
/// of the service contract). Create it before those messages are first serialized; a generated context does this itself.</para>
/// <para>This describes the contract; it does not send messages. Serialize the request and response messages with
/// <see cref="SoapSerializer"/>, and put <see cref="SoapOperation.Action"/> in the <c>Action</c> header
/// (<see cref="Addressing.WsAddressingHeaders"/>) or in the SOAP 1.1 <c>SOAPAction</c> HTTP header.</para>
/// </remarks>
public sealed class SoapServiceContract
{
    private static readonly ConcurrentDictionary<Type, SoapServiceContract> s_reflected = new();
    private static readonly ConcurrentDictionary<Type, string> s_messageNamespaces = new();

    private readonly Dictionary<string, SoapOperation> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SoapOperation> _byAction = new(StringComparer.Ordinal);

    /// <summary>Creates a service contract description (used by generated code; see <see cref="FromType(Type)"/> otherwise).</summary>
    /// <param name="contractType">The service contract interface.</param>
    /// <param name="name">The contract name.</param>
    /// <param name="namespace">The contract namespace.</param>
    /// <param name="operations">The operations (each belongs to one contract).</param>
    public SoapServiceContract(Type contractType, string name, string @namespace, IEnumerable<SoapOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(@namespace);
        ArgumentNullException.ThrowIfNull(operations);

        ContractType = contractType;
        Name = name;
        Namespace = @namespace;
        var list = new List<SoapOperation>();
        foreach (SoapOperation operation in operations)
        {
            ArgumentNullException.ThrowIfNull(operation, nameof(operations));
            if (operation.Contract is not null)
            {
                throw new ArgumentException($"The operation '{operation.Name}' already belongs to the contract '{operation.Contract.Name}'.", nameof(operations));
            }

            if (_byName.ContainsKey(operation.Name))
            {
                throw new ArgumentException($"The contract '{name}' has more than one operation named '{operation.Name}'.", nameof(operations));
            }

            _byName.Add(operation.Name, operation);
            if (operation.Action != "*" && !_byAction.ContainsKey(operation.Action))
            {
                _byAction.Add(operation.Action, operation);
            }

            operation.Contract = this;
            list.Add(operation);
            RegisterMessageNamespace(operation.RequestType, operation.Namespace);
            RegisterMessageNamespace(operation.ResponseType, operation.Namespace);
        }

        Operations = new ReadOnlyCollection<SoapOperation>(list);
    }

    /// <summary>Gets the service contract interface.</summary>
    public Type ContractType { get; }

    /// <summary>Gets the contract name (<c>ServiceContractAttribute.Name</c>, default: the interface name).</summary>
    public string Name { get; }

    /// <summary>Gets the contract namespace (<c>ServiceContractAttribute.Namespace</c>, default: <c>http://tempuri.org/</c>).</summary>
    public string Namespace { get; }

    /// <summary>Gets the operations, in declaration order (those of inherited contracts after the contract's own).</summary>
    public IReadOnlyList<SoapOperation> Operations { get; }

    /// <summary>Gets the operation named <paramref name="name"/>, or null.</summary>
    public SoapOperation? FindOperation(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _byName.TryGetValue(name, out SoapOperation? operation) ? operation : null;
    }

    /// <summary>Gets the operation whose request <see cref="SoapOperation.Action"/> is <paramref name="action"/>, or null.</summary>
    public SoapOperation? FindOperationByAction(string action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _byAction.TryGetValue(action, out SoapOperation? operation) ? operation : null;
    }

    /// <inheritdoc />
    public override string ToString() => $"{{{Namespace}}}{Name}";

    // ------------------------------------------------------------------ message contract namespaces

    /// <summary>
    /// Makes <paramref name="namespace"/> the default namespace of the message contract <paramref name="messageType"/>
    /// (used by generated code). The first registration of a type wins.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RegisterMessageNamespace(Type? messageType, string @namespace)
    {
        ArgumentNullException.ThrowIfNull(@namespace);
        if (messageType is not null)
        {
            s_messageNamespaces.TryAdd(messageType, @namespace);
        }
    }

    /// <summary>The default namespace of a message contract's headers, parts and wrapper.</summary>
    internal static string GetMessageNamespace(Type messageType) =>
        s_messageNamespaces.TryGetValue(messageType, out string? ns) ? ns : ServiceModelAttributes.DefaultNamespace;

    // ------------------------------------------------------------------ reflection

    /// <summary>
    /// Describes the service contract <paramref name="contractType"/> (an interface with WCF's <c>ServiceContractAttribute</c>)
    /// through reflection. The result is cached.
    /// </summary>
    /// <exception cref="ArgumentException">The type is not a service contract interface.</exception>
    [RequiresUnreferencedCode("The operations are found through reflection. Use a source-generated XmlSerializerContext that lists the service contract for trimmed or Native AOT applications.")]
    [RequiresDynamicCode("The fault descriptions are generic types created at run time. Use a source-generated XmlSerializerContext that lists the service contract for Native AOT applications.")]
    public static SoapServiceContract FromType(Type contractType)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        return s_reflected.GetOrAdd(contractType, static type => Reflect(type));
    }

    [RequiresUnreferencedCode("The operations are found through reflection.")]
    [RequiresDynamicCode("The fault descriptions are generic types created at run time.")]
    private static SoapServiceContract Reflect(Type type)
    {
        CustomAttributeData? service = type.IsInterface ? ServiceModelAttributes.Find(type.GetCustomAttributesData(), ServiceModelAttributes.ServiceContract) : null;
        if (service is null)
        {
            throw new ArgumentException($"'{type}' is not a service contract: an interface marked [SoapServiceContract] (or System.ServiceModel.ServiceContractAttribute).", nameof(type));
        }

        var (name, ns) = ContractName(type, service);
        var operations = new List<(SoapOperation Operation, bool IsAsync)>();
        AddOperations(type, name, ns, operations);
        foreach (Type inherited in type.GetInterfaces())
        {
            if (ServiceModelAttributes.Find(inherited.GetCustomAttributesData(), ServiceModelAttributes.ServiceContract) is { } inheritedService)
            {
                var (inheritedName, inheritedNamespace) = ContractName(inherited, inheritedService);
                AddOperations(inherited, inheritedName, inheritedNamespace, operations);
            }
        }

        return new SoapServiceContract(type, name, ns, MergeAsyncVariants(operations));
    }

    /// <summary>WCF's <c>[MessageParameter(Name = ...)]</c> on a parameter or the return value, or null.</summary>
    private static string? MessageParameterName(ParameterInfo parameter) =>
        ServiceModelAttributes.Find(parameter.GetCustomAttributesData(), ServiceModelAttributes.MessageParameter) is { } data
            ? ServiceModelAttributes.Named<string?>(data, "Name", null)
            : null;

    /// <summary>
    /// As WCF: a synchronous method and its task-based or Begin/End variant with the same operation name are one operation
    /// (described by the synchronous method).
    /// </summary>
    internal static List<SoapOperation> MergeAsyncVariants(List<(SoapOperation Operation, bool IsAsync)> operations)
    {
        var result = new List<SoapOperation>();
        var byName = new Dictionary<string, (int Index, bool IsAsync)>(StringComparer.Ordinal);
        foreach ((SoapOperation operation, bool isAsync) in operations)
        {
            if (!byName.TryGetValue(operation.Name, out (int Index, bool IsAsync) existing))
            {
                byName[operation.Name] = (result.Count, isAsync);
                result.Add(operation);
            }
            else if (existing.IsAsync && !isAsync)
            {
                result[existing.Index] = operation;
                byName[operation.Name] = (existing.Index, false);
            }
            else if (existing.IsAsync == isAsync)
            {
                result.Add(operation); // a real duplicate: the contract's constructor reports it
            }
        }

        return result;
    }

    private static (string Name, string Namespace) ContractName(Type type, CustomAttributeData service) =>
        (ServiceModelAttributes.Named<string?>(service, "Name", null) ?? type.Name,
         ServiceModelAttributes.Named<string?>(service, "Namespace", null) ?? ServiceModelAttributes.DefaultNamespace);

    [RequiresUnreferencedCode("The operations are found through reflection.")]
    [RequiresDynamicCode("The fault descriptions are generic types created at run time.")]
    private static void AddOperations(Type type, string contractName, string contractNamespace, List<(SoapOperation Operation, bool IsAsync)> operations)
    {
        CustomAttributeData? typeFormat = ServiceModelAttributes.Find(type.GetCustomAttributesData(), ServiceModelAttributes.XmlSerializerFormat);
        CustomAttributeData? typeDataContractFormat = ServiceModelAttributes.Find(type.GetCustomAttributesData(), ServiceModelAttributes.DataContractFormat);
        var typeKnownTypes = new List<Type>();
        ServiceModelAttributes.AddKnownTypes(type.GetCustomAttributesData(), typeKnownTypes);
        MethodInfo[] methods = type.GetMethods();
        Array.Sort(methods, static (a, b) => a.MetadataToken.CompareTo(b.MetadataToken)); // declaration order
        foreach (MethodInfo method in methods)
        {
            if (ServiceModelAttributes.Find(method.GetCustomAttributesData(), ServiceModelAttributes.OperationContract) is not { } operation)
            {
                continue;
            }

            bool asyncPattern = ServiceModelAttributes.Named(operation, "AsyncPattern", false);
            ParameterInfo[] parameters = method.GetParameters();
            var parameterTypes = new List<Type>();
            var soapParameters = new List<SoapParameter>();
            for (int i = 0; i < parameters.Length - (asyncPattern ? 2 : 0); i++)
            {
                ParameterInfo parameter = parameters[i];
                Type parameterType = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
                parameterTypes.Add(parameterType);
                SoapParameterDirection direction = !parameter.ParameterType.IsByRef || parameter.IsIn
                    ? SoapParameterDirection.In
                    : parameter.IsOut ? SoapParameterDirection.Out : SoapParameterDirection.InOut;
                soapParameters.Add(new SoapParameter(
                    MessageParameterName(parameter) ?? parameter.Name ?? "parameter" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    parameterType,
                    direction));
            }

            Type returnType = method.ReturnType;
            string defaultName = method.Name;
            bool isAsync = asyncPattern;
            if (asyncPattern)
            {
                // BeginX / EndX: the reply is what EndX returns.
                defaultName = SoapOperation.TrimPrefix(method.Name, "Begin");
                returnType = Array.Find(methods, m => m.Name == "End" + defaultName)?.ReturnType ?? typeof(void);
            }
            else if (returnType == typeof(Task) || (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>)))
            {
                defaultName = SoapOperation.TrimSuffix(method.Name, "Async");
                returnType = returnType.IsGenericType ? returnType.GetGenericArguments()[0] : typeof(void);
                isAsync = true;
            }

            // [SoapOperationContract] means XmlSerializer rules (DataContractSerializer ones with [SoapDataContractFormat]), with its
            // own Style; WCF's attribute takes them from [XmlSerializerFormat] (else its default, data contracts, with the Style of
            // [DataContractFormat]).
            bool native = ServiceModelAttributes.IsNative(operation);
            // The operation's own format attribute, either kind, wins over the contract's.
            CustomAttributeData? methodFormat = ServiceModelAttributes.Find(method.GetCustomAttributesData(), ServiceModelAttributes.XmlSerializerFormat);
            CustomAttributeData? methodDataContractFormat = ServiceModelAttributes.Find(method.GetCustomAttributesData(), ServiceModelAttributes.DataContractFormat);
            bool ownFormat = methodFormat is not null || methodDataContractFormat is not null;
            CustomAttributeData? format = native ? null : ownFormat ? methodFormat : typeFormat;
            CustomAttributeData? dataContractFormat = ownFormat ? methodDataContractFormat : typeDataContractFormat;
            bool xmlSerializerRules = native ? dataContractFormat is null : format is not null;
            int styleValue = native
                ? ServiceModelAttributes.Named(operation, "Style", 0)
                : format is not null ? ServiceModelAttributes.Named(format, "Style", 0) : dataContractFormat is not null ? ServiceModelAttributes.Named(dataContractFormat, "Style", 0) : 0;
            if (format is not null && ServiceModelAttributes.Named(format, "Use", 0) == 1)
            {
                throw new NotSupportedException($"The operation '{type}.{method.Name}' uses OperationFormatUse.Encoded (SOAP encoding), which is not supported; only literal messages are.");
            }

            string name = ServiceModelAttributes.Named<string?>(operation, "Name", null) ?? defaultName;
            bool isOneWay = ServiceModelAttributes.Named(operation, "IsOneWay", false);
            Type? reply = returnType == typeof(void) ? null : returnType;
            var faults = new List<SoapFaultContract>();
            foreach (CustomAttributeData data in method.GetCustomAttributesData())
            {
                if ((data.AttributeType.FullName == ServiceModelAttributes.FaultContract || data.AttributeType.FullName == ServiceModelAttributes.Native(ServiceModelAttributes.FaultContract)) &&
                    data.ConstructorArguments.Count == 1 && data.ConstructorArguments[0].Value is Type detailType)
                {
                    faults.Add(SoapFaultContract.Create(
                        detailType,
                        ServiceModelAttributes.Named<string?>(data, "Action", null),
                        ServiceModelAttributes.Named<string?>(data, "Name", null),
                        ServiceModelAttributes.Named<string?>(data, "Namespace", null)));
                }
            }

            // [ServiceKnownType]: the contract's, then the operation's own.
            var knownTypes = new List<Type>(typeKnownTypes);
            ServiceModelAttributes.AddKnownTypes(method.GetCustomAttributesData(), knownTypes);

            SoapParameter? returnParameter = reply is null ? null : new SoapParameter(
                MessageParameterName(method.ReturnParameter) ?? name + "Result", reply, SoapParameterDirection.Out);
            operations.Add((new SoapOperation(
                name,
                contractName,
                contractNamespace,
                action: ServiceModelAttributes.Named<string?>(operation, "Action", null),
                replyAction: ServiceModelAttributes.Named<string?>(operation, "ReplyAction", null),
                isOneWay: isOneWay,
                parameterTypes: parameterTypes.ToArray(),
                returnType: reply,
                requestType: parameterTypes.Count == 1 && ServiceModelAttributes.IsMessageContract(parameterTypes[0]) ? parameterTypes[0] : null,
                responseType: reply is not null && ServiceModelAttributes.IsMessageContract(reply) ? reply : null,
                style: styleValue == 1 ? SoapOperationStyle.Rpc : SoapOperationStyle.Document,
                isXmlSerializerFormat: xmlSerializerRules,
                methodName: method.Name,
                faults: faults.ToArray(),
                parameters: soapParameters.ToArray(),
                returnParameter: returnParameter,
                knownTypes: knownTypes.ToArray()), isAsync));
        }
    }
}

/// <summary>The SOAP binding style of an operation (<c>XmlSerializerFormatAttribute.Style</c>).</summary>
public enum SoapOperationStyle
{
    /// <summary>Document: the body is the message's parts (WCF's default).</summary>
    Document,

    /// <summary>RPC: the body is an element named after the operation, whose children are the parameters.</summary>
    Rpc,
}

/// <summary>An operation of a <see cref="SoapServiceContract"/>: its name, the WS-Addressing actions and its message types.</summary>
public sealed class SoapOperation
{
    /// <summary>Creates an operation description (used by generated code).</summary>
    /// <param name="name">The operation name.</param>
    /// <param name="contractName">The name of the contract that declares the operation (for the default actions).</param>
    /// <param name="contractNamespace">The namespace of the contract that declares the operation.</param>
    /// <param name="action">The request action, or null for WCF's default.</param>
    /// <param name="replyAction">The reply action, or null for WCF's default (ignored for a one-way operation).</param>
    /// <param name="isOneWay">Whether the operation has no reply.</param>
    /// <param name="parameterTypes">The types of the request parameters.</param>
    /// <param name="returnType">The type of the reply value (without <c>Task</c>), or null for none.</param>
    /// <param name="requestType">The request message contract type, or null.</param>
    /// <param name="responseType">The reply message contract type, or null.</param>
    /// <param name="style">The binding style.</param>
    /// <param name="isXmlSerializerFormat">Whether the operation or its contract has <c>XmlSerializerFormatAttribute</c>.</param>
    /// <param name="methodName">The name of the interface method (default: <paramref name="name"/>).</param>
    /// <param name="faults">The faults the operation declares (<c>FaultContractAttribute</c>).</param>
    /// <param name="parameters">
    /// The parameters, in method order, for operations whose messages are made of them (default: one In parameter per
    /// type of <paramref name="parameterTypes"/>, named <c>parameter0</c>, <c>parameter1</c>, ...).
    /// </param>
    /// <param name="returnParameter">The return value's part (default: <c>{name}Result</c> of <paramref name="returnType"/>).</param>
    /// <param name="serializerOptions">
    /// The options whose contracts serialize the operation's values when <see cref="SoapSerializerOptions.SerializerOptions"/>
    /// is not set (a source-generated context's options).
    /// </param>
    /// <param name="knownTypes">The types the messages may hold in place of their base classes (see <see cref="KnownTypes"/>).</param>
    public SoapOperation(
        string name,
        string contractName,
        string contractNamespace,
        string? action = null,
        string? replyAction = null,
        bool isOneWay = false,
        Type[]? parameterTypes = null,
        Type? returnType = null,
        Type? requestType = null,
        Type? responseType = null,
        SoapOperationStyle style = SoapOperationStyle.Document,
        bool isXmlSerializerFormat = false,
        string? methodName = null,
        SoapFaultContract[]? faults = null,
        SoapParameter[]? parameters = null,
        SoapParameter? returnParameter = null,
        XmlSerializerOptions? serializerOptions = null,
        Type[]? knownTypes = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(contractName);
        ArgumentNullException.ThrowIfNull(contractNamespace);

        Name = name;
        MethodName = methodName ?? name;
        Namespace = contractNamespace;
        string defaultAction = DefaultAction(contractNamespace, contractName, name);
        Action = action ?? defaultAction;
        IsOneWay = isOneWay;
        ReplyAction = isOneWay ? null : replyAction ?? defaultAction + "Response";
        if (parameters is not null)
        {
            if (parameterTypes is not null && parameterTypes.Length != parameters.Length)
            {
                throw new ArgumentException("There must be as many parameters as parameter types.", nameof(parameters));
            }

            var types = new Type[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                types[i] = (parameters[i] ?? throw new ArgumentNullException(nameof(parameters))).Type;
            }

            parameterTypes = types;
        }
        else
        {
            parameterTypes ??= Type.EmptyTypes;
            parameters = new SoapParameter[parameterTypes.Length];
            for (int i = 0; i < parameterTypes.Length; i++)
            {
                parameters[i] = new SoapParameter("parameter" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), parameterTypes[i]);
            }
        }

        ParameterTypes = parameterTypes;
        Parameters = parameters;
        ReturnType = returnParameter?.Type ?? returnType;
        ReturnParameter = returnParameter ?? (returnType is null ? null : new SoapParameter(name + "Result", returnType, SoapParameterDirection.Out));
        SerializerOptions = serializerOptions;
        RequestType = requestType;
        ResponseType = responseType;
        Style = style;
        IsXmlSerializerFormat = isXmlSerializerFormat;
        var resolved = new List<SoapFaultContract>();
        foreach (SoapFaultContract fault in faults ?? [])
        {
            ArgumentNullException.ThrowIfNull(fault, nameof(faults));
            resolved.Add(fault.Resolve(defaultAction, contractNamespace));
        }

        Faults = resolved.AsReadOnly();
        var known = new List<Type>();
        foreach (Type type in knownTypes ?? Type.EmptyTypes)
        {
            ArgumentNullException.ThrowIfNull(type, nameof(knownTypes));
            if (!known.Contains(type))
            {
                known.Add(type);
            }
        }

        KnownTypes = known.AsReadOnly();
    }

    /// <summary>
    /// Gets the types the operation's messages may hold in place of their base classes (WCF's <c>[ServiceKnownType]</c> or
    /// <see cref="SoapServiceKnownTypeAttribute"/>, of the contract and of the operation): each is added as a derived type
    /// (<c>xsi:type</c>) to the contracts of its base classes in the messages' content options, with DataContractSerializer's
    /// names under its rules.
    /// </summary>
    public IReadOnlyList<Type> KnownTypes { get; }

    // The content options with the known types, per content options.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<XmlSerializerOptions, XmlSerializerOptions> _knownTypeOptions = new();

    /// <summary><paramref name="content"/>, or with <see cref="KnownTypes"/> a copy whose contracts list them as derived types.</summary>
    internal XmlSerializerOptions WithKnownTypes(XmlSerializerOptions content)
    {
        if (KnownTypes.Count == 0)
        {
            return content;
        }

        return _knownTypeOptions.GetValue(content, c =>
        {
            IReadOnlyList<Type> known = KnownTypes;
            IXmlTypeInfoResolver resolver = c.TypeInfoResolver ?? XmlSerializerOptions.DefaultResolver;
            var copy = new XmlSerializerOptions(c) { TypeInfoResolver = resolver.WithAddedModifier(typeInfo => AddKnownTypes(typeInfo, known)) };
            copy.MakeReadOnly();
            return copy;
        });
    }

    /// <summary>Adds the known types derived from the contract's type (concrete classes only) as its derived types.</summary>
    private static void AddKnownTypes(XmlTypeInfo typeInfo, IReadOnlyList<Type> known)
    {
        Type type = typeInfo.Type;
        if (typeInfo.Kind != XmlTypeInfoKind.Object || type.IsValueType || type.IsSealed || type == typeof(object))
        {
            return;
        }

        XmlPolymorphismOptions? polymorphism = typeInfo.PolymorphismOptions;
        foreach (Type candidate in known)
        {
            if (candidate == type || candidate.IsAbstract || candidate.IsInterface || !type.IsAssignableFrom(candidate))
            {
                continue;
            }

            if (polymorphism is not null && Listed(polymorphism, candidate))
            {
                continue;
            }

            if (polymorphism is null)
            {
                polymorphism = new XmlPolymorphismOptions();
                typeInfo.PolymorphismOptions = polymorphism;
            }

            // DataContractSerializer's xsi:type is the data contract name, in its namespace.
            polymorphism.DerivedTypes.Add(typeInfo.UsesDataContractRules
                ? new XmlDerivedType(candidate, DataContractAttributes.GetTypeName(candidate), DataContractAttributes.GetTypeNamespace(candidate))
                : new XmlDerivedType(candidate));
        }

        static bool Listed(XmlPolymorphismOptions polymorphism, Type candidate)
        {
            foreach (XmlDerivedType derived in polymorphism.DerivedTypes)
            {
                if (derived.DerivedType == candidate)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Gets the contract the operation belongs to (set when it is added to one).</summary>
    public SoapServiceContract Contract { get; internal set; } = null!;

    /// <summary>Gets the operation name (<c>OperationContractAttribute.Name</c>, default: from the method name).</summary>
    public string Name { get; }

    /// <summary>Gets the name of the interface method.</summary>
    public string MethodName { get; }

    /// <summary>Gets the namespace of the contract that declares the operation (the default namespace of its message contracts).</summary>
    public string Namespace { get; }

    /// <summary>Gets the WS-Addressing action of the request (<c>OperationContractAttribute.Action</c>); <c>*</c> matches any.</summary>
    public string Action { get; }

    /// <summary>
    /// Gets the WS-Addressing action of the reply (<c>OperationContractAttribute.ReplyAction</c>), or null for a one-way
    /// operation. <c>*</c> (as dotnet-svcutil writes for ASMX services) means the reply has no action.
    /// </summary>
    public string? ReplyAction { get; }

    /// <summary>Gets whether the operation has no reply (<c>OperationContractAttribute.IsOneWay</c>).</summary>
    public bool IsOneWay { get; }

    /// <summary>Gets the types of the request parameters.</summary>
    public IReadOnlyList<Type> ParameterTypes { get; }

    /// <summary>Gets the type of the reply value (the <c>T</c> of <c>Task&lt;T&gt;</c>), or null when there is none.</summary>
    public Type? ReturnType { get; }

    /// <summary>
    /// Gets the parameters in method order (<c>In</c>, <c>ref</c> and <c>out</c>): the parts of the request and reply of an
    /// operation without message contracts (<see cref="SoapSerializer.SerializeRequest(SoapOperation, object[], SoapSerializerOptions?)"/>).
    /// </summary>
    public IReadOnlyList<SoapParameter> Parameters { get; }

    /// <summary>Gets the reply's return value part (<c>{Name}Result</c>, or <c>[return: MessageParameter(Name = ...)]</c>), or null.</summary>
    public SoapParameter? ReturnParameter { get; }

    /// <summary>Gets the options whose contracts serialize the operation's values by default (a generated context's), or null.</summary>
    public XmlSerializerOptions? SerializerOptions { get; }

    /// <summary>The layouts of the request and reply bodies for the last content options used.</summary>
    private SoapOperationBodies? _bodies;

    /// <summary>The request (or reply) body of an operation without a message contract on that side.</summary>
    internal SoapOperationBody GetBody(bool reply, XmlSerializerOptions contentOptions)
    {
        SoapOperationBodies? bodies = _bodies;
        if (bodies is null || !ReferenceEquals(bodies.Options, contentOptions))
        {
            _bodies = bodies = new SoapOperationBodies(contentOptions);
        }

        return reply
            ? bodies.Reply ??= SoapOperationBody.Create(this, reply: true, contentOptions)
            : bodies.Request ??= SoapOperationBody.Create(this, reply: false, contentOptions);
    }

    private sealed class SoapOperationBodies(XmlSerializerOptions options)
    {
        public XmlSerializerOptions Options { get; } = options;

        public SoapOperationBody? Request;

        public SoapOperationBody? Reply;
    }

    /// <summary>Gets the request message contract type (the operation's single parameter, when it is a message contract), or null.</summary>
    public Type? RequestType { get; }

    /// <summary>Gets the reply message contract type (the return type, when it is a message contract), or null.</summary>
    public Type? ResponseType { get; }

    /// <summary>Gets the binding style (<c>XmlSerializerFormatAttribute.Style</c>).</summary>
    public SoapOperationStyle Style { get; }

    /// <summary>Gets whether the operation or its contract is marked <c>XmlSerializerFormatAttribute</c> (XmlNext.Text.Xml always uses XmlSerializer's rules).</summary>
    public bool IsXmlSerializerFormat { get; }

    /// <summary>Gets the faults the operation declares (<c>FaultContractAttribute</c>), with WCF's default actions and names.</summary>
    public IReadOnlyList<SoapFaultContract> Faults { get; }

    /// <summary>Gets the declared fault whose detail is of <paramref name="detailType"/>, or null.</summary>
    public SoapFaultContract? FindFault(Type detailType)
    {
        ArgumentNullException.ThrowIfNull(detailType);
        foreach (SoapFaultContract fault in Faults)
        {
            if (fault.DetailType == detailType)
            {
                return fault;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public override string ToString() => Name;

    // WCF's NamingHelper.GetMessageAction: "urn:" for a contract without a namespace.
    private static string DefaultAction(string ns, string contract, string operation) =>
        (ns.Length == 0 ? "urn:" : ns.EndsWith("/", StringComparison.Ordinal) ? ns : ns + "/") + contract + "/" + operation;

    internal static string TrimSuffix(string name, string suffix) =>
        name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal) ? name.Substring(0, name.Length - suffix.Length) : name;

    internal static string TrimPrefix(string name, string prefix) =>
        name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.Ordinal) ? name.Substring(prefix.Length) : name;
}

/// <summary>
/// A fault an operation declares (WCF's <c>FaultContractAttribute</c>): the detail type, the action of the fault message and
/// the name and namespace of the detail element.
/// </summary>
/// <remarks>
/// Replies read with <see cref="SoapSerializer"/> throw <see cref="SoapFaultException{TDetail}"/> for a declared fault when
/// the description is a <see cref="SoapFaultContract{TDetail}"/>, which source-generated contexts and
/// <see cref="SoapServiceContract.FromType(Type)"/> create.
/// </remarks>
public class SoapFaultContract
{
    /// <summary>Creates a fault description; the values not given take WCF's defaults when the operation is created.</summary>
    /// <param name="detailType">The type of the fault detail.</param>
    /// <param name="action">The action of the fault message (default: the operation's action, then the name).</param>
    /// <param name="name">The name of the fault (default: the detail type's name followed by <c>Fault</c>).</param>
    /// <param name="namespace">The namespace of the fault (default: the contract's namespace).</param>
    public SoapFaultContract(Type detailType, string? action = null, string? name = null, string? @namespace = null)
    {
        ArgumentNullException.ThrowIfNull(detailType);

        DetailType = detailType;
        Action = action;
        Name = name ?? TypeName(detailType) + "Fault";
        Namespace = @namespace;
    }

    /// <summary>Gets the type of the fault detail.</summary>
    public Type DetailType { get; }

    /// <summary>
    /// Gets the action of the fault message (<c>FaultContractAttribute.Action</c>; WCF's default: <c>{operation action}{Name}</c>).
    /// Null only on a description not given to an operation yet; <see cref="SoapOperation.Faults"/> always has it.
    /// </summary>
    public string? Action { get; }

    /// <summary>Gets the fault's name (<c>FaultContractAttribute.Name</c>; default: the detail type's name followed by <c>Fault</c>).</summary>
    public string Name { get; }

    /// <summary>
    /// Gets the fault's namespace (<c>FaultContractAttribute.Namespace</c>; default: the contract's namespace).
    /// Null only on a description not given to an operation yet; <see cref="SoapOperation.Faults"/> always has it.
    /// </summary>
    public string? Namespace { get; }

    /// <inheritdoc />
    public override string ToString() => Name;

    /// <summary>The description with WCF's defaults (TypeLoader.CreateFaultDescription) for the values not given.</summary>
    internal virtual SoapFaultContract Resolve(string operationDefaultAction, string contractNamespace)
    {
        return new SoapFaultContract(DetailType, Action ?? operationDefaultAction + Name, Name, Namespace ?? contractNamespace);
    }

    /// <summary>The typed exception for <paramref name="fault"/> when its detail is this fault's, or null.</summary>
    internal virtual SoapFaultException? TryCreateException(SoapFaultException fault, XmlSerializerOptions contentOptions) => null;

    /// <summary>Creates a <see cref="SoapFaultContract{TDetail}"/> for a detail type known at run time.</summary>
    [RequiresUnreferencedCode("The fault description is created for a detail type found through reflection.")]
    [RequiresDynamicCode("The fault description is a generic type created at run time.")]
    internal static SoapFaultContract Create(Type detailType, string? action, string? name, string? @namespace) =>
        (SoapFaultContract)Activator.CreateInstance(typeof(SoapFaultContract<>).MakeGenericType(detailType), action, name, @namespace)!;

    // WCF's NamingHelper.TypeName: a generic type is its name, "Of" and "_" before each argument's name
    // (LimitFault<string>: LimitFaultOf_String), as WCF's differential test confirmed.
    private static string TypeName(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.Name;
        }

        string name = type.Name;
        int tick = name.IndexOf('`');
        var text = new System.Text.StringBuilder(tick > 0 ? name.Substring(0, tick) : name).Append("Of");
        foreach (Type argument in type.GetGenericArguments())
        {
            text.Append('_').Append(TypeName(argument));
        }

        return text.ToString();
    }
}

/// <summary>
/// A declared fault whose detail is <typeparamref name="TDetail"/>: replies with that detail throw
/// <see cref="SoapFaultException{TDetail}"/> (WCF's <c>FaultException&lt;TDetail&gt;</c>).
/// </summary>
/// <typeparam name="TDetail">The type of the fault detail.</typeparam>
public sealed class SoapFaultContract<TDetail> : SoapFaultContract
{
    /// <summary>Creates a fault description; the values not given take WCF's defaults when the operation is created.</summary>
    /// <param name="action">The action of the fault message (default: the operation's action, then the name).</param>
    /// <param name="name">The name of the fault (default: the detail type's name followed by <c>Fault</c>).</param>
    /// <param name="namespace">The namespace of the fault (default: the contract's namespace).</param>
    public SoapFaultContract(string? action = null, string? name = null, string? @namespace = null)
        : base(typeof(TDetail), action, name, @namespace)
    {
    }

    internal override SoapFaultContract Resolve(string operationDefaultAction, string contractNamespace) =>
        new SoapFaultContract<TDetail>(Action ?? operationDefaultAction + Name, Name, Namespace ?? contractNamespace);

    internal override SoapFaultException? TryCreateException(SoapFaultException fault, XmlSerializerOptions contentOptions)
    {
        if (fault.Fault.Details.Count == 0)
        {
            return null;
        }

        // Any failure (no contract for the detail type, a detail that does not deserialize) reports the plain fault: the
        // service's fault matters more than why its detail could not be typed.
        try
        {
            return contentOptions.TryGetTypeInfoInternal(typeof(TDetail)) is XmlTypeInfo<TDetail> typeInfo &&
                fault.Fault.TryGetDetail(typeInfo, out TDetail? detail) && detail is not null
                ? new SoapFaultException<TDetail>(fault.Fault, fault.Version, detail)
                : null;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException || XmlSerializer.IsWrappable(ex))
        {
            return null;
        }
    }
}

/// <summary>How a parameter takes part in an operation's messages.</summary>
public enum SoapParameterDirection
{
    /// <summary>A part of the request only.</summary>
    In,

    /// <summary>A part of the reply only (an <c>out</c> parameter, or the return value).</summary>
    Out,

    /// <summary>A part of the request and of the reply (a <c>ref</c> parameter).</summary>
    InOut,
}

/// <summary>
/// A parameter (or the return value) of a <see cref="SoapOperation"/> whose messages are made of its parameters: an element
/// of the request or reply wrapper, as WCF's XmlSerializer format writes it.
/// </summary>
public sealed class SoapParameter
{
    /// <summary>Creates a parameter description (used by generated code).</summary>
    /// <param name="name">The element name (<c>MessageParameterAttribute.Name</c>, default: the parameter name).</param>
    /// <param name="type">The value's type (the element type of a <c>ref</c> or <c>out</c> parameter).</param>
    /// <param name="direction">Whether it is part of the request, the reply, or both.</param>
    /// <remarks>
    /// As in WCF's XmlSerializer format, System.Xml.Serialization attributes on parameters and return values are not used:
    /// the element is named after the parameter and written with XmlSerializer's rules for its type.
    /// </remarks>
    public SoapParameter(string name, Type type, SoapParameterDirection direction = SoapParameterDirection.In)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(type);

        Name = name;
        Type = type;
        Direction = direction;
    }

    /// <summary>Gets the element name (unless an attribute renames the element).</summary>
    public string Name { get; }

    /// <summary>Gets the value's type.</summary>
    public Type Type { get; }

    /// <summary>Gets whether the parameter is part of the request, the reply, or both.</summary>
    public SoapParameterDirection Direction { get; }

    internal bool IsInRequest => Direction != SoapParameterDirection.Out;

    internal bool IsInReply => Direction != SoapParameterDirection.In;

    /// <inheritdoc />
    public override string ToString() => Name;
}
