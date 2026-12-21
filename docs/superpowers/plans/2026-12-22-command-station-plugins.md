# Command Station Plugins Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Each command station plugin owns its settings, its connection screen and its own endpoints; NCE's first own operation lists the cabs and AIUs on the cab bus.

**Architecture:** Each plugin gains a browser-safe `.Api` project (its settings record and endpoint records) and a `.Web` Razor class library (its screen and devices panel). Settings live in the connection's `settings` JSON object, read by the plugin (old `adapter`/`pollers`/`options` still read when `settings` is absent). The server maps each plugin's optional endpoints under its own route; the web app shows the screen registered for the chosen plugin inside the common connection page.

**Tech Stack:** .NET 11, ASP.NET Core minimal APIs, Blazor WebAssembly with Radzen, NUnit, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-22-command-station-plugins-design.md`

## Global Constraints

- `DCCRailway.Server`, `DCCRailway.Service`, `DCCRailway.Web` and `DCCRailway.Client` never name NCE or the Simulator (no plugin types, no plugin route strings); only `DCCRailway.Server.csproj` and `DCCRailway.Web.Wasm.csproj` reference plugin projects, plus test projects.
- Existing `railway.json` files with `adapter`, `pollers` and `options` keep loading and running unchanged; a connection saved from a plugin screen is written with `settings` only (old fields absent).
- Nothing writes to command-station memory: only the read commands `0xAA`, `0x9D`, `0x8F`, `0xB3`/`0xB5` (the pointer is not a write to memory), `0x9B`.
- JMRI is GPL: its code is never copied; only protocol facts (opcodes, offsets) are used.
- Every user-facing message is plain language; refusals use the exact wording in this plan.
- Plugin endpoints are main-port only: the throttle port answers 403 `not available on the throttle port`.
- `dotnet` needs `export PATH=$HOME/.dotnet:$PATH`; run `dotnet test … < /dev/null`.

## Review Focus

- **An old NCE connection edited on the new screen and saved:** every value survives (port, speed, answer time, adapter type, each AIU poll, `aiuAllowedCabs`). Test: Task 5, `Editing_an_old_style_nce_connection_keeps_every_value`.
- **A scan while trains run:** a throttle command sent during a scan goes out before the scan ends (each read is its own queue item). Test: Task 3, `A_scan_lets_other_commands_through`.
- **"Find devices" on the Add page for the port a live connection holds:** refused, the port is not opened a second time. Test: Task 4, `An_unsaved_scan_on_a_port_in_use_is_refused`.
- **A cut-short answer from the command station mid-scan:** the scan fails with a plain message naming the cab address; the connection keeps working. Test: Task 3, `A_cut_short_answer_fails_the_scan_plainly`.
- **`settings` of the wrong shape in `railway.json`** (a misspelt type, a string for a number): a plain problem against that connection from `dcc config check` and the editor; other connections still start. Test: Task 1, `Malformed_settings_are_a_problem_not_a_crash`.

---

### Task 1: Plugin-owned settings

**Files:**
- Create: `src/DCCRailway.Api/Controller/Connections/Config/IConnectionSettings.cs`
- Modify: `src/DCCRailway.Api/Controller/Connections/Config/ConnectionConfig.cs` (add `Settings`)
- Modify: `src/DCCRailway.Controller/Connections/Plugins/ConnectionPluginAttribute.cs`, `ConnectionPluginRegistry.cs` (`PluginInfo.SettingsType`, `Settings(config)`)
- Modify: `src/DCCRailway.Controller/Connections/ConnectionBase.cs` (answer time from settings)
- Create: `src/DCCRailway.Controller.NCE.Api/` (csproj referencing `DCCRailway.Api` only; `NceSettings.cs`, `NceAiuPoll.cs`)
- Create: `src/DCCRailway.Controller.Virtual.Api/` (csproj referencing `DCCRailway.Api` only; `SimulatorSettings.cs`)
- Modify: `NceFactories.cs`, `NceConnection.cs` (read `NceSettings`), `SimulatorFactory.cs`, `SimulatorConnection.cs` (read `SimulatorSettings`)
- Modify: `src/DCCRailway.Service/Config/ConfigValidator.cs` (plugin problems and warnings; the NCE timeout and AIU-over-USB rules move into `NceSettings`), `ConfigCompare.cs` (compare `Settings` too)
- Modify: `src/DCCRailway.Server/Endpoints/SystemEndpoints.cs` (`HeldBy`/`SameSettings` use `Holds` and settings)
- Modify: `src/DCCRailway.Cli/Commands/ConfigCheckCommand.cs` (print `Summary`)
- Modify: `DCCRailway.sln` (add the two projects)
- Test: `test/DCCRailway.Service.Test/Plugins/ConnectionSettingsTests.cs`; additions to `ConfigTests.cs`, `test/DCCRailway.Server.Test/SystemEndpointTests.cs` (or wherever `HeldBy` is tested)

**Interfaces:**
- Produces (namespace `DCCRailway.Controller.Connections.Config`):
  ```csharp
  public interface IConnectionSettings {
      IReadOnlyList<string> Problems();      // stop the connection from starting; plain language
      IReadOnlyList<string> Warnings();
      string? Holds { get; }                 // the device held exclusively (a serial port), compared ignoring case; null for none
      string Summary { get; }                // one line for `dcc config check`, e.g. "NCEUSBSerial /dev/ttyUSB0 at 9600 baud"
      TimeSpan AnswerTime { get; }           // how long one command may take to answer
  }
  public interface IConnectionSettings<TSelf> : IConnectionSettings where TSelf : IConnectionSettings<TSelf> {
      static abstract TSelf Read(ConnectionConfig config);   // `settings` when present, else from adapter/pollers/options; FormatException on bad JSON
  }
  ```
- `ConnectionConfig.Settings : JsonElement?` (JSON `settings`, omitted when null).
- `ConnectionPluginAttribute.Settings : Type?`; `PluginInfo.SettingsType : Type?`; `ConnectionPluginRegistry.Settings(ConnectionConfig config) : IConnectionSettings?` (null for a plugin with no settings type; throws `FormatException` with the JSON error for bad `settings`; `ArgumentException` for an unknown plugin).
- `NceSettings` (namespace `DCCRailway.Controller.NCE.Api`), JSON camelCase: `Adapter` (default `"NCEUSBSerial"`), `Port`, `Baud` (9600), `TimeoutMs` (2000), `Aiu : IReadOnlyList<NceAiuPoll>`, `AiuAllowedCabs : IReadOnlyList<int>?`; `NceAiuPoll(int Cab, int IntervalMs = 250)`. Constants `NceSettings.UsbSerial = "NCEUSBSerial"`, `NceSettings.Serial = "NCESerial"`. Old fields map: `adapter.*` → same names; each poller of type `AIU` → `Aiu`; option `aiuAllowedCabs` (comma list) → `AiuAllowedCabs`.
- `SimulatorSettings` (namespace `DCCRailway.Controller.Virtual.Api`): `ThrowDelayMs`, `MomentumMsPerStep`, `ProgrammingDelayMs` (int, default 0), `RandomSensors` (string?, `"cab:pin,cab:pin"`); old options of the same names (case-insensitive) map across. `Holds` null; `AnswerTime` 2 s.

- [ ] **Step 1: Write the failing tests** (`ConnectionSettingsTests`)

```csharp
[Test] public void An_old_style_nce_connection_reads_into_its_settings() {
    var config = new ConnectionConfig { Id = "pc", Plugin = "NCEPowerCab",
        Adapter = new AdapterConfig { Type = "NCEUSBSerial", Port = "/dev/ttyUSB0", Baud = 19200, TimeoutMs = 3000 },
        Pollers = [new PollerConfig { Type = "AIU", Cab = 8, IntervalMs = 500 }],
        Options = new Dictionary<string, string> { ["aiuAllowedCabs"] = "8,9" } };
    var s = NceSettings.Read(config);
    Assert.That((s.Adapter, s.Port, s.Baud, s.TimeoutMs), Is.EqualTo(("NCEUSBSerial", "/dev/ttyUSB0", 19200, 3000)));
    Assert.That(s.Aiu, Is.EqualTo(new[] { new NceAiuPoll(8, 500) }));
    Assert.That(s.AiuAllowedCabs, Is.EqualTo(new[] { 8, 9 }));
    Assert.That((s.Holds, s.AnswerTime), Is.EqualTo(("/dev/ttyUSB0", TimeSpan.FromSeconds(3))));
}
[Test] public void Settings_win_over_the_old_fields()            // settings {"port":"COM3"} and adapter.port "COM9" → Port "COM3"
[Test] public void Nce_settings_round_trip_through_json()          // SerializeToElement(ApiJson.Options) → Read → equal (records compare lists by value: implement Equals or compare fields)
[Test] public void Nce_problems_are_plain()                        // no port → "choose the port the NCE adapter is on"; timeoutMs 0 → "the answer time must be more than 0 ms, got 0"; adapter "X" → "unknown NCE adapter 'X' (NCEUSBSerial or NCESerial)"
[Test] public void An_aiu_over_usb_without_allowed_cabs_warns()     // warning "AIU over USB: set the cab numbers your USB interface allows"
[Test] public void Old_simulator_options_read_into_its_settings()   // options programmingDelayMs "40", ThrowDelayMs "5" → 40, 5
[Test] public void Malformed_settings_are_a_problem_not_a_crash()   // railway with an NCE connection whose settings is {"baud":"fast"} and a Simulator connection:
    // ConfigValidator reports one error starting "connection 'pc': settings: " for 'pc'; the service starts and 'sim' is connected
