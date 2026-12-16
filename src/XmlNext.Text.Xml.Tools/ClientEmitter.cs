using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace XmlNext.Text.Xml.Tools;

/// <summary>
/// Writes a client class for each generated service contract interface (<c>ShopClient : SoapClient, IShop</c>), from the
/// final code: after an update, the contract's methods, parameters and message types have the names the code gives them.
/// </summary>
/// <remarks>
/// Clients are plumbing derived from the contract, so they are always regenerated: <see cref="Strip"/> removes them from
/// code before an update, and <see cref="Emit"/> writes them again. Changes belong in another partial declaration.
/// </remarks>
internal static class ClientEmitter
{
    private const string SoapHttp = "global::XmlNext.Text.Xml.Soap.Http";
    private const string Soap = "global::XmlNext.Text.Xml.Soap";
    private const string Tasks = "global::System.Threading.Tasks";
    private const string Threading = "global::System.Threading";

    /// <summary>
    /// Whether a type is generated plumbing of a service contract: a client (a dotnet-xmlgen class deriving from
    /// <c>SoapClient</c>), a service base (implementing <c>ISoapService</c>) or its <c>Map…</c> extensions.
    /// </summary>
    public static bool IsClient(BaseTypeDeclarationSyntax type) =>
        ModelIdentity.IsGenerated(type) &&
        type is ClassDeclarationSyntax @class &&
        ((@class.BaseList is { } bases && bases.Types.Any(b => ModelIdentity.SimpleName(b.Type) is "SoapClient" or "ISoapService")) ||
         (@class.Modifiers.Any(SyntaxKind.StaticKeyword) && @class.Identifier.Text.EndsWith(ServiceBaseEmitter.ExtensionsSuffix, StringComparison.Ordinal)));

    /// <summary>The code without its generated clients (the text is unchanged when it has none).</summary>
    public static string Strip(string code)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(code).GetCompilationUnitRoot();
        var clients = ModelMerger.TopLevelTypes(root).Where(IsClient).ToList();
        if (clients.Count == 0)
        {
            return code;
        }

