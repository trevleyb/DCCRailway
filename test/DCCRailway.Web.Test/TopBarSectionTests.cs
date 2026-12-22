using DCCRailway.Web.Shell;

namespace DCCRailway.Web.Test;

/// <summary>
/// Which top-bar page is current: every page belongs to one, so the bar always says where you are (deferred minor of the 7B
/// review: none was current on /stock and /trains).
/// </summary>
[TestFixture]
public class TopBarSectionTests {
    [TestCase("run", "run")]
    [TestCase("status", "status")]
    [TestCase("throttle", "throttle")]
    [TestCase("routes/r1", "routes")]
    [TestCase("add/routes", "routes")]
    [TestCase("routes/suggest", "routes")]
    [TestCase("accessories/turnouts/t1", "accessories")]
    [TestCase("add/turnouts", "accessories")]
    [TestCase("add/turnouts/range", "accessories")]
    [TestCase("signal-systems/demo", "accessories")]
    [TestCase("rule-books/demo", "accessories")]
    [TestCase("roster/gp9", "roster")]
    [TestCase("add/locos", "roster")]
    [TestCase("stock", "roster")]
    [TestCase("stock/bx1", "roster")]
    [TestCase("add/stock", "roster")]
    [TestCase("trains", "roster")]
    [TestCase("add/trains", "roster")]
    [TestCase("connections/nce", "connections")]
    [TestCase("add/connections", "connections")]
    [TestCase("settings/plan", "settings")]
    [TestCase("panels/yard", "settings")]
    [TestCase("add/panels", "settings")]
    [TestCase("layouts", "settings")]
    [TestCase("stock?return=%2Froster", "roster")]
    public void Each_page_has_its_top_bar_section(string path, string section) =>
        Assert.That(TopBar.SectionOf(path), Is.EqualTo(section));

    [Test]
    public void The_home_page_has_none() => Assert.That(TopBar.SectionOf(""), Is.Null);
}
