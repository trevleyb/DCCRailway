using System;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.NCE.Api;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>
/// A packet analyser on a serial port: it listens only. After opening it sends the set-up (hex lines, accessory, loco and signal
/// packets, no idle or reset packets), each command <see cref="SetUpRepeats"/> times <see cref="SetUpGap"/> apart because the
/// analyser takes a command only once it has seen it several times; it is connected before that ends. Then every <see cref="ListenEvery"/> it reads what has
/// arrived and raises what <see cref="PacketHearing"/> makes of it. A port that fails to read faults the connection; what was
/// heard is forgotten on every open, so the first packet of each kind after a loss is raised again.
/// </summary>
public sealed class NcePacketAnalyserConnection : ConnectionBase {
    public const int SetUpRepeats = 20;
    public static readonly TimeSpan SetUpGap = TimeSpan.FromMilliseconds(50);
    public static readonly TimeSpan ListenEvery = TimeSpan.FromMilliseconds(50);

    /// <summary>H2: hex lines; A+ accessory packets; I- no idle packets; L+ loco packets; R- no reset packets; S+ signal packets.</summary>
    public static readonly string[] SetUp = ["H2", "A+", "I-", "L+", "R-", "S+"];

    private readonly Func<IAnalyserPort> _portFactory;
    private readonly PacketHearing _hearing;
    private readonly Lock _sync = new();
    private IAnalyserPort? _port;
    private CancellationTokenSource? _setUp;

    public NcePacketAnalyserConnection(ConnectionConfig config, ILogger logger, Func<IAnalyserPort> port, TimeProvider? time = null)
        : base(config, logger, time, NcePacketAnalyserSettings.Read(config).AnswerTime) {
        ArgumentNullException.ThrowIfNull(port);
        _portFactory = port;
        _hearing = new PacketHearing(config.Name);
        AddPoller("listen", ListenEvery, ListenAsync);
    }

    protected override Task OpenAsync(CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        lock (_sync) _hearing.Reset();
        var port = _portFactory();
        try {
            port.Open();
        } catch {
            port.Dispose();
            throw;
        }
        var setUp = new CancellationTokenSource();
        lock (_sync) {
            _port = port;
            _setUp = setUp;
        }
        // The set-up takes seconds (each command repeated): connected now, so neither the server's start nor a connection test
        // waits for it. What arrives meanwhile is read as usual; anything that is not a packet is ignored.
        _ = SendSetUpAsync(port, setUp.Token);
        Logger.Information("Packet analyser {Connection} opened", Name);
        return Task.CompletedTask;
    }

    private async Task SendSetUpAsync(IAnalyserPort port, CancellationToken ct) {
        try {
            foreach (var command in SetUp) {
                for (var i = 0; i < SetUpRepeats; i++) {
                    port.Write(command);
                    await Task.Delay(SetUpGap, Time, ct).ConfigureAwait(false);
                }
            }
        } catch (OperationCanceledException) {
            // closed while setting up
        } catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or UnauthorizedAccessException or ObjectDisposedException) {
            bool current;
            lock (_sync) current = ReferenceEquals(port, _port);
            if (current) ReportFault(ex);
        }
    }

    protected override Task CloseAsync(CancellationToken ct) {
        IAnalyserPort? port;
        CancellationTokenSource? setUp;
        lock (_sync) {
            port = _port;
            _port = null;
            setUp = _setUp;
            _setUp = null;
        }
        setUp?.Cancel();
        setUp?.Dispose();
        port?.Dispose();
        return Task.CompletedTask;
    }

    private Task ListenAsync(CancellationToken ct) {
        IAnalyserPort? port;
        lock (_sync) port = _port;
        if (port is null) return Task.CompletedTask;
        try {
            var text = port.ReadAvailable();
            if (text.Length == 0) return Task.CompletedTask;
            System.Collections.Generic.IReadOnlyList<Controller.Connections.Events.RailwayEvent> heard;
            lock (_sync) heard = _hearing.Take(text);
            foreach (var e in heard) Raise(e);
        } catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or UnauthorizedAccessException) {
            ReportFault(ex);
        }
        return Task.CompletedTask;
    }
}
