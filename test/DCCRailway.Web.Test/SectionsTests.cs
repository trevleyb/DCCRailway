using DCCRailway.Web.Shell;

namespace DCCRailway.Web.Test;

/// <summary>The sections every page belongs to, in the sidebar's order (2026-12-23 refresh): Layouts is now its own section.</summary>
[TestFixture]
public class SectionsTests {
    [TestCase("run", Section.Run)]
    [TestCase("status", Section.Status)]
    [TestCase("throttle", Section.Throttle)]
    [TestCase("routes/r1", Section.Routes)]
    [TestCase("add/routes", Section.Routes)]
    [TestCase("routes/suggest", Section.Routes)]
    [TestCase("accessories/turnouts/t1", Section.Accessories)]
    [TestCase("add/turnouts", Section.Accessories)]
    [TestCase("add/turnouts/range", Section.Accessories)]
    [TestCase("signal-systems/demo", Section.Accessories)]
    [TestCase("rule-books/demo", Section.Accessories)]
    [TestCase("roster/gp9", Section.Roster)]
    [TestCase("add/locos", Section.Roster)]
    [TestCase("stock", Section.Roster)]
    [TestCase("stock/bx1", Section.Roster)]
    [TestCase("add/stock", Section.Roster)]
    [TestCase("trains", Section.Roster)]
    [TestCase("add/trains", Section.Roster)]
    [TestCase("connections/nce", Section.Connections)]
    [TestCase("add/connections", Section.Connections)]
    [TestCase("settings/plan", Section.Settings)]
    [TestCase("panels", Section.Panels)]
    [TestCase("panels/yard", Section.Panels)]
    [TestCase("add/panels", Section.Panels)]
    [TestCase("layouts", Section.Layouts)]
    [TestCase("stock?return=%2Froster", Section.Roster)]
    [TestCase("layouts/new", Section.Layouts)]
    public void Each_page_has_its_section(string path, Section section) => Assert.That(Sections.Of(path), Is.EqualTo(section));

    [Test]
    public void The_home_page_has_none() => Assert.That(Sections.Of(""), Is.Null);

    [Test]
    public void All_lists_the_ten_in_the_sidebars_order() =>
        Assert.That(Sections.All.Select(s => (s.Section, s.Href, s.Text)), Is.EqualTo(new[] {
            (Section.Run, "run", "Run trains"), (Section.Status, "status", "Status"), (Section.Throttle, "throttle", "Throttle"),
            (Section.Routes, "routes", "Routes"), (Section.Accessories, "accessories", "Accessories"), (Section.Panels, "panels", "Panels"), (Section.Roster, "roster", "Roster"),
            (Section.Connections, "connections", "Connections"), (Section.Layouts, "layouts", "Layouts"), (Section.Settings, "settings", "Settings"),
        }));

    [Test]
    public void Connections_layouts_and_settings_are_set_up() =>
        Assert.That(Sections.All.Where(s => Sections.IsSetUp(s.Section)).Select(s => s.Section),
            Is.EqualTo(new[] { Section.Connections, Section.Layouts, Section.Settings }));
}
