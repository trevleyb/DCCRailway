using System.Text;
using System.Text.Json;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// The config routes: lists and items by kind, batches, settings, save, restart, check and rule books. Every write goes
/// through <see cref="ConfigStore"/>, so it is checked, applied and saved all-or-nothing.
/// </summary>
public static class ConfigEndpoints {
    public static void Map(IEndpointRouteBuilder api) {
        api.MapGet("/api/{kind}", List);
        api.MapPost("/api/{kind}", Add);
        api.MapGet("/api/{kind}/{id}", Get);
        api.MapPut("/api/{kind}/{id}", Replace);
        api.MapDelete("/api/{kind}/{id}", Remove);
        api.MapPost("/api/{kind}/{id}/rename", Rename);

        api.MapPost("/api/config/edits", Batch);
        api.MapGet("/api/config/settings", GetSettings);
        api.MapPut("/api/config/settings", PutSettings);
        api.MapPost("/api/config/save", Save);
        api.MapPost("/api/config/restart", Restart);
        api.MapGet("/api/config/check", Check);

        api.MapGet("/api/rules/{book}", GetBook);
        api.MapPut("/api/rules/{book}", PutBook);
        api.MapDelete("/api/rules/{book}", DeleteBook);
        api.MapGet("/api/rules/{book}/{pattern}/table", BookTable);
    }

    private static IResult List(string kind, ConfigStore store) =>
        ApiJson.TryKind(kind, out var k) ? ApiResults.Json(StatusCodes.Status200OK, ConfigEdits.Items(store.Config, k)) : ApiResults.UnknownKind(kind);

    private static IResult Get(string kind, string id, ConfigStore store) {
        if (!ApiJson.TryKind(kind, out var k)) return ApiResults.UnknownKind(kind);
        return ConfigEdits.Find(store.Config, k, id) is { } item ? ApiResults.Json(StatusCodes.Status200OK, item) : ApiResults.NotFound(k, id);
    }

    private static async Task<IResult> Add(string kind, HttpRequest request, ConfigStore store, CancellationToken ct) {
        if (!ApiJson.TryKind(kind, out var k)) return ApiResults.UnknownKind(kind);
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var (body, error) = await ApiResults.ReadJsonAsync(request, ct);
        if (error is not null) return error;

        var result = await store.EditAsync([new ConfigEdit.Add(k, body)], ct);
        if (!result.Applied) return ApiResults.Refusal(result);
        var id = IdOf(body);
        var item = id is null ? null : ConfigEdits.Find(store.Config, k, id);
        return ApiResults.Json(StatusCodes.Status201Created, item, ("Location", $"/api/{kind}/{Uri.EscapeDataString(id ?? "")}"));
    }

