using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

[TestFixture]
public class HostTests {
    [Test]
    public async Task State_ReturnsSnapshot() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var snapshot = JsonSerializer.Deserialize<RailwaySnapshot>(await response.Content.ReadAsStringAsync(), ApiJson.Options)!;
        Assert.That(snapshot.Connections.Select(c => c.Id), Is.EquivalentTo(new[] { "sim", "simB" }));
        Assert.That(snapshot.ConfigVersion, Is.EqualTo(server.Store.Version));
        Assert.That(snapshot.Turnouts, Is.Not.Empty);
    }

    [Test]
    public async Task Token_Missing_401() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        var response = await server.Http.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Token_Wrong_401() {
        await using var server = await ServerFixture.StartAsync("s3cret");
        using var client = server.HttpWithToken("s3cre");

        var response = await client.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Token_Right_200() {
        await using var server = await ServerFixture.StartAsync("s3cret");
        using var client = server.HttpWithToken("s3cret");

        var response = await client.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task NoToken_Open() {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.HttpWithToken("anything");

        Assert.That((await server.Http.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await client.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Token_WebSocketRequest_AcceptsQueryToken_RestDoesNot() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        // The query token is only for WebSocket upgrades; a plain REST call needs the header.
        var rest = await server.Http.GetAsync("/api/state?token=s3cret");
        Assert.That(rest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // An upgrade request without or with a wrong token is refused before any socket is accepted.
        using var noToken = server.CreateWebSocket();
        Assert.ThrowsAsync<WebSocketException>(async () => await noToken.ConnectAsync(server.WebSocketUri("/api/events"), CancellationToken.None));
        using var wrong = server.CreateWebSocket();
        Assert.ThrowsAsync<WebSocketException>(async () => await wrong.ConnectAsync(server.WebSocketUri("/api/events?token=nope"), CancellationToken.None));
    }

    /// <summary>A host that cannot start (its address is in use) stops the railway and disposes the store before it fails.</summary>
    [Test]
    public async Task StartFails_AddressInUse_StopsTheServiceAndDisposesTheStore() {
        using var taken = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        var port = ((IPEndPoint)taken.LocalEndpoint).Port;
        var root = ServerFixture.NewRoot();
        try {
            var folder = ServerFixture.CopySample(root);
            var (app, store) = await ServerHost.BuildAsync(new ServerOptions(folder, $"http://127.0.0.1:{port}", null), Serilog.Core.Logger.None);
            await using (app) {
                Assert.CatchAsync<Exception>(async () => await ServerHost.StartAsync(app, store));

                Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.EditAsync([], CancellationToken.None), "the store is disposed");
                Assert.That(store.Service.Connections.Values.Select(c => c.State),
                    Is.All.Not.EqualTo(DCCRailway.Controller.Connections.ConnectionState.Connected), "the railway service is stopped");
            }
        } finally {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public async Task Shutdown_DisposesStore() {
        var server = await ServerFixture.StartAsync();
        try {
            await server.StopAsync();

            // A disposed store refuses every operation, so nothing holds the folder any more.
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await server.Store.EditAsync([], CancellationToken.None));
            Assert.DoesNotThrow(() => File.Move(Path.Combine(server.Folder, "railway.json"), Path.Combine(server.Folder, "railway.moved")));
        } finally {
            await server.DisposeAsync();
        }
    }
}
