using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace XmlNext.Text.Xml.AspNetCore;

/// <summary>
/// Writes problem details (RFC 7807) as XML, as ASP.NET Core's XML formatters do: <c>&lt;problem xmlns="urn:ietf:rfc:7807"&gt;</c>
/// with <c>detail</c>, <c>instance</c>, <c>status</c>, <c>title</c> and <c>type</c>, the extensions as elements, and
/// the validation errors of <see cref="HttpValidationProblemDetails"/> (and MVC's <see cref="ValidationProblemDetails"/>) in
/// <c>MVC-Errors</c>.
/// </summary>
internal static class ProblemDetailsXml
{
    public const string Namespace = "urn:ietf:rfc:7807";

    public static async Task WriteAsync(PipeWriter output, ProblemDetails problem, CancellationToken cancellationToken)
    {
        Write(output, problem);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void Write(PipeWriter output, ProblemDetails problem)
    {
        using var writer = new Utf8XmlWriter(output);
        writer.WriteStartElement("problem", Namespace);
        WriteIfSet(writer, "detail", problem.Detail);
        WriteIfSet(writer, "instance", problem.Instance);
        WriteIfSet(writer, "status", problem.Status?.ToString(CultureInfo.InvariantCulture));
        WriteIfSet(writer, "title", problem.Title);
        WriteIfSet(writer, "type", problem.Type);

        foreach (KeyValuePair<string, object?> extension in problem.Extensions)
        {
            if (extension.Value is null)
            {
                continue;
            }

            writer.WriteElementString(Name(extension.Key), Text(extension.Value));
        }

        if (problem is HttpValidationProblemDetails validation && validation.Errors.Count > 0) // MVC's ValidationProblemDetails too
        {
            writer.WriteStartElement("MVC-Errors");
            foreach (KeyValuePair<string, string[]> error in validation.Errors)
            {
                string name = Name(error.Key);
                foreach (string message in error.Value)
                {
                    writer.WriteElementString(name, message);
                }
            }

            writer.WriteEndElement();
        }

        writer.WriteEndElement();
        writer.Flush();
    }

    private static void WriteIfSet(Utf8XmlWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteElementString(name, value);
        }
    }

    /// <summary>A key as an XML name (characters a name cannot have are escaped, as <c>XmlConvert.EncodeLocalName</c> does).</summary>
    private static string Name(string key) => key.Length == 0 ? "MVC-Empty" : XmlConvert.EncodeLocalName(key) ?? "MVC-Empty";

    private static string Text(object value) => value switch
    {
        string text => text,
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable items => string.Join(" ", Items(items)),
        _ => value.ToString() ?? string.Empty,
    };

    private static IEnumerable<string> Items(IEnumerable items)
    {
        foreach (object? item in items)
        {
            if (item is not null)
            {
                yield return Text(item);
            }
        }
    }
}
