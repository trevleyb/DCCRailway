using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test;

/// <summary>Connections' list of connected throttles: who is driving what, and End.</summary>
[TestFixture]
public class ConnectedThrottlesTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(FakeControl.SnapshotOf(locos: [new LocoConfig("l1", 3, null) { Name = "GP9" }, new LocoConfig("l2", 4, null)],
            defaultThrottleConnection: "sim")) { EchoThrottleCommands = true };
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _ctx.DisposeAsync();
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    private IRenderedComponent<ConnectedThrottles> Render() => _ctx.Render<ConnectedThrottles>(p => p.AddCascadingValue(_session.State!));

    private async Task<string> OpenAsync(string name, params string[] locos) {
        var id = await _ctx.Renderer.Dispatcher.InvokeAsync(async () => {
            var session = (await _control.OpenThrottleAsync(name, CancellationToken.None)).Session;
            foreach (var loco in locos) await _control.TakeLocoAsync(session, loco, CancellationToken.None);
            return session;
        });
        return id;
    }

    private static IReadOnlyList<string> Rows(IRenderedComponent<ConnectedThrottles> cut) =>
        cut.FindAll(".dcc-throttle-row .dcc-throttle-row-text").Select(e => e.TextContent.Trim()).ToList();

    [Test]
    public void None_open_says_so() {
        var cut = Render();

        Assert.That(cut.Find(".dcc-throttles-empty").TextContent.Trim(), Is.EqualTo("No throttles are connected."));
    }

    [Test]
    public async Task Each_open_throttle_is_listed_with_its_locos() {
        var cut = Render();
        await OpenAsync("Web throttle 1", "l1", "l2");
        await OpenAsync("Kitchen phone");

        cut.Eventually(() => Assert.That(Rows(cut), Is.EqualTo(new[] { "Web throttle 1 — drives l1 GP9, l2", "Kitchen phone — no loco" })), Wait);
    }

    [Test]
    public async Task End_asks_first_then_ends_that_session_only() {
        var cut = Render();
        var ended = await OpenAsync("Web throttle 1", "l1");
        await OpenAsync("Kitchen phone", "l1");
        await _ctx.Renderer.Dispatcher.InvokeAsync(() => _control.ThrottleSpeedAsync(ended, "l1", 30, null, CancellationToken.None));
        cut.Eventually(() => Assert.That(Rows(cut), Has.Count.EqualTo(2)), Wait);

        Act(() => cut.FindAll(".dcc-throttle-row")[0].QuerySelector("button.dcc-throttle-end")!.Click());

        cut.Eventually(() => Assert.That(cut.Find(".dcc-confirm-bar").TextContent, Does.Contain("End Web throttle 1?")
            .And.Contain("Its locos stop unless another throttle drives them.")), Wait);
        Assert.That(_control.Calls.Where(c => c.Method == nameof(FakeControl.EndThrottleAsync)), Is.Empty, "nothing until confirmed");
        Act(() => cut.Find(".dcc-confirm-bar button.dcc-confirm-yes").Click());

        cut.Eventually(() => Assert.That(Rows(cut), Is.EqualTo(new[] { "Kitchen phone — drives l1 GP9" })), Wait);
        Assert.That(_control.Calls.Single(c => c.Method == nameof(FakeControl.EndThrottleAsync)).Args, Is.EqualTo(new object?[] { ended }));
        Assert.That(_control.State.Locos.Single(l => l.Id == "l1").Speed, Is.EqualTo(30), "the other throttle still drives it");
    }

    [Test]
    public async Task A_failed_end_says_why() {
        var cut = Render();
        await OpenAsync("Web throttle 1");
        cut.Eventually(() => Assert.That(Rows(cut), Has.Count.EqualTo(1)), Wait);
        _control.OnThrottle = (method, _) => method == nameof(FakeControl.EndThrottleAsync) ? throw new InvalidOperationException("server unavailable") : Task.CompletedTask;

        Act(() => cut.Find("button.dcc-throttle-end").Click());
        Act(() => cut.Find(".dcc-confirm-bar button.dcc-confirm-yes").Click());

        cut.Eventually(() => Assert.That(_ctx.Services.GetRequiredService<NotificationService>().Messages,
            Has.Some.Matches<NotificationMessage>(m => m.Severity == NotificationSeverity.Error && m.Detail == "server unavailable")), Wait);
        Assert.That(Rows(cut), Has.Count.EqualTo(1));
    }
}
