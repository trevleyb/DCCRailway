# 8C: The Decoder screen Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A loco's Decoder settings screen. It shows its decoder's settings in plain words with the CVs alongside, reads them
on the programming track, keeps edits as pending changes shown as a diff, and writes only what changed, on the programming
track or on the layout. It keeps saved copies and restores one, and has a "try it" strip to drive the loco after a change.

**Architecture:**
- **One model, no page in it:** `DecoderEdit` (Web/Decoders) holds what is known about the decoder (CV values read or
  written this visit) and a working copy over it. Editing a setting changes the working copy through 8B's
  `DecoderValues.Write`, so two settings sharing a CV (CV 29) become one write. The diff is the working copy against what is
  known. A restore puts a saved copy's values in the working copy.
- **The page** (`/roster/{Id}/decoder`) uses 8A and 8B's typed client calls only: no new endpoint, no new config field.
  The loco remembers no decoder: the starting choice is the decoder its latest saved copy was read with.
- **Parts:** the settings table, the changes panel, saved copies and the try-it strip, each a component under
  `Web/Decoders`.

**Tech Stack:** .NET 11, Blazor WASM, Radzen (as the other pages), bUnit, NUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`, Phase 8:
- "the Decoder screen: plain-language settings with the CV number alongside, pending changes written as a diff, saved copies
  and restore, 'try it' strip, programming track or on the layout";
- "Ends with: read a decoder on the programming track, change its address and momentum, write only what changed, restore
  the saved copy";
- Screens: "Roster (with Decoder settings)".

It builds on 8A (`2026-12-22-web-8a-cv-programming.md`) and 8B (`2026-12-22-web-8b-decoder-definitions.md`).

## Global Constraints

- **Nothing is written until the user presses Write.** Editing, restoring and identifying never write.
- **Only what changed is written:** the CVs whose working value differs from what is known, or isn't known; each CV once.
- **On the layout nothing is read back:** Read buttons are disabled there, with the reason "On the layout nothing can be
  read back: use the programming track to read". A layout write that succeeds counts as known, and its result line says
  "written on the layout (not read back)".
- **Read-only settings** (`DecoderSetting.ReadOnly`, such as CV 8) show their value and no editor.
- **Every failure says why, and nothing claims success it didn't have.** The server's message (`ex.Message`) is shown as
  it is. A CV that failed stays pending, and a CV not read stays "not read".
- **Main port only:** the screen is in the web app, not the throttle app (the decoder endpoints are main port only).
- **The screen's words:** "Programming track" and "On the layout"; "Read all", "Write N changes" ("Write 1 change"),
  "Forget changes", "Save a copy", "Restore", "Identify". Never "ops mode", "service mode" or "emulator".
- **Reads go in batches of 8 CVs,** with the progress line "Reading CVs: 8 of 24" between batches and a Stop button that
  ends after the batch in flight. There is no per-CV event in the page: the event log already shows `CvProgress`.
- The commands, as in the earlier plans: `export PATH=$HOME/.dotnet:$PATH` before any dotnet command; `dotnet test … <
  /dev/null`; `./scripts/test.sh` (unit) and `./scripts/test.sh --e2e` (browser).

## Review Focus

1. **Two settings in one CV** (CV 29's address format bit and its other bits): changing both writes CV 29 once, with both
   bits. Pinned in Task 1 (`Two_settings_in_one_cv_are_one_write`).
2. **Leaving with unwritten changes:** the page asks "Leave without writing 2 changes?" before going. Pinned in Task 3
   (`Leaving_with_changes_asks_first`).
3. **A write where some CVs fail:** those stay pending with their reason; the others become known; the summary never says
   all were written. Pinned in Task 3 (`A_partly_failed_write_keeps_what_failed`).
4. **A value the file doesn't describe** (a choice value that is none of the file's choices): the row shows "7 (not one of
   this file's choices)", not a blank or a crash. Pinned in Task 2 (`A_value_that_is_no_choice_is_said`).
5. **The server refuses** (programming track in use, power off for the layout, the server busy): the message shows; known
   values and pending changes are as they were. Pinned in Task 3 (`A_refused_write_changes_nothing`).

---

### Task 1: The edit model

**Files:**
- Create: `src/DCCRailway.Web/Decoders/DecoderEdit.cs`
- Test: `test/DCCRailway.Web.Test/Decoders/DecoderEditTests.cs`

**Interfaces:**
- Consumes (8B): `DecoderDefinition`, `DecoderSetting`, `DecoderValues.Read(setting, cvs)`,
  `DecoderValues.Write(setting, value, current)` (throws `ArgumentOutOfRangeException` or `InvalidOperationException` with
  its message). Also `CvValue(int Cv, byte Value)`.
- Produces:

```csharp
namespace DCCRailway.Web.Decoders;

