using System.Reflection;
using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

[TestFixture]
public class ConfigEditTests {
    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json");

    private static RailwayConfig Abcd() => ConfigLoader.Load(FixturePath);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>Every file of the config, so two configs can be compared whole.</summary>
    private static IReadOnlyDictionary<string, string> Files(RailwayConfig c) => ConfigFolder.Serialise(c);

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static IReadOnlyList<string> CheckerErrors(RailwayConfig c) => ConfigValidator.Check(c, Plugins()).Errors;

    [Test]
    public void Add_Turnout_AppearsInNext_KindChanged() {
        var current = Abcd();

        var outcome = ConfigEdits.Apply(current, [
            new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t2", "connection": "sim", "address": 2, "feedback": "C-occ" }"""))
        ]);

        var t2 = outcome.Next.Turnouts.Single(t => t.Id == "t2");
        Assert.Multiple(() => {
            Assert.That(t2, Is.EqualTo(new TurnoutConfig("t2", "sim", 2, Feedback: "C-occ")));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Turnouts }));
            Assert.That(outcome.Renames, Is.Empty);
            Assert.That(outcome.ChangedBooks, Is.Empty);
            Assert.That(outcome.SettingsChanged, Is.False);
            Assert.That(current.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1" }));
            Assert.That(CheckerErrors(outcome.Next), Is.Empty);
        });
    }

    [Test]
    public void Add_DuplicateId_Throws() {
        var current = Abcd();

        var sameKind = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [
            new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t1", "connection": "sim", "address": 9 }"""))
        ]));
        // Entity ids are shared across kinds: a block called t1 would make t1 in a mast's rules ambiguous.
        var otherKind = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [
            new ConfigEdit.Add(ConfigKind.Blocks, Json("""{ "id": "t1", "sensors": [] }"""))
        ]));
        var connection = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [
            new ConfigEdit.Add(ConfigKind.Connections, Json("""{ "id": "SIM", "plugin": "Simulator" }"""))
        ]));

        Assert.Multiple(() => {
            Assert.That(sameKind!.Message, Does.Contain("'t1'").And.Contain("already"));
            Assert.That(otherKind!.Message, Does.Contain("'t1'").And.Contain("already"));
            Assert.That(connection!.Message, Does.Contain("'SIM'").And.Contain("already"));
        });
    }

    [Test]
    public void Add_MalformedItem_Throws() {
        var current = Abcd();

        Assert.Multiple(() => {
            Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [new ConfigEdit.Add(ConfigKind.Turnouts, Json("""[1, 2]"""))]));
            Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t2", "address": "x" }"""))]));
            // No connection: a turnout's connection is not optional.
            Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t2", "address": 2 }"""))]));
            Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [new ConfigEdit.Add(ConfigKind.Blocks, Json("""{ "id": "", "sensors": [] }"""))]));
        });
    }

    [Test]
    public void Update_ReplacesItem_IdMustMatch() {
        var current = Abcd();

        var outcome = ConfigEdits.Apply(current, [
            new ConfigEdit.Update(ConfigKind.Turnouts, "t1", Json("""{ "id": "t1", "connection": "simB", "address": 7, "startup": "thrown" }"""))
        ]);
        var changedId = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [
            new ConfigEdit.Update(ConfigKind.Turnouts, "t1", Json("""{ "id": "t9", "connection": "sim", "address": 7 }"""))
        ]));
        var missing = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [
            new ConfigEdit.Update(ConfigKind.Turnouts, "t9", Json("""{ "id": "t9", "connection": "sim", "address": 7 }"""))
        ]));

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Turnouts.Single(), Is.EqualTo(new TurnoutConfig("t1", "simB", 7, "thrown")));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Turnouts }));
            Assert.That(changedId!.Message, Does.Contain("rename"));
            Assert.That(missing!.Message, Does.Contain("'t9'"));
        });
    }

    [Test]
    public void Remove_MissingId_Throws() {
        var ex = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(Abcd(), [new ConfigEdit.Remove(ConfigKind.Blocks, "Z")]));

        Assert.That(ex!.Message, Does.Contain("block").And.Contain("'Z'"));
    }

    [Test]
    public void Rename_Block_RewritesMastRuleBindings() {
        var current = Abcd();
        var before = current.Signals.ToDictionary(m => m.Id, m => m.Rules?.Where(r => r.Value == "B").Select(r => r.Key).ToList() ?? []);
        Assert.That(before.Values.Sum(k => k.Count), Is.GreaterThan(0), "the fixture binds block B");

        var outcome = ConfigEdits.Apply(current, [new ConfigEdit.Rename(ConfigKind.Blocks, "B", "B1")]);

        // The same config with the rename made by hand: the block, and every rule slot that named it.
        var expected = current with {
            Blocks = current.Blocks.Select(b => b.Id == "B" ? b with { Id = "B1" } : b).ToList(),
            Signals = current.Signals.Select(m => m.Rules is null ? m : m with {
                Rules = m.Rules.ToDictionary(r => r.Key, r => r.Key != MastConfig.PatternKey && r.Value == "B" ? "B1" : r.Value)
            }).ToList()
        };
        Assert.Multiple(() => {
            foreach (var (mast, slots) in before) {
                var rules = outcome.Next.Signals.Single(m => m.Id == mast).Rules;
                foreach (var slot in slots) Assert.That(rules![slot], Is.EqualTo("B1"), $"{mast}.{slot}");
            }
            Assert.That(outcome.Next.Signals.SelectMany(m => m.Rules?.Values ?? []), Has.No.Member("B"));
            Assert.That(outcome.Renames, Is.EqualTo(new[] { new RenameRecord(ConfigKind.Blocks, "B", "B1") }));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Blocks, ConfigKind.Signals }));
            Assert.That(outcome.SettingsChanged, Is.False);
            Assert.That(Files(outcome.Next), Is.EqualTo(Files(expected)));
            Assert.That(CheckerErrors(outcome.Next), Is.Empty);
        });
    }

    [Test]
    public void Rename_Signal_RewritesOtherMastsSlots() {
        var outcome = ConfigEdits.Apply(Abcd(), [new ConfigEdit.Rename(ConfigKind.Signals, "B-end", "B-exit")]);

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Signals.Select(m => m.Id), Has.Member("B-exit").And.No.Member("B-end"));
            Assert.That(outcome.Next.Signals.Single(m => m.Id == "A-end").Rules!["nextSignal"], Is.EqualTo("B-exit"));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Signals }));
            Assert.That(CheckerErrors(outcome.Next), Is.Empty);
        });
    }

    [Test]
    public void Rename_Sensor_RewritesFeedbackAndBlocks() {
        var current = Abcd() with { Turnouts = [new TurnoutConfig("t1", "sim", 1, Feedback: "C-occ")] };

        var outcome = ConfigEdits.Apply(current, [new ConfigEdit.Rename(ConfigKind.Sensors, "C-occ", "C-det")]);

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Turnouts.Single().Feedback, Is.EqualTo("C-det"));
            Assert.That(outcome.Next.Blocks.Single(b => b.Id == "C").Sensors, Is.EqualTo(new[] { "C-det" }));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Sensors, ConfigKind.Turnouts, ConfigKind.Blocks }));
        });
    }

    [Test]
    public void Rename_Connection_RewritesEveryOwner() {
        var head = new HeadConfig("top", "lamp-outputs", "sim", null, null, new Dictionary<string, int> { ["red"] = 1, ["green"] = 2 });
        var current = new RailwayConfig {
            Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, new ConnectionConfig { Id = "other", Plugin = "Simulator" }],
            DefaultThrottleConnection = "sim",
            Locos = [new LocoConfig("l1", 3, "SIM"), new LocoConfig("l2", 4, null)],
            Turnouts = [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "other", 2)],
            Lights = [new LightConfig("x1", "sim", 10)],
            Sensors = [new SensorConfig("s1", "sim", 1, null)],
            SignalSystems = [new SignalSystemConfig("plain", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
                ["Stop"] = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["top"] = new Dictionary<string, string> { ["red"] = "on" } }
            })],
            Signals = [new MastConfig("m1", "plain", [head])],
        };

        var outcome = ConfigEdits.Apply(current, [new ConfigEdit.Rename(ConfigKind.Connections, "sim", "main")]);

        var next = outcome.Next;
        Assert.Multiple(() => {
            Assert.That(next.Connections.Select(c => c.Id), Is.EqualTo(new[] { "main", "other" }));
            Assert.That(next.DefaultThrottleConnection, Is.EqualTo("main"));
            // Connection names are matched without case, as the checker does.
            Assert.That(next.Locos.Select(l => l.Connection), Is.EqualTo(new[] { "main", null }));
            Assert.That(next.Turnouts.Select(t => t.Connection), Is.EqualTo(new[] { "main", "other" }));
            Assert.That(next.Lights.Single().Connection, Is.EqualTo("main"));
            Assert.That(next.Sensors.Single().Connection, Is.EqualTo("main"));
            Assert.That(next.Signals.Single().Heads.Single().Connection, Is.EqualTo("main"));
            Assert.That(ReferenceMap.References(next).Select(r => r.Id), Has.No.Member("sim").And.No.Member("SIM"));
            Assert.That(outcome.SettingsChanged, Is.True);
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] {
                ConfigKind.Connections, ConfigKind.Locos, ConfigKind.Turnouts, ConfigKind.Lights, ConfigKind.Sensors, ConfigKind.Signals
            }));
            Assert.That(CheckerErrors(next), Is.Empty);
        });
    }

    [Test]
    public void Rename_ToExistingId_Throws() {
        var ex = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(Abcd(), [new ConfigEdit.Rename(ConfigKind.Blocks, "B", "t1")]));

        Assert.That(ex!.Message, Does.Contain("'t1'").And.Contain("already"));
    }

    [Test]
    public void Remove_ReferencedSensor_LeavesDanglingForChecker() {
        var outcome = ConfigEdits.Apply(Abcd(), [new ConfigEdit.Remove(ConfigKind.Sensors, "B-occ")]);

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Sensors.Select(s => s.Id), Has.No.Member("B-occ"));
            Assert.That(outcome.Next.Blocks.Single(b => b.Id == "B").Sensors, Is.EqualTo(new[] { "B-occ" }));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Sensors }));
            Assert.That(CheckerErrors(outcome.Next), Has.Member("block 'B': unknown sensor 'B-occ'"));
        });
    }

    [Test]
    public void Batch_IsAllOrNothing() {
        var current = Abcd();
        var before = Files(current);

        Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [
            new ConfigEdit.Rename(ConfigKind.Blocks, "B", "B1"),
            new ConfigEdit.Remove(ConfigKind.Blocks, "B"), // B was renamed by the first op
        ]));

        Assert.That(Files(current), Is.EqualTo(before));
    }

    [Test]
    public void Batch_LaterOpsSeeEarlierOnes() {
        var outcome = ConfigEdits.Apply(Abcd(), [
            new ConfigEdit.Add(ConfigKind.Sensors, Json("""{ "id": "F-occ", "connection": "sim", "number": 6 }""")),
            new ConfigEdit.Add(ConfigKind.Blocks, Json("""{ "id": "F", "sensors": [ "F-occ" ] }""")),
            new ConfigEdit.Rename(ConfigKind.Sensors, "F-occ", "F-det"),
        ]);

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Blocks.Single(b => b.Id == "F").Sensors, Is.EqualTo(new[] { "F-det" }));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Sensors, ConfigKind.Blocks }));
            Assert.That(CheckerErrors(outcome.Next), Is.Empty);
        });
    }

    /// <summary>
    /// Every property of the config records named like a reference must be in the map, so a new field can't be missed:
    /// reflected over every record reachable from <see cref="RailwayConfig"/>.
    /// </summary>
    [Test]
    public void ReferenceMap_CoversEveryReferenceField() {
        string[] names = ["Connection", "Feedback", "Sensors", "System", "Rules", "Turnout", "Block", "Signal", "Route", "Panel", "Line"];
        var found = new HashSet<(Type, string)>();
        var seen = new HashSet<Type>();
        void Walk(Type t) {
            if (!seen.Add(t)) return;
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance)) {
                var named = names.Contains(p.Name) || p.Name.EndsWith("Connection", StringComparison.Ordinal);
                if (named && Strings(p.PropertyType)) found.Add((t, p.Name));
                foreach (var inner in ElementTypes(p.PropertyType)) Walk(inner);
            }
        }
        // A string, or a list or dictionary of strings (not, say, RailwayConfig.Sensors, the list of sensors itself).
        static bool Strings(Type t) => t == typeof(string) || (t.IsGenericType && t.GetGenericArguments().All(a => a == typeof(string)));
        static IEnumerable<Type> ElementTypes(Type t) {
            if (t.Namespace?.StartsWith("DCCRailway", StringComparison.Ordinal) == true && !t.IsEnum) yield return t;
            if (t.IsGenericType) foreach (var a in t.GetGenericArguments()) foreach (var e in ElementTypes(a)) yield return e;
        }
        Walk(typeof(RailwayConfig));
        Assert.That(found, Has.Count.GreaterThanOrEqualTo(10), "the walk reached the records");

        var mapped = ReferenceMap.Fields.ToHashSet();
        mapped.Add((typeof(RouteTurnout), nameof(RouteTurnout.Turnout))); // mapped as RouteConfig.Turnouts, the list it is in
        // a style's words name a choice of words for turnouts and blocks, not a turnout or a block
        mapped.Add((typeof(StyleWords), nameof(StyleWords.Turnout)));
        mapped.Add((typeof(StyleWords), nameof(StyleWords.Block)));
        Assert.That(found.Where(f => !mapped.Contains(f)).Select(f => $"{f.Item1.Name}.{f.Item2}"), Is.Empty);

        // And References lists each of them for a config that sets them all.
        var head = new HeadConfig("top", "lamp-outputs", "c-head", null, null, null);
        var c = new RailwayConfig {
            DefaultThrottleConnection = "c-default",
            Locos = [new LocoConfig("l1", 3, "c-loco")],
            Turnouts = [new TurnoutConfig("t1", "c-turnout", 1, Feedback: "s-feedback")],
            Lights = [new LightConfig("x1", "c-light", 1)],
            Sensors = [new SensorConfig("s1", "c-sensor", 1, null)],
            Blocks = [new BlockConfig("b1", ["s-block"])],
            Signals = [new MastConfig("m1", "book", [head], new Dictionary<string, string> { ["pattern"] = "p", ["next"] = "b1", ["turnout"] = "t1", ["sig"] = "m1" })],
            Routes = [new RouteConfig("r1", [new RouteTurnout("t-route", "thrown")])],
        };
        var refs = ReferenceMap.References(c).ToList();
        Assert.Multiple(() => {
            foreach (var id in new[] { "c-default", "c-loco", "c-turnout", "c-light", "c-sensor", "c-head" }) {
                Assert.That(refs, Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(r => r.Target == ConfigKind.Connections && r.Id == id), id);
            }
            Assert.That(refs, Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(r => r.Target == ConfigKind.Sensors && r.Id == "s-feedback"));
            Assert.That(refs, Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(r => r.Target == ConfigKind.Sensors && r.Id == "s-block"));
            Assert.That(refs, Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(r => r.Target == ConfigKind.SignalSystems && r.Id == "book"));
            Assert.That(refs, Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(r => r.Target == ConfigKind.Blocks && r.Id == "b1"));
            Assert.That(refs, Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(r => r.Target == ConfigKind.Turnouts && r.Id == "t1"));
            Assert.That(refs, Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(r => r.Target == ConfigKind.Signals && r.Id == "m1"));
            Assert.That(refs, Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(r => r.Target == ConfigKind.Turnouts && r.Id == "t-route" && r.Where == "route 'r1' turnouts"));
            Assert.That(ReferenceMap.Fields, Has.Member((typeof(RouteConfig), nameof(RouteConfig.Turnouts))));
            Assert.That(refs.Select(r => r.Id), Has.No.Member("p"), "the pattern name is not a reference");
        });
    }

    [Test]
    public void SetRuleBook_OverlayIsCheckedBeforeSave() {
        var current = Abcd();
        var path = current.RuleBookFiles["test"];
        var file = Path.Combine(current.BaseDirectory, path);
        var onDisk = File.ReadAllText(file);
        Assert.That(CheckerErrors(current), Is.Empty);

        // The book without its turnout-signal pattern, which A-end uses.
        var cut = onDisk.IndexOf("pattern turnout-signal", StringComparison.Ordinal);
        var outcome = ConfigEdits.Apply(current, [new ConfigEdit.SetRuleBook("test", onDisk[..cut])]);

        Assert.Multiple(() => {
            Assert.That(outcome.ChangedBooks, Is.EquivalentTo(new[] { "test" }));
            Assert.That(outcome.BookFiles, Is.EqualTo(new Dictionary<string, string> { ["test"] = path }));
            Assert.That(outcome.ChangedKinds, Is.Empty);
            Assert.That(outcome.Next.RuleBooks, Is.EqualTo(current.RuleBooks));
            Assert.That(CheckerErrors(outcome.Next), Has.Member("signal 'A-end': pattern 'turnout-signal' is not in book 'test'"));
            Assert.That(CheckerErrors(current), Is.Empty, "current is unchanged");
            Assert.That(File.ReadAllText(file), Is.EqualTo(onDisk), "nothing is written");
        });
    }

    [Test]
    public void SetRuleBook_AddAndRemove() {
        var current = Abcd();
        const string extra = "book \"extra\"\nstop \"Stop\"\n\naspects\n  Stop = top red\n";

        var added = ConfigEdits.Apply(current, [new ConfigEdit.SetRuleBook("extra", extra)]);
        var removed = ConfigEdits.Apply(added.Next, [new ConfigEdit.SetRuleBook("extra", null)]);
        var wrongName = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [new ConfigEdit.SetRuleBook("other", extra)]));
        var missing = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(current, [new ConfigEdit.SetRuleBook("nope", null)]));

        Assert.Multiple(() => {
            Assert.That(added.Next.RuleBooks, Is.EqualTo(current.RuleBooks.Append("rules/extra.rules")));
            Assert.That(added.Next.RuleBookFiles["extra"], Is.EqualTo("rules/extra.rules"));
            Assert.That(added.BookFiles, Is.EqualTo(new Dictionary<string, string> { ["extra"] = "rules/extra.rules" }));
            Assert.That(RuleLibrary.Load(added.Next).Library.TryGetBook("extra", out _), Is.True);
            Assert.That(removed.Next.RuleBooks, Is.EqualTo(current.RuleBooks));
            Assert.That(removed.Next.RuleBookTexts, Is.Empty);
            Assert.That(removed.Next.RuleBookFiles.ContainsKey("extra"), Is.False);
            Assert.That(removed.ChangedBooks, Is.EquivalentTo(new[] { "extra" }));
            Assert.That(removed.BookFiles, Is.EqualTo(new Dictionary<string, string> { ["extra"] = "rules/extra.rules" }));
            Assert.That(wrongName!.Message, Does.Contain("extra").And.Contain("other"));
            Assert.That(missing!.Message, Does.Contain("'nope'"));
        });
    }
}
