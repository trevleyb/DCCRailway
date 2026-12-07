# Connections & Services Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn DCCRailway into a stable, testable service: pluggable controller connections (NCE PowerCab, NCE PowerPro, Simulator) running side by side, typed services for trains/turnouts/lights/signals/power/sensors, blocks, user-defined signal systems, and a Spectre CLI to drive it.

**Architecture:** Plugins expose `IConnection`s; each connection owns one `CommandQueue` that serialises all adapter traffic, a reconnect loop, pollers, and typed capability services. NCE services wrap the existing NCE command classes through an internal `NcePowerCab`-style `CommandStation`. A new `DCCRailway.Service` project routes named layout entities to connections, derives blocks and signal masts, and publishes one event stream; a new `DCCRailway.Cli` project hosts it.

**Tech Stack:** C# / net11.0, NUnit 4, System.Threading.Channels, Microsoft.Extensions.TimeProvider.Testing (`FakeTimeProvider`), Spectre.Console + Spectre.Console.Cli + Spectre.Console.Testing, Serilog, System.Text.Json.

**Spec:** `docs/superpowers/specs/2026-12-07-connections-and-services-design.md`

## Global Constraints

- Target framework `net11.0` for every project; `global.json` SDK `11.0.100`, `rollForward: latestFeature`.
- Test framework stays NUnit (existing projects use NUnit 4.2.x).
- Keep the NCE byte-level command classes in `DCCRailway.Controller.NCE/Actions/Commands/`; fix only bugs a test exposes.
- `trevleyb.DCCPacketAnalyser` restores from `local-packages/` via the repo `nuget.config` (already created; commit it).
- No test may need hardware. Hardware tests stay `[Ignore("This is a hardware test")]`.
- Sensor numbering: `number = (cab − 1) × 16 + (pin − 1)`; config may also give `"cab:pin"`.
- Loco speed range 0–126, functions F0–F28.
- A failure in one connection must never stop or block another.
- Old `ICommandStation` / `CommandStationFactory` stay in place (WiThrottle and the web host still use them).
- Work on branch `stabilise-connections`; commit per task.

## Review Focus

1. **USB/serial adapter unplugged mid-run** → that connection goes `Faulted`, pending and new commands fail fast with `ConnectionUnavailableException`, it reconnects with backoff, and other connections keep working. (Tests in Task 4 and Task 10.)
2. **A connection can't start** (unknown plugin name, port missing) → the service still starts every other connection and reports the bad one as `Faulted` with the reason. (Test in Task 10.)
3. **Bad CLI input** (unknown id, `turnout platform thrown` where `platform` is a light, speed 200, function 29) → one clear error line, no exception trace, prompt continues. (Test in Task 13.)
4. **Script with a bad line** → `dcc run --script` stops at it, prints `line N: <error>`, exits with code 1. (Test in Task 13.)
5. **AIU cab with nothing attached / garbage or short reply** → the poller logs one warning per cab, raises no sensor events from the bad read, keeps polling, and does not fault the connection. (Test in Task 8.)

---

## File Structure

```
DCCRailway.Controller/Connections/            (new — plugin contract)
  ConnectionState.cs, IConnection.cs, ConnectionBase.cs, CommandQueue.cs
  Services/IPowerService.cs, IThrottleService.cs, ITurnoutService.cs, ILightService.cs,
           ISignalService.cs, ISensorService.cs
  Events/RailwayEvents.cs                     (all event records)
  Config/ConnectionConfig.cs                  (ConnectionConfig, AdapterConfig, PollerConfig)
  Plugins/ConnectionPluginAttribute.cs, IConnectionFactory.cs, ConnectionPluginRegistry.cs
  Exceptions/ConnectionExceptions.cs          (ConnectionUnavailableException, ServiceNotSupportedException)
DCCRailway.Controller.Virtual/Simulation/     (new) SimulatorConnection.cs, SimulatorFactory.cs, ISimulatorControl.cs
DCCRailway.Controller.NCE/Connections/        (new) NceConnection.cs, NceFactories.cs, NceServices.cs,
                                              AiuDecoder.cs, AiuPoller.cs
DCCRailway.Controller.NCE/NCEPowerPro.cs      (new CommandStation)
DCCRailway.Controller.NCE/Actions/Commands/   NCEPowerOn.cs, NCEPowerOff.cs, NCEAIURead.cs (new); NCEAccySetState.cs (fix)
DCCRailway.Service/                           (new project)
  Config/RailwayConfig.cs, ConfigLoader.cs, ConfigValidator.cs
  RailwayService.cs, EntityResolver.cs, StateStore.cs, EventHub.cs
  Blocks/BlockTracker.cs
  Signals/SignalSystem.cs, SignalMastController.cs, ISignalDriver.cs, AspectDecoderDriver.cs,
          LampOutputsDriver.cs, SignalDriverRegistry.cs
DCCRailway.Cli/                               (new project)
  Program.cs, Commands/PluginsCommand.cs, ConfigCheckCommand.cs, RunCommand.cs
  Shell/ShellCommandParser.cs, Shell/ShellRunner.cs
  Samples/simulator.json, Samples/smoke.txt
DCCRailway.Service.Test/                      (new NUnit project — all new tests live here)
  Fakes/FakeAdapter.cs, Fakes/FakeConnection.cs
  one test file per task (named below)
```

---

### Task 1: Toolchain — branch, net11.0, green baseline

**Files:**
- Modify: `global.json`, every `*/*.csproj` (`TargetFramework`), `DCCRailway.sln`
- Commit: `nuget.config`, `local-packages/trevleyb.DCCPacketAnalyser.1.0.1.nupkg`, `docs/`

