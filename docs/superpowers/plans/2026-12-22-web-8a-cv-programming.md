# 8A: Reading and writing decoder CVs Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Read and write a decoder's CVs on the programming track, and write them on the main to a loco on the layout. This
works through the NCE connection and the simulator, with a REST API, progress events and the typed client.

**Architecture:**
- **Controller:** a new connection service, `IProgrammingService`, beside `IThrottleService` and the others.
  - The NCE connection runs one programming-track session per request. It enters programming mode (`0x9E`), reads or writes
    each CV as its own queue item, and leaves (`0x9F`) only if the power was on before.
  - On the main it sends ops-mode writes (`0xAE`).
  - The simulator keeps a decoder on its programming track and a table of CVs per loco on the main.
- **Service:** `ProgrammingDesk` chooses the connection, checks the request, and refuses what would be unsafe:
  - a second session on the same programming track;
  - the programming track while a train is moving;
  - the main while the power is off.

  It publishes a `CvProgress` event per CV.
- **Server:** three endpoints, on the main port only. The throttle port refuses them by construction.

**Phase 8 is split in three plans.** This is 8A. **8B** brings decoder definitions (the user's own JMRI decoder XML folder,
read into plain-language settings) and saved copies (`cv-snapshots/`). **8C** is the Decoder screen (plain-language settings
with the CV number alongside, pending changes as a diff, saved copies and restore, "try it", programming track or the layout),
which ends with the spec's Phase 8 "Ends with".

**Tech Stack:** .NET 11, NUnit, the existing `FakeAdapter` for NCE byte-level tests.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`:
- Goal 6: "read and write CVs in plain language, using decoder definition files the user brings".
- Back-end table: "CV read and write on the programming track and on the main, with progress events (roadmap Phase 5)".
- Phase 8.
- Roadmap Phase 5 (`docs/superpowers/plans/2026-12-09-backend-roadmap.md`): "Programming-track use is serialised, and the
  main track is guarded by power state."

## Global Constraints

- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`; run tests with `< /dev/null`.
- **Ranges:**

  | What | Allowed | Refused with |
  |---|---|---|
  | CV number | 1 to 1024 | `ArgumentOutOfRangeException` (400) |
  | value | 0 to 255 | `ArgumentOutOfRangeException` (400) |
  | CVs in one request | 1 to 256 | `FormatException` (400) |
  | the same CV twice in one write | not allowed | `FormatException` (400), `"CV {n} is listed twice"` |

- **Programming mode:** direct mode only (`DCCProgrammingMode.Direct`).
- **A CV the decoder doesn't answer** is a result with an `Error`, not an exception. The request still answers 200 with every
  CV's result.
- **A whole request refused for safety** is a `ProgrammingRefusedException`, mapped to 409. The wording is fixed:

  | Refusal | Message |
  |---|---|
  | busy | `"the programming track on '{connection}' is in use: wait for it to finish"` |
  | moving | `"stop the trains on '{connection}' first: programming on the programming track can cut the layout's power"` |
  | main, power off | `"turn the power on for '{connection}' first: programming on the main needs it"` |

- **A connection without `IProgrammingService`:** `ServiceNotSupportedException` (400), as other services do.
- **The per-CV errors on the NCE:**
  - a read: `"the decoder did not answer: is a loco on the programming track?"`;
  - a write: `"the decoder did not acknowledge the write"`.
- **Events:** never shown as a state the server has not reported. `CvProgress` carries what the command station answered.

## Review Focus

- **Two browsers reading the same programming track at once:** the second is refused 409 (busy), and neither session's power
  restore is lost. Test: Task 3, `A_second_session_on_one_programming_track_is_refused`.
- **A loco moving on the connection when a programming-track read is asked for:** refused 409, with nothing sent. Test:
  Task 3, `The_programming_track_is_refused_while_a_train_moves`.
- **Power off when writing on the main:** refused 409, nothing sent. Test: Task 3, `The_main_is_refused_with_the_power_off`.
- **An NCE session where the decoder stops answering halfway:** the remaining CVs are still tried, the power is put back on
  if it was on, and the CVs that answered keep their values. Test: Task 1,
  `A_session_that_fails_halfway_still_puts_the_power_back`.
