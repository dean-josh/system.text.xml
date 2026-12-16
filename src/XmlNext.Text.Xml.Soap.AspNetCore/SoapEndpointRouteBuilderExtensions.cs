using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using XmlNext.Text.Xml.Soap;
using XmlNext.Text.Xml.Soap.AspNetCore;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Builder
{
    /// <summary>Maps SOAP services (XmlNext.Text.Xml.Soap.AspNetCore), the counterpart of CoreWCF's <c>AddServiceEndpoint</c>.</summary>
    public static class SoapEndpointRouteBuilderExtensions
    {
        private const string ReflectionMessage =
            "The operations are called through reflection unless the service implements ISoapService (as the service bases dotnet-xmlgen generates do). " +
            "For trimmed and Native AOT applications, use the overload that takes an ISoapService.";

        /// <summary>
        /// Maps a SOAP endpoint at <paramref name="pattern"/> for <paramref name="contract"/> (a source-generated context's
        /// contract property), run by the <typeparamref name="TContract"/> service registered in the container (scoped,
        /// transient or singleton). Requests are POSTed; the operation is the one of the request's action. A GET with
        /// <c>?wsdl</c> answers the service's WSDL (see <see cref="SoapServiceOptions.PublishWsdl"/>).
        /// </summary>
        [RequiresUnreferencedCode(ReflectionMessage)]
        public static IEndpointConventionBuilder MapSoapService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.Interfaces)] TContract>(
            this IEndpointRouteBuilder endpoints, string pattern, SoapServiceContract contract, Action<SoapServiceOptions>? configure = null)
            where TContract : class
        {
            ArgumentNullException.ThrowIfNull(contract);

            // Built on first use: a service that is an ISoapService never needs it.
            var reflected = new Lazy<ReflectedSoapService>(() => new ReflectedSoapService(typeof(TContract), contract));
            return endpoints.MapSoapService(pattern, contract, context =>
            {
                TContract service = context.RequestServices.GetRequiredService<TContract>();
                return service as ISoapService ?? reflected.Value.For(service);
            }, configure);
        }

        /// <summary>
        /// Maps a SOAP endpoint for the service contract <typeparamref name="TContract"/> described through reflection
        /// (<see cref="SoapServiceContract.FromType"/>); see the overload with a contract.
        /// </summary>
        [RequiresUnreferencedCode(ReflectionMessage)]
        [RequiresDynamicCode("The contract is described through reflection. Use a source-generated context's contract property.")]
        public static IEndpointConventionBuilder MapSoapService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.Interfaces)] TContract>(
            this IEndpointRouteBuilder endpoints, string pattern, Action<SoapServiceOptions>? configure = null)
            where TContract : class =>
            endpoints.MapSoapService<TContract>(pattern, SoapServiceContract.FromType(typeof(TContract)), configure);

        /// <summary>
        /// Maps a SOAP endpoint at <paramref name="pattern"/> for <paramref name="contract"/>, run by the
        /// <see cref="ISoapService"/> <paramref name="service"/> returns for each request (no reflection: trimmed and Native
        /// AOT applications).
        /// </summary>
        public static IEndpointConventionBuilder MapSoapService(
            this IEndpointRouteBuilder endpoints, string pattern, SoapServiceContract contract, Func<HttpContext, ISoapService> service, Action<SoapServiceOptions>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(endpoints);
            ArgumentNullException.ThrowIfNull(pattern);
            ArgumentNullException.ThrowIfNull(contract);
            ArgumentNullException.ThrowIfNull(service);

            var options = new SoapServiceOptions();
            configure?.Invoke(options);
            var endpoint = new SoapEndpoint(contract, service, options);
            string[] methods = options.PublishWsdl ? [HttpMethods.Post, HttpMethods.Get] : [HttpMethods.Post];
            return endpoints.MapMethods(pattern, methods, endpoint.HandleAsync)
                .WithDisplayName($"SOAP {contract.Name} {pattern}");
        }
    }
}

namespace XmlNext.Text.Xml.Soap.AspNetCore
{
    /// <summary>Calls a contract's operations on an implementation through reflection (for services that are not <see cref="ISoapService"/>).</summary>
    internal sealed class ReflectedSoapService
    {
        private readonly System.Collections.Generic.Dictionary<SoapOperation, Invoker> _invokers = new();
        private readonly Type _contractType;

        [RequiresUnreferencedCode("The operations are called through reflection.")]
        public ReflectedSoapService([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.Interfaces)] Type contractType, SoapServiceContract contract)
        {
            _contractType = contractType;
            var methods = contractType.GetMethods().Concat(contractType.GetInterfaces().SelectMany(i => i.GetMethods())).ToList();
            foreach (SoapOperation operation in contract.Operations)
            {
                _invokers[operation] = CreateInvoker(methods, operation);
            }
        }

        public ISoapService For(object service) => new Bound(this, service);

        [RequiresUnreferencedCode("The operations are called through reflection.")]
        private Invoker CreateInvoker(System.Collections.Generic.List<MethodInfo> methods, SoapOperation operation)
        {
            bool Matches(MethodInfo method) =>
                method.GetParameters().Select(p => p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType)
                    .SequenceEqual(operation.ParameterTypes);

            // The task-based method when the contract has one (the request's thread is not blocked), else the synchronous one.
            MethodInfo? method = methods.FirstOrDefault(m => m.Name == operation.MethodName + "Async" && typeof(Task).IsAssignableFrom(m.ReturnType) && Matches(m))
                ?? methods.FirstOrDefault(m => m.Name == operation.MethodName && Matches(m))
                ?? throw new InvalidOperationException($"The contract '{_contractType}' has no method '{operation.MethodName}' for the operation '{operation.Name}'.");
            PropertyInfo? result = method.ReturnType.IsGenericType && typeof(Task).IsAssignableFrom(method.ReturnType)
                ? method.ReturnType.GetProperty(nameof(Task<int>.Result))
                : null;
            return new Invoker(method, result);
        }

        private sealed record Invoker(MethodInfo Method, PropertyInfo? Result);

        private sealed class Bound(ReflectedSoapService owner, object service) : ISoapService
        {
            public async ValueTask<object?> InvokeAsync(SoapOperation operation, object?[] parameters, CancellationToken cancellationToken)
            {
                if (!owner._invokers.TryGetValue(operation, out Invoker? invoker))
                {
                    throw new InvalidOperationException($"'{operation.Name}' is not an operation of the service.");
                }

                object? returned;
                try
                {
                    returned = invoker.Method.Invoke(service, parameters); // ref and out values are set in the array
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }

                if (returned is Task task)
                {
                    await task.ConfigureAwait(false);
                    return invoker.Result?.GetValue(task);
                }

                return returned;
            }
        }
    }
}
