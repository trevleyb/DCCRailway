# DCCRailway

Train Command and Control solution in C#

Early stages of work and happy for others to help contribute.
Most of the work is in the NCE classes as that is what I use.
This is not a working solution - it is the basis to build a solution.

This is a system to allow the control of DCC Model Trains. I have tried to build it to be plugable so that I can add and
support different systems
and boosters easily. In fact, the system will discover additional .DLLs that meet the DCCRailway.System,*.dll contruct
and will use reflection
to find what systems are available and will build a list of available systems.

I have also started to write some code to find appropriate adapters by iterating through what the system finds. It was
always a pain trying to remember
what port, baud, parity etc I had so tried to build something to find out.

The idea is that you Instantiate a "SYSTEM", attach and "ADAPTER" and then you can ask the system to create a "COMMAND"
based on the command types
and you can then execute that command against the System and Adapter.

For NCE PowerPro, it works. I can control a Loco through the USB/Serial interface, I can control accessories (lights)
and I can read AUI values.

But, there is no UI yet and a lot of work still to go.

DCCRailway.System is the base project which defines the base classes and interfaces for a "SYSTEM"
Each real system inherits from the System classes.
A System defines a controller or booster. So., NCEPowerCab for example is a System which is based on a base System.
A System can be connected to a single Adapter such as a Serial, or Network, or USB. Each real system needs to define how
it uses an adapter.
Commands are send to an Adapter to be executed.
Interfaces are defined for the commands that the systems support.
Each system registers the commands that it will support. For example, NCEProwerCab supports ISetLoco Speed using
NCESetLocoSpeed.
Not all systems support all commands. This is a basic dependency solution I guess.

Next: Need to support polling of accessory status etc
Need to build a front end to support trains.

Lots to do. 

## Command line (`dcc`)

`DCCRailway.Cli` builds the `dcc` tool. It loads a config file, starts the railway service and gives you a prompt.

```
dotnet run --project DCCRailway.Cli -- plugins                    # list available controller plugins
dotnet run --project DCCRailway.Cli -- config check <file>        # validate a config file and exit
dotnet run --project DCCRailway.Cli -- run <file>                 # start with an interactive prompt
dotnet run --project DCCRailway.Cli -- run <file> --script <file> # run commands from a file, then exit
dotnet run --project DCCRailway.Cli -- run <file> --log-console   # also log to the console
```

Logs are written to `logs/dcc-.log` (rolling).

### Try it with the simulator

```
dotnet run --project DCCRailway.Cli -- run DCCRailway.Cli/Samples/simulator.json
dotnet run --project DCCRailway.Cli -- run DCCRailway.Cli/Samples/simulator.json --script DCCRailway.Cli/Samples/smoke.txt
```

At the prompt, type `help`. Commands include `status`, `power on|off`, `loco <id|addr> speed|fn|stop`, `estop`,
`turnout <id|conn:addr> normal|thrown`, `light <id|conn:addr> on|off`, `signal <mast> <aspect>`, `blocks`, `sensors`,
`watch`, and the simulator-only `sim block|sensor|fault`.

Simulator options (in a connection's `options`): `throwDelayMs`, `momentumMsPerStep`, `randomSensors` (for example
`"1:1"`).

### Run against NCE

Each connection names a plugin (`NCEPowerCab` or `NCEPowerPro`) and an adapter. Run `plugins` to see what is installed.

PowerCab on USB (v7):

```json
{ "name": "nce", "plugin": "NCEPowerCab",
  "adapter": { "type": "NCEUSBSerial", "port": "/dev/tty.usbmodem1101" },
  "options": { "aiuAllowedCabs": "4" },
  "pollers": [ { "type": "AIU", "cab": 4, "intervalMs": 250 } ],
  "stopOnDisconnect": true }
```

PowerPro through a serial-USB adapter:

```json
{ "name": "nce", "plugin": "NCEPowerPro",
  "adapter": { "type": "NCESerial", "port": "/dev/tty.usbserial-1", "baud": 9600 },
  "pollers": [ { "type": "AIU", "cab": 4, "intervalMs": 250 } ],
  "stopOnDisconnect": true }
```

Check the option names against the plugin with `plugins`. Use `config check <file>` before connecting.

### Config format

One JSON file holds `connections`, `defaultThrottleConnection`, and the layout: `turnouts`, `lights`, `signalSystems`,
`signals`, `blocks`, `sensors` and `locos`. The format and its rules are described in
[the design spec](docs/superpowers/specs/2026-12-07-connections-and-services-design.md); a full example is
`DCCRailway.Cli/Samples/simulator.json`.

Signal heads use a driver: `aspect-decoder` (sends an aspect number to a decoder) or `lamp-outputs` (switches one
output per lamp). Lights accept `invert` to swap on/off polarity.

The legacy per-entity `Sample.*.json` files are **not** loaded by the new loader. A legacy `*.Settings.json` that has a
`Controller` block and no `connections` loads as one connection named `default`.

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