```

Also in `ConfigTests`: `A_connection_saved_with_settings_loads_and_runs` (Simulator with `"settings": {"programmingDelayMs": 30}` loads; its programming reads take ≥ 30 ms per CV, via the existing simulator programming seam). In the server tests: `A_port_given_in_settings_is_said_held` (`/api/connections/test` with an NCE body using `settings.port` equal to a running connection's port answers `Not tested: the port is in use by connection '…'`).

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~ConnectionSettingsTests" < /dev/null`
Expected: build errors (`NceSettings` not defined).

- [ ] **Step 3: Implement** the interfaces above. `ConnectionBase` takes its answer time from the plugin's settings (subclasses pass `settings.AnswerTime`), not `config.Adapter`. `NceAdapters.Resolve` and `NceConnection` read only `NceSettings`; `SimulatorConnection` reads only `SimulatorSettings`. `ConfigValidator` calls `registry.Settings(conn)`: a `FormatException` → error `connection '{id}': settings: {message}`; each problem → error `connection '{id}': {problem}`; each warning → warning `connection '{id}': {warning}`; the old adapter-timeout and AIU rules are deleted from the validator (now in `NceSettings`). `HeldBy` compares `Holds` (ignoring case); `SameSettings` compares plugin, id and the two settings records. `dcc config check` prints `Summary` where it printed the adapter and pollers.