- **The throttle port asked to program:** 403. Test: Task 4, `The_throttle_port_refuses_programming`.

---

### Task 1: The programming service, and the NCE connection's side of it

**Files:**
- Create: `src/DCCRailway.Api/Controller/Connections/Programming/CvTypes.cs`, namespace
  `DCCRailway.Controller.Connections.Programming`
- Modify: `src/DCCRailway.Controller/Connections/Services/Services.cs` (add `IProgrammingService`)
- Modify:
  - `src/DCCRailway.Controller.NCE/Actions/Commands/NCECVRead.cs` and `NCECVWrite.cs`:
    - the command byte goes first;
    - the write's reply is checked with `NCEStandardValidation`;
    - the mode defaults to Direct.
  - `src/DCCRailway.Controller.NCE/Connections/NceServices.cs` (implement the service).
  - `NceConnection.cs` (it records the power it last set, `bool? _power`).
- Test: `test/DCCRailway.Service.Test/NceProgrammingTests.cs` (the same `FakeAdapter` set-up as `NceConnectionTests`)

**Interfaces:**
- Produces:

```csharp
public sealed record CvValue(int Cv, byte Value);
/// <summary>One CV's outcome: its value (read, or written) or why not.</summary>
public sealed record CvResult(int Cv, byte? Value, string? Error);

public interface IProgrammingService {
    /// <summary>Reads each CV on the programming track, in order, in one session; <paramref name="progress"/> hears each result.</summary>
    Task<IReadOnlyList<CvResult>> ReadCvsAsync(IReadOnlyList<int> cvs, IProgress<CvResult>? progress, CancellationToken ct = default);
    Task<IReadOnlyList<CvResult>> WriteCvsAsync(IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress, CancellationToken ct = default);
    /// <summary>Ops-mode writes to <paramref name="loco"/> on the main. Nothing is read back: a result's Value is what was sent.</summary>
    Task<IReadOnlyList<CvResult>> WriteCvsOnMainAsync(DCCAddress loco, IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress, CancellationToken ct = default);
}
```

**The NCE bytes:**

| What | Sent | Reply |
|---|---|---|
| enter programming mode | `9E` | `!` |
| read CV n | `A9 hi lo` | `[value, '!']`; any other reply is the read error |
| write CV n = v | `A8 hi lo v` | `!`; anything else is the write error |
| leave programming mode | `9F` | `!` |
| ops write | `AE locoHi locoLo cvHi cvLo v` (loco bytes from `DCCAddress.AddressBytes`; CV hi/lo plain) | `!` |

**Session rules:**
- Entering raises `PowerChanged(Name, false)` (on the PowerCab, programming mode is the existing "power off").
- Leaving runs only when `_power` was `true` before entering, and raises `PowerChanged(Name, true)`. It runs in a `finally`,
  so a failed CV or a thrown adapter still restores the power.
- Per-CV commands use `reportFailure: false`: the result carries the error, with no `CommandFailed` event.
- A CV the decoder doesn't answer doesn't end the session; the next CV is still tried.
- An adapter exception still faults the connection, as other commands do. The CVs before it keep their results; the failing
  CV and the rest get the exception's message as their `Error`, with nothing more sent. Leaving is still attempted, and its
  own failure is ignored.

- [ ] **Step 1: Write the failing tests** (`NceProgrammingTests`, connection set-up copied from `NceConnectionTests`)
- `A_read_session_enters_reads_each_cv_and_leaves`:
  - set power on first (`SetPowerAsync(true)`), then clear `Sent`;
  - Reply: `A9` gives `[cv == 1 ? 3 : 6, '!']`;
  - `ReadCvsAsync([1, 29])` gives `[(1, 3, null), (29, 6, null)]`;
  - Sent is exactly `[9E]`, `[A9 00 01]`, `[A9 00 1D]`, `[9F]`.
