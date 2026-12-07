using DCCRailway.Controller.Connections.Plugins;
using Serilog;
using Spectre.Console;

namespace DCCRailway.Cli;

/// <summary>What the <c>dcc</c> commands run against: console, input, logger and plugin discovery. Tests swap these out.</summary>
public sealed class CliEnvironment {
    public required IAnsiConsole Console { get; init; }

    /// <summary>Interactive input for <c>run</c> (the prompt and <c>watch</c>).</summary>
    public LineSource Input { get; init; } = new(System.Console.In);

    /// <summary>Echo each line read from <see cref="Input"/> after the prompt (stdin is piped, so the user did not type it).</summary>
    public bool EchoInput { get; init; }

    public ILogger Logger { get; init; } = Log.Logger;

    /// <summary>Where the log is written today (shown at the start of <c>run</c>).</summary>
    public string LogFile { get; init; } = CliApp.LogFileFor(DateTime.Now);

    /// <summary>Where plugin DLLs (<c>DCCRailway.Controller.*.dll</c>) are discovered.</summary>
    public string PluginFolder { get; init; } = AppContext.BaseDirectory;

    public ConnectionPluginRegistry CreatePluginRegistry() {
        var registry = new ConnectionPluginRegistry(Logger);
        registry.ScanFolder(PluginFolder);
        return registry;
    }
}
