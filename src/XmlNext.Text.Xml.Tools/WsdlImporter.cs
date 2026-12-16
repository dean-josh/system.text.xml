using System.Xml;
using System.Xml.Schema;

namespace XmlNext.Text.Xml.Tools;

/// <summary>
/// Reads WSDL 1.1 documents: their schemas (inline in <c>wsdl:types</c>, imported or included) go into the schema set, and
/// their port types become service contracts with XmlNext.Text.Xml.Soap's attributes, one message contract per message.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Actions, styles and SOAP headers come from the SOAP 1.1 binding of the port type (else its SOAP 1.2 binding);
/// reply and fault actions from WS-Addressing's <c>Action</c> attributes on the port type.</item>
/// <item>Document style: each body part is its element (an unwrapped message contract, <c>[SoapBody(Name, Namespace)]</c>
/// with the element's class), so wrapped and bare messages are both written exactly as the schema says. RPC style: the
/// parts are wrapped in an element named after the operation (<c>Response</c> added for the reply), in the binding's
/// namespace.</item>
/// <item>Each operation is a synchronous and a task-based method (one operation, as in WCF). Services become constants
/// with their ports' addresses.</item>
/// </list>
/// </remarks>
internal sealed class WsdlImporter
{
    private const string WsdlNamespace = "http://schemas.xmlsoap.org/wsdl/";
    private const string Soap11Namespace = "http://schemas.xmlsoap.org/wsdl/soap/";
    private const string Soap12Namespace = "http://schemas.xmlsoap.org/wsdl/soap12/";
    private static readonly string[] s_actionNamespaces =
    [
        "http://www.w3.org/2007/05/addressing/metadata", // wsam
        "http://www.w3.org/2006/05/addressing/wsdl",     // wsaw
        "http://www.w3.org/2005/08/addressing",
    ];

    private readonly XmlSchemaSet _set;
    private readonly List<string> _warnings;
    private readonly List<XmlDocument> _documents = [];
    private readonly HashSet<string> _loaded = new(StringComparer.Ordinal);

    /// <summary>The documents loaded (absolute URIs): the WSDL files and what they import.</summary>
    public IEnumerable<string> LoadedDocuments => _loaded;
    private readonly Dictionary<XmlQualifiedName, XmlElement> _messages = [];
    private readonly List<(XmlQualifiedName Name, XmlElement Element)> _portTypes = [];
    private readonly List<(XmlQualifiedName Name, XmlElement Element)> _bindings = [];
    private readonly List<XmlElement> _services = [];

    /// <summary>WCF's attributes (System.ServiceModel) rather than XmlNext.Text.Xml.Soap's.</summary>
    private bool _wcf;

    /// <summary>The data contract types (<see cref="XmlCodeGeneratorOptions.DataContract"/>), or null for XmlSerializer-style types.</summary>
    private DataContractTypes? _dataContract;

    /// <summary>The wrapper elements of the operations that take parameters (their types are left out at the end).</summary>
    private readonly List<XmlQualifiedName> _wrappers = [];

    /// <summary>
    /// How each port type is reached (for its generated client), by its service contract's <c>namespace|name</c>: the SOAP
    /// version of its binding, WS-Addressing, and the address of a port that uses the binding.
    /// </summary>
    public Dictionary<string, ClientBinding> ClientBindings { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The name of a contract attribute: XmlNext.Text.Xml.Soap's (<c>SoapServiceContract</c>), or WCF's counterpart, whose
    /// properties have the same names.
    /// </summary>
    private string Contract(string native) => !_wcf ? native : native switch
    {
        "SoapHeader" => "MessageHeader",
        "SoapBody" => "MessageBodyMember",
        _ => native.Substring("Soap".Length), // ServiceContract, OperationContract, FaultContract, MessageContract
    };

    public WsdlImporter(XmlSchemaSet set, List<string> warnings)
    {
        _set = set;
        _warnings = warnings;
    }

    /// <summary>Whether the document at <paramref name="uri"/> is a WSDL 1.1 document (rather than a schema).</summary>
    public static bool IsWsdl(string uri)
    {
        using XmlReader reader = XmlReader.Create(uri, ReaderSettings());
        reader.MoveToContent();
        return reader.NamespaceURI == WsdlNamespace && reader.LocalName == "definitions";
    }

    private static XmlReaderSettings ReaderSettings() => new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = new XmlUrlResolver() };

