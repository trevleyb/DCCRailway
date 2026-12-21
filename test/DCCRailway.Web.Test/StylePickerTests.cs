using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The throttle app's style picker: the built-in styles then the layout's own, the device's pick kept.</summary>
[TestFixture]
public class StylePickerTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly StyleConfig Mine = new("mine", "Mine", "#7A3EC8", "#F4F1FA");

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
        _ctx.Services.AddSingleton(new StyleChoice(_store));
        var s = FakeControl.SnapshotOf();
        _control = new FakeControl(s with { Config = s.Config with { Styles = [Mine] } });
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public void The_picker_lists_built_in_then_own_styles_and_uses_the_pick() {
        var cut = _ctx.Render<StylePicker>(p => p.AddCascadingValue(_session.State!));
        var select = cut.Find("select.dcc-style-pick");
        Assert.Multiple(() => {
            Assert.That(select.QuerySelectorAll("option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "Signal orange", "Cobalt", "Heritage", "Transit", "Mine" }));
            Assert.That(select.QuerySelector("option[selected]")!.GetAttribute("value"), Is.EqualTo("cobalt"));
            Assert.That(cut.Find("label").TextContent, Does.Contain("Style"));
        });

        select.Change("transit");

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(_ctx.Services.GetRequiredService<StyleChoice>().Id, Is.EqualTo("transit"));
            Assert.That(_store.Values[StyleChoice.Key], Is.EqualTo("transit"));
            Assert.That(cut.Find("select.dcc-style-pick option[selected]").GetAttribute("value"), Is.EqualTo("transit"));
        }), Wait);
    }

    [Test]
    public async Task A_pick_kept_on_the_device_is_selected() {
        await _store.SetAsync(StyleChoice.Key, "mine");
        var cut = _ctx.Render<StylePicker>(p => p.AddCascadingValue(_session.State!));
        cut.WaitForAssertion(() => Assert.That(cut.Find("select.dcc-style-pick option[selected]").GetAttribute("value"), Is.EqualTo("mine")), Wait);
    }
}
