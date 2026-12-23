using DCCRailway.Server.Endpoints;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Server;

/// <summary>
/// The throttle port: a second, small app in the same process, sharing the main app's store, event sequence and seams. It maps
/// only what a driver needs (state, events, throttle sessions, power, e-stop, a turnout, a route, a loco's picture), so
/// anything else is refused by construction: 403 for any other <c>/api/</c> or <c>/openapi/</c> path. It serves the main web
/// app (as the main port does, with the same fallback), whose front door here is the driver page: <c>/</c> goes to
/// <c>/drive</c> (R7a: the separate throttle app is gone); without a web root, other paths are 404. Its token is its own (see
/// <see cref="TokenAuth"/>).
/// </summary>
public sealed class ThrottleListener : IHostedService, IAsyncDisposable {
    /// <summary>What the throttle port shares with the main app, and its own token check.</summary>
    internal sealed record Parts(ConfigStore Store, EventSequence Sequence, EventStream.Seams StreamSeams, RequestSeams RequestSeams, TokenAuth Auth) {
        /// <summary>Warn at start that the port is open: the main port needs a token and this one has none.</summary>
        public bool WarnOpen { get; init; }

        /// <summary>The web app's folder (the main port's); null or missing: the API only.</summary>
        public string? WebRoot { get; init; }
    }

    private readonly string address;
    private readonly Parts parts;
    private readonly ILogger logger;

    internal ThrottleListener(string address, Parts parts, ILogger logger) {
        this.address = address;
        this.parts = parts;
        this.logger = logger;
    }

    public const string NotHere = "not available on the throttle port";

    private WebApplication? _app;

    /// <summary>The throttle port's token (null: none), for the "Connect a phone" codes.</summary>
    internal string? Token => parts.Auth.Token;

    /// <summary>The addresses it listens on, once started (the real port when it was given as 0).</summary>
    public IReadOnlyList<string> Urls => _app?.Urls.ToList() ?? [];

    public async Task StartAsync(CancellationToken cancellationToken) {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseUrls(address);
        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(ServerHost.HostLogger(logger));
        builder.Services.AddSingleton(parts.Store);
        builder.Services.AddSingleton(parts.Sequence);
        builder.Services.AddSingleton(parts.StreamSeams);
        builder.Services.AddSingleton(parts.RequestSeams);
        builder.Services.AddSingleton(parts.Auth);
        var app = builder.Build();
        app.UseWebSockets();
        app.Use(next => parts.Auth.Middleware(next));
        var files = parts.WebRoot is { } root ? WebFiles.Open(root) : null;
        if (files is not null) {
            app.Use(next => context => { // the driver page is this port's only page (review I3): any other page goes there
                var path = context.Request.Path;
                if (HttpMethods.IsGet(context.Request.Method) && !context.WebSockets.IsWebSocketRequest && !TokenAuth.IsApiPath(path)
                    && !WebFiles.IsAsset(path) && !path.Equals("/drive", StringComparison.OrdinalIgnoreCase)
                    && !path.Equals("/sign-in", StringComparison.OrdinalIgnoreCase) && !files.GetFileInfo(path.Value!.TrimStart('/')).Exists) {
                    context.Response.Redirect("/drive" + context.Request.QueryString);
                    return Task.CompletedTask;
                }
                return next(context);
            });
            WebFiles.Serve(app, files);
        } else {
            logger.Information("No web app at {Root}: the throttle port serves the API only", parts.WebRoot ?? "(none)");
        }
        app.UseRouting();
        ServerHost.UseCommon(app, parts.Sequence, parts.RequestSeams);
        // A route of a driver's matched, or nothing did. (A wrong verb on a driver's path, PUT on a loco's picture say, matches
        // routing's own 405 endpoint, which is no route: refused like any other path.)
        app.Use(next => context => {
            if (context.GetEndpoint() is Microsoft.AspNetCore.Routing.RouteEndpoint) return next(context);
            if (TokenAuth.IsApiPath(context.Request.Path)) return ApiResults.Problem(StatusCodes.Status403Forbidden, NotHere).ExecuteAsync(context);
            if (files is not null) return next(context); // the driver page's fallback below; anything else falls through to 404
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });
        if (files is not null) WebFiles.MapFallback(app, files);
        ServerHost.MapStateAndAuth(app, driverOnly: true);
        EventStream.Map(app, logger);
        ThrottleEndpoints.Map(app);
        CommandEndpoints.MapDriving(app);
        CommandEndpoints.MapLocoImage(app);
        try {
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            await app.DisposeAsync().ConfigureAwait(false);
            throw new ThrottlePortException(address, ex);
        }
        _app = app;
        logger.Information("Throttle port listening on {Urls}", string.Join(", ", app.Urls));
        if (parts.WarnOpen) {
            var port = new Uri(app.Urls.First()).Port;
            logger.Warning("The throttle port {Port} is open to anyone who can reach it (the main port needs a token): give it one with " +
                           "--throttle-token, or turn it off with --throttle-port 0", port);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken) {
        if (_app is { } app) await app.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync() {
        var app = Interlocked.Exchange(ref _app, null);
        if (app is not null) await app.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>The throttle port could not be opened at <see cref="Address"/>; the inner exception says why.</summary>
public sealed class ThrottlePortException(string address, Exception inner)
    : Exception($"cannot listen on the throttle port at {address}: {inner.Message}", inner) {
    public string Address { get; } = address;
}
