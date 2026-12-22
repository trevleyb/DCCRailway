using System.Globalization;
using DCCRailway.Common.Types;
using DCCRailway.Service.Config;

namespace DCCRailway.Cli.Shell;

/// <summary>
/// Parses one prompt line. Keywords are case-insensitive; ids and aspect names are kept as written.
/// Every syntax or range error is a <see cref="FormatException"/> whose message includes a usage hint.
/// </summary>
public static class ShellCommandParser {
    public const int MaxSpeed = 126;
    public const int MaxFunction = 28;

    public const string PowerUsage = "usage: power on|off [connection]";
    public const string LocoSpeedUsage = "usage: loco <id|addr> speed <0-126> [fwd|rev]";
    public const string LocoFunctionUsage = "usage: loco <id|addr> fn <0-28|label> on|off";
    public const string LocoStopUsage = "usage: loco <id|addr> stop";
    public const string LocoUsage = "usage: loco <id|addr> speed <0-126> [fwd|rev] | loco <id|addr> fn <0-28|label> on|off | loco <id|addr> stop";
    public const string RosterUsage = "usage: roster [id]";
    public const string RouteUsage = "usage: route <id> [set]";
    public const string EStopUsage = "usage: estop [--power]";
    public const string TurnoutUsage = "usage: turnout <id|conn:addr> normal|thrown";
    public const string LightUsage = "usage: light <id|conn:addr> on|off";
    public const string SignalUsage = "usage: signal <mast> <aspect-name> | signal <mast> release | signal <conn:addr> aspect <0-255>";
    public const string WhyUsage = "usage: why <mast>";
    public const string RulesTableUsage = "usage: rules table <book> <pattern>";
    public const string RulesSetUsage = "usage: rules set <book> <file>";
    public const string RulesRemoveUsage = "usage: rules remove <book>";
    public const string RulesUsage = $"{RulesTableUsage} | {RulesSetUsage} | {RulesRemoveUsage}";
    public const string AddUsage = "usage: add <kind> <json>";
    public const string UpdateUsage = "usage: update <kind> <id> <json>";
    public const string RemoveUsage = "usage: remove <kind> <id>";
    public const string RenameUsage = "usage: rename <kind> <old> <new>";
    public const string ResetUsage = "usage: reset turnouts [connection]";
    public const string ConfigUsage = "usage: config save";

    /// <summary>The kind names of <c>add</c>, <c>update</c>, <c>remove</c> and <c>rename</c>, in the order of the config files.</summary>
    public static readonly IReadOnlyList<(string Name, ConfigKind Kind)> Kinds = [
        ("connection", ConfigKind.Connections), ("loco", ConfigKind.Locos), ("turnout", ConfigKind.Turnouts), ("light", ConfigKind.Lights),
        ("sensor", ConfigKind.Sensors), ("block", ConfigKind.Blocks), ("signal-system", ConfigKind.SignalSystems), ("signal", ConfigKind.Signals),
        ("route", ConfigKind.Routes), ("throttle", ConfigKind.Throttles), ("line", ConfigKind.Lines), ("panel", ConfigKind.Panels),
        ("stock", ConfigKind.Stock), ("train", ConfigKind.Trains), ("style", ConfigKind.Styles), ("turntable", ConfigKind.Turntables)
    ];
    public const string SimBlockUsage = "usage: sim block <id> occupied|clear";
    public const string SimSensorUsage = "usage: sim sensor <cab:pin|sensor-id> on|off [connection]";
    public const string SimFaultUsage = "usage: sim fault <connection> [reason]";
    public const string SimUsage = $"{SimBlockUsage} | {SimSensorUsage} | {SimFaultUsage}";

    public const string DefaultFaultReason = "fault injected from the CLI";

    private static string KindList => string.Join(", ", Kinds.Select(k => k.Name));

