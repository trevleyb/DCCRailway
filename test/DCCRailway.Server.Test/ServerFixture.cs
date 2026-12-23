using System.Net.Http.Headers;
using System.Net.WebSockets;
using DCCRailway.Server;
using DCCRailway.Server.Endpoints;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DCCRailway.Server.Test;

/// <summary>
/// A running server on a free local port over a temp copy of <c>layout-demo</c> (simulator connections only), with or without a token.
/// Tests get an <see cref="HttpClient"/> and a WebSocket client factory; disposing stops the host and deletes the copy
/// (a server started on a folder it was given, <see cref="StartOnAsync"/>, leaves the folder).
/// </summary>
public sealed class ServerFixture : IAsyncDisposable {
    private readonly string? _root;
    private readonly WebApplication _app;

    private ServerFixture(string? root, string folder, WebApplication app, ConfigStore store, string? token) {
        _root = root;
        Folder = folder;
        _app = app;
        Store = store;
        Token = token;
        BaseAddress = new Uri(app.Urls.First());
        Http = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        if (app.Services.GetService<ThrottleListener>() is { Urls: [var throttle, ..] }) {
            ThrottleAddress = new Uri(throttle);
            Throttle = new HttpClient { BaseAddress = ThrottleAddress, Timeout = TimeSpan.FromSeconds(30) };
        }
    }

    /// <summary>The throttle port's address; null when the server has none (the default: the fixture gives <c>--urls</c>).</summary>
    public Uri? ThrottleAddress { get; }

    /// <summary>A client with no credentials on the throttle port (null without one).</summary>
    public HttpClient? Throttle { get; }

    /// <summary>A client on the throttle port sending <paramref name="token"/> as a bearer token.</summary>
    public HttpClient ThrottleWithToken(string token) {
        var client = new HttpClient { BaseAddress = ThrottleAddress, Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>The WebSocket address of <paramref name="path"/> on the throttle port.</summary>
    public Uri ThrottleWebSocketUri(string path) => new(new UriBuilder(ThrottleAddress!) { Scheme = "ws", Path = "", Query = "" }.Uri, path);

    /// <summary>The temp config folder the server runs on.</summary>
    public string Folder { get; }

    /// <summary>The server's store, as the host opened it.</summary>
    public ConfigStore Store { get; }

    public string? Token { get; }

    /// <summary>The event stream's test seams for this server.</summary>
    internal EventStream.Seams EventSeams => _app.Services.GetRequiredService<EventStream.Seams>();

    /// <summary>Every route the server maps, as <c>(method, template)</c>; a route with no method filter has an empty method.</summary>
    internal IEnumerable<(string Method, string Template)> Routes => ((IEndpointRouteBuilder)_app).DataSources
        .SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
        .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [""]).Select(m => (m, e.RoutePattern.RawText ?? "")));

    internal RequestSeams RequestSeams => _app.Services.GetRequiredService<RequestSeams>();
    public Uri BaseAddress { get; }

    /// <summary>A client with no credentials.</summary>
    public HttpClient Http { get; }

    /// <param name="logger">The server's log (default: none).</param>
    /// <param name="webRoot">The web app's folder (default: the server's own default, beside the test executable, which has none).</param>
    /// <param name="throttle">Also listen on a throttle port (a free local one), with <paramref name="throttleToken"/>.</param>
    public static async Task<ServerFixture> StartAsync(string? token = null, Serilog.ILogger? logger = null, string? webRoot = null,
                                                       bool throttle = false, string? throttleToken = null, string? throttleUrls = null,
                                                       string? throttleWebRoot = null) {
        var root = NewRoot();
        var folder = CopySample(root);
        var options = new ServerOptions(folder, "http://127.0.0.1:0", token, webRoot) {
            DecodersFolder = DecodersFixture,
            ThrottleUrls = throttleUrls ?? (throttle ? "http://127.0.0.1:0" : null), ThrottleToken = throttleToken, ThrottleWebRoot = throttleWebRoot
        };
        var (app, store) = await ServerHost.BuildAsync(options, logger ?? Serilog.Core.Logger.None);
        await ServerHost.StartAsync(app, store);
        return new ServerFixture(root, folder, app, store, token);
    }

    /// <summary>A server on <paramref name="folder"/> at <paramref name="address"/> (to bring a stopped server back where it was); the folder is left on dispose.</summary>
    public static async Task<ServerFixture> StartOnAsync(string folder, Uri address, string? token = null) {
        var options = new ServerOptions(folder, address.GetLeftPart(UriPartial.Authority), token);
        var (app, store) = await ServerHost.BuildAsync(options, Serilog.Core.Logger.None);
        await ServerHost.StartAsync(app, store);
        return new ServerFixture(null, folder, app, store, token);
    }

    /// <summary>
    /// A server started with <c>--layouts <paramref name="root"/> [<paramref name="layout"/>]</c>, at <paramref name="address"/> when
    /// given; the root is left on dispose.
    /// </summary>
    public static async Task<ServerFixture> StartWithLayoutsAsync(string root, string? layout = null, Uri? address = null) {
        var options = new ServerOptions("", address?.GetLeftPart(UriPartial.Authority) ?? "http://127.0.0.1:0", null) { LayoutsRoot = root, Layout = layout };
        var (app, store) = await ServerHost.BuildAsync(options, Serilog.Core.Logger.None);
        await ServerHost.StartAsync(app, store);
        return new ServerFixture(null, store.Folder, app, store, null);
    }

    /// <summary>The decoder folder test servers read: fixtures written in JMRI's format (never a real JMRI install).</summary>
    public static readonly string DecodersFixture = Path.Combine(AppContext.BaseDirectory, "fixtures", "jmri", "xml", "decoders");

    /// <summary>A fresh temp folder for <see cref="CopySample"/>; the caller deletes it.</summary>
    public static string NewRoot() => Path.Combine(Path.GetTempPath(), "dcc-server-test-" + Guid.NewGuid().ToString("N"));

    /// <summary>Copies <c>layout-demo</c> to <c>layout</c> under <paramref name="root"/> and returns that folder.</summary>
    public static string CopySample(string root) {
        var folder = Path.Combine(root, "layout");
        CopyFolder(Path.Combine(AppContext.BaseDirectory, "Samples", "layout-demo"), folder);
        return folder;
    }

    /// <summary>A client sending <paramref name="token"/> as a bearer token.</summary>
    public HttpClient HttpWithToken(string token) {
        var client = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>A WebSocket client for <paramref name="path"/> (e.g. <c>/api/events</c>), carrying <paramref name="bearer"/> as a header when given.</summary>
    public ClientWebSocket CreateWebSocket(string? bearer = null) {
        var socket = new ClientWebSocket();
        if (bearer is not null) socket.Options.SetRequestHeader("Authorization", "Bearer " + bearer);
        return socket;
    }

    /// <summary>The WebSocket address of <paramref name="path"/> (which may carry a query).</summary>
    public Uri WebSocketUri(string path) => new(new UriBuilder(BaseAddress) { Scheme = "ws", Path = "", Query = "" }.Uri, path);

    /// <summary>Stops the host (as SIGTERM does) without deleting the folder.</summary>
    public Task StopAsync() => _app.StopAsync();

    public async ValueTask DisposeAsync() {
        Http.Dispose();
        await _app.DisposeAsync();
        if (_root is null) return;
        try {
            Directory.Delete(_root, true);
        } catch (IOException) {
            // a leftover temp folder is harmless
        }
    }

    internal static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.GetDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }
}
