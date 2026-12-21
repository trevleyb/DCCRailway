using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary>Decoder definitions (from the fixtures' JMRI-format folder) and a loco's saved copies, through the API.</summary>
[TestFixture]
public class DecoderEndpointTests {
    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK) {
        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(expected), text);
        return JsonSerializer.Deserialize<T>(text, ApiJson.Options)!;
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response) {
        var error = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["errors"]![0]!;
        return error is JsonObject o ? (string)o["message"]! : (string)error!;
    }

    private const string Copy = """{ "cvs": [{ "cv": 1, "value": 3 }, { "cv": 29, "value": 6 }], "decoder": "Test_Works_Sounder:S1", "note": "as bought" }""";

    [Test]
    public async Task The_decoders_are_listed() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Read<DecodersReply>(await server.Http.GetAsync("/api/decoders"));

        Assert.That(reply.Problem, Is.Null);
        Assert.That(reply.Decoders.Select(d => d.Id), Is.EqualTo(new[] { "Test_Works_Lights:L1", "Test_Works_Sounder:S1", "Test_Works_Sounder:S2" }));
    }

    [Test]
    public async Task A_decoder_is_identified_by_cv8_and_cv7() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Read<DecodersReply>(await server.Http.GetAsync("/api/decoders?manufacturer=77&version=13"));

        Assert.That(reply.Decoders.Select(d => d.Model), Is.EqualTo(new[] { "L1" }));
    }

    [Test]
    public async Task Half_an_identity_is_400() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await server.Http.GetAsync("/api/decoders?version=13")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task A_definition_answers_its_settings() {
        await using var server = await ServerFixture.StartAsync();

        var definition = await Read<DecoderDefinition>(await server.Http.GetAsync("/api/decoders/definition?id=Test_Works_Sounder%3AS1"));

        Assert.That(definition.Decoder.Model, Is.EqualTo("S1"));
        Assert.That(definition.Settings[0].Cvs, Is.EqualTo(new[] { 1 }));
        Assert.That(definition.LeftOut, Is.EqualTo(3));
    }

    [Test]
    public async Task An_unknown_definition_is_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await server.Http.GetAsync("/api/decoders/definition?id=Nope%3AX")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await server.Http.GetAsync("/api/decoders/definition")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task A_copy_is_saved_listed_read_and_deleted() {
        await using var server = await ServerFixture.StartAsync();

        var saved = await Read<CvSnapshot>(await server.Http.PostAsync("/api/locos/gp9/cv-snapshots", Json(Copy)), HttpStatusCode.Created);
        var list = await Read<CvSnapshotSummary[]>(await server.Http.GetAsync("/api/locos/gp9/cv-snapshots"));
        var read = await Read<CvSnapshot>(await server.Http.GetAsync($"/api/locos/gp9/cv-snapshots/{saved.Name}"));
        var deleted = await server.Http.DeleteAsync($"/api/locos/gp9/cv-snapshots/{saved.Name}");
        var after = await Read<CvSnapshotSummary[]>(await server.Http.GetAsync("/api/locos/gp9/cv-snapshots"));

        Assert.That(list.Select(s => (s.Name, s.Count, s.Note)), Is.EqualTo(new[] { (saved.Name, 2, "as bought") }));
        Assert.That((read.Loco, read.Decoder, read.Cvs.Count), Is.EqualTo(("gp9", "Test_Works_Sounder:S1", 2)));
        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(after, Is.Empty);
    }

    [TestCase("..%2Frailway")]
    [TestCase("..%5Crailway")]
    [TestCase("nope")]
    public async Task A_copy_name_with_a_path_is_404(string name) {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.GetAsync($"/api/locos/gp9/cv-snapshots/{name}");

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [TestCase("""{ "cvs": [{ "cv": 0, "value": 3 }] }""")]
    [TestCase("""{ "cvs": [] }""")]
    [TestCase("""{ "cvs": [{ "cv": 1, "value": 256 }] }""")]
    [TestCase("""{ }""")]
    public async Task A_bad_copy_is_400(string body) {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/locos/gp9/cv-snapshots", Json(body));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await reply.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task A_copy_for_an_unknown_loco_is_404() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsync("/api/locos/nobody/cv-snapshots", Json(Copy));

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await ErrorAsync(reply), Is.EqualTo("no loco 'nobody'"));
    }

    [Test]
    public async Task The_throttle_port_refuses_decoders() {
        await using var server = await ServerFixture.StartAsync(throttle: true);

        var list = await server.Throttle!.GetAsync("/api/decoders");
        var definition = await server.Throttle!.GetAsync("/api/decoders/definition?id=Test_Works_Sounder%3AS1");
        var save = await server.Throttle!.PostAsync("/api/locos/gp9/cv-snapshots", Json(Copy));

        Assert.That((list.StatusCode, definition.StatusCode, save.StatusCode),
            Is.EqualTo((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)));
    }
}
