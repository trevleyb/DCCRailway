using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary><c>/api/programming/read</c>, <c>/api/programming/write</c> and <c>/api/locos/{id}/cvs</c>, on the demo's simulators.</summary>
[TestFixture]
public class ProgrammingEndpointTests {
    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<T> Ok<T>(HttpResponseMessage response) {
        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
        return JsonSerializer.Deserialize<T>(text, ApiJson.Options)!;
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response) {
        var error = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["errors"]![0]!;
        return error is JsonObject o ? (string)o["message"]! : (string)error!;
    }

    [Test]
    public async Task A_read_answers_each_cvs_value() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Ok<CvReply>(await server.Http.PostAsync("/api/programming/read", Json("""{ "cvs": [1, 29], "connection": "sim" }""")));

        Assert.That(reply.Connection, Is.EqualTo("sim"));
        Assert.That(reply.Results.Select(r => (r.Cv, r.Value, r.Error)), Is.EqualTo(new[] { (1, (byte?)3, (string?)null), (29, (byte?)6, null) }));
    }

    [Test]
    public async Task A_write_then_read_gives_the_new_value() {
        await using var server = await ServerFixture.StartAsync();

        var written = await Ok<CvReply>(await server.Http.PostAsync("/api/programming/write",
            Json("""{ "writes": [{ "cv": 1, "value": 44 }], "connection": "sim" }""")));
        var read = await Ok<CvReply>(await server.Http.PostAsync("/api/programming/read", Json("""{ "cvs": [1], "connection": "sim" }""")));

        Assert.That(written.Results.Single().Value, Is.EqualTo(44));
        Assert.That(read.Results.Single().Value, Is.EqualTo(44));
    }

    [Test]
    public async Task A_write_on_the_main_with_the_power_on_answers_the_loco() {
        await using var server = await ServerFixture.StartAsync();
        (await server.Http.PostAsync("/api/power", Json("""{ "on": true }"""))).EnsureSuccessStatusCode();

        var reply = await Ok<CvMainReply>(await server.Http.PostAsync("/api/locos/gp9/cvs", Json("""{ "writes": [{ "cv": 3, "value": 9 }] }""")));

        Assert.That((reply.Loco, reply.Results.Single().Value), Is.EqualTo(("gp9", (byte?)9)));
    }

    [Test]
    public async Task A_refusal_is_409_with_its_words() {
        await using var server = await ServerFixture.StartAsync();
        // Off, said: a power not known since the start is refused in other words (ProgrammingDeskTests).
        (await server.Http.PostAsync("/api/power", Json("""{ "on": false, "connection": "sim" }"""))).EnsureSuccessStatusCode();

        var reply = await server.Http.PostAsync("/api/locos/gp9/cvs", Json("""{ "writes": [{ "cv": 3, "value": 9 }] }"""));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorAsync(reply), Does.StartWith("turn the power on"));
    }

    [TestCase("""{ "cvs": [0], "connection": "sim" }""")]
    [TestCase("""{ "cvs": [], "connection": "sim" }""")]
    [TestCase("""{ "connection": "sim" }""")]
    [TestCase("""{ "cvs": ["one"] }""")]
    [TestCase("not json")]
    public async Task A_bad_read_is_400(string body) {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/programming/read", Json(body));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await reply.Content.ReadAsStringAsync());
    }

    [TestCase("""{ "writes": [{ "cv": 1, "value": 256 }], "connection": "sim" }""")]
    [TestCase("""{ "writes": [{ "cv": 1, "value": 1 }, { "cv": 1, "value": 2 }], "connection": "sim" }""")]
    [TestCase("""{ "writes": [{ "value": 2 }], "connection": "sim" }""")]
    public async Task A_bad_write_is_400(string body) {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/programming/write", Json(body));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await reply.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task An_unknown_loco_is_404() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/locos/nobody/cvs", Json("""{ "writes": [{ "cv": 3, "value": 9 }] }"""));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task The_throttle_port_refuses_programming() {
        await using var server = await ServerFixture.StartAsync(throttle: true);

        var read = await server.Throttle!.PostAsync("/api/programming/read", Json("""{ "cvs": [1], "connection": "sim" }"""));
        var write = await server.Throttle!.PostAsync("/api/programming/write", Json("""{ "writes": [{ "cv": 1, "value": 1 }] }"""));
        var main = await server.Throttle!.PostAsync("/api/locos/gp9/cvs", Json("""{ "writes": [{ "cv": 3, "value": 9 }] }"""));

        Assert.That((read.StatusCode, write.StatusCode, main.StatusCode),
            Is.EqualTo((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)));
    }
}
