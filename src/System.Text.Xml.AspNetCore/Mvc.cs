using System;
using System.IO;
using System.Net.Http.Xml;
using System.Text;
using System.Text.Xml;
using System.Text.Xml.AspNetCore;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace System.Text.Xml.AspNetCore
{
    /// <summary>
    /// An MVC input formatter that reads XML request bodies with System.Text.Xml (the counterpart of
    /// <c>SystemTextJsonInputFormatter</c>; ASP.NET Core's own XML formatters use System.Xml's serializers).
    /// </summary>
    public class SystemTextXmlInputFormatter : InputFormatter, IInputFormatterExceptionPolicy
    {
        /// <summary>Creates the formatter with <paramref name="options"/>' serializer options.</summary>
        public SystemTextXmlInputFormatter(XmlOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            SerializerOptions = options.SerializerOptions;
            SupportedMediaTypes.Add("application/xml");
            SupportedMediaTypes.Add("text/xml");
            SupportedMediaTypes.Add("application/*+xml");
        }

        /// <summary>Gets the serializer options.</summary>
        public XmlSerializerOptions SerializerOptions { get; }

        /// <summary>Malformed input becomes a model state error (400 with <c>[ApiController]</c>); other exceptions propagate.</summary>
        public InputFormatterExceptionPolicy ExceptionPolicy => InputFormatterExceptionPolicy.MalformedInputExceptions;

        /// <inheritdoc/>
        public override async Task<InputFormatterResult> ReadRequestBodyAsync(InputFormatterContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            var request = context.HttpContext.Request;
            string key = string.IsNullOrEmpty(context.ModelName) ? "$" : context.ModelName; // "$" for the whole body, as the JSON formatter
            XmlMediaTypes.IsXml(request.ContentType, out string? charset);
            if (!XmlMediaTypes.IsKnownCharset(charset))
            {
                context.ModelState.TryAddModelError(key, $"The charset '{charset}' of the request is not supported.");
                return await InputFormatterResult.FailureAsync().ConfigureAwait(false);
            }

            try
            {
                Stream body = await XmlHttpHelpers.GetXmlStreamAsync(charset, request.Body, context.HttpContext.RequestAborted).ConfigureAwait(false);
                object? model = await XmlSerializer.DeserializeAsync(body, context.ModelType, SerializerOptions, context.HttpContext.RequestAborted).ConfigureAwait(false);
                return model is null && !context.TreatEmptyInputAsDefaultValue
                    ? await InputFormatterResult.NoValueAsync().ConfigureAwait(false)
                    : await InputFormatterResult.SuccessAsync(model).ConfigureAwait(false);
            }
            catch (XmlException ex)
            {
                // Malformed input is the client's: a model state error (setup errors, such as a missing contract, propagate).
                context.ModelState.TryAddModelError(key, new InputFormatterException(ex.Message, ex), context.Metadata);
                return await InputFormatterResult.FailureAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// An MVC output formatter that writes XML responses with System.Text.Xml (the counterpart of
    /// <c>SystemTextJsonOutputFormatter</c>). Problem details are written as RFC 7807 XML (<c>application/problem+xml</c>).
    /// </summary>
    public class SystemTextXmlOutputFormatter : TextOutputFormatter
    {
        /// <summary>Creates the formatter with <paramref name="options"/>' serializer options.</summary>
        public SystemTextXmlOutputFormatter(XmlOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            SerializerOptions = options.SerializerOptions;
            SupportedEncodings.Add(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
            SupportedMediaTypes.Add("application/xml");
            SupportedMediaTypes.Add("text/xml");
            SupportedMediaTypes.Add("application/problem+xml");
        }

        /// <summary>Gets the serializer options.</summary>
        public XmlSerializerOptions SerializerOptions { get; }

        /// <inheritdoc/>
        public override async Task WriteResponseBodyAsync(OutputFormatterWriteContext context, Encoding selectedEncoding)
        {
            ArgumentNullException.ThrowIfNull(context);

            var response = context.HttpContext.Response;
            if (context.Object is ProblemDetails problem)
            {
                await ProblemDetailsXml.WriteAsync(response.BodyWriter, problem, context.HttpContext.RequestAborted).ConfigureAwait(false);
                return;
            }

            // The declared type, or the value's own when it is declared as object (as SystemTextJsonOutputFormatter).
            Type type = context.ObjectType is null || context.ObjectType == typeof(object)
                ? context.Object?.GetType() ?? typeof(object)
                : context.ObjectType;
            await XmlSerializer.SerializeAsync(response.BodyWriter, context.Object, type, SerializerOptions, context.HttpContext.RequestAborted).ConfigureAwait(false);
        }
    }

    /// <summary>Puts the System.Text.Xml formatters into <see cref="MvcOptions"/> (from <see cref="XmlOptions"/>).</summary>
    internal sealed class XmlMvcOptionsSetup(IOptions<XmlOptions> options) : IConfigureOptions<MvcOptions>
    {
        public void Configure(MvcOptions mvc)
        {
            mvc.InputFormatters.Add(new SystemTextXmlInputFormatter(options.Value));
            mvc.OutputFormatters.Add(new SystemTextXmlOutputFormatter(options.Value));
            mvc.FormatterMappings.SetMediaTypeMappingForFormat("xml", "application/xml");
        }
    }
}

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>Adds the System.Text.Xml MVC formatters.</summary>
    public static class XmlMvcBuilderExtensions
    {
        /// <summary>
        /// Adds the System.Text.Xml input and output formatters to MVC (after the JSON ones, so JSON stays the default when
        /// a request does not ask for XML), configured by <see cref="XmlOptions"/>. The counterpart of
        /// <c>AddXmlSerializerFormatters</c>, without System.Xml.
        /// </summary>
        public static IMvcBuilder AddSystemTextXmlFormatters(this IMvcBuilder builder, Action<XmlOptions>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(builder);

            AddFormatters(builder.Services, configure);
            return builder;
        }

        /// <summary>Adds the System.Text.Xml input and output formatters to MVC core (see the <see cref="IMvcBuilder"/> overload).</summary>
        public static IMvcCoreBuilder AddSystemTextXmlFormatters(this IMvcCoreBuilder builder, Action<XmlOptions>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(builder);

            AddFormatters(builder.Services, configure);
            return builder;
        }

        private static void AddFormatters(IServiceCollection services, Action<XmlOptions>? configure)
        {
            services.AddOptions<XmlOptions>();
            if (configure is not null)
            {
                services.Configure(configure);
            }

            services.TryAddEnumerable(ServiceDescriptor.Transient<IConfigureOptions<MvcOptions>, XmlMvcOptionsSetup>());
        }
    }
}
