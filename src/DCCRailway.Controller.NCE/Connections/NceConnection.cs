using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Actions.Results;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Controllers;
using DCCRailway.Controller.Exceptions;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>The NCE command station answered a command with an error / unexpected reply.</summary>
public sealed class NceCommandException(string command, string reason)
    : Exception($"'{command}' failed: {reason}") {
    public string Command { get; } = command;
}

/// <summary>
/// Connection to an NCE command station (PowerCab over USB, PowerPro over serial). Every command runs through the
/// connection's <see cref="CommandQueue"/>, so bytes from concurrent callers and AIU polls never interleave.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Open creates a fresh adapter (<c>adapter</c> factory), connects it and attaches it to the command station;
/// close disconnects and disposes it (idempotent). No bytes are exchanged during open.</item>
/// <item>An adapter failure (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>, <see cref="AdapterException"/>,
/// anywhere in the exception chain) or a queue <see cref="TimeoutException"/> (command station not answering) fails that
/// command and faults the connection. A command-station error reply (<see cref="NceCommandException"/>) fails only that command.
/// Both raise <see cref="CommandFailed"/>; the caller gets the original exception.</item>
/// <item>A failure is only reported as a fault if it belongs to the current open (generation counter), so a work item
/// stuck across a fast reconnect cannot fault the fresh connection. Caveat: such an item can still fail its own caller.</item>
/// <item>On Faulted or Disconnected the AIU readings are forgotten: <see cref="GetSensor"/> returns null until the first
/// poll after reconnecting, which reports every pin.</item>
/// <item>Options: <c>aiuAllowedCabs</c> (e.g. <c>"4-10"</c> or <c>"4-10,12"</c>; default 1–63) restricts AIU poller cabs.</item>
/// <item><see cref="ConnectionConfig.StopOnDisconnect"/>: on disconnect every loco commanded through this connection
/// (keyed by address and address type) gets a priority emergency stop.</item>
/// </list>
/// </remarks>
public sealed partial class NceConnection : ConnectionBase {
    public const int MaxSpeed = 126;
    public const int MaxFunction = 28;
    public const int MinCab = 1;
    public const int MaxCab = 63;

    private readonly Func<IAdapter> _adapterFactory;
    private readonly ICommandStation _station;
    private readonly Lock _sync = new();
    private readonly List<AiuPoller> _aiuPollers = [];
    private readonly Dictionary<(int Address, DCCAddressType Type), LocoState> _locos = new();
    private IAdapter? _adapter;
    private int _generation;

    /// <summary>Test seam: supply the command station and the adapter to open.</summary>
    public NceConnection(ConnectionConfig config, ILogger logger, Func<ICommandStation> station,
                         Func<IAdapter> adapter, TimeProvider? time = null) : base(config, logger, time) {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(adapter);
        _adapterFactory = adapter;
        _station = station() ?? throw new ArgumentException("Command station factory returned null.", nameof(station));

        RegisterService<IPowerService>(this);
        RegisterService<IThrottleService>(this);
        RegisterService<ITurnoutService>(this);
        RegisterService<ILightService>(this);
        RegisterService<ISignalService>(this);
        RegisterService<ISensorService>(this);
        RegisterService<IProgrammingService>(this);

        var allowedSpec = Option(config, "aiuAllowedCabs");
        var allowed = ParseAllowedCabs(allowedSpec);
        foreach (var poll in config.Pollers.Where(p => string.Equals(p.Type, "AIU", StringComparison.OrdinalIgnoreCase))) {
            if (!allowed.Contains(poll.Cab)) {
                throw new ArgumentException(
                    $"AIU cab {poll.Cab} is not allowed on connection '{config.Name}' (allowed: {(string.IsNullOrWhiteSpace(allowedSpec) ? $"{MinCab}-{MaxCab}" : allowedSpec.Trim())})",
                    nameof(config));
            }
            var cab = poll.Cab;
            var poller = new AiuPoller(cab, ct => ReadAiuAsync(cab, ct), Raise, config.Name, logger);
            _aiuPollers.Add(poller);
            AddPoller($"AIU cab {cab}", TimeSpan.FromMilliseconds(poll.IntervalMs), poller.PollAsync);
        }
        // On loss the AIU readings may be stale: forget them, so GetSensor is null until the first poll after reconnecting
        // (which reports every pin). Raised inside the base lock: Reset only takes the poller's own short lock.
        if (_aiuPollers.Count > 0) {
            EventRaised += (_, e) => {
                if (e is ConnectionStateChanged { State: ConnectionState.Faulted or ConnectionState.Disconnected }) ResetAiuPollers();
            };
        }
    }

    // ---- lifecycle ---------------------------------------------------------------------------

    protected override Task OpenAsync(CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        ResetAiuPollers(); // nothing from before this open is current; the first poll reports every pin
        var adapter = _adapterFactory();
        try {
            adapter.Connect();
        } catch {
            Release(adapter);
            throw;
        }
        lock (_sync) {
            _adapter = adapter;
            _station.Adapter = adapter;
            _generation++;
        }
        Logger.Information("NCE {Connection} opened ({Adapter})", Name, adapter.GetType().Name);
        PutMainBackIfOwed();
        return Task.CompletedTask;
    }

