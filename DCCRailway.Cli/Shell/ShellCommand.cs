using DCCRailway.Common.Types;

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

public sealed record LocoFunctionCommand(string Loco, int Function, bool On) : ShellCommand;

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
