using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>R7a: the driver page, /drive: the phone throttle the throttle port opens on (the separate throttle app is gone).</summary>
[TestFixture]
public class DrivePageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var store = new FakeDeviceStore();
        _ctx.Services.AddSingleton(new ThrottlePrefs(store));
        _ctx.Services.AddSingleton(new DieselSetups(store));
        _ctx.Services.AddSingleton<IDeviceStore>(store);
        _ctx.Services.AddSingleton(new StyleChoice(store));
        _ctx.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ctx.Services.AddSingleton<ILogger<ThrottleDriver>>(NullLogger<ThrottleDriver>.Instance);
        _control = new FakeControl(FakeControl.SnapshotOf(locos: [new LocoConfig("l1", 3, null)], defaultThrottleConnection: "sim"));
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _ctx.DisposeAsync();
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test] // the throttle app's compact shell (power, Stop all, sign out), not the full frame
    public void The_drive_page_has_the_throttle_shell() {
        var layout = typeof(Drive).GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.LayoutAttribute), false)
            .Cast<Microsoft.AspNetCore.Components.LayoutAttribute>().SingleOrDefault();
        Assert.That(layout?.LayoutType, Is.EqualTo(typeof(DCCRailway.Web.Shell.ThrottleLayout)));
    }

    [Test]
    public void The_drive_page_is_one_phone_throttle_and_the_style() {
        var cut = _ctx.Render<Drive>(p => p.AddCascadingValue(_session.State!));

        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle"), Has.Count.EqualTo(1)), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-emergency-stop"), Is.Empty, "R7b: Stop all is in the driver bar");
            Assert.That(cut.FindAll(".dcc-throttle-app-style select.dcc-style-pick"), Has.Count.EqualTo(1));
        });
    }
}
