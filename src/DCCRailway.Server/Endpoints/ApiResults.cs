using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace DCCRailway.Server.Endpoints;

/// <summary>Maps the outcome of a config operation to the API's status codes and bodies.</summary>
public static class ApiResults {
    /// <summary>Seconds a client is told to wait (<c>Retry-After</c>) while a restart runs or is required.</summary>
    public const int RetryAfterSeconds = 2;

    /// <summary>Why a restart is not possible right now, for a 503 body.</summary>
    public const string RestartRunning = "a restart is running; try again shortly";

    /// <summary>JSON in <see cref="ApiJson.Options"/> with <paramref name="status"/> and any extra <paramref name="headers"/>.</summary>
    public static IResult Json(int status, object? body, params (string Name, string Value)[] headers) => new JsonResult(status, body, headers);

    /// <summary>
    /// The refusal body: <c>{ "errors": [...], "warnings": [...], "errorItems": [...] }</c>, built from the messages so the two lists
    /// cannot drift apart: <c>errorItems[i].text</c> is <c>errors[i]</c>.
    /// </summary>
    public static ApiProblem Problem(IReadOnlyList<ConfigMessage> errors, IReadOnlyList<string>? warnings = null) =>
        new(ConfigMessage.Texts(errors), warnings ?? [], errors);

    /// <summary>As the messages overload, for errors about no single item.</summary>
    public static ApiProblem Problem(IReadOnlyList<string> errors, IReadOnlyList<string>? warnings = null) =>
        Problem(ConfigMessage.Plain(errors), warnings);

    public static IResult Problem(int status, string error) => Json(status, Problem([error]));

    /// <summary>The body of a refused <paramref name="result"/>; a result built with errors but no items still lines up.</summary>
    private static ApiProblem Problem(EditResult result) =>
        Problem(result.ErrorItems.Count == result.Errors.Count && result.ErrorItems.Select(m => m.Text).SequenceEqual(result.Errors)
            ? result.ErrorItems : ConfigMessage.Plain(result.Errors), result.Warnings);

    /// <summary>
    /// Declares the error replies of a route for the OpenAPI document: each status carries <see cref="ApiProblem"/> as plain JSON
    /// (not <c>ProducesProblem</c>, whose content type and shape are RFC 9457's, which the API does not write).
    /// </summary>
    public static RouteHandlerBuilder ProducesErrors(this RouteHandlerBuilder route, params int[] statuses) {
        foreach (var status in statuses) route.Produces<ApiProblem>(status);
        return route;
    }

    /// <summary>404 for a path segment that is not a config kind.</summary>
    public static IResult UnknownKind(string kind) => Problem(StatusCodes.Status404NotFound, $"unknown kind '{kind}'");

    /// <summary>404 for an id that is not in its list.</summary>
    public static IResult NotFound(ConfigKind kind, string id) =>
        Json(StatusCodes.Status404NotFound, Problem([new ConfigMessage($"no {ApiJson.KindPath(kind)} item '{id}'", ApiJson.KindPath(kind), id)]));

    /// <summary>503 with <c>Retry-After</c>.</summary>
    public static IResult Unavailable(IReadOnlyList<string> errors, IReadOnlyList<string>? warnings = null) =>
        Unavailable(Problem(errors, warnings));

    private static IResult Unavailable(ApiProblem problem) =>
        Json(StatusCodes.Status503ServiceUnavailable, problem, ("Retry-After", RetryAfterSeconds.ToString()));

    /// <summary>503 while a restart is running, or null when none is.</summary>
    public static IResult? WhileRestarting(ConfigStore store) => store.Restarting ? Unavailable([RestartRunning]) : null;

    /// <summary>The response for a refused result: 400 malformed, 404 unknown, 409 changed on disk, 503 restart, else 422.</summary>
    public static IResult Refusal(EditResult result) => result.Failure switch {
        EditFailure.Malformed       => Json(StatusCodes.Status400BadRequest, Problem(result)),
        EditFailure.NotFound        => Json(StatusCodes.Status404NotFound, Problem(result)),
        EditFailure.DiskChanged     => Json(StatusCodes.Status409Conflict, Problem(result)),
        EditFailure.RestartRequired => Unavailable(Problem(result)),
        _                           => Json(StatusCodes.Status422UnprocessableEntity, Problem(result))
    };

    /// <summary>
    /// Reads the request body as JSON. On bad JSON, returns the 400 in <paramref name="error"/> and a default element.
    /// </summary>
    public static async Task<(JsonElement Body, IResult? Error)> ReadJsonAsync(HttpRequest request, CancellationToken ct) {
        try {
            using var doc = await JsonDocument.ParseAsync(request.Body,
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }, ct).ConfigureAwait(false);
            return (doc.RootElement.Clone(), null);
        } catch (JsonException ex) {
            return (default, Problem(StatusCodes.Status400BadRequest, $"malformed JSON: {ex.Message}"));
        }
    }

    private sealed class JsonResult(int status, object? body, (string Name, string Value)[] headers) : IResult {
        public async Task ExecuteAsync(HttpContext context) {
            context.Response.StatusCode = status;
            foreach (var (name, value) in headers) context.Response.Headers[name] = value;
            context.Response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(context.Response.Body, body, body?.GetType() ?? typeof(object), ApiJson.Options, context.RequestAborted)
                .ConfigureAwait(false);
        }
    }
}
