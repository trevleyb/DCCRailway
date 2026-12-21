using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>The lines an imported panel's track names: <c>main</c> and <c>branch</c>, offered when the layout has no such line.</summary>
public static class ImportLines {
    public const string Main = "main", Branch = "branch";

    /// <summary>
    /// Offers <paramref name="line"/> (<see cref="Main"/> or <see cref="Branch"/>) in <paramref name="colour"/>, or its own default
    /// colour. A line the layout already has is kept as the user left it.
    /// </summary>
    public static void Offer(ImportPlanner planner, string line, string? colour = null) {
        var (name, width, fallback) = line == Main ? ("Main line", 6, "#2E7D32") : ("Branch line", 4, "#000000");
        planner.Offer(ConfigKind.Lines, new LineConfig(line, colour ?? fallback, width) { Name = name }, (old, _) => old, line, null, null, null);
    }
}
