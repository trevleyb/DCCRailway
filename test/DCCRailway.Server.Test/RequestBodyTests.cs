using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary>
/// The handlers read their bodies themselves and never looked at the Content-Type: describing the bodies in the OpenAPI document must not
/// make routing refuse a request (415) because of its Content-Type.
/// </summary>
[TestFixture]
public class RequestBodyTests {
    /// <summary>Every route that reads a body, with a body it accepts (as JSON, each answers 200, the add 201).</summary>
    private static (HttpMethod Method, string Path, object Body)[] Cases() {
        var number = JsonSerializer.SerializeToElement(3);
        return [
            (HttpMethod.Post, "/api/lights", JsonSerializer.SerializeToElement(new { id = "lamp", connection = "sim", address = 9 })),
            (HttpMethod.Put, "/api/lights/lamp", JsonSerializer.SerializeToElement(new { id = "lamp", connection = "sim", address = 10 })),
            (HttpMethod.Post, "/api/power", new PowerRequest(true, "sim")),
            (HttpMethod.Post, "/api/estop", new EStopRequest(false)),
            (HttpMethod.Post, "/api/locos/gp9/speed", new LocoSpeedRequest(20, "fwd")),
            (HttpMethod.Post, "/api/locos/gp9/function", new LocoFunctionRequest(number, true)),
            (HttpMethod.Post, "/api/turnouts/t1/position", new TurnoutPositionRequest("thrown")),
            (HttpMethod.Post, "/api/turnouts/reset", new ResetTurnoutsRequest("sim")),
            (HttpMethod.Post, "/api/lights/lamp/state", new LightStateRequest(true)),
            (HttpMethod.Post, "/api/signals/raw/sim:200/aspect", new RawAspectRequest(3)),
            (HttpMethod.Post, "/api/signals/before-A/hold", new SignalHoldRequest("Approach")),
            (HttpMethod.Post, "/api/sim/blocks/A", new SimBlockRequest(true)),
            (HttpMethod.Post, "/api/sim/sensors/1:9", new SimSensorRequest(true, "sim")),
            (HttpMethod.Post, "/api/sim/connections/simB/fault", new SimFaultRequest("cable pulled")),
            (HttpMethod.Put, "/api/config/settings", new SettingsRequest(Name: "renamed", RouteStepMs: 100)),
            (HttpMethod.Post, "/api/config/edits", new List<EditRequest> { new("setSettings", null, null, JsonSerializer.SerializeToElement(new SettingsRequest(Name: "again")), null) }),
            (HttpMethod.Post, "/api/turnouts/t1/rename", new RenameRequest("t1b")),
        ];
    }

