using DCCRailway.Server;
using Serilog;

ServerOptions options;
try {
    options = ServerOptions.Parse(args);
} catch (ArgumentException ex) {
    Console.Error.WriteLine($"error: {ex.Message}");
    Console.Error.WriteLine(ServerOptions.Usage);
    return 2;
}

const string SaidOnConsole = "SaidOnConsole";
// logs/dcc-server-.log beside the config folder (rolling daily), and the console.
var logFolder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.ConfigFolder.TrimEnd('/', '\\'))) ?? ".", "logs");
Log.Logger = new LoggerConfiguration()
             .MinimumLevel.Debug()
             .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
             .Enrich.FromLogContext()
             // A start failure is printed once, as a plain line, by the code below; its log event goes to the file only.
             .WriteTo.Logger(console => console.Filter.ByExcluding(e => e.Properties.ContainsKey(SaidOnConsole)).WriteTo.Console())
             .WriteTo.File(Path.Combine(logFolder, "dcc-server-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
             .CreateLogger();
try {
    var (app, store) = await ServerHost.BuildAsync(options, Log.Logger, args);
    var address = options.AddressFor(store.Config.Port);
    await using (app) {
        try {
            await ServerHost.StartAsync(app, store); // a failed start stops the railway and disposes the store
        } catch (Exception ex) when (ServerHost.BindFailure(ex, address) is { } line) {
            // Its port in use or not allowed: one clear line, not a stack trace.
            Log.ForContext(SaidOnConsole, true).Error("dcc-server could not start: {Reason}", line);
            Console.Error.WriteLine(line);
            return 1;
        }
        await app.WaitForShutdownAsync();
    }
    return 0;
} catch (InvalidOperationException ex) {
    // A config that fails its check: the message lists every error.
    Log.ForContext(SaidOnConsole, true).Error("dcc-server could not start: {Reason}", ex.Message);
    Console.Error.WriteLine($"error: {ex.Message}");
    return 1;
} catch (Exception ex) {
    Log.Fatal(ex, "dcc-server stopped unexpectedly");
    return 1;
} finally {
    await Log.CloseAndFlushAsync();
}
