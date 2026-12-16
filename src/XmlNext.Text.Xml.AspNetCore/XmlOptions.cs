using System;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace XmlNext.Text.Xml.AspNetCore
{
    /// <summary>
    /// The XML settings of an application: the serializer options of <c>ReadFromXmlAsync</c>, <c>WriteAsXmlAsync</c>,
    /// <see cref="XmlResults"/>, <see cref="XmlBody{T}"/> and the MVC formatters (the counterpart of ASP.NET Core's
    /// <c>JsonOptions</c>). Configure it with <c>services.ConfigureHttpXmlOptions(...)</c>.
    /// </summary>
    public sealed class XmlOptions
    {
        /// <summary>
        /// Gets the serializer options. Set <see cref="XmlSerializerOptions.TypeInfoResolver"/> to a source-generated context
        /// (or add it to <see cref="XmlSerializerOptions.TypeInfoResolverChain"/>) for trimmed and Native AOT applications.
        /// </summary>
        public XmlSerializerOptions SerializerOptions { get; } = new XmlSerializerOptions();

        /// <summary>The options of a request: the application's <see cref="XmlOptions"/>, else <see cref="XmlSerializerOptions.Default"/>.</summary>
        internal static XmlSerializerOptions Resolve(HttpContext context) =>
            (context.RequestServices?.GetService(typeof(IOptions<XmlOptions>)) as IOptions<XmlOptions>)?.Value.SerializerOptions ?? XmlSerializerOptions.Default;
    }
}

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>Registers <see cref="XmlOptions"/>.</summary>
    public static class XmlServiceCollectionExtensions
    {
        /// <summary>
        /// Configures the application's <see cref="XmlOptions"/> (used by minimal APIs, <c>ReadFromXmlAsync</c>,
        /// <c>WriteAsXmlAsync</c> and the MVC formatters), as <c>ConfigureHttpJsonOptions</c> does for JSON.
        /// </summary>
        public static IServiceCollection ConfigureHttpXmlOptions(this IServiceCollection services, Action<XmlOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configure);

            services.Configure(configure);
            return services;
        }
    }
}
