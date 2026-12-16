using System.Xml.Schema;

namespace XmlNext.Text.Xml.Tools.Cli;

/// <summary><c>dotnet xmlgen infer</c>: XML Schemas from sample documents (<see cref="XmlSchemaInferrer"/>).</summary>
internal static class SchemaInference
{
    /// <summary>Infers the schemas of the samples and writes them to <paramref name="output"/>. Returns the files written.</summary>
    public static List<string> Run(IReadOnlyList<string> samples, XmlSchemaInferrerOptions options, string output)
    {
        XmlSchemaSet set = XmlSchemaInferrer.Infer(samples, options);

        // The schema without a namespace is named after the first sample (orders.xml → orders.xsd).
        string first = samples[0];
        string baseName = Directory.Exists(first) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first))) : Path.GetFileNameWithoutExtension(first);
        return SchemaExport.Write(set, output, (baseName.Length == 0 ? "schema" : baseName) + ".xsd");
    }
}
