using System.Xml;
using System.Xml.Schema;

namespace XmlNext.Text.Xml.Tools;

/// <summary>Settings for <see cref="XmlSchemaInferrer"/>.</summary>
public sealed class XmlSchemaInferrerOptions
{
    /// <summary>
    /// Gets or sets whether simple types are inferred from the values (xs:int, xs:decimal, xs:date, ...); false gives
    /// xs:string everywhere. Default: true.
    /// </summary>
    public bool InferTypes { get; set; } = true;

    /// <summary>
    /// Gets or sets whether inferred numeric types are widened to the ones models usually need: xs:byte, xs:unsignedByte,
    /// xs:short, xs:unsignedShort and xs:int become xs:int; xs:unsignedInt and xs:long become xs:long; xs:unsignedLong
    /// becomes xs:integer; xs:float becomes xs:double. Samples rarely hold the largest values a field takes. Default: true.
    /// </summary>
    public bool WidenTypes { get; set; } = true;

    /// <summary>
    /// Gets or sets whether every element and attribute is optional (minOccurs 0, use optional) instead of required where
    /// every sample has it. Default: false.
    /// </summary>
    public bool RelaxedOccurrence { get; set; }
}

/// <summary>
/// Infers XML Schemas from sample documents, with System.Xml's <see cref="XmlSchemaInference"/> (each sample refines the
/// schemas of the ones before), for generating models from documents that have no schema.
/// </summary>
public static class XmlSchemaInferrer
{
    /// <summary>
    /// Infers the schemas of the sample documents at <paramref name="samples"/> (files, or directories whose *.xml files are
    /// read): one per namespace, compiled.
    /// </summary>
    /// <exception cref="XmlCodeGenerationException">A sample is missing, is not well-formed, or contradicts the others in a way inference cannot merge.</exception>
    public static XmlSchemaSet Infer(IEnumerable<string> samples, XmlSchemaInferrerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        options ??= new XmlSchemaInferrerOptions();

        var inference = new XmlSchemaInference
        {
            Occurrence = options.RelaxedOccurrence ? XmlSchemaInference.InferenceOption.Relaxed : XmlSchemaInference.InferenceOption.Restricted,
            TypeInference = options.InferTypes ? XmlSchemaInference.InferenceOption.Restricted : XmlSchemaInference.InferenceOption.Relaxed,
        };

        // Samples are data: no DTD processing, nothing fetched.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        var set = new XmlSchemaSet { XmlResolver = null };
        List<string> files = Expand(samples);
        if (files.Count == 0)
        {
            throw new XmlCodeGenerationException("No sample documents given.");
        }

        foreach (string file in files)
        {
            try
            {
                using XmlReader reader = XmlReader.Create(file, settings);
                set = inference.InferSchema(reader, set);
            }
            catch (XmlSchemaInferenceException ex)
            {
                throw new XmlCodeGenerationException($"{Path.GetFileName(file)}({ex.LineNumber},{ex.LinePosition}): {ex.Message}", ex);
            }
            catch (XmlException ex)
            {
                throw new XmlCodeGenerationException($"{Path.GetFileName(file)}({ex.LineNumber},{ex.LinePosition}): {ex.Message}", ex);
            }
            catch (IOException ex)
            {
                throw new XmlCodeGenerationException($"'{file}' cannot be read: {ex.Message}", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new XmlCodeGenerationException($"'{file}' cannot be read: {ex.Message}", ex);
            }
        }

        if (options.WidenTypes && options.InferTypes)
        {
            foreach (XmlSchema schema in set.Schemas().Cast<XmlSchema>().ToList())
            {
                Widen(schema);
                set.Reprocess(schema);
            }
        }

        try
        {
            set.Compile();
        }
        catch (XmlSchemaException ex)
        {
            throw new XmlCodeGenerationException($"The inferred schemas do not compile: {ex.Message}", ex);
        }

        return set;
    }

    private static List<string> Expand(IEnumerable<string> samples)
    {
        var files = new List<string>();
        foreach (string sample in samples)
        {
            ArgumentNullException.ThrowIfNull(sample, nameof(samples));
            if (Directory.Exists(sample))
            {
                // (On Windows "*.xml" also matches longer extensions such as .xmlgen.)
                files.AddRange(Directory.GetFiles(sample, "*.xml")
                    .Where(f => string.Equals(Path.GetExtension(f), ".xml", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.Ordinal));
            }
            else if (File.Exists(sample))
            {
                files.Add(sample);
            }
            else
            {
                throw new XmlCodeGenerationException($"The sample '{sample}' was not found.");
            }
        }

        return files;
    }

    private static void Widen(XmlSchemaObject? item)
    {
        switch (item)
        {
            case XmlSchema schema:
                foreach (XmlSchemaObject child in schema.Items)
                {
                    Widen(child);
                }

                break;
            case XmlSchemaElement element:
                element.SchemaTypeName = Wider(element.SchemaTypeName);
                Widen(element.SchemaType);
                break;
            case XmlSchemaAttribute attribute:
                attribute.SchemaTypeName = Wider(attribute.SchemaTypeName);
                break;
            case XmlSchemaComplexType complex:
                Widen(complex.Particle);
                Widen(complex.ContentModel);
                foreach (XmlSchemaObject child in complex.Attributes)
                {
                    Widen(child);
                }

                break;
            case XmlSchemaGroupBase group:
                foreach (XmlSchemaObject child in group.Items)
                {
                    Widen(child);
                }

                break;
            case XmlSchemaSimpleContent simple:
                Widen(simple.Content);
                break;
            case XmlSchemaSimpleContentExtension extension:
                extension.BaseTypeName = Wider(extension.BaseTypeName);
                foreach (XmlSchemaObject child in extension.Attributes)
                {
                    Widen(child);
                }

                break;
            case XmlSchemaComplexContent content:
                Widen(content.Content);
                break;
            case XmlSchemaComplexContentExtension extension:
                Widen(extension.Particle);
                foreach (XmlSchemaObject child in extension.Attributes)
                {
                    Widen(child);
                }

                break;
        }
    }

    private static XmlQualifiedName Wider(XmlQualifiedName name)
    {
        if (name.Namespace != XmlSchema.Namespace)
        {
            return name;
        }

        string? wider = name.Name switch
        {
            "byte" or "unsignedByte" or "short" or "unsignedShort" => "int",
            "unsignedInt" => "long",
            "unsignedLong" => "integer",
            "float" => "double",
            _ => null,
        };
        return wider is null ? name : new XmlQualifiedName(wider, XmlSchema.Namespace);
    }
}
