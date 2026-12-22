using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Controller.NCE.Web;
using DCCRailway.Controller.Virtual.Web;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.Plugins;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>Each kind of command station's own connection screen, and the generic fields for one without.</summary>
[TestFixture]
public class ConnectionScreenTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    /// <summary>An NCE connection as files before plugin settings held it: the adapter, AIU pollers and the allowed cabs option.</summary>
    internal static ConnectionConfig OldStyleNce() => new() {
        Id = "pc", Plugin = "NCEPowerCab",
        Adapter = new AdapterConfig { Type = "NCEUSBSerial", Port = "/dev/ttyUSB0", Baud = 9600, TimeoutMs = 3000 },
        Pollers = [new PollerConfig { Type = "AIU", Cab = 8, IntervalMs = 500 }],
        Options = new Dictionary<string, string> { ["aiuAllowedCabs"] = "8,9" }
    };

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _ctx.Services.AddSingleton(new ConnectionScreens().Add(NceScreens.Screen).Add(NceScreens.Analyser).Add(SimulatorScreens.Screen));
        _control = new FakeControl(FakeControl.SnapshotOf(connections: [
            new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, OldStyleNce(),
            new ConnectionConfig { Id = "odd", Plugin = "Other", Adapter = new AdapterConfig { Type = "OtherSerial", Port = "/dev/tty.a" } }
        ])) { Ports = ["/dev/tty.a", "/dev/ttyUSB0"] };
        _control.PluginList = [.. _control.PluginList, new PluginDescription("Other", [], ["OtherSerial"], ["power"], false)];
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task The_nce_screen_shows_for_an_nce_connection() {
        var cut = await RenderAsync("connections/pc");

        cut.WaitForAssertion(() => Assert.That(HasLabel(cut, "Cab numbers the USB interface allows"), Is.True), Wait);
        Assert.That(cut.FindAll("legend").Select(l => l.TextContent.Trim()), Does.Not.Contain("Pollers"));
    }

    [Test]
    public async Task The_simulator_screen_shows_for_a_simulator() {
        var cut = await RenderAsync("connections/sim");

        cut.WaitForAssertion(() => Assert.That(HasLabel(cut, "Programming answer time (ms)"), Is.True), Wait);
        Assert.That(HasLabel(cut, "Port"), Is.False);
    }

    [Test]
    public async Task An_unknown_plugin_gets_the_generic_fields() {
        var cut = await RenderAsync("connections/odd");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("legend").Select(l => l.TextContent.Trim()), Does.Contain("Pollers")), Wait);
        Assert.That(Field(cut, "Port").GetAttribute("value"), Is.EqualTo("/dev/tty.a"));
    }

    [Test]
    public async Task Editing_an_old_style_nce_connection_keeps_every_value() {
        var cut = await RenderAsync("connections/pc");
        Settled(cut, ports: true);

        Field(cut, "Speed (baud)").Change("19200");
        await SaveAsync(cut);

        var sent = Sent();
        var settings = NceSettings.Read(sent);
        Assert.That((settings.Adapter, settings.Port, settings.Baud, settings.TimeoutMs),
            Is.EqualTo((NceSettings.UsbSerial, "/dev/ttyUSB0", 19200, 3000)));
        Assert.That(settings.Aiu, Is.EqualTo(new[] { new NceAiuPoll(8, 500) }));
        Assert.That(settings.AiuAllowedCabs, Is.EqualTo(new[] { 8, 9 }));
        Assert.That((sent.Adapter, sent.Pollers.Count, sent.Options.Count), Is.EqualTo(((AdapterConfig?)null, 0, 0)));
    }

    [Test]
    public async Task Switching_plugin_on_add_starts_from_its_defaults() {
        var cut = await RenderAsync("add/connections");
        Settled(cut, ports: false);
        Field(cut, "Turnout move time (ms)").Change("400");

        Field(cut, "Kind of system").Change("NCEPowerCab");

        Settled(cut, ports: true);
        Assert.That(Field(cut, "Adapter").GetAttribute("value"), Is.EqualTo(NceSettings.UsbSerial));
        Assert.That(Field(cut, "Speed (baud)").GetAttribute("value"), Is.EqualTo("9600"));
        Assert.That(Field(cut, "Port").GetAttribute("value"), Is.Empty.Or.Null, "no port chosen yet");
        Type(cut, "Id", "pc2");
        Field(cut, "Port").Change("/dev/tty.a");
        await SaveAsync(cut);
        Assert.That(Sent().Settings!.Value.GetRawText(), Does.Not.Contain("throwDelayMs"), "nothing of the simulator's kept");
        Assert.That(NceSettings.Read(Sent()).Port, Is.EqualTo("/dev/tty.a"));
    }

    // ---- the packet analyser (listen only)

    private void WithAnalyser(object? settings = null) {
        _control.State = FakeControl.SnapshotOf(connections: [
            new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, OldStyleNce(),
            new ConnectionConfig { Id = "pa", Plugin = "NCEPacketAnalyser", Settings = JsonSerializer.SerializeToElement(settings ?? new { port = "/dev/tty.a", listensTo = "pc" }, ApiJson.Options) },
            new ConnectionConfig { Id = "pb", Plugin = "NCEPacketAnalyser" }
        ]);
        _control.PluginList = [.. _control.PluginList, new PluginDescription("NCEPacketAnalyser", ["PacketAnalyser"], ["Serial"], [], false, ListenOnly: true)];
    }

    [Test]
    public async Task The_screen_sets_port_speed_and_what_it_hears() {
        WithAnalyser(new { port = "/dev/tty.a" });
        var cut = await RenderAsync("connections/pa");
        cut.WaitForAssertion(() => Assert.That(Field(cut, "Listens to").QuerySelectorAll("option").Select(o => o.GetAttribute("value")),
            Is.EqualTo(new[] { "", "sim", "pc" }), "only connections that command, not itself or another listener"), Wait);
        Assert.That(Field(cut, "Speed (baud)").GetAttribute("value"), Is.EqualTo("9600"));
        cut.WaitForAssertion(() => Assert.That(Field(cut, "Port").QuerySelectorAll("option").Select(o => o.TextContent), Does.Contain("/dev/tty.a")), Wait);

        Field(cut, "Listens to").Change("pc");
        await SaveAsync(cut);

        var settings = NcePacketAnalyserSettings.Read(Sent());
        Assert.That((settings.Port, settings.Baud, settings.ListensTo), Is.EqualTo(("/dev/tty.a", 9600, "pc")));
    }

    [Test] // final review: a saved choice not in the list (another case, or a connection since removed) showed "Choose a connection"
    public async Task A_saved_choice_shows_even_when_not_offered() {
        WithAnalyser(new { port = "/dev/tty.a", listensTo = "PC" });
        var cut = await RenderAsync("connections/pa");

        cut.WaitForAssertion(() => Assert.That(Field(cut, "Listens to").QuerySelectorAll("option[selected]").Select(o => o.GetAttribute("value")),
            Is.EqualTo(new[] { "pc" })), Wait);
    }

    [Test]
    public async Task A_saved_choice_of_a_removed_connection_says_so() {
        WithAnalyser(new { port = "/dev/tty.a", listensTo = "gone" });
        var cut = await RenderAsync("connections/pa");

        cut.WaitForAssertion(() => Assert.That(Field(cut, "Listens to").QuerySelectorAll("option[selected]").Select(o => o.TextContent.Trim()),
            Is.EqualTo(new[] { "gone (not on this layout)" })), Wait);
    }

    [Test]
    public async Task The_screen_says_the_problems() {
        WithAnalyser(new { listensTo = "pc" });
        var cut = await RenderAsync("connections/pa");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-settings-problem").Select(p => p.TextContent.Trim()),
            Is.EqualTo(new[] { "choose the port the analyser is on" })), Wait);
    }

    [Test]
    public async Task The_test_button_is_there() {
        WithAnalyser();
        var cut = await RenderAsync("connections/pa");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("button").Select(b => b.TextContent.Trim()), Does.Contain("Test these settings")), Wait);
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private ConnectionConfig Sent() {
        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;
        return JsonSerializer.Deserialize<ConnectionConfig>(edits.Last() switch {
            ConfigEdit.Add a    => a.Item.GetRawText(),
            ConfigEdit.Update u => u.Item.GetRawText(),
            var e               => throw new AssertionException(e.ToString())
        }, ApiJson.Options)!;
    }

    /// <summary>Waits for the kinds of system (and the ports) to be read, so the fields found are the ones that stay.</summary>
    private static void Settled(IRenderedComponent<ConnectionItem> cut, bool ports) => cut.WaitForAssertion(() => {
        Assert.That(Field(cut, "Kind of system").QuerySelectorAll("option").Length, Is.EqualTo(3));
        if (ports) Assert.That(Field(cut, "Port").QuerySelectorAll("option").Select(o => o.TextContent), Does.Contain("/dev/tty.a"));
    }, Wait);

    private static bool HasLabel(IRenderedComponent<ConnectionItem> cut, string label) => cut.FindAll("label").Any(e => e.TextContent.Trim() == label);

    private static IElement Field(IRenderedComponent<ConnectionItem> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}' in {cut.Markup}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static void Type(IRenderedComponent<ConnectionItem> cut, string label, string value) {
        var input = Field(cut, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    private static async Task SaveAsync(IRenderedComponent<ConnectionItem> cut) {
        var save = cut.FindAll("button").First(b => b.TextContent.Trim() == "Save");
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