    private static async Task<IResult> Replace(string kind, string id, HttpRequest request, ConfigStore store, CancellationToken ct) {
        if (!ApiJson.TryKind(kind, out var k)) return ApiResults.UnknownKind(kind);
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var (body, error) = await ApiResults.ReadJsonAsync(request, ct);
        if (error is not null) return error;

        var result = await store.EditAsync([new ConfigEdit.Update(k, id, body)], ct);
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, ConfigEdits.Find(store.Config, k, id)) : ApiResults.Refusal(result);
    }

    private static async Task<IResult> Remove(string kind, string id, ConfigStore store, CancellationToken ct) {
        if (!ApiJson.TryKind(kind, out var k)) return ApiResults.UnknownKind(kind);
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var before = ConfigEdits.Find(store.Config, k, id);

        var result = await store.EditAsync([new ConfigEdit.Remove(k, id)], ct);
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, before) : ApiResults.Refusal(result);
    }

    private static async Task<IResult> Rename(string kind, string id, HttpRequest request, ConfigStore store, CancellationToken ct) {
        if (!ApiJson.TryKind(kind, out var k)) return ApiResults.UnknownKind(kind);
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var (body, error) = await ApiResults.ReadJsonAsync(request, ct);
        if (error is not null) return error;
        if (body.ValueKind != JsonValueKind.Object || IdOf(body) is not { Length: > 0 } newId) {
            return ApiResults.Problem(StatusCodes.Status400BadRequest, "rename needs a body like {\"id\":\"new\"}");
        }

        var result = await store.EditAsync([new ConfigEdit.Rename(k, id, newId)], ct);
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, ConfigEdits.Find(store.Config, k, newId)) : ApiResults.Refusal(result);
    }

    private static async Task<IResult> Batch(HttpRequest request, ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        List<EditRequest>? requests;
        try {
            requests = await JsonSerializer.DeserializeAsync<List<EditRequest>>(request.Body, ApiJson.Options, ct);
        } catch (JsonException ex) {
            return ApiResults.Problem(StatusCodes.Status400BadRequest, $"malformed edits: {ex.Message}");
        }
        if (requests is null) return ApiResults.Problem(StatusCodes.Status400BadRequest, "the body must be a list of edits");

        var batch = new List<ConfigEdit>();
        try {
            foreach (var r in requests) batch.Add((r ?? throw new FormatException("an edit in the batch is null")).ToEdit());
        } catch (FormatException ex) {
            return ApiResults.Problem(StatusCodes.Status400BadRequest, ex.Message);
        }

        var result = await store.EditAsync(batch, ct);
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, new { version = store.Version, warnings = result.Warnings }) : ApiResults.Refusal(result);
    }

    private static IResult GetSettings(ConfigStore store) => ApiResults.Json(StatusCodes.Status200OK, SettingsOf(store.Config));

    private static async Task<IResult> PutSettings(HttpRequest request, ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var (body, error) = await ApiResults.ReadJsonAsync(request, ct);
        if (error is not null) return error;

        var result = await store.EditAsync([new ConfigEdit.SetSettings(body)], ct);
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, SettingsOf(store.Config)) : ApiResults.Refusal(result);
    }

    private static async Task<IResult> Save(ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var result = await store.SaveAllAsync(ct);
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, new { version = store.Version, warnings = result.Warnings }) : ApiResults.Refusal(result);
    }

    private static async Task<IResult> Restart(ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var result = await store.RestartAsync(ct);
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, new { version = store.Version, warnings = result.Warnings }) : ApiResults.Refusal(result);
    }

    private static async Task<IResult> Check(ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        return ApiResults.Json(StatusCodes.Status200OK, await store.CheckAsync(ct));
    }

    private static IResult GetBook(string book, ConfigStore store) =>
        TextOf(store.Config, book) is { } text ? Results.Text(text, "text/plain", Encoding.UTF8) : ApiResults.Problem(StatusCodes.Status404NotFound, $"no rule book '{book}'");

    private static async Task<IResult> PutBook(string book, HttpRequest request, ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        string text;
        using (var reader = new StreamReader(request.Body, Encoding.UTF8)) text = await reader.ReadToEndAsync(ct);
        var existed = TextOf(store.Config, book) is not null;

        var result = await store.EditAsync([new ConfigEdit.SetRuleBook(book, text)], ct);
        if (!result.Applied) return ApiResults.Refusal(result);
        return Results.Text(TextOf(store.Config, book) ?? text, "text/plain", Encoding.UTF8, existed ? StatusCodes.Status200OK : StatusCodes.Status201Created);
    }

    private static async Task<IResult> DeleteBook(string book, ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var before = TextOf(store.Config, book);

        var result = await store.EditAsync([new ConfigEdit.SetRuleBook(book, null)], ct);
        return result.Applied ? Results.Text(before ?? "", "text/plain", Encoding.UTF8) : ApiResults.Refusal(result);
    }

    private static IResult BookTable(string book, string pattern, ConfigStore store) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        try {
            return ApiResults.Json(StatusCodes.Status200OK, store.Service.RuleTable(book, pattern));
        } catch (UnknownEntityException ex) {
            return ApiResults.Problem(StatusCodes.Status404NotFound, ex.Message);
        }
    }

    /// <summary>The text of the running rule book called <paramref name="book"/> (its declared name, any case), or null.</summary>
    private static string? TextOf(RailwayConfig config, string book) =>
        config.RuleBookFiles.TryGetValue(book, out var path) && config.RuleBookTexts.TryGetValue(path, out var text) ? text : null;

    private static object SettingsOf(RailwayConfig c) => new { name = c.Name, defaultThrottleConnection = c.DefaultThrottleConnection, routeStepMs = c.RouteStepMs };

    /// <summary>The <c>id</c> property of an item body (any case), or null.</summary>
    private static string? IdOf(JsonElement body) {
        if (body.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in body.EnumerateObject()) {
            if (string.Equals(p.Name, "id", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
        }
        return null;
    }
}
