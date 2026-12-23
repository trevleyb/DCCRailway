using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>A connection's page: its kind of system, adapter, port and the rest, and testing the settings before saving.</summary>
[TestFixture]
public class ConnectionFormTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _ctx.Services.AddSingleton(new DCCRailway.Web.Plugins.ConnectionScreens().Add(DCCRailway.Controller.NCE.Web.NceScreens.Screen).Add(DCCRailway.Controller.Virtual.Web.SimulatorScreens.Screen));
        _control = new FakeControl(Layout()) { Ports = ["/dev/tty.a", "/dev/tty.b"] };
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    internal static ConnectionConfig Cab() => new() {
        Id = "cab", Plugin = "NCEPowerCab", Adapter = new AdapterConfig { Type = "NCEUSBSerial", Port = "/dev/tty.a", Baud = 19200 },
        Pollers = [new PollerConfig { Cab = 4 }], StopOnDisconnect = true, Options = new Dictionary<string, string> { ["retries"] = "3" }
    };

    internal static RailwaySnapshot Layout() => FakeControl.SnapshotOf(
        connections: [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, Cab()],
        locos: [new LocoConfig("gp9", 3204, "sim")], turnouts: [new TurnoutConfig("t1", "sim", 1)], defaultThrottleConnection: "sim");

    [Test]
    public async Task The_add_page_can_start_on_a_kind_from_the_address() {
        var cut = await RenderAsync("add/connections?plugin=NCEPowerCab");
        cut.WaitForAssertion(() => Assert.That(Field(cut, "Kind of system").GetAttribute("value"), Is.EqualTo("NCEPowerCab")), Wait);
    }

    [Test]
    public async Task A_new_connection_offers_the_plugins_and_shows_adapters_only_for_one_that_has_them() {
        var cut = await RenderAsync("add/connections");

        cut.WaitForAssertion(() => Assert.That(Options(cut, "Kind of system"), Is.EqualTo(new[] { "NCE Power Cab", "Simulator" })), Wait);
        Assert.That(Field(cut, "Kind of system").GetAttribute("value"), Is.EqualTo("Simulator"), "a new connection starts as practice");
        Assert.That(HasLabel(cut, "Adapter"), Is.False);

        Field(cut, "Kind of system").Change("NCEPowerCab");

        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Does.Contain("/dev/tty.a")), Wait);
        Assert.That(Options(cut, "Adapter"), Is.EqualTo(new[] { "USB", "Serial" }));
        Assert.That(HasLabel(cut, "Speed (baud)") && HasLabel(cut, "Answer time (ms)"), Is.True);
        Type(cut, "Id", "cab2");
        Field(cut, "Port").Change("/dev/tty.a");
        await SaveAsync(cut);
        var settings = NceSettings.Read(Sent());
        Assert.That((settings.Adapter, settings.Port, settings.Baud, settings.TimeoutMs), Is.EqualTo((NceSettings.UsbSerial, "/dev/tty.a", 9600, 2000)),
            "USB, the port chosen, 9600, 2000 ms");
        Assert.That((Sent().Adapter, Sent().StopOnDisconnect), Is.EqualTo(((AdapterConfig?)null, false)));
    }

    [Test]
    public async Task A_saved_connections_page_shows_its_command_stations_version_without_a_test() {
        var s = Layout();
        _control.State = s with { Connections = s.Connections.Select(c => c.Id == "cab" ? c with { Version = "USB interface 7.3.4: a Power Cab 1.65 or later" } : c).ToList() };

        var cut = await RenderAsync("connections/cab");

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-connection-version").TextContent.Trim(),
            Is.EqualTo("Command station: USB interface 7.3.4: a Power Cab 1.65 or later")), Wait);
    }

    [Test] // deferred minor of the plugins review: the panel was found by the plugin's name only
    public async Task A_connection_saved_under_an_alias_has_its_devices_panel() {
        _control.State = FakeControl.SnapshotOf(connections: [Cab() with { Plugin = "PowerCab" }]);

        var cut = await RenderAsync("connections/cab");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("button").Select(b => b.TextContent.Trim()), Does.Contain("Find devices on the cab bus")), Wait);
    }

    [Test] // deferred minor of the plugins review: the fields showed defaults and the first change saved them over the file
    public async Task Settings_that_cannot_be_read_hide_the_fields_until_started_again_from_the_defaults() {
        _control.State = FakeControl.SnapshotOf(connections: [new ConnectionConfig {
            Id = "cab", Plugin = "NCEPowerCab", Settings = JsonSerializer.SerializeToElement(new { baud = "fast" })
        }]);
        var cut = await RenderAsync("connections/cab");

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("These settings could not be read")), Wait);
        Assert.That(HasLabel(cut, "Speed (baud)"), Is.False, "no fields to change by mistake");

        await cut.InvokeAsync(() => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Start again from the defaults").Click());

        cut.WaitForAssertion(() => Assert.That(HasLabel(cut, "Speed (baud)"), Is.True), Wait);
        Assert.That(cut.Markup, Does.Not.Contain("These settings could not be read"));
    }

    [Test]
    public async Task Choosing_other_port_shows_a_text_box_and_saves_what_is_typed() {
        var cut = await RenderAsync("connections/cab");
        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Is.EqualTo(new[] { "/dev/tty.a", "/dev/tty.b", "Other…" })), Wait);
        Assert.That(HasLabel(cut, "Other port"), Is.False);

        Field(cut, "Port").Change(Other);
        Type(cut, "Other port", "/dev/tty.custom");
        await SaveAsync(cut);

        Assert.That(NceSettings.Read(Sent()).Port, Is.EqualTo("/dev/tty.custom"));
    }

    [Test]
    public async Task A_port_not_in_the_list_shows_as_other() {
        _control.State = FakeControl.SnapshotOf(connections: [Cab() with { Adapter = Cab().Adapter! with { Port = "/dev/ttyUSB7" } }]);
        var cut = await RenderAsync("connections/cab");

        cut.WaitForAssertion(() => Assert.That(Field(cut, "Other port").GetAttribute("value"), Is.EqualTo("/dev/ttyUSB7")), Wait);
    }

    [Test]
    public async Task Look_for_ports_again_reads_them_again() {
        var cut = await RenderAsync("connections/cab");
        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Has.Count.EqualTo(3)), Wait);
        _control.Ports = ["/dev/tty.a", "/dev/tty.b", "/dev/tty.c"];

        Named(cut, "Look for ports again").Click();

        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Does.Contain("/dev/tty.c")), Wait);
    }

    [Test]
    public async Task Test_these_settings_sends_the_unsaved_form_and_shows_the_answer_in_words() {
        _control.TestReply = new ConnectionTestReply(false, "Could not connect: port busy", null);
        var cut = await RenderAsync("connections/cab");
        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Has.Count.EqualTo(3)), Wait);

        Field(cut, "Port").Change("/dev/tty.b");
        await cut.InvokeAsync(() => Button(cut, "Test the command station").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-connection-test").TextContent, Does.Contain("Does not work").And.Contain("Could not connect: port busy")), Wait);
        var tested = (ConnectionConfig)_control.Calls.Single(c => c.Method == "TestConnectionAsync").Args[0]!;
        Assert.That(NceSettings.Read(tested).Port, Is.EqualTo("/dev/tty.b"));
        Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.False, "testing saves nothing");
    }

    [Test]
    public async Task A_test_that_works_says_works() {
        var cut = await RenderAsync("connections/cab");

        await cut.InvokeAsync(() => Button(cut, "Test the command station").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-connection-test").TextContent, Does.Contain("Works").And.Contain("Connected in 5 ms")), Wait);
    }

    [Test] // final review: "Works:" was shown for settings that were not tried
    public async Task A_test_of_the_running_connection_without_the_changes_says_they_were_not_tried() {
        _control.TestReply = new ConnectionTestReply(true, "Tested as it runs, without your unsaved changes (save them to try them): in use", null) { AsRunning = true };
        var cut = await RenderAsync("connections/cab");

        await cut.InvokeAsync(() => Button(cut, "Test the command station").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-connection-test strong").TextContent, Is.EqualTo("Your unsaved changes were not tried:")), Wait);
    }

    [Test]
    public async Task A_test_call_that_fails_shows_its_message() {
        var cut = await RenderAsync("connections/cab");
        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Has.Count.EqualTo(3)), Wait);
        _control.ServerError = new InvalidOperationException("a connection test is already running");

        await cut.InvokeAsync(() => Button(cut, "Test the command station").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-connection-test").TextContent, Does.Contain("a connection test is already running")), Wait);
    }

    [Test]
    public async Task Saving_keeps_stop_on_disconnect_and_options_it_does_not_show() {
        var cut = await RenderAsync("connections/cab");

        Type(cut, "Note", "the club's cab");
        await SaveAsync(cut);

        var update = (ConfigEdit.Update)SentEdits().Single();
        Assert.That(update.Item.GetRawText(), Is.EqualTo(Edits.Item(Cab() with { Note = "the club's cab" }).GetRawText()));
    }

    [Test]
    public async Task Aius_can_be_added_and_removed() {
        var cut = await RenderAsync("connections/cab");
        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Has.Count.EqualTo(3)), Wait);

        Button(cut, "Add an AIU").Click();
        Type(cut, cut.FindAll(".dcc-poller")[1], "Cab of AIU 2", "5");
        Named(cut, "Remove AIU 1").Click();
        await SaveAsync(cut);

        Assert.That(NceSettings.Read(Sent()).Aiu, Is.EqualTo(new[] { new NceAiuPoll(5, 250) }));
    }

    [Test]
    public async Task Pollers_and_options_can_be_added_and_removed_for_a_kind_without_a_screen() {
        _control.PluginList = [.. _control.PluginList, new PluginDescription("Other", [], ["OtherSerial"], ["power"], false)];
        _control.State = FakeControl.SnapshotOf(connections: [Cab() with { Plugin = "Other", Adapter = Cab().Adapter! with { Type = "OtherSerial" } }]);
        var cut = await RenderAsync("connections/cab");
        cut.WaitForAssertion(() => Assert.That(Options(cut, "Kind of system"), Has.Count.EqualTo(3)), Wait);
        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Has.Count.EqualTo(3)), Wait);

        Button(cut, "Add a poller").Click();
        Type(cut, cut.FindAll(".dcc-poller")[1], "Cab", "5");
        Named(cut, "Remove poller 1").Click();
        Named(cut, "Remove option retries").Click();
        Button(cut, "Add an option").Click();
        Type(cut, cut.FindAll(".dcc-option")[0], "Name", "echo");
        Type(cut, cut.FindAll(".dcc-option")[0], "Value", "off");
        await SaveAsync(cut);

        Assert.That(Sent().Pollers.Select(p => (p.Type, p.Cab, p.IntervalMs)), Is.EqualTo(new[] { ("AIU", 5, 250) }));
        Assert.That(Sent().Options, Is.EqualTo(new Dictionary<string, string> { ["echo"] = "off" }));
    }

    [Test]
    public async Task Removing_a_used_connection_lists_who_uses_it() {
        var cut = await RenderAsync("connections/sim");

        Button(cut, "Remove connection").Click();

        Assert.That(cut.Markup, Does.Contain("It is used by loco gp9, turnout t1, the default throttle connection."));
    }

    [Test] // Trevor, 2026-12-22
    public async Task A_mac_dial_in_port_is_warned_about_and_its_call_up_twin_offered() {
        _control.Ports = ["/dev/cu.a", "/dev/tty.a"];
        var cut = await RenderAsync("connections/cab");
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-port-warning").TextContent, Does.Contain("/dev/tty.a").And.Contain("/dev/cu.a")), Wait);

        Button(cut, "Use /dev/cu.a").Click();
        await SaveAsync(cut);

        Assert.That(NceSettings.Read(Sent()).Port, Is.EqualTo("/dev/cu.a"));
        Assert.That(cut.FindAll(".dcc-port-warning"), Is.Empty);
    }

    [Test]
    public async Task A_call_up_or_linux_port_is_not_warned_about() {
        _control.Ports = ["/dev/cu.a", "/dev/ttyUSB0"];
        _control.State = FakeControl.SnapshotOf(connections: [Cab() with { Adapter = Cab().Adapter! with { Port = "/dev/ttyUSB0" } }]);
        var cut = await RenderAsync("connections/cab");
        cut.WaitForAssertion(() => Assert.That(Options(cut, "Port"), Has.Count.EqualTo(3)), Wait);

        Assert.That(cut.FindAll(".dcc-port-warning"), Is.Empty);
    }

    [Test]
    public async Task A_port_list_that_fails_leaves_the_text_box_and_says_why() {
        _control.PortsError = new InvalidOperationException("permission denied");
        var cut = await RenderAsync("connections/cab");

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Ports could not be read: permission denied")), Wait);
        Assert.That(Field(cut, "Port").GetAttribute("value"), Is.EqualTo("/dev/tty.a"));
    }

    // ---- helpers

    private const string Other = DCCRailway.Web.Editing.ConnectionFields.OtherPort;

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private ConnectionConfig Sent() => JsonSerializer.Deserialize<ConnectionConfig>(SentEdits().Last() switch {
        ConfigEdit.Add a    => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        var e               => throw new AssertionException(e.ToString())
    }, ApiJson.Options)!;

    private static bool HasLabel(IRenderedComponent<ConnectionItem> cut, string label) => cut.FindAll("label").Any(e => e.TextContent.Trim() == label);

    private static IElement Field(IRenderedComponent<ConnectionItem> cut, string label) => Field(cut, cut.Find(".dcc-form"), label);

    private static IElement Field(IRenderedComponent<ConnectionItem> cut, IElement scope, string label) {
        var l = scope.QuerySelectorAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {scope.OuterHtml}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static void Type(IRenderedComponent<ConnectionItem> cut, string label, string value) => Type(cut, cut.Find(".dcc-form"), label, value);

    private static void Type(IRenderedComponent<ConnectionItem> cut, IElement scope, string label, string value) {
        var input = Field(cut, scope, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    private static List<string> Options(IRenderedComponent<ConnectionItem> cut, string label) =>
        Field(cut, label).QuerySelectorAll("option").Select(o => o.TextContent.Trim()).ToList();

    private static IElement Button(IRenderedComponent<ConnectionItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static IElement Named(IRenderedComponent<ConnectionItem> cut, string name) =>
        cut.FindAll("button").FirstOrDefault(b => b.GetAttribute("aria-label") == name) ?? throw new AssertionException($"no button named '{name}' in {cut.Markup}");

    private static async Task SaveAsync(IRenderedComponent<ConnectionItem> cut) {
        var save = Button(cut, "Save");
        Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        await cut.InvokeAsync(() => save.Click());
    }

    private async Task<IRenderedComponent<ConnectionItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[1]);
        return _ctx.Render<ConnectionItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
    }
}
