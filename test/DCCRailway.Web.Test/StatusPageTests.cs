using Bunit;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

[TestFixture]
public class StatusPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task Lists_every_turnout_with_counts() {
        SetTurnouts(("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Layout status"));
            Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("2 turnouts, 1 thrown, 0 not known"));
            Assert.That(ChipNames(cut), Is.EqualTo(new[] { "Turnout t1, thrown", "Turnout t2, closed" }), "in config order");
        });
    }

    [Test]
    public async Task One_turnout_is_said_in_the_singular() {
        SetTurnouts(("t1", DCCTurnoutState.Unknown));
        var cut = await RenderStatusAsync();

        Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("1 turnout, 0 thrown, 1 not known"));
    }

    [Test]
    public async Task Says_so_when_there_are_no_turnouts() {
        SetTurnouts();
        var cut = await RenderStatusAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("No turnouts defined yet"));
            Assert.That(cut.FindAll("button"), Is.Empty);
        });
    }

    [Test]
    public async Task Counts_follow_a_turnout_change() {
        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Thrown));
        await _control.RaiseAsync(new TurnoutPositionChanged("t2", DCCTurnoutState.Thrown, TurnoutSource.Feedback));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("2 turnouts, 1 thrown, 0 not known")), Wait);
    }

    [Test]
    public async Task While_the_link_is_lost_every_turnout_counts_as_not_known() {
        SetTurnouts(("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Disconnected, null));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("2 turnouts, 0 thrown, 2 not known")), Wait);
    }

    [Test]
    public async Task Follows_a_config_change() {
        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed), ("t3", DCCTurnoutState.Unknown));
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll("button.dcc-chip"), Has.Count.EqualTo(3));
            Assert.That(cut.Find(".dcc-counts").TextContent.Trim(), Is.EqualTo("3 turnouts, 0 thrown, 1 not known"));
        }), Wait);
    }

    [Test]
    public async Task After_a_restart_a_removed_turnout_is_gone() {
        SetTurnouts(("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Closed));
        var cut = await RenderStatusAsync();

        SetTurnouts(("t1", DCCTurnoutState.Closed));
        await _control.RaiseAsync(new ServiceRestarted());

        cut.WaitForAssertion(() => Assert.That(ChipNames(cut), Is.EqualTo(new[] { "Turnout t1, closed" })), Wait);
    }

    [Test]
    public async Task No_snapshot_yet_shows_the_heading_and_no_list() {
        SetTurnouts(("t1", DCCTurnoutState.Closed));
        _control.SnapshotError = new InvalidOperationException(StateMirror.UnavailableText);
        var cut = await RenderStatusAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Layout status"));
            Assert.That(cut.FindAll("button"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("No turnouts defined yet"));
        });
    }

    [Test]
    public async Task Home_goes_to_the_status_page() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();

        _ctx.Render<Home>();

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "status"));
    }

    // ---- helpers

    private void SetTurnouts(params (string Id, DCCTurnoutState Position)[] turnouts) {
        var snapshot = FakeControl.SnapshotOf(turnouts: turnouts.Select((t, i) => new TurnoutConfig(t.Id, "sim", i + 1)).ToList());
        _control.State = snapshot with {
            Turnouts = snapshot.Turnouts.Select((t, i) => t with { Position = turnouts[i].Position }).ToList()
        };
    }

    private async Task<IRenderedComponent<Status>> RenderStatusAsync() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<Status>(p => p.AddCascadingValue(_session.State!));
    }

    private static IReadOnlyList<string?> ChipNames(IRenderedComponent<Status> cut) =>
        cut.FindAll("button.dcc-chip").Select(b => b.GetAttribute("aria-label")).ToList();
}