        return root.RemoveNodes(clients, SyntaxRemoveOptions.KeepNoTrivia)!.ToFullString().TrimEnd() + EndOfLine(code);
    }

    /// <summary>
    /// Adds <paramref name="clients"/> (from <see cref="Emit"/>) to a file's code: at its end, or before the end of the block
    /// namespace that holds the service contracts.
    /// </summary>
    public static string Insert(string code, string clients)
    {
        if (clients.Length == 0)
        {
            return code;
        }

        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(code).GetCompilationUnitRoot();
        if (ModelMerger.TopLevelTypes(root).OfType<InterfaceDeclarationSyntax>().FirstOrDefault(t => ModelIdentity.ServiceContractKey(t) is not null)?.Parent
            is NamespaceDeclarationSyntax block)
        {
            int at = block.CloseBraceToken.SpanStart;
            int lineStart = code.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
            string eol = EndOfLine(code);
            string indented = string.Join(eol, clients.Split(eol).Select(l => l.Length == 0 ? l : "    " + l));
            return code.Substring(0, lineStart) + indented.TrimStart('\r', '\n').Insert(0, eol) + code.Substring(lineStart);
        }

        return code + clients;
    }

    /// <summary>The line ending of the code (CRLF when it has one, else LF).</summary>
    public static string EndOfLine(string code) => code.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>
    /// The client classes of the generated service contracts in <paramref name="code"/> (one or more files' text; the
    /// code must not contain clients), or an empty string. The contracts' binding details come from the WSDL.
    /// </summary>
    /// <param name="code">The code files.</param>
    /// <param name="bindings">The WSDL's bindings, by service contract.</param>
    /// <param name="options">The generator options.</param>
    /// <param name="warnings">Receives the warnings.</param>
    /// <param name="nullable">Whether the clients are written with nullable annotations (false for a file without <c>#nullable enable</c>).</param>
    public static string Emit(IEnumerable<string> code, IReadOnlyDictionary<string, ClientBinding> bindings, XmlCodeGeneratorOptions options, List<string> warnings, bool nullable = true)
    {
        var types = code.SelectMany(c => ModelMerger.TopLevelTypes(CSharpSyntaxTree.ParseText(c).GetCompilationUnitRoot())).ToList();
        var contracts = types.OfType<InterfaceDeclarationSyntax>()
            .Where(t => ModelIdentity.IsGenerated(t) && ModelIdentity.ServiceContractKey(t) is not null && !IsObsolete(t))
            .ToList();
        if (contracts.Count == 0)
        {
            return string.Empty;
        }

        ClassDeclarationSyntax? context = types.OfType<ClassDeclarationSyntax>().FirstOrDefault(t =>
            t.BaseList?.Types.Any(b => ModelIdentity.SimpleName(b.Type) == "XmlSerializerContext") == true);
        if (context is null)
        {
            if (options.GenerateContext)
            {
                warnings.Add("No client classes or service bases were generated: they need the XmlSerializerContext, which the code no longer has.");
            }

            return string.Empty; // without a context (--no-context) there are no clients
        }

        // Type names taken (not the user's partial declarations of a client, which add to it).
        var names = new HashSet<string>(
            types.Where(t => !(t is ClassDeclarationSyntax c && c.Modifiers.Any(SyntaxKind.PartialKeyword) && !ModelIdentity.IsGenerated(c))).Select(t => t.Identifier.Text),
            StringComparer.Ordinal);
        var writer = new StringBuilder();
        foreach (InterfaceDeclarationSyntax contract in contracts)
        {
            if (ContractProperty(context, contract.Identifier.Text) is not { } property)
            {
                warnings.Add($"No client class or service base for '{contract.Identifier.Text}': the context '{context.Identifier.Text}' does not list it ([XmlSerializable(typeof({contract.Identifier.Text}))]).");
                continue;
            }

            if (options.GenerateClients)
            {
                bindings.TryGetValue(ModelIdentity.ServiceContractKey(contract)!, out ClientBinding? binding);
                writer.Append('\n');
                EmitClient(writer, contract, context.Identifier.Text, property, binding, options, names, nullable, warnings);
            }

            if (options.GenerateServiceBases)
            {
                ServiceBaseEmitter.Emit(writer, contract, context.Identifier.Text, property, options, names, nullable);
            }
        }

        return writer.ToString();
    }

    /// <summary>The context's property for the contract: <c>TypeInfoPropertyName</c>, else the interface's name.</summary>
    private static string? ContractProperty(ClassDeclarationSyntax context, string contract)
    {
        foreach (AttributeSyntax attribute in context.AttributeLists.SelectMany(l => l.Attributes))
        {
            if (ModelIdentity.AttributeName(attribute) != "XmlSerializable" || attribute.ArgumentList is not { } arguments ||
                arguments.Arguments.FirstOrDefault()?.Expression is not TypeOfExpressionSyntax type ||
                ModelIdentity.SimpleName(type.Type) != contract)
            {
                continue;
            }

            string? requested = arguments.Arguments
                .Where(a => a.NameEquals?.Name.Identifier.Text == "TypeInfoPropertyName")
                .Select(a => a.Expression switch
                {
                    LiteralExpressionSyntax literal => literal.Token.ValueText,
                    InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" }, ArgumentList.Arguments: [var name] } =>
                        name.Expression is MemberAccessExpressionSyntax access ? access.Name.Identifier.Text : name.Expression.ToString(),
                    _ => null,
                })
                .FirstOrDefault();
            return requested ?? contract;
        }

        return null;
    }

    internal static bool IsObsolete(MemberDeclarationSyntax member) =>
        member.AttributeLists.SelectMany(l => l.Attributes).Any(a => ModelIdentity.AttributeName(a) == "Obsolete");

    /// <summary>The names a client's own members would hide or clash with.</summary>
    private static readonly HashSet<string> s_reserved = new(StringComparer.Ordinal)
    {
        "Contract", "Options", "HttpClient", "InvokeAsync", "CreateDefaultOptions", "DefaultEndpoint", "DefaultsFor",
        "Equals", "GetHashCode", "GetType", "ToString", "MemberwiseClone",
    };

    private static void EmitClient(StringBuilder w, InterfaceDeclarationSyntax contract, string context, string property, ClientBinding? binding, XmlCodeGeneratorOptions options,
        HashSet<string> names, bool nullable, List<string> warnings)
    {
        string q = nullable ? "?" : string.Empty;
        string interfaceName = contract.Identifier.Text;
        string baseName = interfaceName.Length > 1 && interfaceName[0] == 'I' && char.IsUpper(interfaceName[1]) ? interfaceName.Substring(1) : interfaceName;
        string name = Naming.Unique(baseName + "Client", names);
        names.Add(name);
        string visibility = options.Internal ? "internal" : "public";
        bool soap12 = binding?.Soap12 == true;
        if (binding?.Endpoint is { } address && !Uri.TryCreate(address, UriKind.Absolute, out _))
        {
            warnings.Add($"The WSDL address of '{interfaceName}' ('{address}') is not an absolute URI; {name} has no default endpoint.");
            binding = binding with { Endpoint = null };
        }

        string version = soap12 ? "SOAP 1.2" : "SOAP 1.1";
        string addressing = binding?.Addressing == true ? ", WS-Addressing 1.0" : string.Empty;

        w.Append($"/// <summary>\n");
        w.Append($"/// Calls the operations of <see cref=\"{interfaceName}\"/> over HTTP ({version}{addressing}); a client is thread-safe and\n");
        w.Append($"/// can be registered as a typed client (<c>services.AddHttpClient&lt;{name}&gt;()</c>). Regenerated with the contract:\n");
        w.Append($"/// add members in another partial declaration.\n");
        w.Append($"/// </summary>\n");
        w.Append($"[global::System.CodeDom.Compiler.GeneratedCode(\"dotnet-xmlgen\", {Naming.Literal(options.ToolVersion)})]\n");
        w.Append($"{visibility} partial class {name} : {SoapHttp}.SoapClient, {interfaceName}\n{{\n");

        if (binding?.Endpoint is { } endpoint)
        {
            w.Append("    /// <summary>The address of the service in the WSDL.</summary>\n");
            w.Append($"    public const string DefaultEndpoint = {Naming.Literal(endpoint)};\n\n");
        }

        w.Append("    /// <summary>Creates a client.</summary>\n");
        w.Append("    /// <param name=\"httpClient\">The HTTP client (from <c>IHttpClientFactory</c>, or shared); not disposed by the client.</param>\n");
        w.Append("    /// <param name=\"options\">\n");
        w.Append("    /// The settings; null uses <see cref=\"CreateDefaultOptions\"/>, without its endpoint when the HTTP client has a base\n");
        w.Append("    /// address (the requests then go to that address).\n");
        w.Append("    /// </param>\n");
        w.Append($"    public {name}(global::System.Net.Http.HttpClient httpClient, {SoapHttp}.SoapClientOptions{q} options = null)\n");
        w.Append($"        : base(httpClient, {context}.Default.{property}, options ?? DefaultsFor(httpClient))\n");
        w.Append("    {\n    }\n\n");

        string defaults = string.Join(", ", new[]
        {
            binding?.Endpoint is null ? null : "the WSDL's address",
            version,
            binding?.Addressing == true ? "WS-Addressing 1.0" : null,
        }.Where(d => d is not null));
        w.Append($"    /// <summary>The settings of the binding in the WSDL: {defaults}.</summary>\n");
        w.Append($"    public static {SoapHttp}.SoapClientOptions CreateDefaultOptions() => new()\n    {{\n");
        if (binding?.Endpoint is not null)
        {
            w.Append("        Endpoint = new global::System.Uri(DefaultEndpoint),\n");
        }

        if (soap12)
        {
            w.Append($"        SerializerOptions = new {Soap}.SoapSerializerOptions {{ Version = {Soap}.SoapVersion.Soap12 }},\n");
        }

        if (binding?.Addressing == true)
        {
            w.Append($"        Addressing = {Soap}.Addressing.WsAddressingVersion.WsAddressing10,\n");
        }

        w.Append("    };\n\n");

        w.Append($"    private static {SoapHttp}.SoapClientOptions DefaultsFor(global::System.Net.Http.HttpClient httpClient)\n    {{\n");
        w.Append($"        {SoapHttp}.SoapClientOptions options = CreateDefaultOptions();\n");
        w.Append("        if (httpClient.BaseAddress is not null)\n        {\n");
        w.Append("            options.Endpoint = null; // the client's base address (an absolute endpoint would replace it)\n");
        w.Append("        }\n\n        return options;\n    }\n");

        // The contract's methods, by operation: the task-based one is the client's public method (with a cancellation
        // token); the synchronous one implements the interface explicitly, over it. An operation without a task-based
        // method (out parameters) is a public synchronous method.
        var methods = OperationMethods(contract);
        var asyncOperations = new HashSet<string>(methods.Where(m => m.Key.EndsWith("|async", StringComparison.Ordinal)).Select(m => Operation(m.Key)), StringComparer.Ordinal);
        foreach ((string key, MethodDeclarationSyntax method) in methods)
        {
            string operation = Operation(key);
            w.Append('\n');
            // A method whose name a client member has (Contract, Options, ...) is implemented explicitly only.
            bool reserved = s_reserved.Contains(method.Identifier.Text);
            if (key.EndsWith("|async", StringComparison.Ordinal))
            {
                EmitAsync(w, interfaceName, operation, method, publicMethod: !reserved);
            }
            else
            {
                EmitSync(w, interfaceName, operation, method, explicitly: asyncOperations.Contains(operation) || reserved, q);
            }
        }

        EmitNonOperations(w, contract, methods.Select(m => m.Method));
        w.Append("}\n");
    }

    /// <summary>The operation methods of a contract, by member key (<c>O|{operation}|sync</c> or <c>…|async</c>).</summary>
    internal static List<(string Key, MethodDeclarationSyntax Method)> OperationMethods(InterfaceDeclarationSyntax contract) =>
        ModelIdentity.MemberKeys(contract)
            .Where(m => m.Member is MethodDeclarationSyntax && m.Key.StartsWith("O|", StringComparison.Ordinal))
            .Select(m => (m.Key, (MethodDeclarationSyntax)m.Member))
            .ToList();

    /// <summary>
    /// Implements the interface methods that are not operations (removed from the WSDL, so <c>[Obsolete]</c>, or added to
    /// the code) explicitly: they throw <see cref="NotSupportedException"/>.
    /// </summary>
    internal static void EmitNonOperations(StringBuilder w, InterfaceDeclarationSyntax contract, IEnumerable<MethodDeclarationSyntax> operations)
    {
        string interfaceName = contract.Identifier.Text;
        var operationMethods = new HashSet<MethodDeclarationSyntax>(operations);
        foreach (MethodDeclarationSyntax method in contract.Members.OfType<MethodDeclarationSyntax>().Where(m => !operationMethods.Contains(m) && m.Body is null && m.ExpressionBody is null))
        {
            string declared = string.Join(", ", method.ParameterList.Parameters.Select(Declare));
            w.Append('\n');
            if (IsObsolete(method))
            {
                w.Append("    [global::System.Obsolete] // its types may be obsolete too\n");
            }

            w.Append($"    {method.ReturnType} {interfaceName}.{method.Identifier.Text}{method.TypeParameterList}({declared}) =>\n");
            w.Append($"        throw new global::System.NotSupportedException({Naming.Literal($"'{method.Identifier.Text}' is not an operation of the service.")});\n");
        }
    }

    internal static string Operation(string key) => key.Substring(2, key.LastIndexOf('|') - 2);

    private static string FindOperation(string operation) => $"Contract.FindOperation({Naming.Literal(operation)})!";

    /// <summary>
    /// <c>public Task&lt;R&gt; XAsync(params, CancellationToken cancellationToken = default)</c>, and the interface's method
    /// (without the token) explicitly.
    /// </summary>
    private static void EmitAsync(StringBuilder w, string interfaceName, string operation, MethodDeclarationSyntax method, bool publicMethod)
    {
        string returnType = method.ReturnType.ToString();
        GenericNameSyntax? task = method.ReturnType switch
        {
            GenericNameSyntax generic => generic,
            QualifiedNameSyntax { Right: GenericNameSyntax generic } => generic,
            AliasQualifiedNameSyntax { Name: GenericNameSyntax generic } => generic,
            _ => null,
        };
        string? result = task is { TypeArgumentList.Arguments: [var argument] } ? argument.ToString() : null;
        var parameters = method.ParameterList.Parameters;
        string token = "cancellationToken";
        while (parameters.Any(p => p.Identifier.Text == token))
        {
            token = "_" + token;
        }

        string declared = string.Join(", ", parameters.Select(Declare));
        string arguments = string.Join(", ", parameters.Select(p => p.Identifier.Text));
        string invoke = result is null
            ? $"InvokeAsync({FindOperation(operation)}, [{arguments}], {token})"
            : $"InvokeAsync<{result}>({FindOperation(operation)}, [{arguments}], {token})";

        if (!publicMethod)
        {
            w.Append($"    {returnType} {interfaceName}.{method.Identifier.Text}({declared}) =>\n");
            w.Append($"        {invoke.Replace(token, "default")};\n");
            return;
        }

        w.Append($"    /// <summary>Calls the '{operation}' operation.</summary>\n");
        w.Append($"    public {returnType} {method.Identifier.Text}({declared}{(declared.Length > 0 ? ", " : string.Empty)}{Threading}.CancellationToken {token} = default) =>\n");
        w.Append($"        {invoke};\n\n");
        w.Append($"    {returnType} {interfaceName}.{method.Identifier.Text}({declared}) =>\n");
        w.Append($"        {method.Identifier.Text}({arguments}{(arguments.Length > 0 ? ", " : string.Empty)}default);\n");
    }

    /// <summary>
    /// The synchronous method: over the task-based call (it blocks the calling thread), setting <c>ref</c> and
    /// <c>out</c> parameters from the call's parameter array.
    /// </summary>
    private static void EmitSync(StringBuilder w, string interfaceName, string operation, MethodDeclarationSyntax method, bool explicitly, string q)
    {
        string returnType = method.ReturnType.ToString();
        bool isVoid = returnType == "void";
        var parameters = method.ParameterList.Parameters;
        string declared = string.Join(", ", parameters.Select(Declare));
        string values = string.Join(", ", parameters.Select(p => p.Modifiers.Any(SyntaxKind.OutKeyword) ? "null" : p.Identifier.Text));
        var byReference = parameters.Select((p, i) => (Parameter: p, Index: i))
            .Where(p => p.Parameter.Modifiers.Any(SyntaxKind.OutKeyword) || p.Parameter.Modifiers.Any(SyntaxKind.RefKeyword))
            .ToList();
        string call = $"InvokeAsync({FindOperation(operation)}, xmlgenParameters).GetAwaiter().GetResult()";

        if (explicitly)
        {
            w.Append($"    {returnType} {interfaceName}.{method.Identifier.Text}({declared})\n");
        }
        else
        {
            w.Append($"    /// <summary>Calls the '{operation}' operation (synchronously: the calling thread waits for the reply).</summary>\n");
            w.Append($"    public {returnType} {method.Identifier.Text}({declared})\n");
        }

        w.Append("    {\n");
        w.Append($"        object{q}[] xmlgenParameters = [{values}];\n"); // names no contract parameter has
        w.Append(isVoid ? $"        {call};\n" : $"        object{q} xmlgenResult = {call};\n");
        foreach ((ParameterSyntax parameter, int index) in byReference)
        {
            w.Append($"        {parameter.Identifier.Text} = ({parameter.Type})xmlgenParameters[{index}]!;\n");
        }

        if (!isVoid)
        {
            w.Append($"        return ({returnType})xmlgenResult!;\n");
        }

        w.Append("    }\n");
    }

    /// <summary>A parameter as the implementation declares it: modifiers, type and name (no attributes or defaults).</summary>
    internal static string Declare(ParameterSyntax parameter)
    {
        string modifiers = string.Join(" ", parameter.Modifiers.Select(m => m.Text));
        return $"{(modifiers.Length > 0 ? modifiers + " " : string.Empty)}{parameter.Type} {parameter.Identifier.Text}";
    }
}
