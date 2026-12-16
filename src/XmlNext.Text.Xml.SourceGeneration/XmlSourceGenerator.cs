using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace XmlNext.Text.Xml.SourceGeneration;

/// <summary>
/// Generates <c>XmlSerializerContext</c> implementations for partial classes annotated with <c>[XmlSerializable]</c>.
/// Counterpart of the System.Text.Json source generator.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class XmlSourceGenerator : IIncrementalGenerator
{
    internal const string XmlSerializableAttributeName = "XmlNext.Text.Xml.Serialization.XmlSerializableAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<GenerationResult> results = context.SyntaxProvider.ForAttributeWithMetadataName(
            XmlSerializableAttributeName,
            predicate: static (node, _) => node is ClassDeclarationSyntax,
            transform: static (syntaxContext, cancellationToken) => Generate(syntaxContext, cancellationToken));

        // A partial context can carry [XmlSerializable] on several declarations; generate it once.
        context.RegisterSourceOutput(results.Collect(), static (output, all) =>
        {
            var emitted = new HashSet<string>(StringComparer.Ordinal);
            foreach (GenerationResult result in all)
            {
                if (!emitted.Add(result.HintName))
                {
                    continue;
                }

                foreach (Diagnostic diagnostic in result.Diagnostics)
                {
                    output.ReportDiagnostic(diagnostic);
                }

                if (result.Source is not null)
                {
                    output.AddSource(result.HintName, result.Source);
                }
            }
        });
    }

    private static GenerationResult Generate(GeneratorAttributeSyntaxContext syntaxContext, CancellationToken cancellationToken)
    {
        var contextType = (INamedTypeSymbol)syntaxContext.TargetSymbol;
        string hintName = contextType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
            .Replace("global::", string.Empty)
            .Replace('<', '[')
            .Replace('>', ']') + ".XmlContext.g.cs";

        var emitter = new ContextEmitter(syntaxContext.SemanticModel.Compilation, contextType, cancellationToken);
        string? source = emitter.Emit();
        return new GenerationResult(hintName, source, emitter.Diagnostics.ToImmutableArray());
    }
}

/// <summary>The output for one context class.</summary>
internal sealed class GenerationResult(string hintName, string? source, ImmutableArray<Diagnostic> diagnostics)
{
    public string HintName { get; } = hintName;

    public string? Source { get; } = source;

    public ImmutableArray<Diagnostic> Diagnostics { get; } = diagnostics;
}

internal static class DiagnosticDescriptors
{
    private const string Category = "XmlNext.Text.Xml.SourceGeneration";

    public static readonly DiagnosticDescriptor ContextMustBePartial = new(
        "STXGEN001",
        "The serializer context must be partial",
        "The type '{0}' has [XmlSerializable] attributes but is not declared partial (it and its containing types must be partial)",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ContextMustDeriveFromXmlSerializerContext = new(
        "STXGEN002",
        "The serializer context must derive from XmlSerializerContext",
        "The type '{0}' has [XmlSerializable] attributes but does not derive from XmlNext.Text.Xml.Serialization.XmlSerializerContext",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TypeNotSupported = new(
        "STXGEN003",
        "Type skipped by the XML source generator",
        "No contract is generated for '{0}': {1}. Serializing it with this context throws NotSupportedException.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MultipleXmlConstructors = new(
        "STXGEN004",
        "Several constructors are annotated with [XmlConstructor]",
        "The type '{0}' has more than one constructor annotated with [XmlConstructor]",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor GenericContextNotSupported = new(
        "STXGEN005",
        "Generic serializer contexts are not supported",
        "The serializer context '{0}' and its containing types cannot be generic",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ServiceModelNeedsSoap = new(
        "STXGEN006",
        "WCF contracts need XmlNext.Text.Xml.Soap",
        "'{0}' uses WCF's service or message contract attributes (System.ServiceModel), which XmlNext.Text.Xml.Soap supports: reference XmlNext.Text.Xml.Soap, or they are ignored",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EncodedNotSupported = new(
        "STXGEN007",
        "SOAP encoding is not supported",
        "The operation '{0}.{1}' uses OperationFormatUse.Encoded (SOAP encoding), which is not supported; only literal messages are (SoapServiceContract.FromType rejects it too)",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidConverterType = new(
        "STXGEN009",
        "A converter type on [XmlSourceGenerationOptions] cannot be used",
        "The converter type '{0}' in [XmlSourceGenerationOptions(Converters = ...)] is left out: {1}",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidNamespacePrefixes = new(
        "STXGEN010",
        "NamespacePrefixes must hold prefix and namespace pairs",
        "[XmlSourceGenerationOptions(NamespacePrefixes = ...)] has {0} strings; it needs prefix/namespace pairs, so it is ignored",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MessageNamespaceConflict = new(
        "STXGEN008",
        "A message contract is used by service contracts with different namespaces",
        "The message contract '{0}' is used by service contracts in '{1}' and '{2}': its headers and parts without a namespace are in '{1}'. Set their namespaces explicitly.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);
}

internal static class SymbolExtensions
{
    public static string FullyQualified(this ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    public static bool IsNullableValueType(this ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    public static IEnumerable<INamedTypeSymbol> ContainingTypesOutward(this INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type.ContainingType; current is not null; current = current.ContainingType)
        {
            yield return current;
        }
    }

    public static bool HasAttribute(this ISymbol symbol, string fullName) =>
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == fullName);
}
