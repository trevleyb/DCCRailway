# Signal rule engine — design

Date: 2026-12-08. Builds on `2026-12-07-connections-and-services-design.md` (connections, RailwayService, blocks,
signal masts and drivers), which is merged into main.

## Intent

Signals on the layout should set themselves from what is happening on it: which blocks are occupied, which way the
turnouts lie, and what the signals further along show. The layout is 1970s Canadian, so the aim is to be as
prototypical as possible. But the owner doesn't follow any rule book 100%, and there are hundreds of rule sets that
vary by railway and era. So **no signalling logic is built into the engine**. Every rule lives in a rule book: a text file
the owner can read, write, layer on top of a real railway's rules, and check before anything moves.

A UI to manage all of this will be built later. Everything here must be usable through a service API, not only through
files and the CLI (see "API for a future UI").

## Goals

- Rule books that hold aspects (how each head is lit) and patterns (rules that turn inputs into an aspect).
- A pattern's inputs are named slots: blocks, turnouts and other signals. Each signal binds the slots to real entities.
- Chaining: a signal can read another signal's aspect. A change ripples back along the line by itself.
- Rules are written as text, as a table (a matrix), or both, in the same book. Either form can be printed as a table.
- Books can extend books: start from a real railway's book and change only what's different.
- Ship one real book: UCOR (Uniform Code of Operating Rules, Canada, 1962–1990), the 1970s colour-light aspects.
- Manual hold: setting a signal by hand holds it until released. A held signal still feeds the chain.
- Explanations: for any signal, show which rule set its current aspect and from what inputs.
- `config check` finds every mistake it can before the layout runs: unbound slots, unknown aspects, loops, rules
  that can never fire, uncovered cases, heads that can't show an aspect.

## Non-goals (this project)

- Reading turnout throws made from NCE handhelds or local buttons through the command station (a follow-up; see
  "Turnout position").
- Route setting, interlocking, or locking turnouts under a train. The engine reads turnout positions; it never moves
  a turnout.
- Train direction or train identity as an input. Each signal faces one way, so direction is expressed by which
  signals you bind. (Can be added later as a new slot kind.)
- Approach lighting (signals dark until a train approaches).
- Importing rule books automatically from documents found online. A real book is transcribed into a book file once,
  by hand.
- The UI itself.

## Anti-goals (would be a failure even if it works)

- A signal showing a less restrictive aspect than it should because something was unknown, faulted or mistyped. When in doubt,
  the answer is the most restrictive aspect.
- Rules that are hard to read back. If the owner can't look at a book (or its table) and see why a signal shows what
  it shows, the design has failed.
- Logic hidden in code. A behaviour that can't be changed from a book is a bug, except for the safety rules
  below.

## Concepts

**Rule book.** A text file (`*.rules`), listed in the config. It has a name, an optional `extends`, an optional
`source` note, an `aspects` section and any number of patterns.

**Aspect.** A named indication, like `Medium to Clear`, and how each head shows it: for each head, which colours
are on, off or flashing. Example: `Restricting = top red, bottom flashing red`. A head not mentioned is dark.

**Pattern.** A named, reusable piece of logic with named slots, for example
`turnout-signal(next, turnout, diverging, nextSignal, divSignal)`. Its rules are tried in order and the first match
wins. Each slot's kind (block, turnout or signal) is inferred from how the rules use it. Using one slot as two kinds is an error.
When the rules don't tell (the slot is only tested for `unknown`, or only for a word like `clear` that the book also
has as an aspect, e.g. a book with an aspect named `Clear`), the slot is ambiguous and must be declared in the header:
`pattern p(next: block, nextSignal: signal)`. An aspect name in a condition that contains the word `and`, `or`, `not`
or `is`, or a `:` (or other punctuation the rules use: `( ) , = + | #`), must be quoted: `when s is "Stop and Proceed"`.

**Binding.** A signal in the layout config names a book and a pattern, and fills every slot with a block id, turnout id
or signal id.

**Hold.** A signal set by hand. The rules stop driving it until it is released.

## The text form

