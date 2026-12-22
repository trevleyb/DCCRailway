# Web Phase 9A: The NCE Packet Analyser, a Listen-Only Connection — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A packet analyser on a serial port hears what the command station puts on the rails (handheld cabs included), and the server shows it as the turnout, light and loco state of the connection it hears, with cause `hardware`.

**Architecture:** A new built-in plugin, `NCEPacketAnalyser`, in `DCCRailway.Controller.NCE`. It offers no services (nothing is ever sent through it) and is marked `ListenOnly`. It reads text lines from its port and decodes each one with Trevor's `trevleyb.DCCPacketAnalyser` 1.0.1 library, restored from a repo-local feed. The decoded packets become two new connection events, `LocoHeard` and `AccessoryHeard`, raised only when what was heard for that loco group or output changes. The service turns those into `LocoStateChanged`, `TurnoutChanged` or `LightChanged` for the connection named in the analyser's `listensTo` setting. Anything that equals the stored state is dropped, so the server's own commands, which the analyser hears too, are not published twice. On the web, Connections marks the analyser "Listen only" and names what it hears, and the plugin's own screen sets its port, speed and `listensTo`.

**Tech Stack:** .NET 11, System.IO.Ports, trevleyb.DCCPacketAnalyser 1.0.1 (MIT, net8.0, Trevor's), NUnit 4, bUnit.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`:
- State and events: "Observed commands from a listen-only connection are published as turnout and loco state with cause `hardware`".
- Commands and services: "NCE packet analyser connection plugin (serial, listen-only) — Hear handheld cabs on a PowerCab".
- Phase 9: "the analyser on Connections as a listen-only source".

Also `docs/superpowers/specs/2026-12-22-command-station-plugins-design.md`: each plugin owns its settings, its screen and its endpoints.

## Global Constraints

- `DCCRailway.Api` references only the framework (DependencyTests).
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`, and `< /dev/null` on `dotnet test`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never commit `DCCRailway.sln.DotSettings.user`.
- Tests never need hardware: the port is behind `IAnalyserPort`, faked in tests.
- Web: 44 px targets on a phone, 13 px smallest text, works at 390 px; a state always has words, never colour alone.

## Decided here

- **The library (Trevor's choice, 2026-12-22).**
  - Copy `~/.nuget/packages/trevleyb.dccpacketanalyser/1.0.1/trevleyb.dccpacketanalyser.1.0.1.nupkg` to `local-packages/`.
  - Add `<add key="local" value="local-packages" />` to `nuget.config`, after nuget.org.
  - Add `<packageSourceMapping>`: `trevleyb.*` from `local`, `*` from nuget.org.
  - `PackageReference Include="trevleyb.DCCPacketAnalyser" Version="1.0.1"` in `DCCRailway.Controller.NCE.csproj` only.
- **What the library's behaviour means for this code (probed 2026-12-22):**
  - It takes hex text with the check byte, e.g. `"03 3F 90 AC"`. A line it can't read gives an `ErrorMessage`.
  - It reports a packet as a `DuplicateMessage` when its summary matches an earlier packet's. That drops distinct packets: outputs 1 and 2 of one board both read `A0001R`. **So each line is decoded by a new `PacketAnalyser`.** Repeats are suppressed here, by what changed (below).
  - `AccessoryMessage.Address` is the board number. The output number and the activate bit come from the packet bytes `b1 b2`:
    - output = `(((~b2 >> 4) & 7) << 6 | (b1 & 0x3F)) - 1) * 4 + ((b2 >> 1) & 3) + 1`;
    - activate = `(b2 & 0x08) != 0`;
    - state = `(b2 & 1) == 1 ? Closed : Thrown` (NCE: normal is closed and light off; reverse is thrown and light on).
  - **Only activate packets count.** A packet with the activate bit clear (the "off" half of a pair) is ignored, and so is an output ≤ 0 or > 2044.
  - Function bits come from the bytes, not from `FunctionsMessage.BitValues`, which reads F0 on as `00`:
    - `100DDDDD`: F0 is bit 4, F1–F4 are bits 0–3.
    - `1011DDDD`: F5–F8.
    - `1010DDDD`: F9–F12.
    - `0xDE`, then a byte: F13–F20.
    - `0xDF`, then a byte: F21–F28.
    - The library's `Group` tells which group it is.
  - Speed: when the byte after the address is `0x3F` (128 steps), `Speed` is 0–126 as is. Otherwise it is 28 steps, scaled as `round(speed × 126 / 28)`.
  - Direction:
    - `EStop` gives speed 0, keeping the last direction heard;
    - `Stop` gives speed 0, keeping the last direction;
    - `Forward` and `Reverse` map to `DCCDirection`.
  - Ignored packets: idle, signal (extended accessory), CV, consist, momentum, control, analog and speed-steps packets.
- **The analyser's set-up** (from the old `PacketProcessorTask`, removed in 1364f79): after opening, send `H2`, `A+`, `I-`, `L+`, `R-`, `S+`. Send each 20 times, 50 ms apart, through `TimeProvider`. Lines end in CR, LF or both. A line split across two reads is joined.
- **Settings**, in `NcePacketAnalyserSettings`, in `DCCRailway.Controller.NCE.Api`:
  - `Port` (string?);
  - `Baud` (int, default 9600);
  - `ListensTo` (string?, a connection id);
  - `Holds` is `Port`; `AnswerTime` is 2 s;
  - `Summary`: `"packet analyser on {Port} at {Baud} baud, hears {ListensTo}"`.
  - Problems:
    - `choose the port the analyser is on`;
    - `the speed must be more than 0 baud, got {n}`;
    - `choose the connection the analyser hears`.
- **Plugin**:
  - `[ConnectionPlugin("NCEPacketAnalyser", Aliases = ["PacketAnalyser"], Services = [], Adapters = ["Serial"], Settings = typeof(NcePacketAnalyserSettings), ListenOnly = true)]`;
  - `ConnectionPluginAttribute.ListenOnly` (bool), carried as `PluginDescription.ListenOnly` (a new last parameter, default `false`).
- **Events**, in `RailwayEvents.cs`:
  - `LocoHeard(string Connection, DCCAddress Address, int? Speed, DCCDirection? Direction, IReadOnlyDictionary<int,bool> Functions)`. Functions holds only the group heard; speed and direction are null on a function packet.
  - `AccessoryHeard(string Connection, int Address, DCCTurnoutState State)`.
  - `RailwayEvent` gains `public bool Heard { get; init; }`: true on events the service made from heard ones.
- **Repeat suppression in the connection:** remember the last value heard per key. Keys are: loco and speed; loco and function group; accessory output. Raise only when a value differs from the last one heard. `Reset` on connection loss forgets everything.
- **Service mapping**, for events from a connection whose plugin is listen-only. The target is `T = listensTo`:
  - `AccessoryHeard`: if `T` has a light at that address, it becomes `LightChanged(T, address, State == Thrown)`, and the existing inverted-light step then applies. Otherwise it becomes `TurnoutChanged(T, address, State)`.
  - `LocoHeard`: becomes `LocoStateChanged(T, address, Speed ?? stored ?? 0, Direction ?? stored ?? Forward, stored functions overlaid with the heard ones, Reported)`.
  - Both get `Heard = true`. An event equal to what `StateStore` holds for `T` is dropped.
  - Cause: the CauseBook's expected cause if one matches (the server's own command, heard back), otherwise `hardware`.
  - The analyser's own `ConnectionStateChanged` stays under its own id. It never makes `T` lost.
- **Checks**, all errors, exact text:
  - `connection 'pa': choose the connection the analyser hears`;
  - `connection 'pa': listens to unknown connection 'x'`;
  - `connection 'pa' cannot listen to itself`;
  - `connection 'pa' cannot listen to 'pb', which only listens`;
  - `turnout 't1': connection 'pa' only listens`, and the same for light, sensor, signal, loco and turntable.
  - Renaming the heard connection rewrites `settings.listensTo`.

## Review Focus

1. **Unplugged analyser.** Its fault is shown on its own row. The NCE connection stays connected, and that connection's sensors and blocks are not forgotten.
2. **Refresh flood.** The command station repeats every loco's speed packet many times a second. 1000 identical lines give one event, no log lines and nothing on the event stream.
3. **The server's own command, heard back.** No second published event, and the cause stays the client's or route's.
4. **Noise and half-lines.** Garbage, a line cut in two by the read, or a port opened mid-packet: ignored or joined, and never a fault.
5. **A handheld drives a loco not in the roster.** Its state is stored without error and without an entity id; a later roster entry at that address shows it.

---

### Task 1: The library back, and what a line says

**Files:**
- Create `local-packages/trevleyb.dccpacketanalyser.1.0.1.nupkg` (copied).
- Modify `nuget.config` and `src/DCCRailway.Controller.NCE/DCCRailway.Controller.NCE.csproj`.
- Modify `src/DCCRailway.Api/Controller/Connections/Events/RailwayEvents.cs` (`LocoHeard`, `AccessoryHeard`, `Heard`).
- Create `src/DCCRailway.Controller.NCE/Connections/PacketHearing.cs`.
- Test: `test/DCCRailway.Service.Test/Nce/PacketHearingTests.cs`.

**Interfaces:**
- Produces: `public sealed class PacketHearing(string connection)`, with:
  - `IReadOnlyList<RailwayEvent> Hear(string line)`;
  - `IReadOnlyList<RailwayEvent> Take(string text)`: buffers, splits on CR and LF, and calls `Hear` per whole line;
  - `void Reset()`.

- [ ] **Step 1: Write the failing tests** (lines from the probe). Each test below gives its input and the events it must return.

| Test | Input | Expected events |
|---|---|---|
| `A_128_step_speed_is_a_loco_heard` | `"03 3F 90 AC"` | `LocoHeard("pa", short 3, 15, Forward, {})` |
| `A_long_address_is_heard` | `"C1 2C 3F 90 42"` | long 300, 15, Reverse |
| `A_28_step_speed_is_scaled` | `"03 64 67"` | speed `round(5×126/28)` = 23, Forward |
| `An_estop_is_speed_0_in_the_last_direction` | `"03 3F 10 2C"`, then `"03 3F 01 3D"` | second event: speed 0, Reverse |
| `F0_on_is_read_from_the_packet` | `"03 90 93"` | Functions `{0:true,1:false,2:false,3:false,4:false}`, speed and direction null |
| `F5_to_F8` | `"03 B1 B2"` | `{5:true,6:false,7:false,8:false}` |
| `F13_to_F20` | `"03 DE 05 D8"` | F13 and F15 on |
| `An_accessory_output_comes_from_the_pair_bits` | `"81 F8 79"`, `"81 FA 7B"`, `"81 FC 7D"`, `"81 FE 7F"` | outputs 1, 2, 3, 4, each Thrown |
| `The_activate_bit_must_be_set` | `"81 F0 71"` | none |
| `Board_two_and_closed` | `"82 F9 7B"` | output 5, Closed |
| `A_repeat_is_heard_once` | the same speed line 1000 times | 1 event |
| `A_change_after_a_repeat_is_heard` | speed 15, then 15, then 20 | 2 events |
| `Outputs_of_one_board_are_not_duplicates` | `"81 F8 79"`, then `"81 FA 7B"` | 2 events (the library alone loses the second) |
| `Garbage_and_idle_say_nothing` | `"garbage"`, `""`, `"FF 00 FF"`, `"03 3F 90"` | none |
| `A_line_split_across_reads_is_joined` | `Take("03 3F 9")`, then `Take("0 AC\r\n")` | 1 event |
| `Reset_forgets` | the same line before and after `Reset()` | 2 events |

- [ ] **Step 2: Run them to see them fail.** Run `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~PacketHearing" < /dev/null`. Expected: a compile failure (no `PacketHearing`).
- [ ] **Step 3: Implement.**
  - Restore the feed and the package; check `dotnet restore` succeeds.
  - Add the events.
  - Write `PacketHearing`, using `new PacketAnalyser().Decode(line)` per line, then the bytes, as in Decided here.
  - The last values heard sit in one dictionary keyed by a record `(string Kind, int Address, DCCAddressType Type, int Group)`.
