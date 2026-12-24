using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;
using DCCRailway.Web.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Numbers on the plan: the layout's choice, each turnout's, block's and signal's own, and the fields that set them.</summary>
[TestFixture]
public class PanelLabelsTests {
    private static RailwaySnapshot S(bool? layout, bool? turnout = null, bool? block = null, bool? signal = null) {
        var s = Railway([], layout is null ? null : new DisplayConfig { ShowLabels = layout });
        return s with { Config = s.Config with {
            Display = layout is null ? null : new DisplayConfig { ShowLabels = layout }, // as the server sends it: as set
            Turnouts = [s.Config.Turnouts[0] with { ShowLabel = turnout }, s.Config.Turnouts[1]],
            Blocks = [s.Config.Blocks[0] with { ShowLabel = block }, s.Config.Blocks[1]],
            Signals = [new MastConfig("s1", "uk", []) { ShowLabel = signal }]
        } };
    }

    private static readonly PieceConfig T1 = new("turnout-left", 0, 0) { Turnout = "t1" };
    private static readonly PieceConfig S1 = new("signal", 0, 0) { Signal = "s1" };

    [Test]
    public void Labels_follow_the_layouts_choice() {
        Assert.Multiple(() => {
            Assert.That((PanelLabels.Turnout(S(null), T1), PanelLabels.Block(S(null), "A"), PanelLabels.Signal(S(null), S1)), Is.EqualTo(("t1", "A", "s1")),
                "shown by default");
            Assert.That((PanelLabels.Turnout(S(false), T1), PanelLabels.Block(S(false), "A"), PanelLabels.Signal(S(false), S1)),
                Is.EqualTo(((string?)null, (string?)null, (string?)null)));
        });
    }

    [Test]
    public void An_item_overrides_the_layouts_choice() {
        Assert.Multiple(() => {
            Assert.That(PanelLabels.Turnout(S(true, turnout: false), T1), Is.Null, "hidden while the layout shows numbers");
            Assert.That(PanelLabels.Block(S(false, block: true), "A"), Is.EqualTo("A"), "shown while the layout hides them");
            Assert.That(PanelLabels.Signal(S(false, signal: true), S1), Is.EqualTo("s1"));
            Assert.That(PanelLabels.Block(S(false, block: true), "B"), Is.Null, "B has no choice of its own");
        });
    }

    [Test]
    public void No_snapshot_or_no_such_item_no_labels() {
        Assert.Multiple(() => {
            Assert.That(PanelLabels.Turnout(null, T1), Is.Null);
            Assert.That(PanelLabels.Turnout(S(true), new PieceConfig("turnout-left", 0, 0) { Turnout = "gone" }), Is.Null);
            Assert.That(PanelLabels.Turnout(S(true), new PieceConfig("turnout-left", 0, 0)), Is.Null);
            Assert.That(PanelLabels.Block(S(true), "gone"), Is.Null);
        });
    }

    [Test]
    public async Task PanelView_draws_turnout_block_and_signal_labels_once_each() {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddRadzenComponents();
        await using var control = new FakeControl(S(null));
        var session = await Sessions.ReadyAsync(ctx, control);
        try {
            var panel = new PanelConfig("p", 4, 2, [
                new PieceConfig("straight", 0, 0) { Block = "A" }, T1 with { Col = 1, Block = "A" }, new PieceConfig("straight", 2, 0) { Block = "A" },
                S1 with { Col = 3 }
            ]);

            var cut = ctx.Render<DCCRailway.Web.Components.Panels.PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(session.State!));

            var labels = cut.FindAll(".dcc-panel-label, .dcc-turnout-number, .dcc-panel-block-tag");
            Assert.That(labels.Select(l => l.QuerySelector("text")!.TextContent.Trim()), Is.EquivalentTo(new[] { "A", "t1", "s1" }), "the block once, in its tag");
            Assert.That(labels.All(l => l.GetAttribute("aria-hidden") == "true"), Is.True, "the piece's own name already says it");
            Assert.That(labels.Select(l => l.QuerySelector("text")!.GetAttribute("font-size")), Is.All.EqualTo("13"), "R11: the concept's 13");
        } finally {
            await session.DisposeAsync();
        }
    }

    [TestCase("turnout")]
    [TestCase("block")]
    [TestCase("signal")]
    public async Task Each_kind_sets_show_on_the_plan(string kind) {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddRadzenComponents();
        await using var control = new FakeControl(S(null));
        var session = await Sessions.ReadyAsync(ctx, control);
        try {
            bool? sent = null;
            IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> cut = kind switch {
                "turnout" => ctx.Render<TurnoutFields>(p => p.Add(c => c.Item, new TurnoutConfig("t1", "sim", 1))
                    .Add(c => c.ItemChanged, (TurnoutConfig t) => sent = t.ShowLabel).AddCascadingValue(session.State!)),
                "block" => ctx.Render<BlockFields>(p => p.Add(c => c.Item, new BlockConfig("A", []) { ShowLabel = true })
                    .Add(c => c.ItemChanged, (BlockConfig b) => sent = b.ShowLabel).AddCascadingValue(session.State!)),
                _ => ctx.Render<SignalFields>(p => p.Add(c => c.Item, new MastConfig("s1", "uk", []))
                    .Add(c => c.ItemChanged, (MastConfig m) => sent = m.ShowLabel).AddCascadingValue(session.State!))
            };
            var label = cut.FindAll("label").First(l => l.TextContent.Trim() == "Show on the plan");
            var select = cut.Find($"[id='{label.GetAttribute("for")}']");
            Assert.That(select.QuerySelectorAll("option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "the layout's choice", "show", "hide" }));

            Act(() => select.Change("hide"));
            Assert.That(sent, Is.False);
            Act(() => cut.Find($"[id='{label.GetAttribute("for")}']").Change(""));
            Assert.That(sent, Is.Null);
        } finally {
            await session.DisposeAsync();
        }
    }
}
