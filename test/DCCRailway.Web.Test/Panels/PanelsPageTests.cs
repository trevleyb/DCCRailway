using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Radzen;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The Panels section (2026-12-26): every drawing in the deck's order, each with its picture, size and Edit; Add a panel.</summary>
[TestFixture]
public class PanelsPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var s = FakeControl.SnapshotOf();
        _control = new FakeControl(s with { Config = s.Config with {
            Panels = [
                new PanelConfig("yard", 6, 3, []) { Order = 2 },
                new PanelConfig("main line", 12, 4, [new PieceConfig("straight", 0, 0)]) { Name = "Main line", Order = 1, Note = "Upstairs" }
            ],
            Display = new DisplayConfig { WholeLayout = "main line" }
        } });
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task It_lists_the_panels_in_the_decks_order_with_edit() {
        var cut = await RenderAsync();

        var rows = cut.FindAll("tr.dcc-panel-row");
        Assert.Multiple(() => {
            Assert.That(rows.Select(r => r.QuerySelector(".dcc-panel-name")!.TextContent.Trim()), Is.EqualTo(new[] { "Main line", "yard" }));
            Assert.That(rows.Select(r => r.QuerySelector(".dcc-panel-size")!.TextContent.Trim()), Is.EqualTo(new[] { "12 × 4 · 1 piece", "6 × 3 · 0 pieces" }));
            Assert.That(rows[0].QuerySelector(".dcc-panel-whole")?.TextContent.Trim(), Is.EqualTo("Whole layout"));
            Assert.That(rows[1].QuerySelector(".dcc-panel-whole"), Is.Null);
            Assert.That(rows[0].QuerySelector(".dcc-panel-note")!.TextContent.Trim(), Is.EqualTo("Upstairs"));
            Assert.That(rows.Select(r => r.QuerySelector("a.dcc-b")!.GetAttribute("href")),
                Is.EqualTo(new[] { "panels/main%20line?return=%2Fpanels", "panels/yard?return=%2Fpanels" }));
            Assert.That(rows.All(r => r.QuerySelector(".dcc-panel-thumb svg") is not null), Is.True, "each with a picture of its drawing");
        });
    }

    [Test]
    public async Task Add_a_panel_comes_back_here() {
        var cut = await RenderAsync();

        var add = cut.FindAll(".dcc-ptitle a").Single();
        Assert.That((add.TextContent.Trim(), add.GetAttribute("href")), Is.EqualTo(("+ Add a panel", "add/panels?return=%2Fpanels")));
    }

    [Test]
    public async Task With_no_panels_it_says_how_to_get_one() {
        _control.State = _control.State with { Config = _control.State.Config with { Panels = [], Display = null } };
        var cut = await RenderAsync();

        Assert.That(cut.Find(".dcc-section-empty").TextContent, Does.StartWith("No panels yet."));
    }

    private async Task<IRenderedComponent<PanelsPage>> RenderAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<PanelsPage>(p => p.AddCascadingValue(_session!.State!));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-section-empty, tr.dcc-panel-row"), Is.Not.Empty), Wait);
        return cut;
    }
}
