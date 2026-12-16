using System.Net;
using System.Text.Json.Nodes;

namespace DCCRailway.Server.Test;

/// <summary><c>GET /api/signal-catalog</c>: the read-only catalog of signal systems and rule books.</summary>
[TestFixture]
public class SignalCatalogEndpointTests {
    private static async Task<JsonNode> BodyAsync(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    [Test]
    public async Task The_catalog_is_served() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/signal-catalog");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var systems = (await BodyAsync(response))["systems"]!.AsArray();
        Assert.That((string)systems[0]!["id"]!, Is.EqualTo("demo"));
        var turnoutSignal = systems[0]!["patterns"]!.AsArray().Single(p => (string)p!["name"]! == "turnout-signal")!;
        var kinds = turnoutSignal["slots"]!.AsArray().Select(s => (string?)s!["kind"]).ToList();
        Assert.That(kinds, Is.EqualTo(new[] { "block", "turnout", "block", "signal", "signal" }));
    }

    [Test]
    public async Task The_catalog_needs_the_token_when_one_is_set() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        Assert.That((await server.Http.GetAsync("/api/signal-catalog")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var client = server.HttpWithToken("s3cret");
        Assert.That((await client.GetAsync("/api/signal-catalog")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
