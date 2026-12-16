using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// A service implementation that calls its own operations: given an operation of its contract and the request's
/// parameters (as <see cref="SoapSerializer.DeserializeRequest(SoapOperation, string, SoapSerializerOptions?)"/> reads them),
/// it runs the operation and returns its result, setting <c>ref</c> and <c>out</c> parameters in the array.
/// </summary>
/// <remarks>
/// SOAP endpoints (XmlNext.Text.Xml.Soap.AspNetCore) call an implementation through this interface when it has it, without
/// reflection, so the service works trimmed and with Native AOT. The service bases dotnet-xmlgen generates implement it.
/// </remarks>
public interface ISoapService
{
    /// <summary>Runs <paramref name="operation"/>.</summary>
    /// <param name="operation">An operation of the service's contract.</param>
    /// <param name="parameters">The values of all the operation's parameters, in method order (the request message at index 0 for a message contract); receives <c>ref</c> and <c>out</c> values.</param>
    /// <param name="cancellationToken">Cancelled when the request is aborted.</param>
    /// <returns>The return value (the reply message for a message contract), or null for a <c>void</c> or one-way operation.</returns>
    /// <exception cref="SoapFaultException">The operation fails with a fault for the client.</exception>
    ValueTask<object?> InvokeAsync(SoapOperation operation, object?[] parameters, CancellationToken cancellationToken);
}
