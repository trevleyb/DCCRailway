using System.IO.Compression;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>
/// The import page: choose what the file is, the connection and the file; see every row the server proposes, what it noticed and
/// what cannot be imported; leave rows out and fix names and areas; import the rest as one batch, a refusal shown on its rows.
/// </summary>
[TestFixture]
public class ImportPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly byte[] File = "{}"u8.ToArray();

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    private static ImportItem Turnout(string id, string name, string area, int address) =>
        new(ConfigKind.Turnouts, id, name, area, address.ToString(), ImportChange.New,
            JsonSerializer.SerializeToElement(new { id, connection = "sim", address, startup = "none", name, area }));

    private static readonly ImportProposal Proposal = new("dcc-panel", [
        Turnout("NT1", "Track 1", "Yard", 1),
        Turnout("NT2", "Lamp", "Yard Signal", 2),
        new ImportItem(ConfigKind.Sensors, "NS736", "Door", null, "47:1", ImportChange.Changed,
            JsonSerializer.SerializeToElement(new { id = "NS736", connection = "sim", aiu = "47:1", name = "Door" }))
    ], 3, [new ImportSkipped(ConfigKind.Signals, "SH1", null, "it has no heads")],
        [new ImportNotice("1 turnouts named Yard Signal look like signal lamps", ConfigKind.Turnouts, ["NT2"])]);

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(FakeControl.SnapshotOf(connections: [
            new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, new ConnectionConfig { Id = "cab", Plugin = "Simulator" }
        ], defaultThrottleConnection: "cab")) { Proposal = Proposal };
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task The_connection_starts_at_the_layouts_default() {
        var cut = await RenderAsync();

        Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Import a file"));
        Assert.That(Select(cut, "Connection for what it adds").QuerySelector("option[selected]")?.GetAttribute("value"), Is.EqualTo("cab"));
        Assert.That(Select(cut, "What the file is").QuerySelectorAll("option").Select(o => (o.GetAttribute("value"), o.TextContent.Trim())), Is.EqualTo(new[] {
            ("dcc-panel", "A DCCPanelController file"), ("jmri-roster", "A JMRI roster (roster.xml)"), ("jmri-panel", "A JMRI panel file (panel.xml)")
        }));
    }

    [Test]
    public async Task The_formats_are_grouped_by_the_system_they_come_from() {
        var cut = await RenderAsync();
        var groups = Select(cut, "What the file is").QuerySelectorAll("optgroup");
        Assert.That(groups.Select(g => (g.GetAttribute("label"), g.QuerySelectorAll("option").Length)),
            Is.EqualTo(new[] { ("DCCPanelController", 1), ("JMRI", 2) }));
    }

    [Test]
    public async Task The_address_can_choose_the_format() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("settings/import?format=jmri-panel");
        var cut = await RenderAsync();
        Assert.That(Select(cut, "What the file is").QuerySelector("option[selected]")?.GetAttribute("value"), Is.EqualTo("jmri-panel"));
    }

    [Test]
    public async Task A_format_the_page_does_not_know_in_the_address_is_ignored() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("settings/import?format=itrain");
        var cut = await RenderAsync();
        Assert.That(Select(cut, "What the file is").QuerySelector("option[selected]")?.GetAttribute("value"), Is.EqualTo("dcc-panel"));
    }

    private const string BasicSignals =
        "3 signals have a basic Stop, Approach and Clear: add the signal system's appearance files, from resources/signals/CB in the JMRI profile, to import its own aspects";

    [Test]
    public async Task Signal_system_files_are_sent_zipped_with_the_panel_file_and_the_preview_starts_again() {
        _control.Proposal = Proposal with { Format = "jmri-panel", Notices = [new ImportNotice(BasicSignals, ConfigKind.Signals, ["SM1"])] };
        var cut = await RenderAsync();
        Select(cut, "What the file is").Change("jmri-panel");
        var panel = "<layout-config/>"u8.ToArray();
        Upload(cut, panel, "panel.xml");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("label").Any(l => l.TextContent.Trim() == "Add signal system files")), Wait);

        cut.FindComponents<InputFile>().Single(f => f.Instance.AdditionalAttributes?["id"]?.ToString()?.EndsWith("-signals") == true)
           .UploadFiles(InputFileContent.CreateFromText("<appearancetable/>", "appearance-double.xml"), InputFileContent.CreateFromText("<appearancetable/>", "appearance-single.xml"));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-import-summary").TextContent, Does.StartWith("panel.xml with 2 signal system files:")), Wait);
        using var zip = new ZipArchive(new MemoryStream(_control.LastImport!.Value.File));
        Assert.Multiple(() => {
            Assert.That(_control.LastImport.Value.Format, Is.EqualTo("jmri-panel"));
            Assert.That(zip.Entries.Select(e => e.FullName), Is.EquivalentTo(new[] { "panel.xml", "appearance-double.xml", "appearance-single.xml" }));
            using var read = new MemoryStream();
            zip.GetEntry("panel.xml")!.Open().CopyTo(read);
            Assert.That(read.ToArray(), Is.EqualTo(panel));
        });
    }

    [Test]
    public async Task There_is_no_signal_files_button_without_the_basic_signals_notice() {
        _control.Proposal = Proposal with { Format = "jmri-panel" };
        var cut = await RenderAsync();
        Select(cut, "What the file is").Change("jmri-panel");
        Upload(cut, File, "panel.xml");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-import-summary"), Has.Count.EqualTo(1)), Wait);
        Assert.That(cut.FindAll("label").Select(l => l.TextContent.Trim()), Does.Not.Contain("Add signal system files"));
    }

    [Test]
    public async Task A_jmri_panel_file_is_offered_and_takes_xml() {
        var cut = await RenderAsync();
        Assert.That(cut.Find("input[type=file]").GetAttribute("accept"), Is.EqualTo(".json"));

        Select(cut, "What the file is").Change("jmri-panel");

        Assert.That(cut.Find("input[type=file]").GetAttribute("accept"), Is.EqualTo(".xml,.zip"));
    }

    [Test]
    public async Task Choosing_a_file_proposes_it_with_the_format_and_connection_chosen() {
        var cut = await RenderAsync();
        Select(cut, "What the file is").Change("jmri-roster");
        Select(cut, "Connection for what it adds").Change("sim");

        Upload(cut, File, "roster.xml");

        cut.WaitForAssertion(() => Assert.That(_control.LastImport, Is.Not.Null), Wait);
        Assert.That((_control.LastImport!.Value.Format, _control.LastImport.Value.File, _control.LastImport.Value.Connection), Is.EqualTo(("jmri-roster", File, "sim")));
    }

    [Test]
    public async Task The_preview_lists_the_rows_the_notices_and_what_cannot_be_imported() {
        var cut = await PreviewAsync();

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-import-summary").TextContent.Trim(), Is.EqualTo("panel.json: 3 to add or change, 3 already the same, 1 cannot be imported."));
            Assert.That(Rows(cut).Select(r => (Cell(r, 1), Cell(r, 2), Cell(r, 6))), Is.EqualTo(new[] {
                ("Turnout", "NT1", "New"), ("Turnout", "NT2", "New"), ("Sensor", "NS736", "Changed")
            }));
            Assert.That(NameOf(cut, "NT1").GetAttribute("value"), Is.EqualTo("Track 1"));
            Assert.That(AreaOf(cut, "NT1").GetAttribute("value"), Is.EqualTo("Yard"));
            Assert.That(Cell(Rows(cut)[0], 5), Is.EqualTo("1"));
            Assert.That(cut.Find(".dcc-import-notices li").TextContent, Does.Contain("1 turnouts named Yard Signal look like signal lamps"));
            Assert.That(cut.Find(".dcc-import-skipped summary").TextContent.Trim(), Is.EqualTo("1 cannot be imported"));
            Assert.That(cut.FindAll(".dcc-import-skipped tbody td").Select(c => c.TextContent.Trim()), Is.EqualTo(new[] { "Signal", "SH1", "", "it has no heads" }));
            Assert.That(Button(cut, "Import 3 items").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public async Task A_file_the_server_cannot_read_says_why() {
        _control.ProposalError = "not a DCCPanelController file: x";
        var cut = await RenderAsync();

        Upload(cut, File, "panel.json");

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-error").TextContent.Trim(), Is.EqualTo("The file could not be read: not a DCCPanelController file: x")), Wait);
        Assert.That(cut.FindAll("table.dcc-import-table"), Is.Empty);
    }

    [Test]
    public async Task A_file_over_30_MB_is_not_sent() {
        var cut = await RenderAsync();

        Upload(cut, new byte[30_000_001], "big.json");

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-error").TextContent.Trim(), Is.EqualTo("That file is over 30 MB, more than the server takes.")), Wait);
        Assert.That(_control.LastImport, Is.Null);
    }

    [Test]
    public async Task Nothing_to_import_says_so() {
        _control.Proposal = new ImportProposal("dcc-panel", [], 4, [], []);
        var cut = await RenderAsync();

        Upload(cut, File, "panel.json");

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Nothing to import: the layout already has everything in this file.")), Wait);
        Assert.That(cut.FindAll("button").Where(b => b.TextContent.Trim().StartsWith("Import", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    public async Task Leave_these_out_unticks_the_rows_a_notice_names() {
        var cut = await PreviewAsync();

        Button(cut, "Leave these out").Click();

        Assert.That(Tick(cut, "NT2").HasAttribute("checked"), Is.False);
        Assert.That(Tick(cut, "NT1").HasAttribute("checked"), Is.True);
        Assert.That(Button(cut, "Import 2 items").HasAttribute("disabled"), Is.False);

        Button(cut, "Put them back").Click();

        Assert.That(Tick(cut, "NT2").HasAttribute("checked"), Is.True);
        Button(cut, "Import 3 items");
    }

    [Test]
    public async Task Import_sends_the_rows_ticked_with_the_names_and_areas_typed_as_one_batch() {
        var cut = await PreviewAsync();
        Tick(cut, "NS736").Change(false);
        NameOf(cut, "NT1").Change("Track One");
        AreaOf(cut, "NT1").Change("Chelsea");

        Button(cut, "Import 2 items").Click();

        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Is.EqualTo("http://localhost/status")), Wait);
        Assert.That(_control.Calls.Count(c => c.Method == "EditAsync"), Is.EqualTo(1));
        var expected = ImportRows.Edits([
            ImportRow.Of(Proposal.Items[0]) with { Name = "Track One", Area = "Chelsea" }, ImportRow.Of(Proposal.Items[1])
        ]);
        Assert.That(SentEdits().Select(Text), Is.EqualTo(expected.Select(Text)));
        Assert.That(Notes().Single().Summary, Is.EqualTo("2 items imported"));
    }

    [Test]
    public async Task A_refusal_shows_each_message_on_its_row_and_the_rest_above() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("NS736 has no AIU 47", "sensors", "NS736"), new ConfigMessage("the layout is old", null, null)]);
        var cut = await PreviewAsync();
        NameOf(cut, "NT1").Change("Track One");

        Button(cut, "Import 3 items").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-checker"), Has.Count.EqualTo(1)), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-checker h2").TextContent, Is.EqualTo("Not imported"));
            Assert.That(cut.Find(".dcc-checker p").TextContent, Is.EqualTo("Nothing was imported. The rows below say why."));
            Assert.That(cut.Find(".dcc-checker-others").TextContent.Trim(), Is.EqualTo("the layout is old"));
            Assert.That(cut.Find("tr.dcc-range-messages[data-for='sensors/NS736']").TextContent.Trim(), Is.EqualTo("NS736 has no AIU 47"));
            Assert.That(cut.FindAll("tr.dcc-range-messages"), Has.Count.EqualTo(1));
            Assert.That(Nav.Uri, Does.Not.Contain("status"));
            Assert.That(NameOf(cut, "NT1").GetAttribute("value"), Is.EqualTo("Track One"));
        });
    }

    [Test]
    public async Task Choosing_another_file_starts_again() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("NS736 has no AIU 47", "sensors", "NS736")]);
        var cut = await PreviewAsync();
        NameOf(cut, "NT1").Change("Track One");
        Tick(cut, "NT2").Change(false);
        Button(cut, "Import 2 items").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-checker"), Has.Count.EqualTo(1)), Wait);

        Button(cut, "Choose another file").Click();
        Assert.That(cut.FindAll("table.dcc-import-table"), Is.Empty);
        Upload(cut, File, "panel.json");

        cut.WaitForAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(3)), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-checker"), Is.Empty);
            Assert.That(NameOf(cut, "NT1").GetAttribute("value"), Is.EqualTo("Track 1"));
            Assert.That(Tick(cut, "NT2").HasAttribute("checked"), Is.True);
        });
    }

    [Test]
    public async Task Changing_the_connection_or_format_after_a_preview_starts_again() {
        var cut = await PreviewAsync();

        Select(cut, "Connection for what it adds").Change("sim");

        Assert.That(cut.FindAll("table.dcc-import-table"), Is.Empty, "a preview made for another connection is not imported");
        Upload(cut, File, "panel.json");
        cut.WaitForAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(3)), Wait);
        Assert.That(_control.LastImport!.Value.Connection, Is.EqualTo("sim"));

        Select(cut, "What the file is").Change("jmri-roster");

        Assert.That(cut.FindAll("table.dcc-import-table"), Is.Empty);
    }

    [Test]
    public async Task Import_waits_for_the_server() {
        var cut = await PreviewAsync();
        NameOf(cut, "NT1").Change("Track One");

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => {
            var import = Button(cut, "Import 3 items");
            Assert.That(import.HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find($"#{import.GetAttribute("aria-describedby")}").TextContent, Is.EqualTo("Not connected to the server"));
        }, Wait);
        Assert.That(NameOf(cut, "NT1").GetAttribute("value"), Is.EqualTo("Track One"));
    }

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private List<NotificationMessage> Notes() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private static readonly ImportProposal Lamps = new("dcc-panel", [
        Turnout("NT1", "Track 1", "Yard", 1),
        Turnout("NT403", "Track 2 - Exit East - Red", "Yard Signal", 403),
        Turnout("NT404", "Track 2 - Exit East - Green", "Yard Signal", 404)
    ], 0, [], [new ImportNotice("2 turnouts named Yard Signal look like signal lamps", ConfigKind.Turnouts, ["NT403", "NT404"])]);

    private static IReadOnlyList<(ConfigKind, string)> Kinds(IRenderedComponent<Import> cut) =>
        Rows(cut).Select(r => r.GetAttribute("data-row")!).Select(k => k.Split('/')).Select(p => (Enum.Parse<ConfigKind>(p[0]), p[1])).ToList();

    [Test]
    public async Task Make_them_signals_replaces_the_lamps_with_signal_rows() {
        _control.Proposal = Lamps;
        var cut = await PreviewAsync();

        Button(cut, "Make them signals").Click();

        Assert.Multiple(() => {
            Assert.That(Kinds(cut), Is.EqualTo(new[] {
                (ConfigKind.Turnouts, "NT1"), (ConfigKind.SignalSystems, "yard-red-green"), (ConfigKind.Signals, "yard-track-2-exit-east")
            }));
            Assert.That(cut.Find(".dcc-import-notices li").TextContent, Does.Contain("Made 1 signal from 2 turnouts."));
            Assert.That(Button(cut, "Import 3 items").HasAttribute("disabled"), Is.False);
            Assert.That(cut.FindAll(".dcc-import-notices button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Keep them as turnouts" }));
        });
    }

    [Test]
    public async Task Keep_them_as_turnouts_brings_them_back() {
        _control.Proposal = Lamps;
        var cut = await PreviewAsync();
        NameOf(cut, "NT1").Change("Road 1");
        Button(cut, "Make them signals").Click();

        Button(cut, "Keep them as turnouts").Click();

        Assert.Multiple(() => {
            Assert.That(Kinds(cut), Is.EqualTo(new[] { (ConfigKind.Turnouts, "NT1"), (ConfigKind.Turnouts, "NT403"), (ConfigKind.Turnouts, "NT404") }));
            Assert.That(NameOf(cut, "NT1").GetAttribute("value"), Is.EqualTo("Road 1"));
            Assert.That(cut.FindAll(".dcc-import-notices button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Leave these out", "Make them signals" }));
        });
    }

    [Test]
    public async Task Importing_sends_the_signals_and_system() {
        _control.Proposal = Lamps;
        var cut = await PreviewAsync();
        Button(cut, "Make them signals").Click();

        Button(cut, "Import 3 items").Click();

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync")), Wait);
        Assert.That(SentEdits().Select(e => e is ConfigEdit.Add a ? (a.Kind, true) : (ConfigKind.Turnouts, false)), Is.EqualTo(new[] {
            (ConfigKind.Turnouts, true), (ConfigKind.SignalSystems, true), (ConfigKind.Signals, true)
        }));
    }

    private static string Text(ConfigEdit e) => e switch {
        ConfigEdit.Add a    => $"add {a.Kind} {a.Item.GetRawText()}",
        ConfigEdit.Update u => $"update {u.Kind} {u.Id} {u.Item.GetRawText()}",
        _                   => e.ToString()
    };

    private async Task<IRenderedComponent<Import>> RenderAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<Import>(p => p.AddCascadingValue(_session!.State!));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("select"), Has.Count.EqualTo(2)), Wait);
        return cut;
    }

    private async Task<IRenderedComponent<Import>> PreviewAsync() {
        var cut = await RenderAsync();
        Upload(cut, File, "panel.json");
        cut.WaitForAssertion(() => Assert.That(Rows(cut), Has.Count.EqualTo(3)), Wait);
        return cut;
    }

    private static void Upload(IRenderedComponent<Import> cut, byte[] bytes, string name) =>
        cut.FindComponents<InputFile>()[0].UploadFiles(InputFileContent.CreateFromBinary(bytes, name));

    private static IElement Select(IRenderedComponent<Import> cut, string label) {
        var forId = cut.FindAll("label").Single(l => l.TextContent.Trim() == label).GetAttribute("for");
        return cut.Find($"#{forId}");
    }

    private static IReadOnlyList<IElement> Rows(IRenderedComponent<Import> cut) => cut.FindAll("table.dcc-import-table tbody tr.dcc-import-row");

    private static string Cell(IElement row, int i) => row.QuerySelectorAll("td")[i].TextContent.Trim();

    private static IElement Tick(IRenderedComponent<Import> cut, string id) => cut.Find($"input[aria-label='Import {id}']");

    private static IElement NameOf(IRenderedComponent<Import> cut, string id) => cut.Find($"input[aria-label='Name of {id}']");

    private static IElement AreaOf(IRenderedComponent<Import> cut, string id) => cut.Find($"input[aria-label='Area of {id}']");

    private static IElement Button(IRenderedComponent<Import> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == text);
}
