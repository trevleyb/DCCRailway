using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>The rules a form follows: which edits a save sends, who uses an item, the rows of a range, and which messages belong to the item.</summary>
[TestFixture]
public class EditsTests {
    /// <summary>A turnout with the given id, as a form would build it before saving.</summary>
    private static TurnoutConfig T(string id) => new(id, "sim", 1);

    /// <summary>Compares two edits by their JSON text, so a <see cref="JsonElement"/> inside is compared by value, not by reference.</summary>
    private static readonly IEqualityComparer<ConfigEdit> EditComparer = new EditByText();

    private sealed class EditByText : IEqualityComparer<ConfigEdit> {
        public bool Equals(ConfigEdit? a, ConfigEdit? b) => Text(a) == Text(b);
        public int GetHashCode(ConfigEdit e) => Text(e).GetHashCode(StringComparison.Ordinal);

        private static string Text(ConfigEdit? e) => e switch {
            null                              => "",
            ConfigEdit.Add x                  => $"add {x.Kind} {x.Item.GetRawText()}",
            ConfigEdit.Update x               => $"update {x.Kind} {x.Id} {x.Item.GetRawText()}",
            ConfigEdit.Rename x               => $"rename {x.Kind} {x.OldId} {x.NewId}",
            ConfigEdit.Remove x               => $"remove {x.Kind} {x.Id}",
            _                                 => e.ToString() ?? ""
        };
    }

    // --- Save ---

    [Test]
    public void Adding_sends_one_add() =>
        Assert.That(Edits.Save(ConfigKind.Turnouts, null, "t3", T("t3"), exists: false),
            Is.EqualTo(new ConfigEdit[] { new ConfigEdit.Add(ConfigKind.Turnouts, Edits.Item(T("t3"))) }).Using(EditComparer));

    [Test]
    public void Updating_under_the_same_id_sends_one_update() =>
        Assert.That(Edits.Save(ConfigKind.Turnouts, "t1", "t1", T("t1"), exists: true),
            Is.EqualTo(new ConfigEdit[] { new ConfigEdit.Update(ConfigKind.Turnouts, "t1", Edits.Item(T("t1"))) }).Using(EditComparer));

    [Test]
    public void A_rename_goes_first_then_the_update_under_the_new_id() =>
        Assert.That(Edits.Save(ConfigKind.Turnouts, "t1", "t9", T("t9"), exists: true),
            Is.EqualTo(new ConfigEdit[] {
                new ConfigEdit.Rename(ConfigKind.Turnouts, "t1", "t9"),
                new ConfigEdit.Update(ConfigKind.Turnouts, "t9", Edits.Item(T("t9"))),
            }).Using(EditComparer));

    [Test]
    public void Saving_over_an_item_removed_elsewhere_adds_it() =>
        Assert.That(Edits.Save(ConfigKind.Turnouts, "t1", "t1", T("t1"), exists: false),
            Is.EqualTo(new ConfigEdit[] { new ConfigEdit.Add(ConfigKind.Turnouts, Edits.Item(T("t1"))) }).Using(EditComparer));

    // --- Item ---

    [Test]
    public void An_item_keeps_every_field_it_had() {
        var t = new TurnoutConfig("t1", "sim", 1, "none", "s1", true, 700) { Name = "Main crossover", Area = "Main line", Note = "the junction" };
        var json = Edits.Item(t with { Name = "Main" });

        Assert.Multiple(() => {
            Assert.That(json.GetProperty("id").GetString(), Is.EqualTo("t1"));
            Assert.That(json.GetProperty("connection").GetString(), Is.EqualTo("sim"));
            Assert.That(json.GetProperty("address").GetInt32(), Is.EqualTo(1));
            Assert.That(json.GetProperty("startup").GetString(), Is.EqualTo("none"));
            Assert.That(json.GetProperty("feedback").GetString(), Is.EqualTo("s1"));
            Assert.That(json.GetProperty("feedbackInvert").GetBoolean(), Is.True);
            Assert.That(json.GetProperty("feedbackSettleMs").GetInt32(), Is.EqualTo(700));
            Assert.That(json.GetProperty("area").GetString(), Is.EqualTo("Main line"));
            Assert.That(json.GetProperty("note").GetString(), Is.EqualTo("the junction"));
            Assert.That(json.GetProperty("name").GetString(), Is.EqualTo("Main")); // only the name changed
        });
    }

