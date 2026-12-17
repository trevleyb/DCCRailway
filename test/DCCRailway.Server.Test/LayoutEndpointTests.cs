using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Client;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary><c>GET</c>/<c>POST /api/layouts</c> and <c>POST /api/layouts/switch</c>, on a server started with <c>--layouts</c>.</summary>
[TestFixture]
public class LayoutEndpointTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private string _root = "";

    /// <summary>A root with layouts A (the demo, "Layout A") and B (the demo, "Layout B").</summary>
    [SetUp]
    public void SetUp() {
        _root = ServerFixture.NewRoot();
        var demo = ServerFixture.CopySample(_root);
        foreach (var (folder, name) in new[] { ("A", "Layout A"), ("B", "Layout B") }) {
            var target = Path.Combine(_root, folder);
            Copy(demo, target);
            File.WriteAllText(Path.Combine(target, "railway.json"), $$"""{ "version": 1, "name": "{{name}}" }""");
        }
        Directory.Delete(demo, true);
    }

    [TearDown]
    public void TearDown() {
        try {
            Directory.Delete(_root, true);
        } catch (IOException) {
            // a leftover temp folder is harmless
        }
    }

    private static void Copy(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.GetDirectories(from)) Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }

    private static async Task<T> Json<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK) {
        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(status), text);
        return JsonSerializer.Deserialize<T>(text, ApiJson.Options)!;
    }

    /// <summary>The problem's errors, decoded, one per line.</summary>
    private static async Task<string> Errors(HttpResponseMessage response) =>
        string.Join("\n", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["errors"]!.AsArray().Select(e => (string?)e));

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonObject> Receive(ClientWebSocket socket) {
        using var cts = new CancellationTokenSource(Wait);
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        while (true) {
            var result = await socket.ReceiveAsync(buffer, cts.Token);
            Assert.That(result.MessageType, Is.Not.EqualTo(WebSocketMessageType.Close));
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return JsonNode.Parse(Encoding.UTF8.GetString(message.ToArray()))!.AsObject();
        }
    }

    [Test]
    public async Task The_list_says_which_is_current_and_which_fail_with_their_first_problem() {
        File.WriteAllText(Path.Combine(_root, "bad", "turnouts.json").Also(p => Directory.CreateDirectory(Path.GetDirectoryName(p)!)),
            """{ "version": 1, "items": [ { "id": "t9", "connection": "nowhere", "address": 9 } ] }""");
        await using var server = await ServerFixture.StartWithLayoutsAsync(_root, "A");

        var reply = await Json<LayoutsReply>(await server.Http.GetAsync("/api/layouts"));

        Assert.That((reply.CanSwitch, reply.Current), Is.EqualTo((true, "A")));
        Assert.That(reply.Layouts.Select(l => (l.Folder, l.Name, l.Passes, l.Current)),
            Is.EqualTo(new[] { ("A", (string?)"Layout A", true, true), ("B", "Layout B", true, false), ("bad", null, false, false) }));
        Assert.That(reply.Layouts.Single(l => l.Folder == "bad").Problem, Does.Contain("nowhere"));
        Assert.That(reply.Layouts.Single(l => l.Folder == "A").Saved, Is.Not.Null);
    }

    [Test]
    public async Task A_switch_sends_restarted_then_a_snapshot_with_the_new_layout() {
        await using var server = await ServerFixture.StartWithLayoutsAsync(_root, "A");
        using var socket = server.CreateWebSocket();
        await socket.ConnectAsync(server.WebSocketUri("/api/events"), CancellationToken.None);
        var first = await Receive(socket);
        Assert.That(first["snapshot"]!["layout"]!.ToJsonString(), Is.EqualTo("""{"folder":"A","name":"Layout A"}"""));

        var reply = await server.Http.PostAsync("/api/layouts/switch", Body("""{"folder":"B"}"""));
        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reply.Content.ReadAsStringAsync());

        JsonObject message;
        do message = await Receive(socket); while ((string?)message["type"] != "restarted");
        var snapshot = await Receive(socket);
        Assert.That((string?)snapshot["type"], Is.EqualTo("snapshot"));
        Assert.That(snapshot["snapshot"]!["layout"]!.ToJsonString(), Is.EqualTo("""{"folder":"B","name":"Layout B"}"""));
        Assert.That(File.ReadAllText(Path.Combine(_root, ".last-layout")).Trim(), Is.EqualTo("B"));
    }

    [Test]
    public async Task A_switch_to_a_missing_layout_or_the_loaded_one_says_why() {
        await using var server = await ServerFixture.StartWithLayoutsAsync(_root, "A");

        var missing = await server.Http.PostAsync("/api/layouts/switch", Body("""{"folder":"Nope"}"""));
        var loaded = await server.Http.PostAsync("/api/layouts/switch", Body("""{"folder":"A"}"""));

        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await Errors(missing), Does.Contain("There is no layout 'Nope'"));
        Assert.That(loaded.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity), "refused as a restart is");
        Assert.That(await Errors(loaded), Does.Contain("'A' is already loaded; use restart to load it again"));
    }

    [Test]
    public async Task Without_a_root_the_list_has_one_and_create_and_switch_say_why_not() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Json<LayoutsReply>(await server.Http.GetAsync("/api/layouts"));
        var create = await server.Http.PostAsync("/api/layouts", Body("""{"folder":"C"}"""));
        var change = await server.Http.PostAsync("/api/layouts/switch", Body("""{"folder":"C"}"""));

        Assert.That((reply.CanSwitch, reply.Current, reply.Layouts.Single().Folder, reply.Layouts.Single().Current), Is.EqualTo((false, "layout", "layout", true)));
        foreach (var r in new[] { create, change }) {
            Assert.That(r.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await Errors(r),
                Does.Contain("the server was started with one layout folder; start it with --layouts <folder> to keep several"));
        }
    }

    [Test]
    public async Task A_new_layout_is_created_and_listed() {
        await using var server = await ServerFixture.StartWithLayoutsAsync(_root, "A");

        var made = await Json<LayoutInfo>(await server.Http.PostAsync("/api/layouts", Body("""{"folder":"C","name":"Layout C","copyOf":"B"}""")),
            HttpStatusCode.Created);
        var again = await server.Http.PostAsync("/api/layouts", Body("""{"folder":"c"}"""));
        var badName = await server.Http.PostAsync("/api/layouts", Body("""{"folder":".x"}"""));
        var noSource = await server.Http.PostAsync("/api/layouts", Body("""{"folder":"D","copyOf":"Nope"}"""));

        Assert.That((made.Folder, made.Name, made.Passes, made.Current), Is.EqualTo(("C", (string?)"Layout C", true, false)));
        Assert.That((await Json<LayoutsReply>(await server.Http.GetAsync("/api/layouts"))).Layouts.Select(l => l.Folder), Does.Contain("C"));
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(badName.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Errors(badName), Does.Contain("A folder name cannot contain"));
        Assert.That(noSource.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Errors(noSource), Does.Contain("There is no layout 'Nope'"));
    }

    [Test]
    public async Task The_server_starts_on_the_last_loaded_layout() {
        Uri address;
        await using (var server = await ServerFixture.StartWithLayoutsAsync(_root, "A")) {
            address = server.BaseAddress;
            Assert.That((await server.Http.PostAsync("/api/layouts/switch", Body("""{"folder":"B"}"""))).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        await using var again = await ServerFixture.StartWithLayoutsAsync(_root);
        var state = JsonNode.Parse(await again.Http.GetStringAsync("/api/state"))!;

        Assert.That((string?)state["layout"]!["folder"], Is.EqualTo("B"));
        _ = address;
    }

    [Test]
    public async Task The_client_lists_creates_and_switches() {
        await using var server = await ServerFixture.StartWithLayoutsAsync(_root, "A");
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        Assert.That((await client.LayoutsAsync(CancellationToken.None)).Current, Is.EqualTo("A"));
        Assert.That((await client.CreateLayoutAsync(new NewLayoutRequest("C"), CancellationToken.None)).Folder, Is.EqualTo("C"));
        Assert.That(() => client.CreateLayoutAsync(new NewLayoutRequest("C"), CancellationToken.None),
            Throws.InvalidOperationException.With.Message.Contains("A layout called 'C' already exists"));
        Assert.That((await client.SwitchLayoutAsync("B", CancellationToken.None)).Applied, Is.True);
        Assert.That((await client.LayoutsAsync(CancellationToken.None)).Current, Is.EqualTo("B"));
    }
}

internal static class TestExtensions {
    public static T Also<T>(this T value, Action<T> action) {
        action(value);
        return value;
    }
}
