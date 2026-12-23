using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test;

/// <summary>Plan settings: the lines (built in and the layout's own) and how the plan shows the railway.</summary>
[TestFixture]
public class PlanSettingsTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;
    private DCCRailway.Web.State.StyleChoice _choice = null!;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _choice = new DCCRailway.Web.State.StyleChoice(new FakeDeviceStore());
        _ctx.Services.AddSingleton(_choice);
        var s = FakeControl.SnapshotOf();
        _control = new FakeControl(s with { Config = s.Config with {
            Lines = [new LineConfig("yard", "#000000", 2), new LineConfig("branch", "#123456", 3) { Name = "Branch" }]
        } });
        _session = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private async Task<IRenderedComponent<PlanSettings>> RenderAsync() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<PlanSettings>(p => p.AddCascadingValue(_session.State!));
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-line-row"), Is.Not.Empty), Wait);
        return cut;
    }

    [Test] // deferred minor of the metro map review: the swatches did not match Run trains in a metro style
    public async Task A_metro_style_says_its_mains_are_drawn_in_its_own_colours() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll(".dcc-lines-metro"), Is.Empty, "Cobalt draws the lines' own colours");

        await cut.InvokeAsync(() => _choice.UseAsync("transit"));

        cut.Eventually(() => Assert.That(cut.Find(".dcc-lines-metro").TextContent.Trim(), Is.EqualTo(
            "This device's style, Transit, is a metro map: on Run trains and the throttle it draws main-1 and main-2 in its own colours and every other line grey. The colours here show in the panel editor and in a lines style.")), Wait);
    }

    [Test]
    public async Task Lists_built_in_and_own_lines_with_their_links() {
        var cut = await RenderAsync();

        var rows = cut.FindAll(".dcc-line-row").Select(r => (
            r.QuerySelector(".dcc-line-name")!.TextContent.Trim(),
            r.QuerySelector(".dcc-line-kind")?.TextContent.Trim() ?? "",
            r.QuerySelector("a")!.TextContent.Trim(),
            r.QuerySelector("a")!.GetAttribute("href"))).ToList();
        Assert.That(rows, Is.EqualTo(new[] {
            ("Main line 1", "Built in", "Change", "add/lines?like=main-1&return=%2Fsettings%2Fplan"),
            ("Main line 2", "Built in", "Change", "add/lines?like=main-2&return=%2Fsettings%2Fplan"),
            ("yard", "Changed from built in", "Edit", "settings/lines/yard?return=%2Fsettings%2Fplan"),
            ("Branch", "", "Edit", "settings/lines/branch?return=%2Fsettings%2Fplan")
        }));
        Assert.That(cut.FindAll(".dcc-line-swatch")[2].GetAttribute("style"), Does.Contain("#000000"));
        Assert.That(cut.FindAll("table.dcc-list[data-kind=lines] thead th").Select(t => t.QuerySelector(".dcc-visually-hidden") is null ? t.TextContent.Trim() : ""),
            Is.EqualTo(new[] { "Line", "Width", "Kind", "" }), "R4b: the lines as a list page's table");
        Assert.That(cut.FindAll(".dcc-line-row")[3].QuerySelectorAll("td")[2].TextContent.Trim(), Is.EqualTo("Your own"));
        Assert.That(cut.Find("a.dcc-add-line").GetAttribute("href"), Is.EqualTo("add/lines?return=%2Fsettings%2Fplan"));
    }

    [Test]
    public async Task Settings_links_to_plan_settings() {
        _session = await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<Settings>(p => p.AddCascadingValue(_session.State!));

        cut.Eventually(() => Assert.That(cut.FindAll("a").Any(a => a.TextContent.Trim() == "Plan" && a.GetAttribute("href") == "settings/plan" && a.ClassList.Contains("dcc-b")), Is.True), Wait);
    }
}