- [ ] **Step 1:** `git checkout -b stabilise-connections`
- [ ] **Step 2:** Set `global.json` to `{"sdk":{"version":"11.0.100","rollForward":"latestFeature","allowPrerelease":false}}` and every `<TargetFramework>` to `net11.0`. Bump `Microsoft.NET.Test.Sdk`, `NUnit3TestAdapter`, `System.IO.Ports` to the latest stable versions that support net11.0.
- [ ] **Step 3:** Run `dotnet build DCCRailway.sln`. Expected: `Build succeeded`. If the Blazor host `DCCRailway/DCCRailway.csproj` fails only because of MudBlazor/net11 incompatibility and a package bump doesn't fix it in ~15 minutes, remove it from the solution (keep the folder) and note that in the commit message.
- [ ] **Step 4:** Run `dotnet test DCCRailway.sln`. Record the pre-existing failures in `docs/superpowers/plans/baseline-test-failures.md` (test name + one-line reason). Don't fix them here.
- [ ] **Step 5:** Create `DCCRailway.Service.Test` (NUnit, net11.0, refs: Controller, Controller.NCE, Controller.Virtual; packages `Microsoft.Extensions.TimeProvider.Testing`) and add it to the solution. Add one placeholder test `Toolchain_Runs` asserting `true`. Run it: PASS.
- [ ] **Step 6:** Commit: `chore: retarget to net11.0, local package feed, test project`

### Task 2: Connection contract — state, services, events, config, exceptions

**Files:**
- Create: everything under `DCCRailway.Controller/Connections/` except `ConnectionBase.cs`, `CommandQueue.cs`, `Plugins/ConnectionPluginRegistry.cs`
- Test: `DCCRailway.Service.Test/ContractTests.cs`

**Interfaces — Produces** (namespace `DCCRailway.Controller.Connections` and sub-namespaces):

```csharp
public enum ConnectionState { Disconnected, Connecting, Connected, Faulted }

public interface IConnection : IAsyncDisposable {
    string Name { get; }
    string Plugin { get; }
    ConnectionState State { get; }
    IReadOnlyCollection<Type> Services { get; }
    event EventHandler<RailwayEvent>? EventRaised;
    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    bool TryGetService<T>([NotNullWhen(true)] out T? service) where T : class;
    T GetService<T>() where T : class;   // throws ServiceNotSupportedException
}

public interface IPowerService    { Task SetPowerAsync(bool on, CancellationToken ct = default); }
public interface IThrottleService {
    Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default); // 0..126
    Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default);          // 0..28
    Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default);                              // queue-jumping
}
public interface ITurnoutService  { Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default); }
public interface ILightService    { Task SetLightAsync(int address, bool on, CancellationToken ct = default); }
public interface ISignalService   { Task SetAspectAsync(int address, byte aspect, CancellationToken ct = default); } // 0..15, 30, 31
public interface ISensorService   { IReadOnlyDictionary<int, bool> Sensors { get; } bool? GetSensor(int number); }

public enum LocoStateSource { Commanded, Reported }

public abstract record RailwayEvent(string Connection) {
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public string? EntityId { get; init; }
}
public sealed record SensorChanged(string Connection, int Number, bool Active) : RailwayEvent(Connection);
public sealed record TurnoutChanged(string Connection, int Address, DCCTurnoutState State) : RailwayEvent(Connection);
public sealed record LightChanged(string Connection, int Address, bool On) : RailwayEvent(Connection);
public sealed record SignalAspectSent(string Connection, int Address, byte Aspect) : RailwayEvent(Connection);
public sealed record LocoStateChanged(string Connection, DCCAddress Address, int Speed, DCCDirection Direction,
    IReadOnlyDictionary<int, bool> Functions, LocoStateSource Source) : RailwayEvent(Connection);
public sealed record PowerChanged(string Connection, bool On) : RailwayEvent(Connection);
public sealed record ConnectionStateChanged(string Connection, ConnectionState State, string? Reason) : RailwayEvent(Connection);
public sealed record CommandFailed(string Connection, string Command, string Error) : RailwayEvent(Connection);
public sealed record BlockChanged(string BlockId, bool Occupied) : RailwayEvent("");      // raised by the service
public sealed record SignalChanged(string MastId, string Aspect) : RailwayEvent("");      // raised by the service

public sealed record AdapterConfig { public string Type { get; init; } = ""; public string? Port { get; init; }
    public int Baud { get; init; } = 9600; public int TimeoutMs { get; init; } = 2000; }
public sealed record PollerConfig { public string Type { get; init; } = "AIU"; public int Cab { get; init; }
    public int IntervalMs { get; init; } = 250; }
public sealed record ConnectionConfig { public string Name { get; init; } = ""; public string Plugin { get; init; } = "";
    public AdapterConfig? Adapter { get; init; } public IReadOnlyList<PollerConfig> Pollers { get; init; } = [];
    public bool StopOnDisconnect { get; init; } public IReadOnlyDictionary<string, string> Options { get; init; }
    = new Dictionary<string, string>(); }

public sealed class ConnectionUnavailableException(string connection, ConnectionState state, string? reason = null) : Exception; // message: "Connection '{connection}' is {state}: {reason}"
public sealed class ServiceNotSupportedException(string connection, string service) : Exception;       // message: "Connection '{connection}' does not support {service}"
```

`ServiceNotSupportedException` builds the service word from the interface name: `ILightService` → `lights`, `ITurnoutService` → `turnouts`, `IThrottleService` → `throttles`, `ISignalService` → `signals`, `ISensorService` → `sensors`, `IPowerService` → `power`.

- [ ] **Step 1: Write the failing tests** in `ContractTests.cs`:
  - `ServiceNotSupported_MessageNamesConnectionAndService`: `new ServiceNotSupportedException("sim", nameof(ILightService)).Message == "Connection 'sim' does not support lights"`.
  - `ConnectionUnavailable_MessageNamesState`: message contains `"'nce'"` and `"Faulted"`.
  - `ConnectionConfig_DeserialisesFromJson`: deserialise the `nce` connection object from the spec's example (camelCase, `JsonSerializerDefaults.Web`) → `Plugin == "NCEPowerPro"`, `Adapter.Type == "NCESerial"`, `Pollers[0].Cab == 4`, `Pollers[0].IntervalMs == 250`, `StopOnDisconnect == true`.
- [ ] **Step 2:** `dotnet test DCCRailway.Service.Test --filter ContractTests` → FAIL (types missing).
- [ ] **Step 3:** Add the types above.
- [ ] **Step 4:** Run again → PASS.
- [ ] **Step 5:** Commit: `feat: connection contract (services, events, config)`

### Task 3: CommandQueue

**Files:**
- Create: `DCCRailway.Controller/Connections/CommandQueue.cs`
- Test: `DCCRailway.Service.Test/CommandQueueTests.cs`

**Interfaces — Produces:**

