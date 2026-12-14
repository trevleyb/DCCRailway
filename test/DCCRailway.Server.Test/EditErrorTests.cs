using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Client;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

/// <summary>A refusal says which item each error is about, and the two lists never drift apart.</summary>
[TestFixture]
public sealed class EditErrorTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    // t3 is fine; t4 names an unknown connection and t5 a second one
    private const string BadBatch = """
        [{"op":"add","kind":"turnouts","item":{"id":"t3","connection":"sim","address":3}},
         {"op":"add","kind":"turnouts","item":{"id":"t4","connection":"nope","address":4}},
         {"op":"add","kind":"turnouts","item":{"id":"t5","connection":"gone","address":5}}]
        """;

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static JsonElement Item(string json) {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static IEnumerable<ConfigEdit> Edits() {
        using var doc = JsonDocument.Parse(BadBatch);
        foreach (var e in doc.RootElement.EnumerateArray()) yield return new ConfigEdit.Add(ConfigKind.Turnouts, e.GetProperty("item").Clone());
    }

    /// <summary>The invariant: <c>errorItems[i].text == errors[i]</c>.</summary>
    private static void AssertLinedUp(JsonNode body) {
        var errors = body["errors"]!.AsArray().Select(e => (string)e!).ToList();
        var items = body["errorItems"]!.AsArray();
        Assert.That(items.Select(i => (string)i!["text"]!), Is.EqualTo(errors));
    }

    [Test]
    public async Task A_refused_batch_names_each_row() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/config/edits", Json(BadBatch));

        Assert.That(response.StatusCode, Is.EqualTo((HttpStatusCode)422));
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        AssertLinedUp(body);
        var items = body["errorItems"]!.AsArray();
        Assert.Multiple(() => {
            Assert.That(items.Select(i => ((string?)i!["kind"], (string?)i["id"])), Is.EqualTo(new[] { ("turnouts", "t4"), ("turnouts", "t5") }));
            Assert.That((string)body["errors"]![0]!, Is.EqualTo("turnout 't4': unknown connection 'nope'"), "the text is unchanged");
        });
    }

    [Test]
    public async Task An_edit_that_cannot_be_applied_names_the_item() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/config/edits", Json("""[{"op":"remove","kind":"turnouts","id":"nope"}]"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        AssertLinedUp(body);
        var item = body["errorItems"]![0]!;
        Assert.Multiple(() => {
            Assert.That((string)item["text"]!, Is.EqualTo("no turnout 'nope'"));
            Assert.That((string)item["kind"]!, Is.EqualTo("turnouts"));
            Assert.That((string)item["id"]!, Is.EqualTo("nope"));
        });
    }

    [Test]
    public async Task A_refused_restart_lines_up() {
        await using var server = await ServerFixture.StartAsync();
        var file = Path.Combine(server.Folder, "routes.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"t2\"", "\"ghost\""));

        var response = await server.Http.PostAsync("/api/config/restart", null);

        Assert.That(response.StatusCode, Is.EqualTo((HttpStatusCode)422));
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        AssertLinedUp(body);
        Assert.That(body["errorItems"]!.AsArray(), Has.Some.Matches<JsonNode>(i => (string?)i!["kind"] == "routes"));
    }

    [Test]
    public async Task A_refusal_with_no_item_still_lines_up() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/config/edits", Json("""[{"op":"explode","kind":"turnouts"}]"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        AssertLinedUp(body);
        Assert.That(body["errorItems"]![0]!["kind"], Is.Null);
    }

    [Test]
    public async Task The_check_carries_an_empty_list_for_a_clean_config() {
        await using var server = await ServerFixture.StartAsync();

        var body = JsonNode.Parse(await server.Http.GetStringAsync("/api/config/check"))!;

        Assert.That(body["errorItems"]!.AsArray(), Is.Empty, "a clean config");
        Assert.That(body["errors"]!.AsArray(), Is.Empty);
    }

    [Test]
    public async Task The_client_hands_back_the_items() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        var result = await client.EditAsync([.. Edits()], CancellationToken.None).WaitAsync(Wait);

        Assert.That(result.Applied, Is.False);
        Assert.That(result.ErrorItems.Select(m => m.Text), Is.EqualTo(result.Errors));
        Assert.That(result.ErrorItems.Select(m => (m.Kind, m.Id)), Is.EqualTo(new[] { ("turnouts", "t4"), ("turnouts", "t5") }));
    }

    [Test]
    public async Task Against_an_older_server_each_error_stands_alone() {
        await using var server = await ServerFixture.StartAsync();
        using var handler = new NoItemsHandler { InnerHandler = new HttpClientHandler() };
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None, handler: handler).WaitAsync(Wait);

        var result = await client.EditAsync([.. Edits()], CancellationToken.None).WaitAsync(Wait);

        Assert.That(result.Errors, Has.Count.EqualTo(2));
        Assert.That(result.ErrorItems, Is.EqualTo(result.Errors.Select(e => new ConfigMessage(e, null, null))));
    }

    /// <summary>Drops <c>errorItems</c> from every reply, as a server from before it would send.</summary>
    private sealed class NoItemsHandler : DelegatingHandler {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
            var response = await base.SendAsync(request, ct);
            if (response.IsSuccessStatusCode || request.RequestUri!.AbsolutePath != "/api/config/edits") return response;
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!.AsObject();
            json.Remove("errorItems");
            var content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json");
            return new HttpResponseMessage(response.StatusCode) { Content = content, RequestMessage = request };
        }
    }
}
