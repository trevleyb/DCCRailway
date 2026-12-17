using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DCCRailway.Server.Endpoints;

namespace DCCRailway.Server.Test;

/// <summary><c>GET /api/events/history</c>: the recent events, numbered as the stream numbers them, with their causes.</summary>
[TestFixture]
public class EventHistoryTests {
    private static async Task<JsonNode> History(ServerFixture server, string query = "") {
        var response = await server.Http.GetAsync("/api/events/history" + query);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    private static List<long> Seqs(JsonNode history) => history["events"]!.AsArray().Select(e => (long)e!["seq"]!).ToList();

    private static async Task Throw(ServerFixture server, string turnout, string position, string? client = null) {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/turnouts/{turnout}/position") {
            Content = new StringContent($$"""{"position":"{{position}}"}""", Encoding.UTF8, "application/json")
        };
        if (client is not null) request.Headers.Add(CommandEndpoints.ClientHeader, client);
        var response = await server.Http.SendAsync(request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    /// <summary>Waits until the history holds an event matching <paramref name="match"/>; returns that history.</summary>
    private static async Task<JsonNode> WaitForEvent(ServerFixture server, Func<JsonNode, bool> match) {
        var watch = Stopwatch.StartNew();
        while (true) {
            var history = await History(server, "?limit=2000");
            if (history["events"]!.AsArray().Any(e => match(e!))) return history;
            if (watch.Elapsed > TimeSpan.FromSeconds(5)) Assert.Fail($"no such event in {history.ToJsonString()}");
            await Task.Delay(20);
        }
    }

    private static bool PositionOf(JsonNode e, string turnout, string state) =>
        (string?)e["type"] == "TurnoutPositionChanged" && (string?)e["turnoutId"] == turnout && (string?)e["state"] == state;

    [Test]
    public async Task History_returns_the_events_after_since_with_their_seq_in_order() {
        await using var server = await ServerFixture.StartAsync();
        await Throw(server, "t1", "thrown");
        var before = await WaitForEvent(server, e => PositionOf(e, "t1", "thrown"));
        var since = (long)before["latest"]!;

        await Throw(server, "t1", "normal");
        await WaitForEvent(server, e => PositionOf(e, "t1", "closed"));
        var after = await History(server, $"?since={since}");

        var seqs = Seqs(after);
        Assert.That(seqs, Is.Not.Empty);
        Assert.That(seqs, Is.Ordered.Ascending);
        Assert.That(seqs, Has.All.GreaterThan(since));
        Assert.That(seqs.Distinct().Count(), Is.EqualTo(seqs.Count));
        Assert.That((bool)after["missed"]!, Is.False);
        Assert.That(after["events"]!.AsArray().Any(e => PositionOf(e!, "t1", "closed")));
    }

    [Test]
    public async Task The_history_names_its_server_run_which_a_restart_keeps_and_another_server_does_not_share() {
        await using var server = await ServerFixture.StartAsync();
        var run = (string?)(await History(server))["run"];

        var restart = await server.Store.RestartAsync(CancellationToken.None);
        Assert.That(restart.Applied, Is.True, string.Join("; ", restart.Errors));
        await using var other = await ServerFixture.StartAsync();

        Assert.Multiple(async () => {
            Assert.That(run, Is.Not.Null.And.Not.Empty);
            Assert.That((string?)(await History(server))["run"], Is.EqualTo(run), "a config restart numbers on");
            Assert.That((string?)(await History(other))["run"], Is.Not.EqualTo(run));
        });
    }

    [Test]
    public async Task Without_since_it_returns_the_latest_limit() {
        await using var server = await ServerFixture.StartAsync();
        await Throw(server, "t1", "thrown");
        await WaitForEvent(server, e => PositionOf(e, "t1", "thrown"));

        // The simulator raises events of its own meanwhile: compare only reads taken with no event between them.
        for (var attempt = 1; ; attempt++) {
            var all = await History(server);
            var last2 = await History(server, "?limit=2");
            var after = await History(server, "?limit=1");
            var latest = (long)all["latest"]!;
            if ((long)after["latest"]! != latest && attempt < 20) continue;

            Assert.That(Seqs(last2), Is.EqualTo(Seqs(all).TakeLast(2)));
            Assert.That(Seqs(last2).Last(), Is.LessThanOrEqualTo(latest));
            return;
        }
    }

    [Test]
    public async Task Past_the_capacity_the_oldest_are_dropped_and_missed_is_said() {
        await using var server = await ServerFixture.StartAsync();
        var occupied = false;
        while ((long)(await History(server, "?limit=1"))["latest"]! < EventSequence.HistoryCapacity + 10) {
            occupied = !occupied;
            await server.Store.Service.SetSimBlockAsync("A", occupied);
        }

        var history = await History(server, "?since=1&limit=5");

        var latest = (long)history["latest"]!;
        var oldest = (long)history["oldest"]!;
        Assert.That((bool)history["missed"]!, Is.True);
        Assert.That(latest - oldest + 1, Is.EqualTo(EventSequence.HistoryCapacity));
        Assert.That(Seqs(history), Is.EqualTo(Enumerable.Range(0, 5).Select(i => oldest + i)));
    }

    [Test]
    public async Task A_command_with_the_client_header_carries_it_into_history() {
        await using var server = await ServerFixture.StartAsync();

        await Throw(server, "t1", "thrown", "tester");

        var history = await WaitForEvent(server, e => PositionOf(e, "t1", "thrown"));
        var position = history["events"]!.AsArray().Last(e => PositionOf(e!, "t1", "thrown"))!;
        Assert.That(position["cause"]!.ToJsonString(), Is.EqualTo("""{"kind":"client","id":"tester"}"""));
    }

    [Test]
    public async Task A_header_longer_than_40_is_ignored_and_the_cause_is_still_a_client() {
        await using var server = await ServerFixture.StartAsync();

        await Throw(server, "t1", "thrown", new string('x', CommandEndpoints.MaxClientName + 1));

        var history = await WaitForEvent(server, e => PositionOf(e, "t1", "thrown"));
        var position = history["events"]!.AsArray().Last(e => PositionOf(e!, "t1", "thrown"))!;
        Assert.That(position["cause"]!.ToJsonString(), Is.EqualTo("""{"kind":"client"}"""));
    }

    [Test]
    public async Task History_survives_a_restart_and_keeps_counting() {
        await using var server = await ServerFixture.StartAsync();
        await Throw(server, "t1", "thrown");
        var before = await WaitForEvent(server, e => PositionOf(e, "t1", "thrown"));
        var latestBefore = (long)before["latest"]!;

        Assert.That((await server.Http.PostAsync("/api/config/restart", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await Throw(server, "t2", "thrown");
        var after = await WaitForEvent(server, e => PositionOf(e, "t2", "thrown"));

        Assert.That(Seqs(after), Does.Contain(Seqs(before).First()), "the events from before the restart are kept");
        Assert.That((long)after["latest"]!, Is.GreaterThan(latestBefore));
    }

    [TestCase("?since=-1", "since must be 0 or more")]
    [TestCase("?since=x", "since must be 0 or more")]
    [TestCase("?limit=0", "limit must be 1 to 2000")]
    [TestCase("?limit=2001", "limit must be 1 to 2000")]
    public async Task Bad_since_or_limit_is_400(string query, string message) {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/events/history" + query);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(message));
    }

    [Test]
    public async Task History_needs_the_token_when_one_is_set() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        Assert.That((await server.Http.GetAsync("/api/events/history")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
