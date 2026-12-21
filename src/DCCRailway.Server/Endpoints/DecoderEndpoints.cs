using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Decoders;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// Decoder definitions from the user's own JMRI folder, and a loco's saved copies of its decoder values (<c>cv-snapshots/</c> in the
/// layout folder). Main port only.
/// </summary>
public static class DecoderEndpoints {
    private const int Bad = StatusCodes.Status400BadRequest, Missing = StatusCodes.Status404NotFound, Busy = StatusCodes.Status503ServiceUnavailable;

    public static void Map(IEndpointRouteBuilder api) {
        api.MapGet("/api/decoders", List).Produces<DecodersReply>().ProducesErrors(Bad);
        api.MapGet("/api/decoders/definition", Definition).Produces<DecoderDefinition>().ProducesErrors(Bad, Missing);
        api.MapGet("/api/locos/{id}/cv-snapshots", Snapshots).Produces<CvSnapshotSummary[]>().ProducesErrors(Missing, Busy);
        api.MapPost("/api/locos/{id}/cv-snapshots", SaveAsync).Reads<CvSnapshotRequest>().Produces<CvSnapshot>(StatusCodes.Status201Created)
            .ProducesErrors(Bad, Missing, Busy);
        api.MapGet("/api/locos/{id}/cv-snapshots/{name}", Snapshot).Produces<CvSnapshot>().ProducesErrors(Missing, Busy);
        api.MapDelete("/api/locos/{id}/cv-snapshots/{name}", Delete).Produces(StatusCodes.Status204NoContent).ProducesErrors(Missing, Busy);
    }

    /// <summary>Every decoder; with <c>manufacturer</c> (CV 8) and optionally <c>version</c> (CV 7), those that match.</summary>
    private static IResult List(int? manufacturer, int? version, DecoderLibrary decoders) {
        if (version is not null && manufacturer is null) return ApiResults.Problem(Bad, "give manufacturer (CV 8) with version (CV 7)");
        var all = decoders.List();
        return ApiResults.Json(StatusCodes.Status200OK, manufacturer is { } m ? all with { Decoders = decoders.Identify(m, version) } : all);
    }

    private static IResult Definition(string? id, DecoderLibrary decoders) =>
        string.IsNullOrWhiteSpace(id) ? ApiResults.Problem(Bad, "'id' is required") : Answer(() => decoders.Definition(id));

    private static IResult Snapshots(string id, ConfigStore store) => Answer(() => Copies(store).List(store.Config, id), store);

    private static IResult Snapshot(string id, string name, ConfigStore store) => Answer(() => Copies(store).Get(store.Config, id, name), store);

    private static IResult Delete(string id, string name, ConfigStore store) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        try {
            Copies(store).Delete(store.Config, id, name);
            return Results.NoContent();
        } catch (Exception ex) when (CommandEndpoints.StatusOf(ex) is { } failure) {
            return ApiResults.Problem(failure.Status, failure.Message);
        }
    }

    private static async Task<IResult> SaveAsync(string id, HttpRequest request, ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        try {
            CvSnapshotRequest body;
            try {
                body = await JsonSerializer.DeserializeAsync<CvSnapshotRequest>(request.Body, ApiJson.Options, ct)
                       ?? throw new FormatException("a JSON object body is required");
            } catch (JsonException ex) {
                throw new FormatException($"malformed request: {ex.Message}");
            }
            var saved = Copies(store).Save(store.Config, id, body);
            return ApiResults.Json(StatusCodes.Status201Created, saved,
                ("Location", $"/api/locos/{Uri.EscapeDataString(id)}/cv-snapshots/{Uri.EscapeDataString(saved.Name)}"));
        } catch (Exception ex) when (CommandEndpoints.StatusOf(ex) is { } failure) {
            return ApiResults.Problem(failure.Status, failure.Message);
        }
    }

    private static CvSnapshots Copies(ConfigStore store) => new(store.Folder, TimeProvider.System);

    private static IResult Answer(Func<object> read, ConfigStore? store = null) {
        if (store is not null && ApiResults.WhileRestarting(store) is { } busy) return busy;
        try {
            return ApiResults.Json(StatusCodes.Status200OK, read());
        } catch (Exception ex) when (CommandEndpoints.StatusOf(ex) is { } failure) {
            return ApiResults.Problem(failure.Status, failure.Message);
        }
    }
}