- `A_read_with_no_decoder_answering_gives_the_cvs_error_not_an_exception`:
  - Reply to `A9` is `['3']`;
  - the result is `(1, null, "the decoder did not answer: is a loco on the programming track?")`;
  - no `CommandFailed` event.
- `A_write_sends_the_value_and_reads_the_single_bang_as_success`:
  - `WriteCvsAsync([(3, 5)])` gives `[(3, 5, null)]`;
  - Sent includes `[A8 00 03 05]`.
- `With_the_power_off_the_session_does_not_turn_it_on`: no `SetPowerAsync(true)` first, so no `9F` is sent.
- `Each_cv_is_reported_as_it_comes`: an `IProgress<CvResult>` collecting into a list sees CV 1 then CV 29.
- `A_session_that_fails_halfway_still_puts_the_power_back`:
  - power on; `ReadCvsAsync([1, 29, 30])`, where the reply to CV 29's `A9` is the single byte `0x00` (not a read reply);
  - CV 1 and CV 30 have their values, and CV 29 has the read error (a failed CV does not end the session);
  - the last thing sent is `[9F]`.
- `A_write_on_the_main_is_an_ops_write`: `WriteCvsOnMainAsync(new DCCAddress(1234, DCCAddressType.Long), [(3, 10)])` sends
  exactly `[0xAE, ..loco.AddressBytes, 0x00, 0x03, 0x0A]`, where `loco.AddressBytes` is `[0xC4, 0xD2]`. It sends no `9E`.

- [ ] **Step 2: Run and watch them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~NceProgrammingTests < /dev/null`
Expected: build FAIL, `IProgrammingService` not defined.

- [ ] **Step 3: Add the types and the interface; fix `NCECVRead`/`NCECVWrite`; implement the service on `NceConnection`**

- [ ] **Step 4: Run and watch them pass**, then also `--filter FullyQualifiedName~NceConnectionTests` (no change).

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Api/Controller/Connections/Programming src/DCCRailway.Controller src/DCCRailway.Controller.NCE test/DCCRailway.Service.Test/NceProgrammingTests.cs
git commit -m "programming: CV read and write on the NCE programming track and on the main"
```

### Task 2: The simulator's decoder

**Files:**
- Modify:
  - `src/DCCRailway.Controller.Virtual/Simulation/SimulatorConnection.cs` (implements `IProgrammingService`; the remarks list
    the new option);
  - `src/DCCRailway.Controller/Connections/Services/ISimulatorControl.cs`.
- Test: `test/DCCRailway.Service.Test/SimulatorProgrammingTests.cs`

**Interfaces:**
- Produces, on `ISimulatorControl`:
  - `void SetProgrammingDecoder(IReadOnlyDictionary<int, byte>? cvs)`: null means no decoder on the programming track;
  - `IReadOnlyDictionary<int, byte> MainCvs(DCCAddress loco)`: the CVs written on the main to that loco.
- `SimulatorConnection.DefaultDecoder` (public static) has these CVs:

  | CV | Value |
  |---|---|
  | 1 | 3 |
  | 7 | 1 |
  | 8 | 13 |
  | 17 | 192 |
  | 18 | 3 |
  | 29 | 6 |

  Any other CV reads 0.

**Rules:**
- Each CV is its own queue item.
- Option `programmingDelayMs` (default 0) waits before each CV answers.
- With no decoder:
  - a read's error is `"no decoder on the programming track"`;
  - a write's error is the same.
- A write changes the decoder's table, so a later read gives the new value.
- The simulator's power is not changed by programming. It has a separate programming track.

- [ ] **Step 1: Write the failing tests**
- `The_default_decoder_reads_address_3`: `ReadCvsAsync([1, 29, 500])` gives `[(1, 3, null), (29, 6, null), (500, 0, null)]`.
- `A_write_is_read_back`: write `(1, 44)`, then read CV 1, which gives 44.
- `With_no_decoder_each_cv_says_so`: after `SetProgrammingDecoder(null)`, a read of CV 1 gives
  `(1, null, "no decoder on the programming track")`.
