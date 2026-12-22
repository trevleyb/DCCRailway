using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Service.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>
/// The NCE plugins' own endpoints: what is on the cab bus (<see cref="NceConnection.ReadCabBusAsync"/>), for a running
/// connection and for settings not saved yet. An unsaved scan opens its own connection for the scan and always closes it;
/// one runs at a time, and never on a port a running connection holds.
/// </summary>
public sealed class NceEndpoints : IConnectionEndpoints {
    public const string Route = "nce";

    private static readonly SemaphoreSlim UnsavedScan = new(1, 1);

    public void MapConnection(RouteGroupBuilder group) =>
        group.MapGet("/cab-bus", async (string id, IPluginConnections connections, CancellationToken ct) => {
            var connection = (NceConnection)connections.Live(id, Route);
            return Results.Json(await connection.ReadCabBusAsync(ct).ConfigureAwait(false), ApiJson.Options);
        }).Produces<NceCabBusReply>().WithTags("NCE");

    public void MapUnsaved(RouteGroupBuilder group) =>
        group.MapPost("/cab-bus", async (NceCabBusRequest request, IPluginConnections connections, CancellationToken ct) =>
            Results.Json(await ScanUnsavedAsync(request, connections, ct).ConfigureAwait(false), ApiJson.Options))
             .Produces<NceCabBusReply>().WithTags("NCE");

    private static async Task<NceCabBusReply> ScanUnsavedAsync(NceCabBusRequest request, IPluginConnections connections, CancellationToken ct) {
        if (!connections.Plugins.TryGet(request.Plugin ?? "", out var plugin) || !string.Equals(plugin.Route, Route, StringComparison.Ordinal)) {
            throw new FormatException($"'{request.Plugin}' is not an NCE plugin");
        }
        var settings = request.Settings ?? new NceSettings();
        if (settings.Problems() is [var problem, ..]) throw new FormatException(problem);
        if (connections.HeldBy(settings.Holds) is { } holder) throw new PluginRefusedException($"'{holder}' is using that port: use it from its own page");
        if (!UnsavedScan.Wait(0)) throw new PluginRefusedException("a cab bus scan is already running");
        try {
            var config = new ConnectionConfig {
                Id = "unsaved", Plugin = plugin.Name, Settings = JsonSerializer.SerializeToElement(settings, ApiJson.ConfigOptions),
                NoPolling = true // the scan alone reads the cab bus
            };
            var connection = connections.Plugins.Create(config);
            string? reason = null;
            void OnEvent(object? _, RailwayEvent e) {
                if (e is ConnectionStateChanged { Reason: { } r }) Volatile.Write(ref reason, r);
            }
            connection.EventRaised += OnEvent;
            try {
                // A failed open does not throw: the connection says Faulted (and would retry; disconnecting stops that).
                await connection.ConnectAsync(ct).ConfigureAwait(false);
                if (connection.State != ConnectionState.Connected) {
                    throw new PluginRefusedException($"could not open {settings.Port}: {Volatile.Read(ref reason) ?? connection.State.ToString().ToLowerInvariant()}");
                }
                return await ((NceConnection)connection).ReadCabBusAsync(ct).ConfigureAwait(false);
            } finally {
                connection.EventRaised -= OnEvent;
                try {
                    await connection.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
                } catch (Exception) {
                    // the scan's answer stands; closing is best effort
                }
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        } finally {
            UnsavedScan.Release();
        }
    }
}
