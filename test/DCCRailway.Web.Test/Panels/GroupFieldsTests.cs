using DCCRailway.Service.Api;
using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Several pieces picked (2026-12-26): what they all have, changed for all at once; a value they differ on shows mixed.</summary>
[TestFixture]
public class GroupFieldsTests {
    private BunitContext _ctx = null!;
    private readonly List<Func<PieceConfig, PieceConfig>> _changes = [];
    private readonly List<int> _turns = [];

    private static readonly ConfigSnapshot Config = FakeControl.SnapshotOf().Config with {
        Blocks = [new BlockConfig("b1", []), new BlockConfig("b2", [])]
    };

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _changes.Clear();
        _turns.Clear();
    }

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    private IRenderedComponent<GroupFields> Render(params PieceConfig[] pieces) =>
        _ctx.Render<GroupFields>(p => p.Add(x => x.Pieces, pieces).Add(x => x.Config, Config)
                                       .Add(x => x.OnChange, c => _changes.Add(c)).Add(x => x.OnTurn, by => _turns.Add(by)));

    private static string[] Labels(IRenderedComponent<GroupFields> cut) =>
        [.. cut.FindAll("label, .dcc-colour-label").Select(l => l.TextContent.Trim())];

    [Test]
    public void It_says_how_many_and_of_what() {
        var cut = Render(new PieceConfig("straight", 0, 0), new PieceConfig("corner", 1, 0), new PieceConfig("signal", 2, 0));

        Assert.That(cut.Find(".dcc-group-what").TextContent.Trim(), Is.EqualTo("3 pieces: 2 track, 1 signal"));
    }

    [Test]
    public void Track_shares_its_line_block_hidden_colour_and_layer() {
        var cut = Render(new PieceConfig("straight", 0, 0) { Block = "b1" }, new PieceConfig("corner", 1, 0) { Block = "b1" });

        Assert.Multiple(() => {
            Assert.That(Labels(cut), Is.EqualTo(new[] { "Line", "Block", "Hidden (under scenery or in a tunnel)", "Colour", "Layer" }));
            Assert.That(cut.Find("select[aria-label=Block] option[selected]").TextContent.Trim(), Is.EqualTo("b1"), "the same for both");
        });
    }

    [Test]
    public void Track_and_a_signal_share_only_the_layer() {
        var cut = Render(new PieceConfig("straight", 0, 0), new PieceConfig("signal", 1, 0));

        Assert.That(Labels(cut), Is.EqualTo(new[] { "Layer" }));
    }

    [Test]
    public void A_value_they_differ_on_shows_mixed_and_a_choice_sets_it_for_all() {
        var a = new PieceConfig("straight", 0, 0) { Block = "b1" };
        var b = new PieceConfig("straight", 1, 0) { Block = "b2" };
        var cut = Render(a, b);

        Assert.That(cut.Find("select[aria-label=Block] option[selected]").TextContent.Trim(), Is.EqualTo("mixed"));
        cut.Find("select[aria-label=Block]").Change("b2");

        Assert.That(_changes.Select(c => (c(a).Block, c(b).Block)), Is.EqualTo(new[] { ("b2", "b2") }));
    }

    [Test]
    public void None_clears_it_for_all() {
        var a = new PieceConfig("straight", 0, 0) { Block = "b1" };
        var cut = Render(a, a with { Col = 1 });

        cut.Find("select[aria-label=Block]").Change("");

        Assert.That(_changes.Single()(a).Block, Is.Null);
    }

    [Test]
    public void Hidden_set_for_all() {
        var a = new PieceConfig("straight", 0, 0) { Hidden = true };
        var b = new PieceConfig("straight", 1, 0);
        var cut = Render(a, b);

        Assert.That(cut.Find(".dcc-group-mixed").TextContent, Does.Contain("some are"));
        cut.Find("input[type=checkbox]").Change(true);

        Assert.That((_changes.Single()(a).Hidden, _changes.Single()(b).Hidden), Is.EqualTo((true, true)));
    }

    [Test]
    public void Words_share_their_size_and_bold() {
        var cut = Render(new PieceConfig("text", 0, 0) { Text = "A", Size = 12 }, new PieceConfig("text", 0, 1) { Text = "B", Size = 12 });

        Assert.Multiple(() => {
            Assert.That(Labels(cut), Is.EqualTo(new[] { "Size", "Bold", "Colour", "Layer" }));
            Assert.That(cut.Find("input[aria-label=Size]").GetAttribute("value"), Is.EqualTo("12"));
        });
    }

    [Test]
    public void Turnouts_share_show_its_number() {
        var cut = Render(new PieceConfig("turnout-left", 0, 0), new PieceConfig("turnout-right", 1, 0));

        Assert.That(Labels(cut), Does.Contain("Show their numbers"));
    }

    [Test]
    public void Turning_turns_each() {
        var cut = Render(new PieceConfig("straight", 0, 0), new PieceConfig("signal", 1, 0));

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "⟳ 45°").Click();

        Assert.That(_turns, Is.EqualTo(new[] { 1 }));
    }
}
