using System.Text.Json.Nodes;

namespace DCCRailway.Server.Test;

/// <summary>The OpenAPI document and the state snapshot carry the optional names and areas.</summary>
[TestFixture]
public class OpenApiTests {
    private static async Task<JsonNode> SchemaAsync(ServerFixture server, string name) {
        var doc = JsonNode.Parse(await server.Http.GetStringAsync("/openapi/v1.json"))!;
        return doc["components"]!["schemas"]![name]!;
    }

    [TestCase("TurnoutConfig", new[] { "name", "area" })]
    [TestCase("MastConfig", new[] { "name", "area" })]
    [TestCase("RouteConfig", new[] { "area", "group", "from", "to" })]
    public async Task The_config_schemas_list_the_names_and_areas(string schema, string[] properties) {
        await using var server = await ServerFixture.StartAsync();

        var listed = (await SchemaAsync(server, schema))["properties"]!.AsObject().Select(p => p.Key).ToList();

        Assert.That(listed, Is.SupersetOf(properties));
    }

    [TestCase("ApiProblem")]
    [TestCase("ConfigCheck")]
    [TestCase("ConfigMessage")]
    public async Task The_error_schemas_list_the_items(string schema) {
        await using var server = await ServerFixture.StartAsync();

        var listed = (await SchemaAsync(server, schema))["properties"]!.AsObject().Select(p => p.Key).ToList();

        Assert.That(listed, Is.SupersetOf(schema == "ConfigMessage" ? new[] { "text", "kind", "id" } : ["errorItems"]));
    }

    [Test]
    public async Task The_signal_catalog_path_and_schema_are_listed() {
        await using var server = await ServerFixture.StartAsync();

        var doc = JsonNode.Parse(await server.Http.GetStringAsync("/openapi/v1.json"))!;

        Assert.Multiple(() => {
            Assert.That(doc["paths"]!.AsObject().Select(p => p.Key), Does.Contain("/api/signal-catalog"));
            Assert.That(doc["components"]!["schemas"]!.AsObject().Select(s => s.Key), Does.Contain("SignalCatalog"));
        });
    }

    [Test]
    public async Task The_loco_picture_routes_and_reply_are_listed() {
        await using var server = await ServerFixture.StartAsync();

        var doc = JsonNode.Parse(await server.Http.GetStringAsync("/openapi/v1.json"))!;

        var image = doc["paths"]!["/api/locos/{id}/image"]!.AsObject().Select(o => o.Key).ToList();
        Assert.Multiple(() => {
            Assert.That(image, Is.SupersetOf(new[] { "get", "put", "delete" }));
            Assert.That(doc["components"]!["schemas"]!.AsObject().Select(s => s.Key), Does.Contain("LocoImageReply"));
        });
    }

    [Test] // deferred minor of the 7A review
    public async Task The_stock_picture_is_documented() {
        await using var server = await ServerFixture.StartAsync();

        var doc = JsonNode.Parse(await server.Http.GetStringAsync("/openapi/v1.json"))!;

        var image = doc["paths"]!["/api/stock/{id}/image"]!.AsObject().Select(o => o.Key).ToList();
        Assert.Multiple(() => {
            Assert.That(image, Is.SupersetOf(new[] { "get", "put", "delete" }));
            Assert.That(doc["components"]!["schemas"]!.AsObject().Select(s => s.Key), Does.Contain("StockImageReply"));
            Assert.That(doc["paths"]!["/api/stock/{id}/image"]!["put"]!["requestBody"]!["content"]!.AsObject().Select(c => c.Key), Does.Contain("image/png"));
        });
    }

    [Test]
    public async Task The_state_snapshot_carries_a_turnouts_area() {
        await using var server = await ServerFixture.StartAsync();

        var state = JsonNode.Parse(await server.Http.GetStringAsync("/api/state"))!;
        var t1 = state["config"]!["turnouts"]!.AsArray().Single(t => (string)t!["id"]! == "t1")!;

        Assert.Multiple(() => {
            Assert.That((string)t1["area"]!, Is.EqualTo("Main line"));
            Assert.That((string)t1["name"]!, Is.EqualTo("Main crossover"));
        });
    }
}
