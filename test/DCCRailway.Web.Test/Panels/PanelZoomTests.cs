using DCCRailway.Web.Panels;

namespace DCCRailway.Web.Test.Panels;

/// <summary>How big a panel is drawn on Run trains and Status (2026-12-26): fitted whole, fitted to the width, or a percentage.</summary>
[TestFixture]
public class PanelZoomTests {
    [TestCase("fit", "fit")]
    [TestCase("width", "width")]
    [TestCase("75", "75")]
    [TestCase(null, "fit")]
    [TestCase("rubbish", "fit")]
    [TestCase("5000", "300")]
    [TestCase("1", "25")]
    public void It_is_kept_as_a_word_or_a_number(string? kept, string read) => Assert.That(PanelZoom.Parse(kept).ToString(), Is.EqualTo(read));

    [Test]
    public void In_and_out_go_by_steps_from_a_percentage() {
        Assert.Multiple(() => {
            Assert.That(PanelZoom.Of(100).In(1).ToString(), Is.EqualTo("125"));
            Assert.That(PanelZoom.Of(100).Out(1).ToString(), Is.EqualTo("90"));
            Assert.That(PanelZoom.Of(300).In(3).ToString(), Is.EqualTo("300"), "no further");
            Assert.That(PanelZoom.Of(25).Out(0.25).ToString(), Is.EqualTo("25"));
        });
    }

    [Test]
    public void In_and_out_from_a_fit_start_at_the_size_it_is_drawn() {
        Assert.Multiple(() => {
            Assert.That(PanelZoom.Fit.In(0.41).ToString(), Is.EqualTo("50"), "drawn at 41%: the next step up");
            Assert.That(PanelZoom.Width.Out(0.41).ToString(), Is.EqualTo("33"));
            Assert.That(PanelZoom.Fit.In(0.5).ToString(), Is.EqualTo("67"), "on a step: the next one");
        });
    }

    [Test]
    public void Each_size_in_words_for_the_bar() {
        Assert.Multiple(() => {
            Assert.That(PanelZoom.Fit.Words, Is.EqualTo("Fit"));
            Assert.That(PanelZoom.Width.Words, Is.EqualTo("Width"));
            Assert.That(PanelZoom.Of(67).Words, Is.EqualTo("67%"));
        });
    }
}
