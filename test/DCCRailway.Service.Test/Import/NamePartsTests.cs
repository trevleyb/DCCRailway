using DCCRailway.Service.Import;

namespace DCCRailway.Service.Test.Import;

/// <summary><see cref="NameParts.Split"/>: "Area: (address) Name" in a source file becomes an area and a name.</summary>
[TestFixture]
public class NamePartsTests {
    [TestCase("Shorthills: (110) Horseshoe Canyon Crossover", 110, "Shorthills", "Horseshoe Canyon Crossover")]
    [TestCase("Chelsea Yard: (132) Track 3 West", 132, "Chelsea Yard", "Track 3 West")]
    [TestCase("Torch River Forest Crossover (148)", 148, null, "Torch River Forest Crossover")]
    [TestCase("Yard-Signal : Service Track East - Green", 401, "Yard-Signal", "Service Track East - Green")]
    [TestCase("PSX-POWER: Yard", 2001, "PSX-POWER", "Yard")]
    [TestCase("B01: (47:1) Helix to Staging East", 1, null, "B01: (47:1) Helix to Staging East")] // a code, not an area
    [TestCase("B99: Chelsea Yard", 5, null, "B99: Chelsea Yard")]
    [TestCase("47:1-Helix to Staging East", 736, null, "47:1-Helix to Staging East")] // no space after the colon
    [TestCase("Chelsea Yard: (999) Track 1", 128, "Chelsea Yard", "(999) Track 1")]   // only its own address is dropped
    [TestCase("SM138D", 138, null, "SM138D")]
    [TestCase("  ", 1, null, null)]
    [TestCase(null, null, null, null)]
    public void A_name_splits_into_area_and_name(string? raw, int? address, string? area, string? name) =>
        Assert.That(NameParts.Split(raw, address), Is.EqualTo((area, name)));
}