    /// <summary>Lines for the <c>help</c> command.</summary>
    public static readonly IReadOnlyList<(string Syntax, string Description)> Help = [
        ("status", "connections, power and the last known state of every entity"),
        ("power on|off [connection]", "track power on one connection, or all that support it"),
        ("loco <id|addr> speed <0-126> [fwd|rev]", "set speed; without fwd|rev the loco keeps its current direction"),
        ("loco <id|addr> fn <0-28|label> on|off", "set a function by number, or by the label the roster gives it"),
        ("roster [id]", "the loco roster, or one loco with its functions"),
        ("loco <id|addr> stop", "speed 0, keeping direction"),
        ("routes", "every route: id, name and state"),
        ("route <id>", "a route's turnouts: the position it wants and where each is"),
        ("route <id> set", "set a route: its turnouts one after another"),
        ("estop [--power]", "emergency-stop every known loco; --power also cuts track power"),
        ("turnout <id|conn:addr> normal|thrown", "set a turnout"),
        ("light <id|conn:addr> on|off", "set a light"),
        ("signal <mast> <aspect-name>", "set a signal mast to an aspect of its system and hold it (the name may have spaces)"),
        ("signal <mast> release", "return a held mast to its rules"),
        ("signal <conn:addr> aspect <0-255>", "send a raw aspect number to a signal decoder"),
        ("signals", "every mast: aspect, held or under rules, and whether the hardware is in step"),
        ("why <mast>", "which rule chose the mast's aspect, and what each slot read"),
        ("rules table <book> <pattern>", "the decision table of a rule-book pattern"),
        ("add <kind> <json>", "add an item to the running layout and save it; kinds: " + KindList),
        ("update <kind> <id> <json>", "replace an item (the id can't change; use rename)"),
        ("remove <kind> <id>", "remove an item"),
        ("rename <kind> <old> <new>", "rename an item and every reference to it"),
        ("rules set <book> <file>", "set a rule book from a file, and save it"),
        ("rules remove <book>", "remove a rule book"),
        ("restart", "reload everything from disk"),
        ("reset turnouts [connection]", "set every turnout to its start-up position"),
        ("config save", "write the running config to its folder"),
        ("blocks", "block occupancy"),
        ("sensors", "sensor states"),
        ("watch", "print events as they happen until Enter (interactive only)"),
        ("sim block <id> occupied|clear", "simulator: set every sensor of a block"),
        ("sim sensor <cab:pin|sensor-id> on|off [connection]", "simulator: set one sensor input"),
        ("sim fault <connection> [reason]", "simulator: drop the connection so it reconnects"),
        ("help", "this list"),
        ("quit", "stop the service and exit"),
    ];

    public static ShellCommand Parse(string line) {
        ArgumentNullException.ThrowIfNull(line);
        var t = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (t.Length == 0) throw new FormatException("empty command (type 'help')");

        var verb = t[0].ToLowerInvariant();
        return verb switch {
            "status"          => NoArgs(t, new StatusCommand()),
            "help" or "?"     => new HelpCommand(),
            "quit" or "exit"  => NoArgs(t, new QuitCommand()),
            "watch"           => NoArgs(t, new WatchCommand()),
            "blocks"          => NoArgs(t, new BlocksCommand()),
            "sensors"         => NoArgs(t, new SensorsCommand()),
            "signals"         => NoArgs(t, new SignalsCommand()),
            "why"             => Why(t),
            "rules"           => Rules(line, t),
            "power"           => Power(t),
            "loco"            => Loco(t),
            "roster"          => Roster(t),
            "routes"          => NoArgs(t, new RoutesCommand()),
            "route"           => Route(t),
            "estop"           => EStop(t),
            "turnout"         => Turnout(t),
            "light"           => Light(t),
            "signal"          => Signal(t),
            "sim"             => Sim(t),
            "add"             => Add(line, t),
            "update"          => Update(line, t),
            "remove"          => Remove(t),
            "rename"          => Rename(t),
            "restart"         => NoArgs(t, new RestartCommand()),
            "reset"           => Reset(t),
            "config"          => ConfigCommand(t),
            _                 => throw new FormatException($"unknown command '{t[0]}' (type 'help')")
        };
    }

    private static ShellCommand NoArgs(string[] t, ShellCommand command) =>
        t.Length == 1 ? command : throw new FormatException($"'{t[0]}' takes no arguments");

    private static ShellCommand Power(string[] t) {
        if (t.Length is < 2 or > 3) throw new FormatException(PowerUsage);
        return new PowerCommand(OnOff(t[1], PowerUsage), t.Length == 3 ? t[2] : null);
    }

