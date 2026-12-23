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

    // ---- the prototype's page (R4a, §8)

    private static IReadOnlyList<(string, string)> Facts(IElement card) {
        var dts = card.QuerySelectorAll("dl.dcc-facts dt").Select(d => d.TextContent.Trim()).ToList();
        var dds = card.QuerySelectorAll("dl.dcc-facts dd").Select(d => d.TextContent.Trim()).ToList();
        return dts.Zip(dds).ToList();
    }

    [Test]
    public async Task The_title_counts_linked_and_not_linked() {
        var s = ConnectionFormTests.Layout();
        _control.State = s with { Connections = s.Connections.Select(c => c.Id == "cab" ? c with { State = ConnectionState.Faulted } : c).ToList() };
        var cut = await RenderAsync();
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-ptitle .dcc-pill--good").TextContent.Trim(), Is.EqualTo("● 1 linked"));
            Assert.That(cut.Find(".dcc-ptitle .dcc-pill--bad").TextContent.Trim(), Is.EqualTo("● 1 not linked"));
            Assert.That(cut.FindAll(".dcc-ptitle a.dcc-b").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "Look for hardware on this computer", "+ Add a connection" }));
        });
    }

    [Test] // final review of R4a: with the link lost every connection read as not linked, in red
    public async Task With_the_link_lost_the_title_has_no_linked_counts() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll(".dcc-ptitle .dcc-pill"), Is.Not.Empty);

        await _control.RaiseAsync(new ConnectionStateChanged(DCCRailway.Client.RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => {
            Assert.That(cut.FindAll(".dcc-ptitle .dcc-pill"), Is.Empty, "not known: no count, never red");
            Assert.That(cut.FindAll(".dcc-conn-card .dcc-lampdot--off"), Is.Empty, "and no red lamp");
        }, Wait);
    }

    [Test]
    public async Task Filter_tabs_count_each_kind() {
        _control.PluginList = [.. _control.PluginList, new PluginDescription("NCEPacketAnalyser", ["PacketAnalyser"], ["Serial"], [], false, ListenOnly: true)];
        var s = ConnectionFormTests.Layout();
        _control.State = s with { Config = s.Config with { Connections = [.. s.Config.Connections, new ConnectionConfig { Id = "ears", Plugin = "NCEPacketAnalyser" }] } };
        var cut = await RenderAsync();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-list-tabs a").Select(a => a.TextContent.Trim()),
            Is.EqualTo(new[] { "All, 3", "Command stations, 2", "Feedback, 0", "Listeners, 1" })), Wait);
        cut.FindAll(".dcc-list-tabs a").Single(a => a.TextContent.StartsWith("Listeners")).Click();
        Assert.That(cut.FindAll(".dcc-conn-card .dcc-conn-name").Select(n => n.TextContent.Trim()), Is.EqualTo(new[] { "ears" }));
    }

    [Test]
    public async Task Every_card_has_the_same_four_facts() {
        var cut = await RenderAsync();
        Assert.Multiple(() => {
            Assert.That(Facts(Card(cut, "sim")), Is.EqualTo(new[] { ("System", "Simulator"), ("Port", "—"), ("Version", "—"), ("AIUs", "—") }));
            Assert.That(Card(cut, "sim").QuerySelectorAll("dd.is-none"), Has.Length.EqualTo(3));
            Assert.That(Facts(Card(cut, "cab")).Select(f => f.Item1), Is.EqualTo(new[] { "System", "Port", "Version", "AIUs" }));
            Assert.That(Facts(Card(cut, "cab"))[1], Is.EqualTo(("Port", "/dev/tty.a")));
        });
    }

    [Test]
    public async Task A_card_has_link_and_power_lamps() {
        var cut = await RenderAsync();
        var lamps = Card(cut, "sim").QuerySelectorAll(".dcc-ihead .dcc-lamp .dcc-lamp-text");
        Assert.That(lamps.Select(l => l.TextContent.Trim()), Is.EqualTo(new[] { "Link", "Power" }));
    }

    [Test]
    public async Task The_add_card_is_always_last_with_a_button_per_kind() {
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => {
            var last = cut.FindAll(".dcc-grid3 > *").Last();
            Assert.That(last.ClassList, Does.Contain("dcc-item--add"));
            Assert.That(last.QuerySelectorAll("a.dcc-b").Select(a => (a.TextContent.Trim(), a.GetAttribute("href"))), Is.EqualTo(new[] {
                ("NCE Power Cab", "add/connections?plugin=NCEPowerCab&return=%2Fconnections"), ("Simulator", "add/connections?plugin=Simulator&return=%2Fconnections")
            }));
        }, Wait);
    }

    [Test]
    public async Task Open_and_test_are_small_buttons_on_the_cards_bottom_line() {
        var cut = await RenderAsync();

        var buttons = Card(cut, "cab").QuerySelectorAll(".dcc-conn-buttons a, .dcc-conn-buttons button").Select(b => (b.TextContent.Trim(), b.ClassList.Contains("dcc-b--sm"))).ToList();
        Assert.That(buttons, Is.EqualTo(new[] { ("Open", true), ("Test", true) }));
    }

    [Test]
    public async Task The_log_comes_first_with_phones_and_tablets_beside_it() {
        var cut = await RenderAsync();

        var headings = cut.FindAll("h2").Select(h => h.TextContent.Trim()).ToList();
        Assert.That(headings, Is.EqualTo(new[] { "What is happening on the rails", "Connected throttles", "Connect a phone" }), "the log, then phones and tablets on the right");
    }

    [Test]
    public async Task Each_connection_has_a_card_with_its_system_port_and_an_open_link() {
        var cut = await RenderAsync();

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Connections"));
        var cab = Card(cut, "cab");
        Assert.That(Facts(cab).Take(2), Is.EqualTo(new[] { ("System", "NCE Power Cab, USB"), ("Port", "/dev/tty.a") }));
        Assert.That(cab.QuerySelector(".dcc-conn-buttons a")!.GetAttribute("href"), Is.EqualTo("connections/cab?return=%2Fconnections"));
        Assert.That(cab.QuerySelectorAll(".dcc-lamp"), Has.Length.EqualTo(2), "its live link and power");
    }

    [Test]
    public async Task A_card_reads_the_adapter_and_port_from_a_connections_settings() {
        _control.State = FakeControl.SnapshotOf(connections: [new ConnectionConfig {
            Id = "pc", Plugin = "NCEPowerCab",
            Settings = JsonSerializer.SerializeToElement(new { adapter = "NCESerial", port = "/dev/tty.b", baud = 9600 }, ApiJson.Options)
        }]);
        var cut = await RenderAsync();

        Assert.That(Facts(Card(cut, "pc")).Take(2), Is.EqualTo(new[] { ("System", "NCE Power Cab, serial"), ("Port", "/dev/tty.b") }));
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

        Assert.That(Facts(Card(cut, "cab"))[2], Is.EqualTo(("Version", "USB interface 7.3.4: a Power Cab 1.65 or later")));
        Assert.That(Facts(Card(cut, "sim"))[2], Is.EqualTo(("Version", "—")), "none read");
        Assert.That(_control.Calls.Any(c => c.Method == "TestConnectionAsync"), Is.False);
    }

    [Test]
    public async Task The_version_shows_when_it_is_read_and_goes_when_the_connection_is_lost() {
        var cut = await RenderAsync();
        var s = _control.State;

        _control.State = s with { Connections = s.Connections.Select(c => c.Id == "cab" ? c with { Version = "serial, version 6.2.1" } : c).ToList() };
        await _control.RaiseAsync(new ConnectionVersionRead("cab", "serial, version 6.2.1"));
        cut.WaitForState(() => Facts(Card(cut, "cab"))[2].Item2 == "serial, version 6.2.1", Wait);

        _control.State = s with { Connections = s.Connections.Select(c => c.Id == "cab" ? c with { State = ConnectionState.Faulted, Reason = "unplugged" } : c).ToList() };
        await _control.RaiseAsync(new ConnectionStateChanged("cab", ConnectionState.Faulted, "unplugged"));
        cut.WaitForState(() => Facts(Card(cut, "cab"))[2].Item2 == "—", Wait);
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

        Assert.That(cut.FindAll(".dcc-ptitle a").Single(a => a.TextContent.Trim() == "+ Add a connection").GetAttribute("href"),
            Is.EqualTo("add/connections?return=%2Fconnections"));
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
        cut.FindAll(".dcc-conn-card").FirstOrDefault(c => c.QuerySelector(".dcc-conn-name")?.TextContent.Trim() == id)
        ?? throw new AssertionException($"no card for {id} in {cut.Markup}");

    private static IElement Button(IRenderedComponent<Connections> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}'");

    private static IElement ButtonIn(IElement scope, string text) =>
        scope.QuerySelectorAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {scope.OuterHtml}");

    /// <summary>The AIUs' inputs are shown on the connection's page, beside each AIU, not on the cards (Trevor, 2026-12-23).</summary>
    [Test]
    public async Task An_nce_card_does_not_show_its_aius_inputs() {
        _ctx.Services.AddSingleton(new DCCRailway.Web.Plugins.ConnectionScreens().Add(DCCRailway.Controller.NCE.Web.NceScreens.Screen));
        var pc = new ConnectionConfig {
            Id = "pc", Plugin = "NCEPowerCab",
            Settings = JsonSerializer.SerializeToElement(new DCCRailway.Controller.NCE.Api.NceSettings { Port = "/dev/cu.usb", Aiu = [new(6)] }, ApiJson.Options)
        };
        _control.State = FakeControl.SnapshotOf(connections: [pc]) with { Readings = [new SensorReading("pc", 80, true)] };

        var cut = await RenderAsync();

        cut.WaitForAssertion(() => Assert.That(Card(cut, "pc").QuerySelectorAll(".dcc-aiu-strip, .dcc-aiu-lamps"), Is.Empty));
    }

    private async Task<IRenderedComponent<Connections>> RenderAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("connections");
        return _ctx.Render<Connections>(p => p.AddCascadingValue(_session!.State!));
    }
}
