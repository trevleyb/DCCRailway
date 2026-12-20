using DCCRailway.Common.Types;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;

namespace DCCRailway.Api.Test;

/// <summary>Routes that clash (need a turnout both ways), and a route rehearsed: what would move, what stays, what it would unset.</summary>
public class RouteClashTests {
    private static RouteConfig R(string id, params (string Turnout, string Position)[] turnouts) =>
        new(id, [.. turnouts.Select(t => new RouteTurnout(t.Turnout, t.Position))]);

    private static readonly RouteConfig Siding1 = R("s1", ("t1", "thrown"));
    private static readonly RouteConfig Siding2 = R("s2", ("t1", "normal"), ("t2", "thrown"));
    private static readonly RouteConfig Siding3 = R("s3", ("t1", "normal"), ("t2", "normal"));
    private static readonly RouteConfig Elsewhere = R("e", ("t9", "thrown"));

    [Test]
    public void Routes_needing_a_turnout_both_ways_clash() {
        Assert.Multiple(() => {
            Assert.That(RouteClashes.With(Siding1, [Siding1, Siding2, Siding3, Elsewhere]).Select(c => $"{c.Route}:{string.Join(",", c.Turnouts)}"),
                Is.EqualTo(new[] { "s2:t1", "s3:t1" }));
            Assert.That(RouteClashes.With(Siding2, [Siding3]).Single().Turnouts, Is.EqualTo(new[] { "t2" }));
            var all = RouteClashes.Of([Siding1, Siding2, Siding3, Elsewhere]);
            Assert.That(all["s1"].Select(c => c.Route), Is.EqualTo(new[] { "s2", "s3" }));
            Assert.That(all["e"], Is.Empty);
        });
    }

    [Test]
    public void Routes_sharing_a_turnout_the_same_way_do_not_clash() =>
        Assert.That(RouteClashes.With(Siding2, [R("x", ("t1", "normal"))]), Is.Empty);

    [Test]
    public void Rehearsal_lists_what_would_move_and_what_stays() {
        var r = RouteRehearsal.Of([Siding2], "s2", t => t == "t1" ? DCCTurnoutState.Closed : DCCTurnoutState.Closed, _ => RouteState.Inactive);

        Assert.Multiple(() => {
            Assert.That(r.Route, Is.EqualTo("s2"));
            Assert.That(r.Moves, Is.EqualTo(new[] { new RehearsedTurnout("t2", DCCTurnoutState.Closed, DCCTurnoutState.Thrown) }));
            Assert.That(r.Stays, Is.EqualTo(new[] { new RehearsedTurnout("t1", DCCTurnoutState.Closed, DCCTurnoutState.Closed) }));
            Assert.That(r.Unsets, Is.Empty);
        });
    }

    [Test]
    public void Rehearsal_counts_a_turnout_not_known_as_moving() {
        var r = RouteRehearsal.Of([Siding1], "s1", _ => DCCTurnoutState.Unknown, _ => RouteState.Inactive);

        Assert.That(r.Moves, Is.EqualTo(new[] { new RehearsedTurnout("t1", null, DCCTurnoutState.Thrown) }));
    }

    [Test]
    public void Rehearsal_lists_set_routes_it_would_unset() {
        var states = new Dictionary<string, RouteState> { ["s1"] = RouteState.Inactive, ["s2"] = RouteState.Active, ["s3"] = RouteState.Setting };

        var r = RouteRehearsal.Of([Siding1, Siding2, Siding3, Elsewhere], "s1", _ => DCCTurnoutState.Closed, id => states.GetValueOrDefault(id));

        Assert.That(r.Unsets.Select(c => c.Route), Is.EqualTo(new[] { "s2", "s3" }));
    }

    [Test]
    public void Rehearsing_an_unknown_route_throws() =>
        Assert.Throws<KeyNotFoundException>(() => RouteRehearsal.Of([Siding1], "gone", _ => DCCTurnoutState.Closed, _ => RouteState.Inactive));
}
