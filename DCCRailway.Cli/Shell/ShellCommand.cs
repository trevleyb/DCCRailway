using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Cli.Shell;

/// <summary>One parsed prompt / script line. See <see cref="ShellCommandParser"/> for the syntax.</summary>
public abstract record ShellCommand;

public sealed record StatusCommand : ShellCommand;

public sealed record HelpCommand : ShellCommand;

public sealed record QuitCommand : ShellCommand;

public sealed record WatchCommand : ShellCommand;

public sealed record BlocksCommand : ShellCommand;

public sealed record SensorsCommand : ShellCommand;

/// <summary>Connection null = every connection that supports power.</summary>
public sealed record PowerCommand(bool On, string? Connection) : ShellCommand;

/// <summary>Direction null = keep the loco's last known direction (forward if unknown).</summary>
public sealed record LocoSpeedCommand(string Loco, int Speed, DCCDirection? Direction) : ShellCommand;

/// <summary>Function is a number 0-28 or a roster label.</summary>
public sealed record LocoFunctionCommand(string Loco, string Function, bool On) : ShellCommand;

/// <summary>Loco null = list every loco; else show that loco and its functions.</summary>
public sealed record RosterCommand(string? Loco) : ShellCommand;

public sealed record LocoStopCommand(string Loco) : ShellCommand;

public sealed record EStopCommand(bool CutPower) : ShellCommand;

public sealed record TurnoutCommand(string Turnout, DCCTurnoutState State) : ShellCommand;

public sealed record LightCommand(string Light, bool On) : ShellCommand;

/// <summary>A mast set to an aspect name of its signal system.</summary>
public sealed record SignalCommand(string Mast, string Aspect) : ShellCommand;

/// <summary>A raw aspect number sent to a <c>connection:address</c> signal decoder.</summary>
public sealed record RawAspectCommand(string Target, byte Aspect) : ShellCommand;

public sealed record SimBlockCommand(string Block, bool Occupied) : ShellCommand;

/// <summary>Sensor is a configured sensor id, or <c>cab:pin</c> on <see cref="Connection"/> (null = the first simulator).</summary>
public sealed record SimSensorCommand(string Sensor, bool On, string? Connection) : ShellCommand;

public sealed record SimFaultCommand(string Connection, string Reason) : ShellCommand;

/// <summary>Every mast: aspect, held or under rules, and whether the hardware is in step.</summary>
public sealed record SignalsCommand : ShellCommand;

/// <summary>Returns a held mast to its rules.</summary>
public sealed record SignalReleaseCommand(string Mast) : ShellCommand;

/// <summary>Which rule chose a mast's aspect, and what each slot read.</summary>
public sealed record WhyCommand(string Mast) : ShellCommand;

/// <summary>The generated decision table of a pattern of a loaded rule book.</summary>
public sealed record RulesTableCommand(string Book, string Pattern) : ShellCommand;

/// <summary>Adds the item in <paramref name="Json"/> (the rest of the line) to the list of <paramref name="Kind"/>.</summary>
public sealed record AddCommand(ConfigKind Kind, string Json) : ShellCommand;

/// <summary>Replaces the item <paramref name="Id"/> with <paramref name="Json"/>; the id can't change here (see <see cref="RenameCommand"/>).</summary>
public sealed record UpdateCommand(ConfigKind Kind, string Id, string Json) : ShellCommand;

public sealed record RemoveCommand(ConfigKind Kind, string Id) : ShellCommand;

/// <summary>Renames an item and every reference to it.</summary>
public sealed record RenameCommand(ConfigKind Kind, string OldId, string NewId) : ShellCommand;

/// <summary>Sets a rule book from a file (a path relative to the shell's working directory).</summary>
public sealed record RulesSetCommand(string Book, string File) : ShellCommand;

public sealed record RulesRemoveCommand(string Book) : ShellCommand;

/// <summary>Reloads everything from disk.</summary>
public sealed record RestartCommand : ShellCommand;

/// <summary>Connection null = every connection.</summary>
public sealed record ResetTurnoutsCommand(string? Connection) : ShellCommand;

/// <summary>Writes the running config to its folder.</summary>
public sealed record ConfigSaveCommand : ShellCommand;

/// <summary>Every route: id, name and state.</summary>
public sealed record RoutesCommand : ShellCommand;

/// <summary>One route's turnouts: the position it wants and the known position of each.</summary>
public sealed record RouteShowCommand(string Route) : ShellCommand;

/// <summary>Sets a route; done once its commands have been sent.</summary>
public sealed record RouteSetCommand(string Route) : ShellCommand;