    /// <summary>Loads a WSDL document, the WSDL documents it imports, and their schemas.</summary>
    public void Load(string uri)
    {
        string key = new Uri(uri).AbsoluteUri;
        if (!_loaded.Add(key))
        {
            return;
        }

        var document = new XmlDocument { XmlResolver = null };
        using (XmlReader reader = XmlReader.Create(uri, ReaderSettings()))
        {
            document.Load(reader);
        }

        XmlElement root = document.DocumentElement!;
        if (root.NamespaceURI == XmlSchema.Namespace && root.LocalName == "schema")
        {
            _set.Add(null, key); // a schema imported with wsdl:import
            return;
        }

        if (root.NamespaceURI != WsdlNamespace || root.LocalName != "definitions")
        {
            throw new XmlCodeGenerationException($"{uri}: not a WSDL 1.1 document (wsdl:definitions) or an XML Schema.");
        }

        _documents.Add(document);
        string targetNamespace = root.GetAttribute("targetNamespace");
        foreach (XmlElement child in Children(root))
        {
            if (child.NamespaceURI != WsdlNamespace)
            {
                continue;
            }

            switch (child.LocalName)
            {
                case "import" when child.GetAttribute("location") is { Length: > 0 } location:
                    Load(new Uri(new Uri(key), location).AbsoluteUri);
                    break;
                case "types":
                    foreach (XmlElement schema in Children(child))
                    {
                        if (schema.NamespaceURI == XmlSchema.Namespace && schema.LocalName == "schema")
                        {
                            AddInlineSchema(schema, key);
                        }
                    }

                    break;
                case "message":
                    _messages[new XmlQualifiedName(child.GetAttribute("name"), targetNamespace)] = child;
                    break;
                case "portType":
                    _portTypes.Add((new XmlQualifiedName(child.GetAttribute("name"), targetNamespace), child));
                    break;
                case "binding":
                    _bindings.Add((new XmlQualifiedName(child.GetAttribute("name"), targetNamespace), child));
                    break;
                case "service":
                    _services.Add(child);
                    break;
            }
        }
    }

    /// <summary>
    /// An inline schema is read on its own: the namespace declarations in scope (usually on wsdl:definitions) are copied
    /// onto it, and its base URI is the WSDL's, so relative schema locations resolve.
    /// </summary>
    private void AddInlineSchema(XmlElement schema, string baseUri)
    {
        var copy = new XmlDocument();
        var imported = (XmlElement)copy.ImportNode(schema, deep: true);
        for (XmlNode? ancestor = schema.ParentNode; ancestor is XmlElement element; ancestor = ancestor.ParentNode)
        {
            foreach (XmlAttribute attribute in element.Attributes)
            {
                if (attribute.NamespaceURI == "http://www.w3.org/2000/xmlns/" && !imported.HasAttribute(attribute.Name))
                {
                    XmlAttribute declaration = copy.CreateAttribute(attribute.Prefix, attribute.LocalName, attribute.NamespaceURI);
                    declaration.Value = attribute.Value;
                    imported.Attributes.Append(declaration);
                }
            }
        }

        copy.AppendChild(imported);
        using var reader = XmlReader.Create(new StringReader(copy.OuterXml), ReaderSettings(), baseUri);
        XmlSchema? read = XmlSchema.Read(reader, (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error)
            {
                throw new XmlCodeGenerationException($"{Path.GetFileName(baseUri)}: an inline schema: {e.Message}", e.Exception);
            }

            _warnings.Add($"{Path.GetFileName(baseUri)}: {e.Message}");
        });

