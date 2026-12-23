using System.Text.Json;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Api;

// The bodies of the command routes (CommandEndpoints), named so the OpenAPI document can describe them and the client can build
// and read them. Property names are the wire names (camelCase); a null is left out of the JSON (ApiJson.Options).
//
// The request records are documentation of what a route accepts, and what the client sends: the server does not deserialize into
// them (its Body helper reads and checks each property by hand, so its 400 messages stay as they are). Server tests send every
// request record to its route, so the schema and the handler cannot drift apart silently.

/// <summary>The error reply of every route: <c>{ "errors": [...], "warnings": [...], "errorItems": [...] }</c>; <c>errorItems[i].text</c> is <c>errors[i]</c> with the item it is about (absent from an older server).</summary>
public sealed record ApiProblem(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, IReadOnlyList<ConfigMessage>? ErrorItems = null);

/// <summary>The 503 of a power command that failed on some connections: each connection and its error.</summary>
public sealed record PowerFailure(string Connection, string Error);

/// <summary>The 503 body of <c>POST /api/power</c> when it failed on some connections (some others may have changed).</summary>
public sealed record PowerFailedProblem(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, IReadOnlyList<PowerFailure> Failures);

/// <summary>The 504 body of a command whose turnout send timed out: <paramref name="Turnout"/> is that turnout's id.</summary>
public sealed record TurnoutTimeoutProblem(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, string Turnout);

/// <summary>The reply of <c>GET /api/auth</c>: whether the server wants a token.</summary>
/// <param name="DriverOnly">This port serves only the driver page (the throttle port, R7a): the app goes to /drive.</param>
public sealed record AuthStatus(bool TokenRequired, bool DriverOnly = false);

/// <summary>The reply of an applied batch, save or restart: the config version now, and the checker's warnings.</summary>
public sealed record EditApplied(long Version, IReadOnlyList<string> Warnings);

/// <summary>The body of <c>POST /api/{kind}/{id}/rename</c>: the new id.</summary>
public sealed record RenameRequest(string Id);

/// <summary>The settings of <c>GET /api/config/settings</c>.</summary>
public sealed record SettingsBody(string? Name, string? DefaultThrottleConnection, int RouteStepMs, int? Port = null);

/// <summary>The body of <c>PUT /api/config/settings</c>: any of the settings, each optional. The settings are replaced as a whole: one left out is cleared (the route step goes back to its default).</summary>
public sealed record SettingsRequest(string? Name = null, string? DefaultThrottleConnection = null, int? RouteStepMs = null, int? Port = null);

public sealed record PowerRequest(bool On, string? Connection);
public sealed record PowerReply(bool On, string? Connection);

public sealed record EStopRequest(bool CutPower);
/// <summary>One command that failed while an e-stop ran.</summary>
public sealed record EStopFailure(string Connection, string Command, string Error);
public sealed record EStopReply(bool CutPower, IReadOnlyList<EStopFailure> Failures);

public sealed record LocoSpeedRequest(int Speed, string? Direction);
public sealed record LocoSpeedReply(string Loco, int Speed, string? Direction);

/// <summary>
/// A cab's notch and brake (R7a): the server eases the loco to <paramref name="Speed"/> at <paramref name="Momentum"/> (0 to
/// 10) with the brake at <paramref name="Brake"/>: <c>release</c>, <c>minimum</c>, <c>service</c>, <c>full</c> or
/// <c>emergency</c> (an e-stop at once). <paramref name="Direction"/> as for a speed.
/// </summary>
public sealed record LocoDriveRequest(int Speed, string? Direction, int Momentum, string Brake);
public sealed record LocoDriveReply(string Loco, int Speed, int Momentum, string Brake);

/// <summary>
/// <paramref name="Function"/> is a function number (a whole number, 0 or more) or a label: a JSON number or a JSON string. The client
/// sends a string.
/// </summary>
public sealed record LocoFunctionRequest(JsonElement Function, bool On);
public sealed record LocoFunctionReply(string Loco, string Function, bool On);

public sealed record LocoStopReply(string Loco, int Speed);

public sealed record TurnoutPositionRequest(string Position);
public sealed record TurnoutPositionReply(string Turnout, string Position);

public sealed record ResetTurnoutsRequest(string? Connection);
public sealed record ResetTurnoutsReply(string? Connection);

public sealed record LightStateRequest(bool On);
public sealed record LightStateReply(string Light, bool On);

public sealed record RouteSetReply(string Route);

/// <summary>Turn a turntable to one of its bays (<c>POST /api/turntables/{id}/turn</c>).</summary>
public sealed record TurnBody(int Bay);
public sealed record TurnReply(string Turntable, int Bay);

public sealed record RawAspectRequest(int Aspect);
public sealed record RawAspectReply(string Target, int Aspect);

/// <summary>A block's train tag: trimmed, at most 12 characters; null or blank clears it.</summary>
public sealed record BlockTagRequest(string? Tag);
public sealed record BlockTagReply(string Block, string? Tag);

public sealed record SignalHoldRequest(string Aspect);
public sealed record SignalHoldReply(string Signal, string Aspect);
public sealed record SignalReleaseReply(string Signal, bool Held);

public sealed record SimBlockRequest(bool Occupied);
public sealed record SimBlockReply(string Block, bool Occupied);

public sealed record SimSensorRequest(bool On, string? Connection);
public sealed record SimSensorReply(string Sensor, string Connection, bool On);

public sealed record SimFaultRequest(string? Reason);
public sealed record SimFaultReply(string Connection, string Reason);
