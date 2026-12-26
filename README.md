# DCCRailway

A model railway control system for DCC layouts, written in C#.

It runs as one process, the railway service, that talks to command stations, keeps track of blocks, turnouts and
sensors, and drives signals from rule books. The layout lives in a folder of JSON files and can be edited while the
layout is running. You drive it from the `dcc` command line tool, or run it headless as `dcc-server` and drive it over
HTTP and a WebSocket (or from `dcc connect`).

It is a work in progress. The NCE PowerPro/PowerCab and AIU support is what the author uses; DCC-EX, Digitrax LocoNet,
Lenz XpressNet, ESU ECoS and Märklin Central Station plugins are there but not yet tried on hardware; a built-in simulator lets
you run everything without hardware. `dcc-server` also serves a web app (see [Web app](#web-app)); so far it shows the
layout's status and throws turnouts. There is no phone throttle (WiThrottle) server yet. The old web project was removed
and is kept in git at tag `archive/old-web-project`; what comes next is planned in
[the backend roadmap](docs/superpowers/specs/2026-12-09-backend-roadmap-design.md).

## The launcher

The easiest way to run the railway is the launcher, `dcc-launch`: a small window (DCCRailway.app on a Mac, `dcc-launch.exe` on
Windows) that checks everything, asks for what is missing, starts the server, opens the web app and shows how it is going. It
works the same from the command line. It replaces the old `scripts/server.sh` and `scripts/demo.sh`, which never ran on Windows.

Three scripts start the launcher. In a package they run the launcher that came with it, already built. In the source tree
they are for working on DCCRailway: they build the launcher (quickly when nothing changed) and start it with `--debug`,
debug mode, the only mode that offers **Build** for a server or web app that is missing or older than its source (and the
`build` command). Without `--debug` the product is taken as built.

```
./launch.sh              # Mac or Linux: the window
./launch.sh start        # the same on the command line; Ctrl-C stops it (also: check, build, settings, set)
launch.command           # Mac: double-click it in Finder
launcher.bat             # Windows: double-click it, or launcher.bat start from a command prompt
```

They find the .NET SDK in `DOTNET_ROOT`, `~/.dotnet`, the standard places or the PATH, and say so when it is missing.

The packages (below) put DCCRailway.app (Mac) and `dcc-launch.exe` (Windows) beside the programs, to double-click.

- **The window**, in the web app's colours. The dark top bar has the server's lamp (green running, amber starting or
  stopping, red stopped by itself, grey stopped), the layout and its address, and **Quit**. Under it, **Layout**: a drop-down
  of the layouts in the layouts folder (each folder with a `railway.json`, by name; **Other…** picks one anywhere; **New…**
  makes a new, empty one there from its name, whose command station is then added on the web app's Connections page; not
  while the server runs), then **Start** (blue; red **Stop** while it runs), **Open in browser** and **Check again**. **Status**
  lists the checks, each connection once the server runs (its state and track power), and the addresses a phone or another
  computer can open. **Log** is the server's output, with Copy, Clear and **Open the logs folder**. **Settings** edits the
  launcher's own settings.
- **The menu bar and the tray.** On a Mac the launcher lives in the menu bar, as JetBrains Toolbox does: no Dock icon. On
  Windows it is in the tray. While the server runs, closing the window tucks it away there (Start/Stop, Open in browser, Show
  the launcher, Quit). **Quit**, there, on the top bar or the system's own, stops the server first, then the launcher.
- **The checks.** The server and the web app are there; a layout is chosen and passes `dcc config check`; the port is free (a
  DCCRailway server already on it is said as running; another program on it offers the next free port); and each connection's
  serial port is plugged in, or its network address answers (a practice railway has nothing to check). A red check stops the
  start, with a button for what the launcher can fix; an amber one is worth knowing but the server still starts, since it keeps
  trying a connection that is not there yet. Only in debug mode (`--debug`, in the source tree) does it check the builds are
  no older than their source and offer **Build**.
- **Settings** (kept in `launcher.json`: `~/Library/Application Support/DCCRailway` on a Mac, `%APPDATA%\DCCRailway` on
  Windows, `~/.config/DCCRailway` elsewhere; `DCC_LAUNCHER_SETTINGS` names another file): the **layouts folder** (default: the
  one holding the chosen layout, else `~/railways`; **Use the demo layout** copies `samples/layout-demo` to
  `~/railways/layout-demo` first, since edits save to disk), the **port** (shown filled in: the layout's own, else 8080), the
  **token**, whether to open the browser, whether to start the server when the launcher opens, your JMRI decoder folder, and
  under Advanced the server program and web app folder if not the ones found.
- **The token** is made for you the first time (16 letters and digits; **New token** makes another). **Open in browser** gives
  it to the web app in the address (`#token=…`), which keeps it; a phone asks for it once, or use Connect a phone in the web
  app. Emptied on purpose, there is none and the railway is open to anyone on the network.
- **The token** is handed to the server in its environment (`DCC_TOKEN`), never on its command line.
- **Stopping.** The launcher starts the server with `--stop-on-input-close` and stops it by closing the server's input, which
  stops it as cleanly as Ctrl-C on every system; it is ended only if it has not stopped within 10 seconds. A launcher that
  dies takes the server with it.

```
dcc-launch                              # the window
dcc-launch start [--no-browser] [<layout-folder>]   # check (asking for a layout, a build or a free port), start, open the browser
dcc-launch check                        # the checks, marked ok, note or STOP; exit code 1 when one stops the start
dcc-launch new "Chelsea and Balmain"    # make a new, empty layout in the layouts folder and choose it
dcc-launch --debug build                # build the server and the dcc prompt, publish the web app (source tree)
dcc-launch settings                     # the settings file and what was found
dcc-launch set port 8080                # change a setting: layout, layouts, port, token ("" for none), open-browser,
                                        # start-with-launcher, decoders, server, web-root ("" clears one)
```

On Windows the command line does not ask questions (a window program cannot read a terminal's keys reliably): it says what
to `set` instead.

`dcc` (below) still runs a layout in a terminal and connects to a server: `dotnet run --project src/DCCRailway.Cli -- run
<folder>` and `-- connect http://<server>`, as the old `run-local.sh` and `connect.sh` did.

## Projects

| Project | What it is |
|---|---|
| `DCCRailway.Cli` | The `dcc` tool: loads a layout, starts the service, gives you a prompt. |
| `DCCRailway.Server` | `dcc-server`: the railway service headless, with a REST and WebSocket API. |
| `DCCRailway.Service` | The railway service: config folder and live edits, blocks, turnouts, signals and the rule engine. |
| `DCCRailway.Controller` | The command station layer: connections, adapters and commands. |
| `DCCRailway.Controller.NCE` | NCE command stations and AIU sensors. |
| `DCCRailway.Controller.Virtual` | The simulator connection used for testing without hardware. |
| `DCCRailway.Controller.DccEx` | DCC-EX command stations, over USB or the network. Not yet tried on hardware. |
| `DCCRailway.Controller.Digitrax` | Digitrax LocoNet, through a PR3, PR4 or LocoBuffer, or an LbServer. Not yet tried on hardware. |
| `DCCRailway.Controller.Lenz` | Lenz XpressNet, through an LI-USB, LI101F or LI-USB-Ethernet. Not yet tried on hardware. |
| `DCCRailway.Controller.Esu` | ESU ECoS, over the network. Not yet tried on hardware. |
| `DCCRailway.Controller.Marklin` | Märklin Central Station 2 and 3, over the network. Not yet tried on hardware. |
| `DCCRailway.Common` | Shared types and helpers. |
| `DCCRailway.Api` | The API's wire types (config, snapshots, events, request and reply bodies), with no references, so a browser can load them. |
| `DCCRailway.Client` | The client of a `dcc-server` (REST and the event stream), shared by `dcc connect` and the web app. |
| `DCCRailway.Web` | The web app's pages and state (Blazor), talking to the server only through its API. |
| `DCCRailway.Web.Wasm` | The web app's host: builds it to WebAssembly for the browser. |

Tests are in `DCCRailway.Common.Test`, `DCCRailway.Controller.Test`, `DCCRailway.Service.Test`, `DCCRailway.Server.Test`,
`DCCRailway.Api.Test`, `DCCRailway.Controller.Plugins.Test` (the DCC-EX, LocoNet, XpressNet, ECoS and Central Station
plugins against scripted stations) and `DCCRailway.Web.Test`; `DCCRailway.Web.E2E` holds the end-to-end tests of the web app in a
browser (see [Web app](#web-app)). `scripts/test.sh` runs every test but the end-to-end ones.

## Command line (`dcc`)

`DCCRailway.Cli` builds the `dcc` tool. It loads a config file, starts the railway service and gives you a prompt.
Run these commands from the repository root (the folder with `DCCRailway.sln`); the sample paths below are relative
to it.

```
dotnet run --project src/DCCRailway.Cli -- plugins                    # list available controller plugins
dotnet run --project src/DCCRailway.Cli -- config check <file>        # validate a config file and exit
dotnet run --project src/DCCRailway.Cli -- run <file>                 # start with an interactive prompt
dotnet run --project src/DCCRailway.Cli -- run <file> --script <file> # run commands from a file, then exit
dotnet run --project src/DCCRailway.Cli -- run <file> --log-console   # also log to the console
```

Logs go to your user log folder, one file per day (14 days are kept): `~/Library/Logs/DCCRailway/dcc-20261207.log`
on a Mac, `~/.local/state/dccrailway/logs/dcc-20261207.log` on Linux (or under `$XDG_STATE_HOME`). Set `DCC_LOG_DIR`
to put them somewhere else. `run` prints the full path when it starts. Add `--log-console` to see the log on the
console too.

`dcc` stops cleanly (disconnecting every connection) on Ctrl+C, `SIGTERM` or `SIGHUP`; a second one ends it at once.

### Try it with the simulator

```
dotnet run --project src/DCCRailway.Cli -- run samples/simulator.json
dotnet run --project src/DCCRailway.Cli -- run samples/simulator.json --script samples/smoke.txt
```

At the prompt, type `help`. Commands include `status`, `power on|off`, `loco <id|addr> speed|fn|stop` (`fn` takes a number or a roster label), `estop`,
`turnout <id|conn:addr> normal|thrown`, `light <id|conn:addr> on|off`, `signal <mast> <aspect>`, `blocks`, `sensors`,
`roster [id]`, `routes`, `route <id> [set]`, `watch`, and the simulator-only `sim block|sensor|fault`. While the prompt is open, connection changes, failed
commands, block changes and signal changes print as they happen; `watch` shows every event (sensors, locos, …) until
you press Enter.

Simulator options (in a connection's `options`): `throwDelayMs`, `momentumMsPerStep`, `randomSensors` (for example
`"1:1"`).

### Run against NCE

Each connection names a plugin (`NCEPowerCab` or `NCEPowerPro`) and its `settings`. Run `plugins` to see which plugins
are installed and the services each supports.

The snippets below are single connections. A config file wraps them in a `connections` list, for example
`{ "connections": [ { "name": "nce", … } ] }`, with the layout (turnouts, sensors, …) alongside.

PowerCab on USB (v7):

```json
{ "name": "nce", "plugin": "NCEPowerCab",
  "settings": { "adapter": "NCEUSBSerial", "port": "/dev/tty.usbmodem1101",
                "aiu": [ { "cab": 4, "intervalMs": 250 } ], "aiuAllowedCabs": [4] },
  "stopOnDisconnect": true }
```

PowerPro through a serial-USB adapter:

```json
{ "name": "nce", "plugin": "NCEPowerPro",
  "settings": { "adapter": "NCESerial", "port": "/dev/tty.usbserial-1", "baud": 9600,
                "aiu": [ { "cab": 4, "intervalMs": 250 } ] },
  "stopOnDisconnect": true }
```

NCE settings: `adapter` (`NCEUSBSerial`, the default, or `NCESerial`), `port`, `baud` (9600), `timeoutMs` (the answer
time, 2000), `aiu` (the AIUs to read: `cab`, `intervalMs`, 250 by default) and `aiuAllowedCabs` (the cab numbers a USB
interface allows AIUs on). Files written before plugins had settings still load: `adapter`, `pollers` and the
`aiuAllowedCabs` option (`"8,9"` or `"4-10"`) are read into the settings, and saving from the web app writes `settings`.
Use `config check <file>` before connecting: it shows each connection's settings in words, reports what the plugin finds
wrong with them, and warns about AIUs over USB with no allowed cabs.

### Command station plugins

Each kind of command station is a plugin of three parts, built in (a new kind needs a new build):

- **its connection** (`DCCRailway.Controller.NCE`, `DCCRailway.Controller.Virtual`): the commands, the common services
  (power, throttle, turnouts, sensors, programming), and any endpoints only it has;
- **its settings** (`DCCRailway.Controller.NCE.Api`, `….Virtual.Api`): what a connection's `settings` holds, how it is
  checked and how an old-style connection is read;
- **its screen** (`DCCRailway.Controller.NCE.Web`, `….Virtual.Web`): the fields on the web app's connection page, and a
  devices panel. A plugin without a screen gets the generic fields (adapter, pollers and options).

A simulator's settings: `throwDelayMs` (how long a turnout takes), `momentumMsPerStep`, `programmingDelayMs` (how long a CV
takes to answer) and `randomSensors` (sensors that change by themselves, as `"1:1-1:4"`), for example
`{ "name": "sim", "plugin": "Simulator", "settings": { "throwDelayMs": 400, "programmingDelayMs": 30 } }`. The old
options of the same names still load.

The other command stations share one kind of settings: `link` (`serial` or `network`; the ECoS and Central Station are
network only), `port` and `baud` for a serial or USB link, `host` and `networkPort` for a network one, and `timeoutMs` (how
long it has to answer). For example:

```json
{ "name": "ex",  "plugin": "DCCEX",           "settings": { "port": "/dev/cu.usbmodem14101" } }
{ "name": "ln",  "plugin": "DigitraxLocoNet", "settings": { "link": "network", "host": "jmri.local" } }
{ "name": "xn",  "plugin": "LenzXpressNet",   "settings": { "port": "/dev/cu.usbserial-1", "interface": "LI101F", "baud": 19200 } }
{ "name": "ecos","plugin": "EsuECoS",         "settings": { "host": "192.168.1.70" } }
{ "name": "cs",  "plugin": "MarklinCS",       "settings": { "host": "192.168.1.80", "accessories": "MM" } }
```

| Plugin | Link (default) | Locos | Turnouts and lights | Signals | Sensors | Programming |
|---|---|---|---|---|---|---|
| `DCCEX` | USB 115200, or network 2560 | 128 steps, F0–F68 | accessories 1–2044 | aspects | `<Q>` sensors | track and main |
| `DigitraxLocoNet` | PR3/PR4/LocoBuffer 57600, or LbServer 1234 | slots, 128 steps, F0–F28 | switches 1–2048 | aspects (DCC packets) | input reports | – |
| `LenzXpressNet` | LI-USB 57600 / LI101F 19200, or LI-USB-Ethernet 5550 | 128 steps, F0–F28 | accessories 1–1024 | – | feedback modules | – |
| `EsuECoS` | network 15471 | loco list, F0–F31 | DCC accessories 1–2048 | – | S88 modules | – |
| `MarklinCS` | network 15731 | DCC, F0–F31 | DCC 1–2048 or MM 1–320 | – | S88 contacts | – |

None of these five has been tried on a real command station yet; each is tested against a scripted one built from its
published protocol.

A plugin's own endpoints are under `/api/connections/{id}/<route>/…` for a saved connection and `/api/plugins/<route>/…` for
settings not saved yet (the Add page); NCE's route is `nce`, the simulator's `simulator`. They are on the main port only.

### Finding devices on an NCE cab bus

A connection's page has "Find devices on the cab bus": the cabs that have answered (and the loco each is running), the
computer interfaces (the one this server talks through says "this computer") and the AIUs (and which inputs are on). It is
read only, from the command station's memory of each cab (`0x8800 + cab × 0x100`), one read at a time between the other
commands, so throttles keep going during a scan. Over USB it needs a PowerCab, SB5 or Twin on firmware 1.65 or later: a
PowerCab or SB3 on 1.28 says so instead. On the Add page the form's settings are used for one scan, and never on a port a
running connection holds. The simulator answers with a pretend cab bus (two cabs, itself and an AIU).

### Hearing the rails: the packet analyser

A packet analyser on a serial port hears every DCC packet the command station sends, whichever cab sent it, so a loco
driven or a turnout thrown from a handheld shows on the web app. Add a connection with the `NCEPacketAnalyser` plugin
(alias `PacketAnalyser`); its screen sets the port, the speed (9600 baud unless changed) and the connection it listens to:

```json
{ "id": "analyser", "plugin": "NCEPacketAnalyser",
  "settings": { "port": "/dev/tty.usbserial-2", "baud": 9600, "listensTo": "nce" } }
```

It only listens: nothing can be put on it, and it can't listen to itself or to another analyser (`dcc config check` says
so). What it hears is published as the state of the connection it listens to, with cause `hardware`: an accessory
packet is that connection's turnout, or its light when a light has that address (thrown is on); a loco packet is that
loco's speed, direction and functions. Only changes are published, so the command station's endless repeats and the
server's own commands heard back send nothing new. It decodes with Trevor Leybourne's DCCPacketAnalyser library (MIT),
kept in `local-packages/`. If the analyser is unplugged its own connection faults; the one it hears is not affected.

A loco address below 128 is sent as a short address; add `"long": true` to a configured loco to use the long
(4-digit) form, for example `{ "id": "switcher", "address": 42, "long": true }`.

### Config format

The single-file form: one JSON file holds `connections`, `defaultThrottleConnection`, and the layout: `turnouts`, `lights`, `signalSystems`,
`signals`, `blocks`, `sensors`, `locos` and `routes`. The format and its rules are described in
[the design spec](docs/superpowers/specs/2026-12-07-connections-and-services-design.md); a full example is
`samples/simulator.json`.

Signal heads use a driver: `aspect-decoder` (sends an aspect number to a decoder) or `lamp-outputs` (switches one
output per lamp). Lights accept `invert` to swap on/off polarity.

The legacy per-entity `Sample.*.json` files are **not** loaded by the new loader. A legacy `*.Settings.json` that has a
`Controller` block and no `connections` loads as one connection named `default` (its adapter type, port and baud
are carried over).

### Config folder and live editing

A config can also be a **folder** instead of one file. `dcc run <folder>` and `dcc config check <folder>` take either.
A folder is edited while the service runs; a single file is read-only for edits (see below).

```
my-layout/
  railway.json          { "version": 1, "name": "...", "defaultThrottleConnection": "...", "routeStepMs": 250 }
  connections.json      { "version": 1, "items": [ ... ] }
  locos.json  turnouts.json  routes.json  lights.json  sensors.json  blocks.json  signal-systems.json  signals.json
  stock.json  trains.json
  throttles.json        the throttle looks (below)
  styles.json           the layout's own styles for the web app (below)
  lines.json            the lines track is drawn in (below)
  rules/*.rules         one rule book per file; every file in rules/ is loaded
  panels/*.json         one panel per file (below)
```

Every list file has the shape `{ "version": 1, "items": [ ... ] }`. A missing file is an empty list. Connections use
`id` (`name` is read as an alias). A full example is `samples/layout-demo`.

- **Notes.** Every item of every list can have a `"note"`: text for people, which never affects the railway. Notes
  are kept by every edit, `config save`, `restart` and `config split`. Changing only a note reopens no connection and
  sends nothing. `update` replaces the whole item, so an `update` without `"note"` removes the note.
- **Names and areas.** A turnout, light, sensor, block or signal (mast) can have a `"name"` (display text) and an
  `"area"` (the part of the layout it belongs to, such as `"Yard"`); a route can have an `"area"`, a `"group"` (a heading to
  list it under), and `"from"` and `"to"` (text for people), besides the `"name"` it already has. The web app's Status
  board groups the layout by area, and shows each item's id with its name. All are optional and left out of the file
  when absent; one that is given must not be blank (`turnout '132': area must not be blank; leave it out instead`). They
  never affect the railway: setting or clearing one reopens no connection and sends nothing. From `samples/layout-demo`:

  ```json
  { "id": "t2", "connection": "sim", "address": 2, "startup": "normal", "name": "Yard entry", "area": "Yard" }
  { "id": "A-to-C", "name": "A to C", "area": "Yard", "from": "A", "to": "C",
    "turnouts": [ { "turnout": "t1", "position": "thrown" }, { "turnout": "t2", "position": "normal" } ] }
  ```
- **Panels, lines and display.** A panel is a grid (`cols` and `rows`, 1 to 200 each) of pieces, kept in its own file
  `panels/<id>.json`: the id lower-cased, with each run of other characters made one `-` (`Chelsea Yard` is
  `panels/chelsea-yard.json`). The file holds `version`, `id`, `cols`, `rows` and `pieces`, and optionally `name`, `order` and
  `note`. Each piece has a `type`, a `col` and a `row` (from 0 at the top left), and optionally `width`, `height`, `rotation`
  (0 to 315 in steps of 45), `layer` and `opacity`. The types are `straight`, `corner`, `turnout-left` and `turnout-right`
  (track: a `line`, a `block` it paints, `hidden`, colours, and for a turnout its `turnout`), `turnout-button`, `button` (a
  `name`, and the `turnouts` and other `buttons` it sets when it goes on and off), `label`, `text`, `rectangle`, `circle`,
  `line`, `signal`, `route` and `link` (to another `panel`). What a piece names must exist, and renaming it rewrites the
  piece; removing it is refused while a panel shows it. Removing or renaming a panel deletes or moves its file. A panel file
  must be named after its id, and a key a piece does not have (`colour` for `color`, say) is refused, both naming the file.

  `lines.json` lists the lines track belongs to, each an `id`, a `color` (`#RRGGBB` or `#RRGGBBAA`) and a `width`. A layout
  that lists none draws with `main-1`, `main-2` and `yard`. `railway.json` can hold `display`, how the plan shows state
  (`occupiedColor`, `occupiedStyle`, `unsetLeg`, `showLabels`; `routeColor` and `routeStyle` are still read but no longer
  drawn); a field left out takes its default.
  A turnout, block or signal can set `showLabel`, and a block can give its `length`.

  ```json
  { "version": 1, "id": "Chelsea Yard", "cols": 30, "rows": 19, "order": 2,
    "pieces": [ { "type": "turnout-left", "col": 22, "row": 5, "rotation": 180, "line": "main", "turnout": "NT112" },
                { "type": "turnout-button", "col": 25, "row": 13, "turnout": "NT110", "litWhen": "normal" } ] }
  ```
- **Header comments.** `//` and `/* */` comments (and blank lines) before the opening `{` of a list file or
  `railway.json` are that file's header. The header is kept exactly as written, and put back every time the file is
  written. A file that began with a UTF-8 byte order mark keeps it. The rest of the file is written by the server: it
  is UTF-8 with LF line endings, so a file written with CRLF comes back with a CRLF header and an LF body. Comments
  anywhere else in the file are lost when the file is saved, so use a `note` for anything you want to keep beside an
  item. A single-file config's header goes to `railway.json` when it is split.

**Single file to folder.** `dotnet run --project src/DCCRailway.Cli -- config split <file> <folder>` writes a single-file
config out as a folder (the folder must be missing or empty) and copies its rule books into `rules/`, as `<name>.rules`. A single-file
config can run and `restart`, but every edit and `config save` is refused with
``this config is a single file; run `dcc config split <file> <folder>` to edit it live``.

**Live commands** (at the `dcc>` prompt of a folder config). Kinds are `connection`, `loco`, `turnout`, `route`, `light`,
`sensor`, `block`, `signal-system`, `signal`, `line` and `panel`; `<json>` is the rest of the line.

| Command | Does | Prints |
|---|---|---|
| `add <kind> <json>` | add an item | `ok` |
| `update <kind> <id> <json>` | replace an item (the id can't change) | `ok` |
| `remove <kind> <id>` | remove an item | `ok` |
| `rename <kind> <old> <new>` | rename an item and rewrite every reference to it (a block in a mast's rule bindings, a sensor in a block, a connection on its entities) | `ok` |
| `rules set <book> <file>` | set a rule book from a file | `ok` |
| `rules remove <book>` | remove a rule book | `ok` |
| `restart` | reload everything from disk and start a new service | `service restarted` |
| `reset turnouts [connection]` | set each turnout that has a `startup` position to it | `turnout <id> <state>` for each, then `ok` |
| `config save` | write the running config to the folder | `ok` |

A refused command prints one `error: ...` line for each diagnostic and changes nothing. Warnings print after `ok`.
While the prompt is open, a change prints `config changed: turnouts, blocks (B → B1)`.

Every edit goes through the same check as `config check` (including the rule check). An error refuses the edit with
no change to the running layout or the files. A good edit is applied to the running service and then saved. Edits
submitted at once are applied one after the other.

- **Edits never move hardware.** Only start, `restart` and `reset turnouts` set turnouts to their `startup` position.
  A turnout you add or re-address, or whose feedback sensor you move to another input, is **unknown** until it is set
  or its feedback sensor has settled, and the masts that read it show stop (one that takes the place of a turnout on
  the same points, with the same feedback input and invert, goes on from that one). A command to a turnout with
  feedback is unconfirmed until its position is established: the sensor holds the commanded position for the settle
  time, or the 10 s travel time ends with the sensor agreeing. An edit leaves a turnout with feedback where it would
  be without the edit: a travel time still running carries on and ends when it would have, a running settle ends no
  sooner than it would have (it holds for the longer of the old and the new `feedbackSettleMs`, from when it began),
  and what the edit reads of an input already known doesn't count for turnouts (it does for blocks) until the input
  reports it itself or is read again after reconnecting. If the edit changes which input or connection reports an
  unconfirmed turnout (gives it feedback within 10 s of a command, moves its feedback to another input, changes
  `feedbackInvert`, moves it to other points, or reopens the connection), the value the sensor had before the command
  no longer counts: the turnout stays unknown until that input changes after the command and settles, or you command
  it again. An edit while the connection is down changes nothing unless it does one of these. The wait belongs to the
  points (connection and address). It survives renames and any number of edits, and removing the turnout and adding it
  again at the same address; a turnout added at that address waits too. The `feedback mismatch` at the end of the
  travel time is still reported, also for a command sent before an edit gave the points feedback (or added a turnout
  there), unless the feedback sensor's connection is lost after the points have feedback, or no turnout with feedback
  is on the points when the travel time ends. After an edit that reopens the connection, or while it is down, it may
  say the sensor reports unknown. The first report of an input nothing has read yet counts when it agrees with the
  command. On a connection that has been lost since the service started, or reopened by an edit, a first report counts
  only if it differs from the value the input had before; if that was never known, the turnout stays unknown until the
  input changes again.
- **New sensors are read once.** When an edit adds a sensor, or moves one to another input, on a connected connection,
  the last value the connection has for it is read. Nothing is sent to the hardware. Its block is then known at once
  (in the simulator, an input that was never set is clear). If the connection has no value yet, for example an AIU cab
  that isn't polled, the block is unknown until the sensor reports. Unknown reads as occupied, so masts show stop.
- **Signals keep running.** They follow the layout, and `signal` works, while an edit opens a new or changed connection.
- **A rename changes no aspect.** Masts keep their aspect, nothing is sent, and a held mast stays held.
- **Only the files an edit changes are written.** A rule book you edit by hand takes effect at `restart`; until then
  the running book stays in use, and `config save` writes the running book over your changes.
- **An edit doesn't overwrite a file you changed by hand.** If a file the edit would write or delete was changed,
  created or deleted since it was loaded, the edit is refused (see below). Changes to other files don't block it.
  There are two exceptions. A hand edit made while an edit is being applied is overwritten by that edit's save. And if
  a save is interrupted after its commit point, a hand edit to one of its files is replaced when the save is finished
  (by the next edit, `config save` or `restart`). A warning is logged when that happens, but only if the same process
  finishes the save: when the next start finishes it on load, nothing is logged.

**`restart`** reloads the folder and starts a new service. Holds (`signal <mast> <aspect>`) are dropped and the
start-up set runs again. If the folder fails the check (a hand edit, say), the restart is refused with the
diagnostics and the running layout is untouched.

**Refusals and how to recover.**

- **Changed on disk**: an edit to a file you changed by hand is refused with ``turnouts.json changed on disk since it
  was loaded; `restart` to load it, or `config save` to overwrite it with the running config``, one line for each such
  file. Either way out covers the whole folder: `restart` loads every file, and `config save` overwrites every file
  (and deletes any other `rules/*.rules` file).
- **DiskDiverged**: after a refused `restart`, edits are refused with ``the files on disk fail the check; fix them
  and restart, or `config save` to write the running config``. Fix the files and `restart`, or `config save` to
  overwrite the files with the running config (this also deletes any other `rules/*.rules` file).
- **RestartRequired**: if applying an edit to the running service fails part way, edits and `config save` are
  refused with ``the running layout may not match the config after a failed apply; run `restart` to recover``. Run
  `restart`. A `restart` that fails part way is refused the same way; run it again.

**Crash safety.** A save is all-or-nothing across files: the new files are written to temp files, then a `.commit`
manifest is written (the commit point), then the files are renamed into place, then the manifest is deleted. If the
process dies at any step, the next load finishes a committed save or throws away an uncommitted one, so the config
is exactly the old version or exactly the new one, never a mix. If the files cannot be written, the edit is rolled
back in the running service. If the manifest was written but the renames could not finish, the edit stays applied,
with a warning, and the next load completes it.

### Loco roster

A loco in `locos.json` (or `locos`) can say more about itself. Every field is optional, and a file without them loads
and saves exactly as before.

```json
{ "id": "gp9", "address": 3204, "connection": "sim",
  "name": "GP9", "road": "CN", "number": "4204", "image": "img/gp9.png",
  "tags": ["diesel", "sound"], "owner": "Trevor", "era": "1960s", "status": "In service",
  "functions": [ { "number": 0, "label": "Headlight" }, { "number": 1, "label": "Bell" },
                 { "number": 2, "label": "Horn", "momentary": true } ] }
```

- `name`, `road` and `number` (the road number, as text) are for people; nothing in the railway reads them.
- `functions` lists the loco's functions: a `number` from 0 to 28, a `label`, `momentary` (default false), and `icon`,
  all kept for a throttle to read. `icon` is one of `light horn bell sound mute coupler brake smoke fan dim shunt door
  generic`; `config check` refuses any other. `config check` refuses a number outside 0-28, a number or label listed twice (case
  does not matter) and a label that is empty or only digits.
- `image` is a path relative to the config folder. `config check` warns when the file is missing; nothing else reads it.
  `PUT /api/locos/<id>/image` sets it from a picture (below).
- `tags`, `owner`, `era` and `status` are for filtering the roster in the web app; nothing in the railway reads them.
  `config check` refuses a blank tag and a tag listed twice (case does not matter).
- `roster` lists every configured loco: id, address, name, road and number, connection. `roster <id>` shows one loco
  and its functions.
- `loco <id> fn <0-28|label> on|off` sets a function by number, or by its roster label (case does not matter):
  `loco gp9 fn bell on`. A label needs a configured loco that has it; a loco given by raw address has no labels.

### Rolling stock and trains

`stock.json` (or `stock`) lists the cars, coaches and cabooses; `trains.json` (or `trains`) the trains made of them. A
layout without them loads as before.

```json
{ "id": "bx-40123", "name": "Boxcar", "type": "boxcar", "road": "CN", "number": "40123", "length": 120,
  "tags": [ "40ft" ], "image": "images/stock/bx-40123-1a2b3c4d.png" }
{ "id": "local", "name": "Local", "locos": [ "gp9" ], "stock": [ "bx-40123", "hp-112", "tk-9011", "cab-79" ] }
```

- Everything on a piece of stock but its `id` is optional: `type` is free text ("boxcar", "hopper"), `length` is in
  millimetres (more than 0), and `tags` follow the loco rules. A missing `image` file is a warning.
- A train lists its `locos`, the lead loco first (more than one is a consist), and its `stock` in order from the locos
  back. `config check` refuses an unknown loco or car, one listed twice, and one in two trains; a train with no loco is a
  warning. Renaming a loco or car renames it in its train; removing one a train lists is refused until the train lets it go.
- The CLI shell names the kinds `stock` and `train`: `add stock {"id":"bx-1","type":"boxcar"}`.

### Throttle looks

`throttles.json` (or `throttles`) lists the looks a throttle can take, beside the two built in, `simple` and `diesel`.
Every field but `id`, `name` and `cab` is optional.

```json
{ "version": 1, "items": [
  { "id": "club-diesel", "name": "Club diesel", "cab": "diesel", "notches": 8, "brakeRate": 20,
    "controls": ["speed", "direction", "stop", "functions", "brake", "horn", "bell"], "note": "for visitors" } ] }
```

- `cab` is `simple` or `diesel`. An `id` may not be `simple` or `diesel`, and may not be listed twice.
- `notches` (1 to 32, default 8) and `brakeRate` (1 to 126, default 20) are for a diesel cab only.
- `controls` picks from `speed direction stop functions brake horn bell` and must include `stop`; `brake`, `horn` and `bell`
  are for a diesel cab only. Without it a cab shows all its own.
- `config check` names the look in each refusal: `look 'club-diesel': …`.

### Styles

`styles.json` (or `styles`) lists the layout's own styles for the web app, beside the four built in: `orange` (Signal
orange), `cobalt` (Cobalt, the default), `heritage` and `transit`. Each device picks its own style on Settings ›
Appearance (on the throttle app, under the throttle); the pick is kept in that browser. Only `id`, `name`, `accent` and
`background` are needed. Someone whose device asks for less motion gets none: no glows that pulse, no slides.
Settings › Appearance also has **Play sounds on this device** (on until turned off, kept in that browser): a click when a
turnout moves, a switch when a light goes on or off, a beep when track power changes, and a warning sound when the app shows
an error. A browser plays nothing until the page has been touched.
Each style has a dark mode setting, `mode`: `light` (the default, when it is left out), `dark`, or `device` to follow the
device's own light or dark setting. The four built-in styles follow the device. A metro map (`"map": "metro"`) draws
the layout's `main-1` line in `trackWest`, `main-2` in `trackEast`, and every other line in a soft grey; a piece's own
`color` still wins. The dark colours are worked out from the
same accent and background, so text stays readable; red still means stop and amber still means occupied.

```json
{ "version": 1, "items": [
  { "id": "club", "name": "Club", "accent": "#7A3EC8", "background": "#F4F1FA", "map": "metro",
    "trackWest": "#C2255C", "trackEast": "#7A3EC8", "radius": 8, "glow": false, "shadows": true, "capitalHeadings": false } ] }
```

- Colours are `#RRGGBB`. The web app works every other colour out from `accent` and `background`, so text stays readable;
  it is never black.
- `map` is `lines` (default) or `metro`; `trackWest` (default `#C2255C`) and `trackEast` (default: the accent) are for a
  metro map only.
- `radius` is 0 to 20 (default 12). `glow` and `shadows` default to on, `capitalHeadings` to off.
- An `id` may not be a built-in one, and may not be listed twice. An accent that text can't be read on (a contrast under
  4.5 to 1) is a warning, not a refusal: `style 'club': text on the accent is hard to read (4.1 to 1; 4.5 is needed)`.
  A background the page's text can't be read on is a warning the same way: `text on the background is hard to read`.
- A device whose style is removed shows Cobalt.

### Routes

A route is a named set of turnout positions. `routes.json` has the usual shape, with one item for each route:

```json
{ "id": "A-to-C", "name": "A to C",
  "turnouts": [ { "turnout": "t1", "position": "thrown" }, { "turnout": "t2", "position": "normal" } ],
  "stepMs": 400 }
```

- `turnouts` lists each turnout and the `position` it should be in, `normal` or `thrown`. A turnout can be listed only
  once in a route.
- `stepMs` is optional: the wait between one turnout command and the next. Without it the route uses `routeStepMs` in
  `railway.json` (250 ms when missing; it is left out of the file when it is 250). Both must be 0 or more, and 0 sends
  the commands one straight after another.
- A route's `id` shares the namespace of every other item (a block, a mast and a route can't have the same id), and a
  route keeps its `note` like any other item.
- `area`, `group`, `from` and `to` are optional text for people (see Names and areas above); they never change what the
  route does.
- Routes set turnouts and nothing else. The signals follow through their rules, as for any turnout throw. There is no
  occupancy lock: a route is never refused because a block is occupied.

**State.** A route is `setting` while it is sending its commands, otherwise `active` when every turnout in it is in the
position the route wants, and `inactive` when not. A turnout whose position is unknown never matches, so a route is not
active until each of its turnouts has a known position (see Turnouts under Signal rules). Moving one of its turnouts by hand
makes the route `inactive`. A change of state prints as `route A-to-C setting`, then `route A-to-C active`.

| Command | Does |
|---|---|
| `routes` | every route: id, name and state |
| `route <id>` | each turnout of the route: the position it wants, and where it is now (`normal`, `thrown` or `unknown`) |
| `route <id> set` | send the route's commands in order, one `stepMs` apart; prints `route <id> set` after the last is sent |

- Setting a route that is being set starts it again from its first turnout.
- If a turnout can't be set (its connection is down, say), the failure prints like any failed command and the rest of
  the route carries on.
- Renaming a turnout rewrites every route that lists it, and a route being set follows the rename. Removing a turnout
  that a route lists is refused: change or remove the route first.
- An edit never moves hardware. A route that is being set when an edit lands finishes with the turnouts it started
  with; a route removed by the edit sends nothing more.
- Limits: `StopAsync` and edits wait for the turnout command being sent to finish. A cancel that arrives after every
  command was sent still reports cancelled.

The sample has two routes over `t1` and `t2`, and two locos with roster entries:

```
dotnet run --project src/DCCRailway.Cli -- run samples/layout-demo
dcc> roster gp9
dcc> loco gp9 fn bell on
dcc> routes
dcc> route A-to-C set
```

### Turntables

A turntable is a bridge that lines up with one of its bays. `turntables.json` has the usual shape, one item per turntable:

```json
{ "id": "tt", "name": "Roundhouse turntable", "connection": "sim", "area": "Yard",
  "bays": [
    { "number": 1, "name": "Lead", "angle": 0, "address": 301, "state": "closed" },
    { "number": 2, "name": "Stall 1", "angle": 45, "address": 301, "state": "thrown" },
    { "number": 5, "name": "To the main", "angle": 180, "route": "A-to-C" } ] }
```

- Each bay turns the bridge by sending one command: an accessory `address` (1 to 2044) on the turntable's `connection`,
  set `closed` or `thrown` (as a turntable decoder or an indexer takes its positions), or a `route`. Never both.
- `angle` is where the bay is drawn, in degrees: 0 at the top, clockwise, 0 to 359. Two bays can't share an angle.
- Where the bridge is follows what is seen, not what was asked: the bay whose accessory command the connection reports,
  or whose route turns set. Two bays that send the same command are told apart only when the server sent it (it knows
  which bay it asked for); heard from elsewhere, the lower bay number is taken. When two route bays are set together (one
  route within the other), the one with more turnouts is taken, unless the server turned it to the other. The position is
  not known at start and again once the connection is lost. An edit keeps it, also through a rename of the turntable, but
  not when the edit gives the turntable another connection or reopens its connection.
- The checker refuses an unknown connection, one that cannot set accessories, bay numbers below 1 or listed twice, an
  angle outside 0 to 359 or shared, a bay with both an address and a route (or neither), an address outside 1 to 2044,
  an address with no connection, and an unknown route. It warns when a turntable has no bays, a bay uses a turnout's
  address, or two bays send the same command. Renaming a route or the connection rewrites the bays; removing a route a
  bay uses is refused.
- `POST /api/turntables/{id}/turn` with `{ "bay": 3 }` turns it; the `TurntableChanged` event (`turntableId`, `bay`,
  null when not known) says where it is, and the snapshot's `turntables` carries it. On the throttle port too.

### Signal rules

Signals can set themselves from block occupancy, turnout positions and the signals ahead. The rules live in rule
books: text files (`*.rules`) listed in the config's `ruleBooks` (paths relative to the config file). The full design
is in [the rule engine spec](docs/superpowers/specs/2026-12-08-signal-rule-engine-design.md).

Try it with the simulator (a five-block layout on the UCOR book):

```
dotnet run --project src/DCCRailway.Cli -- config check samples/ucor-sample.json
dotnet run --project src/DCCRailway.Cli -- run samples/ucor-sample.json
```

**Books.** A book has a name, an optional `source` note, a `stop` aspect (the safe default), its `aspects` (what each
head shows) and its patterns. `samples/rules/ucor-1970s.rules` is a researched book for a 1970s
Canadian (CN/CP) layout: two-head masts (`top`, `bottom`), and the patterns `block-signal`, `turnout-signal-medium`,
`turnout-signal-slow` and `turnout-signal-limited`. Its comments give the UCOR rule number of each aspect and mark
anything not confirmed by two sources `# unverified`: check it before you rely on it.

```
book "my-layout"
extends "ucor-1970s"              # inherit its stop, aspects and patterns
aspects
  Clear to Stop = top flashing yellow, bottom red   # replaces the inherited one
pattern block-signal(next, nextSignal)              # same name and slots: replaces it
  when next is occupied            -> Stop
  when nextSignal is Stop          -> Clear to Stop
  otherwise                        -> Clear
```

- Rules are tried in order and the first match wins. `when <condition>` with no arrow opens an indented group. If
  nothing matches, the signal shows the book's `stop` aspect.
- Conditions: `<block> is clear|occupied|unknown`, `<turnout> is normal|thrown|unknown`,
  `<signal> is <aspect> [or <aspect>…]`, joined with `and`, `or`, `not` and parentheses. `is occupied` also matches
  unknown. A turnout pattern should test `is unknown` first (`config check` warns if it doesn't).
- Slot kinds are inferred from the rules. When a slot is ambiguous, declare it in the header:
  `pattern p(next: block, nextSignal: signal)`. For example, in a book with an aspect named `Clear`, a slot tested only
  for `clear` could be a block or a signal; so could one tested only for `unknown`. `config check` says when.
- In a condition, quote an aspect name that contains the word `and`, `or`, `not` or `is`, or a `:` (or other
  punctuation the rules use: `( ) , = + | #`): `when nextSignal is "Stop and Proceed" -> Restricting`.
- The same pattern can be written as a `table`, one row per rule (`-` any value, `a/b` either, `!x` anything but x):

  ```
  table block-signal(next, nextSignal)
    next     | nextSignal | aspect
    occupied | -          | Stop
    -        | Stop       | Clear to Stop
    -        | -          | Clear
  ```

- `extends` layers your book on another: an aspect or pattern with the same name replaces the inherited one (a
  pattern must keep its slot names), new names are added. Don't edit the shipped book; extend it.
- Patterns can't share rules. In the UCOR book each `turnout-signal-*` pattern repeats `block-signal`'s rules for its
  straight route, so if you replace `block-signal`, replace those too.

**Bindings.** A mast whose `system` names a book can have `rules`: the pattern, and a block, turnout or signal id for
every slot.

```json
{ "id": "A-end", "system": "ucor-1970s",
  "heads": [ { "name": "top", … }, { "name": "bottom", … } ],
  "rules": { "pattern": "turnout-signal-medium",
             "next": "B", "turnout": "t1", "diverging": "C", "nextSignal": "B-end", "divSignal": "C-end" } }
```

**How it behaves.**

- A signal that isn't lit yet (never sent, a send failed, or its connection is down) reads as `stop` to the signals
  behind it. So a change toward stop settles at once, but clearing ripples back one signal at a time, as each one ahead
  is lit.
- When a connection recovers, the signals on it that have an aspect to show are sent again: those driven by rules,
  and those set by hand (with their held aspect). A signal nothing has set yet is not sent. (This needs at least one
  mast with rules in the config; without any, nothing is resent.)
- Setting a signal by hand (`signal <mast> <aspect>`) holds it: the rules leave it alone until
  `signal <mast> release`. Holds are not saved across restarts. The signals behind a held signal read its held aspect
  once it is lit.
- The service refuses to start, and lists every problem, on any rule error `config check` reports (it runs the same
  check): for example a rule book with errors, a mast whose system isn't a rule book or whose pattern isn't in its book,
  a slot not bound or bound to the wrong kind of entity, a rule testing a signal for an aspect that signal's book
  doesn't have, or signals reading each other in a loop. Warnings don't stop it.
- At the prompt, everything after the mast is the aspect name, so names with spaces work as written:
  `signal A-end Medium to Clear` (case and extra spaces don't matter). `signal <mast> release` always releases, so an
  aspect named `release` can't be set by hand.

**Commands.**

- `config check <file>` reports book errors, unbound or wrongly-kinded slots, missing heads, loops, patterns that
  don't test a turnout for unknown, cases no rule covers and rules that can never fire.
- `signals`: every mast, its aspect, whether it is held or on its rules, and whether the hardware is in step.
- `why <mast>`: the book, pattern and line that chose the aspect, and what each slot read.
- `rules table <book> <pattern>`: the pattern as a table, however it was written, with the line of each rule.

**Turnouts.** The rules need to know where each turnout is.

- `"startup": "normal" | "thrown" | "none"` (default `normal`): after connecting, the service sets the turnout to this
  position, and from then on the last command is its known position. With `none` it stays unknown (signals over it
  show stop) until it is set. If a connection faults during this start-up set, the turnouts not yet set stay unknown,
  so their signals show stop: set them by hand (`turnout <id> normal|thrown`).
- `"feedback": "<cab:pin>"` (or a sensor id), with `"feedbackInvert": true` if needed: an AIU input wired to the
  turnout's contacts (active = thrown). The sensor is then the truth: while a Tortoise is moving the turnout reads
  unknown, and if the sensor still disagrees 10 s after a command the service publishes a `feedback mismatch` warning
  (shown by `watch`) and the turnout stays unknown. A throw from anywhere else makes the turnout unknown at once (its
  signals show stop), then sets the new position once the sensor has held it for `"feedbackSettleMs"` (default 500 ms,
  for contact bounce). A command is confirmed once the sensor has held the commanded position for the same settle
  time, or when the 10 s travel time ends with the sensor agreeing.
- When a connection is lost, a turnout without feedback keeps its last known position, but one whose feedback sensor
  is on that connection becomes unknown until the sensor is read again after reconnecting.
- **Limitation:** a turnout without feedback can't see throws the service didn't send (an NCE handheld, or the
  8-turnout board's local buttons), so its signals would show the wrong route. Move those turnouts only through
  `dcc`, or give them feedback. `config check` warns about each one.

### Verify on hardware

These have not been tested on real hardware:

- NCE power on/off uses opcodes 0x89 / 0x8B, taken from JMRI.
- Which AIU cab numbers the USB v7 interface allows. Set `aiuAllowedCabs` to match.
- Light-It on/off polarity. Use `invert` on the light if it is backwards.
- The existing NCE accessory command was fixed: Thrown now sends 0x04 (reverse). If you wired turnouts to compensate
  for the old behaviour, they will now be swapped.

### Behaviour change

`CmdResult.Fail` now reports failure; it used to report success. This changes behaviour for the legacy
`ICommandStation` path.

## Server and API

`dcc-server` runs the railway service with no prompt and serves everything over HTTP. It takes a config **folder** (see
[Config folder and live editing](#config-folder-and-live-editing)); the API's edits need one, so use `dcc config split`
first on a single-file config.

```
dotnet run --project src/DCCRailway.Server -- samples/layout-demo
dotnet run --project src/DCCRailway.Server -- <folder> --port 8080 --token <token>
```

- The server listens on port 80 of every network interface (`http://0.0.0.0:80`) unless told otherwise. `--port <n>`
  (1 to 65535) chooses another port; so does `"port": <n>` in the config folder's `railway.json`. `--urls <urls>` gives
  full control of the address. Which wins: `--urls`, then `--port`, then `railway.json`'s `port`, then 80.
- `railway.json`'s `port` is read only when the server starts: changing it, by hand or through the API's settings edit
  (`PUT /api/config/settings`), takes effect at the next start. `dcc config check` rejects a value outside 1 to 65535.
- Port 80: macOS lets an ordinary user listen on it. On Linux a port below 1024 needs root or the `CAP_NET_BIND_SERVICE`
  capability (the systemd unit in `deploy/` grants it); as another user, choose a port of 1024 or more. If the server cannot
  listen on its port (in use, or not allowed), it stops with one line naming the port, the reason, and how to choose
  another.
- The server logs to the console and to `logs/dcc-server-<date>.log` in the folder that holds the config folder (14 days
  kept).
- It serves the web app's files from `wwwroot` beside the executable (`--web-root <folder>` changes it); a missing folder
  means API-only, with one log line saying so. A page address (any other `GET` not under `/api/` or `/openapi/`, dots included, such as `/locos/GP38.2`) gets `index.html`; a missing web asset (under `/_framework/` or `/_content/`, or ending `.js .mjs .css .wasm .dll .pdb .dat .blat .webcil .json .map .ico .png .jpg .jpeg .gif .svg .webp .woff .woff2 .ttf .otf .txt .br .gz .html .webmanifest`) gets 404.
- ASP.NET Core's own request lines (below Warning) are not logged: a WebSocket's `?token=` would be in them.
- It stops cleanly on Ctrl+C and `SIGTERM`: every connection is disconnected.
- A config that fails its check stops the server at start, with every error listed.

### Several layouts

`dcc-server --layouts <folder> [<layout>]` keeps several layouts under one folder, each a sub-folder, and lets the API (and
the web app's Layouts page) make new ones and switch between them.

```
dotnet run --project src/DCCRailway.Server -- --layouts ~/railways          # the last one loaded, else the first by name
dotnet run --project src/DCCRailway.Server -- --layouts ~/railways club     # the sub-folder club
```

- A layout is a sub-folder whose name does not start with a dot and that holds `railway.json`, a list file such as
  `turnouts.json`, or a `rules` folder. The server's `logs` folder is not one.
- The layout loaded last is named in `<folder>/.last-layout`, and the server starts on it when none is given.
- Switching stops every loco first (track power is left as it is), then loads the other folder as a restart does: clients
  get `restarted`, then a snapshot whose `layout` names the new folder. A layout that fails its check is not switched to, and
  the running one is untouched.
- A layout that fails its check at start stops the server, as before; the message says how to start on another.

An example root, `~/railways`, with two layouts and the server's own files beside them:

```
~/railways/
  .last-layout          # "club": the layout loaded last, written when one is loaded
  home/                 # a layout: railway.json, connections.json, locos.json, … and rules/
  club/
  logs/                 # the server's logs, not a layout
```

What a switch does, and what it does not do:

- It stops every loco (speed 0) on the running layout first, then loads the other folder as a restart would: its
  connections are opened, its turnouts set to their start-up positions, its signals to their rules.
- It does not turn track power on or off, does not move a turnout except as the new layout sets it at start, and does not
  save, change or delete anything in the layout switched away from. Changes that were not saved there are dropped.
- Every open browser and `dcc connect` follows it: they get `restarted`, then the new layout's snapshot.

### The token

With no token, everything is open: anyone who can reach the port can move your trains. Set one on any network you do not
control. The token is `--token <t>`, else the `DCC_TOKEN` environment variable. It is never read from, or written to, the
config folder, and never logged.

- With a token, every request under `/api/` or `/openapi/` needs `Authorization: Bearer <token>` (the web app's files and
  `GET /api/auth`, which says whether a token is needed, are open). A missing or wrong token is `401`.
- The WebSocket takes the same header, or `?token=<token>` (a browser cannot set headers on a WebSocket).
- There is no TLS. Put the server behind a reverse proxy if the network is not yours.

### Throttle sessions and the throttle port

A throttle (a phone, a handheld page) opens a **session**, takes the locos it will drive, and beats every second. A session
drives only the locos it holds; several sessions may hold the same loco, and each sees the others' changes on the event
stream. After 3 s with no beat the session lapses: every loco it held that no other session holds is stopped (an
emergency stop), and the throttle must open a new session. Ending a session, or releasing a loco, stops the loco the same
way unless someone else holds it, with an ordinary stop. Switching layouts ends every session. A session that was ended
(not one that lapsed) answers `410` `throttle session '…' was ended; open a new one to drive again` to its beat and its
commands, so the throttle can tell its user rather than take the loco back.

| Route | |
|---|---|
| `POST /api/throttles` `{"name":"…"}` | opens a session (`201`): its id, and how often to beat. A name is 1 to 40 characters |
| `GET /api/throttles` | the open sessions |
| `POST /api/throttles/<session>/heartbeat` | `204`; `404` for a session that lapsed; `410` for one that was ended |
| `DELETE /api/throttles/<session>` | ends it |
| `POST /api/throttles/<session>/locos/<loco>` | takes a configured loco; `DELETE` lets go of it |
| `POST /api/throttles/<session>/locos/<loco>/speed` `{"speed":40,"direction":"fwd"}` | as `/api/locos/<loco>/speed`; `409` for a loco the session does not hold |
| `POST /api/throttles/<session>/locos/<loco>/function` `{"function":0,"on":true}` | as `/api/locos/<loco>/function` |
| `POST /api/throttles/<session>/locos/<loco>/stop` | as `/api/locos/<loco>/stop` |

Heartbeats, opening, taking, releasing and ending never wait for a restart; driving answers `503` while the layout restarts,
as every command does. While a layout switch runs, opening a session and taking a loco answer `503` too: try again when it
is done. A loco due to be stopped while the service restarts is stopped on the service that runs afterwards. A command a session sends carries the cause `{"kind":"client","id":"<name>"}` (the log says
"by Trevor's phone"); a loco stopped because its session ended, lapsed or let go of it carries
`{"kind":"session","id":"<name>"}` ("by throttle Trevor's phone").

**The throttle port.** The server also listens on a second port, for throttles only: the main port plus one (`8081` beside
`8080`). It serves `GET /api/state`, `GET /api/auth`, the event stream, the session routes above, power, the emergency
stop, a turnout's position, setting a route, and a loco's picture. Any other `/api/` or `/openapi/` request there is `403`
`not available on the throttle port`: no edits, saves, restarts or layout switches. Visitors can drive without being able
to change the layout.

- `--throttle-port <n>` chooses it (`0`: no throttle port); `--throttle-urls <urls>` gives its full address. With `--urls`
  and neither of those, there is none. A port above 65535 means none. If it cannot listen (in use, or not allowed), the
  server stops with one line saying so.
- `--throttle-token <t>`, else `DCC_THROTTLE_TOKEN`, guards it. The main token works there too; the throttle token never
  works on the main port. Without a throttle token the throttle port is open, even when the main port has a token; the server
  then logs a warning at start naming the port.

**The throttle app.** The throttle port opens on the web app's driver page, `/drive`: the throttle and nothing else (no
page links, no editing), with the layout's name, power and Stop all at the top, and a **Style** pick under the throttle
(the same pick as Settings › Appearance, kept on that phone). `/` on that port goes to `/drive`.

- It is the same web app the main port serves (`--web-root`, by default the `wwwroot` folder beside `dcc-server`); there
  is no separate throttle app to publish. The throttle port still answers only a driver's API. With no web root the
  throttle port serves the API only.
- **Momentum and the brake run on the server**, so a train keeps easing when the phone sleeps:
  `POST /api/throttles/{session}/locos/{loco}/drive` with `{"speed":80,"direction":"fwd","momentum":5,"brake":"release"}`.
  Momentum is 0 to 10 (2 × m seconds from stop to full; 0 is at once); the brake is `release`, `minimum` (6 steps a
  second), `service` (15), `full` (35) or `emergency` (an e-stop at once). Any plain speed, stop, e-stop or Stop all ends
  the easing.
- **On a phone's home screen** it opens full screen, with no browser bars. On an iPhone: open it in Safari, then **Share**,
  **Add to Home Screen**. On Android: open it in Chrome, then the menu, **Install app** (or **Add to Home screen**). This
  works over plain `http://`. The app still needs the server: with no network it says it cannot reach it.
- A link of the form `http://<address>:<port>/#token=<token>` signs in as it opens: the app keeps the token, then takes it
  off the address bar. The part after `#` never reaches the server, so the token stays out of its log. **Connect a phone**
  on Connections makes these links as QR codes.

`GET /api/server/addresses` (main port only; the token if one is set) lists the addresses a phone could open:
`{"app":["http://192.168.1.20:8080/"],"throttle":["http://192.168.1.20:8081/"],"throttleToken":"…","throttlePort":true}`
(`throttlePort`: whether a throttle port listens at all, even if only on this computer). A server listening
on all addresses (`0.0.0.0`, the default) lists each of the machine's network addresses; one on `localhost` or `127.0.0.1`
lists none, because no phone can reach it.

On the demo on port 18080 (`dcc-launch set port 18080`, so the throttle port is `18081`):

```
$ curl -X POST localhost:18081/api/throttles -H 'Content-Type: application/json' -d '{"name":"Trevor'\''s phone"}'
{"session":"d27222d9acf8436c9b688f55edd945cb","name":"Trevor's phone","heartbeatMs":1000,"graceMs":3000}

$ curl -X POST localhost:18081/api/throttles/d27222d9acf8436c9b688f55edd945cb/locos/gp9
{"session":"d27222d9acf8436c9b688f55edd945cb","name":"Trevor\u0027s phone","locos":["gp9"]}

$ curl -X POST localhost:18081/api/throttles/d27222d9acf8436c9b688f55edd945cb/locos/gp9/speed \
       -H 'Content-Type: application/json' -d '{"speed":40,"direction":"fwd"}'
{"loco":"gp9","speed":40,"direction":"fwd"}

$ curl -X POST localhost:18081/api/throttles/d27222d9acf8436c9b688f55edd945cb/heartbeat     # 204, every second

$ curl -X POST localhost:18081/api/throttles/d27222d9acf8436c9b688f55edd945cb/locos/switcher/speed \
       -H 'Content-Type: application/json' -d '{"speed":5}'                            # 409
{"errors":["throttle \u0027Trevor\u0027s phone\u0027 does not hold loco \u0027switcher\u0027; take it first"],...}

$ curl -X POST localhost:18081/api/config/save                                         # 403
{"errors":["not available on the throttle port"],...}
```

Four seconds without a beat later, the heartbeat is `404` (`no throttle session '…'; open a new one`) and gp9 is at
speed 0. (JSON may write `'` as `\u0027`; it is the same string.)

### REST

JSON uses the config files' own names and shapes (camelCase). A field with no known value is absent, not `null`: treat
absent as unknown. The machine-readable list of every route is `GET /openapi/v1.json`; with a token set it needs the token
too, like every other request.

Config, per kind (`connections`, `locos`, `turnouts`, `lights`, `sensors`, `blocks`, `signal-systems`, `signals`, `routes`;
the path name is the file name without `.json`):

| Request | Does |
|---|---|
| `GET /api/<kind>`, `GET /api/<kind>/<id>` | list, or one item |
| `POST /api/<kind>` | add an item (`201`, with a `Location` header) |
| `PUT /api/<kind>/<id>` | replace an item (the id cannot change) |
| `DELETE /api/<kind>/<id>` | remove an item |
| `POST /api/<kind>/<id>/rename` with `{"id":"new"}` | rename it and every reference to it |
| `POST /api/config/edits` | a batch, applied all or nothing: a list of `{op, kind, id, item, newId, text}` with `op` one of `add`, `update`, `remove`, `rename`, `setRuleBook`, `removeRuleBook`, `setSettings` (`setRuleBook` takes the book's name as `id` and its text as `text`; `removeRuleBook` takes `id`; `setSettings` takes `item`) |
| `GET`/`PUT /api/config/settings` | `name`, `defaultThrottleConnection`, `routeStepMs`, `port` (used from the next start) |
| `POST /api/config/save`, `POST /api/config/restart` | write the config to disk, or reload everything from disk |
| `GET /api/config/check` | check the running config |
| `GET`/`PUT`/`DELETE /api/rules/<book>` | a rule book's text (`PUT` takes the text as the body) |
| `GET /api/rules/<book>/<pattern>/table` | a pattern's decision table |
| `GET /api/signal-catalog` | each signal system and rule book: its aspects, heads, patterns and slots |
| `GET /api/state` | everything now: connections, locos, turnouts, lights, sensors, blocks, signals, routes |
| `GET /api/events/history` | the recent events, with their `seq` (see Events) |
| `GET /api/layouts` | the layouts under `--layouts`: each one's folder, name, when it was last saved, whether it passes its check (else its first problem), and which is running. Without `--layouts`, only the running one, and `canSwitch` is false |
| `POST /api/layouts` | `{"folder":"club","name":"Club layout","copyOf":"home"}`: a new layout, a copy of `copyOf` (every file) or a new one holding only `railway.json`. `201` with the layout; `409` if it exists |
| `POST /api/layouts/switch` | `{"folder":"club"}`: switch to that layout (see Several layouts). `404` for no such layout; refusals as `restart` gives them |
| `POST /api/import/{format}` | the body is a file (`?connection=` for the hardware items): what it would add or change, applies nothing (see Import and export) |
| `GET /api/config/export` | the config folder as a zip, named `<folder>-<yyyyMMdd-HHmm>.zip` (see Import and export) |
| `POST /api/programming/read` | `{"cvs":[1,29],"connection":"sim"}`: reads each CV on that connection's programming track (`connection` left out: the default throttle connection if it can program, else the only one that can). Each CV's `value`, or its `error` when the decoder did not answer (see Programming decoders) |
| `POST /api/programming/write` | `{"writes":[{"cv":3,"value":5}],"connection":"sim"}`: writes each CV on the programming track |
| `POST /api/locos/{id}/cvs` | `{"writes":[{"cv":3,"value":5}]}`: writes each CV on the main to that loco, on its own connection (nothing is read back). `404` for an unknown loco |
| `GET /api/decoders` | the decoders in your own JMRI decoder folder: `folder`, `problem` (when there is none) and each decoder's `id` (`"<file>:<model>"`), manufacturer, family, model and version range. `?manufacturer=<CV 8>&version=<CV 7>` (version optional) gives those that match (see Decoder definitions and saved copies) |
| `GET /api/decoders/definition?id=` | a decoder's settings in plain words with their CVs; `404` for an unknown id |
| `GET`/`POST /api/locos/{id}/cv-snapshots` | the loco's saved copies of its decoder values, newest first; `POST` `{"cvs":[{"cv":1,"value":3}],"decoder":"<id>","note":"..."}` saves one (`201`) |
| `GET`/`DELETE /api/locos/{id}/cv-snapshots/{name}` | one saved copy with its values; `DELETE` removes it (`204`) |
| `GET /api/system/ports` | the serial ports of the machine the server runs on |
| `GET /api/system/plugins` | the connection plugins: name, aliases, the `adapter.type` values each takes, its services, and whether it is a simulator |
| `POST /api/connections/test` | opens a connection (the body, as in `connections.json`) on its own and closes it: `{"ok":true,"message":"Connected in 42 ms","ms":42}`. It never opens a port a running connection holds: for that connection's own settings it answers with its state, and for any other settings on that port `"ok":false`, `Not tested: the port is in use by connection 'sim', which is connected`, never starts pollers, sends no command, changes no config, and gives up after 5 s. One test at a time: another meanwhile is `503` |
| `GET /api/connections/{id}/nce/cab-bus` | the devices on that NCE connection's cab bus: `{"link":"USB board 7.3.3","devices":[{"address":2,"kind":"cab with a display","thisComputer":false,"loco":{"address":1234,"long":true,"speed":40,"forward":true},"aiuInputsOn":null}]}`. Not connected: `409` `connect 'pc' first`; firmware or command station that cannot be read, or an answer cut short: `409` with why |
| `POST /api/plugins/nce/cab-bus` | `{"plugin":"NCEPowerCab","settings":{…}}`: the same for settings not saved yet: opens the port for one scan and closes it. A port a running connection holds: `409` `'pc' is using that port: use it from its own page`; settings with a problem: `400`; one scan at a time |
| `GET /api/connections/{id}/simulator/cab-bus`, `POST /api/plugins/simulator/cab-bus` | the simulator's pretend cab bus (the POST takes its settings) |

`GET /api/signal-catalog` lists what a signal can be given, for a form to offer: each signal system and rule book, its
aspects, its heads with their lamps (in the order the aspects first use them), and a rule book's patterns with their slots
and what kind of item each slot names (`block`, `turnout`, `signal`, or `null` when the book does not say). A book that
cannot be read is listed with its `error`. For the demo:

```json
{"systems":[{"id":"demo","ruleBook":true,
  "aspects":["Clear","Approach","Medium to Clear","Medium to Approach","Stop"],
  "heads":[{"name":"top","lamps":["green","yellow","red"]},{"name":"bottom","lamps":["red","green","yellow"]}],
  "patterns":[{"name":"block-signal","slots":[{"name":"next","kind":"block"},{"name":"nextSignal","kind":"signal"}]},
              {"name":"turnout-signal","slots":[{"name":"next","kind":"block"},{"name":"turnout","kind":"turnout"},
               {"name":"diverging","kind":"block"},{"name":"nextSignal","kind":"signal"},{"name":"divSignal","kind":"signal"}]}]}]}
```

Commands (each is what the same `dcc` command does). `POST /api/estop` and `POST /api/power` are always tried, also while a
restart runs (on the service running at that moment, old or new); every other command answers `503` then. A route set or a
turnout reset runs to its end even if the client goes away, so points are never left half set:

| Request | Body |
|---|---|
| `POST /api/power` | `{"on":true,"connection":"sim"}` (`connection` optional) |
| `POST /api/estop` | `{"cutPower":true}` (optional); replies `{cutPower, failures:[{connection, command, error}]}` |
| `POST /api/locos/<id>/speed` | `{"speed":40,"direction":"fwd"}` (speed 0-126; `direction` optional) |
| `POST /api/locos/<id>/function` | `{"function":"bell","on":true}` (a number or a roster label) |
| `POST /api/locos/<id>/stop` | none; `GET /api/locos/<id>/image` is the roster picture |
| `PUT /api/locos/<id>/image` | the picture's bytes, `Content-Type` `image/png`, `image/jpeg`, `image/gif` or `image/webp`, at most 5 MB. It is written to `images/locos/<id>-<hash>.<ext>` in the layout folder and set as the loco's `image` by a checked edit; the reply is `{"loco":"gp9","image":"images/locos/gp9-1a2b3c4d.png"}`. A refused edit leaves no file behind, and the picture it replaces is deleted when no other loco uses it. 413 too big, 415 another type |
| `DELETE /api/locos/<id>/image` | none; clears the loco's `image` (and deletes the file when no other loco uses it) |
| `GET`, `PUT`, `DELETE /api/stock/<id>/image` | as for a loco, for a piece of stock: written to `images/stock/<id>-<hash>.<ext>`; the reply is `{"stock":"bx-40123","image":"images/stock/bx-40123-1a2b3c4d.png"}` |
| `POST /api/turnouts/<id>/position` | `{"position":"thrown"}` (`normal` or `thrown`) |
| `POST /api/turnouts/reset` | `{"connection":"sim"}` (optional) |
| `POST /api/lights/<id>/state` | `{"on":true}` |
| `POST /api/routes/<id>/set` | none. With `?rehearse=true` (any value but `false`, or none) nothing moves: the reply says what setting it would do: `{"route":"A-to-B","moves":[{"turnout":"t2","now":"closed","to":"thrown"}],"stays":[…],"unsets":[{"route":"B-to-A","turnouts":["t2"]}]}`: the turnouts that would move (`now` is `null` when not known), those already its way, and the routes now set or setting that need a turnout the other way and so would be unset |
| `POST /api/turntables/<id>/turn` | `{"bay":3}`. Sends the bay's accessory command, or sets its route; replies `{"turntable":"tt","bay":3}`. An unknown turntable is 404; a bay that is not one of its bays is 400. Where the bridge is follows as `TurntableChanged` |
| `POST /api/blocks/<id>/tag` | `{"tag":"4472"}`: the train tag the block shows, trimmed, at most 12 characters; `null` or blank clears it. The reply is `{"block":"B1","tag":"4472"}`. Tags are held while the server runs: a renamed block keeps its tag, and a restart clears them all |
| `POST /api/signals/<id>/hold` | `{"aspect":"Approach"}`; `POST /api/signals/<id>/release`; `GET /api/signals/<id>/why` |
| `POST /api/signals/raw/<conn:addr>/aspect` | `{"aspect":3}` (0-255) |
| `POST /api/sim/blocks/<id>`, `/api/sim/sensors/<id>`, `/api/sim/connections/<id>/fault` | `{"occupied":true}`, `{"on":true}`, `{"reason":"..."}` (simulator only) |

Two replies from a server started with `--layouts` on a root holding the demo twice, `demo` and `club` (named "Club
layout"), as they came (a history reply now also carries `"run"`, a 32-character id):

`GET /api/layouts`:

```json
{"canSwitch":true,"current":"demo","layouts":[{"folder":"club","name":"Club layout","saved":"2026-12-17T09:37:56.077754+00:00","passes":true,"current":false},{"folder":"demo","saved":"2026-12-17T09:37:56.059968+00:00","passes":true,"current":true}]}
```

`GET /api/events/history?limit=2`:

```json
{"latest":27,"oldest":1,"missed":false,"events":[{"type":"SignalChanged","seq":26,"mastId":"before-A","aspect":"Clear","held":false,"reason":"demo/block-signal line 15","connection":"","at":"2026-12-17T22:38:25.87063\u002B13:00","entityId":"before-A"},{"type":"SignalStateChanged","seq":27,"mastId":"before-A","wanted":"Clear","held":false,"inStep":true,"connection":"","at":"2026-12-17T22:38:25.870642\u002B13:00","entityId":"before-A"}]}
```

```
curl -X POST localhost/api/turnouts/t1/position -d '{"position":"thrown"}' -H 'content-type: application/json'
curl -H "Authorization: Bearer $DCC_TOKEN" localhost/api/turnouts
```

Status codes:

| Code | When | Body |
|---|---|---|
| `200`, `201` | success; `201` for an add | the item |
| `400` | malformed or ill-shaped JSON, nested nulls included | `{errors, warnings, errorItems}` |
| `401` | bad or missing token | |
| `404` | unknown id, or no simulator for a `sim` route | `{errors, warnings, errorItems}` |
| `409` | a file changed on disk (the refusal says which) | `{errors, warnings, errorItems}` |
| `422` | a refused edit, with the checker's own messages | `{errors, warnings, errorItems}` |
| `503` | a restart is running or required, a connection is unavailable, or the service is stopping | `{errors, warnings, errorItems}`, with `Retry-After: 2` |
| `503` | power failed on some connections | `{errors, warnings, failures}` (`failures` lists them), with `Retry-After: 2` |
| `504` | a turnout send timed out | `{errors, warnings, turnout}` |

Every reply carries an `X-Dcc-Seq` header: how far the event sequence had got when the reply was sent.

`errorItems` says what each error is about, so a client can point at the bad row of a batch: one `{text, kind, id}` per
entry of `errors`, in the same order (`errorItems[i].text` is `errors[i]`). `kind` is the path name of the list (`turnouts`,
`routes`, ...; `railway` for the settings) and `id` the item's id; either is absent when the error is about no one kind or
item (a duplicate id names the `id` only). `errors` is unchanged, so a client that reads only it still works. On the demo
layout, this batch adds three turnouts: `t3`, which is fine, `t4` on a connection `nope` that does not exist, and `t5`
with a blank name:

```json
[ { "op": "add", "kind": "turnouts", "item": { "id": "t3", "connection": "sim", "address": 3 } },
  { "op": "add", "kind": "turnouts", "item": { "id": "t4", "connection": "nope", "address": 4 } },
  { "op": "add", "kind": "turnouts", "item": { "id": "t5", "connection": "sim", "address": 5, "name": " " } } ]
```

It is refused with `422`, as a whole (`t3` is not added either), and the reply names the two bad rows, `t4` and `t5`; `t3`
has no error, so it is not listed. The warning is about the demo's own `t1`, and is not part of the refusal:

```json
{ "errors": [ "turnout 't4': unknown connection 'nope'", "turnout 't5': name must not be blank; leave it out instead" ],
  "warnings": [ "turnout 't1' is bound to signal rules but has no feedback: throws from handhelds or local buttons won't be seen" ],
  "errorItems": [
    { "text": "turnout 't4': unknown connection 'nope'", "kind": "turnouts", "id": "t4" },
    { "text": "turnout 't5': name must not be blank; leave it out instead", "kind": "turnouts", "id": "t5" } ] }
```

### Programming decoders

The three programming endpoints answer `{"connection" (or "loco"), "results":[{"cv":1,"value":3,"error":null}, ...]}`, one
result per CV in the order asked. A CV the decoder did not answer has `value` null and an `error`; the others still went
through, and the answer is still `200`. One `CvProgress` event is sent for each CV as it is done.

- 1 to 256 CVs a request, each 1 to 1024, values 0 to 255, and a CV listed once in a write; otherwise `400`. Direct mode only.
- **Refused (`409`), with nothing sent:**
  - a programming track already in use: `the programming track on 'sim' is in use: wait for it to finish`. Different
    connections' tracks work at the same time.
  - the programming track while any loco on that connection is moving: `stop the trains on 'sim' first: ...`. On an NCE
    PowerCab the programming track is the main with its power cut: the server takes the power off for the session and puts
    it back on afterwards, unless the app had turned it off (a power the app does not know counts as on). If the
    connection fails mid-session, the main is put back as soon as it reconnects.
  - starting a train (speed above 0) on a connection while its programming track is in use:
    `the programming track on 'sim' is in use: start trains when it finishes`. Stopping is always allowed.
  - a write on the main with the power off: `turn the power on for 'sim' first: programming on the main needs it`.
- A connection that cannot program is `400`. The simulator has a decoder of its own on its programming track (address 3; a CV
  never written reads 0) and keeps what is written on the main for each loco; option `programmingDelayMs` slows each CV down.
- The throttle port refuses all three (`403`).

### Decoder definitions and saved copies

The server reads decoder definitions from **your own copy of JMRI's decoder files**. JMRI's files are GPL, so none ship
with DCCRailway. Start the server with `--decoders <folder>`, naming the `xml/decoders` folder of a JMRI install. Without
it, the server looks in `/Applications/JMRI`, `~/JMRI`, `/opt/JMRI`, `/usr/local/JMRI` and `C:\Program Files\JMRI`. It
reads only that folder: an include naming `http://jmri.org/xml/decoders/...` is read from the folder, and nothing is
fetched from the network.

- **Which settings it shows:** whole and part CVs (bit masks), choices, short and long addresses, and values split over two
  CVs, each with its CV numbers. Indexed CVs and a few rarer kinds are left out and counted (`leftOut`). A setting JMRI keeps
  to some models only is offered only for them.
- **Identifying a decoder:** CV 8 (the manufacturer) and CV 7 (the version) narrow the list, using JMRI's
  `decoderIndex.xml` beside the folder.
- **Saved copies:** each save is a file in the layout's `cv-snapshots/` folder. Each copy holds:
  - the loco;
  - its address;
  - when it was saved;
  - the decoder it was read as;
  - a note (at most 200 characters);
  - 1 to 1024 CVs.

  A loco that is renamed keeps its copies (matched by its address once the old id is gone).

### Import and export

`POST /api/import/{format}` takes a file as the request body and answers what it would do; it changes nothing. The client posts
the items it wants, each item's edit as given, to `POST /api/config/edits`, so the checker takes all of them or none.

| Format | File | What it maps |
|---|---|---|
| `dcc-panel` | a DCCPanelController file (one JSON document) | turnouts, lights and sensors on the layout's hardware, on the connection named by `?connection=` (else the default throttle connection, else the only one); blocks, with their sensor. An NCE sensor (`NS736`) becomes its AIU cab and pin (`47:1`). A name such as `Chelsea Yard: (132) Track 3 West` gives the area `Chelsea Yard` and the name `Track 3 West`. Imported turnouts are not moved at start-up. Ids stay as in the file. Its panels become panels, each entity a piece that keeps what it does (a button's turnouts and buttons, a turnout button's lit position, the block track paints); track on the file's main and branch lines names the line `main` or `branch`, offered in the first panel's colours when the layout has no such line. The panels' own colours are not imported, and an entity type this version does not draw is left out with a notice. A reference to a turnout or block the import does not bring is dropped, and a piece outside its grid left out, each with a notice. Importing a panel again replaces its grid and pieces (its name and note stay), so changes made to its pieces since are lost |
| `jmri-panel` | a JMRI panel file (the `<layout-config>` JMRI stores its tables and panels in; the DTD is never read) | turnouts, sensors and lights on the layout's hardware, on the connection as for `dcc-panel`, by JMRI system name (`NT110`, `NS736`, `NL250`), so a layout imported from both files gets one set of items; internal ones (`I…`) are skipped. The number after the type letter is the address (`LT12` is 12); an NCE sensor becomes its AIU cab and pin. A one-sensor turnout keeps its feedback sensor. Blocks keep their detector and routes their turnouts and positions, both found by system or user name; a route turnout the import does not bring is left out with a notice, and a route left with none is skipped. Signal masts become signals: a signal-head mast gets a head per JMRI head, a DCC head (`NH$301`) an aspect decoder on its address sending, for each aspect, the number the head gives the colour that aspect shows it, a double-turnout head lamp outputs on its green and red turnouts (which are then not imported as turnouts; yellow lights both); a virtual mast gets no heads. Each mast type of the signal system becomes a signal system (`chelsea-and-balmain-double`), its aspects from the system's `appearance-{type}.xml`, else a basic Stop, Approach and Clear with a notice. The appearance files come with the panel file in a zip: the Import page's "Add signal system files" makes one, or zip the JMRI profile folder (the panel file is the `<layout-config>` nearest its top). Signal mast logic is not imported. Each Layout Editor drawing becomes a panel on JMRI's own grid (bigger squares when it would pass 200 squares): its track is laid square by square, each square the piece whose legs go the ways the track does (the closest one, counted in a notice, where none fits exactly), mainline track on the line `main`, track painting its block, turnouts and single crossovers keeping their turnout, labels as text. Curves are drawn straight; sensor and signal icons, shapes, turntables and other turnout types are left out with a notice. A notice says to choose the drawing as the whole-layout drawing in Plan settings when the layout has none |
| `jmri-roster` | JMRI's `roster.xml` (old ones with a DOCTYPE too; the DTD is never read) | locos: address (long or short), road, number, owner, function labels (momentary when not lockable), roster groups as tags, and the comment (else maker and model) as the note. A loco names no connection when the layout has a default throttle connection; else the one in `?connection=`, or the only one |

The reply:

```json
{ "format": "dcc-panel",
  "items": [ { "kind": "turnouts", "id": "NT132", "name": "Track 3 West", "area": "Chelsea Yard", "address": "132", "change": "new",
               "item": { "id": "NT132", "connection": "nce", "address": 132, "startup": "none", "name": "Track 3 West", "area": "Chelsea Yard" } } ],
  "unchanged": 0,
  "skipped": [ { "kind": "signals", "id": "NH$301", "name": "SM101A", "reason": "the file has no signal system or heads for it: add it on Accessories, under Signals" } ],
  "notices": [ { "text": "24 turnouts named Yard Signal look like signal lamps", "kind": "turnouts", "ids": [ "NT401" ] } ] }
```

- **`change`:** `new` for an id the layout does not have, whose edit is `add`. `changed` for one it has but that differs, whose edit is `update`. A changed item is the layout's item with only the importer's own fields replaced: a turnout's connection, address, name and area, for example. Its start-up position, note and feedback stay as the user left them. A block keeps a detector the user gave it when the file names none. A loco keeps the functions and tags the user added; for a function the roster labels, the label is the roster's, but whether it is momentary, and its icon, stay the user's. Items already the same are only counted in `unchanged`, so importing the same file again proposes nothing.
- **`skipped`:** what could not be mapped, and why:
  - turnouts, lights and sensors internal to JMRI (ids starting `I`);
  - signals, because the file has no heads or signal system;
  - routes, because the file has no turnouts for them;
  - a loco whose address is outside 1 to 9999.
- **`notices`:** what the importer noticed, such as yard-signal lamps wired as turnouts, a block whose sensor was not imported, or a loco function or picture left out.
- **Errors:** an unknown format is `404`. A file the format cannot read, or a connection the layout does not have, is `400` with the reason.

`GET /api/config/export` returns the running layout's config folder as a zip: every file, pictures and rule books included, but not
a save's temporary files. It is read while no edit or save is running. Neither route is on the throttle port. The web app
uses both from Settings (see "Roster, connections, settings and layouts").

### Events

`ws://host/api/events` is a WebSocket of JSON messages, `{"type":"<name>", ...}` with camelCase fields.

- The first message is always `{"type":"snapshot","snapshot":{...}}`: the same state as `GET /api/state` (with `throttles`,
  the open sessions, when there are any). After it come events, one message each:
  `SensorChanged`, `TurnoutChanged`, `LightChanged`, `SignalAspectSent`, `LocoStateChanged`, `PowerChanged`,
  `ConnectionStateChanged`, `ConnectionVersionRead` (`connection`, `version`: its command station's version in words, read
  as it comes up; the snapshot's connections carry it as `version` while connected), `CommandFailed`, `BlockChanged`, `BlockTagChanged` (a train tag set or cleared), `SignalChanged`, `SignalStateChanged` (what a mast wants,
  whether it is held, and whether the hardware shows it), `TurnoutPositionChanged`, `TurnoutFeedbackMismatch`,
  `RouteStateChanged`, `TurntableChanged` (`turntableId`, `bay`), `ConfigChanged`, `ThrottleSessionChanged` (a session's whole state: `session`, `name`, `locos`,
  `open`, and `reason`: `opened` when it opens, and when it closes `ended`, `lapsed` or `switched`) and `CvProgress` (one CV
  read or written: `track` `programming` or `main`, `write`, `cv`, `value` or `error`, and `done` of `total`).
- Event messages carry `seq`, a number that rises by one across the whole server. An event the API does not carry is sent
  as a bare `{"type":"seq","seq":n}` in its place: ignore it, or use it to keep count. `snapshot` carries its `seq` inside
  the snapshot (the number read before its state, so applying events with a higher `seq` on top of it gives the current
  state); `restarted` and `restartRequired` carry none.
- After a `restart`, the stream sends `restarted`, then a new `snapshot`; replace everything you held.
- A `restart` that fails once the old service has stopped sends `{"type":"restartRequired","reason":"restart failed: ..."}`:
  nothing runs until a `restart` succeeds.
- A client that falls more than 1000 messages behind is closed with code `1013`: reconnect and take the new snapshot. The
  server stops after a close with `1001`.
- An event may carry `cause`, what made it happen, where that is known:
  - `{"kind":"route","id":"A-to-B"}`: setting that route (its turnouts, and the routes they move);
  - `{"kind":"client","id":"web app"}`: a command sent to the API. The `id` is the `X-Dcc-Client` header the client sent
    (at most 40 characters; the web app sends `web app`, `dcc connect` sends `dcc`), and is left out without one;
  - `{"kind":"startup"}`: a turnout set to its start-up position;
  - `{"kind":"session","id":"Trevor's phone"}`: a loco stopped because that throttle session ended, lapsed or let go of
    it (a command the session sent is `client`, with the session's name);
  - `{"kind":"hardware"}`: the layout itself (a sensor, a block, a turnout's feedback, a loco the command station reported).

  Anything else has no `cause`.
- `GET /api/events/history?since=<n>&limit=<m>` returns the recent events as the stream sent them, each with its `seq`:
  `{"latest":118,"oldest":1,"missed":false,"events":[...]}`. With `since`, the events after that number (the first `limit`);
  without it, the latest `limit` (default 500, at most 2000). The server keeps the last 2000 events, across restarts; `missed`
  is true when events after `since` are no longer kept. `run` names the server process: a server started again numbers
  from 1 under a new `run`, so a client that sees `run` change knows its `since` means nothing there.
- `websocat ws://localhost/api/events` shows it.

### `dcc connect`

`dcc connect <url> [--token <t>] [--script <file>]` gives the same prompt as `dcc run`, against a running server. The token
is `--token`, else `DCC_TOKEN`. For the same command it prints the same output as `dcc run`.

```
dotnet run --project src/DCCRailway.Cli -- connect http://localhost
```

It keeps a local copy of the server's state from the event stream, so reads (`status`, `blocks`, `signals`) are
immediate, and the prompt prints events as they happen. A command waits until its own effect has reached the copy, so a
read straight after a command shows it.

- It checks the connection every 5 s (and gives the server 5 s to answer).
- A command that gets no answer in 10 s fails with `server unavailable`.
- When the server is lost, the prompt says so, every state shows as unknown, and commands fail with `server unavailable`.
  It reconnects every 2 s and takes a fresh snapshot when the server is back.
- `add`, `update`, `remove`, `rename`, `rules set`, `restart` and `config save`, and `route <id> set` and `reset turnouts`
  (a sequence of sends), wait up to 2 minutes. After that they say the change may have been applied: run `status` to see.
  The server is not counted as lost.

### Deploying

### Packages for the Raspberry Pi, the Mac and Windows

`scripts/package.sh` builds ready-to-run packages with .NET bundled in, so the target machine needs no .NET install:

```
scripts/package.sh          # all three
scripts/package.sh pi       # Raspberry Pi, 64-bit Pi OS (linux-arm64)
scripts/package.sh mac      # Mac, Apple Silicon (osx-arm64), with DCCRailway.app
scripts/package.sh win      # Windows (win-x64), with dcc-launch.exe
```

Each lands in `dist/` as `dccrailway-<date>-<commit>-<pi|mac|win>.tar.gz` (a `.zip` for Windows), about 80 MB. Inside are
`dcc/`, `dcc-server/`, `deploy/`, `samples/`, `install.sh` and a short `README.txt`. Each program is a folder, not one file,
because it finds the command-station plugins by scanning its own folder. The Mac package adds **DCCRailway.app**, the launcher
(see [The launcher](#the-launcher)), carrying its own copy of the server, `dcc` and the samples, so it runs wherever it is put;
the Windows one adds **dcc-launch.exe** beside the programs. Neither is signed: the first time, open the app with right-click
› Open on a Mac, or **More info › Run anyway** on Windows.

On the target machine:

```
tar -xzf dccrailway-<...>.tar.gz
cd dccrailway-<...>
sudo ./install.sh
```

The installer puts the programs in `/usr/local/lib/dccrailway` and links `/usr/local/bin/dcc` and
`/usr/local/bin/dcc-server`. Run it again to upgrade: the older copy is moved aside as `*.old.*`, and config folders are
never touched. On a Mac it also clears the download quarantine, because the programs are not signed. Without
installing, run `./dcc/dcc` and `./dcc-server/dcc-server` from the unpacked folder.

### Deploying

`deploy/` holds a systemd unit (`dcc-server.service`) and a launchd job (`net.dccrailway.server.plist`). Both run
`/usr/local/bin/dcc-server`, which `install.sh` provides. Both files are a starting point and must be edited:

- **Who it runs as.** The systemd unit has no `User=`: add one that can open the serial port (on Linux, a member of
  `dialout`). The launchd job runs as whoever loads it. The unit's `AmbientCapabilities=CAP_NET_BIND_SERVICE` lets that
  user listen on port 80; without it, give a port of 1024 or more (`--port` on `ExecStart=`, or `port` in `railway.json`).
- **Where it runs.** Neither sets a working directory: set `WorkingDirectory=` (systemd) or `WorkingDirectory` (launchd) to a
  folder the server may write to. Set where the console output goes: `StandardOutput=`/`StandardError=` in the unit,
  `StandardOutPath`/`StandardErrorPath` in the plist.
- **The config folder** is the argument after `dcc-server` in `ExecStart=` / `ProgramArguments` (`/srv/layout` in the
  samples).
- **The token** goes in an environment file for systemd (`EnvironmentFile=/etc/dcc-server.env` containing
  `DCC_TOKEN=<token>`, mode `0600`) or in the plist's `EnvironmentVariables` dictionary. Never put it in the config folder.

The service restarts the server 2 s after a crash. `systemctl stop` and `launchctl unload` send `SIGTERM`, which stops it
cleanly.

## Web app

`dcc-server` serves a web app: open the server's address in a browser on any machine that can reach it. The app shows
the layout's Status board (below), and in its light top bar the layout's name, the pages (the one open filled in the
style's colour), the power with a lamp and a button to turn it on or off, and a Stop all button. The editing pages
share the same look: forms and lists in cards, labels above their fields, the main action in the style's colour, and the
tab open shown with a soft fill and an outline. The app runs in the browser (Blazor WebAssembly) and uses nothing but the server's REST API and event stream, the
same API `dcc connect` uses.

To try it on the simulator, open the launcher (see [The launcher](#the-launcher)) and choose **Use the demo layout**: it
copies the demo to `~/railways/layout-demo`, builds and publishes what is needed, starts the server and opens the browser
once the server answers. On the command line, `dcc-launch build` publishes the app to `publish/web` and `dcc-launch start`
starts the server with `--web-root publish/web/wwwroot`, on the port in the launcher's settings, else the folder's
`railway.json` `port`, else the server's default, 80. Then open `http://localhost/` (or `http://localhost:<port>/`, or the
server's address from another machine).

- **Where the files come from.** `--web-root <folder>` names the folder of the app's files. Without it, the server
  looks for `wwwroot` beside its executable, which is where the packages put the app. A missing folder means the
  server serves the API only.
- **The token.** With a token set on the server, the app opens on a sign-in page that asks for the access token. The
  token is kept in the browser's local storage, so a reload or a new visit from the same browser stays signed in. If the
  server is restarted with another token, or with a token where it had none, the open page goes back to the sign-in page
  once it finds the server again. **Sign out** in the top bar forgets the token. A browser that refuses local storage
  (some private windows) asks on every visit. With no token set, the app opens straight on the status page, and anyone on
  the network who can reach the server can operate the layout.
- **A lost link.** When the server stops answering for 12 seconds, a banner says so and every chip on the board shows
  "not known". When the server is back, the banner goes and the board shows the layout again, without a reload.
- **A newer app.** Each publish writes a new `app-version.txt` beside the app. A tab that is open while the server is
  given a newer app (a restart with a new publish) notices it when the link comes back, or within ten minutes, and offers
  **Reload**. **Not now** hides the offer until the server has yet another version. A development run writes no version,
  so it never offers.
- **Fonts.** The app uses Barlow and Barlow Semi Condensed (SIL Open Font License), bundled with the app, so it needs no
  internet connection: a layout room often has none. The page asks nothing of any server but its own.
- **Licences.** The third-party software and fonts the app ships, with their licence texts, are listed in
  [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md); each package includes it.

### The Status board

The Status page (`/status`, where the app opens) shows everything on the layout, live: each item is a chip with its id,
its name when it has one (shown in full; one too long for the whole row is cut short, and the chip's tooltip has it whole), and its state in words, so nothing
depends on colour alone. Occupied blocks are amber, a state not known is grey with a dashed border, a thrown turnout or a
light that is on takes the style's colour, and a set route has a dark outline. The page is a grid of cards: the counts and the controls across the top, Connections beside Trains moving, then a card
for each kind across the page; under 1100 px wide the cards stack in one column. A line of counts comes first (turnouts thrown and not known, blocks occupied, connections
connected; while the link is lost, each kind just says "not known"), then the controls, then a section for each kind the layout has, always in this order:

- **Connections**: each connection's state (connected, connecting, disconnected or faulted) and its power (on, off or not
  known).
- **Trains moving**: each loco that is moving, with its speed and direction in words and a Stop button for it. While the
  link to the server is lost no speed is known: the section says "Not known while the link is lost." and lists no train;
  **Stop all** in the top bar still works.
- **Turnouts**: closed, thrown, changing or not known. Tap a turnout to throw or close it; it shows only what the server
  reports, never what was asked for.
- **Routes**: not set, setting or set. Tap a route to set it.
- **Blocks**: occupied, clear or not known, and (in the tooltip) the sensors that detect it.
- **Signals**: the aspect the mast shows, "held" when it is set by hand, and "out of step" when what it should show has not
  reached the hardware.
- **Lights**: on, off or not known; tap one to switch it. A layout with no lights has no Lights section.

Turnouts, routes, blocks, signals and lights are grouped under their area's name (see Names and areas in the config
section), areas in order of name (numbers counted as numbers: "Siding 2" before "Siding 10"), with the items that have no
area last under "No area". A layout with no areas has no area headings.

- **Area.** A row of buttons, "All" then each area, picks the area the board shows. Connections and trains moving have
  no area, so they stay whatever area is picked (the search still narrows them). On a phone the row scrolls sideways on
  its own.
- **Search.** Narrows every section to the items whose id, name or area holds every word typed, as you type.
- **Only what needs attention.** A switch that leaves only what is wrong or not known: a connection that is not connected
  or whose power is not on (on a fresh simulator the power is not known until it is turned on), a turnout not known or
  not where it was sent, a route being set, a block or light not known, a signal not known, held or out of step. Trains
  moving are always shown. While the link to the server is lost nothing is known, so the switch shows everything.
- **Reset all turnouts** moves every turnout to its start-up position, after asking first in a bar under the controls
  ("Move all 2 turnouts to their start-up positions?", with **Reset turnouts** and **Cancel**).

A section the controls leave empty stays, saying "Nothing here matches", and its count says how many of its items are
shown (`1 of 2`), so the sections do not jump about. After each change to the area, the search or the switch, a screen
reader is told how many items are shown ("5 of 13 items shown"). The area, the search and the switch are kept in the address
(`/status?area=Yard&q=west&attention=1`), so a reload or a bookmark keeps them.

### Accessories and routes

The top bar's **Routes** and **Accessories** open the pages that define the layout from the browser. Every change goes
through the server's checker, as `dcc config` edits do: a change the checker refuses is not made, and its messages are
shown in full on the form, under **Not saved**, those about this item first, then any other problems in the layout.

- **The Accessories list** (`/accessories`) has a tab for each kind: turnouts, lights, sensors, blocks, signals and
  turntables, each with its count. Like the Status board it is grouped by area, with the area chips and a search above it, kept in the
  address. Tapping an item opens its page.
- **An item's page** (`/accessories/turnouts/t1`) shows its fields. **Save** says beside it why it cannot be pressed (no
  id, say). Changing the id renames the item and every reference to it: the routes, blocks and signals that name it.
  **Remove** asks first, and says what uses the item. If the item is changed elsewhere while the page is open, the page
  says so and offers **Load the new version** or **Keep mine**; it never loads over what is being typed. **Add a turnout**
  (and so on) on the list opens an empty page (`/add/turnouts`).
- **Add a range** (`/add/turnouts/range`, for turnouts, lights and sensors) adds a numbered run in one go: an id pattern
  with `#` for the number (`yard-#`), how many, the first number and the first address. A table shows every row before
  anything is sent; the checker takes all of them or none, and a refusal marks each row with its own messages.
- **A signal's page** offers the signal systems and rule books to choose from. **Fill heads from the signal system** adds
  the system's heads with their lamps, leaving only the output numbers to type. For a rule book, the pattern is chosen from
  the book's, and each of its slots from the layout's blocks, turnouts or signals. Beside the form, **Why it shows this**
  says, live, what the signal shows, which rule of which pattern chose it, and what each slot was then; **Hold** holds the
  signal at an aspect by hand and **Release to its rules** lets it go.
- **A turntable's page** (`/accessories/turntables/tt`) edits its name, connection, area and note, and its bays, a row
  each: the number, a name, the angle, and what it sends, an accessory (an address set closed or thrown) or a route.
  **Add a bay** takes the next number at the next free angle, 30° on. Beside the form the wheel draws the bays as they
  are on the form.
- **The turntable wheel** is on the Status board, a card for each turntable: the pit, the bridge pointing at its bay, and
  each bay a numbered button on the rim. Tap a bay to turn the bridge there; the words under it say "Turning to bay 4…",
  then "At bay 4 · Stall 3", or "Not turned:" and why. The bays are off, saying why, while the server or the
  turntable's connection is not connected.
- **The Routes page** (`/routes`) lists the routes by area, with the area chips and a search. Routes that share a group
  and each have a from and a to are shown as a ladder grid: a row for each from, a column for each to, so a yard throat
  reads at a glance. Tapping a route sets it; with **Tap a route to edit it** on, a tap opens its page instead.
- **A route's page** (`/routes/A-to-B`, or **Add a route**) edits its name, area, group, from, to and step time (blank
  uses the layout's), and its steps: each a turnout and the position the route sets it to, in order, with **Up**, **Down**
  and **Remove**. **Set this route** sets it from its page.

### Roster, connections, settings and layouts

The top bar's **Roster**, **Connections** and **Settings**, and the layout's name at its left (a link to **Layouts**), open
the pages that look after the rest of the layout. Every change goes through the checker, as on the Accessories pages, and
each item's page behaves as theirs do: **Save** says why it cannot be pressed, a change made elsewhere is offered with
**Load the new version** or **Keep mine**, and a refusal is shown in full.

- **The Roster** (`/roster`) lists the locos, with a search, a **Tag** and a **Status** to narrow it and a **Sort**, all
  kept in the address. A loco's page (`/roster/gp9`, or **Add a loco**) edits its name, road and number, address (with
  **Use a long address** below 128, where it means something), connection (or the layout's default), owner, era, status
  (with the layout's statuses offered), tags, functions (each with its number, label and **Hold to use (momentary)**) and
  note. Beside the form, **Choose a picture** sends a PNG, JPEG, GIF or WebP of up to 5 MB to the server, which keeps it in
  the layout folder; **Remove picture** takes it away. A new loco is saved before it can have a picture.
- **Rolling stock** (`/stock`) and **Trains** (`/trains`) are tabs beside **Locos** on the roster. The rolling stock list
  has a search and a **Type**, and says which train each car is in. A car's page (`/stock/bx-40123`, or **Add a car**)
  edits its name, type (the usual ones and the layout's own offered), road and number, length in millimetres, tags and
  note, with a picture beside it as for a loco. A train's page (`/trains/local`, or **Add a train**) has **In this train**,
  the locos (lead first) and the cars in order, and **Add to the train**, the locos and cars in no other train. Drag one
  onto a list to add it, or onto an item to put it before that one; drag an item of the train onto another to move it.
  Every move has a button too (**Add**, **Up**, **Down**, **Remove**), for a phone or the keyboard. A loco only goes among
  the locos, a car among the cars. On Run trains, a block's tag form offers the layout's trains: choosing one fills the
  tag with its name, or its id when the name is over 12 characters.
- **Connections** (`/connections`) has a card for each connection: its kind of system, adapter and port, its state and
  power, why it is not connected, and while it is connected its command station's version ("Command station: USB
  interface 7.3.4: a Power Cab 1.65 or later"), which the server reads each time the connection comes up (also shown on
  the connection's page). **Test** tries the saved settings; a connection's page (`/connections/sim`, or **Add
  a connection**) offers the server's kinds of system, the adapters the chosen one takes, and the machine's serial ports
  (**Other…** for one typed by hand, **Look for ports again** after plugging one in), with **Test these settings** to try
  what is typed before saving. A test opens the connection on its own and closes it again: it moves nothing, and never
  opens a port a running connection holds. The answer starts with **Works** or **Does not work**. A simulator connection
  is marked **A practice railway: nothing real moves**, and **Drop the link for practice** drops its link, so the
  app's handling of a lost connection can be tried; it comes back by itself. **Add a practice connection** adds one at
  once.
- **The log**, under the cards, shows what happened on the railway, newest first: the time, the connection, what
  happened in plain words ("Turnout t1 Main crossover thrown") and what caused it ("by route A-to-B", "by the web app",
  "from the layout", "at start-up"). It starts with the server's recent events and adds each new one as it happens, never
  twice; when the server no longer has some of them (the browser was away a long time, or the server restarted) it says
  "Some events were missed while the log was away". **Show** narrows it to one connection (kept in the address as
  `?log=`), and **Pause** stops it moving while it is read. It keeps the newest 500 lines.
- **Settings** (`/settings`) edits the layout's name, the default connection for locos, the pause between turnouts when a
  route is set, and the server's port (used from the next start; blank for the default). **Saved.** shows once the
  server has the change. Below that are the throttle looks, then **Import and backup**:
  - **Import a file** (`/settings/import`): choose what the file is (a DCCPanelController file, a JMRI `roster.xml` or a JMRI panel file), the
    connection for what it adds, and the file (up to 30 MB). Nothing changes yet. The page lists every item it would add or
    change, with the importer's notices and, folded away, what cannot be imported and why. Untick rows to leave them out
    (a notice's **Leave these out** unticks the rows it names, such as the yard-signal lamps), and fix names and areas.
    **Import** sends the rest as one batch: the checker takes all of them or none. A refusal shows each message under its row
    and adds nothing; after an import, the Status board shows what came in. Importing the same file again lists only what is
    new or different.
  - **Download a backup** saves the layout's config folder as a zip named after the folder and the time
    (`layout-20261218-1430.zip`).
- **Layouts** (`/layouts`) lists the server's layouts: each one's name and folder, when it was last saved, and whether it
  is loaded now. **Switch to …** asks first, saying that every train stops, power stays as it is, and turnouts move only
  as the other layout sets them at start; every open browser then shows the other layout. A layout that fails its check
  says why and cannot be switched to. **New layout** makes one, empty or as a copy of another, without switching to it.
  A server started on one folder (without `--layouts`) keeps one layout, and says how to keep several.

### Decoder settings

A loco's page (**Roster** › the loco) has **Decoder settings** (`/roster/{id}/decoder`): its decoder's settings in plain
words, with the CVs each one uses ("CV 3", "CV 29 bit 5", "CV 17 and 18").

- **Choose the decoder** from your own decoder files (start the server with `--decoders <folder>`; see *Decoder definitions
  and saved copies*), or press **Identify**: it reads CV 8 and CV 7 on the programming track and picks the file that
  matches. The newest saved copy's decoder is chosen when the page opens.
- **Programming track** or **On the layout.** On the programming track, **Read all** reads every CV the settings use, 8 at a
  time, with progress and Stop; each row can be read on its own. On the layout nothing can be read back, and the track
  power must be on. The loco's own connection does the programming.
- **Nothing is written until Write.** Each edit joins **Changes to write**, shown as a diff ("Momentum when speeding up:
  0 → 12"). **Write N changes** sends only the CVs that changed, each once (two settings in CV 29 are one write); a CV
  that fails stays a change, with the reason. **Forget changes** puts them back. Leaving the page with changes asks first.
- **Saved copies** keep what was read from the decoder (never the changes not yet written), with a note. **Restore** puts
  a copy into the changes, so you see what it would change before you write it.
- **Try it**, on the layout: take the loco in a throttle of its own ("Decoder settings"), drive it with the slider,
  Forward, Reverse and Stop, then **Let go**. Leaving the page lets the loco go.

### Throttle and Run trains

**Throttle** (`/throttle`) is one throttle, sized for a phone. **Run trains** (`/run`, first in the top bar) is the layout's
page, laid out as a grid: the plan (see [Panels on Run trains](#panels-on-run-trains)) beside the first throttle, then
**Trains moving** beside the second; under 1100 px wide they stack in one column. Each throttle opens a session on the server
(see [Throttle sessions and the throttle port](#throttle-sessions-and-the-throttle-port)) named as **Name others see** says
(default "Web throttle"; on Run trains " 1" and " 2" are added), and drives only the loco it holds.

- **Pick a loco** lists the roster, with a search; picking one takes it. **Change loco** lets it go: the server stops it
  unless another throttle holds it too.
- **Look** picks the cab: `simple`, `diesel`, or a look from `throttles.json` (see [Throttle looks](#throttle-looks)); a
  look shows only the controls it lists, and always **Stop**.
  - The **Simple** cab has a speed dial (the speed "of 126", or "not known"), a speed slider (0 to 126) under it,
    **Reverse**, **Stop** and **Forward** in one row (the way in use is marked), and a key for each of the loco's functions
    (F0 to F12 when it lists none) with its label and an icon. A toggle key has a lamp and says ON or OFF; a hold
    (momentary) key has a ring, says HOLD, and is on only while held: SOUNDING. Enter or Space held on a hold key sounds
    it until the key comes up.
  - The **Diesel** cab has a notch lever (notch n of N is speed 126 × n / N, shown in words beside it), a reverser that
    cannot change while the loco moves ("Stop to change direction"), **Brake**, which while held takes the look's brake
    rate in speed steps a second off, **Horn** (while held) and **Bell** (on or off) when the loco has functions for them
    (found by icon, then by label), **Stop** between Reverse and Forward, and the other functions.
- **The lever** follows the finger while it is held, and is sent when it is let go; until the server answers it shows the
  value sent, marked "changing", then follows the server again, so a speed set elsewhere moves it.
- **The header** names the loco and says which way it is going: FORWARD, REVERSE, STOPPED, or NOT KNOWN.
- **Tapping a train** on the plan puts its loco on the first throttle; while that throttle's loco is moving it keeps it
  and says "Stop … before driving another train."
- **Emergency stop**, at the foot of the phone throttle (`/throttle` and the throttle app), stops every train, as Stop all
  does; it works with the link down too.
- **Also driven by …** names the other throttles holding the same loco. All of them follow each other.
- **A phone that sleeps or a window that closes** stops answering the server, which after 3 seconds stops the loco (unless
  another throttle holds it) and ends the session. A throttle that comes back opens a new session, takes its loco again, and
  says "The server stopped … this throttle did not answer for 3 seconds"; setting a speed drives on. Leaving the page ends
  the session at once.
- **This device remembers** each throttle's name, look and loco (in the browser's local storage), so a reload or the
  next visit comes back to the same cab and loco; a loco or look since removed from the layout falls back to the picker
  and the Simple cab.
- While the link to the server is down, every control is disabled and the speed reads "not known".

### Panels on Run trains

Run trains shows the layout's panels first, above the two throttles. A panel is drawn from its config file with live
state; the demo layout has two, **Main line** and **Yard**.

- **Tabs** name each panel, by `order` and then id, then **All panels**, a grid of small drawings (one column on a phone).
  **‹** and **›** go to the previous and next panel, wrapping round. **Full screen** fits the panel to the window; there a
  sideways swipe goes to the next or previous panel, and **Leave full screen** or Escape returns. The panel shown is in the
  address (`/run?panel=yard`, `/run?panel=all`), so the browser's back button moves between panels. A layout with no panels
  says how to import one.
- **Track** is drawn in its line's colour and width (see `lines.json`); a piece's own `color` wins. Hidden track and
  tunnels are dashed and fainter, and nothing else is dashed; a tunnel has a portal at each end, and a train on hidden
  track or in a tunnel is shown faded and says so ("…, train 4472, in a tunnel"). West is on the left. A panel keeps at least 40 px a column, so on a phone a wide
  panel scrolls sideways inside its own box and the page does not.
- **An occupied block** glows amber behind its track (`display.occupiedColor`, default `#F2B230`; `occupiedStyle` `fill`
  or `outline`); a block whose state is not known glows grey. A block's train tag shows on its first piece. **Detector
  ticks**, small marks across the track, show where two blocks meet when at least one has a sensor.
- **A turnout** is drawn by its gap: the toe and the set leg run through unbroken, and the other leg stops short of the
  junction (drawn as `display.unsetLeg` says: `dim`, `hide`, `show`); both legs stop short while it is not known. Its
  number sits in a white circle beside it, never on a line, rimmed darker when thrown; **Turnout numbers** on Run trains
  hides or shows them on this device. A tap on the turnout or its number throws or closes it, and it says "changing" until
  the server reports the move, as the Status chip does. **A set route** is not recoloured: its turnouts show the path.
- **Controls.** A turnout button is lit (filled) when its turnout is where its `litWhen` says. A button is on when every
  turnout it sets on is there; a press sends its turnouts one at a time, then the buttons it sets on or off, each turnout
  once. A route button sets its route and shows set, setting or not set. A link opens its panel. A signal shows its aspect
  in words.
- **Tap any track** to see where a train there would go, both ways, following the turnouts as they lie: the path glows
  faintly, and a sentence under the plan says where each way ends (round and back here, at a turnout set against it, at
  a turnout whose position is not known, at a buffer stop, or at the end of the drawn track). It follows the turnouts as
  they move. Tap the same track again, or **Clear**, to hide it.
- **Tap a train** (its tag on the plan) to drive it: the first throttle on Run trains lets go of its loco and takes the
  train's. A tag that is a loco's id drives that loco; a train's id drives its first loco. A tag that names neither is
  drawn but is not a button ("Train 9F, no loco to drive").
- **Tag a train in block X**, beside that sentence for track in a block, opens the block's form: its state, and
  **Train tag** (up to 12 characters) with **Set tag**, **Clear tag** and **Close**.
- Every piece names itself for a screen reader ("Turnout t1, closed", "Block B, occupied, train 4472"), and every tap
  target is at least 44 px. While the link to the server is down, every piece reads "not known" and a tap sends nothing.
- **Zoom**: **Fit** shows the whole drawing, **Width** fits it across, and **−**/**+** step the size; each device keeps the
  choice for each panel. The whole-layout drawing on Status has the same bar. On a phone there is no zoom bar: the panel
  is at its own size and scrolls in its box.
- **Edit panel** beside **Full screen** opens the shown panel in the editor (see [Editing a panel](#editing-a-panel)).

### Editing a panel

**Panels**, in the sidebar after Accessories, lists each drawing with its picture and size, with **Edit** and **Add a
panel**; **Edit panel** on Run trains opens the one shown. The editor draws the panel as Run trains does, over a grid, and
saves every change as it is made: the server's checker has the last word, and a refused save shows its words with the
drawing kept.

- **The bar**: a button per panel to move between them, then the tools (**Select and move**, **Draw track**, **Paint
  blocks**, **Trace a route**, **Erase**), **Undo**, **Redo** (up to 100 steps), zoom **−**/**+** and **Fit**, **Grid
  dots** (hide or show the dots; kept on this device) and **Full screen**, which fills the browser window with the editor
  (the button again, or Escape with nothing picked, leaves it).
- **Select and move**: press any piece and drag it; the pieces show where they will land, and a hand shows over a piece.
  **Shift** adds a piece to the pick, and dragging from empty grid draws a box that picks every piece in it. With several
  picked, the fields they share change together. The arrow keys nudge the pick; Cmd/Ctrl+A picks everything.
- **Pieces**, on the left: the layout's turnouts, blocks, signals and routes that no panel shows yet, then every kind of
  piece. Drag one onto the drawing at its own size, or pick it and press the drawing (**Place at column**, **Place at
  row** and **Place here** do the same from the keyboard).
- **The picked piece's fields**, on the right, depend on its type: a track piece's line, block, hidden and style; a
  turnout's turnout; what a button, light or switch works. Lights, switches, buttons and routes show a **Label** under
  them: the name of what they work, unless their own Label is filled in. Colours are chosen from a picker.
- **Plan check** lists what the drawing may be missing (pieces outside the grid, track that ends at nothing, a turnout
  that names no turnout, track with no line, two track pieces in one cell). It starts folded, with a count and an amber
  lamp; tapping a line picks its piece. It is advice and never stops a save.
- On a phone the page does not scroll sideways: the drawing scrolls in its own box, and every tool is at least 44 px.

### Plan settings

**Plan settings** (under **The plan** on Settings) sets how every panel shows the railway:

- **How the plan shows the railway**: an occupied block's colour and whether it is shown as a fill or an outline; a
  turnout's unset leg (dimmed, hidden or shown); whether
  numbers are shown on the plan; and the **whole-layout drawing**. Each can be left at its default, which is kept as
  nothing in `railway.json`. **Save** sends them together; the checker's words are shown in full if it refuses.
- **Lines**: the three built-in lines (Main line, Main line 2, Yard) are always there. **Change** gives a built-in line
  this layout's own colour, width or name, under the same id; removing that change brings the built-in back. **Add a line**
  makes a new one. Every piece of track on that line is redrawn at once.
- **Numbers on the plan**: a turnout shows its id under its disc, a block above its first piece, a signal beside its post.
  Each turnout, block and signal has **Show on the plan** (the layout's choice, show or hide), which wins over the layout's.

### The whole layout

A panel chosen as the **whole-layout drawing** in Plan settings is shown live at the top of Status, fitted to the page,
with **Open on Run trains**. It is the first tab on Run trains, which opens on it. Renaming the panel keeps the choice;
removing it is refused while it is chosen.

### Routes from the plan

The panels say how the track joins: within a panel, each leg meets the leg facing it in the next cell; between panels, track
that runs into a **link** joins the track on the other panel that runs into a link back (in order, row then column, when
there are several). A terminator is a buffer.

- **Trace on a panel** (on a route's page): choose a panel, tap where the route starts, then where it ends. The ways
  between them are listed, shortest first, with the turnouts each sets and the blocks it passes, and the chosen way is
  drawn on the panel. **Use this way** makes its turnouts the route's steps, and fills a blank From and To with the first
  and last blocks. Tap the start again to start over. A way through a turnout piece that names no turnout says so.
- **A set route shows by its turnouts** on every panel that draws it: each turnout's unset leg stops short of the
  junction, so the gaps show the path. The route is not recoloured; its button on the plan gets a dark outline while set.
- **Setting it would** (on a route's page) says, live, which turnouts setting the route as typed would move, which are
  already its way, and which set routes it would unset. **Clashes** lists every other route that needs one of its turnouts
  the other way. A yard's routes clash by design, so the layout check does not warn about them.
- **Suggest routes from the plan** (on Routes) lists, by panel, each way between two ends of track (a buffer, a loose end,
  or a yard's throat where it joins another panel) that passes a turnout and that no route sets yet, named for the blocks
  at its ends. **Show** draws it; **Add this route** adds it; **Add all** adds them all in one edit.

### Signal systems

**Signal systems** (on Accessories → Signals, and beside a signal's system) lists the layout's signal systems and rule books.

- **A signal system** is edited in the browser: its heads, each with its lamps, then its aspects in order, each setting every
  lamp **off**, **on** or **flashing**. Each aspect is drawn as it would look (a flashing lamp has a dashed ring and an F) and
  said in words ("top: yellow flashing"). **Up** and **Down** set the order. A blank or repeated name stops Save and says why.
  **Try it** holds a signal that uses the system at a chosen aspect, as saved; **Let it go** gives it back. A signal on a
  signal system shows what it is held at; a rule-book signal can only read signals that are themselves on rule books.
- **A rule book** (aspects, patterns and the rule that picks each aspect) opens as its text. Save sends it whole; a book the
  server cannot read is refused with its reasons, and the text stays as typed. Below the text, **Add a pattern** writes a
  common pattern for you: a **Block signal** (block ahead occupied; next signal at stop; otherwise) or a **Signal at a
  turnout** (its position not known; normal or thrown, each with the way ahead occupied, the next signal at stop, or
  otherwise). Choose the aspect for each case, see the text it adds, and **Add to the text**; nothing changes until Save.
  **What each pattern shows** lists every case of each pattern with the aspect it gives, the cases no rule covers and the
  rules never reached.
- **Joining heads**: on a saved signal's page, **Join heads** makes another signal's heads this one's, after its own (a name
  it already has gets -2), and removes the other, in one step. The server refuses it if another signal's rules read the one
  removed, and says so. A joined head whose name the signal's system does not use stays dark until the system names it,
  and the page says which before you join.
- **Yard signals from the import**: a DCCPanelController file's turnouts named Yard Signal ("Track 2 - Exit East - Red",
  one per lamp) are noticed. **Make them signals** turns each name's turnouts into one signal with a lamp per colour on
  those addresses, and adds the signal system for its colours if the layout lacks it (yard-red-green: Clear and Stop;
  a yellow adds Approach). Lamps a signal already drives, and turnouts already on the layout, are left as they are, and it
  says so. **Keep them as turnouts** puts them back. A yard signal has no rules: it starts as its lamps were and is set by
  hand (hold it at an aspect).

### What a signal protects

A signal drawn on a panel governs trains travelling the way it faces (its rotation: 90° is eastbound). It stands on the track
piece in its own cell, else on the track beside it (drawn on the track's right, then its left), and that track must run the
way it faces. Put a signal at the end of the block it leaves.

On a signal's page, **From the plan** says where it stands and what it protects, walking the track ahead: the next block, or
at a facing turnout the block each way leads to, and the next signal facing the same way (along each way). What could not
be worked out is listed: track that ends, another facing turnout first, no next signal. Where the plan differs from the
signal's rules, each slot is listed. **Use these** fills its rules from the plan: the first pattern of its rule book that takes
a block and a signal (or a turnout, two blocks and two signals), slots filled in order. Then save the form.

### Connected throttles, Connect a phone, and throttle looks

- **Connected throttles** (on Connections) lists every throttle connected now (each phone, and each throttle open in a
  browser) with the locos it drives. **End** asks, then ends that throttle's session: its locos stop unless another
  throttle drives them. The phone does not quietly come back: it says it was ended, lets go of its loco, and opens a new
  session only when its user picks a loco again.
- **Connect a phone** (on Connections) shows two QR codes to scan with a phone's camera: **Throttle — for drivers** opens
  the throttle app on the throttle port, signed in with the throttle token (never the main one), and **Full app** opens
  this app signed in as this browser is. The codes show only while the panel is open, and it says why: **the code is the
  token**, so anyone who scans it can do what it allows. With several network addresses, **Address** picks the one the
  phone's network can reach. A server listening only on this computer says so, and how to start it on all addresses
  (`--port 8080`, which puts the throttle port on 8081, or `--urls http://0.0.0.0:8080 --throttle-urls http://0.0.0.0:8081`:
  `--urls` alone turns the throttle port off). With no throttle port, or one on this computer only, only the full app's
  code is shown, and the panel says which and how to change it.
- **Throttle looks** (on Settings) lists the two built-in looks and the layout's own. **Add a look**, or a look's **Edit**,
  opens its page: its name, the cab it is built on (Simple or Diesel), a diesel's notches and brake rate, and which controls
  it shows (Stop always). A phone using a look that is removed goes back to Simple.

### End-to-end tests

`scripts/test.sh --e2e` runs the web app in a real browser against a real `dcc-server` on the simulator: signing in, a
turnout thrown in one browser and seen in another, a wrong token, deep links, stopping and restarting the server, the
power and Stop all, and a phone-sized screen; and the Status board: its areas, a search kept in the address, a route set in
one browser seen in another, a block occupied and a connection faulted through the simulator, the attention switch, reset
all turnouts; defining the layout: the demo's sensors, turnouts, blocks, signals and routes added through the forms to a
folder holding only its settings, connections, locos and rule book, and read back through the API as equal to the sample
files, a turnout renamed in the routes and signals that name it, a block removal the checker refuses, a signal's live
"why" panel, and a ladder grid of 12 routes; and, at phone width, the Accessories list, the turnout and signal forms,
the Routes page with its grid, and a generated layout of 300 turnouts in 10 areas and the chips with the longest words,
which must not make the page scroll sideways and must each be at least 44 px tall; and, on a desktop, that no name on the demo board is cut short;
and Phase 1's end: on a server keeping two layouts, the demo rebuilt from its rule book and signal system alone in an empty
layout switched to from the browser (its settings, connections, locos with their functions, accessories and routes, all
through the forms) and read back through the API as equal to the sample files, a switch in one browser followed by
another, and a layout that fails its check shown with its problem; a loco's picture kept across a reload, the roster
narrowed by search and tag, a connection test, the log saying a turnout was thrown by the web app, a practice link dropped
and coming back, and every page of the roster, connections, settings and layouts at phone width; and the throttle, in phone-sized
windows: two windows driving two locos, one loco in two windows moving together, a closed window's loco stopped by the
server within 6 seconds, and the loco and look remembered across a reload; and Phase 2's end, on the throttle port with its
own token: the throttle app driving a loco and installable to the home screen (its manifest, icons and Apple tags), a
scanned link opening it signed in, two phones driving two locos, a phone that goes offline letting its loco stop within 6
seconds and saying why when it wakes, one loco on two phones moving together, the throttle port refusing a config edit,
and Connect a phone on a server that only this computer can reach; and Plan settings: a whole-layout drawing chosen and shown on Status, a line's colour changed and the panels redrawn, numbers on the plan hidden, and the page at phone width; and routes from the plan: a route traced on the main line, saved and set (with no route line drawn on Run trains), a suggested route added, and the route page at phone width; and a signal's rules proposed from where it is drawn, used and saved, and its page at phone width; and a three-lamp signal system with a flashing yellow defined, tried on a signal and shown on a panel, and its page at phone width; and ChelseaAndBalmain's Yard Signal turnouts made signals by the import, and Trevor's JMRI panel file imported with its Layout Editor drawing shown on Run trains, a guided Block signal pattern added to a rule book with its table, and one signal's heads joined into another; and a car added, a train built by dragging and with buttons, a block tagged with a train, and a train's page at phone width; and Run trains as a grid whose throttle lines up with the plan and which is one column under 1100 px; and the phone throttle's dial, its way in the header and Reverse / Stop / Forward; and a style picked on the throttle app. Each run builds the server and publishes the web app and the throttle app into its own folder
under the system temp directory (removed when the run ends), and starts each server on a free port of `127.0.0.1`, on a
copy of the demo layout with a name of its own, which it checks through the API before a test starts. One test freezes
the server (SIGSTOP, then SIGCONT) to check that a server that goes silent is noticed within the 12 seconds; on Windows
that test is skipped.

The tests run only when `DCC_E2E=1` is set, which `scripts/test.sh --e2e` does. Without it they are skipped with a
message, so `dotnet test DCCRailway.sln` on its own needs no browser.

The tests need Google Chrome installed: they drive it through Playwright, headless, and do not download a browser of
their own. Set `DCC_E2E_BROWSER_CHANNEL` to use another Playwright channel, such as `msedge` or `chrome-beta`.
Screenshots of the sign-in page and of the Status board (desktop and phone, the demo layout, the 300-turnout layout at
phone width) are written to `test/DCCRailway.Web.E2E/screenshots/`, which git ignores.

The browser tests also check the look. They compare key pages, in each built-in style, with reference images in
`test/DCCRailway.Web.E2E/baselines/<system>/`, and a few in dark mode too. A difference fails the test and writes the new screenshot and a diff
image (the changed pixels in red) to `test/DCCRailway.Web.E2E/screenshots/`. When a change to the look is meant, run
`scripts/test.sh --update-screenshots`, look at the new images, and commit them. Fonts render differently on each
system, so each keeps its own images; a system with no folder of its own (only `mac` exists today) skips the comparison.
