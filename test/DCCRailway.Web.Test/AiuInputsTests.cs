using System.Text.Json;
using Bunit;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Controller.NCE.Web;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>
/// The AIU view (Trevor, 2026-12-23): each AIU watched on an NCE connection shows its 14 inputs, each with its sensor number,
/// the sensor set up on it and whether it is on, off or not read yet, live.
/// </summary>
[TestFixture]
public class AiuInputsTests {
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    private static ConnectionConfig Pc(params int[] cabs) => new() {
        Id = "pc", Plugin = "NCEPowerCab",
        Settings = JsonSerializer.SerializeToElement(new NceSettings { Port = "/dev/cu.usb", Aiu = cabs.Select(c => new NceAiuPoll(c)).ToList() }, ApiJson.Options)
    };

    private static RailwaySnapshot State(IReadOnlyList<SensorReading>? readings = null, IReadOnlyList<SensorConfig>? sensors = null) {
        var s = FakeControl.SnapshotOf(connections: [Pc(6)]);
        return s with { Config = s.Config with { Sensors = sensors ?? [] }, Readings = readings };
    }

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        if (_control is not null) await _control.DisposeAsync();
    }

    private async Task<IRenderedComponent<AiuInputs>> RenderAsync(RailwaySnapshot state, int cab = 6) {
        _control = new FakeControl(state);
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<AiuInputs>(p => p.Add(c => c.ConnectionId, "pc").Add(c => c.Cab, cab).AddCascadingValue(_session.State!));
    }

    [Test]
    public void Inputs_number_from_the_cab() {
        var inputs = AiuInputs.Inputs(State(), "pc", 6);
        Assert.Multiple(() => {
            Assert.That(inputs, Has.Count.EqualTo(14));
            Assert.That(inputs[0], Is.EqualTo(new AiuInput(1, 80, null, null)));
            Assert.That(inputs[13].Number, Is.EqualTo(93));
        });
    }

    [Test]
    public void An_input_names_the_sensor_set_up_on_it_by_number_or_by_cab_and_pin() {
        var inputs = AiuInputs.Inputs(State(sensors: [
            new SensorConfig("yard1", "pc", null, "6:3") { Name = "Yard 1" },
            new SensorConfig("main", "PC", 83, null),
            new SensorConfig("other", "elsewhere", 84, null)
        ]), "pc", 6);
        Assert.Multiple(() => {
            Assert.That(inputs[2].Sensor, Is.EqualTo("Yard 1"), "its name when it has one");
            Assert.That(inputs[3].Sensor, Is.EqualTo("main"), "else its id; the connection matched in any case");
            Assert.That(inputs[4].Sensor, Is.Null, "a sensor on another connection is not this input's");
        });
    }

    [Test]
    public void A_reading_on_another_connection_is_not_shown() {
        var inputs = AiuInputs.Inputs(State([new SensorReading("other", 80, true), new SensorReading("PC", 81, true)]), "pc", 6);
        Assert.Multiple(() => {
            Assert.That(inputs[0].Active, Is.Null);
            Assert.That(inputs[1].Active, Is.True);
        });
    }

    [Test]
    public async Task An_input_shows_on_off_or_not_known() {
        var cut = await RenderAsync(State([new SensorReading("pc", 80, true), new SensorReading("pc", 81, false)]));
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-aiu-strip-head").TextContent, Does.Contain("AIU · cab 6 · sensors 80–93"));
            var inputs = cut.FindAll(".dcc-aiu-input");
            Assert.That(inputs, Has.Count.EqualTo(14));
            Assert.That(inputs[0].ClassList, Does.Contain("dcc-aiu-input--on"));
            Assert.That(inputs[1].ClassList, Does.Contain("dcc-aiu-input--off"));
            Assert.That(inputs[2].ClassList, Does.Contain("dcc-aiu-input--unknown"));
            Assert.That(inputs[0].GetAttribute("aria-label"), Is.EqualTo("Input 1, sensor 80: on"));
            Assert.That(inputs[2].GetAttribute("aria-label"), Is.EqualTo("Input 3, sensor 82: not read yet"));
        });
    }

    [Test]
    public async Task The_strip_redraws_when_a_reading_changes() {
        var cut = await RenderAsync(State());
        _control.State = State([new SensorReading("pc", 85, true)]);
        await _control.RaiseAsync(new SensorChanged("pc", 85, true));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-aiu-input")[5].ClassList, Does.Contain("dcc-aiu-input--on")), TimeSpan.FromSeconds(5));
    }

    [Test]
    public async Task The_strip_redraws_when_the_connection_is_lost() {
        var cut = await RenderAsync(State([new SensorReading("pc", 80, true)]));
        _control.State = State([new SensorReading("pc", 80, null)]);
        await _control.RaiseAsync(new ConnectionStateChanged("pc", ConnectionState.Faulted, "unplugged"));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-aiu-input")[0].ClassList, Does.Contain("dcc-aiu-input--unknown")), TimeSpan.FromSeconds(5));
    }

    private async Task<IRenderedComponent<NceDevicesPanel>> PanelAsync(ConnectionConfig item, string? saved, RailwaySnapshot? state = null) {
        _control ??= new FakeControl(state ?? State());
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<NceDevicesPanel>(p => p.Add(c => c.Item, item).Add(c => c.SavedId, saved).AddCascadingValue(_session.State!));
    }

    /// <summary>
    /// In each AIU's row on the connection's page: its full strip (a wide screen) and its inputs as small lamps that open the
    /// strip in a popup (a phone: the CSS shows one or the other) (Trevor, 2026-12-23).
    /// </summary>
    [Test]
    public async Task Each_aiu_row_shows_its_inputs_as_lamps_beside_it() {
        var cut = await PanelAsync(Pc(6, 8), "pc", State([new SensorReading("pc", 80, true), new SensorReading("pc", 81, false)]));

        var rows = cut.FindAll(".dcc-poller.dcc-aiu-row");
        Assert.That(rows, Has.Count.EqualTo(2));
        var lamps = rows[0].QuerySelectorAll(".dcc-aiu-lamps .dcc-aiu-dot");
        Assert.Multiple(() => {
            Assert.That(lamps, Has.Length.EqualTo(14));
            Assert.That(lamps[0].ClassList, Does.Contain("dcc-aiu-dot--on"));
            Assert.That(lamps[1].ClassList, Does.Contain("dcc-aiu-dot--off"));
            Assert.That(lamps[2].ClassList, Does.Contain("dcc-aiu-dot--unknown"));
            Assert.That(rows[1].QuerySelectorAll(".dcc-aiu-lamps .dcc-aiu-dot"), Has.Length.EqualTo(14));
            Assert.That(rows[0].QuerySelector(".dcc-aiu-strip--inline .dcc-aiu-strip-head")!.TextContent, Does.Contain("AIU · cab 6 · sensors 80–93"),
                "on a wide screen the full strip sits in its AIU's row");
            Assert.That(rows[1].QuerySelector(".dcc-aiu-strip--inline .dcc-aiu-strip-head")!.TextContent, Does.Contain("cab 8"));
            Assert.That(rows[0].QuerySelector(".dcc-aiu-lamps")!.GetAttribute("aria-label"), Is.EqualTo("Inputs of the AIU at cab 6: 1 on. Show them"));
        });
    }

    [Test]
    public async Task The_inputs_button_opens_the_full_strip_in_a_popup_and_close_shuts_it() {
        var cut = await PanelAsync(Pc(6, 8), "pc");

        await cut.InvokeAsync(() => cut.FindAll(".dcc-poller.dcc-aiu-row")[1].QuerySelector(".dcc-aiu-lamps")!.Click());
        var dialog = cut.Find("[role=dialog]");
        Assert.That(dialog.GetAttribute("aria-label"), Is.EqualTo("AIU · cab 8 · sensors 112–125"));
        Assert.Multiple(() => {
            Assert.That(dialog.GetAttribute("aria-modal"), Is.EqualTo("true"));
            Assert.That(dialog.QuerySelector(".dcc-aiu-strip-head")!.TextContent, Does.Contain("AIU · cab 8 · sensors 112–125"));
            Assert.That(dialog.QuerySelectorAll(".dcc-aiu-input"), Has.Length.EqualTo(14));
        });

        await cut.InvokeAsync(() => cut.FindAll("[role=dialog] button").First(b => b.TextContent.Trim() == "Close").Click());
        Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
    }

    [Test]
    public async Task Escape_closes_the_popup() {
        var cut = await PanelAsync(Pc(6), "pc");
        await cut.InvokeAsync(() => cut.Find(".dcc-aiu-lamps").Click());

        await cut.InvokeAsync(() => cut.Find("[role=dialog]").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" }));

        Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
    }

    [Test]
    public async Task The_add_page_shows_no_lamps() {
        var cut = await PanelAsync(Pc(6), null);
        Assert.That(cut.FindAll(".dcc-aiu-lamps"), Is.Empty, "nothing is running to read");
    }
}
