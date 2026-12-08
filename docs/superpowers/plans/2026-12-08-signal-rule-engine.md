# Signal Rule Engine Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Signals set themselves from blocks, turnouts and other signals, using rules written in rule-book files (text
or table form), with manual holds, explanations, and a shipped 1970s UCOR book.

**Architecture:**
- **Rule books.** A rule-book language (parser → model → formatter) lives in `DCCRailway.Service/Rules`. A
  `RuleLibrary` resolves `extends`, infers slot kinds and compiles patterns.
- **The engine.** A single-worker `SignalRuleEngine` re-evaluates the signals that depend on each change, in
  dependency order, and drives masts through the existing `SignalMastController`.
- **State it relies on.**
  - Blocks become three-valued.
  - Turnouts gain a known position (startup set + optional AIU feedback) through a `TurnoutTracker`.
- **Checks.** Every rule mistake that can be found statically is reported by `config check`.

**Tech Stack:** C# / .NET 11, NUnit, Serilog, Spectre.Console (CLI). No new packages.

**Spec:** `docs/superpowers/specs/2026-12-08-signal-rule-engine-design.md` (builds on
`docs/superpowers/specs/2026-12-07-connections-and-services-design.md`).

## Global Constraints

- Repository root: `/Users/trevor/Development/DccRailway/DCCRailway`. Build: `dotnet build DCCRailway.sln`. Tests:
  `dotnet test DCCRailway.sln` (NUnit, `[TestFixture]`/`[Test]`).
- **BINDING:** ConnectionBase raises connection events under its internal lock.
  - Event handlers must never block, and must never take a lock that is held while calling into a connection.
  - The engine therefore only *enqueues* from event handlers. All evaluation and all mast commands run on its own
    worker.
- Timing tests use `CountingTimeProvider` (wait for `TimersCreated` before `Advance`) and bounded waits (2 s), never
  bare sleeps.
- Unknown is always the most restrictive:
  - `is occupied` matches unknown blocks, and `is clear` doesn't;
  - turnout `is normal|thrown` don't match unknown;
  - a never-set signal reads as its book's `stop` aspect;
  - when no rule matches, the signal shows `stop`.
- The rule language keywords (case-insensitive): `book`, `extends`, `source`, `stop`, `aspects`, `pattern`, `table`,
  `when`, `otherwise`, `is`, `and`, `or`, `not`, `unknown`.
  - Block values are `clear` and `occupied`. Turnout values are `normal` (maps to `DCCTurnoutState.Closed`) and `thrown`.
  - Lamp words are `red`, `yellow`, `green`, `lunar`, `white`, with an optional `flashing` before them.
- Aspect names are matched case-insensitively with internal whitespace collapsed (`medium  to clear` = `Medium to
  Clear`), and reported as written in the book.
