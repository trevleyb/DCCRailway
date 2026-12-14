namespace DCCRailway.Service.Config;

/// <summary>The result of <c>ConfigStore.CheckAsync</c>: the running config's checker output, and the files changed on disk since it was loaded.</summary>
public sealed record ConfigCheck(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, IReadOnlyList<string> ChangedFiles, bool DiskDiverged) {
    /// <summary>What each of <see cref="Errors"/> is about: <c>ErrorItems[i].Text == Errors[i]</c>.</summary>
    public IReadOnlyList<ConfigMessage> ErrorItems { get; init; } = [];
}
