using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The Connections page: a card per connection, adding one or a practice one, and testing a saved one.</summary>
[TestFixture]
public class ConnectionsPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(ConnectionFormTests.Layout());
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task Edit_on_a_connection_is_a_quiet_button() {
        var cut = await RenderAsync();

        var edits = cut.FindAll("a").Where(a => a.TextContent.Trim() == "Edit").ToList();
        Assert.That(edits, Is.Not.Empty);
        Assert.That(edits.Select(a => a.ClassList.Contains("dcc-button--quiet")), Is.All.True);
    }

    [Test]
    public async Task Connected_throttles_and_connect_a_phone_come_before_the_log() {
        var cut = await RenderAsync();

        var headings = cut.FindAll("h2").Select(h => h.TextContent.Trim()).ToList();
        Assert.That(headings, Is.EqualTo(new[] { "Connected throttles", "Connect a phone", "Log" }));
    }

    [Test]
    public async Task Each_connection_has_a_card_with_its_plugin_adapter_and_port_and_an_edit_link() {
        var cut = await RenderAsync();

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Connections"));
        var cab = Card(cut, "cab");
        Assert.That(cab.TextContent, Does.Contain("NCE Power Cab, USB on /dev/tty.a"));
        Assert.That(cab.QuerySelector("a.dcc-button")!.GetAttribute("href"), Is.EqualTo("connections/cab?return=%2Fconnections"));
        Assert.That(cab.QuerySelectorAll(".dcc-chip"), Has.Length.EqualTo(1), "its live state");
    }

    [Test]
    public async Task A_card_reads_the_adapter_and_port_from_a_connections_settings() {
        _control.State = FakeControl.SnapshotOf(connections: [new ConnectionConfig {
            Id = "pc", Plugin = "NCEPowerCab",
            Settings = JsonSerializer.SerializeToElement(new { adapter = "NCESerial", port = "/dev/tty.b", baud = 9600 }, ApiJson.Options)
        }]);
        var cut = await RenderAsync();

        Assert.That(Card(cut, "pc").TextContent, Does.Contain("NCE Power Cab, serial on /dev/tty.b"));
    }

    [Test]
    public async Task The_card_shows_the_state_in_words_and_the_reason() {
        var s = ConnectionFormTests.Layout();
        _control.State = s with { Connections = s.Connections.Select(c => c.Id == "cab" ? c with { State = ConnectionState.Faulted, Reason = "port busy" } : c).ToList() };

        var cut = await RenderAsync();

        Assert.That(Card(cut, "cab").TextContent, Does.Contain("Faulted").IgnoreCase.And.Contain("port busy"));
        Assert.That(Card(cut, "sim").QuerySelector(".dcc-connection-reason"), Is.Null, "a connected one has no reason");
    }

    [Test]
    public async Task A_connected_card_shows_its_command_stations_version_without_a_test() {
        var s = ConnectionFormTests.Layout();
        _control.State = s with { Connections = s.Connections.Select(c => c.Id == "cab" ? c with { Version = "USB interface 7.3.4: a Power Cab 1.65 or later" } : c).ToList() };

        var cut = await RenderAsync();

        Assert.That(Card(cut, "cab").QuerySelector(".dcc-connection-version")?.TextContent.Trim(),
            Is.EqualTo("Command station: USB interface 7.3.4: a Power Cab 1.65 or later"));
        Assert.That(Card(cut, "sim").QuerySelector(".dcc-connection-version"), Is.Null, "none read");
        Assert.That(_control.Calls.Any(c => c.Method == "TestConnectionAsync"), Is.False);
    }

    [Test]
    public async Task The_version_shows_when_it_is_read_and_goes_when_the_connection_is_lost() {
        var cut = await RenderAsync();
        var s = _control.State;

        _control.State = s with { Connections = s.Connections.Select(c => c.Id == "cab" ? c with { Version = "serial, version 6.2.1" } : c).ToList() };
        await _control.RaiseAsync(new ConnectionVersionRead("cab", "serial, version 6.2.1"));
        cut.WaitForState(() => Card(cut, "cab").QuerySelector(".dcc-connection-version") is not null, Wait);
        Assert.That(Card(cut, "cab").QuerySelector(".dcc-connection-version")!.TextContent.Trim(), Is.EqualTo("Command station: serial, version 6.2.1"));

        _control.State = s with { Connections = s.Connections.Select(c => c.Id == "cab" ? c with { State = ConnectionState.Faulted, Reason = "unplugged" } : c).ToList() };
        await _control.RaiseAsync(new ConnectionStateChanged("cab", ConnectionState.Faulted, "unplugged"));
        cut.WaitForState(() => Card(cut, "cab").QuerySelector(".dcc-connection-version") is null, Wait);
    }

    [Test]
    public async Task A_listen_only_connection_says_so() {
        _control.State = FakeControl.SnapshotOf(connections: [
            new ConnectionConfig { Id = "nce", Plugin = "NCEPowerCab" },
            new ConnectionConfig { Id = "pa", Plugin = "PacketAnalyser", Settings = JsonSerializer.SerializeToElement(new { port = "/dev/tty.p", listensTo = "nce" }, ApiJson.Options) }
        ]);
        _control.PluginList = [.. _control.PluginList, new PluginDescription("NCEPacketAnalyser", ["PacketAnalyser"], ["Serial"], [], false, ListenOnly: true)];

        var cut = await RenderAsync();

        cut.WaitForAssertion(() => Assert.That(Card(cut, "pa").QuerySelector(".dcc-connection-listens")?.TextContent.Trim(),
            Is.EqualTo("Listen only: hears nce, sends nothing")), Wait);
        Assert.That(Card(cut, "nce").QuerySelector(".dcc-connection-listens"), Is.Null);
    }

    [Test]
    public async Task A_simulator_card_says_it_moves_nothing_real_and_offers_drop_the_link() {
        var cut = await RenderAsync();

        Assert.That(Card(cut, "sim").TextContent, Does.Contain("A practice railway: nothing real moves"));
        Assert.That(Card(cut, "sim").QuerySelector(".dcc-chip-title"), Is.Null, "the card's heading already names it");
        Assert.That(Card(cut, "cab").TextContent, Does.Not.Contain("Practice"));
        Assert.That(Card(cut, "cab").QuerySelectorAll("button").Select(b => b.TextContent.Trim()), Does.Not.Contain("Drop the link for practice"));

        await cut.InvokeAsync(() => ButtonIn(Card(cut, "sim"), "Drop the link for practice").Click());

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "InjectFaultAsync" && (string?)c.Args[0] == "sim"), Is.True), Wait);
    }

    [Test]
    public async Task Test_on_a_card_tests_the_saved_connection_and_says_so_in_words() {
        var cut = await RenderAsync();

        await cut.InvokeAsync(() => ButtonIn(Card(cut, "cab"), "Test").Click());

        cut.WaitForAssertion(() => Assert.That(Card(cut, "cab").TextContent, Does.Contain("Works").And.Contain("Connected in 5 ms")), Wait);
        Assert.That(((ConnectionConfig)_control.Calls.Single(c => c.Method == "TestConnectionAsync").Args[0]!).Id, Is.EqualTo("cab"));
    }

    [Test]
    public async Task Add_a_practice_connection_takes_the_first_free_practice_id() {
        _control.State = FakeControl.SnapshotOf(connections: [new ConnectionConfig { Id = "practice", Plugin = "Simulator" }]);
        var cut = await RenderAsync();

        await cut.InvokeAsync(() => Button(cut, "Add a practice connection").Click());

        var add = (ConfigEdit.Add)((IReadOnlyList<ConfigEdit>)_control.Calls.Single(c => c.Method == "EditAsync").Args[0]!).Single();
        Assert.That(add.Kind, Is.EqualTo(ConfigKind.Connections));
        var sent = JsonSerializer.Deserialize<ConnectionConfig>(add.Item.GetRawText(), ApiJson.Options)!;
        Assert.That((sent.Id, sent.Plugin), Is.EqualTo(("practice-2", "Simulator")));
    }

    [Test]
    public async Task Add_a_practice_connection_is_disabled_while_the_add_is_out() {
        var release = new TaskCompletionSource();
        _control.OnCall = m => m == "EditAsync" ? release.Task : Task.CompletedTask;
        var cut = await RenderAsync();

        _ = cut.InvokeAsync(() => Button(cut, "Add a practice connection").Click());

        cut.WaitForAssertion(() => Assert.That(Button(cut, "Add a practice connection").HasAttribute("disabled"), Is.True), Wait);
        release.SetResult();
        cut.WaitForAssertion(() => Assert.That(Button(cut, "Add a practice connection").HasAttribute("disabled"), Is.False), Wait);
    }

    [Test]
    public async Task Add_a_connection_carries_the_page_back() {
        var cut = await RenderAsync();

        Assert.That(cut.FindAll("a.dcc-button").Single(a => a.TextContent.Trim() == "Add a connection").GetAttribute("href"),
            Is.EqualTo("add/connections?return=%2Fconnections"));
        Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Does.Contain("Log"));
    }

    [Test]
    public async Task With_no_connection_it_says_how_to_start() {
        _control.State = FakeControl.SnapshotOf();

        var cut = await RenderAsync();

        Assert.That(cut.Markup, Does.Contain("No connections yet."));
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private static IElement Card(IRenderedComponent<Connections> cut, string id) =>
        cut.FindAll(".dcc-connection-card").FirstOrDefault(c => c.QuerySelector(".dcc-connection-id")?.TextContent.Trim() == id)
        ?? throw new AssertionException($"no card for {id} in {cut.Markup}");

    private static IElement Button(IRenderedComponent<Connections> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}'");

    private static IElement ButtonIn(IElement scope, string text) =>
        scope.QuerySelectorAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {scope.OuterHtml}");

    /// <summary>Under an NCE connection's card, each AIU it watches, small (Trevor: "the AIUs should be a list underneath the command station").</summary>
    [Test]
    public async Task An_nce_card_shows_its_aius_inputs_small() {
        _ctx.Services.AddSingleton(new DCCRailway.Web.Plugins.ConnectionScreens().Add(DCCRailway.Controller.NCE.Web.NceScreens.Screen));
        var pc = new ConnectionConfig {
            Id = "pc", Plugin = "NCEPowerCab",
            Settings = JsonSerializer.SerializeToElement(new DCCRailway.Controller.NCE.Api.NceSettings { Port = "/dev/cu.usb", Aiu = [new(6), new(8)] }, ApiJson.Options)
        };
        _control.State = FakeControl.SnapshotOf(connections: [pc]) with { Readings = [new SensorReading("pc", 80, true)] };

        var cut = await RenderAsync();

        cut.WaitForAssertion(() => {
            var strips = Card(cut, "pc").QuerySelectorAll(".dcc-aiu-strip--compact");
            Assert.That(strips, Has.Length.EqualTo(2));
            Assert.That(strips[0].QuerySelector(".dcc-aiu-input")!.ClassList, Does.Contain("dcc-aiu-input--on"));
        });
    }

    private async Task<IRenderedComponent<Connections>> RenderAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("connections");
        return _ctx.Render<Connections>(p => p.AddCascadingValue(_session!.State!));
    }
}