- [ ] **Step 4: Run them to see them pass.** Same command; expected PASS. Then run `scripts/test.sh`: every suite green.
- [ ] **Step 5: Commit** `nce: hear DCC packets with the DCCPacketAnalyser library (back from the local feed)`.

### Task 2: The plugin and its connection

**Files:**
- Modify `src/DCCRailway.Controller/Connections/Plugins/ConnectionPluginAttribute.cs` (`ListenOnly`).
- Modify `src/DCCRailway.Api/Service/Api/ServerBodies.cs` (`PluginDescription.ListenOnly`), and where the server builds it.
- Create `src/DCCRailway.Controller.NCE.Api/NcePacketAnalyserSettings.cs`.
- Create `src/DCCRailway.Controller.NCE/Connections/IAnalyserPort.cs` (interface and the `AnalyserSerialPort` System.IO.Ports implementation).
- Create `NcePacketAnalyserConnection.cs`, and add `NcePacketAnalyserFactory` to `NceFactories.cs`.
- Test: `test/DCCRailway.Service.Test/Nce/PacketAnalyserConnectionTests.cs`, with `FakeAnalyserPort`.

**Interfaces:**
- Consumes `PacketHearing` (Task 1).
- Produces:
  - `public interface IAnalyserPort : IDisposable { void Open(); void Write(string text); string ReadAvailable(); }`. `ReadAvailable` returns `""` when nothing is waiting and throws `IOException` when the port is gone.
  - The internal constructor `NcePacketAnalyserConnection(ConnectionConfig, ILogger, Func<IAnalyserPort>, TimeProvider?)`.
  - `PluginDescription(..., bool Simulator, bool ListenOnly = false)`.