    private static ShellCommand Loco(string[] t) {
        if (t.Length < 3) throw new FormatException(LocoUsage);
        var loco = t[1];
        switch (t[2].ToLowerInvariant()) {
            case "speed": {
                if (t.Length is < 4 or > 5) throw new FormatException(LocoSpeedUsage);
                var speed = Number(t[3], 0, MaxSpeed, "speed", LocoSpeedUsage);
                DCCDirection? direction = t.Length == 5
                    ? t[4].ToLowerInvariant() switch {
                        "fwd" or "forward" => DCCDirection.Forward,
                        "rev" or "reverse" => DCCDirection.Reverse,
                        _                  => throw new FormatException($"direction must be fwd or rev, got '{t[4]}'; {LocoSpeedUsage}")
                    }
                    : null;
                return new LocoSpeedCommand(loco, speed, direction);
            }
            case "fn" or "function": {
                if (t.Length != 5) throw new FormatException(LocoFunctionUsage);
                // All digits is a number (range-checked); anything else is a roster label.
                var function = t[3].All(char.IsAsciiDigit)
                    ? Number(t[3], 0, MaxFunction, "function", LocoFunctionUsage).ToString(CultureInfo.InvariantCulture)
                    : t[3];
                return new LocoFunctionCommand(loco, function, OnOff(t[4], LocoFunctionUsage));
            }
            case "stop":
                if (t.Length != 3) throw new FormatException(LocoStopUsage);
                return new LocoStopCommand(loco);
            default:
                throw new FormatException(LocoUsage);
        }
    }

    private static ShellCommand Roster(string[] t) =>
        t.Length is 1 or 2 ? new RosterCommand(t.Length == 2 ? t[1] : null) : throw new FormatException(RosterUsage);

    private static ShellCommand Route(string[] t) => t.Length switch {
        2                                                             => new RouteShowCommand(t[1]),
        3 when t[2].Equals("set", StringComparison.OrdinalIgnoreCase) => new RouteSetCommand(t[1]),
        _                                                             => throw new FormatException(RouteUsage)
    };

    private static ShellCommand EStop(string[] t) => t.Length switch {
        1                                                                 => new EStopCommand(false),
        2 when t[1].Equals("--power", StringComparison.OrdinalIgnoreCase) => new EStopCommand(true),
        _                                                                 => throw new FormatException(EStopUsage)
    };

    private static ShellCommand Turnout(string[] t) {
        if (t.Length != 3) throw new FormatException(TurnoutUsage);
        var state = t[2].ToLowerInvariant() switch {
            "normal" or "closed" => DCCTurnoutState.Closed,
            "thrown"             => DCCTurnoutState.Thrown,
            _                    => throw new FormatException($"turnout state must be normal or thrown, got '{t[2]}'; {TurnoutUsage}")
        };
        return new TurnoutCommand(t[1], state);
    }

    private static ShellCommand Light(string[] t) {
        if (t.Length != 3) throw new FormatException(LightUsage);
        return new LightCommand(t[1], OnOff(t[2], LightUsage));
    }

    private static ShellCommand Signal(string[] t) {
        if (t.Length == 4 && t[2].Equals("aspect", StringComparison.OrdinalIgnoreCase)) {
            return new RawAspectCommand(t[1], (byte)Number(t[3], 0, byte.MaxValue, "aspect", SignalUsage));
        }
        if (t.Length < 3) throw new FormatException(SignalUsage);
        // "release" is reserved: it is never an aspect name.
        if (t.Length == 3 && t[2].Equals("release", StringComparison.OrdinalIgnoreCase)) return new SignalReleaseCommand(t[1]);
        // Everything after the mast is the aspect name (names like "Medium to Clear" have spaces); the split has
        // already collapsed the whitespace between words.
        return new SignalCommand(t[1], string.Join(' ', t[2..]));
    }

    private static ShellCommand Why(string[] t) => t.Length == 2 ? new WhyCommand(t[1]) : throw new FormatException(WhyUsage);

    private static ShellCommand Rules(string line, string[] t) {
        if (t.Length < 2) throw new FormatException(RulesUsage);
        switch (t[1].ToLowerInvariant()) {
            case "table" when t.Length == 4:
                return new RulesTableCommand(t[2], t[3]);
            case "set" when t.Length >= 4:
                return new RulesSetCommand(t[2], Rest(line, 3)); // the file path may have spaces
            case "remove" when t.Length == 3:
                return new RulesRemoveCommand(t[2]);
            case "table": throw new FormatException(RulesTableUsage);
            case "set": throw new FormatException(RulesSetUsage);
            case "remove": throw new FormatException(RulesRemoveUsage);
            default: throw new FormatException(RulesUsage);
        }
    }

