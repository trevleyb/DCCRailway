# DCCRailway — Connections & Services (stabilisation) design

Date: 2026-12-07 · Status: draft for approval (builder check done)

## Why

Trevor wrote DCCRailway because he wanted to, and because JMRI is too complex to use day to day. The goal now is a
stable backend service he can run and test from a CLI, against real hardware or a simulator, before any UI work.
"Simpler than JMRI" is the bar: borrow JMRI's good idea (connections + typed managers), leave out its sprawl.

His hardware today: two NCE systems — a **PowerCab via the NCE USB v7 interface** and a **PowerPro via its RS-232
serial port through a serial-to-USB adapter** — plus AIU01 input units with BD20 current detectors wired to their
inputs, NCE Light-It decoders for lighting, and Tortoise switch machines driven through NCE accessory decoders. All of
these are reached *through* the NCE command station. He also wants to add (or move to) a **TCS CS-01 command station**
because it supports RailCom loco feedback.

## Goals

1. **Pluggable controllers.** A controller plugin (NCE, Simulator, later Digitrax/Sprog) is discovered at start-up and
   configured by name. Adapters (serial, USB-serial, network) sit under a controller.
2. **Several connections at once.** Each connection controls a different part of the layout or supplies different
   feedback. Two DCC controllers never drive the same track; the software does not try to arbitrate that.
