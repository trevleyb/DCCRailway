using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;

namespace DCCRailway.Client;

/// <summary>
/// Everything the <c>dcc</c> shell does to a railway: reads, commands, config edits and events. Implemented in-process
/// (<c>InProcessControl</c>, in <c>dcc</c>) and over the server's API, so the shell prints the same either way. A failing call throws
/// with the message the shell prints after <c>error: </c>.
/// </summary>
public interface IRailwayControl : IAsyncDisposable {
    // ---- reads

    /// <summary>The running config.</summary>
    RailwayConfig Config { get; }

    /// <summary>
    /// The whole state of the railway at one moment; the shell reads state only from here. Served from local state; never
    /// blocks on I/O (the shell calls it before taking its output lock).
    /// </summary>
    RailwaySnapshot Snapshot();

    /// <summary>Why a mast shows what it shows. Needs the rule engine, so it may go to the railway: call it outside the output lock.</summary>
    /// <exception cref="Service.UnknownEntityException">unknown mast.</exception>
    Task<SignalExplanation> ExplainSignalAsync(string mast, CancellationToken ct);

    /// <summary>Every configured mast, in config order. Served from local state; never blocks on I/O.</summary>
    IReadOnlyList<SignalExplanation> Signals();

    /// <summary>The generated table for a rule book's pattern. Needs the rule books, so it may go to the railway: call it outside the output lock.</summary>
    Task<RuleTableResult> RuleTableAsync(string book, string pattern, CancellationToken ct);

    /// <summary>A rule book's text as it is in its file, by its name (any case); null when there is no such book.</summary>
    Task<string?> RuleBookTextAsync(string book, CancellationToken ct);

    /// <summary>What each signal system and rule book offers an editor. Needs the rule books, so it may go to the railway: call it outside the output lock.</summary>
    Task<SignalCatalog> SignalCatalogAsync(CancellationToken ct);

    /// <summary>A route's state. Served from local state; never blocks on I/O.</summary>
    RouteState RouteStateOf(string route);

    /// <summary>The connections that are running.</summary>
    IReadOnlyList<string> ConnectionNames { get; }

    /// <summary>True when a running connection is a simulator.</summary>
    bool HasSimulator { get; }

    // ---- commands

    /// <summary>Power for one connection, or every connection that supports power when <paramref name="connection"/> is null.</summary>
    Task SetPowerAsync(bool on, string? connection, CancellationToken ct);

    Task SetLocoSpeedAsync(string loco, int speed, DCCDirection? direction, CancellationToken ct);

    /// <summary>A function by number or by its roster label.</summary>
    Task SetLocoFunctionAsync(string loco, string function, bool on, CancellationToken ct);

    Task StopLocoAsync(string loco, CancellationToken ct);

    /// <summary>
    /// Emergency-stops every loco (and cuts power when asked). Returns the command failures the railway reported while it ran
    /// (the server's <c>/api/estop</c> reply carries the same list as <c>failures</c>); it does not throw for them.
    /// </summary>
    Task<IReadOnlyList<CommandFailed>> EmergencyStopAllAsync(bool cutPower, CancellationToken ct);

    Task SetTurnoutAsync(string turnout, DCCTurnoutState state, CancellationToken ct);

    Task SetLightAsync(string light, bool on, CancellationToken ct);

    /// <summary>Sets a block's train tag (trimmed; null or blank clears it) and returns the tag now held.</summary>
    Task<string?> SetBlockTagAsync(string block, string? tag, CancellationToken ct);

    /// <summary>Holds a mast at an aspect.</summary>
    Task SetSignalAsync(string mast, string aspect, CancellationToken ct);

    /// <summary>Gives a held mast back to its rules.</summary>
    Task ReleaseSignalAsync(string mast, CancellationToken ct);

    /// <summary>Sends a raw aspect to a signal id or <c>connection:address</c>.</summary>
    Task SetRawAspectAsync(string target, byte aspect, CancellationToken ct);

    /// <exception cref="Service.Turnouts.TurnoutSendTimeoutException">a turnout send of the route went unanswered.</exception>
    Task SetRouteAsync(string route, CancellationToken ct);

    /// <summary>Turns a turntable to one of its bays: sends the bay's accessory command, or sets its route.</summary>
    /// <exception cref="Service.UnknownEntityException">no such turntable.</exception>
    /// <exception cref="ArgumentOutOfRangeException">not one of its bays.</exception>
    Task TurnTurntableAsync(string turntable, int bay, CancellationToken ct);

    /// <summary>Sets every turnout with a start-up state on one connection, or on all when <paramref name="connection"/> is null.</summary>
    Task ResetTurnoutsAsync(string? connection, CancellationToken ct);

    // ---- simulator

    Task SetSimBlockAsync(string block, bool occupied, CancellationToken ct);

    /// <summary>
    /// Sets a simulated sensor: a configured sensor id, or <c>cab:pin</c> on <paramref name="connection"/> (default: the first
    /// running simulator). Returns the connection it was set on.
    /// </summary>
    Task<string> SetSimSensorAsync(string sensor, string? connection, bool on, CancellationToken ct);

    Task InjectFaultAsync(string connection, string reason, CancellationToken ct);

    // ---- edits

    Task<EditResult> EditAsync(IReadOnlyList<ConfigEdit> edits, CancellationToken ct);

    /// <summary>Reloads the config from disk and restarts the railway on it.</summary>
    Task<EditResult> RestartAsync(CancellationToken ct);

    /// <summary>Writes the running config over the files on disk.</summary>
    Task<EditResult> SaveAllAsync(CancellationToken ct);

    // ---- events

    /// <summary>
    /// Every event from now until <paramref name="ct"/> is cancelled or the control is disposed (or, for a control with no
    /// restarts to follow, its railway ends); subscribed before it returns, so nothing after the call is missed. It carries on across a restart, yielding <see cref="ServiceRestarted"/> before the
    /// new service's events.
    /// </summary>
    IAsyncEnumerable<RailwayEvent> ReadEventsAsync(CancellationToken ct);
}
