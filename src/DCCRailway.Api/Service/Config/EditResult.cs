namespace DCCRailway.Service.Config;

/// <summary>Why an edit, restart or save was refused, so a caller can tell a bad request from a refused one.</summary>
public enum EditFailure {
    /// <summary>Applied, not refused.</summary>
    None,

    /// <summary>The edit's JSON does not fit the item (including a nested null).</summary>
    Malformed,

    /// <summary>The edit names an item or rule book that does not exist.</summary>
    NotFound,

    /// <summary>A file it would write or delete changed on disk since it was loaded or saved, or the files on disk fail the check.</summary>
    DiskChanged,

    /// <summary>A restart is required to recover, or a restart is running.</summary>
    RestartRequired,

    /// <summary>Refused for any other reason: the checker's errors, a read-only store, a failed save or restart.</summary>
    Rejected
}

/// <summary>
/// The result of <c>ConfigStore.EditAsync</c>, <c>ConfigStore.RestartAsync</c> or <c>ConfigStore.SaveAllAsync</c>.
/// When <paramref name="Applied"/> is false nothing changed, in memory or on disk; <paramref name="Errors"/> say why.
/// </summary>
public sealed record EditResult(bool Applied, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings) {
    /// <summary>Why a refused result was refused (<see cref="EditFailure.None"/> when it was applied).</summary>
    public EditFailure Failure { get; init; }

    internal static EditResult Refused(IReadOnlyList<string> errors, IReadOnlyList<string>? warnings = null, EditFailure failure = EditFailure.Rejected) =>
        new(false, errors, warnings ?? []) { Failure = failure };
    internal static EditResult Done(IReadOnlyList<string>? warnings = null) => new(true, [], warnings ?? []);
}
