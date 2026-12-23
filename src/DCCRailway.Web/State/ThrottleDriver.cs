using DCCRailway.Client;
using DCCRailway.Service;
using DCCRailway.Web.Components;
using Microsoft.Extensions.Logging;

namespace DCCRailway.Web.State;

/// <summary>
/// One throttle's session on the server. It opens the session, beats for it on a timer, takes the loco, and sends every command
/// through it (never the sessionless loco commands). When the server no longer has the session (it lapsed: the phone slept, or
/// the network dropped for longer than the grace), the driver opens a new one, takes the loco again and says why it stopped in
/// <see cref="Notice"/>; it never sets the loco moving on its own. Disposing it ends the session.
/// </summary>
public sealed class ThrottleDriver(RailwaySession session, TimeProvider time, ILogger<ThrottleDriver> logger) : IAsyncDisposable {
    /// <summary>Why the loco stopped, with its label: shown until the user's next command.</summary>
    public const string NoticeFormat = "The server stopped {0}: this throttle did not answer for 3 seconds. It has the loco again; set a speed to drive on.";

    /// <summary>Why the loco was let go of, when the session was ended from another screen (End, on Connections).</summary>
    public const string EndedNotice = "This throttle was ended from another screen, and its loco let go. Pick a loco to drive again.";

    /// <summary>The start of the server's message for a session it does not have (see <c>NoSessionException</c>).</summary>
    private const string NoSessionText = "no throttle session";

    private ITimer? _timer;
    private int _beating; // 1 while a beat is out: a tick then does nothing
    private bool _disposed;

    // The switch to a new session (a rename or a recovery) under way or last made: switches run one after another, and a
    // command waits for the one under way, so it goes to the session that holds the loco.
    private Task _switch = Task.CompletedTask;

    /// <summary>The name the session shows to others.</summary>
    public string Name { get; private set; } = "";

    /// <summary>The open session's id; null before it opens.</summary>
    public string? SessionId { get; private set; }

    /// <summary>The loco the session holds; null for none.</summary>
    public string? Loco { get; private set; }

    /// <summary>Why the loco stopped, after the server lost the session; null otherwise.</summary>
    public string? Notice { get; private set; }

    /// <summary>
    /// The session was ended from another screen: no session, no loco, no beat, until the user picks a loco (which opens a new
    /// one). Unlike a lapse, nothing is taken back on its own: whoever ended it meant it.
    /// </summary>
    public bool Ended { get; private set; }

    /// <summary>Raised when <see cref="SessionId"/>, <see cref="Loco"/>, <see cref="Notice"/> or <see cref="Ended"/> changed.</summary>
    public event Action? Changed;

    /// <summary>Opens the session named <paramref name="name"/> and starts beating for it.</summary>
    public async Task StartAsync(string name) {
        Name = name;
        var (id, interval) = await OpenAsync().ConfigureAwait(false);
        SessionId = id;
        Changed?.Invoke();
        BeatEvery(interval);
    }

    private void BeatEvery(TimeSpan interval) {
        _timer?.Dispose();
        _timer = time.CreateTimer(_ => _ = BeatAsync(), null, interval, interval);
    }

    /// <summary>Shows <paramref name="name"/> from now on: a new session takes the loco before the old one ends, so it never stops.</summary>
    /// <remarks>If the new session cannot take the loco, it is ended and the old one is kept, still holding it.</remarks>
    public Task RenameAsync(string name) => SwitchAsync(async () => {
        if (Ended) { // no session to rename: the next one opens with this name
            Name = name;
            return;
        }
        var old = SessionId;
        var was = Name;
        Name = name;
        try {
            await ReplaceAsync().ConfigureAwait(false);
        } catch {
            Name = was;
            throw;
        }
        if (old is not null) await EndQuietlyAsync(old).ConfigureAwait(false);
    });

    /// <summary>Takes <paramref name="loco"/>, letting go of the one held first.</summary>
    public async Task TakeAsync(string loco) {
        if (Loco == loco) return;
        if (Ended) await ReopenAsync().ConfigureAwait(false);
        if (Loco is not null) await ReleaseAsync().ConfigureAwait(false);
        await WithSessionAsync(id => ServerAsync(s => s.TakeLocoAsync(id, loco, CancellationToken.None))).ConfigureAwait(false);
        Loco = loco;
        Notice = null;
        Changed?.Invoke();
    }

