using Bunit;
using DCCRailway.Web.Components.Lists;

namespace DCCRailway.Web.Test;

/// <summary>The parts every list page shares (R4a): tabs with counts, the search and filter row, the details card.</summary>
[TestFixture]
public class ListPartsTests {
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    [Test]
    public void Tabs_say_title_and_count_and_mark_the_one_on() {
        var cut = _ctx.Render<ListTabs>(p => p
            .Add(t => t.Label, "Kinds")
            .Add(t => t.Tabs, new[] {
                new ListTab("Turnouts", 2, "accessories/turnouts", true),
                new ListTab("Lights", 0, "accessories/lights", false),
                new ListTab("Stock", null, "stock", false)
            }));
        var links = cut.FindAll("nav.dcc-list-tabs a.dcc-b.dcc-b--sm");
        Assert.Multiple(() => {
            Assert.That(cut.Find("nav").GetAttribute("aria-label"), Is.EqualTo("Kinds"));
            Assert.That(links.Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "Turnouts, 2", "Lights, 0", "Stock" }));
            Assert.That(links.Select(a => a.ClassList.Contains("dcc-b--on")), Is.EqualTo(new[] { true, false, false }));
            Assert.That(links[0].GetAttribute("aria-current"), Is.EqualTo("page"));
            Assert.That(links[1].GetAttribute("aria-current"), Is.Null);
            Assert.That(links[2].GetAttribute("href"), Is.EqualTo("stock"));
        });
    }

    [Test]
    public void Filter_reports_what_is_typed() {
        string? typed = null;
        var cut = _ctx.Render<ListFilter>(p => p
            .Add(f => f.Placeholder, "Name or address")
            .Add(f => f.SearchChanged, (string? s) => typed = s)
            .Add(f => f.Filters, new[] { new ListTab("All areas", null, "accessories", true), new ListTab("Yard", 1, "accessories?area=Yard", false) }));
        var input = cut.Find(".dcc-list-filter .dcc-fsearch input[type=search]");
        input.Input("t1");
        Assert.Multiple(() => {
            Assert.That(typed, Is.EqualTo("t1"));
            Assert.That(input.GetAttribute("placeholder"), Is.EqualTo("Name or address"));
            Assert.That(input.GetAttribute("aria-label"), Is.EqualTo("Name or address"));
            Assert.That(cut.FindAll(".dcc-list-filter a.dcc-b--sm").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "All areas", "Yard, 1" }));
        });
    }

    [Test]
    public void Details_show_a_dash_for_a_missing_fact() {
        var cut = _ctx.Render<DetailsCard>(p => p
            .Add(d => d.Title, "t1 Main crossover")
            .Add(d => d.Facts, new (string, string?)[] { ("Moves", "Accessory 1 on sim"), ("Used by", null) }));
        var values = cut.FindAll("dl.dcc-kv dd");
        Assert.Multiple(() => {
            Assert.That(cut.Find("aside.dcc-details").GetAttribute("aria-label"), Is.EqualTo("t1 Main crossover"));
            Assert.That(cut.Find(".dcc-card-h-title").TextContent, Is.EqualTo("t1 Main crossover"));
            Assert.That(cut.Find(".dcc-card-h-title").GetAttribute("title"), Is.EqualTo("t1 Main crossover"));
            Assert.That(cut.FindAll("dl.dcc-kv dt").Select(d => d.TextContent), Is.EqualTo(new[] { "Moves", "Used by" }));
            Assert.That(values[0].TextContent, Is.EqualTo("Accessory 1 on sim"));
            Assert.That(values[1].ClassList, Does.Contain("is-none"));
            Assert.That(values[1].TextContent, Is.EqualTo("—"));
        });
    }
}
