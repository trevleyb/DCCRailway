using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The Settings page: the layout's name, default loco connection, route pause and server port, saved as one edit.</summary>
[TestFixture]
public class SettingsPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var s = FakeControl.SnapshotOf(connections: [
            new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, new ConnectionConfig { Id = "cab", Plugin = "Simulator" }
        ], defaultThrottleConnection: "sim");
        _control = new FakeControl(s with { Config = s.Config with { Name = "Club layout", RouteStepMs = 300 } }) {
            Settings = new SettingsBody("Club layout", "sim", 300, 8080)
        };
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test] // look fixes: Settings in tabs, as the roster, each its own address; one section shown at a time
    public async Task Each_section_is_a_tab_with_its_own_address() {
        var cut = await RenderAsync();

        Assert.That(cut.FindAll("nav.dcc-settings-tabs a").Select(a => (a.TextContent.Trim(), a.GetAttribute("href"))), Is.EqualTo(new[] {
            ("Layout", "settings"), ("Appearance", "settings/appearance"), ("Words", "settings/words"), ("Throttles", "settings/throttles"), ("Plan", "settings/plan"),
            ("Panels", "settings/panels"), ("Import and backup", "settings/backup")
        }));
        Assert.That(cut.Find("nav.dcc-settings-tabs a[aria-current=page]").TextContent.Trim(), Is.EqualTo("Layout"));
        Assert.That(cut.FindAll("section.dcc-looks, section.dcc-panels-list, section.dcc-import"), Is.Empty, "one section at a time");

        foreach (var (tab, text, section) in new[] {
                     ("throttles", "Throttles", "section.dcc-looks"), ("panels", "Panels", "section.dcc-panels-list"), ("backup", "Import and backup", "section.dcc-import")
                 }) {
            var other = await RenderAsync(tab);
            Assert.That(other.Find("nav.dcc-settings-tabs a[aria-current=page]").TextContent.Trim(), Is.EqualTo(text), tab);
            Assert.That(other.FindAll(section), Has.Count.EqualTo(1), tab);
            Assert.That(other.FindAll("label").Any(l => l.TextContent.Trim() == "Layout name"), Is.False, $"{tab}: not the layout's fields");
        }
    }

    [Test]
    public async Task Settings_lists_the_looks_and_links_to_them() {
        _control.State = _control.State with { Config = _control.State.Config with {
            Throttles = [new ThrottleConfig("club", "Club diesel", ThrottleLooks.Diesel) { Notches = 6 }]
        } };
        var cut = await RenderAsync("throttles");

        var section = cut.Find("section.dcc-looks");
        Assert.That(section.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Throttle looks"));
        var rows = section.QuerySelectorAll(".dcc-look-row").Select(r => r.TextContent.Trim().Split('\n').Select(t => t.Trim()).Where(t => t.Length > 0).ToList()).ToList();
        Assert.That(rows, Is.EqualTo(new[] {
            new List<string> { "Simple", "Simple cab", "Built in" },
            new List<string> { "Diesel cab", "Diesel cab", "Built in" },
            new List<string> { "Functions", "Functions", "Built in" }, // R7b
            new List<string> { "Club diesel", "Diesel cab", "Edit" }
        }));
        Assert.That(section.QuerySelectorAll("a").Select(a => (a.TextContent.Trim(), a.GetAttribute("href"))),
            Is.EqualTo(new[] { ("Edit", "settings/looks/club?return=%2Fsettings%2Fthrottles"), ("Add a look", "add/looks?return=%2Fsettings%2Fthrottles") }));
    }

    [Test]
    public async Task Links_to_other_pages_are_quiet_buttons() {
        var cut = await RenderAsync("backup");

        foreach (var text in new[] { "Import a file" }) {
            var link = cut.FindAll("a").Single(a => a.TextContent.Trim() == text);
            Assert.That(link.ClassList, Does.Contain("dcc-button--quiet"), text);
        }
    }

    [Test]
    public async Task Settings_lists_panels_with_edit_and_add() {
        _control.State = _control.State with { Config = _control.State.Config with {
            Panels = [new PanelConfig("yard", 4, 3, []) { Order = 2 }, new PanelConfig("main line", 4, 3, []) { Name = "Main line", Order = 1 }]
        } };
        var cut = await RenderAsync("panels");

        var section = cut.Find("section.dcc-panels-list");
        Assert.That(section.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Panels"));
        Assert.That(section.QuerySelectorAll(".dcc-look-name").Select(n => n.TextContent.Trim()), Is.EqualTo(new[] { "Main line", "yard" }), "in the deck's order");
        Assert.That(section.QuerySelectorAll("a").Select(a => (a.TextContent.Trim(), a.GetAttribute("href"))), Is.EqualTo(new[] {
            ("Edit", "panels/main%20line?return=%2Fsettings%2Fpanels"), ("Edit", "panels/yard?return=%2Fsettings%2Fpanels"), ("Add a panel", "add/panels?return=%2Fsettings%2Fpanels")
        }));
    }

    [Test]
    public async Task It_opens_with_the_settings_as_they_are() {
        var cut = await RenderAsync();

        Assert.Multiple(() => {
            Assert.That(Field(cut, "Layout name").GetAttribute("value"), Is.EqualTo("Club layout"));
            Assert.That(Field(cut, "Default connection for locos").QuerySelectorAll("option").Select(o => o.TextContent.Trim()),
                Is.EqualTo(new[] { "None", "sim", "cab" }));
            Assert.That(Field(cut, "Default connection for locos").QuerySelector("option[selected]")!.TextContent.Trim(), Is.EqualTo("sim"));
            Assert.That(Field(cut, "Pause between turnouts when a route is set (ms)").GetAttribute("value"), Is.EqualTo("300"));
            Assert.That(Field(cut, "Server port (used from the next server start)").GetAttribute("value"), Is.EqualTo("8080"));
        });
    }

    [Test]
    public async Task Saving_sends_one_set_settings_with_the_four_fields() {
        _control.OnCall = m => {
            if (m == "EditAsync") _control.Settings = new SettingsBody("Home layout", null, 0, null); // as the server would now have them
            return Task.CompletedTask;
        };
        var cut = await RenderAsync();

        Field(cut, "Layout name").Input("Home layout");
        Field(cut, "Default connection for locos").Change("");
        Field(cut, "Pause between turnouts when a route is set (ms)").Change("0");
        Field(cut, "Server port (used from the next server start)").Change("");
        Assert.That(cut.Markup, Does.Not.Contain("Saved."));
        await cut.InvokeAsync(() => Button(cut, "Save").Click());

        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Single(c => c.Method == "EditAsync").Args[0]!;
        var item = ((ConfigEdit.SetSettings)edits.Single()).Item;
        Assert.That(JsonSerializer.Deserialize<SettingsRequest>(item.GetRawText(), ApiJson.Options),
            Is.EqualTo(new SettingsRequest("Home layout", null, 0, null)));
        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=status]").TextContent, Does.Contain("Saved.")), Wait);
    }

    [Test]
    public async Task Saving_without_a_change_sends_the_settings_as_they_are() {
        var cut = await RenderAsync();

        await cut.InvokeAsync(() => Button(cut, "Save").Click());

        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Single(c => c.Method == "EditAsync").Args[0]!;
        Assert.That(JsonSerializer.Deserialize<SettingsRequest>(((ConfigEdit.SetSettings)edits.Single()).Item.GetRawText(), ApiJson.Options),
            Is.EqualTo(new SettingsRequest("Club layout", "sim", 300, 8080)));
    }

    [Test]
    public async Task A_refused_save_shows_the_checker_message_in_full() {
        const string message = "railway: routeStepMs must be 0 or more, got -1";
        _control.EditReply = EditResult.Refused([new ConfigMessage(message, ConfigMessage.RailwayKind, null)]);
        var cut = await RenderAsync();

        Field(cut, "Pause between turnouts when a route is set (ms)").Change("-1");
        await cut.InvokeAsync(() => Button(cut, "Save").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-checker").TextContent, Does.Contain("Not saved").And.Contain(message)), Wait);
        Assert.That(cut.Markup, Does.Not.Contain("Saved."));
        Assert.That(Field(cut, "Pause between turnouts when a route is set (ms)").GetAttribute("value"), Is.EqualTo("-1"), "the typing is kept");
    }

    [Test]
    public async Task A_change_elsewhere_is_reported_and_can_be_loaded() {
        var cut = await RenderAsync();
        Field(cut, "Layout name").Input("Mine");

        _control.Settings = new SettingsBody("Renamed elsewhere", "cab", 300, 8080);
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { ConfigMessage.RailwayKind }, []));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("The settings were changed elsewhere after you opened them.")), Wait);
        Assert.That(Field(cut, "Layout name").GetAttribute("value"), Is.EqualTo("Mine"), "the typing is kept");

        Button(cut, "Load the new version").Click();

        cut.WaitForAssertion(() => Assert.That(Field(cut, "Layout name").GetAttribute("value"), Is.EqualTo("Renamed elsewhere")), Wait);
        Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere"));
    }

    [Test]
    public async Task Keep_mine_hides_the_notice_and_keeps_the_typing() {
        var cut = await RenderAsync();
        Field(cut, "Layout name").Input("Mine");
        _control.Settings = new SettingsBody("Renamed elsewhere", "cab", 300, 8080);
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { ConfigMessage.RailwayKind }, []));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("changed elsewhere")), Wait);

        Button(cut, "Keep mine").Click();

        Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere"));
        Assert.That(Field(cut, "Layout name").GetAttribute("value"), Is.EqualTo("Mine"));
    }

    [Test]
    public async Task Our_own_save_arriving_is_not_a_change_elsewhere() {
        var release = new TaskCompletionSource();
        _control.OnCall = m => m == "EditAsync" ? release.Task : Task.CompletedTask;
        var cut = await RenderAsync();
        Field(cut, "Layout name").Input("Home layout");
        _ = cut.InvokeAsync(() => Button(cut, "Save").Click());
        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);

        _control.Settings = new SettingsBody("Home layout", "sim", 300, 8080); // our save, arriving before its reply
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { ConfigMessage.RailwayKind }, []));
        release.SetResult();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-form-buttons").TextContent, Does.Contain("Saved.")), Wait);
        Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere"));
    }

    [Test]
    public async Task Save_is_disabled_while_the_link_is_lost_and_says_why() {
        var cut = await RenderAsync();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => {
            var save = Button(cut, "Save");
            Assert.That(save.HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find($"#{save.GetAttribute("aria-describedby")}").TextContent, Is.EqualTo("Not connected to the server"));
        }, Wait);
    }

    [Test]
    public async Task Settings_that_cannot_be_read_say_why() {
        _control.ServerError = new InvalidOperationException("the server is busy");

        var cut = await RenderAsync(waitForForm: false);

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("The settings could not be read: the server is busy")), Wait);
    }

    [Test]
    public async Task Settings_offers_import_and_a_backup() {
        var cut = await RenderAsync("backup");

        var section = cut.Find("section.dcc-import");
        Assert.Multiple(() => {
            Assert.That(section.QuerySelector("h2")!.TextContent, Is.EqualTo("Import and backup"));
            Assert.That(section.QuerySelector("p")!.TextContent, Is.EqualTo(
                "Bring in turnouts, lights, sensors and blocks from a DCCPanelController file, or locos from a JMRI roster. You see everything before it is added."));
            var link = section.QuerySelector("a")!;
            Assert.That((link.TextContent.Trim(), link.GetAttribute("href")), Is.EqualTo(("Import a file", "settings/import")));
            Assert.That(section.TextContent, Does.Contain("A zip of the layout's config folder."));
            Assert.That(Button(cut, "Download a backup").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public async Task Download_a_backup_saves_the_servers_zip_under_its_name() {
        var module = _ctx.JSInterop.SetupModule("./_content/DCCRailway.Web/js/download.js");
        module.SetupVoid("save", _ => true).SetVoidResult();
        var cut = await RenderAsync("backup");

        Button(cut, "Download a backup").Click();

        cut.WaitForAssertion(() => Assert.That(module.Invocations.Count(i => i.Identifier == "save"), Is.EqualTo(1)), Wait);
        var save = module.Invocations.Single(i => i.Identifier == "save");
        Assert.That(save.Arguments, Is.EqualTo(new object?[] { _control.Export.FileName, _control.Export.Bytes }));
        Assert.That(cut.FindAll(".dcc-import .dcc-error"), Is.Empty);
    }

    [Test]
    public async Task A_backup_that_fails_says_why() {
        _control.ExportError = "the disk is full";
        var cut = await RenderAsync("backup");

        Button(cut, "Download a backup").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-import .dcc-error").TextContent.Trim(), Is.EqualTo("The backup could not be made: the disk is full")), Wait);
        Assert.That(Button(cut, "Download a backup").HasAttribute("disabled"), Is.False);
    }

    // ---- helpers

    private static IElement Field(IRenderedComponent<Settings> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}' in {cut.Markup}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static IElement Button(IRenderedComponent<Settings> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private Task<IRenderedComponent<Settings>> RenderAsync(string tab) => RenderAsync(true, tab);

    private async Task<IRenderedComponent<Settings>> RenderAsync(bool waitForForm = true, string? tab = null) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<Settings>(p => p.AddCascadingValue(_session!.State!).Add(x => x.Tab, tab));
        if (tab is not null) cut.WaitForAssertion(() => Assert.That(cut.FindAll("nav.dcc-settings-tabs"), Is.Not.Empty), Wait);
        else if (waitForForm) cut.WaitForAssertion(() => Assert.That(cut.FindAll("label").Any(l => l.TextContent.Trim() == "Layout name"), Is.True), Wait);
        return cut;
    }
}