```
book "UCOR 1970s"
source "Uniform Code of Operating Rules (Canada), 1962–1990 — signal rules"
stop "Stop"                      # the most restrictive aspect: the safe default

aspects
  Clear              = top green,  bottom red
  Approach           = top yellow, bottom red
  Medium to Clear    = top red,    bottom green
  Medium to Approach = top red,    bottom yellow
  Restricting        = top red,    bottom flashing red
  Stop               = top red,    bottom red

pattern block-signal(next, nextSignal)
  when next is occupied            -> Stop
  when nextSignal is Stop          -> Approach
  otherwise                        -> Clear

pattern turnout-signal(next, turnout, diverging, nextSignal, divSignal)
  when turnout is unknown          -> Stop
  when turnout is normal
    when next is occupied          -> Stop
    when nextSignal is Stop        -> Approach
    otherwise                      -> Clear
  when turnout is thrown
    when diverging is occupied     -> Stop
    when divSignal is Stop         -> Medium to Approach
    otherwise                      -> Medium to Clear
```

(The aspect list and lamp patterns above are placeholders. See "The shipped UCOR book".)

## The shipped UCOR book

- **Researched and written as part of this project.** Aspect names, heads, lamp patterns and rule numbers are taken
  from published UCOR sources. The book's `source` line and comments cite them, and anything uncertain is marked
  `# unverified`. The owner reviews the book before it is relied on. It ships with patterns, not only aspects:
  plain block signals, and turnout signals.
- **Diverging speed** (Limited, Medium, Slow) is chosen by the pattern a signal uses, not by a new input. For example,
  the book has `turnout-signal-medium` and `turnout-signal-slow`, and the binding picks the one that matches the turnout.
  This is my call; a turnout speed attribute can be added later if this gets repetitive.
- **Engine tests don't use UCOR.** They run against a small test book (`Stop`, `Approach`, `Clear`, `Medium to
  Clear`, `Medium to Approach`, heads `top`/`bottom`), so they don't change when the UCOR book is corrected.

Language rules:

- `#` starts a comment. Comments are kept by the parser (see the UI section).
- Conditions:
  - `<block> is clear|occupied|unknown`
  - `<turnout> is normal|thrown|unknown`
  - `<signal> is <aspect>[ or <aspect>…]`
  - combined with `and`, `or`, `not` and parentheses.
- `when <condition> -> <aspect>` is a rule. A `when <condition>` with no arrow opens a group: the indented rules under it
  apply only when the condition holds. If no rule in a group matches, evaluation carries on after the group.
- `otherwise -> <aspect>` matches anything.
- If no rule matches at all, the signal shows the book's `stop` aspect.
- Aspect names can contain spaces. They are matched case-insensitively, and written as in the `aspects` section.
- A book that `extends` another inherits its `stop`, aspects and patterns.
  - A pattern or aspect with the same name replaces the inherited one; new names are added.
  - A replacing pattern must keep the same slot names, so existing bindings still work.
  - Chains of `extends` are allowed. Loops are an error.

## The table form

The same pattern can be written as a decision table, for whoever finds it easier:

```
table turnout-signal(next, turnout, diverging, nextSignal, divSignal)
  turnout | next     | diverging | nextSignal | divSignal | aspect
  unknown | -        | -         | -          | -         | Stop
  normal  | occupied | -         | -          | -         | Stop
  normal  | -        | -         | Stop       | -         | Approach
  normal  | -        | -         | -          | -         | Clear
  thrown  | -        | occupied  | -          | -         | Stop
  thrown  | -        | -         | -          | Stop      | Medium to Approach
  thrown  | -        | -         | -          | -         | Medium to Clear
```

- Each row is a rule. The first matching row wins.
- In a cell:
  - `-` means any value;
  - `a/b` means either value;
  - `!x` means anything but `x`.
- Not every slot needs a column.
- A `pattern` and a `table` are two spellings of the same thing. Both compile to the same ordered rule list.

**The generated table.** `dcc rules table <book> <pattern>` prints any pattern, whichever way it was written, as a table:

- one row per reachable rule, with the line in the book that produced it;
- the cases no rule covers (they fall to `stop`);
- the rules that can never fire because an earlier rule always wins.

The service computes these by enumerating slot values: blocks and turnouts have 3 values, and a signal slot has its
book's aspects plus "unknown". `config check` reports the same findings as warnings.

