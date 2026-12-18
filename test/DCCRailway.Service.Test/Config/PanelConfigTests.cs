using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Panels in the config folder: one file each under <c>panels/</c>, edited, renamed and saved like every kind.</summary>
[TestFixture]
public class PanelConfigTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-panels-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static PanelConfig ChelseaYard() => new("Chelsea Yard", 30, 19, [
        new PieceConfig("straight", 1, 5) { Rotation = 180, Line = "main-1", Style = "arrow", Block = "b1" },
        new PieceConfig("turnout-left", 22, 5) { Rotation = 180, Line = "main-1", Turnout = "t1" },
        new PieceConfig("turnout-button", 25, 13) { Turnout = "t1", LitWhen = "normal" },
        new PieceConfig("button", 8, 6) { Name = "Turnout115", Turnouts = [new PieceTurnoutAction("t1") { WhenOn = "thrown", WhenOff = "closed" }] },
        new PieceConfig("label", 27, 13) { Text = "110", Color = "#FFFFFF", Fill = "#000000", Size = 15 },
        new PieceConfig("text", 5, 18) { Width = 19, Text = "Chelsea Yard", Size = 10, Align = "centre" },
        new PieceConfig("link", 0, 0) { Panel = "Shorthills" }
    ]) { Order = 2 };

    private static PanelConfig Shorthills() => new("Shorthills", 29, 19, [new PieceConfig("link", 0, 0) { Panel = "Chelsea Yard" }]) { Order = 1 };

    private static RailwayConfig Layout(params PanelConfig[] panels) => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t1", "sim", 1)],
        Blocks = [new BlockConfig("b1", [])],
        Panels = panels,
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) {
            var path = Path.Combine(_folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private string PanelPath(string file) => Path.Combine(_folder, "panels", file);

    private static string Json(object value) => JsonSerializer.Serialize(value, ApiJson.Options);

    private static ConfigEdit Update(PanelConfig p) => new ConfigEdit.Update(ConfigKind.Panels, p.Id, JsonSerializer.SerializeToElement(p, ApiJson.Options));

    [Test]
    public void A_panel_is_written_to_its_own_file_and_read_back() {
        Write(Layout(ChelseaYard(), Shorthills()));

        var text = File.ReadAllText(PanelPath("chelsea-yard.json"));
        Assert.That(text, Does.StartWith("{\n  \"version\": 1,\n  \"id\": \"Chelsea Yard\","));
        Assert.That(text, Does.Contain("\"type\": \"turnout-left\""));
        Assert.That(text, Does.Not.Contain("null"));
        Assert.That(File.Exists(PanelPath("shorthills.json")), Is.True);

        var loaded = ConfigFolder.Load(_folder);
        Assert.That(Json(loaded.Panels), Is.EqualTo(Json(new[] { ChelseaYard(), Shorthills() })));
        Assert.That(ConfigValidator.Check(loaded, Plugins()).Errors, Is.Empty);
    }

    [TestCase("Chelsea Yard", "panels/chelsea-yard.json")]
    [TestCase("New Richmond Interchange", "panels/new-richmond-interchange.json")]
    [TestCase(" A/B ", "panels/a-b.json")]
    [TestCase("Café 2", "panels/caf-2.json")]
    public void The_file_name_comes_from_the_id(string id, string file) => Assert.That(ConfigKinds.PanelFile(id), Is.EqualTo(file));

    [Test]
    public void The_kind_path_is_panels() {
        Assert.That(ApiJson.KindPath(ConfigKind.Panels), Is.EqualTo("panels"));
        Assert.That(ApiJson.TryKind("panels", out var kind) && kind == ConfigKind.Panels, Is.True);
        Assert.That(() => ConfigKinds.FileName(ConfigKind.Panels), Throws.InvalidOperationException);
    }

    [Test]
    public async Task Removing_a_panel_deletes_its_file() {
        Write(Layout(ChelseaYard() with { Pieces = [] }, Shorthills() with { Pieces = [] }));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var removed = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Panels, "Chelsea Yard")], CancellationToken.None);

        Assert.That(removed.Applied, Is.True, string.Join("; ", removed.Errors));
        Assert.That(File.Exists(PanelPath("chelsea-yard.json")), Is.False);
        Assert.That(File.Exists(PanelPath("shorthills.json")), Is.True);
        Assert.That(ConfigFolder.Load(_folder).Panels.Select(p => p.Id), Is.EqualTo(new[] { "Shorthills" }));
    }

    [Test]
    public async Task Renaming_a_panel_moves_its_file_and_rewrites_the_links_to_it() {
        Write(Layout(ChelseaYard(), Shorthills()));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var renamed = await store.EditAsync([new ConfigEdit.Rename(ConfigKind.Panels, "Chelsea Yard", "Yard")], CancellationToken.None);

        Assert.That(renamed.Applied, Is.True, string.Join("; ", renamed.Errors));
        Assert.That(File.Exists(PanelPath("chelsea-yard.json")), Is.False);
        Assert.That(File.Exists(PanelPath("yard.json")), Is.True);
        Assert.That(ConfigFolder.Load(_folder).Panels.Single(p => p.Id == "Shorthills").Pieces.Single().Panel, Is.EqualTo("Yard"));
    }

    [Test]
    public async Task Changing_one_panel_leaves_the_other_panel_files_alone() {
        Write(Layout(ChelseaYard(), Shorthills()));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);
        var other = File.ReadAllText(PanelPath("shorthills.json"));

        var changed = await store.EditAsync([Update(ChelseaYard() with { Cols = 31 })], CancellationToken.None);

        Assert.That(changed.Applied, Is.True, string.Join("; ", changed.Errors));
        Assert.That(File.ReadAllText(PanelPath("chelsea-yard.json")), Does.Contain("\"cols\": 31"));
        Assert.That(File.ReadAllText(PanelPath("shorthills.json")), Is.EqualTo(other));
        Assert.That(changed.Warnings, Is.Empty);
    }

    [Test]
    public async Task Save_all_removes_a_stray_panel_file() {
        Write(Layout(ChelseaYard(), Shorthills()));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);
        File.WriteAllText(PanelPath("stray.json"), Json(new { version = 1, id = "Stray", cols = 2, rows = 2, pieces = Array.Empty<object>() }));

        var saved = await store.SaveAllAsync(CancellationToken.None);

        Assert.That(saved.Applied, Is.True, string.Join("; ", saved.Errors));
        Assert.That(File.Exists(PanelPath("stray.json")), Is.False);
        Assert.That(File.Exists(PanelPath("chelsea-yard.json")), Is.True);
    }

    [Test]
    public void A_broken_panel_file_is_named() {
        Write(Layout());
        Directory.CreateDirectory(Path.Combine(_folder, "panels"));
        File.WriteAllText(PanelPath("chelsea-yard.json"), """{ "version": 1, "id": "Chelsea Yard", "cols": 5, "rows": 5, "pieces": [], "colour": 1 }""");

        Assert.That(() => ConfigFolder.Load(_folder), Throws.InstanceOf<JsonException>().With.Message.StartsWith("chelsea-yard.json: unknown top-level key \"colour\""));

        File.WriteAllText(PanelPath("chelsea-yard.json"), "{ not json");
        Assert.That(() => ConfigFolder.Load(_folder), Throws.InstanceOf<JsonException>().With.Message.StartsWith("chelsea-yard.json:"));
    }

    [Test]
    public void A_panel_file_not_named_after_its_id_is_refused_by_name() {
        Write(Layout());
        Directory.CreateDirectory(Path.Combine(_folder, "panels"));
        File.WriteAllText(PanelPath("yard.json"), """{ "version": 1, "id": "Chelsea Yard", "cols": 5, "rows": 5, "pieces": [] }""");

        Assert.That(() => ConfigFolder.Load(_folder), Throws.InstanceOf<JsonException>()
            .With.Message.EqualTo("yard.json: panel 'Chelsea Yard' belongs in panels/chelsea-yard.json; rename the file"));
    }

    [Test]
    public void An_unknown_key_inside_a_piece_is_refused_by_name() {
        Write(Layout());
        Directory.CreateDirectory(Path.Combine(_folder, "panels"));
        File.WriteAllText(PanelPath("yard.json"),
            """{ "version": 1, "id": "Yard", "cols": 5, "rows": 5, "pieces": [ { "type": "label", "col": 0, "row": 0, "text": "1", "colour": "#FF0000" } ] }""");

        Assert.That(() => ConfigFolder.Load(_folder), Throws.InstanceOf<JsonException>().With.Message.StartsWith("yard.json:").And.Message.Contains("colour"));

        File.WriteAllText(PanelPath("yard.json"),
            """{ "version": 1, "id": "Yard", "cols": 5, "rows": 5, "pieces": [ { "type": "button", "col": 0, "row": 0, "name": "go", "turnouts": [ { "turnout": "t1", "whenOnn": "thrown" } ] } ] }""");
        Assert.That(() => ConfigFolder.Load(_folder), Throws.InstanceOf<JsonException>().With.Message.StartsWith("yard.json:").And.Message.Contains("whenOnn"));
    }

    [Test]
    public void A_panel_file_without_an_id_is_named() {
        Write(Layout());
        Directory.CreateDirectory(Path.Combine(_folder, "panels"));
        File.WriteAllText(PanelPath("x.json"), """{ "version": 1, "cols": 5, "rows": 5, "pieces": [] }""");

        Assert.That(() => ConfigFolder.Load(_folder), Throws.InstanceOf<JsonException>().With.Message.EqualTo("x.json: missing \"id\"."));
    }

    [Test]
    public void A_turnout_rename_rewrites_the_panels_that_show_it() {
        var outcome = ConfigEdits.Apply(Layout(ChelseaYard(), Shorthills()), [new ConfigEdit.Rename(ConfigKind.Turnouts, "t1", "t9")]);

        var pieces = outcome.Next.Panels.Single(p => p.Id == "Chelsea Yard").Pieces;
        Assert.That(pieces.Where(p => p.Turnout is not null).Select(p => p.Turnout), Is.EqualTo(new[] { "t9", "t9" }));
        Assert.That(pieces.Single(p => p.Type == "button").Turnouts!.Single().Turnout, Is.EqualTo("t9"));
        Assert.That(outcome.ChangedKinds, Does.Contain(ConfigKind.Panels));
    }

    [Test]
    public void A_line_or_block_rename_rewrites_the_pieces() {
        var c = Layout(ChelseaYard(), Shorthills()) with { Lines = [new LineConfig("main-1", "#4F8F00", 6)] };

        var next = ConfigEdits.Apply(c, [new ConfigEdit.Rename(ConfigKind.Lines, "main-1", "main"), new ConfigEdit.Rename(ConfigKind.Blocks, "b1", "B07")]).Next;

        var straight = next.Panels[0].Pieces[0];
        Assert.That((straight.Line, straight.Block), Is.EqualTo(("main", "B07")));
    }

    [Test]
    public async Task Removing_a_block_a_panel_paints_is_refused() {
        Write(Layout(ChelseaYard(), Shorthills()));
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var removed = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Blocks, "b1")], CancellationToken.None);

        Assert.That(removed.Applied, Is.False);
        Assert.That(removed.ErrorItems.Select(e => (e.Text, e.Kind, e.Id)),
            Does.Contain(("panel 'Chelsea Yard': piece 1 (straight) names unknown block 'b1'", (string?)"panels", (string?)"Chelsea Yard")));
    }

    [Test]
    public async Task The_snapshot_carries_the_panels_and_leaves_them_out_when_there_are_none() {
        Write(Layout(ChelseaYard(), Shorthills()));
        await using (var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None)) {
            Assert.That(RailwaySnapshots.Of(store).Config.Panels!.Select(p => p.Id), Is.EqualTo(new[] { "Chelsea Yard", "Shorthills" }));
        }

        Directory.Delete(Path.Combine(_folder, "panels"), true);
        await using var bare = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);
        Assert.That(Json(RailwaySnapshots.Of(bare)), Does.Not.Contain("\"panels\""));
    }

    [Test]
    public void A_folder_holding_only_panels_is_a_layout() {
        Write(Layout(Shorthills() with { Pieces = [] }));
        foreach (var f in Directory.GetFiles(_folder)) File.Delete(f);

        Assert.That(ConfigFolder.Load(_folder).Panels.Single().Id, Is.EqualTo("Shorthills"));
    }
}
