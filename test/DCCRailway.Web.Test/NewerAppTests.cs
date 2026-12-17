using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Web.Shell;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>An open tab notices when the server has a newer app, and offers to reload.</summary>
[TestFixture]
public class NewerAppTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;
    private FakeVersions _versions = null!;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _versions = new FakeVersions();
        _ctx.Services.AddSingleton<IAppVersionSource>(_versions);
        _control = new FakeControl();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task The_same_version_shows_no_bar() {
        _versions.Value = "v1";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(1)), Wait);

        await RestartAsync();

        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(2)), Wait);
        Assert.That(cut.FindAll(".dcc-newer-app"), Is.Empty);
    }

    [Test]
    public async Task A_new_version_after_the_link_comes_back_shows_the_bar() {
        _versions.Value = "v1";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(1)), Wait);
        _versions.Value = "v2";

        await RestartAsync();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-newer-app").TextContent, Does.Contain("A newer version of the app is on the server.")), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-newer-app").Closest("[role=status]"), Is.Not.Null);
            Assert.That(cut.FindAll(".dcc-newer-app button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Reload", "Not now" }));
        });
    }

    [Test]
    public async Task Not_now_hides_it_until_the_served_version_changes_again() {
        _versions.Value = "v1";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(1)), Wait);
        _versions.Value = "v2";
        await RestartAsync();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-newer-app"), Has.Count.EqualTo(1)), Wait);

        Button(cut, "Not now").Click();
        Assert.That(cut.FindAll(".dcc-newer-app"), Is.Empty);

        await RestartAsync();
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(3)), Wait);
        Assert.That(cut.FindAll(".dcc-newer-app"), Is.Empty, "the same served version stays hidden");

        _versions.Value = "v3";
        await RestartAsync();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-newer-app"), Has.Count.EqualTo(1)), Wait);
    }

    [Test]
    public async Task With_no_version_at_first_it_never_checks_again() {
        _versions.Value = null;
        var cut = await RenderAsync(TimeSpan.FromMilliseconds(20));
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(1)), Wait);
        _versions.Value = "v2";

        await RestartAsync();
        await Task.Delay(150);

        Assert.Multiple(() => {
            Assert.That(_versions.Reads, Is.EqualTo(1));
            Assert.That(cut.FindAll(".dcc-newer-app"), Is.Empty);
        });
    }

    [Test]
    public async Task A_read_that_throws_shows_no_bar_and_the_next_check_works() {
        _versions.Value = "v1";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(1)), Wait);
        _versions.Error = new HttpRequestException("gone");

        await RestartAsync();
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(2)), Wait);
        Assert.That(cut.FindAll(".dcc-newer-app"), Is.Empty);

        _versions.Error = null;
        _versions.Value = "v2";
        await RestartAsync();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-newer-app"), Has.Count.EqualTo(1)), Wait);
    }

    [Test]
    public async Task Reload_loads_the_page_again_from_the_server() {
        _versions.Value = "v1";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(1)), Wait);
        _versions.Value = "v2";
        await RestartAsync();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-newer-app"), Has.Count.EqualTo(1)), Wait);

        Button(cut, "Reload").Click();

        var nav = (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.History.First().Options.ForceLoad, Is.True);
    }

    [Test]
    public async Task It_checks_every_interval() {
        _versions.Value = "v1";
        var cut = await RenderAsync(TimeSpan.FromMilliseconds(50));
        cut.WaitForAssertion(() => Assert.That(_versions.Reads, Is.EqualTo(1)), Wait);

        _versions.Value = "v2";

        // A plain wait: NUnit records a failed Assert.That even when WaitForAssertion catches it, and the first check runs before the timer.
        cut.WaitForState(() => cut.FindAll(".dcc-newer-app").Count == 1, Wait);
        Assert.That(_versions.Reads, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public async Task With_no_version_source_it_shows_nothing() {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        await using var control = new FakeControl();
        var session = await Sessions.ReadyAsync(ctx, control);
        var cut = ctx.Render<NewerAppBar>(p => p.AddCascadingValue(session.State!));

        Assert.That(cut.FindAll(".dcc-newer-app"), Is.Empty);
        await session.DisposeAsync();
    }

    // ---- reading the served version

    [TestCase(System.Net.HttpStatusCode.OK, "  3f2504e0  \n", "3f2504e0")]
    [TestCase(System.Net.HttpStatusCode.OK, "  \n", null)]
    [TestCase(System.Net.HttpStatusCode.NotFound, "not here", null)]
    [TestCase(System.Net.HttpStatusCode.InternalServerError, "v1", null)]
    public async Task The_served_version_is_read_trimmed_or_null(System.Net.HttpStatusCode status, string body, string? expected) {
        var handler = new Answer(_ => new HttpResponseMessage(status) { Content = new StringContent(body) });
        var source = new HttpAppVersionSource(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/app/") });

        Assert.That(await source.ReadAsync(CancellationToken.None), Is.EqualTo(expected));
        Assert.That(handler.Asked!.RequestUri, Is.EqualTo(new Uri("http://localhost/app/app-version.txt")));
    }

    [Test]
    public async Task A_failed_request_reads_as_null() {
        var source = new HttpAppVersionSource(new HttpClient(new Answer(_ => throw new HttpRequestException("no server"))) { BaseAddress = new Uri("http://localhost/") });

        Assert.That(await source.ReadAsync(CancellationToken.None), Is.Null);
    }

    private sealed class Answer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler {
        public HttpRequestMessage? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
            Asked = request;
            return Task.FromResult(answer(request));
        }
    }

    // ---- helpers

    /// <summary>The link drops and comes back, as when the server restarts.</summary>
    private async Task RestartAsync() {
        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Connected, null));
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<NewerAppBar> cut, string text) =>
        cut.FindAll("button").First(b => b.TextContent.Trim() == text);

    private async Task<IRenderedComponent<NewerAppBar>> RenderAsync(TimeSpan? interval = null) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<NewerAppBar>(p => {
            p.Add(c => c.CheckInterval, interval ?? TimeSpan.FromHours(1));
            p.AddCascadingValue(_session!.State!);
        });
    }

    /// <summary>A served version a test sets; every read counted.</summary>
    private sealed class FakeVersions : IAppVersionSource {
        private int _reads;
        public volatile string? Value;
        public volatile Exception? Error;
        public int Reads => Volatile.Read(ref _reads);

        public Task<string?> ReadAsync(CancellationToken ct) {
            Interlocked.Increment(ref _reads);
            return Error is { } e ? Task.FromException<string?>(e) : Task.FromResult(Value);
        }
    }
}
