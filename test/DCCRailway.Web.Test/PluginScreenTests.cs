using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.DccEx.Api;
using DCCRailway.Controller.DccEx.Web;
using DCCRailway.Controller.Digitrax.Api;
using DCCRailway.Controller.Digitrax.Web;
using DCCRailway.Controller.Esu.Web;
using DCCRailway.Controller.Lenz.Api;
using DCCRailway.Controller.Lenz.Web;
using DCCRailway.Controller.Marklin.Api;
using DCCRailway.Controller.Marklin.Web;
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

/// <summary>The screens of DCC-EX, LocoNet, XpressNet, ECoS and the Central Station: their links, and what each saves.</summary>
[TestFixture]
public class PluginScreenTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _ctx.Services.AddSingleton(new ConnectionScreens().Add(DccExScreens.Screen).Add(DigitraxScreens.Screen).Add(LenzScreens.Screen)
            .Add(EsuScreens.Screen).Add(MarklinScreens.Screen));
        _control = new FakeControl(FakeControl.SnapshotOf(connections: [
            new ConnectionConfig { Id = "ex", Plugin = "DCCEX" },
            new ConnectionConfig { Id = "ln", Plugin = "DigitraxLocoNet" },
            new ConnectionConfig { Id = "xn", Plugin = "LenzXpressNet" },
            new ConnectionConfig { Id = "ecos", Plugin = "EsuECoS" },
            new ConnectionConfig { Id = "cs", Plugin = "MarklinCS" }
        ])) { Ports = ["/dev/tty.a", "/dev/ttyUSB0"] };
        _control.PluginList = [
            .. _control.PluginList,
            new PluginDescription("DCCEX", ["DCC-EX"], [], ["power"], false),
            new PluginDescription("DigitraxLocoNet", ["LocoNet", "Digitrax"], [], ["power"], false),
            new PluginDescription("LenzXpressNet", ["XpressNet", "Lenz"], [], ["power"], false),
            new PluginDescription("EsuECoS", ["ECoS", "ESU"], [], ["power"], false),
            new PluginDescription("MarklinCS", ["CS2", "CS3", "Marklin"], [], ["power"], false)
        ];
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task A_dcc_ex_on_usb_saves_its_port_at_115200() {
        var cut = await RenderAsync("connections/ex");
        Ports(cut);
        Field(cut, "Port").Change("/dev/tty.a");
        await SaveAsync(cut);
        var settings = DccExSettings.Read(Sent());
        Assert.That((settings.Link, settings.Port, settings.Baud), Is.EqualTo((LinkSettings.Serial, "/dev/tty.a", 115200)));
    }

    [Test]
    public async Task On_the_network_a_dcc_ex_asks_for_its_address_not_its_port() {
        var cut = await RenderAsync("connections/ex");
        Ports(cut);
        Field(cut, "Connected by").Change(LinkSettings.Network);
        cut.WaitForAssertion(() => Assert.That(HasLabel(cut, "Network address"), Is.True), Wait);
        Assert.Multiple(() => {
            Assert.That(HasLabel(cut, "Port"), Is.False);
            Assert.That(Field(cut, "Network port").GetAttribute("value"), Is.EqualTo("2560"));
        });
        Field(cut, "Network address").Change(" 192.168.1.60 ");
        await SaveAsync(cut);
        var settings = DccExSettings.Read(Sent());
        Assert.That((settings.Link, settings.Host, settings.NetworkPort), Is.EqualTo((LinkSettings.Network, "192.168.1.60", 2560)));
    }

    [Test]
    public async Task LocoNet_starts_at_57600_and_its_lbserver_at_port_1234() {
        var cut = await RenderAsync("connections/ln");
        Ports(cut);
        Assert.That(Field(cut, "Speed (baud)").GetAttribute("value"), Is.EqualTo("57600"));
        Field(cut, "Connected by").Change(LinkSettings.Network);
        cut.WaitForAssertion(() => Assert.That(Field(cut, "Network port").GetAttribute("value"), Is.EqualTo("1234")), Wait);
        Field(cut, "Network address").Change("jmri.local");
        await SaveAsync(cut);
        Assert.That(DigitraxSettings.Read(Sent()).Host, Is.EqualTo("jmri.local"));
    }

    [Test]
    public async Task Choosing_an_li101f_brings_its_19200_baud() {
        var cut = await RenderAsync("connections/xn");
        Ports(cut);
        Field(cut, "Interface").Change(LenzSettings.Li101);
        cut.WaitForAssertion(() => Assert.That(Field(cut, "Speed (baud)").GetAttribute("value"), Is.EqualTo("19200")), Wait);
        Field(cut, "Port").Change("/dev/ttyUSB0");
        await SaveAsync(cut);
        var settings = LenzSettings.Read(Sent());
        Assert.That((settings.Interface, settings.Baud, settings.HasHeader), Is.EqualTo((LenzSettings.Li101, 19200, false)));
    }

    [Test]
    public async Task An_ecos_is_only_on_the_network() {
        var cut = await RenderAsync("connections/ecos");
        cut.WaitForAssertion(() => Assert.That(HasLabel(cut, "Network address"), Is.True), Wait);
        Assert.Multiple(() => {
            Assert.That(HasLabel(cut, "Connected by"), Is.False);
            Assert.That(HasLabel(cut, "Port"), Is.False);
            Assert.That(Field(cut, "Network port").GetAttribute("value"), Is.EqualTo("15471"));
        });
    }

    [Test]
    public async Task A_central_station_saves_its_accessory_protocol() {
        var cut = await RenderAsync("connections/cs");
        cut.WaitForAssertion(() => Assert.That(HasLabel(cut, "Turnouts and lights"), Is.True), Wait);
        Field(cut, "Network address").Change("10.0.0.9");
        Field(cut, "Turnouts and lights").Change(MarklinSettings.Motorola);
        await SaveAsync(cut);
        var settings = MarklinSettings.Read(Sent());
        Assert.That((settings.Host, settings.NetworkPort, settings.Accessories), Is.EqualTo(("10.0.0.9", 15731, MarklinSettings.Motorola)));
    }

    // ---- helpers (as ConnectionScreenTests)

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private ConnectionConfig Sent() {
        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;
        return JsonSerializer.Deserialize<ConnectionConfig>(edits.Last() switch {
            ConfigEdit.Add a    => a.Item.GetRawText(),
            ConfigEdit.Update u => u.Item.GetRawText(),
            var e               => throw new AssertionException(e.ToString())
        }, ApiJson.Options)!;
    }

    private static void Ports(IRenderedComponent<ConnectionItem> cut) => cut.WaitForAssertion(() =>
        Assert.That(Field(cut, "Port").QuerySelectorAll("option").Select(o => o.TextContent), Does.Contain("/dev/tty.a")), Wait);

    private static bool HasLabel(IRenderedComponent<ConnectionItem> cut, string label) => cut.FindAll("label").Any(e => e.TextContent.Trim() == label);

    private static IElement Field(IRenderedComponent<ConnectionItem> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}' in {cut.Markup}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static async Task SaveAsync(IRenderedComponent<ConnectionItem> cut) {
        var save = cut.FindAll("button").First(b => b.TextContent.Trim() == "Save");
        Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        await cut.InvokeAsync(() => save.Click());
    }

    private async Task<IRenderedComponent<ConnectionItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var id = Uri.UnescapeDataString(address.Split('/')[1]);
        return _ctx.Render<ConnectionItem>(p => {
            p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
    }
}