```csharp
public sealed class CommandQueue : IAsyncDisposable {
    public CommandQueue(string connectionName, TimeSpan defaultTimeout);
    public bool IsAccepting { get; set; }        // false → RunAsync throws ConnectionUnavailableException immediately
    public ConnectionState StateForErrors { get; set; } // state reported in that exception
    public Task<T> RunAsync<T>(string description, Func<T> work, bool priority = false, CancellationToken ct = default);
    public Task RunAsync(string description, Action work, bool priority = false, CancellationToken ct = default);
    public void FailPending(Exception reason);   // completes every queued, not-yet-started item with reason
}
```

One dedicated worker task reads two `Channel`s (priority first, then normal) and runs one item at a time. A caller whose item doesn't finish within the timeout gets `TimeoutException("'{description}' timed out after {ms} ms")`; the worker keeps running.

- [ ] **Step 1: Write the failing tests:**
  - `RunsItemsOneAtATime`: 20 concurrent `RunAsync` calls whose work increments an `inFlight` counter, sleeps 5 ms and decrements it; assert max observed `inFlight == 1` and all 20 complete.
  - `PriorityJumpsQueue`: block the worker with a first item waiting on a `ManualResetEventSlim`; enqueue normal A, normal B, priority E; release; assert run order `[first, E, A, B]`.
  - `TimeoutFailsCaller`: queue with 50 ms timeout, work sleeps 200 ms → `ThrowsAsync<TimeoutException>`; a following item still completes.
  - `NotAccepting_FailsFast`: `IsAccepting = false`, `StateForErrors = Faulted` → `ThrowsAsync<ConnectionUnavailableException>` within 10 ms.
  - `WorkException_PropagatesToCaller`: work throws `InvalidOperationException("boom")` → caller gets it, next item runs.
  - `FailPending_CompletesQueuedItems`: with worker blocked, enqueue 3, call `FailPending(new ConnectionUnavailableException(...))` → all 3 throw it.
- [ ] **Step 2:** Run `--filter CommandQueueTests` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS (run 5 times with `--filter CommandQueueTests` in a loop; no flakes).
- [ ] **Step 5:** Commit: `feat: per-connection command queue`

### Task 4: ConnectionBase — lifecycle, reconnect, pollers

**Files:**
- Create: `DCCRailway.Controller/Connections/ConnectionBase.cs`
- Create: `DCCRailway.Service.Test/Fakes/FakeConnection.cs` (subclass whose `OpenAsync` throws while `FailOpens > 0`, decrementing it)
- Test: `DCCRailway.Service.Test/ConnectionBaseTests.cs`

**Interfaces:**
- Consumes: Task 2 contract, Task 3 `CommandQueue`.
- Produces:

```csharp
public abstract class ConnectionBase : IConnection {
    protected ConnectionBase(ConnectionConfig config, ILogger logger, TimeProvider? time = null);
    public static readonly IReadOnlyList<TimeSpan> Backoff; // 1s, 2s, 5s, 10s, 30s; last repeats
    protected CommandQueue Queue { get; }
    protected ConnectionConfig Config { get; }
    protected ILogger Logger { get; }
    protected abstract Task OpenAsync(CancellationToken ct);    // open adapter / hardware
    protected abstract Task CloseAsync(CancellationToken ct);
    protected virtual Task OnStoppingAsync(CancellationToken ct) => Task.CompletedTask; // e.g. stopOnDisconnect e-stop
    protected void RegisterService<T>(T service) where T : class;
    protected void AddPoller(string name, TimeSpan interval, Func<CancellationToken, Task> poll);
    protected void Raise(RailwayEvent e);
    protected void ReportFault(Exception ex);   // → Faulted, Queue.IsAccepting=false, FailPending, start reconnect loop
}
```

Rules: `ConnectAsync` → `Connecting` → `OpenAsync` → `Connected` (queue accepting, pollers start). `OpenAsync` failure → `Faulted` + reconnect loop using `Backoff` on the injected `TimeProvider`. Pollers run only while `Connected`; a poller exception is logged and does **not** fault the connection (the poller decides when to call `ReportFault`). Every state change raises `ConnectionStateChanged`. `DisconnectAsync` stops pollers, calls `OnStoppingAsync`, then `CloseAsync`, → `Disconnected`, and cancels any reconnect loop.

- [ ] **Step 1: Write the failing tests** (use `FakeTimeProvider`):
  - `Connect_GoesConnectingThenConnected`: events in order `Connecting, Connected`.
  - `OpenFailure_RetriesWithBackoff`: `FailOpens = 2`; after `ConnectAsync`, state `Faulted`; advance 1 s → still `Faulted` (second failure); advance 2 s → `Connected`.
  - `Faulted_CommandsFailFast`: after `ReportFault`, `Queue.RunAsync` throws `ConnectionUnavailableException`.
  - `ReportFault_FailsPendingCommands`: worker blocked, two items queued, `ReportFault` → both throw `ConnectionUnavailableException`.
  - `Pollers_OnlyRunWhenConnected`: poller counts calls; while `Faulted` and advancing time 10 s, count does not change.
  - `PollerException_DoesNotFault`: poller throws; state stays `Connected`.
  - `Disconnect_StopsReconnectLoop`: fault, then `DisconnectAsync`, advance 60 s → `OpenAsync` call count unchanged, state `Disconnected`.
- [ ] **Step 2:** Run `--filter ConnectionBaseTests` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit: `feat: connection lifecycle with reconnect and pollers`

### Task 5: Plugin registry (+ fix `CommandManager.Create(string)`)

**Files:**
- Create: `DCCRailway.Controller/Connections/Plugins/ConnectionPluginRegistry.cs`; finish `ConnectionPluginAttribute.cs`, `IConnectionFactory.cs`
- Modify: `DCCRailway.Controller/Controllers/CommandManager.cs` (`Create(string name, …)`)
- Test: `DCCRailway.Service.Test/PluginRegistryTests.cs`

**Interfaces — Produces:**

