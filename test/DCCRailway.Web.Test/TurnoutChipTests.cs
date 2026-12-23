using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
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

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose; // Radzen's notifications reach for JS
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(FakeControl.SnapshotOf(turnouts: [new TurnoutConfig("t1", "sim", 1)]));
        SetPosition("t1", DCCTurnoutState.Closed);
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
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
    public void Heritage_says_normal_and_reverse() {
        SetPosition("t1", DCCTurnoutState.Thrown);
        var cut = _ctx.Render<TurnoutChip>(p => p.Add(c => c.TurnoutId, "t1").Add(c => c.NoEventTimeout, TimeSpan.FromMinutes(1))
                                                 .AddCascadingValue(_session.State!).AddCascadingValue(StateWords.Of(Styles.Find(null, "heritage"))));
        Assert.Multiple(() => {
            Assert.That(Chip(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, reverse"));
            Assert.That(Chip(cut).TextContent, Does.Contain("reverse"));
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

        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Turnout, "t2"));

        await _control.RaiseAsync(new TurnoutPositionChanged("t2", DCCTurnoutState.Thrown, TurnoutSource.Command));

        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(Chip(cut).TextContent, Does.Contain("changing"));
    }

    [Test]
    public async Task The_raw_command_event_that_comes_first_does_not_end_changing() {
        var cut = RenderChip();
        Chip(cut).Click();

        // The service publishes the connection's TurnoutChanged (the command, which the mirror keeps as Commanded) before the
        // tracker's TurnoutPositionChanged: only the position is the answer.
        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Turnout, "t1"));
        SetPosition("t1", DCCTurnoutState.Closed, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutChanged("sim", 1, DCCTurnoutState.Thrown));
        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(Chip(cut).TextContent, Does.Contain("changing"));
        Chip(cut).Click();
        Assert.That(_control.Calls, Has.Count.EqualTo(1), "a tap while changing sends nothing");

        SetPosition("t1", DCCTurnoutState.Thrown, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        cut.WaitForState(() => Chip(cut).TextContent.Contains("thrown"), Wait);
        Assert.That(Chip(cut).HasAttribute("aria-busy"), Is.False);
    }

    [Test]
    public async Task A_config_change_while_changing_keeps_changing() {
        var cut = RenderChip();
        Chip(cut).Click();

        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Turnout, "t1"));
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "lights" }, []));
        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Chip(cut).Click();

        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("changing"));
            Assert.That(_control.Calls, Has.Count.EqualTo(1), "a tap while changing sends nothing");
        });
    }

    [Test]
    public async Task A_restart_while_changing_keeps_changing_until_the_timeout() {
        var cut = RenderChip(timeout: TimeSpan.FromMilliseconds(300));
        Chip(cut).Click();

        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Turnout, "t1"));
        await _control.RaiseAsync(new ServiceRestarted());
        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(Chip(cut).TextContent, Does.Contain("changing"));

        cut.WaitForState(() => !Chip(cut).TextContent.Contains("changing"), Wait);
        Assert.That(Chip(cut).TextContent, Does.Contain("closed"), "then what the railway says");
    }

    [Test]
    public async Task A_config_change_that_removes_the_turnout_while_changing_shows_nothing() {
        var cut = RenderChip();
        Chip(cut).Click();

        _control.State = FakeControl.SnapshotOf();
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForState(() => cut.FindAll("button").Count == 0, Wait);
    }

    [Test]
    public async Task A_lost_link_while_changing_shows_not_known() {
        var cut = RenderChip();
        Chip(cut).Click();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForState(() => Chip(cut).TextContent.Contains("not known"), Wait);
        Assert.That(Chip(cut).HasAttribute("aria-busy"), Is.False);
    }

    [Test]
    public async Task An_event_before_the_call_returns_ends_changing_and_starts_no_timeout() {
        var hang = new TaskCompletionSource();
        _control.OnCall = _ => hang.Task;
        var cut = RenderChip(timeout: TimeSpan.FromMilliseconds(100));
        Chip(cut).Click();

        SetPosition("t1", DCCTurnoutState.Thrown, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        cut.WaitForState(() => Chip(cut).TextContent.Contains("thrown"), Wait);
        var renders = cut.RenderCount;
        await cut.InvokeAsync(hang.SetResult);
        // The tap's handler has finished once it renders the chip after it.
        cut.WaitForState(() => cut.RenderCount > renders, Wait);

        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("thrown"));
            Assert.That(Chip(cut).HasAttribute("aria-busy"), Is.False);
            Assert.That(cut.Instance.HasPendingTimeout, Is.False, "no timeout started for a command already answered");
        });
    }

    [Test]
    public void A_call_that_returns_unanswered_starts_a_timeout() {
        var cut = RenderChip();

        Chip(cut).Click();

        Assert.That(cut.Instance.HasPendingTimeout, Is.True);
    }

    [Test]
    public async Task A_turnout_with_feedback_stays_changing_while_it_travels() {
        var cut = RenderChip();
        Chip(cut).Click();
        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Turnout, "t1"));

        // As the server sends it for points with feedback: the raw command, then not known while they travel, then the
        // position the sensor reports.
        SetPosition("t1", DCCTurnoutState.Closed, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutChanged("sim", 1, DCCTurnoutState.Thrown));
        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(Chip(cut).TextContent, Does.Contain("changing"));

        SetPosition("t1", DCCTurnoutState.Unknown, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Unknown, TurnoutSource.Command));
        Assert.That(() => delivered(), Is.EqualTo(2).After(5000, 10));
        Chip(cut).Click();
        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("changing"));
            Assert.That(Chip(cut).GetAttribute("aria-busy"), Is.EqualTo("true"));
            Assert.That(_control.Calls, Has.Count.EqualTo(1), "a tap mid-travel sends nothing (it would reverse the move)");
        });

        SetPosition("t1", DCCTurnoutState.Thrown, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Feedback));
        cut.WaitForState(() => Chip(cut).TextContent.Contains("thrown"), Wait);
        Assert.That(Chip(cut).HasAttribute("aria-busy"), Is.False);
    }

    [Test]
    public async Task From_not_known_the_first_known_position_ends_changing() {
        SetPosition("t1", DCCTurnoutState.Unknown);
        var cut = RenderChip();
        Chip(cut).Click(); // sends closed

        SetPosition("t1", DCCTurnoutState.Closed, DCCTurnoutState.Closed);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Closed, TurnoutSource.Feedback));

        cut.WaitForState(() => Chip(cut).TextContent.Contains("closed"), Wait);
        Assert.That(Chip(cut).HasAttribute("aria-busy"), Is.False);
    }

    [Test]
    public async Task Travel_that_never_resolves_ends_at_the_timeout_as_not_known() {
        var cut = RenderChip(timeout: TimeSpan.FromMilliseconds(300));
        Chip(cut).Click();
        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Turnout, "t1"));

        SetPosition("t1", DCCTurnoutState.Unknown, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Unknown, TurnoutSource.Command));
        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(Chip(cut).TextContent, Does.Contain("changing"));

        cut.WaitForState(() => !Chip(cut).TextContent.Contains("changing"), Wait);
        Assert.That(Chip(cut).TextContent, Does.Contain("not known"));
    }

    [Test]
    public void The_timeout_is_twelve_seconds_unless_given() {
        Assert.That(new TurnoutChip().NoEventTimeout, Is.EqualTo(TimeSpan.FromSeconds(12)));
    }

    [Test]
    public async Task An_old_timeout_never_ends_a_newer_command() {
        var cut = RenderChip(timeout: TimeSpan.FromMilliseconds(200));
        Chip(cut).Click(); // returns at once: its timer starts

        SetPosition("t1", DCCTurnoutState.Thrown, DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        cut.WaitForState(() => Chip(cut).TextContent.Contains("thrown"), Wait);
        _control.OnCall = _ => new TaskCompletionSource().Task; // the newer command never returns
        Chip(cut).Click();

        await Task.Delay(500); // past the first command's timeout
        Assert.That(Chip(cut).TextContent, Does.Contain("changing"));
    }

    [Test]
    public async Task Disposed_while_a_call_is_in_flight_does_nothing_when_it_ends() {
        var hang = new TaskCompletionSource();
        _control.OnCall = async _ => {
            await hang.Task;
            throw new InvalidOperationException("no answer");
        };
        var cut = RenderChip();
        Chip(cut).Click();
        var renders = cut.RenderCount;

        await _ctx.DisposeComponentsAsync();
        await _ctx.Renderer.Dispatcher.InvokeAsync(hang.SetResult);
        await Task.Delay(100);

        Assert.Multiple(() => {
            Assert.That(Notifications(), Is.Empty, "nobody to tell");
            Assert.That(cut.RenderCount, Is.EqualTo(renders));
            Assert.That(_ctx.Renderer.UnhandledException.IsCompleted, Is.False);
        });
    }

    [Test]
    public void A_cancelled_call_is_not_reported() {
        _control.OnCall = _ => throw new TaskCanceledException();
        var cut = RenderChip();

        Chip(cut).Click();

        cut.WaitForState(() => !Chip(cut).TextContent.Contains("changing"), Wait);
        Assert.That(Notifications(), Is.Empty);
    }

    [Test]
    public void Changing_ends_when_no_event_comes_after_the_call_returned() {
        var cut = RenderChip(timeout: TimeSpan.FromMilliseconds(50));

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

    /// <summary>
    /// A link change reaches the chip once (as "everything may have changed"), not once through its item watch and again through
    /// a link watch: it costs the chip what one event about its own turnout costs.
    /// </summary>
    [Test]
    public async Task A_link_change_wakes_the_chip_once() {
        var cut = RenderChip();
        var delivered = 0;
        _session.State!.WatchLink(() => _ = _ctx.Renderer.Dispatcher.InvokeAsync(() => delivered++));
        var item = DeliveredAfterTheChip(new StateKey(StateKind.Turnout, "t1"));

        // A render count includes the inner chip's, which renders when what it shows changes: so does each event here.
        var before = cut.RenderCount;
        SetPosition("t1", DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        Assert.That(() => item(), Is.EqualTo(1).After(5000, 10));
        var oneWake = cut.RenderCount - before;

        before = cut.RenderCount;
        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        Assert.That(() => delivered, Is.EqualTo(1).After(5000, 10));
        Assert.That(() => item(), Is.EqualTo(2).After(5000, 10));

        Assert.Multiple(() => {
            Assert.That(Chip(cut).TextContent, Does.Contain("not known"));
            Assert.That(cut.RenderCount - before, Is.EqualTo(oneWake));
        });
    }

    /// <summary>A link loss ends "changing" even while the command's call has not returned.</summary>
    [Test]
    public async Task A_lost_link_ends_changing_while_the_call_is_out() {
        var hang = new TaskCompletionSource();
        _control.OnCall = _ => hang.Task;
        var cut = RenderChip();
        Chip(cut).Click();
        cut.WaitForState(() => Chip(cut).TextContent.Contains("changing"), Wait);

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForState(() => Chip(cut).TextContent.Contains("not known"), Wait);
        Assert.That(Chip(cut).HasAttribute("aria-busy"), Is.False);
        await cut.InvokeAsync(hang.SetResult);
    }

    [TestCase(DCCTurnoutState.Closed, "closed")]
    [TestCase(DCCTurnoutState.Thrown, "thrown")]
    public void The_full_id_and_state_are_in_the_title(DCCTurnoutState position, string word) {
        var id = "Main-line-crossover-at-the-far-end-of-the-yard";
        _control.State = FakeControl.SnapshotOf(turnouts: [new TurnoutConfig(id, "sim", 2)]);
        SetPosition(id, position);
        var cut = RenderChip(id);

        Assert.That(Chip(cut).GetAttribute("title"), Is.EqualTo($"{id}: {word}"));
    }

    [Test]
    public void A_chip_that_takes_taps_is_not_marked_disabled() {
        var cut = RenderChip();

        Assert.That(Chip(cut).HasAttribute("aria-disabled"), Is.False);
    }

    [Test]
    public void While_changing_the_chip_says_taps_do_nothing_and_stays_focusable() {
        var hang = new TaskCompletionSource();
        _control.OnCall = _ => hang.Task;
        var cut = RenderChip();
        Chip(cut).Click();

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Chip(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(Chip(cut).HasAttribute("disabled"), Is.False, "still focusable");
            Assert.That(Chip(cut).ClassList, Does.Contain("dcc-chip--inert"));
        }), Wait);
        hang.SetResult();
    }

    [Test]
    public async Task While_the_link_is_lost_the_chip_says_taps_do_nothing() {
        var cut = RenderChip();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Chip(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(Chip(cut).HasAttribute("disabled"), Is.False, "still focusable");
        }), Wait);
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
        var delivered = DeliveredAfterTheChip(new StateKey(StateKind.Turnout, "t1"));

        SetPosition("t1", DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));

        Assert.That(() => delivered(), Is.EqualTo(1).After(5000, 10));
        Assert.That(Chip(cut).TextContent, Does.Contain("closed"));
    }

    // ---- helpers

    private void SetPosition(string id, DCCTurnoutState position, DCCTurnoutState? commanded = null) =>
        _control.State = _control.State with {
            Turnouts = _control.State.Turnouts.Select(t => t.Id == id ? t with { Position = position, Commanded = commanded } : t).ToList()
        };

    /// <summary>The chip, waiting <paramref name="timeout"/> (a minute unless given: longer than any test) for word after a call.</summary>
    private IRenderedComponent<TurnoutChip> RenderChip(string id = "t1", TimeSpan? timeout = null) =>
        _ctx.Render<TurnoutChip>(p => p.Add(c => c.TurnoutId, id)
                                       .Add(c => c.NoEventTimeout, timeout ?? TimeSpan.FromMinutes(1))
                                       .AddCascadingValue(_session.State!));

    /// <summary>
    /// How many times <paramref name="key"/> has been woken, counted on the renderer's dispatcher by a watcher added after the
    /// chip's: once it counts, the chip has had the same wake and anything it queued on the dispatcher has run.
    /// </summary>
    private Func<int> DeliveredAfterTheChip(StateKey key) {
        var count = 0;
        _session.State!.Watch(key, () => _ = _ctx.Renderer.Dispatcher.InvokeAsync(() => count++));
        return () => count;
    }

    private static IElement Chip(IRenderedComponent<TurnoutChip> cut) => cut.Find("button");

    private IReadOnlyList<NotificationMessage> Notifications() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();
}
