using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DCCRailway.Client;
using DCCRailway.Service.Api;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DCCRailway.Web.State;

/// <summary>Where the session is: what the shell shows.</summary>
public enum SessionStatus {
    /// <summary>Not yet known: asking the server.</summary>
    Starting,
    /// <summary>The server wants a token and has none it accepts: the sign-in page.</summary>
    NeedsToken,
    /// <summary>Connected: <see cref="RailwaySession.State"/> is the railway.</summary>
    Ready,
    /// <summary>The server did not answer; it is asked again every <see cref="RailwaySession.RetryInterval"/>.</summary>
    ServerUnreachable
}

/// <summary>
/// The web app's sign-in and the connection it owns. It asks the server whether a token is needed (<c>GET api/auth</c>), checks
/// the stored or entered token with one authorised call (<c>GET api/state</c>: a browser's WebSocket cannot report a 401, so the
/// connect cannot be relied on to say the token is wrong), connects, and keeps the token in an <see cref="ITokenStore"/>.
/// </summary>
/// <remarks>
/// <para>A refused token (on that check, on connect, on a command run through <see cref="RunAsync"/>, or on the check made every
/// <see cref="TokenCheckInterval"/> while the link is lost, which is all a browser sees when the server's token was changed) is
/// forgotten, the railway is let go, and the session goes back to <see cref="SessionStatus.NeedsToken"/> saying
/// <see cref="RefusedText"/>.</para>
/// <para>It continues on the caller's synchronisation context (Blazor's), so <see cref="Changed"/> and the state's watchers run
/// there: no <c>ConfigureAwait(false)</c> here.</para>
/// </remarks>
public sealed class RailwaySession : IAsyncDisposable {
    /// <summary>The message when the server refuses the token.</summary>
    public const string RefusedText = "That token was not accepted";

    /// <summary>The message while the server cannot be reached.</summary>
    public const string UnreachableText = "Cannot reach the server. Trying again.";

    private readonly Uri _server;
    private readonly ITokenStore _tokens;
    private readonly Func<Uri, string?, CancellationToken, Task<IRailwayControl>> _connect;
    private readonly HttpClient _http;
    private readonly ILogger<RailwayState>? _stateLogger;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private CancellationTokenSource _run = new(); // the attempt now running and the link's token check; replaced by each new one
    private Live? _live;
    private SessionStatus _status = SessionStatus.Starting;
    private string? _message;
    private bool _started;
    private bool _disposed;

    /// <param name="server">The server's address (the page's origin, in the app).</param>
    /// <param name="tokens">Where the token is kept.</param>
    /// <param name="connect">Connects to a server with a token (or none): <see cref="RailwayApiClient.ConnectAsync"/>, in the app.
    /// The control it gives is the session's, disposed when the session lets it go.</param>
    /// <param name="http">For the session's own two requests; the caller's, not disposed.</param>
    /// <param name="stateLogger">Given to each <see cref="RailwayState"/>.</param>
    /// <param name="logger">Where the session logs (never the token).</param>
    public RailwaySession(Uri server, ITokenStore tokens, Func<Uri, string?, CancellationToken, Task<IRailwayControl>> connect, HttpClient http,
                          ILogger<RailwayState>? stateLogger = null, ILogger<RailwaySession>? logger = null) {
        ArgumentNullException.ThrowIfNull(server);
        _server = server.AbsoluteUri.EndsWith('/') ? server : new Uri(server.AbsoluteUri + "/");
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _stateLogger = stateLogger;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>How often an unreachable server is asked again.</summary>
    public TimeSpan RetryInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How often, while the link is lost, the token is checked again.</summary>
    public TimeSpan TokenCheckInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The longest one of the session's own requests waits for its answer; after it the server is unreachable.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public SessionStatus Status {
        get { lock (_gate) return _status; }
    }

    /// <summary>What to tell the user: <see cref="RefusedText"/> or <see cref="UnreachableText"/>; null when there is nothing to say.</summary>
    public string? Message {
        get { lock (_gate) return _message; }
    }

    /// <summary>The railway, started; non-null exactly when <see cref="Status"/> is <see cref="SessionStatus.Ready"/>.</summary>
    public RailwayState? State {
        get { lock (_gate) return _live?.State; }
    }

