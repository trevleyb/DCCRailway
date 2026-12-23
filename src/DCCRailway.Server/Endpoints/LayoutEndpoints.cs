using System.Text.Json;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>The layouts under the server's root (<c>--layouts</c>): list them, make one, and switch to another.</summary>
public static class LayoutEndpoints {
    /// <summary>Why a server started on one folder cannot make or switch layouts.</summary>
    public const string NoRoot = "the server was started with one layout folder; start it with --layouts <folder> to keep several";

    public static void Map(IEndpointRouteBuilder api) {
        api.MapGet("/api/layouts", List).Produces<LayoutsReply>();
        api.MapPost("/api/layouts", CreateAsync).Reads<NewLayoutRequest>().Produces<LayoutInfo>(StatusCodes.Status201Created)
            .ProducesErrors(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);
        api.MapPost("/api/layouts/switch", SwitchAsync).Reads<SwitchLayoutRequest>().Produces<EditApplied>()
            .ProducesErrors(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity, StatusCodes.Status503ServiceUnavailable);
    }

    private static string CurrentName(ConfigStore store) => Path.GetFileName(Path.TrimEndingDirectorySeparator(store.Folder));

    private static IResult List(ConfigStore store, ServerLayouts layouts, ConnectionPluginRegistry plugins) {
        var current = CurrentName(store);
        if (layouts.Folders is not { } folders) {
            var errors = ConfigStore.CheckFolder(store.Folder, plugins);
            var only = new LayoutInfo(current, store.Config.Name, null, errors.Count == 0, errors.Count == 0 ? null : errors[0].Text, true) {
                Problems = errors.Select(e => e.Text).ToList(), Plugins = store.Config.Connections.Select(c => c.Plugin).ToList()
            };
            return ApiResults.Json(StatusCodes.Status200OK, new LayoutsReply(false, current, [only]));
        }
        var list = folders.Names().Select(n => folders.Describe(n, plugins, store.Folder)).ToList();
        return ApiResults.Json(StatusCodes.Status200OK, new LayoutsReply(true, current, list) { Root = folders.Root });
    }

    private static async Task<IResult> CreateAsync(HttpRequest request, ConfigStore store, ServerLayouts layouts, ConnectionPluginRegistry plugins,
                                                   CancellationToken ct) {
        if (layouts.Folders is not { } folders) return ApiResults.Problem(StatusCodes.Status400BadRequest, NoRoot);
        var (body, error) = await ReadAsync<NewLayoutRequest>(request, ct);
        if (error is not null) return error;
        if (LayoutFolders.NameProblem(body!.Folder) is { } problem) return ApiResults.Problem(StatusCodes.Status400BadRequest, problem);
        if (folders.Find(body.Folder) is not null || Directory.Exists(Path.Combine(folders.Root, body.Folder))) {
            return ApiResults.Problem(StatusCodes.Status409Conflict, $"A layout called '{body.Folder}' already exists");
        }
        try {
            // Held as an edit is: a copy of the loaded layout is never taken half way through one of its saves.
            var name = await store.ExclusiveAsync(() => folders.Create(body.Folder, string.IsNullOrWhiteSpace(body.Name) ? null : body.Name.Trim(), body.CopyOf), ct);
            return ApiResults.Json(StatusCodes.Status201Created, folders.Describe(name, plugins, store.Folder));
        } catch (InvalidOperationException ex) {
            // A layout made meanwhile is a conflict; a missing copy source is the request's fault.
            var status = ex.Message.StartsWith("A layout called", StringComparison.Ordinal) ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
            return ApiResults.Problem(status, ex.Message);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return ApiResults.Problem(StatusCodes.Status500InternalServerError, $"cannot make the layout: {ex.Message}");
        }
    }

    private static async Task<IResult> SwitchAsync(HttpRequest request, ConfigStore store, ServerLayouts layouts, CancellationToken ct) {
        if (layouts.Folders is not { } folders) return ApiResults.Problem(StatusCodes.Status400BadRequest, NoRoot);
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var (body, error) = await ReadAsync<SwitchLayoutRequest>(request, ct);
        if (error is not null) return error;
        if (folders.Find(body!.Folder) is not { } name) return ApiResults.Problem(StatusCodes.Status404NotFound, $"There is no layout '{body.Folder}'");
        var result = await store.SwitchAsync(folders.PathOf(name), ct);
        if (!result.Applied) return ApiResults.Refusal(result);
        layouts.Remember(name);
        return ApiResults.Json(StatusCodes.Status200OK, new EditApplied(store.Version, result.Warnings));
    }

    private static async Task<(T? Body, IResult? Error)> ReadAsync<T>(HttpRequest request, CancellationToken ct) where T : class {
        var (json, error) = await ApiResults.ReadJsonAsync(request, ct);
        if (error is not null) return (null, error);
        try {
            var body = json.ValueKind == JsonValueKind.Object ? json.Deserialize<T>(ApiJson.Options) : null;
            return body is null ? (null, ApiResults.Problem(StatusCodes.Status400BadRequest, "the body must be a JSON object")) : (body, null);
        } catch (JsonException ex) {
            return (null, ApiResults.Problem(StatusCodes.Status400BadRequest, $"malformed body: {ex.Message}"));
        }
    }
}
