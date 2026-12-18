using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>The import page's rules without the page: the edits the kept rows make, and a refusal's messages sorted onto rows.</summary>
[TestFixture]
public class ImportRowsTests {
    private static ImportItem Turnout(string id, ImportChange change = ImportChange.New) =>
        new(ConfigKind.Turnouts, id, "Proposed", "Proposed area", "1", change,
            JsonSerializer.SerializeToElement(new { id, connection = "sim", address = 1, startup = "none", name = "Proposed", area = "Proposed area" }));

    private static ImportItem Loco(string id) =>
        new(ConfigKind.Locos, id, "Goat", null, "7", ImportChange.New, JsonSerializer.SerializeToElement(new { id, address = 7, name = "Goat" }));

    private static ImportItem Sensor(string id) =>
        new(ConfigKind.Sensors, id, null, null, "47:1", ImportChange.New, JsonSerializer.SerializeToElement(new { id, connection = "sim", aiu = "47:1" }));

    private static JsonElement Item(ConfigEdit edit) => edit switch {
        ConfigEdit.Add a    => a.Item,
        ConfigEdit.Update u => u.Item,
        _                   => throw new AssertionException($"not an add or update: {edit}")
    };

    [Test]
    public void An_included_new_row_is_an_add_with_the_name_and_area_typed() {
        var edits = ImportRows.Edits([ImportRow.Of(Turnout("NT1")) with { Name = "Track 1", Area = "Yard" }]);

        Assert.That(edits, Has.Count.EqualTo(1));
        Assert.That(edits[0], Is.TypeOf<ConfigEdit.Add>());
        Assert.That(((ConfigEdit.Add)edits[0]).Kind, Is.EqualTo(ConfigKind.Turnouts));
        var item = Item(edits[0]);
        Assert.That((item.GetProperty("name").GetString(), item.GetProperty("area").GetString(), item.GetProperty("address").GetInt32()),
            Is.EqualTo(("Track 1", "Yard", 1)));
    }

    [Test]
    public void A_changed_row_is_an_update_of_its_id() {
        var edits = ImportRows.Edits([ImportRow.Of(Turnout("NT1", ImportChange.Changed))]);

        Assert.That(edits.Single(), Is.TypeOf<ConfigEdit.Update>());
        var u = (ConfigEdit.Update)edits.Single();
        Assert.That((u.Kind, u.Id), Is.EqualTo((ConfigKind.Turnouts, "NT1")));
    }

    [Test]
    public void A_row_left_out_sends_nothing() {
        var edits = ImportRows.Edits([ImportRow.Of(Turnout("NT1")), ImportRow.Of(Turnout("NT2")) with { Included = false }]);

        Assert.That(edits.Select(e => Item(e).GetProperty("id").GetString()), Is.EqualTo(new[] { "NT1" }));
    }

    [Test]
    public void A_blank_name_or_area_is_left_out_of_the_item() {
        var item = Item(ImportRows.Edits([ImportRow.Of(Turnout("NT1")) with { Name = " ", Area = "" }]).Single());

        Assert.That((item.TryGetProperty("name", out _), item.TryGetProperty("area", out _)), Is.EqualTo((false, false)));
    }

    [Test]
    public void A_name_is_trimmed() {
        var item = Item(ImportRows.Edits([ImportRow.Of(Turnout("NT1")) with { Name = "  Track 1 " }]).Single());

        Assert.That(item.GetProperty("name").GetString(), Is.EqualTo("Track 1"));
    }

    [Test]
    public void A_loco_row_never_gains_an_area() {
        var item = Item(ImportRows.Edits([ImportRow.Of(Loco("Goat")) with { Area = "Yard" }]).Single());

        Assert.That(item.TryGetProperty("area", out _), Is.False);
        Assert.That(item.GetProperty("name").GetString(), Is.EqualTo("Goat"));
    }

    [Test]
    public void A_changed_loco_keeps_the_name_its_item_has_when_the_proposal_names_none() {
        var loco = new ImportItem(ConfigKind.Locos, "4401", null, null, "4401", ImportChange.Changed,
            JsonSerializer.SerializeToElement(new { id = "4401", address = 4401, name = "Big Boy" }));

        var row = ImportRow.Of(loco);
        var item = Item(ImportRows.Edits([row]).Single());

        Assert.That((row.Name, item.GetProperty("name").GetString()), Is.EqualTo(("Big Boy", "Big Boy")));
    }

    [Test]
    public void Messages_go_to_their_rows_by_kind_and_id() {
        var result = EditResult.Refused([new ConfigMessage("a", "sensors", "S1"), new ConfigMessage("b", null, "T9"), new ConfigMessage("c", "railway", null)]);

        var (byRow, others) = ImportRows.Messages(result, [ImportRow.Of(Sensor("S1")), ImportRow.Of(Turnout("S1"))]);

        Assert.That(byRow[(ConfigKind.Sensors, "S1")], Is.EqualTo(new[] { "a" }));
        Assert.That(byRow.ContainsKey((ConfigKind.Turnouts, "S1")), Is.False);
        Assert.That(others, Is.EqualTo(new[] { "b", "c" }));
    }

    [Test]
    public void A_message_with_no_kind_goes_to_the_row_with_its_id() {
        var result = EditResult.Refused([new ConfigMessage("a", null, "NT1")]);

        var (byRow, others) = ImportRows.Messages(result, [ImportRow.Of(Turnout("NT1"))]);

        Assert.That((byRow[(ConfigKind.Turnouts, "NT1")], others), Is.EqualTo((new[] { "a" }, Array.Empty<string>())));
    }

    [TestCase(ConfigKind.Lines)]
    [TestCase(ConfigKind.Panels)]
    public void A_line_or_panel_row_never_gains_an_area(ConfigKind kind) {
        var proposed = new ImportItem(kind, "main", null, null, null, ImportChange.New, JsonSerializer.SerializeToElement(new { id = "main", name = "Main line" }));
        var row = ImportRow.Of(proposed) with { Area = "Yard" };

        Assert.That(ImportRows.HasArea(kind), Is.False);
        Assert.That(Item(ImportRows.Edits([row]).Single()).TryGetProperty("area", out _), Is.False);
    }

    [Test]
    public void A_result_without_items_puts_every_error_above() {
        var (byRow, others) = ImportRows.Messages(EditResult.Refused(["x"]), [ImportRow.Of(Turnout("NT1"))]);

        Assert.That((byRow.Count, others), Is.EqualTo((0, new[] { "x" })));
    }

    [TestCase(ConfigKind.Turnouts, "Turnout")]
    [TestCase(ConfigKind.Signals, "Signal")]
    [TestCase(ConfigKind.Locos, "Loco")]
    [TestCase(ConfigKind.Lines, "Line")]
    [TestCase(ConfigKind.Panels, "Panel")]
    [TestCase(ConfigKind.SignalSystems, "signal-systems")]
    public void Each_kind_has_a_noun(ConfigKind kind, string noun) => Assert.That(ImportRows.Noun(kind), Is.EqualTo(noun));
}
