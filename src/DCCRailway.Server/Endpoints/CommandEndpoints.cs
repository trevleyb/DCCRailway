using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Routes;
using System.Globalization;
using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using DCCRailway.Service.Throttles;
using DCCRailway.Service.Turnouts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;
using DCCRailway.Service.Programming;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// The command routes. Each calls the <see cref="RailwayService"/> method the <c>dcc</c> shell uses for the same command, on
/// the store's current service (read per request: a restart may swap it). Nothing here takes a railway lock.
/// </summary>
public static class CommandEndpoints {
    private const int MaxSpeed = 126;
    private const string DefaultFaultReason = "fault injected from the API";
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    private const int Bad = StatusCodes.Status400BadRequest, Missing = StatusCodes.Status404NotFound, Busy = StatusCodes.Status503ServiceUnavailable,
        Timeout = StatusCodes.Status504GatewayTimeout;

    // Every command is JSON in and out. A 503 is an ApiProblem, except that a power command that failed on some connections lists
    // them (PowerFailedProblem); a 504 names the turnout that timed out (TurnoutTimeoutProblem).
    public static void Map(IEndpointRouteBuilder api) {
        MapDriving(api);
        MapLocoImage(api);

        api.MapPost("/api/locos/{id}/speed", LocoSpeed).Reads<LocoSpeedRequest>().Produces<LocoSpeedReply>()
            .ProducesErrors(Bad, Missing, Busy);
        api.MapPost("/api/locos/{id}/function", LocoFunction).Reads<LocoFunctionRequest>().Produces<LocoFunctionReply>()
            .ProducesErrors(Bad, Missing, Busy);
        api.MapPost("/api/locos/{id}/stop", LocoStop).Produces<LocoStopReply>().ProducesErrors(Bad, Missing, Busy);
        // A picture is the request's bytes (PNG, JPEG, GIF or WebP; documented with Reads, as the handler itself answers another type with 415 and why);
        // it is written under the layout folder and set on the loco by a checked edit.
        api.MapPut("/api/locos/{id}/image", (string id, HttpRequest request, ConfigStore store, CancellationToken ct) =>
                LocoImages.PutAsync(store, id, request.ContentType, request.Body, ct))
            .Reads<byte[]>("image/png").Produces<LocoImageReply>()
            .ProducesErrors(Bad, Missing, StatusCodes.Status409Conflict, StatusCodes.Status413PayloadTooLarge, StatusCodes.Status415UnsupportedMediaType,
                StatusCodes.Status422UnprocessableEntity, Busy);
        api.MapDelete("/api/locos/{id}/image", (string id, ConfigStore store, CancellationToken ct) => LocoImages.RemoveAsync(store, id, ct))
            .Produces<LocoImageReply>().ProducesErrors(Bad, Missing, StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity, Busy);
        // A piece of stock's picture: as a loco's, under images/stock/.
        api.MapGet("/api/stock/{id}/image", (string id, ConfigStore store) => ImageOf(store, ConfigKind.Stock, id,
                store.Config.Stock.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal))?.Image))
            .Produces<byte[]>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/gif", "image/webp", "image/svg+xml", "application/octet-stream").ProducesErrors(Missing);
        api.MapPut("/api/stock/{id}/image", (string id, HttpRequest request, ConfigStore store, CancellationToken ct) =>
                LocoImages.PutAsync(LocoImages.Stock, store, id, request.ContentType, request.Body, ct))
            .Reads<byte[]>("image/png").Produces<StockImageReply>()
            .ProducesErrors(Bad, Missing, StatusCodes.Status409Conflict, StatusCodes.Status413PayloadTooLarge, StatusCodes.Status415UnsupportedMediaType,
                StatusCodes.Status422UnprocessableEntity, Busy);
        api.MapDelete("/api/stock/{id}/image", (string id, ConfigStore store, CancellationToken ct) => LocoImages.RemoveAsync(LocoImages.Stock, store, id, ct))
            .Produces<StockImageReply>().ProducesErrors(Bad, Missing, StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity, Busy);

        api.MapPost("/api/turnouts/reset", ResetTurnouts).Reads<ResetTurnoutsRequest>(optional: true).Produces<ResetTurnoutsReply>()
            .ProducesErrors(Bad, Missing, Busy).Produces<TurnoutTimeoutProblem>(Timeout);
        api.MapPost("/api/lights/{id}/state", LightState).Reads<LightStateRequest>().Produces<LightStateReply>()
            .ProducesErrors(Bad, Missing, Busy);

        api.MapPost("/api/signals/raw/{target}/aspect", RawAspect).Reads<RawAspectRequest>().Produces<RawAspectReply>()
            .ProducesErrors(Bad, Missing, Busy);
        api.MapPost("/api/signals/{id}/hold", SignalHold).Reads<SignalHoldRequest>().Produces<SignalHoldReply>()
            .ProducesErrors(Bad, Missing, Busy);
        api.MapPost("/api/signals/{id}/release", SignalRelease).Produces<SignalReleaseReply>().ProducesErrors(Bad, Missing, Busy);
        api.MapGet("/api/signals/{id}/why", SignalWhy).Produces<SignalExplanation>().ProducesErrors(Bad, Missing, Busy);

        api.MapPost("/api/blocks/{id}/tag", BlockTag).Reads<BlockTagRequest>().Produces<BlockTagReply>().ProducesErrors(Bad, Missing, Busy);
        api.MapPost("/api/sim/blocks/{id}", SimBlock).Reads<SimBlockRequest>().Produces<SimBlockReply>()
            .ProducesErrors(Bad, Missing, Busy);
        api.MapPost("/api/sim/sensors/{id}", SimSensor).Reads<SimSensorRequest>().Produces<SimSensorReply>()
            .ProducesErrors(Bad, Missing, Busy);
        api.MapPost("/api/sim/connections/{id}/fault", SimFault).Reads<SimFaultRequest>(optional: true).Produces<SimFaultReply>()
            .ProducesErrors(Bad, Missing, Busy);
    }

    /// <summary>What a driver may do besides drive their own locos (the throttle port maps these and no other command): power, e-stop, throw a turnout, set a route.</summary>
    public static void MapDriving(IEndpointRouteBuilder api) {
        api.MapPost("/api/power", Power).Reads<PowerRequest>().Produces<PowerReply>().ProducesErrors(Bad, Missing, Busy)
            .Produces<PowerFailedProblem>(Busy);
        api.MapPost("/api/estop", EStop).Reads<EStopRequest>(optional: true).Produces<EStopReply>().ProducesErrors(Bad, Missing, Busy);
        api.MapPost("/api/turnouts/{id}/position", TurnoutPosition).Reads<TurnoutPositionRequest>().Produces<TurnoutPositionReply>()
            .ProducesErrors(Bad, Missing, Busy).Produces<TurnoutTimeoutProblem>(Timeout);
        api.MapPost("/api/routes/{id}/set", RouteSet).Produces<RouteSetReply>().ProducesErrors(Bad, Missing, Busy).Produces<TurnoutTimeoutProblem>(Timeout);
        api.MapPost("/api/turntables/{id}/turn", TurntableTurn).Reads<TurnBody>().Produces<TurnReply>()
            .ProducesErrors(Bad, Missing, Busy).Produces<TurnoutTimeoutProblem>(Timeout);
    }

    /// <summary>A loco's picture, for a throttle as for the roster.</summary>
    public static void MapLocoImage(IEndpointRouteBuilder api) {
        // The image is the file itself, typed by its extension (the types listed are the usual ones); or a 404 problem.
        api.MapGet("/api/locos/{id}/image", LocoImage).Produces<byte[]>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/gif", "image/webp", "image/svg+xml", "application/octet-stream").ProducesErrors(Missing);
    }

    /// <summary>
    /// The status and message for an exception a command raises, or null for one that is not the caller's doing.
    /// Unknown entities are 404, bad values 400, a turnout send that timed out 504, and a service that is stopped, replaced or
    /// not connected 503.
    /// </summary>
    internal static (int Status, string Message)? StatusOf(Exception ex) => ex switch {
        UnknownEntityException                => (StatusCodes.Status404NotFound, ex.Message),
        SessionEndedException                 => (StatusCodes.Status410Gone, ex.Message),
        NoSessionException                    => (StatusCodes.Status404NotFound, ex.Message),
        NotHeldException                      => (StatusCodes.Status409Conflict, ex.Message),
        ProgrammingRefusedException           => (StatusCodes.Status409Conflict, ex.Message),
        PluginRefusedException                => (StatusCodes.Status409Conflict, ex.Message),
        SwitchingLayoutException              => (StatusCodes.Status503ServiceUnavailable, ex.Message),
        ArgumentOutOfRangeException           => (StatusCodes.Status400BadRequest, ex.Message),
        FormatException                       => (StatusCodes.Status400BadRequest, ex.Message),
        ServiceNotSupportedException          => (StatusCodes.Status400BadRequest, ex.Message),
        TurnoutSendTimeoutException           => (StatusCodes.Status504GatewayTimeout, ex.Message),
        ConnectionUnavailableException        => (StatusCodes.Status503ServiceUnavailable, ex.Message),
        ServiceStoppedException               => (StatusCodes.Status503ServiceUnavailable, ex.Message),
        ObjectDisposedException               => (StatusCodes.Status503ServiceUnavailable, "the service is stopped or restarting"),
        _                                     => null
    };

    /// <summary>
    /// Runs <paramref name="command"/> on the store's current service and answers 200 with what it returns; 503 while a restart
    /// runs (unless <paramref name="alwaysAttempt"/>), and the status of <see cref="StatusOf"/> for a failure that is the caller's doing.
    /// </summary>
    /// <param name="alwaysAttempt">E-stop and power: always tried, also during a restart, on the service the store has then (the
    /// old one until the restart replaces it, which may be the new one by the time it runs).</param>
    /// <summary>The header a client may name itself in (<c>web app</c>, <c>dcc</c>): its commands' events carry it as <c>cause.id</c>.</summary>
    public const string ClientHeader = "X-Dcc-Client";

    /// <summary>The longest client name taken from <see cref="ClientHeader"/>; a longer one is ignored.</summary>
    public const int MaxClientName = 40;

    /// <summary>A command's cause: a client, named by <see cref="ClientHeader"/> when that is given (trimmed, at most <see cref="MaxClientName"/> characters).</summary>
    internal static EventCause ClientCause(HttpRequest request) {
        var name = request.Headers[ClientHeader].ToString().Trim();
        return new EventCause(EventCause.Client, name.Length is > 0 and <= MaxClientName ? name : null);
    }

    internal static async Task<IResult> Run(ConfigStore store, Func<RailwayService, Task<object>> command, bool alwaysAttempt = false) {
        if (!alwaysAttempt && ApiResults.WhileRestarting(store) is { } busy) return busy;
        try {
            return ApiResults.Json(StatusCodes.Status200OK, await command(store.Service).ConfigureAwait(false));
        } catch (CommandFailedException ex) {
            if (ex.Failures is null) return ApiResults.Unavailable(ex.Errors);
            var body = new PowerFailedProblem(ex.Errors, [], ex.Failures);
            return ApiResults.Json(StatusCodes.Status503ServiceUnavailable, body, ("Retry-After", ApiResults.RetryAfterSeconds.ToString()));
        } catch (TurnoutSendTimeoutException ex) {
            // turnout: the id, so a client can rebuild the same exception without parsing the text.
            return ApiResults.Json(StatusCodes.Status504GatewayTimeout, new TurnoutTimeoutProblem([ex.Message], [], ex.TurnoutId));
        } catch (Exception ex) when (StatusOf(ex) is { } failure) {
            return failure.Status == StatusCodes.Status503ServiceUnavailable
                ? ApiResults.Unavailable([failure.Message])
                : ApiResults.Problem(failure.Status, failure.Message);
        }
    }

    // ---- power, estop

    private static Task<IResult> Power(HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var on = body.Bool("on");
        var connection = body.OptionalString("connection");
        try {
            await service.SetPowerAsync(on, connection, ct, ClientCause(request));
        } catch (PowerFailedException ex) {
            // Some connections changed and these did not: say which, so the caller knows where power may still be live.
            // failures: each connection and its error, so a client can word it as the shell does.
            throw new CommandFailedException(ex.Failures.Select(f => $"connection '{f.Connection}': {f.Error.Message}").ToList(),
                ex.Failures.Select(f => new PowerFailure(f.Connection, f.Error.Message)).ToList());
        }
        return new PowerReply(on, connection);
    }, alwaysAttempt: true);

    /// <summary>
    /// 200 with <c>failures</c>: one <c>{connection, command, error}</c> per <see cref="CommandFailed"/> the service raised while
    /// the e-stop ran (the e-stop does not throw for them), the same list <c>dcc run</c> prints as warnings.
    /// </summary>
    private static Task<IResult> EStop(HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct, required: false);
        var cutPower = body.OptionalBool("cutPower") ?? false;
        var failures = new List<CommandFailed>();
        void OnEvent(object? _, RailwayEvent e) { // only adds to the list
            if (e is CommandFailed f) lock (failures) failures.Add(f);
        }
        service.EventRaised += OnEvent;
        try {
            await service.EmergencyStopAllAsync(cutPower, ct, ClientCause(request));
        } finally {
            service.EventRaised -= OnEvent;
        }
        lock (failures) {
            return new EStopReply(cutPower, failures.Select(f => new EStopFailure(f.Connection, f.Command, f.Error)).ToList());
        }
    }, alwaysAttempt: true);

    // ---- locos

    private static Task<IResult> LocoSpeed(string id, HttpRequest request, ConfigStore store, CancellationToken ct) =>
        Run(store, service => SpeedAsync(service, id, request, ClientCause(request), ct));

    private static Task<IResult> LocoFunction(string id, HttpRequest request, ConfigStore store, CancellationToken ct) =>
        Run(store, service => FunctionAsync(service, id, request, ClientCause(request), ct));

    private static Task<IResult> LocoStop(string id, HttpRequest request, ConfigStore store, CancellationToken ct) =>
        Run(store, service => StopAsync(service, id, ClientCause(request), ct));

    /// <summary>Reads a speed body (<see cref="LocoSpeedRequest"/>) and sets the loco's speed; the sessionless and session routes share it.</summary>
    internal static async Task<object> SpeedAsync(RailwayService service, string id, HttpRequest request, EventCause cause, CancellationToken ct) {
        var body = await Body.ReadAsync(request, ct);
        var speed = body.Int("speed");
        if (speed is < 0 or > MaxSpeed) throw new FormatException($"speed must be 0-{MaxSpeed}, got {speed}");
        var directionText = body.OptionalString("direction");
        var direction = directionText?.ToLowerInvariant() switch {
            null                 => (DCCDirection?)null,
            "fwd" or "forward"   => DCCDirection.Forward,
            "rev" or "reverse"   => DCCDirection.Reverse,
            var other            => throw new FormatException($"direction must be fwd or rev, got '{other}'")
        };
        await service.SetLocoSpeedAsync(id, speed, direction, ct, cause);
        return new LocoSpeedReply(id, speed, directionText);
    }

    /// <summary>Reads a drive body (<see cref="LocoDriveRequest"/>) and has the server ease the loco with its momentum and brake (R7a).</summary>
    internal static async Task<object> DriveAsync(RailwayService service, string id, HttpRequest request, EventCause cause, CancellationToken ct) {
        var body = await Body.ReadAsync(request, ct);
        var speed = body.Int("speed");
        if (speed is < 0 or > MaxSpeed) throw new FormatException($"speed must be 0-{MaxSpeed}, got {speed}");
        var momentum = body.Int("momentum");
        if (momentum is < 0 or > DCCRailway.Service.Throttles.LocoMotion.MaxMomentum) throw new FormatException($"momentum must be 0-10, got {momentum}");
        var brakeText = body.String("brake");
        var brake = brakeText.ToLowerInvariant() switch {
            "release"   => DCCRailway.Service.Throttles.BrakePosition.Release,
            "minimum"   => DCCRailway.Service.Throttles.BrakePosition.Minimum,
            "service"   => DCCRailway.Service.Throttles.BrakePosition.Service,
            "full"      => DCCRailway.Service.Throttles.BrakePosition.Full,
            "emergency" => DCCRailway.Service.Throttles.BrakePosition.Emergency,
            _           => throw new FormatException($"brake must be release, minimum, service, full or emergency, got '{brakeText}'")
        };
        var directionText = body.OptionalString("direction");
        var direction = directionText?.ToLowerInvariant() switch {
            null                 => (DCCDirection?)null,
            "fwd" or "forward"   => DCCDirection.Forward,
            "rev" or "reverse"   => DCCDirection.Reverse,
            var other            => throw new FormatException($"direction must be fwd or rev, got '{other}'")
        };
        await service.DriveLocoAsync(id, speed, direction, momentum, brake, ct, cause);
        return new LocoDriveReply(id, speed, momentum, brakeText.ToLowerInvariant());
    }

    /// <summary>Reads a function body (<see cref="LocoFunctionRequest"/>) and sets the function; the sessionless and session routes share it.</summary>
    internal static async Task<object> FunctionAsync(RailwayService service, string id, HttpRequest request, EventCause cause, CancellationToken ct) {
        var body = await Body.ReadAsync(request, ct);
        var function = body.NumberOrLabel("function");
        var on = body.Bool("on");
        // The string overload range-checks a number; the int overload does not.
        await service.SetLocoFunctionAsync(id, function, on, ct, cause);
        return new LocoFunctionReply(id, function, on);
    }

    /// <summary>The string <paramref name="name"/> of a JSON object body.</summary>
    /// <exception cref="FormatException">no body, not an object, or the field is missing or not a string.</exception>
    internal static async Task<string> ReadStringAsync(HttpRequest request, string name, CancellationToken ct) =>
        (await Body.ReadAsync(request, ct)).String(name);

    /// <summary>Speed 0, keeping direction; the sessionless and session routes share it.</summary>
    internal static async Task<object> StopAsync(RailwayService service, string id, EventCause cause, CancellationToken ct) {
        await service.StopLocoAsync(id, ct, cause);
        return new LocoStopReply(id, 0);
    }

    /// <summary>The loco's image file, only when it resolves to a file inside the config folder; otherwise 404.</summary>
    private static IResult LocoImage(string id, ConfigStore store) =>
        ImageOf(store, ConfigKind.Locos, id, store.Config.Locos.FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.Ordinal))?.Image);

    /// <summary>An item's picture file <paramref name="image"/>, only when it resolves to a file inside the config folder; otherwise 404.</summary>
    private static IResult ImageOf(ConfigStore store, ConfigKind kind, string id, string? image) {
        var config = store.Config;
        IResult NoImage(string id) => ApiResults.Problem(StatusCodes.Status404NotFound, $"{(kind == ConfigKind.Stock ? "stock" : "loco")} '{id}' has no image");
        if (string.IsNullOrWhiteSpace(image) || string.IsNullOrEmpty(config.BaseDirectory)) return NoImage(id);

        var root = Path.GetFullPath(config.BaseDirectory);
        var full = Path.GetFullPath(Path.Combine(root, image));
        if (!IsUnder(root, full) || !File.Exists(full)) return NoImage(id);
        // A link inside the folder must not lead out of it.
        if (new FileInfo(full).ResolveLinkTarget(true) is { } target && !IsUnder(root, target.FullName)) return NoImage(id);

        var contentType = ContentTypes.TryGetContentType(full, out var found) ? found : "application/octet-stream";
        return Results.File(full, contentType);
    }

    private static bool IsUnder(string root, string path) =>
        path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);


    // ---- turnouts, lights, routes

    private static Task<IResult> TurnoutPosition(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var position = body.String("position");
        var state = position.ToLowerInvariant() switch {
            "normal" or "closed" => DCCTurnoutState.Closed,
            "thrown"             => DCCTurnoutState.Thrown,
            _                    => throw new FormatException($"position must be normal or thrown, got '{position}'")
        };
        await service.SetTurnoutAsync(id, state, ct, ClientCause(request));
        return new TurnoutPositionReply(id, position);
    });

    /// <summary>
    /// Through the store, as <c>dcc run</c>'s reset: never during an edit or a restart, so no startup position can reach points
    /// an edit gave its id to. Not cancelled when the client goes away: the sequence runs to its end (each send bounded).
    /// </summary>
    private static Task<IResult> ResetTurnouts(HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async _ => {
        var body = await Body.ReadAsync(request, ct, required: false);
        var connection = body.OptionalString("connection");
        try {
            await store.ResetTurnoutsAsync(connection, CancellationToken.None, ClientCause(request));
        } catch (InvalidOperationException ex) when (ex is not ObjectDisposedException) {
            throw new ServiceStoppedException(ex.Message); // "the service is stopped"
        }
        return new ResetTurnoutsReply(connection);
    });

    private static Task<IResult> LightState(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var on = body.Bool("on");
        await service.SetLightAsync(id, on, ct, ClientCause(request));
        return new LightStateReply(id, on);
    });

    private static Task<IResult> BlockTag(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var tag = await service.SetBlockTagAsync(id, body.OptionalString("tag"), ct, ClientCause(request));
        return new BlockTagReply(id, tag);
    });

    /// <summary>Not cancelled when the client goes away: the route is set to its end (each send bounded), never left half set.</summary>
    /// <remarks>With <c>?rehearse</c> (any value but <c>false</c>), answers what setting it would do (<see cref="RouteRehearsal"/>) and moves nothing.</remarks>
    private static Task<IResult> RouteSet(string id, HttpRequest request, ConfigStore store) {
        // a dry run must never move points: any rehearse but an explicit false rehearses
        if (request.Query.TryGetValue("rehearse", out var rehearse) && !string.Equals(rehearse.ToString().Trim(), "false", StringComparison.OrdinalIgnoreCase))
            return Run(store, service => {
                var snapshot = RailwaySnapshots.Of(store);
                if (snapshot.Config.Routes.All(r => r.Id != id)) throw new UnknownEntityException($"unknown route '{id}'");
                return Task.FromResult<object>(RouteRehearsal.Of(snapshot, id));
            });
        return Run(store, async service => {
            await service.SetRouteAsync(id, CancellationToken.None, ClientCause(request));
            return new RouteSetReply(id);
        });
    }

    private static Task<IResult> TurntableTurn(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var bay = body.Int("bay");
        await service.TurnTurntableAsync(id, bay, ct, ClientCause(request));
        return new TurnReply(id, bay);
    });

    // ---- signals

    private static Task<IResult> RawAspect(string target, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var aspect = body.Int("aspect");
        if (aspect is < 0 or > byte.MaxValue) throw new FormatException($"aspect must be 0-{byte.MaxValue}, got {aspect}");
        await service.SetRawAspectAsync(target, (byte)aspect, ct);
        return new RawAspectReply(target, aspect);
    });

    private static Task<IResult> SignalHold(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var aspect = body.String("aspect");
        await service.SetSignalAsync(id, aspect, ct, ClientCause(request));
        return new SignalHoldReply(id, aspect);
    });

    private static Task<IResult> SignalRelease(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        await service.ReleaseSignalAsync(id, ct, ClientCause(request));
        return new SignalReleaseReply(id, false);
    });

    private static Task<IResult> SignalWhy(string id, ConfigStore store) => Run(store, service => Task.FromResult<object>(service.ExplainSignal(id)));

    // ---- simulator

    private static Task<IResult> SimBlock(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var occupied = body.Bool("occupied");
        try {
            await service.SetSimBlockAsync(id, occupied, ct);
        } catch (InvalidOperationException ex) when (ex is not ObjectDisposedException) {
            throw new UnknownEntityException(ex.Message); // a sensor of the block is not on a simulator
        }
        return new SimBlockReply(id, occupied);
    });

    /// <summary>The sensor is a configured sensor id, or <c>cab:pin</c> on <c>connection</c> (default: the first simulator).</summary>
    private static Task<IResult> SimSensor(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct);
        var on = body.Bool("on");
        var named = body.OptionalString("connection");
        string connection;
        int number;
        if (TryCabPin(id, out number)) {
            connection = named
                         ?? service.Connections.Values.FirstOrDefault(c => c.TryGetService<ISimulatorControl>(out _))?.Name
                         ?? throw new UnknownEntityException("no simulator connection is running");
        } else {
            var sensor = service.Config.Sensors.FirstOrDefault(s => s.Id == id)
                         ?? throw new UnknownEntityException($"no sensor called '{id}' (use a sensor id or cab:pin)");
            connection = sensor.Connection;
            number = ConfigLoader.SensorNumber(sensor);
        }
        Simulator(service, connection).SetSensor(number, on);
        return new SimSensorReply(id, connection, on);
    });

    private static Task<IResult> SimFault(string id, HttpRequest request, ConfigStore store, CancellationToken ct) => Run(store, async service => {
        var body = await Body.ReadAsync(request, ct, required: false);
        var reason = body.OptionalString("reason") ?? DefaultFaultReason;
        Simulator(service, id).InjectFault(reason);
        return new SimFaultReply(id, reason);
    });

    /// <summary>The simulator control of a running connection; 404 (an <see cref="UnknownEntityException"/>) when there is none.</summary>
    private static ISimulatorControl Simulator(RailwayService service, string connection) {
        if (!service.Connections.TryGetValue(connection, out var conn)) {
            throw new UnknownEntityException(service.Config.Connections.Any(c => string.Equals(c.Name, connection, StringComparison.OrdinalIgnoreCase))
                ? $"connection '{connection}' is not running"
                : $"no connection called '{connection}'");
        }
        return conn.TryGetService<ISimulatorControl>(out var control)
            ? control
            : throw new UnknownEntityException($"connection '{conn.Name}' is not a simulator");
    }

    /// <summary>Parses <c>cab:pin</c> to an AIU sensor number, (cab − 1) × 16 + (pin − 1); false if it is not that shape.</summary>
    private static bool TryCabPin(string s, out int number) {
        number = 0;
        var parts = s.Split(':');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var cab)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pin)) return false;
        if (cab < 1 || pin is < 1 or > 16) throw new FormatException($"cab must be 1 or more and pin 1-16, got '{s}'");
        number = (cab - 1) * 16 + (pin - 1);
        return true;
    }

    /// <summary>A command that failed on some connections: answered 503 with one error line each, and <c>failures</c> when given.</summary>
    private sealed class CommandFailedException(IReadOnlyList<string> errors, IReadOnlyList<PowerFailure>? failures = null)
        : Exception(string.Join("; ", errors)) {
        public IReadOnlyList<string> Errors { get; } = errors;
        public IReadOnlyList<PowerFailure>? Failures { get; } = failures;
    }

    /// <summary>The service has been stopped (as <see cref="RailwayService.ResetTurnoutsAsync"/> reports it), so the command maps to 503.</summary>
    private sealed class ServiceStoppedException(string message) : Exception(message);

    /// <summary>A request body read as a JSON object; a wrong shape or type is a <see cref="FormatException"/> (400).</summary>
    private readonly struct Body(JsonElement root) {
        public static async Task<Body> ReadAsync(HttpRequest request, CancellationToken ct, bool required = true) {
            using var reader = new StreamReader(request.Body);
            var text = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text)) {
                return required ? throw new FormatException("a JSON object body is required") : new Body(default);
            }
            try {
                using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("the body must be a JSON object");
                return new Body(doc.RootElement.Clone());
            } catch (JsonException ex) {
                throw new FormatException($"malformed JSON: {ex.Message}");
            }
        }

        private bool TryGet(string name, out JsonElement value) {
            value = default;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;
        }

        private JsonElement Required(string name) => TryGet(name, out var v) ? v : throw new FormatException($"'{name}' is required");

        public bool Bool(string name) => AsBool(name, Required(name));

        public bool? OptionalBool(string name) => TryGet(name, out var v) ? AsBool(name, v) : null;

        public int Int(string name) {
            var v = Required(name);
            return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : throw new FormatException($"'{name}' must be a whole number");
        }

        public string String(string name) => AsString(name, Required(name));

        public string? OptionalString(string name) => TryGet(name, out var v) ? AsString(name, v) : null;

        /// <summary>A whole number or a string, as text; a negative or fractional number, or any other type, is rejected.</summary>
        public string NumberOrLabel(string name) {
            var v = Required(name);
            return v.ValueKind switch {
                JsonValueKind.String => v.GetString()!,
                JsonValueKind.Number when v.TryGetInt64(out var n) && n >= 0 => n.ToString(CultureInfo.InvariantCulture),
                _                                                              => throw new FormatException($"'{name}' must be a function number (0 or more) or a label")
            };
        }

        private static bool AsBool(string name, JsonElement v) =>
            v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new FormatException($"'{name}' must be true or false");

        private static string AsString(string name, JsonElement v) =>
            v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new FormatException($"'{name}' must be a string");
    }
}
