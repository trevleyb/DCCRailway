using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test.Panels;

/// <summary>Which loco a train tag on the plan drives.</summary>
public class TrainTagsTests {
    private static readonly DCCRailway.Service.Api.ConfigSnapshot Config = FakeControl.SnapshotOf(locos: [new LocoConfig("4472", 3, null), new LocoConfig("60103", 4, null)]).Config
        with { Trains = [new TrainConfig("Local", ["60103", "4472"], [])] };

    [Test]
    public void A_tag_that_is_a_loco_id_drives_that_loco() => Assert.That(TrainTags.Loco(Config, "4472"), Is.EqualTo("4472"));

    [Test]
    public void A_tag_that_is_a_train_id_drives_its_first_loco() => Assert.That(TrainTags.Loco(Config, "Local"), Is.EqualTo("60103"));

    [Test]
    public void A_tag_that_names_nothing_drives_nothing() =>
        Assert.Multiple(() => {
            Assert.That(TrainTags.Loco(Config, "9F"), Is.Null);
            Assert.That(TrainTags.Loco(Config, "local"), Is.Null, "ids are exact");
        });

    [Test]
    public void A_train_whose_loco_is_gone_drives_nothing() =>
        Assert.That(TrainTags.Loco(Config with { Trains = [new TrainConfig("Ghost", ["gone"], [])] }, "Ghost"), Is.Null);
}