/// <summary>One line of the diff: a setting (null for a CV no setting of this file covers), what it was, what it will be.</summary>
public sealed record DecoderChange(DecoderSetting? Setting, string Label, string From, string To);

public sealed class DecoderEdit {
    public DecoderEdit(DecoderDefinition definition, DecoderEdit? keep = null); // keep: carry its known and working values over (a new decoder chosen)
    public DecoderDefinition Definition { get; }
    public IReadOnlyDictionary<int, byte> Known { get; }
    public IReadOnlyList<int> Cvs { get; }                        // every CV the settings use, each once, ascending
    public int? Value(DecoderSetting setting);                    // from the working copy; null when a CV it needs is not known
    public string Text(DecoderSetting setting);                   // the value in words: a choice's label, else the number; "not read"
    public bool IsChanged(DecoderSetting setting);
    public string? Set(DecoderSetting setting, int value);        // null when taken, else the reason (DecoderValues' message)
    public void Learn(IEnumerable<CvValue> values);               // read or written: known; working values equal to it stop being pending
    public void Take(IEnumerable<CvValue> values);                // a restore: each value into the working copy
    public void Forget();                                         // the working copy back to what is known
    public IReadOnlyList<CvValue> Writes { get; }                 // working values not known or differing, ascending CV
    public IReadOnlyList<DecoderChange> Changes { get; }          // settings whose value differs, in the file's order, then uncovered CVs
    public static string Where(DecoderSetting setting);           // the CVs in words (below)
}
```

`Where` gives: `"CV 3"`; a mask `"CV 29 bit 5"` / `"CV 29 bits 0–1"` (bit 0 the lowest, en dash); a long address
`"CV 17 and 18"`; a split value `"CV 61 and 62"`.

- [ ] **Step 1: Write the failing tests** in `DecoderEditTests`, building `DecoderSetting`s by hand (no file):
  - `Where_says_the_cvs_in_words`: the four forms above, with `XXVXXXXX` → `"CV 29 bit 5"` and `XXXXXXVV` →
    `"CV 29 bits 0–1"`.
  - `A_setting_not_read_says_so`: `Text` is `"not read"` and `Value` is null with nothing known.
  - `Setting_a_value_makes_one_change_and_one_write`: after `Learn([new(3, 0)])`, `Set(accel, 12)` returns null.
    `Changes` is then `[("Accel", "0", "12")]` and `Writes` is `[new CvValue(3, 12)]`.
  - `Two_settings_in_one_cv_are_one_write`: CV 29 known as 6. Setting "Address Format" (`XXVXXXXX`) to 1 and "Direction"
    (`XXXXXXXV`) to 1 gives `Writes == [new CvValue(29, 39)]` and two `Changes`.
  - `Setting_back_the_known_value_is_no_change`: set 12, then 0, so `Changes` and `Writes` are empty.
  - `A_refused_value_is_said_and_changes_nothing`: `Set(accel, 300)` returns DecoderValues' message (not null), and `Writes`
    is empty. A partly masked CV not known returns `"read CV 29 first"`.
  - `Learning_what_was_written_ends_the_change`: `Learn(Writes)` empties `Writes` and `Changes`.
  - `A_restore_shows_cvs_no_setting_covers`: `Take([new(3, 12), new(105, 4)])` with CV 105 in no setting gives Changes
    `("Accel", "0", "12")` then `(null, "CV 105", "not read", "4")`. `Writes` has both.
  - `A_new_decoder_keeps_what_is_known_and_pending`: `new DecoderEdit(other, keep: edit)` has the same `Known` and `Writes`.
- [ ] **Step 2: Run them and watch them fail** (`DecoderEdit` does not exist).
  Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~DecoderEditTests < /dev/null`
  Expected: build error, `DecoderEdit` not found.