```csharp
[AttributeUsage(AttributeTargets.Class)]
public sealed class ConnectionPluginAttribute(string name) : Attribute {
    public string Name { get; } = name;
    public string[] Aliases { get; init; } = [];
    public Type[] Services { get; init; } = [];   // capability interfaces it offers
}
public interface IConnectionFactory { IConnection Create(ConnectionConfig config, ILogger logger); }
public sealed record PluginInfo(string Name, IReadOnlyList<string> Aliases, Type FactoryType, IReadOnlyList<Type> Services);
public sealed class ConnectionPluginRegistry(ILogger logger) {
    public IReadOnlyList<PluginInfo> Plugins { get; }
    public void Register(Type factoryType);                       // throws on duplicate name/alias
    public int ScanFolder(string folder, string pattern = "DCCRailway.Controller.*.dll"); // returns count registered; bad DLL → logged, skipped
    public bool TryGet(string nameOrAlias, [NotNullWhen(true)] out PluginInfo? info); // case-insensitive
    public IConnection Create(ConnectionConfig config);           // throws ArgumentException("Unknown plugin '{x}'. Known: a, b")
}
```

- [ ] **Step 1: Write the failing tests:**
  - `Register_FindsByNameAndAlias_CaseInsensitive` (test factory `[ConnectionPlugin("Test", Aliases = ["T1"])]`).
  - `Register_DuplicateName_Throws`.
  - `Create_UnknownPlugin_ListsKnownPlugins`: message contains `"Unknown plugin 'Nope'"` and `"Test"`.
  - `ScanFolder_SkipsUnloadableDll`: temp folder containing a text file named `DCCRailway.Controller.Bad.dll` → returns 0, no throw.
  - `CommandManager_CreateByName_ReturnsCommand`: `new NcePowerCab(logger)` with a `FakeAdapter` attached → `CreateCommand` by name `"LocoSetSpeed"` (via `CommandManager.Create(string, IAdapter)`) returns an `NCELocoSetSpeed` (today it always throws).
- [ ] **Step 2:** Run `--filter PluginRegistryTests` → FAIL.
- [ ] **Step 3:** Implement the registry. In `CommandManager.Create(string name, DCCAddress?)` the found-entry check is inverted: create when the entry **is** found (`entry.Key is not null`), throw otherwise.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit: `feat: connection plugin registry; fix CommandManager.Create(name)`

### Task 6: Simulator connection

**Files:**
- Create: `DCCRailway.Controller.Virtual/Simulation/SimulatorConnection.cs`, `SimulatorFactory.cs`, `ISimulatorControl.cs`
- Test: `DCCRailway.Service.Test/SimulatorTests.cs`

**Interfaces:**
- Consumes: `ConnectionBase`, all service interfaces, events.
- Produces:

```csharp
[ConnectionPlugin("Simulator", Aliases = ["Virtual"], Services = [typeof(IPowerService), typeof(IThrottleService),
  typeof(ITurnoutService), typeof(ILightService), typeof(ISignalService), typeof(ISensorService)])]
public sealed class SimulatorFactory : IConnectionFactory;

public interface ISimulatorControl {          // also obtained via TryGetService<ISimulatorControl>
    void SetSensor(int number, bool active);  // raises SensorChanged only on change
    void InjectFault(string reason);          // → ReportFault(new IOException(reason))
}
```

Options (from `ConnectionConfig.Options`): `throwDelayMs` (default `0`), `momentumMsPerStep` (default `0` = instant), `randomSensors` (`"cab:pin,cab:pin"` list toggled randomly every 2 s; default none). All state changes go through `Queue` so the simulator behaves like hardware. `LocoStateChanged` uses `Source = Reported`; with momentum it is raised for each intermediate speed. `SetFunctionAsync` keeps a per-loco F0–F28 map.

- [ ] **Step 1: Write the failing tests:**
  - `Turnout_RaisesTurnoutChanged`: `SetTurnoutAsync(12, Thrown)` → one `TurnoutChanged("sim", 12, Thrown)`.
  - `Light_RaisesLightChanged`, `Signal_RaisesSignalAspectSent(aspect 2)`, `Power_RaisesPowerChanged`.
  - `Signal_InvalidAspect_Throws`: aspect `16` → `ArgumentOutOfRangeException`.
  - `Speed_OutOfRange_Throws`: `127` → `ArgumentOutOfRangeException`; function `29` likewise.
  - `Speed_WithMomentum_RampsAndReportsReported`: `momentumMsPerStep=1`, set speed 5 → events with speeds 1..5, all `Source == Reported`.
  - `SetSensor_OnlyRaisesOnChange`: set number `50` (`4:3` = `(4−1)×16 + (3−1)`) active twice → one `SensorChanged(…, 50, true)`; `GetSensor(50) == true`.
  - `InjectFault_ThenReconnects`: `InjectFault("unplugged")` → `Faulted` with reason `"unplugged"`; advance fake time 1 s → `Connected`.
  - `Factory_ResolvesViaVirtualAlias`: registry `TryGet("virtual")` → `Simulator`.
- [ ] **Step 2:** Run `--filter SimulatorTests` → FAIL.
- [ ] **Step 3:** Implement. Leave the old `VirtualCommandStation` and Virtual command classes untouched.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit: `feat: simulator connection plugin`

### Task 7: NCE protocol — fake adapter, byte tests, power/AIU commands, accessory fix

**Files:**
- Create: `DCCRailway.Service.Test/Fakes/FakeAdapter.cs`
- Create: `DCCRailway.Controller.NCE/Actions/Commands/NCEPowerOn.cs`, `NCEPowerOff.cs`, `NCEAIURead.cs`, `DCCRailway.Controller.NCE/Connections/AiuDecoder.cs`
- Modify: `DCCRailway.Controller.NCE/Actions/Commands/NCEAccySetState.cs`
- Test: `DCCRailway.Service.Test/NceProtocolTests.cs`

**Interfaces — Produces:**

```csharp
public sealed class FakeAdapter : IAdapter {                // test helper
    public List<byte[]> Sent { get; }
    public Func<byte[], byte[]?> Reply { get; set; } = _ => [(byte)'!'];
    public bool ThrowOnSend { get; set; }                   // simulates unplugged port (IOException)
}
[Command("PowerOn")]  public class NCEPowerOn  : NCECommand, ICmdPowerSetOn;   // sends 0x89
[Command("PowerOff")] public class NCEPowerOff : NCECommand, ICmdPowerSetOff;  // sends 0x8B
[Command("AIURead")]  public class NCEAIURead  : NCECommand;  public byte Cab { get; set; }  // sends [0x9B, cab]; result Data = 2 bytes
public static class AiuDecoder { public static bool[] Decode(byte[] reply); } // 14 entries, index 0 = pin 1; throws ArgumentException if reply.Length < 2
```