    /// <summary>Raised after <see cref="Status"/>, <see cref="Message"/> or <see cref="State"/> changed.</summary>
    public event Action? Changed;

    /// <summary>
    /// Asks the server whether a token is needed, then connects with none or with the stored one; ends when the session is
    /// <see cref="SessionStatus.Ready"/> or <see cref="SessionStatus.NeedsToken"/>, retrying an unreachable server until then.
    /// Only the first call does anything.
    /// </summary>
    public async Task StartAsync(CancellationToken ct) {
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started) return;
            _started = true;
        }
        await AttemptAsync(null, ct);
    }

    /// <summary>Checks <paramref name="token"/>, and when the server accepts it, keeps it and connects with it.</summary>
    public Task SignInAsync(string token, CancellationToken ct) {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _started = true;
        }
        return AttemptAsync(token.Trim(), ct);
    }

    /// <summary>Forgets the token, lets the railway go, and asks for a token.</summary>
    public async Task SignOutAsync() {
        NewRun();
        var live = Take(null);
        await _tokens.SetAsync(null);
        Set(SessionStatus.NeedsToken, null);
        if (live is not null) await live.DisposeAsync();
    }

    /// <summary>
    /// Runs <paramref name="command"/> on the railway. If the server refuses the token, the session goes back to sign-in (and this
    /// completes); any other failure is thrown, for the caller to show.
    /// </summary>
    /// <exception cref="InvalidOperationException">the session is not <see cref="SessionStatus.Ready"/>.</exception>
    public async Task RunAsync(Func<IRailwayControl, Task> command) {
        ArgumentNullException.ThrowIfNull(command);
        Live live;
        lock (_gate) live = _live ?? throw new InvalidOperationException("not connected to the railway");
        try {
            await command(live.Control);
        } catch (UnauthorizedException) {
            await RefusedAsync(live);
        }
    }

    public async ValueTask DisposeAsync() {
        lock (_gate) {
            if (_disposed) return;
            _disposed = true;
        }
        NewRun();
        if (Take(null) is { } live) await live.DisposeAsync();
    }

    // ---- getting to ready

    private async Task AttemptAsync(string? entered, CancellationToken ct) {
        var run = NewRun();
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct, run);
        if (Take(null) is { } old) {
            // Signing in again: the railway signed in before is let go.
            Set(SessionStatus.Starting, null);
            await old.DisposeAsync();
        }
        while (true) {
            try {
                string? token = null;
                if (await TokenRequiredAsync(attempt.Token)) {
                    token = entered ?? await _tokens.GetAsync();
                    if (string.IsNullOrEmpty(token)) {
                        Set(SessionStatus.NeedsToken, null);
                        return;
                    }
                    if (!await TokenAcceptedAsync(token, attempt.Token)) {
                        await RefusedAsync(null);
                        return;
                    }
                }
                var control = await _connect(_server, token, attempt.Token);
                if (attempt.IsCancellationRequested) {
                    await control.DisposeAsync(); // superseded (signed out, disposed) while connecting
                    ct.ThrowIfCancellationRequested();
                    return;
                }
                if (entered is not null) await _tokens.SetAsync(entered);
                BecomeReady(control, token, run);
                return;
            } catch (UnauthorizedException) {
                await RefusedAsync(null);
                return;
            } catch (OperationCanceledException) when (attempt.IsCancellationRequested) {
                ct.ThrowIfCancellationRequested();
                return; // superseded
            } catch (Exception ex) {
                // Not answering, answering with an error, or a connect that failed: all the user can do is wait.
                _logger.LogWarning("Cannot reach the server at {Server}: {Reason}", RailwayApiClient.Shown(_server), ex.Message);
                Set(SessionStatus.ServerUnreachable, UnreachableText);
            }
            try {
                await Task.Delay(RetryInterval, attempt.Token);
            } catch (OperationCanceledException) {
                ct.ThrowIfCancellationRequested();
                return;
            }
        }
    }

    private void BecomeReady(IRailwayControl control, string? token, CancellationToken run) {
        var live = new Live(control, new RailwayState(control, _stateLogger), token);
        lock (_gate) {
            _live = live;
            _status = SessionStatus.Ready;
            _message = null;
        }
        live.Watch = live.State.WatchLink(() => OnLink(live, run));
        live.State.Start();
        Changed?.Invoke();
    }

    /// <summary><c>GET api/auth</c>.</summary>
    private async Task<bool> TokenRequiredAsync(CancellationToken ct) {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(RequestTimeout);
        using var response = await _http.GetAsync(new Uri(_server, "api/auth"), wait.Token);
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthStatus>(ApiJson.Options, wait.Token)
                   ?? throw new InvalidDataException("the server's answer to api/auth is empty");
        return auth.TokenRequired;
    }

    /// <summary>One authorised call, <c>GET api/state</c>: false on 401; throws when the server does not answer, or answers otherwise.</summary>
    private async Task<bool> TokenAcceptedAsync(string token, CancellationToken ct) {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(RequestTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_server, "api/state"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, wait.Token);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    // ---- while ready

    /// <summary>The link changed: while it is lost, and the session has a token, check the token (once at a time).</summary>
    private void OnLink(Live live, CancellationToken run) {
        if (live.Token is null || live.State.Link != LinkState.Lost || live.Checking || run.IsCancellationRequested) return;
        live.Checking = true;
        _ = CheckTokenAsync(live, run);
    }

    private async Task CheckTokenAsync(Live live, CancellationToken run) {
        try {
            while (live.State.Link == LinkState.Lost && !run.IsCancellationRequested) {
                await Task.Delay(TokenCheckInterval, run);
                if (live.State.Link != LinkState.Lost) return;
                bool accepted;
                try {
                    accepted = await TokenAcceptedAsync(live.Token!, run);
                } catch (Exception ex) when (ex is not OperationCanceledException || !run.IsCancellationRequested) {
                    _logger.LogDebug("Token check while the link is lost got no answer: {Reason}", ex.Message);
                    continue; // still lost; the server is not answering at all
                }
                if (!accepted) {
                    await RefusedAsync(live);
                    return;
                }
            }
        } catch (OperationCanceledException) when (run.IsCancellationRequested) {
            // let go
        } catch (Exception ex) {
            _logger.LogError(ex, "Token check failed: {Reason}", ex.Message);
        } finally {
            live.Checking = false;
        }
    }

    /// <summary>
    /// The server refused the token: forget it, let the railway go, and ask for a token saying so. <paramref name="from"/> is
    /// the railway it was refused on (null: while getting to ready); if the session has already moved on from it, nothing.
    /// </summary>
    private async Task RefusedAsync(Live? from) {
        Live? live = null;
        if (from is not null) {
            live = Take(from);
            if (live is null) return;
            NewRun(); // stops its token check
        }
        _logger.LogWarning("The server refused the token");
        await _tokens.SetAsync(null);
        Set(SessionStatus.NeedsToken, RefusedText);
        if (live is not null) await live.DisposeAsync();
    }

    // ---- plumbing

    /// <summary>Cancels whatever attempt or token check is running, and gives the token of the next.</summary>
    private CancellationToken NewRun() {
        CancellationTokenSource old;
        var next = new CancellationTokenSource();
        lock (_gate) {
            old = _run;
            _run = next;
        }
        old.Cancel();
        return next.Token;
    }

    /// <summary>Takes the railway away (it is the caller's to dispose): any, when <paramref name="expected"/> is null, else only that one.</summary>
    private Live? Take(Live? expected) {
        Live? live;
        lock (_gate) {
            live = _live;
            if (live is null || (expected is not null && live != expected)) return null;
            _live = null;
            if (_status == SessionStatus.Ready) _status = SessionStatus.Starting; // until the caller says where it goes
        }
        return live;
    }

    private void Set(SessionStatus status, string? message) {
        lock (_gate) {
            if (_disposed) return;
            _status = status;
            _message = message;
        }
        Changed?.Invoke();
    }

    /// <summary>A connected railway: the control, its state, and the token it was connected with.</summary>
    private sealed class Live(IRailwayControl control, RailwayState state, string? token) : IAsyncDisposable {
        public IRailwayControl Control { get; } = control;
        public RailwayState State { get; } = state;
        public string? Token { get; } = token;
        public IDisposable? Watch { get; set; }
        public volatile bool Checking; // set where the link watcher runs; cleared where the check ends

        public async ValueTask DisposeAsync() {
            Watch?.Dispose();
            await State.DisposeAsync();
            await Control.DisposeAsync();
        }
    }
}
