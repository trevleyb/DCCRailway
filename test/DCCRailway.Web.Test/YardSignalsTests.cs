using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test;

/// <summary>Turnouts named Yard Signal, one per lamp, made into signals: a mast per name with a lamp per colour, and a signal system.</summary>
public class YardSignalsTests {
    private static ImportRow Turnout(string id, int address, string name, string area = "Yard Signal") =>
        ImportRow.Of(new ImportItem(ConfigKind.Turnouts, id, name, area, address.ToString(), ImportChange.New,
            JsonSerializer.SerializeToElement(new TurnoutConfig(id, "nce", address, Startup: "none") { Name = name, Area = area }, ApiJson.Options)));

    private static List<ImportRow> Rows() => [
        Turnout("t1", 1, "Main crossover", "Main"),
        Turnout("NT403", 403, "Track 2 - Exit East - Red"), Turnout("NT404", 404, "Track 2 - Exit East - Green"),
        Turnout("NT401", 401, "Service Track East - Green"), Turnout("NT402", 402, "Service Track East - Red")
    ];

    private static readonly string[] Lamps = ["NT403", "NT404", "NT401", "NT402"];

    private static ConfigSnapshot Config(Func<ConfigSnapshot, ConfigSnapshot>? change = null) {
        var c = FakeControl.SnapshotOf().Config;
        return change is null ? c : change(c);
    }

    private static T Item<T>(ImportRow row) => JsonSerializer.Deserialize<T>(ImportRows.Edits([row]).Single() is ConfigEdit.Add a ? a.Item.GetRawText() : "", ApiJson.Options)!;

    [Test]
    public void Pairs_become_one_mast_each_with_a_lamp_per_colour() {
        var rows = YardSignals.Convert(Rows(), Lamps, Config()).Rows;
        var masts = rows.Where(r => r.Item.Kind == ConfigKind.Signals).Select(Item<MastConfig>).ToList();

        Assert.Multiple(() => {
            Assert.That(rows.Where(r => r.Item.Kind == ConfigKind.Turnouts).Select(r => r.Item.Id), Is.EqualTo(new[] { "t1" }));
            Assert.That(masts.Select(m => m.Id), Is.EqualTo(new[] { "yard-track-2-exit-east", "yard-service-track-east" }));
            var m = masts[0];
            Assert.That((m.Name, m.Area, m.System), Is.EqualTo(("Track 2 - Exit East", "Yard Signal", "yard-red-green")));
            Assert.That(m.Heads.Single().Name, Is.EqualTo("main"));
            Assert.That((m.Heads[0].Driver, m.Heads[0].Connection), Is.EqualTo(("lamp-outputs", "nce")));
            Assert.That(m.Heads[0].Lamps, Is.EquivalentTo(new Dictionary<string, int> { ["red"] = 403, ["green"] = 404 }));
            Assert.That(masts[1].Heads[0].Lamps, Is.EquivalentTo(new Dictionary<string, int> { ["red"] = 402, ["green"] = 401 }));
        });
    }

    [Test]
    public void A_system_row_is_added_once_with_clear_and_stop() {
        var systems = YardSignals.Convert(Rows(), Lamps, Config()).Rows.Where(r => r.Item.Kind == ConfigKind.SignalSystems).ToList();

        Assert.That(systems, Has.Count.EqualTo(1));
        var s = Item<SignalSystemConfig>(systems[0]);
        Assert.Multiple(() => {
            Assert.That(s.Id, Is.EqualTo("yard-red-green"));
            Assert.That(s.Aspects.Keys, Is.EqualTo(new[] { "Clear", "Stop" }));
            Assert.That(s.Aspects["Clear"]["main"], Is.EquivalentTo(new Dictionary<string, string> { ["red"] = "off", ["green"] = "on" }));
            Assert.That(s.Aspects["Stop"]["main"], Is.EquivalentTo(new Dictionary<string, string> { ["red"] = "on", ["green"] = "off" }));
        });
    }

    [Test]
    public void A_system_the_layout_has_is_not_added_again() {
        var c = Config(x => x with { SignalSystems = [new SignalSystemConfig("yard-red-green", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>())] });

        Assert.That(YardSignals.Convert(Rows(), Lamps, c).Rows.Where(r => r.Item.Kind == ConfigKind.SignalSystems), Is.Empty);
    }

    [Test]
    public void Taken_ids_get_a_number() {
        var c = Config(x => x with { Blocks = [new BlockConfig("yard-track-2-exit-east", [])] });

        Assert.That(YardSignals.Convert(Rows(), Lamps, c).Rows.Where(r => r.Item.Kind == ConfigKind.Signals).Select(r => r.Item.Id).First(), Is.EqualTo("yard-track-2-exit-east-2"));
    }

    [Test]
    public void An_edited_name_and_area_are_used() {
        var rows = Rows();
        rows[1] = rows[1] with { Name = "Road 2 - Exit East - Red", Area = "Chelsea Yard" };
        rows[2] = rows[2] with { Name = "Road 2 - Exit East - Green", Area = "Chelsea Yard" };

        var mast = Item<MastConfig>(YardSignals.Convert(rows, Lamps, Config()).Rows.First(r => r.Item.Kind == ConfigKind.Signals));

        Assert.That((mast.Id, mast.Name, mast.Area), Is.EqualTo(("yard-road-2-exit-east", "Road 2 - Exit East", "Chelsea Yard")));
    }

    [Test]
    public void Lamps_that_already_drive_a_signal_are_left_out() {
        var head = new HeadConfig("main", "lamp-outputs", "nce", null, null, new Dictionary<string, int> { ["red"] = 403, ["green"] = 404 });
        var c = Config(x => x with { Signals = [new MastConfig("yard-track-2-exit-east", "yard-red-green", [head])] });

        var result = YardSignals.Convert(Rows(), Lamps, c);

        Assert.Multiple(() => {
            Assert.That(result.Rows.Select(r => r.Item.Id), Is.EqualTo(new[] { "t1", "yard-red-green", "yard-service-track-east" }));
            Assert.That((result.Signals, result.Turnouts, result.Already), Is.EqualTo((1, 2, 2)));
        });
    }

    [Test]
    public void A_turnout_already_on_the_layout_stays_a_turnout() {
        var rows = Rows();
        rows[1] = rows[1] with { Item = rows[1].Item with { Change = ImportChange.Changed } };

        var result = YardSignals.Convert(rows, Lamps, Config());

        Assert.Multiple(() => {
            Assert.That(result.Rows.Where(r => r.Item.Kind == ConfigKind.Turnouts).Select(r => r.Item.Id), Is.EqualTo(new[] { "t1", "NT403", "NT404" }));
            Assert.That((result.Signals, result.Turnouts, result.Kept), Is.EqualTo((1, 2, 2)));
        });
    }

    [Test]
    public void A_name_without_a_colour_stays_a_turnout() {
        var rows = Rows();
        rows.Add(Turnout("NT499", 499, "Spare lamp"));

        Assert.That(YardSignals.Convert(rows, [.. Lamps, "NT499"], Config()).Rows.Where(r => r.Item.Kind == ConfigKind.Turnouts).Select(r => r.Item.Id),
            Is.EqualTo(new[] { "t1", "NT499" }));
    }
}
