using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using XmlNext.Text.Xml.Schema;
using XmlNext.Text.Xml.Serialization.Metadata;
using DomDocument = System.Xml.XmlDocument;
using DomElement = System.Xml.XmlElement;
using XmlQualifiedName = System.Xml.XmlQualifiedName;
using XmlSchema = System.Xml.Schema.XmlSchema;
using XmlSchemaSet = System.Xml.Schema.XmlSchemaSet;

namespace XmlNext.Text.Xml.Soap;

/// <summary>The settings of a WSDL description (<see cref="SoapWsdlExporter.GetWsdl"/>).</summary>
public sealed class SoapWsdlExportOptions
{
    /// <summary>
    /// Gets or sets the address of the service (each port's <c>soap:address</c>). Null leaves out the <c>wsdl:service</c>
    /// element: the description has the port type and its bindings only.
    /// </summary>
    public string? Address { get; set; }

    /// <summary>Gets or sets the name of the <c>wsdl:service</c> element (default: the contract's name without its <c>I</c> prefix, followed by <c>Service</c>).</summary>
    public string? ServiceName { get; set; }

    /// <summary>
    /// Gets or sets the SOAP options whose content options describe the messages (as <see cref="SoapSerializer.GetContentOptions"/>
    /// gives them for each operation). Null uses <see cref="SoapSerializerOptions.Default"/>.
    /// </summary>
    public SoapSerializerOptions? SerializerOptions { get; set; }

    /// <summary>Gets or sets the SOAP versions a binding is described for (default: SOAP 1.1 and SOAP 1.2).</summary>
    public IList<SoapVersion> Versions { get; set; } = new List<SoapVersion> { SoapVersion.Soap11, SoapVersion.Soap12 };

    /// <summary>Gets or sets whether the bindings say the service uses WS-Addressing (<c>wsaw:UsingAddressing</c>).</summary>
    public bool UsingAddressing { get; set; }
}

/// <summary>
/// Describes a service contract as WSDL 1.1 (the description WCF publishes at <c>?wsdl</c>, in a single document): its
/// messages' schemas, from <see cref="XmlSchemaExporter"/>, its port type, a SOAP binding per version and the service.
/// </summary>
/// <remarks>
/// <para>Every operation is described as document/literal: an operation made of parameters by its wrapper elements
/// (<c>{Name}</c> and <c>{Name}Response</c>, whose children are the parameters: unqualified for the RPC style, which is the
/// same on the wire); a message contract by its header blocks (<c>soap:header</c>) and its body: its wrapper element, its
/// parts' elements when it is not wrapped, or the root element of its body member. A declared fault's message is the root
/// element of its detail type. Actions are the operations' (<c>soapAction</c> and <c>wsam:Action</c>); a catch-all action
/// (<c>*</c>) is not described.</para>
/// <para>The WS-Addressing header member of a message contract is not described as header blocks (see
/// <see cref="SoapWsdlExportOptions.UsingAddressing"/>). An operation's types are described with that operation's content
/// options; a type used by operations with different options is described with the first.</para>
/// </remarks>
public static class SoapWsdlExporter
{
    internal const string SchemaWriterMessage = "The schemas are written by System.Xml's XmlSchema.Write, which uses XmlSerializer: in trimmed and Native AOT applications, check that the description is complete.";

    private const string WsdlNamespace = "http://schemas.xmlsoap.org/wsdl/";
    private const string Soap11Namespace = "http://schemas.xmlsoap.org/wsdl/soap/";
    private const string Soap12Namespace = "http://schemas.xmlsoap.org/wsdl/soap12/";
    private const string WsamNamespace = "http://www.w3.org/2007/05/addressing/metadata";
    private const string WsawNamespace = "http://www.w3.org/2006/05/addressing/wsdl";
    private const string HttpTransport = "http://schemas.xmlsoap.org/soap/http";
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    /// <summary>Gets the WSDL description of <paramref name="contract"/>.</summary>
    /// <exception cref="InvalidOperationException">A message cannot be described (for example, two of its elements have the same name).</exception>
    /// <exception cref="System.Xml.Schema.XmlSchemaException">The schemas of the messages are not valid (for example, two types of the same name in a namespace).</exception>
    [RequiresUnreferencedCode(SchemaWriterMessage)]
    [RequiresDynamicCode(SchemaWriterMessage)]
    public static DomDocument GetWsdl(SoapServiceContract contract, SoapWsdlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(contract);

        options ??= new SoapWsdlExportOptions();
        return new Writer(contract, options).Write();
    }