- [ ] **Step 3: Implement `DecoderEdit`.** It keeps two `Dictionary<int, byte>`: known, and the working copy (known
  overlaid). `Set` calls `DecoderValues.Write(setting, value, working)`, catches its two exceptions into the returned
  reason, and applies the result to the working copy. `Changes` compares `DecoderValues.Read` on the working copy against
  known for each setting. Then it adds one line per `Writes` CV that no setting's `Cvs` holds.
- [ ] **Step 4: Run the tests.** Expected: 9 passed.
- [ ] **Step 5: Commit** `decoders: the edit model (known values, pending changes, the diff)`.

### Task 2: The page: choosing the decoder and reading it

**Files:**
- Create: `src/DCCRailway.Web/Pages/DecoderPage.razor`, `src/DCCRailway.Web/Decoders/DecoderSettings.razor` (the table)
- Modify: `src/DCCRailway.Web/Pages/LocoItem.razor` (the link), `test/DCCRailway.Web.Test/Fakes/FakeControl.cs` (lines
  343–352: the nine methods that throw now)
- Test: `test/DCCRailway.Web.Test/Decoders/DecoderPageTests.cs`

**Interfaces:**
- Consumes: Task 1's `DecoderEdit`. From `IRailwayServer`: `DecodersAsync(manufacturer, version, ct)`,
  `DecoderDefinitionAsync(id, ct)`, `ReadCvsAsync(cvs, connection: null, ct)` and `CvSnapshotsAsync(loco, ct)` (the
  starting decoder only).
- Produces:
  - the route `/roster/{Id}/decoder`;
  - the page's fields that Tasks 3–5 add to: `DecoderEdit? _edit`, `string _where` (`"programming"` or `"layout"`),
    `LocoConfig _loco`;
  - the fake's decoder side (below), used by Tasks 3–5.

The fake gains, all recorded in `Calls` as the other methods are:
- `Dictionary<int, byte>? ProgrammingDecoder` (null: each CV fails with `"no decoder on the programming track"`);
- `Func<int, string?>? CvFails` (a reason for a CV, else null);
- `Exception? ProgrammingRefused` (thrown by all three CV calls);
- `TaskCompletionSource? HoldReads` (each read waits on it when set);
- `DecodersReply DecodersReply`, `Dictionary<string, DecoderDefinition> Definitions`, `List<CvSnapshot> Snapshots`.

`DecodersAsync` with a manufacturer filters on `ManufacturerId` and the version range. Writes on the programming track go
into `ProgrammingDecoder`; writes on the layout go into `MainWrites` (`List<(string Loco, IReadOnlyList<CvValue> Writes)>`).

**What the page shows, top to bottom:**
- the title `"{loco name or id}: decoder settings"` and a back link to `/roster/{Id}`;
- **Where:** two choices, "Programming track" and "On the layout (address {n})";
- **Decoder:** a select of every decoder (`"{Manufacturer} {Family} {Model}"`) and an Identify button. When the reply's
  `Folder` is null there is no select, only the alert `"No decoder files: {Problem}"`. The starting choice is the decoder of
  the newest saved copy, when it is in the list; else none, with the line "Choose the decoder, or Identify it on the
  programming track".