## Unknowns and safety (fixed in the engine, not in books)

- **Blocks:**
  - block state becomes three-valued everywhere, not just inside the engine (my call; the UI will need it):
    `BlockChanged.Occupied`, the state store and the CLI change from `bool` to `bool?`. Unknown means null;
  - a block is unknown until all its sensors are known, and occupied if any known sensor is active;
  - `is occupied` also matches unknown;
  - `is clear` matches only clear.
- **Turnouts:** see "Turnout position" below;
  - `is normal` and `is thrown` don't match unknown;
  - if a pattern has no rule that tests the turnout for unknown, `config check` warns. The safe pattern is the one
    above, which tests for unknown first.
- **Signals:**
  - a signal that has never been set reads as its own book's `stop` aspect.
- **Connection faults** (new behaviour, my call):
  - when a connection goes Faulted or Disconnected, its sensors become unknown, so their blocks read as unknown
    (treated as occupied by the rules) and a `BlockChanged` with null is published;
  - its turnouts without feedback keep their last known position; a turnout whose feedback sensor is on that
    connection becomes unknown (its sensor can't be trusted), and the sensor read after reconnecting sets it again;
  - on reconnect the existing sensor read restores them.
- **Hardware the engine can't reach:**
  - if setting a mast fails (its connection is down), the engine keeps the aspect it wants;
  - it sends that aspect again when the connection reaches Connected.
  - Signals behind it read its book's `stop` aspect while it is not in step with the hardware (the send failed, the
    connection was lost, or it has never been sent). A dark signal is the most restrictive, so that is what its
    readers see.

## Turnout position

How the service knows where a turnout is (decided by the owner). The owner's turnouts are Tortoises, SMAILs and
turnouts on an NCE 8-turnout controller board.

- **Set at start.** Each turnout gets `"startup": "normal" | "thrown" | "none"` (default `normal`). After connecting,
  the service sets every turnout that isn't `none` to that position, paced through each connection's queue. From then
  on the commanded position is the known position. A turnout with `none` stays unknown until it is set.
- **Optional feedback.** `"feedback": "<cab:pin>"` (or a sensor id), with `"feedbackInvert": true` if needed, names an
  AIU input wired to the turnout's contacts. When a turnout has feedback, the sensor is the truth and the command
  is not:
  - while a commanded move hasn't shown up on the sensor yet (a Tortoise takes a few seconds), the turnout reads
    unknown, so its signals show Stop until the points have actually moved;
  - a change on the sensor with no command (a handheld or a fascia button) makes the turnout unknown at once, and sets
    the new position once the sensor has held it for the turnout's settle time: `"feedbackSettleMs"` (default 500 ms,
    for contact bounce). A command's confirmation waits for the same settle time;
  - if the sensor still disagrees with the last command 10 s after it, the service publishes a warning and the turnout
    stays unknown.
- **Throws the service doesn't send** (an NCE handheld, the 8-turnout board's local buttons) are invisible to a
  turnout without feedback. JMRI reads the NCE command station's accessory memory to catch these. Doing the same
  here is a **separate follow-up project**, because that protocol has to be checked on hardware first. Until then,
  `config check` notes it, and the README says it: turnouts with signals should be moved only through the
  service, or have feedback.
- `TurnoutChanged` gains a nullable state (unknown) and a `Source` (`command`, `feedback`, `startup`).

## Evaluation

- **Inputs:**
  - `BlockChanged`;
  - `TurnoutChanged`;
  - connection state changes (for faults);
  - the engine's own aspect changes;
  - holds and releases.
- **The work runs on its own queue.** Events only enqueue work, because event handlers run on connection threads,
  sometimes under a lock (the binding rule from the services design). A single worker drains the queue, so
  evaluations never overlap.
- **How a change propagates:**
  - On a change, the engine finds the signals whose slots reference the changed entity, re-evaluates them, and follows
    signal-to-signal dependencies backwards.
  - It works in dependency order: the signal graph has no loops (enforced by `config check`, and the service refuses
    to start with one).
  - A change toward stop settles the whole chain in one pass.
  - Clearing ripples back one mast per confirmed send: a signal reads the one ahead as stop until that one is lit, so
    it clears only after the send ahead of it succeeds, and each successful send re-reads the signals behind it.
  - A restrictive change that isn't to stop (Clear to Approach) can over-restrict the signal behind for one send,
    until the one ahead is lit. That is the safe side.
  - A burst of changes already in the queue is coalesced into one pass.
