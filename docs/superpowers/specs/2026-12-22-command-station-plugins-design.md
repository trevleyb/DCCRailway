# Command station plugins: own settings, own screen, own endpoints

Date: 2026-12-22. Status: proposed (awaiting Trevor's approval). Builds on the web app design
(`2026-12-14-web-app-design.md`); slots in before Phase 8C.

## Intent

Each command station (NCE, the Simulator, and later others) is its own plugin, as in Trevor's original design. Today
only the server half is: the plugins declare what they offer, but their settings are a shared shape (`adapter`,
`pollers`, a loose `options` dictionary) that no plugin owns, and the web app draws one form for every kind.

The point is **separation of concerns and flexibility**: no command station is held to a minimum shared definition,
and none has to support the widest set of settings. Each plugin owns:

- **its settings**: their shape, their defaults, their checks, and how they are stored in `railway.json`;
- **its screen**: the connection page in the web app for that kind of command station;
- **its own operations**: optional endpoints for things only it can do.

What every command station does (throttle, accessories, power, programming, sensors) stays on the shared service
interfaces it already implements. The shared parts of a connection stay shared: its id, which plugin, the note, and
"stop trains when this connection drops".

The first plugin-only operation is NCE's **"find the cabs and AIUs on the cab bus"**, wanted on the NCE connection's
Add and Edit pages.

## Goals

1. A plugin defines its own settings type, stored as the connection's `settings` object in `railway.json` and checked by
   the plugin (problems shown on the connection's page and by `dcc config check`).
2. A plugin has a browser-side part with its own connection screen; the web app shows it inside the common connection
   page (id, plugin, note, stop-on-disconnect, Test, Save, Remove stay common).
3. A plugin may add its own endpoints, under its own prefix, for a saved connection and for unsaved settings.
4. NCE: the NCE screen, and "Find devices on the cab bus" listing each cab address in use with what it is and, for a
   cab, the loco it is running.
5. The Simulator gets its own screen too (its few settings), and a pretend cab bus so the screen can be shown and tested
   without hardware.

## Non-goals

- Loading plugins at run time. Each plugin is built in; a new command station means a rebuild and redeploy (Trevor:
  "this is not about deployment").
- A third-party plugin API with versioning guarantees.
- Clearing a cab from the command station's list ("purge"), changing a USB board's cab address, or any other write to
  command-station memory.
- Watching the cab bus continuously (that is the packet analyser, Phase 9).

## Anti-goals

- A lowest-common-denominator settings form that every plugin must fit.
- A railway file written by this version that an older file can't be loaded from: existing `railway.json` files with
  `adapter`, `pollers` and `options` keep loading unchanged.
- NCE code (serial ports, binary commands) reaching the browser, or the server knowing NCE by name outside the NCE
  plugin.

## Approaches considered

- **A. Each command station its own plugin, with its own settings, screen and endpoints (chosen by Trevor).** Most
  freedom; each plugin carries its own wiring, with a shared fallback screen for a plugin that has none.
- B. Plugins describe their settings and operations as data, drawn by one generic form. No web change per plugin, but
  every screen looks alike: the opposite of the point.
- C. A shared operations contract with per-plugin screens on top. Rejected for A: it still forces a common shape on
  operations.

How the browser gets a plugin's screen: **built in** (the web app references each plugin's browser part at build time).
Drop-in loading at run time was considered and rejected: much more complex in a browser app, and not needed.

## Design

### Parts of a plugin

Each plugin becomes up to three projects:

| Project | Runs in | Holds |
|---|---|---|
| `DCCRailway.Controller.NCE` (exists) | server | the connection, adapters, binary commands, its endpoints |
| `DCCRailway.Controller.NCE.Api` (new) | both | its settings record and its endpoints' request and reply records; no I/O |
| `DCCRailway.Controller.NCE.Web` (new) | browser | its connection screen and the typed calls to its endpoints (Razor class library) |

The same for the Simulator (`DCCRailway.Controller.Virtual`, `.Api`, `.Web`). The server references the plugin and its
`.Api`; the web app references `.Api` and `.Web`. Nothing in `DCCRailway.Server`, `DCCRailway.Service` or
`DCCRailway.Web` names NCE.

### Settings

- `ConnectionConfig` gains `Settings`: a JSON object owned by the plugin (kept as raw JSON in the shared record, so the
  shared projects need no plugin types).
- The plugin declares its settings type on its attribute (`[ConnectionPlugin("NCE", Settings = typeof(NceSettings))]`).
  The settings record implements a small interface: `Problems()`, giving plain-language problems ("choose the serial
  port the NCE USB board is on").
- **Existing files:** when `settings` is absent, the plugin builds its settings from the old `adapter`, `pollers` and
  `options` fields. A connection saved by this version is written with `settings` only. The old fields stay readable
  indefinitely.
- What goes in NCE's settings is the NCE plugin's business: today's port, speed, timeout, adapter type and AIU pollers,
  plus anything NCE-only later (for example which system is behind a USB board).
- `ConfigValidator` asks the plugin to check its settings; `dcc config check` reports the problems as now.

### Screens

- The common connection page (`ConnectionItem`) keeps the shared fields and buttons. Below them it shows the screen
  registered for the chosen plugin, through a registry the web app fills at start (each `.Web` part registers
  `plugin name → component`). Changing the plugin on an unsaved connection swaps the screen and starts its settings
  from the plugin's defaults.
- A plugin with no screen gets today's generic fields (a fallback, so nothing breaks).
- A plugin screen edits its own settings record and hands back the JSON; it may also show its own panels (such as the
  NCE devices list) beside the settings.

### Plugin endpoints

- A plugin may implement `IConnectionEndpoints` (in the plugin's server project): `Map(group)`. The server maps every
  plugin's group at start, under `/api/connections/{id}/<plugin>/…` for a saved connection, and
  `/api/plugins/<plugin>/…` for unsaved settings (the Add page).
- For `{id}`: the handler gets that live connection. Unknown id: 404. Another plugin's connection: 404. Not connected:
  409 "connect '{id}' first".
- For unsaved settings: the body carries the settings. If a live connection already uses the same port, the call is
  refused with "'{id}' is using that port: use it from its own page". Otherwise a temporary link is opened, used and
  closed, as "Test these settings" does today.
- They are main-port only (refused on the throttle port), and appear in the OpenAPI document.

### NCE: Find devices on the cab bus

The command station keeps a 256-byte page for each cab address 1 to 63. Byte 101 of a page records whether the address
has answered since the command station started, and what it is:

| Byte 101 (bits 7 and 0) | Shown as |
|---|---|
| 0, 0 | cab with a display (ProCab, PowerCab) |
| 0, 1 | cab without a display (Cab04, Cab06) |
| 1, 0 | computer interface (USB board, serial) |
| 1, 1 | AIU (auxiliary input unit) |

Bit 1 set means it has answered. For a cab, bytes 32 to 37 give the loco it is running: speed (32), address (33 and
34; long when bits 7 and 6 of 33 are set, address = (b33 & 0x3F) × 256 + b34), direction (35, bit 2 set = forward),
functions (36 and 37). For an AIU, command `0x9B <cab>` gives its 14 inputs (active low).

How the pages are read depends on the link, found from `0xAA` (version):

- **Serial to a PowerPro:** `0x9D` (one byte) or `0x8F` (16 bytes) at `0x8800 + cab × 0x100 + offset`.
- **USB board 7.3.x with memory access** (PowerCab or SB 1.65, "all systems"): `0xB3 <cab> <offset>` sets the pointer,
  then `0xB5 <n>` reads 1, 2 or 4 bytes.
- **USB board on a PowerCab or SB3 with 1.28 firmware** (versions 7.3.0, 7.3.4, 7.3.5): no memory access. Said plainly:
  "this PowerCab's firmware (1.28) can't list its cab bus: version 1.65 or later can".
- **USB board on a PowerPro** (7.3.6): the USB manual says no command-station memory access but lists `0xB3`–`0xB5`;
  tried, and if refused ('0') said plainly. To be confirmed on hardware.

The result lists the addresses in use, in order: address, kind, and for a cab its loco, speed and direction; for an
AIU its inputs that are on. The computer interface the app is using is marked "this computer" where its address is known (a USB board on a
PowerCab is always cab 3). A scan reads at most 63
one-byte flags plus details for the addresses in use, queued with the connection's other commands (trains keep
running); it takes a few seconds.

Endpoints: `GET /api/connections/{id}/nce/cab-bus` and `POST /api/plugins/nce/cab-bus` (body: the NCE settings).

### Simulator

The Simulator screen shows its settings (programming delay and the like). It has its own pretend cab bus (two cabs, one
AIU, and itself as the computer), at `GET /api/connections/{id}/simulator/cab-bus`, so a devices panel and the browser
tests work without hardware. Its reply shape is the Simulator's own, not shared with NCE.

## Testing

- Settings: each plugin's settings round-trip; an old-style connection loads into the plugin's settings and saves as
  `settings`; problems are reported by `dcc config check`.
- NCE cab bus: against the existing scripted adapter, one test per link kind (serial `0x8F`/`0x9D`, USB `0xB3`/`0xB5`,
  1.28 firmware refused, '0' reply refused), decoding of each kind, a long and short loco address, AIU inputs.
- Endpoints: 404/409 rules, the port-in-use refusal, throttle port refusal, OpenAPI.
- Web: the plugin screen is chosen by plugin; the fallback for an unknown plugin; switching plugin on Add.
- Browser test: add a Simulator connection, find its devices, see the list.
- Hardware check (Trevor, with the PowerCab and test board): the cab bus list on a PowerCab 1.65 over USB.

## Left to the builder

- Names and placement inside each project, the registry's shape, and how the screen hands back its settings.
- The exact layout of the devices list (the existing editing look and table styles apply).
- Whether a scan reads one byte per address or a few bytes at once, within the commands listed above.
