using System.Runtime.InteropServices;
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

// SIGTERM / SIGHUP (kill, closed terminal, service manager): the same clean stop as the first Ctrl+C.
// A second signal is not cancelled, so the process ends.
var signals = new List<PosixSignalRegistration>();
foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP }) {
    try {
        signals.Add(PosixSignalRegistration.Create(signal, context => {
            if (cts.IsCancellationRequested) return;
            context.Cancel = true;
            cts.Cancel();
        }));
    } catch (PlatformNotSupportedException) {
        // not available on this platform: Ctrl+C still works
    }
}

try {
    var env = new CliEnvironment { Console = AnsiConsole.Console, Logger = Log.Logger, EchoInput = Console.IsInputRedirected };
    return await CliApp.RunAsync(args, env, cts.Token);
} finally {
    foreach (var registration in signals) registration.Dispose();
    await Log.CloseAndFlushAsync();
}
