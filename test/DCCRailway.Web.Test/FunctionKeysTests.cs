using AngleSharp.Dom;
using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;

namespace DCCRailway.Web.Test;

/// <summary>A loco's function keys (R5, prototype §2d): F0 to F28 in two side-by-side tables, each key's name, how it behaves and a ★.</summary>
[TestFixture]
public class FunctionKeysTests {
    private BunitContext _ctx = null!;
    private IReadOnlyList<LocoFunction> _sent = [];

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    private IRenderedComponent<FunctionKeys> Render(params LocoFunction[] functions) {
        _sent = functions;
        return _ctx.Render<FunctionKeys>(p => p.Add(c => c.Functions, functions).Add(c => c.FunctionsChanged, (IReadOnlyList<LocoFunction> v) => _sent = v));
    }

    private static IElement Key(IRenderedComponent<FunctionKeys> cut, int n) => cut.Find($"tr[data-key='{n}']");

    [Test]
    public void F0_to_F14_and_F15_to_F28_are_two_tables() {
        var cut = Render(new LocoFunction(0, "Headlight"));

        var tables = cut.FindAll("table.dcc-fkeys-table");
        Assert.Multiple(() => {
            Assert.That(tables, Has.Count.EqualTo(2));
            Assert.That(tables[0].QuerySelectorAll("thead th").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Key", "Name on the throttle", "Behaves as", "Fav." }));
            Assert.That(tables[0].QuerySelectorAll("tbody tr").Select(r => r.GetAttribute("data-key")), Is.EqualTo(Enumerable.Range(0, 15).Select(n => n.ToString())));
            Assert.That(tables[1].QuerySelectorAll("tbody tr").Select(r => r.GetAttribute("data-key")), Is.EqualTo(Enumerable.Range(15, 14).Select(n => n.ToString())));
            Assert.That(Key(cut, 0).QuerySelector("input")!.GetAttribute("value"), Is.EqualTo("Headlight"));
            Assert.That(Key(cut, 0).QuerySelector("input")!.GetAttribute("aria-label"), Is.EqualTo("Name of F0"));
        });
    }

    [Test]
    public void Naming_a_key_adds_it_in_order_and_clearing_it_leaves_it_out() {
        var cut = Render(new LocoFunction(0, "Headlight"), new LocoFunction(2, "Horn", true));

        Key(cut, 1).QuerySelector("input")!.Input("Bell");
        Assert.That(_sent.Select(f => (f.Number, f.Label)), Is.EqualTo(new[] { (0, "Headlight"), (1, "Bell"), (2, "Horn") }));

        cut.Render(p => p.Add(c => c.Functions, _sent));
        Key(cut, 0).QuerySelector("input")!.Input("");
        Assert.That(_sent.Select(f => f.Number), Is.EqualTo(new[] { 1, 2 }), "a key with no name, held or ★ is not kept");
    }

    [Test]
    public void While_held_makes_it_momentary() {
        var cut = Render(new LocoFunction(2, "Horn"));

        var select = Key(cut, 2).QuerySelector("select")!;
        Assert.That(select.QuerySelectorAll("option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "On and off", "While held" }));
        select.Change("held");

        Assert.That(_sent.Single().Momentary, Is.True);
    }

    [Test]
    public void The_star_puts_a_key_in_favourites() {
        var cut = Render(new LocoFunction(0, "Headlight"));
        var star = Key(cut, 0).QuerySelector("button.dcc-fav")!;
        Assert.That((star.GetAttribute("aria-pressed"), star.GetAttribute("aria-label")), Is.EqualTo(("false", "F0 in Favourites")));

        star.Click();

        Assert.That(_sent.Single().Favourite, Is.True);
        cut.Render(p => p.Add(c => c.Functions, _sent));
        Assert.That(Key(cut, 0).QuerySelector("button.dcc-fav")!.GetAttribute("aria-pressed"), Is.EqualTo("true"));
    }

    [Test]
    public void Rows_past_28_go_in_the_second_table() {
        var cut = Render(new LocoFunction(31, "Coupler") { Icon = "coupler" }, new LocoFunction(3, "Bell"), new LocoFunction(3, "Bell again"));

        Assert.That(cut.FindAll("table.dcc-fkeys-table")[1].QuerySelectorAll("tbody tr").Select(r => r.GetAttribute("data-key")).Last(), Is.EqualTo("31"));
        Key(cut, 3).QuerySelector("input")!.Input("Bell 1");
        Assert.That(_sent.Select(f => (f.Number, f.Label, f.Icon)), Is.EqualTo(new[] { (3, "Bell 1", (string?)null), (3, "Bell again", null), (31, "Coupler", "coupler") }),
            "an old file's second row of one number and its F31 are kept as they were");
    }

    [Test] // final review I1: the server refuses a key with no name, so clearing the name removes the key whatever else it had
    public void Clearing_a_held_or_starred_keys_name_removes_it() {
        var cut = Render(new LocoFunction(2, "Horn", true) { Favourite = true }, new LocoFunction(3, "Bell"));

        Key(cut, 2).QuerySelector("input")!.Input("");
        Assert.That(_sent.Select(f => f.Number), Is.EqualTo(new[] { 3 }));

        cut.Render(p => p.Add(c => c.Functions, _sent));
        Key(cut, 5).QuerySelector("button.dcc-fav")!.Click();
        Assert.That(_sent.Select(f => f.Number), Is.EqualTo(new[] { 3 }), "a ★ on a key with no name is not kept");
    }
}
