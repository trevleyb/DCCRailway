using Bunit;
using DCCRailway.Service.Config;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>2026-12-26: a light, switch, button or route piece's Label field: blank shows what it works, typed words replace it.</summary>
[TestFixture]
public class PanelLabelFieldTests : PanelEditorFixture {
    [Test]
    public async Task A_switch_has_a_label_field_showing_its_default_and_typed_words_are_saved() {
        Panels = [Loft with { Pieces = [new PieceConfig("switch", 1, 1) { Light = "lt1" }] }];
        var cut = await RenderAsync("panels/loft");
        Press(cut, 1, 1);

        Assert.That(HasField(cut, "Label"), Is.True);
        Assert.That(Field(cut, "Label").GetAttribute("placeholder"), Is.EqualTo("lt1"), "the light's name (here its id, it has none)");

        Type(cut, "Label", "Shed lights");

        cut.Eventually(() => Assert.That(Sent().Pieces.Single().Label, Is.EqualTo("Shed lights")), Wait);
    }

    [Test]
    public async Task Track_has_no_label_field() {
        var cut = await RenderAsync("panels/yard");
        Press(cut, 1, 1);
        Assert.That(HasField(cut, "Label"), Is.False);
    }
}
