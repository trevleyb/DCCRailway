using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Plugins;
using Serilog;

namespace DCCRailway.Controller.Connections.Links;

/// <summary>Cuts a command station's bytes into its messages: bytes go in as they arrive, whole messages come out.</summary>
public interface IFramer<out TMessage> {
    IEnumerable<TMessage> Push(ReadOnlySpan<byte> bytes);

    /// <summary>Forgets a part message (the link was opened again).</summary>
    void Reset();
}

/// <summary>
/// A connection to a command station that talks over one byte stream (a serial port or TCP), sending when it likes and
/// hearing what the station says when it likes: what the DCC-EX, LocoNet, XpressNet, ECoS and Märklin connections share.
/// Opening opens the stream and starts reading; every message read goes to <see cref="OnMessage"/>, after any
/// <see cref="RequestAsync"/> waiting for it has been answered. The stream ending, or failing, faults the connection, and
/// <see cref="ConnectionBase"/> opens it again. Sends are one at a time.
/// </summary>
public abstract class StreamConnection<TMessage> : ConnectionBase, IConnectionCheck where TMessage : class {
    private readonly Func<CancellationToken, Task<Stream>> _open;
    private readonly IFramer<TMessage> _framer;
    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly Lock _gate = new();
    private readonly List<Waiter> _waiters = [];
    private Stream? _stream;
    private CancellationTokenSource? _reading;
    private Task _readTask = Task.CompletedTask;

    protected StreamConnection(ConnectionConfig config, ILogger logger, Func<CancellationToken, Task<Stream>> open, IFramer<TMessage> framer,
                               TimeSpan answerTime, TimeProvider? time = null) : base(config, logger, time, answerTime) {
        _open = open ?? throw new ArgumentNullException(nameof(open));
        _framer = framer ?? throw new ArgumentNullException(nameof(framer));
        AnswerTime = answerTime;
    }

    /// <summary>How long the station has to answer a request.</summary>
    protected TimeSpan AnswerTime { get; }

    /// <summary>What the station is called in messages ("the DCC-EX").</summary>
    protected abstract string Station { get; }

    /// <summary>A message from the station, on the reading task: keep it short, and never wait on the station here.</summary>
    protected abstract void OnMessage(TMessage message);

    /// <summary>After the stream opens and reading has started: ask the station's state, start its reports. A throw fails the open.</summary>
    protected virtual Task OnOpenedAsync(CancellationToken ct) => Task.CompletedTask;

    public abstract Task<string> VersionAsync(CancellationToken ct = default);

    public async Task<string> CheckAsync(CancellationToken ct = default) => $"the command station answered ({await VersionAsync(ct).ConfigureAwait(false)})";

    protected sealed override async Task OpenAsync(CancellationToken ct) {
        var stream = await _open(ct).ConfigureAwait(false);
        var reading = new CancellationTokenSource();
        lock (_gate) {
            _framer.Reset();
            _stream = stream;
            _reading = reading;
        }
        _readTask = Task.Run(() => ReadAsync(stream, reading.Token), CancellationToken.None);
        await OnOpenedAsync(ct).ConfigureAwait(false);
    }

    protected sealed override async Task CloseAsync(CancellationToken ct) {
        Stream? stream;
        CancellationTokenSource? reading;
        lock (_gate) {
            (stream, _stream) = (_stream, null);
            (reading, _reading) = (_reading, null);
        }
        reading?.Cancel();
        if (stream is not null) await stream.DisposeAsync().ConfigureAwait(false);
        try {
            await _readTask.ConfigureAwait(false);
        } catch (Exception ex) {
            Logger.Debug(ex, "Connection {Connection}: reading ended", Name);
        }
        reading?.Dispose();
        FailWaiters(new ConnectionUnavailableException(Name, State, "the link was closed"));
    }

    /// <summary>Sends <paramref name="bytes"/>.</summary>
    /// <exception cref="ConnectionUnavailableException">not connected.</exception>
    protected async Task SendAsync(byte[] bytes, CancellationToken ct = default) {
        await _send.WaitAsync(ct).ConfigureAwait(false);
        try {
            Stream stream;
            // Only while connecting (the station's state is asked then) or connected: a link that failed keeps its stream
            // until the reconnect loop closes it, and nothing more is sent down it.
            lock (_gate) {
                if (_stream is null || State is not (ConnectionState.Connected or ConnectionState.Connecting)) throw new ConnectionUnavailableException(Name, State);
                stream = _stream;
            }
            try {
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            } catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) {
                ReportFault(new IOException($"{Station} link failed: {ex.Message}", ex));
                throw new ConnectionUnavailableException(Name, State, ex.Message);
            }
        } finally {
            _send.Release();
        }
    }

    /// <summary>
    /// Sends <paramref name="bytes"/> (none: only waits) and waits for the first message <paramref name="answers"/> picks.
    /// </summary>
    /// <exception cref="PluginRefusedException">no answer within <see cref="AnswerTime"/> (or <paramref name="wait"/>).</exception>
    protected async Task<TMessage> RequestAsync(byte[]? bytes, Func<TMessage, bool> answers, string what, CancellationToken ct = default, TimeSpan? wait = null) {
        var waiter = new Waiter(answers);
        lock (_gate) _waiters.Add(waiter);
        try {
            if (bytes is { Length: > 0 }) await SendAsync(bytes, ct).ConfigureAwait(false);
            try {
                return await waiter.Answer.Task.WaitAsync(wait ?? AnswerTime, Time, ct).ConfigureAwait(false);
            } catch (TimeoutException) {
                throw new PluginRefusedException($"{Station} did not answer {what}");
            }
        } finally {
            lock (_gate) _waiters.Remove(waiter);
        }
    }

    private async Task ReadAsync(Stream stream, CancellationToken ct) {
        var buffer = new byte[4096];
        try {
            while (!ct.IsCancellationRequested) {
                var n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (n == 0) throw new IOException($"{Station} closed the link");
                List<TMessage> messages;
                lock (_gate) messages = [.. _framer.Push(buffer.AsSpan(0, n))];
                foreach (var message in messages) Deliver(message);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
        } catch (Exception ex) when (!ct.IsCancellationRequested) {
            ReportFault(ex is IOException ? ex : new IOException($"{Station} link failed: {ex.Message}", ex));
        } catch (Exception) {
            // closing: the stream was disposed under the read
        }
    }

    private void Deliver(TMessage message) {
        Waiter[] waiting;
        lock (_gate) waiting = [.. _waiters];
        foreach (var w in waiting) {
            bool match;
            try { match = w.Answers(message); } catch { match = false; }
            if (match && w.Answer.TrySetResult(message)) break;
        }
        try {
            OnMessage(message);
        } catch (Exception ex) {
            Logger.Error(ex, "Connection {Connection}: a message from {Station} could not be handled", Name, Station);
        }
    }

    private void FailWaiters(Exception reason) {
        Waiter[] waiting;
        lock (_gate) waiting = [.. _waiters];
        foreach (var w in waiting) w.Answer.TrySetException(reason);
    }

    private sealed class Waiter(Func<TMessage, bool> answers) {
        public Func<TMessage, bool> Answers { get; } = answers;
        public TaskCompletionSource<TMessage> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
