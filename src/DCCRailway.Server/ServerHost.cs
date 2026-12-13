using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Server.Endpoints;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.DependencyInjection;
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

        var plugins = new ConnectionPluginRegistry(logger);
        plugins.ScanFolder(AppContext.BaseDirectory);
        var store = await ConfigStore.OpenAsync(options.ConfigFolder, plugins, logger);
        try {
            var builder = WebApplication.CreateBuilder(args ?? []);
            builder.WebHost.UseUrls(options.Urls);
            builder.Logging.ClearProviders();
            // The hosting "Request starting ... ?token=..." line carries the query string, so a WebSocket's token: ASP.NET Core's own
            // logs below Warning never reach the log. (AddSerilog replaces the logger factory, so a Logging filter would not apply:
            // the filter is Serilog's, in front of the given logger, which keeps its own levels and sinks.)
            var hostLogger = new LoggerConfiguration().MinimumLevel.Verbose()
                .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
                .WriteTo.Logger(logger).CreateLogger();
            builder.Logging.AddSerilog(hostLogger);
            builder.Services.AddSingleton(store);
            builder.Services.AddSingleton(new TokenAuth(options.Token));
            builder.Services.AddSingleton(new EventStream.Seams());
            var requestSeams = new RequestSeams();
            builder.Services.AddSingleton(requestSeams);
            var sequence = new EventSequence(store);
            builder.Services.AddSingleton(sequence);
            builder.Services.AddHostedService(_ => new StoreShutdown(store));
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
            if (webFiles is not null) {
                // After the token check, which guards /api/ and /openapi/ before any file could answer there.
                app.UseStaticFiles(new StaticFileOptions { FileProvider = webFiles, ContentTypeProvider = ContentTypes() });
                app.Lifetime.ApplicationStopped.Register(webFiles.Dispose);
            }
            app.UseRouting(); // explicit, after the static files: a file is served before any endpoint is matched
            // Every reply says how far the event sequence had got when it was sent: a client that has seen that far has seen
            // everything the request did.
            app.Use(next => context => {
                context.Response.OnStarting(() => {
                    context.Response.Headers[EventSequence.Header] = sequence.Current.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return Task.CompletedTask;
                });
                return next(context);
            });
            app.Use(next => async context => {
                if (requestSeams.BeforeRequest is { } before) await before(context);
                await next(context);
            });
            ConfigEndpoints.Map(app);
            CommandEndpoints.Map(app);
            EventStream.Map(app, logger);
            app.MapOpenApi(); // /openapi/v1.json
            app.MapGet("/api/state", (EventSequence seq) => Results.Json(seq.Snapshot(), ApiJson.Options));
            // Open, so the web app's sign-in page knows whether to ask for a token.
            app.MapGet("/api/auth", (TokenAuth auth) => Results.Json(new AuthStatus(auth.Required), ApiJson.Options));
            MapWebApp(app, webFiles, webRoot, logger);
            return (app, store);
        } catch {
            await store.DisposeAsync();
            throw;
        }
    }

    /// <summary>The reply of <c>GET /api/auth</c>.</summary>
    private sealed record AuthStatus(bool TokenRequired);

    /// <summary>The default content types plus Blazor's (<c>.dat</c>, <c>.blat</c> and <c>.br</c> are unknown to it).</summary>
    private static FileExtensionContentTypeProvider ContentTypes() {
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".dat"] = "application/octet-stream";
        types.Mappings[".blat"] = "application/octet-stream";
        types.Mappings[".br"] = "application/octet-stream";
        return types;
    }

    /// <summary>
    /// Anything that matches no file or route, is not under /api/ or /openapi/, and is a plain GET gets the app's index.html, so a deep link
    /// reaches the client-side router. No web root: the server is API-only and says so once.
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
            var index = webFiles.GetFileInfo("index.html");
            if (context.GetEndpoint() is not null || !HttpMethods.IsGet(request.Method) || context.WebSockets.IsWebSocketRequest
                || TokenAuth.IsApiPath(request.Path) || request.Path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase) || !index.Exists) {
                await next(context);
                return;
            }
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.SendFileAsync(index, context.RequestAborted);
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