- `A_main_write_lands_on_that_loco`: `WriteCvsOnMainAsync(new DCCAddress(3, Short), [(3, 12)])` makes `MainCvs(...)[3] == 12`;
  another loco's `MainCvs` is empty.
- `Progress_hears_every_cv_in_order`.

- [ ] **Step 2: Run and watch them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~SimulatorProgrammingTests < /dev/null`
Expected: FAIL. `SimulatorConnection` does not implement `IProgrammingService` (build error, or a cast fails).

- [ ] **Step 3: Implement**

- [ ] **Step 4: Run and watch them pass**, then also `--filter FullyQualifiedName~SimulatorTests` (no change).

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Controller.Virtual src/DCCRailway.Controller/Connections/Services/ISimulatorControl.cs test/DCCRailway.Service.Test/SimulatorProgrammingTests.cs
git commit -m "programming: the simulator keeps a decoder on its programming track and CVs per loco on the main"
```

### Task 3: The programming desk: choice, checks, refusals and progress events

**Files:**
- Create:
  - `src/DCCRailway.Service/Programming/ProgrammingDesk.cs`;
  - `src/DCCRailway.Service/Programming/ProgrammingRefusedException.cs`.
- Modify:
  - `src/DCCRailway.Service/RailwayService.cs` (a `Programming` property, the desk; it is given `Connection(...)`, the state
    store, the config and `Publish`);
  - `src/DCCRailway.Api/Controller/Connections/Events/RailwayEvents.cs` (add `CvProgress`);
  - `src/DCCRailway.Api/Service/Api/ApiJson.cs` (register `CvProgress` with the other event types);
  - `src/DCCRailway.Web/State/LogLines.cs`, `src/DCCRailway.Web/State/RailwayState.cs` and
    `src/DCCRailway.Cli/Shell/EventFormatter.cs` (each handles `CvProgress`, as each handles `PowerChanged`).
- Test:
  - `test/DCCRailway.Service.Test/ProgrammingDeskTests.cs` (layout and `NewService` as in `RailwayServiceTests`);
  - the Web and CLI tests for event lines, if they list every event type (find them by grepping for `PowerChanged` in
    `test/`).

**Interfaces:**
- Consumes: Task 1's types, and `ISimulatorControl` from Task 2.
- Produces:

```csharp
public sealed record CvProgress(string Connection, string Track, int Cv, byte? Value, string? Error, int Done, int Total) : RailwayEvent(Connection) {
    public const string Programming = "programming", Main = "main";
}
public sealed class ProgrammingDesk {
    /// <summary>The connection a programming-track request uses: <paramref name="requested"/>, else the default throttle connection if it can program, else the only connection that can.</summary>
    public string ConnectionFor(string? requested);
    public Task<(string Connection, IReadOnlyList<CvResult> Results)> ReadAsync(string? connection, IReadOnlyList<int> cvs, CancellationToken ct, EventCause? cause = null);
    public Task<(string Connection, IReadOnlyList<CvResult> Results)> WriteAsync(string? connection, IReadOnlyList<CvValue> writes, CancellationToken ct, EventCause? cause = null);
    /// <summary>Ops-mode writes to a configured loco (id or address, as <c>SetLocoSpeedAsync</c> takes) on its own connection.</summary>
    public Task<(string Loco, IReadOnlyList<CvResult> Results)> WriteOnMainAsync(string locoIdOrAddress, IReadOnlyList<CvValue> writes, CancellationToken ct, EventCause? cause = null);
}
public sealed class ProgrammingRefusedException(string message) : InvalidOperationException(message);
```

**Rules, in this order, before anything is sent:**
- **Check the request** against the Global Constraints' ranges.
- **Choose the connection.** With several that can program and none asked for, throw `FormatException("choose a connection:
  more than one can program")`. With none: `ServiceNotSupportedException`.
- **Programming track:**
  - a train moving means any loco in the state store, on that connection, with speed > 0: refuse (moving);
  - then take the connection's session gate (`SemaphoreSlim(1)` per connection, `Wait(0)`): refuse (busy) when it is taken;
  - release the gate in a `finally`.