- [ ] **Step 1: Write the failing tests.**

| Test | What it checks |
|---|---|
| `Connecting_sends_the_set_up_commands` | The fake port received `"H2"` ×20, then `"A+"` ×20, `"I-"`, `"L+"`, `"R-"`, `"S+"`, in that order, after the `FakeTimeProvider` advanced 6 s. The state is `Connected`. |
| `What_the_port_says_is_raised` | The fake yields `"81 F8 79\r\n"`; after one 50 ms poll, `AccessoryHeard("pa", 1, Thrown)` is raised. |
| `A_lost_port_faults_the_connection` | `ReadAvailable` throws `IOException`; the state is `Faulted`, with its message as the reason. |
| `Reconnecting_forgets_what_was_heard` | The same line heard before and after a fault is raised twice. |
| `It_offers_no_services` | `Services` is empty, and `TryGetService<ITurnoutService>` is false. |
| `Settings_problems` | The three messages in Decided here, and `Holds` == the port. |
| `The_plugin_is_listen_only` | The registry's description of `NCEPacketAnalyser` has `ListenOnly` true, alias `PacketAnalyser`, adapters `["Serial"]`. |

- [ ] **Step 2: Run them to see them fail.** Run `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~PacketAnalyserConnection" < /dev/null`. Expected: a compile failure.
- [ ] **Step 3: Implement.**
  - `OpenAsync` opens the port and sends the set-up, using `Task.Delay(50 ms, Time)`.
  - A poller (`AddPoller("listen", 50 ms, …)`) reads, `Take`s and `Raise`s.
  - On connection loss, `PacketHearing.Reset()`.