- [ ] **Step 4: Run to verify they pass**, then the Service, Server and Controller suites (existing NCE and simulator tests must pass unchanged: they use the old fields).

Run: `./scripts/test.sh < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `plugins: each plugin owns its connection settings (old adapter, pollers and options still read)`

---

### Task 2: Plugin endpoints, and the Simulator's pretend cab bus

**Files:**
- Create: `src/DCCRailway.Controller/Connections/Plugins/IConnectionEndpoints.cs`, `IPluginConnections.cs`, `PluginRefusedException.cs` (Controller csproj gains `<FrameworkReference Include="Microsoft.AspNetCore.App"/>`)
- Modify: `ConnectionPluginAttribute.cs` (`Route`, `Endpoints`), `ConnectionPluginRegistry.cs` (`PluginInfo.Route`, `PluginInfo.EndpointsType`)
- Create: `src/DCCRailway.Server/Endpoints/PluginEndpoints.cs` (maps every plugin's endpoints; the exception filter); `src/DCCRailway.Service/Plugins/PluginConnections.cs` (implements `IPluginConnections`)
- Modify: `ServerHost.cs` (register `IPluginConnections`, call `PluginEndpoints.Map`), `CommandEndpoints.StatusOf` (`PluginRefusedException` → 409)
- Create: `src/DCCRailway.Controller.Virtual.Api/SimulatorCabBus.cs` (records); `src/DCCRailway.Controller.Virtual/Simulation/SimulatorEndpoints.cs`
- Test: `test/DCCRailway.Server.Test/PluginEndpointTests.cs`; `RequestBodyTests` expectations

**Interfaces:**
- Consumes: Task 1's `IConnectionSettings`, `ConnectionPluginRegistry.Settings`.
- Produces:
  ```csharp
  public interface IConnectionEndpoints {
      void MapConnection(RouteGroupBuilder group);   // group = /api/connections/{id}/<route>
      void MapUnsaved(RouteGroupBuilder group);      // group = /api/plugins/<route>
  }
  public interface IPluginConnections {
      IConnection Live(string id, string route);     // UnknownEntityException "no connection '{id}'" (unknown, or another plugin's);
                                                     // PluginRefusedException "connect '{id}' first" when not connected
      string? HeldBy(string? device);                // id of a running connection whose settings Hold that device (ignoring case); null
      ConnectionPluginRegistry Plugins { get; }
  }
  public sealed class PluginRefusedException(string message) : Exception(message);
  ```
  Attribute: `Route` (lower case, e.g. `"simulator"`, `"nce"`), `Endpoints : Type?` (implements `IConnectionEndpoints`, parameterless constructor). Two plugins may share a route and an endpoints type (NCEPowerCab and NCEPowerPro both use `"nce"`): map each route once.
- Simulator records (namespace `DCCRailway.Controller.Virtual.Api`): `SimulatorDevice(int Address, string Kind, bool ThisComputer, string? Loco, int? Speed, bool? Forward)`, `SimulatorCabBusReply(IReadOnlyList<SimulatorDevice> Devices)`. Endpoints: `GET {connection group}/cab-bus` and `POST {unsaved group}/cab-bus` (body `SimulatorSettings`), both answering the fixed list: 2 "cab with a display" running loco "3" at speed 0 forward; 3 "computer interface", this computer; 4 "cab without a display"; 8 "AIU".

- [ ] **Step 1: Write the failing tests** (`PluginEndpointTests`, using `ServerFixture` and its sample's simulator connection; if the sample has none, add one in the fixture copy)

```csharp
[Test] public async Task A_plugin_endpoint_answers_for_its_connection()   // GET /api/connections/<sim>/simulator/cab-bus → 200, 4 devices, address 8 is "AIU"
[Test] public async Task An_unknown_or_other_plugins_connection_is_404()  // /api/connections/nope/simulator/cab-bus → 404 "no connection 'nope'"
[Test] public async Task A_connection_not_connected_is_409_connect_first() // simulator connection stopped via the existing seam/disconnect → 409 "connect '<sim>' first"
[Test] public async Task The_unsaved_form_answers_without_a_connection()   // POST /api/plugins/simulator/cab-bus {} → 200, 4 devices
[Test] public async Task The_throttle_port_refuses_plugin_endpoints()      // both routes on the throttle port → 403
```
`RequestBodyTests`: add `post /api/plugins/simulator/cab-bus` → `SimulatorSettings` schema.

- [ ] **Step 2: Run to verify they fail** — `dotnet test test/DCCRailway.Server.Test --filter "FullyQualifiedName~PluginEndpointTests" < /dev/null`; expected 404s for every route.

- [ ] **Step 3: Implement.** `PluginEndpoints.Map(app, registry)`: for each distinct `(Route, EndpointsType)`, create the endpoints object, `MapConnection(app.MapGroup($"/api/connections/{{id}}/{route}"))` and `MapUnsaved(app.MapGroup($"/api/plugins/{route}"))`, each group with an endpoint filter turning exceptions via `CommandEndpoints.StatusOf` into `ApiResults.Problem`. `PluginConnections` resolves ids through `RailwayService` (its internal `ConnectionNamed`), checks the connection's plugin `Route` equals `route`, and its state is `Connected`.

- [ ] **Step 4: Run to verify they pass**, then `./scripts/test.sh < /dev/null`.

- [ ] **Step 5: Commit** `plugins: a plugin's own endpoints under its route; the simulator's pretend cab bus`

---

### Task 3: Reading the NCE cab bus

**Files:**
- Create: `src/DCCRailway.Controller.NCE/Actions/Commands/NCEReadMemory1.cs` (`0x9D hi lo` → 1 byte), `NCEReadMemory16.cs` (`0x8F hi lo` → 16 bytes), `NCEUsbMemoryPointer.cs` (`0xB3 cab offset` → `!`, `0` refused), `NCEUsbMemoryRead.cs` (`0xB5 n`, n ∈ {1,2,4} → n bytes)
- Create: `src/DCCRailway.Controller.NCE.Api/NceCabBus.cs` (records); `src/DCCRailway.Controller.NCE/Connections/NceCabBusReading.cs` (partial `NceConnection`)
- Test: `test/DCCRailway.Service.Test/NceCabBusTests.cs` (the `FakeAdapter` from `NceProgrammingTests`)

**Interfaces:**
- Produces (namespace `DCCRailway.Controller.NCE.Api`):
  ```csharp
  public sealed record NceCabLoco(int Address, bool Long, int Speed, bool Forward);
  public sealed record NceDevice(int Address, string Kind, bool ThisComputer, NceCabLoco? Loco, IReadOnlyList<int>? AiuInputsOn);
  public sealed record NceCabBusReply(string Link, IReadOnlyList<NceDevice> Devices);   // Link: "USB board 7.3.3" or "serial, version 6.2.1"
  public static class NceDeviceKinds { CabWithDisplay = "cab with a display", CabWithoutDisplay = "cab without a display",
                                       Computer = "computer interface", Aiu = "AIU" }
  ```
- `NceConnection.ReadCabBusAsync(CancellationToken ct) : Task<NceCabBusReply>`.

Facts (spec): per-cab page base `0x8800 + cab × 0x100` (serial); offsets: speed 32, address 33–34, flags 35 (bit 2 forward), functions 36–37, flags1 101. flags1 bit 1 = has answered; (bit 7, bit 0): (0,0) display cab, (0,1) no display, (1,0) computer, (1,1) AIU. Long address when `(b33 & 0xC0) == 0xC0`; address `(b33 & 0x3F) * 256 + b34`. AIU inputs from `0x9B cab` (existing `NCEAIURead`, `AiuDecoder`): 14 inputs, active low → list the input numbers (1–14) that are on.

Algorithm:
1. `0xAA` (existing `NCEStatusCmd`) → `(major, minor, x)`. USB adapter and `major == 7 && minor == 3`: if `x` ∈ {0, 4} → `PluginRefusedException("this PowerCab's firmware (1.28) can't list its cab bus: version 1.65 or later can")`; `x == 5` → the same with "SB3's". Otherwise read with `0xB3 cab offset` then `0xB5 n`. Serial adapter: read with `0x9D`/`0x8F` at the page address.
2. For each cab 2…63 (cab 1 is reserved): read flags1; skip when bit 1 is clear. For a cab kind read bytes 32–37 (USB: `0xB3 cab 32`, `0xB5 4`, `0xB5 2`; serial: `0x8F` at page + 32, use the first 6 bytes); for an AIU send `0x9B cab`.
3. `ThisComputer` = kind is computer, the link is USB, `x == 3` (PowerCab or Twin 1.65), and the address is 3.
4. Each command is its own `Queue.RunAsync` item. A `0` reply to `0xB3` → `PluginRefusedException("this command station does not let a computer read its cab list")`. A reply shorter than asked → `PluginRefusedException("the command station's answer for cab {n} was cut short: try again")`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public async Task Usb_on_a_powercab_165_lists_its_cabs_and_aius()
    // 0xAA → 7,3,3; flags1: cab 2 = 0x02 (display), 3 = 0x82 (computer), 8 = 0x83 (AIU), others 0x00;
    // cab 2 bytes 32..37 = 40, 0xC4, 0xD2, 0x04, 0, 0 → loco 1234 long, speed 40, forward; 0x9B 8 → inputs 1 and 3 on (active low)
    // reply devices: (2, display, false, loco(1234,true,40,true), null), (3, computer, true, null, null), (8, AIU, false, null, [1,3])
[Test] public async Task Serial_reads_the_command_station_memory()
    // NCESerial adapter; 0xAA → 6,2,1; cab 2's flags are read with 0x9D 0x8A 0x65 (0x8800 + 0x200 + 101); its loco with 0x8F 0x8A 0x20
[Test] public async Task A_powercab_on_128_firmware_is_told_it_needs_165()   // 0xAA → 7,3,0 → exact message; nothing else sent
[Test] public async Task A_refused_memory_read_is_said()                     // 0xB3 → '0' → exact message
[Test] public async Task A_short_address_in_reverse_decodes()                // b33 0x00, b34 3, flags 0x00 → (3, false, speed, false)
[Test] public async Task Addresses_never_heard_are_left_out()                // all flags1 0 → Devices empty
[Test] public async Task A_cut_short_answer_fails_the_scan_plainly()         // 0xB5 4 answers 2 bytes for cab 2 → message names cab 2; a speed command afterwards still works
[Test] public async Task A_scan_lets_other_commands_through()                // fake delays each reply 20 ms; start scan, then SetLocoSpeedAsync; the 0xA2 command is sent before the scan's last read
```