    // --- Same ---

    [Test]
    public void Same_is_true_for_equal_items_and_false_for_a_changed_field() {
        Assert.Multiple(() => {
            Assert.That(Edits.Same(T("t1"), T("t1")), Is.True);
            Assert.That(Edits.Same(T("t1"), T("t1") with { Name = "Main" }), Is.False);
            Assert.That(Edits.Same<TurnoutConfig>(null, null), Is.True);
            Assert.That(Edits.Same(T("t1"), null), Is.False);
        });
    }

    // --- UsesOf ---

    [Test]
    public void Uses_of_a_turnout_list_routes_then_signals() =>
        Assert.That(Edits.UsesOf(Demo(), ConfigKind.Turnouts, "t1"),
            Is.EqualTo(new[] { "route A-to-B", "route A-to-C", "signal A-end" }));

    [Test]
    public void Uses_of_a_block_list_the_signals_whose_rules_bind_it() =>
        Assert.That(Edits.UsesOf(Demo(), ConfigKind.Blocks, "A"),
            Is.EqualTo(new[] { "signal before-A" }));

    [Test]
    public void Uses_of_a_signal_list_the_signals_whose_rules_bind_it() =>
        Assert.That(Edits.UsesOf(Demo(), ConfigKind.Signals, "A-end"),
            Is.EqualTo(new[] { "signal before-A" }));

    [Test]
    public void Uses_of_a_sensor_list_blocks_and_turnout_feedback() {
        var c = new ConfigSnapshot("demo", null, RailwayConfig.DefaultRouteStepMs,
            [], [],
            [new TurnoutConfig("t1", "sim", 1, Feedback: "s1")],
            [],
            [new SensorConfig("s1", "sim", 1, null)],
            [new BlockConfig("A", ["s1"]) { Name = "Block A" }],
            [], [], []);
        Assert.That(Edits.UsesOf(c, ConfigKind.Sensors, "s1"),
            Is.EqualTo(new[] { "block A", "turnout t1 (feedback)" }));
    }

    [Test]
    public void Uses_of_a_light_or_route_are_none() {
        Assert.Multiple(() => {
            Assert.That(Edits.UsesOf(Demo(), ConfigKind.Lights, "lt1"), Is.Empty);
            Assert.That(Edits.UsesOf(Demo(), ConfigKind.Routes, "A-to-B"), Is.Empty);
        });
    }

    // --- Range ---

    [TestCase("t#", 1, 10, 3, "t1@10,t2@11,t3@12")]
    [TestCase("Yard #", 7, 100, 2, "Yard 7@100,Yard 8@101")]
    public void A_range_numbers_ids_and_addresses(string pattern, int first, int address, int count, string expected) {
        var plan = Edits.Range(pattern, first, address, count, null);
        Assert.That(plan.Problem, Is.Null);
        var rows = string.Join(",", plan.Rows.Select(r => $"{r.Id}@{r.Address}"));
        Assert.That(rows, Is.EqualTo(expected));
    }

    [Test]
    public void A_range_fills_the_name_pattern_too() {
        var plan = Edits.Range("t#", 1, 10, 2, "Turnout #");
        Assert.That(plan.Problem, Is.Null);
        Assert.That(plan.Rows.Select(r => r.Name), Is.EqualTo(new[] { "Turnout 1", "Turnout 2" }));
    }

    [Test]
    public void A_range_with_no_name_pattern_leaves_the_name_unset() {
        var plan = Edits.Range("t#", 1, 10, 2, null);
        Assert.That(plan.Rows.Select(r => r.Name), Is.EqualTo(new string?[] { null, null }));
    }

    [TestCase("t", 1, 1, 3, "Put a # in the id where the number goes")]
    [TestCase("t#", 1, 1, 0, "Add between 1 and 500 at a time")]
    [TestCase("t#", 1, 1, 501, "Add between 1 and 500 at a time")]
    [TestCase("t#", 1, 0, 3, "Addresses start at 1")]
    public void A_range_that_cannot_be_made_says_why(string pattern, int first, int address, int count, string problem) {
        var plan = Edits.Range(pattern, first, address, count, null);
        Assert.Multiple(() => {
            Assert.That(plan.Problem, Is.EqualTo(problem));
            Assert.That(plan.Rows, Is.Empty);
        });
    }