Power opcodes `0x89` (enable main track) and `0x8B` (kill main track) are from the NCE binary command set as used by JMRI (`NceBinaryCommand`); confirm against the NCE "Binary Command Set" document before coding and stop if they differ.

- [ ] **Step 1: Write the failing tests** (command station = `new NcePowerCab(logger)` with `FakeAdapter` attached; commands created via `CreateCommand<T>()` and `Execute()`):
  - `Speed_Forward128`: loco short 3, speed 50, forward → sent `[0xA2, a.HighAddress, a.LowAddress, 0x04, 50]`.
  - `Speed_Reverse128`: → op `0x03`.
  - `EStop_Forward`: `NCELocoStop` forward → op `0x06`, data `0x00`.
  - `Function_F0On`: `NCELocoSetFunction` F0 on → one packet `[0xA2, hi, lo, 0x07, 0x10]`.
  - `Turnout_Closed_Sends03` and `Turnout_Thrown_Sends04`: `NCETurnoutSet` address 12 → last-but-one byte `0x03` / `0x04`. (Today Thrown sends `0x03` — the fix in Step 3.)
  - `Accessory_On_Sends03_Off_Sends04`.
  - `SignalAspect5`: `[0xAD, hi, lo, 0x05, 5]`.
  - `PowerOn_Sends89`, `PowerOff_Sends8B`.
  - `AiuRead_SendsCab`: cab 4 → `[0x9B, 4]`.
  - `AiuDecoder_NoneActive`: `[0x3F, 0xFF]` → all false.
  - `AiuDecoder_Pin5`: `[0x3F, 0xEF]` → only index 4 true.
  - `AiuDecoder_Pin12`: `[0x37, 0xFF]` → only index 11 true.
  - `AiuDecoder_ShortReply_Throws`: `[0x3F]` → `ArgumentException`.
- [ ] **Step 2:** Run `--filter NceProtocolTests` → FAIL.
- [ ] **Step 3:** Implement the new commands and decoder; in `NCEAccySetState.Execute` send `0x03` for `Off`/`Closed`/`Normal` and `0x04` for `On`/`Thrown`/`Reversed` (NCE: 03 = normal, 04 = reverse). Keep the `NCEAccySetState` public API unchanged.
- [ ] **Step 4:** Run → PASS. Also run the full suite; any old test that asserted the inverted accessory byte is updated with a comment pointing to this task.
- [ ] **Step 5:** Commit: `fix(nce): accessory normal/reverse mapping; add power, AIU read, decoder with tests`

### Task 8: NCE connections (PowerCab + PowerPro) and AIU poller

**Files:**
- Create: `DCCRailway.Controller.NCE/NCEPowerPro.cs`, `DCCRailway.Controller.NCE/Connections/NceConnection.cs`, `NceFactories.cs`, `NceServices.cs`, `AiuPoller.cs`
- Test: `DCCRailway.Service.Test/NceConnectionTests.cs`

**Interfaces:**
- Consumes: Tasks 2–5 and 7.
- Produces:

```csharp
[Controller("NCEPowerPro", "North Coast Engineering (NCE)", "PowerPro", "1.0")]
public class NcePowerPro(ILogger logger) : CommandStation(logger), ICommandStation;   // same as NcePowerCab

public sealed class NceConnection : ConnectionBase {
    public NceConnection(ConnectionConfig config, ILogger logger, Func<ICommandStation> station,
                         Func<IAdapter> adapter, TimeProvider? time = null);  // test seam
}
[ConnectionPlugin("NCEPowerCab", Services = [ …all six… ])] public sealed class NcePowerCabFactory : IConnectionFactory;
[ConnectionPlugin("NCEPowerPro", Services = [ …all six… ])] public sealed class NcePowerProFactory : IConnectionFactory;
public sealed class AiuPoller {   // one per PollerConfig with Type "AIU"
    public AiuPoller(int cab, Func<CancellationToken, Task<byte[]>> read, Action<RailwayEvent> raise, string connection, ILogger logger);
    public Task PollAsync(CancellationToken ct);
}
```

Adapter by `AdapterConfig.Type`: `"NCEUSBSerial"` → `NCEUSBSerial`, `"NCESerial"` → `NCESerial` (port, baud, timeout from config); anything else → `ArgumentException` naming both. Every service call runs its command via `Queue.RunAsync`; e-stop uses `priority: true`. An `IOException`/`UnauthorizedAccessException` from the adapter → `ReportFault`. Services raise the same events as the simulator, with `LocoStateChanged.Source = Commanded`. Option `aiuAllowedCabs` (e.g. `"4-10"`; default: all 1–63) restricts poller cabs; a disallowed cab throws `ArgumentException("AIU cab 2 is not allowed on connection 'cab' (allowed: 4-10)")` at construction. `stopOnDisconnect` → `OnStoppingAsync` e-stops every loco address this connection has commanded.

`AiuPoller` rules: one `0x9B` read per poll; first successful read raises `SensorChanged` for every **active** pin and records all 14; later reads raise only for pins that changed. A read that throws `ArgumentException`/`TimeoutException`/validator failure → log one warning per cab until the next good read, raise nothing, keep polling.

- [ ] **Step 1: Write the failing tests** (`FakeAdapter`, `FakeTimeProvider`):
  - `SetTurnout_SendsAccessoryThrownAndRaisesEvent`.
  - `SetSpeed_RaisesCommandedLocoState`.
  - `ConcurrentCalls_NeverInterleaveBytes`: 50 parallel `SetLightAsync` + an AIU poll each 1 ms; `FakeAdapter` asserts no `SendData` starts before the previous `RecvData` returned.
  - `UnpluggedAdapter_FaultsAndFailsFast`: `ThrowOnSend = true` → call throws, state `Faulted`, next call throws `ConnectionUnavailableException` immediately.
  - `AiuPoller_FirstReadRaisesActivePinsOnly`: reply `[0x3F,0xEF]` cab 4 → one `SensorChanged(…, 52, true)` (`(4−1)×16 + (5−1)`).
  - `AiuPoller_RaisesOnlyChanges`: replies `[0x3F,0xEF]`, `[0x3F,0xEF]`, `[0x3F,0xFF]` → events: `52 true`, then `52 false`; nothing for the repeat.
  - `AiuPoller_BadReply_NoEventsNoFault`: reply `[0x3F]` three times → no events, one warning logged, state `Connected`.
  - `AiuCabNotAllowed_Throws`: `aiuAllowedCabs="4-10"`, poller cab 2 → `ArgumentException` with that message.
  - `UnknownAdapterType_Throws`.
  - `StopOnDisconnect_EStopsCommandedLocos`: command loco 3 and 4, disconnect → two `0xA2 … 0x06` packets sent.
