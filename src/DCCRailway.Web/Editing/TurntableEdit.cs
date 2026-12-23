using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.Editing;

/// <summary>The turntable page's changes to a turntable: which steps have a track, and what on the form still needs fixing.</summary>
public static class TurntableEdit {
    /// <summary>
    /// <paramref name="tt"/> with a track at exactly <paramref name="steps"/>: bays kept as they are, a step that gains a track
    /// sending the next accessory address after the highest in use (or 1), closed.
    /// </summary>
    public static TurntableConfig WithSteps(TurntableConfig tt, IEnumerable<int> steps) {
        var wanted = steps.ToHashSet();
        var bays = tt.Bays.Where(b => wanted.Contains(b.Number)).ToList();
        var next = (tt.Bays.Where(b => b.Address is not null).Select(b => b.Address!.Value).DefaultIfEmpty(0).Max()) + 1;
        foreach (var step in wanted.Order())
            if (bays.All(b => b.Number != step)) bays.Add(new TurntableBay(step) { Address = next++, State = DCCTurnoutState.Closed });
        return tt with { Bays = bays.OrderBy(b => b.Number).ToList() };
    }

    /// <summary><paramref name="tt"/> with <paramref name="step"/>'s track added, or taken away when it has one.</summary>
    public static TurntableConfig Toggle(TurntableConfig tt, int step) =>
        WithSteps(tt, tt.Bays.Any(b => b.Number == step) ? tt.Bays.Select(b => b.Number).Where(n => n != step) : tt.Bays.Select(b => b.Number).Append(step));

    /// <summary>
    /// What the check lists for the form as it is: a step count out of range or odd with both ends, a step beyond the circle, and a
    /// step with a track that joins nothing.
    /// </summary>
    public static IReadOnlyList<string> Problems(TurntableConfig tt) {
        var problems = new List<string>();
        if (tt.Steps is < TurntableSteps.MinSteps or > TurntableSteps.MaxSteps)
            problems.Add($"Steps around the circle must be {TurntableSteps.MinSteps} to {TurntableSteps.MaxSteps}.");
        else if (tt.BothEnds && tt.Steps % 2 != 0)
            problems.Add($"Both ends cannot line up with {tt.Steps} steps: use an even number, or one end only.");
        foreach (var b in tt.Bays.OrderBy(b => b.Number)) {
            var step = b.Name is { Length: > 0 } name ? $"Step {b.Number}, {name}" : $"Step {b.Number}";
            if (b.Number > tt.Steps) problems.Add($"{step} is beyond the {tt.Steps} steps round the circle.");
            else if (b.Join is null) problems.Add($"{step} has a track but nothing is joined to it.");
        }
        return problems;
    }
}
