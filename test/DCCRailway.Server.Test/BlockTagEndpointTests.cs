using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace DCCRailway.Server.Test;

/// <summary><c>POST /api/blocks/{id}/tag</c>: a train tag set or cleared by hand.</summary>
[TestFixture]
public class BlockTagEndpointTests {
    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<JsonNode> BodyAsync(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private static async Task<string> ErrorAsync(HttpResponseMessage response) {
        var error = (await BodyAsync(response))["errors"]![0]!;
        return error is JsonObject o ? (string)o["message"]! : (string)error!;
    }

    [Test]
    public async Task Post_sets_the_tag_and_answers_it() {
        await using var server = await ServerFixture.StartAsync();

        var set = await server.Http.PostAsync("/api/blocks/B/tag", Json("""{"tag":" 4472 "}"""));
        Assert.That(set.StatusCode, Is.EqualTo(HttpStatusCode.OK), await set.Content.ReadAsStringAsync());
        Assert.That((await BodyAsync(set)).ToJsonString(), Is.EqualTo("""{"block":"B","tag":"4472"}"""));
        Assert.That(server.Store.Service.State.BlockTag("B"), Is.EqualTo("4472"));
        var state = JsonNode.Parse(await server.Http.GetStringAsync("/api/state"))!;
        Assert.That((string?)state["blocks"]!.AsArray().Single(b => (string)b!["id"]! == "B")!["tag"], Is.EqualTo("4472"));

        var cleared = await server.Http.PostAsync("/api/blocks/B/tag", Json("""{"tag":null}"""));
        Assert.That((await BodyAsync(cleared)).ToJsonString(), Is.EqualTo("""{"block":"B"}"""), "a cleared tag is left out, as every null is");
        Assert.That(server.Store.Service.State.BlockTag("B"), Is.Null);
    }

    [Test]
    public async Task A_long_tag_is_400() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/blocks/B/tag", Json("""{"tag":"Flying Scotsman"}"""));

        Assert.That((reply.StatusCode, await ErrorAsync(reply)), Is.EqualTo((HttpStatusCode.BadRequest, "tag must be at most 12 characters")));
    }

    [Test]
    public async Task An_unknown_block_is_404() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/blocks/Z/tag", Json("""{"tag":"1"}"""));

        Assert.That((reply.StatusCode, await ErrorAsync(reply)), Is.EqualTo((HttpStatusCode.NotFound, "no block called 'Z'")));
    }

    [Test]
    public async Task The_throttle_port_refuses_it() {
        await using var server = await ServerFixture.StartAsync(throttle: true);

        var reply = await server.Throttle!.PostAsync("/api/blocks/B/tag", Json("""{"tag":"1"}"""));

        Assert.That((reply.StatusCode, await ErrorAsync(reply)), Is.EqualTo((HttpStatusCode.Forbidden, "not available on the throttle port")));
    }
}