        if (read is not null)
        {
            _set.Add(read);
        }
    }

    // ------------------------------------------------------------------ contracts

    /// <summary>Generates the service contracts, message contracts and endpoints (after the schema types were declared).</summary>
    public void Import(IWsdlTypeSource types)
    {
        _wcf = types.Options.Wcf;
        _dataContract = types as DataContractTypes;
        foreach ((XmlQualifiedName name, XmlElement portType) in _portTypes)
        {
            ImportPortType(types, name, portType);
        }

        foreach (XmlElement service in _services)
        {
            ImportService(types, service);
        }

        _dataContract?.RemoveUnusedContracts(_wrappers);
    }

    private void ImportPortType(IWsdlTypeSource types, XmlQualifiedName name, XmlElement portType)
    {
        (XmlElement? binding, string? soapNamespace) = FindBinding(name);
        if (binding is null)
        {
            _warnings.Add($"The port type '{name.Name}' has no SOAP binding; its operations get the default actions and document style.");
        }

        ClientBindings[name.Namespace + "|" + name.Name] = new ClientBinding(
            Soap12: soapNamespace == Soap12Namespace,
            Endpoint: binding is null ? null : AddressOf(binding),
            Addressing: binding is not null && UsesAddressing(binding));
        string defaultStyle = binding is not null && Child(binding, soapNamespace!, "binding")?.GetAttribute("style") is { Length: > 0 } s ? s : "document";
        string interfaceName = name.Name.Length > 1 && name.Name[0] == 'I' && char.IsUpper(name.Name[1]) ? Naming.ToIdentifier(name.Name) : "I" + Naming.ToIdentifier(name.Name);
        var contract = new TypeModel(Naming.Unique(interfaceName, types.TypeNames), isEnum: false)
        {
            IsInterface = true,
            UsesSoap = true,
            Documentation = Documentation(portType),
        };
        contract.Attributes.Add($"{Contract("SoapServiceContract")}(Name = {Naming.Literal(name.Name)}, Namespace = {Naming.Literal(name.Namespace)})");
        if (_dataContract is not null)
        {
            // DataContractSerializer's rules: WCF's default format; XmlNext.Text.Xml.Soap's attributes say it.
            if (!_wcf)
            {
                contract.Attributes.Add("SoapDataContractFormat");
            }
        }
        else if (_wcf)
        {
            contract.Attributes.Add("XmlSerializerFormat(SupportFaults = true)"); // XmlSerializer's rules, as XmlNext.Text.Xml's
        }

        var methodNames = new HashSet<string>(StringComparer.Ordinal);
        var operationNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (XmlElement operation in Children(portType, WsdlNamespace, "operation"))
        {
            string operationName = operation.GetAttribute("name");
            if (!operationNames.Add(operationName))
            {
                _warnings.Add($"The port type '{name.Name}' has more than one operation named '{operationName}' (overloads); only the first is generated.");
                continue;
            }

            XmlElement? bindingOperation = binding is null ? null : Children(binding, WsdlNamespace, "operation").FirstOrDefault(o => o.GetAttribute("name") == operationName);
            XmlElement? soapOperation = bindingOperation is null ? null : Child(bindingOperation, soapNamespace!, "operation");
            string style = soapOperation?.GetAttribute("style") is { Length: > 0 } os ? os : defaultStyle;
            bool rpc = style == "rpc";

            XmlElement? input = Child(operation, WsdlNamespace, "input");
            XmlElement? output = Child(operation, WsdlNamespace, "output");
            if (input is null)
            {
                _warnings.Add($"The operation '{name.Name}.{operationName}' has no input (a notification); it is not generated.");
                continue;
            }

            string method = Naming.Unique(Naming.ToIdentifier(operationName), methodNames);
            methodNames.Add(method + "Async");
            XmlElement? bindingInput = bindingOperation is null ? null : Child(bindingOperation, WsdlNamespace, "input");
            XmlElement? bindingOutput = bindingOperation is null ? null : Child(bindingOperation, WsdlNamespace, "output");

            // Data contracts: WCF's wrapped operations (an element named after the operation, of a sequence of elements) take
            // the wrapper's children as parameters, as dotnet-svcutil writes them.
            if (_dataContract is not null && !rpc &&
                WrappedOperation(_dataContract, input, output, bindingInput, bindingOutput, soapNamespace, operationName, name.Namespace) is { } wrapped)
            {
                AddRpcOperation(types, contract, operation, input, output, soapOperation, operationName, method, wrapped.Request, wrapped.Reply, rpc: false);
                continue;
            }

            // WCF does not allow message contracts with the RPC style: its operations take the parts as parameters.
            List<(string Part, TypeRef Type)>? requestParts = null;
            List<(string Part, TypeRef Type)>? replyParts = null;
            if (rpc && _wcf)
            {
                requestParts = RpcParts(types, input, bindingInput, soapNamespace, operationName, name.Namespace);
                replyParts = output is null ? [] : RpcParts(types, output, bindingOutput, soapNamespace, operationName, name.Namespace);
                if (requestParts is null || replyParts is null)
                {
                    _warnings.Add($"The RPC operation '{name.Name}.{operationName}' has SOAP headers, which WCF's RPC operations cannot have; it is generated with message contracts (XmlNext.Text.Xml.Soap runs it, WCF does not).");
                    requestParts = replyParts = null;
                }
            }

            if (requestParts is not null && replyParts is not null)
            {
                AddRpcOperation(types, contract, operation, input, output, soapOperation, operationName, method, requestParts, replyParts, rpc: true);
                continue;
            }

            string request = ImportMessage(types, input, bindingInput, soapNamespace, operationName, rpc, reply: false);
            string? response = output is null ? null : ImportMessage(types, output, bindingOutput, soapNamespace, operationName, rpc, reply: true);

            List<string> attributes = OperationAttributes(types, operation, input, output, soapOperation, operationName, method, rpc);
            string documentation = Documentation(operation) ?? $"The '{operationName}' operation.";
            var sync = new MethodModel(response ?? "void", method) { Documentation = documentation };
            sync.Attributes.AddRange(attributes);
            sync.Parameters.Add($"{request} request");
            contract.Methods.Add(sync);

            var asynchronous = new MethodModel(response is null ? "Task" : $"Task<{response}>", method + "Async") { Documentation = documentation };
            asynchronous.Attributes.AddRange(attributes.Where(a => !a.StartsWith(Contract("SoapFaultContract"), StringComparison.Ordinal))); // the faults are declared on the synchronous method (as WCF requires)
            asynchronous.Parameters.Add($"{request} request");
            contract.Methods.Add(asynchronous);
        }

        types.AddType(contract);
    }

    /// <summary>The attributes of an operation's methods: the operation contract, the RPC format (WCF), the faults.</summary>
    private List<string> OperationAttributes(IWsdlTypeSource types, XmlElement operation, XmlElement input, XmlElement? output, XmlElement? soapOperation, string operationName, string method, bool rpc)
    {
        var arguments = new List<string>();
        if (method != operationName)
        {
            arguments.Add($"Name = {Naming.Literal(operationName)}");
        }

        string? action = soapOperation is not null && soapOperation.HasAttribute("soapAction") ? soapOperation.GetAttribute("soapAction") : ActionOf(input);
        if (action is not null)
        {
            arguments.Add($"Action = {Naming.Literal(action)}");
        }

        if (output is not null && ActionOf(output) is { } replyAction)
        {
            arguments.Add($"ReplyAction = {Naming.Literal(replyAction)}");
        }

        if (output is null)
        {
            arguments.Add("IsOneWay = true");
        }

        if (rpc && !_wcf)
        {
            arguments.Add("Style = SoapOperationStyle.Rpc");
        }

        string operationAttribute = Contract("SoapOperationContract");
        var attributes = new List<string> { arguments.Count == 0 ? operationAttribute : $"{operationAttribute}({string.Join(", ", arguments)})" };
        if (rpc && _wcf)
        {
            // WCF's style is the format's.
            attributes.Add(_dataContract is not null ? "DataContractFormat(Style = OperationFormatStyle.Rpc)" : "XmlSerializerFormat(Style = OperationFormatStyle.Rpc, SupportFaults = true)");
        }

        foreach (XmlElement fault in Children(operation, WsdlNamespace, "fault"))
        {
            if (FaultContract(types, fault) is { } faultAttribute)
            {
                attributes.Add(faultAttribute);
            }
        }

        return attributes;
    }

    /// <summary>
    /// An operation whose parts are parameters: a WCF RPC operation (<see cref="XmlCodeGeneratorOptions.Wcf"/>), or a wrapped
    /// data contract operation (the wrapper's children). The request's parts are parameters, the reply's first part the
    /// return value and the others <c>out</c> parameters (then without a task-based method), as dotnet-svcutil writes them.
    /// <c>[MessageParameter]</c> gives a part's name where the C# name differs.
    /// </summary>
    private void AddRpcOperation(IWsdlTypeSource types, TypeModel contract, XmlElement operation, XmlElement input, XmlElement? output, XmlElement? soapOperation,
        string operationName, string method, List<(string Part, TypeRef Type)> requestParts, List<(string Part, TypeRef Type)> replyParts, bool rpc)
    {
        List<string> attributes = OperationAttributes(types, operation, input, output, soapOperation, operationName, method, rpc);
        string documentation = Documentation(operation) ?? $"The '{operationName}' operation.";
        var names = new HashSet<string>(StringComparer.Ordinal);
        string messageParameter = Contract("SoapMessageParameter");

        // Data contracts write reference types as nillable: their parameters are nullable.
        string TypeName(TypeRef type) => _dataContract is not null && !type.IsValueType ? type.Name + "?" : type.Name;
        string Parameter((string Part, TypeRef Type) part, string? modifier)
        {
            string name = Naming.Unique(Naming.ToParameterName(part.Part), names);
            string attribute = name.TrimStart('@') == part.Part ? string.Empty : $"[{messageParameter}(Name = {Naming.Literal(part.Part)})] ";
            return $"{attribute}{modifier}{TypeName(part.Type)} {name}";
        }

        var parameters = requestParts.Select(p => Parameter(p, null)).ToList();
        parameters.AddRange(replyParts.Skip(1).Select(p => Parameter(p, "out ")));
        string returnType = replyParts.Count == 0 ? "void" : TypeName(replyParts[0].Type);
        var returnAttributes = new List<string>();
        if (replyParts.Count > 0 && (replyParts[0].Part != method + "Result" || method != operationName))
        {
            returnAttributes.Add($"return: {messageParameter}(Name = {Naming.Literal(replyParts[0].Part)})");
        }

        var sync = new MethodModel(returnType, method) { Documentation = documentation };
        sync.Attributes.AddRange(attributes);
        sync.Attributes.AddRange(returnAttributes);
        sync.Parameters.AddRange(parameters);
        contract.Methods.Add(sync);

        if (replyParts.Count > 1)
        {
            _warnings.Add($"The operation '{operationName}' has several reply parts (out parameters); it has no task-based method.");
            return;
        }

        var asynchronous = new MethodModel(replyParts.Count == 0 ? "Task" : $"Task<{returnType}>", method + "Async") { Documentation = documentation };
        asynchronous.Attributes.AddRange(attributes.Where(a => !a.StartsWith(Contract("SoapFaultContract"), StringComparison.Ordinal)));
        asynchronous.Attributes.AddRange(returnAttributes);
        asynchronous.Parameters.AddRange(parameters);
        contract.Methods.Add(asynchronous);
    }

    /// <summary>
    /// The parameters of a wrapped data contract operation, or null when it is not one (as WCF decides it): the request is
    /// one element part named after the operation in the contract's namespace, the reply one named <c>{operation}Response</c>,
    /// each of an anonymous sequence of single elements (qualified, named types), without headers. The wrappers' types are
    /// then left out.
    /// </summary>
    private (List<(string Part, TypeRef Type)> Request, List<(string Part, TypeRef Type)> Reply)? WrappedOperation(DataContractTypes types, XmlElement input, XmlElement? output,
        XmlElement? bindingInput, XmlElement? bindingOutput, string? soapNamespace, string operationName, string contractNamespace)
    {
        var wrappers = new List<XmlQualifiedName>();
        List<(string Part, TypeRef Type)>? request = WrappedParts(types, input, bindingInput, soapNamespace, operationName, contractNamespace, wrappers);
        List<(string Part, TypeRef Type)>? reply = output is null ? new List<(string, TypeRef)>() : WrappedParts(types, output, bindingOutput, soapNamespace, operationName + "Response", contractNamespace, wrappers);
        if (request is null || reply is null)
        {
            return null;
        }

        _wrappers.AddRange(wrappers);
        return (request, reply);
    }

    private List<(string Part, TypeRef Type)>? WrappedParts(DataContractTypes types, XmlElement portTypeMessage, XmlElement? bindingMessage, string? soapNamespace,
        string wrapperName, string contractNamespace, List<XmlQualifiedName> wrappers)
    {
        if (bindingMessage is not null && soapNamespace is not null && Children(bindingMessage, soapNamespace, "header").Any())
        {
            return null;
        }

        XmlQualifiedName messageName = QName(portTypeMessage, portTypeMessage.GetAttribute("message"));
        if (!_messages.TryGetValue(messageName, out XmlElement? message))
        {
            return null; // reported by the message contract path
        }

        var parts = Children(message, WsdlNamespace, "part").ToList();
        if (parts.Count != 1 || parts[0].GetAttribute("element") is not { Length: > 0 } elementName)
        {
            return null;
        }

        XmlQualifiedName name = QName(parts[0], elementName);
        if (name.Name != wrapperName || name.Namespace != contractNamespace || types.Schemas.GlobalTypes.Contains(name) ||
            types.Schemas.GlobalElements[name] is not XmlSchemaElement element || element.IsNillable || !element.SchemaTypeName.IsEmpty ||
            element.ElementSchemaType is not XmlSchemaComplexType complex || complex.ContentModel is not null ||
            complex.Attributes.Count > 0 || complex.AnyAttribute is not null)
        {
            return null;
        }

        var result = new List<(string, TypeRef)>();
        if (complex.Particle is not null)
        {
            if (complex.Particle is not XmlSchemaSequence sequence || sequence.MinOccurs != 1 || sequence.MaxOccurs != 1)
            {
                return null;
            }

            foreach (XmlSchemaObject item in sequence.Items)
            {
                if (item is not XmlSchemaElement child || !child.RefName.IsEmpty || child.MaxOccurs != 1 ||
                    child.QualifiedName.Namespace != contractNamespace || types.ElementType(child) is not { } type)
                {
                    return null;
                }

                result.Add((child.QualifiedName.Name, type));
            }
        }

        wrappers.Add(name);
        return result;
    }

    /// <summary>The body parts of an RPC message (their names and types), or null when the message has SOAP headers.</summary>
    private List<(string Part, TypeRef Type)>? RpcParts(IWsdlTypeSource types, XmlElement portTypeMessage, XmlElement? bindingMessage, string? soapNamespace, string operationName, string contractNamespace)
    {
        XmlQualifiedName messageName = QName(portTypeMessage, portTypeMessage.GetAttribute("message"));
        if (bindingMessage is not null && soapNamespace is not null && Children(bindingMessage, soapNamespace, "header").Any())
        {
            return null;
        }

        if (!_messages.TryGetValue(messageName, out XmlElement? message))
        {
            throw new XmlCodeGenerationException($"The message '{messageName}' used by the operation '{operationName}' is not defined.");
        }

        XmlElement? body = bindingMessage is null || soapNamespace is null ? null : Child(bindingMessage, soapNamespace, "body");
        string wrapperNamespace = body?.GetAttribute("namespace") ?? string.Empty;
        if (wrapperNamespace != contractNamespace)
        {
            _warnings.Add($"The RPC operation '{operationName}' wraps its parts in the namespace '{wrapperNamespace}', not the port type's ('{contractNamespace}'); WCF uses the service contract's namespace.");
        }

        HashSet<string>? bodyParts = body?.GetAttribute("parts") is { Length: > 0 } listed
            ? new HashSet<string>(listed.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal)
            : null;
        var result = new List<(string, TypeRef)>();
        foreach (XmlElement part in Children(message, WsdlNamespace, "part"))
        {
            string partName = part.GetAttribute("name");
            if (bodyParts is not null && !bodyParts.Contains(partName))
            {
                continue;
            }

            TypeRef? type = part.GetAttribute("element") is { Length: > 0 } element
                ? types.GlobalElementType(QName(part, element), out _)
                : types.GlobalType(QName(part, part.GetAttribute("type")));
            if (type is null)
            {
                throw new XmlCodeGenerationException($"The part '{partName}' of the message '{messageName.Name}' refers to a type or element that is not declared.");
            }

            result.Add((partName, type));
        }

        return result;
    }

    /// <summary>The SOAP 1.1 binding of the port type, else its SOAP 1.2 binding (with the namespace of its extensions).</summary>
    private (XmlElement? Binding, string? SoapNamespace) FindBinding(XmlQualifiedName portType)
    {
        foreach (string soapNamespace in new[] { Soap11Namespace, Soap12Namespace })
        {
            foreach ((_, XmlElement binding) in _bindings)
            {
                if (QName(binding, binding.GetAttribute("type")) == portType && Child(binding, soapNamespace, "binding") is not null)
                {
                    return (binding, soapNamespace);
                }
            }
        }

        return (null, null);
    }

    /// <summary>The message contract of an operation's input or output; returns its class name.</summary>
    private string ImportMessage(IWsdlTypeSource types, XmlElement portTypeMessage, XmlElement? bindingMessage, string? soapNamespace, string operationName, bool rpc, bool reply)
    {
        XmlQualifiedName messageName = QName(portTypeMessage, portTypeMessage.GetAttribute("message"));
        var model = new TypeModel(Naming.Unique(Naming.ToIdentifier(operationName) + (reply ? "ResponseMessage" : "RequestMessage"), types.TypeNames), isEnum: false)
        {
            UsesSoap = true,
            Documentation = $"The {(reply ? "reply" : "request")} message of the '{operationName}' operation ('{messageName.Name}').",
        };
        model.MemberNames.Add(model.Name);

        XmlElement? body = bindingMessage is null || soapNamespace is null ? null : Child(bindingMessage, soapNamespace, "body");
        if (body?.GetAttribute("use") == "encoded")
        {
            _warnings.Add($"The operation '{operationName}' uses SOAP encoding (use=\"encoded\"), which is not supported; its messages are generated as literal.");
        }

        // SOAP headers: parts (of this or another message) written as header blocks.
        var headerParts = new HashSet<string>(StringComparer.Ordinal);
        if (bindingMessage is not null && soapNamespace is not null)
        {
            foreach (XmlElement header in Children(bindingMessage, soapNamespace, "header"))
            {
                XmlQualifiedName headerMessage = QName(header, header.GetAttribute("message"));
                string partName = header.GetAttribute("part");
                if (headerMessage == messageName)
                {
                    headerParts.Add(partName);
                }

                if (Part(headerMessage, partName) is not { } part || part.GetAttribute("element") is not { Length: > 0 } elementName)
                {
                    _warnings.Add($"The header '{partName}' of '{operationName}' is not an element part; it is not generated.");
                    continue;
                }

                XmlQualifiedName element = QName(part, elementName);
                TypeRef type = types.GlobalElementType(element, out _) ?? TypeRef.Object;
                string member = Naming.Unique(Naming.ToIdentifier(element.Name), model.MemberNames);
                var property = new PropertyModel(member, type.Name + "?");
                property.Attributes.Add($"{Contract("SoapHeader")}(Name = {Naming.Literal(element.Name)}, Namespace = {Naming.Literal(element.Namespace)})");
                model.Properties.Add(property);
            }
        }

        if (!_messages.TryGetValue(messageName, out XmlElement? message))
        {
            throw new XmlCodeGenerationException($"The message '{messageName}' used by the operation '{operationName}' is not defined.");
        }

        HashSet<string>? bodyParts = body?.GetAttribute("parts") is { Length: > 0 } listed
            ? new HashSet<string>(listed.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal)
            : null;

        if (rpc)
        {
            string wrapperNamespace = body?.GetAttribute("namespace") ?? string.Empty;
            string wrapper = reply ? operationName + "Response" : operationName;
            model.Attributes.Add($"{Contract("SoapMessageContract")}(WrapperName = {Naming.Literal(wrapper)}, WrapperNamespace = {Naming.Literal(wrapperNamespace)})");
        }
        else
        {
            model.Attributes.Add($"{Contract("SoapMessageContract")}(IsWrapped = false)");
        }

        int order = 0;
        foreach (XmlElement part in Children(message, WsdlNamespace, "part"))
        {
            string partName = part.GetAttribute("name");
            if (headerParts.Contains(partName) || (bodyParts is not null && !bodyParts.Contains(partName)))
            {
                continue;
            }

            TypeRef? type;
            string elementName;
            string elementNamespace;
            if (part.GetAttribute("element") is { Length: > 0 } element)
            {
                XmlQualifiedName qualified = QName(part, element);
                type = types.GlobalElementType(qualified, out _);
                (elementName, elementNamespace) = rpc ? (partName, string.Empty) : (qualified.Name, qualified.Namespace);
                if (rpc)
                {
                    _warnings.Add($"The RPC operation '{operationName}' has an element part ('{partName}'); it is written as an unqualified '{partName}' element.");
                }
            }
            else
            {
                type = types.GlobalType(QName(part, part.GetAttribute("type")));
                (elementName, elementNamespace) = (partName, string.Empty);
            }

            if (type is null)
            {
                throw new XmlCodeGenerationException($"The part '{partName}' of the message '{messageName.Name}' refers to a type or element that is not declared.");
            }

            if (type.DataType is not null)
            {
                _warnings.Add($"The part '{partName}' of '{messageName.Name}' has the XML Schema type '{type.DataType}'; message parts are written with the default format of '{type.Name}'.");
            }

            string member = Naming.Unique(Naming.ToIdentifier(partName.Length > 0 && !rpc ? elementName : partName), model.MemberNames);
            var property = new PropertyModel(member, type.IsValueType ? type.Name : type.Name)
            {
                Initializer = type.IsValueType ? null : type.Name == "string" ? "string.Empty" : "null!",
            };
            property.Attributes.Add($"{Contract("SoapBody")}(Name = {Naming.Literal(elementName)}, Namespace = {Naming.Literal(elementNamespace)}, Order = {order++})");
            model.Properties.Add(property);
        }

        types.AddType(model);
        return model.Name;
    }

    private string? FaultContract(IWsdlTypeSource types, XmlElement fault)
    {
        XmlQualifiedName messageName = QName(fault, fault.GetAttribute("message"));
        if (!_messages.TryGetValue(messageName, out XmlElement? message) ||
            Children(message, WsdlNamespace, "part").FirstOrDefault() is not { } part ||
            part.GetAttribute("element") is not { Length: > 0 } element)
        {
            _warnings.Add($"The fault '{fault.GetAttribute("name")}' has no element part; it is not declared.");
            return null;
        }

        XmlQualifiedName detail = QName(part, element);
        TypeRef? type = types.GlobalElementType(detail, out _);
        if (type is null || type.IsValueType || type.Name is "string" or "object" or "byte[]")
        {
            _warnings.Add($"The detail of the fault '{fault.GetAttribute("name")}' is not a complex type; it is not declared.");
            return null;
        }

        var arguments = new List<string> { $"typeof({type.Name})", $"Name = {Naming.Literal(detail.Name)}", $"Namespace = {Naming.Literal(detail.Namespace)}" };
        if (ActionOf(fault) is { } action)
        {
            arguments.Add($"Action = {Naming.Literal(action)}");
        }

        return $"{Contract("SoapFaultContract")}({string.Join(", ", arguments)})";
    }

    private void ImportService(IWsdlTypeSource types, XmlElement service)
    {
        string serviceName = service.GetAttribute("name");
        var model = new TypeModel(Naming.Unique(Naming.ToIdentifier(serviceName) + "Endpoints", types.TypeNames), isEnum: false)
        {
            IsStatic = true,
            UsesSoap = true,
            Documentation = Documentation(service) ?? $"The endpoint addresses of the '{serviceName}' service.",
        };

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (XmlElement port in Children(service, WsdlNamespace, "port"))
        {
            XmlElement? address = Child(port, Soap11Namespace, "address") ?? Child(port, Soap12Namespace, "address");
            if (address is null)
            {
                continue;
            }

            string version = address.NamespaceURI == Soap11Namespace ? "SOAP 1.1" : "SOAP 1.2";
            XmlQualifiedName binding = QName(port, port.GetAttribute("binding"));
            model.Constants.Add(new ConstantModel(Naming.Unique(Naming.ToIdentifier(port.GetAttribute("name")), names), address.GetAttribute("location"))
            {
                Documentation = $"The {version} endpoint '{port.GetAttribute("name")}' (binding '{binding.Name}').",
            });
        }

        if (model.Constants.Count > 0)
        {
            types.AddType(model);
        }
    }

    /// <summary>The address of the first service port that uses <paramref name="binding"/>, or null.</summary>
    private string? AddressOf(XmlElement binding)
    {
        foreach ((XmlQualifiedName bindingName, XmlElement element) in _bindings)
        {
            if (element != binding)
            {
                continue;
            }

            foreach (XmlElement service in _services)
            {
                foreach (XmlElement port in Children(service, WsdlNamespace, "port"))
                {
                    if (QName(port, port.GetAttribute("binding")) == bindingName &&
                        (Child(port, Soap11Namespace, "address") ?? Child(port, Soap12Namespace, "address")) is { } address &&
                        address.GetAttribute("location") is { Length: > 0 } location)
                    {
                        return location;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a binding uses WS-Addressing: a <c>UsingAddressing</c> or <c>Addressing</c> element in it, or in a policy it
    /// refers to (<c>wsp:PolicyReference URI="#id"</c>, as WCF's <c>WSHttpBinding</c> WSDL has).
    /// </summary>
    private bool UsesAddressing(XmlElement binding)
    {
        static bool HasAddressing(XmlElement element) =>
            element.GetElementsByTagName("*").OfType<XmlElement>().Any(e =>
                (e.LocalName == "UsingAddressing" || e.LocalName == "Addressing") && Array.IndexOf(s_actionNamespaces, e.NamespaceURI) >= 0);

        if (HasAddressing(binding))
        {
            return true;
        }

        foreach (XmlElement reference in binding.GetElementsByTagName("*").OfType<XmlElement>().Where(e => e.LocalName == "PolicyReference"))
        {
            string id = reference.GetAttribute("URI").TrimStart('#');
            if (id.Length == 0)
            {
                continue;
            }

            foreach (XmlDocument document in _documents)
            {
                foreach (XmlElement policy in document.GetElementsByTagName("*").OfType<XmlElement>().Where(e => e.LocalName == "Policy"))
                {
                    bool matches = policy.Attributes.OfType<XmlAttribute>().Any(a => a.LocalName == "Id" && a.Value == id);
                    if (matches && HasAddressing(policy))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // ------------------------------------------------------------------ helpers

    private XmlElement? Part(XmlQualifiedName message, string name) =>
        _messages.TryGetValue(message, out XmlElement? element)
            ? Children(element, WsdlNamespace, "part").FirstOrDefault(p => p.GetAttribute("name") == name)
            : null;

    /// <summary>The WS-Addressing action of a port type's input, output or fault, or null.</summary>
    private static string? ActionOf(XmlElement element)
    {
        foreach (string ns in s_actionNamespaces)
        {
            if (element.GetAttributeNode("Action", ns) is { } attribute)
            {
                return attribute.Value;
            }
        }

        return null;
    }

    private static XmlQualifiedName QName(XmlElement scope, string value)
    {
        int colon = value.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : value.Substring(0, colon);
        string ns = scope.GetNamespaceOfPrefix(prefix);
        if (colon >= 0 && ns.Length == 0)
        {
            throw new XmlCodeGenerationException($"The prefix '{prefix}' of '{value}' is not declared.");
        }

        return new XmlQualifiedName(value.Substring(colon + 1), ns);
    }

    private static IEnumerable<XmlElement> Children(XmlElement parent) => parent.ChildNodes.OfType<XmlElement>();

    private static IEnumerable<XmlElement> Children(XmlElement parent, string ns, string localName) =>
        Children(parent).Where(e => e.NamespaceURI == ns && e.LocalName == localName);

    private static XmlElement? Child(XmlElement parent, string ns, string localName) => Children(parent, ns, localName).FirstOrDefault();

    private static string? Documentation(XmlElement element)
    {
        if (Child(element, WsdlNamespace, "documentation") is not { } documentation)
        {
            return null;
        }

        string text = string.Join(" ", documentation.InnerText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : text;
    }
}

/// <summary>How a service contract's port type is reached: SOAP 1.2 (else 1.1), WS-Addressing 1.0, the address of a port.</summary>
internal sealed record ClientBinding(bool Soap12, string? Endpoint, bool Addressing);

/// <summary>Where the WSDL import gets the .NET types of the schemas, and puts the contracts it makes.</summary>
internal interface IWsdlTypeSource
{
    XmlCodeGeneratorOptions Options { get; }

    /// <summary>The names of the generated types so far (types added must not repeat them).</summary>
    HashSet<string> TypeNames { get; }

    /// <summary>Adds a type made by the WSDL import (message contracts, service contracts, endpoints).</summary>
    void AddType(TypeModel model);

    /// <summary>The .NET type of a global element, or null when it is not declared.</summary>
    TypeRef? GlobalElementType(XmlQualifiedName name, out XmlSchemaElement? element);

    /// <summary>The .NET type of a global or built-in type, or null when it is not declared.</summary>
    TypeRef? GlobalType(XmlQualifiedName name);
}
