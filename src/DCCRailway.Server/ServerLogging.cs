using Serilog;
using Serilog.Events;

namespace DCCRailway.Server;

/// <summary>The server's logger: the console and logs/dcc-server-.log (rolling daily, 14 days kept).</summary>
public static class ServerLogging {
    /// <summary>
    /// A property that keeps an event off the console: a start failure is printed once, as a plain line, by <c>Program</c>, and its
    /// log event goes to the file only.
    /// </summary>
    public const string SaidOnConsole = "SaidOnConsole";

    public static Serilog.Core.Logger Create(string logFolder) =>
        new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            // A sub-logger has its own minimum level (Information by default): without this one the console would lose Debug lines.
            .WriteTo.Logger(console => console.MinimumLevel.Debug().Filter.ByExcluding(e => e.Properties.ContainsKey(SaidOnConsole)).WriteTo.Console())
            .WriteTo.File(Path.Combine(logFolder, "dcc-server-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
            .CreateLogger();
}
