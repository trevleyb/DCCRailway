using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// Describes a route's request body in the OpenAPI document without telling routing about it. <c>Accepts&lt;T&gt;</c> would add
/// <c>IAcceptsMetadata</c>, which the endpoint matcher enforces (a request with any other Content-Type, or none, is refused with
/// 415 before the handler runs); the handlers read their bodies themselves and have never looked at the Content-Type. So the body is
/// carried by <see cref="Body"/> metadata, which routing never reads, and <see cref="Descriptions"/> adds it to the API description
/// exactly as the API explorer adds an <c>Accepts&lt;T&gt;</c> body: the OpenAPI generator then documents it as it always did
/// (a record as a <c>$ref</c> to its component schema).
/// </summary>
public static class RequestBodies {
    /// <summary>The body a route reads: its type, the content type the document names, and whether it may be left out.</summary>
    public sealed record Body(Type Type, string ContentType, bool Optional);

    /// <summary>Documents <typeparamref name="T"/> as the route's request body (<paramref name="contentType"/>, required unless <paramref name="optional"/>).</summary>
    public static RouteHandlerBuilder Reads<T>(this RouteHandlerBuilder route, string contentType = "application/json", bool optional = false) =>
        route.WithMetadata(new Body(typeof(T), contentType, optional));

    /// <summary>Adds each route's <see cref="Body"/> to its API description, after the endpoint provider has described the route.</summary>
    public sealed class Descriptions : IApiDescriptionProvider {
        private static readonly IModelMetadataProvider Metadata = new EmptyModelMetadataProvider();

        /// <summary>After the endpoint metadata provider (order -1100).</summary>
        public int Order => 0;

        public void OnProvidersExecuting(ApiDescriptionProviderContext context) { }

        public void OnProvidersExecuted(ApiDescriptionProviderContext context) {
            foreach (var description in context.Results) {
                if (description.ActionDescriptor.EndpointMetadata?.OfType<Body>().LastOrDefault() is not { } body) continue;
                if (description.ParameterDescriptions.Any(p => p.Source == BindingSource.Body || p.Source == BindingSource.FormFile)) continue;
                description.ParameterDescriptions.Add(new ApiParameterDescription {
                    Name = body.Type.Name, ModelMetadata = Metadata.GetMetadataForType(body.Type), Source = BindingSource.Body,
                    Type = body.Type, IsRequired = !body.Optional
                });
                description.SupportedRequestFormats.Add(new ApiRequestFormat { MediaType = body.ContentType });
            }
        }
    }
}
