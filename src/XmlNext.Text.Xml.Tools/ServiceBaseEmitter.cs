using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace XmlNext.Text.Xml.Tools;

/// <summary>
/// Writes a service base for each generated service contract interface (<see cref="XmlCodeGeneratorOptions.GenerateServiceBases"/>):
/// <c>abstract class ShopServiceBase : IShop, ISoapService</c>, whose abstract task-based methods (with a cancellation token)
/// the service implements, and which dispatches the operations itself (no reflection: trimming and Native AOT); with a
/// <c>MapShopService&lt;TService&gt;</c> extension that maps the endpoint (XmlNext.Text.Xml.Soap.AspNetCore).
/// </summary>
/// <remarks>Like the clients, they are written from the final code and always regenerated (<see cref="ClientEmitter.Strip"/>).</remarks>
internal static class ServiceBaseEmitter
{
    /// <summary>The name suffix of the classes of <c>Map…</c> extensions (which <see cref="ClientEmitter.IsClient"/> recognizes).</summary>
    public const string ExtensionsSuffix = "EndpointRouteBuilderExtensions";

    private const string Soap = "global::XmlNext.Text.Xml.Soap";
    private const string Tasks = "global::System.Threading.Tasks";
    private const string Threading = "global::System.Threading";

    public static void Emit(StringBuilder w, InterfaceDeclarationSyntax contract, string context, string property, XmlCodeGeneratorOptions options, HashSet<string> names, bool nullable)
    {
        string q = nullable ? "?" : string.Empty;
        string interfaceName = contract.Identifier.Text;
        string baseName = interfaceName.Length > 1 && interfaceName[0] == 'I' && char.IsUpper(interfaceName[1]) ? interfaceName.Substring(1) : interfaceName;
        string service = baseName.EndsWith("Service", StringComparison.Ordinal) ? baseName : baseName + "Service";
        string name = Naming.Unique(service + "Base", names);
        names.Add(name);
        string extensions = Naming.Unique(service + ExtensionsSuffix, names);
        names.Add(extensions);
        string visibility = options.Internal ? "internal" : "public";
        string tool = $"[global::System.CodeDom.Compiler.GeneratedCode(\"dotnet-xmlgen\", {Naming.Literal(options.ToolVersion)})]\n";

        w.Append('\n');
        w.Append("/// <summary>\n");
        w.Append($"/// The base of a service that implements <see cref=\"{interfaceName}\"/>: override the operations' methods, register the\n");
        w.Append($"/// service in the container and map it with <see cref=\"{extensions}.Map{service}\"/>. The operations are dispatched without\n");
        w.Append("/// reflection (<c>ISoapService</c>), so the service can be trimmed and published with Native AOT. Regenerated with the\n");
        w.Append("/// contract: add members in another partial declaration, or in the derived class.\n");
        w.Append("/// </summary>\n");
        w.Append(tool);
        w.Append($"{visibility} abstract partial class {name} : {interfaceName}, {Soap}.ISoapService\n{{\n");

        // Each operation's method: the task-based one when the contract has it (abstract, with a cancellation token; the
        // contract's methods call it), else the synchronous one (abstract: out parameters).
        var methods = ClientEmitter.OperationMethods(contract);
        var asyncMethods = methods.Where(m => m.Key.EndsWith("|async", StringComparison.Ordinal))
            .ToDictionary(m => ClientEmitter.Operation(m.Key), m => m.Method, StringComparer.Ordinal);
        var dispatch = new List<(string Operation, MethodDeclarationSyntax Method, bool IsAsync, string Token)>();
        foreach ((string key, MethodDeclarationSyntax method) in methods)
        {
            string operation = ClientEmitter.Operation(key);
            var parameters = method.ParameterList.Parameters;
            string declared = string.Join(", ", parameters.Select(ClientEmitter.Declare));
            string arguments = string.Join(", ", parameters.Select(p => p.Identifier.Text));
            w.Append('\n');
            if (key.EndsWith("|async", StringComparison.Ordinal))
            {
                string token = "cancellationToken";
                while (parameters.Any(p => p.Identifier.Text == token))
                {
                    token = "_" + token;
                }

                // No <param> tags: documenting only the token would warn (CS1573) for the others.
                w.Append($"    /// <summary>Runs the '{operation}' operation; <paramref name=\"{token}\"/> is cancelled when the request is aborted.</summary>\n");
                w.Append($"    public abstract {method.ReturnType} {method.Identifier.Text}({declared}{(declared.Length > 0 ? ", " : string.Empty)}{Threading}.CancellationToken {token});\n\n");
                w.Append($"    {method.ReturnType} {interfaceName}.{method.Identifier.Text}({declared}) =>\n");
                w.Append($"        {method.Identifier.Text}({arguments}{(arguments.Length > 0 ? ", " : string.Empty)}default);\n");
                dispatch.Add((operation, method, true, token));
            }
            else if (asyncMethods.TryGetValue(operation, out MethodDeclarationSyntax? asynchronous))
            {
                // The synchronous method of an operation with a task-based one: over it (blocking the calling thread).
                string call = $"{asynchronous.Identifier.Text}({arguments}{(arguments.Length > 0 ? ", " : string.Empty)}default).GetAwaiter().GetResult()";
                w.Append($"    {method.ReturnType} {interfaceName}.{method.Identifier.Text}({declared}) =>\n");
                w.Append($"        {call};\n");
            }
            else
            {
                w.Append($"    /// <summary>Runs the '{operation}' operation.</summary>\n");
                w.Append($"    public abstract {method.ReturnType} {method.Identifier.Text}({declared});\n");
                dispatch.Add((operation, method, false, string.Empty));
            }
        }

        ClientEmitter.EmitNonOperations(w, contract, methods.Select(m => m.Method));

        // ISoapService: the operation by name, its parameters from the array (ref and out values written back). Without a
        // task-based operation (all have out parameters, or there are none) the method is not async (no CS1998).
        bool awaits = dispatch.Any(d => d.IsAsync);
        string Return(string value) => awaits || value == "default" ? $"return {value};" : $"return new {Tasks}.ValueTask<object{q}>({value});";
        w.Append('\n');
        w.Append($"    {(awaits ? "async " : string.Empty)}{Tasks}.ValueTask<object{q}> {Soap}.ISoapService.InvokeAsync({Soap}.SoapOperation operation, object{q}[] parameters, {Threading}.CancellationToken cancellationToken)\n");
        w.Append("    {\n");
        w.Append("        switch (operation.Name)\n        {\n");
        foreach ((string operation, MethodDeclarationSyntax method, bool isAsync, _) in dispatch)
        {
            var parameters = method.ParameterList.Parameters;
            w.Append($"            case {Naming.Literal(operation)}:\n            {{\n");
            var arguments = new List<string>();
            for (int i = 0; i < parameters.Count; i++)
            {
                ParameterSyntax parameter = parameters[i];
                bool isOut = parameter.Modifiers.Any(SyntaxKind.OutKeyword);
                bool isRef = parameter.Modifiers.Any(SyntaxKind.RefKeyword);
                if (isOut || isRef)
                {
                    w.Append(isOut
                        ? $"                {parameter.Type} xmlgen{i};\n"
                        : $"                {parameter.Type} xmlgen{i} = ({parameter.Type})parameters[{i}]!;\n");
                    arguments.Add($"{(isOut ? "out" : "ref")} xmlgen{i}");
                }
                else
                {
                    arguments.Add($"({parameter.Type})parameters[{i}]!");
                }
            }

            string call = $"{method.Identifier.Text}({string.Join(", ", arguments)}{(isAsync ? (arguments.Count > 0 ? ", " : string.Empty) + "cancellationToken" : string.Empty)})";
            bool returnsValue = isAsync ? IsGenericTask(method.ReturnType) : method.ReturnType.ToString() != "void";
            string invoke = isAsync ? $"await {call}.ConfigureAwait(false)" : call;
            w.Append(returnsValue ? $"                object{q} xmlgenResult = {invoke};\n" : $"                {invoke};\n");
            for (int i = 0; i < parameters.Count; i++)
            {
                if (parameters[i].Modifiers.Any(SyntaxKind.OutKeyword) || parameters[i].Modifiers.Any(SyntaxKind.RefKeyword))
                {
                    w.Append($"                parameters[{i}] = xmlgen{i};\n");
                }
            }

            w.Append($"                {(returnsValue ? Return("xmlgenResult") : Return("default"))}\n");
            w.Append("            }\n\n");
        }

        w.Append("            default:\n");
        w.Append($"                throw new global::System.InvalidOperationException(\"'\" + operation.Name + \"' is not an operation of {interfaceName}.\");\n");
        w.Append("        }\n    }\n}\n");

        // The Map extension.
        string optionsType = "global::System.Action<global::XmlNext.Text.Xml.Soap.AspNetCore.SoapServiceOptions>" + q;
        w.Append('\n');
        w.Append($"/// <summary>Maps services derived from <see cref=\"{name}\"/>. Regenerated with the contract.</summary>\n");
        w.Append(tool);
        w.Append($"{visibility} static partial class {extensions}\n{{\n");
        w.Append("    /// <summary>\n");
        w.Append($"    /// Maps a SOAP endpoint for <see cref=\"{interfaceName}\"/> at <paramref name=\"pattern\"/>, run by the\n");
        w.Append("    /// <typeparamref name=\"TService\"/> service registered in the container (scoped, transient or singleton); a GET with\n");
        w.Append("    /// <c>?wsdl</c> answers its WSDL.\n");
        w.Append("    /// </summary>\n");
        w.Append($"    public static global::Microsoft.AspNetCore.Builder.IEndpointConventionBuilder Map{service}<TService>(\n");
        w.Append($"        this global::Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints, string pattern, {optionsType} configure = null)\n");
        w.Append($"        where TService : {name} =>\n");
        w.Append("        global::Microsoft.AspNetCore.Builder.SoapEndpointRouteBuilderExtensions.MapSoapService(\n");
        w.Append($"            endpoints, pattern, {context}.Default.{property},\n");
        w.Append("            context => global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<TService>(context.RequestServices),\n");
        w.Append("            configure);\n");
        w.Append("}\n");
    }

    /// <summary>Whether a task-based method's return type has a result (<c>Task&lt;T&gt;</c>).</summary>
    private static bool IsGenericTask(TypeSyntax type) => type switch
    {
        GenericNameSyntax => true,
        QualifiedNameSyntax { Right: GenericNameSyntax } => true,
        AliasQualifiedNameSyntax { Name: GenericNameSyntax } => true,
        _ => false,
    };
}
