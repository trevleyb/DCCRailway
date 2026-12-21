using DCCRailway.Service.Config;

namespace DCCRailway.Api.Test;

/// <summary>The colour maths a style's derived colours and contrast check use.</summary>
[TestFixture]
public class StyleColoursTests {
    [Test]
    public void Contrast_of_white_on_slate() =>
        Assert.That(StyleColours.Contrast("#FFFFFF", StyleColours.Slate), Is.GreaterThan(16).And.LessThan(17));

    [Test]
    public void InkOn_picks_the_readable_ink() {
        Assert.Multiple(() => {
            Assert.That(StyleColours.InkOn("#2952E3"), Is.EqualTo("#FFFFFF"));
            Assert.That(StyleColours.InkOn("#F26B1D"), Is.EqualTo("#15202E"));
        });
    }

    [Test]
    public void TextShadeOn_lightens_until_it_reads() =>
        Assert.That(StyleColours.Contrast(StyleColours.TextShadeOn("#101820", "#17212E"), "#17212E"), Is.GreaterThanOrEqualTo(4.6));

    [Test]
    public void TextShade_darkens_until_readable_on_white() {
        Assert.Multiple(() => {
            Assert.That(StyleColours.TextShade("#2952E3"), Is.EqualTo("#2952E3"));
            Assert.That(StyleColours.TextShade("#F26B1D"), Is.EqualTo("#AB5323"));
        });
    }

    [Test]
    public void Mix_rounds_half_away_from_zero_in_upper_case() =>
        Assert.That(StyleColours.Mix("#2952E3", "#FFFFFF", 0.88), Is.EqualTo("#E5EAFC"));

    [Test]
    public void Ratio_rounds_down_to_one_decimal() {
        Assert.Multiple(() => {
            Assert.That(StyleColours.Ratio(4.161), Is.EqualTo("4.1"));
            Assert.That(StyleColours.Ratio(4.499), Is.EqualTo("4.4"));
            Assert.That(StyleColours.Ratio(StyleColours.InkContrast("#2952E3")), Is.EqualTo("6.1"));
        });
    }

    [Test]
    public void IsHex_is_hash_and_six_hex_digits() {
        Assert.Multiple(() => {
            Assert.That(StyleColours.IsHex("#2952e3"), Is.True);
            Assert.That(StyleColours.IsHex("blue"), Is.False);
            Assert.That(StyleColours.IsHex("#2952E"), Is.False);
            Assert.That(StyleColours.IsHex(null), Is.False);
        });
    }
}
