using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Server.Endpoints;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Server;

/// <summary>Builds the server: opens the config store, then the web app that serves it.</summary>
public static class ServerHost {
    /// <summary>
    /// Opens the config folder (the railway service starts and connects), then builds the app, with the store a singleton. Nothing
    /// is listening yet: the caller runs the app. The store is stopped and disposed when the app stops.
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
            builder.Logging.AddSerilog(logger);
            builder.Services.AddSingleton(store);
            builder.Services.AddSingleton(new TokenAuth(options.Token));
            builder.Services.AddSingleton(new EventStream.Seams());
            var requestSeams = new RequestSeams();
            builder.Services.AddSingleton(requestSeams);
            var sequence = new EventSequence(store);
            builder.Services.AddSingleton(sequence);
            builder.Services.AddHostedService(_ => new StoreShutdown(store));

            var app = builder.Build();
            app.UseWebSockets();
            app.Use(next => app.Services.GetRequiredService<TokenAuth>().Middleware(next));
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
            app.MapGet("/api/state", (EventSequence seq) => Results.Json(seq.Snapshot(), ApiJson.Options));
            return (app, store);
        } catch {
            await store.DisposeAsync();
            throw;
        }
    }

    /// <summary>Stops the railway service and disposes the store when the host stops (SIGTERM, Ctrl+C), as <c>dcc run</c> does on exit.</summary>
    private sealed class StoreShutdown(ConfigStore store) : IHostedService {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task StopAsync(CancellationToken cancellationToken) {
            // The store's current service: a restart may have replaced the one it started with.
            await store.Service.StopAsync(CancellationToken.None);
            await store.DisposeAsync();
        }
    }
}
