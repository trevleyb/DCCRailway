using Bunit;
using DCCRailway.Web.Editing;

namespace DCCRailway.Web.Test;

/// <summary>The colour picker (2026-12-26): a swatch that opens a palette of named colours, none, and any other colour.</summary>
[TestFixture]
public class ColourPickerTests {
    private BunitContext _ctx = null!;
    private readonly List<string?> _picked = [];

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _picked.Clear();
    }

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    private IRenderedComponent<ColourPicker> Render(string? value, bool none = true, bool mixed = false, string? fallback = null) =>
        _ctx.Render<ColourPicker>(p => p.Add(x => x.Label, "Colour").Add(x => x.Value, value).Add(x => x.AllowNone, none).Add(x => x.Mixed, mixed)
                                        .Add(x => x.Fallback, fallback).Add(x => x.ValueChanged, v => _picked.Add(v)));

    [Test]
    public void It_shows_the_colour_and_its_name() {
        var cut = Render("#DC2626");

        var button = cut.Find("button.dcc-colour-button");
        Assert.Multiple(() => {
            Assert.That(button.TextContent, Does.Contain("Red"));
            Assert.That(button.QuerySelector(".dcc-colour-chip")!.GetAttribute("style"), Does.Contain("#DC2626"));
            Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Colour: Red, #DC2626"));
            Assert.That(cut.FindAll(".dcc-colour-pop"), Is.Empty, "closed until pressed");
        });
    }

    [Test]
    public void A_colour_not_in_the_palette_shows_as_its_code() {
        var cut = Render("#123456");

        Assert.That(cut.Find("button.dcc-colour-button").TextContent, Does.Contain("#123456"));
    }

    [Test]
    public void Picking_a_swatch_sends_its_code_and_closes() {
        var cut = Render(null);
        cut.Find("button.dcc-colour-button").Click();

        cut.Find("button.dcc-colour-swatch[aria-label='Blue, #2563EB']").Click();

        Assert.Multiple(() => {
            Assert.That(_picked, Is.EqualTo(new[] { "#2563EB" }));
            Assert.That(cut.FindAll(".dcc-colour-pop"), Is.Empty);
        });
    }

    [Test]
    public void None_sends_nothing_and_shows_what_is_used_instead() {
        var cut = Render("#DC2626", fallback: "the line's");
        cut.Find("button.dcc-colour-button").Click();

        cut.FindAll(".dcc-colour-pop button").Single(b => b.TextContent.Trim() == "None").Click();

        Assert.That(_picked, Is.EqualTo(new string?[] { null }));
        var none = Render(null, fallback: "the line's");
        Assert.That(none.Find("button.dcc-colour-button").TextContent, Does.Contain("the line's"));
    }

    [Test]
    public void Without_none_there_is_no_none() {
        var cut = Render("#DC2626", none: false);
        cut.Find("button.dcc-colour-button").Click();

        Assert.That(cut.FindAll(".dcc-colour-pop button").Any(b => b.TextContent.Trim() == "None"), Is.False);
    }

    [Test]
    public void Any_other_colour_comes_from_the_system_picker_or_typed() {
        var cut = Render("#DC2626");
        cut.Find("button.dcc-colour-button").Click();
        cut.Find("input[type=color]").Change("#abcdef");

        cut.Find("button.dcc-colour-button").Click();
        cut.Find("input.dcc-colour-code").Change(" 00ff00 ");

        Assert.That(_picked, Is.EqualTo(new[] { "#ABCDEF", "#00FF00" }));
    }

    [Test]
    public void Typing_something_that_is_not_a_colour_sends_nothing() {
        var cut = Render("#DC2626");
        cut.Find("button.dcc-colour-button").Click();
        cut.Find("input.dcc-colour-code").Change("orange");

        Assert.Multiple(() => {
            Assert.That(_picked, Is.Empty);
            Assert.That(cut.Find(".dcc-colour-pop .dcc-field-error").TextContent, Does.Contain("#RRGGBB"));
        });
    }

    [Test]
    public void Several_pieces_with_different_colours_show_mixed() {
        var cut = Render(null, mixed: true);

        Assert.That(cut.Find("button.dcc-colour-button").TextContent, Does.Contain("mixed"));
    }

    [Test]
    public void Escape_closes_it() {
        var cut = Render("#DC2626");
        cut.Find("button.dcc-colour-button").Click();

        cut.Find(".dcc-colour-pop").KeyDown("Escape");

        Assert.That(cut.FindAll(".dcc-colour-pop"), Is.Empty);
    }
}
