using System.Text;
using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Import;
using Serilog.Core;

namespace DCCRailway.Service.Test.Import;

/// <summary>
/// <see cref="DccPanelImporter"/> on the panels of ChelseaAndBalmain.json: each entity becomes a piece that keeps its meaning,
/// the main and branch lines are offered in the first panel's colours, and a re-import proposes nothing new.
/// </summary>
[TestFixture]
public class DccPanelImporterPanelTests {
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    /// <summary>An empty layout with one simulator connection.</summary>
    private static RailwayConfig Empty() => new() { Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }] };

    private static ImportProposal Propose(RailwayConfig? config = null) {
        using var file = File.OpenRead(Fixture("ChelseaAndBalmain.json"));
        return new DccPanelImporter().Propose(file, config ?? Empty(), "sim");
    }

    private static ImportProposal Propose(string text, RailwayConfig? config = null) =>
        new DccPanelImporter().Propose(new MemoryStream(Encoding.UTF8.GetBytes(text)), config ?? Empty(), "sim");

    private static PanelConfig Panel(ImportProposal p, string id) =>
        p.Items.Single(i => i.Kind == ConfigKind.Panels && i.Id == id).Item.Deserialize<PanelConfig>(ApiJson.Options)!;

    private static LineConfig Line(ImportProposal p, string id) =>
        p.Items.Single(i => i.Kind == ConfigKind.Lines && i.Id == id).Item.Deserialize<LineConfig>(ApiJson.Options)!;

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    /// <summary>The config after every proposed item is applied.</summary>
    private static RailwayConfig Applied(RailwayConfig config, ImportProposal p) =>
        ConfigEdits.Apply(config, [.. p.Items.Select(i => i.Edit().ToEdit())]).Next;

    [Test]
    public void The_fixture_gives_six_panels_with_their_pieces() {
        var p = Propose();

        var panels = p.Items.Where(i => i.Kind == ConfigKind.Panels).ToList();
        Assert.That(panels.Select(i => (i.Id, Panel(p, i.Id).Pieces.Count)), Is.EqualTo(new[] {
            ("Shorthills Provincial Park", 160), ("Chelsea Yard", 271), ("Chelsea Junction", 203),
            ("New Richmond Interchange", 261), ("Beaconsville", 217), ("Chelsea Turntable", 118) }));
        Assert.That(panels.All(i => i is { Change: ImportChange.New, Name: null, Area: null, Address: null }));
        var shorthills = Panel(p, "Shorthills Provincial Park");
        Assert.That((shorthills.Cols, shorthills.Rows, shorthills.Order), Is.EqualTo((29, 19, (int?)1)));
    }

    [Test]
    public void A_turnout_entity_becomes_a_turnout_piece() {
        var piece = Panel(Propose(), "Shorthills Provincial Park").Pieces.Single(x => x.Turnout == "NT112" && x.Type == "turnout-left");

        Assert.That(JsonSerializer.Serialize(piece, ApiJson.Options),
            Is.EqualTo("""{"type":"turnout-left","col":22,"row":5,"rotation":180,"layer":2,"line":"main","turnout":"NT112"}"""));
    }

    [Test]
    public void An_action_button_keeps_what_it_does() {
        var button = Propose().Items.Where(i => i.Kind == ConfigKind.Panels).SelectMany(i => Panel(Propose(), i.Id).Pieces)
            .Single(x => x.Type == "button" && x.Name == "Turnout115");

        Assert.That(button.Turnouts!.Select(a => (a.Turnout, a.WhenOn, a.WhenOff)), Is.EqualTo(new[] { ("NT115", (string?)"thrown", (string?)"closed") }));
        Assert.That((button.Col, button.Row, button.Buttons, button.SinglePress), Is.EqualTo((8, 6, (IReadOnlyList<PieceButtonAction>?)null, (bool?)null)));
    }

    [Test]
    public void A_turnout_button_lit_when_normal_becomes_a_button_that_closes_it() {
        var piece = Panel(Propose(), "Shorthills Provincial Park").Pieces.Single(x => x.Type == "button" && x is { Col: 25, Row: 13 });

        Assert.Multiple(() => {
            Assert.That((piece.Name, piece.SinglePress), Is.EqualTo(("NT110", (bool?)null)));
            Assert.That(piece.Turnouts!.Select(t => (t.Turnout, t.WhenOn, t.WhenOff)), Is.EqualTo(new[] { ("NT110", (string?)"closed", (string?)"thrown") }));
        });
    }

    [Test]
    public void The_turntable_buttons_switch_each_other_off() {
        var turntable = Panel(Propose(), "Chelsea Turntable").Pieces.Single(x => x is { Type: "button", Name: "Turntable" });

        Assert.That(turntable.Buttons!.Select(b => (b.Button, b.WhenOn, b.WhenOff)),
            Is.EqualTo(Enumerable.Range(1, 13).Select(n => ($"Turntable{n}", (string?)"off", (string?)null))));
        Assert.That(turntable.Turnouts!.Single().Turnout, Is.EqualTo("NT200"));
    }

    [Test]
    public void Dashed_track_is_hidden_and_painted_track_names_its_block() {
        var pieces = Panel(Propose(), "Shorthills Provincial Park").Pieces;

        Assert.That(pieces[138] is { Type: "straight", Col: 4, Row: 16, Hidden: true, Line: "main" });
        Assert.That(pieces[2] is { Type: "straight", Col: 1, Row: 3, Block: "IBB07" });
        Assert.That(JsonSerializer.Serialize(pieces[1], ApiJson.Options), Is.EqualTo(
            """{"type":"straight","col":1,"row":5,"rotation":180,"layer":2,"line":"main","style":"arrow","color":"#4F8F00","borderColor":"#000000"}"""));
        Assert.That(pieces.Count(x => x.Hidden == true), Is.GreaterThan(0));
    }

    [Test]
    public void Main_and_branch_lines_are_offered_with_the_first_panels_colours() {
        var p = Propose();

        Assert.That(Line(p, "main") is { Name: "Main line", Color: "#4F8F00", Width: 6 });
        Assert.That(Line(p, "branch") is { Name: "Branch line", Color: "#000000", Width: 4 });
        Assert.That(p.Items.Count(i => i.Kind == ConfigKind.Lines), Is.EqualTo(2));
    }

    [Test]
    public void The_panels_colours_notice_is_given() {
        var n = Propose().Notices.Single(x => x.Kind == ConfigKind.Panels);

        Assert.That(n.Text, Is.EqualTo("the panels' own colours were not imported: the layout's lines and display settings are used"));
        Assert.That(n.Ids, Is.EqualTo(new[] {
            "Shorthills Provincial Park", "Chelsea Yard", "Chelsea Junction", "New Richmond Interchange", "Beaconsville", "Chelsea Turntable" }));
    }

    [Test]
    public void An_entity_type_this_version_does_not_draw_is_left_out_with_a_notice() {
        var p = Propose("""
            { "Turnouts": [], "Panels": [ { "Id": "P", "Cols": 4, "Rows": 4, "MainLineColor": "#112233", "BranchLineColor": "#445566",
              "Entities": [ { "Type": "ClockEntity", "Col": 0, "Row": 0 }, { "Type": "ClockEntity", "Col": 1, "Row": 0 },
                            { "Type": "TextEntity", "Col": 0, "Row": 1, "Label": "Hi", "BackgroundColor": "#00000000", "FontAlias": "OpenSans-Bold",
                              "HorizontalJustification": "Right", "WrapText": true, "Width": 3, "Height": 1, "Opacity": 0.5 } ] } ] }
            """);

        Assert.That(p.Notices.Select(n => n.Text), Does.Contain("2 ClockEntity pieces on panel 'P' left out: this version does not draw them"));
        var text = Panel(p, "P").Pieces.Single();
        Assert.That(JsonSerializer.Serialize(text, ApiJson.Options),
            Is.EqualTo("""{"type":"text","col":0,"row":1,"width":3,"opacity":0.5,"text":"Hi","bold":true,"align":"right","wrap":true}"""));
        Assert.That(p.Items.Where(i => i.Kind == ConfigKind.Lines), Is.Empty, "no track, so no line is offered");
    }

    [Test]
    public void What_a_panel_names_but_the_import_does_not_bring_is_dropped_and_the_proposal_still_passes_the_checker() {
        var p = Propose("""
            { "Turnouts": [ { "Id": "NT5", "Name": "Five", "DccAddress": 5 }, { "Id": "IT9", "Name": "Internal", "DccAddress": 9 } ],
              "Blocks": [ { "Id": "IB1", "Name": "One" } ],
              "Panels": [ { "Id": "P", "Cols": 4, "Rows": 4, "MainLineColor": "#112233", "BranchLineColor": "#445566", "Entities": [
                { "Type": "LeftTurnoutEntity", "Col": 0, "Row": 0, "TurnoutID": "IT9", "TrackType": "MainLine", "OccupancyBlock": "IB7" },
                { "Type": "TurnoutButtonEntity", "Col": 1, "Row": 0, "TurnoutID": "NT5", "WhenNormal": "On" },
                { "Type": "ActionButtonEntity", "Col": 2, "Row": 0, "Id": "go", "Rotation": 30,
                  "TurnoutPanelActions": [ { "ActionID": "IT9", "WhenClosed": "Thrown", "WhenThrown": "Closed" }, { "ActionID": "NT5", "WhenClosed": "Closed" } ],
                  "ButtonPanelActions": [ { "ActionID": "elsewhere", "WhenOn": "Off" } ] },
                { "Type": "StraightEntity", "Col": 3, "Row": 3, "Width": 2, "TrackType": "MainLine", "OccupancyBlock": "IB1" } ] } ] }
            """);

        var pieces = Panel(p, "P").Pieces;
        Assert.That((pieces[0].Turnout, pieces[0].Block, pieces[1].Turnout), Is.EqualTo(((string?)null, (string?)null, "NT5")));
        Assert.That(pieces[2].Turnouts!.Select(a => a.Turnout), Is.EqualTo(new[] { "NT5" }));
        Assert.That((pieces[2].Buttons, pieces[2].Rotation), Is.EqualTo(((IReadOnlyList<PieceButtonAction>?)null, (int?)45)));
        Assert.That(pieces, Has.Count.EqualTo(3), "the straight outside the grid is left out");
        Assert.That(p.Notices.Select(n => n.Text), Is.SupersetOf(new[] {
            "4 references on panel 'P' to turnouts, blocks or buttons not imported were dropped",
            "1 pieces on panel 'P' outside its grid left out" }));
        Assert.That(ConfigValidator.Check(Applied(Empty(), p), Plugins()).Errors, Is.Empty);
    }

    [Test]
    public void A_re_import_proposes_no_panels_and_keeps_the_users_line_colours() {
        var first = Propose();
        var config = Applied(Empty(), first);
        config = config with { Lines = [.. config.Lines.Select(l => l.Id == "main" ? l with { Color = "#123456" } : l)] };
        var noted = config.Panels.Select(x => x.Id == "Chelsea Yard" ? x with { Note = "my note" } : x).ToList();
        config = config with { Panels = noted };

        var again = Propose(config);

        Assert.That(again.Items.Where(i => i.Kind is ConfigKind.Panels or ConfigKind.Lines), Is.Empty);
        Assert.That(again.Items, Is.Empty);
        Assert.That(again.Unchanged, Is.EqualTo(208));
    }

    [Test]
    public void A_changed_panel_keeps_its_note() {
        var config = Applied(Empty(), Propose());
        config = config with { Panels = [.. config.Panels.Select(x => x.Id == "Chelsea Yard" ? x with { Note = "my note", Cols = 5 } : x)] };

        var item = Propose(config).Items.Single();

        Assert.That((item.Kind, item.Id, item.Change), Is.EqualTo((ConfigKind.Panels, "Chelsea Yard", ImportChange.Changed)));
        var panel = item.Item.Deserialize<PanelConfig>(ApiJson.Options)!;
        Assert.That((panel.Cols, panel.Note), Is.EqualTo((30, "my note")));
    }

    [Test]
    public void The_whole_proposal_passes_the_checker() {
        var config = Applied(Empty(), Propose());

        Assert.That(ConfigValidator.Check(config, Plugins()).Errors, Is.Empty);
        Assert.That(config.Panels, Has.Count.EqualTo(6));
    }
}