- Diagnostics print as `<file>:<line>:<col>: error|warning: <message>`. Lines and columns start at 1.
- Commits: every commit message ends with a blank line + `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
  Stage files by explicit path. Never commit `.superpowers/` or `logs/`. No recursive force-delete commands.

## Stages

The plan is built in four stages. Each stage ends with a review of that stage's whole diff, a pause for the owner
to try it, and a merge to main on the owner's say-so.

| Stage | Tasks | What the owner can do at the end |
|---|---|---|
| 1. Foundations | 1–2 | See unknown blocks; turnouts set at start-up; turnout feedback over AIU. Hardware-checkable on NCE. |
| 2. Rule books | 3–8 | Write rule books (text or table) and bindings; `config check` reports every mistake with file:line. |
| 3. Signals run themselves | 9–11 | Rule-driven signals in the simulator; holds, release, `signals`, `why`, `rules table`. |
| 4. UCOR | 12 | The researched UCOR 1970s book, a sample layout, docs, hardware-check rows. |

## Rulings against the spec

- **Turnout events.** The spec says `TurnoutChanged` gains an unknown state and a `Source`. This plan keeps
  `TurnoutChanged` as the connection's raw "command sent" event, and adds a service event `TurnoutPositionChanged`
  carrying the known position (`DCCTurnoutState.Unknown` = unknown). The reason: with feedback, the commanded and
  actual positions differ, and existing readers of `TurnoutChanged` keep working.
- **Turnout source.** `TurnoutSource` has `Command` and `Feedback` only. A startup set is an ordinary command; the
  spec's `startup` source value adds nothing the engine or CLI uses.

## Review Focus

1. **Line endings and indentation.** A rule book saved with Windows line endings, or indented with tabs, must parse
   the same as one with LF and spaces. Mixed tabs and spaces in one book gives one clear error at the first mixed
   line. Test in Task 3.
2. **A bouncing sensor** (occupied/clear/occupied within milliseconds). The engine coalesces queued changes. The mast
   ends on the correct aspect, and fewer than one mast command per change is sent. Test in Task 9.
3. **A mast whose connection is down when rules first run, or goes down later.** The engine keeps the wanted aspect,
   reports `InStep=false`, and sends it once the connection reaches Connected. Test in Task 10.
4. **A Tortoise that bounces its feedback contact during travel.** The turnout stays unknown until the reported
   position equals the command; a bounce never makes it read the commanded position early. Test in Task 2.
5. **A hold placed, then the held mast's connection faults and recovers.** The hold survives, its held aspect is re-sent
   on reconnect, and release still re-evaluates. Test in Task 10.

---

### Task 1: Three-state blocks

**Files:**
- Modify: `DCCRailway.Controller/Connections/Events/RailwayEvents.cs`: `BlockChanged(string BlockId, bool? Occupied)`.
- Modify: `DCCRailway.Service/Blocks/BlockTracker.cs`, `DCCRailway.Service/StateStore.cs`,
  `DCCRailway.Service/RailwayService.cs`, `DCCRailway.Cli/Shell/EventFormatter.cs`, `DCCRailway.Cli/Shell/ShellRunner.cs`
  (`blocks`/`sensors` print `?` for unknown).
- Test: `DCCRailway.Service.Test/BlockTests.cs`, `RailwayServiceTests.cs`, `CliTests.cs`.

**Interfaces:**
- Produces:
  - `BlockTracker.Apply(SensorChanged) → IEnumerable<BlockChanged>`, with new semantics:
    - occupied (`true`) as soon as any known sensor is active;
    - clear (`false`) only when every sensor is known and inactive;
    - otherwise unknown (`null`), and nothing is published until the state first becomes known.
  - `BlockTracker.ForgetConnection(string connection) → IEnumerable<BlockChanged>`: drops the sensors on that
    connection and returns the blocks whose state changed (typically to `null`).
  - `StateStore.ForgetSensors(string connection)` removes that connection's sensor values.
  - `StateStore.SetBlock(string, bool?)`: null removes the entry.
  - `RailwayService` calls both `ForgetSensors` and `ForgetConnection` (under `_blockGate`) when a connection goes
    `Faulted` or `Disconnected`, publishing each returned `BlockChanged`. A later Connected re-reads sensors through
    the existing path.

- [ ] **Step 1: Write the failing tests** in `BlockTests.cs`:
  - `TwoSensorBlock_OneClearReport_StaysUnknown`: Apply(a,false) returns nothing, and Apply(b,false) then returns
    `(block-1,false)`.
  - `TwoSensorBlock_OneActiveReport_IsOccupiedAtOnce`: Apply(a,true) returns `(block-1,true)`.
  - `ForgetConnection_MakesBlockUnknown`: after (a,false),(b,false), `ForgetConnection("simA")` returns
    `(block-1,null)`; a second call returns nothing.
  - `Service_ConnectionFault_BlockGoesUnknown_ThenRecovers`: Simulator, `sim fault` → `State.Block("block-1")` is
    null and a `BlockChanged(block-1,null)` is published; after reconnect it is `false` again.

  Update existing tests that assumed one report makes a block known.
- [ ] **Step 2:** Run `dotnet test DCCRailway.Service.Test --filter "FullyQualifiedName~BlockTests"`. Expected: the
  new tests FAIL.
- [ ] **Step 3:** Implement as in Interfaces. The CLI live feed prints `block-1 unknown` for null.
- [ ] **Step 4:** Run the Block, RailwayService and Cli tests 5×, then `dotnet test DCCRailway.sln`. Expected: all
  PASS.
- [ ] **Step 5:** Commit: `feat(blocks): three-state blocks; a faulted connection's blocks go unknown`.

### Task 2: Turnout position (startup set + feedback)

**Files:**
- Modify: `DCCRailway.Service/Config/RailwayConfig.cs`: `Turnouts` becomes `IReadOnlyList<TurnoutConfig>`;
  `public sealed record TurnoutConfig(string Id, string Connection, int Address, string Startup = "normal", string? Feedback = null, bool FeedbackInvert = false) : AddressedConfig(Id, Connection, Address);`
- Modify: `RailwayEvents.cs`. Add:
  - `public enum TurnoutSource { Command, Feedback }`
  - `public sealed record TurnoutPositionChanged(string TurnoutId, DCCTurnoutState State, TurnoutSource Source) : RailwayEvent("");`
  - `public sealed record TurnoutFeedbackMismatch(string TurnoutId, DCCTurnoutState Commanded, DCCTurnoutState Reported) : RailwayEvent("");`
- Create: `DCCRailway.Service/Turnouts/TurnoutTracker.cs`.
- Modify: `RailwayService.cs` (feed the tracker; startup set), `StateStore.cs`
  (`DCCTurnoutState TurnoutPosition(string turnoutId)`, `Unknown` when not known), `ConfigValidator.cs`,
  `EntityResolver.cs` (resolve the feedback sensor), `EventFormatter.cs` (show `TurnoutPositionChanged` and the
  mismatch in the live feed).
- Test: `DCCRailway.Service.Test/TurnoutTests.cs` (new), `ConfigTests.cs`.

**Interfaces:**
- Produces:
  - `TurnoutTracker(IEnumerable<TurnoutConfig>, Func<string,(string Connection,int Number)> sensorLocation, TimeProvider, Action<RailwayEvent> publish)`.
  - Its handlers are non-blocking: `OnTurnoutChanged(TurnoutChanged)` (the commanded state from the connection),
    `OnSensorChanged(SensorChanged)`, and `ForgetConnection(string)` (a feedback sensor going unknown makes its
    turnout `Unknown`).