    /// <summary>Lets go of the loco: the server stops it unless another session holds it.</summary>
    /// <remarks>A release that does not reach the server (the link is down) throws and keeps the loco, which the session still holds.</remarks>
    public async Task ReleaseAsync() {
        if (Loco is not { } loco) return;
        await SettledAsync().ConfigureAwait(false);
        try {
            await ServerAsync(s => s.ReleaseLocoAsync(SessionId!, loco, CancellationToken.None)).ConfigureAwait(false);
        } catch (UnknownEntityException ex) when (ex.Message.StartsWith(NoSessionText, StringComparison.Ordinal)) {
            // the session lapsed: the loco was let go of already
        }
        Loco = null;
        Notice = null;
        Changed?.Invoke();
    }

    public Task SpeedAsync(int speed, string? direction) =>
        CommandAsync((s, id, loco) => s.ThrottleSpeedAsync(id, loco, speed, direction, CancellationToken.None));

    /// <summary>The diesel cab (R7c): has the server ease the loco to <paramref name="speed"/> with momentum 0–10 and a brake position.</summary>
    public Task DriveAsync(int speed, string? direction, int momentum, string brake) =>
        CommandAsync((s, id, loco) => s.ThrottleDriveAsync(id, loco, speed, direction, momentum, brake, CancellationToken.None));

    public Task FunctionAsync(int number, bool on) =>
        CommandAsync((s, id, loco) => s.ThrottleFunctionAsync(id, loco, number, on, CancellationToken.None));

    public Task StopAsync() => CommandAsync((s, id, loco) => s.ThrottleStopAsync(id, loco, CancellationToken.None));

    public async ValueTask DisposeAsync() {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        if (SessionId is { } id) await EndQuietlyAsync(id).ConfigureAwait(false);
    }

    // ---- the session

    /// <summary>Opens a session named <see cref="Name"/>: its id, and how often to beat for it.</summary>
    private async Task<(string Id, TimeSpan Interval)> OpenAsync() {
        string? id = null;
        var interval = TimeSpan.FromSeconds(1);
        await ServerAsync(async s => {
            var reply = await s.OpenThrottleAsync(Name, CancellationToken.None).ConfigureAwait(false);
            id = reply.Session;
            interval = TimeSpan.FromMilliseconds(reply.HeartbeatMs);
        }).ConfigureAwait(false);
        return (id!, interval);
    }

    /// <summary>
    /// Opens a new session and has it take the loco; only then does it become <see cref="SessionId"/>. A take that fails ends
    /// the new session and throws, so the driver never beats for a session that does not hold its loco. A loco gone from the
    /// layout is let go of rather than failing the switch.
    /// </summary>
    private async Task ReplaceAsync() {
        var (id, _) = await OpenAsync().ConfigureAwait(false);
        if (Loco is { } loco) {
            try {
                await ServerAsync(s => s.TakeLocoAsync(id, loco, CancellationToken.None)).ConfigureAwait(false);
            } catch (UnknownEntityException ex) when (!ex.Message.StartsWith(NoSessionText, StringComparison.Ordinal)) {
                Loco = null; // removed from the layout: nothing to hold
            } catch {
                await EndQuietlyAsync(id).ConfigureAwait(false);
                throw;
            }
        }
        SessionId = id;
        Changed?.Invoke();
    }

    /// <summary>Runs <paramref name="change"/> after the switch under way, if any; a command meanwhile waits for it.</summary>
    private Task SwitchAsync(Func<Task> change) {
        var previous = _switch;
        var next = AfterAsync(previous, change);
        _switch = next;
        return next;

        static async Task AfterAsync(Task previous, Func<Task> change) {
            try {
                await previous.ConfigureAwait(false);
            } catch {
                // the switch before failed: its caller was told
            }
            await change().ConfigureAwait(false);
        }
    }

    /// <summary>Waits for the switch under way, if any, whatever its outcome.</summary>
    private async Task SettledAsync() {
        try {
            await _switch.ConfigureAwait(false);
        } catch {
            // its caller was told
        }
    }

