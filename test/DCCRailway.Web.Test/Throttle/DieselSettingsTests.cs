using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Throttle;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Radzen;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>R7c: the diesel cab's ⚙ set-up (prototype §1d): what each control sends, the notches and the momentum, for this loco or every diesel.</summary>
[TestFixture]
public class DieselSettingsTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static readonly LocoConfig L1 = new("l1", 3, null) {
        Name = "GP9", RoadNumber = "4204",
        Functions = [new LocoFunction(0, "Headlight"), new LocoFunction(1, "Bell"), new LocoFunction(2, "Horn", true),
                     new LocoFunction(3, "Comp"), new LocoFunction(4, "Dynamic brake"), new LocoFunction(6, "Dim")]
    };

    private static readonly LocoConfig L2 = new("l2", 4, null) { Functions = [new LocoFunction(0, "Headlight")] };

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private FakeDeviceStore _store = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _store = new FakeDeviceStore();
        _ctx.Services.AddSingleton(new ThrottlePrefs(_store));
        _ctx.Services.AddSingleton(new DieselSetups(_store));
        _ctx.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ctx.Services.AddSingleton<ILogger<ThrottleDriver>>(NullLogger<ThrottleDriver>.Instance);
        _control = new FakeControl(FakeControl.SnapshotOf(locos: [L1, L2], defaultThrottleConnection: "sim")) { EchoThrottleCommands = true };
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _ctx.DisposeAsync();
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    private async Task<IRenderedComponent<ThrottlePanel>> CabAsync() {
        await _store.SetAsync("dcc.throttle.phone.loco", "l1");
        await _store.SetAsync("dcc.throttle.phone.look", "diesel");
        var cut = _ctx.Render<ThrottlePanel>(p => p.Add(c => c.Slot, "phone").AddCascadingValue(_session.State!));
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-dcab button.dcc-handle-stop:not([disabled])"), Is.Not.Empty), Wait);
        return cut;
    }

    private List<(string Method, object?[] Args)> CallsTo(string method) => _control.Calls.Where(c => c.Method == method).ToList();

    private static IElement Stop(IRenderedComponent<ThrottlePanel> cut, string handle, string value) =>
        cut.Find($"[role=radiogroup][aria-label='{handle}'] button.dcc-handle-stop[data-value='{value}']");

    private static void Choose(IRenderedComponent<ThrottlePanel> cut, string handle, string value) => Act(() => Stop(cut, handle, value).Click());

    private object?[] LastDrive() => CallsTo(nameof(FakeControl.ThrottleDriveAsync)).Last().Args;

    private async Task<IRenderedComponent<ThrottlePanel>> SetupAsync() {
        var cut = await CabAsync();
        Act(() => cut.Find("button.dcc-throttle-setup").Click());
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle-settings:not([hidden]) .dcc-dset"), Has.Count.EqualTo(1)), Wait);
        return cut;
    }

    // The loco's reports render from other threads, so a found field can be redrawn before the change lands: try until it shows.
    private static void Pick(IRenderedComponent<ThrottlePanel> cut, string label, string value) {
        AngleSharp.Dom.IElement Field() => cut.FindAll(".dcc-dset label").Single(l => l.QuerySelector(".dcc-dset-name")!.TextContent.Trim() == label).QuerySelector("select, input")!;
        cut.Eventually(() => {
            try {
                Act(() => Field().Change(value));
            } catch (Bunit.Rendering.UnknownEventHandlerIdException) {
                // redrawn under us: again
            }
            Assert.That(Field().GetAttribute("value"), Is.EqualTo(value));
        }, Wait);
    }

    private DieselSetups Setups => _ctx.Services.GetRequiredService<DieselSetups>();

    [Test]
    public async Task The_setup_lists_the_prototypes_rows() {
        var cut = await SetupAsync();
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-dset .dcc-dset-name").Select(n => n.TextContent.Trim()), Is.EqualTo(new[] {
                "Horn handle", "Bell button", "Aux button", "Front lights", "dim", "ditch", "Rear lights", "dim", "ditch",
                "Left button 1", "Left button 2", "Left button 3", "Right button 1", "Right button 2", "Right button 3",
                "Notches", "top speed step", "Momentum" }));
            Assert.That(cut.FindAll(".dcc-dset select.dcc-dset-momentum option").Select(o => o.TextContent.Trim()),
                Is.EqualTo(new[] { "None", "Light", "Medium", "Heavy freight", "Unit train" }));
            Assert.That(cut.FindAll(".dcc-dset select").First().QuerySelectorAll("option").Select(o => o.TextContent.Trim()),
                Is.EqualTo(new[] { "Not set", "F0 Headlight", "F1 Bell", "F2 Horn", "F3 Comp", "F4 Dynamic brake", "F6 Dim" }));
            Assert.That(cut.FindAll(".dcc-dset button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Save", "Cancel", "Use for every diesel" }));
        });
    }

    [Test]
    public async Task Save_keeps_it_for_this_loco_and_the_cab_follows() {
        var cut = await SetupAsync();
        Pick(cut, "Horn handle", "1");
        Act(() => cut.Find("button.dcc-dset-save").Click());
        cut.Eventually(() => Assert.That(_store.Values.GetValueOrDefault("diesel:l1"), Does.Contain("\"horn\":1")), Wait);
        Assert.That((await Setups.ForAsync(L1, DCCRailway.Service.Config.ThrottleLooks.BuiltIn[1])).Horn, Is.EqualTo(1));
        Act(() => cut.Find("button.dcc-dcab-horn").TriggerEvent("onpointerdown", new PointerEventArgs()));
        cut.Eventually(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)).Last().Args[2..], Is.EqualTo(new object?[] { 1, true })), Wait);
    }

    [Test]
    public async Task Use_for_every_diesel_keeps_it_for_all() {
        var cut = await SetupAsync();
        Pick(cut, "Notches", "5");
        Act(() => cut.Find("button.dcc-dset-every").Click());

        cut.Eventually(() => Assert.That(_store.Values.GetValueOrDefault("diesel:*"), Does.Contain("\"notches\":5")), Wait);
        Assert.That((await Setups.ForAsync(L2, DCCRailway.Service.Config.ThrottleLooks.BuiltIn[1])).Notches, Is.EqualTo(5));
        cut.Eventually(() => Assert.That(cut.FindAll("[aria-label=Throttle] .dcc-handle-stop").Select(b => b.TextContent.Trim()),
            Is.EqualTo(new[] { "5", "4", "3", "2", "1", "IDLE" })), Wait);
    }

    [Test]
    public async Task Cancel_puts_the_form_back() {
        var cut = await SetupAsync();
        Pick(cut, "Horn handle", "");
        Act(() => cut.Find("button.dcc-dset-cancel").Click());
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-dset select").First().QuerySelector("option[selected]")?.GetAttribute("value")
                                         ?? cut.FindAll(".dcc-dset select").First().GetAttribute("value"), Is.EqualTo("2")), Wait);
        Assert.That(_store.Values.Keys.Where(k => k.StartsWith("diesel:")), Is.Empty, "nothing kept");
    }

    [Test]
    public async Task Numbers_out_of_range_are_not_saved() {
        var cut = await SetupAsync();
        Pick(cut, "Notches", "40");
        cut.Eventually(() => Assert.That(cut.Find(".dcc-dset-error").TextContent.Trim(), Is.EqualTo("1 to 32")), Wait);
        Assert.That(cut.Find("button.dcc-dset-save").HasAttribute("disabled"), Is.True);
        Pick(cut, "Notches", "8");
        Pick(cut, "top speed step", "0");
        cut.Eventually(() => Assert.That(cut.Find(".dcc-dset-error").TextContent.Trim(), Is.EqualTo("1 to 126")), Wait);
    }
}
