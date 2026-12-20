using DCCRailway.Service.Rules;
using DCCRailway.Service.Topology;

namespace DCCRailway.Api.Test;

/// <summary>Fitting what a signal protects to a rule book's pattern, slot by slot, by kind and order.</summary>
public class SignalBindingsTests {
    private static readonly PatternInfo BlockSignal = new("block-signal", [new SlotInfo("next", "block"), new SlotInfo("nextSignal", "signal")]);

    private static readonly PatternInfo TurnoutSignal = new("turnout-signal", [
        new SlotInfo("next", "block"), new SlotInfo("turnout", "turnout"), new SlotInfo("diverging", "block"),
        new SlotInfo("nextSignal", "signal"), new SlotInfo("divSignal", "signal")]);

    private static SignalSystemInfo Book(params PatternInfo[] patterns) => new("demo", true, [], [], patterns);

    private static readonly SignalProtection AtBlock = new("s1", null, "B", "s2", Problems: []);
    private static readonly SignalProtection AtTurnout = new("s1", null, "B", "sb", "t1", "C", "sc", []);

    [Test]
    public void A_block_signal_fills_block_signal() {
        var fit = SignalBindings.Fit(Book(TurnoutSignal, BlockSignal), AtBlock)!;

        Assert.Multiple(() => {
            Assert.That(fit.Pattern, Is.EqualTo("block-signal"));
            Assert.That(fit.Rules, Is.EquivalentTo(new Dictionary<string, string> { ["pattern"] = "block-signal", ["next"] = "B", ["nextSignal"] = "s2" }));
            Assert.That(fit.Why, Is.Empty);
        });
    }

    [Test]
    public void A_turnout_signal_fills_turnout_signal_in_slot_order() =>
        Assert.That(SignalBindings.Fit(Book(BlockSignal, TurnoutSignal), AtTurnout)!.Rules, Is.EquivalentTo(new Dictionary<string, string> {
            ["pattern"] = "turnout-signal", ["next"] = "B", ["turnout"] = "t1", ["diverging"] = "C", ["nextSignal"] = "sb", ["divSignal"] = "sc" }));

    [Test]
    public void A_missing_next_signal_leaves_its_slot_out() =>
        Assert.That(SignalBindings.Fit(Book(BlockSignal), AtBlock with { NextSignal = null })!.Rules.Keys, Is.EquivalentTo(new[] { "pattern", "next" }));

    [Test]
    public void No_fitting_pattern_says_why() {
        var fit = SignalBindings.Fit(Book(BlockSignal), AtTurnout)!;

        Assert.Multiple(() => {
            Assert.That(fit.Pattern, Is.Empty);
            Assert.That(fit.Rules, Is.Empty);
            Assert.That(fit.Why, Is.EqualTo("no pattern in 'demo' takes a turnout, two blocks and two signals"));
            Assert.That(SignalBindings.Fit(Book(TurnoutSignal), AtBlock)!.Why, Is.EqualTo("no pattern in 'demo' takes a block and a signal"));
        });
    }

    [Test]
    public void A_signal_system_is_not_fitted() =>
        Assert.That(SignalBindings.Fit(new SignalSystemInfo("sys", false, [], [], []), AtBlock)!.Why, Is.EqualTo("'sys' is a signal system, not a rule book"));

    [Test]
    public void A_slot_of_unknown_kind_never_fits() =>
        Assert.That(SignalBindings.Fit(Book(new PatternInfo("odd", [new SlotInfo("next", "block"), new SlotInfo("x", null)])), AtBlock)!.Pattern, Is.Empty);

    [Test]
    public void Nothing_protected_is_not_fitted() =>
        Assert.That(SignalBindings.Fit(Book(BlockSignal), new SignalProtection("s1", null, null, null, Problems: [])), Is.Null);
}
