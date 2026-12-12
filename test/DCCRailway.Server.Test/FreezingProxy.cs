using System.Net;
using System.Net.Sockets;

namespace DCCRailway.Server.Test;

/// <summary>
/// A TCP relay in front of a server that can freeze: it stops passing bytes either way but keeps every connection open, as
/// a server that lost power or network does when no FIN reaches the client. Thawing closes the frozen connections and relays again.
/// </summary>
public sealed class FreezingProxy : IAsyncDisposable {
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly IPEndPoint _target;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly List<TcpClient> _connections = [];
    private TaskCompletionSource _thawed = Thawed();
    private readonly Task _accepting;

    public FreezingProxy(Uri target) {
        _target = new IPEndPoint(IPAddress.Parse(target.Host), target.Port);
        _listener.Start();
        Address = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/");
        _accepting = AcceptAsync();
    }

    /// <summary>Where clients connect.</summary>
    public Uri Address { get; }

    /// <summary>Stops relaying; every connection, old and new, stays open and silent.</summary>
    public void Freeze() {
        lock (_gate) _thawed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Closes the frozen connections and relays again.</summary>
    public void Thaw() {
        TcpClient[] frozen;
        TaskCompletionSource thawed;
        lock (_gate) {
            frozen = [.. _connections];
            _connections.Clear();
            thawed = _thawed;
        }
        foreach (var c in frozen) c.Dispose();
        thawed.TrySetResult();
    }

    private static TaskCompletionSource Thawed() {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        done.SetResult();
        return done;
    }

    private Task Gate() {
        lock (_gate) return _thawed.Task;
    }

    private async Task AcceptAsync() {
        try {
            while (true) {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = RelayAsync(client);
            }
        } catch (Exception) {
            // stopped
        }
    }

    private async Task RelayAsync(TcpClient client) {
        await Gate().WaitAsync(_stop.Token);
        var server = new TcpClient();
        lock (_gate) {
            _connections.Add(client);
            _connections.Add(server);
        }
        try {
            await server.ConnectAsync(_target, _stop.Token);
            await Task.WhenAny(PumpAsync(client.GetStream(), server.GetStream()), PumpAsync(server.GetStream(), client.GetStream()));
        } catch (Exception) {
            // a side closed
        } finally {
            client.Dispose();
            server.Dispose();
        }
    }

    /// <summary>Copies until either side closes; holds each chunk while frozen.</summary>
    private async Task PumpAsync(Stream from, Stream to) {
        var buffer = new byte[16 * 1024];
        try {
            while (true) {
                var n = await from.ReadAsync(buffer, _stop.Token);
                if (n == 0) return;
                await Gate().WaitAsync(_stop.Token);
                await to.WriteAsync(buffer.AsMemory(0, n), _stop.Token);
            }
        } catch (Exception) {
            // closed
        }
    }

    public async ValueTask DisposeAsync() {
        await _stop.CancelAsync();
        _listener.Stop();
        Thaw();
        try {
            await _accepting;
        } catch (Exception) {
            // stopped
        }
    }
}
