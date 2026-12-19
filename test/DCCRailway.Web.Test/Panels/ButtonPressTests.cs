using DCCRailway.Common.Types;
using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>What a press of a panel button sends: its own turnouts, then the buttons it sets, each turnout once.</summary>
[TestFixture]
public class ButtonPressTests {
    private static PieceConfig Button(string name, PieceTurnoutAction[]? turnouts = null, PieceButtonAction[]? buttons = null) =>
        new("button", 0, 0) { Name = name, Turnouts = turnouts, Buttons = buttons };

    [Test]
    public void A_button_sets_its_turnouts_for_on_and_for_off() {
        var button = Button("Turnout115", [new PieceTurnoutAction("NT115") { WhenOn = "thrown", WhenOff = "closed" }]);
        var panel = new PanelConfig("p", 4, 4, [button]);

        Assert.That(ButtonPress.Plan(panel, button, true), Is.EqualTo(new[] { ("NT115", DCCTurnoutState.Thrown) }));
        Assert.That(ButtonPress.Plan(panel, button, false), Is.EqualTo(new[] { ("NT115", DCCTurnoutState.Closed) }));
    }

    [Test]
    public void A_value_left_unset_leaves_the_turnout() {
        var button = Button("go", [new PieceTurnoutAction("t1") { WhenOn = "thrown" }, new PieceTurnoutAction("t2") { WhenOff = "closed" }]);
        var panel = new PanelConfig("p", 4, 4, [button]);

        Assert.That(ButtonPress.Plan(panel, button, true), Is.EqualTo(new[] { ("t1", DCCTurnoutState.Thrown) }));
        Assert.That(ButtonPress.Plan(panel, button, false), Is.EqualTo(new[] { ("t2", DCCTurnoutState.Closed) }));
    }

    [Test]
    public void The_turntable_button_switches_the_others_off() {
        var names = Enumerable.Range(1, 13).Select(i => $"Road{i}").ToList();
        var buttons = names.Select(name => Button(name,
            [new PieceTurnoutAction("T" + name) { WhenOn = "thrown", WhenOff = "closed" }],
            [.. names.Where(other => other != name).Select(other => new PieceButtonAction(other) { WhenOn = "off" })])).ToList();
        var panel = new PanelConfig("turntable", 8, 8, buttons);

        var plan = ButtonPress.Plan(panel, buttons[4], true);

        Assert.Multiple(() => {
            Assert.That(plan[0], Is.EqualTo(("TRoad5", DCCTurnoutState.Thrown)), "its own turnout first");
            Assert.That(plan, Has.Count.EqualTo(13));
            Assert.That(plan.Skip(1), Is.All.Matches<(string, DCCTurnoutState)>(p => p.Item2 == DCCTurnoutState.Closed));
            Assert.That(plan.Select(p => p.Item1), Is.Unique);
        });
    }

    [Test]
    public void Buttons_that_set_each_other_end_and_send_each_turnout_once() {
        var a = Button("A", [new PieceTurnoutAction("t1") { WhenOn = "thrown" }], [new PieceButtonAction("B") { WhenOn = "on" }]);
        var b = Button("B", [new PieceTurnoutAction("t2") { WhenOn = "thrown" }, new PieceTurnoutAction("t1") { WhenOn = "closed" }],
            [new PieceButtonAction("A") { WhenOn = "on" }]);
        var panel = new PanelConfig("p", 4, 4, [a, b]);

        Assert.That(ButtonPress.Plan(panel, a, true), Is.EqualTo(new[] { ("t1", DCCTurnoutState.Thrown), ("t2", DCCTurnoutState.Thrown) }));
    }

    [Test]
    public void The_pressed_buttons_own_setting_wins_over_one_it_sets() {
        var a = Button("A", [new PieceTurnoutAction("t1") { WhenOn = "closed" }], [new PieceButtonAction("B") { WhenOn = "off" }]);
        var b = Button("B", [new PieceTurnoutAction("t1") { WhenOff = "thrown" }, new PieceTurnoutAction("t2") { WhenOff = "thrown" }]);
        var panel = new PanelConfig("p", 4, 4, [a, b]);

        Assert.That(ButtonPress.Plan(panel, a, true), Is.EqualTo(new[] { ("t1", DCCTurnoutState.Closed), ("t2", DCCTurnoutState.Thrown) }));
    }

    [Test]
    public void A_button_naming_a_button_not_on_the_panel_sets_only_its_own() {
        var a = Button("A", [new PieceTurnoutAction("t1") { WhenOn = "closed" }], [new PieceButtonAction("Gone") { WhenOn = "on" }]);

        Assert.That(ButtonPress.Plan(new PanelConfig("p", 4, 4, [a]), a, true), Is.EqualTo(new[] { ("t1", DCCTurnoutState.Closed) }));
    }
}
