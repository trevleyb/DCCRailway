using DCCRailway.Cli;
using Serilog;
using Spectre.Console;

Log.Logger = CliApp.CreateLogger(args.Contains("--log-console", StringComparer.OrdinalIgnoreCase));
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => {
    // First Ctrl+C: stop cleanly (the service disconnects). A second one ends the process.
    if (cts.IsCancellationRequested) return;
    e.Cancel = true;
    cts.Cancel();
};

try {
    var env = new CliEnvironment { Console = AnsiConsole.Console, Logger = Log.Logger, EchoInput = Console.IsInputRedirected };
    return await CliApp.RunAsync(args, env, cts.Token);
} finally {
    await Log.CloseAndFlushAsync();
}