3. **Typed operations:** trains (speed, direction, functions, e-stop), turnouts, lights, signals, power.
   Signals use **user-defined signal systems** (Trevor's aspects are not standard railroad rules) and pluggable
   signal drivers, because signal hardware differs (one address + aspect number vs. one address per lamp).
   **Blocks:** named track sections made of one or more sensors, with occupancy events.
4. **Feedback as events:** sensor changes (AIU01 / BD20 occupancy), turnout/light/signal state, loco state, connection
   state, command failures.
5. **A Simulator connection** that supports every service so everything can be run and tested without hardware.
6. **A Spectre.Console CLI** to run the service and drive it by hand or from a script.
7. **Tests** that run on a laptop with no hardware attached.

## Non-goals (this round)

- Web UI / Blazor app, web API. The existing `DCCRailway` web host is left as-is (kept compiling if cheap, otherwise
  removed from the solution build — builder's call, note it).
- WiThrottle server rework. It keeps compiling against the old `ICommandStation`; moving it onto the new services is a
  follow-up.
- Real Digitrax / Sprog implementations (they remain stubs).
- A TCS CS-01 plugin. It speaks a different protocol (LCC/OpenLCB) and needs its own research and plugin. This round
  only makes sure the service model can take it: loco state already carries `Source = Reported`, and RailCom
  "loco X detected in section Y" fits a future `IReporterService` with a `LocoDetected` event. Don't build that
  service now; don't design anything that blocks it.
- **Signal rule engine** (next round, own design): automatic aspects from block occupancy, the next signal's aspect
  and turnout positions, with chaining (signal 3 → signal 2 → block 1) and cycle protection. This round must keep
  everything it needs observable: block, signal and turnout state + change events, and masts settable by name.
- Packet-analyser connection, blocks/routes/automation logic, consists, CV programming beyond what exists.

## Anti-goals (failure even if it "works")

- Configuring a layout requires JMRI-style system names or knowledge of internal types.
- One stuck serial port or faulted connection hangs or stops the whole service or the other connections.
- Sensor polling and throttle commands interleave bytes on the same port.
- Tests that need hardware to pass.

## Constraints

- C#, target **net11.0** (Trevor's choice; requires the .NET 11 SDK on the dev machine — currently only 9/10 are
  installed). Retarget every project in the solution.
- NUnit stays the test framework (already in use).
- Keep the NCE byte-level command classes (`DCCRailway.Controller.NCE/Actions/Commands/*`) — they are known to work on
  Trevor's hardware. Fix bugs in them where tests expose them; don't rewrite them.
- The `trevleyb.DCCPacketAnalyser` package is now restored from a repo-local feed (`local-packages/` + `nuget.config`).
- NCE's serial protocol cannot report what a locomotive is doing. Loco "feedback" from NCE is the last commanded state,
  marked as such. Real loco feedback needs other hardware later (RailCom, LocoNet transponding, packet analyser).

## Approaches considered

| | Approach | Trade-off |
|---|---|---|
| **A (chosen)** | Connections + typed services over the existing NCE protocol code | Replaces plumbing (discovery, routing, queuing, events); keeps proven protocol bytes. Moderate churn. |
| B | Patch the current `ICommandStation` model: multiple `ControllerManager`s, locks, bug fixes | Least churn, but callers still pick stations and build commands by reflection; feedback stays ad hoc; grows messier with each connection. |
| C | Rewrite from scratch | Clean, but throws away working NCE protocol code for little gain over A. |

Trevor picked **A**.

## Design

### Shape

```
CLI (Spectre)  ──►  RailwayService  ──►  Connection "nce" (NCE plugin)   ──► CommandQueue ──► Serial adapter ──► NCE CS
   ▲                  │  routes by entity    ├─ Throttle/Turnout/Light/Signal/Power services     ▲
   │                  │  binding             └─ AIU poller (cab 4, cab 5) ───────────────────────┘ (same queue)
   └── events ◄───────┤
                      └──►  Connection "sim" (Simulator plugin) — in-memory, all services
```

### Connections

A **connection** is one configured controller instance: a unique `name` (e.g. `nce`, `sim`), the `plugin` that
implements it, its adapter settings, plugin options, and its pollers.

`IConnection` (new, in `DCCRailway.Controller`):
- `Name`, `Plugin`, `State` (`Disconnected | Connecting | Connected | Faulted`), `StateChanged` event.
- `ConnectAsync(ct)`, `DisconnectAsync(ct)`.
- `bool TryGetService<T>(out T service)` for the capability services below. A connection offers only what its hardware
  supports; asking for an unsupported service gives a clear "connection `x` does not support lights" error.

Capability services (async, all take a `CancellationToken`):

| Service | Operations | Notes for NCE |
|---|---|---|
| `IPowerService` | on, off, state | main/prog track as today |
| `IThrottleService` | set speed (0–126) + direction, set function F0–F28, stop, e-stop one / all known | reuses `NCELocoSetSpeed`, `NCELocoSetFunction`, `NCELocoStop`, function-block tracking |
| `ITurnoutService` | set normal / thrown | Tortoise via accessory decoder → `NCEAccySetState` (0xAD) |
| `ILightService` | on / off | Light-It at an accessory address → 0xAD |
| `ISignalService` | low-level: send aspect number to an address | `NCESignalSetAspect` (used by the aspect-decoder driver; lamp drivers use `ILightService`) |
| `ISensorService` | current state of a sensor; change events | AIU01 polling (below) |

Plugins implement these by composing their existing command classes. The old `ICommandStation` / `CreateCommand<T>`
model stays inside plugins as an implementation detail (and for WiThrottle until it moves).

### NCE plugins and interfaces

- Plugins: `NCEPowerCab` (exists) and `NCEPowerPro` (new; the existing `NCEProCab` is the base to check against —
  the PowerPro's serial protocol is the same command set). Adapters: NCE USB v7 (`NCEUSBSerial`) and plain serial
  (`NCESerial`) at the PowerPro's configured baud (9600 default).
- The plugin reports what the chosen interface allows: over USB v7 the AIU poller only accepts the cab numbers the
  NCE manual permits for USB, and rejects others at config-check time with a clear message; over PowerPro serial any
  cab 1–63 is allowed. No loco programming over USB to a PowerPro (not needed this round anyway).
- Both connections can run at once (e.g. `cab` = PowerCab on USB, `pro` = PowerPro on serial).

### E-stop

- `estop` sends an emergency stop to every loco the service knows about (configured locos plus any address commanded
  this session), on every connection, via the queue-jumping path.
- `estop --power` additionally turns track power off on every connection — this also stops locos run from handheld
  cabs, but switches off anything powered from the track.
- `stopOnDisconnect` at shutdown does the plain `estop` for that connection, never a power cut.

### One command queue per connection

Every byte sent to a connection's adapter goes through a single-consumer queue (`System.Threading.Channels`). Throttle
commands, accessory commands and AIU polls are serialised, so they can never interleave on the port. Each item has a
timeout; a timeout or adapter error fails that item, raises a `CommandFailed` event, and marks the connection
`Faulted` if the adapter is gone. Callers `await` the result.

Priority between throttle commands and polling is the builder's call (simple FIFO is acceptable to start; e-stop must
jump the queue).

### Resilience

- A faulted connection retries connecting with backoff (e.g. 1s, 2s, 5s, max 30s). Its pollers pause while it is not
  `Connected`. Commands sent to it fail fast with a clear message rather than hanging.
- A fault in one connection never affects another.
- On shutdown: stop pollers, optionally e-stop locos on connections configured with `stopOnDisconnect`, then
  disconnect.

### Sensors: AIU01 and BD20

- An AIU poller is configured per AIU01 cab address on a connection (e.g. cab 4, every 250 ms).
- Each poll sends **one** `0x9B cab` request (today's code issues one per pin) and decodes all 14 inputs.
- The poller keeps the previous bits and raises `SensorChanged` **only for inputs that changed**.
- Sensor number follows JMRI's formula, already in the code: `(cab − 1) × 16 + (pin − 1)`. Config may give either the
  number or `cab:pin` (e.g. `4:3`).
- A BD20 wired to an AIU01 input is just a sensor with `kind: occupancy` — no separate driver.

### Blocks

- A block has an `id` and a list of sensor ids. It is **occupied if any of its sensors is occupied**.
- `RailwayService` raises `BlockChanged` (occupied / clear) when a block's derived state changes, alongside the raw
  `SensorChanged` events. A block's sensors may sit on different connections.
- The simulator can drive a block directly (`sim block <id> occupied|clear`), which sets its sensors.

### Signals: systems, masts, drivers

Signal hardware varies, and Trevor's aspects follow his own rules, so signals are three separate ideas:

1. **Signal system** (user-defined, JSON; ships with an `NCE` example): a named list of aspects (e.g. `Stop`,
   `Approach`, `Clear`, anything Trevor wants) and, per aspect, the **appearance** of each head: each lamp
   (`red`, `yellow`, `green`, `lunar`, … — lamp names are free text) is `on`, `off` or `flash`.
2. **Mast**: an `id`, the system it uses, and one or more **heads**. Setting a mast to an aspect name applies that
   aspect's appearance to every head.
3. **Driver** per head — turns an appearance into commands:
   - `aspect-decoder`: one address; the head config maps each aspect name to the decoder's aspect number and sends it
     with `ISignalService` (NCE `0xAD` aspect command). This is how **NCE Light-It** heads work: a single address,
     and the aspect number selects which of red/yellow/green is on, off or flashing.
   - `lamp-outputs`: one output per lamp (`red → nce:401`, `yellow → nce:402`, …) switched with `ILightService`.
     Flash is done by the decoder if it supports it; otherwise the driver toggles the output (period configurable).
   - Drivers are registered by name like controller plugins, so other hardware gets a new driver, not a redesign.
- `SignalChanged` carries the mast id and the aspect **name**. Raw `signal nce:301 aspect 5` stays available for
  testing hardware.
- Validation at config-check: every aspect a mast can show must have a mapping in each of its heads' drivers.

### Layout entities and routing

Entities live in config with a friendly `id`/name, a `connection`, an address, and a type. Example:

```json
{
  "connections": [
    { "name": "nce", "plugin": "NCEPowerPro",
      "adapter": { "type": "NCESerial", "port": "/dev/tty.usbserial-1", "baud": 9600 },
      "pollers": [ { "type": "AIU", "cab": 4, "intervalMs": 250 } ],
      "stopOnDisconnect": true },
    { "name": "sim", "plugin": "Simulator" }
  ],
  "defaultThrottleConnection": "nce",
  "turnouts":  [ { "id": "yard-1", "connection": "nce", "address": 12 } ],
  "lights":    [ { "id": "platform", "connection": "nce", "address": 201 } ],
  "signalSystems": [ { "id": "trevor", "aspects": {
      "Stop":     { "main": { "red": "on" } },
      "Approach": { "main": { "yellow": "on" } },
      "Clear":    { "main": { "green": "on" } } } } ],
  "signals":   [ { "id": "s3", "system": "trevor", "heads": [
      { "name": "main", "driver": "aspect-decoder", "connection": "nce", "address": 301,
        "aspects": { "Stop": 0, "Approach": 1, "Clear": 2 } } ] },
                 { "id": "s4", "system": "trevor", "heads": [
      { "name": "main", "driver": "lamp-outputs", "connection": "nce",
        "lamps": { "red": 401, "yellow": 402, "green": 403 } } ] } ],
  "blocks":    [ { "id": "block-1", "sensors": [ "yard-occ" ] } ],
  "sensors":   [ { "id": "yard-occ", "connection": "nce", "aiu": "4:3", "kind": "occupancy" } ],
  "locos":     [ { "id": "gp9", "address": 3204, "connection": "nce" } ]
}
```

- `RailwayService` resolves an entity id to `(connection, address)` and calls the right service. Raw addressing
  (`turnout nce:12 thrown`) also works for quick tests without an entity.
- Locos roam, so they default to `defaultThrottleConnection` unless they name one.
- Existing entity classes (`Turnout`, `Sensor`, `Signal`, `Accessory`, `Locomotive`) gain a `Connection` property.
- Config format: extend the existing settings JSON with `connections` and `defaultThrottleConnection`. An old file with
  a single `Controller` loads as one connection named `default`. Exact file layout (one file vs. today's per-entity
  files) is the builder's call; keep loading the existing `Sample.*.json` working.

### Events

`RailwayService` publishes one stream of typed events: `SensorChanged`, `TurnoutChanged`, `LightChanged`,
`SignalChanged`, `BlockChanged`, `LocoStateChanged` (speed, direction, functions; `Source = Commanded | Reported`),
`PowerChanged`, `ConnectionStateChanged`, `CommandFailed`. Every event carries the connection name and entity id
(when one is bound). Consumers subscribe via a C# event or an `IAsyncEnumerable` reader (the CLI's `watch` uses the
latter). State is tracked per `(connection, address)` so two connections using the same number never collide.

### Plugin discovery

Keep scanning the app folder for `DCCRailway.Controller.*.dll`, but register plugins by their `[Controller]` attribute
into a registry the service queries by name. Fix the known reflection bugs (e.g. `CommandManager.Create(string)` has
an inverted condition and always throws). Discovery failures for one DLL are logged, not fatal.

### Simulator

A `Simulator` plugin (built in the existing `DCCRailway.Controller.Virtual` project, reusing `DCCSimulator`) that
implements every service in memory:

- Locos: tracks speed/direction/functions; optional momentum so speed ramps; publishes `LocoStateChanged` with
  `Source = Reported` so the feedback path is exercised.
- Turnouts/lights/signals: store state, optional throw delay for turnouts, publish change events. Both signal
  drivers work against the simulator (it accepts aspect numbers and per-lamp outputs).
- Sensors: simulated AIU cabs. Inputs can be set from the CLI (`sim sensor 4:3 on`) or toggled by a simple
  configurable random/periodic driver. Change events go through the same diffing path as the real AIU poller.
- Fault injection: `sim fault <connection>` drops the connection so reconnect behaviour can be seen and tested.

### CLI (`DCCRailway.Cli`, Spectre.Console.Cli)

- `dcc plugins` — list discovered controller plugins and the services each supports.
- `dcc config check <file>` — validate a config, list connections and entities.
- `dcc run <file> [--script <file>]` — start the service, open all connections, then an interactive prompt with a live
  event feed. With `--script`, run commands from a file and exit (used by automated tests).

Prompt commands (first cut):
`status`, `power on|off [conn]`, `loco <id|addr> speed <0-126> [fwd|rev]`, `loco <id> fn <n> on|off`,
`loco <id> stop`, `estop`, `turnout <id> normal|thrown`, `light <id> on|off`, `signal <mast> <aspect-name>`, `signal <conn:addr> aspect <n>`, `blocks`, `sim block <id> occupied|clear`, `sensors`,
`watch`, `sim sensor <cab:pin> on|off`, `quit`.

Logging: Serilog to file always; to console only when asked, so the prompt stays readable.

### Testing

- **Unit:** command queue serialisation and timeouts; AIU bit decoding and change-diffing (from recorded `0x9B` byte
  responses); entity → connection routing; config loading incl. the old single-controller format; plugin registry.
- **NCE protocol:** byte-encoding tests for speed, function, accessory, AIU against a fake adapter that records sent
  bytes and replays canned responses (extend the existing NCE tests).
- **Signals & blocks:** appearance → commands for both drivers (asserting the exact accessory/aspect commands sent);
  config validation of missing aspect mappings; block occupancy derived from several sensors.
- **Simulator:** each service end-to-end through `RailwayService`; reconnect after injected fault; two connections
  running at once with overlapping addresses.
- **CLI:** run `dcc run sample.json --script smoke.txt` against the simulator and assert on output.
- Existing test projects are kept; tests that break because of the refactor are fixed or deleted with a note.

## Decided by Trevor

- Signals: user-defined signal systems (own aspect names and appearances); NCE Light-It = single address + aspect
  number; other hardware = one address per lamp. Blocks are built from sensors. The signal rule engine (chained
  logic from blocks and other signals) is the **next round**.
- Hardware: PowerCab via USB v7, PowerPro via serial-to-USB; TCS CS-01 to come later (RailCom).
- `estop` = e-stop known locos; `estop --power` also cuts track power.
- Approach A. Simpler than JMRI. Multiple connections = different parts of the layout / different feedback, never two
  DCC controllers on one section. Hardware to support first: NCE command station, AIU01, BD20 (via AIU01), Light-It,
  Tortoise (via NCE accessory). CLI with Spectre. Simulator controller. Target net11.0.

## Calls made by Claude (correct any)

- New code: `IConnection` + service interfaces in `DCCRailway.Controller`; `RailwayService` in a new
  `DCCRailway.Service` project; CLI in a new `DCCRailway.Cli` project.
- Simulator lives in the existing `DCCRailway.Controller.Virtual` project.
- Interactive `run` prompt is the main CLI mode (connections are stateful, so one-shot commands that reopen a serial
  port each time would be slow and fragile).
- NCE loco state is reported as `Commanded`, not `Reported`.
- Web host and WiThrottle are left out of scope.
- Lamp-output flashing is done in software when the decoder can't flash itself.
- The Simulator replaces the old `Virtual` plugin: the plugin is registered as `Simulator` with `Virtual` as an alias,
  so existing files that name `"Virtual"` still load. Old Virtual command/test code is folded in or deleted.

## Left to the builder

Queue priority scheme beyond "e-stop first"; exact retry/backoff numbers; config file split; event type naming;
CLI prompt library details (Spectre prompt vs. ReadLine loop); whether the web host stays in the solution build.