- **Main:** the state store's `Power(connection)` is not `true`: refuse (main, power off).
- **Progress:** each `CvResult` is published as `CvProgress` with `Done` (1-based) and `Total`, and the request's cause.

- [ ] **Step 1: Write the failing tests**
- `A_read_on_the_default_connection_answers_and_publishes_progress`:
  - `Programming.ReadAsync(null, [1, 29])` on simA gives connection `"simA"` and values 3 and 6;
  - two `CvProgress` events with `Track "programming"`, `Done` 1 and 2, and `Total` 2.
- `The_programming_track_is_refused_while_a_train_moves`:
  - `SetLocoSpeedAsync("loco-a", 20)`, wait for its `LocoStateChanged`;
  - then `ReadAsync("simA", [1])` throws `ProgrammingRefusedException` with the moving text, and no `CvProgress` is published.
- `A_second_session_on_one_programming_track_is_refused`:
  - layout simA with option `programmingDelayMs` 200;
  - start one read of 3 CVs, and while it runs a second `ReadAsync("simA", [1])` throws busy;
  - the first completes with 3 results.
- `A_read_on_another_connection_runs_alongside`: while simA is busy, `ReadAsync("simB", [1])` completes.
- `The_main_is_refused_with_the_power_off`: no power on; `WriteOnMainAsync("loco-a", [(3, 9)])` throws with the main text.
- `A_main_write_goes_to_the_locos_connection_and_address`:
  - power on simA, then `WriteOnMainAsync("loco-a", [(3, 9)])`;
  - simA's `MainCvs(new DCCAddress(3, Short))[3] == 9`;
  - the progress events' `Track` is `"main"`.
- `Out_of_range_and_doubled_cvs_are_refused` (`[TestCase]`s): CV 0, CV 1025, an empty list, 257 CVs, and a write listing CV
  3 twice ("CV 3 is listed twice").
- `With_several_connections_and_no_default_one_must_be_chosen`: a layout without `DefaultThrottleConnection` gives
  `ReadAsync(null, [1])` → `FormatException` starting `"choose a connection"`.
- `CvProgress_round_trips_as_json`: serialise a `CvProgress` as a `RailwayEvent` with `ApiJson.Options`, read it back, and
  get the same record.

