using System.Text;
using System.Text.Json;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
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
        const int Bad = StatusCodes.Status400BadRequest, Missing = StatusCodes.Status404NotFound, Changed = StatusCodes.Status409Conflict,
            Invalid = StatusCodes.Status422UnprocessableEntity, Busy = StatusCodes.Status503ServiceUnavailable;
        // An item's shape depends on the kind in the path, so it is described as any JSON value.
        api.MapGet("/api/{kind}", List).Produces<List<JsonElement>>().ProducesErrors(Missing);
        api.MapPost("/api/{kind}", Add).Reads<JsonElement>().Produces<JsonElement>(StatusCodes.Status201Created)
            .ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapGet("/api/{kind}/{id}", Get).Produces<JsonElement>().ProducesErrors(Missing);
        api.MapPut("/api/{kind}/{id}", Replace).Reads<JsonElement>().Produces<JsonElement>()
            .ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapDelete("/api/{kind}/{id}", Remove).Produces<JsonElement>().ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapPost("/api/{kind}/{id}/rename", Rename).Reads<RenameRequest>().Produces<JsonElement>()
            .ProducesErrors(Bad, Missing, Changed, Invalid, Busy);

        api.MapPost("/api/config/edits", Batch).Reads<List<EditRequest>>().Produces<EditApplied>()
            .ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapGet("/api/config/settings", GetSettings).Produces<SettingsBody>();
        api.MapPut("/api/config/settings", PutSettings).Reads<SettingsRequest>().Produces<SettingsBody>()
            .ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapPost("/api/config/save", Save).Produces<EditApplied>().ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapPost("/api/config/restart", Restart).Produces<EditApplied>().ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapGet("/api/config/check", Check).Produces<ConfigCheck>().ProducesErrors(Busy);

        // A rule book is plain text, not JSON.
        api.MapGet("/api/rules/{book}", GetBook).Produces<string>(StatusCodes.Status200OK, "text/plain").ProducesErrors(Missing);
        api.MapPut("/api/rules/{book}", PutBook).Reads<string>("text/plain")
            .Produces<string>(StatusCodes.Status200OK, "text/plain").Produces<string>(StatusCodes.Status201Created, "text/plain")
            .ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapDelete("/api/rules/{book}", DeleteBook).Produces<string>(StatusCodes.Status200OK, "text/plain")
            .ProducesErrors(Bad, Missing, Changed, Invalid, Busy);
        api.MapGet("/api/rules/{book}/{pattern}/table", BookTable).Produces<RuleTableResult>().ProducesErrors(Missing, Busy);

        // What each signal system and rule book offers an editor. Read-only; reads only the config store's config.
        api.MapGet("/api/signal-catalog", Catalog).Produces<SignalCatalog>();
    }

    private static IResult Catalog(ConfigStore store) => ApiResults.Json(StatusCodes.Status200OK, SignalCatalogs.Of(store.Config));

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
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, new EditApplied(store.Version, result.Warnings)) : ApiResults.Refusal(result);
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
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, new EditApplied(store.Version, result.Warnings)) : ApiResults.Refusal(result);
    }

    private static async Task<IResult> Restart(ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var result = await store.RestartAsync(ct);
        return result.Applied ? ApiResults.Json(StatusCodes.Status200OK, new EditApplied(store.Version, result.Warnings)) : ApiResults.Refusal(result);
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

    private static SettingsBody SettingsOf(RailwayConfig c) => new(c.Name, c.DefaultThrottleConnection, c.RouteStepMs, c.Port);

    /// <summary>The <c>id</c> property of an item body (any case), or null.</summary>
    private static string? IdOf(JsonElement body) {
        if (body.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in body.EnumerateObject()) {
            if (string.Equals(p.Name, "id", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
        }
        return null;
    }
}
