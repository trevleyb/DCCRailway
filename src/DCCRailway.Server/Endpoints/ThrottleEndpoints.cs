using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Throttles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// The throttle session routes. A throttle opens a session, takes locos, drives only the locos it holds, and beats every
/// second; see <see cref="ThrottleSessions"/>. The loco commands read their bodies exactly as the sessionless routes do, and
/// are refused with 503 while the layout restarts; opening, beating, taking, releasing and ending never wait for a restart.
/// </summary>
public static class ThrottleEndpoints {
    public static void Map(IEndpointRouteBuilder api) {
        const int Bad = StatusCodes.Status400BadRequest, Missing = StatusCodes.Status404NotFound, Held = StatusCodes.Status409Conflict,
            Busy = StatusCodes.Status503ServiceUnavailable;
        api.MapPost("/api/throttles", Open).Reads<OpenThrottleRequest>().Produces<ThrottleSessionReply>(StatusCodes.Status201Created).ProducesErrors(Bad, Busy);
        api.MapGet("/api/throttles", (ConfigStore store) => ApiResults.Json(StatusCodes.Status200OK, new ThrottlesReply(store.Throttles.All())))
            .Produces<ThrottlesReply>();
        api.MapPost("/api/throttles/{session}/heartbeat", (string session, ConfigStore store) => {
                try {
                    return store.Throttles.Beat(session) ? Results.NoContent() : NoSession(session);
                } catch (SessionEndedException ex) {
                    return ApiResults.Problem(StatusCodes.Status410Gone, ex.Message);
                }
            })
            .Produces(StatusCodes.Status204NoContent).ProducesErrors(Missing, StatusCodes.Status410Gone);
        api.MapDelete("/api/throttles/{session}", End).Produces(StatusCodes.Status204NoContent).ProducesErrors(Missing);
        api.MapPost("/api/throttles/{session}/locos/{loco}", (string session, string loco, ConfigStore store) =>
                Answer(() => store.Throttles.Take(session, loco)))
            .Produces<ThrottleSessionSnapshot>().ProducesErrors(Missing, Busy);
        api.MapDelete("/api/throttles/{session}/locos/{loco}", Release).Produces<ThrottleSessionSnapshot>().ProducesErrors(Missing);
        api.MapPost("/api/throttles/{session}/locos/{loco}/speed", (string session, string loco, HttpRequest request, ConfigStore store, CancellationToken ct) =>
                Drive(store, session, loco, (service, cause) => CommandEndpoints.SpeedAsync(service, loco, request, cause, ct)))
            .Reads<LocoSpeedRequest>().Produces<LocoSpeedReply>().ProducesErrors(Bad, Missing, Held, Busy);
        api.MapPost("/api/throttles/{session}/locos/{loco}/drive", (string session, string loco, HttpRequest request, ConfigStore store, CancellationToken ct) =>
                Drive(store, session, loco, (service, cause) => CommandEndpoints.DriveAsync(service, loco, request, cause, ct)))
            .Reads<LocoDriveRequest>().Produces<LocoDriveReply>().ProducesErrors(Bad, Missing, Held, Busy);
        api.MapPost("/api/throttles/{session}/locos/{loco}/function", (string session, string loco, HttpRequest request, ConfigStore store, CancellationToken ct) =>
                Drive(store, session, loco, (service, cause) => CommandEndpoints.FunctionAsync(service, loco, request, cause, ct)))
            .Reads<LocoFunctionRequest>().Produces<LocoFunctionReply>().ProducesErrors(Bad, Missing, Held, Busy);
        api.MapPost("/api/throttles/{session}/locos/{loco}/stop", (string session, string loco, ConfigStore store, CancellationToken ct) =>
                Drive(store, session, loco, (service, cause) => CommandEndpoints.StopAsync(service, loco, cause, ct)))
            .Produces<LocoStopReply>().ProducesErrors(Missing, Held, Busy);
    }

    private static async Task<IResult> Open(HttpRequest request, ConfigStore store, CancellationToken ct) {
        try {
            var name = await CommandEndpoints.ReadStringAsync(request, "name", ct);
            var session = store.Throttles.Open(name);
            return ApiResults.Json(StatusCodes.Status201Created, new ThrottleSessionReply(session.Session, session.Name,
                (int)ThrottleSessions.Heartbeat.TotalMilliseconds, (int)ThrottleSessions.Grace.TotalMilliseconds));
        } catch (Exception ex) when (ex is FormatException or ArgumentException) {
            return ApiResults.Problem(StatusCodes.Status400BadRequest, ex.Message);
        } catch (SwitchingLayoutException ex) {
            return ApiResults.Problem(StatusCodes.Status503ServiceUnavailable, ex.Message);
        }
    }

    private static async Task<IResult> End(string session, ConfigStore store, CancellationToken ct) {
        try {
            await store.Throttles.EndAsync(session, ct);
            return Results.NoContent();
        } catch (NoSessionException) {
            return NoSession(session);
        }
    }

    private static async Task<IResult> Release(string session, string loco, ConfigStore store, CancellationToken ct) {
        try {
            return ApiResults.Json(StatusCodes.Status200OK, await store.Throttles.ReleaseAsync(session, loco, ct));
        } catch (NoSessionException) {
            return NoSession(session);
        }
    }

    /// <summary>A loco command from a session that holds the loco, caused by the client the session names.</summary>
    private static Task<IResult> Drive(ConfigStore store, string session, string loco, Func<RailwayService, EventCause, Task<object>> command) =>
        CommandEndpoints.Run(store, service => command(service, new EventCause(EventCause.Client, store.Throttles.Holding(session, loco))));

    private static IResult Answer(Func<ThrottleSessionSnapshot> work) {
        try {
            return ApiResults.Json(StatusCodes.Status200OK, work());
        } catch (SessionEndedException ex) {
            return ApiResults.Problem(StatusCodes.Status410Gone, ex.Message);
        } catch (Exception ex) when (ex is NoSessionException or UnknownEntityException) {
            return ApiResults.Problem(StatusCodes.Status404NotFound, ex.Message);
        } catch (SwitchingLayoutException ex) {
            return ApiResults.Problem(StatusCodes.Status503ServiceUnavailable, ex.Message);
        }
    }

    private static IResult NoSession(string session) => ApiResults.Problem(StatusCodes.Status404NotFound, new NoSessionException(session).Message);
}