- [ ] **Step 2: Run and watch them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~ProgrammingDeskTests < /dev/null`
Expected: build FAIL, `ProgrammingDesk` not defined.

- [ ] **Step 3: Implement the desk, the event and its four registrations**

- [ ] **Step 4: Run and watch them pass**, then the Web and CLI suites (an event switch that misses `CvProgress` fails there).

Run: `dotnet test test/DCCRailway.Web.Test < /dev/null` and `dotnet test test/DCCRailway.Service.Test < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Service src/DCCRailway.Api src/DCCRailway.Web/State src/DCCRailway.Cli test/DCCRailway.Service.Test test/DCCRailway.Web.Test
git commit -m "programming: one session per programming track, nothing while trains move, the main only with power, progress events"
```

### Task 4: The API, the typed client, and the docs

**Files:**
- Create:
  - `src/DCCRailway.Api/Service/Api/ProgrammingBodies.cs`;
  - `src/DCCRailway.Server/Endpoints/ProgrammingEndpoints.cs`.
- Modify:
  - `src/DCCRailway.Server/Endpoints/CommandEndpoints.cs` (`StatusOf`: `ProgrammingRefusedException` → 409);
  - the place the main app maps its endpoints (where `ImportEndpoints.Map(api)` is called);
  - `src/DCCRailway.Client/IRailwayServer.cs` and `RailwayApiClient.cs` (three methods);
  - the Web test fake that implements `IRailwayServer` (`FakeControl`): throw `NotSupportedException` until 8C uses them.
- Modify: `README.md`:
  - the endpoint table gets the three rows;
  - a short "Programming decoders" section with the rules and refusals above;
  - the event list gets `cvProgress`.
- Modify: `docs/superpowers/STATUS.md`:
  - "8A done";
  - next 8B then 8C;
  - the hardware check below.
- Test:
  - `test/DCCRailway.Server.Test/ProgrammingEndpointTests.cs`;
  - the OpenAPI/typed-client check, whichever existing test compares the client with the OpenAPI document (find it by grepping
    `openapi` in `test/DCCRailway.Server.Test`).

**Interfaces:**
- Consumes: `ProgrammingDesk` (Task 3).
- Produces:

```csharp
public sealed record CvReadRequest(IReadOnlyList<int> Cvs, string? Connection = null);
public sealed record CvWriteRequest(IReadOnlyList<CvValue> Writes, string? Connection = null);
public sealed record CvMainRequest(IReadOnlyList<CvValue> Writes);
public sealed record CvReply(string Connection, IReadOnlyList<CvResult> Results);
public sealed record CvMainReply(string Loco, IReadOnlyList<CvResult> Results);
```

**Endpoints**, each through `CommandEndpoints.Run`; a missing or unreadable body is 400:

| Endpoint | Takes | Returns |
|---|---|---|
| `POST /api/programming/read` | `CvReadRequest` | `CvReply` |
| `POST /api/programming/write` | `CvWriteRequest` | `CvReply` |
| `POST /api/locos/{id}/cvs` | `CvMainRequest` | `CvMainReply`; an unknown loco is 404 |

- Client methods:
  - `Task<CvReply> ReadCvsAsync(IReadOnlyList<int> cvs, string? connection, CancellationToken ct)`;
  - `Task<CvReply> WriteCvsAsync(IReadOnlyList<CvValue> writes, string? connection, CancellationToken ct)`;
  - `Task<CvMainReply> WriteCvsOnMainAsync(string loco, IReadOnlyList<CvValue> writes, CancellationToken ct)`.

- [ ] **Step 1: Write the failing tests** (`ServerFixture` as in `ImportEndpointTests`)
- `A_read_answers_each_cvs_value`: posting `{ "cvs": [1, 29], "connection": "<the fixture's simulator id>" }` gives 200,
  with values 3 and 6.
- `A_write_then_read_gives_the_new_value`.
- `A_refusal_is_409_with_its_words`: power off, `POST /api/locos/{a fixture loco}/cvs` gives 409, and the error starts
  `"turn the power on"`.
- `Bad_cvs_are_400` (CV 0) and `An_unknown_loco_is_404`.
- `The_throttle_port_refuses_programming`: `POST /api/programming/read` on the throttle port gives 403. Use the throttle-port
  fixture the existing throttle-port tests use.
- `The_client_reads_and_writes` (in `ServerClientTests`): `RailwayApiClient.ReadCvsAsync([1], conn)` gives value 3.

- [ ] **Step 2: Run and watch them fail**

Run: `dotnet test test/DCCRailway.Server.Test --filter "FullyQualifiedName~ProgrammingEndpointTests|FullyQualifiedName~ServerClientTests" < /dev/null`
Expected: build FAIL, or 404s for the unmapped routes.

- [ ] **Step 3: Map the endpoints, add the 409 mapping, the client methods, the fake's stubs, and the docs**

- [ ] **Step 4: Run and watch them pass, then the full suites**

Run:
- `./scripts/test.sh < /dev/null` (expected: all pass, including the OpenAPI check);
- `./scripts/test.sh --e2e < /dev/null` (expected: all pass; nothing on the web changed).

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Api src/DCCRailway.Server src/DCCRailway.Client test/DCCRailway.Server.Test test/DCCRailway.Web.Test README.md docs/superpowers/STATUS.md
git commit -m "programming: read, write and write-on-the-main endpoints, the typed client, docs"
```

**Hardware check for Trevor** (recorded in STATUS, not automated): on the NCE PowerCab, `POST /api/programming/read` with
`{"cvs":[1,29]}`, with a loco on the programming track, gives its address and CV 29.

If reads time out, raise the connection's adapter `TimeoutMs`. The programming track answers more slowly than other
commands, and an NCE read can take a few seconds.
