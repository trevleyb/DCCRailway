namespace DCCRailway.Service.Rules;

/// <summary>
/// What each signal system and rule book offers an editor: every system's aspects, heads and lamps, and a rule book's
/// patterns and slots too. Read-only; built from the running config so a signal form can offer choices, not free text.
/// </summary>
public sealed record SignalCatalog(IReadOnlyList<SignalSystemInfo> Systems);

/// <summary>
/// One signal system or rule book. <see cref="RuleBook"/> is true for a rule book, false for a signal system.
/// <see cref="Error"/> is why a rule book did not load (then the lists are empty).
/// </summary>
public sealed record SignalSystemInfo(string Id, bool RuleBook, IReadOnlyList<string> Aspects,
    IReadOnlyList<HeadInfo> Heads, IReadOnlyList<PatternInfo> Patterns, string? Error = null);

/// <summary>A head and the lamps it shows, in first-seen order over the aspects.</summary>
public sealed record HeadInfo(string Name, IReadOnlyList<string> Lamps);

/// <summary>A rule book's pattern and its header slots, in order.</summary>
public sealed record PatternInfo(string Name, IReadOnlyList<SlotInfo> Slots);

/// <summary>A pattern slot. <see cref="Kind"/> is "block", "turnout" or "signal"; null when the book does not say and it cannot be told.</summary>
public sealed record SlotInfo(string Name, string? Kind);
