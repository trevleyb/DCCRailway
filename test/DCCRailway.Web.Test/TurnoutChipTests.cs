using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

[TestFixture]
public class TurnoutChipTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;
    private TimeSpan _timeout;

    [SetUp]
    public async Task SetUp() {
        _timeout = TurnoutChip.NoEventTimeout;
        TurnoutChip.NoEventTimeout = TimeSpan.FromMinutes(1); // no test waits this long unless it sets its own
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose; // Radzen's notifications reach for JS
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(FakeControl.SnapshotOf(turnouts: [new TurnoutConfig("t1", "sim", 1)]));
        SetPosition("t1", DCCTurnoutState.Closed);
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        TurnoutChip.NoEventTimeout = _timeout;
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public void Shows_closed() {
        var cut = RenderChip();

        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("t1").And.Contain("closed"));
            Assert.That(Chip(cut).GetAttribute("aria-pressed"), Is.EqualTo("false"));
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, closed"));
            Assert.That(Chip(cut).HasAttribute("aria-busy"), Is.False);
            Assert.That(Chip(cut).ClassList, Is.EquivalentTo(new[] { "dcc-chip" }));
        });
    }

    [Test]
    public void Shows_thrown_with_the_thrown_modifier() {
        SetPosition("t1", DCCTurnoutState.Thrown);
        var cut = RenderChip();

        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("thrown"));
            Assert.That(Chip(cut).ClassList, Does.Contain("dcc-chip--thrown"));
            Assert.That(Chip(cut).GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, thrown"));
        });
    }

    [Test]
    public void Shows_not_known_for_unknown_and_never_the_commanded_value() {
        SetPosition("t1", DCCTurnoutState.Unknown, DCCTurnoutState.Thrown);
        var cut = RenderChip();

        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("not known").And.Not.Contain("thrown"));
            Assert.That(Chip(cut).ClassList, Does.Contain("dcc-chip--unknown"));
            Assert.That(Chip(cut).HasAttribute("aria-pressed"), Is.False, "a toggle with no known state has no pressed value");
        });
    }

    [Test]
    public void A_tap_sends_the_opposite_and_shows_changing() {
        var cut = RenderChip();

        Chip(cut).Click();

        Assert.That(_control.Calls.Select(c => (c.Method, c.Args)), Is.EqualTo(new[] { ("SetTurnoutAsync", new object?[] { "t1", DCCTurnoutState.Thrown }) }));
        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("changing"));
            Assert.That(Chip(cut).ClassList, Does.Contain("dcc-chip--changing"));
            Assert.That(Chip(cut).GetAttribute("aria-busy"), Is.EqualTo("true"));
            Assert.That(Chip(cut).HasAttribute("aria-pressed"), Is.False);
        });
    }

    [Test]
    public void A_tap_on_thrown_sends_closed() {
        SetPosition("t1", DCCTurnoutState.Thrown);
        var cut = RenderChip();

        Chip(cut).Click();

        Assert.That(_control.Calls.Single().Args, Is.EqualTo(new object?[] { "t1", DCCTurnoutState.Closed }));
    }

    [Test]
    public void A_tap_on_not_known_sends_closed() {
        SetPosition("t1", DCCTurnoutState.Unknown);
        var cut = RenderChip();

        Chip(cut).Click();

        Assert.That(_control.Calls.Single().Args, Is.EqualTo(new object?[] { "t1", DCCTurnoutState.Closed }));
    }

    [Test]
    public async Task Changing_ends_when_the_event_arrives() {
        var cut = RenderChip();
        Chip(cut).Click();
        Assert.That(Chip(cut).TextContent, Does.Contain("changing"));

        SetPosition("t1", DCCTurnoutState.Thrown, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("thrown").And.Not.Contain("changing"));
            Assert.That(Chip(cut).HasAttribute("aria-busy"), Is.False);
        }), Wait);
    }

    [Test]
    public async Task An_event_for_another_turnout_does_not_end_changing() {
        _control.State = FakeControl.SnapshotOf(turnouts: [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "sim", 2)]);
        SetPosition("t1", DCCTurnoutState.Closed);
        var cut = RenderChip();
        Chip(cut).Click();

        await _control.RaiseAsync(new TurnoutPositionChanged("t2", DCCTurnoutState.Thrown, TurnoutSource.Command));

        Assert.That(Chip(cut).TextContent, Does.Contain("changing"));
    }

    [Test]
    public void Changing_ends_when_no_event_comes_after_the_call_returned() {
        TurnoutChip.NoEventTimeout = TimeSpan.FromMilliseconds(50);
        var cut = RenderChip();

        Chip(cut).Click();

        // Waited for as a condition: NUnit records a failed Assert.That even when WaitForAssertion retries it.
        cut.WaitForState(() => !Chip(cut).TextContent.Contains("changing"), Wait);
        Assert.That(Chip(cut).TextContent, Does.Contain("closed"));
        Assert.That(Notifications(), Is.Empty, "not an error");
    }

    [Test]
    public void A_second_tap_while_changing_sends_nothing() {
        var hang = new TaskCompletionSource();
        _control.OnCall = _ => hang.Task;
        var cut = RenderChip();

        Chip(cut).Click();
        Chip(cut).Click();

        Assert.That(_control.Calls, Has.Count.EqualTo(1));
        hang.SetResult();
    }

    [Test]
    public void A_failed_command_goes_back_and_reports_it() {
        _control.OnCall = _ => throw new InvalidOperationException("no answer");
        var cut = RenderChip();

        Chip(cut).Click();

        cut.WaitForAssertion(() => Assert.That(Chip(cut).TextContent, Does.Contain("closed").And.Not.Contain("changing")), Wait);
        var message = Notifications().Single();
        Assert.Multiple(() => {
            Assert.That(message.Severity, Is.EqualTo(NotificationSeverity.Error));
            Assert.That(message.Summary, Is.EqualTo("Turnout t1"));
            Assert.That(message.Detail, Is.EqualTo("no answer"));
        });
    }

    [Test]
    public void A_refused_token_shows_no_turnout_error() {
        _control.OnCall = _ => throw new UnauthorizedException("refused");
        var cut = RenderChip();

        Chip(cut).Click();

        Assert.That(() => _session.Status, Is.EqualTo(SessionStatus.NeedsToken).After(5000, 10));
        Assert.That(Notifications(), Is.Empty);
    }

    [Test]
    public async Task A_lost_link_shows_not_known_and_ignores_taps() {
        var cut = RenderChip();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("not known"));
            Assert.That(Chip(cut).ClassList, Does.Contain("dcc-chip--unknown"));
            Assert.That(Chip(cut).HasAttribute("aria-pressed"), Is.False);
        }), Wait);
        Chip(cut).Click();
        Assert.That(_control.Calls, Is.Empty);
    }

    [Test]
    public async Task A_turnout_no_longer_in_the_railway_shows_nothing() {
        var cut = RenderChip();

        _control.State = FakeControl.SnapshotOf();
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("button"), Is.Empty), Wait);
    }

    [Test]
    public async Task After_dispose_events_change_nothing() {
        var cut = RenderChip();
        cut.Instance.Dispose();

        SetPosition("t1", DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));

        Assert.That(Chip(cut).TextContent, Does.Contain("closed"));
    }

    // ---- helpers

    private void SetPosition(string id, DCCTurnoutState position, DCCTurnoutState? commanded = null) =>
        _control.State = _control.State with {
            Turnouts = _control.State.Turnouts.Select(t => t.Id == id ? t with { Position = position, Commanded = commanded } : t).ToList()
        };

    private IRenderedComponent<TurnoutChip> RenderChip(string id = "t1") =>
        _ctx.Render<TurnoutChip>(p => p.Add(c => c.TurnoutId, id).AddCascadingValue(_session.State!));

    private static IElement Chip(IRenderedComponent<TurnoutChip> cut) => cut.Find("button");

    private IReadOnlyList<NotificationMessage> Notifications() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();
}