    private async Task BeatAsync() {
        if (_disposed || SessionId is not { } id || Interlocked.Exchange(ref _beating, 1) == 1) return;
        try {
            var alive = true;
            await ServerAsync(async s => alive = await s.ThrottleHeartbeatAsync(id, CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
            if (!alive && !_disposed) await RecoverAsync(id).ConfigureAwait(false);
        } catch (ThrottleEndedException) {
            await EndedAsync(id).ConfigureAwait(false);
        } catch (Exception ex) {
            // The link is down or the server busy: the next tick tries again, and the server's grace allows for a lost beat.
            logger.LogWarning("Throttle {Name}: a heartbeat failed: {Reason}", Name, ex.Message);
        } finally {
            Volatile.Write(ref _beating, 0);
        }
    }

    /// <summary>
    /// The server lost session <paramref name="lapsed"/>: a new one, holding the loco again, and why it stopped. A beat and a
    /// command that both find it gone share one recovery: the second finds the session already replaced and does nothing.
    /// </summary>
    private Task RecoverAsync(string lapsed) => SwitchAsync(async () => {
        if (SessionId != lapsed || _disposed) return; // replaced already, by another recovery or a rename
        await ReplaceAsync().ConfigureAwait(false);
        if (Loco is { } loco) Notice = string.Format(System.Globalization.CultureInfo.InvariantCulture, NoticeFormat, Label(loco));
        Changed?.Invoke();
    });

    /// <summary>Session <paramref name="ended"/> was ended from another screen: stop beating, let go of the loco, say so.</summary>
    private Task EndedAsync(string ended) => SwitchAsync(() => {
        if (SessionId != ended || _disposed) return Task.CompletedTask; // replaced already
        _timer?.Dispose();
        _timer = null;
        SessionId = null;
        Loco = null;
        Ended = true;
        Notice = EndedNotice;
        Changed?.Invoke();
        return Task.CompletedTask;
    });

    /// <summary>After an end, a new session (the user picked a loco), beating again.</summary>
    private Task ReopenAsync() => SwitchAsync(async () => {
        if (!Ended || _disposed) return;
        var (id, interval) = await OpenAsync().ConfigureAwait(false);
        SessionId = id;
        Ended = false;
        Notice = null;
        BeatEvery(interval);
        Changed?.Invoke();
    });

    /// <summary>
    /// A command for the held loco; one that finds the session gone recovers it and is sent once more. One that finds it ended
    /// lets go and says so (<see cref="EndedNotice"/>) rather than fail.
    /// </summary>
    private async Task CommandAsync(Func<IRailwayServer, string, string, Task> command) {
        if (Loco is not { } loco) throw new InvalidOperationException("this throttle has no loco");
        try {
            await WithSessionAsync(id => ServerAsync(s => command(s, id, loco))).ConfigureAwait(false);
        } catch (ThrottleEndedException) {
            return;
        }
        if (Notice is not null) {
            Notice = null; // the user acted, after any recovery: the loco does what they asked
            Changed?.Invoke();
        }
    }

    /// <summary>Runs <paramref name="call"/> with the session; when the server no longer has it, recovers once and runs it again.</summary>
    /// <remarks>A session a rename replaced while the call was out is not a lapse: the call is sent again on the new one.</remarks>
    private async Task WithSessionAsync(Func<string, Task> call) {
        await SettledAsync().ConfigureAwait(false);
        var id = SessionId ?? throw new InvalidOperationException("the throttle has not started");
        try {
            await call(id).ConfigureAwait(false);
        } catch (UnknownEntityException ex) when (ex.Message.StartsWith(NoSessionText, StringComparison.Ordinal)) {
            await RecoverAsync(id).ConfigureAwait(false);
            await call(SessionId!).ConfigureAwait(false);
        } catch (ThrottleEndedException) {
            // A rename ends the old session once the new one holds the loco: a call that was out on the old one goes again on the new.
            await SettledAsync().ConfigureAwait(false);
            if (SessionId is { } now && now != id && !Ended) {
                await call(now).ConfigureAwait(false);
                return;
            }
            await EndedAsync(id).ConfigureAwait(false);
            throw;
        }
    }

    private async Task EndQuietlyAsync(string id) {
        try {
            await ServerAsync(s => s.EndThrottleAsync(id, CancellationToken.None)).ConfigureAwait(false);
        } catch (Exception ex) {
            logger.LogWarning("Throttle {Name}: could not end its session: {Reason}", Name, ex.Message);
        }
    }

    private Task ServerAsync(Func<IRailwayServer, Task> call) =>
        session.RunAsync(c => c is IRailwayServer server ? call(server) : throw new InvalidOperationException("a throttle needs the server"));

    private string Label(string loco) {
        var name = session.State is { } state ? Chips.Snapshot(state)?.Config.Locos.FirstOrDefault(l => l.Id == loco)?.Name : null;
        return Chips.Label(loco, name);
    }
}
