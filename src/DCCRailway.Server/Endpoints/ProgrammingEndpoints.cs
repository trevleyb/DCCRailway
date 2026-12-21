using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// Decoder programming, on the main port only: read and write CVs on the programming track, and write them on the main to a
/// configured loco. A request refused for safety (the track busy, a train moving, the power off) is 409 and sends nothing; a CV
/// the decoder does not answer is a result with an error inside a 200.
/// </summary>
public static class ProgrammingEndpoints {
    private const int Bad = StatusCodes.Status400BadRequest, Missing = StatusCodes.Status404NotFound,
                      Refused = StatusCodes.Status409Conflict, Busy = StatusCodes.Status503ServiceUnavailable;

    public static void Map(IEndpointRouteBuilder api) {
        api.MapPost("/api/programming/read", ReadAsync).Reads<CvReadRequest>().Produces<CvReply>().ProducesErrors(Bad, Missing, Refused, Busy);
        api.MapPost("/api/programming/write", WriteAsync).Reads<CvWriteRequest>().Produces<CvReply>().ProducesErrors(Bad, Missing, Refused, Busy);
        api.MapPost("/api/locos/{id}/cvs", MainAsync).Reads<CvMainRequest>().Produces<CvMainReply>().ProducesErrors(Bad, Missing, Refused, Busy);
    }

    private static Task<IResult> ReadAsync(HttpRequest request, ConfigStore store, CancellationToken ct) => CommandEndpoints.Run(store, async service => {
        var body = await BodyAsync<CvReadRequest>(request, ct);
        var cvs = body.Cvs ?? throw new FormatException("'cvs' is required");
        var (connection, results) = await service.Programming.ReadAsync(body.Connection, cvs, ct, CommandEndpoints.ClientCause(request));
        return new CvReply(connection, results);
    });

    private static Task<IResult> WriteAsync(HttpRequest request, ConfigStore store, CancellationToken ct) => CommandEndpoints.Run(store, async service => {
        var body = await BodyAsync<CvWriteRequest>(request, ct);
        var (connection, results) = await service.Programming.WriteAsync(body.Connection, Writes(body.Writes), ct, CommandEndpoints.ClientCause(request));
        return new CvReply(connection, results);
    });

    private static Task<IResult> MainAsync(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => CommandEndpoints.Run(store, async service => {
        var body = await BodyAsync<CvMainRequest>(request, ct);
        var (loco, results) = await service.Programming.WriteOnMainAsync(id, Writes(body.Writes), ct, CommandEndpoints.ClientCause(request));
        return new CvMainReply(loco, results);
    });

    private static IReadOnlyList<Controller.Connections.Programming.CvValue> Writes(IReadOnlyList<Controller.Connections.Programming.CvValue>? writes) {
        if (writes is null) throw new FormatException("'writes' is required");
        if (writes.Any(w => w is null)) throw new FormatException("each write is { \"cv\": n, \"value\": 0 to 255 }");
        return writes;
    }

    /// <summary>The body as <typeparamref name="T"/>; empty, malformed or the wrong shape (a value over 255, say) is a 400.</summary>
    private static async Task<T> BodyAsync<T>(HttpRequest request, CancellationToken ct) where T : class {
        try {
            return await JsonSerializer.DeserializeAsync<T>(request.Body, ApiJson.Options, ct) ?? throw new FormatException("a JSON object body is required");
        } catch (JsonException ex) {
            throw new FormatException($"malformed request: {ex.Message}");
        }
    }
}
