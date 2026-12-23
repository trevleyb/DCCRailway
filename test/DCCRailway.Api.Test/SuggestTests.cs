using DCCRailway.Service.Config;
using DCCRailway.Service.Topology;
using static DCCRailway.Api.Test.TopologyTests;

namespace DCCRailway.Api.Test;

/// <summary>Routes suggested from the plan: one for each way between two ends of track that passes a turnout.</summary>
public class SuggestTests {
    private static PieceConfig Buffer(int col, int row) => new("end-t", col, row);

    // An entry at 0 (loose to the west) and a ladder of two left turnouts feeding three sidings:
    // t1 thrown → 6 at (3,2); t1 normal, t2 thrown → 8 at (5,2); t1 normal, t2 normal → 4 at (4,3).
    private static PanelConfig Ladder(string id = "yard", string? entryBlock = null, string? siding1Block = null) => Panel(id,
        S(0, 3) with { Block = entryBlock }, new PieceConfig("turnout-left", 1, 3) { Turnout = "t1" }, S(2, 3),
        new PieceConfig("turnout-left", 3, 3) { Turnout = "t2" }, Buffer(4, 3),
        new PieceConfig("corner", 2, 2) { Rotation = 180 }, Buffer(3, 2) with { Block = siding1Block },
        new PieceConfig("corner", 4, 2) { Rotation = 180 }, Buffer(5, 2));

    private static string Key(RouteSuggestion s) => string.Join(" ", s.Path.Turnouts.OrderBy(t => t.Turnout).Select(t => $"{t.Turnout}:{t.Position}")); // travel order varies

    [Test]
    public void A_ladder_of_three_suggests_a_route_to_each_siding() {
        var suggestions = TrackTopology.Of(Layout(Ladder())).Suggest([]);

        Assert.Multiple(() => {
            Assert.That(suggestions.Select(Key), Is.EquivalentTo(new[] { "t1:thrown", "t1:normal t2:thrown", "t1:normal t2:normal" }));
            Assert.That(suggestions.Select(s => s.From.Piece), Is.All.EqualTo(0), "from the open end towards the buffer");
            Assert.That(suggestions.Single(s => Key(s) == "t1:normal t2:thrown").Path.Turnouts.Select(t => t.Turnout), Is.EqualTo(new[] { "t1", "t2" }),
                "in travel order from the entry");
        });
    }

    [Test] // R8 final review M1: a throat run into a turntable stopped being a route end
    public void A_yard_whose_throat_runs_into_a_turntable_is_suggested() {
        var yard = Ladder() with { Pieces = [.. Ladder().Pieces.Select(p => p with { Col = p.Col + 3 }), new PieceConfig("turntable", 0, 2) { Width = 3, Height = 3, Turntable = "tt" }] };

        var suggestions = TrackTopology.Of(Layout(yard)).Suggest([]);

        Assert.That(suggestions.Select(Key), Is.EquivalentTo(new[] { "t1:thrown", "t1:normal t2:thrown", "t1:normal t2:normal" }));
    }

    [Test]
    public void A_yard_reached_through_a_link_is_suggested() {
        // the ladder one column east, its entry running into a link to the main line, which links back: the entry is not loose
        var yard = Ladder() with { Pieces = [.. Ladder().Pieces.Select(p => p with { Col = p.Col + 1 }), new PieceConfig("link", 0, 3) { Panel = "main", Rotation = 180 }] };
        var main = Panel("main", S(0, 0), new PieceConfig("link", 1, 0) { Panel = "yard" });
        var t = TrackTopology.Of(Layout(main, yard));
        Assert.That(t.LooseEnds.Select(e => e.Place), Does.Not.Contain(new TrackPlace("yard", 0)), "the entry joins the main line");

        var suggestions = t.Suggest([]);

        Assert.Multiple(() => {
            Assert.That(suggestions.Select(Key), Is.EquivalentTo(new[] { "t1:thrown", "t1:normal t2:thrown", "t1:normal t2:normal" }));
            Assert.That(suggestions.Select(x => x.From), Is.All.EqualTo(new TrackPlace("yard", yard.Pieces.Count - 1)), "from the link at the throat");
        });
    }

    [Test]
    public void A_route_already_defined_is_not_suggested() {
        var existing = new RouteConfig("r", [new RouteTurnout("t2", "thrown"), new RouteTurnout("t1", "normal")]);

        Assert.That(TrackTopology.Of(Layout(Ladder())).Suggest([existing]).Select(Key), Is.EquivalentTo(new[] { "t1:thrown", "t1:normal t2:normal" }));
    }

    [Test]
    public void Suggestions_found_on_two_panels_are_offered_once() {
        var suggestions = TrackTopology.Of(Layout(Ladder("whole"), Ladder("a"))).Suggest([]);

        Assert.Multiple(() => {
            Assert.That(suggestions, Has.Count.EqualTo(3));
            Assert.That(suggestions.Select(s => s.From.Panel), Is.All.EqualTo("a"), "the first panel by id");
        });
    }

    [Test]
    public void Plain_track_with_no_turnout_suggests_nothing() =>
        Assert.That(TrackTopology.Of(Layout(Panel("p", Buffer(0, 0) with { Rotation = 180 }, S(1, 0), Buffer(2, 0)))).Suggest([]), Is.Empty);

    [Test]
    public void A_path_with_a_problem_is_not_suggested() {
        var unnamed = Ladder() with { Pieces = [.. Ladder().Pieces.Select((p, i) => i == 1 ? p with { Turnout = null } : p)] };

        Assert.That(TrackTopology.Of(Layout(unnamed)).Suggest([]), Is.Empty, "every way passes the unnamed turnout");
    }

    [Test]
    public void Names_come_from_the_end_blocks() {
        var s = TrackTopology.Of(Layout(Ladder(entryBlock: "Main", siding1Block: "Siding 1"))).Suggest([]).Single(x => Key(x) == "t1:thrown");

        Assert.That(new[] { s.FromName, s.ToName }, Is.EquivalentTo(new[] { "Main", "Siding 1" }));
        var other = TrackTopology.Of(Layout(Ladder(entryBlock: "Main"))).Suggest([]).Single(x => Key(x) == "t1:normal t2:normal");
        Assert.That(new[] { other.FromName, other.ToName }, Is.EquivalentTo(new string?[] { "Main", null }));
    }
}
