using DCCRailway.Service.Config;

namespace DCCRailway.Service.Test.Config;

/// <summary>A turntable's stopping positions: the angle of each step, the far end, and the step ranges typed on the page.</summary>
[TestFixture]
public class TurntableStepsTests {
    [Test]
    public void Angle_follows_the_step() => Assert.Multiple(() => {
        Assert.That(TurntableSteps.Angle(1, 18), Is.EqualTo(0));
        Assert.That(TurntableSteps.Angle(3, 18), Is.EqualTo(40));
        Assert.That(TurntableSteps.Angle(18, 18), Is.EqualTo(340));
    });

    [Test]
    public void Far_end_is_half_way_round() => Assert.Multiple(() => {
        Assert.That(TurntableSteps.FarEnd(3, 18, true), Is.EqualTo(12));
        Assert.That(TurntableSteps.FarEnd(12, 18, true), Is.EqualTo(3));
        Assert.That(TurntableSteps.FarEnd(10, 18, true), Is.EqualTo(1));
        Assert.That(TurntableSteps.FarEnd(3, 18, false), Is.Null);
    });

    [Test]
    public void Ranges_parse_forgivingly_and_name_what_is_wrong() {
        var good = TurntableSteps.Parse("1–6, 10-12,15 – 18", 18, out var none);
        var backwards = TurntableSteps.Parse("6-1", 18, out _);
        var bad = TurntableSteps.Parse("0, 19, a", 18, out var problems);
        var gaps = TurntableSteps.Parse("1-2,,4 ", 18, out var noGaps);
        Assert.Multiple(() => {
            Assert.That(good, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 10, 11, 12, 15, 16, 17, 18 }));
            Assert.That(none, Is.Empty);
            Assert.That(backwards, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6 }));
            Assert.That(bad, Is.Empty);
            Assert.That(problems, Is.EqualTo(new[] { "'0' is not a step: steps start at 1", "'19' is beyond 18 steps", "'a' is not a step or a range" }));
            Assert.That(gaps, Is.EqualTo(new[] { 1, 2, 4 }));
            Assert.That(noGaps, Is.Empty);
        });
    }

    [Test]
    public void Format_writes_runs() => Assert.Multiple(() => {
        Assert.That(TurntableSteps.Format([1, 2, 3, 4, 5, 6, 10, 11, 12, 15, 16, 17, 18]), Is.EqualTo("1–6, 10–12, 15–18"));
        Assert.That(TurntableSteps.Format([5, 1, 2]), Is.EqualTo("1, 2, 5"));
        Assert.That(TurntableSteps.Format([]), Is.EqualTo(""));
    });
}