- **Sending to hardware:**
  - only a signal whose computed aspect changed is sent, through the existing `SignalMastController` (which already
    orders changes per mast);
  - masts are set concurrently within a pass.
- **At start:** after `StartAsync` has connected and read sensors, every rule-driven signal is evaluated once and set.
  Before that, no signal is sent anything.
- **The service refuses to start** (whether or not `config check` was run) on any rule error `config check` reports
  (for example: a rule book has errors, a mast has rules but its system isn't a rule book, a mast's pattern isn't in
  its book, a slot isn't bound or is bound to the wrong kind of entity, a rule tests a signal for an aspect that
  signal's book doesn't have, or signals read each other in a loop). It runs the same check, so the two can't
  disagree. The message lists every error; warnings don't stop it.
- A held signal is skipped by evaluation. Its dependants read its held aspect only once that aspect is in step (sent
  to the hardware); until then they read its book's `stop` aspect, as for any other mast that isn't in step.

## Holds

- `RailwayService.SetSignalAsync(mast, aspect)` (and `dcc signal <mast> <aspect>`) sets the aspect and holds the
  signal. It works on any mast, rule-driven or not. A mast with no rules is simply always "held" in this sense.
- `ReleaseSignalAsync(mast)` (`dcc signal <mast> release`) returns it to the rules. It is evaluated at once, and its
  dependants follow.
- Holds are not saved. After a restart every rule-driven signal is back on its rules.
- `estop` does not change holds or rules.

## Heads: lamps, searchlights and decoders

The book says what a head shows. The mast config says how:

- `lamp-outputs` (exists): one output per lamp, any mix on/off/flashing.
- `lamp-outputs` with `"style": "searchlight"` (new): one lens, one colour at a time. An aspect that asks a searchlight
  head for two lit colours is a `config check` error for any signal that can show it.
- `aspect-decoder` (exists): the head's `aspects` map gives a number for every aspect the signal can show. A missing
  number is a `config check` error.
- Lighting two colours on one three-light head is allowed. `config check` warns about it, because it is unusual.
- Head names in a book's aspects (`top`, `bottom`) must match the mast's head names. A mast used with a pattern must
  have every head that pattern's reachable aspects mention. A mast with more heads than the aspects mention leaves the
  extra heads dark.

## Config

```json
{
  "ruleBooks": [ "rules/ucor-1970s.rules", "rules/my-layout.rules" ],
  "signals": [
    { "id": "A-east", "system": "My layout",
      "heads": [ { "name": "top", "driver": "lamp-outputs", "connection": "pro", "lamps": { "red": 401, "yellow": 402, "green": 403 } },
                 { "name": "bottom", "driver": "lamp-outputs", "connection": "pro", "lamps": { "red": 404, "yellow": 405, "green": 406 } } ],
      "rules": { "pattern": "turnout-signal",
                 "next": "B", "turnout": "tortoise-1", "diverging": "C",
                 "nextSignal": "B-east", "divSignal": "C-east" } }
  ]
}
```

- `ruleBooks` paths are relative to the config file.
- A book acts as a signal system: a mast's `system` can name a book, and then its aspects come from that book.
- `rules.pattern` is looked up in the mast's own book, so `rules` needs no separate book name.
- Existing `signalSystems` keep working for masts without rules.
- A per-signal rule override is just a pattern in your own book that only one signal uses. There is no separate
  mechanism.
- A binding may reference a signal in a different book. Its aspects are compared by name, and `config check`
  verifies that every aspect named in a condition exists in that signal's book.

## CLI

- `signals`: every mast, its aspect, whether it is held or on rules, and whether the hardware is in step.
- `signal <mast> <aspect>` (now holds) and `signal <mast> release`.
- `why <mast>`: the book, pattern and line that set the current aspect, with the value of every slot. For a held
  signal, it says it is held.