- [ ] **Step 4: Run them to see them pass**, then `scripts/test.sh`. Expected: green.
- [ ] **Step 5: Commit** `nce: the packet analyser plugin, listen-only`.

### Task 3: Checked, and following renames

**Files:**
- Modify `src/DCCRailway.Service/Config/ConfigValidator.cs`.
- Modify `src/DCCRailway.Service/Config/ReferenceMap.cs`.
- Test: `test/DCCRailway.Service.Test/Config/ListenOnlyConfigTests.cs`.

**Interfaces:**
- Consumes `ConnectionPluginAttribute.ListenOnly` and `NcePacketAnalyserSettings.ListensTo` (Task 2).

- [ ] **Step 1: Write the failing tests.**
  - One per check in Decided here, with the exact messages. The layout has `nce` (`NCEPowerCab`) and `pa` (`NCEPacketAnalyser`, listensTo `nce`).
  - `A_good_analyser_passes`.
  - `Renaming_the_heard_connection_rewrites_listensTo`: rename `nce` to `cab`; `pa`'s settings read `listensTo: "cab"`, and the check passes.
- [ ] **Step 2: Run them to see them fail.** Run `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~ListenOnlyConfig" < /dev/null`. Expected: FAIL (no messages).
- [ ] **Step 3: Implement** the checks, and the rename of the settings JSON's `listensTo` (case-insensitive key) in ReferenceMap.
- [ ] **Step 4: Run them to see them pass**, then `scripts/test.sh`. Expected: green.
- [ ] **Step 5: Commit** `config: a listen-only connection is checked and follows renames`.

### Task 4: Heard state, published as the heard connection's

**Files:**
- Modify `src/DCCRailway.Service/RailwayService.cs` (`OnConnectionEvent`: the mapping step before the existing steps).
- Modify `src/DCCRailway.Service/CauseBook.cs` (`Heard` events are from the layout).
- Test: `test/DCCRailway.Service.Test/HeardStateTests.cs`, using the existing fake connection helpers to raise heard events from a fake listen-only plugin.

**Interfaces:**
- Consumes `LocoHeard`, `AccessoryHeard` and `Heard` (Task 1), and `ListenOnly` (Task 2).

- [ ] **Step 1: Write the failing tests.**

