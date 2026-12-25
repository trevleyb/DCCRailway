using Bunit;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Panels;

/// <summary>2026-12-26: the editor's Grid dots (kept on this device) and Full screen (Esc with nothing picked leaves it).</summary>
[TestFixture]
public class PanelViewOptionsTests : PanelEditorFixture {
    [Test]
    public async Task Grid_dots_hide_and_this_device_keeps_it() {
        var cut = await RenderAsync("panels/yard");
        Assert.That(cut.Find(".dcc-editor-grid").HasAttribute("visibility"), Is.False);

        Click(cut, "Grid dots");

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-editor-grid").GetAttribute("visibility"), Is.EqualTo("hidden"));
            Assert.That(Button(cut, "Grid dots").GetAttribute("aria-pressed"), Is.EqualTo("false"));
            Assert.That(Device.Values[DCCRailway.Web.Pages.PanelItem.GridKey], Is.EqualTo("off"));
        });
        var again = await RenderAsync("panels/loft");
        Assert.That(again.Find(".dcc-editor-grid").GetAttribute("visibility"), Is.EqualTo("hidden"), "kept for the next visit");
    }

    [Test]
    public async Task Full_screen_fills_the_window_and_escape_leaves_it() {
        var cut = await RenderAsync("panels/yard");
        Assert.That(cut.FindAll(".dcc-pe-full"), Is.Empty);

        Click(cut, "Full screen");
        Assert.That(cut.FindAll(".dcc-pe-full"), Has.Count.EqualTo(1));

        Press(cut, 1, 1); // a piece picked: the first Escape unpicks it, the next leaves full screen
        Act(() => cut.Find(".dcc-editor-canvas").KeyDown("Escape"));
        Assert.That(cut.FindAll(".dcc-pe-full"), Has.Count.EqualTo(1));
        Act(() => cut.Find(".dcc-editor-canvas").KeyDown("Escape"));
        Assert.That(cut.FindAll(".dcc-pe-full"), Is.Empty);
    }
}
