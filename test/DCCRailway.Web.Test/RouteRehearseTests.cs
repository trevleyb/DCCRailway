using Bunit;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Editing;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test;

/// <summary>A route's clashes and what setting it would do, worked out in the browser from the live snapshot and the typing.</summary>
[TestFixture]
public class RouteRehearseTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    // The fixture has t1 normal, t2 thrown, and r1 (t1 normal, t2 thrown); r2 needs t1 thrown and t2 thrown.
    private static readonly RouteConfig R2 = new("r2", [new RouteTurnout("t1", "thrown"), new RouteTurnout("t2", "thrown")]);

    private BunitContext _ctx = null!;
    private FakeControl? _control;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        if (_control is not null) await _control.DisposeAsync();
        _session = null;
        _control = null;
    }

    private async Task<IRenderedComponent<RouteRehearse>> RenderAsync(RouteConfig item, RouteState r1 = RouteState.Inactive, string? savedId = null,
                                                                       Func<RailwaySnapshot, RailwaySnapshot>? change = null) {
        var s = Railway([], route: r1);
        _control = new FakeControl(change is null ? s : change(s));
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<RouteRehearse>(p => p.Add(c => c.Item, item).Add(c => c.SavedId, savedId).AddCascadingValue(_session.State!));
    }

    private static IReadOnlyList<string> Would(IRenderedComponent<RouteRehearse> cut) => [.. cut.FindAll(".dcc-would li").Select(l => l.TextContent.Trim())];
    private static IReadOnlyList<string> Clashes(IRenderedComponent<RouteRehearse> cut) => [.. cut.FindAll(".dcc-clashes li").Select(l => l.TextContent.Trim())];

    [Test]
    public async Task It_says_what_would_move_and_stay() {
        var cut = await RenderAsync(R2);

        Assert.That(Would(cut), Is.EqualTo(new[] { "move t1 (normal → thrown)", "leave t2 as it is (thrown)" }));
    }

    [Test]
    public async Task A_turnout_not_known_would_move() {
        var cut = await RenderAsync(R2, change: s => s with { Turnouts = [s.Turnouts[0] with { Position = DCCTurnoutState.Unknown }, s.Turnouts[1]] });

        Assert.That(Would(cut), Does.Contain("move t1 (not known → thrown)"));
    }

    [Test]
    public async Task It_says_which_set_route_it_would_unset() {
        var cut = await RenderAsync(R2, RouteState.Active);

        Assert.That(Would(cut), Does.Contain("unset r1 (needs t1 the other way)"));
    }

    [Test]
    public async Task Clashes_list_the_other_routes() {
        var cut = await RenderAsync(R2);

        Assert.Multiple(() => {
            Assert.That(Clashes(cut), Is.EqualTo(new[] { "r1: t1" }));
            Assert.That(cut.Find(".dcc-clashes a").GetAttribute("href"), Is.EqualTo("routes/r1"));
        });
    }

    [Test]
    public async Task The_saved_route_is_not_its_own_clash() {
        var cut = await RenderAsync(new RouteConfig("r1-renamed", [new RouteTurnout("t1", "thrown")]), savedId: "r1");

        Assert.That(cut.Find(".dcc-clashes").TextContent, Does.Contain("No other route needs these turnouts the other way."));
    }

    [Test]
    public async Task It_follows_the_typing() {
        var cut = await RenderAsync(R2);

        cut.Render(p => p.Add(c => c.Item, new RouteConfig("r2", [])));

        Assert.That(cut.Find(".dcc-would").TextContent, Does.Contain("Add steps to see what setting it would do."));
    }

    [Test]
    public async Task It_follows_the_turnouts_live() {
        var cut = await RenderAsync(R2);

        _control!.State = _control.State with { Turnouts = [_control.State.Turnouts[0] with { Position = DCCTurnoutState.Thrown }, _control.State.Turnouts[1]] };
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));

        cut.WaitForAssertion(() => Assert.That(Would(cut), Does.Contain("leave t1 as it is (thrown)")), Wait);
    }
}