- **Identify:** reads CV 8 and CV 7 (both are learned) and asks `DecodersAsync(cv8, cv7)`:
  - one match: it is chosen;
  - several: the select lists only those, with the line "{n} decoders match: choose one" and a "Show every decoder" link;
  - none: `"No decoder file in your folder matches manufacturer {cv8}, version {cv7}"`.
- **Settings** (`DecoderSettings`), in the file's order, with a "Find a setting" box filtering on the label:
  - each row shows the label, its value (`Text`, plus the setting's `Comment` as a hint) and `Where`, with a Read button
    for that row;
  - `LeftOut > 0` adds the line "{n} settings in this file can't be shown yet";
  - a value that is no choice reads `"{value} (not one of this file's choices)"`.
- **Read all** reads `Cvs` in batches of 8, with the progress line and Stop. After each batch it learns the CVs read and
  lists the ones that failed: `"CV {n} not read: {reason}"`.

- [ ] **Step 1: Write the failing tests** in `DecoderPageTests`:
  - `The_loco_page_links_to_its_decoder_settings`: a saved loco's page has a link "Decoder settings" to
    `/roster/gp9/decoder`, and the add page has none.
  - `The_newest_saved_copy_chooses_the_decoder`: with two copies saved with different decoders, the newer one's is selected.
  - `No_decoder_files_is_said`: `Folder` null with Problem `"start the server with --decoders <folder>"` shows
    `"No decoder files: start the server with --decoders <folder>"`, with no select.
  - `Identify_chooses_the_one_match`, `Identify_narrows_to_several`, and `Identify_says_when_nothing_matches` (CV 8 = 13,
    CV 7 = 1: `"No decoder file in your folder matches manufacturer 13, version 1"`).
  - `Read_all_reads_in_batches_and_shows_the_values`: a decoder using 10 CVs gives two `ReadCvsAsync` calls (8, then 2),
    and "Accel" shows `"12"` beside `"CV 3"`.
  - `Read_all_says_progress_and_stops_after_the_batch`: with `HoldReads`, "Reading CVs: 0 of 10" shows; pressing Stop and
    releasing the hold makes one call only.
  - `A_cv_that_fails_is_said_and_stays_not_read`.
  - `A_value_that_is_no_choice_is_said`: a choice setting whose CV reads 7 shows `"7 (not one of this file's choices)"`.
  - `Reading_is_off_on_the_layout`: with "On the layout" chosen, Read all is disabled, with the reason line from Global
    Constraints.
- [ ] **Step 2: Run them and watch them fail.**
  Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~DecoderPageTests < /dev/null`
  Expected: build errors (no page, and the fake's members are missing).
- [ ] **Step 3: Implement the fake's decoder side, the page and `DecoderSettings`, and the link in `LocoItem`'s aside**
  (under the picture, only when `Id` is not null).
- [ ] **Step 4: Run the tests.** Expected: all `DecoderPageTests` pass. Then run all of `DCCRailway.Web.Test`: the old fake
  methods threw `NotSupportedException`, and nothing else may have relied on that.
- [ ] **Step 5: Commit** `decoders: the Decoder settings page: choosing the decoder, identifying it, reading it`.

### Task 3: Changes and writing

**Files:**
- Create: `src/DCCRailway.Web/Decoders/DecoderChanges.razor`
- Modify: `src/DCCRailway.Web/Decoders/DecoderSettings.razor` (editors), `src/DCCRailway.Web/Pages/DecoderPage.razor`
- Test: `test/DCCRailway.Web.Test/Decoders/DecoderWriteTests.cs`

**Interfaces:**
- Consumes: Task 1's `Set`, `Changes`, `Writes`, `Learn` and `Forget`; Task 2's page fields and fake. From
  `IRailwayServer`: `WriteCvsAsync(writes, null, ct)` and `WriteCvsOnMainAsync(loco, writes, ct)`. From `RailwayState`:
  `Snapshot.Connections` (each with `Id` and `Power`), watched with `State.Watch(StateKind.Connection, …)`.
- Produces: nothing new for later tasks.

**Editors**, in each row that is not read-only:
- a number box from `Min` to `Max` for `number`, `hex`, `split`, `short-address` and `long-address` (hex shows its value
  as `0x1F` beside the box);
- a select of the choices' labels for `choice`.

A refused value (`Set`'s reason) shows under the row, and the box keeps what was typed. A changed row is marked
(`dcc-decoder-changed`).

**`DecoderChanges`** (the diff), shown when `Changes` is not empty:
- each line `"{Label}: {From} → {To}"` with `Where` beside it;
- the buttons "Write {n} changes" ("Write 1 change") and "Forget changes".

Write sends `Writes` in one call:
- **on the programming track:** `WriteCvsAsync`. Each CV that succeeded is learned. Each failure stays pending, with the
  line `"CV {n} not written: {reason}"`. The summary is `"Written: CV 1, CV 3"` when all succeeded, else
  `"Written: CV 1. Not written: CV 3"`.
- **on the layout:** `WriteCvsOnMainAsync`, summarised the same way with "(not read back)".

When the loco's connection (`LocoConfig.Connection`, else the only one) has `Power` not true, the layout choice shows the
note "Track power is off or not known: turn it on in the top bar to write on the layout". The write is still allowed: the
server decides. A thrown exception shows its message, and nothing changes. While changes are pending, a `NavigationLock`
asks first, with `ConfirmBar` (Question `"Leave without writing {n} changes?"`, ConfirmText "Leave", CancelText "Stay").

- [ ] **Step 1: Write the failing tests** in `DecoderWriteTests`, each starting from a read decoder (CV 1 = 3, CV 3 = 0,
  CV 29 = 6):
  - `Editing_shows_the_change_and_writes_nothing`: setting Accel to 12 lists `"Accel: 0 → 12"`, and the fake has no write
    call.
  - `Write_on_the_programming_track_writes_only_what_changed`: changing the short address to 5 and Accel to 12, then
    pressing "Write 2 changes", makes one `WriteCvsAsync` call with exactly `[CvValue(1, 5), CvValue(3, 12)]`. The diff is
    then gone, and the summary is `"Written: CV 1, CV 3"`.
  - `Write_on_the_layout_writes_to_the_loco`: the same changes made "On the layout" go to `MainWrites` as `("gp9", […])`,
    with the summary `"Written on the layout (not read back): CV 1, CV 3"`.
  - `A_partly_failed_write_keeps_what_failed`: with `CvFails` failing CV 3 with `"the decoder did not answer"`, the result
    is CV 1 known, Accel still listed as a change, `"CV 3 not written: the decoder did not answer"`, and the summary
    `"Written: CV 1. Not written: CV 3"`.
  - `A_refused_write_changes_nothing`: with `ProgrammingRefused = new InvalidOperationException("the programming track is
    in use")`, the message shows and the diff is still `"Write 2 changes"`.
  - `Forget_changes_ends_them`.
  - `A_read_only_setting_has_no_editor`.
  - `The_layout_says_when_power_is_not_on`.
  - `Leaving_with_changes_asks_first`: navigating to `/roster` with two changes shows the question, the address is
    unchanged, and Leave then goes.
- [ ] **Step 2: Run them and watch them fail.**
  Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~DecoderWriteTests < /dev/null`
  Expected: failures (no editors, no changes panel).
- [ ] **Step 3: Implement the editors, `DecoderChanges`, the two writes, the power note and the leave question.**
- [ ] **Step 4: Run the tests.** Expected: all pass, and `DecoderPageTests` still pass.
- [ ] **Step 5: Commit** `decoders: pending changes as a diff, written on the programming track or the layout`.

### Task 4: Saved copies

**Files:**
- Create: `src/DCCRailway.Web/Decoders/SavedCopies.razor`
- Modify: `src/DCCRailway.Web/Pages/DecoderPage.razor`
- Test: `test/DCCRailway.Web.Test/Decoders/SavedCopiesTests.cs`

**Interfaces:**
- Consumes: Task 1's `Known` and `Take`. From `IRailwayServer`: `CvSnapshotsAsync`, `CvSnapshotAsync(loco, name, ct)`,
  `SaveCvSnapshotAsync(loco, new CvSnapshotRequest(cvs, decoderId, note), ct)` and `DeleteCvSnapshotAsync`. Also
  `ConfirmBar`.
- Produces: nothing new.

**Saved copies** is shown whether or not a decoder is chosen:
- the list, newest first, each line `"{SavedAt local, yyyy-MM-dd HH:mm} · {decoder model or 'no decoder'} · {note} ·
  {Count} CVs"`, with Restore and Remove;
- "Save a copy" with a note box. It saves `Known`, all of it, with the chosen decoder's id, and never the pending values.
  It is disabled with nothing known, with the reason "Read the decoder first".
- **Restore** fetches the copy and calls `Take`. When the copy's decoder is in the list and differs from the chosen one,
  that decoder is chosen first, carrying over (`keep`). Then the line "Restored into the changes: press Write to put them
  on the decoder" shows. Restore is disabled with no decoder chosen ("Choose the decoder first").
- **Remove** asks with ConfirmBar `"Remove the copy saved {date}?"`, ConfirmText "Remove".

- [ ] **Step 1: Write the failing tests** in `SavedCopiesTests`:
  - `Copies_are_listed_newest_first`.
  - `Save_a_copy_saves_what_is_known_not_what_is_pending`: with Accel pending at 12 over a known 0, the saved CVs hold
    `CvValue(3, 0)`, and the note and decoder id are sent.
  - `Save_is_off_until_something_is_read`.
  - `Restore_puts_the_copy_into_the_changes_and_writes_nothing`: restoring a copy with CV 1 = 3 over a known CV 1 = 5 lists
    `"Short Address: 5 → 3"`, with no write call.
  - `Restore_chooses_the_copys_decoder`.
  - `Remove_asks_then_removes`.
  - `A_failed_save_says_why` (a thrown message shows, and the list is unchanged).
- [ ] **Step 2: Run them and watch them fail.**
  Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~SavedCopiesTests < /dev/null`
  Expected: failures (no Saved copies section).
- [ ] **Step 3: Implement `SavedCopies` and its place on the page** (below the changes panel).
- [ ] **Step 4: Run the tests.** Expected: all pass.
- [ ] **Step 5: Commit** `decoders: saved copies: save what was read, restore into the changes, remove`.

### Task 5: The try-it strip

**Files:**
- Create: `src/DCCRailway.Web/Decoders/TryItStrip.razor`
- Modify: `src/DCCRailway.Web/Pages/DecoderPage.razor`
- Test: `test/DCCRailway.Web.Test/Decoders/TryItStripTests.cs`

**Interfaces:**
- Consumes: `ThrottleDriver(RailwaySession, TimeProvider, ILogger<ThrottleDriver>)` and its `StartAsync(name)`,
  `TakeAsync(loco)`, `SpeedAsync(speed, direction)`, `StopAsync()`, `ReleaseAsync()` and `DisposeAsync()`. It is built as
  `ThrottlePanel` builds one.
- Produces: `<TryItStrip Loco="@_loco" Enabled="@(_where == "layout")"/>`.

**The strip:**
- **On the programming track:** the strip shows only "Put the loco on the layout to try it".
- **On the layout:**
  - "Try it": opens a session named "Decoder settings" and takes the loco;
  - then a speed slider (0–126), Forward and Reverse, Stop and "Let go";
  - leaving the page or choosing the programming track ends the session (`DisposeAsync`), and the server stops the loco
    unless another throttle holds it;
  - a failed take shows its message, with no controls.

- [ ] **Step 1: Write the failing tests** in `TryItStripTests`, using the fake's throttle calls as the throttle tests do:
  - `On_the_programming_track_it_only_says_where`.
  - `Try_it_takes_the_loco_in_its_own_session`: the calls `OpenThrottleAsync("Decoder settings")`, then `TakeLocoAsync(…,
    "gp9")`.
  - `The_slider_sets_the_speed`.
  - `Leaving_lets_the_loco_go`: disposing the page ends the session.
  - `A_refused_take_says_why`.
- [ ] **Step 2: Run them and watch them fail.**
  Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~TryItStripTests < /dev/null`
  Expected: build error (no `TryItStrip`).
- [ ] **Step 3: Implement `TryItStrip` and put it under the changes panel.**
- [ ] **Step 4: Run the tests.** Expected: all pass.
- [ ] **Step 5: Commit** `decoders: the try-it strip`.

### Task 6: The browser test and the docs

**Files:**
- Modify: `test/DCCRailway.Web.E2E/ServerProcess.cs` (`StartAsync` gains `string? decoders = null`, passed as
  `--decoders <path>`), `README.md`, `docs/superpowers/STATUS.md`
- Test: `test/DCCRailway.Web.E2E/DecoderTests.cs`

**Interfaces:**
- Consumes: everything above; the fixture folder `test/fixtures/jmri/xml/decoders` (Test Works Sounder S1: Short Address
  CV 1, Accel CV 3, Decel CV 4); the demo loco `gp9`; the simulator's default decoder (CV 1 = 3, CV 7 = 1, CV 8 = 13, CV 29
  = 6).
- Produces: nothing.

- [ ] **Step 1: Write the failing browser test** `The_spec_s_end_of_phase_8` in `DecoderTests`. The server starts with
  `decoders:` set to the fixture folder. The test:
  1. opens `/roster/gp9/decoder`;
  2. presses Identify and sees `"No decoder file in your folder matches manufacturer 13, version 1"`;
  3. chooses "Test Works Sounder S1" and presses Read all, and sees Short Address `3` and Accel `0`;
  4. saves a copy with the note "as bought";
  5. sets Short Address 5 and Accel 12, and sees exactly two change lines;
  6. presses "Write 2 changes" and sees `"Written: CV 1, CV 3"`;
  7. presses Read all again and sees 5 and 12;
  8. restores "as bought", sees `"Short Address: 5 → 3"` and `"Accel: 12 → 0"`, and writes;
  9. reads all again and sees 3 and 0.
- [ ] **Step 2: Run it and watch it fail**, before `ServerProcess` takes `decoders`.
  Run: `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter FullyQualifiedName~DecoderTests < /dev/null`
  Expected: build error (`decoders` is not a parameter). Then, with only that added, it fails on the page's first step if a
  task above is missing, or passes.
- [ ] **Step 3: Add the parameter to `ServerProcess` and run the test.** Expected: 1 passed.
- [ ] **Step 4: Write the docs.**
  - **README:** a "Decoder settings" section with where it is (a loco's page › Decoder settings), the two places, that
    nothing is written until Write and only what changed, saved copies and restore, and "try it".
  - **STATUS:** 8C done; the hardware check, which is to read and write a decoder on the PowerCab's programming track and
    write Accel on the layout and feel it with "try it"; next Phase 9. Update the State lines.
- [ ] **Step 5: Run everything.**
  Run: `./scripts/test.sh < /dev/null`, then `./scripts/test.sh --e2e < /dev/null`.
  Expected: every suite passes.
- [ ] **Step 6: Commit** `decoders: the browser test for phase 8's end, and the docs`.
