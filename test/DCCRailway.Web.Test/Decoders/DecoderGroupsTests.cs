using DCCRailway.Service.Api;
using DCCRailway.Web.Decoders;

namespace DCCRailway.Web.Test.Decoders;

/// <summary>A decoder's settings in groups (R5, prototype §9), worked out from each setting's first CV.</summary>
[TestFixture]
public class DecoderGroupsTests {
    private static DecoderSetting S(string label, params int[] cvs) =>
        new(label, label, DecoderSetting.Number, cvs, "VVVVVVVV", 0, 255, null, [], null);

    [Test]
    public void Settings_go_in_their_groups_in_the_groups_order_and_empty_ones_are_left_out() {
        var groups = DecoderGroups.Of([S("Accel", 3), S("Short address", 1), S("Master volume", 63), S("Config", 29), S("Vstart", 2),
                                       S("Maker", 8), S("F0 map", 33), S("Consist address", 19), S("Headlight effect", 49), S("Long address", 17, 18)]);

        Assert.That(groups.Select(g => (g.Name, string.Join(",", g.Settings.Select(s => s.Label)))), Is.EqualTo(new[] {
            ("Address and basics", "Short address,Config,Maker,Long address"), ("Speed and motion", "Accel,Vstart"), ("Lights", "Headlight effect"),
            ("Sound", "Master volume"), ("Function keys", "F0 map"), ("Consist", "Consist address")
        }));
    }

    [Test]
    public void Settings_with_no_known_cv_are_other() {
        var groups = DecoderGroups.Of([S("Brake", 179), S("Thing", 300)]);

        Assert.That(groups.Select(g => (g.Name, g.Settings.Count)), Is.EqualTo(new[] { ("Advanced", 2) }));
    }

    [Test]
    public void A_sound_label_wins_over_its_cv() {
        var groups = DecoderGroups.Of([S("Sound volume", 3), S("Horn sound", 200)]);

        Assert.That(groups.Single().Name, Is.EqualTo("Sound"));
    }
}