- [ ] **Step 2:** Run `--filter NceConnectionTests` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit: `feat(nce): PowerCab/PowerPro connections and change-only AIU poller`

### Task 9: Railway config — model, loader (incl. legacy), validator

**Files:**
- Create: `DCCRailway.Service/DCCRailway.Service.csproj` (refs Controller, Common), add to solution; `Config/RailwayConfig.cs`, `ConfigLoader.cs`, `ConfigValidator.cs`
- Modify: `DCCRailway.Common/Entities/Base/LayoutEntityDecoder.cs` — add `[ObservableProperty] private string? _connection;`
- Test: `DCCRailway.Service.Test/ConfigTests.cs` (add ref to `DCCRailway.Service`)

**Interfaces — Produces** (namespace `DCCRailway.Service.Config`; all JSON camelCase; the `RailwayConfig` members are `{ get; init; }` properties defaulting to empty lists):

```csharp
public sealed record RailwayConfig {
    IReadOnlyList<ConnectionConfig> Connections; string? DefaultThrottleConnection;
    IReadOnlyList<LocoConfig> Locos; IReadOnlyList<AddressedConfig> Turnouts; IReadOnlyList<LightConfig> Lights;
    IReadOnlyList<SensorConfig> Sensors; IReadOnlyList<BlockConfig> Blocks;
    IReadOnlyList<SignalSystemConfig> SignalSystems; IReadOnlyList<MastConfig> Signals; }
public sealed record LocoConfig(string Id, int Address, string? Connection);
public record AddressedConfig(string Id, string Connection, int Address);
public sealed record LightConfig(string Id, string Connection, int Address, bool Invert = false) : AddressedConfig(Id, Connection, Address);
public sealed record SensorConfig(string Id, string Connection, int? Number, string? Aiu, string Kind = "occupancy"); // Aiu = "cab:pin"
public sealed record BlockConfig(string Id, IReadOnlyList<string> Sensors);
public sealed record SignalSystemConfig(string Id, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Aspects); // aspect → head → lamp → "on"|"off"|"flash"
public sealed record MastConfig(string Id, string System, IReadOnlyList<HeadConfig> Heads);
public sealed record HeadConfig(string Name, string Driver, string Connection, int? Address,
    IReadOnlyDictionary<string, int>? Aspects, IReadOnlyDictionary<string, int>? Lamps, int FlashPeriodMs = 1000);

public static class ConfigLoader {
    public static RailwayConfig Load(string path);   // new format, or legacy "*.Settings.json" with "Controller"
    public static int SensorNumber(SensorConfig s);  // Number ?? from Aiu "cab:pin"; throws FormatException on bad Aiu
}
public static class ConfigValidator { public static IReadOnlyList<string> Validate(RailwayConfig c, ConnectionPluginRegistry plugins); }
```

Legacy detection: root object has `controller` and no `connections` → one connection `{ name: "default", plugin: controller.name, adapter: { type: controller.adapter.name } }` and `defaultThrottleConnection = "default"`; per-entity `Sample.*.json` files are not loaded by this loader (note in README).

Validator messages (exact format, one string per problem):
`"connection '{n}': unknown plugin '{p}'"`, `"duplicate connection name '{n}'"`, `"{kind} '{id}': unknown connection '{c}'"`, `"duplicate id '{id}'"` (ids unique across all entity kinds), `"block '{b}': unknown sensor '{s}'"`, `"signal '{m}': unknown system '{s}'"`, `"signal '{m}' head '{h}': no mapping for aspect '{a}'"` (aspect-decoder: missing in `Aspects`; lamp-outputs: a lamp the system uses for that head is missing in `Lamps`), `"signal '{m}' head '{h}': unknown driver '{d}'"`, `"defaultThrottleConnection: unknown connection '{c}'"`.

- [ ] **Step 1: Write the failing tests:**
  - `Load_SpecExample_ParsesEverything`: save the spec's example JSON (Layout entities section) to a temp file → 1 connection, `Signals.Count == 2`, `Blocks[0].Sensors[0] == "yard-occ"`.
  - `Load_LegacySampleSettings_MapsToDefaultConnection`: load `DCCRailway/Settings/Sample.Settings.json` → one connection `default`, plugin `Virtual`.
  - `SensorNumber_FromAiu`: `"4:3"` → `50`; `Number = 7` → `7`; `"x:1"` → `FormatException`.
  - `Validate_SpecExample_NoErrors` (registry with Simulator + NCE factories registered).
  - one test per validator message above, each asserting the exact string.
- [ ] **Step 2:** Run `--filter ConfigTests` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit: `feat: railway config model, legacy loader, validator`

### Task 10: RailwayService — routing, state, events, e-stop

**Files:**
- Create: `DCCRailway.Service/RailwayService.cs`, `EntityResolver.cs`, `StateStore.cs`, `EventHub.cs`
- Test: `DCCRailway.Service.Test/RailwayServiceTests.cs`

**Interfaces:**
- Consumes: Tasks 2–9.
- Produces:

