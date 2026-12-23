using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Throttle;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>R7b (§1c): a loco's keys cut into pages of 8: Favourites first, then F0–F7, F8–F15, … up to its last key.</summary>
[TestFixture]
public class FunctionPagingTests {
    private static LocoConfig Loco(int last, params int[] favourites) => new("gp9", 3, null) {
        Functions = Enumerable.Range(0, last + 1).Select(n => new LocoFunction(n, $"Key {n}") { Favourite = favourites.Contains(n) }).ToList()
    };

    [Test]
    public void A_loco_to_F28_has_favourites_then_four_pages() {
        var pages = FunctionPaging.Pages(Loco(28, 0, 2, 16));

        Assert.Multiple(() => {
            Assert.That(pages.Select(p => p.Title), Is.EqualTo(new[] { "Favourites", "F0–F7", "F8–F15", "F16–F23", "F24–F28" }));
            Assert.That(pages.All(p => p.Slots.Count == 8), Is.True, "always 8 slots");
            Assert.That(pages[0].Slots.Select(f => f?.Number), Is.EqualTo(new int?[] { 0, 2, 16, null, null, null, null, null }));
            Assert.That(pages[4].Slots.Select(f => f?.Number), Is.EqualTo(new int?[] { 24, 25, 26, 27, 28, null, null, null }));
        });
    }

    [Test]
    public void No_favourites_starts_at_F0() =>
        Assert.That(FunctionPaging.Pages(Loco(9)).Select(p => p.Title), Is.EqualTo(new[] { "F0–F7", "F8–F9" }));

    [Test]
    public void A_loco_with_six_keys_has_one_page() {
        var pages = FunctionPaging.Pages(Loco(5));

        Assert.That(pages.Select(p => p.Title), Is.EqualTo(new[] { "F0–F5" }));
        Assert.That(pages[0].Slots.Skip(6), Is.All.Null);
    }

    [Test]
    public void A_station_to_F68_has_more_pages() =>
        Assert.That(FunctionPaging.Pages(Loco(68)).Select(p => p.Title).Last(), Is.EqualTo("F64–F68"));

    [Test]
    public void Nine_favourites_make_two_favourite_pages() =>
        Assert.That(FunctionPaging.Pages(Loco(12, 0, 1, 2, 3, 4, 5, 6, 7, 8)).Select(p => p.Title).Take(3),
            Is.EqualTo(new[] { "Favourites", "Favourites 2", "F0–F7" }));

    [Test]
    public void An_unnamed_number_in_range_is_a_key() {
        var loco = new LocoConfig("gp9", 3, null) { Functions = [new LocoFunction(0, "Light"), new LocoFunction(3, "Smoke")] };

        var slots = FunctionPaging.Pages(loco).Single().Slots;

        Assert.That(slots.Take(4).Select(f => (f?.Number, f?.Label)), Is.EqualTo(new (int?, string?)[] { (0, "Light"), (1, "F1"), (2, "F2"), (3, "Smoke") }));
        Assert.That(FunctionPaging.Named(slots[1]!, loco), Is.False);
        Assert.That(FunctionPaging.Named(slots[3]!, loco), Is.True);
    }
}
