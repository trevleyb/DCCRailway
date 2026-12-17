using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Server.Endpoints;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using Serilog;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Server;

/// <summary>Builds the server: opens the config store, then the web app that serves it.</summary>
public static class ServerHost {
    /// <summary>
    /// Opens the config folder (the railway service starts and connects), then builds the app, with the store a singleton. Nothing
    /// is listening yet: the caller starts the app with <see cref="StartAsync"/>. The store is stopped and disposed when the app
    /// stops, or when it fails to start.
    /// </summary>
    /// <exception cref="InvalidOperationException">the config fails its check; the message lists every error.</exception>
    public static async Task<(WebApplication App, ConfigStore Store)> BuildAsync(ServerOptions options, ILogger logger, string[]? args = null) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options = options.Resolve(); // with --layouts: the folder to start on

        var plugins = new ConnectionPluginRegistry(logger);
        plugins.ScanFolder(AppContext.BaseDirectory);
        var store = await ConfigStore.OpenAsync(options.ConfigFolder, plugins, logger);
        try {
            var builder = WebApplication.CreateBuilder(args ?? []);
            // --urls, else --port, else the folder's railway.json port, else port 80; read only here, at start.
            builder.WebHost.UseUrls(options.AddressFor(store.Config.Port));
            builder.Logging.ClearProviders();
            builder.Logging.AddSerilog(HostLogger(logger));
            builder.Services.AddSingleton(store);
            builder.Services.AddSingleton(plugins);
            var layouts = new ServerLayouts(options.LayoutsRoot is { } root ? new LayoutFolders(root) : null, logger);
            builder.Services.AddSingleton(layouts);
            if (options.Layout is { } started) layouts.Remember(started);
            builder.Services.AddSingleton(new SystemEndpoints.TestGate());
            builder.Services.AddSingleton(new TokenAuth(options.Token));
            var streamSeams = new EventStream.Seams();
            builder.Services.AddSingleton(streamSeams);
            var requestSeams = new RequestSeams();
            builder.Services.AddSingleton(requestSeams);
            var sequence = new EventSequence(store);
            builder.Services.AddSingleton(sequence);
            builder.Services.AddHostedService(_ => new StoreShutdown(store));
            // After StoreShutdown: hosted services stop in reverse order, so the throttle port closes before the railway stops.
            if (options.ThrottleAddressFor(store.Config.Port) is { } throttleAddress) {
                // Open beside a guarded main port: said at start, so nobody gets an open port without knowing.
                var throttleParts = new ThrottleListener.Parts(store, sequence, streamSeams, requestSeams, new TokenAuth(options.ThrottleToken, options.Token)) {
                    WarnOpen = options.Token is not null && options.ThrottleToken is null
                };
                builder.Services.AddSingleton(_ => new ThrottleListener(throttleAddress, throttleParts, logger));
                builder.Services.AddHostedService(sp => sp.GetRequiredService<ThrottleListener>());
            }
            builder.Services.TryAddEnumerable(ServiceDescriptor.Transient<IApiDescriptionProvider, RequestBodies.Descriptions>());
            builder.Services.AddOpenApi(o => o.AddDocumentTransformer((document, _, _) => {
                document.Info.Title = "DCCRailway server API";
                document.Info.Description = "REST routes for the railway's config and commands, and the /api/events WebSocket (a snapshot, then events). "
                    + "With a token set, send Authorization: Bearer <token> (a WebSocket may use ?token=<token>). Only /api/ and /openapi/ need it: the web app's files and GET /api/auth are open.";
                // The event stream is a bare request delegate, which the generator cannot describe: list it by hand.
                document.Paths ??= [];
                document.Paths["/api/events"] = new OpenApiPathItem {
                    Operations = new Dictionary<HttpMethod, OpenApiOperation> {
                        [HttpMethod.Get] = new() {
                            Summary = "WebSocket upgrade for the event stream",
                            Description = "The first frame is a snapshot, then one JSON message per event, each with a seq (an event the API does not carry is "
                                          + "a bare {type:seq}). After a restart: restarted, then a snapshot; after a failed restart: restartRequired. "
                                          + "When nothing has been sent for 5 seconds, {type:heartbeat} (no seq; not an event). "
                                          + "A client more than 1000 events behind is closed with code 1013 and should reconnect.",
                            Responses = new OpenApiResponses { ["101"] = new OpenApiResponse { Description = "Switching protocols: the WebSocket is open." } }
                        }
                    }
                };
                return Task.CompletedTask;
            }));

            var app = builder.Build();
            app.UseWebSockets();
            app.Use(next => app.Services.GetRequiredService<TokenAuth>().Middleware(next));
            var webRoot = options.WebRoot ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
            var webFiles = Directory.Exists(webRoot) ? new PhysicalFileProvider(Path.GetFullPath(webRoot)) : null;
            var contentTypes = WebFiles.ContentTypes();
            if (webFiles is not null) {
                // After the token check, which guards /api/ and /openapi/ before any file could answer there.
                // A compressed copy is picked first; UseStaticFiles then serves whichever file the request now names.
                app.Use(next => WebFiles.PickCopy(next, webFiles));
                app.UseStaticFiles(new StaticFileOptions {
                    FileProvider = webFiles, ContentTypeProvider = contentTypes, OnPrepareResponse = WebFiles.PrepareResponse(webFiles, contentTypes)
                });
                app.Lifetime.ApplicationStopped.Register(webFiles.Dispose);
            }
            app.UseRouting(); // explicit, after the static files: a file is served before any endpoint is matched
            UseCommon(app, sequence, requestSeams);
            ConfigEndpoints.Map(app);
            CommandEndpoints.Map(app);
            SystemEndpoints.Map(app);
            LayoutEndpoints.Map(app);
            ThrottleEndpoints.Map(app);
            EventStream.Map(app, logger);
            app.MapOpenApi(); // /openapi/v1.json
            MapStateAndAuth(app);
            MapWebApp(app, webFiles, webRoot, logger);
            return (app, store);
        } catch {
            await store.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// The log for ASP.NET Core's own messages: Warning and up only, because the hosting "Request starting ... ?token=..." line
    /// carries the query string, so a WebSocket's token. (AddSerilog replaces the logger factory, so a Logging filter would not
    /// apply: the filter is Serilog's, in front of the given logger, which keeps its own levels and sinks.)
    /// </summary>
    internal static ILogger HostLogger(ILogger logger) => new LoggerConfiguration().MinimumLevel.Verbose()
        .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
        // A port in use or not allowed is said in one line by whoever starts the server (BindFailure): not as the host's stack trace.
        .Filter.ByExcluding(e => e.Exception is { } ex && BindFailure(ex, "") is not null)
        .WriteTo.Logger(logger).CreateLogger();

    /// <summary>
    /// What every request on either port gets, after routing: the <c>X-Dcc-Seq</c> header (how far the event sequence had got when
    /// the reply was sent, so a client that has seen that far has seen everything the request did), and the test seam.
    /// </summary>
    internal static void UseCommon(WebApplication app, EventSequence sequence, RequestSeams seams) {
        app.Use(next => context => {
            context.Response.OnStarting(() => {
                context.Response.Headers[EventSequence.Header] = sequence.Current.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Task.CompletedTask;
            });
            return next(context);
        });
        app.Use(next => async context => {
            if (seams.BeforeRequest is { } before) await before(context);
            await next(context);
        });
    }

    /// <summary><c>GET /api/state</c>, and <c>GET /api/auth</c> (open, so a sign-in page knows whether to ask for a token).</summary>
    internal static void MapStateAndAuth(IEndpointRouteBuilder app) {
        app.MapGet("/api/state", (EventSequence seq) => Results.Json(seq.Snapshot(), ApiJson.Options)).Produces<RailwaySnapshot>();
        app.MapGet("/api/auth", (TokenAuth auth) => Results.Json(new AuthStatus(auth.Required), ApiJson.Options)).Produces<AuthStatus>();
    }

    /// <summary>
    /// Anything that matches no file or route, is not under /api/ or /openapi/, is not a missing asset (<see cref="WebFiles.IsAsset"/>: a
    /// 404) and is a plain GET gets the app's index.html, so a deep link reaches the client-side router. No web root: the server is API-only and says so once.
    /// </summary>
    private static void MapWebApp(WebApplication app, PhysicalFileProvider? webFiles, string webRoot, ILogger logger) {
        if (webFiles is null) {
            logger.Information("No web root at {WebRoot}: serving the API only", webRoot);
            return;
        }
        // Middleware, not a fallback endpoint: a catch-all endpoint would also match a wrong-verb request to a real API route and
        // turn its 405 into a 404. After UseRouting, an endpoint is set for every route that matched (a 405 included); none set
        // means nothing matched. Static files have already had their turn.
        app.Use(next => async context => {
            var request = context.Request;
            if (context.GetEndpoint() is not null || !HttpMethods.IsGet(request.Method) || context.WebSockets.IsWebSocketRequest
                || TokenAuth.IsApiPath(request.Path) || WebFiles.IsAsset(request.Path) || !webFiles.GetFileInfo("index.html").Exists) {
                await next(context);
                return;
            }
            await WebFiles.SendIndexAsync(context, webFiles);
        });
    }

    /// <summary>
    /// Starts <paramref name="app"/> (binds its addresses). If it cannot start (an address in use, say), the railway service is
    /// stopped and the store disposed before the error is rethrown, as a clean stop does: nothing keeps a port or the folder.
    /// </summary>
    public static async Task StartAsync(WebApplication app, ConfigStore store) {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(store);
        try {
            await app.StartAsync();
        } catch {
            // The hosted StoreShutdown never ran (or never will): do its work here.
            await StopStoreAsync(store);
            throw;
        }
    }

    /// <summary>
    /// The one line to show when <see cref="StartAsync"/> failed because the server could not listen on its port (<paramref name="urls"/>,
    /// the address it was given): the port, why (already in use, or permission denied) and how to choose another. Null for any
    /// other failure.
    /// </summary>
    public static string? BindFailure(Exception failure, string urls) {
        ArgumentNullException.ThrowIfNull(failure);
        for (var e = failure; e is not null; e = e.InnerException) {
            if (e is ThrottlePortException throttle) {
                return BindReason(throttle) is { } why
                    ? $"error: cannot listen on the throttle port {PortOf(throttle.Address)}: {why}. Choose another with --throttle-port <n>, or 0 to turn it off."
                    : null;
            }
        }
        return BindReason(failure) is { } reason
            ? $"error: cannot listen on port {PortOf(urls)}: {reason}. Choose another port with --port <n>, or \"port\" in railway.json."
            : null;
    }

    /// <summary>Why <paramref name="failure"/> could not listen (in use, or not allowed); null when that is not what it is.</summary>
    private static string? BindReason(Exception failure) {
        for (var e = failure; e is not null; e = e.InnerException) {
            if (e is Microsoft.AspNetCore.Connections.AddressInUseException
                || e is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.AddressAlreadyInUse })
                return "it is already in use";
            if (e is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.AccessDenied })
                return "permission denied (on Linux a port below 1024 needs root or CAP_NET_BIND_SERVICE)";
        }
        return null;
    }

    /// <summary>The port of the first address in <paramref name="urls"/> (a wildcard host such as * or + is read as any host).</summary>
    private static string PortOf(string urls) {
        var first = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? urls;
        var parsed = first.Replace("://*", "://any", StringComparison.Ordinal).Replace("://+", "://any", StringComparison.Ordinal);
        return Uri.TryCreate(parsed, UriKind.Absolute, out var uri) ? uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) : first;
    }

    /// <summary>Stops the store's current service (a restart may have replaced the one it started with), then disposes the store, even if the stop throws.</summary>
    private static async Task StopStoreAsync(ConfigStore store) {
        try {
            await store.Service.StopAsync(CancellationToken.None);
        } finally {
            await store.DisposeAsync();
        }
    }

    /// <summary>Stops the railway service and disposes the store when the host stops (SIGTERM, Ctrl+C), as <c>dcc run</c> does on exit.</summary>
    private sealed class StoreShutdown(ConfigStore store) : IHostedService {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => StopStoreAsync(store);
    }
}

/// <summary>The layouts the server keeps (<c>--layouts</c>); <see cref="Folders"/> is null when it was started on one folder.</summary>
public sealed class ServerLayouts(LayoutFolders? folders, ILogger logger) {
    public LayoutFolders? Folders { get; } = folders;

    /// <summary>Notes the layout loaded; a root that cannot be written to only costs the next start its default.</summary>
    public void Remember(string layout) {
        if (Folders is null) return;
        try {
            Folders.RememberLoaded(layout);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            logger.Warning(ex, "Cannot note the layout loaded in {Root}: {Reason}", Folders.Root, ex.Message);
        }
    }
}
