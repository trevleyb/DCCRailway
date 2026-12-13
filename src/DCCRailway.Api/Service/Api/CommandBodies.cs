namespace DCCRailway.Service.Api;

// The bodies of the command routes (CommandEndpoints), named so the OpenAPI document can describe them and the client can build
// and read them. Property names are the wire names (camelCase); a null is left out of the JSON (ApiJson.Options).

/// <summary>The error reply of every route: <c>{ "errors": [...], "warnings": [...] }</c>.</summary>
public sealed record ApiProblem(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <summary>The reply of <c>GET /api/auth</c>: whether the server wants a token.</summary>
public sealed record AuthStatus(bool TokenRequired);

/// <summary>The reply of an applied batch, save or restart: the config version now, and the checker's warnings.</summary>
public sealed record EditApplied(long Version, IReadOnlyList<string> Warnings);

/// <summary>The body of <c>POST /api/{kind}/{id}/rename</c>: the new id.</summary>
public sealed record RenameRequest(string Id);

/// <summary>The settings of <c>/api/config/settings</c>, as read (a write takes the same properties, each optional).</summary>
public sealed record SettingsBody(string? Name, string? DefaultThrottleConnection, int RouteStepMs);

public sealed record PowerRequest(bool On, string? Connection);
public sealed record PowerReply(bool On, string? Connection);

public sealed record EStopRequest(bool CutPower);
/// <summary>One command that failed while an e-stop ran.</summary>
public sealed record EStopFailure(string Connection, string Command, string Error);
public sealed record EStopReply(bool CutPower, IReadOnlyList<EStopFailure> Failures);

public sealed record LocoSpeedRequest(int Speed, string? Direction);
public sealed record LocoSpeedReply(string Loco, int Speed, string? Direction);

/// <summary><paramref name="Function"/> is a function number or a label: a JSON number or string on the way in.</summary>
public sealed record LocoFunctionRequest(string Function, bool On);
public sealed record LocoFunctionReply(string Loco, string Function, bool On);

public sealed record LocoStopReply(string Loco, int Speed);

public sealed record TurnoutPositionRequest(string Position);
public sealed record TurnoutPositionReply(string Turnout, string Position);

public sealed record ResetTurnoutsRequest(string? Connection);
public sealed record ResetTurnoutsReply(string? Connection);

public sealed record LightStateRequest(bool On);
public sealed record LightStateReply(string Light, bool On);

public sealed record RouteSetReply(string Route);

public sealed record RawAspectRequest(int Aspect);
public sealed record RawAspectReply(string Target, int Aspect);

public sealed record SignalHoldRequest(string Aspect);
public sealed record SignalHoldReply(string Signal, string Aspect);
public sealed record SignalReleaseReply(string Signal, bool Held);

public sealed record SimBlockRequest(bool Occupied);
public sealed record SimBlockReply(string Block, bool Occupied);

public sealed record SimSensorRequest(bool On, string? Connection);
public sealed record SimSensorReply(string Sensor, string Connection, bool On);

public sealed record SimFaultRequest(string? Reason);
public sealed record SimFaultReply(string Connection, string Reason);
