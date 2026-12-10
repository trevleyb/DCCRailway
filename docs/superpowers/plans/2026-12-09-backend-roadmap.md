# Backend Roadmap Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deliver every Must, Should and Could backend feature in ten phases. Phase 1 makes the layout config live:
it can be edited while running, is saved safely, and can be reloaded.

**Architecture:**
- **The config** becomes a folder with one JSON file per kind.
- **`ConfigStore`** turns each edit into a new immutable snapshot and checks it with the existing checker. It then
  hands old and new to `RailwayService.ApplyConfigAsync` and saves the changed files all-or-nothing.
- **Inside the service**, connections are diffed and opened or closed one by one. The layout components (resolver,
  block tracker, turnout tracker, mast controller, rule engine) are rebuilt from the new snapshot, with each surviving
  entity's state carried across.

**Tech Stack:** C#/.NET 11, NUnit, Serilog, System.Text.Json, Spectre.Console (`dcc`). ASP.NET Core from phase 3.

**Spec:** docs/superpowers/specs/2026-12-09-backend-roadmap-design.md. It builds on
docs/superpowers/specs/2026-12-08-signal-rule-engine-design.md and
docs/superpowers/specs/2026-12-07-connections-and-services-design.md.

## Global Constraints

- **Repository and commands:**
  - Repository root: `/Users/trevor/Development/DccRailway/DCCRailway`.
  - Build: `dotnet build DCCRailway.sln`.
  - Tests: `dotnet test DCCRailway.sln` (NUnit).
- **BINDING:**
  - ConnectionBase raises connection events under its internal lock. Handlers only enqueue or update concurrent state,
    and never block.
  - Nothing calls into a connection while holding a service or engine lock.
  - The rule engine only enqueues from event handlers.
- **The checker is the single judge.** `ConfigValidator.Check` plus `RuleConfigChecker.Check` judge every load, edit,
  batch and restart. Errors refuse with no change to memory or disk; warnings are logged.
- **Unknown is the most restrictive:**
  - A new or re-addressed turnout, sensor or block starts unknown.
  - A signal slot bound to it reads as unknown.
  - An out-of-step mast reads as its book's stop.
  - A mast's aspect is sent only when its evaluated aspect or held flag changes.
- **Edits never move hardware.** Only start, restart and `reset turnouts` command turnouts to their start-up state.
- **Config folder:**
  - The files are `railway.json`, `connections.json`, `locos.json`, `turnouts.json`, `lights.json`, `sensors.json`,
    `blocks.json`, `signal-systems.json`, `signals.json`, `routes.json` (phase 2) and `logic.json` (phase 6), plus
    `rules/*.rules`.
  - List files have the shape `{ "version": 1, "items": [ … ] }`.
  - `railway.json` is a settings object: `{ "version": 1, "name": "...", "defaultThrottleConnection": "..." }`.
  - A missing file means an empty list. Every `rules/*.rules` file is loaded.
  - Connections use `id`, and `name` is read as an alias.
- **Saving** is all-or-nothing across files:
  1. temp files;
  2. a `.commit` manifest;
  3. renames;
  4. delete the manifest.

  On load, a leftover manifest's renames are finished, and stray temp files without a manifest are deleted.