    protected override Task CloseAsync(CancellationToken ct) {
        IAdapter? adapter;
        lock (_sync) {
            adapter = _adapter;
            _adapter = null;
        }
        if (adapter is not null) Release(adapter);
        return Task.CompletedTask;
    }

    protected override async Task OnStoppingAsync(CancellationToken ct) {
        if (!Config.StopOnDisconnect) return;
        DCCAddress[] locos;
        lock (_sync) locos = _locos.Values.Select(l => l.Address).ToArray();
        foreach (var loco in locos) {
            try {
                await EmergencyStopAsync(loco, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Warning(ex, "NCE {Connection}: stop-on-disconnect e-stop for loco {Loco} failed", Name, loco.Address);
            }
        }
    }

    private void ResetAiuPollers() {
        foreach (var poller in _aiuPollers) poller.Reset();
    }

    private void Release(IAdapter adapter) {
        try {
            adapter.Disconnect();
        } catch (Exception ex) {
            Logger.Warning(ex, "NCE {Connection}: adapter disconnect failed", Name);
        }
        try {
            adapter.Dispose();
        } catch (Exception ex) {
            Logger.Warning(ex, "NCE {Connection}: adapter dispose failed", Name);
        }
    }

    // ---- command execution -------------------------------------------------------------------

    /// <summary>
    /// Runs <paramref name="send"/> on the queue worker. A failed result throws <see cref="NceCommandException"/>;
    /// <paramref name="onSuccess"/> runs inside the queue item (so events are raised in command order).
    /// </summary>
    private async Task<ICmdResult> RunCommandAsync(string description, Func<ICommandStation, ICmdResult> send,
                                                   Action<ICmdResult>? onSuccess = null, bool priority = false,
                                                   bool reportFailure = true, CancellationToken ct = default) {
        int generation;
        lock (_sync) generation = _generation;
        try {
            return await Queue.RunAsync(description, () => {
                var result = send(_station);
                if (!result.Success) throw new NceCommandException(description, result.Message);
                onSuccess?.Invoke(result);
                return result;
            }, priority, ct).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not (OperationCanceledException or ConnectionUnavailableException or ObjectDisposedException)) {
            if (IsAdapterFailure(ex)) {
                bool current;
                lock (_sync) current = generation == _generation;
                if (current) ReportFault(ex);
                else Logger.Warning(ex, "NCE {Connection}: '{Command}' failed after a reconnect; not faulting the new connection", Name, description);
            }
            if (reportFailure) Raise(new CommandFailed(Name, description, ex.Message));
            throw;
        }
    }

    private async Task<byte[]> ReadAiuAsync(int cab, CancellationToken ct) {
        var result = await RunCommandAsync($"AIU read cab {cab}", station => {
            var cmd = Create<ICmdAiuRead>(station);
            cmd.Cab = (byte)cab;
            return cmd.Execute();
        }, reportFailure: false, ct: ct).ConfigureAwait(false);
        return result.Data;
    }

    private static T Create<T>(ICommandStation station) where T : class, DCCRailway.Controller.Actions.ICommand =>
        station.CreateCommand<T>() ?? throw new ControllerException($"Command station does not support {typeof(T).Name}.");

    /// <summary>The adapter (or the command station behind it) is gone: fault and reconnect.</summary>
    internal static bool IsAdapterFailure(Exception ex) {
        for (var e = ex; e is not null; e = e.InnerException) {
            if (e is IOException or UnauthorizedAccessException or TimeoutException or AdapterException) return true;
        }
        return false;
    }

    // ---- options -----------------------------------------------------------------------------

    private static string? Option(ConnectionConfig config, string key) =>
        config.Options.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>Parses <c>"4-10"</c>, <c>"4-10,12"</c> etc. into cab numbers (1..63). Null/blank = all.</summary>
    public static HashSet<int> ParseAllowedCabs(string? spec) {
        if (string.IsNullOrWhiteSpace(spec)) return Enumerable.Range(MinCab, MaxCab - MinCab + 1).ToHashSet();
        var cabs = new HashSet<int>();
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            var bounds = part.Split('-', StringSplitOptions.TrimEntries);
            if (bounds.Length is < 1 or > 2
                || !int.TryParse(bounds[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var from)
                || !int.TryParse(bounds[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var to)
                || from < MinCab || to > MaxCab || from > to) {
                throw new ArgumentException($"NCE option 'aiuAllowedCabs' entry '{part}' must be a cab or range within {MinCab}-{MaxCab}.", nameof(spec));
            }
            for (var cab = from; cab <= to; cab++) cabs.Add(cab);
        }
        return cabs;
    }

    private sealed class LocoState(DCCAddress address) {
        public DCCAddress Address { get; set; } = address;
        public int Speed;
        public DCCDirection Direction = DCCDirection.Forward;
        public readonly bool[] Functions = new bool[MaxFunction + 1];
    }
}
