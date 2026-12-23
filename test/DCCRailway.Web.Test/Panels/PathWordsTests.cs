using DCCRailway.Common.Types;
using DCCRailway.Client;
using DCCRailway.Service.Topology;
using DCCRailway.Web.Panels;
using DCCRailway.Web.State;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Where a train on a tapped piece of track would go, in words, and which legs light up.</summary>
public class PathWordsTests {
    [TestCase(WalkEnd.Loop, null, "it runs round and comes back here")]
    [TestCase(WalkEnd.TooFar, null, "it runs on for more than 500 pieces")]
    [TestCase(WalkEnd.LooseEnd, null, "it runs to the end of the drawn track")]
    [TestCase(WalkEnd.SetAgainst, "t1", "it stops at turnout t1, set against it")]
    [TestCase(WalkEnd.NotKnown, "t1", "it reaches turnout t1, whose position is not known")]
    [TestCase(WalkEnd.NotKnown, null, "it reaches a turnout with no number")]
    public void Each_end_in_words(WalkEnd end, string? turnout, string words) =>
        Assert.That(PathWords.Sentence([new([], end, turnout), new([], WalkEnd.Buffer, null)]),
            Is.EqualTo($"One way, {words}. The other way, it runs to the buffer stop at the end."));

    [Test]
    public void One_leg_says_the_other_end_is_the_end_of_the_track() =>
        Assert.That(PathWords.Sentence([new([], WalkEnd.Loop, null)]),
            Is.EqualTo("One way, it runs round and comes back here. The other end is the end of the track."));

    [Test]
    public void No_walk_says_nothing() => Assert.That(PathWords.Sentence([]), Is.Empty);

    [Test]
    public void A_turnout_state_is_as_the_server_reports_it() {
        var set = PathWords.State(Railway([]), LinkState.Live);
        Assert.That((set("t1"), set("t2"), set("gone")), Is.EqualTo(((DCCTurnoutState?)DCCTurnoutState.Closed, (DCCTurnoutState?)DCCTurnoutState.Thrown, (DCCTurnoutState?)null)));
    }

    [Test]
    public void With_the_link_down_no_turnout_is_known() => Assert.That(PathWords.State(Railway([]), LinkState.Lost)("t1"), Is.Null);

    [Test]
    public void The_lit_legs_are_those_walked_on_this_panel_and_the_tapped_piece() {
        var ways = new List<WalkedPath> {
            new([new(new TrackPlace("p", 1), 6, 2), new(new TrackPlace("q", 0), 6, 2)], WalkEnd.LooseEnd, null),
            new([new(new TrackPlace("p", 3), 2, null)], WalkEnd.SetAgainst, "t1")
        };
        var lit = PathWords.Traced(ways, "p", 2, [2, 6]);
        Assert.Multiple(() => {
            Assert.That(lit.Keys.Order(), Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(lit[1].Order(), Is.EqualTo(new[] { 2, 6 }));
            Assert.That(lit[3], Is.EqualTo(new[] { 2 }));
            Assert.That(lit[2].Order(), Is.EqualTo(new[] { 2, 6 }));
        });
    }
}
