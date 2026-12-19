using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

[TestFixture]
public class ConfigEndpointTests {
    private const string Turnout3 = """{"id":"t3","connection":"sim","address":3}""";

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<JsonNode> BodyAsync(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    // ---- list and item routes

    [Test]
    public async Task List_ReturnsTheKindsItems() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/turnouts");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var items = (await BodyAsync(response)).AsArray();
        Assert.That(items.Select(i => (string)i!["id"]!), Is.EqualTo(new[] { "t1", "t2" }));
    }

    [Test]
    public async Task List_SignalSystems_UsesTheFileName() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/signal-systems");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await BodyAsync(response)).AsArray(), Is.Empty); // the demo has none
    }

    [Test]
    public async Task Get_ReturnsTheItem() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/turnouts/t1");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var item = await BodyAsync(response);
        Assert.Multiple(() => {
            Assert.That((string)item["id"]!, Is.EqualTo("t1"));
            Assert.That((int)item["address"]!, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Post_Adds_201WithTheItem_AndSavesIt() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/turnouts", Json(Turnout3));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((string)(await BodyAsync(response))["id"]!, Is.EqualTo("t3"));
        Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Does.Contain("t3"));
        Assert.That(File.ReadAllText(Path.Combine(server.Folder, "turnouts.json")), Does.Contain("\"t3\""));
    }

    [Test]
    public async Task Put_ReplacesTheItem() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PutAsync("/api/turnouts/t2", Json("""{"id":"t2","connection":"sim","address":22,"startup":"thrown"}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var item = await BodyAsync(response);
        Assert.Multiple(() => {
            Assert.That((int)item["address"]!, Is.EqualTo(22));
            Assert.That(server.Store.Config.Turnouts.Single(t => t.Id == "t2").Address, Is.EqualTo(22));
        });
    }

    [Test]
    public async Task PutOmittedField_TakesDefault() {
        await using var server = await ServerFixture.StartAsync();
        await server.Http.PutAsync("/api/turnouts/t2", Json("""{"id":"t2","connection":"sim","address":2,"startup":"thrown","note":"keep me"}"""));
        Assert.That(server.Store.Config.Turnouts.Single(t => t.Id == "t2").Startup, Is.EqualTo("thrown"));

        var response = await server.Http.PutAsync("/api/turnouts/t2", Json("""{"id":"t2","connection":"sim","address":2}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var t2 = server.Store.Config.Turnouts.Single(t => t.Id == "t2");
        Assert.Multiple(() => {
            Assert.That(t2.Startup, Is.EqualTo("normal"));
            Assert.That(t2.Note, Is.Null);
        });
    }

    [Test]
    public async Task Put_WithADifferentId_Refused422() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PutAsync("/api/turnouts/t2", Json("""{"id":"t9","connection":"sim","address":2}"""));

        Assert.That(response.StatusCode, Is.EqualTo((HttpStatusCode)422));
        Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
    }

    [Test]
    public async Task Delete_RemovesTheItem() {
        await using var server = await ServerFixture.StartAsync();
        await server.Http.PostAsync("/api/turnouts", Json(Turnout3));

        var response = await server.Http.DeleteAsync("/api/turnouts/t3");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((string)(await BodyAsync(response))["id"]!, Is.EqualTo("t3"));
        Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
    }

    [Test]
    public async Task Rename_RewritesReferences() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/turnouts/t1/rename", Json("""{"id":"junction"}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((string)(await BodyAsync(response))["id"]!, Is.EqualTo("junction"));
        Assert.Multiple(() => {
            Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "junction", "t2" }));
            Assert.That(server.Store.Config.Routes.SelectMany(r => r.Turnouts).Select(t => t.Turnout), Does.Not.Contain("t1"));
        });
    }

    // ---- batches

    [Test]
    public async Task Batch_AppliesInOrder() {
        await using var server = await ServerFixture.StartAsync();
        var batch = $$$"""
            [{"op":"add","kind":"turnouts","item":{{{Turnout3}}}},
             {"op":"rename","kind":"turnouts","id":"t3","newId":"t4"},
             {"op":"add","kind":"turnouts","item":{"id":"t5","connection":"sim","address":5}}]
            """;

        var response = await server.Http.PostAsync("/api/config/edits", Json(batch));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((long)(await BodyAsync(response))["version"]!, Is.EqualTo(server.Store.Version));
        Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2", "t4", "t5" }));
    }

    [Test]
    public async Task Batch_P3_AllOrNothing() {
        await using var server = await ServerFixture.StartAsync();
        var before = server.Store.Version;
        var turnoutsFile = File.ReadAllText(Path.Combine(server.Folder, "turnouts.json"));
        // the second edit is fine; the third names a missing turnout
        var batch = $$"""
            [{"op":"add","kind":"turnouts","item":{{Turnout3}}},
             {"op":"rename","kind":"turnouts","id":"t1","newId":"t9"},
             {"op":"remove","kind":"turnouts","id":"nope"}]
            """;

        var response = await server.Http.PostAsync("/api/config/edits", Json(batch));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.Multiple(() => {
            Assert.That(server.Store.Version, Is.EqualTo(before));
            Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
            Assert.That(File.ReadAllText(Path.Combine(server.Folder, "turnouts.json")), Is.EqualTo(turnoutsFile));
        });
    }

    [Test]
    public async Task Batch_CheckerRefusal_ChangesNothing() {
        await using var server = await ServerFixture.StartAsync();
        var batch = $$$"""
            [{"op":"add","kind":"turnouts","item":{{{Turnout3}}}},
             {"op":"add","kind":"routes","item":{"id":"bad","turnouts":[{"turnout":"ghost","position":"normal"}]}}]
            """;

        var response = await server.Http.PostAsync("/api/config/edits", Json(batch));

        Assert.That(response.StatusCode, Is.EqualTo((HttpStatusCode)422));
        Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
    }

    [Test]
    public async Task Batch_UnknownOp_400() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/config/edits", Json("""[{"op":"explode","kind":"turnouts"}]"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // ---- status codes

    [Test]
    public async Task MalformedJson_400() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/turnouts", Json("{ not json"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await BodyAsync(response))["errors"]!.AsArray(), Is.Not.Empty);
    }

    [Test]
    public async Task IllShapedJson_400() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/turnouts", Json("""{"id":"t3","connection":"sim","address":"three"}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task NestedNull_400() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/routes", Json("""{"id":"r9","turnouts":[null]}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(server.Store.Config.Routes.Select(r => r.Id), Does.Not.Contain("r9"));
    }

    [Test]
    public async Task UnknownId_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.Multiple(async () => {
            Assert.That((await server.Http.GetAsync("/api/turnouts/nope")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await server.Http.PutAsync("/api/turnouts/nope", Json("""{"id":"nope","connection":"sim","address":9}"""))).StatusCode,
                Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await server.Http.DeleteAsync("/api/turnouts/nope")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await server.Http.PostAsync("/api/turnouts/nope/rename", Json("""{"id":"x"}"""))).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task UnknownKind_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.Multiple(async () => {
            Assert.That((await server.Http.GetAsync("/api/gizmos")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await server.Http.PostAsync("/api/gizmos", Json("{}"))).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task HandEditedFile_409() {
        await using var server = await ServerFixture.StartAsync();
        var file = Path.Combine(server.Folder, "turnouts.json");
        File.WriteAllText(file, File.ReadAllText(file) + "\n// edited by hand\n");

        var response = await server.Http.PostAsync("/api/turnouts", Json(Turnout3));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var errors = (await BodyAsync(response))["errors"]!.AsArray().Select(e => (string)e!).ToList();
        Assert.That(errors, Has.Some.Contain("turnouts.json changed on disk").And.Some.Contain("`restart`").And.Some.Contain("`config save`"));
        Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
    }

    [Test]
    public async Task UnknownTurnoutInRoute_422_WithCheckerText() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/routes", Json("""{"id":"bad","turnouts":[{"turnout":"ghost","position":"normal"}]}"""));

        Assert.That(response.StatusCode, Is.EqualTo((HttpStatusCode)422));
        var body = await BodyAsync(response);
        Assert.Multiple(() => {
            Assert.That(body["errors"]!.AsArray().Select(e => (string)e!), Has.Some.Contain("ghost"));
            Assert.That(body["warnings"]!.AsArray(), Is.Not.Null);
            Assert.That(server.Store.Config.Routes.Select(r => r.Id), Does.Not.Contain("bad"));
        });
    }

    [Test]
    public async Task DuringARestart_503WithRetryAfter() {
        await using var server = await ServerFixture.StartAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Store.RestartHook = () => {
            entered.TrySetResult();
            return release.Task;
        };
        var restart = server.Http.PostAsync("/api/config/restart", null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        try {
            var edit = await server.Http.PostAsync("/api/turnouts", Json(Turnout3));
            var save = await server.Http.PostAsync("/api/config/save", null);
            var again = await server.Http.PostAsync("/api/config/restart", null);

            Assert.Multiple(() => {
                Assert.That(edit.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                Assert.That(edit.Headers.RetryAfter?.Delta, Is.EqualTo(TimeSpan.FromSeconds(2)));
                Assert.That(save.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            });
        } finally {
            release.TrySetResult();
        }
        Assert.That((await restart.WaitAsync(TimeSpan.FromSeconds(30))).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task WhenARestartIsRequired_503() {
        await using var server = await ServerFixture.StartAsync();
        server.Store.StartService = _ => throw new IOException("port busy");
        var failed = await server.Http.PostAsync("/api/config/restart", null);
        Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

        var edit = await server.Http.PostAsync("/api/turnouts", Json(Turnout3));

        Assert.That(edit.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(edit.Headers.RetryAfter?.Delta, Is.EqualTo(TimeSpan.FromSeconds(2)));
    }

    // ---- config routes

    [Test]
    public async Task Settings_GetAndPut() {
        await using var server = await ServerFixture.StartAsync();

        var get = await BodyAsync(await server.Http.GetAsync("/api/config/settings"));
        Assert.That((int)get["routeStepMs"]!, Is.EqualTo(400));

        var put = await server.Http.PutAsync("/api/config/settings", Json("""{"name":"Test","routeStepMs":100}"""));

        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await BodyAsync(put);
        Assert.Multiple(() => {
            Assert.That((string)body["name"]!, Is.EqualTo("Test"));
            Assert.That(server.Store.Config.RouteStepMs, Is.EqualTo(100));
            Assert.That(File.ReadAllText(Path.Combine(server.Folder, "railway.json")), Does.Contain("\"routeStepMs\": 100"));
        });
    }

    [Test]
    public async Task Settings_PutOmittedField_TakesDefault() {
        await using var server = await ServerFixture.StartAsync();

        var put = await server.Http.PutAsync("/api/config/settings", Json("""{"name":"Test"}"""));

        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(server.Store.Config.RouteStepMs, Is.EqualTo(RailwayConfig.DefaultRouteStepMs));
    }

    [Test]
    public async Task Settings_BadConnection_422() {
        await using var server = await ServerFixture.StartAsync();

        var put = await server.Http.PutAsync("/api/config/settings", Json("""{"defaultThrottleConnection":"ghost"}"""));

        Assert.That(put.StatusCode, Is.EqualTo((HttpStatusCode)422));
    }

    [Test]
    public async Task Settings_Malformed_400() {
        await using var server = await ServerFixture.StartAsync();

        var put = await server.Http.PutAsync("/api/config/settings", Json("""{"routeStepMs":"slow"}"""));

        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Save_WritesTheRunningConfig_OverAHandEdit() {
        await using var server = await ServerFixture.StartAsync();
        var file = Path.Combine(server.Folder, "turnouts.json");
        File.WriteAllText(file, File.ReadAllText(file) + "\n// edited by hand\n");

        var response = await server.Http.PostAsync("/api/config/save", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(File.ReadAllText(file), Does.Not.Contain("edited by hand"));
    }

    [Test]
    public async Task Restart_LoadsTheFiles_AndBumpsTheVersion() {
        await using var server = await ServerFixture.StartAsync();
        var before = server.Store.Version;
        var file = Path.Combine(server.Folder, "turnouts.json");
        var json = JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!;
        json["items"]![0]!["address"] = 11;
        File.WriteAllText(file, json.ToJsonString());

        var response = await server.Http.PostAsync("/api/config/restart", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.Multiple(() => {
            Assert.That(server.Store.Version, Is.GreaterThan(before));
            Assert.That(server.Store.Config.Turnouts.Single(t => t.Id == "t1").Address, Is.EqualTo(11));
        });
    }

    [Test]
    public async Task Restart_FailingCheck_422() {
        await using var server = await ServerFixture.StartAsync();
        var file = Path.Combine(server.Folder, "routes.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"t2\"", "\"ghost\""));

        var response = await server.Http.PostAsync("/api/config/restart", null);

        Assert.That(response.StatusCode, Is.EqualTo((HttpStatusCode)422));
        Assert.That((await BodyAsync(response))["errors"]!.AsArray().Select(e => (string)e!), Has.Some.Contain("ghost"));
    }

    [Test]
    public async Task Check_ReportsWarningsAndChangedFiles() {
        await using var server = await ServerFixture.StartAsync();
        var clean = await BodyAsync(await server.Http.GetAsync("/api/config/check"));
        Assert.Multiple(() => {
            Assert.That(clean["errors"]!.AsArray(), Is.Empty);
            Assert.That(clean["changedFiles"]!.AsArray(), Is.Empty);
        });
        var file = Path.Combine(server.Folder, "lights.json");
        File.WriteAllText(file, File.ReadAllText(file) + "\n// edited by hand\n");

        var response = await server.Http.GetAsync("/api/config/check");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await BodyAsync(response);
        Assert.That(body["changedFiles"]!.AsArray().Select(e => (string)e!), Has.Some.Contain("lights.json"));
    }

    // ---- rule books

    [Test]
    public async Task Rules_Get_ReturnsTheText() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/rules/demo");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/plain"));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("book \"demo\""));
    }

    [Test]
    public async Task Rules_UnknownBook_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.Multiple(async () => {
            Assert.That((await server.Http.GetAsync("/api/rules/nope")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await server.Http.DeleteAsync("/api/rules/nope")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await server.Http.GetAsync("/api/rules/demo/nope/table")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task Rules_Put_ReplacesTheText() {
        await using var server = await ServerFixture.StartAsync();
        var text = (await (await server.Http.GetAsync("/api/rules/demo")).Content.ReadAsStringAsync()).Replace("# Demo rule book", "# Edited rule book");

        var response = await server.Http.PutAsync("/api/rules/demo", new StringContent(text, Encoding.UTF8, "text/plain"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(File.ReadAllText(Path.Combine(server.Folder, "rules", "demo.rules")), Does.Contain("# Edited rule book"));
    }

    [Test]
    public async Task Rules_Put_BadText_422_WithLineAndColumn() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PutAsync("/api/rules/demo", new StringContent("book \"demo\"\nthis is not a rule\n", Encoding.UTF8, "text/plain"));

        Assert.That(response.StatusCode, Is.EqualTo((HttpStatusCode)422));
        Assert.That((await BodyAsync(response))["errors"]!.AsArray().Select(e => (string)e!), Has.Some.Matches(@":\d+:\d+: error:"));
    }

    [Test]
    public async Task Rules_Delete_RemovesTheBook() {
        await using var server = await ServerFixture.StartAsync();
        // the demo masts use the book: drop them first (and the demo panels, one of which shows a mast) so the checker accepts the removal
        var masts = await server.Http.GetAsync("/api/signals");
        var edits = new JsonArray {
            new JsonObject { ["op"] = "remove", ["kind"] = "panels", ["id"] = "main-line" },
            new JsonObject { ["op"] = "remove", ["kind"] = "panels", ["id"] = "yard" }
        };
        foreach (var mast in (await BodyAsync(masts)).AsArray()) edits.Add(new JsonObject { ["op"] = "remove", ["kind"] = "signals", ["id"] = (string)mast!["id"]! });
        var dropped = await server.Http.PostAsync("/api/config/edits", Json(edits.ToJsonString()));
        Assert.That(dropped.StatusCode, Is.EqualTo(HttpStatusCode.OK), await dropped.Content.ReadAsStringAsync());

        var response = await server.Http.DeleteAsync("/api/rules/demo");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(File.Exists(Path.Combine(server.Folder, "rules", "demo.rules")), Is.False);
    }

    [Test]
    public async Task Rules_Table_ReturnsRows() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/rules/demo/block-signal/table");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await BodyAsync(response);
        Assert.Multiple(() => {
            Assert.That(body["columns"]!.AsArray().Select(c => (string)c!), Is.EqualTo(new[] { "next", "nextSignal" }));
            Assert.That(body["rows"]!.AsArray(), Is.Not.Empty);
        });
    }

    [Test]
    public async Task Token_AppliesToConfigRoutes() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        Assert.That((await server.Http.GetAsync("/api/turnouts")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var client = server.HttpWithToken("s3cret");
        Assert.That((await client.GetAsync("/api/turnouts")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