    // --- MessagesFor ---

    [Test]
    public void Messages_about_the_item_come_apart_from_the_rest() {
        var items = new ConfigMessage[] {
            new("turnout 't1': bad", "turnouts", "t1"),
            new("duplicate id 't1'", null, "t1"),
            new("route 'r1': bad", "routes", "r1"),
            new("railway: bad", "railway", null),
        };
        var r = EditResult.Refused(items);

        var (mine, others) = Edits.MessagesFor(r, ConfigKind.Turnouts, ["t1"]);

        Assert.Multiple(() => {
            Assert.That(mine, Is.EqualTo(new[] { "turnout 't1': bad", "duplicate id 't1'" }));
            Assert.That(others, Is.EqualTo(new[] { "route 'r1': bad", "railway: bad" }));
        });
    }

    [Test]
    public void Without_error_items_every_error_is_about_the_rest() {
        var r = EditResult.Refused(new[] { "something went wrong", "and another" });
        var (mine, others) = Edits.MessagesFor(r, ConfigKind.Turnouts, ["t1"]);
        Assert.Multiple(() => {
            Assert.That(mine, Is.Empty);
            Assert.That(others, Is.EqualTo(new[] { "something went wrong", "and another" }));
        });
    }

    [Test]
    public void A_connection_is_used_by_its_items_in_config_order_and_as_the_default_throttle() {
        var heads = new[] { new HeadConfig("top", "aspect", "sim", 20, null, null), new HeadConfig("low", "aspect", "other", 21, null, null) };
        var c = Demo() with {
            DefaultThrottleConnection = "sim",
            Locos = [new LocoConfig("gp9", 3204, "sim"), new LocoConfig("rs3", 7, null), new LocoConfig("far", 8, "other")],
            Signals = [new MastConfig("m1", "demo", heads)]
        };

        Assert.That(Edits.UsesOf(c, ConfigKind.Connections, "sim"), Is.EqualTo(new[] {
            "loco gp9", "turnout t1", "turnout t2", "light lt1", "sensor A-occ", "signal m1 (head top)", "the default throttle connection"
        }));
        Assert.That(Edits.UsesOf(c, ConfigKind.Connections, "other"), Is.EqualTo(new[] { "loco far", "signal m1 (head low)" }));
    }

    /// <summary>The demo layout's config, loaded the way the real client would see it.</summary>
    private static ConfigSnapshot Demo() {
        var turnouts = new[] {
            new TurnoutConfig("t1", "sim", 1) { Name = "Main crossover", Area = "Main line" },
            new TurnoutConfig("t2", "sim", 2) { Name = "Yard entry", Area = "Yard" },
        };
        var lights = new[] { new LightConfig("lt1", "sim", 10) };
        var sensors = new[] {
            new SensorConfig("A-occ", "sim", 1, null) { Area = "Main line" },
        };
        var blocks = new[] {
            new BlockConfig("A", ["A-occ"]) { Name = "Block A", Area = "Main line" },
            new BlockConfig("B", ["B-occ"]) { Name = "Block B", Area = "Main line" },
        };
        var signals = new[] {
            new MastConfig("before-A", "demo", [], Rules: new Dictionary<string, string> {
                ["pattern"] = "block-signal", ["next"] = "A", ["nextSignal"] = "A-end",
            }) { Area = "Main line" },
            new MastConfig("A-end", "demo", [], Rules: new Dictionary<string, string> {
                ["pattern"] = "turnout-signal", ["next"] = "B", ["turnout"] = "t1",
                ["diverging"] = "C", ["nextSignal"] = "B-end", ["divSignal"] = "C-end",
            }) { Area = "Main line" },
        };
        var routes = new[] {
            new RouteConfig("A-to-B", [new RouteTurnout("t1", "normal"), new RouteTurnout("t2", "thrown")]) { Name = "A to B", Area = "Main line" },
            new RouteConfig("A-to-C", [new RouteTurnout("t1", "thrown"), new RouteTurnout("t2", "normal")]) { Name = "A to C", Area = "Yard" },
        };
        return new ConfigSnapshot("demo", null, RailwayConfig.DefaultRouteStepMs,
            [], [], turnouts, lights, sensors, blocks, [], signals, routes);
    }
}
