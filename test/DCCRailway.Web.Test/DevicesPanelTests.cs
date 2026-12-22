using System.Text.Json;
using Bunit;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Controller.NCE.Web;
using DCCRailway.Service.Api;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The NCE devices panel: "Find devices on the cab bus", for a saved connection and for the Add form.</summary>
[TestFixture]
public class DevicesPanelTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    private static readonly ConnectionConfig Pc = new() {
        Id = "pc", Plugin = "NCEPowerCab",
        Settings = JsonSerializer.SerializeToElement(new NceSettings { Port = "/dev/ttyUSB0" }, ApiJson.Options)
    };

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(FakeControl.SnapshotOf(connections: [Pc]));
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private static JsonElement Reply(params NceDevice[] devices) =>
        JsonSerializer.SerializeToElement(new NceCabBusReply("USB interface 7.3.3", devices), ApiJson.Options);

    private async Task<IRenderedComponent<NceDevicesPanel>> RenderAsync(bool saved, ConnectionConfig? item = null) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<NceDevicesPanel>(p => p.Add(c => c.Item, item ?? Pc).Add(c => c.SavedId, saved ? "pc" : null));
    }

    private static Task FindAsync(IRenderedComponent<NceDevicesPanel> cut) =>
        cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Find devices on the cab bus").Click());

    [Test]
    public async Task Finding_devices_lists_them() {
        _control.PluginReply = Reply(new NceDevice(2, NceDeviceKinds.CabWithDisplay, false, new NceCabLoco(1234, true, 40, true), null),
                                     new NceDevice(3, NceDeviceKinds.Computer, true, null, null));
        var cut = await RenderAsync(saved: true);

        await FindAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-devices tbody tr").Select(r => r.TextContent.Trim()).ToList(), Is.EqualTo(new[] {
            "2 cab with a display loco 1234, speed 40, forward", "3 computer interface, this computer"
        }).Using<string>((a, b) => string.Compare(Squash(a), Squash(b), StringComparison.Ordinal))), Wait);
        var call = _control.Calls.Single(c => c.Method == "PluginCallAsync");
        Assert.That((call.Args[0], call.Args[1], call.Args[2]), Is.EqualTo((HttpMethod.Get, "api/connections/pc/nce/cab-bus", (object?)null)));
    }

    [Test] // deferred minor of the plugins review: an unsaved change of id sent the scan to a connection that is not there (404)
    public async Task A_saved_connection_whose_id_is_being_changed_scans_through_its_saved_id() {
        _control.PluginReply = Reply();
        var cut = await RenderAsync(saved: true, Pc with { Id = "pc-new" });

        await FindAsync(cut);

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "PluginCallAsync"), Is.True), Wait);
        Assert.That(_control.Calls.Single(c => c.Method == "PluginCallAsync").Args[1], Is.EqualTo("api/connections/pc/nce/cab-bus"));
    }

    [Test]
    public async Task A_refusal_is_shown_as_said() {
        const string said = "this PowerCab's firmware (1.28) can't list its cab bus: version 1.65 or later can";
        _control.ServerError = new InvalidOperationException(said);
        var cut = await RenderAsync(saved: true);

        await FindAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert]").TextContent.Trim(), Is.EqualTo(said)), Wait);
    }

    [Test]
    public async Task An_unsaved_connection_scans_with_its_form() {
        _control.PluginReply = Reply();
        var cut = await RenderAsync(saved: false);

        await FindAsync(cut);

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "PluginCallAsync"), Is.True), Wait);
        var call = _control.Calls.Single(c => c.Method == "PluginCallAsync");
        Assert.That((call.Args[0], call.Args[1]), Is.EqualTo((HttpMethod.Post, "api/plugins/nce/cab-bus")));
        var body = (NceCabBusRequest)call.Args[2]!;
        Assert.That((body.Plugin, body.Settings.Port), Is.EqualTo(("NCEPowerCab", "/dev/ttyUSB0")));
    }

    [Test]
    public async Task Nothing_heard_says_so() {
        _control.PluginReply = Reply();
        var cut = await RenderAsync(saved: true);

        await FindAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Nothing has answered on the cab bus yet.")), Wait);
    }

    [Test] // Trevor, 2026-12-22: "can't remember the cab id" of the AIU
    public async Task Each_watched_aiu_says_what_was_found_at_its_cab() {
        var pc = Pc with { Settings = JsonSerializer.SerializeToElement(new NceSettings { Port = "/dev/ttyUSB0", Aiu = [new NceAiuPoll(6), new NceAiuPoll(4), new NceAiuPoll(2)] }, ApiJson.Options) };
        _control.PluginReply = Reply(new NceDevice(2, NceDeviceKinds.CabWithDisplay, false, null, null), new NceDevice(4, NceDeviceKinds.Aiu, false, null, [3, 5]));
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<NceDevicesPanel>(p => p.Add(c => c.Item, pc).Add(c => c.SavedId, "pc"));
        Assert.That(cut.FindAll(".dcc-aiu-found").Select(f => f.TextContent.Trim()), Is.EqualTo(new[] { "AIU 1, last found: Not looked for yet", "AIU 2, last found: Not looked for yet", "AIU 3, last found: Not looked for yet" }));

        await FindAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-aiu-found").Select(f => f.TextContent.Trim()), Is.EqualTo(new[] {
            "AIU 1, last found: nothing answered", "AIU 2, last found: inputs 3, 5 on", "AIU 3, last found: a cab with a display answers here, not an AIU"
        })), Wait);
    }

    [Test]
    public async Task An_aiu_found_but_not_watched_can_be_watched() {
        var pc = Pc with { Settings = JsonSerializer.SerializeToElement(new NceSettings { Port = "/dev/ttyUSB0", Aiu = [new NceAiuPoll(4)] }, ApiJson.Options) };
        _control.PluginReply = Reply(new NceDevice(4, NceDeviceKinds.Aiu, false, null, []), new NceDevice(9, NceDeviceKinds.Aiu, false, null, []));
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        ConnectionConfig? changed = null;
        var cut = _ctx.Render<NceDevicesPanel>(p => p.Add(c => c.Item, pc).Add(c => c.SavedId, "pc").Add(c => c.ItemChanged, (ConnectionConfig v) => changed = v));

        await FindAsync(cut);
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("button").Select(b => b.TextContent.Trim()).Where(t => t.StartsWith("Watch", StringComparison.Ordinal)),
            Is.EqualTo(new[] { "Watch the AIU at cab 9" })), Wait);
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Watch the AIU at cab 9").Click());

        Assert.That(NceSettings.Read(changed!).Aiu, Is.EqualTo(new[] { new NceAiuPoll(4), new NceAiuPoll(9) }));
    }

    private static string Squash(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
