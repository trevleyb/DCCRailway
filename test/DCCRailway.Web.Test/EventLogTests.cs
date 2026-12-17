using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Client;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Web.Components;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The live log: the server's recent events, then each new one as it happens, newest first, never twice.</summary>
[TestFixture]
public class EventLogTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(FakeControl.SnapshotOf(connections: [
            new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, new ConnectionConfig { Id = "cab", Plugin = "Simulator" }
        ]));
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    /// <summary>Event n: light n turning on, on sim for odd n and cab for even.</summary>
    private static HistoryEntry Entry(long n) => new(n, new LightChanged(n % 2 == 1 ? "sim" : "cab", (int)n, true));

    private static EventHistory Reply(long latest, bool missed, params long[] seqs) => new(latest, seqs.Length > 0 ? seqs[0] : 0, missed, seqs.Select(Entry).ToList());

    private static List<string> Lines(IRenderedComponent<EventLog> cut) =>
        cut.FindAll("ol.dcc-log > li").Select(li => li.QuerySelector(".dcc-log-what")?.TextContent.Trim() ?? li.TextContent.Trim()).ToList();

    private Task WakeAsync() => _control.RaiseAsync(new PowerChanged("sim", true));

    [Test]
    public async Task It_starts_with_the_latest_history_and_adds_new_events_without_repeats() {
        _control.HistoryFor = (since, _) => since switch {
            null => Reply(3, false, 1, 2, 3),
            3    => Reply(5, false, 4, 5),
            _    => Reply(5, false)
        };
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(3)), Wait);

        await WakeAsync();
        await WakeAsync();

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Is.EqualTo(new[] { "Light sim:5 on", "Light cab:4 on", "Light sim:3 on", "Light cab:2 on", "Light sim:1 on" })), Wait);
        var reads = _control.Calls.Where(c => c.Method == "EventHistoryAsync").Select(c => ((long?)c.Args[0], (int)c.Args[1]!)).ToList();
        Assert.That(reads[0], Is.EqualTo(((long?)null, 200)));
        Assert.That(reads.Skip(1), Is.All.Matches<(long?, int)>(r => r.Item2 == 500));
        Assert.That(cut.Find("ol.dcc-log").GetAttribute("aria-live"), Is.EqualTo("off"));
    }

    [Test]
    public async Task Each_line_shows_its_time_connection_and_cause() {
        var at = new DateTimeOffset(2026, 12, 17, 9, 30, 5, TimeSpan.Zero);
        _control.History = new EventHistory(1, 1, false,
            [new HistoryEntry(1, new LightChanged("sim", 1, true) { At = at, Cause = new EventCause(EventCause.Client, "web app") })]);

        var cut = await RenderAsync();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("ol.dcc-log > li"), Has.Count.EqualTo(1)), Wait);
        var line = cut.Find("ol.dcc-log > li");
        Assert.That(line.QuerySelector("time")!.TextContent, Is.EqualTo(at.ToLocalTime().ToString("HH:mm:ss")));
        Assert.That(line.QuerySelector(".dcc-log-connection")!.TextContent, Is.EqualTo("sim"));
        Assert.That(line.QuerySelector(".dcc-log-cause")!.TextContent, Is.EqualTo("by the web app"));
    }

    [Test]
    public async Task Missed_events_are_said() {
        _control.HistoryFor = (since, _) => since is null ? Reply(2, false, 1, 2) : Reply(900, true, 700, 900);
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(2)), Wait);

        await WakeAsync();

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Is.EqualTo(new[] {
            "Light cab:900 on", "Light cab:700 on", "Some events were missed while the log was away", "Light cab:2 on", "Light sim:1 on"
        })), Wait);
    }

    [Test]
    public async Task A_server_that_numbers_from_the_start_again_is_read_afresh() {
        var restarted = false;
        _control.HistoryFor = (since, _) => !restarted ? Reply(9, false, 8, 9) : since is null ? Reply(1, false, 1) : Reply(1, false);
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(2)), Wait);

        restarted = true;
        await WakeAsync();

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Is.EqualTo(new[] {
            "Light sim:1 on", "Some events were missed while the log was away", "Light sim:9 on", "Light cab:8 on"
        })), Wait);
    }

    [Test]
    public async Task A_server_started_again_that_has_numbered_past_the_log_is_read_afresh() {
        var restarted = false;
        _control.HistoryFor = (since, _) => !restarted
            ? Reply(2, false, 1, 2) with { Run = "first" }
            : since is null ? Reply(150, false, 149, 150) with { Run = "second" } : Reply(150, false, 3, 4) with { Run = "second" };
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(2)), Wait);

        restarted = true;
        await WakeAsync();

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Is.EqualTo(new[] {
            "Light cab:150 on", "Light sim:149 on", "Some events were missed while the log was away", "Light cab:2 on", "Light sim:1 on"
        })), Wait);
    }

    [Test]
    public async Task Numbers_a_new_run_uses_again_are_shown_again() {
        var restarted = false;
        _control.HistoryFor = (since, _) => !restarted
            ? Reply(2, false, 1, 2) with { Run = "first" }
            : since is null ? Reply(3, false, 1, 2, 3) with { Run = "second" } : Reply(3, false, 3) with { Run = "second" };
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(2)), Wait);

        restarted = true;
        await WakeAsync();

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Is.EqualTo(new[] {
            "Light sim:3 on", "Light cab:2 on", "Light sim:1 on", "Some events were missed while the log was away", "Light cab:2 on", "Light sim:1 on"
        })), Wait);
    }

    [Test]
    public async Task Pause_stops_reading_and_carry_on_catches_up() {
        _control.HistoryFor = (since, _) => since switch {
            null => Reply(1, false, 1),
            1    => Reply(3, false, 2, 3),
            _    => Reply(3, false)
        };
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(1)), Wait);

        await cut.InvokeAsync(() => Button(cut, "Pause").Click());
        var readsPaused = Reads();
        await WakeAsync();
        await WakeAsync();

        Assert.That(Reads(), Is.EqualTo(readsPaused), "paused, it reads nothing");
        Assert.That(Lines(cut), Has.Count.EqualTo(1));

        await cut.InvokeAsync(() => Button(cut, "Carry on").Click());

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(3)), Wait);
        Assert.That(cut.FindAll("button").Select(b => b.TextContent.Trim()), Does.Contain("Pause"));
    }

    [Test]
    public async Task Choosing_a_connection_narrows_the_lines_and_the_address() {
        _control.History = Reply(4, false, 1, 2, 3, 4);
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(4)), Wait);
        Assert.That(cut.FindAll("select option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "Everything", "sim", "cab" }));

        cut.Find("select").Change("cab");

        Assert.That(Lines(cut), Is.EqualTo(new[] { "Light cab:4 on", "Light cab:2 on" }));
        Assert.That(Nav.Uri, Does.EndWith("connections?log=cab"));

        cut.Find("select").Change("");

        Assert.That(Lines(cut), Has.Count.EqualTo(4));
        Assert.That(Nav.Uri, Does.Not.Contain("log="));
    }

    [Test]
    public async Task The_address_chooses_the_connection_shown() {
        _control.History = Reply(4, false, 1, 2, 3, 4);

        var cut = await RenderAsync("connections?log=sim");

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Is.EqualTo(new[] { "Light sim:3 on", "Light sim:1 on" })), Wait);
    }

    [Test]
    public async Task A_connection_given_shows_only_its_lines() {
        _control.History = Reply(4, false, 1, 2, 3, 4);

        var cut = await RenderAsync(connection: "cab");

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Is.EqualTo(new[] { "Light cab:4 on", "Light cab:2 on" })), Wait);
    }

    [Test]
    public async Task A_failed_read_says_so_and_the_next_wake_tries_again() {
        _control.History = Reply(2, false, 1, 2);
        _control.ServerError = new InvalidOperationException("the server is busy");
        var cut = await RenderAsync();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("The log could not be read: the server is busy")), Wait);

        _control.ServerError = null;
        await WakeAsync();

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(2)), Wait);
        Assert.That(cut.Markup, Does.Not.Contain("could not be read"));
    }

    [Test]
    public async Task Only_500_lines_are_kept() {
        _control.HistoryFor = (since, limit) => since is null
            ? Reply(300, false, Enumerable.Range(1, 300).Select(n => (long)n).ToArray())
            : since == 300 ? Reply(600, false, Enumerable.Range(301, 300).Select(n => (long)n).ToArray()) : Reply(600, false);
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(300)), Wait);

        await WakeAsync();

        cut.WaitForAssertion(() => Assert.That(Lines(cut), Has.Count.EqualTo(500)), Wait);
        Assert.That((Lines(cut)[0], Lines(cut)[^1]), Is.EqualTo(("Light cab:600 on", "Light sim:101 on")));
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private int Reads() => _control.Calls.Count(c => c.Method == "EventHistoryAsync");

    private static IElement Button(IRenderedComponent<EventLog> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private async Task<IRenderedComponent<EventLog>> RenderAsync(string address = "connections", string? connection = null) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        return _ctx.Render<EventLog>(p => {
            if (connection is not null) p.Add(c => c.Connection, connection);
            p.AddCascadingValue(_session!.State!);
        });
    }
}
