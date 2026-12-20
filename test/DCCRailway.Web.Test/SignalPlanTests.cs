using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using DCCRailway.Web.Editing;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test;

/// <summary>What a signal protects, worked out from the plan, on its page: in words, against its rules, and "Use these".</summary>
[TestFixture]
public class SignalPlanTests {
    // Row 1: block A, left turnout t1 (through east into B, diverging north-east into C); s1 below A facing east; sb below B; sc beside C.
    private static PanelConfig Junction() => new("p", 6, 4, [
        new PieceConfig("straight", 0, 1) { Block = "A" }, new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" },
        new PieceConfig("straight", 2, 1) { Block = "B" }, new PieceConfig("corner", 2, 0) { Rotation = 180 },
        new PieceConfig("straight", 3, 0) { Block = "C" },
        new PieceConfig("signal", 0, 2) { Signal = "s1", Rotation = 90 }, new PieceConfig("signal", 2, 2) { Signal = "sb", Rotation = 90 },
        new PieceConfig("signal", 3, 1) { Signal = "sc", Rotation = 90 }]);

    private static readonly SignalCatalog Catalog = new([new SignalSystemInfo("demo", true, [], [], [
        new PatternInfo("block-signal", [new SlotInfo("next", "block"), new SlotInfo("nextSignal", "signal")]),
        new PatternInfo("turnout-signal", [new SlotInfo("next", "block"), new SlotInfo("turnout", "turnout"), new SlotInfo("diverging", "block"),
                                           new SlotInfo("nextSignal", "signal"), new SlotInfo("divSignal", "signal")])])]);

    private static readonly Dictionary<string, string> Planned = new() {
        ["pattern"] = "turnout-signal", ["next"] = "B", ["turnout"] = "t1", ["diverging"] = "C", ["nextSignal"] = "sb", ["divSignal"] = "sc" };

    private static MastConfig Mast(string id, IReadOnlyDictionary<string, string>? rules = null, string system = "demo") => new(id, system, [], rules);

