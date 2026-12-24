using DCCRailway.Service.Api;
using System.Text.RegularExpressions;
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

/// <summary>Run trains: the plan with the trains moving below it, and beside them this device's throttles, stacked (R12), each with its own session.</summary>
[TestFixture]
public class RunTrainsPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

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
        _ctx.Services.AddSingleton<IDeviceStore>(_store);
        _ctx.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ctx.Services.AddSingleton<ILogger<ThrottleDriver>>(NullLogger<ThrottleDriver>.Instance);
        _control = new FakeControl(FakeControl.SnapshotOf(locos: [new LocoConfig("l1", 3, null), new LocoConfig("l2", 4, null)], defaultThrottleConnection: "sim")) {
            EchoThrottleCommands = true
        };
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _ctx.DisposeAsync();
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    private async Task<IRenderedComponent<RunTrains>> RenderAsync(string? first = null, string? second = null) {
        await _store.SetAsync("dcc.throttle.list", "run-1,run-2");
        if (first is not null) await _store.SetAsync("dcc.throttle.run-1.loco", first);
        if (second is not null) await _store.SetAsync("dcc.throttle.run-2.loco", second);
        var cut = _ctx.Render<RunTrains>(p => p.AddCascadingValue(_session.State!));
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle"), Has.Count.EqualTo(2)), Wait);
        return cut;
    }

    private void WithPanels() {
        var s = _control.State;
        _control.State = s with { Config = s.Config with { Panels = [new PanelConfig("main", 2, 1, [new PieceConfig("straight", 0, 0)]) { Name = "Main" }] } };
    }

    [Test]
    public async Task The_page_is_the_plan_and_the_trains_moving_in_one_column_with_the_stacked_throttles_beside_them() {
        WithPanels();
        var cut = await RenderAsync();
        var grid = cut.Find(".dcc-run-grid");
        Assert.Multiple(() => {
            Assert.That(grid.Children.Select(c => c.ClassList.FirstOrDefault(n => n.StartsWith("dcc-run-"))),
                Is.EqualTo(new[] { "dcc-run-main", "dcc-run-throttle" }));
            Assert.That(cut.Find(".dcc-run-main").Children.Select(c => c.ClassList.FirstOrDefault(n => n.StartsWith("dcc-run-"))),
                Is.EqualTo(new[] { "dcc-run-plan", "dcc-run-moving" }), "no row shared with the throttle, so no gap below the plan");
            Assert.That(cut.Find(".dcc-run-throttle > .dcc-throttles").ClassList, Does.Contain("dcc-throttles--stack"));
            Assert.That(cut.Find("h1.dcc-run-title").TextContent.Trim(), Is.EqualTo("Run trains: Main"));
            Assert.That(cut.Find(".dcc-run-plan .dcc-plan-legend").TextContent, Does.Contain("Occupied"));
            Assert.That(cut.Find(".dcc-run-plan .dcc-plan-legend").TextContent, Does.Contain("Hidden"));
            Assert.That(cut.FindAll(".dcc-run-plan .dcc-plan-legend label.dcc-toggle").Select(b => b.TextContent.Trim()), Does.Contain("Turnout numbers"));
        });
    }

    [Test]
    public async Task The_title_names_all_panels_on_the_grid_of_panels() {
        WithPanels();
        _ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("run?panel=all");
        var cut = await RenderAsync();
        Assert.That(cut.Find("h1.dcc-run-title").TextContent.Trim(), Is.EqualTo("Run trains: all panels"));
    }

    [Test]
    public async Task With_no_panels_the_title_is_run_trains() {
        var cut = await RenderAsync();
        Assert.That(cut.Find("h1.dcc-run-title").TextContent.Trim(), Is.EqualTo("Run trains"));
    }

    [Test]
    public async Task Tapping_a_train_puts_it_on_the_throttle_shown() {
        var s = _control.State;
        _control.State = s with {
            Config = s.Config with {
                Blocks = [new BlockConfig("A", [])],
                Panels = [new PanelConfig("main", 2, 1, [new PieceConfig("straight", 0, 0) { Block = "A" }])]
            },
            Blocks = [new BlockSnapshot("A", [], true) { Tag = "l2" }]
        };
        var cut = await RenderAsync(first: "l1");
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-throttle-loco")[0].TextContent, Does.Contain("l1")), Wait);

        cut.Find(".dcc-panel-tag").Click();

        cut.Eventually(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-throttle-loco")[0].TextContent, Does.Contain("l2"));
            Assert.That(_control.Calls.Select(c => c.Method).Where(m => m is "ReleaseLocoAsync" or "TakeLocoAsync"),
                Is.EqualTo(new[] { "TakeLocoAsync", "ReleaseLocoAsync", "TakeLocoAsync" }), "l1 taken, released, then l2 taken");
        }), Wait);
    }

    private static void Release(IRenderedComponent<RunTrains> cut, int panel, int value) {
        var text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Act(() => cut.FindAll(".dcc-throttle")[panel].QuerySelector("input.dcc-lever")!.Input(text));
        Act(() => cut.FindAll(".dcc-throttle")[panel].QuerySelector("input.dcc-lever")!.Change(text));
    }

    private static string Words(IRenderedComponent<RunTrains> cut, int panel) =>
        cut.FindAll(".dcc-throttle")[panel].QuerySelector(".dcc-lever-words")!.TextContent.Trim();

    [Test]
    public async Task Run_trains_keeps_a_session_for_each_stacked_throttle() {
        var cut = await RenderAsync();

        cut.Eventually(() => Assert.That(_control.Calls.Where(c => c.Method == nameof(FakeControl.OpenThrottleAsync)).Select(c => c.Args[0]),
            Is.EquivalentTo(new[] { "Web throttle 1", "Web throttle 2" })), Wait);
        Assert.That(cut.FindAll(".dcc-run-throttle .dcc-throttles-item"), Has.Count.EqualTo(2));
        Assert.That(cut.Find("#dcc-trains-heading").TextContent.Trim(), Is.EqualTo("Trains moving"));
    }

    [Test]
    public async Task Two_locos_are_driven_independently() {
        var cut = await RenderAsync("l1", "l2");
        cut.Eventually(() => Assert.That(cut.FindAll("input.dcc-lever"), Has.Count.EqualTo(2)), Wait);

        Release(cut, 0, 20);
        Release(cut, 1, 50);

        cut.Eventually(() => Assert.That((Words(cut, 0), Words(cut, 1)), Is.EqualTo(("speed 20 of 126", "speed 50 of 126"))), Wait);
        Assert.That(_control.State.Locos.Select(l => (l.Id, l.Speed)), Is.EquivalentTo(new[] { ("l1", (int?)20), ("l2", 50) }));
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-loco-row"), Has.Count.EqualTo(2)), Wait);
    }

    [Test]
    public async Task Both_throttles_on_one_loco_hold_it_twice_and_releasing_one_leaves_it_moving() {
        var cut = await RenderAsync("l1", "l1");
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-held-by").Select(e => e.TextContent.Trim()),
            Is.EqualTo(new[] { "Also driven by Web throttle 2", "Also driven by Web throttle 1" })), Wait);
        Release(cut, 0, 30);
        cut.Eventually(() => Assert.That(Words(cut, 1), Is.EqualTo("speed 30 of 126")), Wait);

        Act(() => cut.FindAll(".dcc-throttle")[0].QuerySelector("button.dcc-change-loco")!.Click());

        cut.Eventually(() => Assert.That(_control.Calls.Count(c => c.Method == nameof(FakeControl.ReleaseLocoAsync)), Is.EqualTo(1)), Wait);
        Assert.That(_control.State.Locos.Single(l => l.Id == "l1").Speed, Is.EqualTo(30), "the other throttle still holds it");
        cut.Eventually(() => Assert.That(Words(cut, 1), Is.EqualTo("speed 30 of 126")), Wait);
        cut.Eventually(() => Assert.That(cut.FindAll(".dcc-held-by"), Is.Empty), Wait);
    }

    [Test]
    public void The_grid_is_two_columns_and_one_column_below_1100_px_with_the_throttle_after_the_plan() {
        var css = File.ReadAllText(Repo.DccCss);
        var narrow = Regex.Matches(css, @"@media\s*\(max-width:\s*1099px\)\s*\{(.*?)\n\}", RegexOptions.Singleline).Last();
        Assert.Multiple(() => {
            Assert.That(css, Does.Contain(".dcc-run-grid { grid-template-columns: minmax(0, 1fr) 380px; align-items: start; }"));
            Assert.That(narrow.Groups[1].Value, Does.Contain(".dcc-run-main { display: contents; }"));
            Assert.That(narrow.Groups[1].Value, Does.Contain(".dcc-run-throttle { order: 1; }"));
        });
    }
}