```csharp
public sealed class RailwayService : IAsyncDisposable {
    public RailwayService(RailwayConfig config, ConnectionPluginRegistry plugins, ILogger logger, TimeProvider? time = null);
    public IReadOnlyDictionary<string, IConnection> Connections { get; }
    public StateStore State { get; }
    public event EventHandler<RailwayEvent>? EventRaised;
    public IAsyncEnumerable<RailwayEvent> ReadEventsAsync(CancellationToken ct);   // each reader gets every event from subscription on
    public Task StartAsync(CancellationToken ct = default);   // creates + connects all; a failing one → Faulted, others continue
    public Task StopAsync(CancellationToken ct = default);
    public Task SetPowerAsync(bool on, string? connection = null, CancellationToken ct = default); // null = all
    public Task SetLocoSpeedAsync(string locoIdOrAddress, int speed, DCCDirection dir, CancellationToken ct = default);
    public Task SetLocoFunctionAsync(string locoIdOrAddress, int function, bool on, CancellationToken ct = default);
    public Task StopLocoAsync(string locoIdOrAddress, CancellationToken ct = default);           // speed 0, keep direction
    public Task EmergencyStopAllAsync(bool cutPower, CancellationToken ct = default);
    public Task SetTurnoutAsync(string idOrRaw, DCCTurnoutState state, CancellationToken ct = default);
    public Task SetLightAsync(string idOrRaw, bool on, CancellationToken ct = default);
    public Task SetRawAspectAsync(string raw, byte aspect, CancellationToken ct = default);
}
public sealed class StateStore {   // keyed by (connection, kind, address) so equal numbers on two connections never collide
    public DCCTurnoutState? Turnout(string connection, int address); public bool? Light(string connection, int address);
    public bool? Sensor(string connection, int number); public LocoStateChanged? Loco(string connection, DCCAddress address);
    public bool? Power(string connection); public string? Mast(string mastId); public bool? Block(string blockId);
    public ConnectionState Connection(string name);
}
public sealed class UnknownEntityException(string message) : Exception;   // CLI shows Message only
```

Resolution rules (in `EntityResolver`): `idOrRaw` is an entity id of the **right kind**, or raw `conn:address`. A known id of the wrong kind → `UnknownEntityException("'platform' is a light, not a turnout")`; unknown → `UnknownEntityException("no turnout called 'x'")`. Loco: id, or a number → `DCCAddress(n, n < 128 ? Short : Long)` on `defaultThrottleConnection` (error if none set). Lights apply `Invert`. Events from connections get `EntityId` filled when the `(connection, address)` maps to a configured entity, update `StateStore`, then are published. E-stop: every configured loco + every loco address commanded this session, per connection, via `EmergencyStopAsync`; `cutPower` then `SetPowerAsync(false)` on all connections supporting power. Errors from individual connections during e-stop are collected and raised as `CommandFailed` events, never abort the rest.

- [ ] **Step 1: Write the failing tests** (two Simulator connections `simA`, `simB`, fake time):
  - `Turnout_ById_RoutesToItsConnection`: turnout `yard-1` on `simB` → `TurnoutChanged` from `simB` with `EntityId == "yard-1"`.
  - `Raw_Address_Works`: `"simA:12"`.
  - `WrongKind_Throws`: `SetTurnoutAsync("platform", …)` where `platform` is a light → message `"'platform' is a light, not a turnout"`.
  - `SameAddress_TwoConnections_StateSeparate`: turnout 12 thrown on `simA`, closed on `simB` → `State.Turnout("simA",12) == Thrown`, `State.Turnout("simB",12) == Closed`.
  - `Loco_ByNumber_UsesDefaultThrottleConnection`.
  - `Light_Invert_SendsOppositeState`.
  - `EStop_StopsKnownLocos_NoPowerCut`; `EStop_CutPower_TurnsPowerOff`.
  - `BadConnection_OthersStillStart`: config with a third connection plugin `"Nope"` → `StartAsync` completes, `simA`/`simB` `Connected`, `State.Connection("bad")` is `Faulted`, and a `ConnectionStateChanged` with reason containing `"Unknown plugin 'Nope'"` is published.
  - `FaultOnOne_OtherKeepsWorking`: `InjectFault` on `simA`; `SetTurnoutAsync("simB:1", Thrown)` succeeds; `SetTurnoutAsync("simA:1", …)` throws `ConnectionUnavailableException`.
  - `ReadEventsAsync_TwoReaders_BothGetEvents`.
- [ ] **Step 2:** Run `--filter RailwayServiceTests` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit: `feat: railway service routing, state store, events, e-stop`

### Task 11: Blocks

**Files:**
- Create: `DCCRailway.Service/Blocks/BlockTracker.cs`; wire into `RailwayService`
- Test: `DCCRailway.Service.Test/BlockTests.cs`

**Interfaces — Produces:**

```csharp
public sealed class BlockTracker {
    public BlockTracker(IEnumerable<BlockConfig> blocks, Func<string, (string Connection, int Number)> sensorLocation);
    public IEnumerable<BlockChanged> Apply(SensorChanged e);   // blocks whose derived state changed
}
// RailwayService additions:
public Task SetSimBlockAsync(string blockId, bool occupied, CancellationToken ct = default); // sets all its sensors via ISimulatorControl; error if any sensor isn't on a simulator
```

Occupied = any sensor active. State starts unknown; the first sensor event for a block publishes its state.

- [ ] **Step 1: Write the failing tests:**
  - `OneSensorActive_BlockOccupied`; `AllClear_BlockClear` (two sensors, on different connections).
  - `SecondSensorActive_NoDuplicateEvent`: sensor A on → `BlockChanged(true)`; sensor B on → nothing; A off → nothing; B off → `BlockChanged(false)`.
  - `SetSimBlock_RaisesBlockChangedViaSensors` (through `RailwayService`, `State.Block("block-1") == true`).
  - `SetSimBlock_NonSimulatorSensor_Throws` with message `"block 'b2': sensor 'x' is not on a simulator connection"`.
- [ ] **Step 2:** Run `--filter BlockTests` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit: `feat: blocks from sensors`

### Task 12: Signal systems, masts and drivers

**Files:**
- Create: `DCCRailway.Service/Signals/*` (see File Structure); wire into `RailwayService`
- Test: `DCCRailway.Service.Test/SignalTests.cs`

**Interfaces — Produces:**

