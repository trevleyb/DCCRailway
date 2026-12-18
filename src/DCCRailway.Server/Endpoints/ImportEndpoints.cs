using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Import;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// Import and backup, on the main port only: <c>POST /api/import/{format}</c> reads a file into a proposal and applies nothing (the
/// client posts the chosen items to <c>/api/config/edits</c>); <c>GET /api/config/export</c> returns the config folder as a zip.
/// </summary>
public static class ImportEndpoints {
    public static void Map(IEndpointRouteBuilder api) {
        api.MapPost("/api/import/{format}", ProposeAsync).Reads<byte[]>("application/octet-stream").Produces<ImportProposal>()
            .ProducesErrors(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable);
        api.MapGet("/api/config/export", ExportAsync).Produces<byte[]>(StatusCodes.Status200OK, "application/zip")
            .ProducesErrors(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> ProposeAsync(string format, string? connection, HttpRequest request, ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        if (!Importers.TryGet(format, out var importer)) {
            var formats = string.Join(" or ", Importers.All.Select(i => i.Format));
            return ApiResults.Problem(StatusCodes.Status404NotFound, $"unknown import format '{format}': use {formats}");
        }
        using var file = new MemoryStream();
        await request.Body.CopyToAsync(file, ct);
        file.Position = 0;
        try {
            return ApiResults.Json(StatusCodes.Status200OK, importer.Propose(file, store.Config, connection));
        } catch (ImportFormatException ex) {
            return ApiResults.Problem(StatusCodes.Status400BadRequest, ex.Message);
        }
    }

    private static async Task<IResult> ExportAsync(ConfigStore store, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var (bytes, name) = await store.ExclusiveAsync(() => (ConfigExport.Zip(store.Folder), ConfigExport.FileName(store.Folder, DateTime.Now)), ct);
        return Results.File(bytes, "application/zip", name);
    }
}