- [ ] **Step 2: Run to verify they fail** — `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~NceCabBusTests" < /dev/null`; expected build errors.
- [ ] **Step 3: Implement** the commands and `ReadCabBusAsync` as above.
- [ ] **Step 4: Run to verify they pass**; then the Service suite.
- [ ] **Step 5: Commit** `nce: read the cabs and AIUs on the cab bus from the command station's cab pages`

---

### Task 4: NCE endpoints

**Files:**
- Create: `src/DCCRailway.Controller.NCE/Connections/NceEndpoints.cs`; `src/DCCRailway.Controller.NCE.Api/NceCabBusRequest.cs`
- Modify: `NceFactories.cs` (both plugins: `Route = "nce"`, `Endpoints = typeof(NceEndpoints)`, `Settings = typeof(NceSettings)`)
- Test: `test/DCCRailway.Server.Test/NceEndpointTests.cs`; `RequestBodyTests`

**Interfaces:**
- Consumes: Task 2's `IConnectionEndpoints`, `IPluginConnections`; Task 3's `ReadCabBusAsync`.
- Produces: `GET /api/connections/{id}/nce/cab-bus` → `NceCabBusReply`; `POST /api/plugins/nce/cab-bus` body `NceCabBusRequest(string Plugin, NceSettings Settings)` → `NceCabBusReply`.
- Unsaved: `HeldBy(settings.Holds)` not null → `PluginRefusedException("'{id}' is using that port: use it from its own page")`. Settings with problems → `FormatException` (400) with the first problem. Otherwise create a temporary connection (`Id = "unsaved"`) through the registry, open it, scan, close it (always); open failure → `PluginRefusedException("could not open {port}: {reason}")`. One unsaved scan at a time server-wide: a second → `PluginRefusedException("a cab bus scan is already running")`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public async Task An_unsaved_scan_on_a_port_in_use_is_refused()
    // fixture railway with an NCE connection 'pc' on port "/dev/dcc-test-none" (running, retrying);
    // POST /api/plugins/nce/cab-bus {plugin:"NCEPowerCab", settings:{port:"/DEV/dcc-test-none"}} → 409 "'pc' is using that port: use it from its own page"