| Test | What it checks |
|---|---|
| `A_heard_accessory_is_the_turnouts_state` | Turnout `t5` is on `nce` at 12. Heard `AccessoryHeard("pa", 12, Thrown)` publishes `TurnoutChanged("nce", 12, Thrown)` with EntityId `t5`, Heard true and Cause `hardware`. The snapshot shows `t5` Thrown. |
| `A_heard_accessory_at_a_light_is_the_light` | Light `l1` is on `nce` at 40; Thrown gives `LightChanged("nce", 40, true)`. With `l1` inverted, it gives `On = false`. |
| `A_heard_loco_merges_with_what_is_known` | The store holds `nce` short 3 at speed 10, F1 on. Heard functions `{0:true,…,4:false}` give speed 10 and F0 on, F1 off. Source is `Reported` and Cause is `hardware`. |
| `What_the_server_sent_and_then_heard_is_published_once` | A client sets `t5` Thrown (published once, cause client). Heard Thrown within the window publishes nothing more. |
| `The_analysers_fault_is_its_own` | `pa` goes Faulted; the `nce` sensors and blocks are kept, and the snapshot shows `nce` connected. |
| `A_loco_not_in_the_roster_is_stored` | Heard short 77 gives a snapshot loco at 77 with no entity and no error logged. |
| `A_flood_publishes_nothing` | 500 heard copies of the stored state publish 0 events. |

- [ ] **Step 2: Run them to see them fail.** Run `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~HeardState" < /dev/null`. Expected: FAIL.
- [ ] **Step 3: Implement.** The mapping is the first step in `OnConnectionEvent`: an unmatched heard event is dropped; a matched one goes through the existing steps (inverted light, entity id, publish, turnout tracker).
- [ ] **Step 4: Run them to see them pass**, then `scripts/test.sh`. Expected: green.
- [ ] **Step 5: Commit** `service: what the analyser hears is the state of the connection it hears`.

### Task 5: On the web

**Files:**
- Modify `src/DCCRailway.Web/Pages/Connections.razor` (the listen-only chip and "hears {name}").
- Create `src/DCCRailway.Controller.NCE.Web/PacketAnalyserScreen.razor`.
- Modify `NceScreens.cs`: register `new ConnectionScreen(["NCEPacketAnalyser", "PacketAnalyser"], typeof(PacketAnalyserScreen), null)` with `ConnectionScreens`, as the NCE screen is.
- Modify `README.md` (the plugin, its settings and what it publishes).
- Tests: `test/DCCRailway.Web.Test/ConnectionsPageTests.cs` and `test/DCCRailway.Web.Test/Plugins/PacketAnalyserScreenTests.cs`.

**Interfaces:**
- Consumes `PluginDescription.ListenOnly` (Task 2) and `NcePacketAnalyserSettings` (Task 2).

- [ ] **Step 1: Write the failing tests.**

| Test | What it checks |
|---|---|
| `A_listen_only_connection_says_so` | The `pa` row shows a chip `Listen only` and the text `hears NCE PowerCab (nce)`, the heard connection's name and id. |
| `The_screen_sets_port_speed_and_what_it_hears` | The port drop-down lists `/api/system/ports`. Speed defaults to 9600. "Listens to" lists only connections whose plugin is not listen-only, without itself. Choosing `nce` writes `settings.listensTo = "nce"`. |
| `The_screen_says_the_problems` | With no port, the text reads `choose the port the analyser is on`. |
| `The_test_button_is_there` | The connection test runs for it, as for NCE. |

- [ ] **Step 2: Run them to see them fail.** Run `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ConnectionsPage|FullyQualifiedName~PacketAnalyserScreen" < /dev/null`. Expected: FAIL.
- [ ] **Step 3: Implement.** Use the NCE screen's field classes so the fields match (one height, labels above).
- [ ] **Step 4: Run them to see them pass**, then the Web suite and the e2e suite. Run `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E < /dev/null`. Expected: green, with no baseline changes.
- [ ] **Step 5: Commit** `web: the packet analyser on Connections`.

## Hardware checks for Trevor (not tests)

- Is the analyser's speed 9600? Do its `H2` lines look like `03 3F 90 AC`? A line with anything else on it (a prefix, a time) needs a ruling.
- Throw turnout 1 from a handheld: does the server show turnout 1? NCE accessory numbering sometimes differs by 4 from the packet's.
- Drive a rostered loco from a handheld: Run trains shows its speed, direction and F0.