- **Commits and timing tests:**
  - Every commit message ends with a blank line + `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
  - Stage files by explicit path. Never commit `.superpowers/` or `logs/`. No recursive force-delete commands.
  - Timing tests use `CountingTimeProvider` and bounded waits (2 s), never sleeps.
- **Simulator:** every new service works on the simulator. Tests need no hardware.

## Review Focus

1. **A crash at any point during a save.** The next load gives exactly the old config or exactly the new one, never a
   mix. Tests: crash after each save step.
2. **An edit while a turnout command is in flight, or while a connection is Faulted.** No unknown turnout is reported
   as known, no mast clears, and nothing is sent to a down connection. Tests: Task 5.
3. **Renaming a block that several rule bindings and a route reference.** Every reference is rewritten and every mast
   keeps its aspect. Nothing is sent, and the held mast stays held. Tests: Task 3 and Task 5.
4. **A hand-edited folder that fails the check, at restart.** The restart is refused with diagnostics, the running
   layout is untouched, and edits are refused until a good restart or `config save`. Tests: Task 6.
5. **Two edits submitted at once (CLI and later API).** They apply one after the other. The second sees the first's
   result, or is refused if it now conflicts. Tests: Task 6.

---

# Phase 1 — Live config

Phase 1 ends with a whole-phase review and Trevor trying it. The "try it" steps are in Task 8.

### Task 1: Config folder load and save

**Files:**
- Create:
  - `DCCRailway.Service/Config/ConfigFolder.cs` (load and serialise the folder);
  - `DCCRailway.Service/Config/ConfigKind.cs` (the kinds and their file names).
- Modify:
  - `DCCRailway.Controller/Connections/Config/ConnectionConfig.cs` (`Id`, with `Name` as a JSON alias and a property
    kept for existing callers);
  - `DCCRailway.Service/Config/RailwayConfig.cs` (add `Name`; `RuleBooks` becomes the loaded `rules/*.rules` list
    when loaded from a folder);
  - `DCCRailway.Service/Config/ConfigLoader.cs` (`Load(path)` accepts a folder or a file).
  - `DCCRailway.Cli/Program.cs` plus a new `DCCRailway.Cli/Commands/ConfigSplitCommand.cs`.
- Test: `DCCRailway.Service.Test/Config/ConfigFolderTests.cs`.

**Interfaces:**
- Produces:
  - `enum ConfigKind { Connections, Locos, Turnouts, Lights, Sensors, Blocks, SignalSystems, Signals }`. Phase 2
    adds `Routes` and phase 6 adds `Logic`.
  - `static string ConfigKinds.FileName(ConfigKind k)`: `"connections.json"`, …, `"signal-systems.json"`,
    `"signals.json"`.
  - `static RailwayConfig ConfigFolder.Load(string folder)`.
  - `static IReadOnlyDictionary<string, string> ConfigFolder.Serialise(RailwayConfig c, IReadOnlySet<ConfigKind>? kinds = null)`:
    file name relative to the folder → content, for the given kinds; null means all, plus `railway.json`.
  - `RailwayConfig.IsFolder` (bool, `[JsonIgnore]`): true when loaded from a folder.
  - `dcc config split <file> <folder>`: refuses a non-empty folder; writes every file and copies the rule books into
    `rules/`.

- [ ] **Step 1: Write the failing tests**
  - `Folder_RoundTrip_IsIdentical`: serialise the `simulator.json` sample → write it → `ConfigFolder.Load` →
    serialise again. Assert the file contents are equal, and every list in the record is sequence-equal.
  - `Folder_MissingKindFile_IsEmptyList`: delete `lights.json`, load, and assert `Lights` is empty.
  - `Folder_LoadsEveryRulesFile`: put two books in `rules/` and assert `RuleBooks.Count == 2`.
  - `Folder_FileShape`: `turnouts.json` parses to an object with `"version": 1` and an `"items"` array.
  - `Connection_NameAliasReadsAsId`: an item with `"name":"nce"` and no `id` loads with `Id == "nce"`.
  - `Split_RulesDemoSample_LoadsEqual`: run `config split Samples/rules-demo.json <tmp>`, load both, and assert the
    serialised forms are equal and `config check` on the folder has no errors.
- [ ] **Step 2:** Run `dotnet test --filter "FullyQualifiedName~ConfigFolderTests"`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement**
  - Use System.Text.Json with the loader's `JsonSerializerDefaults.Web` options, keys sorted as declared, and indented
    output.
  - Make `ConnectionConfig.Id` the stored field. Keep `Name` as a get-only alias, so existing callers compile.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(config): config folder with one file per kind; dcc config split`.

### Task 2: All-or-nothing save and crash recovery

**Files:**
- Create: `DCCRailway.Service/Config/FolderWriter.cs`.
- Test: `DCCRailway.Service.Test/Config/FolderWriterTests.cs`.

**Interfaces:**
- Consumes: `ConfigFolder.Serialise` (Task 1).
- Produces:
  - `sealed class FolderWriter(string folder, IFileSystemSteps? steps = null)`:
    - `void Commit(IReadOnlyDictionary<string, string> files)`;
    - `static void Recover(string folder)` (called first by `ConfigFolder.Load`).
  - `IFileSystemSteps` is an internal test seam, so a test can throw after step N. Its members are `WriteTemp`,
    `WriteManifest`, `Rename` and `DeleteManifest`.
- Names on disk:
  - temp file: `<file>.tmp-<guid>`;
  - manifest: `.commit`, JSON `{ "renames": [ { "from": "...", "to": "..." } ] }`.
- Each write is flushed to disk (`FileStream.Flush(true)`) before the next step.

- [ ] **Step 1: Write the failing tests.** Each crash test commits a two-file change with a fault injected, then
  runs `Recover` and `Load`.
  - `Crash_BeforeManifest_LoadsOld`: throw after the temp files are written. Assert the old content, and no temp files
    left.
  - `Crash_AfterManifest_LoadsNew`: throw after the manifest is written. Assert the new content, and the manifest is
    gone.
  - `Crash_AfterFirstRename_LoadsNew`: throw after one rename. Assert both files are new.
  - `Commit_NoFault_LeavesOnlyTargets`: the folder holds only the target files.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement the four steps in order. `Recover` finishes a manifest's renames (skipping any whose
  source is gone), then deletes the manifest and orphan temp files.
- [ ] **Step 4:** Run the filter and the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(config): all-or-nothing multi-file save with crash recovery`.

### Task 3: Reference map and edit operations

**Files:**
- Create:
  - `DCCRailway.Service/Config/ReferenceMap.cs`;
  - `DCCRailway.Service/Config/ConfigEdit.cs` (operations and the pure `Apply`).
- Test: `DCCRailway.Service.Test/Config/ConfigEditTests.cs`.

**Interfaces:**
- Consumes: `ConfigKind`, `RailwayConfig`, the existing records.
- Produces:
  - **Operations:** `abstract record ConfigEdit`, with the cases:
    - `Add(ConfigKind Kind, JsonElement Item)`;
    - `Update(ConfigKind Kind, string Id, JsonElement Item)`;
    - `Remove(ConfigKind Kind, string Id)`;
    - `Rename(ConfigKind Kind, string OldId, string NewId)`;
    - `SetRuleBook(string Name, string? Text)`, where null removes the book.
  - **The pure apply:** `static EditOutcome ConfigEdits.Apply(RailwayConfig current, IReadOnlyList<ConfigEdit> batch)`.
    - `EditOutcome(RailwayConfig Next, IReadOnlyList<RenameRecord> Renames, IReadOnlySet<ConfigKind> ChangedKinds, IReadOnlySet<string> ChangedBooks, bool SettingsChanged)`.
      `SettingsChanged` is true when a `railway.json` field changed, for example a connection rename rewriting
      `DefaultThrottleConnection`.
    - `record RenameRecord(ConfigKind Kind, string OldId, string NewId)`.
    - Throws `ConfigEditException(string message)` for a malformed item, a duplicate id, or a missing id.
  - **The reference map:** `static IEnumerable<(ConfigKind Target, string Id, string Where)> ReferenceMap.References(RailwayConfig c)`
    lists every field that names another entity. `ReferenceMap.RewriteAll(RailwayConfig c, RenameRecord r) → RailwayConfig`
    rewrites them.
- **Reference fields:**

  | Owner | Field | Target |
  | --- | --- | --- |
  | Turnout | `Connection` | connection |
  | Turnout | `Feedback` | sensor |
  | Light | `Connection` | connection |
  | Sensor | `Connection` | connection |
  | Block | `Sensors[]` | sensor |
  | Loco | `Connection` | connection |
  | Mast | `System` | a signal system or rule-book name |
  | Mast | `Heads[].Connection` | connection |
  | Mast | `Rules` slot values | block, turnout or signal |
  | Railway | `DefaultThrottleConnection` | connection |
  | Phase 2 | route turnouts | turnout |
  | Phase 6 | logic | its own fields |

- **Book edits:** `SetRuleBook` puts the text in an in-memory book overlay. `RailwayConfig` gains
  `IReadOnlyDictionary<string,string> RuleBookTexts`, and `RuleLibrary.Load` reads overlay text before files. The
  checker then sees the edited book before anything is saved.

- [ ] **Step 1: Write the failing tests**
  - `Add_Turnout_AppearsInNext_KindChanged`.
  - `Add_DuplicateId_Throws`.
  - `Remove_MissingId_Throws`.
  - `Rename_Block_RewritesMastRuleBindings`: in the abcd fixture, rename block B to B1. Assert every mast rule slot
    that said `B` now says `B1`, `Renames` has one entry, and nothing else differs.
  - `Rename_Connection_RewritesEveryOwner`.
  - `Remove_ReferencedSensor_LeavesDanglingForChecker`: `Apply` succeeds and the checker reports the dangling
    reference.
  - `Batch_IsAllOrNothing`: the second op of a batch fails, the call throws, and `current` is unchanged.
  - `ReferenceMap_CoversEveryReferenceField`: reflect over the config records. Every string property named
    `Connection`, `Feedback`, `Sensors`, `System` or `Rules` is listed in the map, so a new field can't be missed.
  - `SetRuleBook_OverlayIsCheckedBeforeSave`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement `Apply` as a pure function over `with` copies, applying edits in order. Items are
  deserialised with the loader's options.
- [ ] **Step 4:** Run the filter and the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(config): edit operations with rename through one reference map`.

### Task 4: Carry state across a layout rebuild

**Files:**
- Modify:
  - `DCCRailway.Service/Turnouts/TurnoutTracker.cs`;
  - `DCCRailway.Service/Blocks/BlockTracker.cs`;
  - `DCCRailway.Service/Signals/SignalMastController.cs`;
  - `DCCRailway.Service/Rules/SignalRuleEngine.cs`;
  - `DCCRailway.Service/StateStore.cs`.
- Test: `DCCRailway.Service.Test/Config/StateCarryTests.cs`.

**Interfaces:**
- Consumes: `RenameRecord` (Task 3).
- Produces:
  - **Turnouts:** `TurnoutTracker.Export() → IReadOnlyDictionary<string, DCCTurnoutState>`, and a constructor
    parameter `IReadOnlyDictionary<string, DCCTurnoutState>? carried`.
    - A turnout keeps its carried position only when its connection, address and feedback are unchanged.
    - Otherwise it starts `Unknown`.
    - A turnout that was in travel or settling is carried as `Unknown`.
  - **Blocks:** `BlockTracker.Prime(StateStore state) → IEnumerable<BlockChanged>` recomputes every block from the
    stored sensor values. Its changes are published like live ones.
  - **Masts:** `SignalMastController.ReconfigureAsync(IEnumerable<SignalSystemConfig>, IEnumerable<MastConfig>, IReadOnlyList<RenameRecord>)`.
    - A mast whose config (renames applied) is unchanged keeps its driver and last-sent state, so nothing is resent
      and flashing continues.
    - A changed mast gets a new driver and is resent on its next set.
    - A removed mast's driver is stopped. A changed or removed driver's flash timers end.
  - **Rule engine:** `SignalRuleEngine.ExportMasts() → IReadOnlyDictionary<string, CarriedMast>` and a constructor
    parameter `IReadOnlyDictionary<string, CarriedMast>? carried`.
    - `record CarriedMast(string? Wanted, bool Held, (string Aspect, bool Held)? Sent)`.
    - A carried mast whose `MastConfig` (renames applied) is unchanged keeps Wanted, Held and Sent.
    - A changed mast keeps only Held, if its held aspect is still in its book. Its Sent stays, so an unchanged
      outcome isn't resent.
  - **State store:** `StateStore.Rekey(IReadOnlyList<RenameRecord>)` and `StateStore.Forget(ConfigKind, string id)`
    move or drop id-keyed entries (masts, blocks, turnout positions).

- [ ] **Step 1: Write the failing tests**
  - `Turnout_SameAddress_KeepsPosition`.
  - `Turnout_AddressChanged_IsUnknown`.
  - `Turnout_InTravel_IsUnknown`.
  - `Block_Prime_FromStoredSensors`.
  - `Mast_Unchanged_NotResent` (the fake driver records zero sends).
  - `Mast_Renamed_NotResent_StateMoved`.
  - `Engine_CarriedHeld_StaysHeld`.
  - `Engine_ChangedRules_ReevaluatesOnly_ThatMast` (the other masts' explain output is unchanged and no send).
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement. Rule engine evaluation stays one pass, on its worker.
- [ ] **Step 4:** Run the filter and the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(service): carry entity state across a layout rebuild`.

### Task 5: `RailwayService.ApplyConfigAsync` and `ResetTurnoutsAsync`

**Files:**
- Modify:
  - `DCCRailway.Service/RailwayService.cs` (move the layout components into a private `Layout` record held in one
    field that is replaced as a whole);
  - `DCCRailway.Controller/Connections/Events/RailwayEvents.cs` (add `ConfigChanged`).
- Test: `DCCRailway.Service.Test/Config/ApplyConfigTests.cs`.

**Interfaces:**
- Consumes: Tasks 3 and 4.
- Produces:
  - `Task RailwayService.ApplyConfigAsync(RailwayConfig next, IReadOnlyList<RenameRecord> renames, CancellationToken ct)`.
    - The caller (`ConfigStore`) has already checked `next`.
    - It applies the change and returns when every affected mast has been evaluated and its send has completed or
      failed.
  - `Task RailwayService.ResetTurnoutsAsync(string? connection, CancellationToken ct)` runs the start-up set for every
    turnout (or those on one connection) with `Startup` normal or thrown. It is the same code path as the first
    Connected.
  - `sealed record ConfigChanged(IReadOnlySet<string> Kinds, IReadOnlyList<RenameRecord> Renames) : RailwayEvent`.
  - `RailwayService.Config` returns the current snapshot.
- **Order inside `ApplyConfigAsync`:**
  1. Diff connections by id:
     - removed: disconnect, which honours `StopOnDisconnect`; its entities go unknown via the existing Lost path;
     - added: create, subscribe and connect, as `StartAsync` does;
     - changed: removed then added.
  2. Build the new `Layout` from `next`, carrying state (Task 4).
  3. Swap the layout field atomically. Event handlers read the field once per event.
  4. Rekey or forget the `StateStore`.
  5. Prime the blocks.
  6. Dispose the old engine, then start the new one.
  7. Publish `ConfigChanged`.
- **Concurrency:** the swap happens under the existing `_blockGate`. No connection call is made under it, and no await
  happens under it.

- [ ] **Step 1: Write the failing tests** (simulator, abcd fixture)
  - `Apply_AddTurnout_IsUnknown_NoCommandSent` (the simulator's command log is unchanged).
  - `Apply_RenameBlock_MastsKeepAspect_NoSend_HeldStaysHeld`.
  - `Apply_RemoveConnection_DisconnectsIt_OthersUntouched`.
  - `Apply_ChangeConnection_StopOnDisconnect_StopsItsLocos`.
  - `Apply_WhileTurnoutInTravel_ResultIsUnknownThenFeedbackSettles`.
  - `Apply_WhileConnectionFaulted_NothingSentUntilConnected`.
  - `Apply_AddMastWithRules_EvaluatedAndSent`.
  - `ResetTurnouts_SetsStartupStates_OneConnectionOnly`.
  - `Apply_PublishesConfigChanged`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement. Event handlers keep the BINDING rule: enqueue or concurrent-update only.
- [ ] **Step 4:** Run the filter, then the full suite 3 times. Expected: PASS every time.
- [ ] **Step 5:** Commit `feat(service): apply a new config snapshot live; reset turnouts`.

### Task 6: `ConfigStore`: serialised edits, save, rollback, restart

**Files:**
- Create: `DCCRailway.Service/Config/ConfigStore.cs`.
- Test: `DCCRailway.Service.Test/Config/ConfigStoreTests.cs`.

**Interfaces:**
- Consumes: Tasks 1, 2, 3 and 5; `ConfigValidator.Check`, `RuleConfigChecker.Check`.
- Produces: `sealed class ConfigStore : IAsyncDisposable`.
  - `static Task<ConfigStore> OpenAsync(string path, ConnectionPluginRegistry plugins, ILogger logger, TimeProvider? time = null, CancellationToken ct = default)`
    loads, checks, creates and starts the `RailwayService`.
  - `RailwayService Service { get; }` is replaced on restart.
  - `event EventHandler<RailwayService>? ServiceReplaced`.
  - `Task<EditResult> EditAsync(IReadOnlyList<ConfigEdit> batch, CancellationToken ct)`.
    - `EditResult(bool Applied, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)`.
    - Order: queue (one at a time) → `ConfigEdits.Apply` → check (errors → `Applied=false`, nothing changes) →
      `Service.ApplyConfigAsync` → `FolderWriter.Commit(...)`. One commit writes `ConfigFolder.Serialise(next, ChangedKinds)`,
      `railway.json` when `SettingsChanged`, and the changed books.
    - If the commit throws, `ApplyConfigAsync(previous, reversed renames)` rolls back, and the error is returned.
  - `Task<EditResult> RestartAsync(CancellationToken ct)`.
    - It loads the folder and checks it. On errors it refuses and sets `DiskDiverged = true`.
    - Otherwise it stops and disposes the service, creates and starts a new one, raises `ServiceReplaced`, and clears
      `DiskDiverged`.
  - `Task<EditResult> SaveAllAsync(CancellationToken ct)` writes the whole running snapshot and clears
    `DiskDiverged`.
  - `bool ReadOnly`: true when opened from a single file. `EditAsync` then refuses with
    "this config is a single file; run `dcc config split <file> <folder>` to edit it live".
  - `bool DiskDiverged`: while true, `EditAsync` refuses with
    "the files on disk fail the check; fix them and restart, or `config save` to write the running config".

- [ ] **Step 1: Write the failing tests**
  - `Edit_Valid_AppliedAndSaved_OnlyChangedFilesWritten` (other files' timestamps unchanged).
  - `Edit_CheckerError_NothingChanges` (memory and disk are both unchanged).
  - `Edit_SaveFails_RolledBack` (fault-injecting `IFileSystemSteps`; the running config equals the previous one).
  - `Edits_Concurrent_AppliedInOrder` (two `EditAsync` without awaiting; the second sees the first).
  - `Edit_SingleFile_RefusedWithSplitHint`.
  - `Restart_ValidDisk_NewServiceStarted_HoldsDropped_StartupSetRun`.
  - `Restart_InvalidDisk_Refused_EditsRefused_SaveAllRecovers`.
  - `Edit_RuleBook_SavedUnderRules`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement with one `SemaphoreSlim(1)` around each edit, restart or save.
- [ ] **Step 4:** Run the filter and the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(config): ConfigStore — checked live edits, safe save, rollback, restart`.

### Task 7: `dcc` commands for live editing

**Files:**
- Modify:
  - `DCCRailway.Cli/Commands/RunCommand.cs` (open a `ConfigStore`; swap `ShellRunner`'s service on `ServiceReplaced`);
  - `DCCRailway.Cli/Shell/ShellCommandParser.cs`;
  - `DCCRailway.Cli/Shell/ShellCommand.cs`;
  - `DCCRailway.Cli/Shell/ShellRunner.cs`;
  - `DCCRailway.Cli/Shell/EventFormatter.cs` (`ConfigChanged`).
- Create: `DCCRailway.Cli/Samples/layout-demo/` (the rules-demo sample in folder form: `config split` of
  `rules-demo.json`, file for file, including its header comment, which goes to `railway.json`, and its one note).
- Test: `DCCRailway.Service.Test/CliTests.cs` (new cases).

**Interfaces:**
- Consumes: `ConfigStore` (Task 6).
- Produces these shell commands. Each prints `ok` or the checker's diagnostics in the existing error style.
  - `add <kind> <json>`: kind names are `connection`, `loco`, `turnout`, `light`, `sensor`, `block`,
    `signal-system`, `signal`.
  - `update <kind> <id> <json>`.
  - `remove <kind> <id>`.
  - `rename <kind> <old> <new>`.
  - `rules set <book> <file>` and `rules remove <book>`.
  - `restart`.
  - `reset turnouts [<connection>]`.
  - `config save`.
- The feed prints `config changed: turnouts` and `config changed: blocks (B → B1)`.

- [ ] **Step 1: Write the failing tests** (scripted runs against `layout-demo`, copied to a temp folder)
  - `Add_Turnout_ThenTurnoutsShowsIt_FileWritten`.
  - `Rename_Block_WhyShowsNewName`.
  - `Remove_Sensor_InUse_PrintsCheckerError`.
  - `Restart_PrintsServiceRestarted`.
  - `ResetTurnouts_PrintsEachTurnout`.
  - `SingleFileConfig_Add_PrintsSplitHint`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~CliTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the CliTests 3 times in a row, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(cli): live config edit, restart and reset commands`.

### Task 8: Phase 1 acceptance, docs and try-it

**Files:**
- Modify:
  - `README.md` (the config folder, live editing, `config split`, restart, `reset turnouts`, crash safety);
  - `DCCRailway.Cli/Samples/hardware-check.md` (rows for a live edit and a reset on NCE).
- Test: `DCCRailway.Service.Test/Config/LiveConfigAcceptanceTests.cs`.

- [ ] **Step 1: Write the acceptance tests**
  - `Live_AddSignalWithRules_WhileRunning_EvaluatesFromLiveBlocks`.
  - `Live_RenameBlock_ThenOccupyIt_SignalsFollow`.
  - `Live_CrashMidSave_RestartLoadsOneWholeVersion`: fault-inject `IFileSystemSteps` at each step in turn, then reload.
- [ ] **Step 2:** Run the filter. Expected: PASS if Tasks 1–7 are right. A failure is a bug in them; fix it there.
- [ ] **Step 3:** Write the docs. They describe only behaviour that the tests prove.
- [ ] **Step 4:** Run the full suite, then
  `dotnet run --project DCCRailway.Cli -- config check DCCRailway.Cli/Samples/layout-demo`. Expected: PASS, and no
  errors.
- [ ] **Step 5:** Commit `docs: live config — README and hardware rows`.

**Try it (Trevor):**
1. `dcc run DCCRailway.Cli/Samples/layout-demo`.
2. Add a turnout, then rename block B and check that `why` shows the new name.
3. Add a signal with rules.
4. Kill the process during `config save`, then run it again.
5. Hand-break a file and `restart`.
6. Run `reset turnouts`.

---

# Phases 2–10 — outline

Each phase starts with a short design, written with Trevor, then a detailed plan in this format. These outlines fix
the scope, dependencies and what "done" means. The questions listed are for that phase's design.

### Phase 2 — Roster and routes

- **Delivers:**
  - **Roster** in `locos.json`: address, long flag, name, road and number, function labels (0–28, with momentary
    flags), image path, and connection.
  - **Routes** in `routes.json`: id, name, and a list of turnout → position.
  - **Route commands:** `SetRouteAsync(id)` sets the route's turnouts one after another. A route is reported active
    when every turnout's known position matches.
  - **Events:** `RouteStateChanged`. Routes go in the reference map.
  - **CLI:** `routes`, `route <id> set`, `roster`.
- **Depends on:** Phase 1.
- **Done when:** a roster and two routes are built live, setting a route moves its turnouts, and signals follow.
- **Design questions:**
  - Can a route also set signals or lights?
  - Is setting a route refused when a turnout in it is in an occupied block?

### Phase 3 — Server and API

**Carried in from Phases 1 and 2 (fix before the API exposes batch edits):**
- **Renames matched by text instead of by item.** A batch that removes an id and renames another item into it can carry
  state to the wrong item. While a route is being set, this can command the wrong points, for example: remove t3,
  rename t1→t3, t2→t1, t3→t2. Turnout and mast carries have the same flaw (Phase 1 M6). Fix it once: replay the renames
  tracking item identity, then use the result for route runs and for turnout and mast carries.
- Phase 1: nested nulls in edit items; `reset turnouts` after `StopAsync`; warnings dropped on a refused edit.
- Phase 1: removing a turnout, sending a command to its address, and re-adding it within 10 s leaves it unknown.
- Phase 1, Trevor to decide: reconnect while points are moving can settle them from their pre-move reading.
- Phase 2: the API checks function numbers 0–28 on the string overload; serve loco images only from inside the config
  folder.
- Phase 2: stop and edits wait with no time limit for a turnout send that ignores cancellation; a cancel after every
  route command was sent still reports cancelled.

- **Delivers:**
  - **The host:** `DCCRailway.Server`, an ASP.NET Core project hosting `ConfigStore`. It runs as a systemd or launchd
    service.
  - **REST:** CRUD per kind (ids as names), plus commands (power, e-stop, loco, turnout, light, route, signal hold and
    release, reset turnouts, restart, save) and reads (state, `why`, rule tables, checker results).
  - **WebSocket** at `/api/events`: a snapshot on connect, then every `RailwayEvent` and `ConfigChanged`.
  - **Errors:** checker diagnostics are returned in their text form.
  - **OpenAPI** description.
  - **Nothing to archive:** the old `DCCRailway` web project is already removed. It is kept in git at tag
    `archive/old-web-project`.
- **Depends on:** Phases 1 and 2.
- **Done when:** everything the CLI does can be done with `curl` and a WebSocket client, and edits made through the
  API show up in a running `dcc` session.
- **Design questions:**
  - A shared token or none?
  - Should `dcc` gain a remote mode?
  - Is the JSON naming exactly the config files' naming?

### Phase 4 — Phones: WiThrottle, consists, fast clock

- **Delivers:**
  - **WiThrottle server** rebuilt on `RailwayService` per the JMRI protocol:
    - VN, HT, RL roster with function labels;
    - multi-throttle acquire, steal, release, speed, direction and functions;
    - PPA power, PTL/PTA turnouts, PRL/PRA routes;
    - a heartbeat that e-stops on timeout;
    - RCL/RC+ consists;
    - PFT fast clock;
    - mDNS `_withrottle._tcp` plus a fixed port.
    - The old `DCCRailway.WiThrottle` server is already removed; for reference, see git tag `archive/old-web-project`.
  - **Consists:** NCE advanced consists, with simulator support.
  - **Fast clock:** NCE clock commands, with simulator support.
- **Depends on:** Phases 2 and 3.
- **Done when:** Engine Driver and WiThrottle run trains, throw turnouts and set routes on the simulator and on NCE,
  and the heartbeat stops a train when the phone drops.
- **Design questions:**
  - Should consists be stored in config or be runtime only?
  - Is the clock master the NCE clock or the service?

### Phase 5 — Programming and roster import

- **Delivers:**
  - **CV programming:** read and write on the programming track and on the main (NCE, simulator). Programming-track
    use is serialised, and the main track is guarded by power state.
  - **JMRI import:** `roster.xml` import of address, name and function labels.
- **Depends on:** Phases 2 and 3.
- **Done when:** Trevor reads and writes CVs on a real decoder and imports his JMRI roster.
- **Design question:** should a CV snapshot be kept per roster loco?

### Phase 6 — Event logic

- **Delivers:**
  - **Logic rules** in `logic.json` and the rule-book language:
    - triggers: sensor, block, turnout, signal, route, clock;
    - actions: set turnout, set light, set route, hold or release signal, loco function.
  - **Safety:** the checker covers loops and unknown inputs. `why` explains the last firing.
- **Depends on:** Phases 1 and 4 (the clock).
- **Done when:** a fascia button sets a route, and an occupied block lights an LED, both explainable.
- **Design question:** edge-triggered only, or level-triggered too?

### Phase 7 — TCS CS-01 and RailCom

- **Delivers:**
  - A CS-01 connection plugin over LCC/OpenLCB: throttle, accessories and sensors.
  - RailCom train ID reported per block, as `TrainInBlock` events and in the state store.
- **Depends on:** Phase 3. Can move earlier once the CS-01 is on the bench.
- **Done when:** the CS-01 runs beside NCE and `blocks` shows which loco is in each block.
- **Design question:** CS-01 protocol research (LCC transport over TCP or CAN-USB).

### Phase 8 — DCC-EX plugin and MQTT bridge

- **Delivers:**
  - A DCC-EX plugin using the text protocol over serial and TCP.
  - An MQTT bridge that publishes events and accepts commands on a topic tree.
- **Depends on:** Phase 3.
- **Done when:** a DCC-EX station is driven by DCCRailway, and an MQTT client sees and sends events.
- **Design question:** the topic naming scheme.

### Phase 9 — Layout topology and speed profiles

- **Delivers:**
  - **Topology model:** block ends, turnout legs, and which joins which.
    - The checker validates it.
    - It can propose signal-rule bindings.
  - **Speed profiles** per loco, measured over a known block length on the simulator or the layout.
- **Depends on:** Phases 1 and 2.
- **Done when:** the A/B/C/D sample is modelled, binding proposals match the hand-written ones, and a loco is
  calibrated.
- **Design question:** how the topology is written by hand before a UI exists.

### Phase 10 — Automatic running and timetables

- **Delivers:**
  - Trains run block to block on reserved paths, obeying signals and stopping on speed profiles.
  - Schedules and timetables run on the fast clock.
- **Depends on:** Phases 4, 6 and 9.
- **Done when:** two trains run a timetable on the simulator without conflict, and stop on a held red.
- **Design questions:**
  - Reservation granularity (block or section).
  - Recovery when a train is lost.
