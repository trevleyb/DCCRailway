using System.Net.Http.Headers;
using System.Text.Json;

namespace DCCRailway.Launcher.Core;

/// <summary>A connection as the server reports it: its state ("Connected", "Disconnected", …) and track power.</summary>
public sealed record ConnectionStatus(string Id, string Plugin, string State, bool? Power, string? Reason);

/// <summary>What the server says about itself, from <c>/api/state</c>: the layout's name and each connection.</summary>
public sealed record RailwayStatus(string? Layout, IReadOnlyList<ConnectionStatus> Connections);

/// <summary>Asks a running server how it is, at <c>http://localhost:&lt;port&gt;/api/state</c>.</summary>
public static class ServerStatus {
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };

    public static Uri Address(int port) => new($"http://localhost:{port}/");

    /// <summary>Whether a DCCRailway server answers on the port (a refused token counts: something of ours is there).</summary>
    public static async Task<bool> AnswersAsync(int port, CancellationToken cancel = default) {
        try {
            using var reply = await Http.GetAsync(new Uri(Address(port), "api/state"), cancel);
            return reply.IsSuccessStatusCode || (int)reply.StatusCode == 401 && reply.Headers.WwwAuthenticate.Any(h => h.Scheme == "Bearer");
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) {
            return false;
        }
    }

    /// <summary>The server's state; null when it does not answer, or refuses the token.</summary>
    public static async Task<RailwayStatus?> ReadAsync(int port, string? token, CancellationToken cancel = default) {
        try {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Address(port), "api/state"));
            if (token is { Length: > 0 }) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var reply = await Http.SendAsync(request, cancel);
            if (!reply.IsSuccessStatusCode) return null;
            return Parse(await reply.Content.ReadAsStringAsync(cancel));
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) {
            return null;
        }
    }

    /// <summary>The parts of a <c>/api/state</c> reply the launcher shows.</summary>
    public static RailwayStatus Parse(string json) {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? layout = null;
        if (root.TryGetProperty("config", out var config) && config.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String) layout = name.GetString();
        var connections = new List<ConnectionStatus>();
        if (root.TryGetProperty("connections", out var list) && list.ValueKind == JsonValueKind.Array) {
            foreach (var c in list.EnumerateArray()) {
                string? Text(string key) => c.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()
                    : c.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetRawText() : null;
                bool? power = c.TryGetProperty("power", out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.GetBoolean() : null;
                connections.Add(new ConnectionStatus(Text("id") ?? "?", Text("plugin") ?? "?", Text("state") ?? "Unknown", power, Text("reason")));
            }
        }
        return new RailwayStatus(layout, connections);
    }
}