- Rules:
  - **Without feedback,** the position = the last command (`Source=Command`).
  - **With feedback, on a command:** the position goes `Unknown` until the feedback sensor reports the commanded
    position (`Source=Feedback`).
  - **A feedback change with no pending command** sets the position at once.
  - **Feedback `Active`** = thrown, unless `FeedbackInvert`.
  - **A mismatch 10 s after a command:** publish `TurnoutFeedbackMismatch` and stay `Unknown`.
  - **On start:** after StartAsync connects and reads sensors, the service calls `SetTurnoutAsync` for every turnout
    whose `Startup` is `normal` or `thrown`, sequentially per connection. A failure publishes `CommandFailed` and
    continues.
- Validation:
  - `Startup` must be `normal`, `thrown` or `none` (case-insensitive);
  - `Feedback` must resolve to a sensor (id or `cab:pin` on the turnout's connection);
  - an unknown value is an error naming the turnout.

- [ ] **Step 1: Write the failing tests** (`TurnoutTests.cs`):
  - `NoFeedback_CommandSetsPosition`.
  - `Feedback_CommandIsUnknownUntilSensorAgrees`.
  - `Feedback_BounceDuringTravel_StaysUnknown`: command thrown, sensor active, inactive, active within the travel
    time. The position is `Unknown` until the final active, then `Thrown`, and never `Closed` in between.
  - `Feedback_ChangeWithoutCommand_UpdatesAtOnce`.
  - `Feedback_StillDisagreesAfter10s_PublishesMismatch` (CountingTimeProvider).
  - `Startup_SetsEveryTurnoutExceptNone` (Simulator: two turnouts `normal`/`thrown` and one `none`. After
    StartAsync, the first two positions are known and the third is `Unknown`).
  - `ConfigTests.Turnout_BadStartupOrFeedback_IsError`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~TurnoutTests|FullyQualifiedName~ConfigTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement. Existing `TurnoutChanged` handling is unchanged.
- [ ] **Step 4:** Run Turnout/Config/RailwayService/Cli tests 5×, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(turnouts): known position from startup set and optional AIU feedback`.

### Task 3: Rule-book model and text parser

**Files:**
- Create: `DCCRailway.Service/Rules/RuleBookModel.cs`, `DCCRailway.Service/Rules/RuleBookParser.cs`,
  `DCCRailway.Service/Rules/Diagnostic.cs`.
- Test: `DCCRailway.Service.Test/Rules/RuleBookParserTests.cs`, fixtures under
  `DCCRailway.Service.Test/Rules/Books/*.rules` (copy every example from the spec verbatim, plus the "My layout" one).

**Interfaces:**
- Produces (all immutable records; a UI will build and edit these):
  ```csharp
  public sealed record SourceSpan(string File, int Line, int Column);
  public enum DiagnosticSeverity { Error, Warning }
  public sealed record Diagnostic(DiagnosticSeverity Severity, SourceSpan At, string Message); // ToString per Global Constraints
  public sealed record Trivia(IReadOnlyList<string> Leading, string? Trailing);              // comment text without '#'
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
  public sealed record PatternDef(string Name, IReadOnlyList<string> Slots, IReadOnlyList<RuleNode> Body, PatternForm Form, Trivia Trivia, SourceSpan Span);
  public sealed record RuleBook(string Name, string? Extends, string? Source, string? Stop,
      IReadOnlyList<AspectDef> Aspects, IReadOnlyList<PatternDef> Patterns, Trivia Trivia, SourceSpan Span);
  public sealed record RuleBookParseResult(RuleBook? Book, IReadOnlyList<Diagnostic> Diagnostics);
  public static class RuleBookParser { public static RuleBookParseResult Parse(string text, string file); }
  ```
- The parser is hand-written: line-based with an indentation stack, and recursive descent for conditions. Precedence:
  `not` > `and` > `or`. `<slot> is <v1> or <v2>` (a value list) is one `IsCondition` with two values when the word
  after `or` isn't followed by `is`. `is not x` sets `Negated`.
- It never throws on any input. It recovers at the next line at the same or lower indentation, and keeps collecting
  diagnostics.
- `Book` is null only if there is no `book` line.
- `->` and `→` are both accepted.

- [ ] **Step 1: Write the failing tests:**
  - `ParsesEverySpecExample`: no diagnostics, and the expected counts of aspects and patterns per fixture.
  - `TurnoutSignal_Structure`: the first node is a `WhenRule` (`turnout is unknown` → `Stop`); the second is a
    `WhenGroup` with 3 children; spans have the right line numbers.
  - `ValueList_IsOneCondition`: `nextSignal is Stop or Restricting -> Approach` gives one `IsCondition` with two values.
  - `Precedence_NotAndOr`.
  - `Comments_AreKept`: leading comments and trailing comments are attached to the right nodes.
  - `CrLfAndTabs_ParseSameAsLfAndSpaces`: the same model, ignoring spans.
  - `MixedTabsAndSpaces_OneErrorAtFirstMixedLine`.
  - `Errors_HaveLineAndColumn`: for a missing `->` aspect, an unknown keyword, a bad indent, and an unclosed `(`.
  - `NeverThrows_OnGarbage`: 1,000 seeded random strings built from the language's tokens and junk characters.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RuleBookParserTests"`. Expected: FAIL (types missing).
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(rules): rule-book model and text parser`.

### Task 4: Table form

**Files:**
- Modify: `RuleBookParser.cs`.
- Test: `RuleBookParserTests.cs` (add), `Rules/Books/table-forms.rules`.

**Interfaces:**
- Consumes: the Task 3 model.
- Produces:
  - `table <name>(<slots>)` parses to a `PatternDef` with `Form=Table`.
  - The header row lists slot columns and ends with `aspect`.
  - Each data row becomes one `WhenRule` whose condition is the `AndCondition` of one `IsCondition` per non-`-` cell
    (cells: `a/b` → values [a,b]; `!x` → Negated). A row with every cell `-` becomes an `OtherwiseRule`.
  - Comment lines and blank lines are allowed between rows.
- Errors:
  - a column that isn't a slot;
  - a row with the wrong number of cells;
  - no `aspect` column.

- [ ] **Step 1: Write the failing tests:**
  - `Table_TurnoutSignal_EquivalentToText`: compile the spec's text and table `turnout-signal`, evaluate both (use a
    tiny local helper over the model, or Task 6's evaluator if done first, since the order doesn't matter: write the
    helper) over every combination of slot values, and get identical aspects.
  - `Table_AllDashRow_IsOtherwise`.
  - `Table_Errors` (the three errors above, with positions).
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(rules): table form for patterns`.

### Task 5: Formatter (round trip)

**Files:**
- Create: `DCCRailway.Service/Rules/RuleBookFormatter.cs`.
- Test: `DCCRailway.Service.Test/Rules/RuleBookFormatterTests.cs`.

**Interfaces:**
- Produces:
  - `public static class RuleBookFormatter { public static string Format(RuleBook book); }`.
  - Output uses 2-space indentation and LF, and writes each pattern in its `Form`.
  - Table columns are padded to align.
  - Comments are written back where they were attached.
  - The aspect column of `aspects` is aligned.

- [ ] **Step 1: Write the failing tests:**
  - `RoundTrip_EveryFixture`: `Parse(Format(Parse(x).Book))` equals `Parse(x).Book`, compared ignoring `SourceSpan`.
  - `RoundTrip_KeepsComments`.
  - `Format_IsStable`: formatting twice gives identical text.
  - `Format_TablePatternStaysTable`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(rules): formatter that round-trips books, comments and tables`.

### Task 6: Rule library — extends, slot kinds, evaluation

**Files:**
- Create: `DCCRailway.Service/Rules/RuleLibrary.cs`, `DCCRailway.Service/Rules/RuleEvaluator.cs`.
- Test: `DCCRailway.Service.Test/Rules/RuleLibraryTests.cs`, `RuleEvaluatorTests.cs`.

**Interfaces:**
- Consumes: `RuleBookParser`, the model.
- Produces:
  ```csharp
  public enum SlotKind { Block, Turnout, Signal }
  public sealed record CompiledPattern(string Name, string Book, IReadOnlyDictionary<string, SlotKind> Slots,
      IReadOnlyList<RuleNode> Body, SourceSpan Span);
  public sealed class ResolvedBook {
      public string Name { get; } public string StopAspect { get; }
      public IReadOnlyDictionary<string, AspectDef> Aspects { get; }       // key comparer: case-insensitive, whitespace-collapsed
      public IReadOnlyDictionary<string, CompiledPattern> Patterns { get; }
      public string? CanonicalAspect(string name);                         // as written in the book, or null
      public SignalSystemConfig ToSignalSystem();                          // Id = book name; head → lamp → "on"|"flash"
  }
  public sealed record RuleLibraryLoad(RuleLibrary Library, IReadOnlyList<Diagnostic> Diagnostics);
  public sealed class RuleLibrary {
      public static RuleLibrary Empty { get; }
      public static RuleLibraryLoad Load(IEnumerable<string> paths, string baseDirectory);        // reads files
      public static RuleLibraryLoad FromTexts(IEnumerable<(string File, string Text)> books);     // tests and the UI
      public IReadOnlyCollection<ResolvedBook> Books { get; }
      public bool TryGetBook(string name, out ResolvedBook book);                                 // case-insensitive
  }
  public readonly record struct SlotValue(SlotKind Kind, string? Value);   // null Value = unknown; block "clear"/"occupied", turnout "normal"/"thrown", signal = canonical aspect
  public sealed record RuleOutcome(string Aspect, SourceSpan? Rule);       // Rule null = no rule matched → stop
  public static class RuleEvaluator {
      public static RuleOutcome Evaluate(CompiledPattern pattern, ResolvedBook book, Func<string, SlotValue> slot);
  }
  ```
- Resolution:
  - `extends`: the child inherits `Stop`, aspects and patterns, and the same name replaces. A replacing pattern with
    different slot names is an error.
  - Errors: a duplicate book name, a missing parent, a loop in `extends`.
  - A missing `stop` in a book with no parent is an error.
- Slot kinds are inferred from the values used:
  - `clear`/`occupied` → Block;
  - `normal`/`thrown` → Turnout;
  - any other value → Signal (an aspect name, checked later against the bound signal's book).
  - Errors: a slot used as two kinds; a slot used only with `unknown`; a slot never used (warning); a condition naming
    a slot not in the header.
- Each rule's output aspect must exist in the book (`CanonicalAspect`).
- Evaluation follows Global Constraints for unknown:
  - for a signal slot, a null value reads as the *bound signal's* stop, which the caller supplies;
  - for blocks and turnouts, null means unknown (`is unknown` matches it, `is occupied` matches it for blocks);
  - `Negated` and `not` invert the match after the unknown rules are applied, so `not next is clear` matches unknown.
  - A group with no matching child falls through to the next node.

- [ ] **Step 1: Write the failing tests:**
  - `RuleLibraryTests`:
    - `Extends_InheritsAndReplaces`;
    - `Extends_ReplacementWithDifferentSlots_IsError`;
    - `Extends_Loop_IsError`;
    - `MissingParent_IsError`;
    - `SlotKinds_Inferred`;
    - `SlotUsedAsTwoKinds_IsError`;
    - `UnknownOnlySlot_IsError`;
    - `UnknownOutputAspect_IsError`;
    - `ToSignalSystem_MapsLamps` (`Restricting = top red, bottom flashing red` → `{top:{red:on}, bottom:{red:flash}}`);
    - `AspectNames_CaseAndSpaceInsensitive`.
  - `RuleEvaluatorTests`: the turnout-signal table from the spec, row by row:
    - B occupied → Stop;
    - nextSignal Stop → Approach;
    - all clear → Clear;
    - thrown/C clear/divSignal Stop → Medium to Approach;
    - thrown/C clear → Medium to Clear;
    - turnout unknown → Stop;
    - next unknown → Stop (occupied matches unknown);
    - no rule matches → stop with `Rule == null`;
    - group fall-through;
    - the `RuleOutcome.Rule` line is the matching rule's line.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~Rules"`. Expected: the new tests FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(rules): rule library with extends, slot kinds and evaluation`.

### Task 7: Generated table, unreachable rules, uncovered cases

**Files:**
- Create: `DCCRailway.Service/Rules/RuleTable.cs`.
- Test: `DCCRailway.Service.Test/Rules/RuleTableTests.cs`.

**Interfaces:**
- Consumes: `CompiledPattern`, `ResolvedBook`, `RuleEvaluator`.
- Produces:
  ```csharp
  public sealed record RuleTableRow(IReadOnlyList<string> Cells, string Aspect, int? Line);   // Cells per slot column: value, "-" or "a/b"; Line null = falls to stop
  public sealed record RuleTableResult(IReadOnlyList<string> Columns, IReadOnlyList<RuleTableRow> Rows,
      IReadOnlyList<RuleTableRow> Uncovered, IReadOnlyList<SourceSpan> Unreachable, bool TooLarge);
  public static class RuleTable {
      public const int MaxCombinations = 100_000;
      public static RuleTableResult Build(CompiledPattern p, ResolvedBook book, Func<string, IReadOnlyList<string>> signalSlotAspects);
      public static string Render(RuleTableResult r);   // aligned text with columns + "→ aspect  line"
  }
  ```
- How it's built:
  - Enumerate every combination: blocks are clear/occupied/unknown, turnouts are normal/thrown/unknown, and a signal
    slot takes `signalSlotAspects(slot)` plus unknown. Evaluate each combination.
  - Collapse rows that share rule and aspect into rows with `-` (a cell is `-` when every value of that slot appears
    with the other cells fixed; otherwise list the values with `/`).
  - `Rows` are ordered by rule line. Combinations with `Rule == null` go to `Uncovered`.
  - Rules that no combination reaches go to `Unreachable`.
  - Above `MaxCombinations`, set `TooLarge` and leave the lists empty.

- [ ] **Step 1: Write the failing tests:**
  - `TurnoutSignal_TableMatchesSpec` (the 7 rows from the spec's generated-table example, with lines);
  - `ShadowedRule_IsUnreachable`;
  - `MissingOtherwise_ReportsUncovered`;
  - `TooLarge_IsFlagged`;
  - `Render_IsAligned` (a snapshot string).
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(rules): generated tables with unreachable and uncovered checks`.

### Task 8: Config — books, bindings, heads, and every `config check` rule

**Files:**
- Modify: `RailwayConfig.cs`:
  - `RailwayConfig.RuleBooks` (`IReadOnlyList<string>`, default `[]`);
  - `[JsonIgnore] public string BaseDirectory { get; init; } = ""`;
  - `MastConfig.Rules` (`IReadOnlyDictionary<string,string>?`: key `pattern`, every other key a slot);
  - `HeadConfig.Style` (`string? Style = null`; only `"searchlight"` is allowed).
- Modify: `ConfigLoader.Load` (sets `BaseDirectory` = the config file's directory), `ConfigValidator.Check` (calls
  the new checker), `RailwayService` (constructor: load the library from `config.RuleBooks`/`BaseDirectory`; add each
  `ResolvedBook.ToSignalSystem()` to the systems given to `SignalMastController`), `SignalMastController` (a
  searchlight head that is asked for two lit lamps throws `InvalidOperationException`; this can't happen once config
  check passes).
- Create: `DCCRailway.Service/Rules/RuleConfigChecker.cs`, `DCCRailway.Service/Rules/SignalDependencies.cs`.
- Modify: `DCCRailway.Cli/Commands/ConfigCheckCommand.cs` (print the `file:line:col` diagnostics).
- Test: `DCCRailway.Service.Test/Rules/RuleConfigCheckerTests.cs`, fixture `Fixtures/rules-layout.json` plus books.

**Interfaces:**
- Produces:
  - `RuleConfigChecker.Check(RailwayConfig c, RuleLibraryLoad load) → (IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)`.
  - `ConfigValidator.Check` loads the library itself (`RuleLibrary.Load(c.RuleBooks, c.BaseDirectory)`) and merges the
    results. Rule-book diagnostics are formatted with `Diagnostic.ToString()`.
  - `SignalDependencies.Build(RailwayConfig, RuleLibrary) → IReadOnlyDictionary<string, IReadOnlyList<string>>` (mast →
    masts it reads). It is used here for loop detection, and by Task 9.
- Checks:

  | Check | Level |
  |---|---|
  | rule-book file missing or unreadable, and every parse/library diagnostic | error / warning as given |
  | mast `system` names neither a `signalSystems` entry nor a book | error |
  | `rules` on a mast whose system isn't a book | error |
  | `rules.pattern` missing or not in the book | error |
  | a slot not bound; an unknown slot key | error |
  | slot bound to the wrong kind of entity (not a block / turnout / signal id) | error |
  | a signal-slot condition names an aspect the bound signal's book doesn't have | error |
  | signals depend on each other in a loop (list the loop) | error |
  | an aspect reachable from the mast's pattern (per `RuleTable`) uses a head the mast doesn't have | error |
  | searchlight head asked for two lit colours by a reachable aspect | error |
  | aspect-decoder head missing a number for a reachable aspect | error |
  | three-light head asked for two lit colours | warning |
  | unreachable rule / uncovered cases / table too large to check, once per pattern | warning |
  | pattern with a turnout slot and no rule testing it for `unknown` | warning |
  | turnout bound to a rule slot with no `feedback` ("throws from handhelds or local buttons won't be seen") | warning |
  | `Style` other than `searchlight` | error |

  For aspects reachable "per RuleTable", the reachable set is the aspects in `Rows`, plus the stop aspect if
  `Uncovered` is non-empty or the table is `TooLarge` (then use every aspect).

- [ ] **Step 1: Write the failing tests:** one test per row of the table, named
  `Check_<Condition>_Is<Error|Warning>`, each with a minimal broken config built in code (books via `FromTexts`
  written to a temp directory). Also `Check_SpecExampleLayout_IsClean`: the spec's config example with the test book
  gives no errors.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RuleConfigChecker|FullyQualifiedName~ConfigTests"`. Expected:
  FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(rules): rule books and bindings in config, with config check`.

### Task 9: Signal rule engine (core)

**Files:**
- Create: `DCCRailway.Service/Rules/SignalRuleEngine.cs`.
- Modify: `RailwayEvents.cs`: `SignalChanged` gains `public bool Held { get; init; }` and
  `public string? Reason { get; init; }`.
- Test: `DCCRailway.Service.Test/Rules/SignalRuleEngineTests.cs` (engine driven directly with a fake mast setter and
  a hand-fed input source).

**Interfaces:**
- Consumes: `RuleLibrary`, `RuleEvaluator`, `SignalDependencies`.
- Produces:
  ```csharp
  public sealed record SignalReason(string Book, string Pattern, int? Line);            // Line null = no rule matched (stop)
  public sealed record SignalExplanation(string Mast, string? Aspect, bool Held, bool InStep,
      SignalReason? Reason, IReadOnlyDictionary<string, string> Slots);                // slot → "B = occupied", "tortoise-1 = normal", "B-east = Stop", "? = unknown"
  public interface IRuleInputs {                                                        // the service's StateStore view
      bool? Block(string blockId); DCCTurnoutState Turnout(string turnoutId); }
  internal sealed class SignalRuleEngine : IAsyncDisposable {
      public SignalRuleEngine(RailwayConfig config, RuleLibrary library, IRuleInputs inputs,
          Func<string, string, SignalReason?, bool, CancellationToken, Task> setMast,   // (mast, aspect, reason, held, ct); throws on failure
          ILogger logger);
      public void Notify(RailwayEvent e);         // non-blocking: enqueue; BlockChanged, TurnoutPositionChanged, ConnectionStateChanged{Connected}
      public void Hold(string mast, string aspect);     // enqueue
      public void Release(string mast);                 // enqueue
      public Task StartAsync(CancellationToken ct);     // evaluates and sets every rule-driven mast once; completes when sent
      public Task WhenIdleAsync();                      // tests: completes when the queue is drained and the worker is idle
      public SignalExplanation Explain(string mast);    // UnknownEntityException for an unknown mast
      public IReadOnlyList<SignalExplanation> All();
  }
  ```
- How it works:
  - **Queue and worker.** A `Channel<Work>` with a single reader. The worker drains everything queued, then runs
    one pass.
  - **One pass.**
    - Find the directly affected masts: those binding the changed block or turnout id, and the held or released
      mast.
    - Add their transitive dependants (reverse `SignalDependencies`).
    - Topologically order them (the graph is a DAG; config check guarantees it).
    - Evaluate each non-held mast. Signal slots read the *wanted* aspect of the bound mast, or that mast's book stop
      if it has none yet.
    - Collect the masts whose wanted aspect changed (plus any with `InStep=false`), then send them concurrently via
      `setMast`.
  - **Failures.** A failed send keeps the wanted aspect, sets `InStep=false` and logs a warning.
  - **Reconnect.** `ConnectionStateChanged{Connected}` resends every mast with `InStep=false` on that connection.
    Held masts resend their held aspect.
  - **Holds.**
    - A held mast's wanted aspect is its held aspect, and dependants read it.
    - `Release` clears the hold and evaluates the mast and its dependants in the same pass.
    - `Hold` on a mast without rules just sends, with held=true.
  - **Events.** The service publishes `SignalChanged` with `Held` and `Reason` in `setMast` (Task 10); the engine
    never publishes directly.

- [ ] **Step 1: Write the failing tests:**
  - `Start_SetsEveryRuleDrivenMast`;
  - `BlockChange_UpdatesOnlyDependants`;
  - `Chain_PropagatesBackwards_InOnePass`: a 20-mast chain; one block change sets all 20 in one pass, with each mast
    sent at most once;
  - `BouncingSensor_Coalesced_FinalAspectCorrect`: enqueue occupied/clear/occupied before the worker runs; final =
    Stop, and fewer than 3 sends for that mast;
  - `Hold_DrivesDependants`;
  - `Release_ReevaluatesMastAndDependants`;
  - `FailedSend_KeepsWanted_ResendsOnConnected`;
  - `Explain_ShowsRuleLineAndSlotValues`;
  - `UnknownTurnout_GivesStop`;
  - `NeverSetSignalSlot_ReadsAsStop`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SignalRuleEngineTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter 5×. Expected: PASS every time.
- [ ] **Step 5:** Commit: `feat(rules): signal rule engine with chaining, holds and resend`.

### Task 10: Engine in RailwayService, plus the acceptance test

**Files:**
- Modify: `RailwayService.cs`:
  - build the engine when any mast has `rules`;
  - in `OnConnectionEvent`/`Publish`, call `engine.Notify` for `BlockChanged`, `TurnoutPositionChanged` and
    `ConnectionStateChanged` (non-blocking);
  - `StartAsync` calls `engine.StartAsync` after the turnout startup set;
  - `SetSignalAsync` = hold (and completes when sent);
  - add `ReleaseSignalAsync(string mast, CancellationToken)`, `SignalExplanation ExplainSignal(string mast)`,
    `IReadOnlyList<SignalExplanation> Signals()` (every mast; masts without rules show `Held=true`, `Reason=null`) and
    `RuleTableResult RuleTable(string book, string pattern)`;
  - dispose the engine before the mast controller.
- Modify: `StateStore.cs` (implements `IRuleInputs`, or add a small adapter).
- Modify: `SignalMastController.SetAspectAsync` (accepts and puts `Held`/`Reason` on the `SignalChanged` it publishes).
- Test: `DCCRailway.Service.Test/Rules/SignalRulesAcceptanceTests.cs`, fixture `Fixtures/abcd-layout.json` and
  `Rules/Books/test.rules` (the spec's test book: `Stop`, `Approach`, `Clear`, `Medium to Clear`, `Medium to Approach`,
  heads `top`/`bottom`, patterns `block-signal`, `turnout-signal`).

**Interfaces:**
- Consumes: Task 9 engine, Task 2 turnout positions, Task 1 blocks, Task 8 config.
- Produces the public API listed above, which Task 11 uses.

- [ ] **Step 1: Write the failing acceptance tests** on the Simulator. The layout is the spec's:
  - A ends at turnout `t1`. Normal leads to B then D; thrown leads to C.
  - Signals: `before-A` (block-signal: next=A, nextSignal=A-end), `A-end` (turnout-signal: next=B, turnout=t1,
    diverging=C, nextSignal=B-end, divSignal=C-end), `B-end` (block-signal: next=D, nextSignal=D-end with `D-end`
    held at Clear), `C-end` (block-signal: next=E, nextSignal=E-end, likewise held at Clear).
  - Each block has one simulator sensor; `t1` has `startup: normal`. The tests use `sim block`.

  Tests:
  - `BOccupied_AStop_BeforeAApproach`;
  - `DOccupied_AApproach`;
  - `AllClear_AClear_BeforeAClear`;
  - `Thrown_CClear_MediumToClear`;
  - `Thrown_COccupied_AStop`;
  - `HoldAStop_BeforeAApproach_ReleaseRestores`;
  - `BSensorConnectionFault_AStop`;
  - `SignalChanged_CarriesHeldAndReason`;
  - `HeldMast_ConnectionFaultAndRecover_HoldResent_ReleaseStillWorks` (Review Focus 5);
  - `MastConnectionDownAtStart_InStepFalse_SentOnConnected` (Review Focus 3).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SignalRulesAcceptanceTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the acceptance tests, the RailwayService tests and the Signal tests 5×, then the full suite.
  Expected: PASS.
- [ ] **Step 5:** Commit: `feat(rules): run the rule engine in the railway service`.

### Task 11: CLI — signals, release, why, rules table

**Files:**
- Modify: `DCCRailway.Cli/Shell/ShellCommand.cs`, `ShellCommandParser.cs`, `ShellRunner.cs`, `EventFormatter.cs`.
- Test: `DCCRailway.Service.Test/CliTests.cs`.

**Interfaces:**
- Consumes: the Task 10 service API.
- New commands:
  - `signals` → `SignalsCommand`: a table of mast / aspect / mode (`held` | `rules`) / in step (`yes` | `no`).
  - `signal <mast> release` → `SignalReleaseCommand(string Mast)`. `release` is reserved, so it is never read as an
    aspect name.
  - `why <mast>` → `WhyCommand(string Mast)`: prints `book / pattern / line N` (or `held`, or `no rule matched → Stop`),
    then one line per slot.
  - `rules table <book> <pattern>` → `RulesTableCommand(string Book, string Pattern)`: prints `RuleTable.Render`,
    then the uncovered cases and the unreachable lines.
  - `status` adds `signals: N held`.
- The live feed: `SignalChanged` prints `A-end → Approach (my-layout/turnout-signal line 15)` or `(held)`.
- `help` lists the new commands. The README is updated in Task 12.

- [ ] **Step 1: Write the failing tests:**
  - parser tests for each new command;
  - `Signals_ShowsHeldAndRules`;
  - `Release_ReturnsToRules`;
  - `Why_ShowsLine`;
  - `RulesTable_Prints`;
  - `Feed_SignalChangedShowsReason` (scripted runs against `Samples/rules-demo.json`, created in this task: a small
    simulator layout using the test book copied to `Samples/rules/demo.rules`).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~CliTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the Cli tests 5×. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(cli): signals, signal release, why, rules table`.

### Task 12: The UCOR 1970s book, sample and docs

**Files:**
- Create: `DCCRailway.Cli/Samples/rules/ucor-1970s.rules`, `DCCRailway.Cli/Samples/ucor-sample.json` (a simulator
  layout of the A/B/C/D example on UCOR, two-head three-light masts).
- Modify: `README.md` (a "Signal rules" section: books, text and table forms, `extends`, bindings, holds, `why`,
  `rules table`, turnout `startup`/`feedback`, and the handheld-throw limitation). Modify `hardware-check.md`: add
  rows for turnout startup set and feedback, and one for a rule-driven signal on the Light-It.
- Test: `DCCRailway.Service.Test/Rules/UcorBookTests.cs`.

**Interfaces:**
- Consumes: everything above.
- Book content:
  - **Research the book from published sources.** UCOR signal rules, in the CN/CP 1962–1990 editions; use the web.
    - `source` cites the edition(s) used.
    - Each aspect has a comment with its rule number.
    - Anything not confirmed by two sources is marked `# unverified`.
  - **Aspects:** at least Clear, Clear to Limited, Clear to Medium, Clear to Slow, Clear to Stop (or the UCOR name for
    the plain "approach" indication), Medium to Clear, Medium to Stop, Slow to Clear, Slow to Stop, Restricting and
    Stop. Use two-head lamp patterns (`top`, `bottom`); single-head equivalents are noted as comments.
  - **Patterns:** `block-signal(next, nextSignal)`, and `turnout-signal-medium`, `turnout-signal-slow` and
    `turnout-signal-limited` (slots as the spec's `turnout-signal`). Each tests the turnout for `unknown` first.
  - At the top, a short plain-English header on how to extend the book.

- [ ] **Step 1: Write the failing tests:**
  - `UcorBook_LoadsWithNoErrors`;
  - `UcorSample_ConfigCheckIsClean` (no errors; warnings allowed only for missing turnout feedback);
  - `UcorTurnoutSignalMedium_TableHasNoUncoveredCases`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~UcorBookTests"`. Expected: FAIL (files missing).
- [ ] **Step 3:** Research and write the book, the sample and the docs.
- [ ] **Step 4:** Run the filter, then the full suite, then
  `dotnet run --project DCCRailway.Cli -- config check DCCRailway.Cli/Samples/ucor-sample.json`. Expected: tests
  PASS, and the command prints no errors.
- [ ] **Step 5:** Commit: `feat(rules): UCOR 1970s rule book, sample layout and docs`.
