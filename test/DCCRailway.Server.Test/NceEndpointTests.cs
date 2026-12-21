using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DCCRailway.Server.Test;

/// <summary>The NCE plugins' own endpoints: the cab bus, for a saved connection and for the Add form.</summary>
[TestFixture]
public class NceEndpointTests {
    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<string> ErrorAsync(HttpResponseMessage response) {
        var error = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["errors"]![0]!;
        return error is JsonObject o ? (string)o["message"]! : (string)error!;
    }

    /// <summary>A server with an NCE connection 'pc' on a port that isn't there (it runs, retrying).</summary>
    private static async Task<ServerFixture> WithNceAsync() {
        var server = await ServerFixture.StartAsync();
        var added = await server.Http.PostAsync("/api/connections",
            Json("""{"id":"pc","plugin":"NCEPowerCab","settings":{"adapter":"NCEUSBSerial","port":"/dev/dcc-test-none"}}"""));
        Assert.That(added.StatusCode, Is.EqualTo(HttpStatusCode.Created), await added.Content.ReadAsStringAsync());
        return server;
    }

    [Test]
    public async Task An_unsaved_scan_on_a_port_in_use_is_refused() {
        await using var server = await WithNceAsync();

        var reply = await server.Http.PostAsync("/api/plugins/nce/cab-bus", Json("""{"plugin":"NCEPowerCab","settings":{"port":"/DEV/dcc-test-none"}}"""));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorAsync(reply), Is.EqualTo("'pc' is using that port: use it from its own page"));
    }

    [Test]
    public async Task An_unsaved_scan_on_a_missing_port_says_so() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/plugins/nce/cab-bus", Json("""{"plugin":"NCEPowerCab","settings":{"port":"/dev/dcc-test-missing"}}"""));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorAsync(reply), Does.StartWith("could not open /dev/dcc-test-missing"));
    }

    [Test]
    public async Task An_unsaved_scan_without_a_port_is_400() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/plugins/nce/cab-bus", Json("""{"plugin":"NCEPowerCab","settings":{}}"""));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorAsync(reply), Is.EqualTo("choose the port the NCE adapter is on"));
    }

    [Test]
    public async Task An_unsaved_scan_for_another_plugin_is_400() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/plugins/nce/cab-bus", Json("""{"plugin":"Simulator","settings":{"port":"/dev/x"}}"""));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorAsync(reply), Is.EqualTo("'Simulator' is not an NCE plugin"));
    }

    [Test]
    public async Task A_saved_nce_connection_not_connected_is_409() {
        await using var server = await WithNceAsync();

        var reply = await server.Http.GetAsync("/api/connections/pc/nce/cab-bus");

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorAsync(reply), Is.EqualTo("connect 'pc' first"));
    }
}