    /// <summary>The same requests under each Content-Type (null: none at all) get what they get as application/json.</summary>
    [TestCase("application/json")]
    [TestCase("text/plain")]
    [TestCase("application/x-www-form-urlencoded")]
    [TestCase(null)]
    public async Task A_json_body_reaches_its_handler_whatever_its_content_type(string? contentType) {
        await using var server = await ServerFixture.StartAsync();
        foreach (var (method, path, body) in Cases()) {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body, body.GetType(), ApiJson.Options)));
            if (contentType is not null) content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            var response = await server.Http.SendAsync(new HttpRequestMessage(method, path) { Content = content });
            var expected = method == HttpMethod.Post && path == "/api/lights" ? HttpStatusCode.Created : HttpStatusCode.OK;
            Assert.That(response.StatusCode, Is.EqualTo(expected), $"{method} {path} as {contentType ?? "no Content-Type"}: {await response.Content.ReadAsStringAsync()}");
        }
    }

    [TestCase("text/plain")]
    [TestCase("application/octet-stream")]
    [TestCase("application/json")]
    [TestCase(null)]
    public async Task A_rule_book_is_accepted_whatever_its_content_type(string? contentType) {
        await using var server = await ServerFixture.StartAsync();
        var text = await server.Http.GetStringAsync("/api/rules/demo");
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text.Replace("# Demo rule book", "# Edited rule book")));
        if (contentType is not null) content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var response = await server.Http.PutAsync("/api/rules/demo", content);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    /// <summary>The OpenAPI document describes each request body exactly as it did when routing enforced the types.</summary>
    [Test]
    public async Task The_openapi_document_describes_every_request_body() {
        await using var server = await ServerFixture.StartAsync();
        var doc = JsonNode.Parse(await server.Http.GetStringAsync("/openapi/v1.json"))!;
        static string Ref(string name, bool required = true) =>
            """{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/""" + name + "\"}}}" + (required ? ""","required":true""" : "") + "}";
        var expected = new Dictionary<string, string> {
            ["post /api/{kind}"] = Ref("JsonElement"),
            ["post /api/plugins/simulator/cab-bus"] = Ref("SimulatorSettings"),
            ["post /api/plugins/nce/cab-bus"] = Ref("NceCabBusRequest"),
            ["put /api/{kind}/{id}"] = Ref("JsonElement"),
            ["post /api/{kind}/{id}/rename"] = Ref("RenameRequest"),
            ["post /api/config/edits"] = """{"content":{"application/json":{"schema":{"type":"array","items":{"$ref":"#/components/schemas/EditRequest"}}}},"required":true}""",
            ["put /api/config/settings"] = Ref("SettingsRequest"),
            ["put /api/rules/{book}"] = """{"content":{"text/plain":{"schema":{"type":"string"}}},"required":true}""",
            ["put /api/locos/{id}/image"] = """{"content":{"image/png":{"schema":{"type":"string","format":"byte"}}},"required":true}""",
            ["put /api/stock/{id}/image"] = """{"content":{"image/png":{"schema":{"type":"string","format":"byte"}}},"required":true}""",
            ["post /api/connections/test"] = """{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/ConnectionConfig"}}},"required":true}""",
            ["post /api/layouts"] = Ref("NewLayoutRequest"),
            ["post /api/layouts/switch"] = Ref("SwitchLayoutRequest"),
            ["post /api/import/{format}"] = """{"content":{"application/octet-stream":{"schema":{"type":"string","format":"byte"}}},"required":true}""",
            ["post /api/programming/read"] = """{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/CvReadRequest"}}},"required":true}""",
            ["post /api/programming/write"] = """{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/CvWriteRequest"}}},"required":true}""",
            ["post /api/locos/{id}/cvs"] = """{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/CvMainRequest"}}},"required":true}""",
            ["post /api/locos/{id}/cv-snapshots"] = """{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/CvSnapshotRequest"}}},"required":true}""",
            ["post /api/power"] = Ref("PowerRequest"),
            ["post /api/estop"] = Ref("EStopRequest", required: false),
            ["post /api/locos/{id}/speed"] = Ref("LocoSpeedRequest"),
            ["post /api/locos/{id}/function"] = Ref("LocoFunctionRequest"),
            ["post /api/turnouts/reset"] = Ref("ResetTurnoutsRequest", required: false),
            ["post /api/turnouts/{id}/position"] = Ref("TurnoutPositionRequest"),
            ["post /api/turntables/{id}/turn"] = Ref("TurnBody"),
            ["post /api/lights/{id}/state"] = Ref("LightStateRequest"),
            ["post /api/signals/raw/{target}/aspect"] = Ref("RawAspectRequest"),
            ["post /api/signals/{id}/hold"] = Ref("SignalHoldRequest"),
            ["post /api/blocks/{id}/tag"] = Ref("BlockTagRequest"),
            ["post /api/sim/blocks/{id}"] = Ref("SimBlockRequest"),
            ["post /api/sim/sensors/{id}"] = Ref("SimSensorRequest"),
            ["post /api/sim/connections/{id}/fault"] = Ref("SimFaultRequest", required: false),
            ["post /api/throttles"] = Ref("OpenThrottleRequest"),
            ["post /api/throttles/{session}/locos/{loco}/speed"] = Ref("LocoSpeedRequest"),
            ["post /api/throttles/{session}/locos/{loco}/drive"] = Ref("LocoDriveRequest"),
            ["post /api/throttles/{session}/locos/{loco}/function"] = Ref("LocoFunctionRequest"),
        };
        var actual = new Dictionary<string, string>();
        foreach (var (path, item) in doc["paths"]!.AsObject())
            foreach (var (verb, op) in item!.AsObject())
                if (op!["requestBody"] is { } body) actual[$"{verb} {path}"] = body.ToJsonString();
        Assert.That(actual, Is.EquivalentTo(expected));
        var schemas = doc["components"]!["schemas"]!;
        foreach (var name in new[] { "JsonElement", "RenameRequest", "EditRequest", "SettingsRequest", "PowerRequest", "EStopRequest", "LocoSpeedRequest",
                     "LocoFunctionRequest", "ResetTurnoutsRequest", "TurnoutPositionRequest", "LightStateRequest", "RawAspectRequest", "SignalHoldRequest",
                     "SimBlockRequest", "SimSensorRequest", "SimFaultRequest" })
            Assert.That(schemas[name]?["properties"] ?? schemas[name], Is.Not.Null, name);
        Assert.That(schemas["PowerRequest"]!["properties"]!["on"], Is.Not.Null, "the schema is the record's, not an empty one");
    }
}