    /// <summary>Writes the WSDL description of <paramref name="contract"/> to <paramref name="stream"/> (UTF-8).</summary>
    [RequiresUnreferencedCode(SchemaWriterMessage)]
    [RequiresDynamicCode(SchemaWriterMessage)]
    public static void WriteWsdl(Stream stream, SoapServiceContract contract, SoapWsdlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        DomDocument document = GetWsdl(contract, options);
        var settings = new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true };
        using var writer = System.Xml.XmlWriter.Create(stream, settings);
        document.Save(writer);
    }

    /// <summary>A WSDL message: its parts (name and element) and which of them are header blocks.</summary>
    private sealed class Message(string name)
    {
        public string Name { get; } = name;

        public List<(string Name, XmlQualifiedName Element)> Parts { get; } = [];

        public List<string> Headers { get; } = [];

        public string AddPart(string name, XmlQualifiedName element)
        {
            string baseName = name.Length == 0 ? "part" : name;
            string unique = baseName;
            for (int i = 1; Parts.Exists(p => p.Name == unique); i++)
            {
                unique = baseName + i.ToString(CultureInfo.InvariantCulture);
            }

            Parts.Add((unique, element));
            return unique;
        }
    }

    private sealed class Fault(SoapFaultContract contract, Message message)
    {
        public SoapFaultContract Contract { get; } = contract;

        public Message Message { get; } = message;
    }

    private sealed class Operation(SoapOperation description, Message input, Message? output, List<Fault> faults)
    {
        public SoapOperation Description { get; } = description;

        public Message Input { get; } = input;

        public Message? Output { get; } = output;

        public List<Fault> Faults { get; } = faults;
    }

    [RequiresUnreferencedCode(SchemaWriterMessage)]
    [RequiresDynamicCode(SchemaWriterMessage)]
    private sealed class Writer(SoapServiceContract contract, SoapWsdlExportOptions options)
    {
        private readonly XmlSchemaExporter.Exporter _schemas = new();
        private readonly Dictionary<string, string> _prefixes = new(StringComparer.Ordinal);
        private DomDocument _document = null!;

        /// <summary>The namespace of the description (the contract's, else WCF's default).</summary>
        private string TargetNamespace => contract.Namespace.Length > 0 ? contract.Namespace : "http://tempuri.org/";

        public DomDocument Write()
        {
            SoapSerializerOptions soap = options.SerializerOptions ?? SoapSerializerOptions.Default;
            var operations = new List<Operation>();
            var messageNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (SoapOperation operation in contract.Operations)
            {
                XmlSerializerOptions content = SoapSerializer.GetContentOptions(operation, soap);
                _schemas.UseOptions(content);
                string prefix = contract.Name + "_" + operation.Name;
                Message input = Describe(UniqueName(prefix + "_InputMessage", messageNames), operation, reply: false, content);
                Message? output = operation.IsOneWay ? null : Describe(UniqueName(prefix + "_OutputMessage", messageNames), operation, reply: true, content);
                var faults = new List<Fault>();
                foreach (SoapFaultContract fault in operation.Faults)
                {
                    var message = new Message(UniqueName(prefix + "_" + fault.Name + "_FaultMessage", messageNames));
                    message.AddPart("detail", _schemas.ExportRoot(content.GetTypeInfo(fault.DetailType)));
                    faults.Add(new Fault(fault, message));
                }

                operations.Add(new Operation(operation, input, output, faults));
            }

            XmlSchemaSet schemas = _schemas.Complete();

            _document = new DomDocument();
            DomElement definitions = _document.CreateElement("wsdl", "definitions", WsdlNamespace);
            _document.AppendChild(definitions);
            definitions.SetAttribute("name", ServiceName());
            definitions.SetAttribute("targetNamespace", TargetNamespace);
            Declare(definitions, "wsdl", WsdlNamespace);
            Declare(definitions, "tns", TargetNamespace);
            Declare(definitions, "wsam", WsamNamespace);
            if (options.UsingAddressing)
            {
                Declare(definitions, "wsaw", WsawNamespace);
            }

            foreach (SoapVersion version in Versions())
            {
                Declare(definitions, version == SoapVersion.Soap12 ? "soap12" : "soap", SoapNamespace(version));
            }

            _prefixes[TargetNamespace] = "tns";
            int count = 0;
            foreach (Operation operation in operations)
            {
                foreach (Message message in Messages(operation))
                {
                    foreach ((_, XmlQualifiedName element) in message.Parts)
                    {
                        if (element.Namespace.Length > 0 && !_prefixes.ContainsKey(element.Namespace))
                        {
                            string prefix = "q" + (++count).ToString(CultureInfo.InvariantCulture);
                            _prefixes.Add(element.Namespace, prefix);
                            Declare(definitions, prefix, element.Namespace);
                        }
                    }
                }
            }

            WriteTypes(definitions, schemas);
            foreach (Operation operation in operations)
            {
                foreach (Message message in Messages(operation))
                {
                    WriteMessage(definitions, message);
                }
            }

            WritePortType(definitions, operations);
            var bindings = new List<(string Name, SoapVersion Version)>();
            foreach (SoapVersion version in Versions())
            {
                string name = contract.Name + (version == SoapVersion.Soap12 ? "Soap12" : "Soap");
                bindings.Add((name, version));
                WriteBinding(definitions, name, version, operations);
            }

            if (options.Address is { } address)
            {
                DomElement service = Wsdl(definitions, "service");
                service.SetAttribute("name", ServiceName());
                foreach ((string name, SoapVersion version) in bindings)
                {
                    DomElement port = Wsdl(service, "port");
                    port.SetAttribute("name", name);
                    port.SetAttribute("binding", "tns:" + name);
                    Soap(port, version, "address").SetAttribute("location", address);
                }
            }

            return _document;
        }

        // ------------------------------------------------------------------ messages

        /// <summary>The request (or reply) message of <paramref name="operation"/>, with the elements it is made of added to the schemas.</summary>
        private Message Describe(string name, SoapOperation operation, bool reply, XmlSerializerOptions content)
        {
            var message = new Message(name);
            Type? messageType = reply ? operation.ResponseType : operation.RequestType;
            if (messageType is null)
            {
                SoapOperationBody body = operation.GetBody(reply, content);
                var members = new List<(XmlPropertyInfo, string)>();
                foreach (SoapOperationPart part in body.Parts)
                {
                    members.Add((part.Mapping.Property, part.Mapping.DefaultNamespace));
                }

                message.AddPart("parameters", _schemas.AddWrapperElement(body.WrapperName, body.WrapperNamespace, members));
                return message;
            }

            SoapMessageContract layout = SoapMessageContract.Get(content.GetTypeInfo(messageType));
            foreach (SoapMessageMember header in layout.Headers)
            {
                if (header.IsAddressing)
                {
                    continue; // the WS-Addressing headers: UsingAddressing
                }

                foreach (XmlQualifiedName element in MemberElements(header))
                {
                    message.Headers.Add(message.AddPart(element.Name, element));
                }
            }

            if (layout.Parts is { } parts)
            {
                if (layout.WrapperName is { } wrapperName)
                {
                    var members = new List<(XmlPropertyInfo, string)>();
                    var raw = new List<(string, string)>();
                    foreach (SoapMessageMember part in parts)
                    {
                        if (part.ElementMapping is { } mapping)
                        {
                            members.Add((mapping.Property, mapping.DefaultNamespace));
                        }
                        else
                        {
                            raw.Add((part.LocalName, part.Namespace));
                        }
                    }

                    if (raw.Count > 0 && members.Count > 0 && !InOrder(parts))
                    {
                        throw new InvalidOperationException(
                            $"The message contract '{messageType}' has XmlElementNode parts between other parts: its wrapper element cannot be described in order.");
                    }

                    message.AddPart("parameters", _schemas.AddWrapperElement(wrapperName, layout.WrapperNamespace ?? string.Empty, members, raw));
                }
                else
                {
                    foreach (SoapMessageMember part in parts)
                    {
                        foreach (XmlQualifiedName element in MemberElements(part))
                        {
                            message.AddPart(element.Name, element);
                        }
                    }
                }
            }
            else if (layout.Body is { } bodyMember)
            {
                foreach (XmlQualifiedName element in MemberElements(bodyMember))
                {
                    message.AddPart(element.Name, element);
                }
            }

            return message;
        }

        /// <summary>Whether the XML parts of a wrapped message all come after its other parts (the order they are described in).</summary>
        private static bool InOrder(SoapMessageMember[] parts)
        {
            bool raw = false;
            foreach (SoapMessageMember part in parts)
            {
                if (part.ElementMapping is null)
                {
                    raw = true;
                }
                else if (raw)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The global elements of a header or body member of a message contract.</summary>
        private List<XmlQualifiedName> MemberElements(SoapMessageMember member)
        {
            if (member.ElementMapping is { } mapping)
            {
                return _schemas.AddMemberElements(mapping.Property, mapping.DefaultNamespace);
            }

            if (member.IsRaw)
            {
                return [_schemas.AddElement(member.LocalName, member.Namespace, typeof(object))];
            }

            return member.HasNameOverride
                ? [_schemas.AddElement(member.LocalName, member.Namespace, member.ItemType)]
                : [_schemas.ExportRoot(member.ContentType)];
        }

        private static IEnumerable<Message> Messages(Operation operation)
        {
            yield return operation.Input;
            if (operation.Output is { } output)
            {
                yield return output;
            }

            foreach (Fault fault in operation.Faults)
            {
                yield return fault.Message;
            }
        }

        // ------------------------------------------------------------------ WSDL

        private void WriteTypes(DomElement definitions, XmlSchemaSet schemas)
        {
            DomElement types = Wsdl(definitions, "types");
            foreach (XmlSchema schema in schemas.Schemas())
            {
                var text = new StringWriter(CultureInfo.InvariantCulture);
                schema.Write(text);
                var parsed = new DomDocument();
                parsed.LoadXml(text.ToString());
                types.AppendChild(_document.ImportNode(parsed.DocumentElement!, deep: true));
            }
        }

        private void WriteMessage(DomElement definitions, Message message)
        {
            DomElement element = Wsdl(definitions, "message");
            element.SetAttribute("name", message.Name);
            foreach ((string name, XmlQualifiedName part) in message.Parts)
            {
                DomElement partElement = Wsdl(element, "part");
                partElement.SetAttribute("name", name);
                partElement.SetAttribute("element", QName(part));
            }
        }

        private void WritePortType(DomElement definitions, List<Operation> operations)
        {
            DomElement portType = Wsdl(definitions, "portType");
            portType.SetAttribute("name", contract.Name);
            foreach (Operation operation in operations)
            {
                SoapOperation description = operation.Description;
                DomElement element = Wsdl(portType, "operation");
                element.SetAttribute("name", description.Name);
                DomElement input = Wsdl(element, "input");
                SetAction(input, description.Action);
                input.SetAttribute("message", "tns:" + operation.Input.Name);
                if (operation.Output is { } output)
                {
                    DomElement outputElement = Wsdl(element, "output");
                    SetAction(outputElement, description.ReplyAction);
                    outputElement.SetAttribute("message", "tns:" + output.Name);
                }

                foreach (Fault fault in operation.Faults)
                {
                    DomElement faultElement = Wsdl(element, "fault");
                    SetAction(faultElement, fault.Contract.Action);
                    faultElement.SetAttribute("name", fault.Contract.Name);
                    faultElement.SetAttribute("message", "tns:" + fault.Message.Name);
                }
            }
        }

        private void WriteBinding(DomElement definitions, string name, SoapVersion version, List<Operation> operations)
        {
            DomElement binding = Wsdl(definitions, "binding");
            binding.SetAttribute("name", name);
            binding.SetAttribute("type", "tns:" + contract.Name);
            DomElement soapBinding = Soap(binding, version, "binding");
            soapBinding.SetAttribute("transport", HttpTransport);
            soapBinding.SetAttribute("style", "document");
            if (options.UsingAddressing)
            {
                binding.AppendChild(_document.CreateElement("wsaw", "UsingAddressing", WsawNamespace));
            }

            foreach (Operation operation in operations)
            {
                SoapOperation description = operation.Description;
                DomElement element = Wsdl(binding, "operation");
                element.SetAttribute("name", description.Name);
                DomElement soapOperation = Soap(element, version, "operation");
                soapOperation.SetAttribute("soapAction", description.Action == "*" ? string.Empty : description.Action);
                soapOperation.SetAttribute("style", "document");
                WriteBindingMessage(Wsdl(element, "input"), version, operation.Input);
                if (operation.Output is { } output)
                {
                    WriteBindingMessage(Wsdl(element, "output"), version, output);
                }

                foreach (Fault fault in operation.Faults)
                {
                    DomElement faultElement = Wsdl(element, "fault");
                    faultElement.SetAttribute("name", fault.Contract.Name);
                    DomElement soapFault = Soap(faultElement, version, "fault");
                    soapFault.SetAttribute("name", fault.Contract.Name);
                    soapFault.SetAttribute("use", "literal");
                }
            }
        }

        private void WriteBindingMessage(DomElement element, SoapVersion version, Message message)
        {
            foreach (string header in message.Headers)
            {
                DomElement soapHeader = Soap(element, version, "header");
                soapHeader.SetAttribute("message", "tns:" + message.Name);
                soapHeader.SetAttribute("part", header);
                soapHeader.SetAttribute("use", "literal");
            }

            DomElement body = Soap(element, version, "body");
            if (message.Headers.Count > 0)
            {
                var parts = new List<string>();
                foreach ((string name, _) in message.Parts)
                {
                    if (!message.Headers.Contains(name))
                    {
                        parts.Add(name);
                    }
                }

                body.SetAttribute("parts", string.Join(" ", parts));
            }

            body.SetAttribute("use", "literal");
        }

        // ------------------------------------------------------------------ helpers

        private IEnumerable<SoapVersion> Versions()
        {
            var seen = new HashSet<SoapVersion>();
            foreach (SoapVersion version in options.Versions ?? [])
            {
                if (seen.Add(version))
                {
                    yield return version;
                }
            }
        }

        private string ServiceName()
        {
            if (options.ServiceName is { Length: > 0 } name)
            {
                return name;
            }

            string contractName = contract.Name;
            if (contractName.Length > 1 && contractName[0] == 'I' && char.IsUpper(contractName[1]))
            {
                contractName = contractName.Substring(1);
            }

            return contractName + "Service";
        }

        private static string UniqueName(string name, HashSet<string> names)
        {
            string unique = name;
            for (int i = 1; !names.Add(unique); i++)
            {
                unique = name + i.ToString(CultureInfo.InvariantCulture);
            }

            return unique;
        }

        private string QName(XmlQualifiedName name) =>
            name.Namespace.Length == 0 ? name.Name : _prefixes[name.Namespace] + ":" + name.Name;

        private void SetAction(DomElement element, string? action)
        {
            if (action is { Length: > 0 } && action != "*")
            {
                System.Xml.XmlAttribute attribute = _document.CreateAttribute("wsam", "Action", WsamNamespace);
                attribute.Value = action;
                element.SetAttributeNode(attribute);
            }
        }

        private static string SoapNamespace(SoapVersion version) => version == SoapVersion.Soap12 ? Soap12Namespace : Soap11Namespace;

        private DomElement Wsdl(DomElement parent, string localName) =>
            (DomElement)parent.AppendChild(_document.CreateElement("wsdl", localName, WsdlNamespace))!;

        private DomElement Soap(DomElement parent, SoapVersion version, string localName) =>
            (DomElement)parent.AppendChild(_document.CreateElement(version == SoapVersion.Soap12 ? "soap12" : "soap", localName, SoapNamespace(version)))!;

        private void Declare(DomElement element, string prefix, string ns)
        {
            System.Xml.XmlAttribute attribute = _document.CreateAttribute("xmlns", prefix, XmlnsNamespace);
            attribute.Value = ns;
            element.SetAttributeNode(attribute);
        }
    }
}