    private static ShellCommand Add(string line, string[] t) =>
        t.Length >= 3 ? new AddCommand(Kind(t[1]), Rest(line, 2)) : throw new FormatException(AddUsage);

    private static ShellCommand Update(string line, string[] t) =>
        t.Length >= 4 ? new UpdateCommand(Kind(t[1]), t[2], Rest(line, 3)) : throw new FormatException(UpdateUsage);

    private static ShellCommand Remove(string[] t) =>
        t.Length == 3 ? new RemoveCommand(Kind(t[1]), t[2]) : throw new FormatException(RemoveUsage);

    private static ShellCommand Rename(string[] t) =>
        t.Length == 4 ? new RenameCommand(Kind(t[1]), t[2], t[3]) : throw new FormatException(RenameUsage);

    private static ShellCommand Reset(string[] t) =>
        t.Length is 2 or 3 && t[1].Equals("turnouts", StringComparison.OrdinalIgnoreCase)
            ? new ResetTurnoutsCommand(t.Length == 3 ? t[2] : null)
            : throw new FormatException(ResetUsage);

    private static ShellCommand ConfigCommand(string[] t) =>
        t.Length == 2 && t[1].Equals("save", StringComparison.OrdinalIgnoreCase) ? new ConfigSaveCommand() : throw new FormatException(ConfigUsage);

    private static ConfigKind Kind(string name) {
        foreach (var (n, kind) in Kinds) {
            if (n.Equals(name, StringComparison.OrdinalIgnoreCase)) return kind;
        }
        throw new FormatException($"unknown kind '{name}'; the kinds are {KindList}");
    }

    /// <summary>The rest of <paramref name="line"/> after its first <paramref name="fixedWords"/> words (spaces inside it kept), trimmed.</summary>
    private static string Rest(string line, int fixedWords) {
        var i = 0;
        for (var word = 0; word < fixedWords; word++) {
            while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
        }
        return line[i..].Trim();
    }

    private static ShellCommand Sim(string[] t) {
        if (t.Length < 2) throw new FormatException(SimUsage);
        switch (t[1].ToLowerInvariant()) {
            case "block": {
                if (t.Length != 4) throw new FormatException(SimBlockUsage);
                var occupied = t[3].ToLowerInvariant() switch {
                    "occupied" or "on" => true,
                    "clear" or "off"   => false,
                    _                  => throw new FormatException($"block state must be occupied or clear, got '{t[3]}'; {SimBlockUsage}")
                };
                return new SimBlockCommand(t[2], occupied);
            }
            case "sensor":
                if (t.Length is < 4 or > 5) throw new FormatException(SimSensorUsage);
                return new SimSensorCommand(t[2], OnOff(t[3], SimSensorUsage), t.Length == 5 ? t[4] : null);
            case "fault":
                if (t.Length < 3) throw new FormatException(SimFaultUsage);
                return new SimFaultCommand(t[2], t.Length > 3 ? string.Join(' ', t[3..]) : DefaultFaultReason);
            default:
                throw new FormatException(SimUsage);
        }
    }

    private static bool OnOff(string s, string usage) => s.ToLowerInvariant() switch {
        "on"  => true,
        "off" => false,
        _     => throw new FormatException($"expected on or off, got '{s}'; {usage}")
    };

    private static int Number(string s, int min, int max, string what, string usage) {
        if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) {
            throw new FormatException($"{what} must be a number {min}-{max}, got '{s}'; {usage}");
        }
        if (n < min || n > max) throw new FormatException($"{what} must be {min}-{max}, got {n}; {usage}");
        return n;
    }

    /// <summary>Parses <c>cab:pin</c> to an AIU sensor number, (cab − 1) × 16 + (pin − 1); false if it is not that shape.</summary>
    public static bool TryCabPin(string s, out int number) {
        number = 0;
        var parts = s.Split(':');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var cab)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pin)) return false;
        if (cab < 1 || pin is < 1 or > 16) throw new FormatException($"cab must be 1 or more and pin 1-16, got '{s}'; {SimSensorUsage}");
        number = (cab - 1) * 16 + (pin - 1);
        return true;
    }
}