    private BunitContext _ctx = null!;
    private FakeControl? _control;
    private RailwaySession? _session;
    private MastConfig? _changed;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _changed = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        if (_control is not null) await _control.DisposeAsync();
        _session = null;
        _control = null;
    }

    private async Task<IRenderedComponent<SignalPlan>> RenderAsync(MastConfig item, SignalCatalog? catalog = null, params PanelConfig[] panels) {
        var s = Railway(panels.Length == 0 ? [Junction()] : [.. panels]);
        s = s with { Config = s.Config with { Blocks = [.. s.Config.Blocks, new BlockConfig("C", [])], Signals = [Mast("s1"), Mast("sb"), Mast("sc")] } };
        _control = new FakeControl(s);
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<SignalPlan>(p => p.Add(c => c.Item, item).Add(c => c.Catalog, catalog ?? Catalog)
            .Add(c => c.ItemChanged, (MastConfig m) => _changed = m).AddCascadingValue(_session.State!));
    }

    private static IReadOnlyList<string> Lines(IRenderedComponent<SignalPlan> cut, string list) => [.. cut.FindAll($"{list} li").Select(l => l.TextContent.Trim())];
    private static AngleSharp.Dom.IElement UseThese(IRenderedComponent<SignalPlan> cut) => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Use these");

    [Test]
    public async Task It_says_where_the_signal_stands_and_what_it_protects() {
        var cut = await RenderAsync(Mast("s1"));

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-signal-where").TextContent.Trim(), Is.EqualTo("Stands on panel p at 0,2, facing east, beside block A."));
            Assert.That(Lines(cut, ".dcc-signal-protects"), Is.EqualTo(new[] {
                "At turnout t1: normal into block B, thrown into block C", "Next signal when normal: sb", "Next signal when thrown: sc" }));
            Assert.That(cut.FindAll(".dcc-signal-problems li"), Is.Empty);
        });
    }

    [Test]
    public async Task Use_these_fills_the_rules() {
        var cut = await RenderAsync(Mast("s1"));

        UseThese(cut).Click();

        Assert.That(_changed!.Rules, Is.EquivalentTo(Planned));
    }

    [Test]
    public async Task Rules_that_differ_are_listed() {
        var cut = await RenderAsync(Mast("s1", new Dictionary<string, string> { ["pattern"] = "turnout-signal", ["next"] = "A", ["turnout"] = "t1" }));

        Assert.That(Lines(cut, ".dcc-signal-differs"), Is.EqualTo(new[] {
            "next: its rules say A; the plan says B", "diverging: its rules say nothing; the plan says C",
            "nextSignal: its rules say nothing; the plan says sb", "divSignal: its rules say nothing; the plan says sc" }));
    }

    [Test]
    public async Task Matching_rules_say_so() {
        var cut = await RenderAsync(Mast("s1", Planned));

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("Its rules already match the plan."));
            Assert.That(UseThese(cut).HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public async Task A_block_signal_reads_as_one_block() {
        var line = new PanelConfig("p", 6, 4, [new PieceConfig("straight", 0, 1) { Block = "A" }, new PieceConfig("straight", 1, 1) { Block = "A" },
            new PieceConfig("straight", 2, 1) { Block = "B" }, new PieceConfig("signal", 1, 2) { Signal = "s1", Rotation = 90 }]);
        var cut = await RenderAsync(Mast("s1"), null, line);

        Assert.Multiple(() => {
            Assert.That(Lines(cut, ".dcc-signal-protects"), Is.EqualTo(new[] { "Protects block B", "Next signal: not found" }));
            Assert.That(Lines(cut, ".dcc-signal-problems"), Is.EqualTo(new[] { "no next signal found" }));
        });
    }

    [Test]
    public async Task A_slot_the_plan_cannot_fill_keeps_its_value_or_stops_use_these() {
        var line = new PanelConfig("p", 6, 4, [new PieceConfig("straight", 0, 1) { Block = "A" }, new PieceConfig("straight", 1, 1) { Block = "A" },
            new PieceConfig("straight", 2, 1) { Block = "B" }, new PieceConfig("signal", 1, 2) { Signal = "s1", Rotation = 90 }]);
        var blank = await RenderAsync(Mast("s1"), null, line);

        Assert.Multiple(() => {
            Assert.That(UseThese(blank).HasAttribute("disabled"), Is.True);
            Assert.That(blank.Find(".dcc-signal-plan .dcc-form-reason").TextContent.Trim(), Is.EqualTo("Fill nextSignal by hand: the plan could not find it."));
        });
        await TearDown();
        SetUp();

        var kept = await RenderAsync(Mast("s1", new Dictionary<string, string> { ["pattern"] = "block-signal", ["next"] = "A", ["nextSignal"] = "x9" }), null, line);
        UseThese(kept).Click();

        Assert.That(_changed!.Rules, Is.EquivalentTo(new Dictionary<string, string> { ["pattern"] = "block-signal", ["next"] = "B", ["nextSignal"] = "x9" }));
    }

    [Test]
    public async Task Slots_matched_by_order_are_flagged() {
        var odd = new SignalCatalog([new SignalSystemInfo("demo", true, [], [], [new PatternInfo("t", [
            new SlotInfo("road", "block"), new SlotInfo("points", "turnout"), new SlotInfo("siding", "block"), new SlotInfo("a", "signal"), new SlotInfo("b", "signal")])])]);
        var cut = await RenderAsync(Mast("s1"), odd);

        Assert.That(cut.Find(".dcc-signal-order").TextContent.Trim(), Is.EqualTo("Its pattern's slots have other names, so they were filled in order: check them."));
    }

    [Test]
    public async Task Not_drawn_says_so() {
        var cut = await RenderAsync(Mast("zz"));

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-signal-where").TextContent.Trim(), Is.EqualTo("Not drawn on any panel. Draw it beside the track to work out what it protects."));
            Assert.That(cut.FindAll("button").Where(b => b.TextContent.Trim() == "Use these"), Is.Empty);
        });
    }

    [Test]
    public async Task No_fitting_pattern_disables_use_these_with_why() {
        var blockOnly = new SignalCatalog([Catalog.Systems[0] with { Patterns = [Catalog.Systems[0].Patterns[0]] }]);
        var cut = await RenderAsync(Mast("s1"), blockOnly);

        Assert.Multiple(() => {
            Assert.That(UseThese(cut).HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find(".dcc-signal-plan .dcc-form-reason").TextContent.Trim(), Is.EqualTo("no pattern in 'demo' takes a turnout, two blocks and two signals"));
        });
    }

    [Test]
    public async Task A_new_id_being_typed_keeps_the_saved_signals_proposal() {
        var s = await RenderAsync(Mast("s1-new"));
        s.Render(p => p.Add(c => c.SavedId, "s1"));

        Assert.That(Lines(s, ".dcc-signal-protects")[0], Is.EqualTo("At turnout t1: normal into block B, thrown into block C"));
    }
}
