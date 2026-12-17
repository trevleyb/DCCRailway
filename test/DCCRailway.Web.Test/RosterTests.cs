using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test;

/// <summary><see cref="Roster"/>: searching, narrowing and sorting the locos.</summary>
[TestFixture]
public class RosterTests {
    /// <summary>gp9 (CN 4204, at 3204, long), switcher (CP 6501, at 42), cn900 (CN 900, at 900), and rs3 with no road.</summary>
    internal static ConfigSnapshot Locos() => FakeControl.SnapshotOf(locos: [
        new LocoConfig("gp9", 3204, "sim", true) {
            Name = "GP9", Road = "CN", RoadNumber = "4204", Tags = ["Diesel", "mainline"], Owner = "Trev", Era = "1960s", Status = "In service",
            Functions = [new LocoFunction(0, "Headlight"), new LocoFunction(2, "Horn", true)]
        },
        new LocoConfig("switcher", 42, "sim") { Name = "Switcher", Road = "CP", RoadNumber = "6501", Tags = ["diesel", "yard"], Status = "In service" },
        new LocoConfig("cn900", 900, "sim", true) { Name = "Mike", Road = "CN", RoadNumber = "900", Tags = ["Steam"], Status = "Workshop" },
        new LocoConfig("rs3", 7, "sim")
    ]).Config;

    private static IReadOnlyList<string> Ids(IReadOnlyList<LocoConfig> locos) => locos.Select(l => l.Id).ToList();

    [Test]
    public void Every_word_must_match_some_field() {
        var c = Locos();

        Assert.That(Ids(Roster.Query(c, "cn 4204", null, null, RosterSort.Id)), Is.EqualTo(new[] { "gp9" }));
        Assert.That(Roster.Query(c, "cn switcher", null, null, RosterSort.Id), Is.Empty);
        Assert.That(Ids(Roster.Query(c, "  HORN ", null, null, RosterSort.Id)), Is.EqualTo(new[] { "gp9" }), "a function label");
        Assert.That(Ids(Roster.Query(c, "42", null, null, RosterSort.Id)), Is.EqualTo(new[] { "gp9", "switcher" }), "the address as digits, and 4204");
        Assert.That(Ids(Roster.Query(c, "trev 1960s", null, null, RosterSort.Id)), Is.EqualTo(new[] { "gp9" }), "owner and era");
        Assert.That(Ids(Roster.Query(c, "workshop", null, null, RosterSort.Id)), Is.EqualTo(new[] { "cn900" }), "status");
        Assert.That(Ids(Roster.Query(c, "yard", null, null, RosterSort.Id)), Is.EqualTo(new[] { "switcher" }), "a tag");
        Assert.That(Roster.Query(c, "", null, null, RosterSort.Id), Has.Count.EqualTo(4));
    }

    [Test]
    public void A_tag_and_a_status_narrow_ignoring_case() {
        var c = Locos();

        Assert.That(Ids(Roster.Query(c, null, "DIESEL", null, RosterSort.Id)), Is.EqualTo(new[] { "gp9", "switcher" }));
        Assert.That(Ids(Roster.Query(c, null, "diesel", "in SERVICE", RosterSort.Id)), Is.EqualTo(new[] { "gp9", "switcher" }));
        Assert.That(Ids(Roster.Query(c, null, null, "workshop", RosterSort.Id)), Is.EqualTo(new[] { "cn900" }));
        Assert.That(Roster.Query(c, null, null, "in serv", RosterSort.Id), Is.Empty, "a status matches whole");
    }

    [Test]
    public void Sort_by_road_then_number_naturally() {
        Assert.That(Ids(Roster.Query(Locos(), null, null, null, RosterSort.Road)), Is.EqualTo(new[] { "cn900", "gp9", "switcher", "rs3" }),
            "CN 900 before CN 4204; no road last");
    }

    [Test]
    public void Sort_by_address_is_numeric() {
        Assert.That(Ids(Roster.Query(Locos(), null, null, null, RosterSort.Address)), Is.EqualTo(new[] { "rs3", "switcher", "cn900", "gp9" }));
    }

    [Test]
    public void Sort_by_name_falls_back_to_the_id() {
        Assert.That(Ids(Roster.Query(Locos(), null, null, null, RosterSort.Name)), Is.EqualTo(new[] { "gp9", "cn900", "rs3", "switcher" }));
    }

    [Test]
    public void Tags_are_listed_once_with_the_first_spelling() {
        Assert.That(Roster.Tags(Locos()), Is.EqualTo(new[] { "Diesel", "mainline", "Steam", "yard" }));
        Assert.That(Roster.Statuses(Locos()), Is.EqualTo(new[] { "In service", "Workshop" }));
    }
}