```csharp
public enum LampState { Off, On, Flash }
public sealed record HeadAppearance(IReadOnlyDictionary<string, LampState> Lamps);
public interface ISignalDriver : IAsyncDisposable {
    Task ApplyAsync(string aspect, HeadAppearance appearance, CancellationToken ct);
}
public sealed class SignalDriverRegistry {   // name → factory; built-ins "aspect-decoder", "lamp-outputs"
    public void Register(string name, Func<HeadConfig, IConnection, TimeProvider, ISignalDriver> factory);
    public ISignalDriver Create(HeadConfig head, IConnection connection, TimeProvider time);
}
public sealed class AspectDecoderDriver : ISignalDriver;  // ISignalService.SetAspectAsync(head.Address, head.Aspects[aspect])
public sealed class LampOutputsDriver : ISignalDriver;    // ILightService per lamp; Flash → toggles every FlashPeriodMs/2 until next Apply
public sealed class SignalMastController {
    public Task SetAspectAsync(string mastId, string aspect, CancellationToken ct); // UnknownEntityException for unknown mast or aspect
}
// RailwayService addition:
public Task SetSignalAsync(string mastId, string aspect, CancellationToken ct = default); // publishes SignalChanged(mastId, aspect) after all heads applied
```

Aspect names match case-insensitively; `SignalChanged` carries the name as written in the system. Lamps the system doesn't mention for a head are `Off`.

- [ ] **Step 1: Write the failing tests** (Simulator connection, fake time):
  - `AspectDecoder_SendsMappedNumber`: mast `s3` (spec example) set `Approach` → `SignalAspectSent("sim", 301, 1)`, then `SignalChanged("s3","Approach")`.
  - `LampOutputs_SwitchesLamps`: mast `s4` set `Clear` → lights 403 on, 401 off, 402 off.
  - `LampOutputs_FlashTogglesUntilNextAspect`: system aspect `Caution` = yellow `flash`, period 1000 ms → advancing 500 ms toggles light 402 each time; after `SetSignalAsync("s4","Stop")` advancing time causes no more 402 changes.
  - `UnknownAspect_Throws`: message `"signal 's3' has no aspect 'Purple' (system 'trevor')"`.
  - `CustomDriver_CanBeRegistered`: register `"recording"` driver, config head uses it, assert it received `("Clear", appearance)`.
- [ ] **Step 2:** Run `--filter SignalTests` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit: `feat: user-defined signal systems with aspect-decoder and lamp-output drivers`

### Task 13: Spectre CLI

**Files:**
- Create: `DCCRailway.Cli/*` (see File Structure), add to solution; assembly name `dcc`. Packages: `Spectre.Console`, `Spectre.Console.Cli`; test project adds `Spectre.Console.Testing` and a ref to `DCCRailway.Cli`.
- Create: `DCCRailway.Cli/Samples/simulator.json` (two Simulator connections `sim` and `sim2`, plus one of each entity from the spec example re-pointed at `sim`), `DCCRailway.Cli/Samples/smoke.txt`
- Test: `DCCRailway.Service.Test/CliTests.cs`

**Interfaces — Produces:**

```csharp
public abstract record ShellCommand;   // one record per prompt command below
public static class ShellCommandParser { public static ShellCommand Parse(string line); } // throws FormatException with a usage hint
public sealed class ShellRunner {
    public ShellRunner(RailwayService service, IAnsiConsole console);
    public Task<bool> ExecuteAsync(string line, CancellationToken ct);   // false = quit; errors printed as "error: {message}"
    public Task<int> RunScriptAsync(TextReader script, CancellationToken ct); // 0 ok; 1 + "line {n}: {message}" on first error
}
```

Commands: `dcc plugins`, `dcc config check <file>` (prints connections/entities, then each validator message; exit 1 if any), `dcc run <file> [--script <file>] [--log-console]`. Prompt commands exactly as in the spec CLI section, plus `sim fault <connection> [reason]` (spec, Simulator section) and `help`. Blank lines and lines starting with `#` are ignored in scripts. Logging: Serilog file sink `logs/dcc-.log` (daily); console sink only with `--log-console`. `watch` prints events until Enter. Errors (`UnknownEntityException`, `ConnectionUnavailableException`, `ServiceNotSupportedException`, `ArgumentOutOfRangeException`, `FormatException`) print `error: {Message}` and never a stack trace.

- [ ] **Step 1: Write the failing tests** (`TestConsole`):
  - Parser: `"loco gp9 speed 40 rev"`, `"turnout yard-1 thrown"`, `"signal s3 Approach"`, `"signal sim:301 aspect 5"`, `"sim block block-1 occupied"`, `"estop --power"` each parse to the expected record values; `"loco 3 speed fast"` → `FormatException` whose message contains `"usage: loco <id|addr> speed <0-126> [fwd|rev]"`.
  - `Execute_WrongKind_PrintsErrorAndContinues`: `"turnout platform thrown"` → console contains `"error: 'platform' is a light, not a turnout"`, returns `true`.
  - `Execute_SpeedOutOfRange_PrintsError`: `"loco 3 speed 200"`.
  - `Script_BadLine_StopsWithLineNumber`: script `"power on\nturnout nope thrown\nlight platform on"` → returns 1, output contains `"line 2: no turnout called 'nope'"`, and `platform` was never switched.
  - `SmokeScript_Passes`: run `Samples/smoke.txt` against `Samples/simulator.json` → returns 0. `smoke.txt` exercises: `power on`, a loco speed + function, `turnout`, `light`, `signal` by name, `sim block … occupied`, `sensors`, `blocks`, `status`, `estop`.
  - `ConfigCheck_InvalidConfig_ExitCode1`.
- [ ] **Step 2:** Run `--filter CliTests` → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS. Then by hand: `dotnet run --project DCCRailway.Cli -- run DCCRailway.Cli/Samples/simulator.json`, type `turnout yard-1 thrown`, `sim block block-1 occupied`, `watch`; events appear. `quit` exits cleanly.
- [ ] **Step 5:** Commit: `feat: Spectre CLI with interactive and script modes`

### Task 14: Wrap-up — whole-solution green, docs

**Files:**
- Modify: `README.md` (how to run the CLI against the simulator and against NCE; config format pointer; legacy per-entity files not loaded by the new loader), `docs/superpowers/plans/baseline-test-failures.md`

- [ ] **Step 1:** `dotnet build DCCRailway.sln` → `0 Error(s)`. WiThrottle and (if still in the solution) the web host compile unchanged.
- [ ] **Step 2:** `dotnet test DCCRailway.sln` → all new tests pass; the only failures are the ones listed in the baseline file (update it if any were fixed along the way).
- [ ] **Step 3:** Update `README.md`.
- [ ] **Step 4:** Commit: `docs: CLI usage and configuration`
