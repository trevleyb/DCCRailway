namespace DCCRailway.Service.Rules;

/// <summary>
/// One row of a generated table. <see cref="Cells"/> has a cell per column: <c>-</c> when every value of that slot
/// applies, otherwise the applying values joined with <c>/</c> (<c>?</c> is unknown). <see cref="Line"/> is the line of
/// the rule that decides these cases, or null when no rule does and the signal falls to the book's stop.
/// </summary>
public sealed record RuleTableRow(IReadOnlyList<string> Cells, string Aspect, int? Line);

/// <summary>
/// <see cref="Rows"/> hold one or more rows per reachable rule in rule-line order; <see cref="Uncovered"/> the cases no
/// rule covers; <see cref="Unreachable"/> the rules no case reaches. When the pattern has too many combinations to
/// enumerate, <see cref="TooLarge"/> is set and the lists are empty.
/// </summary>
public sealed record RuleTableResult(IReadOnlyList<string> Columns, IReadOnlyList<RuleTableRow> Rows,
    IReadOnlyList<RuleTableRow> Uncovered, IReadOnlyList<SourceSpan> Unreachable, bool TooLarge);
