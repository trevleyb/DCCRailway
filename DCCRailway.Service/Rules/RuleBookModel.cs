namespace DCCRailway.Service.Rules;

// The rule-book model. Immutable records; the parser builds them and a UI can build and edit them.

/// <summary>Comments attached to a node: the comment-only lines above it and the comment at the end of its line (text without '#').</summary>
public sealed record Trivia(IReadOnlyList<string> Leading, string? Trailing);

public enum LampMode { On, Flash }

public sealed record LampSetting(string Colour, LampMode Mode);

public sealed record HeadLamps(string Head, IReadOnlyList<LampSetting> Lamps);

public sealed record AspectDef(string Name, IReadOnlyList<HeadLamps> Heads, Trivia Trivia, SourceSpan Span);

public abstract record Condition(SourceSpan Span);

public sealed record IsCondition(string Slot, IReadOnlyList<string> Values, bool Negated, SourceSpan Span) : Condition(Span);

public sealed record AndCondition(Condition Left, Condition Right, SourceSpan Span) : Condition(Span);

public sealed record OrCondition(Condition Left, Condition Right, SourceSpan Span) : Condition(Span);

public sealed record NotCondition(Condition Inner, SourceSpan Span) : Condition(Span);

public abstract record RuleNode(Trivia Trivia, SourceSpan Span);

public sealed record WhenRule(Condition When, string Aspect, Trivia Trivia, SourceSpan Span) : RuleNode(Trivia, Span);

public sealed record WhenGroup(Condition When, IReadOnlyList<RuleNode> Body, Trivia Trivia, SourceSpan Span) : RuleNode(Trivia, Span);

public sealed record OtherwiseRule(string Aspect, Trivia Trivia, SourceSpan Span) : RuleNode(Trivia, Span);

public enum PatternForm { Text, Table }

public enum SlotKind { Block, Turnout, Signal }

/// <summary>
/// <see cref="DeclaredKinds"/> holds the kinds written in the header (<c>next: block</c>), only for the slots that
/// declare one; it is null when no slot does.
/// </summary>
public sealed record PatternDef(string Name, IReadOnlyList<string> Slots, IReadOnlyList<RuleNode> Body, PatternForm Form, Trivia Trivia, SourceSpan Span,
    IReadOnlyDictionary<string, SlotKind>? DeclaredKinds = null);

/// <summary>
/// <see cref="Trivia"/> holds every header comment (book/extends/source/stop/aspects lines and the comments above them) in
/// file order, as Leading. <see cref="EndComments"/> holds comments after the last node.
/// </summary>
public sealed record RuleBook(string Name, string? Extends, string? Source, string? Stop,
    IReadOnlyList<AspectDef> Aspects, IReadOnlyList<PatternDef> Patterns, Trivia Trivia, SourceSpan Span,
    IReadOnlyList<string> EndComments);

/// <summary><see cref="Book"/> is null only when there is no <c>book</c> line.</summary>
public sealed record RuleBookParseResult(RuleBook? Book, IReadOnlyList<Diagnostic> Diagnostics);
