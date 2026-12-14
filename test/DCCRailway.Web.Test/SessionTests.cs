using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test;

[TestFixture]
public class SessionTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly Uri Server = FakeServerHandler.Server;

    private FakeTokenStore _tokens = null!;
    private FakeServerHandler _http = null!;
    private HttpClient _client = null!;
    private FakeControl _control = null!;
    private List<string?> _connectedWith = null!;
    private Func<string?, Task<IRailwayControl>> _connect = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public void SetUp() {
        _tokens = new FakeTokenStore();
        _http = new FakeServerHandler();
        _client = new HttpClient(_http);
        _control = new FakeControl();
        _connectedWith = [];
        _connect = _ => Task.FromResult<IRailwayControl>(_control);
        _session = new RailwaySession(Server, _tokens, (server, token, _) => {
            Assert.That(server, Is.EqualTo(Server));
            _connectedWith.Add(token);
            return _connect(token);
        }, _client) {
            RetryInterval = TimeSpan.FromMilliseconds(1),
            TokenCheckInterval = TimeSpan.FromMilliseconds(1)
        };
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _control.DisposeAsync();
        _client.Dispose();
        _http.Dispose();
    }

    [Test]
    public async Task No_token_needed_goes_straight_to_ready() {
        _http.TokenRequired = false;

        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.Ready));
            Assert.That(_session.State, Is.Not.Null);
            Assert.That(_session.State!.Control, Is.SameAs(_control));
            Assert.That(_session.State.Link, Is.EqualTo(LinkState.Live), "started");
            Assert.That(_connectedWith, Is.EqualTo(new string?[] { null }));
            Assert.That(_session.Message, Is.Null);
        });
    }

    [Test]
    public async Task Token_needed_and_none_stored_asks_for_one() {
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.NeedsToken));
            Assert.That(_session.Message, Is.Null);
            Assert.That(_session.State, Is.Null);
            Assert.That(_connectedWith, Is.Empty);
        });
    }

    [Test]
    public async Task A_good_token_is_stored_and_reaches_ready() {
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);

        await _session.SignInAsync("s3cret", CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.Ready));
            Assert.That(_session.State, Is.Not.Null);
            Assert.That(_tokens.Token, Is.EqualTo("s3cret"));
            Assert.That(_connectedWith, Is.EqualTo(new[] { "s3cret" }));
            Assert.That(_http.StateAuthorisations, Is.EqualTo(new[] { "Bearer s3cret" }), "checked with one authorised call first");
        });
    }

    [Test]
    public async Task A_refused_token_is_cleared_with_a_message() {
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);
        _connect = _ => throw new UnauthorizedException("the server refused the token (give it with --token or DCC_TOKEN)");

        await _session.SignInAsync("wrong", CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.NeedsToken));
            Assert.That(_session.Message, Is.EqualTo("That token was not accepted"));
            Assert.That(_session.State, Is.Null);
            Assert.That(_tokens.Token, Is.Null);
        });
    }

    [Test]
    public async Task A_token_the_server_refuses_is_never_connected_with() {
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);
        _http.Accepted = "s3cret";

        await _session.SignInAsync("wrong", CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.NeedsToken));
            Assert.That(_session.Message, Is.EqualTo("That token was not accepted"));
            Assert.That(_connectedWith, Is.Empty, "a browser's connect could not tell: the REST check does");
            Assert.That(_tokens.Token, Is.Null);
        });
    }

    [Test]
    public async Task A_stale_stored_token_falls_back_to_sign_in() {
        _tokens.Token = "old";
        _http.Accepted = "new";

        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.NeedsToken));
            Assert.That(_session.Message, Is.EqualTo("That token was not accepted"));
            Assert.That(_tokens.Token, Is.Null);
            Assert.That(_connectedWith, Is.Empty);
        });
    }

    [Test]
    public async Task A_good_stored_token_reaches_ready_without_asking() {
        _tokens.Token = "s3cret";

        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.Ready));
            Assert.That(_connectedWith, Is.EqualTo(new[] { "s3cret" }));
        });
    }

    [Test]
    public async Task An_unreachable_server_says_so_and_retries() {
        _http.AuthFailures = 2;
        var seen = new List<(SessionStatus, string?)>();
        _session.Changed += () => seen.Add((_session.Status, _session.Message));

        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.NeedsToken));
            Assert.That(_http.AuthCalls, Is.EqualTo(3));
            Assert.That(seen, Does.Contain((SessionStatus.ServerUnreachable, "Cannot reach the server. Trying again.")));
            Assert.That(_session.Message, Is.Null, "the unreachable message is gone once it answers");
        });

        _http.TokenRequired = false;
        _http.AuthFailures = 2;
        await using var again = new RailwaySession(Server, _tokens, (_, _, _) => Task.FromResult<IRailwayControl>(_control), _client) {
            RetryInterval = TimeSpan.FromMilliseconds(1)
        };
        await again.StartAsync(CancellationToken.None).WaitAsync(Wait);
        Assert.That(again.Status, Is.EqualTo(SessionStatus.Ready));
    }

    [Test]
    public async Task A_connect_that_cannot_reach_the_server_is_retried() {
        _http.TokenRequired = false;
        var failures = 2;
        _connect = _ => failures-- > 0 ? throw new InvalidOperationException("cannot reach the server") : Task.FromResult<IRailwayControl>(_control);

        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.Ready));
            Assert.That(_connectedWith, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task A_token_changed_while_the_link_is_lost_returns_to_sign_in() {
        _tokens.Token = "s3cret";
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);
        Assert.That(_session.Status, Is.EqualTo(SessionStatus.Ready));
        var signedOut = WhenStatus(SessionStatus.NeedsToken);

        _http.Accepted = "changed"; // the server restarted with another token: the stream drops, and a browser sees only that
        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        await signedOut.WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Message, Is.EqualTo("That token was not accepted"));
            Assert.That(_session.State, Is.Null);
            Assert.That(_tokens.Token, Is.Null);
            Assert.That(_control.Disposed, Is.True, "the session owns the control");
        });
    }

    [Test]
    public async Task A_lost_link_with_the_token_still_good_stays_ready() {
        _tokens.Token = "s3cret";
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);
        var checks = _http.StateCalls;

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        await _http.WhenStateCalls(checks + 3).WaitAsync(Wait);
        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Connected, null));
        var after = _http.StateCalls;

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.Ready));
            Assert.That(_session.State!.Link, Is.EqualTo(LinkState.Live));
        });
        // Once live again it stops checking (give a running check the chance to finish).
        await _http.WhenStateCalls(after + 1).WaitAsync(TimeSpan.FromMilliseconds(200)).ContinueWith(_ => { });
        Assert.That(_http.StateCalls, Is.LessThanOrEqualTo(after + 1));
    }

    [Test]
    public async Task A_command_refused_with_401_returns_to_sign_in() {
        _tokens.Token = "s3cret";
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);
        _control.OnCall = _ => throw new UnauthorizedException("the server refused the token (give it with --token or DCC_TOKEN)");

        await _session.RunAsync(c => c.SetPowerAsync(true, null, CancellationToken.None)).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.NeedsToken));
            Assert.That(_session.Message, Is.EqualTo("That token was not accepted"));
            Assert.That(_tokens.Token, Is.Null);
        });
    }

    [Test]
    public async Task A_command_that_fails_otherwise_is_the_callers_to_show() {
        _http.TokenRequired = false;
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);
        _control.OnCall = _ => throw new InvalidOperationException("server unavailable");

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => _session.RunAsync(c => c.SetPowerAsync(true, null, CancellationToken.None)));

        Assert.Multiple(() => {
            Assert.That(ex!.Message, Is.EqualTo("server unavailable"));
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.Ready));
        });
    }

    [Test]
    public async Task Signing_out_forgets_the_token() {
        _tokens.Token = "s3cret";
        await _session.StartAsync(CancellationToken.None).WaitAsync(Wait);

        await _session.SignOutAsync().WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(_session.Status, Is.EqualTo(SessionStatus.NeedsToken));
            Assert.That(_session.Message, Is.Null);
            Assert.That(_session.State, Is.Null);
            Assert.That(_tokens.Token, Is.Null);
            Assert.That(_control.Disposed, Is.True);
        });
    }

    private Task WhenStatus(SessionStatus status) {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _session.Changed += () => {
            if (_session.Status == status) done.TrySetResult();
        };
        return done.Task;
    }
}
