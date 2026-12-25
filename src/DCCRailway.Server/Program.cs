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
try {
    options = options.Resolve(); // with --layouts: the folder to start on
} catch (ArgumentException ex) {
    Console.Error.WriteLine($"error: {ex.Message}");
    return 2;
}

var logFolder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.ConfigFolder.TrimEnd('/', '\\'))) ?? ".", "logs");
Log.Logger = ServerLogging.Create(logFolder);
try {
    var (app, store) = await ServerHost.BuildAsync(options, Log.Logger, args);
    var address = options.AddressFor(store.Config.Port);
    await using (app) {
        try {
            await ServerHost.StartAsync(app, store); // a failed start stops the railway and disposes the store
        } catch (Exception ex) when (ServerHost.BindFailure(ex, address) is { } line) {
            // Its port in use or not allowed: one clear line, not a stack trace.
            Log.ForContext(ServerLogging.SaidOnConsole, true).Error("dcc-server could not start: {Reason}", line);
            Console.Error.WriteLine(line);
            return 1;
        }
        if (options.StopOnInputClose) _ = ServerHost.StopWhenInputEndsAsync(Console.In, app.Lifetime);
        await app.WaitForShutdownAsync();
    }
    return 0;
} catch (InvalidOperationException ex) {
    // A config that fails its check: the message lists every error.
    var message = options.LayoutsRoot is { } root ? $"{ex.Message}\nstart another with: dcc-server --layouts {root} <folder>" : ex.Message;
    Log.ForContext(ServerLogging.SaidOnConsole, true).Error("dcc-server could not start: {Reason}", message);
    Console.Error.WriteLine($"error: {message}");
    return 1;
} catch (Exception ex) {
    Log.Fatal(ex, "dcc-server stopped unexpectedly");
    return 1;
} finally {
    await Log.CloseAndFlushAsync();
}
