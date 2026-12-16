using System.Diagnostics.CodeAnalysis;

namespace XmlNext.Text.Xml;

public static partial class XmlSerializer
{
    /// <summary>The runtime feature switch behind <see cref="IsReflectionEnabledByDefault"/>.</summary>
    internal const string ReflectionSwitchName = "XmlNext.Text.Xml.XmlSerializer.IsReflectionEnabledByDefault";

    internal const string SerializationUnreferencedCodeMessage =
        "Reflection-based XML serialization might need members that are trimmed. Use a source-generated XmlSerializerContext " +
        "(the XmlTypeInfo<T> overloads, or options whose TypeInfoResolver is the context) instead.";

    internal const string SerializationRequiresDynamicCodeMessage =
        "Reflection-based XML serialization creates generic converters and contracts at run time, which might not be available " +
        "with Native AOT. Use a source-generated XmlSerializerContext instead.";

    internal const string ReflectionGuardJustification =
        "Only reached when IsReflectionEnabledByDefault is true; trimmed and Native AOT applications turn the feature switch off, " +
        "and the trimmer then removes this branch.";

    // Unset: on, except under Native AOT, where reflection-based serialization cannot work (it creates generic types at run time).
    private static readonly bool s_isReflectionEnabledByDefault =
        AppContext.TryGetSwitch(ReflectionSwitchName, out bool enabled)
            ? enabled
#if NET
            : System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
#else
            : true;
#endif

    /// <summary>Test hook: disables reflection on the current thread, so tests can prove the source-generated path needs none.</summary>
    [ThreadStatic]
    internal static bool t_disableReflectionForTesting;

    /// <summary>
    /// Gets whether reflection-based serialization is available: options without a <see cref="XmlSerializerOptions.TypeInfoResolver"/>
    /// use <see cref="Serialization.Metadata.DefaultXmlTypeInfoResolver"/>, and converters for types that no source-generated
    /// context describes are created at run time. Counterpart of <c>JsonSerializer.IsReflectionEnabledByDefault</c>.
    /// </summary>
    /// <remarks>
    /// <para>Controlled by the <c>XmlNext.Text.Xml.XmlSerializer.IsReflectionEnabledByDefault</c> runtime switch. When it is
    /// not set, reflection is enabled except under Native AOT. The package's build targets set it to false for trimmed and
    /// Native AOT publishing (<c>PublishTrimmed</c> / <c>PublishAot</c>); the <c>XmlSerializerIsReflectionEnabledByDefault</c>
    /// MSBuild property overrides that. With a project reference instead of the package, set it directly:</para>
    /// <code>
    /// &lt;ItemGroup&gt;
    ///   &lt;RuntimeHostConfigurationOption Include="XmlNext.Text.Xml.XmlSerializer.IsReflectionEnabledByDefault" Value="false" Trim="true" /&gt;
    /// &lt;/ItemGroup&gt;
    /// </code>
    /// <para>The trimmer then removes the reflection-based code, and serializing a type the context does not describe
    /// throws <see cref="NotSupportedException"/> (or <see cref="InvalidOperationException"/> when options have no resolver).</para>
    /// </remarks>
#if NET9_0_OR_GREATER
    [FeatureSwitchDefinition(ReflectionSwitchName)]
#endif
    public static bool IsReflectionEnabledByDefault => s_isReflectionEnabledByDefault && !t_disableReflectionForTesting;
}