- `rules table <book> <pattern>`: the generated table described above.
- `config check` gains every rule-book check above. Errors include the file, line and column.
- The live feed and `watch` show signal changes with the reason: the rule line, or "held".

## API for a future UI

The UI will edit books and bindings. So the engine is built around a model, and text is one way to store it:

- **Parse.** `RuleBookParser.Parse(text) → (RuleBook model, diagnostics)`. Diagnostics carry line and column. The
  parser never throws on bad input.
- **Format.** `RuleBookFormatter.Format(model) → text`, in either form per pattern. Comments are attached to the
  model, so the UI can rewrite a file without losing them.
- **Check without loading.** Validate a book plus bindings and get every diagnostic, without starting anything.
- **Query.**
  - the generated table for any pattern;
  - an explanation for any signal (what `why` prints), as data;
  - the hold state of each signal.
- **Events.** `SignalChanged` gains `Held` (bool) and `Reason` (book, pattern, line). Existing readers keep working.
- **Hot reload is not part of this project.** Changing books means restarting the service. The model and
  parse/format API make reload possible later.

## Testing

- Parser and formatter round-trip every example in this document, the shipped UCOR book, and the table form.
- Each `config check` finding has a test with a broken book.
- Engine tests on the simulator. The acceptance test is the owner's own case:
  - Block A ends at a turnout. Normal leads to B then D, thrown leads to C. There are signals before A, at the end of
    A, at the end of B (protecting D) and at the end of C. Every slot is bound; this project has no optional slots.
  - Expected results:
    - B occupied gives Stop at A, and Approach before A;
    - D occupied gives Approach at A;
    - turnout thrown with C clear gives Medium to Clear;
    - an unknown block or turnout gives Stop;
    - a hold at A drives the signal before A;
    - after a release, A's rules take over again;
    - when the connection carrying B's sensor faults, A shows Stop.
- A chain of 20 signals settles in one pass after one block change toward stop; clearing it ripples back one mast per
  confirmed send.

## Approaches considered

- **A. Rule tables as JSON in the config.** Easy to check and needs no parser. Rejected by the owner in favour of
  something easier to read and write.
- **B. A small rule language in text — chosen.** Reads the way the owner describes signals, layers cleanly with
  `extends`, and can still be fully checked. The owner then asked for a matrix as well: to read rules (the generated
  table) and to write them (the `table` form). Both compile to the same model, so there is one engine and one set of
  checks.
- **C. Rule books as C# plugins.** Unlimited power, but nothing can be checked before it runs, and every change needs a
  rebuild. Rejected.

## Decided by the owner

- Signals look ahead only. A signal's own block is not an input, unless a pattern binds it.
- Inputs are blocks, turnouts and other signals, and signals chain.
- A manual set holds until released.
- Support both real rule books and the owner's own, layered.
- The first real book is 1970s Canadian (UCOR).
- Three-light heads, plus searchlights and flashing, are supported.
- Rules are written as text, with a matrix both generated and writable.
- A UI comes later.

## Calls made in the design (check these)

- Unknown block = occupied; unknown turnout matches nothing; unknown signal = its book's stop aspect; no match → stop.
- A connection fault or disconnect makes its sensors unknown (new). Block state is three-valued in the public
  events and state store, not only in the engine.
- The UCOR book is researched and written in this project, cited, with uncertain entries marked for the owner to review.
- Diverging speed is picked by choosing a pattern per signal, not by a new turnout attribute.
- Engine tests use a small test book, not UCOR.
- Holds are not saved across restarts.
- Turnouts are set to a configured position at start (default normal). Feedback wins over the command, and a move
  reads unknown until the feedback confirms it.
- Reading turnout throws made outside the service from the NCE command station is a follow-up project.
- Signals behind a mast that isn't in step with the hardware (send failed, connection lost, never sent) read that
  mast's book `stop` aspect: a dark signal is the most restrictive.
- A book is also a signal system, and `rules` uses the mast's own book.
- Per-signal overrides are just patterns used once.
- No hot reload in this project.

## Open to the builder

- Parser technique (hand-written recursive descent is expected), and the internal model's type names.
- How to coalesce queued work into a pass.
- CLI output layout.
