using DCCRailway.Service.Config;
using DCCRailway.Web.Shell;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>The quick-actions bar's finder (R6): what typing finds, and which action Enter does.</summary>
[TestFixture]
public class QuickActionsTests {
    private static readonly RailwayConfig Config = new() {
        Locos = [new LocoConfig("gp9", 3204, null, true) { Name = "GP9" }, new LocoConfig("switcher", 42, null)],
        Turnouts = [new TurnoutConfig("t1", "sim", 1) { Name = "Main crossover" }, new TurnoutConfig("t2", "sim", 2), new TurnoutConfig("t10", "sim", 10)],
        Lights = [new LightConfig("lt1", "sim", 20) { Name = "Platform" }],
        Blocks = [new BlockConfig("status", []), new BlockConfig("A", [])],
        Routes = [new RouteConfig("A-to-D", [new RouteTurnout("t1", "normal")])]
    };

    private static readonly StateWords Heritage = StateWords.Of(Styles.BuiltIn.First(s => s.Words?.Turnout == "normal-reverse"));

    private static IReadOnlyList<QuickResult> Find(string typed, StateWords? words = null) => QuickActions.Find(typed, Config, words ?? StateWords.Default);

    [Test]
    public void A_loco_can_be_driven_or_opened_and_opens_first() {
        var r = Find("gp9").First();

        Assert.Multiple(() => {
            Assert.That((r.Section, r.Kind, r.Id, r.Text), Is.EqualTo((Section.Roster, "loco", "gp9", "gp9 · GP9")));
            Assert.That(r.Actions.Select(a => (a.Verb, a.Text)), Is.EqualTo(new[] { (QuickVerb.Open, "Open"), (QuickVerb.Drive, "Drive") }));
            Assert.That(r.Href, Is.EqualTo("/roster?item=gp9"));
        });
    }

    [Test]
    public void A_verb_first_makes_its_action_the_default() {
        Assert.Multiple(() => {
            Assert.That(Find("drive gp9").First().Default.Verb, Is.EqualTo(QuickVerb.Drive));
            Assert.That(Find("throw t1").First().Default, Is.EqualTo(new QuickAction(QuickVerb.Throw, "Thrown")));
            Assert.That(Find("close t1").First().Default.Verb, Is.EqualTo(QuickVerb.Close));
            Assert.That(Find("set A-to-D").First().Default.Verb, Is.EqualTo(QuickVerb.Set));
            Assert.That(Find("on lt1").First().Default.Verb, Is.EqualTo(QuickVerb.On));
            Assert.That(Find("t1").First().Default.Verb, Is.EqualTo(QuickVerb.Open), "no verb: Enter opens");
            Assert.That(Find("drive t1").First().Default.Verb, Is.EqualTo(QuickVerb.Open), "a verb the item cannot do changes nothing");
        });
    }

    [Test]
    public void The_styles_words_are_verbs() {
        var normal = Find("normal t1", Heritage).First();
        Assert.That(normal.Default, Is.EqualTo(new QuickAction(QuickVerb.Close, "Normal")));
        Assert.That(Find("reverse t1", Heritage).First().Default, Is.EqualTo(new QuickAction(QuickVerb.Throw, "Reverse")));
        Assert.That(Find("thrown t1").First().Default.Verb, Is.EqualTo(QuickVerb.Throw), "Cobalt's word");
        Assert.That(normal.Actions.Select(a => a.Text), Is.EqualTo(new[] { "Normal", "Open", "Reverse" }));
    }

    [Test]
    public void An_exact_id_comes_first() {
        Assert.That(Find("t1").Select(r => r.Id), Is.EqualTo(new[] { "t1", "t10", "lt1" }), "exact, then starts with, then contains");
        Assert.That(Find("status").Select(r => (r.Kind, r.Id)), Is.EqualTo(new[] { ("block", "status"), ("section", "Status") }));
    }

    [Test]
    public void Names_are_found_case_ignored() {
        Assert.That(Find("crossover").Single().Id, Is.EqualTo("t1"));
        Assert.That(Find("PLATFORM").Single().Href, Is.EqualTo("/accessories/lights?item=lt1"));
    }

    [Test]
    public void A_verb_alone_lists_what_it_can_act_on() {
        Assert.That(Find("throw").Select(r => r.Id), Is.EqualTo(new[] { "t1", "t2", "t10" }));
        Assert.That(Find("throw").All(r => r.Default.Verb == QuickVerb.Open), "final review I1: no item named, so Enter only opens");
    }

    [Test]
    public void Nothing_typed_finds_nothing_and_at_most_eight_show() {
        Assert.That(Find("  "), Is.Empty);
        var many = new RailwayConfig { Turnouts = Enumerable.Range(1, 20).Select(n => new TurnoutConfig($"t{n}", "sim", n)).ToList() };
        Assert.That(QuickActions.Find("t", many, StateWords.Default), Has.Count.EqualTo(8));
    }

    [Test] // final review I3: a first word that is a verb or a style word starts a name: the name wins
    public void A_name_that_starts_with_a_verb_is_searched_for() {
        var config = Config with { Routes = [new RouteConfig("r1", []) { Name = "Set out siding" }],
                                   Turnouts = [new TurnoutConfig("t1", "sim", 1) { Name = "Normal yard throat" }] };

        Assert.That(QuickActions.Find("set out siding", config, StateWords.Default).Single().Default.Verb, Is.EqualTo(QuickVerb.Open));
        Assert.That(QuickActions.Find("normal yard", config, Heritage).Single().Default.Verb, Is.EqualTo(QuickVerb.Open));
        Assert.That(QuickActions.Find("reverse t1", config, Heritage).First().Default.Verb, Is.EqualTo(QuickVerb.Throw), "no name of its own: a verb");
    }
}
