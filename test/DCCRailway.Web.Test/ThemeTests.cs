using Bunit;
using Radzen;

namespace DCCRailway.Web.Test;

[TestFixture]
public class ThemeTests {
    [Test]
    public void Home_renders_inside_the_layout() {
        using var ctx = new BunitContext();
        ctx.Services.AddRadzenComponents();
        var cut = ctx.Render<DCCRailway.Web.Shell.MainLayout>(layout => layout.Add(l => l.Body, page => {
            page.OpenComponent<DCCRailway.Web.Pages.Home>(0);
            page.CloseComponent();
        }));
        Assert.That(cut.Find("main h1").TextContent, Is.EqualTo("DCCRailway"));
    }

    [Test]
    public void Theme_sets_the_palette() {
        var css = File.ReadAllText(Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "fascia.css"));
        Assert.That(css, Does.Contain("#E3E7DF").And.Contain("#17262B").And.Contain("Barlow"));
    }
}
