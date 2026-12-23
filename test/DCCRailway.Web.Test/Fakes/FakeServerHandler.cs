using System.Net;
using System.Text;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>
/// The two routes a session asks the server itself, at <see cref="Server"/>: <c>api/auth</c> (says <see cref="TokenRequired"/>;
/// throws <see cref="HttpRequestException"/> while <see cref="AuthFailures"/> lasts), and <c>api/state</c>, which answers 200 to
/// <c>Bearer</c> + <see cref="Accepted"/> (or to anything while no token is required) and 401 to anything else. <see cref="HoldAuth"/>, when set, is awaited before
/// <c>api/auth</c> answers.
/// </summary>
public sealed class FakeServerHandler : HttpMessageHandler {
    public static readonly Uri Server = new("http://railway.test/");

    private readonly Lock _gate = new();
    private readonly List<string?> _stateAuthorisations = [];
    private readonly List<(int Count, TaskCompletionSource Done)> _stateWaits = [];
    private int _authCalls;
    private int _authFailures;

    public volatile bool TokenRequired = true;

    /// <summary>What <c>api/auth</c> says of the port: true for the throttle port, which serves only the driver page (R7a).</summary>
    public volatile bool DriverOnly;
    public volatile string Accepted = "s3cret";
    public Task? HoldAuth { get; set; }

    public int AuthFailures {
        get => Volatile.Read(ref _authFailures);
        set => Volatile.Write(ref _authFailures, value);
    }

    public int AuthCalls => Volatile.Read(ref _authCalls);

    public int StateCalls {
        get { lock (_gate) return _stateAuthorisations.Count; }
    }

    /// <summary>The Authorization header of each <c>api/state</c> request, oldest first.</summary>
    public IReadOnlyList<string?> StateAuthorisations {
        get { lock (_gate) return _stateAuthorisations.ToList(); }
    }

    /// <summary>Completes once <c>api/state</c> has been asked <paramref name="count"/> times.</summary>
    public Task WhenStateCalls(int count) {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) {
            if (_stateAuthorisations.Count >= count) return Task.CompletedTask;
            _stateWaits.Add((count, done));
        }
        return done.Task;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
        if (request.RequestUri!.GetLeftPart(UriPartial.Authority) + "/" != Server.AbsoluteUri) return new HttpResponseMessage(HttpStatusCode.BadGateway);
        switch (request.RequestUri.AbsolutePath) {
            case "/api/auth":
                Interlocked.Increment(ref _authCalls);
                if (HoldAuth is { } hold) await hold.WaitAsync(ct);
                if (Interlocked.Decrement(ref _authFailures) >= 0) throw new HttpRequestException("connection refused");
                Interlocked.Exchange(ref _authFailures, 0);
                return Json($$"""{"tokenRequired":{{(TokenRequired ? "true" : "false")}},"driverOnly":{{(DriverOnly ? "true" : "false")}}}""");
            case "/api/state":
                var authorisation = request.Headers.Authorization?.ToString();
                List<TaskCompletionSource> reached;
                lock (_gate) {
                    _stateAuthorisations.Add(authorisation);
                    var n = _stateAuthorisations.Count;
                    reached = _stateWaits.Where(w => w.Count <= n).Select(w => w.Done).ToList();
                    _stateWaits.RemoveAll(w => w.Count <= n);
                }
                foreach (var r in reached) r.TrySetResult();
                return !TokenRequired || authorisation == "Bearer " + Accepted ? Json("{}") : new HttpResponseMessage(HttpStatusCode.Unauthorized);
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