[Test] public async Task An_unsaved_scan_on_a_missing_port_says_so()         // port "/dev/dcc-test-missing" → 409 starting "could not open /dev/dcc-test-missing"
[Test] public async Task An_unsaved_scan_without_a_port_is_400()             // → 400 "choose the port the NCE adapter is on"
[Test] public async Task A_saved_nce_connection_not_connected_is_409()       // GET /api/connections/pc/nce/cab-bus → 409 "connect 'pc' first"
```

- [ ] **Step 2: Run to verify they fail** (404s).
- [ ] **Step 3: Implement** `NceEndpoints`.
- [ ] **Step 4: Run to verify they pass**; then the Server suite.
- [ ] **Step 5: Commit** `nce: find devices on the cab bus, for a saved connection and for the Add form`

---

### Task 5: Each plugin's connection screen

**Files:**
- Create: `src/DCCRailway.Web/Plugins/ConnectionScreens.cs` (registry), `src/DCCRailway.Web/Editing/PortPicker.razor` (the port list, "Look for ports again" and "Other…", moved out of `ConnectionFields`), `src/DCCRailway.Web/Editing/GenericConnectionFields.razor` (today's adapter/pollers part, the fallback)
- Modify: `src/DCCRailway.Web/Editing/ConnectionFields.razor` (id and kind of system only, then the plugin's screen or the fallback), `src/DCCRailway.Web/Pages/ConnectionItem.razor`
- Create: `src/DCCRailway.Controller.NCE.Web/` (Razor class library referencing `DCCRailway.Web` and `DCCRailway.Controller.NCE.Api`): `NceConnectionScreen.razor`, `NceScreens.cs`
- Create: `src/DCCRailway.Controller.Virtual.Web/` (same shape): `SimulatorConnectionScreen.razor`, `SimulatorScreens.cs`
- Modify: `src/DCCRailway.Web.Wasm/DCCRailway.Web.Wasm.csproj` and `Program.cs` (reference and register both); `DCCRailway.sln`; `test/DCCRailway.Web.Test/*.csproj` (reference both `.Web` projects) and its test host registration
- Test: `test/DCCRailway.Web.Test/ConnectionScreenTests.cs`; update `ConnectionFormTests`

**Interfaces:**
- Produces:
  ```csharp
  public sealed record ConnectionScreen(IReadOnlyList<string> Plugins, Type Settings, Type? Devices);
  public sealed class ConnectionScreens {                      // singleton in DI
      public ConnectionScreens Add(ConnectionScreen screen);
      public ConnectionScreen? For(string plugin);              // by name, ignoring case
  }
  ```
  A screen component (`Settings` and `Devices`) takes `[Parameter] ConnectionConfig Item`, `[Parameter] EventCallback<ConnectionConfig> ItemChanged`, `[Parameter] bool Saved` (Devices only: true when editing a saved connection). A settings screen hands back `Item with { Settings = <its settings as JSON in ApiJson.Options>, Adapter = null, Pollers = [], Options = empty }`.
- `NceScreens.Screen` = `new ConnectionScreen(["NCEPowerCab", "NCEPowerPro"], typeof(NceConnectionScreen), typeof(NceDevicesPanel))` (the panel arrives in Task 6; register it then). `SimulatorScreens.Screen` likewise for `["Simulator", "Virtual"]`.
- NCE screen fields: adapter (USB / serial), port (`PortPicker`), speed (baud), answer time (ms), AIU polls (cab, interval; add and remove rows), cab numbers the USB interface allows (comma list). Simulator screen: turnout move time (ms), momentum (ms per step), programming answer time (ms), random sensors (text).
- Changing the kind of system on an unsaved connection clears `Settings`, `Adapter`, `Pollers` and `Options`, so the new plugin's screen starts from its defaults.

- [ ] **Step 1: Write the failing tests** (bUnit)

```csharp
[Test] public void The_nce_screen_shows_for_an_nce_connection()       // label "Cab numbers the USB interface allows" present
[Test] public void The_simulator_screen_shows_for_a_simulator()      // label "Programming answer time (ms)" present
[Test] public void An_unknown_plugin_gets_the_generic_fields()       // plugin "Other" → the old "Pollers" fieldset
[Test] public void Editing_an_old_style_nce_connection_keeps_every_value()
    // item from the Task 1 old-style config; change baud to 19200; the saved item's Settings reads (NceSettings.Read) as
    // port /dev/ttyUSB0, baud 19200, timeout 3000, Aiu [(8,500)], AiuAllowedCabs [8,9]; Adapter null, Pollers empty, Options empty
[Test] public void Switching_plugin_on_add_starts_from_its_defaults()  // Simulator with settings → choose NCEPowerCab → NCE screen with adapter NCEUSBSerial, port empty, baud 9600
```

- [ ] **Step 2: Run to verify they fail** — `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ConnectionScreenTests" < /dev/null`.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run to verify they pass**; then the Web suite (update `ConnectionFormTests` where fields moved; keep their intent).
- [ ] **Step 5: Commit** `web: each kind of command station has its own connection screen`

---

### Task 6: Find devices: the panels, the client call, the browser test

**Files:**
- Modify: `src/DCCRailway.Client/IRailwayServer.cs`, `RailwayApiClient.cs` (the plugin call); `test/DCCRailway.Web.Test/Fakes/FakeControl.cs`
- Create: `src/DCCRailway.Controller.NCE.Web/NceDevicesPanel.razor`; `src/DCCRailway.Controller.Virtual.Web/SimulatorDevicesPanel.razor`; `src/DCCRailway.Web/Plugins/DevicesTable.razor` (shared table: Address | What | Running)
- Modify: `ConnectionItem.razor` (show the screen's `Devices` in the aside, under Test); `NceScreens.cs`, `SimulatorScreens.cs` (register the panels)
- Test: `test/DCCRailway.Web.Test/DevicesPanelTests.cs`; `test/DCCRailway.Web.E2E/ConnectionDevicesTests.cs`; `ServerClientTests` case

**Interfaces:**
- Produces: `IRailwayServer.PluginCallAsync(HttpMethod method, string path, object? body, CancellationToken ct) : Task<JsonElement>` — `path` must start with `api/connections/` or `api/plugins/` (else `ArgumentException`); uses the long bound (2 minutes); errors throw as other calls do (409 → `InvalidOperationException` with the server's message, 404 → `UnknownEntityException`).
- `DevicesTable` parameters: `IReadOnlyList<DeviceRow> Rows` with `DeviceRow(int Address, string What, string? Running)`; "this computer" appended to What when true; Running e.g. "loco 1234, speed 40, forward" or "inputs 1, 3 on".
- Panel: a button "Find devices on the cab bus"; while running "Looking…" (button disabled); on success the table, or "Nothing has answered on the cab bus yet." when empty; on a refusal the server's message in `role="alert"`. Saved connection → GET its connection route; unsaved → POST the unsaved route with the form's settings (NCE also sends `plugin`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Finding_devices_lists_them()                 // fake PluginCallAsync returns 2 devices → 2 rows, "this computer" on address 3
[Test] public void A_refusal_is_shown_as_said()                  // fake throws InvalidOperationException("this PowerCab's firmware (1.28) …") → alert text equal
[Test] public void An_unsaved_connection_scans_with_its_form()   // Saved=false → POST api/plugins/nce/cab-bus with the form's port
[Test] public void Nothing_heard_says_so()
// ServerClientTests:
[Test] public async Task The_client_calls_a_plugin_endpoint()    // PluginCallAsync(GET, "api/connections/<sim>/simulator/cab-bus") → 4 devices; "api/locos" → ArgumentException
// E2E (ConnectionDevicesTests):
[Test] public async Task Finding_a_simulators_devices_lists_its_cab_bus()  // open the sample simulator connection, click "Find devices on the cab bus", row "AIU" at address 8 visible
```

- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run to verify they pass**, then `./scripts/test.sh < /dev/null` and `./scripts/test.sh --e2e < /dev/null`.
- [ ] **Step 5: Commit** `web: find the devices on a connection's cab bus`

---

### Task 7: Docs and status

**Files:**
- Modify: `README.md` (a "Command station plugins" section: the three parts of a plugin, `settings` in `railway.json` with an NCE and a Simulator example, old fields still read; "Finding devices on an NCE cab bus" with the firmware limit; endpoint rows for both cab-bus routes and the plugin route pattern), `docs/superpowers/STATUS.md` (this work done; the hardware check: the devices list on Trevor's PowerCab 1.65 over USB, and on a PowerPro over USB if one is to hand)
- Test: none beyond the suites.

- [ ] **Step 1: Write the docs.**
- [ ] **Step 2: Run** `./scripts/test.sh < /dev/null`; expected all pass.
- [ ] **Step 3: Commit** `docs: command station plugins and finding devices on the cab bus`
